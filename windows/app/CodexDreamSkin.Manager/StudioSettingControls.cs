using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

internal sealed class StudioSurface : Panel
{
  public StudioSurface()
  {
    BackColor = StudioTheme.Current.Surface;
    DoubleBuffered = true;
    ResizeRedraw = true;
  }

  protected override void OnPaintBackground(PaintEventArgs e)
  {
    if (SystemInformation.HighContrast || Width < 16 || Height < 16)
    {
      base.OnPaintBackground(e);
      return;
    }
    var theme = StudioTheme.Current;
    var g = e.Graphics;
    var radius = Math.Min(Math.Min(Width, Height) - 5, 32 * DeviceDpi / 96);
    g.Clear(Parent?.BackColor ?? theme.Canvas);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    var area = new Rectangle(1, 1, Width - 4, Height - 5);
    var shadow = area;
    shadow.Offset(1, 2);
    using var shadowShape = ActionButton.Round(shadow, radius);
    using var tint = new SolidBrush(Color.FromArgb(theme.IsDark ? 58 : 16, theme.Ink));
    g.FillPath(tint, shadowShape);
    using var shape = ActionButton.Round(area, radius);
    using var face = new SolidBrush(BackColor);
    using var rim = new Pen(theme.Sheen);
    g.FillPath(face, shape);
    g.DrawPath(rim, shape);
  }
}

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
    if (!_dragging && !_hovered && !Focused) return;
    var height = Math.Min(Height, 64 * DeviceDpi / 96);
    using var pen = new Pen(StudioTheme.Current.Accent, Math.Max(1, 2 * DeviceDpi / 96));
    e.Graphics.DrawLine(pen, Width / 2, (Height - height) / 2, Width / 2, (Height + height) / 2);
  }
}

internal sealed class StudioInput : Panel
{
  private readonly TextBox _input;
  private readonly ActionGlyph? _icon;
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
    _input.GotFocus += (_, _) => Invalidate();
    _input.LostFocus += (_, _) => Invalidate();
    Controls.Add(_input);
  }

  protected override void OnLayout(LayoutEventArgs e)
  {
    base.OnLayout(e);
    var start = (_icon is null ? 10 : 34) * DeviceDpi / 96;
    var end = 10 * DeviceDpi / 96;
    _input.SetBounds(start, Math.Max(0, (Height - _input.PreferredHeight) / 2),
      Math.Max(0, Width - start - end), _input.PreferredHeight);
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
    using var path = ActionButton.Round(area, Math.Min(area.Height, 28 * DeviceDpi / 96));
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
    if (disposing) _glyph?.Dispose();
    base.Dispose(disposing);
  }
}

internal sealed class StudioTab : RadioButton
{
  private bool _hovered;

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
    Margin = new Padding(1, 2, 1, 3);
  }

  protected override void OnCheckedChanged(EventArgs e)
  {
    base.OnCheckedChanged(e);
    Invalidate();
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }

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
      using var shape = ActionButton.Round(bounds, Math.Min(bounds.Height, 24 * DeviceDpi / 96));
      using var fill = new SolidBrush(Checked ? theme.Selection : _hovered ? theme.Hover : theme.Raised);
      g.FillPath(fill, shape);
    }
    var ink = Checked ? theme.Accent : theme.Muted;
    var key = (ink.ToArgb(), DeviceDpi);
    if (_icon is null || _iconKey != key)
    {
      _icon?.Dispose();
      _icon = ActionButton.DrawGlyph(Glyph, ink, DeviceDpi);
      _iconKey = key;
    }
    const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
    var width = TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags).Width;
    var gap = 4 * DeviceDpi / 96;
    var withIcon = (Parent?.ClientSize.Width ?? Width * 3) >= 222 * DeviceDpi / 96;
    var x = (Width - width - (withIcon ? _icon.Width + gap : 0)) / 2;
    if (withIcon)
    {
      g.DrawImageUnscaled(_icon, x, (Height - _icon.Height) / 2);
      x += _icon.Width + gap;
    }
    TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, width, Height), ink, flags);
    if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
  }
}

internal sealed class StudioCheckBox : CheckBox
{
  public StudioCheckBox()
  {
    DoubleBuffered = true;
    AutoSize = true;
    Cursor = Cursors.Hand;
  }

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
    using var face = new SolidBrush(Enabled && Checked ? theme.Accent : theme.Raised);
    using var edge = new Pen(Checked && Enabled ? theme.Accent : theme.Edge);
    g.FillPath(face, shape);
    g.DrawPath(edge, shape);
    if (Checked)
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

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
      if (SystemInformation.HighContrast) { base.OnRenderItemCheck(e); return; }
      var scale = e.ToolStrip.DeviceDpi / 96f;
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
      if (!isChecked && !e.Item.Selected && !e.Item.Pressed) return;
      var bounds = Rectangle.Inflate(new Rectangle(Point.Empty, e.Item.Size), -2, -1);
      if (bounds.Width <= 0 || bounds.Height <= 0) return;
      var saved = e.Graphics.Save();
      e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
      using var outline = ActionButton.Round(bounds, 12 * e.ToolStrip.DeviceDpi / 96);
      using var selection = new SolidBrush(e.Item.Selected || e.Item.Pressed ? StudioTheme.Current.Hover : StudioTheme.Current.Selection);
      e.Graphics.FillPath(selection, outline);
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

internal static class SettingWheel
{
  [DllImport("user32.dll")]
  private static extern nint SendMessage(nint target, int message, nint wParam, nint lParam);

