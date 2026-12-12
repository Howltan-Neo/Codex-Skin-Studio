using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexDreamSkin.Manager;

internal static class SceneArtworkTests
{
  internal static void Run()
  {
    using (var container = new MemoryStream(new byte[] { 7, 91, 92, 93, 8 }, writable: false))
    {
      using var slice = new SceneArtwork.TextureStream(container, 1, 3);
      var bytes = new byte[8];
      if (slice.Read(bytes, 1, 7) != 3 || bytes[1] != 91 || bytes[3] != 93 || slice.ReadByte() != -1 ||
          slice.Seek(-2, SeekOrigin.End) != 1 || slice.ReadByte() != 92 || slice.Seek(-2, SeekOrigin.Current) != 0)
        throw new InvalidOperationException("Scene texture escaped its mip.");
      foreach (long offset in new long[] { -1, 4, long.MaxValue, long.MinValue })
      {
        try { slice.Seek(offset, SeekOrigin.Begin); throw new InvalidOperationException("Unbounded seek."); }
        catch (IOException) { }
      }
      slice.Dispose();
      if (slice.CanRead || !container.CanRead) throw new InvalidOperationException("Unexpected package ownership.");
      try { _ = new SceneArtwork.TextureStream(container, 2, 4); throw new InvalidOperationException("Invalid slice."); }
      catch (InvalidDataException) { }
    }
    VerifyImage(64, 36, "landscape 16:9");
    VerifyImage(36, 64, "portrait");
    VerifyImage(64, 36, "legacy TEXB0003", legacy: true);
    var texture = Texture(64, 36);
    Reject(Package(Scene(64, 36, origin: "31 18 0"), Model(), Material(), texture), "noncentral image");
    Reject(Package(Scene(64, 36, size: "60 36"), Model(), Material(), texture), "image and canvas differ");
    Reject(Package(Scene(64, 36, layers: 2), Model(), Material(), texture), "multiple layers");
    Reject(Package(Scene(64, 36, image: "../models/art.json"), Model(), Material(), texture), "external image path");
    Reject(Package(Scene(64, 36), Model("../materials/art.json"), Material(), texture), "external material path");
    Reject(Package(Scene(64, 36), Model(), Material("../art"), texture), "external texture path");
    Reject(Package(Scene(64, 36), Model(), Material(), Texture(64, 36, format: 99)), "unsupported texture format");
    Reject(Package(Scene(64, 36), Model(), Material(), texture, duplicateScene: true), "duplicate scene entry");
    Reject(Package(Scene(64, 36), Model(), Material(), texture, invalidLength: true), "entry beyond package");

    var complete = Package(Scene(64, 36), Model(), Material(), texture);
    Reject(complete[..^7], "truncated texture");
    Reject(complete[..10], "truncated package header");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try
    {
      using var input = new MemoryStream(complete, writable: false);
      _ = SceneArtwork.TryRead(input, 128, cancelled.Token);
      throw new InvalidOperationException("A cancelled scene artwork request must throw.");
    }
    catch (OperationCanceledException) { }
    Console.WriteLine("PASS scene artwork dimensions, pixels, unsupported packages and cancellation");
  }

