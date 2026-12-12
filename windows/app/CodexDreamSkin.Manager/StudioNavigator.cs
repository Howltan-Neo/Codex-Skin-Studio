using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace CodexDreamSkin.Manager;

// A bounded still of the uncropped source. Never seek the player or subscribe
// to scene frames. A geometry-only overview also works for hardware video.
internal sealed class StudioNavigator : Control
{
  private WallpaperFraming _crop = WallpaperFraming.Default;
  private Size _source, _target;
  private Bitmap? _picture;
  private PointF _grab;
  private bool _flip, _dragging, _hot;
  private int _version;
  internal event Action<WallpaperFraming>? Moved;

  internal StudioNavigator()
  {
    DoubleBuffered = true;
    ResizeRedraw = true;
    AccessibleName = "取景范围";
    AccessibleDescription = "拖动框选区域或用方向键移动取景，按住 Shift 可精细移动";
    AccessibleRole = AccessibleRole.Graphic;
    Font = StudioTypography.For(9f, FontStyle.Regular);
  }

  private int Px(int n) => LogicalToDeviceUnits(n);
  private Rectangle MapArea => new(0, Px(26), Width, Math.Max(0, Height - Px(26)));
  internal RectangleF SourceMap
  {
    get
    {
      var area = MapArea;
      var fit = ManagerLayout.PreviewMediaBounds(area.Size, _source, true, 1, .5, .5);
      fit.Offset(area.Location);
      return fit;
    }
  }
  internal RectangleF ViewBox => ManagerLayout.NavigatorFrame(SourceMap, _target, _crop, _flip);
  private bool Movable => Enabled && !_source.IsEmpty && !_target.IsEmpty &&
    (ViewBox.Width + .5f < SourceMap.Width || ViewBox.Height + .5f < SourceMap.Height);

  internal void SetPosition(Size output, WallpaperFraming value, bool flip)
  {
    if (_target == output && _crop == value && _flip == flip) return;
    _target = output;
    _crop = value;
    _flip = flip;
    SetCursor();
    Invalidate();
  }

