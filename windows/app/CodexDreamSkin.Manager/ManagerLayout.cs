namespace CodexDreamSkin.Manager;

internal static class ManagerLayout
{
  internal const int ExpandedRailWidth = 168;

  internal readonly record struct PreviewRow(Rectangle Title, Rectangle Status, Rectangle Focus,
    Rectangle Compare, Rectangle Motion, bool CompactCompare, bool CompactMotion);

  internal static PreviewRow PreviewHeader(int width, int dpi, bool expanded,
    bool focus, bool compare, bool motion)
  {
    int Px(int n) => Scale(n, dpi);
    int h = Px(33), gap = Px(4), end = width;
    int title = Px(expanded ? 91 : 50);
    var zoom = focus ? new Rectangle(end -= h, 0, h, h) : Rectangle.Empty;
    Rectangle Button(bool shown, bool icon)
    {
      if (!shown) return Rectangle.Empty;
      int w = icon ? h : Px(90);
      end -= w + gap * 2;
      return new Rectangle(end + gap, gap / 2, w, h - gap);
    }
    bool smallCompare = end - title < Px(358);
    var compareBox = Button(compare, smallCompare);
    bool smallMotion = end - title < Px(196);
    var motionBox = Button(motion, smallMotion);
    return new(new Rectangle(0, 0, title, h), new Rectangle(title, 0, Math.Max(0, end - title), h),
      zoom, compareBox, motionBox, smallCompare, smallMotion);
  }

  internal static (Size Minimum, Size Initial) WindowSizes(Size workArea, int dpi) => (
    new Size(Math.Min(workArea.Width, Scale(500, dpi)), Math.Min(workArea.Height, Scale(420, dpi))),
    new Size(Math.Min(workArea.Width, Scale(1280, dpi)), Math.Min(workArea.Height, Scale(800, dpi))));

  // All distances are device pixels. Keep one calculation for drawing, keyboard
  // resizing and divider drags so they agree at fractional Windows scale factors.
  internal readonly record struct WorkspaceBounds(Rectangle Navigation, Rectangle Gallery,
    Rectangle Divider, Rectangle Preview, bool CompactNavigation, bool SinglePane, int MaxInspector);

  internal static WorkspaceBounds ArrangeWorkspace(Size client, int dpi, int preferredWidth,
    bool compactNavigation, bool hidePreview, bool fullCanvas, bool narrowPreview)
  {
    int Px(int value) => Scale(value, dpi);
    int margin = Px(10), gap = Px(9), right = client.Width - margin;
    int height = Math.Max(1, client.Height - margin);
    bool single = client.Width < Px(748);
    bool narrow = compactNavigation || client.Width < Px(990);
    bool showGallery = !fullCanvas && !(single && narrowPreview);
    bool showPreview = fullCanvas || (single ? narrowPreview : !hidePreview);
    var rail = fullCanvas ? Rectangle.Empty : new Rectangle(margin, 0, Px(narrow ? 43 : 153), height);
    int left = fullCanvas ? margin : rail.Right + gap;
    int maxInspector = Math.Max(Px(262), Math.Min(Px(640), right - left - gap - Px(310)));
    int requested = preferredWidth is >= 240 and <= 640
      ? Px(preferredWidth)
      : Math.Clamp((int)Math.Round(client.Width * .296), Px(287), Px(426));
    int previewWidth = showGallery ? Math.Clamp(requested, Px(262), maxInspector) : Math.Max(1, right - left);
    var preview = showPreview ? new Rectangle(right - previewWidth, 0, previewWidth, height) : Rectangle.Empty;
    var divider = showGallery && showPreview ? new Rectangle(preview.Left - gap, 0, gap, height) : Rectangle.Empty;
    var gallery = showGallery
      ? new Rectangle(left, 0, Math.Max(1, (showPreview ? divider.Left : right) - left), height)
      : Rectangle.Empty;
    return new(rail, gallery, divider, preview, narrow, single, maxInspector);
  }

  internal static (int Rail, int Inspector, bool CompactRail, bool CompactCommands) WorkbenchColumns(int width, int dpi)
  {
    var compactRail = width < Scale(960, dpi);
    var compactCommands = width < Scale(675, dpi);
    var inspector = Math.Clamp((int)Math.Round(width * .30), Scale(188, dpi), Scale(385, dpi));
    // Allocate from the remaining width so two columns cannot take the same new pixel.
    var expansion = Math.Clamp((width - inspector - Scale(504, dpi)) / (double)Scale(168, dpi), 0, 1);
    var rail = Scale(49, dpi) + (int)Math.Round(expansion * (Scale(ExpandedRailWidth, dpi) - Scale(49, dpi)));
    return (rail, inspector, compactRail, compactCommands);
  }

  internal static int ClampInspectorWidth(int desired, int width, int rail, int divider, int dpi)
  {
    var minimum = Scale(188, dpi);
    var maximum = Math.Min(Scale(640, dpi), width - rail - divider - Scale(220, dpi));
    return Math.Clamp(desired, minimum, Math.Max(minimum, maximum));
  }

  internal static Rectangle PreviewBounds(Size available, int dpi, Size target, bool design = false, int? maxHeight = null)
  {
    if (available.Width <= 0 || available.Height <= 0 || target.Width <= 0 || target.Height <= 0)
    {
      return Rectangle.Empty;
    }
    var heightLimit = Math.Max(Scale(90, dpi), available.Height * (design ? 3 : 2) / 5);
    if (maxHeight.HasValue) heightLimit = Math.Min(heightLimit, Math.Max(1, maxHeight.Value));
    var scale = Math.Min(available.Width / (double)target.Width, heightLimit / (double)target.Height);
    var width = Math.Max(1, (int)Math.Round(target.Width * scale));
    var height = Math.Max(1, (int)Math.Round(target.Height * scale));
    return new Rectangle((available.Width - width) / 2, 0, width, height);
  }

