using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

internal enum ActionGlyph
{
  Play,
  Power,
  Resume,
  Pause,
  Add,
  ChangeLibrary,
  OpenFolder,
  SavedThemes,
  Workshop,
  Apply,
  Adjust,
  Reset,
  Back,
  Close,
  Trash,
  MoreSettings,
  Picture,
  Filter,
  Playlist,
  Grid,
  Focus,
  Window,
  Search,
  Next,
  Refresh,
  Download,
  List,
  Sort,
  Heart,
  HeartFilled,
  Appearance,
  Sidebar,
  Expand,
  Contract,
  Timer,
  Compare,
  Tune,
  Link,
  Eyedropper,
}

internal sealed class ActionButton : Button
{
  private ActionGlyph _glyph;
  private bool _pointerInside;
  private System.Windows.Forms.Timer? _motion;
  private long _transition;
  private float _hover, _fromHover;
  private bool _inMotion;
  private bool _pressed;
  private bool _spacePressed;
  private bool _studioMaterial;
  private bool _iconOnly;
  private Bitmap? _studioIcon;
  private Bitmap? _tintedIcon;
  private (ActionGlyph Glyph, int Ink, int Dpi)? _tintKey;
  private (ActionGlyph Glyph, int Ink, int Dpi, bool IncludeGap)? _imageKey;
  public bool StudioMaterial
  {
    get => _studioMaterial;
    set { if (_studioMaterial != value) { _studioMaterial = value; UpdateImage(); } }
  }
  public bool StudioNavigation { get; set; }
  private string? _detail;
  public string? StudioDetail
  {
    get => _detail;
    set { if (_detail != value) { _detail = value; Invalidate(); } }
  }
  public Font? StudioDetailFont { get; set; }
  public bool StudioIconOnly
  {
    get => _iconOnly;
    set { if (_iconOnly != value) { _iconOnly = value; Invalidate(); } }
  }
  private int? _progressAngle;
  public int? StudioProgressAngle
  {
    get => _progressAngle;
    set { if (_progressAngle != value) { _progressAngle = value; Invalidate(); } }
  }
  public Color StudioSelectionColor { get; set; }
  public Color StudioFocusColor { get; set; }
  private bool _selected;
  public bool StudioSelected
  {
    get => _selected;
    set
    {
      if (_selected == value) return;
      _selected = value;
      AccessibleDescription = value ? "当前视图" : null;
      Invalidate();
    }
  }

  public ActionButton(ActionGlyph glyph)
  {
    _glyph = glyph;
    SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    TextImageRelation = TextImageRelation.ImageBeforeText;
    UpdateImage();
  }

  public ActionGlyph Glyph
  {
    get => _glyph;
    set
    {
      if (_glyph == value)
      {
        return;
      }
      _glyph = value;
      UpdateImage();
    }
  }

  private void SetHover(bool inside)
  {
    if (_pointerInside == inside) return;
    _pointerInside = inside;
    if (!StudioMaterial || !Visible || SystemInformation.HighContrast || !SystemInformation.IsMenuAnimationEnabled)
    {
      _hover = inside ? 1 : 0;
      Invalidate();
      return;
    }
    if (_motion is null)
    {
      _motion = new System.Windows.Forms.Timer { Interval = 13 };
      _motion.Tick += (_, _) => AdvanceHover();
    }
    _fromHover = _hover;
    _transition = System.Diagnostics.Stopwatch.GetTimestamp();
    _inMotion = true;
    _motion.Start();
    Invalidate();
  }

