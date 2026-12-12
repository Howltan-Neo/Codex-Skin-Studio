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

  internal void SetContent(string raw)
  {
    var blocks = new List<string>();
    var headings = new HashSet<int>();
    string? intro = null;
    foreach (var text in raw.Split('\n'))
    {
      var line = text.Trim();
      if (line.StartsWith("## 下载") || line.StartsWith("## Downloads")) break;
      if (line.Length == 0 || line.StartsWith("# ") || line.StartsWith('|') || line.StartsWith('<') ||
          line.Contains("https://") || line.StartsWith("[完整变更")) continue;
      line = line.Replace("**", "").Replace("`", "");
      if (line.StartsWith("## ")) { headings.Add(blocks.Count); line = line.TrimStart('#', ' '); }
      else if (line.StartsWith("- ")) line = "•  " + line[2..];
      else if (intro == null) intro = line;
      blocks.Add(line);
    }
    _summary = intro ?? blocks.FirstOrDefault(s => s.StartsWith('•'))?.TrimStart('•', ' ') ??
      "此版本暂未提供更新说明。你的壁纸和设置会保留。";
    int end = _summary.IndexOf('。');
    if (end > 0) _summary = _summary[..(end + 1)];
    // Assign plain text only. Never interpret remote content as RTF or clickable links.
    var content = new System.Text.StringBuilder();
    var offsets = new int[Math.Min(100, blocks.Count)];
    for (int i = 0; i < blocks.Count; i++)
    {
      if (i > 0) content.Append(headings.Contains(i) ? "\n\n" : "\n");
      if (i < offsets.Length) offsets[i] = content.Length;
      content.Append(blocks[i]);
    }
    _body.Text = content.ToString();
    for (var i = 0; i < Math.Min(100, blocks.Count); i++)
    {
      var text = blocks[i];
      var bullet = text.StartsWith('•');
      var endOfTitle = bullet ? text.IndexOf('：') : -1;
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
    TextRenderer.DrawText(g, "更新内容", StudioTypography.For(10, FontStyle.Bold),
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
