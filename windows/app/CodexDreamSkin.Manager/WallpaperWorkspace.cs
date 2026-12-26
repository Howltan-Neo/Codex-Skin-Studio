using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.IO.Pipes;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed class WallpaperWorkspace : IDisposable
{
  private const string PipeName = "CodexSkinStudio.Workspace.v1";
  private const string CoverPipeName = "CodexSkinStudio.Covers.v1";
  private const string HintPipeName = "CodexSkinStudio.Hint.v1";
  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
  private readonly DreamSkinService _service;
  private readonly WallpaperRotation _rotation;
  private readonly SynchronizationContext _dispatcher;
  private readonly Action _showManager;
  private readonly Action _openCodex;
  private readonly Action _onLogin;
  private readonly Func<bool> _canExitForUninstall;
  private readonly Func<bool> _exitForUninstall;
  private readonly CancellationTokenSource _lifetime;
  private IReadOnlyList<WallpaperEngineGalleryItem>? _coverInventory;
  private readonly Queue<string> _coverOrder = new();
  private int _coverChars;
  private long _coverGeneration;
  private const int CoverBudget = 4 * 1024 * 1024; // UTF-16 text, 8 MiB
  private readonly Dictionary<string, string> _covers = new();
  private (string Id, string Data)? _currentCover;
  private bool _busy;

  public WallpaperWorkspace(DreamSkinService service, WallpaperRotation rotation,
    SynchronizationContext dispatcher, CancellationToken lifetime, Action showManager, Action openCodex,
    Action onLogin, Func<bool> canExitForUninstall, Func<bool> exitForUninstall)
  {
    _service = service;
    _rotation = rotation;
    _dispatcher = dispatcher;
    _showManager = showManager;
    _openCodex = openCodex;
    _onLogin = onLogin;
    _canExitForUninstall = canExitForUninstall;
    _exitForUninstall = exitForUninstall;
    _lifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
    _ = ListenAsync(_lifetime.Token, coversOnly: false);
    _ = ListenAsync(_lifetime.Token, coversOnly: true);
    _ = ListenForHintsAsync(_lifetime.Token);
  }

  private async Task ListenForHintsAsync(CancellationToken lifetime)
  {
    while (!lifetime.IsCancellationRequested)
    {
      try
      {
        await using var pipe = new NamedPipeServerStream(HintPipeName, PipeDirection.InOut, 1,
          PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(lifetime).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var prefix = new byte[4];
        await pipe.ReadExactlyAsync(prefix, timeout.Token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is < 1 or > 512) continue;
        var bytes = new byte[length];
        await pipe.ReadExactlyAsync(bytes, timeout.Token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) continue;
        if (root.TryGetProperty("operation", out var operation))
        {
          if (operation.ValueKind != JsonValueKind.String ||
              operation.GetString() is not ("next" or "next-active" or "favorite-next")) continue;
          var target = operation.GetString();
          _dispatcher.Post(_ =>
          {
            if (lifetime.IsCancellationRequested) return;
            if (target == "next-active") _rotation.HintNextActive();
            else _rotation.HintNext(target == "favorite-next");
          }, null);
        }
        else
        {
          if (!root.TryGetProperty("id", out var value) ||
              value.ValueKind is not (JsonValueKind.Null or JsonValueKind.String)) continue;
          var id = value.ValueKind == JsonValueKind.Null ? null : value.GetString();
          if (id?.Length > 64) continue;
          _dispatcher.Post(_ =>
          {
            if (lifetime.IsCancellationRequested) return;
            if (id is null) _rotation.HintNext(null);
            _rotation.HintWallpaper(id);
          }, null);
        }
        await pipe.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
      catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException
          or JsonException or InvalidOperationException or KeyNotFoundException)
      { }
    }
  }

  // A slow shell thumbnail must not occupy the command pipe. This second
  // current-user-only listener accepts only the bounded read operation.
  private async Task ListenAsync(CancellationToken lifetime, bool coversOnly)
  {
    while (!lifetime.IsCancellationRequested)
    {
      try
      {
        await using var pipe = new NamedPipeServerStream(coversOnly ? CoverPipeName : PipeName, PipeDirection.InOut, 1,
          PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(lifetime).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        await ReplyAsync(pipe, coversOnly, timeout.Token).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
      catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
      {
        if (!lifetime.IsCancellationRequested)
          try { await Task.Delay(80, lifetime).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
      }
    }
  }

  private async Task ReplyAsync(NamedPipeServerStream pipe, bool coversOnly, CancellationToken token)
  {
    var prefix = new byte[4];
    await pipe.ReadExactlyAsync(prefix, token).ConfigureAwait(false);
    var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
    if (length is <= 0 or > 50_000) return;
    var request = new byte[length];
    await pipe.ReadExactlyAsync(request, token).ConfigureAwait(false);
    byte[] reply;
    string? operation = null;
    try
    {
      using var document = JsonDocument.Parse(request, new JsonDocumentOptions { MaxDepth = 8 });
      operation = ReadString(document.RootElement, "operation", 20);
      if (coversOnly && operation != "covers") throw new WorkspaceError("此通道仅支持读取封面。");
      if (operation == "exit-for-uninstall")
      {
        await ReplyToExitAsync(pipe, document.RootElement, token).ConfigureAwait(false);
        return;
      }
      var ready = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
      _dispatcher.Post(async _ =>
      {
        try { ready.TrySetResult(await DispatchAsync(document.RootElement, token)); }
        catch (Exception error) { ready.TrySetException(error); }
      }, null);
      // The dispatcher can complete after a cancelled pipe, so its JSON input
      // must outlive the scheduled operation.
      var data = await ready.Task.ConfigureAwait(false);
      reply = data is WorkspaceLibraryReply library ? library.Serialize(Json) :
        JsonSerializer.SerializeToUtf8Bytes(new { success = true, data }, Json);
    }
    catch (Exception error) when (error is not OperationCanceledException)
    {
      var message = error is WorkspaceError ? error.Message : operation switch
      {
        "apply" or "next" or "next-active" or "favorite-next" =>
          "未能确认壁纸已切换。请检查文件仍在原处，或换一张壁纸重试。",
        "clear" => "未能确认壁纸已清除。请查看当前壁纸和轮播状态，再重试。",
        "list" or "refresh" => DreamSkinService.GalleryUnavailable,
        "sort" => "排序未能保存，请刷新后重试。",
        "widget" => "组件未能保存，请确认当前壁纸后重试。",
        "auto" or "favorite-auto" or "favorite-playback" =>
          "未能确认轮播设置已保存。请刷新后查看当前设置，再重试。",
        _ => "壁纸工作区暂时不可用。请刷新重试，或打开 Studio 管理器查看状态。",
      };
      reply = JsonSerializer.SerializeToUtf8Bytes(new { success = false, error = message }, Json);
    }
    if (reply.Length > WorkspaceLibraryReply.MaxBytes) return;
    BinaryPrimitives.WriteInt32LittleEndian(prefix, reply.Length);
    await pipe.WriteAsync(prefix, token).ConfigureAwait(false);
    await pipe.WriteAsync(reply, token).ConfigureAwait(false);
  }

  private async Task ReplyToExitAsync(NamedPipeServerStream pipe, JsonElement request, CancellationToken token)
  {
    var targetPid = request.GetProperty("targetPid").GetInt32();
    var executable = request.GetProperty("executable").GetString();
    var complete = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
    _dispatcher.Post(_ =>
    {
      try
      {
        token.ThrowIfCancellationRequested();
        var accepted = !_busy && targetPid == Environment.ProcessId &&
          string.Equals(executable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) &&
          _canExitForUninstall();
        var reply = JsonSerializer.SerializeToUtf8Bytes(new { success = accepted }, Json);
        var prefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, reply.Length);
        // Keep the UI state fixed until the acknowledgement reaches the pipe.
        pipe.WriteAsync(prefix, token).AsTask().GetAwaiter().GetResult();
        pipe.WriteAsync(reply, token).AsTask().GetAwaiter().GetResult();
        pipe.FlushAsync(token).GetAwaiter().GetResult();
        if (accepted) _exitForUninstall();
        complete.TrySetResult(null);
      }
      catch (Exception error) { complete.TrySetException(error); }
    }, null);
    await complete.Task.ConfigureAwait(false);
  }

  private async Task<object?> DispatchAsync(JsonElement request, CancellationToken token)
  {
    token.ThrowIfCancellationRequested();
    var operation = ReadString(request, "operation", 20);
    if (operation == "windows-login")
    {
      _onLogin();
      return true;
    }
    if (operation == "show" || operation == "open-codex")
    {
      if (operation == "show") _showManager();
      else _openCodex();
      return true;
    }
    if (operation is "list" or "refresh")
    {
      if (operation == "refresh" || _rotation.RecentLibrary is null)
        await _rotation.LoadLibraryAsync(token, refresh: operation == "refresh");
      return await SnapshotAsync(token, includeLibrary: true);
    }
    if (operation == "status") return await SnapshotAsync(token);
    if (operation == "covers") return await LoadCoversAsync(request, token);
    if (_busy) throw new WorkspaceError("正在切换壁纸，请稍候。");
    _busy = true;
    try
    {
      switch (operation)
      {
        case "sort":
          var scope = ReadString(request, "scope", 12) switch
          {
            "library" => GalleryScope.Library,
            "playlist" => GalleryScope.Playlist,
            "favorites" => GalleryScope.Favorites,
            _ => throw new WorkspaceError("未知的壁纸列表。"),
          };
          var sortKey = ReadString(request, "sort", 8);
          var mode = Enum.GetValues<GallerySort>().Single(value => GallerySorting.Key(value) == sortKey);
          _rotation.SetGallerySort(scope, mode);
          break;
        case "apply":
          var id = ReadString(request, "id", 64);
          var item = _rotation.Inventory.FirstOrDefault(entry => entry.Id == id && entry.CanApply)
            ?? throw new WorkspaceError("这张壁纸当前不可播放。");
          if (await _rotation.ApplyAsync(item, token) is null) throw new WorkspaceError("正在准备另一张壁纸。");
          break;
        case "next":
          if (await _rotation.NextAsync(cancellationToken: token) is null) throw new WorkspaceError("选中的列表中没有可切换的壁纸。");
          break;
        case "next-active":
          if (await _rotation.NextAsync(active: true, cancellationToken: token) is null)
            throw new WorkspaceError("没有找到可切换的下一张壁纸。");
          break;
        case "favorite-next":
          if (await _rotation.NextAsync(favorites: true, cancellationToken: token) is null)
            throw new WorkspaceError("收藏中没有其他可切换的壁纸。");
          break;
        case "clear":
          await _rotation.ClearWallpaperAsync(token, onlyIfActive: true);
          break;
        case "select":
          var selected = ReadString(request, "id", 80);
          if (selected.Length != 0 && !_rotation.Lists.Any(entry => entry.Id == selected)) throw new WorkspaceError("列表已移动。");
          _rotation.Select(selected.Length == 0 ? null : selected);
          break;
        case "auto":
          _rotation.SetEnabled(request.GetProperty("enabled").GetBoolean());
          break;
        case "favorite":
          var favoriteId = ReadString(request, "id", 64);
          _rotation.SetFavorite(favoriteId, request.GetProperty("enabled").GetBoolean());
          break;
        case "widget":
          var targetId = ReadString(request, "id", 64);
          var current = _rotation.ResolveCurrent(_service.GetStatus());
          if (current is null || current.Id != targetId || current.ScenePath is null)
            throw new WorkspaceError("当前场景已切换，请重新选择组件。");
          var component = ReadString(request, "key", 24);
          await _service.SetSceneWidgetAsync(current, component,
            component == "reset" ? null : request.GetProperty("enabled").GetBoolean(), token);
          break;
        case "favorite-auto":
          _rotation.SetFavoriteEnabled(request.GetProperty("enabled").GetBoolean());
          break;
        case "playlist-playback":
          if (ReadString(request, "id", 80) != (_rotation.SelectedPlaylist?.Id ?? ""))
            throw new WorkspaceError("播放列表已切换，请重试。");
          _rotation.SetStandardPlayback(request.GetProperty("minutes").GetInt32(), request.GetProperty("shuffle").GetBoolean());
          break;
        case "favorite-playback":
          var interval = request.GetProperty("minutes").GetInt32();
          if (interval is < 1 or > 1440) throw new WorkspaceError("请填写 1 到 1440 分钟的间隔。");
          _rotation.SetFavoritePlayback(interval, request.GetProperty("shuffle").GetBoolean());
          break;
        case "save":
          SavePlaylist(request);
          break;
        case "sync-lists":
          string message;
          try { message = await _rotation.SyncPlaylistsAsync(token); }
          catch (InvalidOperationException error) { throw new WorkspaceError(error.Message); }
          return await SnapshotAsync(token, includeLibrary: true, syncMessage: message);
        case "delete":
          var deleteId = ReadString(request, "id", 80);
          if (_rotation.Lists.FirstOrDefault(entry => entry.Id == deleteId) is { } existing)
            _rotation.RemovePlaylist(existing);
          break;
        default:
          throw new WorkspaceError("未知的壁纸操作。");
      }
      return await SnapshotAsync(token);
    }
    finally { _busy = false; }
  }

  private void SavePlaylist(JsonElement request)
  {
    var name = ReadString(request, "name", 80).Trim();
    var id = ReadString(request, "id", 80);
    var minutes = request.GetProperty("minutes").GetInt32();
    if (name.Length == 0 || minutes is < 1 or > 1440) throw new WorkspaceError("请检查列表名称与间隔。");
    if (id.Length > 0 && id != WallpaperPlaylist.FavoritesId)
    {
      var original = _rotation.Lists.FirstOrDefault(list => list.Id == id);
      if (original is null || (request.TryGetProperty("editVersion", out _) &&
          ReadString(request, "editVersion", 32) != original.EditVersion))
        throw new WorkspaceError("原列表已在别处更改或删除。草稿仍在，可另存为新列表。");
    }
    if (id == WallpaperPlaylist.FavoritesId)
    {
      _rotation.SavePlaylist(_rotation.Favorites with { IntervalMinutes = minutes, Shuffle = request.GetProperty("shuffle").GetBoolean() });
      return;
    }
    var valid = _rotation.Inventory.Where(item => item.CanApply).Select(item => item.Id).ToHashSet();
    var ids = ReadIds(request, 1000).Distinct().ToArray();
    if (ids.Length == 0 || !ids.All(valid.Contains)) throw new WorkspaceError("请至少选择一张可播放的壁纸。");
    _rotation.SavePlaylist(new WallpaperPlaylist(id.Length == 0 ? "local-" + Guid.NewGuid().ToString("N") : id, name, ids,
      minutes, request.GetProperty("shuffle").GetBoolean()));
  }

  private async Task<object> SnapshotAsync(CancellationToken token, bool includeLibrary = false, string? syncMessage = null)
  {
    if (includeLibrary && !ReferenceEquals(_coverInventory, _rotation.Inventory))
    {
      _coverInventory = _rotation.Inventory;
      _coverGeneration++;
      _covers.Clear();
      _coverOrder.Clear();
      _coverChars = 0;
      _currentCover = null;
    }
    var rows = includeLibrary ? _rotation.Inventory.Take(5000).ToArray() : null;
    var (status, nameRanks, typeRanks) = await Task.Run(() => (
      _service.GetStatus(),
      rows is null ? null : GallerySorting.Ranks(rows, item => item.Title, token),
      rows is null ? null : GallerySorting.Ranks(rows, item => item.TypeLabel, token)), token);
    token.ThrowIfCancellationRequested();
    var active = _rotation.ResolveCurrent(status);
    _rotation.RecoverSceneIfNeeded(status, active);
    SceneWidgetOption[] widgets = [];
    try { widgets = await _service.GetSceneWidgetsAsync(active, token); }
    catch (Exception error) when (!token.IsCancellationRequested && error is IOException or InvalidDataException
      or JsonException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException
      or System.ComponentModel.Win32Exception) { /* Keep the rest of the workspace usable. */ }
    var mode = active?.ApplyMode;
    var labels = rows?.Select(item => item.Title).ToArray();
    var added = rows?.Select(item => _rotation.TryGetAddedAt(item.Id)).ToArray();
    var snapshot = new
    {
      current = new
      {
        id = active?.Id,
        appearanceIdentity = status.AppearanceIdentity,
        widgets,
        title = status.ActiveTheme,
        type = active?.TypeLabel,
        mode,
        cover = active?.PreviewPath is not null || active?.ScenePath is not null || active?.PosterPath is not null || active is { Type: "video" or "picture", ApplyPath: not null },
        canFavorite = active?.CanApply == true,
        favorite = _rotation.IsFavorite(active?.Id)
      },
      favoriteListId = WallpaperPlaylist.FavoritesId,
      favoritePlaylist = _rotation.Favorites,
      favoriteRotating = _rotation.FavoriteEnabled,
      lists = _rotation.Lists.Select(list => new
      {
        list.Id, list.Name, list.WallpaperIds, list.IntervalMinutes, list.Shuffle, list.EditVersion,
      }).ToArray(),
      syncMessage,
      selected = _rotation.SelectedPlaylist?.Id,
      rotating = _rotation.StandardEnabled,
      standardMinutes = _rotation.StandardMinutes,
      standardShuffle = _rotation.StandardShuffle,
      orders = new
      {
        library = GallerySorting.Key(_rotation.GallerySort),
        playlist = GallerySorting.Key(_rotation.SortFor(GalleryScope.Playlist)),
        favorites = GallerySorting.Key(_rotation.SortFor(GalleryScope.Favorites)),
      },
      nameRanks,
      typeRanks,
      canRotateStandard = _rotation.CanRotateStandard,
      // Enumerate the response-local labels during serialization so a large
      // list can be encoded again without repeating the requested operation.
      items = rows?.Select((item, i) => new
      {
        item.Id,
        title = labels![i],
        item.Type,
        item.Source,
        item.Rating,
        addedAt = added![i],
        item.CanApply,
        cover = item.PreviewPath is not null || item.ScenePath is not null || item.PosterPath is not null,
        live = item.ScenePath is not null,
        item.ApplyMode
      }),
    };
    return labels is null ? snapshot : new WorkspaceLibraryReply(snapshot, labels);
  }

  private async Task<object> LoadCoversAsync(JsonElement request, CancellationToken token)
  {
    var result = new Dictionary<string, string>();
    var generation = _coverGeneration;
    var ids = ReadIds(request, 10).Distinct().ToArray();
    var progressive = request.TryGetProperty("progressive", out var streaming) && streaming.ValueKind == JsonValueKind.True;
    var compose = progressive && ids.Length == 1 && request.TryGetProperty("compose", out var deferred) &&
      deferred.ValueKind == JsonValueKind.True;
    var waiting = new List<string>();
    var currentId = request.TryGetProperty("currentId", out _) ? ReadString(request, "currentId", 64) : null;
    var status = currentId is not null && ids.Contains(currentId) ? await Task.Run(_service.GetStatus, token) : null;
    var active = status is not null ? _rotation.ResolveCurrent(status) : null;
    foreach (var id in ids)
    {
      token.ThrowIfCancellationRequested();
      if (generation != _coverGeneration) return new Dictionary<string, string>();
      if (active is not null && active.Id == id && id == currentId)
      {
        if (_currentCover is not { } cached || cached.Id != id)
        {
          cached = (id, await Task.Run(() =>
            LoadCurrentCover(active, status is not null ? _service.GetActivePreviewImage(status) : null), token));
          if (generation != _coverGeneration) return new Dictionary<string, string>();
          _currentCover = cached;
        }
        if (cached.Data.Length > 0) result[id] = cached.Data;
        continue;
      }
      var item = _rotation.Inventory.FirstOrDefault(entry => entry.Id == id &&
        (entry.PreviewPath is not null || entry.ScenePath is not null || entry.PosterPath is not null));
      if (item is null) continue;
      if (!_covers.TryGetValue(id, out var data))
      {
        var still = await Task.Run(() =>
        {
          using var cover = WallpaperEngineDialog.LoadCover(item, new Size(320, 180), _service);
          return (Pending: item.ScenePath is not null && (cover is null || cover.Tag is GalleryImageKind.Pending),
            Data: EncodeCover(cover));
        }, token);
        if (generation != _coverGeneration) return new Dictionary<string, string>();
        data = still.Data;
        if (still.Pending)
        {
          // Send ordinary thumbnails first. An expensive scene is fetched
          // separately if it is still visible after scrolling settles.
          if (progressive && !compose) { waiting.Add(id); continue; }
          if (!compose) { if (data.Length > 0) result[id] = data; continue; }
          using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
          timeout.CancelAfter(TimeSpan.FromSeconds(14));
          try
          {
            var frame = await _service.ReadGalleryStillAsync(item, timeout.Token);
            if (frame is not null)
            {
              data = await Task.Run(() =>
              {
                using var cover = StudioGallery.ThumbnailFromSource(frame, new Size(320, 180));
                return EncodeCover(cover);
              }, token);
            }
          }
          catch (Exception) when (!token.IsCancellationRequested)
          {
            // A live preview may currently own the renderer. Keep the rest
            // of the gallery responsive and allow the next visit to retry.
            if (data.Length > 0) result[id] = data;
            continue;
          }
        }
        if (generation != _coverGeneration) return new Dictionary<string, string>();
        // An older manager client can simultaneously request this ID on the command pipe.
        if (_covers.TryGetValue(id, out var alreadyLoaded))
        {
          if (alreadyLoaded.Length > 0) result[id] = alreadyLoaded;
          continue;
        }
        while (_coverOrder.Count > 0 && (_covers.Count >= 256 || _coverChars + data.Length > CoverBudget))
        {
          if (_covers.Remove(_coverOrder.Dequeue(), out var old)) _coverChars -= old.Length;
        }
        _covers.Add(id, data);
        _coverOrder.Enqueue(id);
        _coverChars += data.Length;
      }
      if (data.Length > 0) result[id] = data;
    }
    if (waiting.Count > 0) result["$waiting"] = string.Join(",", waiting);
    return result;
  }

  private static string LoadCurrentCover(WallpaperEngineGalleryItem item, string? appliedImage)
  {
    var video = item is { Type: "video", ApplyPath: { } path } && WallpaperCatalog.GetKind(path) == WallpaperKind.Video
      ? WallpaperEngineReferenceCatalog.GetGalleryFile(item, path, WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes)
      : null;
    var preview = item.PreviewPath is { } cover
      ? WallpaperEngineReferenceCatalog.GetGalleryFile(item, cover, WallpaperCatalog.GetKind(cover) == WallpaperKind.Video
        ? 128 * 1024 * 1024 : 10 * 1024 * 1024)
      : null;
    foreach (var source in new[] { video, appliedImage, preview }.Distinct())
    {
      if (source is null) continue;
      using var image = WallpaperEngineDialog.LoadCover(source, new Size(320, 180), preserveAspect: true);
      var data = EncodeCover(image);
      if (data.Length > 0) return data;
    }
    return "";
  }

  private static string EncodeCover(Bitmap? cover)
  {
    if (cover is null) return "";
    using var bytes = new MemoryStream();
    cover.Save(bytes, ImageFormat.Jpeg);
    if (bytes.Length <= 44_000) return "data:image/jpeg;base64," + Convert.ToBase64String(bytes.GetBuffer(), 0, (int)bytes.Length);
    if (cover.Width <= 192 && cover.Height <= 128) return "";
    using var small = StudioGallery.FitCover(cover, new Size(192, 128));
    return EncodeCover(small);
  }

  private static string ReadString(JsonElement document, string key, int max)
  {
    var value = document.GetProperty(key).GetString();
    return value is not null && value.Length <= max ? value : throw new WorkspaceError("壁纸请求无效。");
  }

  private static IEnumerable<string> ReadIds(JsonElement request, int limit)
  {
    var values = request.GetProperty("ids");
    if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > limit) throw new WorkspaceError("壁纸数量超出限制。");
    return values.EnumerateArray().Select(value => value.GetString() ?? "").Where(value => value.Length is > 0 and <= 64);
  }

  public void Dispose()
  {
    _lifetime.Cancel();
    _lifetime.Dispose();
  }

  private sealed class WorkspaceError(string message) : Exception(message);
}
