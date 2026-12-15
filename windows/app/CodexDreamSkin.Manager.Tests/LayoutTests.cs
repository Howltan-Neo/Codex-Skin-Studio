using CodexDreamSkin.Manager;

internal static class LayoutTests
{
  private static void CheckPreviewFeedback()
  {
    const string problem = "原窗口仍在运行。请保存草稿并从 Codex 菜单退出，然后点击启动。";
    using var feedback = new StudioPreviewFeedback();
    foreach (int dpi in new[] { 96, 120, 144, 168, 192 })
    {
      int Px(int n) => (int)Math.Round(n * dpi / 96d);
      foreach (var logical in new[] { 192, 234, 287, 344, 465, 640 })
      foreach (var expanded in new[] { false, true })
      foreach (var compare in new[] { false, true })
      foreach (var motion in new[] { false, true })
      {
        if (expanded && logical < 440) continue;
        int width = Px(logical);
        var row = ManagerLayout.PreviewHeader(width, dpi, expanded, true, compare, motion);
        Check(row.Title.Bottom == row.Status.Bottom && row.Status.Left == row.Title.Right &&
          row.Focus.Right == width && row.Focus.Width == Px(33), "preview labels share a baseline and zoom stays anchored");
        var parts = new[] { row.Title, row.Status, row.Motion, row.Compare, row.Focus }
          .Where(b => b.Width > 0).ToArray();
        Check(parts.Zip(parts.Skip(1)).All(p => p.First.Right <= p.Second.Left),
          "preview controls never overlap in a narrow inspector");
        feedback.SetMessage(problem, true);
        var extra = feedback.Arrange(row.Status, width, dpi, logical < 300);
        Check(extra > 0 && !feedback.IsInline && feedback.Top > row.Title.Bottom &&
          feedback.Width == width && feedback.Bottom <= row.Title.Bottom + extra &&
          feedback.Text == problem, "actionable errors own the full next row, clear of both buttons");
      }
      var normal = ManagerLayout.PreviewHeader(Px(360), dpi, false, true, false, true);
      feedback.SetMessage("已应用", false);
      Check(feedback.Arrange(normal.Status, Px(360), dpi, false) == 0 && feedback.IsInline &&
        feedback.Bounds == normal.Status, "short confirmations use the status row without changing preview layout");
    }
    var slot = new Rectangle(50, 0, 80, 33);
    feedback.SetMessage(string.Join("\n", Enumerable.Repeat(problem, 30)), true);
    Check(feedback.Arrange(slot, 240, 96, true) <= 80 &&
      feedback.Controls.OfType<TextBox>().Any(box => box.Visible && box.ReadOnly &&
        box.Text == feedback.Text && box.ScrollBars == ScrollBars.Vertical), "long feedback is scrollable and bounded");
    feedback.SetMessage("", false);
    Check(!feedback.Visible && !feedback.HasMessage && feedback.Arrange(slot, 240, 96, true) == 0,
      "closing feedback restores the original header");
  }

  private static void CheckReconnectHint()
  {
    var status = new DreamSkinStatus(false, true, false, null, null, null, 100);
    var target = new CodexWindowIdentity(Environment.ProcessId, 1, 1);
    Check((status with { RestartTarget = target }).LaunchLabel == "重启并应用" &&
      (status with { ReconnectTarget = target }).LaunchLabel == "重新连接" &&
      (status with { WatcherRunning = true }).LaunchLabel == "重新应用", "reconnection is distinct from restart");
    Check(status.LaunchLabel == "带皮肤打开" && !status.SkinActive &&
      (status with { CodexRunning = false }).LaunchLabel == "启动 Codex" &&
      (status with { WatcherRunning = true, Paused = true }).LaunchLabel == "恢复并应用" &&
      !(status with { WatcherRunning = true, Paused = true }).SkinActive &&
      (status with { WatcherRunning = true }).SkinActive,
      "tray or ambiguous client offers a private open and offline selections never appear applied");
    using var local = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    local.Start();
    var port = ((System.Net.IPEndPoint)local.LocalEndpoint).Port;
    Check(CodexClientViewport.OwnsStudioPort(Environment.ProcessId, port) &&
      !CodexClientViewport.OwnsStudioPort(int.MaxValue, port), "the port hint is scoped to the owning process");
    local.Stop();
    Check(!CodexClientViewport.OwnsStudioPort(Environment.ProcessId, port), "closed listeners cannot be reused");
  }

