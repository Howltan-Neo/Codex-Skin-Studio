using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed class DreamSkinService : IDisposable
{
  private readonly RuntimeProvisioner _runtime;
  private readonly PowerShellRunner _runner;
  private readonly SemaphoreSlim _wallpaperChange = new(1, 1);
  private SceneStreamHost? _sceneStream;
  private SceneStreamHost? _pendingSceneStream;
  private StudioSceneHost? _studioScene;
  private readonly object _preloadLock = new();
  private PreloadedScene? _preload;
  private WallpaperEngineGalleryItem? _preloadRequested;
  private int _preloadGeneration;
  private bool _disposed;

  private sealed class PreloadedScene
  {
    public required WallpaperEngineGalleryItem Item { get; init; }
    public required string Path { get; init; }
    public required long Length { get; init; }
    public required DateTime Modified { get; init; }
    public StudioSceneHost? Host { get; init; }
    public CancellationTokenSource Cancellation { get; } = new();
    public TaskCompletionSource Commit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready { get; set; } = Task.CompletedTask;
    public Task<ProcessResult>? Command { get; set; }
  }

  public DreamSkinService(RuntimeProvisioner runtime)
  {
    _runtime = runtime;
    _runner = new PowerShellRunner(runtime);
  }

  public async Task StartAsync(CancellationToken cancellationToken = default)
  {
    var result = await _runner.RunScriptAsync(
      _runtime.StartScript,
      Array.Empty<string>(),
      cancellationToken,
      captureOutput: true,
      timeoutMilliseconds: PowerShellRunner.StartTimeoutMilliseconds);
    result.ThrowIfFailed("启动 Codex 动态壁纸");
  }

  public (bool Paused, bool Focused) GetPlaybackPreferences()
  {
    try
    {
      using var file = File.OpenRead(Path.Combine(_runtime.StateRoot, "studio-appearance.json"));
      if (file.Length > 1024) return default;
      using var document = JsonDocument.Parse(file);
      var settings = document.RootElement;
      if (settings.ValueKind != JsonValueKind.Object || !settings.TryGetProperty("version", out var version) ||
          version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1)
      {
        return default;
      }
      return (settings.TryGetProperty("paused", out var paused) && paused.ValueKind == JsonValueKind.True,
        settings.TryGetProperty("focused", out var focused) && focused.ValueKind == JsonValueKind.True);
    }
    catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
    {
      return default;
    }
  }

  public async Task SetPlaybackAsync(string action, CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(
      new[] { "-Action", "StudioPlayback", "-PlaybackAction", action }, cancellationToken);
    result.ThrowIfFailed("更新外观播放设置");
  }

  public Dictionary<string, int> ReadStudioSettings()
  {
    var framing = GetActiveWallpaperFraming();
    var values = new Dictionary<string, int>(StringComparer.Ordinal)
    {
      ["set-fit"] = framing.Mode == "contain" ? 1 : 0,
      ["set-zoom"] = (int)Math.Round(framing.Zoom * 100),
      ["set-x"] = (int)Math.Round(framing.X * 100),
      ["set-y"] = (int)Math.Round(framing.Y * 100),
    };
    try
    {
      var file = new FileInfo(Path.Combine(_runtime.StateRoot, "studio-appearance.json"));
      if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length > 1024) return values;
      using var document = JsonDocument.Parse(File.ReadAllText(file.FullName));
      var root = document.RootElement;
      if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var v) || v != 1) return values;
      void Read(JsonElement source, string property, string action)
      {
        if (!source.TryGetProperty(property, out var value)) return;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) values[action] = value.GetBoolean() ? 1 : 0;
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) values[action] = n;
      }
      Read(root, "paused", "paused");
      Read(root, "focused", "focused");
      Read(root, "paletteMode", "palette-mode");
      Read(root, "sceneFps", "scene-fps");
      Read(root, "panelScale", "set-panel-scale");
      if (root.TryGetProperty("glass", out var glass) && glass.ValueKind == JsonValueKind.Object)
        foreach (var field in new[] { "enabled", "blur", "gloss", "sidebar", "titlebar" }) Read(glass, field, "glass-" + field);
      if (root.TryGetProperty("effects", out var effects) && effects.ValueKind == JsonValueKind.Object)
        foreach (var field in new[] { "blur", "brightness", "contrast", "saturation", "dim", "flip" }) Read(effects, field, "effect-" + field);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
    {
      // During replacement or recovery, keep the current wallpaper framing and use appearance defaults.
    }
    return values;
  }

  public async Task SetStudioSettingAsync(string kind, int value, CancellationToken cancellationToken)
  {
    var launch = new ProcessStartInfo(_runtime.NodePath) { UseShellExecute = false, CreateNoWindow = true };
    launch.ArgumentList.Add(Path.Combine(_runtime.ScriptsRoot, "studio-session.mjs"));
    launch.ArgumentList.Add("setting");
    launch.ArgumentList.Add(Path.Combine(_runtime.StateRoot, "paused"));
    launch.ArgumentList.Add(kind);
    launch.ArgumentList.Add(value.ToString(CultureInfo.InvariantCulture));
    using var process = Process.Start(launch) ?? throw new IOException("无法打开播放设置服务。");
    await process.WaitForExitAsync(cancellationToken);
    if (process.ExitCode != 0) throw new IOException("无法保存播放设置。");
  }

  public async Task ExitManagedSessionAsync(CancellationToken cancellationToken)
  {
    var result = await _runner.RunScriptAsync(_runtime.RestoreScript,
      new[] { "-ExitManagedSession", "-ForceRestart" }, cancellationToken,
      timeoutMilliseconds: PowerShellRunner.RestoreTimeoutMilliseconds);
    result.ThrowIfFailed("退出受管会话");
    await StopSceneStreamAsync();
  }

  public Task ApplyWallpaperAsync(string path, CancellationToken cancellationToken = default) =>
    ApplyWallpaperCoreAsync(path, null, cancellationToken);

  public Task ApplyWallpaperAsync(string path, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplyWallpaperCoreAsync(path, framing, cancellationToken);

  public Task ClearWallpaperAsync(CancellationToken cancellationToken) =>
    ApplyWallpaperCoreAsync(Path.Combine(_runtime.PayloadRoot, "assets", "blank.png"), null,
      cancellationToken, displayName: "无壁纸");

  private async Task ApplyWallpaperCoreAsync(
    string path, WallpaperFraming? framing, CancellationToken cancellationToken, string? framingSourcePath = null,
    string? displayName = null)
  {
    if (!File.Exists(path) || !WallpaperCatalog.IsSupported(path))
    {
      throw new InvalidOperationException("请选择有效的 PNG、JPEG、WebP、MP4 或 WebM 文件。");
    }

    await RunWallpaperChangeAsync(async () =>
    {
      var arguments = new List<string> { "-Action", "SetWallpaper", "-Path", path };
      if (!string.IsNullOrWhiteSpace(displayName)) arguments.AddRange(new[] { "-Name", displayName });
      if (framingSourcePath is not null)
      {
        arguments.AddRange(new[] { "-FramingSourcePath", framingSourcePath });
      }
      var result = await ApplyNonSceneCommandAsync(
        WithFraming(arguments, framing), "切换壁纸", cancellationToken);
      if (!GetStatus().WatcherRunning)
      {
        await StartAsync(cancellationToken);
      }
      return result;
    }, cancellationToken);
  }

  public async Task<IReadOnlyList<WallpaperEngineItem>> ListWallpaperEngineAsync(
    CancellationToken cancellationToken = default)
  {
    var result = await RunManagerCommandAsync(
      new[] { "-Action", "ListWallpaperEngine" },
      cancellationToken);
    result.ThrowIfFailed("读取 Wallpaper Engine 本地壁纸");
    using var response = JsonDocument.Parse(result.StandardOutput);
    if (!response.RootElement.TryGetProperty("items", out var items) ||
        items.ValueKind != JsonValueKind.Array)
    {
      throw new InvalidOperationException("Wallpaper Engine 壁纸列表响应无效。");
    }
    return items.EnumerateArray().Select(ParseWallpaperEngineItem).ToArray();
  }

  internal const string GalleryUnavailable = "无法读取 Wallpaper Engine 壁纸库。请确认 Steam 库可读且壁纸已下载，再点刷新。也可使用本地壁纸。";

  public async Task<WallpaperEngineLibrary> ListWallpaperEngineGalleryAsync(CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "ListStudioGallery" }, cancellationToken);
    if (result.ExitCode != 0)
    {
      throw new InvalidOperationException(GalleryUnavailable);
    }
    return JsonSerializer.Deserialize<WallpaperEngineLibrary>(result.StandardOutput,
      new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
      ?? new WallpaperEngineLibrary([], []);
  }

  public void PreloadGalleryWallpaper(WallpaperEngineGalleryItem? item)
  {
    lock (_preloadLock)
    {
      if (_disposed) return;
      if (item == _preloadRequested) return;
      _preloadRequested = item;
      var generation = ++_preloadGeneration;
      var previous = _preload;
      _preload = null;
      if (previous is not null) DiscardPreload(previous);
      if (item is null) return;
      // Resolve the path on a worker so interacting with the gallery is never
      // held up by a slow workshop disk or scene package.
      _ = Task.Run(() =>
      {
        try { BeginPreload(item, generation); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
          lock (_preloadLock)
            if (generation == _preloadGeneration && _preload is null) _preloadRequested = null;
        }
      });
    }
  }

  private void BeginPreload(WallpaperEngineGalleryItem item, int generation)
  {
    var scene = item.ScenePath is not null &&
      File.Exists(Path.Combine(_runtime.StudioSceneRoot, "webwallgl.global.min.js"));
    var maxBytes = item.ApplyMode == "reference" ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes
      : scene || item.ApplyMode == "video" ? 128 * 1024 * 1024 : 10 * 1024 * 1024;
    var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, scene ? item.ScenePath : item.ApplyPath, maxBytes);
    if (path is null || (!scene && item.ApplyMode == "preview" &&
        Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase)))
    {
      lock (_preloadLock) if (generation == _preloadGeneration) _preloadRequested = null;
      return;
    }
    var file = new FileInfo(path);
    if (!file.Exists)
    {
      lock (_preloadLock) if (generation == _preloadGeneration) _preloadRequested = null;
      return;
    }
    var candidate = new PreloadedScene
    {
      Item = item, Path = path, Length = file.Length, Modified = file.LastWriteTimeUtc,
      Host = scene ? new StudioSceneHost(_runtime) : null,
    };
    lock (_preloadLock)
    {
      if (_disposed || generation != _preloadGeneration || _preload is not null)
      {
        candidate.Cancellation.Dispose();
        candidate.Host?.Dispose();
        return;
      }
      _preload = candidate;
      candidate.Ready = Task.Run(async () =>
      {
        var preparation = candidate.Host?.StartAsync(path, candidate.Cancellation.Token) ?? Task.CompletedTask;
        var action = item.ApplyMode == "reference" && !scene ? "UseWallpaperEngine" : "SetWallpaper";
        var args = new List<string> { "-Action", action, "-Path", candidate.Host?.FirstFrame ?? path };
        if (scene) args.AddRange(new[] { "-FramingSourcePath", path });
        if (action == "SetWallpaper") args.AddRange(new[] { "-Name", item.Title });
        args.Add("-WaitForSceneReady");
        var video = item.ApplyMode is "reference" or "video";
        candidate.Command = _runner.RunScriptAsync(_runtime.ManagerCommandScript, args,
          candidate.Cancellation.Token, readyToCommit: candidate.Commit.Task,
          readyForPreflight: preparation, waitIndefinitelyForCommit: true,
          preflightMarker: video && !scene ? "studio-media-preflight" : "studio-scene-preflight");
        await preparation;
      });
    }
    _ = ObservePreloadAsync(candidate);
  }

  private async Task ObservePreloadAsync(PreloadedScene candidate)
  {
    try
    {
      await candidate.Ready;
      if (candidate.Command is not null)
      {
        var result = await candidate.Command;
        result.ThrowIfFailed("准备壁纸");
      }
    }
    catch
    {
      lock (_preloadLock)
      {
        if (!ReferenceEquals(_preload, candidate)) return;
        _preload = null;
        _preloadRequested = null;
      }
      DiscardPreload(candidate);
    }
  }

  private static void DiscardPreload(PreloadedScene candidate)
  {
    candidate.Cancellation.Cancel();
    _ = Task.Run(async () =>
    {
      try { await candidate.Ready; } catch { }
      if (candidate.Command is not null) try { await candidate.Command; } catch { }
      candidate.Host?.Dispose();
      candidate.Cancellation.Dispose();
    });
  }

  private PreloadedScene? TakePreloadedScene(WallpaperEngineGalleryItem item, string path)
  {
    lock (_preloadLock)
    {
      var candidate = _preload;
      _preload = null;
      _preloadRequested = null;
      ++_preloadGeneration;
      if (candidate is null) return null;
      try
      {
        var source = new FileInfo(path);
        if (candidate.Item == item && candidate.Path.Equals(path, StringComparison.OrdinalIgnoreCase) &&
            source.Exists && source.Length == candidate.Length && source.LastWriteTimeUtc == candidate.Modified)
          return candidate;
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
      DiscardPreload(candidate);
      return null;
    }
  }

  private async Task<bool> TryApplyPreloadedMediaAsync(
    WallpaperEngineGalleryItem item, string path, CancellationToken cancellationToken)
  {
    var warm = TakePreloadedScene(item, path);
    if (warm is null) return false;
    var committed = false;
    try
    {
      await warm.Ready.WaitAsync(cancellationToken);
      var source = new FileInfo(path);
      if (warm.Host is not null || warm.Command is null || warm.Command.IsCompleted ||
          !source.Exists || source.Length != warm.Length || source.LastWriteTimeUtc != warm.Modified)
        return false;
      return await RunWallpaperChangeAsync(async () =>
      {
        using var registration = cancellationToken.Register(warm.Cancellation.Cancel);
        cancellationToken.ThrowIfCancellationRequested();
        source.Refresh();
        if (!source.Exists || source.Length != warm.Length || source.LastWriteTimeUtc != warm.Modified ||
            WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath,
              item.ApplyMode == "reference" ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes :
              item.ApplyMode == "video" ? 128 * 1024 * 1024 : 10 * 1024 * 1024) is null)
          return false;
        committed = true;
        warm.Commit.TrySetResult();
        var result = await warm.Command;
        result.ThrowIfFailed("切换壁纸");
        await StopSceneStreamAsync();
        if (!GetStatus().WatcherRunning) await StartAsync(cancellationToken);
        return true;
      }, cancellationToken);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
    catch when (!committed) { return false; }
    finally
    {
      if (!committed) DiscardPreload(warm);
      else warm.Cancellation.Dispose();
    }
  }

  public async Task<string> ApplyGalleryWallpaperAsync(WallpaperEngineGalleryItem item, CancellationToken cancellationToken)
  {
    var scenePath = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, 128 * 1024 * 1024);
    if (scenePath is not null && File.Exists(Path.Combine(_runtime.StudioSceneRoot, "webwallgl.global.min.js")))
    {
      var applied = await RunWallpaperChangeAsync(async () =>
      {
        var warm = TakePreloadedScene(item, scenePath);
        if (warm is not null)
        {
          try
          {
            await warm.Ready.WaitAsync(cancellationToken);
            var source = new FileInfo(scenePath);
            if (warm.Host?.IsReady != true || warm.Command is null || warm.Command.IsCompleted ||
                !source.Exists || source.Length != warm.Length || source.LastWriteTimeUtc != warm.Modified)
              throw new InvalidOperationException("预加载场景已失效。");
          }
          catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
          {
            DiscardPreload(warm);
            throw;
          }
          catch
          {
            DiscardPreload(warm);
            warm = null;
          }
        }
        var candidate = warm?.Host ?? new StudioSceneHost(_runtime);
        var kept = false;
        try
        {
          using var cancelWarm = cancellationToken.Register(() => warm?.Cancellation.Cancel());
          var preparation = warm?.Ready ?? candidate.StartAsync(scenePath, cancellationToken);
          var command = warm?.Command;
          if (warm is null) command = _runner.RunScriptAsync(_runtime.ManagerCommandScript, new[] {
            "-Action", "SetWallpaper", "-Path", candidate.FirstFrame, "-FramingSourcePath", scenePath,
            "-Name", item.Title, "-WaitForSceneReady", "-PrepareGeneratedPoster",
          }, cancellationToken, readyToCommit: preparation);
          try { await preparation; }
          catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
          {
            if (command is not null) try { await command; } catch { }
            if (item.ApplyPath is null) throw;
            return false;
          }
          catch
          {
            if (command is not null) try { await command; } catch { }
            throw;
          }
          if (warm is not null)
          {
            command = warm.Command;
            if (!candidate.IsReady) throw new InvalidOperationException("预加载场景已结束。");
            warm.Commit.TrySetResult();
          }
          var result = await (command ?? throw new InvalidOperationException("场景应用服务不可用。"));
          result.ThrowIfFailed("应用实时场景首帧");
          candidate.Publish();
          await StopSceneStreamAsync();
          _studioScene = candidate;
          kept = true;
          if (!GetStatus().WatcherRunning) await StartAsync(cancellationToken);
          return true;
        }
        finally
        {
          if (!kept && warm is not null) DiscardPreload(warm);
          else
          {
            if (!kept) candidate.Dispose();
            warm?.Cancellation.Dispose();
          }
        }
      }, cancellationToken);
      if (applied) return "scene-live";
    }
    var sizeLimit = item.ApplyMode switch
    {
      "reference" => WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes,
      "video" => 128 * 1024 * 1024,
      _ => 10 * 1024 * 1024,
    };
    var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath, sizeLimit)
      ?? throw new InvalidOperationException("壁纸文件已移动或不可用。请刷新壁纸库。");
    if (await TryApplyPreloadedMediaAsync(item, path, cancellationToken))
      return item.ApplyMode ?? "image";
    if (item.ApplyMode == "reference")
    {
      await ApplyWallpaperEngineAsync(path, cancellationToken);
    }
    else if (item.ApplyMode == "preview" && Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
    {
      var temporary = Directory.CreateTempSubdirectory("codex-studio-preview-");
      var still = Path.Combine(temporary.FullName, "preview.png");
      try
      {
        await Task.Run(() => SaveGifPreviewFrame(path, still), cancellationToken);
        await ApplyWallpaperCoreAsync(still, null, cancellationToken, path, item.Title);
      }
      finally
      {
        try
        {
          File.Delete(still);
          temporary.Delete();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
      }
    }
    else
    {
      await ApplyWallpaperCoreAsync(path, null, cancellationToken, displayName: item.Title);
    }
    return item.ApplyMode ?? "image";
  }

  internal static void SaveGifPreviewFrame(string source, string destination)
  {
    using var file = File.OpenRead(source);
    Span<byte> header = stackalloc byte[10];
    if (file.Length < header.Length || file.Length > 10 * 1024 * 1024)
      throw new InvalidDataException("GIF 预览大小无效。");
    file.ReadExactly(header);
    var width = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
    var height = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
    if ((!header[..6].SequenceEqual("GIF87a"u8) && !header[..6].SequenceEqual("GIF89a"u8)) ||
        width is 0 or > 4096 || height is 0 or > 4096 || width * height > 12_000_000)
      throw new InvalidDataException("GIF 预览格式或尺寸无效。");
    file.Position = 0;
    using var sourceImage = Image.FromStream(file, useEmbeddedColorManagement: false, validateImageData: true);
    using var frame = new Bitmap(sourceImage);
    frame.Save(destination, System.Drawing.Imaging.ImageFormat.Png);
  }

  public Task<SavedTheme> ApplyWallpaperEngineAsync(string mediaPath, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineCoreAsync(mediaPath, null, cancellationToken);

  public Task<SavedTheme> ApplyWallpaperEngineAsync(
    string mediaPath, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineCoreAsync(mediaPath, framing, cancellationToken);

  private async Task<SavedTheme> ApplyWallpaperEngineCoreAsync(
    string mediaPath, WallpaperFraming? framing, CancellationToken cancellationToken)
  {
    if (string.IsNullOrWhiteSpace(mediaPath))
    {
      throw new ArgumentException("Wallpaper Engine 媒体路径不能为空。", nameof(mediaPath));
    }
    return await RunWallpaperChangeAsync(async () =>
    {
      const string operation = "应用 Wallpaper Engine 本地壁纸";
      ProcessResult result;
      if (string.Equals(Path.GetFileName(mediaPath), "scene.pkg", StringComparison.OrdinalIgnoreCase))
      {
        result = await ApplyNonSceneCommandAsync(
          WithFraming(new[] { "-Action", "UseScenePreview", "-Path", mediaPath }, framing),
          "应用 Wallpaper Engine 场景预览", cancellationToken);
      }
      else
      {
        result = await ApplyNonSceneCommandAsync(
          WithFraming(new[] { "-Action", "UseWallpaperEngine", "-Path", mediaPath }, framing), operation, cancellationToken);
      }
      var theme = ParseThemeResult(result.StandardOutput);
      if (!GetStatus().WatcherRunning)
      {
        await StartAsync(cancellationToken);
      }
      return theme;
    }, cancellationToken);
  }

  // Falls back to the scene's static preview image after the live stream path
  // failed; keeps the desktop usable instead of leaving a dead stream theme.
  public Task ApplyWallpaperEngineSceneFallbackAsync(
    string mediaPath, Exception origin, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineSceneFallbackCoreAsync(mediaPath, origin, null, cancellationToken);

  public Task ApplyWallpaperEngineSceneFallbackAsync(
    string mediaPath, Exception origin, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineSceneFallbackCoreAsync(mediaPath, origin, framing, cancellationToken);

  private Task ApplyWallpaperEngineSceneFallbackCoreAsync(
    string mediaPath, Exception origin, WallpaperFraming? framing, CancellationToken cancellationToken)
  {
    var previewPath = FindWallpaperEngineScenePreview(mediaPath)
      ?? throw new InvalidOperationException($"{origin.Message}；也未找到可回退的静态预览图。", origin);
    return ApplyWallpaperCoreAsync(previewPath, framing, cancellationToken, mediaPath);
  }

  public Task<Bitmap> CaptureScenePreviewAsync(string scenePath, CancellationToken cancellationToken) =>
    ScenePreview.CaptureAsync(_runtime.StateRoot, scenePath, _sceneStream, cancellationToken);

  private static string? FindWallpaperEngineScenePreview(string mediaPath)
  {
    var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(mediaPath));
    if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
    {
      return null;
    }
    var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      ".jpg", ".jpeg", ".png", ".webp",
    };
    try
    {
      return Directory
        .EnumerateFiles(projectDirectory, "preview.*", SearchOption.TopDirectoryOnly)
        .FirstOrDefault(path => extensions.Contains(Path.GetExtension(path)));
    }
    catch (IOException)
    {
      return null;
    }
    catch (UnauthorizedAccessException)
    {
      return null;
    }
  }

  public async Task<IReadOnlyList<SavedTheme>> ListSavedThemesAsync(
    CancellationToken cancellationToken = default)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "ListThemes" }, cancellationToken);
    result.ThrowIfFailed("读取 DreamSkin主题");
    using var response = JsonDocument.Parse(result.StandardOutput);
    if (!response.RootElement.TryGetProperty("themes", out var themes) ||
        themes.ValueKind != JsonValueKind.Array)
    {
      throw new InvalidOperationException("主题列表响应无效。");
    }
    return themes.EnumerateArray().Select(ParseSavedTheme).ToArray();
  }

  public async Task<SavedTheme> SaveCurrentThemeAsync(
    string name,
    CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      throw new ArgumentException("主题名称不能为空。", nameof(name));
    }
    return await RunWallpaperChangeAsync(async () =>
    {
      var result = await RunManagerCommandAsync(
        new[] { "-Action", "SaveTheme", "-Name", name.Trim() }, cancellationToken);
      result.ThrowIfFailed("保存当前主题");
      return ParseThemeResult(result.StandardOutput);
    }, cancellationToken);
  }

  public Task<SavedTheme> ApplySavedThemeAsync(string themeId, CancellationToken cancellationToken = default) =>
    ApplySavedThemeCoreAsync(themeId, null, cancellationToken);

  public Task<SavedTheme> ApplySavedThemeAsync(
    string themeId, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplySavedThemeCoreAsync(themeId, framing, cancellationToken);

  private async Task<SavedTheme> ApplySavedThemeCoreAsync(
    string themeId, WallpaperFraming? framing, CancellationToken cancellationToken)
  {
    if (string.IsNullOrWhiteSpace(themeId))
    {
      throw new ArgumentException("主题标识不能为空。", nameof(themeId));
    }
    return await RunWallpaperChangeAsync(async () =>
    {
      const string operation = "应用 DreamSkin主题";
      var selection = new[] { "-ThemeId", themeId };
      var scenePath = await ResolveScenePathAsync(selection, cancellationToken);
      var arguments = WithFraming(new[] { "-Action", "UseTheme", "-ThemeId", themeId }, framing);
      var result = scenePath is null
        ? await ApplyNonSceneCommandAsync(arguments, operation, cancellationToken)
        : await ApplySceneStreamAsync(scenePath, arguments, operation, cancellationToken);
      var theme = ParseThemeResult(result.StandardOutput);
      if (!GetStatus().WatcherRunning)
      {
        await StartAsync(cancellationToken);
      }
      return theme;
    }, cancellationToken);
  }

  public Task<WallpaperFraming> GetWallpaperFramingAsync(string path, CancellationToken cancellationToken = default) =>
    Task.Run(() => ReadMediaFraming(path, cancellationToken), cancellationToken);

  private WallpaperFraming ReadMediaFraming(string mediaPath, CancellationToken token)
  {
    var identity = WallpaperRotation.MediaIdentity(mediaPath).ToLowerInvariant();
    // The active entry is the last committed value, including after an interrupted archive write.
    using var active = ReadFramingFile(Path.Combine(_runtime.StateRoot, "active-theme", "theme.json"), 1024 * 1024, optionalActive: true);
    if (active?.RootElement is { ValueKind: JsonValueKind.Object } theme)
    {
      var version = WallpaperFraming.Property(theme, "schemaVersion");
      var image = WallpaperFraming.Property(theme, "image");
      var id = WallpaperFraming.Property(theme, "wallpaperFramingIdentity");
      if (version.ValueKind == JsonValueKind.Number && version.TryGetDouble(out var number) && number == 1 &&
          image.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(image.GetString()) &&
          id.ValueKind == JsonValueKind.String && id.GetString() == identity)
        return WallpaperFraming.ReadPreference(WallpaperFraming.Property(theme, "wallpaperFraming")) ?? WallpaperFraming.Default;
    }

    token.ThrowIfCancellationRequested();
    using var archived = ReadFramingFile(Path.Combine(_runtime.StateRoot, "wallpaper-framing", identity + ".json"), 1024);
    return archived is null ? WallpaperFraming.Default : WallpaperFraming.ReadPreference(archived.RootElement) ?? WallpaperFraming.Default;
  }

  private static JsonDocument? ReadFramingFile(string path, int limit, bool optionalActive = false)
  {
    try
    {
      if (!WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(path)!, path, file: true))
        throw new InvalidDataException("取景文件路径包含重解析点或不是常规文件。");
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
      if (stream.Length is 0 || stream.Length > limit) return null;
      var bytes = new byte[(int)stream.Length];
      stream.ReadExactly(bytes);
      var offset = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
      return JsonDocument.Parse(bytes.AsMemory(offset));
    }
    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException)
    {
      return null;
    }
    catch (Exception error) when (optionalActive && error is (IOException or UnauthorizedAccessException or InvalidDataException))
    {
      return null;
    }
  }

  public Task<WallpaperFraming> GetSavedThemeFramingAsync(string themeId, CancellationToken cancellationToken = default) =>
    GetWallpaperFramingCoreAsync(new[] { "-ThemeId", themeId }, cancellationToken);

  public WallpaperFraming GetActiveWallpaperFraming()
  {
    try
    {
      var path = Path.Combine(_runtime.StateRoot, "active-theme", "theme.json");
      using var theme = JsonDocument.Parse(File.ReadAllText(path));
      return WallpaperFraming.Read(theme.RootElement);
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
    {
      return WallpaperFraming.Default;
    }
  }

  private async Task<WallpaperFraming> GetWallpaperFramingCoreAsync(
    string[] selection, CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "GetFraming" }.Concat(selection), cancellationToken);
    result.ThrowIfFailed("读取画面设置");
    using var response = JsonDocument.Parse(result.StandardOutput);
    return WallpaperFraming.Read(response.RootElement);
  }

  private static string[] WithFraming(IEnumerable<string> arguments, WallpaperFraming? framing)
  {
    if (framing is not { } value)
    {
      return arguments.ToArray();
    }
    var normalized = value.Normalize();
    return arguments.Concat(new[]
    {
      "-FramingMode", normalized.Mode,
      "-FramingZoom", normalized.Zoom.ToString("R", CultureInfo.InvariantCulture),
      "-FramingX", normalized.X.ToString("R", CultureInfo.InvariantCulture),
      "-FramingY", normalized.Y.ToString("R", CultureInfo.InvariantCulture),
    }).ToArray();
  }

  public async Task SetRevealAsync(int percent, CancellationToken cancellationToken = default)
  {
    if (percent is < 0 or > 100)
    {
      throw new ArgumentOutOfRangeException(nameof(percent));
    }
    await RunWallpaperChangeAsync(async () =>
    {
      var result = await RunManagerCommandAsync(
        new[] { "-Action", "SetReveal", "-Percent", percent.ToString() }, cancellationToken);
      result.ThrowIfFailed("调整壁纸透出程度");
      return result;
    }, cancellationToken);
  }

  public async Task SetPanelTransparencyAsync(int percent, CancellationToken cancellationToken = default)
  {
    if (percent is < 0 or > 100)
    {
      throw new ArgumentOutOfRangeException(nameof(percent));
    }
    var result = await RunManagerCommandAsync(
      new[] { "-Action", "SetPanelTransparency", "-Percent", percent.ToString(CultureInfo.InvariantCulture) },
      cancellationToken);
    result.ThrowIfFailed("调整面板透明度");
  }

  private string ThemePreferencesPath => Path.Combine(_runtime.StateRoot, "theme-preferences.json");

  private static int? ReadPanelTransparencyPercent(string? preferencesPath, string? themeId)
  {
    if (string.IsNullOrWhiteSpace(themeId) || !File.Exists(preferencesPath))
    {
      return null;
    }
    try
    {
      using var document = JsonDocument.Parse(File.ReadAllText(preferencesPath));
      var root = document.RootElement;
      if (!root.TryGetProperty("schemaVersion", out var schema) ||
          schema.ValueKind != JsonValueKind.Number ||
          schema.GetInt32() != 1 ||
          !root.TryGetProperty("themes", out var themes) ||
          themes.ValueKind != JsonValueKind.Object ||
          !themes.TryGetProperty(themeId, out var entry) ||
          entry.ValueKind != JsonValueKind.Object ||
          !entry.TryGetProperty("transparency", out var transparency) ||
          !transparency.TryGetInt32(out var percent) ||
          percent is < 0 or > 100)
      {
        return null;
      }
      return percent;
    }
    catch
    {
      // Status rendering stays available even while the preferences file is
      // being replaced atomically or holds a partially written document.
      return null;
    }
  }

  public async Task SetPausedAsync(bool paused, CancellationToken cancellationToken = default)
  {
    await RunWallpaperChangeAsync(async () =>
    {
      if (!paused && await RefreshActiveSceneStreamAsync(cancellationToken) && !GetStatus().WatcherRunning)
      {
        await StartAsync(cancellationToken);
      }
      var result = await RunManagerCommandAsync(
        new[] { "-Action", paused ? "Pause" : "Resume" }, cancellationToken);
      result.ThrowIfFailed(paused ? "暂停皮肤" : "恢复皮肤");
      if (paused)
      {
        await StopSceneStreamAsync();
      }
      return result;
    }, cancellationToken);
  }

  public async Task RestoreAsync(CancellationToken cancellationToken = default)
  {
    await RunWallpaperChangeAsync(async () =>
    {
      var result = await _runner.RunScriptAsync(
        _runtime.RestoreScript,
        Array.Empty<string>(),
        cancellationToken,
        timeoutMilliseconds: PowerShellRunner.RestoreTimeoutMilliseconds);
      result.ThrowIfFailed("恢复 Codex 官方外观");
      await StopSceneStreamAsync();
      return result;
    }, cancellationToken);
  }

  public string? GetActivePreviewImage(DreamSkinStatus status) =>
    status.MediaKind == WallpaperKind.Image
      ? WallpaperEngineReferenceCatalog.GetBoundedFile(Path.Combine(_runtime.StateRoot, "active-theme"),
        status.MediaPath, 10 * 1024 * 1024)
      : null;

  public DreamSkinStatus GetStatus()
  {
    var statePath = Path.Combine(_runtime.StateRoot, "state.json");
    var themePath = Path.Combine(_runtime.StateRoot, "active-theme", "theme.json");
    var paused = File.Exists(Path.Combine(_runtime.StateRoot, "paused"));
    var watcherRunning = false;
    string? activeTheme = null;
    string? activeThemeId = null;
    string? framingIdentity = null;
    string? mediaPath = null;
    WallpaperKind? mediaKind = null;
    var reveal = 100;

    try
    {
      if (File.Exists(statePath))
      {
        using var state = JsonDocument.Parse(File.ReadAllText(statePath));
        var cdpPort = state.RootElement.TryGetProperty("port", out var portElement) &&
          portElement.TryGetInt32(out var savedPort)
            ? savedPort
            : 0;
        var stopped = state.RootElement.TryGetProperty("watcherStopped", out var stoppedElement) &&
          stoppedElement.ValueKind == JsonValueKind.True;
        if (!stopped && state.RootElement.TryGetProperty("injectorPid", out var pidElement) &&
            pidElement.TryGetInt32(out var pid))
        {
          try
          {
            using var process = Process.GetProcessById(pid);
            watcherRunning = !process.HasExited &&
              process.ProcessName.Equals("node", StringComparison.OrdinalIgnoreCase) &&
              state.RootElement.TryGetProperty("injectorStartedAt", out var startedElement) &&
              startedElement.ValueKind == JsonValueKind.String &&
              DateTimeOffset.TryParse(startedElement.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var started) &&
              process.StartTime.ToUniversalTime() == started.UtcDateTime &&
              cdpPort is >= 1024 and <= 65535 &&
              System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(endpoint =>
                  endpoint.Port == cdpPort &&
                  System.Net.IPAddress.IsLoopback(endpoint.Address));
          }
          catch
          {
            watcherRunning = false;
          }
        }
      }

      if (File.Exists(themePath))
      {
        using var theme = JsonDocument.Parse(File.ReadAllText(themePath));
        if (theme.RootElement.TryGetProperty("name", out var nameElement))
        {
          activeTheme = nameElement.GetString();
        }
        if (theme.RootElement.TryGetProperty("id", out var idElement) &&
            idElement.ValueKind == JsonValueKind.String)
        {
          activeThemeId = idElement.GetString();
        }
        if (theme.RootElement.TryGetProperty("wallpaperFramingIdentity", out var identityElement) &&
            identityElement.ValueKind == JsonValueKind.String)
          framingIdentity = identityElement.GetString();
        if (theme.RootElement.TryGetProperty("image", out var imageElement))
        {
          var image = imageElement.GetString();
          if (!string.IsNullOrWhiteSpace(image))
          {
            mediaPath = Path.Combine(Path.GetDirectoryName(themePath)!, image);
            mediaKind = WallpaperCatalog.GetKind(mediaPath);
          }
        }
        if (theme.RootElement.TryGetProperty("media", out var mediaElement) &&
            mediaElement.TryGetProperty("opacity", out var opacityElement) &&
            opacityElement.TryGetDouble(out var opacity))
        {
          reveal = Math.Clamp((int)Math.Round(opacity * 100), 0, 100);
        }
        if (theme.RootElement.TryGetProperty("media", out mediaElement) &&
            mediaElement.TryGetProperty("type", out var mediaTypeElement) &&
            mediaTypeElement.ValueKind == JsonValueKind.String &&
            mediaTypeElement.GetString()?.Equals("scene", StringComparison.OrdinalIgnoreCase) == true)
        {
          mediaKind = WallpaperKind.Scene;
          if (mediaElement.TryGetProperty("scenePath", out var scenePathElement) &&
              scenePathElement.ValueKind == JsonValueKind.String &&
              File.Exists(scenePathElement.GetString()))
          {
            mediaPath = scenePathElement.GetString();
          }
        }
      }
    }
    catch
    {
      // Status rendering stays available even if an external process is replacing state atomically.
    }

    var codexRunning = IsAnyProcessRunning("ChatGPT") ||
      IsAnyProcessRunning("Codex");
    return new DreamSkinStatus(
      watcherRunning,
      codexRunning,
      paused,
      activeTheme,
      mediaPath,
      mediaKind,
      reveal,
      ReadPanelTransparencyPercent(ThemePreferencesPath, activeThemeId),
      framingIdentity);
  }

  private Task<ProcessResult> RunManagerCommandAsync(
    IEnumerable<string> arguments,
    CancellationToken cancellationToken) =>
    _runner.RunScriptAsync(
      _runtime.ManagerCommandScript,
      arguments,
      cancellationToken,
      timeoutMilliseconds: PowerShellRunner.DefaultTimeoutMilliseconds);

  private static SavedTheme ParseThemeResult(string json)
  {
    using var response = JsonDocument.Parse(json);
    return ParseSavedTheme(response.RootElement);
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }
    _disposed = true;
    lock (_preloadLock)
    {
      if (_preload is { } pending) DiscardPreload(pending);
      _preload = null;
      _preloadRequested = null;
      ++_preloadGeneration;
    }
    _pendingSceneStream?.Dispose();
    _pendingSceneStream = null;
    _sceneStream?.Dispose();
    _sceneStream = null;
    _studioScene?.Dispose();
    _studioScene = null;
  }

  private async Task<T> RunWallpaperChangeAsync<T>(Func<Task<T>> change, CancellationToken cancellationToken)
  {
    await _wallpaperChange.WaitAsync(cancellationToken);
    try
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      return await change();
    }
    finally
    {
      _wallpaperChange.Release();
    }
  }

  private async Task<string?> ResolveScenePathAsync(
    IEnumerable<string> selection,
    CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "ResolveScene" }.Concat(selection), cancellationToken);
    result.ThrowIfFailed("读取 Wallpaper Engine 场景来源");
    using var response = JsonDocument.Parse(result.StandardOutput);
    var path = response.RootElement.GetProperty("scenePath");
    return path.ValueKind == JsonValueKind.Null ? null : path.GetString();
  }

  private async Task<bool> RefreshActiveSceneStreamAsync(CancellationToken cancellationToken)
  {
    var scenePath = await ResolveScenePathAsync(Array.Empty<string>(), cancellationToken);
    if (scenePath is null)
    {
      return false;
    }
    await ApplySceneStreamAsync(
      scenePath, new[] { "-Action", "UseSceneStream", "-RefreshActiveScene" },
      "恢复 Wallpaper Engine 场景", cancellationToken);
    return true;
  }

  private async Task<ProcessResult> ApplySceneStreamAsync(
    string scenePath,
    string[] arguments,
    string operation,
    CancellationToken cancellationToken)
  {
    ObjectDisposedException.ThrowIf(_disposed, this);
    var candidate = new SceneStreamHost(_runtime.StateRoot);
    _pendingSceneStream = candidate;
    try
    {
      var streamUrl = await candidate.StartAsync(scenePath, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      ObjectDisposedException.ThrowIf(_disposed, this);
      // Once publication begins, wait for the result before deciding which host to keep.
      var result = await RunManagerCommandAsync(
        arguments.Concat(new[] { "-Path", scenePath, "-StreamUrl", streamUrl }), CancellationToken.None);
      result.ThrowIfFailed(operation);
      await StopSceneStreamAsync();
      ObjectDisposedException.ThrowIf(_disposed, this);
      _sceneStream = candidate;
      return result;
    }
    catch
    {
      candidate.Dispose();
      throw;
    }
    finally
    {
      _pendingSceneStream = null;
    }
  }

  private async Task<ProcessResult> ApplyNonSceneCommandAsync(
    string[] arguments,
    string operation,
    CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(arguments, cancellationToken);
    result.ThrowIfFailed(operation);
    await StopSceneStreamAsync();
    return result;
  }

  private async Task StopSceneStreamAsync()
  {
    _studioScene?.Dispose();
    _studioScene = null;
    var previous = _sceneStream;
    if (previous is null)
    {
      return;
    }
    try
    {
      await previous.StopAsync();
    }
    catch
    {
      // The theme change is already committed. Disposal retries cleanup.
    }
    finally
    {
      previous.Dispose();
      _sceneStream = null;
    }
  }

  private static SavedTheme ParseSavedTheme(JsonElement element)
  {
    return new SavedTheme(
      RequireJsonString(element, "themeId", "id"),
      RequireJsonString(element, "name"),
      ParseWallpaperKind(RequireJsonString(element, "mediaType")));
  }

  private static WallpaperEngineItem ParseWallpaperEngineItem(JsonElement element)
  {
    if (!element.TryGetProperty("length", out var lengthElement) || !lengthElement.TryGetInt64(out var length) ||
        length < 1)
    {
      throw new InvalidOperationException("Wallpaper Engine 条目缺少有效的媒体大小。");
    }
    return new WallpaperEngineItem(
      RequireJsonString(element, "workshopId"),
      RequireJsonString(element, "name"),
      RequireJsonString(element, "workshopRoot"),
      RequireJsonString(element, "projectDirectory"),
      RequireJsonString(element, "relativePath"),
      RequireJsonString(element, "mediaPath"),
      ParseWallpaperKind(RequireJsonString(element, "mediaType")),
      length);
  }

  private static string RequireJsonString(
    JsonElement element,
    string property,
    string? fallbackProperty = null)
  {
    if (element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()))
    {
      return value.GetString()!;
    }
    if (fallbackProperty is not null && element.TryGetProperty(fallbackProperty, out value) &&
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
    {
      return value.GetString()!;
    }
    throw new InvalidOperationException($"主题响应缺少有效字段：{property}。");
  }

  private static WallpaperKind ParseWallpaperKind(string mediaType) =>
    mediaType.Equals("video", StringComparison.OrdinalIgnoreCase)
      ? WallpaperKind.Video
      : mediaType.Equals("scene", StringComparison.OrdinalIgnoreCase)
        ? WallpaperKind.Scene
      : mediaType.Equals("image", StringComparison.OrdinalIgnoreCase)
        ? WallpaperKind.Image
        : throw new InvalidOperationException($"主题响应包含未知媒体类型：{mediaType}。");

  private static bool IsAnyProcessRunning(string processName)
  {
    var processes = Process.GetProcessesByName(processName);
    try
    {
      return processes.Any(process => !process.HasExited);
    }
    finally
    {
      foreach (var process in processes)
      {
        process.Dispose();
      }
    }
  }
}
