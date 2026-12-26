namespace CodexDreamSkin.Manager;

internal sealed class WallpaperRotation : IDisposable
{
  private readonly DreamSkinService _service;
  private readonly SettingsStore _store;
  private readonly AppSettings _settings;
  private readonly WallpaperCatalog _catalog;
  private readonly bool _ownsCatalog;
  private readonly InventoryLoadCoordinator<WallpaperEngineLibrary> _inventoryLoads;
  private static readonly WallpaperPlaylist EmptyFavorites = new(WallpaperPlaylist.FavoritesId, "收藏", [], 5, false);
  private readonly System.Windows.Forms.Timer _timer = new();
  private readonly System.Windows.Forms.Timer _prepareTimer = new();
  private readonly System.Windows.Forms.Timer _hintExpiry = new() { Interval = 15_000 };
  private readonly System.Windows.Forms.Timer _recentNextTimer = new() { Interval = 15_000 };
  private readonly System.Windows.Forms.Timer _preloadDebounce = new() { Interval = 140 };
  private const int PrepareLeadMs = 12_000;
  private enum NextTarget { Selected, Favorites, Active }
  private NextTarget? _nextHint;
  private WallpaperEngineGalleryItem? _queuedPreload, _issuedPreload;
  private bool _recentNext;
  private NextTarget _recentTarget = NextTarget.Active;
  private bool? _observedPlaying;
  private bool _prepareDue, _scenePreviewActive;
  private int _candidateRevision, _retryDelay;
  private string[]? _favoriteSource;
  private HashSet<string>? _favoriteIds;
  private readonly CancellationTokenSource _lifetime = new();
  private WallpaperEngineGalleryItem[] _items = [];
  private IReadOnlyDictionary<string, long> _addedAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<GallerySort, WallpaperEngineGalleryItem[]> _sorted = new();
  private WallpaperEngineLibrary? _workshop;
  private IReadOnlyList<WallpaperItem>? _localFiles;
  private LocalRow[] _localRows = [];
  private readonly SemaphoreSlim _localScan = new(1, 1);
  internal sealed record LocalRow(WallpaperItem File, WallpaperEngineGalleryItem Entry);
  internal event Action? InventoryChanged;
  internal event Action<GalleryScope>? SortChanged;
  internal WallpaperEngineLibrary? RecentLibrary =>
    _workshop is not null && DateTime.UtcNow - _loadedAt < TimeSpan.FromMinutes(3)
      ? _workshop with { Items = _items } : null;
  private DateTime _loadedAt;
  private Task? _backgroundRefresh;
  private readonly Queue<string> _shuffle = new();
  private readonly Queue<string> _favoriteShuffle = new();
  private string? _current;
  private string? _currentMode;
  private string? _recoveryPoster;
  private bool _traySceneChecked;
  private string? _hintId;
  private bool _busy;
  private bool _disposed;
  private int _playbackRevision;
  private readonly SemaphoreSlim _switchGate = new(1, 1);

  public WallpaperRotation(DreamSkinService service, SettingsStore store, AppSettings settings, WallpaperCatalog? catalog = null)
  {
    _service = service;
    _store = store;
    _settings = settings;
    _catalog = catalog ?? new WallpaperCatalog();
    _ownsCatalog = catalog is null;
    _inventoryLoads = new InventoryLoadCoordinator<WallpaperEngineLibrary>(LoadLibraryCoreAsync, _lifetime.Token);
    _timer.Tick += async (_, _) => await NextAsync(automatic: true);
    _prepareTimer.Tick += (_, _) =>
    {
      _prepareTimer.Stop();
      _prepareDue = true;
      PrepareCandidate();
    };
    _hintExpiry.Tick += (_, _) => ClearHints();
    _recentNextTimer.Tick += (_, _) =>
    {
      _recentNextTimer.Stop();
      _recentNext = false;
      PrepareCandidate();
    };
    _preloadDebounce.Tick += (_, _) =>
    {
      _preloadDebounce.Stop();
      if (_disposed || _busy || _scenePreviewActive || Equals(_issuedPreload, _queuedPreload)) return;
      _issuedPreload = _queuedPreload;
      _service.PreloadGalleryWallpaper(_issuedPreload);
    };
  }

