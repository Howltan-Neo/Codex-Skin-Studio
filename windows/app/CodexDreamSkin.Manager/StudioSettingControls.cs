using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

internal sealed class StudioPaneDivider : Control
{
  private readonly System.Windows.Forms.Timer _dragFrame = new() { Interval = 15 };
  private int _dragOrigin;
  private int _lastDragX;
  private long _lastFrameAt;
  private bool _dragging;
  private bool _hovered;

  internal StudioPaneDivider()
  {
    SetStyle(ControlStyles.Selectable | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    TabStop = true;
    Cursor = Cursors.VSplit;
    _dragFrame.Tick += (_, _) => UpdateDrag(Cursor.Position.X);
    AccessibleRole = AccessibleRole.Separator;
    AccessibleName = "调整右侧栏宽度";
    AccessibleDescription = "按左右方向键调整宽度，按 Home 恢复默认。";
  }

  internal event Action? DragStarted;
  internal event Action<int>? DragMoved;
  internal event Action<int>? StepRequested;
  internal event Action? ResetRequested;

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left) return;
    Focus();
    if (e.Clicks > 1)
    {
      ResetRequested?.Invoke();
      return;
    }
    _lastDragX = _dragOrigin = PointToScreen(e.Location).X;
    _lastFrameAt = 0;
    _dragging = true;
    Capture = true;
    DragStarted?.Invoke();
    _dragFrame.Start();
    Invalidate();
  }

  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    if (_dragging && Environment.TickCount64 - _lastFrameAt >= _dragFrame.Interval)
      UpdateDrag(Cursor.Position.X);
  }

  private void UpdateDrag(int screenX)
  {
    if (!_dragging || screenX == _lastDragX) return;
    _lastDragX = screenX;
    _lastFrameAt = Environment.TickCount64;
    DragMoved?.Invoke(screenX - _dragOrigin);
  }

  protected override void OnMouseUp(MouseEventArgs e)
  {
    base.OnMouseUp(e);
    if (e.Button != MouseButtons.Left) return;
    UpdateDrag(PointToScreen(e.Location).X);
    Capture = false;
  }

  protected override void OnMouseCaptureChanged(EventArgs e)
  {
    base.OnMouseCaptureChanged(e);
    if (Capture || !_dragging) return;
    _dragFrame.Stop();
    _dragging = false;
    Invalidate();
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _dragFrame.Dispose();
    base.Dispose(disposing);
  }

  protected override bool IsInputKey(Keys keyData) =>
    keyData is Keys.Left or Keys.Right or Keys.Home || base.IsInputKey(keyData);

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    switch (e.KeyCode)
    {
      case Keys.Left: StepRequested?.Invoke(16); break;
      case Keys.Right: StepRequested?.Invoke(-16); break;
      case Keys.Home: ResetRequested?.Invoke(); break;
      default: return;
    }
    e.Handled = true;
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    if (!_dragging && !_hovered && !(Focused && ShowFocusCues)) return;
    var height = Math.Min(Height, 64 * DeviceDpi / 96);
    using var pen = new Pen(StudioTheme.Current.Accent, Math.Max(1, 2 * DeviceDpi / 96));
    e.Graphics.DrawLine(pen, Width / 2, (Height - height) / 2, Width / 2, (Height + height) / 2);
  }
}

// The Win32 cue banner uses the system gray even on a dark custom surface.
// Keep the native edit and IME, painting only the empty hint in theme ink.
internal sealed class StudioTextField : TextBox
{
  private string _hint = "";
  private bool _composing;
  internal bool SearchShortcut { get; set; }
  internal string Hint
  {
    get => _hint;
    set { if (_hint != value) { _hint = value; Invalidate(); } }
  }