  private static void VerifyImage(int width, int height, string description, bool legacy = false)
  {
    using var package = new MemoryStream(Package(Scene(width, height), Model(), Material(), Texture(width, height, legacy: legacy)), false);
    var bitmap = SceneArtwork.TryRead(package, 128);
    package.Dispose(); // Decoded pixels must outlive the package and its mip stream.
    if (bitmap is null || !bitmap.IsFrozen || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
      throw new InvalidOperationException($"Failed to preserve frozen {description} artwork.");
    var pixels = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
    int stride = width * 4;
    var bytes = new byte[stride * height];
    pixels.CopyPixels(bytes, stride, 0);
    Check(0, 0, 255, 0, 0);
    Check(width - 1, 0, 0, 255, 0);
    Check(0, height - 1, 0, 0, 255);
    Check(width - 1, height - 1, 255, 255, 0);

    void Check(int x, int y, byte red, byte green, byte blue)
    {
      int i = y * stride + x * 4;
      if (bytes[i] != blue || bytes[i + 1] != green || bytes[i + 2] != red || bytes[i + 3] != 255)
        throw new InvalidOperationException($"{description} artwork changed the pixel at ({x}, {y}).");
    }
  }

  private static string Scene(int width, int height, string? size = null, string? origin = null,
    string image = "models/art.json", int layers = 1)
  {
    var layer = new
    {
      image,
      size = size ?? $"{width} {height}",
      origin = origin ?? $"{width / 2} {height / 2} 0",
    };
    return JsonSerializer.Serialize(new
    {
      general = new { orthogonalprojection = new { width, height } },
      objects = Enumerable.Repeat(layer, layers).ToArray(),
    });
  }

  private static string Model(string material = "materials/art.json") =>
    JsonSerializer.Serialize(new { autosize = true, material });

  private static string Material(string texture = "art") =>
    JsonSerializer.Serialize(new { passes = new[] { new { shader = "genericimage4", textures = new[] { texture } } } });

  private static byte[] Texture(int width, int height, int format = 13, bool legacy = false)
  {
    var pixels = new byte[width * height * 4];
    for (int y = 0; y < height; y++)
      for (int x = 0; x < width; x++)
      {
        int offset = (y * width + x) * 4;
        bool right = x >= width / 2, bottom = y >= height / 2;
        pixels[offset] = bottom && !right ? (byte)255 : (byte)0;
        pixels[offset + 1] = right ? (byte)255 : (byte)0;
        pixels[offset + 2] = !bottom || right ? (byte)255 : (byte)0;
        if (!bottom && right) pixels[offset + 2] = 0;
        pixels[offset + 3] = 255;
      }
    var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(bitmap));
    using var png = new MemoryStream();
    encoder.Save(png);
    using var output = new MemoryStream();
    using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
    {
      writer.Write(Encoding.ASCII.GetBytes("TEXV0005\0"));
      writer.Write(Encoding.ASCII.GetBytes("TEXI0001\0"));
      foreach (var value in new[] { 0, 2, width, height, width, height, 0 }) writer.Write(value);
      writer.Write(Encoding.ASCII.GetBytes(legacy ? "TEXB0003\0" : "TEXB0004\0"));
      writer.Write(1);
      writer.Write(format);
      if (!legacy) writer.Write(0);
      foreach (var value in new[] { 1, width, height, 0, 0, checked((int)png.Length) }) writer.Write(value);
      writer.Write(png.ToArray());
    }
    return output.ToArray();
  }

  private static byte[] Package(string scene, string model, string material, byte[] texture,
    bool duplicateScene = false, bool invalidLength = false)
  {
    var entries = new List<(string Name, byte[] Data)>
    {
      ("scene.json", Encoding.UTF8.GetBytes(scene)),
      ("models/art.json", Encoding.UTF8.GetBytes(model)),
      ("materials/art.json", Encoding.UTF8.GetBytes(material)),
      ("materials/art.tex", texture),
    };
    if (duplicateScene) entries.Add(("scene.json", Encoding.UTF8.GetBytes(scene)));
    using var output = new MemoryStream();
    using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
    {
      var version = Encoding.ASCII.GetBytes("PKGV0001");
      writer.Write(version.Length);
      writer.Write(version);
      writer.Write(entries.Count);
      int offset = 0;
      for (int i = 0; i < entries.Count; i++)
      {
        var name = Encoding.UTF8.GetBytes(entries[i].Name);
        writer.Write(name.Length);
        writer.Write(name);
        writer.Write(offset);
        writer.Write(invalidLength && i == 0 ? int.MaxValue : entries[i].Data.Length);
        offset += entries[i].Data.Length;
      }
      foreach (var entry in entries) writer.Write(entry.Data);
    }
    return output.ToArray();
  }

  private static void Reject(byte[] bytes, string reason)
  {
    using var input = new MemoryStream(bytes, writable: false);
    if (SceneArtwork.TryRead(input, 128) is not null)
      throw new InvalidOperationException($"Scene artwork should fall back for {reason}.");
  }
}
