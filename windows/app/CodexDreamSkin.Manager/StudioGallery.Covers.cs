using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CodexDreamSkin.Manager;

internal enum GalleryImageKind { Pending, Cover }

internal sealed partial class StudioGallery
{
  private sealed record Cover(Bitmap Picture, LinkedListNode<string> Node, int Bytes,
    int TargetWidth, bool NativePoster, Bitmap? Surround);
  private readonly Dictionary<string, Cover> _covers = new(StringComparer.OrdinalIgnoreCase);
  private readonly LinkedList<string> _recent = new();
  private readonly HashSet<string> _reading = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _unavailable = new(StringComparer.OrdinalIgnoreCase);
  private int _generation, _cacheBytes;
  private bool _scheduled;
  private (int First, int Limit, int Width, bool Scrolling)? _completeRange;
  private int _coverWidth;

  private void ClearCovers()
  {
    _generation++;
    StopGalleryFrame();
    _completeRange = null;
    foreach (var entry in _covers.Values) { entry.Picture.Dispose(); entry.Surround?.Dispose(); }
    _covers.Clear(); _recent.Clear(); _unavailable.Clear();
    _cacheBytes = 0;
  }

  // Return the complete, aspect-preserving raster for an immediate preview.
  internal System.Windows.Media.Imaging.BitmapSource? Poster(string id)
  {
    if (Cached(id) is not { } cover || cover.Tag is GalleryImageKind) return null;
    var bounds = new Rectangle(Point.Empty, cover.Size);
    BitmapData? pixels = null;
    try
    {
      pixels = cover.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
      if (pixels.Stride <= 0) return null;
      var source = System.Windows.Media.Imaging.BitmapSource.Create(cover.Width, cover.Height, 96, 96,
        System.Windows.Media.PixelFormats.Bgr24, null, pixels.Scan0, pixels.Stride * pixels.Height, pixels.Stride);
      source.Freeze();
      return source;
    }
    catch (Exception e) when (e is ArgumentException or InvalidOperationException or
        System.Runtime.InteropServices.ExternalException or NotSupportedException)
    { return null; }
    finally { if (pixels is not null) cover.UnlockBits(pixels); }
  }

  private Bitmap? Cached(string id)
  {
    if (!_covers.TryGetValue(id, out var found)) return null;
    if (_recent.First != found.Node)
    {
      _recent.Remove(found.Node);
      _recent.AddFirst(found.Node);
    }
    return found.Picture;
  }

  // Called on the UI thread when a full frame arrives for an item still on
  // screen. Keep only a bounded thumbnail, not the full decoded source.
  internal bool SetPoster(string id, System.Windows.Media.Imaging.BitmapSource source)
  {
    int index = Index(id);
    if (!IsAvailable || index < _grid.First(_offset) || index >= _grid.Limit(_offset) ||
        source is null || !source.IsFrozen || source.PixelWidth < 1 || source.PixelHeight < 1) return false;
    Bitmap? bitmap = null;
    try
    {
      int targetWidth = Math.Max(_coverWidth, 384);
      bitmap = ThumbnailFromSource(source, new Size(targetWidth, targetWidth * 2 / 3));
      if (_frameId == id) StopGalleryFrame();
      PutCover(id, bitmap, targetWidth, nativePoster: true);
      bitmap = null;
      _unavailable.Remove(id);
      _completeRange = null;
      TrimCovers();
      Redraw(index);
      return true;
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or
        System.Runtime.InteropServices.ExternalException or NotSupportedException or OutOfMemoryException)
    { return false; }
    finally { bitmap?.Dispose(); }
  }