  protected override void WndProc(ref Message m)
  {
    const int Paint = 0x0f, PrintClient = 0x318, BeginComposition = 0x10d, EndComposition = 0x10e;
    if (m.Msg == BeginComposition) { _composing = true; Invalidate(); }
    base.WndProc(ref m);
    if (m.Msg == EndComposition) { _composing = false; Invalidate(); }
    if (m.Msg is not (Paint or PrintClient) || _composing || TextLength != 0 ||
        string.IsNullOrEmpty(_hint) || !IsHandleCreated || IsDisposed) return;
    using var g = m.WParam == 0 ? CreateGraphics() : Graphics.FromHdc(m.WParam);
    var area = ClientRectangle;
    var ink = SystemInformation.HighContrast ? SystemColors.WindowText : StudioTheme.Current.Muted;
    const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
    if (SearchShortcut && !Focused && Width >= LogicalToDeviceUnits(201))
    {
      TextRenderer.DrawText(g, "Ctrl + F", StudioTypography.For(8.3f, FontStyle.Regular),
        area, ink, flags | TextFormatFlags.Right);
      area.Width -= LogicalToDeviceUnits(58);
    }
    area.X += 1;
    TextRenderer.DrawText(g, _hint, Font, area, ink, flags | TextFormatFlags.EndEllipsis);
  }
}

internal sealed class StudioInput : Panel
{
  private readonly TextBox _input;
  private readonly ActionGlyph? _icon;
  private readonly ClearSearchButton? _clear;
  private bool _hasClearButton;
  private Bitmap? _glyph;

  public StudioInput(TextBox input, ActionGlyph? icon = null)
  {
    _input = input;
    _icon = icon;
    BackColor = StudioTheme.Current.Raised;
    ForeColor = StudioTheme.Current.Muted;
    DoubleBuffered = true;
    ResizeRedraw = true;
    _input.BorderStyle = BorderStyle.None;
    _input.BackColor = BackColor;
    _input.ForeColor = StudioTheme.Current.Ink;
    _input.GotFocus += (_, _) => { _input.Invalidate(); Invalidate(); };
    _input.LostFocus += (_, _) => { _input.Invalidate(); Invalidate(); };
    Controls.Add(_input);
    if (icon == ActionGlyph.Search)
    {
      if (input is StudioTextField field) field.SearchShortcut = true;
      _hasClearButton = input.TextLength > 0;
      _clear = new ClearSearchButton { AccessibleName = "清空搜索", Visible = _hasClearButton };
      _clear.Click += (_, _) => { _input.Clear(); _input.Focus(); };
      _input.TextChanged += OnSearchTextChanged;
      Controls.Add(_clear);
    }
  }

  private void OnSearchTextChanged(object? sender, EventArgs e)
  {
    if (_clear is null) return;
    var visible = _input.TextLength > 0;
    if (_hasClearButton == visible) return;
    _hasClearButton = visible;
    _clear.Visible = visible;
    PerformLayout();
  }

