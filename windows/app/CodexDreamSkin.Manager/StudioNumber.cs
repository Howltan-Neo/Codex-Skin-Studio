using System.ComponentModel;
using System.Globalization;
using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A small native edit preserves IME, text selection, screen readers and paste.
// Validation is deferred until the edit is committed, so entering 120 never
// saves intermediate intervals of 1 and 12 minutes.
internal sealed class StudioNumber : UserControl
{
  private readonly TextBox _text = new()
  {
    BorderStyle = BorderStyle.None,
    TextAlign = HorizontalAlignment.Center,
    MaxLength = 4,
    TabIndex = 0
  };
  private readonly System.Windows.Forms.Timer _repeat = new();
  private int _hot, _pressed;
  private decimal _value = 1;
  private bool _syncing;
  internal decimal Minimum { get; set; } = 1;
  internal decimal Maximum { get; set; } = 1440;
  internal event EventHandler? ValueChanged;
  internal decimal Value
  {
    get => _value;
    set
    {
      var next = Math.Clamp(decimal.Truncate(value), Minimum, Maximum);
      var changed = next != _value;
      _value = next;
      if (changed || !_text.Focused) SyncText();
      if (changed) { Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); }
    }
  }

  internal StudioNumber()
  {
    DoubleBuffered = true; ResizeRedraw = true;
    SetStyle(ControlStyles.Selectable, false);
    Height = 31; Width = 78;
    Controls.Add(_text);
    _text.GotFocus += (_, _) => Invalidate();
    _text.LostFocus += (_, _) => { if (!Disposing && !IsDisposed) Commit(); Invalidate(); };
    _text.KeyDown += (_, e) =>
    {
      if (e.KeyCode == Keys.Enter) Commit();
      else if (e.KeyCode == Keys.Escape) SyncText();
      else if (e.KeyCode is Keys.Up or Keys.Down) Step(e.KeyCode == Keys.Up ? 1 : -1);
      else return;
      e.SuppressKeyPress = true;
    };
    _text.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar)) e.Handled = true; };
    _repeat.Tick += (_, _) => { _repeat.Interval = 94; if (_pressed != 0 && _hot == _pressed) Step(_pressed); };
    SyncText();
  }

  private void SyncText()
  {
    _syncing = true;
    _text.Text = _value.ToString(CultureInfo.CurrentCulture);
    _syncing = false;
  }
  private void Commit()
  {
    if (_syncing) return;
    if (int.TryParse(_text.Text, out var next)) Value = next;
    SyncText();
  }
  private void Step(int amount)
  {
    var start = int.TryParse(_text.Text, out var current) ? current : _value;
    Value = start + amount;
    SyncText();
  }
  private int ButtonWidth => Math.Min(Width / 4, LogicalToDeviceUnits(17));
  protected override void OnLayout(LayoutEventArgs e)
  {
    base.OnLayout(e);
    if (_text is null) return;
    var w = ButtonWidth;
    _text.SetBounds(w, Math.Max(0, (Height - _text.PreferredHeight) / 2), Math.Max(1, Width - w * 2), _text.PreferredHeight);
    _text.AccessibleName = AccessibleName;
  }
  protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); if (_text is not null) _text.BackColor = BackColor; }
  protected override void OnForeColorChanged(EventArgs e) { base.OnForeColorChanged(e); if (_text is not null) _text.ForeColor = ForeColor; }
  private int Part(int x) => x < ButtonWidth ? -1 : x > Width - ButtonWidth ? 1 : 0;
  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    var next = Part(e.X);
    if (next == _hot) return;
    _hot = next; Cursor = next == 0 ? Cursors.Default : Cursors.Hand; Invalidate();
  }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = 0; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left) return;
    _hot = _pressed = Part(e.X);
    if (_pressed == 0) { _text.Focus(); return; }
    Step(_pressed); Capture = true; _repeat.Interval = 420; _repeat.Start(); Invalidate();
  }
  private void StopRepeat() { _repeat.Stop(); _pressed = 0; Invalidate(); }
  protected override void OnMouseUp(MouseEventArgs e) { StopRepeat(); base.OnMouseUp(e); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) StopRepeat(); }
  protected override void OnPaint(PaintEventArgs e)
  {
    if (Width < 8 || Height < 8) return;
    var g = e.Graphics; var t = StudioTheme.Current;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.Clear(Parent?.BackColor ?? t.Surface);
    using var path = ActionButton.Round(new Rectangle(1, 1, Width - 3, Height - 3), Math.Min(Height - 4, LogicalToDeviceUnits(13)));
    using var fill = new SolidBrush(BackColor);
    g.FillPath(fill, path);
    using var line = new Pen(ContainsFocus ? t.Accent : t.Edge, ContainsFocus ? 1.5f : 1f);
    g.DrawPath(line, path);
    foreach (var i in new[] { -1, 1 })
    {
      int x = i < 0 ? ButtonWidth / 2 + 1 : Width - ButtonWidth / 2 - 2;
      int y = Height / 2;
      int d = LogicalToDeviceUnits(3);
      var disabled = !Enabled || (i < 0 ? _value <= Minimum : _value >= Maximum);
      using var pen = new Pen(disabled ? t.Edge : _hot == i ? t.Accent : t.Muted, _pressed == i ? 2.3f : 1.5f);
      g.DrawLine(pen, x - d, y, x + d, y);
      if (i > 0) g.DrawLine(pen, x, y - d, x, y + d);
    }
  }
  protected override void Dispose(bool disposing) { if (disposing) _repeat.Dispose(); base.Dispose(disposing); }
}
