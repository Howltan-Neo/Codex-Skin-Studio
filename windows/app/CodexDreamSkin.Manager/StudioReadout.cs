namespace CodexDreamSkin.Manager;

// Edit in place without replacing or reflowing the row. The temporarily
// focused native editor handles IME, clipboard and high-contrast selection.
internal sealed class StudioReadout : Label
{
  private StudioSlider? _slider;
  private TextBox? _input;
  private bool _hot;

  internal StudioReadout()
  {
    Cursor = Cursors.IBeam;
    AccessibleRole = AccessibleRole.Text;
    DoubleBuffered = true;
    SetStyle(ControlStyles.Selectable, true);
    TabStop = true;
  }

  internal void Attach(StudioSlider slider)
  {
    _slider = slider;
    AccessibleName = $"{slider.AccessibleName}，输入数值";
    AccessibleDescription = $"允许 {slider.Minimum} 到 {slider.Maximum}，按回车编辑";
    slider.EnabledChanged += (_, _) => Enabled = slider.Enabled;
    Enabled = slider.Enabled;
  }

  protected override void OnClick(EventArgs e) { base.OnClick(e); Edit(); }
  protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space or Keys.F2 || base.IsInputKey(keyData);
  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (e.KeyCode is not (Keys.Enter or Keys.F2 or Keys.Space)) return;
    e.SuppressKeyPress = true;
    Edit();
  }

  private void Edit()
  {
    if (!Enabled || _slider is null || _input is not null) return;
    var box = _input = new TextBox
    {
      Text = _slider.Value.ToString(),
      BorderStyle = BorderStyle.None,
      TextAlign = HorizontalAlignment.Right,
      MaxLength = 4,
      ForeColor = StudioTheme.Current.Ink,
      BackColor = StudioTheme.Current.Selection,
      AccessibleName = AccessibleName,
    };
    box.KeyDown += (_, e) =>
    {
      if (e.KeyCode is not (Keys.Enter or Keys.Escape or Keys.Up or Keys.Down)) return;
      e.SuppressKeyPress = true;
      if (e.KeyCode is Keys.Enter or Keys.Escape)
      {
        Finish(e.KeyCode == Keys.Enter);
        _slider.Focus();
      }
      else if (int.TryParse(box.Text, out var n))
      {
        box.Text = Math.Clamp(n + (e.KeyCode == Keys.Up ? 1 : -1), _slider.Minimum, _slider.Maximum).ToString();
        box.SelectAll();
      }
    };
    box.LostFocus += (_, _) => Finish(!Disposing && !IsDisposed);
    Controls.Add(box);
    PlaceEditor();
    box.Focus();
    box.SelectAll();
  }

  protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceEditor(); }
  private void PlaceEditor()
  {
    if (_input is not { } box) return;
    var width = Math.Min(Width, LogicalToDeviceUnits(58));
    box.SetBounds(Width - width, Math.Max(0, (Height - box.PreferredHeight) / 2), width, box.PreferredHeight);
  }

  internal void CancelEdit() => Finish(false);

  private void Finish(bool commit)
  {
    if (_input is not { } input) return;
    _input = null;
    var text = input.Text;
    Controls.Remove(input);
    input.Dispose();
    if (commit && int.TryParse(text, out var number)) _slider?.Commit(number);
    Invalidate();
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    if (Enabled && (_hot || Focused && ShowFocusCues))
    {
      using var stroke = new Pen(StudioTheme.Current.Accent);
      e.Graphics.DrawLine(stroke, Math.Max(0, Width - LogicalToDeviceUnits(48)), Height - 1, Width, Height - 1);
    }
  }
}
