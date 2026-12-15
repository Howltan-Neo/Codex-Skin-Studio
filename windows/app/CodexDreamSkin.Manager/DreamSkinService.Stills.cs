using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

internal sealed partial class DreamSkinService
{
  // Only composed scenes go into this cache. Plain layers already have
  // thumbnail levels in the package. Keep encoded bytes, never live decoders,
  // GPU surfaces or a scene host for a still preview.
  private readonly record struct StillKey(string Path, long Length, DateTime Written, long WidgetRevision);
  private readonly LinkedList<(StillKey Key, byte[] Jpeg)> _stills = [];
  private int _stillBytes;
  private const int StillBudget = 8 * 1024 * 1024;

  // The applied background file is an immutable first frame. After a toggle
  // it can differ from both the running scene and its saved widget profile.
  internal (bool Compose, StudioSceneHost? Live) WidgetStill(WallpaperEngineGalleryItem item)
  {
    if (item.ScenePath is not { } source) return (false, null);
    var live = _sceneLifetime.WidgetPreview(WallpaperAppearance.Identity(source));
    return (live is not null || SceneWidgetStore.Revision(_runtime.StateRoot, source) != 0, live);
  }

  private void RememberFrame(StillKey key, byte[] jpeg)
  {
    if (jpeg.Length > StillBudget) return;
    while (_stills.Last is { } last && (_stills.Count >= 18 || _stillBytes + jpeg.Length > StillBudget))
    {
      _stillBytes -= last.Value.Jpeg.Length;
      _stills.RemoveLast();
    }
    _stills.AddFirst((key, jpeg));
    _stillBytes += jpeg.Length;
  }

  private static BitmapSource DecodeFrame(byte[] jpeg, int edge)
  {
    using var stream = new MemoryStream(jpeg, writable: false);
    return WallpaperMediaView.DecodeImage(stream, edge);
  }

  private static byte[] ReadFrame(string path)
  {
    using var stream = File.OpenRead(path);
    if (stream.Length is < 16 or > 10 * 1024 * 1024) throw new InvalidDataException("场景图像尺寸无效。");
    var data = new byte[stream.Length];
    stream.ReadExactly(data);
    if (data[0] != 0xff || data[1] != 0xd8 || data[^2] != 0xff || data[^1] != 0xd9)
      throw new InvalidDataException("场景帧格式无效。");
    return data;
  }

  // A visible thumbnail may borrow the inspection slot only while no user
  // preview needs it. Register the foreground waiter *before* interrupting a
  // background read, so rapid selection cannot starve behind the gallery.
  private readonly object _posterLock = new();
  private CancellationTokenSource? _posterJob;
  private int _previewWaiters;
  private readonly LinkedList<(StillKey Key, byte[] Jpeg)> _posters = [];
  private int _posterBytes;

  private async Task TakeInspectorAsync(CancellationToken token)
  {
    token.ThrowIfCancellationRequested();
    Task wait;
    lock (_posterLock)
    {
      _previewWaiters++;
      wait = _inspectorSlot.WaitAsync(token);
      if (_posterJob is { } job) _ = job.CancelAsync();
    }
    try { await wait.ConfigureAwait(false); }
    finally { lock (_posterLock) _previewWaiters--; }
  }