  protected override void OnLayout(LayoutEventArgs e)
  {
    base.OnLayout(e);
    var start = (_icon is null ? 10 : 34) * DeviceDpi / 96;
    var end = (_hasClearButton ? 32 : 10) * DeviceDpi / 96;
    _input.SetBounds(start, Math.Max(0, (Height - _input.PreferredHeight) / 2),
      Math.Max(0, Width - start - end), _input.PreferredHeight);
    if (_clear is not null)
    {
      var size = Math.Min(Height - 4, 25 * DeviceDpi / 96);
      _clear.SetBounds(Math.Max(start, Width - size - 5 * DeviceDpi / 96), (Height - size) / 2,
        Math.Max(0, size), Math.Max(0, size));
    }
  }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button == MouseButtons.Left) _input.Focus();
  }

  protected override void OnForeColorChanged(EventArgs e)
  {
    base.OnForeColorChanged(e);
    ClearGlyph();
  }

  protected override void OnDpiChangedAfterParent(EventArgs e)
  {
    base.OnDpiChangedAfterParent(e);
    ClearGlyph();
    PerformLayout();
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    if (Width < 20 || Height < 16) return;
    var contrast = SystemInformation.HighContrast;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? BackColor);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    var area = new Rectangle(1, 1, Width - 3, Height - 3);
    using var path = ActionButton.Round(area, Math.Min(area.Height, 16 * DeviceDpi / 96));
    using var fill = new SolidBrush(contrast ? SystemColors.Window : BackColor);
    using var line = new Pen(contrast ? SystemColors.WindowText :
      _input.Focused ? StudioTheme.Current.Accent : StudioTheme.Current.Edge);
    g.FillPath(fill, path);
    g.DrawPath(line, path);
    if (_icon is { } icon)
    {
      var glyph = _glyph ??= ActionButton.DrawGlyph(icon, ForeColor, DeviceDpi);
      g.DrawImageUnscaled(glyph, 9 * DeviceDpi / 96, (Height - glyph.Height) / 2);
    }
  }

  private void ClearGlyph()
  {
    _glyph?.Dispose();
    _glyph = null;
    Invalidate();
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      _input.TextChanged -= OnSearchTextChanged;
      _glyph?.Dispose();
    }
    base.Dispose(disposing);
  }

  private sealed class ClearSearchButton : Button
  {
    private bool _hovered;
    private bool _pressed;
    public ClearSearchButton()
    {
      FlatStyle = FlatStyle.Flat;
      FlatAppearance.BorderSize = 0;
      TabStop = true;
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.PushButton;
      SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
      if (Width < 4 || Height < 4) return;
      var g = e.Graphics;
      var theme = StudioTheme.Current;
      g.Clear(SystemInformation.HighContrast ? SystemColors.Window : Parent?.BackColor ?? theme.Raised);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      var scale = DeviceDpi / 96f;
      if ((_hovered || _pressed) && Enabled)
      {
        using var shape = ActionButton.Round(new Rectangle(1, 1, Width - 3, Height - 3),
          Math.Min(Math.Min(Width, Height) - 3, (int)(12 * scale)));
        using var fill = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Highlight : _pressed ? theme.Selection : theme.Hover);
        g.FillPath(fill, shape);
      }
      var ink = SystemInformation.HighContrast ? _hovered || _pressed ? SystemColors.HighlightText : SystemColors.WindowText : theme.Muted;
      using var pen = new Pen(ink, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
      var x = Width / 2f;
      var y = Height / 2f;
      var r = 3.5f * scale;
      g.DrawLine(pen, x - r, y - r, x + r, y + r);
      g.DrawLine(pen, x + r, y - r, x - r, y + r);
      if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -2, -2));
    }
  }
}

internal sealed class StudioTab : RadioButton
{
  private bool _hovered;
  private bool _pressed;

  public ActionGlyph Glyph { get; init; }
  private Bitmap? _icon;
  private (int Ink, int Dpi) _iconKey;

  protected override void Dispose(bool disposing)
  {
    if (disposing) _icon?.Dispose();
    base.Dispose(disposing);
  }

  public StudioTab()
  {
    Appearance = Appearance.Button;
    FlatStyle = FlatStyle.Flat;
    Cursor = Cursors.Hand;
    DoubleBuffered = true;
    Margin = Padding.Empty;
  }

  protected override void OnCheckedChanged(EventArgs e)
  {
    base.OnCheckedChanged(e);
    Invalidate();
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = e.Button == MouseButtons.Left; Invalidate(); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
  protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
    var theme = StudioTheme.Current;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? theme.Surface);
    if (Width > 10 && Height > 10)
    {
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      var bounds = new Rectangle(1, 1, Width - 3, Height - 3);
      if (Enabled && (_hovered || _pressed))
      {
        bounds.Inflate(-2 * DeviceDpi / 96, -3 * DeviceDpi / 96);
        bounds.Height = Math.Max(1, bounds.Height - 2 * DeviceDpi / 96);
        if (bounds.Width > 4 && bounds.Height > 4)
        {
          using var shape = ActionButton.Round(bounds, Math.Min(bounds.Height, 14 * DeviceDpi / 96));
          using var fill = new SolidBrush(_pressed && _hovered ? theme.Selection : theme.Hover);
          g.FillPath(fill, shape);
        }
      }
      var line = Math.Max(1, DeviceDpi / 96);
      using var baseline = new SolidBrush(theme.Edge);
      g.FillRectangle(baseline, 0, Height - line, Width, line);
      if (Checked)
      {
        var thickness = Math.Max(2, (int)Math.Round(2 * DeviceDpi / 96d));
        using var selectedLine = new SolidBrush(Enabled ? theme.Accent : theme.Muted);
        g.FillRectangle(selectedLine, 0, Height - thickness, Width, thickness);
      }
    }
    var ink = Enabled && Checked ? theme.Accent : theme.Muted;
    var key = (ink.ToArgb(), DeviceDpi);
    if (_icon is null || _iconKey != key)
    {
      _icon?.Dispose();
      _icon = ActionButton.DrawGlyph(Glyph, ink, DeviceDpi);
      _iconKey = key;
    }
    const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
    var textWidth = TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags).Width;
    var gap = 4 * DeviceDpi / 96;
    var withIcon = Width >= textWidth + _icon.Width + gap + 8 * DeviceDpi / 96;
    var available = Math.Max(0, Width - (withIcon ? _icon.Width + gap : 0) - 4 * DeviceDpi / 96);
    var width = Math.Min(textWidth, available);
    var x = Math.Max(0, (Width - width - (withIcon ? _icon.Width + gap : 0)) / 2);
    if (withIcon)
    {
      g.DrawImageUnscaled(_icon, x, (Height - _icon.Height) / 2);
      x += _icon.Width + gap;
    }
    TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, width, Height), ink, flags | TextFormatFlags.EndEllipsis);
    if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
  }
}

