using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A short summary is always visible. Expand in place, without opening a web page.
internal sealed class ReleaseNotesPanel : Panel
{
  private readonly StudioTheme _theme = StudioTheme.Current;
  private readonly Disclosure _toggle = new();
  private readonly RichTextBox _body = new() { DetectUrls = false, ShortcutsEnabled = true };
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
      _body.Visible = Expanded;
      ExpandedChanged?.Invoke(this, EventArgs.Empty);
      Invalidate();
    };
    _body.Multiline = _body.ReadOnly = _body.WordWrap = true;
    _body.BorderStyle = BorderStyle.None;
    _body.BackColor = _theme.Canvas;
    _body.Font = StudioTypography.Body;
    _body.ForeColor = _theme.Ink;
    _body.ScrollBars = RichTextBoxScrollBars.Vertical;
    _body.AccessibleName = "完整更新说明";
    _body.Visible = false;
    _body.HandleCreated += (_, _) => _theme.StyleNativeScroll(_body);
    Controls.AddRange([_toggle, _body]);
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
    _summary = intro ?? blocks.FirstOrDefault(s => s.StartsWith('•'))?.TrimStart('•',' ') ??
      "此版本暂未提供更新说明。你的壁纸和设置会保留。";
    int end = _summary.IndexOf('。');
    if (end > 0) _summary = _summary[..(end + 1)];
    // Assign plain text only. Never interpret remote content as RTF or clickable links.
    _body.Text = string.Join("\n\n", blocks);
    var offset = 0;
    for (var i = 0; i < Math.Min(100, blocks.Count); i++)
    {
      var text = blocks[i];
      var bullet = text.StartsWith('•');
      var endOfTitle = bullet ? text.IndexOf('：') : -1;
      if (headings.Contains(i) || endOfTitle is > 0 and < 32)
      {
        _body.Select(offset, headings.Contains(i) ? text.Length : endOfTitle);
        _body.SelectionFont = StudioTypography.For(9.5f, FontStyle.Bold);
        _body.SelectionColor = headings.Contains(i) ? _theme.Accent : _theme.Ink;
      }
      offset += text.Length + 2;
    }
    _body.Select(0, 0);
    _body.ScrollToCaret();
    _toggle.Visible = blocks.Count > 0;
    if (blocks.Count == 0 && Expanded) { _toggle.Expanded = false; _toggle.Text = "查看详情"; _body.Visible = false; }
    Invalidate();
  }

  protected override void OnLayout(LayoutEventArgs e)
  {
    base.OnLayout(e);
    if (_toggle is null || _body is null) return;
    _toggle.SetBounds(Width - Px(100), Px(5), Px(90), Px(29));
    _body.SetBounds(Px(17), Px(43), Width - Px(29), Height - Px(57));
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    using var path = ActionButton.Round(new Rectangle(0, 0, Width - 1, Height - 1), Px(26));
    using var brush = new SolidBrush(_theme.Canvas);
    using var border = new Pen(StudioTheme.Mix(_theme.Canvas, _theme.Edge, .8f));
    g.FillPath(brush, path);
    g.DrawPath(border, path);
    var x = Px(17);
    TextRenderer.DrawText(g, "更新内容", StudioTypography.For(10, FontStyle.Bold),
      new Rectangle(x, Px(4), Width - Px(130), Px(31)), _theme.Ink,
      TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    if (Expanded) g.DrawLine(border, x, Px(37), Width - x, Px(37));
    else TextRenderer.DrawText(g, _summary, StudioTypography.For(9.25f, FontStyle.Regular),
      new Rectangle(x, Px(35), Width - x * 2, Height - Px(43)), _theme.Muted,
      TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
      TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl);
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
      BackColor = StudioTheme.Current.Canvas;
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
      using var fill = new SolidBrush(hover ? t.Hover : t.Canvas);
      g.FillPath(fill, shape);
      using var ink = new Pen(t.Accent, Math.Max(1, 1.35f * k)) { LineJoin = LineJoin.Round };
      if (Focused && ShowFocusCues) g.DrawPath(ink, shape);
      TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width - (int)(14*k), Height), t.Accent,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
      float x = Width - 16*k, y = Height / 2f, d = (Expanded ? -1.8f : 1.8f) * k;
      g.DrawLines(ink, new PointF[] { new(x - 3.6f*k,y - d), new(x,y + d), new(x + 3.6f*k,y - d) });
    }
  }
}