  internal static void Run()
  {
    // The console runner has no UI message loop for later async tests.
    var autoInstall = WindowsFormsSynchronizationContext.AutoInstall;
    try
    {
      WindowsFormsSynchronizationContext.AutoInstall = false;
      CheckPreviewFeedback();
    }
    finally { WindowsFormsSynchronizationContext.AutoInstall = autoInstall; }
    CheckReconnectHint();
    foreach (var dpi in new[] { 96, 120, 144, 168, 192 })
    {
      int lastGallery = 0, lastRail = 0, lastInspector = 0;
      for (var width = 500 * dpi / 96; width <= 1500 * dpi / 96; width++)
      {
        var panes = ManagerLayout.WorkbenchColumns(width, dpi);
        int gallery = width - panes.Rail - panes.Inspector;
        Check(gallery >= lastGallery && panes.Rail >= lastRail && panes.Inspector >= lastInspector,
          "A growing window must never push a column backwards.");
        lastGallery = gallery;
        lastRail = panes.Rail;
        lastInspector = panes.Inspector;
      }
    }
    var overview = new RectangleF(12, 20, 320, 180);
    var output = new Size(1920, 1080);
    var crop = WallpaperFraming.Default with { Zoom = 2, X = .25, Y = .75 };
    var box = ManagerLayout.NavigatorFrame(overview, output, crop, false);
    Check(box == new RectangleF(52, 87.5f, 160, 90), "navigator outlines exactly the composition in the full image");
    var mirrored = ManagerLayout.NavigatorFrame(overview, output, crop, true);
    Check(mirrored.Left == 132 && mirrored.Top == box.Top &&
      ManagerLayout.NavigatorPosition(overview, mirrored.Size, mirrored.Location, crop, true) == crop,
      "mirrored map coordinates round-trip without altering the draft");
    var edge = ManagerLayout.NavigatorPosition(overview, box.Size, new PointF(-500, 500), crop, true);
    Check(edge.X == 1 && edge.Y == 1, "navigator clamps captured drag outside the source");
    var portraitMap = new RectangleF(0, 0, 100, 230);
    var unzoomed = crop with { Zoom = 1 };
    var tall = ManagerLayout.NavigatorFrame(portraitMap, output, unzoomed, false);
    Check(tall.Width == 100 && Math.Abs(tall.Height - 56.25) < .01 &&
      ManagerLayout.NavigatorPosition(portraitMap, tall.Size, PointF.Empty, unzoomed, false).X == .25,
      "a dimension with no overflow keeps the stored position");
    Check(ManagerLayout.NavigatorFrame(portraitMap, output, crop with { Mode = "contain" }, true) == portraitMap,
      "contain shows the entire source");

    // Screenshot: 175% scaling, 1113 pixels before the native scroll bar.
    var screenshot = ManagerLayout.ArrangeWallpapers(1113, 959, 20, 168, 30);
    Check(screenshot.Columns == 2 && screenshot.CardBounds(0).Top == screenshot.CardBounds(1).Top,
      "both cards fit in the screenshot's first row");
    Check(screenshot.CardBounds(1).Right == 1113 - 30 - 7,
      "the two cards fill the usable width");

    foreach (var dpi in new[] { 96, 144, 168, 192 })
    {
      int Px(int value) => (int)Math.Round(value * dpi / 96d);
      foreach (var logicalWidth in new[] { 465, 500, 670, 675, 819, 959, 960, 1280, 1800 })
      {
        var panes = ManagerLayout.WorkbenchColumns(Px(logicalWidth), dpi);
        Check(panes.CompactRail == (logicalWidth < 960) && panes.CompactCommands == (logicalWidth < 675),
          $"source rail and commands collapse at their own logical thresholds at {dpi} DPI");
        if (!panes.CompactRail)
          Check(panes.Rail == Px(168), $"expanded rail keeps full label width at {logicalWidth} and {dpi} DPI");
        Check(Px(logicalWidth) - panes.Rail - panes.Inspector >= Px(220) && panes.Inspector >= Px(188),
          $"gallery and inspector both remain available at {logicalWidth} and {dpi} DPI");
      }
      var narrowPanes = ManagerLayout.WorkbenchColumns(Px(500), dpi);
      var divider = Px(7);
      Check(ManagerLayout.ClampInspectorWidth(Px(700), Px(500), narrowPanes.Rail, divider, dpi)
        == Px(500) - narrowPanes.Rail - divider - Px(220), "dragging preserves a usable gallery");
      Check(ManagerLayout.ClampInspectorWidth(0, Px(500), narrowPanes.Rail, divider, dpi) == Px(188),
        "dragging preserves a usable inspector");
      var scrollbar = Px(17);
      var width = Px(434) + Px(4);
      var height = Px(250);
      var fittingPair = ManagerLayout.ArrangeWallpapers(width, height, 2, dpi, scrollbar);
      Check(fittingPair.Columns == 2 && fittingPair.ContentHeight <= height,
        $"two cards fit without scroll at {dpi} DPI");
      var overflowing = ManagerLayout.ArrangeWallpapers(width, height, 8, dpi, scrollbar);
      Check(overflowing.Columns == 1 && overflowing.ContentHeight > height,
        $"the exact two-column threshold accounts for the scroll bar at {dpi} DPI");
      var expanded = ManagerLayout.ArrangeWallpapers(Px(950), height, 20, dpi, scrollbar);
      Check(expanded.Columns == 4, $"wide layouts fit four columns at {dpi} DPI");
      for (var column = 1; column < expanded.Columns; column++)
      {
        Check(expanded.CardBounds(column).Left - expanded.CardBounds(column - 1).Right == expanded.Gap,
          $"each gap is applied once at {dpi} DPI");
      }
      Check(expanded.CardBounds(3).Right == Px(950) - Px(4) - scrollbar,
        $"the last column reaches the edge at {dpi} DPI");
      Check(expanded.CardBounds(19).Bottom + Px(12) == expanded.ContentHeight,
        $"the bottom row remains inside the scroll range at {dpi} DPI");

      var narrow = ManagerLayout.ArrangeWallpapers(Px(175), height, 20, dpi, scrollbar);
      Check(narrow.Columns == 1 && narrow.CardBounds(0).Right == Px(175) - Px(4) - scrollbar,
        $"the single column shrinks to the viewport at {dpi} DPI");
      Check(ManagerLayout.ArrangeWallpapers(width, height, 0, dpi, scrollbar).ContentHeight == 0,
        $"empty search results do not scroll at {dpi} DPI");

      var widePanes = ManagerLayout.WorkbenchColumns(Px(1800), dpi);
      Check(widePanes.Rail == Px(168) && widePanes.Inspector == Px(385),
        $"wide gallery receives remaining width at {dpi} DPI");
      var thumbnail = new Size(Px(140), Px(93));
      var spacing = ManagerLayout.WorkshopCardSpacing(thumbnail, dpi);
      Check(spacing.Width >= Px(160) && spacing.Width * 5 + Px(24) <= Px(840),
        $"five Steam Workshop cards retain end padding at {dpi} DPI");
      var wideTarget = new Size(1920, 1080);
      var lowPreview = ManagerLayout.PreviewBounds(new Size(Px(320), Px(300)), dpi, wideTarget);
      var tallPreview = ManagerLayout.PreviewBounds(new Size(Px(320), Px(660)), dpi, wideTarget);
      Check(lowPreview.Height == Px(120) && tallPreview.Size == new Size(Px(320), Px(180)),
        $"limited height scales the wide preview without stretching at {dpi} DPI");
      var portraitPreview = ManagerLayout.PreviewBounds(new Size(Px(320), Px(660)), dpi, new Size(4, 5));
      Check(Math.Abs(portraitPreview.Width / (double)portraitPreview.Height - 0.8) < 0.004 &&
        Math.Abs(portraitPreview.Left - (Px(320) - portraitPreview.Right)) <= 1,
        $"the preview centers a portrait Codex viewport at {dpi} DPI");
      var designPreview = ManagerLayout.PreviewBounds(
        new Size(Px(800), Px(660)), dpi, new Size(4, 5), design: true);
      Check(designPreview.Height > portraitPreview.Height &&
        Math.Abs(designPreview.Width / (double)designPreview.Height - 0.8) < 0.004,
        $"the expanded design canvas gives the same target ratio more space at {dpi} DPI");
    }

    var compactScreen = new Size(1366, 720);
    var (compactMinimum, compactInitial) = ManagerLayout.WindowSizes(compactScreen, 168);
    Check(compactInitial == compactScreen && compactMinimum.Height <= compactScreen.Height &&
      ManagerLayout.WorkbenchColumns(compactInitial.Width, 168).CompactRail, "a 175% laptop work area opens in compact mode");
    var (desktopMinimum, desktopInitial) = ManagerLayout.WindowSizes(new Size(1920, 1032), 192);
    Check(desktopMinimum == new Size(1000, 840) && desktopInitial == new Size(1920, 1032),
      "a 200% work area bounds the initial window");

    var viewport = new SizeF(400, 200);
    var portrait = new SizeF(300, 600);
    Check(ManagerLayout.PreviewMediaBounds(viewport, portrait, false, 1, 0.5, 0.5) ==
      new RectangleF(0, -300, 400, 800), "cover fills the viewport and centers the cropped portrait");
    Check(ManagerLayout.PreviewMediaBounds(viewport, portrait, false, 2, 1, 0) ==
      new RectangleF(-400, 0, 800, 1600), "zoom compounds cover and preserves edge alignment");
    Check(ManagerLayout.PreviewMediaBounds(viewport, portrait, true, 3, 0, 1) ==
      new RectangleF(150, 0, 100, 200), "contain always centers the whole unzoomed image");
    Check(ManagerLayout.DragPreviewPosition(0.5, 150, 600) == 0.25 &&
      ManagerLayout.DragPreviewPosition(0.5, 999, 600) == 0 &&
      ManagerLayout.DragPreviewPosition(0.5, -999, 600) == 1 &&
      ManagerLayout.DragPreviewPosition(0.5, 150, 0) == 0.5,
      "dragging tracks the visible image, clamps both limits and preserves a fitted axis");
    var point = new PointF(108, 73);
    var framing = new WallpaperFraming("cover", 1.3, .4, .62);
    foreach (var mirror in new[] { true, false })
    {
      var before = ManagerLayout.PreviewMediaBounds(viewport, portrait, false, framing.Zoom, framing.X, framing.Y);
      var enlarged = ManagerLayout.ZoomAt(viewport, before, point, framing, 2.5, mirror);
      var after = ManagerLayout.PreviewMediaBounds(viewport, portrait, false, enlarged.Zoom, enlarged.X, enlarged.Y);
      float px = mirror ? viewport.Width - point.X : point.X;
      Check(Math.Abs((px - before.Left) / before.Width - (px - after.Left) / after.Width) < 1e-5 &&
        Math.Abs((point.Y - before.Top) / before.Height - (point.Y - after.Top) / after.Height) < 1e-5,
        "wheel zoom preserves the source pixel under the cursor, including mirrored images");
      var restored = ManagerLayout.ZoomAt(viewport, after, point, enlarged, framing.Zoom, mirror);
      Check(Math.Abs(restored.X - framing.X) < 1e-5 && Math.Abs(restored.Y - framing.Y) < 1e-5,
        "opposite wheel changes preserve the composition");
      Check(ManagerLayout.ZoomAt(viewport, before, point, framing, 8, mirror).Zoom == 3 &&
        ManagerLayout.ZoomAt(viewport, before, point, framing, -.1, mirror).Zoom == 1,
        "wheel zoom respects the saved wallpaper limits");
    }
    var contain = new WallpaperFraming("contain", 1, .5, .5);
    Check(ManagerLayout.ZoomAt(viewport, new RectangleF(0, 0, 100, 200), point, contain, 2, false) == contain &&
      ManagerLayout.ZoomAt(viewport, RectangleF.Empty, point, framing, 2, true) == framing,
      "contain and unloaded frames ignore zoom");
    foreach (int dpi in new[] { 96, 120, 144, 168, 192, 216, 240, 288 })
      foreach (int width in new[] { 480, 500, 665, 747, 748, 749, 819, 989, 990, 991, 1100, 1350, 1920, 3440 })
        foreach (int requested in new[] { -1, 0, 243, 318, 620, 640, 900 })
          foreach (bool compact in new[] { false, true })
            foreach (bool hidden in new[] { false, true })
              foreach (bool full in new[] { false, true })
                foreach (bool reveal in new[] { false, true })
                {
                  int Px(int n) => (int)Math.Round(n * dpi / 96d);
                  var client = new Size(Px(width), Px(371));
                  var panel = ManagerLayout.ArrangeWorkspace(client, dpi, requested, compact, hidden, full, reveal);
                  var columns = new[] { panel.Navigation, panel.Gallery, panel.Divider, panel.Preview };
                  var visible = columns.Where(r => !r.IsEmpty).ToList();
                  Check(visible.Count >= 1 && visible[0].Left == Px(10) && visible[^1].Right == client.Width - Px(10),
                    "workspace fills the usable width at every scale");
                  Check(visible.All(r => r.Height == client.Height - Px(10) && r.Width > 0), "all columns align vertically");
                  for (var col = 1; col < visible.Count; col++)
                    Check(visible[col].Left >= visible[col - 1].Right, "neighboring panes never overlap");
                  Check(panel.SinglePane == (width < 748) && panel.Navigation.IsEmpty == full, "responsive breakpoints");
                  Check(panel.Gallery.IsEmpty == (full || panel.SinglePane && reveal), "narrow preview replaces gallery");
                  Check(!panel.Preview.IsEmpty == (full || (panel.SinglePane ? reveal : !hidden)), "inspector visibility");
                  if (!panel.Divider.IsEmpty)
                    Check(panel.Gallery.Width >= Px(310) && panel.Preview.Width >= Px(262) &&
                      panel.Preview.Width <= Px(640) && panel.Divider.Width == Px(9), "resizable panel bounds");
                  if (full) Check(visible.Count == 1, "canvas mode dedicates all inner space to the preview");
                }
    var status = new DreamSkinStatus(true, true, false, "Same title", "a.jpg", null, 100, 10, "file-a", "id");
    Check(status.HasSameWallpaper(status with { RevealPercent = 31, Paused = true }),
      "playback changes leave pending slider gestures valid");
    Check(!status.HasSameWallpaper(status with { FramingIdentity = "b" }) &&
          !status.HasSameWallpaper(status with { MediaPath = "b.jpg" }) &&
          !status.HasSameWallpaper(status with { ActiveThemeId = "next" }),
      "neither a shared source nor a shared title lets stale edits target a new selection");
    Console.WriteLine("Manager layout checks passed.");
  }

  private static void Check(bool condition, string assertion)
  {
    if (!condition)
    {
      throw new InvalidOperationException(assertion);
    }
  }
}
