using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

internal sealed partial class StudioGallery
{
  private const TextFormatFlags Line = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding |
    TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;

  private void ReleaseIcons()
  {
    foreach (var icon in _icons.Values) icon.Dispose();
    _icons.Clear();
  }

  private void DrawIcon(Graphics g, ActionGlyph glyph, Color color, Rectangle bounds, int logicalSize)
  {
    int dpi = Math.Max(48, (int)Math.Round(DeviceDpi * logicalSize / 18d));
    var key = (glyph, color.ToArgb(), dpi);
    if (!_icons.TryGetValue(key, out var image))
      _icons.Add(key, image = ActionButton.DrawGlyph(glyph, color, dpi));
    g.DrawImageUnscaled(image, bounds.Left + (bounds.Width - image.Width) / 2, bounds.Top + (bounds.Height - image.Height) / 2);
  }

  private Rectangle HeartBounds(Rectangle r)
  {
    int side = Px(26);
    return _mode == GalleryMode.Grid ? new Rectangle(r.Right - side - Px(5), r.Top + Px(5), side, side)
      : new Rectangle(r.Right - side - Px(5), r.Y + (r.Height - side) / 2, side, side);
  }

  private static void FillRound(Graphics g, Rectangle r, int radius, Color color)
  {
    if (r.Width < 1 || r.Height < 1) return;
    using var shape = ActionButton.Round(r, Math.Min(Math.Min(r.Width, r.Height), radius * 2));
    using var fill = new SolidBrush(color);
    g.FillPath(fill, shape);
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    PaintGallery(e.Graphics, e.ClipRectangle, true);
    // The locator is a separate HWND. Refresh its sampled background when
    // anything underneath changes, including scroll and thumbnail decoding.
    if (_locate is { Visible: true } && e.ClipRectangle.IntersectsWith(_locate.Bounds))
      _locate.Invalidate();
    base.OnPaint(e);
  }

  internal void PaintLocatorBackground(Graphics g, Rectangle bounds)
  {
    var state = g.Save();
    try
    {
      g.TranslateTransform(-bounds.X, -bounds.Y);
      PaintGallery(g, bounds, false);
    }
    finally { g.Restore(state); }
  }

  private void PaintGallery(Graphics g, Rectangle clip, bool requestCovers)
  {
    var theme = StudioTheme.Current;
    if (!ReferenceEquals(theme, _iconTheme)) { ReleaseIcons(); _iconTheme = theme; }
    using (var background = new SolidBrush(theme.Surface)) g.FillRectangle(background, clip);
    if (_disposed || _paused || Width < 4 || Height < 4) return;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.Bilinear;
    if (_items.Count == 0) { PaintEmpty(g, theme); return; }
    int first = _grid.First(_offset);
    int limit = _grid.Limit(_offset);
    for (int i = first; i < limit; i++)
    {
      var rect = ItemBounds(i);
      if (rect.Width < 4 || !Rectangle.Inflate(rect, Px(4), Px(4)).IntersectsWith(clip)) continue;
      DrawCell(g, theme, i, rect, _items[i]);
    }
    if (Thumb is { IsEmpty: false } thumb)
      FillRound(g, thumb, thumb.Width, StudioTheme.Mix(theme.Surface, theme.Muted, _dragBar ? .90f : _overBar ? .65f : .32f));
    if (requestCovers) RequestCovers();
  }

