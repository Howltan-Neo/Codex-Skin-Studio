using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A real button keeps keyboard and accessibility behavior while its window
// region prevents the square corners from covering gallery content.
internal sealed class LocateOverlay : Button
{
  private bool _hover;
  internal LocateOverlay()
  {
    AccessibleName = "定位当前壁纸";
    AccessibleRole = AccessibleRole.PushButton;
    TabStop = true;
    Cursor = Cursors.Hand;
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
  }

  protected override void OnResize(EventArgs e)
  {
    base.OnResize(e);
    using var path = new GraphicsPath();
    path.AddEllipse(0, 0, Math.Max(1, Width), Math.Max(1, Height));
    Region = new Region(path);
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    var theme = StudioTheme.Current;
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.Clear(theme.Surface);
    using var fill = new SolidBrush(_hover ? theme.Accent : theme.Selection);
    g.FillEllipse(fill, .5f, .5f, Width - 1, Height - 1);
    using var edge = new Pen(theme.Edge);
    g.DrawEllipse(edge, .5f, .5f, Width - 1, Height - 1);
    float scale = Width / 44f, cx = Width / 2f, cy = Height / 2f;
    using var pen = new Pen(_hover ? theme.OnAccent : theme.Accent, Math.Max(1.5f, 1.8f * scale));
    g.DrawEllipse(pen, cx - 6 * scale, cy - 6 * scale, 12 * scale, 12 * scale);
    g.DrawEllipse(pen, cx - 2 * scale, cy - 2 * scale, 4 * scale, 4 * scale);
    g.DrawLine(pen, cx, cy - 10 * scale, cx, cy - 6 * scale);
    g.DrawLine(pen, cx, cy + 6 * scale, cx, cy + 10 * scale);
    g.DrawLine(pen, cx - 10 * scale, cy, cx - 6 * scale, cy);
    g.DrawLine(pen, cx + 6 * scale, cy, cx + 10 * scale, cy);
    if (Focused && ShowFocusCues)
    {
      using var focus = new Pen(pen.Color, Math.Max(1, scale)) { DashStyle = DashStyle.Dot };
      g.DrawEllipse(focus, 3 * scale, 3 * scale, Width - 6 * scale - 1, Height - 6 * scale - 1);
    }
  }
}