  internal static bool Forward(Control control, ref Message message)
  {
    const int mouseWheel = 0x020A;
    if (message.Msg != mouseWheel) return false;
    for (var parent = control.Parent; parent is not null; parent = parent.Parent)
    {
      if (parent is ScrollableControl { AutoScroll: true } scroller)
      {
        message.Result = SendMessage(scroller.Handle, message.Msg, message.WParam, message.LParam);
        break;
      }
    }
    return true;
  }
}

internal sealed class StudioSlider : Control
{
  private int _value;
  private bool _dragging;
  private bool _hovered;
  internal int Minimum { get; set; }
  internal int Maximum { get; set; } = 100;
  internal int SmallChange { get; set; } = 1;
  internal int LargeChange { get; set; } = 10;
  internal event EventHandler? ValueChanged;
  internal event EventHandler? ValueCommitted;

  public StudioSlider()
  {
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    TabStop = true;
    Cursor = Cursors.Hand;
    AccessibleRole = AccessibleRole.Slider;
  }

  internal int Value
  {
    get => _value;
    set
    {
      var next = Math.Clamp(value, Minimum, Maximum);
      if (_value == next) return;
      _value = next;
      Invalidate();
      AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
      ValueChanged?.Invoke(this, EventArgs.Empty);
    }
  }

  private float Inset => 10 * DeviceDpi / 96f;
  private float TrackWidth => Math.Max(1, Width - 2 * Inset);
  private int ValueAt(int x) => (int)Math.Round(Minimum + (Maximum - Minimum) * (x - Inset) / TrackWidth);

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    var scale = DeviceDpi / 96f;
    var contrast = SystemInformation.HighContrast;
    var accent = contrast ? SystemColors.Highlight : StudioTheme.Current.Accent;
    var track = contrast ? SystemColors.GrayText : StudioTheme.Current.Edge;
    var theme = StudioTheme.Current;
    var knob = Enabled ? (contrast ? SystemColors.HighlightText : theme.OnAccent) : track;
    var progress = Maximum > Minimum ? (Value - Minimum) / (float)(Maximum - Minimum) : 0;
    var y = Height / 2f;
    var x = Inset + TrackWidth * progress;
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    using var rail = new Pen(track, 4 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    g.DrawLine(rail, Inset, y, Inset + TrackWidth, y);
    if (Enabled && progress > 0)
    {
      using var fill = new Pen(accent, 4 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
      g.DrawLine(fill, Inset, y, x, y);
    }
    var radius = (_dragging || _hovered ? 7 : 6) * scale;
    using var face = new SolidBrush(knob);
    using var edge = new Pen(Enabled ? accent : track, 1.4f * scale);
    g.FillEllipse(face, x - radius, y - radius, 2 * radius, 2 * radius);
    g.DrawEllipse(edge, x - radius, y - radius, 2 * radius, 2 * radius);
    if (Focused && ShowFocusCues)
      ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1), ForeColor, BackColor);
  }

  protected override void WndProc(ref Message m)
  {
    if (!SettingWheel.Forward(this, ref m)) base.WndProc(ref m);
  }
  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left) return;
    Focus();
    _dragging = Capture = true;
    Value = ValueAt(e.X);
    Invalidate();
  }

  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    if (_dragging) Value = ValueAt(e.X);
  }

  protected override void OnMouseUp(MouseEventArgs e)
  {
    base.OnMouseUp(e);
    if (!_dragging || e.Button != MouseButtons.Left) return;
    Value = ValueAt(e.X);
    Capture = false;
  }

  protected override void OnMouseCaptureChanged(EventArgs e)
  {
    base.OnMouseCaptureChanged(e);
    if (!_dragging || Capture) return;
    _dragging = false;
    Invalidate();
    ValueCommitted?.Invoke(this, EventArgs.Empty);
  }

  private static bool IsValueKey(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or
    Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End;

  protected override bool IsInputKey(Keys keyData) =>
    IsValueKey(keyData & Keys.KeyCode) || base.IsInputKey(keyData);

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (!IsValueKey(e.KeyCode) || e.Alt || e.Control) return;
    Value = e.KeyCode switch
    {
      Keys.Left or Keys.Down => Value - SmallChange,
      Keys.Right or Keys.Up => Value + SmallChange,
      Keys.PageDown => Value - LargeChange,
      Keys.PageUp => Value + LargeChange,
      Keys.Home => Minimum,
      _ => Maximum,
    };
    e.Handled = true;
  }

  protected override void OnKeyUp(KeyEventArgs e)
  {
    base.OnKeyUp(e);
    if (IsValueKey(e.KeyCode) && !e.Alt && !e.Control) ValueCommitted?.Invoke(this, EventArgs.Empty);
  }

  protected override AccessibleObject CreateAccessibilityInstance() => new SliderAccessibility(this);

  private sealed class SliderAccessibility(StudioSlider slider) : ControlAccessibleObject(slider)
  {
    public override string? Value
    {
      get => slider.Value.ToString(System.Globalization.CultureInfo.CurrentCulture);
      set
      {
        if (slider.Enabled && int.TryParse(value, out var requested))
        {
          slider.Value = requested;
          slider.ValueCommitted?.Invoke(slider, EventArgs.Empty);
        }
      }
    }
  }
}

internal sealed class StudioChoice : Button
{
  private readonly StudioMenu _menu = new();
  private int _index = -1;
  private bool _hovered;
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
    base.OnMouseDown(e);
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
    var radius = (int)Math.Min(box.Height, 26 * scale);
    using var path = ActionButton.Round(box, radius);
    using var face = new SolidBrush(_hovered || _menu.Visible ? StudioTheme.Current.Hover : BackColor);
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