  private void DrawCell(Graphics g, StudioTheme t, int index, Rectangle r, WallpaperEngineGalleryItem item)
  {
    bool active = item.Id == _active, selected = index == _selection;
    bool focused = selected && Focused && ShowFocusCues;
    bool favorite = IsFavorite?.Invoke(item.Id) == true;
    bool pressed = index == _down && !_pressedHeart;
    bool hovering = index == _hot;
    bool detailed = _mode != GalleryMode.Grid;
    float motion = 0;
    if (hovering || index == _outgoing)
    {
      var elapsed = _hoverStart == 0 ? 1f : Math.Min(1f, (float)Stopwatch.GetElapsedTime(_hoverStart).TotalMilliseconds / 125);
      motion = hovering ? 1 - MathF.Pow(1 - elapsed, 3) : (1 - elapsed) * (1 - elapsed);
    }
    var thumb = r;
    int ordinal = DraftOrder?.GetValueOrDefault(item.Id) ?? 0;
    bool checkedItem = ordinal > 0;
    Color caption = t.Ink;
    if (selected || checkedItem) caption = t.Accent;
    if (!item.CanApply) caption = t.Muted;
    var background = t.Surface;
    if (detailed)
    {
      background = selected || checkedItem ? t.Selection : StudioTheme.Mix(t.Surface, t.Hover, motion);
      if (pressed) background = t.Hover;
      FillRound(g, r, Px(9), background);
      thumb = new Rectangle(r.X + Px(6), r.Y + Px(6), Math.Min(r.Width / 3, _grid.MediaHeight * 16 / 9), _grid.MediaHeight);
    }
    else thumb.Height = _grid.MediaHeight;
    if (thumb.Width < 3 || thumb.Height < 3) return;
    var radius = Px(detailed ? 6 : 9);
    var media = Cached(item.Id);
    using (var frame = ActionButton.Round(thumb, Math.Min(radius * 2, Math.Min(thumb.Width, thumb.Height))))
    {
      if (item is { Source: "saved-theme", Type: "empty" })
      {
        using var fill = new SolidBrush(pressed ? t.Selection : t.Raised);
        g.FillPath(fill, frame);
        var center = thumb;
        if (!detailed && thumb.Height > Px(65)) center.Y -= Px(10);
        DrawIcon(g, ActionGlyph.Window, t.Muted, center, detailed ? 17 : 24);
        if (center.Y < thumb.Y)
          TextRenderer.DrawText(g, "无壁纸", StudioTypography.For(9f, FontStyle.Regular),
            new Rectangle(thumb.X, thumb.Y + thumb.Height / 2 + Px(4), thumb.Width, Px(24)),
            t.Muted, Line | TextFormatFlags.HorizontalCenter);
      }
      else if (media is null)
      {
        using var baseFill = new SolidBrush(t.Raised);
        g.FillPath(baseFill, frame);
        DrawIcon(g, ActionGlyph.Picture, t.Muted, thumb, detailed ? 15 : 20);
        if (_unavailable.Contains(item.Id) && !detailed && thumb.Height > Px(80))
          TextRenderer.DrawText(g, "暂无预览", StudioTypography.For(8.25f, FontStyle.Regular),
            new Rectangle(thumb.X, thumb.Y + thumb.Height / 2 + Px(10), thumb.Width, Px(24)), t.Muted, Line | TextFormatFlags.HorizontalCenter);
      }
      else
      {
        var oldInterpolation = g.InterpolationMode;
        var oldOffset = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        bool pending = media.Tag is GalleryImageKind.Pending;
        // Rounding a column edge may leave a subpixel mismatch. Use the
        // actual artwork rectangle otherwise, with a tiny, softened extension
        // of its colours outside the image. The preview stays unmodified.
        var dest = thumb;
        if (_covers[item.Id].Surround is { } surround)
        {
          g.InterpolationMode = InterpolationMode.Bilinear;
          g.DrawImage(surround, thumb, 1, 1, surround.Width - 2, surround.Height - 2, GraphicsUnit.Pixel);
          double fit = Math.Min(thumb.Width / (double)media.Width, thumb.Height / (double)media.Height);
          int w = Math.Max(1, (int)Math.Round(media.Width * fit));
          int h = Math.Max(1, (int)Math.Round(media.Height * fit));
          if (thumb.Width - w > 1 || thumb.Height - h > 1)
            dest = new Rectangle(thumb.X + (thumb.Width - w) / 2, thumb.Y + (thumb.Height - h) / 2, w, h);
        }
        if (!pending)
        {
          if (dest.Width >= media.Width * 2) g.InterpolationMode = InterpolationMode.HighQualityBilinear;
          g.DrawImage(media, dest, 0, 0, media.Width, media.Height, GraphicsUnit.Pixel);
        }
        g.InterpolationMode = oldInterpolation;
        g.PixelOffsetMode = oldOffset;
        if (pending)
        {
          var pill = new Rectangle(thumb.X + (thumb.Width - Px(36)) / 2, thumb.Y + (thumb.Height - Px(20)) / 2, Px(36), Px(20));
          FillRound(g, pill, Px(10), Color.FromArgb(144, 20, 24, 36));
          using var dot = new SolidBrush(Color.White);
          for (int n = -1; n <= 1; n++)
            g.FillEllipse(dot, thumb.X + thumb.Width / 2 + n * Px(7) - Px(2), thumb.Y + thumb.Height / 2 - Px(2), Px(4), Px(4));
        }
        else if (media.Tag is GalleryImageKind.Cover && !detailed && thumb.Width >= Px(82))
        {
          var label = new Rectangle(thumb.Right - Px(42), thumb.Bottom - Px(24), Px(37), Px(19));
          FillRound(g, label, Px(7), Color.FromArgb(182, 19, 23, 32));
          TextRenderer.DrawText(g, "封面", StudioTypography.For(8f, FontStyle.Regular), label, Color.White,
            Line | TextFormatFlags.HorizontalCenter);
        }
        using var corners = new GraphicsPath(FillMode.Alternate);
        corners.AddRectangle(Rectangle.Inflate(thumb, 1, 1));
        corners.AddPath(frame, false);
        using var cutout = new SolidBrush(background);
        g.FillPath(cutout, corners);
        if (!item.CanApply || pressed)
        {
          using var shade = new SolidBrush(Color.FromArgb(pressed ? 46 : 93, 8, 10, 18));
          g.FillPath(shade, frame);
        }
        using var hairline = new Pen(Color.FromArgb(t.IsDark ? 32 : 23, t.Ink), 1);
        g.DrawPath(hairline, frame);
      }
    }
    if (selected || checkedItem || focused || !detailed && motion > 0)
    {
      var outline = Rectangle.Inflate(detailed ? r : thumb, Px(2), Px(2));
      using var line = ActionButton.Round(outline, (radius + Px(2)) * 2);
      var color = selected || checkedItem ? t.Accent : StudioTheme.Mix(t.Surface, t.Accent, motion * .46f);
      using var pen = new Pen(color, (selected || checkedItem ? 1.8f : 1.1f) * DeviceDpi / 96f);
      g.DrawPath(pen, line);
    }

    if (string.Equals(item.Id, _locatedId, StringComparison.OrdinalIgnoreCase))
    {
      var outline = Rectangle.Inflate(detailed ? r : thumb, Px(2), Px(2));
      using var line = ActionButton.Round(outline, (radius + Px(2)) * 2);
      using var pen = new Pen(t.Accent, 3.5f * DeviceDpi / 96f);
      g.DrawPath(pen, line);
    }

    if (active || _applying == item.Id || !item.CanApply)
    {
      string flag = _applying == item.Id ? "应用中" : active ? "使用中" : "不可用";
      bool small = thumb.Width < Px(79);
      var badge = new Rectangle(thumb.X + Px(5), thumb.Y + Px(5), Px(small ? 18 : 56), Px(19));
      if (badge.Right <= thumb.Right)
      {
        FillRound(g, badge, Px(7), Color.FromArgb(214, 19, 23, 32));
        var dotColor = _applying == item.Id ? Color.FromArgb(255, 202, 110)
          : active ? Color.FromArgb(102, 238, 188) : Color.FromArgb(252, 164, 159);
        using var dot = new SolidBrush(dotColor);
        int d = Px(6);
        g.FillEllipse(dot, badge.X + Px(6), badge.Y + (badge.Height - d) / 2, d, d);
        if (!small) TextRenderer.DrawText(g, flag, StudioTypography.For(8f, FontStyle.Bold),
          new Rectangle(badge.Left + Px(16), badge.Top, badge.Width - Px(17), badge.Height), Color.White, Line);
      }
    }

    int textX = detailed ? thumb.Right + Px(10) : r.Left;
    int textWidth = Math.Max(0, r.Right - textX - (detailed ? Px(35) : 0));
    if (!detailed)
    {
      var glyph = item.Type switch
      {
        "scene" => ActionGlyph.Workshop,
        "video" => ActionGlyph.Play,
        "web" or "empty" => ActionGlyph.Window,
        "slideshow" => ActionGlyph.SavedThemes,
        _ => ActionGlyph.Picture
      };
      var kind = new Rectangle(textX, thumb.Bottom + Px(2), Px(14), r.Height - thumb.Height);
      DrawIcon(g, glyph, selected ? t.Accent : t.Muted, kind, 13);
      textX += Px(18); textWidth -= Px(18);
    }
    if (textWidth > 2)
    {
      var title = detailed
        ? new Rectangle(textX, r.Top + (_mode == GalleryMode.List ? Px(7) : 0), textWidth, _mode == GalleryMode.List ? Px(24) : r.Height)
        : new Rectangle(textX, thumb.Bottom + Px(2), textWidth, r.Height - thumb.Height);
      TextRenderer.DrawText(g, item.Title, StudioTypography.For(detailed ? 9.6f : 9.1f, selected ? FontStyle.Bold : FontStyle.Regular),
        title, caption, Line);
      if (_mode == GalleryMode.List)
      {
        string source = item.Source switch { "manager-local" => "本地", "saved-theme" => "已保存主题", _ => "Wallpaper Engine" };
        TextRenderer.DrawText(g, $"{item.TypeLabel}   ·   {source}", StudioTypography.For(8.6f, FontStyle.Regular),
          new Rectangle(textX, title.Bottom, textWidth, Px(22)), t.Muted, Line);
      }
    }
    var heart = HeartBounds(r);
    if (DraftOrder is not null)
    {
      if (checkedItem || hovering)
      {
        if (checkedItem)
        {
          if (ordinal >= 100) heart = Rectangle.FromLTRB(heart.Left - Px(ordinal >= 1000 ? 11 : 5), heart.Top, heart.Right, heart.Bottom);
          FillRound(g, heart, Px(9), t.Primary);
          TextRenderer.DrawText(g, ordinal.ToString(), StudioTypography.For(8.8f, FontStyle.Bold),
            heart, t.OnPrimary, Line | TextFormatFlags.HorizontalCenter);
        }
        else
        {
          FillRound(g, heart, Px(9), Color.FromArgb(160, 25, 30, 38));
          DrawIcon(g, ActionGlyph.Add, Color.White, heart, 16);
        }
      }
    }
    else if (FavoriteToggled is not null && (hovering || favorite || focused || index == _pulse))
    {
      var ink = favorite ? (detailed && !t.IsDark ? Color.FromArgb(199, 43, 79) : Color.FromArgb(255, 102, 134))
        : detailed ? t.Muted : Color.White;
      if (!detailed)
      {
        using var disc = new SolidBrush(Color.FromArgb(_pressedHeart && index == _down ? 218 : 154, 10, 14, 25));
        g.FillEllipse(disc, heart);
      }
      float pulse = index == _pulse && _pulseStart != 0
        ? MathF.Sin(MathF.PI * Math.Min(1, (float)Stopwatch.GetElapsedTime(_pulseStart).TotalMilliseconds / 195)) : 0;
      DrawIcon(g, favorite ? ActionGlyph.HeartFilled : ActionGlyph.Heart, ink, heart, 15 + (int)Math.Round(3 * pulse));
    }
    if (focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -1, -1), caption, background);
  }

  private Rectangle EmptyButton => new((Width - Px(108)) / 2, Math.Min(Height - Px(34), Height / 2 + Px(24)), Px(108), Px(31));
  private void PaintEmpty(Graphics g, StudioTheme t)
  {
    var top = Height / 2 - (_emptyAction ? Px(43) : Px(24));
    if (Height > Px(145))
      DrawIcon(g, LoadFailed ? ActionGlyph.Refresh : _emptyAction ? ActionGlyph.Search : ActionGlyph.Picture, t.Muted, new Rectangle(0, top - Px(11), Width, Px(28)), 24);
    var description = new Rectangle(Px(4), Math.Max(0, top + Px(20)), Math.Max(1, Width - Px(8)), Math.Min(Px(38), Height));
    TextRenderer.DrawText(g, _emptyText, Font, description, t.Muted, TextFormatFlags.NoPrefix |
      TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    if (!HasEmptyAction) return;
    var tint = _emptyPressed && _emptyHot ? t.Primary : _emptyHot ? StudioTheme.Mix(t.Selection, t.Accent, .12f) : t.Selection;
    FillRound(g, EmptyButton, Px(8), tint);
    if (Focused && ShowFocusCues)
    {
      using var outline = ActionButton.Round(Rectangle.Inflate(EmptyButton, -Px(1), -Px(1)), Px(14));
      using var pen = new Pen(t.Accent, Px(1));
      g.DrawPath(pen, outline);
    }
    TextRenderer.DrawText(g, EmptyLabel, Font, EmptyButton, _emptyPressed && _emptyHot ? t.OnPrimary : t.Accent,
      Line | TextFormatFlags.HorizontalCenter);
  }
}
