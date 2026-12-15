using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private CancellationTokenSource? _stillLoad;
  private bool _sceneStillReady;
  private bool CanFrameSource => _framingReady && _gallerySelection switch
  {
    { ScenePath: not null } => _sceneStillReady || _hasSceneFrame,
    { Source: "saved-theme" } => true,
    { Type: "scene" or "video", ApplyMode: "preview" or "animated-preview" } => false,
    _ => true,
  };

  private void CancelStill()
  {
    _stillLoad?.Cancel();
    _stillLoad = null;
  }

  private async Task RestoreSceneStillAsync(WallpaperEngineGalleryItem item, int generation,
    CancellationToken selection, bool widgetRefresh = false)
  {
    CancelStill();
    using var load = CancellationTokenSource.CreateLinkedTokenSource(selection);
    var token = load.Token;
    _stillLoad = load;
    bool Current() => !token.IsCancellationRequested && !_disposed && !_previewSuspended &&
      generation == _previewGeneration && _gallerySelection?.Id == item.Id && _inspecting is null;
    int edge = PreviewPixels;
    var active = _activeItem?.Id == item.Id && _lastStatus?.ActiveTheme == item.Title ? _lastStatus : null;
    try
    {
      // Keep the existing frame on screen when refining for a larger canvas.
      bool refining = _sceneStillReady && _preview.HasMedia;
      if (widgetRefresh) await Task.Delay(140, token);
      if (!refining)
      {
        _selectionMeta.Text = "实时场景 · 正在读取原画…";
        await Task.Delay(95, token);
      }
      BitmapSource? frame;
      bool proxy = false;
      await _previewDecode.WaitAsync(token);
      try
      {
        frame = await Task.Run(async () =>
        {
          var (compose, live) = _service.WidgetStill(item);
          if (widgetRefresh || compose)
          {
            // For larger crop or focus views keep the original full-size
            // composition. The inspector can reuse the current scene's pipe.
            return live is not null && edge <= 1280 ? await live.ReadWidgetStillAsync(token) : null;
          }
          if (active?.FramingIdentity is { Length: 64 } stamp && item.ScenePath is { } source &&
              string.Equals(stamp, WallpaperRotation.MediaIdentity(source), StringComparison.OrdinalIgnoreCase) &&
              _service.GetActivePreviewImage(active) is { } applied)
          {
            try
            {
              // Older applied fallbacks can share the scene identity yet be
              // square cover art. They must never enter the crop editor.
              if (WallpaperEngineReferenceCatalog.GetGalleryFile(item, source, WallpaperEngineReferenceCatalog.SceneLimit(item)) is { } path)
              {
                var canvas = SceneStreamResolution.ForStudioPackage(path);
                var image = WallpaperMediaView.DecodeImage(applied, edge);
                double scale = image.PixelWidth / (double)canvas.Width;
                if (Math.Abs(canvas.Height * scale - image.PixelHeight) <= Math.Max(2, image.PixelHeight * .003))
                  return image;
              }
            }
            catch (Exception e) when (e is IOException or NotSupportedException or InvalidDataException or
              System.Runtime.InteropServices.ExternalException) { }
          }
          var direct = SceneArtwork.TryLoad(item, edge, token);
          if (direct is not null || refining) return direct;
          var quick = _service.ReadCachedPoster(item) ?? SceneArtwork.TryThumbnail(item, 512, token);
          proxy = quick is not null;
          return quick;
        }, token);
      }
      finally { _previewDecode.Release(); }
      if (!Current()) return;
      if (proxy && frame is not null)
      {
        // This is the same complete canvas as the final renderer. Let the
        // user position it immediately while the detailed frame is prepared.
        _sceneStillReady = true;
        _previewDetail = Math.Max(frame.PixelWidth, frame.PixelHeight);
        _preview.ShowImage(frame, () => _ = RestoreGalleryImageAsync(item, selection));
        _selectionMeta.Text = "实时场景 · 正在细化原画…";
        _refreshStudioSettings?.Invoke();
      }
      if (frame is null || proxy)
      {
        if (!refining && !proxy) _selectionMeta.Text = "实时场景 · 正在合成画面…";
        frame = await _service.ReadComposedSceneAsync(item, edge, token);
        if (!Current()) return;
      }
      _sceneStillReady = true;
      _hasSceneFrame = false;
      _previewDetail = edge;
      _selectionMeta.Text = "实时场景 · 原画预览";
      _preview.ShowImage(frame, () => _ = RestoreGalleryImageAsync(item, selection));
      _swatches.Sample(frame, selection);
      if (!_localLibraryButton.StudioSelected) _embeddedGallery?.SetPoster(item.Id, frame);
      else if (_selectedWallpaper is { } local) _libraryGrid.SetPoster(WallpaperRotation.MediaIdentity(local.Path), frame);
      _refreshStudioSettings?.Invoke();
      if (edge < PreviewPixels && (_editingCrop || _focusPreview))
      {
        _stillLoad = null;
        RefinePreview();
      }
    }
    catch (Exception) when (!Current()) { }
    catch (Exception)
    {
      if (_sceneStillReady && _preview.HasMedia)
      {
        _selectionMeta.Text = "实时场景 · 完整画布，高清帧不可用";
        return;
      }
      _sceneStillReady = false;
      _selectionMeta.Text = "原画不可用 · 仅显示封面";
      BitmapSource? fallback = null;
      try { fallback = await Task.Run(() => DecodeGalleryPreview(item, null, 640), token); }
      catch (Exception) { }
      if (!Current()) return;
      // A cover is still useful for identification. Never let the framing
      // editor mistake a different aspect ratio for the authored canvas.
      if (fallback is null) _preview.ShowStatus("无法读取场景，请刷新或尝试试播");
      else _preview.ShowImage(fallback, () => _ = RestoreGalleryImageAsync(item, selection));
      _refreshStudioSettings?.Invoke();
    }
    finally { if (ReferenceEquals(load, _stillLoad)) _stillLoad = null; }
  }
}
