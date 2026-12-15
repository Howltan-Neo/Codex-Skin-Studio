namespace CodexDreamSkin.Manager;

internal sealed partial class DreamSkinService
{
  // A tray-only launch never opens the gallery. Use only the catalog's
  // metadata, without decoding covers, scanning local folders or retaining
  // a second inventory in the background.
  internal async Task<WallpaperEngineGalleryItem?> FindTraySceneAsync(
    DreamSkinStatus expected, CancellationToken token)
  {
    if (!expected.MayBeScenePoster || _disposed || token.IsCancellationRequested ||
        !File.Exists(Path.Combine(_runtime.StudioSceneRoot, "webwallgl.global.min.js")) ||
        File.Exists(Path.Combine(_runtime.StateRoot, "studio-scene-active.json")) ||
        GetPlaybackPreferences() != (false, false) || GetActivePreviewImage(expected) is null) return null;
    var catalog = await ListWallpaperEngineGalleryAsync(token).ConfigureAwait(false);
    token.ThrowIfCancellationRequested();
    var item = expected.MatchPublishedScene(catalog.Items);
    if (item is null) return null;
    var current = GetStatus();
    return current.MatchesScenePoster(item) && expected.HasSameWallpaper(current) ? item : null;
  }

  // After a manager upgrade, the saved poster is still the watcher's media
  // revision, but the old frame producer has exited. Rejoin that exact poster
  // without reapplying a wallpaper or overwriting the user's current config.
  // null means playback is temporarily suspended and can be retried on resume.
  internal Task<bool?> TryResumePublishedSceneAsync(WallpaperEngineGalleryItem item, DreamSkinStatus expected,
    CancellationToken token) => Task.Run<bool?>(async () =>
  {
    StudioSceneHost? candidate = null;
    try
    {
      if (!expected.MatchesScenePoster(item) || _disposed || token.IsCancellationRequested ||
          !File.Exists(Path.Combine(_runtime.StudioSceneRoot, "webwallgl.global.min.js")) ||
          File.Exists(Path.Combine(_runtime.StateRoot, "studio-scene-active.json"))) return false;
      if (GetPlaybackPreferences() != (false, false)) return null;
      var source = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item));
      var poster = GetActivePreviewImage(expected);
      if (source is null || poster is null || !source.Equals(item.ScenePath, StringComparison.OrdinalIgnoreCase))
        return false;
      var snapshot = new FileInfo(source);
      long size = snapshot.Length;
      var modified = snapshot.LastWriteTimeUtc;
      var committed = File.GetLastWriteTimeUtc(poster);
      if (modified > committed) return false;

      candidate = new StudioSceneHost(_runtime, _sceneLifetime);
      await candidate.StartAsync(source, token);
      // Only the short validation/publication step shares the apply lane. A
      // user switch during startup always wins, including same-title scenes.
      return await RunWallpaperChangeAsync<bool?>(() =>
      {
        token.ThrowIfCancellationRequested();
        var current = GetStatus();
        snapshot.Refresh();
        if (_sceneStream is not null || _studioScene is not null || !expected.HasSameWallpaper(current) ||
            !current.MatchesScenePoster(item) || GetActivePreviewImage(current) != poster ||
            File.GetLastWriteTimeUtc(poster) != committed || !snapshot.Exists ||
            snapshot.Length != size || snapshot.LastWriteTimeUtc != modified || !candidate.IsReady ||
            WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item)) != source)
          return Task.FromResult<bool?>(false);
        if (GetPlaybackPreferences() != (false, false)) return Task.FromResult<bool?>(null);
        candidate.Publish(poster);
        _studioScene = candidate;
        candidate = null;
        return Task.FromResult<bool?>(true);
      }, token);
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or
      OperationCanceledException or TimeoutException or System.ComponentModel.Win32Exception or
      NotSupportedException or UnauthorizedAccessException or System.Security.SecurityException)
    {
      // A missing or already replaced scene leaves the verified still intact.
      return false;
    }
    finally { candidate?.Dispose(); }
  });
}
