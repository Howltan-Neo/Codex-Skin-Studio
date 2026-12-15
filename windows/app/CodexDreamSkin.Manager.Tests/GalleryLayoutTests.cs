using System.Drawing;
using CodexDreamSkin.Manager;

internal static class GalleryLayoutTests
{
  public static void Run()
  {
    foreach (var dpi in new[] { 96, 120, 144, 168, 192 })
      foreach (var mode in new[] { GalleryMode.Grid, GalleryMode.List, GalleryMode.Stack })
        foreach (var density in new[] { -1, 0, 1 })
        {
          int Px(int value) => (int)Math.Round(value * dpi / 96d);
          foreach (int width in new[] { 120, 360, 640, 1024 })
            foreach (int count in new[] { 0, 1, 2, 7, 199, 5000 })
            {
              var viewport = new Size(Px(width), Px(450));
              var layout = GalleryLayout.Create(viewport, count, dpi, mode, density);
              string scenario = $"{mode} at {dpi} DPI, width {width}, density {density}, count {count}";
              Check(layout.Columns >= 1 && layout.Stride > layout.Gap && layout.MediaHeight > 0,
                $"valid geometry: {scenario}");
              Check(mode == GalleryMode.Grid || layout.Columns == 1, $"single list column: {scenario}");
              var floating = GalleryLayout.Create(viewport, count, dpi, mode, density, withLocator: true);
              var corner = floating.Locator;
              Check(layout.Locator.IsEmpty && corner.Width == Px(40) && corner.Height == corner.Width &&
                corner.Right == viewport.Width - layout.Bar - Px(10) && corner.Bottom == viewport.Height - Px(10),
                $"locator stays inside viewport and clear of scrollbar: {scenario}");
              if (count > 0)
              {
                int offsetAtEnd = floating.Reveal(count - 1, 0);
                Check(floating.Bounds(count - 1, floating.MaxOffset).Bottom < corner.Top &&
                  floating.Bounds(count - 1, offsetAtEnd).Bottom < corner.Top,
                  $"last tile clears locator on scroll and reveal: {scenario}");
                foreach (int index in new[] { 0, count / 2, count - 1 })
                {
                  int centered = floating.Locate(index);
                  var target = floating.Bounds(index, centered);
                  Check(centered >= 0 && centered <= floating.MaxOffset &&
                    target.Top >= floating.Padding && target.Bottom <= floating.UsableHeight - floating.Padding,
                    $"located item fully visible above floating button: {index}, {scenario}");
                  if (centered > 0 && centered < floating.MaxOffset)
                    Check(Math.Abs(target.Top + target.Bottom - floating.UsableHeight) <= 1,
                      $"located card centred independent of previous scroll: {index}, {scenario}");
                }
              }
              Check(layout.MaxOffset >= 0, $"nonnegative scroll range: {scenario}");
              if (count == 0)
              {
                Check(layout.MaxOffset == 0 && layout.Hit(new Point(viewport.Width / 2, viewport.Height / 2), 0) == -1,
                  $"empty inventory has no scrolling or hit: {scenario}");
                continue;
              }

              int lastColumn = Math.Min(layout.Columns, count) - 1;
              for (int column = 0; column <= lastColumn; column++)
              {
                var cell = layout.Bounds(column, 0);
                Check(cell.Width > 0 && cell.Height > 0 && cell.Left >= 0 && cell.Right <= viewport.Width - layout.Bar,
                  $"positive cells stay inside the content width: {scenario}");
                if (column > 0)
                {
                  var previous = layout.Bounds(column - 1, 0);
                  Check(cell.Left - previous.Right == layout.Gap && cell.Top == previous.Top,
                    $"first row does not overlap and has even gaps: {scenario}");
                  Check(layout.Hit(new Point(previous.Right, previous.Top), 0) == -1,
                    $"horizontal gap does not select a cell: {scenario}");
                }
              }
              if (count > layout.Columns)
              {
                var firstCell = layout.Bounds(0, 0);
                if (firstCell.Bottom < viewport.Height)
                  Check(layout.Hit(new Point(firstCell.Left, firstCell.Bottom), 0) == -1,
                    $"vertical gap does not select a cell: {scenario}");
              }

              foreach (int offset in new[] { 0, layout.MaxOffset / 2, layout.MaxOffset }.Distinct())
              {
                int first = layout.First(offset), limit = layout.Limit(offset);
                Check(first >= 0 && first <= limit && limit <= count,
                  $"visible range stays within inventory: {scenario}");
                for (int i = Math.Max(0, first - layout.Columns); i < Math.Min(count, limit + layout.Columns); i++)
                {
                  var visible = Rectangle.Intersect(layout.Bounds(i, offset), new Rectangle(Point.Empty, viewport));
                  if (visible.IsEmpty) continue;
                  Check(i >= first && i < limit, $"visible cell is included in paint range: {scenario}");
                  var center = new Point(visible.Left + visible.Width / 2, visible.Top + visible.Height / 2);
                  Check(layout.Hit(center, offset) == i, $"visible center hits its cell: {scenario}, index {i}");
                  Check(layout.Hit(new Point(visible.Left, visible.Top), offset) == i &&
                    layout.Hit(new Point(visible.Right - 1, visible.Bottom - 1), offset) == i,
                    $"visible corners hit their own cell: {scenario}, index {i}");
                }
                Check(layout.Hit(new Point(-1, 0), offset) == -1 &&
                  layout.Hit(new Point(viewport.Width, 0), offset) == -1 &&
                  layout.Hit(new Point(0, -1), offset) == -1 &&
                  layout.Hit(new Point(0, viewport.Height), offset) == -1,
                  $"outside points never hit: {scenario}");
                Check(layout.Hit(new Point(viewport.Width - 1, viewport.Height / 2), offset) == -1,
                  $"scrollbar lane is not a cell: {scenario}");
              }

              foreach (int index in new[] { 0, count / 2, count - 1 }.Distinct())
                foreach (int offset in new[] { 0, layout.MaxOffset }.Distinct())
                {
                  int revealed = layout.Reveal(index, offset);
                  var cell = layout.Bounds(index, revealed);
                  Check(revealed >= 0 && revealed <= layout.MaxOffset,
                    $"reveal clamps to the scroll range: {scenario}");
                  Check(cell.Top >= 0 && cell.Bottom <= viewport.Height,
                    $"reveal makes the entire cell visible when it fits: {scenario}, index {index}");
                  Check(layout.Reveal(index, revealed) == revealed,
                    $"revealing an already visible cell does not move: {scenario}, index {index}");
                }
              Check(layout.Bounds(count - 1, layout.MaxOffset).Bottom <= viewport.Height,
                $"the last cell is reachable: {scenario}");
              Check(layout.Reveal(-1, -1) == 0 && layout.Reveal(count, layout.MaxOffset + 50) == layout.MaxOffset,
                $"invalid reveal keeps a valid offset: {scenario}");
            }

          var shortEmpty = GalleryLayout.Create(new Size(Px(300), 1), 0, dpi, mode, density);
          Check(shortEmpty.MaxOffset == 0, $"empty inventory has no scroll in a short viewport: {mode} {dpi}");
          var shortList = GalleryLayout.Create(new Size(Px(300), Px(20)), 3, dpi, mode, density);
          Check(shortList.Bounds(2, shortList.Locate(2)).Top == shortList.Padding,
            "an oversized card starts at the leading edge");
          int shortOffset = shortList.Reveal(2, 0);
          var tallCell = shortList.Bounds(2, shortOffset);
          Check(shortOffset >= 0 && shortOffset <= shortList.MaxOffset && tallCell.Top >= 0 && tallCell.Top < shortList.Height,
            $"oversized cell reveals its top instead of scrolling past it: {mode} {dpi}");

          // When inventory changes, the caller retains the first visible item's ID
          // and solves for its old screen position in the new list.
          var original = GalleryLayout.Create(new Size(Px(800), Px(450)), 500, dpi, mode, density);
          int originalOffset = original.MaxOffset / 3;
          int firstVisible = original.First(originalOffset);
          int oldTop = original.Bounds(firstVisible, originalOffset).Top;
          var updated = GalleryLayout.Create(new Size(Px(800), Px(450)), 507, dpi, mode, density);
          int shiftedIndex = firstVisible + 7;
          int anchoredOffset = Math.Clamp(updated.Bounds(shiftedIndex, 0).Top - oldTop, 0, updated.MaxOffset);
          Check(updated.Bounds(shiftedIndex, anchoredOffset).Top == oldTop,
            $"scroll anchor keeps the same screen position after inserting items: {mode} {dpi}");
        }

    var small = GalleryLayout.Create(new Size(1200, 700), 100, 96, GalleryMode.Grid, -1);
    var normal = GalleryLayout.Create(new Size(1200, 700), 100, 96, GalleryMode.Grid, 0);
    var large = GalleryLayout.Create(new Size(1200, 700), 100, 96, GalleryMode.Grid, 1);
    Check(small.Columns >= normal.Columns && normal.Columns >= large.Columns,
      "larger thumbnail density does not increase the number of columns");
    var dense = GalleryLayout.Create(new Size(1920, 1080), 50000, 96, GalleryMode.Grid, -1);
    Check(dense.Limit(dense.MaxOffset / 2) - dense.First(dense.MaxOffset / 2) < 1000,
      "the visible range remains bounded for a large inventory");
    Console.WriteLine("Gallery layout checks passed.");
  }

  private static void Check(bool condition, string assertion)
  {
    if (!condition) throw new InvalidOperationException(assertion);
  }
}