  internal static Bitmap ThumbnailFromSource(System.Windows.Media.Imaging.BitmapSource source, Size size)
  {
    double scale = Math.Min(1d, Math.Min(size.Width / (double)source.PixelWidth, size.Height / (double)source.PixelHeight));
    var reduced = scale < .999 ? new System.Windows.Media.Imaging.TransformedBitmap(source,
      new System.Windows.Media.ScaleTransform(scale, scale)) : source;
    var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(reduced,
      System.Windows.Media.PixelFormats.Bgr24, null, 0);
    int width = converted.PixelWidth, height = converted.PixelHeight;
    var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
    try
    {
      var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
      try { converted.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * height, data.Stride); }
      finally { bitmap.UnlockBits(data); }
      return bitmap;
    }
    catch { bitmap.Dispose(); throw; }
  }

  private void PutCover(string id, Bitmap bitmap, int targetWidth, bool nativePoster)
  {
    if (_covers.TryGetValue(id, out var existing)) RemoveCover(existing);
    int bytes = ((bitmap.Width * 3 + 3) & ~3) * bitmap.Height;
    // Only create this 12px colour field for non-wide material or a short
    // loading state. Retain the full, unpadded image for selection and zoom.
    var ambient = bitmap.Tag is GalleryImageKind.Pending || Math.Abs(bitmap.Width * 9 - bitmap.Height * 16) > 16
      ? CreateSurround(bitmap) : null;
    if (ambient is not null) bytes += ambient.Height * ambient.Width * 3;
    _covers.Add(id, new Cover(bitmap, _recent.AddFirst(id), bytes, targetWidth, nativePoster, ambient));
    _cacheBytes += bytes;
  }

  private static Bitmap CreateSurround(Bitmap source)
  {
    var field = new Bitmap(12, 8, PixelFormat.Format24bppRgb);
    try
    {
      using var g = Graphics.FromImage(field);
      using var attributes = new ImageAttributes();
      attributes.SetWrapMode(WrapMode.TileFlipXY);
      g.InterpolationMode = InterpolationMode.HighQualityBilinear;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      g.DrawImage(source, new Rectangle(0, 0, field.Width, field.Height),
        0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
      return field;
    }
    catch { field.Dispose(); throw; }
  }

  private (int First, int Limit, int Width, bool Scrolling) CoverRange()
  {
    int width = Math.Clamp(_mode == GalleryMode.Grid ? _grid.Bounds(0, 0).Width : Px(110), 128, 448);
    return (_grid.First(_offset), _grid.Limit(_offset), width, _scrollStart != 0 || _dragBar);
  }

  private void RequestCovers()
  {
    if (_frameId is not null && !FrameInView(_frameId)) StopGalleryFrame();
    if (_scheduled || _reading.Count >= 2 || !IsAvailable || _items.Count == 0) return;
    if (_completeRange == CoverRange()) return;
    _scheduled = true;
    BeginInvoke((Action)(() =>
    {
      _scheduled = false;
      if (IsAvailable) FillVisibleRows();
    }));
  }

  private void FillVisibleRows()
  {
    // Do not enqueue a directory's worth of work on first paint. After each
    // completion, pick the next visible gap using the current scroll position.
    var range = CoverRange();
    var (first, limit, target, scrolling) = range;
    _completeRange = null;
    // Pick the first bucket from the actual DPI-scaled cell. Stay in that
    // bucket during small resizes rather than re-decoding the visible page.
    if (target > _coverWidth * 1.08 || target < _coverWidth * .65)
      _coverWidth = Math.Clamp((target + 31) / 32 * 32, 160, 448);
    void Fetch(int i)
    {
      if (Item(i) is not { } item || item is { Source: "saved-theme", Type: "empty" } || _reading.Count >= 2 || _unavailable.Contains(item.Id) ||
          _reading.Contains(item.Id)) return;
      if (_covers.TryGetValue(item.Id, out var old) && (old.NativePoster || old.TargetWidth * 1.08 >= target || _scrollStart != 0)) return;
      _reading.Add(item.Id);
      _ = FetchAsync(item, _generation, new Size(_coverWidth, _coverWidth * 2 / 3));
    }
    if (_locating || _selection >= first && _selection < limit) Fetch(_selection);
    for (int i = first; i < limit && _reading.Count < 2; i++) Fetch(i);
    for (int n = 0; !scrolling && n < _grid.Columns && _reading.Count < 2; n++)
    {
      Fetch(limit + n);
      Fetch(first - n - 1);
    }
    if (_reading.Count == 0)
    {
      _completeRange = range;
      if (!scrolling) QueueGalleryFrame();
    }
  }

  private async Task FetchAsync(WallpaperEngineGalleryItem item, int generation, Size size)
  {
    Bitmap? bitmap = null;
    var loader = LoadThumbnail;
    try { bitmap = await Task.Run(() => loader(item, size)); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
        System.Runtime.InteropServices.ExternalException or InvalidOperationException or NotSupportedException or OutOfMemoryException)
    {
      // Windows codecs can report malformed input as OutOfMemoryException.
    }
    finally { _reading.Remove(item.Id); }
    int index = Index(item.Id);
    if (bitmap is null && item.ScenePath is not null && ResolveFrame is not null && generation == _generation &&
        IsAvailable && index >= _grid.First(_offset) && index < _grid.Limit(_offset))
    {
      bitmap = new Bitmap(8, 5, PixelFormat.Format24bppRgb) { Tag = GalleryImageKind.Pending };
      using var placeholder = Graphics.FromImage(bitmap);
      placeholder.Clear(StudioTheme.Current.Raised);
    }
    if (!IsAvailable || generation != _generation || index < 0 ||
        (!(_locating && index == _selection) &&
          (index < _grid.First(_offset) - _grid.Columns || index >= _grid.Limit(_offset) + _grid.Columns)))
      bitmap?.Dispose();
    else
    {
      // A higher-fidelity frame may have arrived while this read was running.
      if (_covers.TryGetValue(item.Id, out var current) && current.NativePoster)
      {
        bitmap?.Dispose();
        if (IsAvailable) RequestCovers();
        return;
      }
      if (bitmap is null)
      {
        if (_unavailable.Count >= 1024) _unavailable.Clear();
        _unavailable.Add(item.Id);
      }
      else
      {
        if (bitmap.Tag is GalleryImageKind.Pending && ResolveFrame is null) bitmap.Tag = GalleryImageKind.Cover;
        PutCover(item.Id, bitmap, size.Width, nativePoster: false);
        TrimCovers();
      }
      Redraw(index);
    }
    if (IsAvailable) RequestCovers();
  }

  private void TrimCovers()
  {
    // Scale the budget with the actual screen, cap the decoded working set and
    // never thrash on a viewport larger than the default cache.
    int budget = (int)Math.Clamp((long)Width * Height * 9, 9L << 20, 48L << 20);
    int first = Math.Max(0, _grid.First(_offset) - _grid.Columns);
    int limit = Math.Min(_items.Count, _grid.Limit(_offset) + _grid.Columns);
    var cursor = _recent.Last;
    while ((_cacheBytes > budget || _covers.Count > 120) && cursor is not null)
    {
      var previous = cursor.Previous;
      int i = Index(cursor.Value);
      if (i < first || i >= limit) RemoveCover(_covers[cursor.Value]);
      cursor = previous;
    }
  }

  private void RemoveCover(Cover cover)
  {
    _covers.Remove(cover.Node.Value);
    _recent.Remove(cover.Node);
    _cacheBytes -= cover.Bytes;
    cover.Picture.Dispose();
    cover.Surround?.Dispose();
  }

  internal static Bitmap? LocalThumbnail(WallpaperItem item, Size size)
  {
    using var original = ShellThumbnail.GetCardThumbnail(item, size.Width, size.Height);
    return original is null ? null : FitCover(original, size);
  }

  internal static Bitmap FitCover(Image source, Size size)
  {
    if (size.Width < 1 || size.Height < 1 || source.Width < 1 || source.Height < 1)
      throw new ArgumentOutOfRangeException(nameof(size));
    // Never upscale a small source into the thumbnail cache.
    var scale = Math.Min(1d, Math.Min(size.Width / (double)source.Width, size.Height / (double)source.Height));
    int width = Math.Max(1, (int)Math.Round(source.Width * scale));
    int height = Math.Max(1, (int)Math.Round(source.Height * scale));
    var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
    try
    {
      using var g = Graphics.FromImage(bitmap);
      g.Clear(Color.FromArgb(144, 144, 148));
      g.InterpolationMode = InterpolationMode.HighQualityBicubic;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      g.DrawImage(source, 0, 0, width, height);
      return bitmap;
    }
    catch { bitmap.Dispose(); throw; }
  }
}
