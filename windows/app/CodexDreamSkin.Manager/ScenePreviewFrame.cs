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
  private readonly byte[] _encoded = new byte[MaxCompressed];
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

  internal byte[] CopyJpeg() => _jpegLength > 0 ? _encoded.AsSpan(0, _jpegLength).ToArray()
    : throw new InvalidOperationException("尚未收到完整场景帧。");

  internal WriteableBitmap Present(WriteableBitmap? target)
  {
    target ??= new WriteableBitmap(_width, _height, 96, 96, WpfMedia.PixelFormats.Bgr32, null);
    target.WritePixels(new System.Windows.Int32Rect(0, 0, _width, _height), _pixels, _width * 4, 0);
    return target;
  }
}
