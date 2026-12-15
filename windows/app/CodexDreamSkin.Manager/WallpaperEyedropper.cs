using System.Globalization;
using System.Windows.Media.Imaging;
using Wpf = System.Windows;
using Input = System.Windows.Input;
using Media = System.Windows.Media;

namespace CodexDreamSkin.Manager;

// Lives inside the preview's WPF surface only while picking. The immutable
// frame is both the display and the sample source, including on moving media.
internal sealed class WallpaperEyedropper : Wpf.FrameworkElement
{
  private readonly BitmapSource _frame;
  private readonly Action<Color?> _finish;
  private readonly byte[] _pixel = new byte[4];
  private int _x = -1, _y = -1;
  private bool _keyboard;
  private bool _dragging;
  private Color? _color;
  private static readonly Media.Typeface Code = new("Consolas");
  private static readonly Media.Typeface Body = new(StudioTypography.Body.Name);
  private static readonly Media.Brush Plate = FrozenBrush(240, 22, 26, 36);
  private static readonly Media.Pen Edge = new(FrozenBrush(125, 255, 255, 255), 1);
  private static readonly Media.Pen Dark = new(Media.Brushes.Black, 2.6);
  private static readonly Media.Pen Light = new(Media.Brushes.White, 1.2);

  private static Media.Brush FrozenBrush(byte a, byte r, byte g, byte b)
  {
    var brush = new Media.SolidColorBrush(Media.Color.FromArgb(a, r, g, b));
    brush.Freeze();
    return brush;
  }

  internal WallpaperEyedropper(BitmapSource frame, Action<Color?> finish)
  {
    _frame = frame;
    _finish = finish;
    Cursor = Input.Cursors.Cross;
    Media.RenderOptions.SetBitmapScalingMode(this, Media.BitmapScalingMode.NearestNeighbor);
  }

  internal static BitmapSource Snapshot(Wpf.FrameworkElement picture)
  {
    // Render only the actual media layer. Labels, guides, black letterboxes,
    // the loupe and every other window stay out of the sample. Bound memory
    // even on an ultrawide screen; a 4K preview still uses native pixels.
    var dpi = Media.VisualTreeHelper.GetDpi(picture);
    var width = picture.ActualWidth * dpi.DpiScaleX;
    var height = picture.ActualHeight * dpi.DpiScaleY;
    var scale = Math.Min(1, Math.Min(8192 / Math.Max(width, height), Math.Sqrt(8388608 / (width * height))));
    var w = Math.Max(1, (int)Math.Round(width * scale));
    var h = Math.Max(1, (int)Math.Round(height * scale));
    var frame = new RenderTargetBitmap(w, h, w * 96 / picture.ActualWidth, h * 96 / picture.ActualHeight,
      Media.PixelFormats.Pbgra32);
    frame.Render(picture);
    frame.Freeze();
    return frame;
  }

  internal Color? Sample(int x, int y)
  {
    if ((uint)x >= _frame.PixelWidth || (uint)y >= _frame.PixelHeight) return null;
    _frame.CopyPixels(new Wpf.Int32Rect(x, y, 1, 1), _pixel, 4, 0);
    // Pbgra32 already represents the visible RGB over the black preview mat.
    return _pixel[3] == 0 ? null : Color.FromArgb(_pixel[2], _pixel[1], _pixel[0]);
  }

  private void Aim(int x, int y, bool keyboard)
  {
    if (x == _x && y == _y && _keyboard == keyboard) return;
    _x = x;
    _y = y;
    _keyboard = keyboard;
    _color = Sample(x, y);
    Cursor = _color.HasValue ? Input.Cursors.Cross : Input.Cursors.No;
    InvalidateVisual();
  }

  internal void AimAt(Wpf.Point point)
  {
    if (ActualWidth <= 0 || ActualHeight <= 0) return;
    Aim((int)Math.Floor(point.X * _frame.PixelWidth / ActualWidth),
      (int)Math.Floor(point.Y * _frame.PixelHeight / ActualHeight), false);
  }

  internal void Cancel() => _finish(null);

  internal bool HandleKey(Keys key)
  {
    if (key == Keys.Escape) { _finish(null); return true; }
    if (key is Keys.Enter or Keys.Space)
    {
      if (_color.HasValue) _finish(_color);
      else Aim(_frame.PixelWidth / 2, _frame.PixelHeight / 2, true);
      return true;
    }
    int step = (key & Keys.Shift) != 0 ? 10 : 1;
    int x = _x >= 0 ? _x : _frame.PixelWidth / 2;
    int y = _y >= 0 ? _y : _frame.PixelHeight / 2;
    switch (key & ~Keys.Shift)
    {
      case Keys.Left: x -= step; break;
      case Keys.Right: x += step; break;
      case Keys.Up: y -= step; break;
      case Keys.Down: y += step; break;
      default: return false;
    }
    Aim(Math.Clamp(x, 0, _frame.PixelWidth - 1), Math.Clamp(y, 0, _frame.PixelHeight - 1), true);
    return true;
  }

