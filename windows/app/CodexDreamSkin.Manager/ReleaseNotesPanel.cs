using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A short summary is always visible. Expand in place, without opening a web page.
internal sealed class ReleaseNotesPanel : Panel
{
  private readonly StudioTheme _theme = StudioTheme.Current;
  private readonly Disclosure _toggle = new();
  private readonly StudioSettingsViewport _viewport = new();
  private readonly NotesText _body = new() { DetectUrls = false, ShortcutsEnabled = true };
  private string _summary = "";
  private string _caption = "更新内容";
  internal event EventHandler? ExpandedChanged;
  internal bool Expanded => _toggle.Expanded;
  private int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);

  internal ReleaseNotesPanel()
  {
    DoubleBuffered = true;
    ResizeRedraw = true;
    BackColor = _theme.Surface;
    AccessibleName = "版本说明";
    _toggle.Click += (_, _) =>
    {
      _toggle.Expanded = !Expanded;
      _toggle.Text = Expanded ? "收起详情" : "查看详情";
      _toggle.AccessibleDescription = Expanded ? "更新详情已展开" : "更新详情已收起";
      _viewport.Visible = Expanded;
      if (Expanded) _viewport.ScrollToStart();
      ExpandedChanged?.Invoke(this, EventArgs.Empty);
      Invalidate();
    };
    _body.Multiline = _body.ReadOnly = _body.WordWrap = true;
    _body.BorderStyle = BorderStyle.None;
    _body.BackColor = _theme.Raised;
    _body.Font = StudioTypography.Body;
    _body.ForeColor = _theme.Ink;
    _body.ScrollBars = RichTextBoxScrollBars.None;
    _body.AccessibleName = "完整更新说明";
    _body.Dock = DockStyle.Top;
    _body.ContentsResized += (_, e) =>
    {
      int textHeight = e.NewRectangle.Height + Px(8);
      _body.Height = Math.Clamp(textHeight, Px(26), 28000);
      _body.ScrollBars = textHeight > 28000 ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.None;
    };
    _viewport.Visible = false;
    _viewport.BackColor = _theme.Raised;
    _viewport.AccessibleName = "版本说明";
    _viewport.Controls.Add(_body);
    Controls.AddRange([_toggle, _viewport]);
  }

  internal void SetContent(string raw, Version? target = null, ReleaseHistory? history = null)
  {
    var (blocks, headings, summary) = ReleaseNotesParser.ForDisplay(raw, target, history);
    _summary = summary;
    _caption = history switch
    {
      { Complete: false } => "更新内容 · 部分公告未加载",
      { Earlier.Count: > 0 } => $"更新内容 · {history.Earlier.Count + 1} 个版本",
      _ => "更新内容"
    };
    _viewport.AccessibleName = _caption;
    // Assign plain text only. Never interpret remote content as RTF or clickable links.
    var content = new System.Text.StringBuilder();
    var offsets = new int[blocks.Count];
    for (int i = 0; i < blocks.Count; i++)
    {
      if (i > 0) content.Append(headings.Contains(i) ? "\n\n" : "\n");
      offsets[i] = content.Length;
      content.Append(blocks[i]);
    }
    _body.Text = content.ToString();
    _body.SelectAll();
    _body.SelectionFont = StudioTypography.Body;
    _body.SelectionColor = _theme.Ink;
    _body.SelectionHangingIndent = 0;
    int indent = TextRenderer.MeasureText("•  ", _body.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
    int styled = 0;
    for (var i = 0; i < offsets.Length && styled < 300; i++)
    {
      // Limit per-paragraph styling work while keeping every version label visible.
      if (i >= 150 && !(headings.Contains(i) && blocks[i].StartsWith('v'))) continue;
      styled++;
      var text = blocks[i];
      var bullet = text.StartsWith('•');
      _body.Select(offsets[i], 0);
      _body.SelectionHangingIndent = bullet ? indent : 0;
      var endOfTitle = bullet ? text.IndexOfAny(['：', '　']) : -1;
      if (headings.Contains(i) || endOfTitle is > 0 and < 32)
      {
        _body.Select(offsets[i], headings.Contains(i) ? text.Length : endOfTitle);
        _body.SelectionFont = StudioTypography.For(9.5f, FontStyle.Bold);
        _body.SelectionColor = headings.Contains(i) ? _theme.Accent : _theme.Ink;
      }
    }
    _body.Select(0, 0);
    _body.ScrollToCaret();
    _toggle.Visible = blocks.Count > 0;
    if (blocks.Count == 0 && Expanded)
    {
      _toggle.Expanded = false;
      _toggle.Text = "查看详情";
      _viewport.Visible = false;
      ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }
    Invalidate();
  }

  protected override void OnLayout(LayoutEventArgs e)
  {
    base.OnLayout(e);
    if (_toggle is null || _viewport is null) return;
    _toggle.SetBounds(Math.Max(0, Width - Px(100)), Px(5), Math.Min(Width, Px(90)), Px(29));
    _viewport.SetBounds(Px(16), Px(43), Math.Max(0, Width - Px(26)), Math.Max(0, Height - Px(55)));
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    if (Width < Px(20) || Height < Px(20)) return;
    using var path = ActionButton.Round(new Rectangle(0, 0, Width - 1, Height - 1), Px(14));
    using var brush = new SolidBrush(_theme.Raised);
    using var border = new Pen(StudioTheme.Mix(_theme.Raised, _theme.Edge, .45f));
    g.FillPath(brush, path);
    g.DrawPath(border, path);
    var x = Px(17);
    TextRenderer.DrawText(g, _caption, StudioTypography.For(10, FontStyle.Bold),
      new Rectangle(x, Px(4), Math.Max(0, Width - Px(130)), Px(31)), _theme.Ink,
      TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    if (Expanded) g.DrawLine(border, x, Px(37), Width - x, Px(37));
    else TextRenderer.DrawText(g, _summary, StudioTypography.For(9.25f, FontStyle.Regular),
      new Rectangle(x, Px(35), Math.Max(0, Width - x * 2), Math.Max(0, Height - Px(43))), _theme.Muted,
      TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
      TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl);
  }

  private sealed class NotesText : RichTextBox
  {
    public override Size GetPreferredSize(Size proposedSize) => new(proposedSize.Width, Height);

    protected override void WndProc(ref Message m)
    {
      if (ScrollBars == RichTextBoxScrollBars.None && SettingWheel.Forward(this, ref m)) return;
      base.WndProc(ref m);
    }
  }

  private sealed class Disclosure : Button
  {
    internal bool Expanded;
    internal Disclosure()
    {
      Text = "查看详情";
      Cursor = Cursors.Hand;
      FlatStyle = FlatStyle.Flat;
      FlatAppearance.BorderSize = 0;
      BackColor = StudioTheme.Current.Raised;
      Font = StudioTypography.For(9, FontStyle.Regular);
      DoubleBuffered = true;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
      var g = e.Graphics;
      var t = StudioTheme.Current;
      bool hover = ClientRectangle.Contains(PointToClient(MousePosition));
      float k = DeviceDpi / 96f;
      g.Clear(BackColor);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using var shape = ActionButton.Round(new Rectangle(1, 1, Width - 3, Height - 3), (int)(14 * k));
      using var fill = new SolidBrush(hover ? t.Hover : t.Raised);
      g.FillPath(fill, shape);
      using var ink = new Pen(t.Accent, Math.Max(1, 1.35f * k)) { LineJoin = LineJoin.Round };
      if (Focused && ShowFocusCues) g.DrawPath(ink, shape);
      TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width - (int)(14 * k), Height), t.Accent,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
      float x = Width - 16 * k, y = Height / 2f, d = (Expanded ? -1.8f : 1.8f) * k;
      g.DrawLines(ink, new PointF[] { new(x - 3.6f * k, y - d), new(x, y + d), new(x + 3.6f * k, y - d) });
    }
  }
}
