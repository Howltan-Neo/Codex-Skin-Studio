using System.Text;
using System.IO;
using System.Windows.Media.Imaging;
using CodexDreamSkin.Manager;

internal static class SceneRawTextureTests
{
  internal static void Run()
  {
    var rgba = Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 16).SelectMany(x => x).ToArray();
    var raw = Texture(0, 4, 4, 3, 2, false, [(4, 4, 0, 0, rgba)]);
    Verify(raw, 16, 3, 2, [0, 0, 255, 255]);
    byte[] mixed = [1, 2, 3, 4, 5, 6, 7, 8, 0, 0, 0, 0, 9, 10, 11, 12, 13, 14, 15, 16, 0, 0, 0, 0];
    using (var reader = new BinaryReader(new MemoryStream(Texture(0, 3, 2, 2, 2, false, [(3, 2, 0, 0, mixed)]))))
    {
      var picture = SceneRawTexture.TryReadRawTexture(reader, 0, (int)reader.BaseStream.Length, 16, out _);
      var output = new byte[16];
      picture?.CopyPixels(output, 8, 0);
      if (!output.SequenceEqual(new byte[] { 3, 2, 1, 4, 7, 6, 5, 8, 11, 10, 9, 12, 15, 14, 13, 16 }))
        throw new InvalidOperationException("Padded RGBA lost color or alpha across a row.");
    }
    var literal = new byte[66];
    literal[0] = 0xf0; literal[1] = 49;
    rgba.CopyTo(literal, 2);
    Verify(Texture(0, 4, 4, 4, 4, true, [(4, 4, 1, 64, literal)]), 16, 4, 4, [0, 0, 255, 255]);
    byte[] repeated = [0x4f, 255, 0, 0, 255, 4, 0, 41];
    Verify(Texture(0, 4, 4, 4, 4, false, [(4, 4, 1, 64, repeated)]), 16, 4, 4, [0, 0, 255, 255]);

    byte[] dxt1 = [0x00, 0xf8, 0x00, 0x00, 0, 0, 0, 0];
    byte[] dxt3 = [0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, .. dxt1];
    byte[] dxt5 = [255, 0, 0, 0, 0, 0, 0, 0, .. dxt1];
    Verify(Texture(7, 4, 4, 4, 4, false, [(4, 4, 0, 0, dxt1)]), 16, 4, 4, [0, 0, 255, 255]);
    Verify(Texture(6, 4, 4, 4, 4, false, [(4, 4, 0, 0, dxt3)]), 16, 4, 4, [0, 0, 255, 255]);
    Verify(Texture(4, 4, 4, 4, 4, false, [(4, 4, 0, 0, dxt5)]), 16, 4, 4, [0, 0, 255, 255]);
    byte[] transparent = [0, 0, 0x00, 0xf8, 0xff, 0xff, 0xff, 0xff];
    Verify(Texture(7, 4, 4, 4, 4, false, [(4, 4, 0, 0, transparent)]), 16, 4, 4, [0, 0, 0, 0]);
    byte[] alphaExtremes = [0, 255, 7, 0, 0, 0, 0, 0, .. dxt1];
    Verify(Texture(4, 4, 4, 4, 4, false, [(4, 4, 0, 0, alphaExtremes)]), 16, 4, 4, [0, 0, 255, 255]);
    var small = Enumerable.Repeat(new byte[] { 0, 255, 0, 255 }, 4).SelectMany(x => x).ToArray();
    Verify(Texture(0, 4, 4, 4, 4, false, [(4, 4, 0, 0, rgba), (2, 2, 0, 0, small)]),
      2, 2, 2, [0, 255, 0, 255]);

    Reject(Texture(12, 4, 4, 4, 4, false, [(4, 4, 0, 0, dxt5)]), "unsupported pixel format");
    Reject(Texture(0, 4, 4, 4, 4, false, [(4, 4, 1, 63, repeated)]), "invalid expanded length");
    Reject(Texture(0, 4, 4, 4, 4, false, [(4, 4, 1, 64, [0, 0, 0])]), "invalid LZ4 offset");
    Reject(Texture(0, 4, 4, 4, 4, false, [(4, 4, 1, 64, [0xf0, 255])]), "truncated LZ4 extension");
    Reject(Texture(0, 4, 4, 4, 4, false, [(4, 4, 3, 64, rgba)]), "unsupported compression");
    Reject(raw[..^1], "truncated payload");
    var invalidLength = (byte[])raw.Clone();
    BitConverter.GetBytes(int.MaxValue).CopyTo(invalidLength, 83);
    Reject(invalidLength, "invalid mip length");
    var atlas = (byte[])raw.Clone();
    BitConverter.GetBytes(64).CopyTo(atlas, 22);
    Reject(atlas, "atlas flag");
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    try
    {
      using var stream = new MemoryStream(raw);
      using var reader = new BinaryReader(stream);
      _ = SceneRawTexture.TryReadRawTexture(reader, 0, raw.Length, 16, out _, canceled.Token);
      throw new InvalidOperationException("Cancellation was ignored.");
    }
    catch (OperationCanceledException) { }
    Console.WriteLine("PASS raw texture, LZ4, DXT, mip, padding, invalid input and cancellation");
  }

  private static void Verify(byte[] data, int edge, int width, int height, byte[] firstPixel)
  {
    using var stream = new MemoryStream(data, writable: false);
    using var reader = new BinaryReader(stream);
    var image = SceneRawTexture.TryReadRawTexture(reader, 0, data.Length, edge, out int encoded);
    if (image is null || !image.IsFrozen || image.PixelWidth != width || image.PixelHeight != height || encoded <= 0)
      throw new InvalidOperationException("Raw texture dimensions, ownership or byte count are incorrect.");
    var bytes = new byte[width * height * 4];
    image.CopyPixels(bytes, width * 4, 0);
    if (!bytes.AsSpan(0, 4).SequenceEqual(firstPixel))
      throw new InvalidOperationException("Raw texture color or alpha was changed.");
  }

  private static void Reject(byte[] data, string reason)
  {
    using var stream = new MemoryStream(data, writable: false);
    using var reader = new BinaryReader(stream);
    if (SceneRawTexture.TryReadRawTexture(reader, 0, data.Length, 16, out int bytes) is not null || bytes != 0)
      throw new InvalidOperationException($"Invalid raw texture was accepted: {reason}.");
  }

  private static byte[] Texture(int format, int width, int height, int imageWidth, int imageHeight, bool version4,
    (int W, int H, int Compression, int Expanded, byte[] Bytes)[] levels)
  {
    using var output = new MemoryStream();
    using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
    {
      writer.Write(Encoding.ASCII.GetBytes("TEXV0005\0TEXI0001\0"));
      foreach (int value in new[] { format, 2, width, height, imageWidth, imageHeight, 0 }) writer.Write(value);
      writer.Write(Encoding.ASCII.GetBytes(version4 ? "TEXB0004\0" : "TEXB0003\0"));
      writer.Write(1); writer.Write(-1);
      if (version4) writer.Write(0);
      writer.Write(levels.Length);
      foreach (var level in levels)
      {
        writer.Write(level.W); writer.Write(level.H); writer.Write(level.Compression);
        writer.Write(level.Expanded); writer.Write(level.Bytes.Length); writer.Write(level.Bytes);
      }
    }
    return output.ToArray();
  }
}