internal sealed class StudioCheckBox : CheckBox
{
  private bool _hovered;
  private bool _pressed;
  public StudioCheckBox()
  {
    DoubleBuffered = true;
    AutoSize = true;
    Cursor = Cursors.Hand;
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = e.Button == MouseButtons.Left; Invalidate(); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
    var theme = StudioTheme.Current;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? BackColor);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    var scale = DeviceDpi / 96f;
    var size = (int)(13 * scale);
    var box = new Rectangle(1, (Height - size) / 2, size, size);
    using var shape = ActionButton.Round(box, (int)(6 * scale));
    using var face = new SolidBrush(Enabled && Checked ? theme.Accent : Enabled && (_hovered || _pressed) ? theme.Hover : theme.Raised);
    using var edge = new Pen(Enabled && (Checked || _hovered || Focused) ? theme.Accent : theme.Edge);
    g.FillPath(face, shape);
    g.DrawPath(edge, shape);
    if (CheckState == CheckState.Indeterminate)
    {
      using var ink = new Pen(Enabled ? theme.OnAccent : theme.Muted, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
      g.DrawLine(ink, box.X + 3 * scale, box.Y + 6.5f * scale, box.X + 10 * scale, box.Y + 6.5f * scale);
    }
    else if (Checked)
    {
      using var ink = new Pen(Enabled ? theme.OnAccent : theme.Muted, 1.5f * scale);
      g.DrawLines(ink, [new PointF(box.X + 3 * scale, box.Y + 7 * scale),
        new PointF(box.X + 5.5f * scale, box.Y + 9.5f * scale), new PointF(box.X + 10 * scale, box.Y + 4 * scale)]);
    }
    TextRenderer.DrawText(g, Text, Font, Rectangle.FromLTRB(box.Right + (int)(5 * scale), 0, Width, Height),
      Enabled ? theme.Ink : theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, 0, -1));
  }
}

// Retain CheckBox's keyboard, automation and Checked/Click ordering while
// presenting a compact switch that fills the settings row.
internal sealed class StudioToggle : CheckBox
{
  private string? _detail;
  internal string? Detail
  {
    get => _detail;
    set
    {
      if (_detail == value) return;
      _detail = AccessibleDescription = value;
      Invalidate();
    }
  }

  private readonly System.Windows.Forms.Timer _animation = new() { Interval = 15 };
  private long _animationStart;
  private float _from;
  private float _position;
  private bool _hovered;
  private bool _pressed;

  internal StudioToggle()
  {
    AutoSize = false;
    Height = 32;
    Cursor = Cursors.Hand;
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    _animation.Tick += (_, _) => AdvanceAnimation();
    AccessibleRole = AccessibleRole.CheckButton;
  }

  protected override void OnCheckedChanged(EventArgs e)
  {
    base.OnCheckedChanged(e);
    _animation.Stop();
    if (!IsHandleCreated || !Visible || SystemInformation.HighContrast || !System.Windows.SystemParameters.ClientAreaAnimation)
    {
      _position = Checked ? 1 : 0;
      Invalidate();
      return;
    }
    _from = _position;
    _animationStart = Environment.TickCount64;
    _animation.Start();
    Invalidate();
  }

