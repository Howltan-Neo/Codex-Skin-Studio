using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

internal sealed class StudioThemeSwitch : Control
{
  // Settings use 0 for system, 1 for light and 2 for dark.
  private static readonly (int Preference, string Label)[] Modes = [(1, "浅色"), (0, "跟随系统"), (2, "深色")];
  private readonly Option[] _options;
  private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
  private readonly Motion _position = new(210, .23, 1, .32);
  private readonly Motion _tone = new(180, .25, .1, .25);
  private int _selected;
  private int _hot = -1;
  private bool _vertical;

  internal event Action<int>? SelectionRequested;
  internal event Action<float>? ToneChanged;

  public StudioThemeSwitch()
  {
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    TabStop = false;
    AccessibleName = "工作台外观";
    AccessibleRole = AccessibleRole.Grouping;
    _options = Modes.Select((mode, index) => new Option(this, index, mode.Label)).ToArray();
    Controls.AddRange(_options);
    _timer.Tick += (_, _) => Advance(Stopwatch.GetTimestamp());
  }

  internal bool Vertical
  {
    get => _vertical;
    set
    {
      if (_vertical == value) return;
      _vertical = value;
      PerformLayout();
      Invalidate(true);
    }
  }

  internal void SetAppearance(int preference, bool dark, bool animate)
  {
    int index = Array.FindIndex(Modes, mode => mode.Preference == preference);
    if (index < 0) index = 1;
    _selected = index;
    for (var i = 0; i < _options.Length; i++)
    {
      _options[i].Checked = i == index;
      _options[i].TabStop = i == index;
    }
    var now = Stopwatch.GetTimestamp();
    var useMotion = animate && Visible && !SystemInformation.HighContrast && System.Windows.SystemParameters.ClientAreaAnimation;
    _position.Aim(index, now, useMotion);
    _tone.Aim(dark ? 1 : 0, now, useMotion);
    Advance(now, forceTone: !useMotion);
    if (_position.Moving || _tone.Moving) _timer.Start();
  }

  private void Advance(long now, bool forceTone = false)
  {
    float previous = _tone.Value;
    _position.Sample(now);
    _tone.Sample(now);
    if (forceTone || previous != _tone.Value) ToneChanged?.Invoke(_tone.Value);
    if (!_position.Moving && !_tone.Moving) _timer.Stop();
    Invalidate(true);
  }

  protected override void OnLayout(LayoutEventArgs e)
  {
    base.OnLayout(e);
    if (_options is null) return;
    int inset = LogicalToDeviceUnits(3);
    var area = Rectangle.Inflate(ClientRectangle, -inset, -inset);
    if (area.Width <= 0 || area.Height <= 0) return;
    var length = Vertical ? area.Height : area.Width;
    for (var i = 0; i < 3; i++)
    {
      var start = i * length / 3;
      var size = (i + 1) * length / 3 - start;
      _options[i].Bounds = Vertical
        ? new Rectangle(area.Left, area.Top + start, area.Width, size)
        : new Rectangle(area.Left + start, area.Top, size, area.Height);
    }
  }

  protected override void OnPaint(PaintEventArgs e) => PaintFace(e.Graphics);

