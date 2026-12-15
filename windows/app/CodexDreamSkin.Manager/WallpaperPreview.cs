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
  private WallpaperMediaView? _media, _idleHost;
  private string _message = "请选择壁纸";
  private WallpaperFraming _framing = WallpaperFraming.Default;
  private bool _comparing;
  private bool _editing;
  private bool _compose;
  private PreviewEffects _effects = PreviewEffects.Default;
  private bool _guides, _square;
  private bool _paused, _holdVideo;
  private readonly System.Windows.Forms.Timer _releaseTimer = new() { Interval = 500 };
  private string? _videoPath, _originalVideo, _proxyVideo;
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
  internal BitmapSource? NavigatorSource => _media?.NavigatorSource;
  internal bool Mirrored => _effects.Flip;
  internal bool PickingColor => _media?.PickingColor == true;
  internal bool BeginColorPick(Action<Color?> finish) => !_paused && _media?.BeginColorPick(finish) == true;
  internal void CancelColorPick() => _media?.CancelColorPick();
  internal bool HandlePickKey(Keys key) => _media?.HandlePickKey(key) == true;
  internal void TransitionSize(bool expanding) => _media?.TransitionSize(expanding);
  public Size SourceSize => _media is { HasMedia: true } view ? view.SourceSize : _suspendedSize;
  public event Action? MediaChanged;
  public event Action<WallpaperFraming>? FramingDragged;

  private WallpaperMediaView Media()
  {
    if (_media is not null) return _media;
    var view = _idleHost;
    _idleHost = null;
    if (view is null)
    {
      view = new WallpaperMediaView { Dock = DockStyle.Fill, BackColor = BackColor };
      view.MediaChanged += () =>
      {
        if (!ReferenceEquals(view, _media)) return;
        if (view.HasMedia) _suspendedSize = Size.Empty;
        MediaChanged?.Invoke();
      };
      view.FramingDragged += value => FramingDragged?.Invoke(value);
      Controls.Add(view);
    }
    _media = view;
    view.BackColor = BackColor;
    view.Dock = DockStyle.Fill;
    if (_paused || _holdVideo) view.PauseVideo();
    else view.ResumeVideo();
    view.UseSquareCorners(_square);
    ApplyView();
    view.Visible = true;
    return view;
  }

  // Comparison is a transient render state. Keep the draft, decoder, current
  // playback time and any changes arriving during the gesture intact.
  internal void CompareOriginal(bool pressed)
  {
    if (_comparing == pressed) return;
    _comparing = pressed;
    ApplyView();
  }

  private void ApplyView()
  {
    if (_media is not { } view) return;
    view.SetFraming(_comparing ? WallpaperFraming.Default : _framing, !_comparing && _editing,
      _comparing ? _editing || _compose : _compose);
    view.SetEffects(_comparing ? PreviewEffects.Default : _effects);
    view.SetGuides(!_comparing && _guides);
  }

  internal void UseSquareCorners(bool square)
  {
    _square = square;
    _media?.UseSquareCorners(square);
  }

  public void SetFraming(WallpaperFraming value, bool editing, bool compose = false)
  {
    if (_editing == editing && _framing == value && _compose == compose) return;
    _framing = value;
    _editing = editing;
    _compose = compose;
    if (!_comparing) _media?.SetFraming(value, editing, compose);
  }

  internal void SetEffects(PreviewEffects effects)
  {
    if (effects == _effects) return;
    _effects = effects;
    if (!_comparing) _media?.SetEffects(effects);
  }

  internal void SetGuides(bool enabled)
  {
    if (_guides == enabled) return;
    _guides = enabled;
    if (!_comparing) _media?.SetGuides(enabled);
  }

  public void ShowStatus(string message, BitmapSource? placeholder = null, Action? restore = null, Action? release = null, bool preserveSize = false)
  {
    _releaseTimer.Stop();
    _videoPath = _originalVideo = _proxyVideo = null;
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

  internal void BeginLoad(BitmapSource? poster)
  {
    if (_paused) return;
    _videoPath = _originalVideo = _proxyVideo = null;
    _restoreImage = _releaseImage = null;
    _suspendedSize = Size.Empty;
    _message = "正在加载预览…";
    if (_media is not null || poster is not null) Media().BeginLoad(_message, poster);
    else Invalidate();
  }

  internal bool DeferImage(Action restore)
  {
    if (!_paused) return false;
    if (_media is { } view) ParkHost(view);
    ShowStatus("正在加载预览…", restore: restore);
    return true;
  }

  public void ShowImage(BitmapSource source, Action? restore = null, Action? release = null)
  {
    _releaseTimer.Stop();
    _videoPath = _originalVideo = _proxyVideo = null;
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

  public void ShowVideo(string path, string? proxy = null)
  {
    _releaseTimer.Stop();
    _proxyVideo = proxy;
    _originalVideo = proxy is null ? null : path;
    _videoPath = proxy ?? path;
    _restoreImage = null;
    _releaseImage = null;
    _videoPosition = TimeSpan.Zero;
    _suspendedSize = Size.Empty;
    if (_paused)
    {
      if (_media is not null) ParkHost(_media);
      _message = "正在加载视频…";
      Invalidate();
      return;
    }
    PlayCurrentVideo(TimeSpan.Zero);
  }

  private void PlayCurrentVideo(TimeSpan position)
  {
    if (_videoPath is not { } path) return;
    Media().ShowVideo(path, position, _originalVideo is null ? null : RetryOriginalVideo);
  }

  private void RetryOriginalVideo()
  {
    _proxyVideo = null;
    UseOriginalVideo();
  }

  internal void UseOriginalVideo()
  {
    if (_originalVideo is not { } original) return;
    _videoPosition = _media?.VideoPosition ?? _videoPosition;
    _videoPath = original;
    _originalVideo = null;
    if (!_paused) PlayCurrentVideo(_videoPosition);
  }

  internal void HoldVideo(bool hold)
  {
    if (_holdVideo == hold) return;
    _holdVideo = hold;
    if (hold) _media?.PauseVideo();
    else if (!_paused) _media?.ResumeVideo();
  }

  public void PauseVideo()
  {
    _paused = true;
    _media?.PauseVideo();
    CancelColorPick();
    if ((_videoPath is not null || _restoreImage is not null) && _media is not null) _releaseTimer.Start();
  }

  public void ResumeVideo(bool detailed = false)
  {
    _releaseTimer.Stop();
    _paused = false;
    if (_media is null && _videoPath is not null)
    {
      // Returning from a hidden window already requires a decoder restart.
      // Only downgrade there, never interrupt a running video on canvas exit.
      if (!detailed && _proxyVideo is not null && _originalVideo is null)
      {
        _originalVideo = _videoPath;
        _videoPath = _proxyVideo;
      }
      PlayCurrentVideo(_videoPosition);
    }
    else if (_media is null && _restoreImage is { } restore)
    {
      _restoreImage = null;
      restore();
    }
    else if (!_holdVideo) _media?.ResumeVideo();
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
    ParkHost(view);
    _releaseImage?.Invoke();
    _message = _videoPath is null ? "正在加载预览…" : "正在加载视频…";
    Invalidate();
  }

  private void ParkHost(WallpaperMediaView view)
  {
    // Recreating a WinForms/WPF interop host on every restore retains native
    // compositor sections and mutexes. Keep one empty, hidden 1px host for
    // the lifetime of the preview, with no source, effect or active decoder.
    _media = null;
    _idleHost = view;
    view.Visible = false;
    view.ShowStatus(string.Empty);
    view.SetEffects(PreviewEffects.Default);
    view.SetGuides(false);
    view.Dock = DockStyle.None;
    view.SetBounds(0, 0, 1, 1);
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
  private readonly WpfMedia.MatrixTransform _placement = new();
  private readonly WpfControls.Border _gradeLayer = new();
  private readonly WpfMedia.ScaleTransform _effectScale = new();
  private readonly WpfMedia.ScaleTransform _transition = new();
  private PreviewEffects _effects = PreviewEffects.Default;
  private bool _compose;
  private StudioGradeEffect? _grade;
  private readonly WpfControls.Canvas _guidesLayer = new() { IsHitTestVisible = false, Visibility = Wpf.Visibility.Collapsed };
  private System.Windows.Interop.HwndSource? _host;
  private bool _guides;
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
    WpfMedia.RenderOptions.SetBitmapScalingMode(_image, WpfMedia.BitmapScalingMode.HighQuality);
    WpfMedia.RenderOptions.SetBitmapScalingMode(_placeholder, WpfMedia.BitmapScalingMode.HighQuality);
    _image.RenderTransform = _placement;
    _canvas.Children.Add(_image);
    _gradeLayer.Child = _canvas;
    _gradeLayer.RenderTransformOrigin = new Wpf.Point(.5, .5);
    var transforms = new WpfMedia.TransformGroup();
    transforms.Children.Add(_effectScale);
    transforms.Children.Add(_transition);
    _gradeLayer.RenderTransform = transforms;
    _surface.Children.Add(_gradeLayer);
    _surface.Children.Add(_placeholder);
    _surface.Children.Add(_status);
    _surface.Children.Add(_guidesLayer);
    _surface.Loaded += (_, _) =>
    {
      if (_host is not null) return;
      _host = Wpf.PresentationSource.FromVisual(_surface) as System.Windows.Interop.HwndSource;
      _host?.AddHook(HandleWheel);
    };
    _surface.Unloaded += (_, _) => { CancelColorPick(); DetachWindow(); };
    _surface.Clip = _clip;
    _surface.SizeChanged += (_, _) =>
    {
      CancelColorPick();
      UpdateClip();
      if (_guidesLayer.IsVisible) DrawGuides();
      LayoutMedia();
    };
    _surface.MouseLeftButtonDown += BeginDrag;
    _surface.MouseMove += MoveDrag;
    _surface.MouseWheel += ZoomAtPointer;
    _surface.MouseLeftButtonUp += (_, _) => EndDrag();
    _surface.LostMouseCapture += (_, _) => { _drag = null; ShowGuides(); };
    Child = _surface;
    ShowStatus("请选择壁纸");
  }

  public bool HasMedia => !_mediaSize.IsEmpty;
  internal BitmapSource? NavigatorSource => HasMedia && _video is null ? _image.Source as BitmapSource : null;
  public Size SourceSize => Size.Round(_mediaSize);
  public TimeSpan VideoPosition => _systemDecoder?.Position ?? _video?.Position ?? TimeSpan.Zero;
  public event Action? MediaChanged;
  public event Action<WallpaperFraming>? FramingDragged;

  public void SetFraming(WallpaperFraming value, bool editing, bool compose)
  {
    _compose = compose;
    _framing = value;
    if (_editing != editing)
    {
      _editing = editing;
      if (editing) ResetSizeTransition();
      UpdateClip();
      ShowGuides();
    }
    if (!CanDrag())
    {
      EndDrag();
    }
    UpdateCursor();
    LayoutMedia();
  }

  private WallpaperEyedropper? _picker;
  internal bool PickingColor => _picker is not null;
  internal void CancelColorPick() => _picker?.Cancel();
  internal bool HandlePickKey(Keys key) => _picker?.HandleKey(key) == true;

  internal bool BeginColorPick(Action<Color?> finish)
  {
    if (PickingColor || !HasMedia || !_surface.IsVisible || _status.IsVisible) return false;
    EndDrag();
    ResetSizeTransition();
    _gradeLayer.BeginAnimation(Wpf.UIElement.OpacityProperty, null);
    _surface.UpdateLayout();
    if (_gradeLayer.ActualWidth < 1 || _gradeLayer.ActualHeight < 1) return false;
    BitmapSource frame;
    try { frame = WallpaperEyedropper.Snapshot(_gradeLayer); }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException
      or System.Runtime.InteropServices.ExternalException or OutOfMemoryException) { return false; }

    var picker = new WallpaperEyedropper(frame, EndPick);
    _picker = picker;
    SyncPlayback();
    _surface.Children.Add(picker);
    return true;

    void EndPick(Color? selected)
    {
      if (_picker is not { } active) return;
      _picker = null;
      if (active.IsMouseCaptured) active.ReleaseMouseCapture();
      _surface.Children.Remove(active);
      SyncPlayback();
      finish(selected);
    }
  }

  private bool _square;

  internal void UseSquareCorners(bool square)
  {
    if (_square == square) return;
    _square = square;
    UpdateClip();
  }

  private void UpdateClip()
  {
    var radius = _editing || _square ? 0 : 12;
    _clip.Rect = new Wpf.Rect(0, 0, _surface.ActualWidth, _surface.ActualHeight);
    _clip.RadiusX = _clip.RadiusY = radius;
  }

  // Animate only the existing WPF visual once its HWND has the final bounds.
  // No bitmap snapshots or per-frame native layout. The entire picture is
  // visible throughout; input and the framing matrix remain independent.
  internal void TransitionSize(bool expanding)
  {
    if (!_surface.IsVisible || !HasMedia || _editing ||
        !Wpf.SystemParameters.ClientAreaAnimation || SystemInformation.HighContrast) return;
    static WpfMedia.Animation.DoubleAnimation Ease(double from, int ms) => new(from, 1, TimeSpan.FromMilliseconds(ms))
    {
      FillBehavior = WpfMedia.Animation.FillBehavior.Stop,
      DecelerationRatio = .93
    };
    var settle = expanding ? Ease(.978, 142) : null;
    _transition.BeginAnimation(WpfMedia.ScaleTransform.ScaleXProperty, settle);
    _transition.BeginAnimation(WpfMedia.ScaleTransform.ScaleYProperty, settle);
    _gradeLayer.BeginAnimation(Wpf.UIElement.OpacityProperty, Ease(expanding ? .86 : .91, expanding ? 130 : 94));
  }

  private void ResetSizeTransition()
  {
    if (!_transition.HasAnimatedProperties) return;
    _transition.BeginAnimation(WpfMedia.ScaleTransform.ScaleXProperty, null);
    _transition.BeginAnimation(WpfMedia.ScaleTransform.ScaleYProperty, null);
  }

  private long _loadStarted;

  internal void BeginLoad(string message, BitmapSource? poster)
  {
    CancelColorPick();
    StopVideo();
    ResetSizeTransition();
    EndDrag();
    _loadStarted = Environment.TickCount64;
    _mediaSize = SizeF.Empty;
    _image.Source = null;
    _image.Visibility = Wpf.Visibility.Collapsed;
    _placeholder.Source = poster;
    _placeholder.Stretch = WpfMedia.Stretch.Uniform;
    _placeholder.Opacity = poster is null ? 0 : .82;
    _status.Text = message;
    _status.Visibility = poster is null ? Wpf.Visibility.Visible : Wpf.Visibility.Collapsed;
    // Don't relayout the inspector for a transient empty frame.
  }

  private void RevealFrame()
  {
    _placeholder.Source = null;
    _status.Visibility = Wpf.Visibility.Collapsed;
    long started = _loadStarted;
    _loadStarted = 0;
    if (started == 0 || Environment.TickCount64 - started < 65 ||
        !Wpf.SystemParameters.ClientAreaAnimation || SystemInformation.HighContrast) return;
    var reveal = new WpfMedia.Animation.DoubleAnimation(.82, 1, TimeSpan.FromMilliseconds(105))
    {
      FillBehavior = WpfMedia.Animation.FillBehavior.Stop,
      DecelerationRatio = .85,
    };
    _gradeLayer.BeginAnimation(Wpf.UIElement.OpacityProperty, reveal);
  }

  public void ShowStatus(string message, BitmapSource? placeholder = null)
  {
    CancelColorPick();
    _loadStarted = 0;
    _placeholder.Stretch = WpfMedia.Stretch.Uniform;
    _placeholder.Opacity = .42;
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
    _image.Source = source;
    _image.Visibility = Wpf.Visibility.Visible;
    RevealFrame();
    SetMediaSize(new SizeF(source.PixelWidth, source.PixelHeight));
  }

  public void ShowVideo(string path, TimeSpan? resumePosition = null, Action? fallback = null)
  {
    CancelColorPick();
    var uri = new Uri(path, UriKind.Absolute);
    if (_loadStarted == 0) ShowStatus("正在加载视频…");
    else StopVideo();
    var video = new WpfControls.MediaElement
    {
      RenderTransform = _placement,
      LoadedBehavior = WpfControls.MediaState.Manual,
      UnloadedBehavior = WpfControls.MediaState.Close,
      Stretch = WpfMedia.Stretch.Fill,
      Volume = 0,
      Width = 0,
      Height = 0,
    };
    WpfMedia.RenderOptions.SetBitmapScalingMode(video, WpfMedia.BitmapScalingMode.HighQuality);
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
        RevealFrame();
        SetMediaSize(new SizeF(video.NaturalVideoWidth, video.NaturalVideoHeight));
      }
      else if (ReferenceEquals(_video, video))
      {
        if (fallback is not null) fallback();
        else ShowStatus("视频预览没有可用的画面");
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
          if (fallback is not null) fallback();
          else _ = ShowSystemVideoAsync(path, resumePosition ?? TimeSpan.Zero);
          return;
        }
        video.Position = TimeSpan.Zero;
        if (!_videoPaused && !PickingColor) video.Play();
      }
    };
    video.MediaFailed += (_, _) =>
    {
      if (ReferenceEquals(_video, video))
      {
        if (fallback is not null) fallback();
        else if (Path.GetExtension(path).Equals(".webm", StringComparison.OrdinalIgnoreCase))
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
          if (token.IsCancellationRequested || _videoPaused || PickingColor) return;
          _image.Source = frame;
          _image.Visibility = Wpf.Visibility.Visible;
          if (_mediaSize.IsEmpty) RevealFrame();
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
    SyncPlayback();
  }

  public void ResumeVideo()
  {
    _videoPaused = false;
    SyncPlayback();
  }

  private void SyncPlayback()
  {
    bool pause = _videoPaused || PickingColor;
    _systemDecoder?.Pause(pause);
    if (pause) _video?.Pause();
    else _video?.Play();
  }

  public static BitmapSource DecodeImage(string path, int maxEdge = 1920)
  {
    using var stream = File.OpenRead(path);
    if (stream.Length is <= 0 or > 10 * 1024 * 1024)
    {
      throw new InvalidDataException("壁纸图片必须在 10 MiB 以内。");
    }
    return DecodeImage(stream, maxEdge);
  }

  public static BitmapSource DecodeSceneFrame(Bitmap frame)
  {
    var copy = ScenePreviewFrame.CopyStill(frame);
    if (copy is not null) return copy;
    using var stream = new MemoryStream();
    frame.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
    stream.Position = 0;
    return DecodeImage(stream);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      CancelColorPick();
      DetachWindow();
      StopVideo();
      _image.Source = _placeholder.Source = null;
      _canvas.Effect = _gradeLayer.Effect = null;
    }
    base.Dispose(disposing);
  }

  internal static BitmapSource DecodeImage(Stream stream, int maxEdge = 1920)
  {
    // Inspect the header before allocating any large decoded surface. Use WIC's
    // scaled decoder where supported and detach from the file before returning.
    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat,
      BitmapCacheOption.None);
    int width = frame.PixelWidth, height = frame.PixelHeight;
    if (width is <= 0 or > 16384 || height is <= 0 or > 16384 || (long)width * height > 50_000_000)
      throw new InvalidDataException("壁纸图片超过像素上限。");
    var orientation = (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}");
    var image = new BitmapImage();
    stream.Position = 0;
    image.BeginInit();
    image.CacheOption = BitmapCacheOption.OnLoad;
    image.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
    image.StreamSource = stream;
    if (Math.Max(width, height) > maxEdge)
    {
      if (width > height) image.DecodePixelWidth = maxEdge;
      else image.DecodePixelHeight = maxEdge;
    }
    image.EndInit();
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
      // Stop-on-unload can reopen a closed source as WPF removes the
      // element. Detach the URI before removal so no decoder survives a switch.
      video.Close();
      video.Source = null;
      _canvas.Children.Remove(video);
    }
  }

  private void SetMediaSize(SizeF size)
  {
    // Replacing the same composition with a sharper decode should not
    // release capture underneath an ongoing framing gesture.
    if (_drag is not null && (_mediaSize.Width <= 0 || size.Width <= 0 ||
        Math.Abs(_mediaSize.Height / _mediaSize.Width - size.Height / size.Width) > .005f))
      EndDrag();
    _mediaSize = size;
    UpdateCursor();
    LayoutMedia();
    MediaChanged?.Invoke();
  }

  private SizeF Viewport() => new((float)_surface.ActualWidth, (float)_surface.ActualHeight);

  private RectangleF MediaBounds(SizeF viewport) => ManagerLayout.PreviewMediaBounds(
    viewport, _mediaSize, (!_editing && !_compose) || _framing.Mode == "contain", _framing.Zoom, _framing.X, _framing.Y);

  private void LayoutMedia()
  {
    var media = (Wpf.FrameworkElement?)_video ?? _image;
    var viewport = Viewport();
    var fit = ManagerLayout.PreviewMediaBounds(viewport, _mediaSize, true, 1, .5, .5);
    if (media.Width != fit.Width) media.Width = fit.Width;
    if (media.Height != fit.Height) media.Height = fit.Height;
    if (fit.Width <= 0 || fit.Height <= 0) return;
    // Only a render transform changes while zooming or panning. This keeps
    // layout, decoding, and Media Foundation out of pointer move events.
    var bounds = MediaBounds(viewport);
    var matrix = new WpfMedia.Matrix(bounds.Width / fit.Width, 0, 0, bounds.Height / fit.Height, bounds.Left, bounds.Top);
    if (_placement.Matrix != matrix) _placement.Matrix = matrix;
  }

  internal void SetEffects(PreviewEffects effects)
  {
    if (_effects == effects) return;
    _effects = effects;
    double scale = 1 + effects.Blur / 200d;
    _effectScale.ScaleX = effects.Flip ? -scale : scale;
    _effectScale.ScaleY = scale;
    if (effects.Blur == 0) _gradeLayer.Effect = null;
    else
    {
      var blur = _gradeLayer.Effect as WpfMedia.Effects.BlurEffect ?? new WpfMedia.Effects.BlurEffect();
      blur.Radius = Math.Clamp(effects.Blur * 1.6, 0, 40);
      _gradeLayer.Effect = blur;
    }
    if (effects.HasGrade && StudioGradeEffect.Supported)
    {
      _grade ??= new StudioGradeEffect();
      _grade.Set(effects);
      _canvas.Effect = _grade;
    }
    else
    {
      _canvas.Effect = null;
      _grade = null;
    }
  }

  internal void SetGuides(bool enabled)
  {
    _guides = enabled;
    ShowGuides();
  }

  private void ShowGuides()
  {
    bool visible = _editing && (_guides || _drag.HasValue);
    _guidesLayer.Visibility = visible ? Wpf.Visibility.Visible : Wpf.Visibility.Collapsed;
    if (visible) DrawGuides();
  }

  private void DrawGuides()
  {
    var width = _surface.ActualWidth;
    var height = _surface.ActualHeight;
    if (width <= 0 || height <= 0) return;
    if (_guidesLayer.Children.Count == 0)
    {
      for (int i = 0; i < 8; i++)
        _guidesLayer.Children.Add(new System.Windows.Shapes.Line
        {
          StrokeThickness = i % 2 == 0 ? 1.8 : .85,
          Stroke = i % 2 == 0 ? WpfMedia.Brushes.Black : WpfMedia.Brushes.White,
          Opacity = i % 2 == 0 ? .29 : .86,
        });
    }
    for (int i = 0; i < _guidesLayer.Children.Count; i++)
    {
      var line = (System.Windows.Shapes.Line)_guidesLayer.Children[i];
      double t = (i % 4 / 2 + 1) / 3d;
      if (i < 4) { line.X1 = line.X2 = width * t; line.Y1 = 0; line.Y2 = height; }
      else { line.Y1 = line.Y2 = height * t; line.X1 = 0; line.X2 = width; }
    }
  }

  private void DetachWindow()
  {
    if (_host is { IsDisposed: false }) _host.RemoveHook(HandleWheel);
    _host = null;
  }

  // Wheel messages may reach the child HWND without a WPF focus target,
  // particularly when the previous action was on the WinForms zoom slider.
  private nint HandleWheel(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
  {
    if (message == 0x020A && CanDrag() && _surface.IsLoaded)
    {
      var screen = new Wpf.Point(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
      var where = _surface.PointFromScreen(screen);
      if (where.X >= 0 && where.X <= _surface.ActualWidth && where.Y >= 0 && where.Y <= _surface.ActualHeight)
      {
        handled = true;
        Zoom(where, unchecked((short)((long)wParam >> 16)));
      }
    }
    return 0;
  }

  private void ZoomAtPointer(object sender, WpfInput.MouseWheelEventArgs args)
  {
    if (!CanDrag() || args.Handled) return;
    args.Handled = true;
    Zoom(args.GetPosition(_surface), args.Delta);
  }

  private void Zoom(Wpf.Point point, int delta)
  {
    double zoom = Math.Round(Math.Clamp(_framing.Zoom + delta / 2400d, 1, 3), 3);
    if (zoom == _framing.Zoom) return;
    EndDrag();
    var viewport = Viewport();
    var bounds = MediaBounds(viewport);
    var next = ManagerLayout.ZoomAt(viewport, bounds, new PointF((float)point.X, (float)point.Y),
      _framing, zoom, _effects.Flip);
    FramingDragged?.Invoke(next);
  }

  private bool CanDrag() => !PickingColor && _editing && HasMedia && _framing.Mode == "cover";

  private void UpdateCursor() => _surface.Cursor = CanDrag() ? WpfInput.Cursors.SizeAll : WpfInput.Cursors.Arrow;

  private void BeginDrag(object sender, WpfInput.MouseButtonEventArgs args)
  {
    if (!CanDrag())
    {
      return;
    }
    if (args.ClickCount == 2)
    {
      EndDrag();
      FramingDragged?.Invoke(WallpaperFraming.Default);
      args.Handled = true;
      return;
    }
    var viewport = Viewport();
    var bounds = MediaBounds(viewport);
    if (_surface.CaptureMouse())
    {
      _drag = (args.GetPosition(_surface), _framing.X, _framing.Y,
        bounds.Width - viewport.Width, bounds.Height - viewport.Height);
      ShowGuides();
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
      X = ManagerLayout.DragPreviewPosition(drag.X, _effects.Flip ? -offset.X : offset.X, drag.OverflowX),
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
    ShowGuides();
  }
}
