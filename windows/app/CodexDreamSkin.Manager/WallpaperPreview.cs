using System.Windows.Forms.Integration;
using System.Windows.Media.Imaging;
using Wpf = System.Windows;
using WpfControls = System.Windows.Controls;
using WpfInput = System.Windows.Input;
using WpfMedia = System.Windows.Media;

namespace CodexDreamSkin.Manager;

// The empty state needs only text. Create the WPF compositor and media controls
// on the first real image, video, or scene cover.
internal sealed class WallpaperPreview : Panel
{
  private WallpaperMediaView? _media;
  private string _message = "请选择壁纸";
  private WallpaperFraming _framing = WallpaperFraming.Default;
  private bool _editing;
  private bool _paused;
  private readonly System.Windows.Forms.Timer _releaseTimer = new() { Interval = 500 };
  private string? _videoPath;
  private TimeSpan _videoPosition;
  private Size _suspendedSize;
  private Action? _restoreImage;
  private Action? _releaseImage;

  public WallpaperPreview()
  {
    AccessibleName = "壁纸预览与裁切画布";
    DoubleBuffered = true;
    ResizeRedraw = true;
    _releaseTimer.Tick += (_, _) => ReleasePausedMedia();
  }

  public bool HasMedia => _media?.HasMedia == true || !_suspendedSize.IsEmpty;
  public Size SourceSize => _media is { HasMedia: true } view ? view.SourceSize : _suspendedSize;
  public event Action? MediaChanged;
  public event Action<WallpaperFraming>? FramingDragged;

  private WallpaperMediaView Media()
  {
    if (_media is not null) return _media;
    var view = new WallpaperMediaView { Dock = DockStyle.Fill, BackColor = BackColor };
    _media = view;
    view.MediaChanged += () => { if (view.HasMedia) _suspendedSize = Size.Empty; MediaChanged?.Invoke(); };
    view.FramingDragged += value => FramingDragged?.Invoke(value);
    if (_paused) view.PauseVideo();
    view.SetFraming(_framing, _editing);
    Controls.Add(view);
    return view;
  }

  public void SetFraming(WallpaperFraming value, bool editing)
  {
    _framing = value;
    _editing = editing;
    _media?.SetFraming(value, editing);
  }

  public void ShowStatus(string message, BitmapSource? placeholder = null, Action? restore = null, Action? release = null, bool preserveSize = false)
  {
    _releaseTimer.Stop();
    _videoPath = null;
    _videoPosition = TimeSpan.Zero;
    _restoreImage = restore;
    _releaseImage = release;
    if (!preserveSize) _suspendedSize = Size.Empty;
    _message = message;
    if (_paused && _media is null && restore is not null)
    {
      release?.Invoke();
      Invalidate();
      return;
    }
    if (_media is not null || placeholder is not null)
      Media().ShowStatus(message, placeholder);
    else Invalidate();
    if (_paused && _media is not null && restore is not null) _releaseTimer.Start();
  }

  public void ShowImage(BitmapSource source, Action? restore = null, Action? release = null)
  {
    _releaseTimer.Stop();
    _videoPath = null;
    _videoPosition = TimeSpan.Zero;
    _restoreImage = restore;
    _releaseImage = release;
    _suspendedSize = Size.Empty;
    if (_paused && _media is null && restore is not null)
    {
      _suspendedSize = new Size(source.PixelWidth, source.PixelHeight);
      release?.Invoke();
      Invalidate();
      return;
    }
    Media().ShowImage(source);
    if (_paused && restore is not null) _releaseTimer.Start();
  }

  public void ShowVideo(string path)
  {
    _releaseTimer.Stop();
    _videoPath = path;
    _restoreImage = null;
    _releaseImage = null;
    _videoPosition = TimeSpan.Zero;
    _suspendedSize = Size.Empty;
    if (_paused)
    {
      if (_media is not null) { Controls.Remove(_media); _media.Dispose(); _media = null; }
      _message = "正在加载视频…";
      Invalidate();
      return;
    }
    Media().ShowVideo(path);
  }

  public void PauseVideo()
  {
    _paused = true;
    _media?.PauseVideo();
    if ((_videoPath is not null || _restoreImage is not null) && _media is not null) _releaseTimer.Start();
  }

  public void ResumeVideo()
  {
    _releaseTimer.Stop();
    _paused = false;
    if (_media is null && _videoPath is { } path)
    {
      var position = _videoPosition;
      Media().ShowVideo(path, position);
    }
    else if (_media is null && _restoreImage is { } restore)
    {
      _restoreImage = null;
      restore();
    }
    else _media?.ResumeVideo();
  }

