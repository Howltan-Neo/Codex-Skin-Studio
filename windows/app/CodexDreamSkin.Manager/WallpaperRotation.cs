namespace CodexDreamSkin.Manager;

internal sealed class WallpaperRotation : IDisposable
{
  private readonly DreamSkinService _service;
  private readonly SettingsStore _store;
  private readonly AppSettings _settings;
  private readonly WallpaperCatalog _catalog = new();
  private static readonly WallpaperPlaylist EmptyFavorites = new(WallpaperPlaylist.FavoritesId, "收藏", [], 5, false);
  private readonly System.Windows.Forms.Timer _timer = new();
  private readonly CancellationTokenSource _lifetime = new();
  private WallpaperEngineGalleryItem[] _items = [];
  private DateTime _loadedAt;
  private Task? _backgroundRefresh;
  private readonly Queue<string> _shuffle = new();
  private readonly Queue<string> _favoriteShuffle = new();
  private string? _current;
  private string? _currentMode;
  private string? _hintId;
  private bool _busy;
  private bool _disposed;

  public WallpaperRotation(DreamSkinService service, SettingsStore store, AppSettings settings)
  {
    _service = service;
    _store = store;
    _settings = settings;
    _timer.Tick += async (_, _) => await NextAsync(automatic: true);
  }

  public WallpaperPlaylist Favorites => _settings.FavoriteWallpapers ?? EmptyFavorites;
  public IReadOnlyList<WallpaperEngineGalleryItem> Inventory => _items;
  public IReadOnlyList<WallpaperPlaylist> Lists => _settings.WallpaperPlaylists;
  public WallpaperPlaylist? SelectedPlaylist => Lists.FirstOrDefault(item => item.Id == _settings.ActiveWallpaperPlaylist);
  public int StandardMinutes => SelectedPlaylist?.IntervalMinutes ?? _settings.AllRotationMinutes;
  public bool StandardShuffle => SelectedPlaylist?.Shuffle ?? _settings.AllRotationShuffle;
  public bool CanRotateStandard => SelectedPlaylist is { } list ? list.WallpaperIds.Length > 0
    : _settings.ActiveWallpaperPlaylist is null && _items.Any(item => item.CanApply);
  public WallpaperPlaylist? Current => FavoriteEnabled ? Favorites : SelectedPlaylist;
  public bool StandardEnabled => _settings.WallpaperRotationEnabled &&
    (_settings.ActiveWallpaperPlaylist is null || SelectedPlaylist is { WallpaperIds.Length: > 0 });
  public bool FavoriteEnabled => _settings.FavoriteRotationEnabled && Favorites.WallpaperIds.Length > 0;
  public bool Enabled => StandardEnabled || FavoriteEnabled;
  public string? CurrentWallpaperId => _current;
  public event Action<string>? StatusChanged;
  public event Action<WallpaperEngineGalleryItem>? WallpaperChanged;
  public event Action? ListsChanged;

  public async Task<WallpaperEngineLibrary> LoadLibraryAsync(CancellationToken token)
  {
    var wallpaperEngine = await _service.ListWallpaperEngineGalleryAsync(token);
    var local = await _catalog.LoadSourcesAsync(_settings, null, token);
    token.ThrowIfCancellationRequested();
    _items = [..wallpaperEngine.Items, ..local.Select(LocalGalleryItem)];
    _loadedAt = DateTime.UtcNow;
    if (_current is null) _current = ResolveActive(_service.GetStatus(), _items)?.Id;
    PrepareCandidate();
    return wallpaperEngine with { Items = _items };
  }

  public WallpaperEngineGalleryItem? ResolveCurrent(DreamSkinStatus status) => ResolveActive(status, _items);

  public bool IsFavorite(string? id) => id is not null && Favorites.WallpaperIds.Contains(id, StringComparer.Ordinal);

  public void SetFavorite(string id, bool enabled)
  {
    if (IsFavorite(id) == enabled) return;
    var favorites = Favorites;
    if (enabled && (_items.All(item => item.Id != id || !item.CanApply) || favorites.WallpaperIds.Length >= 1000))
      throw new InvalidOperationException("这张壁纸暂时无法加入收藏，或收藏已满。");
    SaveFavorites(favorites with
    {
      WallpaperIds = enabled ? [..favorites.WallpaperIds, id] : favorites.WallpaperIds.Where(value => value != id).ToArray(),
    });
  }

