namespace CodexDreamSkin.Manager;

internal sealed class StudioRestartPrompt : Form
{
  private readonly StudioTheme _theme = StudioTheme.Current;
  private readonly Label _heading = new() { Text = "重新打开 Codex 并应用皮肤？", UseMnemonic = false };
  private readonly Label _message = new()
  {
    Text = "Studio 会先打开带皮肤的 Codex，验证成功后再请求关闭原窗口。请先保存草稿，进行中的任务可能中断。", UseMnemonic = false,
  };
  private readonly StudioToggle _resume = new() { Text = "尝试回到当前会话", Checked = true, TabIndex = 1 };
  private readonly Label _explanation = new() { UseMnemonic = false };
  private readonly TextBox _link = new()
  {
    AccessibleName = "指定会话链接，可留空", PlaceholderText = "可选，粘贴 codex://threads/…", MaxLength = 128,
    BorderStyle = BorderStyle.None, TabIndex = 0,
  };
  private readonly Panel _input = new() { TabIndex = 2 };
  private readonly ActionButton _close = new(ActionGlyph.Back) { DialogResult = DialogResult.Cancel, TabIndex = 0 };
  private readonly ActionButton _restart = new(ActionGlyph.Power) { DialogResult = DialogResult.Yes, TabIndex = 3 };

  internal bool Resume => _resume.Checked;
  internal Guid? ThreadId => Resume && StudioThreadLink.TryParse(_link.Text, out var value) ? value : null;

  internal StudioRestartPrompt()
  {
    Text = "重启并应用皮肤";
    AutoScaleMode = AutoScaleMode.None;
    ShowInTaskbar = MinimizeBox = MaximizeBox = ShowIcon = false;
    StartPosition = FormStartPosition.CenterParent;
    FormBorderStyle = FormBorderStyle.FixedDialog;
    BackColor = _theme.Surface;
    Font = StudioTypography.Body;
    _heading.Font = StudioTypography.For(12.5f, FontStyle.Bold);
    _heading.ForeColor = _resume.ForeColor = _link.ForeColor = _theme.Ink;
    _message.ForeColor = _explanation.ForeColor = _theme.Muted;
    _input.BackColor = _link.BackColor = _theme.Raised;
    _input.Controls.Add(_link);
    _resume.BackColor = _theme.Surface;
    _theme.StyleButton(_close, "取消");
    _theme.StyleButton(_restart, "重启并应用");
    _restart.BackColor = _theme.Accent;
    _restart.ForeColor = _theme.OnAccent;
    _restart.FlatAppearance.MouseOverBackColor = StudioTheme.Mix(_theme.Accent, _theme.Ink, .10f);
    _link.TextChanged += (_, _) => ValidateLink();
    _resume.CheckedChanged += (_, _) => ValidateLink();
    Controls.AddRange([_heading, _message, _resume, _input, _explanation, _close, _restart]);
    AcceptButton = CancelButton = _close;
    Shown += (_, _) => _close.Focus();
    DpiChanged += (_, _) => BeginInvoke(Arrange);
    ValidateLink();
    Arrange();
  }

  private void ValidateLink()
  {
    _input.Enabled = Resume;
    bool manual = Resume && _link.Text.Trim().Length > 0;
    bool valid = !manual || ThreadId.HasValue;
    _restart.Enabled = valid;
    _explanation.ForeColor = valid ? _theme.Muted : _theme.Error;
    _explanation.Text = !valid ? "请粘贴完整的 Codex 会话链接，或留空自动匹配。"
      : !Resume ? "启动后由 Codex 决定打开的页面。"
      : manual ? "将尝试打开指定会话，不会自动重发消息或继续任务。"
      : "默认按当前选中项匹配。也可以在 Codex 按 Ctrl+Alt+L 复制会话链接。不会自动继续任务。";
  }

  protected override void OnHandleCreated(EventArgs e)
  {
    base.OnHandleCreated(e);
    _theme.StyleCaption(Handle);
    Arrange();
  }

  private void Arrange()
  {
    int Px(int n) => LogicalToDeviceUnits(n);
    int width = Math.Min(Px(452), Math.Max(Px(302), Screen.FromControl(Owner ?? this).WorkingArea.Width - Px(36)));
    int left = Px(22), body = width - 2 * left;
    int HeightFor(Label item) => TextRenderer.MeasureText(item.Text, item.Font, new Size(body, 10000),
      TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Px(6);
    _heading.SetBounds(left, Px(20), body, HeightFor(_heading));
    _message.SetBounds(left, _heading.Bottom + Px(4), body, HeightFor(_message));
    _resume.SetBounds(left, _message.Bottom + Px(9), body, Px(36));
    _input.SetBounds(left, _resume.Bottom + Px(5), body, Px(36));
    _link.SetBounds(Px(10), (_input.Height - _link.PreferredHeight) / 2, body - Px(20), _link.PreferredHeight);
    _explanation.SetBounds(left, _input.Bottom + Px(8), body, Math.Max(_explanation.Font.Height * 3 + Px(4), HeightFor(_explanation)));
    _restart.SetBounds(width - left - Px(137), _explanation.Bottom + Px(10), Px(137), Px(36));
    _close.SetBounds(_restart.Left - Px(100), _restart.Top, Px(90), _restart.Height);
    ClientSize = new Size(width, _restart.Bottom + Px(20));
  }
}