  private void AdvanceAnimation()
  {
    if (!Visible || IsDisposed)
    {
      _animation.Stop();
      _position = Checked ? 1 : 0;
      return;
    }
    var t = Math.Clamp((Environment.TickCount64 - _animationStart) / 130f, 0, 1);
    var eased = 1 - (1 - t) * (1 - t);
    _position = _from + ((Checked ? 1f : 0f) - _from) * eased;
    if (t >= 1) _animation.Stop();
    Invalidate();
  }

  protected override void OnVisibleChanged(EventArgs e)
  {
    base.OnVisibleChanged(e);
    if (!Visible) { _animation.Stop(); _position = Checked ? 1 : 0; }
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = e.Button == MouseButtons.Left; Invalidate(); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
    var theme = StudioTheme.Current;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? theme.Surface);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    var scale = DeviceDpi / 96f;
    var switchWidth = Math.Min(Width, (int)Math.Round(34 * scale));
    var switchHeight = Math.Min(Height, (int)Math.Round(19 * scale));
    if (switchWidth < 8 || switchHeight < 8) return;
    var area = new Rectangle(Math.Max(0, Width - switchWidth - 1), (Height - switchHeight) / 2,
      switchWidth - 1, switchHeight - 1);
    var active = Checked ? theme.Accent : _hovered ? theme.Hover : theme.Edge;
    if (!Enabled) active = theme.Edge;
    else if (_pressed && _hovered) active = StudioTheme.Mix(active, theme.Ink, .12f);
    using var track = ActionButton.Round(area, Math.Max(2, Math.Min(area.Width, area.Height)));
    using var trackBrush = new SolidBrush(active);
    g.FillPath(trackBrush, track);
    var inset = 2.5f * scale;
    var diameter = Math.Max(2, area.Height - inset * 2);
    var travel = Math.Max(0, area.Width - 2 * inset - diameter);
    var x = area.Left + inset + travel * _position;
    var y = area.Top + (area.Height - diameter) / 2f;
    using var knob = new SolidBrush(Enabled ? (Checked ? theme.OnPrimary : theme.IsDark ? theme.Muted : theme.Surface) : theme.Muted);
    g.FillEllipse(knob, x, y, diameter, diameter);
    var labelWidth = Math.Max(0, area.Left - (int)(8 * scale));
    if (_detail is { Length: > 0 })
    {
      var start = TextRenderer.MeasureText(g, Text, Font).Width + LogicalToDeviceUnits(5);
      if (labelWidth - start >= LogicalToDeviceUnits(56))
        TextRenderer.DrawText(g, _detail, StudioTypography.For(9f, FontStyle.Regular),
          new Rectangle(start, 0, labelWidth - start, Height), theme.Muted,
          TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, labelWidth, Height),
      Enabled ? theme.Ink : theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
      TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1));
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _animation.Dispose();
    base.Dispose(disposing);
  }
}

internal sealed class StudioMenu : ContextMenuStrip
{
  public StudioMenu()
  {
    Font = StudioTypography.Body;
    Renderer = new MenuRenderer();
  }

  protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
  {
    Padding = SystemInformation.HighContrast
      ? new Padding(1, 2, 1, 2)
      : new Padding(3 * DeviceDpi / 96, 5 * DeviceDpi / 96, 3 * DeviceDpi / 96, 5 * DeviceDpi / 96);
    base.OnOpening(e);
    if (!e.Cancel && !SystemInformation.HighContrast)
    {
      void SpaceItems(ToolStripItemCollection items)
      {
        foreach (ToolStripItem item in items)
        {
          if (item is not ToolStripMenuItem entry) continue;
          if (entry.AutoSize)
          {
            int vertical = LogicalToDeviceUnits(5);
            entry.Padding = new Padding(3, vertical, 5, vertical);
          }
          if (entry.HasDropDownItems)
          {
            entry.DropDown.Renderer = Renderer;
            entry.DropDown.Font = Font;
            SpaceItems(entry.DropDownItems);
          }
        }
      }
      SpaceItems(Items);
    }
    UpdateOutline();
  }

