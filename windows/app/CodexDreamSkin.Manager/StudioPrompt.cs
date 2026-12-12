namespace CodexDreamSkin.Manager;

// An explicit verb and a safe default for actions that affect a playlist,
// a saved theme or the managed session. Alt+F4 and Esc always cancel.
internal sealed class StudioPrompt : Form
{
  private readonly Label _question = new() { UseMnemonic = false, AutoEllipsis = true };
  private readonly Label _detail = new() { UseMnemonic = false, AutoEllipsis = true };
  private readonly ActionButton _back = new(ActionGlyph.Back) { DialogResult = DialogResult.Cancel };
  private readonly ActionButton _confirm;
  private readonly StudioTheme _theme = StudioTheme.Current;

  internal StudioPrompt(string title, string question, string detail, string verb, ActionGlyph glyph,
    string cancel = "取消")
  {
    Text = title;
    AutoScaleMode = AutoScaleMode.None;
    ShowIcon = false;
    ShowInTaskbar = false;
    MaximizeBox = MinimizeBox = false;
    FormBorderStyle = FormBorderStyle.FixedDialog;
    StartPosition = FormStartPosition.CenterParent;
    BackColor = _theme.Surface;
    Font = StudioTypography.Body;
    _confirm = new ActionButton(glyph) { DialogResult = DialogResult.Yes };
    _theme.StyleButton(_back, cancel);
    _theme.StyleButton(_confirm, verb);
    _confirm.ForeColor = _theme.Error;
    _confirm.BackColor = StudioTheme.Mix(_theme.Surface, _theme.Error, _theme.IsDark ? .14f : .09f);
    _confirm.FlatAppearance.MouseOverBackColor = StudioTheme.Mix(_theme.Surface, _theme.Error, .18f);
    _back.TabIndex = 0;
    _confirm.TabIndex = 1;
    _question.Font = StudioTypography.For(12.5f, FontStyle.Bold);
    _question.ForeColor = _theme.Ink;
    _question.Text = question;
    _detail.ForeColor = _theme.Muted;
    _detail.Text = detail;
    Controls.AddRange([_question, _detail, _back, _confirm]);
    CancelButton = _back;
    AcceptButton = _back;
    Shown += (_, _) => _back.Focus();
    DpiChanged += (_, _) => BeginInvoke(Arrange);
    Arrange();
  }

  internal static bool Ask(Control owner, string title, string question, string detail, string verb,
    ActionGlyph glyph, string cancel = "取消")
  {
    using var prompt = new StudioPrompt(title, question, detail, verb, glyph, cancel);
    if (owner.TopLevelControl is Form { Visible: true, WindowState: not FormWindowState.Minimized } window)
      return prompt.ShowDialog(window) == DialogResult.Yes;
    prompt.StartPosition = FormStartPosition.CenterScreen;
    prompt.ShowInTaskbar = true;
    return prompt.ShowDialog() == DialogResult.Yes;
  }

  protected override void OnHandleCreated(EventArgs e)
  {
    base.OnHandleCreated(e);
    _theme.StyleCaption(Handle);
    Arrange();
  }

  private void Arrange()
  {
    if (IsDisposed) return;
    int Px(int n) => LogicalToDeviceUnits(n);
    int width = Math.Min(Px(420), Math.Max(Px(286), Screen.FromControl(Owner ?? this).WorkingArea.Width - Px(32)));
    int pad = Px(22), body = width - 2 * pad;
    int Measure(Label label, int lines) => Math.Min(label.Font.Height * lines + Px(6),
      TextRenderer.MeasureText(label.Text, label.Font, new Size(body, 10000),
        TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height + Px(6));
    int primary = Math.Clamp(TextRenderer.MeasureText(_confirm.Text, Font).Width + Px(52), Px(108), body - Px(110));
    _question.SetBounds(pad, Px(19), body, Measure(_question, 3));
    _detail.SetBounds(pad, _question.Bottom + Px(4), body, Measure(_detail, 5));
    _confirm.SetBounds(width - pad - primary, _detail.Bottom + Px(17), primary, Px(35));
    _back.SetBounds(_confirm.Left - Px(102), _confirm.Top, Px(92), _confirm.Height);
    ClientSize = new Size(width, _back.Bottom + Px(19));
  }
}
