using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CodexDreamSkin.Manager;

internal sealed partial class StudioGallery
{
  private sealed record Cover(Bitmap Picture, LinkedListNode<string> Node, int Bytes);
  private readonly Dictionary<string, Cover> _covers = new(StringComparer.OrdinalIgnoreCase);
  private readonly LinkedList<string> _recent = new();
  private readonly HashSet<string> _reading = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _unavailable = new(StringComparer.OrdinalIgnoreCase);
  private int _generation, _cacheBytes;
  private bool _scheduled;
  private (int First, int Limit, int Width, bool Scrolling)? _completeRange;
  private int _coverWidth = 256;

  private void ClearCovers()
  {
    _generation++;
    _completeRange = null;
    foreach (var entry in _covers.Values) entry.Picture.Dispose();
    _covers.Clear(); _recent.Clear(); _unavailable.Clear();
    _cacheBytes = 0;
  }

  // The gallery already holds a small, center-cropped BGR thumbnail. Copy
  // that surface once for an immediate preview while the full frame opens.
  internal System.Windows.Media.Imaging.BitmapSource? Poster(string id)
  {
    if (Cached(id) is not { } cover) return null;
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

  private (int First, int Limit, int Width, bool Scrolling) CoverRange()
  {
    int width = Math.Clamp(_mode == GalleryMode.Grid ? _grid.Bounds(0, 0).Width : Px(110), 128, 448);
    return (_grid.First(_offset), _grid.Limit(_offset), width, _scrollStart != 0);
  }

  private void RequestCovers()
  {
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
    if (target > _coverWidth * 1.24 || target < _coverWidth * .55)
      _coverWidth = Math.Clamp((target + 63) / 64 * 64, 160, 448);
    void Fetch(int i)
    {
      if (Item(i) is not { } item || item is { Source: "saved-theme", Type: "empty" } || _reading.Count >= 2 || _unavailable.Contains(item.Id) ||
          _reading.Contains(item.Id)) return;
      if (_covers.TryGetValue(item.Id, out var old) && (old.Picture.Width * 1.3 >= _coverWidth || _scrollStart != 0)) return;
      _reading.Add(item.Id);
      _ = FetchAsync(item, _generation, new Size(_coverWidth, _coverWidth * 9 / 16));
    }
    if (_selection >= first && _selection < limit) Fetch(_selection);
    for (int i = first; i < limit && _reading.Count < 2; i++) Fetch(i);
    for (int n = 0; !scrolling && n < _grid.Columns && _reading.Count < 2; n++)
    {
      Fetch(limit + n);
      Fetch(first - n - 1);
    }
    if (_reading.Count == 0) _completeRange = range;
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
    if (!IsAvailable || generation != _generation || index < 0 ||
        index < _grid.First(_offset) - _grid.Columns || index >= _grid.Limit(_offset) + _grid.Columns)
      bitmap?.Dispose();
    else
    {
      if (bitmap is null)
      {
        if (_unavailable.Count >= 1024) _unavailable.Clear();
        _unavailable.Add(item.Id);
      }
      else
      {
        if (_covers.TryGetValue(item.Id, out var existing)) RemoveCover(existing);
        int bytes = ((bitmap.Width * 3 + 3) & ~3) * bitmap.Height;
        _covers.Add(item.Id, new Cover(bitmap, _recent.AddFirst(item.Id), bytes));
        _cacheBytes += bytes;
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
  }

  internal static Bitmap? LocalThumbnail(WallpaperItem item, Size size)
  {
    using var original = ShellThumbnail.GetCardThumbnail(item, size.Width, size.Height);
    return original is null ? null : FitCover(original, size);
  }

  internal static Bitmap FitCover(Image source, Size size)
  {
    var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb);
    try
    {
      using var g = Graphics.FromImage(bitmap);
      g.Clear(Color.FromArgb(25, 26, 32));
      var scale = Math.Max(size.Width / (float)source.Width, size.Height / (float)source.Height);
      float w = source.Width * scale, h = source.Height * scale;
      g.InterpolationMode = InterpolationMode.HighQualityBicubic;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      g.DrawImage(source, (size.Width - w) / 2, (size.Height - h) / 2, w, h);
      return bitmap;
    }
    catch { bitmap.Dispose(); throw; }
  }
}