  public void RegisterAppliedLocal(WallpaperItem item)
  {
    var gallery = LocalGalleryItem(item);
    if (_items.All(entry => entry.Id != gallery.Id)) _items = [.._items, gallery];
    SetCurrent(gallery);
  }

  private WallpaperEngineGalleryItem LocalGalleryItem(WallpaperItem item)
  {
    var id = MediaIdentity(item.Path).ToLowerInvariant();
    var video = item.Kind == WallpaperKind.Video;
    var mode = video ? "video" : "image";
    return new WallpaperEngineGalleryItem(id, item.Name, video ? "video" : "picture", Path.GetDirectoryName(item.Path)!,
      item.Path, item.Path, mode, Source: "manager-local");
  }

  internal static string MediaIdentity(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes("media:" + Path.GetFullPath(path).ToUpperInvariant())));

  public void ClearCurrent() { _current = null; _currentMode = null; PrepareCandidate(); }

  public void HintWallpaper(string? id)
  {
    _hintId = id;
    PrepareCandidate();
  }

  internal WallpaperEngineGalleryItem? ResolveActive(DreamSkinStatus status, IEnumerable<WallpaperEngineGalleryItem> items)
  {
    var matching = items.Where(item => item.Title == status.ActiveTheme).ToArray();
    if (status.FramingIdentity is { Length: 64 } identity)
    {
      foreach (var item in matching)
      {
        foreach (var path in new[] { item.ScenePath, item.ApplyPath, item.PreviewPath }.OfType<string>().Distinct())
        {
          if (!Path.IsPathFullyQualified(path)) continue;
          if (!identity.Equals(MediaIdentity(path), StringComparison.OrdinalIgnoreCase)) continue;
          return item.Id == _current ? item with { ApplyMode = _currentMode ?? item.ApplyMode } : item;
        }
      }
    }
    if (matching.SingleOrDefault(item => item.Id == _current) is { } current)
      return current with { ApplyMode = _currentMode ?? current.ApplyMode };
    return matching.Length == 1 ? matching[0] : null;
  }

  public void Select(string? id)
  {
    if (_settings.ActiveWallpaperPlaylist == id) return;
    _settings.ActiveWallpaperPlaylist = id;
    if (!CanRotateStandard) _settings.WallpaperRotationEnabled = false;
    _shuffle.Clear();
    Save(restart: !FavoriteEnabled);
  }

  public void SetEnabled(bool enabled)
  {
    _settings.WallpaperRotationEnabled = enabled && CanRotateStandard;
    if (_settings.WallpaperRotationEnabled) _settings.FavoriteRotationEnabled = false;
    Save(restart: !FavoriteEnabled);
  }

  public void SetFavoriteEnabled(bool enabled)
  {
    var next = enabled && Favorites.WallpaperIds.Length > 0;
    if (_settings.FavoriteRotationEnabled == next) return;
    _settings.FavoriteRotationEnabled = next;
    if (next) _settings.WallpaperRotationEnabled = false;
    Save();
  }

  public void StopRotation()
  {
    _settings.WallpaperRotationEnabled = _settings.FavoriteRotationEnabled = false;
    Save();
  }

  public void SetStandardPlayback(int minutes, bool shuffle)
  {
    if (minutes is < 1 or > 1440) throw new ArgumentOutOfRangeException(nameof(minutes));
    if (StandardMinutes == minutes && StandardShuffle == shuffle) return;
    if (SelectedPlaylist is { } list)
    {
      SavePlaylist(list with { IntervalMinutes = minutes, Shuffle = shuffle });
      return;
    }
    var previous = (_settings.AllRotationMinutes, _settings.AllRotationShuffle);
    (_settings.AllRotationMinutes, _settings.AllRotationShuffle) = (minutes, shuffle);
    _shuffle.Clear();
    try { Save(restart: !FavoriteEnabled); }
    catch
    {
      (_settings.AllRotationMinutes, _settings.AllRotationShuffle) = previous;
      throw;
    }
  }

  public void SetFavoritePlayback(int minutes, bool shuffle)
  {
    if (minutes is < 1 or > 1440) throw new ArgumentOutOfRangeException(nameof(minutes));
    if (Favorites.IntervalMinutes == minutes && Favorites.Shuffle == shuffle) return;
    SaveFavorites(Favorites with { IntervalMinutes = minutes, Shuffle = shuffle });
  }

  public void SavePlaylist(WallpaperPlaylist playlist)
  {
    if (playlist.Id == WallpaperPlaylist.FavoritesId)
    {
      SetFavoritePlayback(playlist.IntervalMinutes, playlist.Shuffle);
      return;
    }
    var existing = _settings.WallpaperPlaylists.FindIndex(item => item.Id == playlist.Id);
    if (existing >= 0) _settings.WallpaperPlaylists[existing] = playlist;
    else if (_settings.WallpaperPlaylists.Count < 60) _settings.WallpaperPlaylists.Add(playlist);
    else throw new InvalidOperationException("最多可保存 60 个播放列表。");
    if (SelectedPlaylist?.Id == playlist.Id)
    {
      _shuffle.Clear();
      Save(restart: !FavoriteEnabled);
    }
    else Select(playlist.Id);
  }

  public void RemovePlaylist(WallpaperPlaylist playlist)
  {
    if (playlist.Id == WallpaperPlaylist.FavoritesId) return;
    var wasSelected = SelectedPlaylist?.Id == playlist.Id;
    _settings.WallpaperPlaylists.RemoveAll(item => item.Id == playlist.Id);
    if (wasSelected)
    {
      _settings.ActiveWallpaperPlaylist = null;
      _settings.WallpaperRotationEnabled = false;
      _shuffle.Clear();
    }
    Save(restart: !FavoriteEnabled);
  }

  private void Save(bool restart = true)
  {
    _store.Save(_settings);
    if (restart) Restart();
    PrepareCandidate();
    ListsChanged?.Invoke();
  }

  private void SaveFavorites(WallpaperPlaylist playlist)
  {
    var previous = _settings.FavoriteWallpapers;
    var enabled = _settings.FavoriteRotationEnabled;
    _settings.FavoriteWallpapers = playlist;
    if (playlist.WallpaperIds.Length == 0) _settings.FavoriteRotationEnabled = false;
    try { _store.Save(_settings); }
    catch
    {
      _settings.FavoriteWallpapers = previous;
      _settings.FavoriteRotationEnabled = enabled;
      throw;
    }
    _favoriteShuffle.Clear();
    if (enabled) Restart();
    PrepareCandidate();
    ListsChanged?.Invoke();
  }

  public void Restart(int? delay = null)
  {
    if (_disposed || _busy) return;
    if (_items.Length == 0 && (_backgroundRefresh is null || _backgroundRefresh.IsCompleted))
      _backgroundRefresh = RefreshLibraryInBackgroundAsync(_lifetime.Token);
    _timer.Stop();
    if (Enabled)
    {
      _timer.Interval = delay ?? (FavoriteEnabled ? Favorites.IntervalMinutes : StandardMinutes) * 60_000;
      _timer.Start();
    }
    PrepareCandidate();
  }

  public async Task<WallpaperEngineGalleryItem?> ApplyAsync(WallpaperEngineGalleryItem wallpaper, CancellationToken cancellationToken)
  {
    if (_busy) return null;
    _busy = true;
    _timer.Stop();
    try
    {
      wallpaper = wallpaper with { ApplyMode = await _service.ApplyGalleryWallpaperAsync(wallpaper, cancellationToken) };
      SetCurrent(wallpaper);
      return wallpaper;
    }
    finally
    {
      _busy = false;
      _hintId = null;
      Restart();
    }
  }

  private void SetCurrent(WallpaperEngineGalleryItem wallpaper)
  {
    _current = wallpaper.Id;
    _currentMode = wallpaper.ApplyMode;
    if (_disposed) return;
    StatusChanged?.Invoke($"已应用 · {wallpaper.Title}");
    WallpaperChanged?.Invoke(wallpaper);
  }

  public async Task<WallpaperEngineGalleryItem?> NextAsync(bool automatic = false, bool favorites = false)
  {
    if (_busy || _disposed) return null;
    _timer.Stop();
    var retry = false;
    _busy = true;
    try
    {
      var token = _lifetime.Token;
      var status = _service.GetStatus();
      var playback = _service.GetPlaybackPreferences();
      if (automatic && (!status.WatcherRunning || status.Paused || playback.Paused || playback.Focused))
      {
        retry = true;
        return null;
      }
      if (_items.Length == 0)
      {
        if (_backgroundRefresh is { IsCompleted: false }) await _backgroundRefresh;
        if (_items.Length == 0) await LoadLibraryAsync(token);
      }
      else if (DateTime.UtcNow - _loadedAt > TimeSpan.FromMinutes(3) &&
               (_backgroundRefresh is null || _backgroundRefresh.IsCompleted))
        _backgroundRefresh = RefreshLibraryInBackgroundAsync(token);
      var available = _items.Where(item => item.CanApply).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
      var selected = automatic ? Current : favorites ? Favorites : SelectedPlaylist;
      if (selected is { WallpaperIds.Length: > 0 } &&
          !selected.WallpaperIds.Any(available.ContainsKey) && _backgroundRefresh is { IsCompleted: false })
      {
        await _backgroundRefresh;
        token.ThrowIfCancellationRequested();
        available = _items.Where(item => item.CanApply).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
      }
      if (_current is null || !available.TryGetValue(_current, out var playing) || playing.Title != status.ActiveTheme)
      {
        _current = ResolveActive(status, available.Values)?.Id;
        _currentMode = null;
      }
      var ids = selected?.WallpaperIds ?? available.Keys.ToArray();
      var candidates = ids.Where(available.ContainsKey).Distinct().ToArray();
      var shuffle = selected?.Id == WallpaperPlaylist.FavoritesId ? _favoriteShuffle : _shuffle;
      var order = OrderedCandidates(candidates, _current, (selected?.Shuffle ?? _settings.AllRotationShuffle), shuffle);
      foreach (var id in order)
      {
        token.ThrowIfCancellationRequested();
        if ((selected?.Shuffle ?? _settings.AllRotationShuffle) && shuffle.Count > 0 && shuffle.Peek() == id) shuffle.Dequeue();
        try
        {
          var item = available[id];
          StatusChanged?.Invoke($"正在准备 · {item.Title}");
          item = item with { ApplyMode = await _service.ApplyGalleryWallpaperAsync(item, token) };
          SetCurrent(item);
          return item;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
          if (!automatic) StatusChanged?.Invoke($"无法播放 · {available[id].Title}");
        }
      }
      StatusChanged?.Invoke("没有找到可播放的下一张壁纸。");
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    catch (Exception) { if (!_disposed) StatusChanged?.Invoke("读取壁纸库失败。"); }
    finally
    {
      _busy = false;
      _hintId = null;
      Restart(retry ? 5000 : null);
    }
    return null;
  }

  private async Task RefreshLibraryInBackgroundAsync(CancellationToken token)
  {
    try
    {
      await LoadLibraryAsync(token);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception)
    {
      // Keep the last successful inventory available for playback and retry later.
    }
  }

  private void PrepareCandidate()
  {
    if (_disposed || _busy) return;
    if (_hintId is not null)
    {
      _service.PreloadGalleryWallpaper(_items.FirstOrDefault(item => item.Id == _hintId && item.CanApply));
      return;
    }
    var available = _items.Where(item => item.CanApply).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
    var selected = Current ?? SelectedPlaylist;
    var ids = selected?.WallpaperIds ?? available.Keys.ToArray();
    var candidates = ids.Where(available.ContainsKey).Distinct().ToArray();
    var shuffle = selected?.Id == WallpaperPlaylist.FavoritesId ? _favoriteShuffle : _shuffle;
    var next = OrderedCandidates(candidates, _current, (selected?.Shuffle ?? _settings.AllRotationShuffle), shuffle).FirstOrDefault();
    _service.PreloadGalleryWallpaper(next is not null ? available[next] : null);
  }

  internal static IEnumerable<string> OrderedCandidates(string[] candidates, string? currentId, bool random, Queue<string> shuffle)
  {
    if (random)
    {
      var remaining = candidates.Where(id => id != currentId).ToHashSet();
      if (!shuffle.Any(remaining.Contains))
      {
        shuffle.Clear();
        var randomized = candidates.ToArray();
        Random.Shared.Shuffle(randomized);
        foreach (var id in randomized)
          if (remaining.Contains(id)) shuffle.Enqueue(id);
      }
      while (shuffle.Count > 0 && !remaining.Contains(shuffle.Peek())) shuffle.Dequeue();
      foreach (var id in shuffle.ToArray())
        if (remaining.Remove(id)) yield return id;
      // Exhausting the old bag with failed assets should still try newly
      // available or previously played members, once each in this attempt.
      foreach (var id in candidates)
        if (remaining.Remove(id)) yield return id;
      yield break;
    }
    var current = Array.IndexOf(candidates, currentId);
    for (var offset = 1; offset <= candidates.Length; offset++)
    {
      var id = candidates[(current + offset) % candidates.Length];
      if (id != currentId) yield return id;
    }
  }

  public void Dispose()
  {
    _disposed = true;
    _service.PreloadGalleryWallpaper(null);
    _timer.Dispose();
    _lifetime.Cancel();
    _lifetime.Dispose();
  }
}