  private void ReleasePausedMedia()
  {
    _releaseTimer.Stop();
    if (!_paused || (_videoPath is null && _restoreImage is null) || _media is not { } view) return;
    if (view.HasMedia)
    {
      if (_videoPath is not null) _videoPosition = view.VideoPosition;
      _suspendedSize = view.SourceSize;
    }
    Controls.Remove(view);
    _media = null;
    view.Dispose();
    _releaseImage?.Invoke();
    _message = _videoPath is null ? "正在加载预览…" : "正在加载视频…";
    Invalidate();
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _releaseTimer.Dispose();
    base.Dispose(disposing);
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    if (_media is not null || Width < 2 || Height < 2) return;
    var bounds = ClientRectangle;
    var diameter = Math.Min(Math.Min(Width, Height), LogicalToDeviceUnits(24));
    using var outline = ActionButton.Round(bounds, diameter);
    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    e.Graphics.FillPath(Brushes.Black, outline);
    bounds.Inflate(-LogicalToDeviceUnits(12), 0);
    if (bounds.Width > 0)
      TextRenderer.DrawText(e.Graphics, _message, Font, bounds, Color.Gainsboro,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
  }
}

internal sealed class WallpaperMediaView : ElementHost
{
  private readonly WpfControls.Grid _surface = new() { Background = WpfMedia.Brushes.Black, ClipToBounds = true };
  private readonly WpfControls.Canvas _canvas = new() { ClipToBounds = true };
  private readonly WpfMedia.TranslateTransform _mediaOffset = new();
  private readonly WpfMedia.RectangleGeometry _clip = new();
  private readonly WpfControls.Image _image = new() { Stretch = WpfMedia.Stretch.Fill };
  private readonly WpfControls.Image _placeholder = new()
  {
    Stretch = WpfMedia.Stretch.Uniform,
    Opacity = 0.42,
  };
  private readonly WpfControls.TextBlock _status = new()
  {
    FontFamily = new WpfMedia.FontFamily(StudioTypography.Body.Name),
    Foreground = WpfMedia.Brushes.Gainsboro,
    HorizontalAlignment = Wpf.HorizontalAlignment.Center,
    VerticalAlignment = Wpf.VerticalAlignment.Center,
    TextWrapping = Wpf.TextWrapping.Wrap,
    TextAlignment = Wpf.TextAlignment.Center,
    Margin = new Wpf.Thickness(12),
  };
  private WpfControls.MediaElement? _video;
  private MediaFoundationPreview? _systemDecoder;
  private CancellationTokenSource? _videoLoad;
  private bool _videoPaused;
  private SizeF _mediaSize;
  private WallpaperFraming _framing = WallpaperFraming.Default;
  private bool _editing;
  private (Wpf.Point Start, double X, double Y, double OverflowX, double OverflowY)? _drag;

  public WallpaperMediaView()
  {
    AccessibleName = "壁纸预览与裁切画布";
    _image.RenderTransform = _mediaOffset;
    _canvas.Children.Add(_image);
    _surface.Children.Add(_canvas);
    _surface.Children.Add(_placeholder);
    _surface.Children.Add(_status);
    _surface.Clip = _clip;
    _surface.SizeChanged += (_, _) =>
    {
      UpdateClip();
      LayoutMedia();
    };
    _surface.MouseLeftButtonDown += BeginDrag;
    _surface.MouseMove += MoveDrag;
    _surface.MouseLeftButtonUp += (_, _) => EndDrag();
    _surface.LostMouseCapture += (_, _) => _drag = null;
    Child = _surface;
    ShowStatus("请选择壁纸");
  }

  public bool HasMedia => !_mediaSize.IsEmpty;
  public Size SourceSize => Size.Round(_mediaSize);
  public TimeSpan VideoPosition => _systemDecoder?.Position ?? _video?.Position ?? TimeSpan.Zero;
  public event Action? MediaChanged;
  public event Action<WallpaperFraming>? FramingDragged;

  public void SetFraming(WallpaperFraming value, bool editing)
  {
    _framing = value;
    if (_editing != editing)
    {
      _editing = editing;
      UpdateClip();
    }
    if (!CanDrag())
    {
      EndDrag();
    }
    UpdateCursor();
    LayoutMedia();
  }

  private void UpdateClip()
  {
    var radius = _editing ? 0 : 12;
    _clip.Rect = new Wpf.Rect(0, 0, _surface.ActualWidth, _surface.ActualHeight);
    _clip.RadiusX = _clip.RadiusY = radius;
  }

  public void ShowStatus(string message, BitmapSource? placeholder = null)
  {
    StopVideo();
    _image.Source = null;
    _image.Visibility = Wpf.Visibility.Collapsed;
    _placeholder.Source = placeholder;
    _status.Text = message;
    _status.Visibility = Wpf.Visibility.Visible;
    SetMediaSize(SizeF.Empty);
  }