  internal BitmapSource? ReadCachedPoster(WallpaperEngineGalleryItem item)
  {
    try
    {
      var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item));
      if (path is null) return null;
      var file = new FileInfo(path);
      return ScenePosterCache.Read(_runtime.StateRoot, ScenePosterCache.FileKey(path, file.Length, file.LastWriteTimeUtc,
        SceneWidgetStore.Revision(_runtime.StateRoot, path)));
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
  }

  internal async Task<BitmapSource?> ReadGalleryStillAsync(WallpaperEngineGalleryItem item, CancellationToken token)
  {
    const int edge = 480;
    while (true)
    {
      using var job = CancellationTokenSource.CreateLinkedTokenSource(token);
      await _inspectorSlot.WaitAsync(token).ConfigureAwait(false);
      try
      {
        lock (_posterLock)
        {
          if (_previewWaiters != 0) continue;
          _posterJob = job;
        }
        return await Task.Run(async () =>
        {
          var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item))
            ?? throw new InvalidDataException("无法读取场景素材。");
          var file = new FileInfo(path);
          var key = new StillKey(path, file.Length, file.LastWriteTimeUtc, SceneWidgetStore.Revision(_runtime.StateRoot, path));
          foreach (var entry in _stills)
            if (entry.Key == key) return DecodeFrame(entry.Jpeg, edge);
          for (var node = _posters.First; node is not null; node = node.Next)
          {
            if (node.Value.Key != key) continue;
            _posters.Remove(node);
            _posters.AddFirst(node);
            return DecodeFrame(node.Value.Jpeg, edge);
          }
          string diskKey = ScenePosterCache.FileKey(key.Path, key.Length, key.Written, key.WidgetRevision);
          if (ScenePosterCache.Read(_runtime.StateRoot, diskKey) is { } cached) return cached;
          using var timeout = CancellationTokenSource.CreateLinkedTokenSource(job.Token);
          timeout.CancelAfter(TimeSpan.FromSeconds(12));
          byte[]? data = null;
          await using (var host = new StudioSceneHost(_runtime, _sceneLifetime))
          {
            await host.InspectAsync(path, edge, frame =>
            {
              data = frame.CopyJpeg();
              return Task.CompletedTask;
            }, timeout.Token, firstOnly: true).ConfigureAwait(false);
          }
          job.Token.ThrowIfCancellationRequested();
          file.Refresh();
          if (data is null || !file.Exists || file.Length != key.Length || file.LastWriteTimeUtc != key.Written)
            return null;
          // Compressed 480px stills survive repeated viewport changes without
          // retaining a renderer, a pixel buffer or any reusable file handle.
          while (_posters.Last is { } last && (_posters.Count >= 128 || _posterBytes + data.Length > 4 * 1024 * 1024))
          {
            _posterBytes -= last.Value.Jpeg.Length;
            _posters.RemoveLast();
          }
          ScenePosterCache.Save(_runtime.StateRoot, diskKey, data);
          _posters.AddFirst((key, data));
          _posterBytes += data.Length;
          return DecodeFrame(data, edge);
        }, job.Token).ConfigureAwait(false);
      }
      catch (Exception) when (job.IsCancellationRequested)
      {
        token.ThrowIfCancellationRequested();
        // A user-initiated preview preempted this thumbnail. Recheck once the
        // inspector is free. The caller cancels as soon as the item leaves.
      }
      finally
      {
        lock (_posterLock) { if (ReferenceEquals(_posterJob, job)) _posterJob = null; }
        _inspectorSlot.Release();
      }
    }
  }

  // Called from the preview queue, never during the gallery scan. Serialize
  // one-shot renderers with live inspection and give existing preflight work
  // first refusal. Borrowing a JPEG never commits or takes over a warm scene.
  internal async Task<BitmapSource> ReadComposedSceneAsync(WallpaperEngineGalleryItem item, int edge,
    CancellationToken token)
  {
    await TakeInspectorAsync(token).ConfigureAwait(false);
    try
    {
      return await Task.Run(async () =>
      {
        var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item))
          ?? throw new InvalidDataException("无法读取场景素材。");
        var file = new FileInfo(path);
        var key = new StillKey(path, file.Length, file.LastWriteTimeUtc, SceneWidgetStore.Revision(_runtime.StateRoot, path));
        for (var node = _stills.First; node is not null; node = node.Next)
        {
          if (node.Value.Key != key) continue;
          _stills.Remove(node);
          _stills.AddFirst(node);
          return DecodeFrame(node.Value.Jpeg, edge);
        }
        // On hover, the normal apply path starts preparing a scene at 350 ms.
        // Wait only on a cold cache miss so skipped rows do not launch hosts.
        await Task.Delay(285, token).ConfigureAwait(false);
        PreloadedScene? warm;
        lock (_preloadLock)
        {
          warm = _preload is { Host: not null } candidate && candidate.Path == path &&
            candidate.Length == key.Length && candidate.Modified == key.Written ? candidate : null;
        }
        byte[]? data = null;
        if (warm?.Host is { } ready)
        {
          try
          {
            await warm.Ready.WaitAsync(token).ConfigureAwait(false);
            data = ReadFrame(ready.FirstFrame);
          }
          catch (Exception) when (!token.IsCancellationRequested)
          {
            // Hover changed or the wallpaper was applied during the read.
          }
        }
        if (data is null)
        {
          token.ThrowIfCancellationRequested();
          await using var host = new StudioSceneHost(_runtime, _sceneLifetime);
          await host.StartAsync(path, token).ConfigureAwait(false);
          token.ThrowIfCancellationRequested();
          data = ReadFrame(host.FirstFrame);
        }
        token.ThrowIfCancellationRequested();
        file.Refresh();
        if (!file.Exists || file.Length != key.Length || file.LastWriteTimeUtc != key.Written)
          throw new IOException("场景已更新，请重新预览。");
        var image = DecodeFrame(data, edge);
        token.ThrowIfCancellationRequested();
        RememberFrame(key, data);
        return image;
      }, token).ConfigureAwait(false);
    }
    finally { _inspectorSlot.Release(); }
  }
}
