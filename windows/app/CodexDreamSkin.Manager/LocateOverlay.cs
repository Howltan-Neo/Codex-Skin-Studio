using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// Keep a native button for keyboard navigation and assistive technology.
// Paint against the real tile underneath so the rim isn't a jagged HWND region.
internal sealed class LocateOverlay : Button
{
  private bool _hover, _pressed;
  private Bitmap? _underlay;

  protected override void Dispose(bool disposing)
  {
    if (disposing) { _underlay?.Dispose(); _underlay = null; }
    base.Dispose(disposing);
  }

  internal LocateOverlay()
  {
    AccessibleName = "定位当前壁纸";
    AccessibleDescription = "滚动到正在使用的壁纸并高亮显示，不会切换壁纸。";
    AccessibleRole = AccessibleRole.PushButton;
    TabStop = true;
    Cursor = Cursors.Hand;
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    UseVisualStyleBackColor = false;
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = e.Button == MouseButtons.Left; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _pressed = false; Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    if (Width <= 0 || Height <= 0) return;
    var theme = StudioTheme.Current;
    var g = e.Graphics;
    // ButtonBase can omit the background pass, including during WM_PRINT.
    // Composite both layers in the same buffer, with no erase between them.
    if (Parent is StudioGallery gallery)
    {
      // Give ClearType a small gutter. Clipping a glyph at the leftmost pixel
      // changes its subpixel coverage where the button meets the original row.
      const int pad = 3;
      var rect = Rectangle.Inflate(Bounds, pad, pad);
      if (_underlay?.Size != rect.Size)
      {
        _underlay?.Dispose();
        _underlay = new Bitmap(rect.Width, rect.Height);
      }
      using (var layer = Graphics.FromImage(_underlay)) gallery.PaintLocatorBackground(layer, rect);
      g.DrawImageUnscaled(_underlay, -pad, -pad);
    }
    else g.Clear(theme.Surface);
    var state = g.Save();
    try
    {
      float scale = Math.Min(Width, Height) / 40f;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      g.TranslateTransform(Width * .5f, Height * .5f);
      g.ScaleTransform(scale, scale);
      bool hot = _hover && Enabled;
      var ink = hot ? theme.OnAccent : theme.Accent;
      using var shadow = new SolidBrush(Color.FromArgb(theme.IsDark ? 68 : 34, 15, 22, 50));
      g.FillEllipse(shadow, -19.3f, -18.4f, 38.6f, 38.2f);
      if (_pressed && hot) g.ScaleTransform(.94f, .94f);
      using var surface = new SolidBrush(hot ? theme.Accent : StudioTheme.Mix(theme.Surface, theme.Selection, .35f));
      g.FillEllipse(surface, -18.5f, -18.5f, 37f, 37f);
      using var edge = new Pen(hot ? theme.OnAccent : StudioTheme.Mix(theme.Edge, theme.Accent, .25f), 1f);
      g.DrawEllipse(edge, -18.5f, -18.5f, 37f, 37f);
      if (Focused && ShowFocusCues)
      {
        using var ring = new Pen(ink, 1.2f);
        g.DrawEllipse(ring, -15.8f, -15.8f, 31.6f, 31.6f);
      }

      // Symmetric pin, open centre and a short baseline. Keep the strokes
      // round at fractional scale factors instead of clipping a font glyph.
      using var stroke = new Pen(ink, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
      using var pin = new GraphicsPath();
      pin.AddBezier(0f, 6.8f, -1.25f, 5.75f, -7.05f, .7f, -7.05f, -3.0f);
      pin.AddBezier(-7.05f, -3.0f, -7.05f, -6.98f, -3.96f, -10f, 0f, -10f);
      pin.AddBezier(0f, -10f, 3.96f, -10f, 7.05f, -6.98f, 7.05f, -3.0f);
      pin.AddBezier(7.05f, -3.0f, 7.05f, .7f, 1.25f, 5.75f, 0f, 6.8f);
      pin.CloseFigure();
      g.DrawPath(stroke, pin);
      g.DrawEllipse(stroke, -2.35f, -5.35f, 4.7f, 4.7f);
      g.DrawLine(stroke, -4.5f, 9.5f, 4.5f, 9.5f);
    }
    finally { g.Restore(state); }
  }
}