  public void ShowImage(BitmapSource source)
  {
    StopVideo();
    _placeholder.Source = null;
    _image.Source = source;
    _image.Visibility = Wpf.Visibility.Visible;
    _status.Visibility = Wpf.Visibility.Collapsed;
    SetMediaSize(new SizeF(source.PixelWidth, source.PixelHeight));
  }

  public void ShowVideo(string path, TimeSpan? resumePosition = null)
  {
    var uri = new Uri(path, UriKind.Absolute);
    ShowStatus("正在加载视频…");
    var video = new WpfControls.MediaElement
    {
      RenderTransform = _mediaOffset,
      LoadedBehavior = WpfControls.MediaState.Manual,
      UnloadedBehavior = WpfControls.MediaState.Stop,
      Stretch = WpfMedia.Stretch.Fill,
      Volume = 0,
      Width = 0,
      Height = 0,
    };
    _video = video;
    _canvas.Children.Add(video);
    video.MediaOpened += (_, _) =>
    {
      if (ReferenceEquals(_video, video) && video.NaturalVideoWidth > 0 && video.NaturalVideoHeight > 0)
      {
        if (resumePosition is { } position && position > TimeSpan.Zero)
        {
          try { video.Position = position; }
          catch (InvalidOperationException) { }
        }
        _status.Visibility = Wpf.Visibility.Collapsed;
        SetMediaSize(new SizeF(video.NaturalVideoWidth, video.NaturalVideoHeight));
      }
      else if (ReferenceEquals(_video, video))
      {
        ShowStatus("视频预览没有可用的画面");
      }
    };
    video.MediaEnded += (_, _) =>
    {
      if (ReferenceEquals(_video, video))
      {
        // Some local MP4s open with dimensions but immediately end at zero,
        // with no seekable timeline for MediaElement to replay.
        if (Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
            video.Position == TimeSpan.Zero && (!video.NaturalDuration.HasTimeSpan || video.NaturalDuration.TimeSpan == TimeSpan.Zero))
        {
          _ = ShowSystemVideoAsync(path, resumePosition ?? TimeSpan.Zero);
          return;
        }
        video.Position = TimeSpan.Zero;
        if (!_videoPaused) video.Play();
      }
    };
    video.MediaFailed += (_, _) =>
    {
      if (ReferenceEquals(_video, video))
      {
        if (Path.GetExtension(path).Equals(".webm", StringComparison.OrdinalIgnoreCase))
          _ = ShowSystemVideoAsync(path, resumePosition ?? TimeSpan.Zero);
        else
          ShowStatus("当前系统无法解码此视频");
      }
    };
    video.Source = uri;
    if (_videoPaused) video.Pause(); else video.Play();
  }

  private async Task ShowSystemVideoAsync(string path, TimeSpan resumePosition)
  {
    ShowStatus("正在使用系统解码器加载视频…");
    using var load = new CancellationTokenSource();
    var token = load.Token;
    var decoder = new MediaFoundationPreview();
    _videoLoad = load;
    _systemDecoder = decoder;
    decoder.Pause(_videoPaused);
    var dispatcher = _surface.Dispatcher;
    try
    {
      await Task.Run(() => decoder.Play(path, frame =>
        dispatcher.Invoke(() =>
        {
          if (token.IsCancellationRequested || _videoPaused) return;
          _image.Source = frame;
          _image.Visibility = Wpf.Visibility.Visible;
          _status.Visibility = Wpf.Visibility.Collapsed;
          var size = new SizeF(frame.PixelWidth, frame.PixelHeight);
          if (size != _mediaSize) SetMediaSize(size);
        }, System.Windows.Threading.DispatcherPriority.Render, token), token, resumePosition), token);
    }
    catch (Exception) when (token.IsCancellationRequested) { }
    catch (System.Runtime.InteropServices.COMException error) when ((uint)error.HResult == 0xC00D5212)
    {
      if (ReferenceEquals(_videoLoad, load))
        ShowStatus("系统缺少 WebM 解码器。请在 Microsoft Store 检查 VP9 视频扩展。");
    }
    catch (Exception)
    {
      if (ReferenceEquals(_videoLoad, load)) ShowStatus("当前系统无法解码此视频");
    }
    finally
    {
      if (ReferenceEquals(_videoLoad, load)) { _videoLoad = null; _systemDecoder = null; }
    }
  }

  public void PauseVideo()
  {
    _videoPaused = true;
    _systemDecoder?.Pause(true);
    _video?.Pause();
  }