  internal async void SetSource(Size size, BitmapSource? source)
  {
    int version = ++_version;
    _source = size;
    _picture?.Dispose();
    _picture = null;
    SetCursor();
    Invalidate();
    if (source is null || size.IsEmpty) return;
    try
    {
      // A live WriteableBitmap is dispatcher-bound. Take one reduced copy
      // when the first frame arrives. Frozen full-size stills run off-thread.
      var next = source.IsFrozen ? await Task.Run(() => Snapshot(source)) : Snapshot(source);
      if (version != _version || IsDisposed) { next.Dispose(); return; }
      _picture = next;
      Invalidate();
    }
    catch (Exception error) when (error is NotSupportedException or ArgumentException or IOException
      or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
    {
      // Keep the frame diagram available for a source WIC cannot resample.
    }
  }

  private static Bitmap Snapshot(BitmapSource source)
  {
    double scale = Math.Min(1, 448d / Math.Max(source.PixelWidth, source.PixelHeight));
    BitmapSource small = scale == 1 ? source : new TransformedBitmap(source, new WpfMedia.ScaleTransform(
      Math.Max(1d / source.PixelWidth, scale), Math.Max(1d / source.PixelHeight, scale)));
    if (small.Format != WpfMedia.PixelFormats.Pbgra32)
      small = new FormatConvertedBitmap(small, WpfMedia.PixelFormats.Pbgra32, null, 0);
    var result = new Bitmap(small.PixelWidth, small.PixelHeight, PixelFormat.Format32bppPArgb);
    try
    {
      var bits = result.LockBits(new Rectangle(Point.Empty, result.Size), ImageLockMode.WriteOnly, result.PixelFormat);
      try { small.CopyPixels(System.Windows.Int32Rect.Empty, bits.Scan0, checked(bits.Stride * bits.Height), bits.Stride); }
      finally { result.UnlockBits(bits); }
      return result;
    }
    catch { result.Dispose(); throw; }
  }

  private void SetCursor() => Cursor = Movable && (_hot || _dragging) ? Cursors.SizeAll : Cursors.Default;

  private void DragTo(Point point)
  {
    var next = ManagerLayout.NavigatorPosition(SourceMap, ViewBox.Size,
      new PointF(point.X - _grab.X, point.Y - _grab.Y), _crop, _flip);
    if (_crop != next) Moved?.Invoke(next);
  }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left || !Movable || !SourceMap.Contains(e.Location)) return;
    Focus();
    var box = ViewBox;
    _grab = box.Contains(e.Location) ? new PointF(e.X - box.Left, e.Y - box.Top)
      : new PointF(box.Width / 2, box.Height / 2);
    _dragging = Capture = true;
    if (!box.Contains(e.Location)) DragTo(e.Location);
    Invalidate();
  }

  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    if (_dragging && Movable) { DragTo(e.Location); return; }
    bool inside = SourceMap.Contains(e.Location);
    if (inside == _hot) return;
    _hot = inside;
    SetCursor();
    Invalidate();
  }

  protected override void OnMouseLeave(EventArgs e)
  {
    base.OnMouseLeave(e);
    _hot = false;
    SetCursor();
    Invalidate();
  }

  protected override void OnMouseUp(MouseEventArgs e)
  {
    if (_dragging && e.Button == MouseButtons.Left)
    {
      if (Movable) DragTo(e.Location);
      _dragging = Capture = false;
      Invalidate();
    }
    base.OnMouseUp(e);
  }

  protected override void OnMouseCaptureChanged(EventArgs e)
  {
    base.OnMouseCaptureChanged(e);
    if (Capture) return;
    _dragging = false;
    SetCursor();
    Invalidate();
  }

  protected override bool IsInputKey(Keys key) =>
    (key & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (!Movable || e.KeyCode is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down)) return;
    var step = e.Shift ? .01 : .05;
    var dx = e.KeyCode == Keys.Left ? -step : e.KeyCode == Keys.Right ? step : 0;
    var dy = e.KeyCode == Keys.Up ? -step : e.KeyCode == Keys.Down ? step : 0;
    Moved?.Invoke(_crop with
    {
      X = SourceMap.Width - ViewBox.Width <= .5f ? _crop.X : Math.Clamp(_crop.X + (_flip ? -dx : dx), 0, 1),
      Y = SourceMap.Height - ViewBox.Height <= .5f ? _crop.Y : Math.Clamp(_crop.Y + dy, 0, 1),
    });
    e.Handled = e.SuppressKeyPress = true;
  }

  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

  protected override void OnPaint(PaintEventArgs e)
  {
    var g = e.Graphics;
    var area = MapArea;
    if (area.Width < 10 || area.Height < 10) return;
    var theme = StudioTheme.Current;
    var label = new Rectangle(0, 0, Width, Px(22));
    var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
    TextRenderer.DrawText(g, "取景范围", Font, label, theme.Ink, flags);
    var hint = _source.IsEmpty ? "" : !Movable ? "完整画面" : _dragging ?
      $"X  {_crop.X:P0}   Y  {_crop.Y:P0}" : "拖动定位";
    TextRenderer.DrawText(g, hint, Font, label, _hot && Movable || Focused ? theme.Accent : theme.Muted,
      flags | TextFormatFlags.Right);
    var map = SourceMap;
    var box = ViewBox;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    area.Width--; area.Height--;
    using var path = ActionButton.Round(area, Px(12));
    using var ground = new SolidBrush(theme.Raised);
    g.FillPath(ground, path);
    if (map.IsEmpty || box.IsEmpty) return;
    var state = g.Save();
    g.SetClip(path);
    if (_picture is not null)
    {
      var imageState = g.Save();
      if (_flip) { g.TranslateTransform(map.Left + map.Right, 0); g.ScaleTransform(-1, 1); }
      g.InterpolationMode = InterpolationMode.Bilinear;
      g.DrawImage(_picture, map);
      g.Restore(imageState);
    }
    else
    {
      using var tone = new LinearGradientBrush(map, Color.FromArgb(88, 104, 158), Color.FromArgb(42, 51, 78), 54);
      g.FillRectangle(tone, map);
      using var line = new Pen(Color.FromArgb(40, Color.White));
      for (int i = 1; i < 6; i++)
      {
        float x = map.Left + map.Width * i / 6, y = map.Top + map.Height * i / 6;
        g.DrawLine(line, x, map.Top, x, map.Bottom);
        g.DrawLine(line, map.Left, y, map.Right, y);
      }
    }
    if (Movable)
    {
      using var mask = new GraphicsPath(FillMode.Alternate);
      mask.AddRectangle(map);
      mask.AddRectangle(box);
      using var shade = new SolidBrush(Color.FromArgb(_dragging ? 156 : 134, 6, 11, 22));
      g.FillPath(shade, mask);
      using var under = new Pen(Color.FromArgb(143, 16, 22, 42), Px(4));
      using var stroke = new Pen(Color.White, _hot || Focused || _dragging ? Px(2) : 1.5f);
      g.DrawRectangle(under, box);
      g.DrawRectangle(stroke, box);
    }
    g.Restore(state);
    using var outline = new Pen(Focused && ShowFocusCues ? theme.Accent : Color.FromArgb(34, theme.Ink),
      Focused && ShowFocusCues ? Px(2) : 1);
    g.DrawPath(outline, path);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      _version++;
      _picture?.Dispose();
      _picture = null;
    }
    base.Dispose(disposing);
  }
}