  protected override void OnSizeChanged(EventArgs e)
  {
    base.OnSizeChanged(e);
    UpdateOutline();
  }

  private void UpdateOutline()
  {
    var previous = Region;
    if (SystemInformation.HighContrast || ClientSize.Width < 12 || ClientSize.Height < 12)
      Region = null;
    else
    {
      using var outline = ActionButton.Round(ClientRectangle, 16 * DeviceDpi / 96);
      Region = new Region(outline);
    }
    previous?.Dispose();
  }

  private sealed class MenuRenderer() : ToolStripProfessionalRenderer(new MenuColors())
  {
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
      if (SystemInformation.HighContrast) { base.OnRenderToolStripBackground(e); return; }
      e.Graphics.Clear(StudioTheme.Current.Raised);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
      if (SystemInformation.HighContrast) { base.OnRenderToolStripBorder(e); return; }
      var bounds = e.ToolStrip.ClientRectangle;
      if (bounds.Width < 4 || bounds.Height < 4) return;
      bounds.Width--;
      bounds.Height--;
      var saved = e.Graphics.Save();
      e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
      using var outline = ActionButton.Round(bounds, 16 * e.ToolStrip.DeviceDpi / 96);
      using var edge = new Pen(StudioTheme.Current.Edge);
      e.Graphics.DrawPath(edge, outline);
      e.Graphics.Restore(saved);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
      if (SystemInformation.HighContrast) base.OnRenderImageMargin(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
      if (SystemInformation.HighContrast) { base.OnRenderSeparator(e); return; }
      int gap = 8 * (e.ToolStrip?.DeviceDpi ?? 96) / 96;
      using var line = new Pen(StudioTheme.Current.Edge);
      e.Graphics.DrawLine(line, gap, e.Item.Height / 2, e.Item.Width - gap, e.Item.Height / 2);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
      if (SystemInformation.HighContrast || e.Direction is not (ArrowDirection.Right or ArrowDirection.Left))
      {
        base.OnRenderArrow(e);
        return;
      }
      var area = e.ArrowRectangle;
      float scale = (e.Item?.Owner?.DeviceDpi ?? 96) / 96f;
      float x = area.Left + area.Width / 2f - 2 * scale, y = area.Top + area.Height / 2f;
      float direction = e.Direction == ArrowDirection.Left ? -1 : 1;
      var state = e.Graphics.Save();
      e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
      using var stroke = new Pen(StudioTheme.Current.Muted, 1.3f * scale)
      { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
      e.Graphics.DrawLines(stroke, [new PointF(x - direction * 2 * scale, y - 3.4f * scale),
        new PointF(x + direction * 1.4f * scale, y), new PointF(x - direction * 2 * scale, y + 3.4f * scale)]);
      e.Graphics.Restore(state);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
      if (SystemInformation.HighContrast) { base.OnRenderItemCheck(e); return; }
      var scale = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
      var x = e.ImageRectangle.Left + e.ImageRectangle.Width / 2f;
      var y = e.Item.Height / 2f;
      var saved = e.Graphics.Save();
      e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
      using var pen = new Pen(e.Item.Enabled ? StudioTheme.Current.Accent : StudioTheme.Current.Muted, 1.6f * scale)
      { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
      e.Graphics.DrawLines(pen, [new PointF(x - 4 * scale, y), new PointF(x - scale, y + 3 * scale),
        new PointF(x + 5 * scale, y - 3 * scale)]);
      e.Graphics.Restore(saved);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
      if (SystemInformation.HighContrast || e.Item is not ToolStripMenuItem)
      {
        base.OnRenderMenuItemBackground(e);
        return;
      }
      var isChecked = e.Item is ToolStripMenuItem { Checked: true };
      bool highlighted = isChecked || e.Item.Selected || e.Item.Pressed;
      var bounds = Rectangle.Inflate(new Rectangle(Point.Empty, e.Item.Size), -2, -1);
      if (bounds.Width <= 0 || bounds.Height <= 0) return;
      var saved = e.Graphics.Save();
      e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
      using var outline = ActionButton.Round(bounds, 12 * (e.ToolStrip?.DeviceDpi ?? 96) / 96);
      using var selection = new SolidBrush(e.Item.Selected || e.Item.Pressed ? StudioTheme.Current.Hover : StudioTheme.Current.Selection);
      if (highlighted) e.Graphics.FillPath(selection, outline);
      if (e.Item is { Image: null, Tag: ActionGlyph icon } && !isChecked)
      {
        int dpi = e.ToolStrip?.DeviceDpi ?? 96;
        var ink = e.Item.Enabled && e.Item.Selected ? StudioTheme.Current.Accent : StudioTheme.Current.Muted;
        using var glyph = ActionButton.DrawGlyph(icon, ink, Math.Max(64, dpi * 8 / 9));
        e.Graphics.DrawImageUnscaled(glyph, (32 * dpi / 96 - glyph.Width) / 2, (e.Item.Height - glyph.Height) / 2);
      }
      e.Graphics.Restore(saved);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
      e.TextColor = SystemInformation.HighContrast ? e.Item.Selected ? SystemColors.HighlightText : SystemColors.MenuText :
        e.Item.Enabled ? StudioTheme.Current.Ink : StudioTheme.Current.Muted;
      if (!SystemInformation.HighContrast && e.Item is ToolStripMenuItem)
      {
        // Native text bounds can retain their original vertical offset after a row is resized.
        var text = e.TextRectangle;
        e.TextRectangle = new Rectangle(text.X, 0, text.Width, e.Item.Height);
        e.TextFormat = (e.TextFormat & ~TextFormatFlags.Bottom) |
          TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
      }
      base.OnRenderItemText(e);
    }
  }

  private sealed class MenuColors : ProfessionalColorTable
  {
    public override Color ToolStripDropDownBackground => SystemInformation.HighContrast ? SystemColors.Menu : StudioTheme.Current.Raised;
    public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
    public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
    public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
    public override Color MenuBorder => StudioTheme.Current.Edge;
    public override Color MenuItemSelected => SystemInformation.HighContrast ? SystemColors.Highlight : StudioTheme.Current.Hover;
    public override Color MenuItemBorder => MenuBorder;
    public override Color CheckBackground => ToolStripDropDownBackground;
    public override Color CheckSelectedBackground => MenuItemSelected;
  }
}

internal sealed class StudioChoice : Button
{
  private readonly StudioMenu _menu = new();
  private int _index = -1;
  private bool _hovered;
  private bool _pressed;
  private int? _dismissedOnPress;
  private bool _suppressMouseClick;