  private void AdvanceHover()
  {
    var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(_transition).TotalMilliseconds / 106, 0, 1);
    if (!Visible || !Enabled || t >= 1)
    {
      _hover = _pointerInside ? 1 : 0;
      _inMotion = false;
      _motion?.Stop();
    }
    else _hover = _fromHover + ((_pointerInside ? 1 : 0) - _fromHover) * (float)(1 - Math.Pow(1 - t, 3));
    Invalidate();
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(false); }
  protected override void OnVisibleChanged(EventArgs e)
  {
    if (!Visible)
    {
      _motion?.Stop();
      _pointerInside = _pressed = _spacePressed = _inMotion = false;
      _hover = 0;
    }
    base.OnVisibleChanged(e);
  }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = e.Button == MouseButtons.Left; Invalidate(); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (e.KeyData != Keys.Space || _spacePressed) return;
    _spacePressed = true;
    Invalidate();
  }

  protected override void OnKeyUp(KeyEventArgs e)
  {
    if (e.KeyCode == Keys.Space && _spacePressed) { _spacePressed = false; Invalidate(); }
    base.OnKeyUp(e);
  }

  protected override void OnLostFocus(EventArgs e)
  {
    _spacePressed = false;
    base.OnLostFocus(e);
    Invalidate();
  }

  public override Size GetPreferredSize(Size proposedSize)
  {
    if (!StudioMaterial) return base.GetPreferredSize(proposedSize);
    var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    var padding = (int)Math.Ceiling(10 * DeviceDpi / 96d);
    return new Size((_iconOnly ? 0 : text.Width + IconGap) + (_studioIcon?.Width ?? 0) + padding * 2,
      Math.Max(34 * DeviceDpi / 96, text.Height + padding));
  }

  private int IconGap => (int)Math.Round(6 * DeviceDpi / 96d);

  protected override void OnPaint(PaintEventArgs e)
  {
    if (!StudioMaterial || Width < 12 || Height < 12)
    {
      base.OnPaint(e);
      return;
    }
    var graphics = e.Graphics;
    graphics.Clear(Parent?.BackColor ?? BackColor);
    graphics.SmoothingMode = SmoothingMode.AntiAlias;
    graphics.PixelOffsetMode = PixelOffsetMode.Half;
    var scale = DeviceDpi / 96f;
    var bounds = new Rectangle(1, 1, Width - 3, Height - 3);
    var fill = BackColor;
    if (_selected && !StudioSelectionColor.IsEmpty) fill = StudioSelectionColor;
    bool favorite = _glyph == ActionGlyph.HeartFilled;
    var red = BackColor.GetBrightness() < .5f ? Color.FromArgb(255, 127, 147) : Color.FromArgb(193, 40, 68);
    if (favorite) fill = Blend(BackColor, red, .12f);
    if (_progressAngle.HasValue) fill = BackColor;
    else if (!Enabled) fill = Blend(fill, Parent?.BackColor ?? fill, .7f);
    else if (_spacePressed || (_pressed && _pointerInside)) fill = Blend(fill, ForeColor, .14f);
    else if (_pointerInside || _inMotion)
    {
      var target = _selected ? Blend(fill, ForeColor, .05f) : FlatAppearance.MouseOverBackColor;
      fill = Blend(fill, target, _hover);
    }
    if (SystemInformation.HighContrast)
      fill = _progressAngle.HasValue || (Enabled && (_selected || _pointerInside || BackColor == SystemColors.Highlight))
        ? SystemColors.Highlight : SystemColors.Control;
    using var shape = Round(bounds, Math.Min(Math.Min(bounds.Width, bounds.Height), (int)((StudioNavigation ? 15 : 14) * scale)));
    using var brush = new SolidBrush(fill);
    graphics.FillPath(brush, shape);
    if (Focused && ShowFocusCues || FlatAppearance.BorderSize > 0)
    {
      var highlighted = Focused && ShowFocusCues;
      var highlight = StudioFocusColor.IsEmpty ? ForeColor : StudioFocusColor;
      if (favorite && !SystemInformation.HighContrast && !(Focused && ShowFocusCues)) highlight = Blend(fill, red, .55f);
      using var rim = new Pen(highlighted ? highlight : FlatAppearance.BorderColor, highlighted ? Math.Max(1.5f, 1.5f * scale) : 1f);
      graphics.DrawPath(rim, shape);
    }
    var ink = Enabled || _progressAngle.HasValue ? ForeColor : Blend(ForeColor, fill, .55f);
    if (SystemInformation.HighContrast)
      ink = fill == SystemColors.Highlight ? SystemColors.HighlightText : Enabled ? SystemColors.ControlText : SystemColors.GrayText;
    else if (StudioNavigation && _selected) ink = StudioFocusColor;
    if (StudioNavigation && _selected && !_iconOnly && !SystemInformation.HighContrast)
    {
      using var stripe = new SolidBrush(ink);
      int h = (int)Math.Round(15 * scale);
      using var marker = Round(new Rectangle((int)(2 * scale), (Height - h) / 2, (int)Math.Ceiling(2.8f * scale), h), Math.Max(2, (int)(2 * scale)));
      graphics.FillPath(stripe, marker);
    }
    if (_pressed && _pointerInside || _spacePressed) graphics.TranslateTransform(0, 1);
    var summary = !string.IsNullOrEmpty(_detail) && !_iconOnly;
    var padding = (int)Math.Round((StudioNavigation || summary ? 12 : 5) * scale);
    var iconWidth = _studioIcon?.Width ?? 0;
    const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    var gap = _iconOnly ? 0 : StudioNavigation || summary ? (int)Math.Round(10 * scale) : IconGap;
    var textWidth = _iconOnly ? 0 : TextRenderer.MeasureText(graphics, Text, Font, Size.Empty, flags).Width;
    var start = (StudioNavigation || summary) && !_iconOnly ? padding : Math.Max(0, (Width - iconWidth - textWidth - gap) / 2);
    if (!_iconOnly) start = Math.Max(start, padding);
    if (_studioIcon is { } icon)
    {
      var y = (Height - icon.Height) / 2;
      if (_progressAngle is int angle)
      {
        using var arc = new Pen(ink, Math.Max(1.6f, 1.8f * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float side = 12 * scale;
        graphics.DrawArc(arc, start + (iconWidth - side) / 2, y + (icon.Height - side) / 2, side, side, angle, 255);
      }
      else if (SystemInformation.HighContrast || StudioNavigation && _selected || favorite || summary)
      {
        if (favorite && Enabled && !SystemInformation.HighContrast) ink = red;
        var glyphInk = summary && !SystemInformation.HighContrast && Enabled && !StudioFocusColor.IsEmpty
          ? StudioFocusColor : ink;
        var key = (_glyph, glyphInk.ToArgb(), DeviceDpi);
        if (_tintedIcon == null || _tintKey != key)
        {
          _tintedIcon?.Dispose();
          _tintedIcon = DrawGlyph(_glyph, glyphInk, DeviceDpi);
          _tintKey = key;
        }
        graphics.DrawImageUnscaled(_tintedIcon, start, y);
      }
      else if (Enabled) graphics.DrawImageUnscaled(icon, start, y);
      else ControlPaint.DrawImageDisabled(graphics, icon, start, y, fill);
    }
    if (_iconOnly) return;
    var left = start + iconWidth + gap;
    var right = Width - padding;
    const TextFormatFlags label = flags | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    var width = Math.Max(0, right - left);
    if (summary)
    {
      var sub = StudioDetailFont ?? Font;
      int line = Math.Min(Height / 2, (int)Math.Round(20 * scale));
      var secondary = SystemInformation.HighContrast ? ink : Blend(ink, fill, .29f);
      TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, Height / 2 - line, width, line), ink, label);
      TextRenderer.DrawText(graphics, _detail, sub, new Rectangle(left, Height / 2, width, line), secondary, label);
    }
    else TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, 0, width, Height), ink, label);
  }

  private static Color Blend(Color start, Color end, float amount) => Color.FromArgb(
    (int)(start.R + (end.R - start.R) * amount), (int)(start.G + (end.G - start.G) * amount),
    (int)(start.B + (end.B - start.B) * amount));

  internal static GraphicsPath Round(Rectangle box, int diameter)
  {
    var path = new GraphicsPath();
    path.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
    path.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
    path.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
    path.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90);
    path.CloseFigure();
    return path;
  }

  protected override void OnForeColorChanged(EventArgs e)
  {
    base.OnForeColorChanged(e);
    UpdateImage();
  }

  protected override void OnDpiChangedAfterParent(EventArgs e)
  {
    base.OnDpiChangedAfterParent(e);
    UpdateImage();
  }

  protected override void OnHandleCreated(EventArgs e)
  {
    base.OnHandleCreated(e);
    UpdateImage();
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      _motion?.Dispose();
      _studioIcon?.Dispose();
      _tintedIcon?.Dispose();
      var previous = Image;
      Image = null;
      previous?.Dispose();
    }
    base.Dispose(disposing);
  }

  private void UpdateImage()
  {
    var key = (_glyph, ForeColor.ToArgb(), DeviceDpi, !StudioMaterial);
    if (_imageKey == key) return;
    _imageKey = key;
    var previous = Image;
    _studioIcon?.Dispose();
    _studioIcon = null;
    if (StudioMaterial)
    {
      if (previous != null) Image = null;
      _studioIcon = DrawGlyph(_glyph, ForeColor, DeviceDpi);
    }
    else Image = DrawGlyph(_glyph, ForeColor, DeviceDpi, includeGap: true);
    previous?.Dispose();
    Invalidate();
  }

  internal static Bitmap DrawGlyph(ActionGlyph glyph, Color color, int dpi, bool includeGap = false)
  {
    const int size = 18;
    var scale = dpi / 96f;
    var width = includeGap ? size + 6 : size;
    var image = new Bitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(size * scale));
    using var graphics = Graphics.FromImage(image);
    graphics.SmoothingMode = SmoothingMode.AntiAlias;
    graphics.ScaleTransform(scale, scale);
    using var solid = new SolidBrush(color);
    using var pen = new Pen(color, 1.45f)
    {
      StartCap = LineCap.Round,
      EndCap = LineCap.Round,
      LineJoin = LineJoin.Round,
    };

    void Line(params PointF[] points) => graphics.DrawLines(pen, points);
    void Folder() => Line(new(2, 14), new(2, 4), new(7, 4), new(9, 6), new(16, 6));
    switch (glyph)
    {
      case ActionGlyph.Sidebar:
        graphics.DrawRectangle(pen, 2.2f, 3f, 13.6f, 12f);
        graphics.DrawLine(pen, 7, 3, 7, 15);
        break;
      case ActionGlyph.Contract:
        Line(new(2.5f, 7), new(7, 7), new(7, 2.5f));
        Line(new(11, 2.5f), new(11, 7), new(15.5f, 7));
        Line(new(2.5f, 11), new(7, 11), new(7, 15.5f));
        Line(new(11, 15.5f), new(11, 11), new(15.5f, 11));
        break;
      case ActionGlyph.Expand:
        Line(new(7, 2.5f), new(2.5f, 2.5f), new(2.5f, 7));
        Line(new(11, 2.5f), new(15.5f, 2.5f), new(15.5f, 7));
        Line(new(7, 15.5f), new(2.5f, 15.5f), new(2.5f, 11));
        Line(new(11, 15.5f), new(15.5f, 15.5f), new(15.5f, 11));
        break;
      case ActionGlyph.Eyedropper:
        // Keep the glass tube open, with a solid rubber bulb above the stop.
        Line(new(8.4f, 6.5f), new(2.9f, 12), new(2.8f, 13.9f), new(1.9f, 15.9f),
          new(4, 15.2f), new(5.8f, 15.2f), new(11.5f, 9.5f));
        Line(new(7, 5.1f), new(12.9f, 11));
        graphics.FillEllipse(solid, 11.1f, 1.4f, 5.4f, 5.4f);
        graphics.FillPolygon(solid, [new PointF(8.5f, 6.5f), new(12, 2.1f), new(15.9f, 6), new(11.5f, 9.5f)]);
        break;
      case ActionGlyph.Compare:
        Line(new(6.2f, 3.5f), new(2, 3.5f), new(2, 14.5f), new(6.2f, 14.5f));
        Line(new(11.8f, 3.5f), new(16, 3.5f), new(16, 14.5f), new(11.8f, 14.5f));
        graphics.DrawLine(pen, 9, 1.5f, 9, 16.5f);
        graphics.DrawLine(pen, 12, 6.5f, 12, 11.5f);
        break;
      case ActionGlyph.Timer:
        graphics.DrawEllipse(pen, 2, 2, 14, 14);
        Line(new(9, 5), new(9, 9.3f), new(12.3f, 11));
        break;
      case ActionGlyph.Play:
        graphics.DrawEllipse(pen, 2, 2, 14, 14);
        graphics.FillPolygon(solid, [new PointF(7.5f, 5.6f), new PointF(12.6f, 9), new PointF(7.5f, 12.4f)]);
        break;
      case ActionGlyph.Link:
        graphics.TranslateTransform(9, 9);
        graphics.RotateTransform(-45);
        graphics.DrawArc(pen, -8, -3, 6, 6, 90, 180);
        graphics.DrawArc(pen, 2, -3, 6, 6, -90, 180);
        Line(new(-5, -3), new(-1, -3)); Line(new(-5, 3), new(-1, 3));
        Line(new(1, -3), new(5, -3)); Line(new(1, 3), new(5, 3));
        Line(new(-3.2f, 0), new(3.2f, 0));
        break;
      case ActionGlyph.Power:
        graphics.DrawArc(pen, 2.6f, 2.6f, 12.8f, 12.8f, -48, 276);
        Line(new(9, 1.7f), new(9, 8.1f));
        break;
      case ActionGlyph.Resume:
        graphics.FillPolygon(solid, [new PointF(5.4f, 3.1f), new PointF(14.7f, 9), new PointF(5.4f, 14.9f)]);
        break;
      case ActionGlyph.Pause:
        using (var left = Round(new Rectangle(4, 3, 3, 12), 2))
        using (var right = Round(new Rectangle(11, 3, 3, 12), 2))
        {
          graphics.FillPath(solid, left);
          graphics.FillPath(solid, right);
        }
        break;
      case ActionGlyph.Add:
        Line(new(10, 14), new(3, 14), new(3, 3), new(14, 3), new(14, 9));
        Line(new(4.5f, 11.5f), new(7.5f, 8.2f), new(10, 10.4f));
        graphics.FillEllipse(solid, 9.5f, 5, 2, 2);
        Line(new(11, 13.5f), new(16, 13.5f));
        Line(new(13.5f, 11), new(13.5f, 16));
        break;
      case ActionGlyph.ChangeLibrary:
        Folder();
        Line(new(5, 15), new(16, 15), new(16, 11), new(9, 11));
        Line(new(11, 9), new(9, 11), new(11, 13));
        break;
      case ActionGlyph.OpenFolder:
        Line(new(2, 13), new(2, 4), new(6.5f, 4), new(8.4f, 6), new(14, 6));
        Line(new(2, 14), new(4.4f, 8.2f), new(16, 8.2f), new(13.6f, 14), new(2, 14));
        break;
      case ActionGlyph.SavedThemes:
        graphics.DrawPolygon(pen, [new PointF(2, 6.5f), new PointF(9, 3), new PointF(16, 6.5f), new PointF(9, 10)]);
        Line(new(2.5f, 10), new(9, 13.2f), new(15.5f, 10));
        Line(new(3.5f, 13.6f), new(9, 16), new(14.5f, 13.6f));
        break;
      case ActionGlyph.Workshop:
        using (var monitor = Round(new Rectangle(1, 2, 16, 11), 4))
          graphics.DrawPath(pen, monitor);
        Line(new(4, 10), new(7, 7), new(9, 8.8f), new(12.6f, 5.5f));
        Line(new(9, 13), new(9, 15.8f));
        Line(new(5.8f, 16), new(12.2f, 16));
        break;
      case ActionGlyph.Appearance:
        graphics.DrawEllipse(pen, 2, 2, 14, 14);
        graphics.FillPie(solid, 3, 3, 12, 12, 90, 180);
        break;
      case ActionGlyph.Apply:
        Line(new(3.5f, 9), new(7, 12.5f), new(14.5f, 5));
        break;
      case ActionGlyph.Tune:
        Line(new(2, 5.5f), new(4.5f, 5.5f));
        Line(new(8.5f, 5.5f), new(16, 5.5f));
        Line(new(2, 12.5f), new(9.5f, 12.5f));
        Line(new(13.5f, 12.5f), new(16, 12.5f));
        graphics.DrawEllipse(pen, 4.5f, 3.5f, 4, 4);
        graphics.DrawEllipse(pen, 9.5f, 10.5f, 4, 4);
        break;
      case ActionGlyph.Adjust:
        Line(new(5, 2), new(5, 13), new(16, 13));
        Line(new(2, 5), new(13, 5), new(13, 16));
        break;
      case ActionGlyph.Reset:
        graphics.DrawArc(pen, 3, 3, 12, 12, -127, 290);
        Line(new(3, 3), new(3, 8), new(8, 8));
        break;
      case ActionGlyph.Back:
        Line(new(4, 9), new(14, 9));
        Line(new(8, 5), new(4, 9), new(8, 13));
        break;
      case ActionGlyph.Close:
        Line(new(4, 4), new(14, 14));
        Line(new(14, 4), new(4, 14));
        break;
      case ActionGlyph.Trash:
        Line(new(3, 5), new(15, 5));
        Line(new(7, 5), new(7, 3), new(11, 3), new(11, 5));
        Line(new(5, 5), new(6, 15), new(12, 15), new(13, 5));
        break;
      case ActionGlyph.MoreSettings:
        using (var frame = Round(new Rectangle(2, 2, 14, 14), 6))
          graphics.DrawPath(pen, frame);
        graphics.FillEllipse(solid, 4.4f, 8, 2, 2);
        graphics.FillEllipse(solid, 8, 8, 2, 2);
        graphics.FillEllipse(solid, 11.6f, 8, 2, 2);
        break;
      case ActionGlyph.Picture:
        using (var frame = Round(new Rectangle(2, 3, 14, 12), 3))
          graphics.DrawPath(pen, frame);
        graphics.FillEllipse(solid, 5, 5, 2.6f, 2.6f);
        Line(new(2.5f, 12.2f), new(6.4f, 9), new(9.2f, 11.1f), new(12.2f, 7.5f), new(15.6f, 11.2f));
        break;
      case ActionGlyph.Filter:
        Line(new(2.5f, 3.3f), new(15.5f, 3.3f), new(11, 8.8f), new(11, 13.3f),
          new(7, 15.7f), new(7, 8.8f), new(2.5f, 3.3f));
        break;
      case ActionGlyph.Playlist:
        Line(new(2, 4.3f), new(12.2f, 4.3f));
        Line(new(2, 8.8f), new(8.4f, 8.8f));
        Line(new(2, 13.3f), new(6.4f, 13.3f));
        Line(new(9, 14.7f), new(9.7f, 11.6f), new(14, 7.3f), new(16.4f, 9.7f),
          new(12.1f, 14), new(9, 14.7f));
        break;
      case ActionGlyph.Grid:
        graphics.DrawRectangles(pen, new Rectangle[] { new(2, 2, 5, 5), new Rectangle(11, 2, 5, 5),
          new Rectangle(2, 11, 5, 5), new(11, 11, 5, 5) });
        break;
      case ActionGlyph.Focus:
        Line(new(2.8f, 6.7f), new(2.8f, 2.8f), new(6.7f, 2.8f));
        Line(new(11.3f, 2.8f), new(15.2f, 2.8f), new(15.2f, 6.7f));
        Line(new(15.2f, 11.3f), new(15.2f, 15.2f), new(11.3f, 15.2f));
        Line(new(6.7f, 15.2f), new(2.8f, 15.2f), new(2.8f, 11.3f));
        graphics.FillEllipse(solid, 7.4f, 7.4f, 3.2f, 3.2f);
        break;
      case ActionGlyph.Window:
        graphics.DrawRectangle(pen, 2, 3, 14, 12);
        Line(new(2, 7), new(16, 7));
        break;
      case ActionGlyph.Search:
        graphics.DrawEllipse(pen, 3, 3, 9, 9);
        Line(new(11, 11), new(15, 15));
        break;
      case ActionGlyph.Next:
        Line(new(4, 5), new(10, 9), new(4, 13));
        Line(new(14, 5), new(14, 13));
        break;
      case ActionGlyph.Download:
        Line(new(9, 2.3f), new(9, 11.5f));
        Line(new(5.5f, 8), new(9, 11.5f), new(12.5f, 8));
        Line(new(3, 12), new(3, 15), new(15, 15), new(15, 12));
        break;
      case ActionGlyph.Refresh:
        graphics.DrawArc(pen, 3, 3, 12, 12, 201, 131);
        Line(new(14.3f, 2.8f), new(14.3f, 6.2f), new(10.8f, 6.2f));
        graphics.DrawArc(pen, 3, 3, 12, 12, 21, 131);
        Line(new(3.7f, 15.2f), new(3.7f, 11.8f), new(7.2f, 11.8f));
        break;
      case ActionGlyph.Sort:
        Line(new(2, 4.2f), new(10, 4.2f));
        Line(new(2, 8.8f), new(8, 8.8f));
        Line(new(2, 13.4f), new(5.5f, 13.4f));
        Line(new(13, 3), new(13, 15));
        Line(new(10, 12), new(13, 15), new(16, 12));
        break;
      case ActionGlyph.List:
        Line(new(3, 5), new(4, 5));
        Line(new(7, 5), new(15, 5));
        Line(new(3, 9), new(4, 9));
        Line(new(7, 9), new(15, 9));
        Line(new(3, 13), new(4, 13));
        Line(new(7, 13), new(15, 13));
        break;
      case ActionGlyph.Heart:
      case ActionGlyph.HeartFilled:
        using (var heart = new GraphicsPath())
        {
          heart.AddBezier(9, 15, 7, 13, 2.4f, 10.3f, 2.4f, 6.7f);
          heart.AddBezier(2.4f, 6.7f, 2.4f, 3, 7, 2.4f, 9, 5.5f);
          heart.AddBezier(9, 5.5f, 11, 2.4f, 15.6f, 3, 15.6f, 6.7f);
          heart.AddBezier(15.6f, 6.7f, 15.6f, 10.3f, 11, 13, 9, 15);
          heart.CloseFigure();
          if (glyph == ActionGlyph.HeartFilled)
          {
            using var brush = new SolidBrush(color);
            graphics.FillPath(brush, heart);
          }
          graphics.DrawPath(pen, heart);
        }
        break;
    }

    return image;
  }
}
