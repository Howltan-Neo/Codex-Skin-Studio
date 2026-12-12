using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

// Decode only ordinary, non-atlas raw TEX mipmaps. All lengths are bounded
// before allocation and only the selected mip's payload is read.
internal static class SceneRawTexture
{
  private const int MaxEncoded = 4 * 1024 * 1024;
  private const int MaxDecoded = 16 * 1024 * 1024;
  private const int MaxEdge = 2048;
  private readonly record struct Mip(long Offset, int Width, int Height, int Level, int Compression, int Expanded, int Encoded);

  internal static BitmapSource? TryReadRawTexture(BinaryReader reader, long offset, int length, int edge,
    out int encodedBytes, CancellationToken token = default)
  {
    encodedBytes = 0;
    token.ThrowIfCancellationRequested();
    var stream = reader.BaseStream;
    if (edge < 1 || !stream.CanRead || !stream.CanSeek || offset < 0 || length < 87) return null;
    try
    {
      if (offset > stream.Length || length > stream.Length - offset) return null;
      long end = offset + length;
      stream.Position = offset;
      Span<byte> header = stackalloc byte[55];
      stream.ReadExactly(header);
      if (!header[..18].SequenceEqual("TEXV0005\0TEXI0001\0"u8)) return null;
      int format = BinaryPrimitives.ReadInt32LittleEndian(header[18..]);
      int flags = BinaryPrimitives.ReadInt32LittleEndian(header[22..]);
      int textureWidth = BinaryPrimitives.ReadInt32LittleEndian(header[26..]);
      int textureHeight = BinaryPrimitives.ReadInt32LittleEndian(header[30..]);
      int imageWidth = BinaryPrimitives.ReadInt32LittleEndian(header[34..]);
      int imageHeight = BinaryPrimitives.ReadInt32LittleEndian(header[38..]);
      bool version4 = header[46..].SequenceEqual("TEXB0004\0"u8);
      if ((!version4 && !header[46..].SequenceEqual("TEXB0003\0"u8)) ||
          (flags & (32 | 64)) != 0 || format is not (0 or 1 or 2 or 4 or 6 or 7) ||
          textureWidth is < 1 or > 16384 || textureHeight is < 1 or > 16384 ||
          imageWidth < 1 || imageWidth > textureWidth || imageHeight < 1 || imageHeight > textureHeight)
        return null;
      if (reader.ReadInt32() != 1 || reader.ReadInt32() != -1) return null;
      if (version4 && reader.ReadInt32() != 0) return null;
      int levels = reader.ReadInt32();
      if (levels is < 1 or > 16) return null;
      Mip? selected = null;
      int width = textureWidth, height = textureHeight;
      int wanted = Math.Min(edge, MaxEdge);
      for (int level = 0; level < levels; level++)
      {
        token.ThrowIfCancellationRequested();
        if (stream.Position > end - 20) return null;
        int w = reader.ReadInt32(), h = reader.ReadInt32(), compression = reader.ReadInt32();
        int expanded = reader.ReadInt32(), encoded = reader.ReadInt32();
        if (w != width || h != height || compression is not (0 or 1) || encoded <= 0 ||
            encoded > end - stream.Position) return null;
        long expected = RawLength(format, w, h);
        if (expected <= 0 || expected > int.MaxValue ||
            (compression == 1 ? expanded != expected : encoded != expected || (expanded != 0 && expanded != expected)))
          return null;
        if (w <= MaxEdge && h <= MaxEdge && (long)w * h * 4 <= MaxDecoded &&
            expected <= MaxDecoded && encoded <= MaxEncoded &&
            (selected is null || Math.Max(selected.Value.Width, selected.Value.Height) > wanted))
          selected = new Mip(stream.Position, w, h, level, compression, checked((int)expected), encoded);
        stream.Position += encoded;
        width = Math.Max(1, width / 2);
        height = Math.Max(1, height / 2);
      }
      if (stream.Position != end || selected is not { } mip) return null;
      token.ThrowIfCancellationRequested();
      stream.Position = mip.Offset;
      var input = new byte[mip.Encoded];
      stream.ReadExactly(input);
      byte[] raw;
      if (mip.Compression == 0) raw = input;
      else
      {
        raw = new byte[mip.Expanded];
        if (!ExpandLz4(input, raw, token)) return null;
      }
      int divisor = 1 << mip.Level;
      int cropWidth = Math.Min(mip.Width, Math.Max(1, (int)Math.Floor(imageWidth / (double)divisor + 0.5)));
      int cropHeight = Math.Min(mip.Height, Math.Max(1, (int)Math.Floor(imageHeight / (double)divisor + 0.5)));
      // RGBA has the same stride as the output. Its cropped destination can
      // never outrun unread input when decoded in row order.
      var pixels = format == 0 ? raw : new byte[checked(cropWidth * cropHeight * 4)];
      if (!DecodePixels(raw, format, mip.Width, mip.Height, cropWidth, cropHeight, pixels, token)) return null;
      var image = BitmapSource.Create(cropWidth, cropHeight, 96, 96, PixelFormats.Bgra32, null, pixels, cropWidth * 4);
      image.Freeze();
      token.ThrowIfCancellationRequested();
      encodedBytes = mip.Encoded;
      return image;
    }
    catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or
      OverflowException or NotSupportedException or System.Runtime.InteropServices.ExternalException)
    { return null; }
  }

  private static long RawLength(int format, int width, int height) => format switch
  {
    0 => (long)width * height * 4,
    1 => (long)width * height * 3,
    2 => (long)width * height * 2,
    4 or 6 => ((long)width + 3) / 4 * (((long)height + 3) / 4) * 16,
    7 => ((long)width + 3) / 4 * (((long)height + 3) / 4) * 8,
    _ => -1,
  };

  private static bool ExpandLz4(ReadOnlySpan<byte> input, Span<byte> output, CancellationToken token)
  {
    int source = 0, target = 0;
    while (source < input.Length)
    {
      token.ThrowIfCancellationRequested();
      int value = input[source++];
      int literal = value >> 4;
      if (literal == 15 && !AddLength(input, ref source, ref literal)) return false;
      if (literal > input.Length - source || literal > output.Length - target) return false;
      input.Slice(source, literal).CopyTo(output[target..]);
      source += literal;
      target += literal;
      if (source == input.Length) return target == output.Length;
      if (input.Length - source < 2) return false;
      int distance = input[source] | (input[source + 1] << 8);
      source += 2;
      if (distance == 0 || distance > target) return false;
      int match = (value & 15) + 4;
      if ((value & 15) == 15 && !AddLength(input, ref source, ref match)) return false;
      if (match > output.Length - target) return false;
      int from = target - distance;
      for (int i = 0; i < match; i++) output[target++] = output[from + i];
    }
    return target == output.Length;
  }

  private static bool AddLength(ReadOnlySpan<byte> input, ref int offset, ref int length)
  {
    int next;
    do
    {
      if (offset >= input.Length) return false;
      next = input[offset++];
      if (length > int.MaxValue - next) return false;
      length += next;
    } while (next == 255);
    return true;
  }

  private static bool DecodePixels(ReadOnlySpan<byte> raw, int format, int width, int height, int cropWidth,
    int cropHeight, Span<byte> output, CancellationToken token)
  {
    if (format is 0 or 1 or 2)
    {
      int stride = format == 0 ? 4 : format == 1 ? 3 : 2;
      for (int y = 0; y < cropHeight; y++)
      {
        if ((y & 31) == 0) token.ThrowIfCancellationRequested();
        for (int x = 0; x < cropWidth; x++)
        {
          int p = (y * width + x) * stride, d = (y * cropWidth + x) * 4;
          if (format == 2)
          {
            int color = raw[p] | raw[p + 1] << 8;
            output[d] = Expand5(color & 31); output[d + 1] = Expand6((color >> 5) & 63);
            output[d + 2] = Expand5((color >> 11) & 31); output[d + 3] = 255;
          }
          else
          {
            byte red = raw[p]; // RGBA can be converted in place.
            output[d] = raw[p + 2]; output[d + 1] = raw[p + 1]; output[d + 2] = red;
            output[d + 3] = stride == 4 ? raw[p + 3] : (byte)255;
          }
        }
      }
      return true;
    }
    int blockSize = format == 7 ? 8 : 16, blocksWide = (width + 3) / 4;
    Span<byte> palette = stackalloc byte[16];
    Span<byte> alpha = stackalloc byte[8];
    for (int by = 0; by < (height + 3) / 4; by++)
    {
      token.ThrowIfCancellationRequested();
      for (int bx = 0; bx < blocksWide; bx++)
      {
        int start = (by * blocksWide + bx) * blockSize;
        int colorStart = start + (format == 7 ? 0 : 8);
        int color0 = raw[colorStart] | raw[colorStart + 1] << 8;
        int color1 = raw[colorStart + 2] | raw[colorStart + 3] << 8;
        Color565(color0, palette[..4]); Color565(color1, palette.Slice(4, 4));
        bool transparent = format == 7 && color0 <= color1;
        for (int c = 0; c < 3; c++)
        {
          palette[8 + c] = transparent ? (byte)((palette[c] + palette[4 + c]) / 2)
            : (byte)((2 * palette[c] + palette[4 + c]) / 3);
          palette[12 + c] = transparent ? (byte)0 : (byte)((palette[c] + 2 * palette[4 + c]) / 3);
        }
        palette[11] = 255; palette[15] = transparent ? (byte)0 : (byte)255;
        uint colors = BinaryPrimitives.ReadUInt32LittleEndian(raw[(colorStart + 4)..]);
        ulong alphas = 0;
        if (format == 4)
        {
          alpha[0] = raw[start]; alpha[1] = raw[start + 1];
          if (alpha[0] > alpha[1])
            for (int j = 1; j <= 6; j++) alpha[j + 1] = (byte)(((7 - j) * alpha[0] + j * alpha[1]) / 7);
          else
          {
            for (int j = 1; j <= 4; j++) alpha[j + 1] = (byte)(((5 - j) * alpha[0] + j * alpha[1]) / 5);
            alpha[6] = 0; alpha[7] = 255;
          }
          for (int j = 0; j < 6; j++) alphas |= (ulong)raw[start + 2 + j] << (8 * j);
        }
        for (int py = 0; py < 4; py++)
          for (int px = 0; px < 4; px++)
          {
            int x = bx * 4 + px, y = by * 4 + py;
            if (x >= cropWidth || y >= cropHeight) continue;
            int bit = py * 4 + px, c = (int)((colors >> (2 * bit)) & 3) * 4, d = (y * cropWidth + x) * 4;
            output[d] = palette[c + 2]; output[d + 1] = palette[c + 1]; output[d + 2] = palette[c];
            output[d + 3] = format == 4 ? alpha[(int)((alphas >> (3 * bit)) & 7)]
              : format == 6 ? (byte)(((raw[start + bit / 2] >> (4 * (bit % 2))) & 15) * 17) : palette[c + 3];
          }
      }
    }
    return true;
  }

  private static byte Expand5(int value) => (byte)((value << 3) | (value >> 2));
  private static byte Expand6(int value) => (byte)((value << 2) | (value >> 4));
  private static void Color565(int color, Span<byte> rgba)
  {
    rgba[0] = Expand5((color >> 11) & 31); rgba[1] = Expand6((color >> 5) & 63);
    rgba[2] = Expand5(color & 31); rgba[3] = 255;
  }
}
