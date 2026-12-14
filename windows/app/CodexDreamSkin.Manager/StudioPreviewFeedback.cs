using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A short confirmation shares the status baseline. Instructions and errors
// own the full width below the controls, including in the narrow inspector.
internal sealed class StudioPreviewFeedback : Control
{
  private const TextFormatFlags Inline = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
  private const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
    TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;
  private readonly ActionButton _close = new(ActionGlyph.Close);
  private TextBox? _details;
  private Rectangle _textBounds;
  private bool _error;
  private bool _expanded;

  internal StudioPreviewFeedback()
  {
    DoubleBuffered = true;
    ResizeRedraw = true;
    Visible = false;
    TabStop = false;
    Font = StudioTypography.For(8.9f, FontStyle.Regular);
    StudioTheme.Current.StyleButton(_close, "关闭提示");
    _close.StudioIconOnly = true;
    _close.AccessibleName = "关闭提示";
    _close.Click += (_, _) => Dismissed?.Invoke();
    Controls.Add(_close);
  }

  internal event Action? Dismissed;
  internal bool HasMessage => Text.Length != 0;
  internal bool IsInline => HasMessage && !_expanded;

  internal void SetMessage(string message, bool error)
  {
    _error = error;
    AccessibleRole = error ? AccessibleRole.Alert : AccessibleRole.StatusBar;
    AccessibleName = Text = message;
    if (message.Length == 0) Visible = false;
    Invalidate();
  }

  internal void ApplyTheme()
  {
    var t = StudioTheme.Current;
    // ActionButton uses the parent's background outside its rounded hover
    // region. Match the notice fill, then paint just its corners as surface.
    BackColor = _expanded ? Fill : t.Surface;
    ForeColor = _error ? t.Error : t.Muted;
    _close.BackColor = Fill;
    _close.ForeColor = ForeColor;
    _close.FlatAppearance.MouseOverBackColor = StudioTheme.Mix(Fill, ForeColor, .1f);
    if (_details is not null)
    {
      _details.BackColor = Fill;
      _details.ForeColor = ForeColor;
    }
    Invalidate();
  }

  private Color Fill => _error ? StudioTheme.Mix(StudioTheme.Current.Surface, StudioTheme.Current.Error,
    StudioTheme.Current.IsDark ? .105f : .065f) : StudioTheme.Current.Raised;

  // The same flags and font are used here and in OnPaint. A multi-line
  // Label with AutoEllipsis could lay out a hidden second line above center.
  internal int Arrange(Rectangle slot, int width, int dpi, bool compact)
  {
    if (!HasMessage || width <= 0) return 0;
    int Px(int n) => (int)Math.Round(n * dpi / 96d);
    _expanded = _error || Text.Contains('\n') || Text.Contains('\r') ||
      TextRenderer.MeasureText(Text, Font, Size.Empty, Inline).Width + Px(6) > slot.Width;
    _close.Visible = _expanded;
    Cursor = _expanded ? Cursors.Default : Cursors.Hand;
    int extra = 0;
    if (!_expanded)
    {
      Bounds = slot;
      _textBounds = new Rectangle(Px(2), 0, Math.Max(0, Width - Px(4)), Height);
      if (_details is not null) _details.Visible = false;
    }
    else
    {
      int closeSize = Px(26), pad = Px(8), left = Px(11);
      int available = Math.Max(1, width - left - closeSize - Px(7));
      var measured = TextRenderer.MeasureText(Text, Font, new Size(available, int.MaxValue), Wrap);
      int limit = Px(compact ? 56 : 84);
      bool overflow = measured.Height > limit || measured.Width > available;
      int content = overflow ? limit : measured.Height;
      int height = Math.Max(Px(34), content + 2 * pad);
      SetBounds(0, slot.Bottom + Px(3), width, height);
      _close.SetBounds(width - closeSize - Px(4), (height - closeSize) / 2, closeSize, closeSize);
      _textBounds = new Rectangle(left, (height - content) / 2, available, content);
      if (overflow && _details is null)
      {
        _details = new TextBox
        {
          Multiline = true, WordWrap = true, ReadOnly = true, BorderStyle = BorderStyle.None,
          ScrollBars = ScrollBars.Vertical, AccessibleName = "完整提示，可滚动或复制",
        };
        Controls.Add(_details);
      }
      if (_details is not null)
      {
        if (overflow)
        {
          _details.Bounds = _textBounds;
          if (_details.Text != Text) { _details.Text = Text; _details.Select(0, 0); _details.ScrollToCaret(); }
        }
        _details.Visible = overflow;
      }
      extra = height + Px(compact ? 7 : 5);
    }
    ApplyTheme();
    Visible = true;
    return extra;
  }

  protected override void OnClick(EventArgs e)
  {
    base.OnClick(e);
    if (!_expanded) Dismissed?.Invoke();
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    if (_expanded)
    {
      using var brush = new SolidBrush(Fill);
      var g = e.Graphics;
      g.Clear(StudioTheme.Current.Surface);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      int d = Math.Min(LogicalToDeviceUnits(14), Math.Min(Width, Height));
      if (d < 1) return;
      using var path = new GraphicsPath();
      path.AddArc(0, 0, d, d, 180, 90);
      path.AddArc(Width - d, 0, d, d, 270, 90);
      path.AddArc(Width - d, Height - d, d, d, 0, 90);
      path.AddArc(0, Height - d, d, d, 90, 90);
      path.CloseFigure();
      g.FillPath(brush, path);
    }
    if (_details?.Visible != true)
      TextRenderer.DrawText(e.Graphics, Text, Font, _textBounds, ForeColor, _expanded ? Wrap : Inline);
  }
}