  protected override void OnMouseMove(Input.MouseEventArgs e)
  {
    AimAt(e.GetPosition(this));
    e.Handled = true;
  }

  protected override void OnMouseLeave(Input.MouseEventArgs e)
  {
    if (!_keyboard) Aim(-1, -1, false);
  }

  protected override void OnMouseDown(Input.MouseButtonEventArgs e)
  {
    e.Handled = true;
    if (e.ChangedButton == Input.MouseButton.Right) { _finish(null); return; }
    if (e.ChangedButton != Input.MouseButton.Left) return;
    AimAt(e.GetPosition(this));
    if (_color.HasValue) _dragging = CaptureMouse();
  }

  protected override void OnMouseUp(Input.MouseButtonEventArgs e)
  {
    e.Handled = true;
    if (e.ChangedButton != Input.MouseButton.Left || !_dragging || !IsMouseCaptured) return;
    _dragging = false;
    AimAt(e.GetPosition(this));
    var color = _color;
    ReleaseMouseCapture();
    _finish(color);
  }

  protected override void OnLostMouseCapture(Input.MouseEventArgs e)
  {
    base.OnLostMouseCapture(e);
    if (!_dragging) return;
    _dragging = false;
    Cancel();
  }

  protected override void OnRender(Media.DrawingContext dc)
  {
    var bounds = new Wpf.Rect(RenderSize);
    if (bounds.Width < 1 || bounds.Height < 1) return;
    dc.DrawRectangle(Media.Brushes.Black, null, bounds);
    dc.DrawImage(_frame, bounds);
    double dpi = Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;
    if (_color is not Color color)
    {
      if (bounds.Width < 125 || bounds.Height < 36) return;
      var hint = new Media.FormattedText(bounds.Width < 190 ? "点选 · Esc 取消" : "点击画面取色  ·  Esc 取消",
        CultureInfo.CurrentUICulture, Wpf.FlowDirection.LeftToRight, Body, 12, Media.Brushes.White, dpi);
      var box = new Wpf.Rect((bounds.Width - hint.Width - 24) / 2, bounds.Height - 36, hint.Width + 24, 26);
      dc.DrawRoundedRectangle(Plate, Edge, box, 13, 13);
      dc.DrawText(hint, new Wpf.Point(box.Left + 12, box.Top + (box.Height - hint.Height) / 2));
      return;
    }
    double x = (_x + .5) * bounds.Width / _frame.PixelWidth;
    double y = (_y + .5) * bounds.Height / _frame.PixelHeight;
    dc.DrawEllipse(null, Dark, new Wpf.Point(x, y), 6, 6);
    dc.DrawEllipse(null, Light, new Wpf.Point(x, y), 6, 6);
    // Keep the target and its immediate neighbours clear, including at edges.
    bool magnify = bounds.Width >= 150 && bounds.Height >= 140;
    double w = magnify ? 134 : 90, h = magnify ? 52 : 28;
    if (bounds.Width < w + 4 || bounds.Height < h + 4) return;
    double left = Math.Clamp(x - w / 2, 2, bounds.Width - w - 2);
    double top = y >= h + 18 ? y - h - 16 : y + 16;
    if (top + h + 2 > bounds.Height)
    {
      top = Math.Clamp(y - h / 2, 2, bounds.Height - h - 2);
      left = x + w + 18 <= bounds.Width ? x + 16 : Math.Max(2, x - w - 16);
    }
    dc.DrawRoundedRectangle(Plate, Edge, new Wpf.Rect(left, top, w, h), h / 2, h / 2);
    if (magnify)
    {
      var center = new Wpf.Point(left + h / 2, top + h / 2);
      const double zoom = 5;
      var lens = new Media.EllipseGeometry(center, 21, 21);
      dc.PushClip(lens);
      dc.DrawImage(_frame, new Wpf.Rect(center.X - (_x + .5) * zoom, center.Y - (_y + .5) * zoom,
        _frame.PixelWidth * zoom, _frame.PixelHeight * zoom));
      dc.Pop();
      dc.DrawGeometry(null, Edge, lens);
      var pixel = new Wpf.Rect(center.X - zoom / 2, center.Y - zoom / 2, zoom, zoom);
      dc.DrawRectangle(null, Dark, pixel);
      dc.DrawRectangle(null, Light, pixel);
    }
    var swatch = new Media.SolidColorBrush(Media.Color.FromRgb(color.R, color.G, color.B));
    var text = new Media.FormattedText($"#{color.R:X2}{color.G:X2}{color.B:X2}", CultureInfo.InvariantCulture,
      Wpf.FlowDirection.LeftToRight, Code, 13.5, Media.Brushes.White, dpi);
    double mid = top + h / 2;
    dc.DrawEllipse(swatch, Edge, new Wpf.Point(left + w - 76, mid), 6, 6);
    dc.DrawText(text, new Wpf.Point(left + w - 64, mid - text.Height / 2));
  }
}