  public WallpaperPlaylist Favorites => _settings.FavoriteWallpapers ?? EmptyFavorites;
  public IReadOnlyList<WallpaperEngineGalleryItem> Inventory => _items;
  internal GallerySort GallerySort => Enum.IsDefined(typeof(GallerySort), _settings.GallerySort)
    ? (GallerySort)_settings.GallerySort : GallerySort.AddedNewest;
  internal long TryGetAddedAt(string id) => _addedAt.TryGetValue(id, out var value) ? value : 0;
  internal GallerySort SortFor(GalleryScope scope) => scope switch
  {
    GalleryScope.Library => GallerySort,
    GalleryScope.Favorites => (GallerySort)_settings.FavoritesSort,
    GalleryScope.Playlist => (GallerySort)_settings.PlaylistSort,
    _ => throw new ArgumentOutOfRangeException(nameof(scope)),
  };
  internal void SetGallerySort(GalleryScope scope, GallerySort value)
  {
    if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
    var previous = SortFor(scope);
    if (previous == value) return;
    void Assign(GallerySort sort)
    {
      if (scope == GalleryScope.Library) _settings.GallerySort = (int)sort;
      else if (scope == GalleryScope.Favorites) _settings.FavoritesSort = (int)sort;
      else _settings.PlaylistSort = (int)sort;
    }
    Assign(value);
    try { _store.Save(_settings); }
    catch { Assign(previous); throw; }
    // Retarget speculative loads without resetting the timer, advancing the
    // live wallpaper or starting a new shuffle bag.
    PrepareCandidate();
    SortChanged?.Invoke(scope);
  }
  internal IReadOnlyList<WallpaperEngineGalleryItem>? SortedInventory(GallerySort sort) =>
    sort == GallerySort.Original ? _items : _sorted.GetValueOrDefault(sort);

  private async Task<(Dictionary<string, long>, WallpaperEngineGalleryItem[])> IndexGalleryAsync(
    WallpaperEngineGalleryItem[] items, GallerySort sort, CancellationToken token) =>
    await Task.Run(() =>
    {
      var times = GallerySorting.ReadAddedTimes(items, token);
      return (times, sort == GallerySort.Original ? items : GallerySorting.Order(items, sort, times, token));
    }, token);

  internal async Task<IReadOnlyList<WallpaperEngineGalleryItem>> GetSortedInventoryAsync(GallerySort sort, CancellationToken token)
  {
    token.ThrowIfCancellationRequested();
    var source = _items;
    var times = _addedAt;
    if (sort == GallerySort.Original) return source;
    if (_sorted.TryGetValue(sort, out var existing)) return existing;
    var ordered = await Task.Run(() => GallerySorting.Order(source, sort, times, token), token);
    token.ThrowIfCancellationRequested();
    if (ReferenceEquals(source, _items)) _sorted[sort] = ordered;
    return ordered;
  }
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
  internal event Action<string?>? SwitchActivityChanged;
  private bool _reportsSwitchActivity;
  internal event Action<SkinConnectionException>? ConnectionFailed;
  public event Action<WallpaperEngineGalleryItem>? WallpaperChanged;
  public event Action? ListsChanged;

  public Task<WallpaperEngineLibrary> LoadLibraryAsync(CancellationToken token, bool refresh = false) =>
    _inventoryLoads.LoadAsync(refresh, token);

