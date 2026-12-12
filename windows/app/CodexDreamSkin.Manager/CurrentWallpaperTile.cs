using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// Persistent "now playing" target. Never decode a second video or scene merely
// to populate the rail. A single, small cover follows confirmed applications.
internal sealed class CurrentWallpaperTile : Button
{
  private Bitmap? _cover;
  private string? _identity;
  private string _title = "";
  private bool _hot, _pressed;
  private int _version;

  public CurrentWallpaperTile()
  {
    AccessibleName = "定位正在使用的壁纸";
    AccessibleRole = AccessibleRole.PushButton;
    DoubleBuffered = true;
    ResizeRedraw = true;
    Cursor = Cursors.Hand;
    FlatStyle = FlatStyle.Flat;
    FlatAppearance.BorderSize = 0;
    ForeColor = StudioTheme.Current.Ink;
  }

  internal async void SetWallpaper(WallpaperEngineGalleryItem? item, string title, DreamSkinService service, DreamSkinStatus? status = null)
  {
    string? id = item is null ? null : item.Id + "|" + item.PreviewPath + "|" + status?.FramingIdentity;
    if (_identity == id && _title == title) return;
    int generation = ++_version;
    _identity = id;
    _title = title;
    AccessibleName = item is null ? $"当前壁纸，{title}" : $"定位当前壁纸，{title}";
    _cover?.Dispose(); _cover = null;
    Invalidate();
    if (item is null) return;
    Bitmap? cover = null;
    try
    {
      cover = await Task.Run(() =>
      {
        var size = new Size(336, 189);
        if (item.ScenePath is { } source && status?.FramingIdentity is { Length: 64 } stamp &&
            string.Equals(stamp, WallpaperRotation.MediaIdentity(source), StringComparison.OrdinalIgnoreCase) &&
            service.GetActivePreviewImage(status) is { } applied &&
            WallpaperEngineDialog.LoadCover(applied, size, preserveAspect: true) is { } image)
          return image;
        return WallpaperEngineDialog.LoadCover(item, size, service);
      });
      if (IsDisposed || generation != _version) return;
      _cover = cover; cover = null;
      Invalidate();
    }
    catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException
      or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
    { }
    finally { cover?.Dispose(); }
  }

  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = true; Invalidate(); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); _pressed = false; Invalidate(); }
  protected override void OnPaint(PaintEventArgs e)
  {
    var t = StudioTheme.Current;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? t.Canvas);
    if (Width < 10 || Height < 12) return;
    int Px(int n) => LogicalToDeviceUnits(n);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    var rect = Rectangle.Inflate(ClientRectangle, -2, -2);
    if (_pressed) rect.Inflate(-1, -1);
    using var frame = ActionButton.Round(rect, Math.Min(Math.Min(rect.Width, rect.Height), Px(19)));
    using var fill = new SolidBrush(t.Raised);
    g.FillPath(fill, frame);
    if (_cover is { } image)
    {
      var state = g.Save();
      g.SetClip(frame);
      float scale = Math.Max(rect.Width / (float)image.Width, rect.Height / (float)image.Height) * (_hot ? 1.035f : 1);
      float w = image.Width * scale, h = image.Height * scale;
      g.InterpolationMode = InterpolationMode.HighQualityBilinear;
      g.DrawImage(image, (Width - w) / 2, (Height - h) / 2, w, h);
      using var shade = new LinearGradientBrush(rect, Color.FromArgb(10, 12, 18, 32), Color.FromArgb(232, 9, 15, 29), 90);
      g.FillRectangle(shade, rect);
      g.Restore(state);
    }
    using var rim = new Pen(_hot || Focused && ShowFocusCues ? t.Accent : t.Edge, _hot ? 1.5f : 1);
    g.DrawPath(rim, frame);
    if (Width < Px(90)) return;
    var text = new Rectangle(Px(11), Height - Px(30), Width - Px(22), Px(22));
    var light = _cover != null;
    const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
      TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    TextRenderer.DrawText(g, _title, StudioTypography.For(9.6f, FontStyle.Bold), text, light ? Color.White : t.Ink, flags);
    text.Y -= Px(18);
    TextRenderer.DrawText(g, _hot ? "定位壁纸  ↗" : "正在使用", StudioTypography.For(8.1f, FontStyle.Regular),
      text, light ? Color.FromArgb(237, 241, 249) : t.Muted, flags);
  }
  protected override void Dispose(bool disposing)
  {
    if (disposing) { ++_version; _cover?.Dispose(); _cover = null; }
    base.Dispose(disposing);
  }
}