  [DllImport("user32.dll")]
  private static extern int GetMessageTime();
  internal string[] Options { get; set; } = [];
  internal bool DroppedDown => _menu.Visible;
  internal event EventHandler? SelectedIndexChanged;
  internal event EventHandler? SelectionCommitted;

  internal int SelectedIndex
  {
    get => _index;
    set
    {
      if (value < 0 || value >= Options.Length) return;
      Text = Options[value];
      AccessibleDescription = Text;
      if (value == _index) return;
      _index = value;
      SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }
  }

  public StudioChoice()
  {
    FlatStyle = FlatStyle.Flat;
    Cursor = Cursors.Hand;
    AccessibleRole = AccessibleRole.ButtonDropDown;
    _menu.Closing += (_, args) =>
    {
      // ToolStrip can dismiss on mouse-down before Button raises Click on mouse-up.
      _dismissedOnPress = args.CloseReason == ToolStripDropDownCloseReason.AppClicked &&
        ClientRectangle.Contains(PointToClient(Cursor.Position)) ? GetMessageTime() : null;
    };
    _menu.Closed += (_, _) => Invalidate();
  }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    _suppressMouseClick = e.Button == MouseButtons.Left && _dismissedOnPress == GetMessageTime();
    _dismissedOnPress = null;
    _pressed = e.Button == MouseButtons.Left;
    base.OnMouseDown(e);
    Invalidate();
  }

  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

