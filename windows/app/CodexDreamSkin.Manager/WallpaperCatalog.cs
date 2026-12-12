namespace CodexDreamSkin.Manager;

internal sealed class WallpaperCatalog : IDisposable
{
  private readonly object _sync = new();
  private readonly SemaphoreSlim _loading = new(1, 1);
  private readonly List<FileSystemWatcher> _watchers = [];
  private WallpaperItem[]? _items;
  private string? _library, _source;
  private int _generation;
  private DateTime _loaded;
  private bool _disposed;
  private static readonly HashSet<string> ImageExtensions =
    new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif" };
  private static readonly HashSet<string> VideoExtensions =
    new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".webm" };

  public static bool IsSupported(string path)
  {
    var extension = Path.GetExtension(path);
    return ImageExtensions.Contains(extension) || VideoExtensions.Contains(extension);
  }

  public static WallpaperKind GetKind(string path) =>
    VideoExtensions.Contains(Path.GetExtension(path)) ? WallpaperKind.Video : WallpaperKind.Image;

  public async Task<IReadOnlyList<WallpaperItem>> LoadSourcesAsync(AppSettings settings, string? search,
    CancellationToken token, bool refresh = false, int maxResults = 500)
  {
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResults);
    var library = settings.LibraryPath;
    var source = settings.WallpaperSourcePath;
    await _loading.WaitAsync(token);
    try
    {
      WallpaperItem[]? items;
      int generation;
      lock (_sync)
      {
        if (_disposed) throw new ObjectDisposedException(nameof(WallpaperCatalog));
        if (refresh || !string.Equals(_library, library, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_source, source, StringComparison.OrdinalIgnoreCase) ||
            DateTime.UtcNow - _loaded > TimeSpan.FromMinutes(3)) _items = null;
        items = _items;
        generation = _generation;
      }
      if (items is null)
      {
        var watchable = await Task.Run(() => ResetWatchers(library, source), token);
        lock (_sync) generation = _generation;
        var local = await ScanAsync(library, null, token, false);
        var external = string.IsNullOrWhiteSpace(source) || string.Equals(source, library, StringComparison.OrdinalIgnoreCase)
          ? Array.Empty<WallpaperItem>() : await ScanAsync(source, null, token, false);
        token.ThrowIfCancellationRequested();
        items = await Task.Run(() => local.Concat(external).DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
          .OrderByDescending(item => item.LastWriteTime).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
          .ToArray(), token);
        token.ThrowIfCancellationRequested();
        lock (_sync)
        {
          if (watchable && !_disposed && generation == _generation)
          {
            _items = items;
            _library = library;
            _source = source;
            _loaded = DateTime.UtcNow;
          }
        }
      }
      token.ThrowIfCancellationRequested();
      if (string.IsNullOrWhiteSpace(search) && items.Length <= maxResults) return items;
      return await Task.Run<IReadOnlyList<WallpaperItem>>(() =>
      {
        var normalized = search?.Trim();
        var matches = new List<WallpaperItem>(Math.Min(maxResults, items.Length));
        foreach (var item in items)
        {
          token.ThrowIfCancellationRequested();
          if (!string.IsNullOrWhiteSpace(normalized) &&
              !item.Name.Contains(normalized, StringComparison.CurrentCultureIgnoreCase) &&
              !item.Path.Contains(normalized, StringComparison.CurrentCultureIgnoreCase)) continue;
          matches.Add(item);
          if (matches.Count == maxResults) break;
        }
        return matches;
      }, token);
    }
    finally { _loading.Release(); }
  }

  private bool ResetWatchers(string library, string? source)
  {
    lock (_sync)
    {
      foreach (var watcher in _watchers) watcher.Dispose();
      _watchers.Clear();
      if (_disposed) return false;
      try
      {
        foreach (var path in new[] { library, source }.Where(path => !string.IsNullOrWhiteSpace(path))
          .Distinct(StringComparer.OrdinalIgnoreCase))
        {
          if (!Directory.Exists(path)) return false;
          var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path!));
          var parent = Path.GetDirectoryName(fullPath);
          // A volume root has no parent. Its own watcher is sufficient because the
          // root cannot be replaced by renaming a directory in a parent folder.
          if (!string.IsNullOrEmpty(parent))
          {
            var parentWatcher = new FileSystemWatcher(parent, Path.GetFileName(fullPath))
            { NotifyFilter = NotifyFilters.DirectoryName };
            parentWatcher.Created += OnChanged;
            parentWatcher.Deleted += OnChanged;
            parentWatcher.Renamed += OnChanged;
            parentWatcher.Error += OnError;
            _watchers.Add(parentWatcher);
            parentWatcher.EnableRaisingEvents = true;
          }
          var watcher = new FileSystemWatcher(fullPath)
          {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes
          };
          watcher.Changed += OnChanged;
          watcher.Created += OnChanged;
          watcher.Deleted += OnChanged;
          watcher.Renamed += OnChanged;
          watcher.Error += OnError;
          _watchers.Add(watcher);
          watcher.EnableRaisingEvents = true;
        }
        return true;
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
      {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
        return false;
      }
    }
  }

  private void Invalidate() { lock (_sync) { _generation++; _items = null; } }
  private void OnChanged(object sender, FileSystemEventArgs args) => Invalidate();
  private void OnError(object sender, ErrorEventArgs args) => Invalidate();

  public void Dispose()
  {
    lock (_sync)
    {
      _disposed = true;
      _items = null;
      foreach (var watcher in _watchers) watcher.Dispose();
      _watchers.Clear();
    }
  }

  public Task<IReadOnlyList<WallpaperItem>> LoadAsync(
    string libraryPath,
    string? search,
    CancellationToken cancellationToken = default)
  {
    return ScanAsync(libraryPath, search, cancellationToken, true);
  }

  private Task<IReadOnlyList<WallpaperItem>> ScanAsync(string libraryPath, string? search,
    CancellationToken cancellationToken, bool limit)
  {
    return Task.Run<IReadOnlyList<WallpaperItem>>(() =>
    {
      if (!Directory.Exists(libraryPath))
      {
        return Array.Empty<WallpaperItem>();
      }

      var options = new EnumerationOptions
      {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
      };
      var normalizedSearch = search?.Trim();
      var items = new List<WallpaperItem>();
      foreach (var info in new DirectoryInfo(libraryPath).EnumerateFiles("*", options))
      {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported(info.Name))
        {
          continue;
        }

        var path = info.FullName;
        var name = Path.GetFileNameWithoutExtension(info.Name);
        if (!string.IsNullOrWhiteSpace(normalizedSearch) &&
            !name.Contains(normalizedSearch, StringComparison.CurrentCultureIgnoreCase) &&
            !path.Contains(normalizedSearch, StringComparison.CurrentCultureIgnoreCase))
        {
          continue;
        }

        try
        {
          items.Add(new WallpaperItem(
            info.FullName,
            name,
            info.Extension.ToUpperInvariant(),
            GetKind(info.FullName),
            info.Length,
            info.LastWriteTime));
        }
        catch (IOException)
        {
          // A single file changing during discovery must not hide the rest of the library.
        }
      }

      if (!limit) return items.ToArray();
      return items.OrderByDescending(item => item.LastWriteTime)
        .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
        .Take(500).ToArray();
    }, cancellationToken);
  }
}