  private async Task<WallpaperEngineLibrary> LoadLibraryCoreAsync(bool refresh, CancellationToken token)
  {
    var workshopRead = _service.ListWallpaperEngineGalleryAsync(token);
    var localRead = ReadLocalRowsAsync(token, refresh, announce: false);
    await Task.WhenAll(workshopRead, localRead);
    token.ThrowIfCancellationRequested();
    var workshop = await workshopRead;
    WallpaperEngineGalleryItem[] items;
    Dictionary<string, long> added;
    WallpaperEngineGalleryItem[] ordered;
    var sort = GallerySort;
    LocalRow[] localRows;
    do
    {
      localRows = _localRows;
      items = [.. workshop.Items, .. localRows.Select(row => row.Entry)];
      (added, ordered) = await IndexGalleryAsync(items, sort, token);
      token.ThrowIfCancellationRequested();
    } while (!ReferenceEquals(localRows, _localRows));
    _workshop = workshop;
    _items = items;
    _addedAt = added;
    _sorted.Clear();
    _sorted[sort] = ordered;
    _loadedAt = DateTime.UtcNow;
    if (_current is null)
    {
      var status = await Task.Run(_service.GetStatus, token);
      token.ThrowIfCancellationRequested();
      _current ??= ResolveActive(status, _items)?.Id;
    }
    PrepareCandidate();
    InventoryChanged?.Invoke();
    return _workshop with { Items = _items };
  }

  // Keep the identity map and full local index in one place. Search filters
  // the view only, so it can never remove an item from a running playlist.
  internal async Task<IReadOnlyList<LocalRow>> ReadLocalRowsAsync(CancellationToken token,
    bool refresh = false, bool announce = true)
  {
    await _localScan.WaitAsync(token);
    try
    {
      var files = await _catalog.LoadSourcesAsync(_settings, null, token, refresh, maxResults: int.MaxValue);
      if (ReferenceEquals(_localFiles, files)) return _localRows;
      var next = await Task.Run(() =>
      {
        var rows = new LocalRow[files.Count];
        for (int i = 0; i < files.Count; i++)
        {
          token.ThrowIfCancellationRequested();
          rows[i] = new LocalRow(files[i], LocalGalleryItem(files[i]));
        }
        return rows;
      }, token);
      token.ThrowIfCancellationRequested();
      if (announce && !_disposed)
      {
        WallpaperEngineLibrary? workshop;
        WallpaperEngineGalleryItem[] items;
        Dictionary<string, long> added;
        WallpaperEngineGalleryItem[] ordered;
        var sort = GallerySort;
        do
        {
          workshop = _workshop;
          items = [.. (workshop?.Items ?? []), .. next.Select(row => row.Entry)];
          (added, ordered) = await IndexGalleryAsync(items, sort, token);
          token.ThrowIfCancellationRequested();
        } while (!ReferenceEquals(workshop, _workshop));
        _localRows = next;
        _localFiles = files;
        _items = items;
        _addedAt = added;
        _sorted.Clear();
        _sorted[sort] = ordered;
        PrepareCandidate();
        InventoryChanged?.Invoke();
      }
      else
      {
        _localRows = next;
        _localFiles = files;
      }
      return next;
    }
    finally { _localScan.Release(); }
  }

  public WallpaperEngineGalleryItem? ResolveCurrent(DreamSkinStatus status) => ResolveActive(status, _items);

  public bool IsFavorite(string? id)
  {
    if (id is null) return false;
    var source = Favorites.WallpaperIds;
    if (!ReferenceEquals(source, _favoriteSource))
    {
      _favoriteSource = source;
      _favoriteIds = source.ToHashSet(StringComparer.Ordinal);
    }
    return _favoriteIds!.Contains(id);
  }

  public void SetFavorite(string id, bool enabled)
  {
    if (IsFavorite(id) == enabled) return;
    var favorites = Favorites;
    if (enabled && (_items.All(item => item.Id != id || !item.CanApply) || favorites.WallpaperIds.Length >= 1000))
      throw new InvalidOperationException("这张壁纸暂时无法加入收藏，或收藏已满。");
    SaveFavorites(favorites with
    {
      WallpaperIds = enabled ? [.. favorites.WallpaperIds, id] : favorites.WallpaperIds.Where(value => value != id).ToArray(),
    });
  }

  public void RegisterAppliedLocal(WallpaperItem item)
  {
    var gallery = LocalGalleryItem(item);
    if (_items.All(entry => entry.Id != gallery.Id))
    {
      _items = [.. _items, gallery];
      _sorted.Clear();
    }
    SetCurrent(gallery);
  }

