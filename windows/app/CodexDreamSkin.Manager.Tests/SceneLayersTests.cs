using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexDreamSkin.Manager;

internal static class SceneLayersTests
{
  internal static void Run()
  {
    using (var opacity = new System.Drawing.Bitmap(37, 5, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
    {
      using (var graphics = System.Drawing.Graphics.FromImage(opacity)) graphics.Clear(System.Drawing.Color.White);
      if (!SceneArtwork.IsOpaque(opacity)) throw new InvalidOperationException("Opaque layer was rejected.");
      opacity.SetPixel(36, 4, System.Drawing.Color.FromArgb(223, 200, 80, 10));
      if (SceneArtwork.IsOpaque(opacity)) throw new InvalidOperationException("Alpha below 224 was accepted.");
      opacity.SetPixel(36, 4, System.Drawing.Color.FromArgb(224, 200, 80, 10));
      if (!SceneArtwork.IsOpaque(opacity)) throw new InvalidOperationException("Alpha at 224 was rejected.");
    }
    var scene = Scene(64, 36,
      new { image = "models/base.json", size = "64 36", origin = "32 18 0" },
      new { image = "models/overlay.json", size = "16 12", origin = "16 9 0", alpha = .5 });
    using var input = new MemoryStream(Package(scene), false);
    var result = SceneArtwork.TryReadLayers(input, 128);
    if (result is null || !result.IsFrozen || result.PixelWidth != 64 || result.PixelHeight != 36)
      throw new InvalidOperationException("Layer composition did not preserve the canvas.");
    var image = new FormatConvertedBitmap(result, PixelFormats.Bgra32, null, 0);
    var bytes = new byte[64 * 36 * 4];
    image.CopyPixels(bytes, 64 * 4, 0);
    void Check(int x, int y, byte red, byte green, byte blue)
    {
      int pos = (y * 64 + x) * 4;
      if (Math.Abs(bytes[pos] - blue) > 3 || Math.Abs(bytes[pos + 1] - green) > 3 ||
          Math.Abs(bytes[pos + 2] - red) > 3 || bytes[pos + 3] != 255)
        throw new InvalidOperationException($"Layer pixel mismatch at {x}, {y}.");
    }
    Check(2, 2, 255, 0, 0);
    // Scene Y is bottom-up, so a low origin places this layer near the bottom.
    Check(16, 27, 127, 0, 128);
    Check(16, 4, 255, 0, 0);

    using (var stream = new MemoryStream(Package(scene), false))
      if (SceneArtwork.TryRead(stream, 128) is not null)
        throw new InvalidOperationException("Strict original-image path must still reject multiple layers.");
    using (var stream = new MemoryStream(Package(scene), false))
    {
      var smaller = SceneArtwork.TryReadLayers(stream, 32);
      if (smaller is null || smaller.PixelWidth != 32 || smaller.PixelHeight != 18)
        throw new InvalidOperationException("Thumbnail dimensions do not honor the requested edge.");
    }
    var decoration = Scene(64, 36,
      new { image = "models/base.json", size = "64 36", origin = "32 18 0" },
      new { image = "", particle = "decorative-fog" });
    using (var stream = new MemoryStream(Package(decoration), false))
      if (SceneArtwork.TryReadLayers(stream, 128) is null)
        throw new InvalidOperationException("A decorative particle must not hide the underlying image.");

    Reject(Scene(64, 36, new { image = "models/base.json", size = "32 36", origin = "32 18 0" }), "base does not cover canvas");
    Reject(Scene(64, 36, new { image = "models/base.json", size = "64 36", origin = "32 18 0", angles = "0 0 90" }), "rotation");
    Reject(Scene(64, 36, new { image = "../base.json", size = "64 36", origin = "32 18 0" }), "invalid reference");
    Reject(Scene(64, 36, new { image = "models/base.json", size = "64 36", origin = "32 18 0", alpha = .5 }), "translucent base");
    Reject(Scene(64, 36,
      new { image = "models/base.json", size = "64 36", origin = "32 18 0" },
      new { image = "models/missing.json", size = "64 36", origin = "32 18 0" }), "missing foreground");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try
    {
      using var stream = new MemoryStream(Package(scene), false);
      _ = SceneArtwork.TryReadLayers(stream, 128, cancelled.Token);
      throw new InvalidOperationException("Cancellation must propagate.");
    }
    catch (OperationCanceledException) { }
    Console.WriteLine("PASS scene layers, opacity, canvas geometry and safe fallbacks");
  }

  private static void Reject(string scene, string reason)
  {
    using var input = new MemoryStream(Package(scene), false);
    if (SceneArtwork.TryReadLayers(input, 128) is not null)
      throw new InvalidOperationException($"Scene composition must reject {reason}.");
  }

  private static string Scene(int width, int height, params object[] layers) => JsonSerializer.Serialize(new
  {
    general = new { orthogonalprojection = new { width, height } },
    objects = layers,
  });

  private static byte[] Package(string scene)
  {
    var modelBase = Encoding.UTF8.GetBytes("{\"material\":\"materials/base.json\"}");
    var modelOverlay = Encoding.UTF8.GetBytes("{\"material\":\"materials/overlay.json\"}");
    var matBase = Encoding.UTF8.GetBytes("{\"passes\":[{\"shader\":\"genericimage4\",\"textures\":[\"base\"]}]}");
    var matOverlay = Encoding.UTF8.GetBytes("{\"passes\":[{\"shader\":\"genericimage4\",\"textures\":[\"overlay\"]}]}");
    var entries = new (string Name, byte[] Data)[]
    {
      ("scene.json", Encoding.UTF8.GetBytes(scene)), ("models/base.json", modelBase),
      ("models/overlay.json", modelOverlay), ("materials/base.json", matBase),
      ("materials/overlay.json", matOverlay), ("materials/base.tex", Texture(64, 36, false)),
      ("materials/overlay.tex", Texture(16, 12, true)),
    };
    using var output = new MemoryStream();
    using (var writer = new BinaryWriter(output, Encoding.UTF8, true))
    {
      writer.Write(8); writer.Write(Encoding.ASCII.GetBytes("PKGV0001")); writer.Write(entries.Length);
      int offset = 0;
      foreach (var entry in entries)
      {
        var name = Encoding.UTF8.GetBytes(entry.Name);
        writer.Write(name.Length); writer.Write(name); writer.Write(offset); writer.Write(entry.Data.Length);
        offset += entry.Data.Length;
      }
      foreach (var entry in entries) writer.Write(entry.Data);
    }
    return output.ToArray();
  }

  private static byte[] Texture(int width, int height, bool blue)
  {
    var bytes = new byte[width * height * 4];
    for (int i = 0; i < bytes.Length; i += 4)
    {
      bytes[i] = blue ? (byte)255 : (byte)0;
      bytes[i + 2] = blue ? (byte)0 : (byte)255;
      bytes[i + 3] = 255;
    }
    var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(source));
    using var png = new MemoryStream();
    encoder.Save(png);
    using var output = new MemoryStream();
    using (var writer = new BinaryWriter(output, Encoding.UTF8, true))
    {
      writer.Write(Encoding.ASCII.GetBytes("TEXV0005\0TEXI0001\0"));
      foreach (var value in new[] { 0, 2, width, height, width, height, 0 }) writer.Write(value);
      writer.Write(Encoding.ASCII.GetBytes("TEXB0004\0"));
      foreach (var value in new[] { 1, 13, 0, 1, width, height, 0, 0, checked((int)png.Length) }) writer.Write(value);
      writer.Write(png.ToArray());
    }
    return output.ToArray();
  }
}
