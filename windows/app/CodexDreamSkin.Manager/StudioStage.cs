using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// Neutral surround for composition and inspection. Paint only the exposed
// margins of the WPF host. The tint changes once, when a new poster arrives.
internal sealed class StudioStage : Panel
{
  private bool _active;
  private Color _tint;

  internal StudioStage()
  {
    DoubleBuffered = true;
    ResizeRedraw = true;
  }

  internal bool Active
  {
    get => _active;
    set
    {
      if (_active == value) return;
      _active = value;
      Invalidate();
    }
  }

  internal Color Tint
  {
    set
    {
      if (_tint == value) return;
      _tint = value;
      if (_active) Invalidate();
    }
  }

  protected override void OnPaintBackground(PaintEventArgs e)
  {
    base.OnPaintBackground(e);
    if (!_active || ClientSize.Width < 10 || ClientSize.Height < 10) return;
    var theme = StudioTheme.Current;
    var ground = theme.IsDark ? Color.FromArgb(14, 15, 20) : Color.FromArgb(31, 34, 44);
    var tint = _tint.IsEmpty ? theme.Accent : _tint;
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    var area = new Rectangle(0, 0, Width - 1, Height - 1);
    using var path = ActionButton.Round(area, Math.Min(LogicalToDeviceUnits(20), Math.Min(Width - 1, Height - 1)));
    using var fill = new LinearGradientBrush(area, StudioTheme.Mix(ground, tint, .22f),
      StudioTheme.Mix(ground, Color.Black, .27f), 68f);
    g.FillPath(fill, path);
    using var line = new Pen(Color.FromArgb(30, theme.Ink));
    g.DrawPath(line, path);
  }
}
