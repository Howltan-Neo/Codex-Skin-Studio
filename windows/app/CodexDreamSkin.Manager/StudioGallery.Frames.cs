namespace CodexDreamSkin.Manager;

internal sealed partial class StudioGallery
{
  private string? _frameId;
  private CancellationTokenSource? _frameRead;

  private bool FrameInView(string id)
  {
    int index = Index(id);
    return IsAvailable && index >= _grid.First(_offset) && index < _grid.Limit(_offset) &&
      _covers.TryGetValue(id, out var cover) && cover.Picture.Tag is GalleryImageKind.Pending;
  }

  private void StopGalleryFrame()
  {
    var read = _frameRead;
    _frameId = null;
    _frameRead = null;
    _completeRange = null;
    if (read is not null) _ = read.CancelAsync();
  }

  private void QueueGalleryFrame()
  {
    if (!IsAvailable || ResolveFrame is null || _frameRead is not null || _scrollStart != 0 || _dragBar) return;
    for (int i = _grid.First(_offset), end = _grid.Limit(_offset); i < end; i++)
    {
      if (Item(i) is not { ScenePath: not null } item || !FrameInView(item.Id)) continue;
      _ = GetGalleryFrameAsync(item);
      return;
    }
  }

  private async Task GetGalleryFrameAsync(WallpaperEngineGalleryItem item)
  {
    var resolve = ResolveFrame!;
    using var read = new CancellationTokenSource();
    _frameId = item.Id;
    _frameRead = read;
    bool Current() => ReferenceEquals(_frameRead, read) && !read.IsCancellationRequested && FrameInView(item.Id);
    bool failed = false;
    try
    {
      // Two ordinary thumbnail decoders remain free while this optional,
      // single-shot renderer waits for a settled viewport.
      await Task.Delay(210, read.Token);
      if (!Current() || _scrollStart != 0 || _dragBar) return;
      var source = await resolve(item, read.Token);
      if (!Current()) return;
      if (source is null || !SetPoster(item.Id, source)) failed = true;
    }
    catch (Exception) { failed = Current(); }
    finally
    {
      if (Current() && failed)
      {
        var entry = _covers[item.Id];
        if (entry.Picture.Width <= 8)
        {
          RemoveCover(entry);
          _unavailable.Add(item.Id);
        }
        else entry.Picture.Tag = GalleryImageKind.Cover;
        RedrawId(item.Id);
      }
      if (ReferenceEquals(_frameRead, read)) { _frameRead = null; _frameId = null; }
      if (IsAvailable)
      {
        _completeRange = null;
        RequestCovers();
      }
    }
  }
}