  private void PaintFace(Graphics g, int optionIndex = -1)
  {
    var saved = g.Save();
    try
    {
      g.Clear(Parent?.BackColor ?? BackColor);
      var scale = DeviceDpi / 96f;
      g.ScaleTransform(scale, scale);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      var width = ClientSize.Width / scale;
      var height = ClientSize.Height / scale;
      if (width < 12 || height < 12) return;
      var dark = _tone.Value;
      var contrast = SystemInformation.HighContrast;
      Color Ink(int light, int night) => StudioTheme.Mix(Color.FromArgb(light | unchecked((int)0xff000000)),
        Color.FromArgb(night | unchecked((int)0xff000000)), dark);
      var track = new RectangleF(.5f,.5f,width-1,height-1);
      FillRound(g, track, 12, contrast ? SystemColors.Window : Ink(0xdbe8f2,0x24232f),
        contrast ? SystemColors.WindowText : Ink(0xbfd2e1,0x393746));
      var cellWidth = (width-6) / (Vertical ? 1 : 3);
      var cellHeight = (height-6) / (Vertical ? 3 : 1);
      RectangleF Cell(float at) => new(3 + (Vertical ? 0 : at*cellWidth), 3 + (Vertical ? at*cellHeight : 0), cellWidth,cellHeight);
      var thumb = Cell(_position.Value);
      thumb.Inflate(-.45f,-.45f);
      if (!contrast)
      {
        var shadow = thumb;
        shadow.Offset(0, 1);
        FillRound(g, shadow, 9, Color.FromArgb(35, StudioTheme.Mix(Color.FromArgb(43, 74, 98), Color.FromArgb(5, 4, 12), dark)));
      }
      FillRound(g, thumb, 9, contrast ? SystemColors.Highlight : Ink(0xfbfdff,0x40364f),
        contrast ? SystemColors.Highlight : Ink(0xadc8dc,0x655578));
      if (optionIndex < 0) return;
      var cell = Cell(optionIndex);
      if (optionIndex == _hot && optionIndex != _selected)
      {
        cell.Inflate(-1,-1);
        FillRound(g, cell, 8, Color.FromArgb(20, contrast ? SystemColors.Highlight : StudioTheme.Current.Ink));
      }
      var ink = contrast ? (optionIndex == _selected ? SystemColors.HighlightText : SystemColors.WindowText)
        : optionIndex != _selected ? Ink(0x516981,0xa6a4b7)
        : optionIndex == 0 ? Ink(0xa66a13,0xedc987) : Ink(0x145f98,0xcfbaff);
      DrawIcon(g, optionIndex, cell.X + cell.Width / 2, cell.Y + cell.Height / 2, ink, _options[optionIndex].Pressed);
      if (_options[optionIndex].Focused && _options[optionIndex].KeyboardFocus)
      {
        cell.Inflate(-1.25f,-1.25f);
        FillRound(g, cell, 8, Color.Transparent, contrast ? SystemColors.WindowText : Ink(0x216baa,0xc3a5fa));
      }
    }
    finally { g.Restore(saved); }
  }

  private static void FillRound(Graphics g, RectangleF bounds, float radius, Color fill, Color? edge = null, float strokeWidth = 1)
  {
    var d = Math.Min(radius*2, Math.Min(bounds.Width, bounds.Height));
    if (d <= 0) return;
    using var path = new GraphicsPath();
    path.AddArc(bounds.Left,bounds.Top,d,d,180,90);
    path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
    path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
    path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
    path.CloseFigure();
    if (fill.A != 0) { using var brush = new SolidBrush(fill); g.FillPath(brush,path); }
    if (edge is Color color) { using var pen = new Pen(color, strokeWidth); g.DrawPath(pen,path); }
  }

  private static void DrawIcon(Graphics g, int index, float cx, float cy, Color color, bool pressed)
  {
    var state = g.Save();
    var size = pressed ? 16.75f : 18f;
    g.TranslateTransform(cx - size / 2, cy - size / 2);
    g.ScaleTransform(size / 24, size / 24);
    using var pen = new Pen(color,1.65f) { StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round };
    switch (index)
    {
      case 0:
        g.DrawEllipse(pen,8,8,8,8);
        for (var ray = 0; ray < 8; ray++)
        {
          var angle = ray * MathF.PI / 4;
          var x = MathF.Cos(angle); var y = MathF.Sin(angle);
          g.DrawLine(pen,12+7.2f*x,12+7.2f*y,12+9.7f*x,12+9.7f*y);
        }
        break;
      case 1:
        FillRound(g,new RectangleF(2.5f,4,19,13),2.6f,Color.Transparent,color,1.65f);
        g.DrawLine(pen,12,17,12,20.1f); g.DrawLine(pen,8,20.1f,16,20.1f);
        break;
      case 2:
        using (var moon = new GraphicsPath())
        {
          moon.AddBezier(20.5f,14.4f,13,17.1f,6.8f,10.6f,9.6f,3.4f);
          moon.AddBezier(9.6f,3.4f,1.2f,5.4f,.8f,17.3f,9.1f,20.6f);
          moon.AddBezier(9.1f,20.6f,14.4f,22.6f,19.3f,19.5f,20.5f,14.4f);
          g.DrawPath(pen,moon);
        }
        break;
    }
    g.Restore(state);
  }