  internal static RectangleF PreviewMediaBounds(
    SizeF viewport, SizeF media, bool contain, double zoom, double x, double y)
  {
    if (viewport.Width <= 0 || viewport.Height <= 0 || media.Width <= 0 || media.Height <= 0)
    {
      return RectangleF.Empty;
    }
    var widthScale = viewport.Width / (double)media.Width;
    var heightScale = viewport.Height / (double)media.Height;
    var scale = contain ? Math.Min(widthScale, heightScale) : Math.Max(widthScale, heightScale) * zoom;
    var width = (float)(media.Width * scale);
    var height = (float)(media.Height * scale);
    return new RectangleF(
      (float)((viewport.Width - width) * (contain ? 0.5 : x)),
      (float)((viewport.Height - height) * (contain ? 0.5 : y)),
      width,
      height);
  }

  // Project the same window used by the compositor back into a fitted
  // overview. The frame travels across the overflow, not the whole image.
  internal static RectangleF NavigatorFrame(RectangleF map, Size target, WallpaperFraming framing, bool flip)
  {
    if (map.Width <= 0 || map.Height <= 0 || target.Width <= 0 || target.Height <= 0) return RectangleF.Empty;
    if (framing.Mode == "contain") return map;
    var bounds = PreviewMediaBounds(target, map.Size, false, framing.Zoom, framing.X, framing.Y);
    var width = Math.Min(map.Width, map.Width * target.Width / bounds.Width);
    var height = Math.Min(map.Height, map.Height * target.Height / bounds.Height);
    return new RectangleF(map.X + (map.Width - width) * (float)(flip ? 1 - framing.X : framing.X),
      map.Y + (map.Height - height) * (float)framing.Y, width, height);
  }

  internal static WallpaperFraming NavigatorPosition(RectangleF map, SizeF frame, PointF origin,
    WallpaperFraming framing, bool flip)
  {
    if (framing.Mode == "contain") return framing;
    double Position(float overflow, float start, double original) =>
      overflow > .5f ? Math.Clamp((double)start / overflow, 0, 1) : original;
    double x = Position(map.Width - frame.Width, origin.X - map.Left, flip ? 1 - framing.X : framing.X);
    return framing with
    {
      X = flip ? 1 - x : x,
      Y = Position(map.Height - frame.Height, origin.Y - map.Top, framing.Y),
    };
  }

  internal static WallpaperFraming ZoomAt(SizeF viewport, RectangleF bounds, PointF cursor,
    WallpaperFraming framing, double zoom, bool mirrored)
  {
    if (framing.Mode == "contain" || bounds.Width <= 0 || bounds.Height <= 0) return framing;
    zoom = Math.Clamp(zoom, 1, 3);
    var ratio = zoom / framing.Zoom;
    double Anchor(double point, double edge, double size, double extent)
    {
      double overflow = size * ratio - extent;
      return overflow <= .001 ? .5 : Math.Clamp(((point - edge) * ratio - point) / overflow, 0, 1);
    }
    return framing with
    {
      Zoom = zoom,
      X = Anchor(mirrored ? viewport.Width - cursor.X : cursor.X, bounds.Left, bounds.Width, viewport.Width),
      Y = Anchor(cursor.Y, bounds.Top, bounds.Height, viewport.Height),
    };
  }

  internal static double DragPreviewPosition(double origin, double offset, double overflow) =>
    overflow > 0.001 ? Math.Clamp(origin - offset / overflow, 0, 1) : origin;

  internal static Size WorkshopCardSpacing(Size thumbnail, int dpi) =>
    new(thumbnail.Width + Scale(20, dpi), thumbnail.Height + Scale(22, dpi));

  internal static WallpaperGrid ArrangeWallpapers(int width, int height, int count, int dpi, int scrollbarWidth)
  {
    var gap = Scale(14, dpi);
    var top = Scale(6, dpi);
    var bottom = Scale(12, dpi);
    var cardHeight = Scale(190, dpi);
    var minimumWidth = Scale(210, dpi);
    var innerWidth = Math.Max(0, width - Scale(4, dpi));
    var columns = ColumnsFor(innerWidth);

    // A vertical scrollbar can push the last column onto a new row.
    // Decide whether it is needed before placing cards.
    if (ContentHeight(columns) > height)
    {
      innerWidth = Math.Max(0, innerWidth - scrollbarWidth);
      columns = ColumnsFor(innerWidth);
    }
    return new WallpaperGrid(innerWidth, columns, cardHeight, gap, top, ContentHeight(columns));

    int ColumnsFor(int availableWidth) => Math.Max(1, (availableWidth + gap) / (minimumWidth + gap));

    int ContentHeight(int columnCount)
    {
      var rows = (count + columnCount - 1) / columnCount;
      return rows == 0 ? 0 : top + bottom + rows * cardHeight + (rows - 1) * gap;
    }
  }

  private static int Scale(int value, int dpi) => (int)Math.Round(value * dpi / 96d);
}

internal readonly record struct WallpaperGrid(int Width, int Columns, int CardHeight, int Gap, int Top, int ContentHeight)
{
  internal Rectangle CardBounds(int index)
  {
    var column = index % Columns;
    var row = index / Columns;
    var totalCardWidth = Width - Gap * (Columns - 1);
    var left = totalCardWidth * column / Columns;
    var right = totalCardWidth * (column + 1) / Columns;
    return new Rectangle(left + Gap * column, Top + (CardHeight + Gap) * row, right - left, CardHeight);
  }
}