  protected override bool IsInputKey(Keys keyData) =>
    (keyData & Keys.KeyCode) is Keys.Up or Keys.Down || base.IsInputKey(keyData);

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (!e.Alt && !e.Control && e.KeyCode is Keys.Up or Keys.Down)
    {
      if (!_menu.Visible) OnClick(EventArgs.Empty);
      e.Handled = true;
      e.SuppressKeyPress = true;
    }
  }

  protected override void OnClick(EventArgs e)
  {
    if (_suppressMouseClick) return;
    base.OnClick(e);
    if (_menu.Visible)
    {
      _menu.Close();
      return;
    }
    foreach (var previous in _menu.Items.Cast<ToolStripItem>().ToArray())
    {
      _menu.Items.Remove(previous);
      previous.Dispose();
    }
    _menu.Font = Font;
    _menu.MinimumSize = SystemInformation.HighContrast ? Size.Empty : new Size(Width, 0);
    _menu.BackColor = SystemInformation.HighContrast ? SystemColors.Menu : BackColor;
    _menu.ForeColor = SystemInformation.HighContrast ? SystemColors.MenuText : ForeColor;
    for (var i = 0; i < Options.Length; i++)
    {
      var index = i;
      var item = new ToolStripMenuItem(Options[i])
      {
        Checked = i == SelectedIndex,
        ForeColor = _menu.ForeColor,
        Padding = SystemInformation.HighContrast ? Padding.Empty : new Padding(0, 4 * DeviceDpi / 96, 8 * DeviceDpi / 96, 4 * DeviceDpi / 96),
      };
      item.Click += (_, _) =>
      {
        if (SelectedIndex == index) return;
        SelectedIndex = index;
        SelectionCommitted?.Invoke(this, EventArgs.Empty);
      };
      _menu.Items.Add(item);
    }
    if (!SystemInformation.HighContrast)
    {
      // MinimumSize expands the popup window but does not expand its option hit targets.
      var rowWidth = Math.Max(Width - 6 * DeviceDpi / 96,
        _menu.Items.Cast<ToolStripItem>().Select(item => item.GetPreferredSize(Size.Empty).Width).DefaultIfEmpty().Max());
      foreach (ToolStripItem item in _menu.Items)
      {
        var preferred = item.GetPreferredSize(Size.Empty);
        item.AutoSize = false;
        item.Size = new Size(rowWidth, preferred.Height);
      }
    }
    _menu.Show(this, new Point(0, Height + 2));
    Invalidate();
  }

  protected override void WndProc(ref Message m)
  {
    const int leftButtonUp = 0x0202;
    if (!SettingWheel.Forward(this, ref m)) base.WndProc(ref m);
    if (m.Msg == leftButtonUp) _suppressMouseClick = false;
  }
  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    if (SystemInformation.HighContrast || Width < 24 || Height < 16) { base.OnPaint(e); return; }
    var scale = DeviceDpi / 96f;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? BackColor);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    var box = new Rectangle(1, 1, Width - 3, Height - 3);
    var radius = (int)Math.Min(box.Height, 16 * scale);
    using var path = ActionButton.Round(box, radius);
    using var face = new SolidBrush(!Enabled ? StudioTheme.Current.Raised :
      _pressed || _menu.Visible ? StudioTheme.Current.Selection : _hovered ? StudioTheme.Current.Hover : BackColor);
    var ink = Enabled ? ForeColor : StudioTheme.Current.Muted;
    using var rim = new Pen(Focused && ShowFocusCues ? StudioTheme.Current.Accent : StudioTheme.Current.Edge);
    g.FillPath(face, path);
    g.DrawPath(rim, path);
    TextRenderer.DrawText(g, Text, Font, Rectangle.FromLTRB((int)(10 * scale), 0, Width - (int)(25 * scale), Height),
      ink, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    var x = Width - 14 * scale;
    var y = Height / 2f;
    using var chevron = new Pen(ink, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    var direction = _menu.Visible ? -1 : 1;
    g.DrawLines(chevron, [new PointF(x - 3 * scale, y - direction * scale), new PointF(x, y + direction * 2 * scale),
      new PointF(x + 3 * scale, y - direction * scale)]);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _menu.Dispose();
    base.Dispose(disposing);
  }

}