  internal static WallpaperEngineGalleryItem LocalGalleryItem(WallpaperItem item)
  {
    var id = MediaIdentity(item.Path).ToLowerInvariant();
    var video = item.Kind == WallpaperKind.Video;
    var mode = video ? "video" : "image";
    return new WallpaperEngineGalleryItem(id, item.Name, video ? "video" : "picture", Path.GetDirectoryName(item.Path)!,
      item.Path, item.Path, mode, Source: "manager-local");
  }

  internal static string MediaIdentity(string path) => WallpaperEngineGalleryItem.MediaIdentity(path);

  public void ClearCurrent()
  {
    _current = null;
    _currentMode = null;
    EndRecentNextWindow();
    PrepareCandidate();
  }

  public void HintWallpaper(string? id)
  {
    // An applied card has no pending switch. Hovering it should not
    // allocate another browser for the same scene.
    if (id == _current) id = null;
    if (_disposed || _scenePreviewActive || _hintId == id) return;
    _hintExpiry.Stop();
    _nextHint = null;
    _hintId = id;
    if (id is not null) _hintExpiry.Start();
    PrepareCandidate();
  }

  internal void HintNext(bool? favorites)
    => SetNextHint(favorites is bool value ? value ? NextTarget.Favorites : NextTarget.Selected : null);

  internal void HintNextActive() => SetNextHint(NextTarget.Active);

  private void SetNextHint(NextTarget? target)
  {
    if (_disposed || _scenePreviewActive || _nextHint == target) return;
    _hintExpiry.Stop();
    _hintId = null;
    _nextHint = target;
    if (target is not null) _hintExpiry.Start();
    PrepareCandidate();
  }

  internal void SetScenePreviewActive(bool active)
  {
    if (_disposed || _scenePreviewActive == active) return;
    _scenePreviewActive = active;
    if (active) ClearHints();
    PrepareCandidate();
  }

  internal void ClearHints()
  {
    if (_disposed) return;
    _hintExpiry.Stop();
    bool changed = _hintId is not null || _nextHint is not null;
    _hintId = null;
    _nextHint = null;
    if (changed) PrepareCandidate();
  }

  internal WallpaperEngineGalleryItem? ResolveActive(DreamSkinStatus status, IEnumerable<WallpaperEngineGalleryItem> items)
  {
    var matching = items.Where(item => item.Title == status.ActiveTheme ||
      WallpaperTitle.IsLegacyPrefix(status.ActiveTheme, item.Title)).ToArray();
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
    // Without a confirmed media identity, never resolve by a legacy prefix.
    if (status.ActiveTheme is { Length: 120 }) matching = matching.Where(item => item.Title == status.ActiveTheme).ToArray();
    if (matching.SingleOrDefault(item => item.Id == _current) is { } current)
      return current with { ApplyMode = _currentMode ?? current.ApplyMode };
    return matching.Length == 1 ? matching[0] : null;
  }

  internal void RecoverTrayScene(DreamSkinStatus status)
  {
    if (_disposed || _traySceneChecked || _busy || _currentMode is not null || !status.MayBeScenePoster) return;
    _traySceneChecked = true;
    _ = RestoreAsync(_lifetime.Token);

    async Task RestoreAsync(CancellationToken token)
    {
      try
      {
        var active = _items.Length > 0 ? status.MatchPublishedScene(_items)
          : await Task.Run(() => _service.FindTraySceneAsync(status, token), token);
        if (_disposed || token.IsCancellationRequested || _busy || _currentMode is not null || active is null) return;
        _current ??= active.Id;
        RecoverSceneIfNeeded(status, active);
      }
      catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or
        IOException or UnauthorizedAccessException or System.Text.Json.JsonException or TimeoutException or
        ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
      {
        // A missing library leaves the poster intact. Opening the gallery
        // can still recover the scene through the normal inventory path.
      }
    }
  }