  public void ResumeVideo()
  {
    _videoPaused = false;
    _systemDecoder?.Pause(false);
    _video?.Play();
  }

  public static BitmapSource DecodeImage(string path)
  {
    using var stream = File.OpenRead(path);
    if (stream.Length is <= 0 or > 10 * 1024 * 1024)
    {
      throw new InvalidDataException("壁纸图片必须在 10 MiB 以内。");
    }
    return DecodeImage(stream);
  }

  public static BitmapSource DecodeSceneFrame(Bitmap frame)
  {
    using var stream = new MemoryStream();
    frame.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
    stream.Position = 0;
    return DecodeImage(stream);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      StopVideo();
    }
    base.Dispose(disposing);
  }

  private static BitmapSource DecodeImage(Stream stream)
  {
    var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
    if (image.PixelWidth > 16384 || image.PixelHeight > 16384 ||
        (long)image.PixelWidth * image.PixelHeight > 50_000_000)
    {
      throw new InvalidDataException("壁纸图片超过像素上限。");
    }
    var orientation = (image.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}");
    var transform = orientation switch
    {
      (ushort)2 => new WpfMedia.Matrix(-1, 0, 0, 1, 0, 0),
      (ushort)3 => new WpfMedia.Matrix(-1, 0, 0, -1, 0, 0),
      (ushort)4 => new WpfMedia.Matrix(1, 0, 0, -1, 0, 0),
      (ushort)5 => new WpfMedia.Matrix(0, 1, 1, 0, 0, 0),
      (ushort)6 => new WpfMedia.Matrix(0, 1, -1, 0, 0, 0),
      (ushort)7 => new WpfMedia.Matrix(0, -1, -1, 0, 0, 0),
      (ushort)8 => new WpfMedia.Matrix(0, -1, 1, 0, 0, 0),
      _ => WpfMedia.Matrix.Identity,
    };
    BitmapSource source = transform.IsIdentity
      ? image
      : new TransformedBitmap(image, new WpfMedia.MatrixTransform(transform));
    source.Freeze();
    return source;
  }

  private void StopVideo()
  {
    _videoLoad?.Cancel();
    _videoLoad = null;
    _systemDecoder = null;
    if (_video is { } video)
    {
      _video = null;
      video.Close();
      _canvas.Children.Remove(video);
    }
  }

  private void SetMediaSize(SizeF size)
  {
    EndDrag();
    _mediaSize = size;
    UpdateCursor();
    LayoutMedia();
    MediaChanged?.Invoke();
  }

  private SizeF Viewport() => new((float)_surface.ActualWidth, (float)_surface.ActualHeight);

  private RectangleF MediaBounds(SizeF viewport) => ManagerLayout.PreviewMediaBounds(
    viewport, _mediaSize, !_editing || _framing.Mode == "contain", _framing.Zoom, _framing.X, _framing.Y);

  private void LayoutMedia()
  {
    var media = (Wpf.FrameworkElement?)_video ?? _image;
    var bounds = MediaBounds(Viewport());
    if (media.Width != bounds.Width) media.Width = bounds.Width;
    if (media.Height != bounds.Height) media.Height = bounds.Height;
    // Pan the existing frame without arranging the canvas on each pointer move.
    _mediaOffset.X = bounds.Left;
    _mediaOffset.Y = bounds.Top;
  }

  private bool CanDrag() => _editing && HasMedia && _framing.Mode == "cover";

  private void UpdateCursor() => _surface.Cursor = CanDrag() ? WpfInput.Cursors.SizeAll : WpfInput.Cursors.Arrow;

  private void BeginDrag(object sender, WpfInput.MouseButtonEventArgs args)
  {
    if (!CanDrag())
    {
      return;
    }
    var viewport = Viewport();
    var bounds = MediaBounds(viewport);
    if (_surface.CaptureMouse())
    {
      _drag = (args.GetPosition(_surface), _framing.X, _framing.Y,
        bounds.Width - viewport.Width, bounds.Height - viewport.Height);
      args.Handled = true;
    }
  }

  private void MoveDrag(object sender, WpfInput.MouseEventArgs args)
  {
    if (_drag is not { } drag)
    {
      return;
    }
    var offset = args.GetPosition(_surface) - drag.Start;
    var framing = _framing with
    {
      X = ManagerLayout.DragPreviewPosition(drag.X, offset.X, drag.OverflowX),
      Y = ManagerLayout.DragPreviewPosition(drag.Y, offset.Y, drag.OverflowY),
    };
    if (framing != _framing) FramingDragged?.Invoke(framing);
  }

  private void EndDrag()
  {
    if (_drag is null)
    {
      return;
    }
    _drag = null;
    _surface.ReleaseMouseCapture();
  }
}
