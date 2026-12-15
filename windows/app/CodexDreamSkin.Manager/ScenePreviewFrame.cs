using System.Buffers.Binary;
using System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace CodexDreamSkin.Manager;

// Owned by one producer until the UI has consumed the frame. Keep a single
// encoded buffer and a single pixel buffer for the entire preview session.
internal sealed class ScenePreviewFrame
{
  private const int MaxCompressed = 1_500_000;
  private readonly byte[] _prefix = new byte[4];
  private byte[] _encoded = [];
  private readonly byte[] _pixels;
  private readonly int _width, _height;
  private int _jpegLength;

  internal ScenePreviewFrame(int width, int height)
  {
    if (width is < 2 or > 1280 || height is < 2 or > 1280 || width * height > 1280 * 720)
      throw new InvalidDataException("场景预览的尺寸无效。");
    _width = width;
    _height = height;
    _pixels = new byte[width * height * 4];
  }

  internal async Task ReadAsync(Stream source, CancellationToken token)
  {
    _jpegLength = 0;
    await source.ReadExactlyAsync(_prefix, token).ConfigureAwait(false);
    int size = BinaryPrimitives.ReadInt32LittleEndian(_prefix);
    if (size is < 16 or > MaxCompressed) throw new InvalidDataException("场景帧大小无效。");
    // Inspector JPEGs are usually tens of KiB. Grow by size class only after
    // validating the prefix, retaining one buffer across subsequent frames.
    if (size > _encoded.Length)
    {
      int capacity = Math.Max(64 * 1024, _encoded.Length);
      while (capacity < size) capacity = Math.Min(MaxCompressed, capacity * 2);
      _encoded = new byte[capacity];
    }
    await source.ReadExactlyAsync(_encoded.AsMemory(0, size), token).ConfigureAwait(false);
    if (_encoded[0] != 0xff || _encoded[1] != 0xd8 || _encoded[size - 2] != 0xff || _encoded[size - 1] != 0xd9)
      throw new InvalidDataException("场景帧格式无效。");
    using var data = new MemoryStream(_encoded, 0, size, writable: false);
    var codec = new JpegBitmapDecoder(data, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
    var frame = codec.Frames[0];
    if (frame.PixelWidth != _width || frame.PixelHeight != _height || codec.Frames.Count != 1)
      throw new InvalidDataException("场景帧与请求的尺寸不符。");
    var converted = new FormatConvertedBitmap(frame, WpfMedia.PixelFormats.Bgr32, null, 0);
    converted.CopyPixels(_pixels, 4 * _width, 0);
    _jpegLength = size;
  }

  internal static BitmapSource? CopyStill(Bitmap frame)
  {
    // Captured scene frames normally arrive already in a WIC-compatible
    // format. Avoid encoding a full PNG just to decode it immediately again.
    // Keep the existing path for oversized, unusual or metadata-bearing images.
    WpfMedia.PixelFormat? format = frame.PixelFormat switch
    {
      System.Drawing.Imaging.PixelFormat.Format24bppRgb => WpfMedia.PixelFormats.Bgr24,
      System.Drawing.Imaging.PixelFormat.Format32bppRgb => WpfMedia.PixelFormats.Bgr32,
      System.Drawing.Imaging.PixelFormat.Format32bppArgb => WpfMedia.PixelFormats.Bgra32,
      System.Drawing.Imaging.PixelFormat.Format32bppPArgb => WpfMedia.PixelFormats.Pbgra32,
      _ => null,
    };
    if (format is null || frame.Width > 1920 || frame.Height > 1920) return null;
    float dpiX = frame.HorizontalResolution, dpiY = frame.VerticalResolution;
    if (float.IsFinite(dpiX) && dpiX > 0 && float.IsFinite(dpiY) && dpiY > 0 &&
        frame.PropertyIdList.Length == 0)
    {
      var bounds = new Rectangle(0, 0, frame.Width, frame.Height);
      var data = frame.LockBits(bounds, System.Drawing.Imaging.ImageLockMode.ReadOnly, frame.PixelFormat);
      try
      {
        if (data.Stride > 0)
        {
          var source = BitmapSource.Create(frame.Width, frame.Height, dpiX, dpiY, format.Value, null,
            data.Scan0, checked(data.Stride * frame.Height), data.Stride);
          source.Freeze();
          return source;
        }
      }
      finally { frame.UnlockBits(data); }
    }
    return null;
  }

  internal byte[] CopyJpeg() => _jpegLength > 0 ? _encoded.AsSpan(0, _jpegLength).ToArray()
    : throw new InvalidOperationException("尚未收到完整场景帧。");

  internal BitmapSource FrozenImage()
  {
    if (_jpegLength == 0) throw new InvalidOperationException("尚未收到完整场景帧。");
    var still = BitmapSource.Create(_width, _height, 96, 96, WpfMedia.PixelFormats.Bgr32, null, _pixels, _width * 4);
    still.Freeze();
    return still;
  }

  internal WriteableBitmap Present(WriteableBitmap? target)
  {
    target ??= new WriteableBitmap(_width, _height, 96, 96, WpfMedia.PixelFormats.Bgr32, null);
    target.WritePixels(new System.Windows.Int32Rect(0, 0, _width, _height), _pixels, _width * 4, 0);
    return target;
  }
}