  internal void RecoverSceneIfNeeded(DreamSkinStatus status, WallpaperEngineGalleryItem? active)
  {
    if (_disposed || _busy || _currentMode is not null || active is null || active.Id != _current ||
        status.MediaPath == _recoveryPoster || !status.MatchesScenePoster(active)) return;
    _recoveryPoster = status.MediaPath;
    _ = RecoverAsync();

    async Task RecoverAsync()
    {
      // Reconnect only the producer. Do not rewrite the theme, change the
      // selection, advance a playlist, or restart its timer on a UI restart.
      var joined = await _service.TryResumePublishedSceneAsync(active, status, _lifetime.Token);
      if (_disposed || _current != active.Id || _currentMode is not null) return;
      if (joined == true) _currentMode = "scene-live";
      else if (joined is null && _recoveryPoster == status.MediaPath) _recoveryPoster = null;
    }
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
    if (!Enabled) EndRecentNextWindow();
    Save(restart: !FavoriteEnabled);
  }

  public void SetFavoriteEnabled(bool enabled)
  {
    var next = enabled && Favorites.WallpaperIds.Length > 0;
    if (_settings.FavoriteRotationEnabled == next) return;
    _settings.FavoriteRotationEnabled = next;
    if (next) _settings.WallpaperRotationEnabled = false;
    if (!Enabled) EndRecentNextWindow();
    Save();
  }

