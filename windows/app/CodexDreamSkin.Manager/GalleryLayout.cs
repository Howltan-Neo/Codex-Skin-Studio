namespace CodexDreamSkin.Manager;

internal enum GalleryMode { Grid, List, Stack }

// Pixel boundaries are derived from column edges, so the last column absorbs
// rounding at fractional DPI. No per-item layout or scroll-time enumeration.
internal readonly record struct GalleryLayout(int Width, int Height, int Count, int Columns,
  int Gap, int Stride, int MediaHeight, int Padding, int Bar, int Dpi, GalleryMode Mode, Rectangle Locator)
{
  internal static GalleryLayout Create(Size viewport, int count, int dpi, GalleryMode mode, int density, bool withLocator = false)
  {
    int Px(int n) => Math.Max(1, (int)Math.Round(n * dpi / 96d));
    int w = Math.Max(1, viewport.Width), h = Math.Max(1, viewport.Height);
    int pad = Px(4), bar = Px(9), gap = Px(mode == GalleryMode.Grid ? 12 : 4);
    int available = Math.Max(1, w - pad * 2 - bar);
    int target = Px(density switch { -1 => 115, 1 => 203, _ => 151 });
    int cols = mode == GalleryMode.Grid ? Math.Max(1, (available + gap) / (target + gap)) : 1;
    int cardWidth = (available - (cols - 1) * gap) / cols;
    int media = mode switch
    {
      GalleryMode.List => Px(52),
      GalleryMode.Stack => Px(33),
      _ => Math.Max(1, (cardWidth * 9 + 8) / 16),
    };
    int stride = mode == GalleryMode.Grid ? media + Px(26) + gap : media + Px(12) + gap;
    int size = Px(40), inset = Px(10);
    var locator = withLocator && w >= bar + size + 2 * inset && h >= size + 2 * inset
      ? new Rectangle(w - bar - inset - size, h - inset - size, size, size)
      : Rectangle.Empty;
    return new(w, h, count, cols, gap, stride, media, pad, bar, dpi, mode, locator);
  }

  // Scroll the last row clear of the locator, without changing the number
  // of visible tiles we paint or the layout of galleries with no locator.
  internal int UsableHeight => Locator.IsEmpty ? Height : Locator.Top - Padding;
  internal int MaxOffset => Count == 0 ? 0 : Math.Max(0, (Count + Columns - 1) / Columns * Stride - Gap + 2 * Padding - UsableHeight);
  internal int First(int y) => Math.Max(0, (y - Padding) / Stride) * Columns;
  internal int Limit(int y) => Math.Min(Count, First(y + Height) + Columns);
  internal Rectangle Bounds(int index, int offset)
  {
    int col = index % Columns;
    int width = Math.Max(1, Width - Padding * 2 - Bar - (Columns - 1) * Gap);
    int left = col * width / Columns, right = (col + 1) * width / Columns;
    return new Rectangle(Padding + left + Gap * col, Padding + index / Columns * Stride - offset,
      right - left, Stride - Gap);
  }

  internal int Hit(Point point, int offset)
  {
    if (point.X < 0 || point.X >= Width - Bar || point.Y < 0 || point.Y >= Height) return -1;
    int unit = Math.Max(1, Width - Padding * 2 - Bar + Gap);
    int col = Math.Min(Columns - 1, Math.Max(0, ((point.X - Padding + 1) * Columns - 1) / unit));
    int index = First(offset + point.Y) + col;
    return index < Count && Bounds(index, offset).Contains(point) ? index : -1;
  }

  // An explicit locate is different from keyboard navigation. Put the item
  // in the centre of the unobstructed area, even if it is already on screen.
  internal int Locate(int index)
  {
    if ((uint)index >= (uint)Count) return 0;
    var r = Bounds(index, 0);
    return Math.Clamp(r.Top - Math.Max(Padding, (UsableHeight - r.Height) / 2), 0, MaxOffset);
  }

  internal int Reveal(int index, int offset)
  {
    if (index < 0 || index >= Count) return Math.Clamp(offset, 0, MaxOffset);
    var r = Bounds(index, offset);
    if (r.Top < Padding) return Math.Clamp(offset + r.Top - Padding, 0, MaxOffset);
    int safeBottom = UsableHeight - Padding;
    if (r.Bottom > safeBottom)
      return Math.Clamp(offset + Math.Min(r.Top - Padding, r.Bottom - safeBottom), 0, MaxOffset);
    return Math.Clamp(offset, 0, MaxOffset);
  }
}
