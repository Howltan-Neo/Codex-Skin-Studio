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
    // Keep the work area calm and let the wallpaper provide the visual weight.
    var radius = Math.Min(Math.Min(Width, Height) - 5, 18 * DeviceDpi / 96);
    g.Clear(Parent?.BackColor ?? theme.Canvas);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    var area = new Rectangle(0, 0, Width - 1, Height - 1);
    using var shape = ActionButton.Round(area, radius);
    using var face = new SolidBrush(BackColor);
    g.FillPath(face, shape);
  }
}

// Non-native viewports opt in to forwarding a wheel gesture from their controls.
internal interface IStudioScrollViewport { IntPtr Handle { get; } }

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
      if (parent is IStudioScrollViewport viewport)
      {
        message.Result = SendMessage(viewport.Handle, message.Msg, message.WParam, message.LParam);
        break;
      }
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
  private bool _dragging, _keyChanged;
  internal int? ResetValue { get; set; }
  private bool _hovered;
  internal int Minimum { get; set; }
  internal int Maximum { get; set; } = 100;
  internal int SmallChange { get; set; } = 1;
  internal int LargeChange { get; set; } = 10;
  internal event EventHandler? ValueChanged;
  internal event EventHandler? ValueCommitted;

  internal bool Editing => _dragging || _keyChanged;
  internal void CancelEdit()
  {
    _keyChanged = false;
    if (!_dragging) return;
    _dragging = false;
    Capture = false;
    Invalidate();
  }

  public StudioSlider()
  {
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    TabStop = true;
    Cursor = Cursors.Hand;
    AccessibleRole = AccessibleRole.Slider;
    SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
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

  internal void Commit(int requested)
  {
    if (!Enabled || Value == Math.Clamp(requested, Minimum, Maximum)) return;
    Value = requested;
    ValueCommitted?.Invoke(this, EventArgs.Empty);
  }

  private float Inset => 10 * DeviceDpi / 96f;
  private float TrackWidth => Math.Max(1, Width - 2 * Inset);
  private int ValueAt(int x)
  {
    var position = Math.Clamp((x - Inset) / TrackWidth, 0f, 1f);
    return (int)Math.Round(Minimum + (Maximum - (double)Minimum) * position);
  }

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
    if (Enabled && (_dragging || _hovered || Focused))
    {
      using var halo = new SolidBrush(Color.FromArgb(_dragging ? 46 : 24, accent));
      var haloRadius = radius + 4 * scale;
      g.FillEllipse(halo, x - haloRadius, y - haloRadius, 2 * haloRadius, 2 * haloRadius);
    }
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
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); CommitKeyChange(); }
  protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left) return;
    Focus();
    if (ResetValue is int initial && e.Clicks == 2)
    {
      Commit(initial);
      return;
    }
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
    if (e.KeyData == (Keys.Control | Keys.D0) && ResetValue is int initial)
    {
      e.SuppressKeyPress = true;
      Commit(initial);
      return;
    }
    if (!IsValueKey(e.KeyCode) || e.Alt || e.Control) return;
    var step = e.Shift ? 1 : SmallChange;
    var old = Value;
    Value = e.KeyCode switch
    {
      Keys.Left or Keys.Down => Value - step,
      Keys.Right or Keys.Up => Value + step,
      Keys.PageDown => Value - LargeChange,
      Keys.PageUp => Value + LargeChange,
      Keys.Home => Minimum,
      _ => Maximum,
    };
    _keyChanged |= old != Value;
    e.Handled = true;
  }

  protected override void OnKeyUp(KeyEventArgs e)
  {
    base.OnKeyUp(e);
    if (IsValueKey(e.KeyCode)) CommitKeyChange();
  }

  private void CommitKeyChange()
  {
    // Alt+Tab or tabbing to the next row can divert KeyUp to another HWND.
    if (!_keyChanged || Disposing || IsDisposed) return;
    _keyChanged = false;
    ValueCommitted?.Invoke(this, EventArgs.Empty);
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