  public void StopRotation()
  {
    _settings.WallpaperRotationEnabled = _settings.FavoriteRotationEnabled = false;
    EndRecentNextWindow();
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

  private bool _syncingLists;
  internal async Task<string> SyncPlaylistsAsync(CancellationToken token)
  {
    if (_syncingLists) throw new InvalidOperationException("正在同步 WE 播放列表，请稍候。");
    _syncingLists = true;
    try
    {
      var library = await LoadLibraryAsync(token, refresh: true);
      token.ThrowIfCancellationRequested();
      if (_disposed || _busy) throw new InvalidOperationException("正在切换壁纸，请稍后再同步。");
      var plan = PlaylistSync.Plan(_settings, library);
      var previous = (_settings.WallpaperPlaylists, _settings.ActiveWallpaperPlaylist, _settings.WallpaperRotationEnabled);
      if (plan.Selected == previous.ActiveWallpaperPlaylist && plan.Enabled == previous.WallpaperRotationEnabled &&
          plan.Lists.SequenceEqual(previous.WallpaperPlaylists)) return plan.Message;
      var active = SelectedPlaylist;
      (_settings.WallpaperPlaylists, _settings.ActiveWallpaperPlaylist, _settings.WallpaperRotationEnabled) =
        (plan.Lists, plan.Selected, plan.Enabled);
      try { _store.Save(_settings); }
      catch
      {
        (_settings.WallpaperPlaylists, _settings.ActiveWallpaperPlaylist, _settings.WallpaperRotationEnabled) = previous;
        throw;
      }
      if (!ReferenceEquals(active, SelectedPlaylist))
      {
        _shuffle.Clear();
        if (!FavoriteEnabled) { _playbackRevision++; Restart(); }
      }
      ListsChanged?.Invoke();
      return plan.Message;
    }
    finally { _syncingLists = false; }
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
    if (restart) _playbackRevision++;
    if (restart) Restart();
    else PrepareCandidate();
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
    if (enabled) _playbackRevision++;
    if (enabled) Restart();
    else PrepareCandidate();
    ListsChanged?.Invoke();
  }

  public void Restart(int? delay = null)
  {
    if (_disposed || _busy) return;
    _timer.Stop();
    _prepareTimer.Stop();
    _prepareDue = false;
    if (delay is null) _retryDelay = 0;
    if (Enabled)
    {
      _timer.Interval = delay ?? (FavoriteEnabled ? Favorites.IntervalMinutes : StandardMinutes) * 60_000;
      _timer.Start();
      // A warm candidate may hold a scene host.
      // Open that window near the deadline, never for the whole interval.
      if (delay is null)
      {
        _prepareTimer.Interval = Math.Max(1, _timer.Interval - PrepareLeadMs);
        _prepareTimer.Start();
      }
    }
    PrepareCandidate();
  }

  // Calls from the desktop and Codex share the same commit lane. Interactive
  // commands wait asynchronously. A redundant scheduled tick can be skipped.
  private async Task<bool> BeginSwitchAsync(bool automatic, CancellationToken token, string? activity = null)
  {
    if (_disposed) return false;
    if (automatic)
    {
      if (!Enabled || !_switchGate.Wait(0)) return false;
    }
    else await _switchGate.WaitAsync(token);
    if (_disposed || token.IsCancellationRequested)
    {
      _switchGate.Release();
      token.ThrowIfCancellationRequested();
      return false;
    }
    _busy = true;
    _reportsSwitchActivity = activity is not null;
    if (_reportsSwitchActivity) SwitchActivityChanged?.Invoke(activity);
    _timer.Stop();
    _prepareTimer.Stop();
    _candidateRevision++;
    return true;
  }

  private void EndSwitch(bool retry = false)
  {
    // Discard hints before opening the lane. Restart alone schedules the
    // next preload, using the latest playlist and the new interval.
    if (!_disposed) ClearHints();
    _busy = false;
    if (_reportsSwitchActivity) { _reportsSwitchActivity = false; SwitchActivityChanged?.Invoke(null); }
    _switchGate.Release();
    if (_disposed) return;
    if (retry) _retryDelay = Math.Clamp(_retryDelay * 2, 5000, 30_000);
    Restart(retry ? _retryDelay : null);
  }

  public async Task ClearWallpaperAsync(CancellationToken token, bool onlyIfActive = false)
  {
    int requestedAt = _playbackRevision;
    if (!await BeginSwitchAsync(false, token)) return;
    try
    {
      var name = onlyIfActive ? (await Task.Run(_service.GetStatus, token)).ActiveTheme : null;
      if (!onlyIfActive || (!string.IsNullOrWhiteSpace(name) && name != "无壁纸"))
        await _service.ClearWallpaperAsync(token);
      // Preserve a more recent rotation decision from the other window.
      if (requestedAt == _playbackRevision) StopRotation();
      ClearCurrent();
    }
    finally { EndSwitch(); }
  }

  public async Task<WallpaperEngineGalleryItem?> ApplyAsync(WallpaperEngineGalleryItem wallpaper,
    CancellationToken cancellationToken, WallpaperFraming? framing = null)
  {
    if (!await BeginSwitchAsync(false, cancellationToken, "正在应用壁纸")) return null;
    try
    {
      wallpaper = wallpaper with { ApplyMode = await _service.ApplyGalleryWallpaperAsync(wallpaper, cancellationToken, framing) };
      SetCurrent(wallpaper);
      return wallpaper;
    }
    catch (SkinConnectionException error)
    {
      if (!_disposed) ConnectionFailed?.Invoke(error);
      throw;
    }
    finally { EndSwitch(); }
  }

  private void SetCurrent(WallpaperEngineGalleryItem wallpaper, NextTarget? nextTarget = NextTarget.Active)
  {
    _current = wallpaper.Id;
    _currentMode = wallpaper.ApplyMode;
    // A scheduled rotation already has its own deadline. Only interactive
    // browsing warrants running an extra scene host for the next few seconds.
    QueuePreload(null);
    if (nextTarget.HasValue) BeginRecentNextWindow(nextTarget.Value);
    else EndRecentNextWindow();
    PrepareCandidate();
    if (_disposed) return;
    StatusChanged?.Invoke($"已应用 · {wallpaper.Title}");
    WallpaperChanged?.Invoke(wallpaper);
  }

  private void BeginRecentNextWindow(NextTarget target)
  {
    _recentTarget = target;
    _recentNext = true;
    _recentNextTimer.Stop();
    _recentNextTimer.Start();
  }

  private void EndRecentNextWindow()
  {
    _recentNext = false;
    _recentNextTimer.Stop();
  }

  private async Task<string[]> CandidateIdsAsync(WallpaperPlaylist? selected,
    IReadOnlyDictionary<string, WallpaperEngineGalleryItem> available, CancellationToken token)
  {
    var scope = selected is null ? GalleryScope.Library :
      selected.Id == WallpaperPlaylist.FavoritesId ? GalleryScope.Favorites : GalleryScope.Playlist;
    while (true)
    {
      token.ThrowIfCancellationRequested();
      var mode = SortFor(scope);
      var ordered = await GetSortedInventoryAsync(mode, token);
      if (mode != SortFor(scope) || !ReferenceEquals(ordered, SortedInventory(mode))) continue;
      return GallerySorting.PlayableIds(ordered, selected?.WallpaperIds, mode, available);
    }
  }

  public async Task<WallpaperEngineGalleryItem?> NextAsync(bool automatic = false, bool favorites = false,
    bool active = false, CancellationToken cancellationToken = default)
  {
    if (_disposed) return null;
    using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
    var token = request.Token;
    if (!await BeginSwitchAsync(automatic, token, "正在切换壁纸")) return null;
    var playback = _playbackRevision;
    var retry = false;
    try
    {
      var status = await Task.Run(() =>
      {
        if (automatic && PlaybackSuspended()) return null;
        return _service.GetStatus();
      }, token);
      token.ThrowIfCancellationRequested();
      if (status is null || automatic && (!status.WatcherRunning || status.Paused))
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
      WallpaperPlaylist? PickList() => automatic || active ? Current : favorites ? Favorites : SelectedPlaylist;
      var selected = PickList();
      if (selected is { WallpaperIds.Length: > 0 } &&
          !selected.WallpaperIds.Any(available.ContainsKey) && _backgroundRefresh is { IsCompleted: false })
      {
        await _backgroundRefresh;
        token.ThrowIfCancellationRequested();
        selected = PickList();
        available = _items.Where(item => item.CanApply).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
      }
      if (automatic && (!Enabled || playback != _playbackRevision)) return null;
      playback = _playbackRevision;
      // Equal display names can belong to different projects. Resolve the
      // live framing identity before advancing, just as the gallery does.
      var activeId = ResolveActive(status, available.Values)?.Id;
      if (_current != activeId)
      {
        _current = activeId;
        _currentMode = null;
      }
      var candidates = await CandidateIdsAsync(selected, available, token);
      if (playback != _playbackRevision) return null;
      var shuffle = selected?.Id == WallpaperPlaylist.FavoritesId ? _favoriteShuffle : _shuffle;
      var order = GallerySorting.OrderedCandidates(candidates, _current, selected?.Shuffle ?? _settings.AllRotationShuffle, shuffle);
      foreach (var id in order)
      {
        token.ThrowIfCancellationRequested();
        if (_playbackRevision != playback) return null;
        if ((selected?.Shuffle ?? _settings.AllRotationShuffle) && shuffle.Count > 0 && shuffle.Peek() == id) shuffle.Dequeue();
        try
        {
          var item = available[id];
          StatusChanged?.Invoke($"正在准备 · {item.Title}");
          item = item with { ApplyMode = await _service.ApplyGalleryWallpaperAsync(item, token) };
          SetCurrent(item, automatic ? null : active ? NextTarget.Active : favorites ? NextTarget.Favorites : NextTarget.Selected);
          return item;
        }
        // The client connection is common to every wallpaper. Trying all
        // remaining items would enqueue the same failed launch repeatedly.
        catch (SkinConnectionException error)
        {
          if (!_disposed && !automatic) ConnectionFailed?.Invoke(error);
          if (!_disposed) StatusChanged?.Invoke("皮肤未连接");
          return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
          if (!automatic) StatusChanged?.Invoke($"无法播放 · {available[id].Title}");
        }
      }
      StatusChanged?.Invoke("没有找到可播放的下一张壁纸。");
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception) { if (!_disposed) StatusChanged?.Invoke("读取壁纸库失败。"); }
    finally { EndSwitch(retry && playback == _playbackRevision); }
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

  private bool PlaybackSuspended()
  {
    var playback = _service.GetPlaybackPreferences();
    return playback.Paused || playback.Focused;
  }

  internal void ObservePlayback(bool running)
  {
    if (_disposed) return;
    var previouslyRunning = _observedPlaying;
    _observedPlaying = running;
    if (_busy) return;
    if (!running && _hintId is null && _nextHint is null)
    {
      _candidateRevision++;
      QueuePreload(null);
    }
    else if (running && Enabled && _retryDelay != 0)
    {
      // Resume a deferred tick promptly without resetting a normal interval.
      _retryDelay = 0;
      Restart(250);
    }
    else if (running && previouslyRunning == false && (_recentNext || _prepareDue))
    {
      PrepareCandidate();
    }
  }

  // Retarget only after the choice is stable. Reusing the same item across
  // hover, recent-switch and scheduled preparation keeps its host alive.
  private void QueuePreload(WallpaperEngineGalleryItem? item)
  {
    if (item is null)
    {
      _preloadDebounce.Stop();
      _queuedPreload = null;
      if (_issuedPreload is not null)
      {
        _issuedPreload = null;
        _service.PreloadGalleryWallpaper(null);
      }
      return;
    }
    if (Equals(item, _issuedPreload))
    {
      _preloadDebounce.Stop();
      _queuedPreload = item;
      return;
    }
    if (Equals(item, _queuedPreload) && _preloadDebounce.Enabled) return;
    _queuedPreload = item;
    _preloadDebounce.Stop();
    _preloadDebounce.Start();
  }

  private async void PrepareCandidate()
  {
    if (_disposed || _busy) return;
    int revision = ++_candidateRevision;
    if (_scenePreviewActive)
    {
      // A visible, interactive scene takes priority over speculative hosts.
      QueuePreload(null);
      return;
    }
    if (_hintId is not null && _hintId != _current)
    {
      QueuePreload(_items.FirstOrDefault(item => item.Id == _hintId && item.CanApply));
      return;
    }
    if (_nextHint is null)
    {
      if ((!Enabled || !_prepareDue) && !_recentNext)
      {
        QueuePreload(null);
        return;
      }
      try
      {
        var ready = await Task.Run(() => !PlaybackSuspended() &&
          _service.GetStatus() is { WatcherRunning: true, Paused: false }, _lifetime.Token);
        if (_disposed || _busy || revision != _candidateRevision) return;
        if (!ready) { QueuePreload(null); return; }
        if (_items.Length == 0)
        {
          // A hidden sign-in launch should not scan Steam while playback is
          // paused. The normal deadline still loads on demand if not ready.
          if (_backgroundRefresh is null || _backgroundRefresh.IsCompleted)
            _backgroundRefresh = RefreshLibraryInBackgroundAsync(_lifetime.Token);
          return;
        }
      }
      catch (OperationCanceledException) when (_disposed) { return; }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
      {
        return; // Preloading is optional. The live switch will verify again.
      }
    }
    var available = _items.Where(item => item.CanApply).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
    var target = _nextHint ?? (_recentNext ? _recentTarget : NextTarget.Active);
    var selected = target switch
    {
      NextTarget.Favorites => Favorites,
      NextTarget.Selected => SelectedPlaylist,
      _ => Current,
    };
    string[] candidates;
    try { candidates = await CandidateIdsAsync(selected, available, _lifetime.Token); }
    catch (OperationCanceledException) when (_disposed) { return; }
    if (_disposed || _busy || revision != _candidateRevision) return;
    var shuffle = selected?.Id == WallpaperPlaylist.FavoritesId ? _favoriteShuffle : _shuffle;
    var next = GallerySorting.OrderedCandidates(candidates, _current, selected?.Shuffle ?? _settings.AllRotationShuffle, shuffle).FirstOrDefault();
    QueuePreload(next is not null ? available[next] : null);
  }

  public void Dispose()
  {
    if (_disposed) return;
    _disposed = true;
    _lifetime.Cancel();
    _inventoryLoads.Dispose();
    _service.PreloadGalleryWallpaper(null);
    _recentNextTimer.Dispose();
    _preloadDebounce.Dispose();
    _timer.Dispose();
    _prepareTimer.Dispose();
    _hintExpiry.Dispose();
    if (_ownsCatalog) _catalog.Dispose();
    _lifetime.Dispose();
  }
}