  private void SetHovered(int hovered)
  {
    _hot = hovered;
    Invalidate(true);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _timer.Dispose();
    base.Dispose(disposing);
  }

  // Separate clocks let a system appearance change animate the palette without moving the middle selection.
  private sealed class Motion(int milliseconds, double firstX, double firstY, double secondX)
  {
    private long _started;
    private float _from;
    private float _target;
    public float Value { get; private set; }
    public bool Moving { get; private set; }
    public void Aim(float target, long now, bool animate)
    {
      if (!animate)
      {
        Value = _target = target;
        Moving = false;
        return;
      }
      if (_target == target) return;
      _from = Value;
      _target = target;
      _started = now;
      Moving = _from != target;
    }
    public void Sample(long now)
    {
      if (!Moving) return;
      var t = Stopwatch.GetElapsedTime(_started,now).TotalMilliseconds / milliseconds;
      if (t <= 0) return;
      if (t >= 1) { Value = _target; Moving = false; return; }
      // Invert the x coordinate of the preview's CSS cubic-bezier(.23,1,.32,1) and ease curves.
      double low = 0, high = 1, u = 0;
      for (var k = 0; k < 11; k++)
      {
        u = (low + high) / 2;
        var v = 1 - u;
        var x = 3 * v * v * u * firstX + 3 * v * u * u * secondX + u * u * u;
        if (x < t) low = u; else high = u;
      }
      var vFinal = 1 - u;
      var eased = 3 * vFinal * vFinal * u * firstY + 3 * vFinal * u * u + u * u * u;
      Value = _from + (_target - _from) * (float)eased;
    }
  }

  // Real radio buttons retain native accessibility, keyboard focus and independent hit targets.
  // Each button paints the corresponding slice of the same moving track.
  private sealed class Option : RadioButton
  {
    private readonly StudioThemeSwitch _owner;
    private readonly int _index;
    internal bool KeyboardFocus => ShowFocusCues;
    internal bool Pressed => Capture && MouseButtons.HasFlag(MouseButtons.Left);
    public Option(StudioThemeSwitch owner, int index, string label)
    {
      _owner = owner;
      _index = index;
      Text = AccessibleName = label;
      AccessibleRole = AccessibleRole.RadioButton;
      AutoCheck = false;
      AutoSize = false;
      TabStop = false;
      Cursor = Cursors.Hand;
      TabIndex = index;
      SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.AllPaintingInWmPaint, true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
      e.Graphics.TranslateTransform(-Left,-Top);
      _owner.PaintFace(e.Graphics, _index);
    }
    protected override void OnClick(EventArgs e)
    {
      base.OnClick(e);
      _owner.SelectionRequested?.Invoke(Modes[_index].Preference);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
      var next = keyData switch
      {
        Keys.Left or Keys.Up => (_index + 2) % 3, Keys.Right or Keys.Down => (_index + 1) % 3,
        Keys.Home => 0, Keys.End => 2, _ => -1,
      };
      if (next < 0) return base.ProcessCmdKey(ref msg,keyData);
      _owner._options[next].Focus();
      _owner._options[next].PerformClick();
      return true;
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _owner.SetHovered(_index); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _owner.SetHovered(-1); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  }
}
