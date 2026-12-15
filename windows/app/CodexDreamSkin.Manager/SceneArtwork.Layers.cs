using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;
using PixelFormats = System.Windows.Media.PixelFormats;
using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

internal static partial class SceneArtwork
{
  // Thumbnail-only limits. In particular, never decode a large original when
  // the package does not include a suitably small encoded mip.
  private const int LayerEdgeLimit = 512;
  private const int LayerDecodedEdgeLimit = 2048;
  private const int LayerEncodedLimit = 4 * 1024 * 1024;
  private const int LayerTotalEncodedLimit = 12 * 1024 * 1024;
  private const int LayerJsonBudget = 4 * 1024 * 1024;
  private const int LayerCountLimit = 12;
  private const int SceneObjectLimit = 256;
  private const int LayerTimeBudgetMs = 800;
  private const int MaxLayerPackage = 192 * 1024 * 1024;

  internal static BitmapSource? TryThumbnail(WallpaperEngineGalleryItem item, int edge, CancellationToken token = default)
  {
    token.ThrowIfCancellationRequested();
    try
    {
      if (item.ScenePath is null ||
          WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item)) is not { } file) return null;
      using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.RandomAccess);
      return TryRead(stream, edge, token) ?? TryReadLayers(stream, edge, token);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OutOfMemoryException)
    { return null; }
  }

  internal static BitmapSource? TryReadLayers(Stream package, int edge, CancellationToken token = default)
  {
    token.ThrowIfCancellationRequested();
    if (edge < 1 || !package.CanRead || !package.CanSeek) return null;
    var elapsed = Stopwatch.StartNew();
    bool OverBudget() { token.ThrowIfCancellationRequested(); return elapsed.ElapsedMilliseconds > LayerTimeBudgetMs; }
    try
    {
      if (package.Length is < 16 or > MaxLayerPackage) return null;
      package.Position = 0;
      using var reader = new BinaryReader(package, StrictUtf8, leaveOpen: true);
      Span<byte> nameBytes = stackalloc byte[1024];
      if (reader.ReadInt32() != 8) return null;
      package.ReadExactly(nameBytes[..8]);
      if (!nameBytes[..4].SequenceEqual("PKGV"u8) || nameBytes[4..8].IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0) return null;
      int count = reader.ReadInt32();
      if (count is < 4 or > 4096) return null;
      var index = new Dictionary<string, Entry>(count, StringComparer.OrdinalIgnoreCase);
      for (int i = 0; i < count; i++)
      {
        if (OverBudget()) return null;
        int length = reader.ReadInt32();
        if (length is < 1 or > 1024) return null;
        package.ReadExactly(nameBytes[..length]);
        var name = StrictUtf8.GetString(nameBytes[..length]);
        int offset = reader.ReadInt32(), size = reader.ReadInt32();
        if (offset < 0 || size < 0 || !IsLocal(name) || !index.TryAdd(name, new Entry(offset, size))) return null;
      }
      long start = package.Position;
      foreach (var entry in index.Values)
        if (entry.Offset + entry.Length > package.Length - start) return null;
      int jsonBudget = LayerJsonBudget;
      JsonDocument? Document(string key)
      {
        if (!index.TryGetValue(key, out var entry) || entry.Length <= 0 || entry.Length > jsonBudget || entry.Length > MaxJson) return null;
        jsonBudget -= entry.Length;
        package.Position = start + entry.Offset;
        var content = new byte[entry.Length];
        package.ReadExactly(content);
        return JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 48 });
      }
      using var scene = Document("scene.json");
      if (scene is null) return null;
      var root = scene.RootElement;
      var canvas = root.GetProperty("general").GetProperty("orthogonalprojection");
      int canvasWidth = canvas.GetProperty("width").GetInt32(), canvasHeight = canvas.GetProperty("height").GetInt32();
      if (!ValidDimensions(canvasWidth, canvasHeight)) return null;
      var objects = root.GetProperty("objects");
      if (objects.ValueKind != JsonValueKind.Array || objects.GetArrayLength() > SceneObjectLimit) return null;
      int target = Math.Min(edge, LayerEdgeLimit);
      double canvasScale = Math.Min(1d, target / (double)Math.Max(canvasWidth, canvasHeight));
      int outputWidth = Math.Max(1, (int)Math.Round(canvasWidth * canvasScale));
      int outputHeight = Math.Max(1, (int)Math.Round(canvasHeight * canvasScale));
      using var output = new Bitmap(outputWidth, outputHeight, PixelFormat.Format32bppPArgb);
      using var graphics = Graphics.FromImage(output);
      graphics.Clear(Color.Transparent);
      graphics.CompositingMode = CompositingMode.SourceOver;
      graphics.CompositingQuality = CompositingQuality.HighSpeed;
      graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
      graphics.PixelOffsetMode = PixelOffsetMode.Half;
      bool baseFound = false;
      int layers = 0, encodedBudget = LayerTotalEncodedLimit;

      foreach (var obj in objects.EnumerateArray())
      {
        if (OverBudget()) return null;
        if (!Visible(obj) || obj.TryGetProperty("particle", out _) || obj.TryGetProperty("text", out _) ||
            !obj.TryGetProperty("image", out var imageValue)) continue;
        if (++layers > LayerCountLimit) return null;
        if (!LayerGeometry(obj, canvasWidth, canvasHeight, out var x, out var y, out var width, out var height, out var alpha)) return null;
        if (imageValue.ValueKind != JsonValueKind.String || imageValue.GetString() is not { } image || !Relative(image, "models/", ".json")) return null;
        using var model = Document(image);
        if (model is null || !model.RootElement.TryGetProperty("material", out var materialValue) ||
            materialValue.GetString() is not { } material || !Relative(material, "materials/", ".json")) return null;
        using var shader = Document(material);
        if (shader is null || !shader.RootElement.TryGetProperty("passes", out var passes) ||
            passes.ValueKind != JsonValueKind.Array || passes.GetArrayLength() != 1) return null;
        var pass = passes[0];
        if (!pass.TryGetProperty("shader", out var shaderValue) || shaderValue.GetString() is not ("genericimage" or "genericimage2" or "genericimage4") ||
            pass.TryGetProperty("blending", out var blending) && blending.GetString() is not ("translucent" or "normal") ||
            !pass.TryGetProperty("textures", out var textures) || textures.ValueKind != JsonValueKind.Array || textures.GetArrayLength() != 1 ||
            textures[0].GetString() is not { } textureName || !IsLocal(textureName) ||
            !index.TryGetValue("materials/" + textureName + ".tex", out var texture)) return null;
        if (!IdentityShader(pass)) return null;
        if (texture.Length < 67) return null;
        package.Position = start + texture.Offset + 59;
        int format = reader.ReadInt32();
        BitmapSource? frame;
        int encoded;
        if (format == -1)
          frame = SceneRawTexture.TryReadRawTexture(reader, start + texture.Offset, texture.Length, target, out encoded, token);
        else
        {
          if (!ThumbnailMip(reader, start + texture.Offset, texture.Length, target, out int textureWidth, out int textureHeight, out encoded)) return null;
          frame = ReadTexture(reader, start + texture.Offset, texture.Length, textureWidth, textureHeight, target, token);
        }
        if (encoded is <= 0 or > LayerEncodedLimit) return null;
        encodedBudget -= encoded;
        if (encodedBudget < 0) return null;
        if (frame is null || OverBudget()) return null;
        using var layer = ToDrawingBitmap(frame);
        if (layer is null) return null;
        if (!baseFound)
        {
          // A nearly opaque image covering the canvas is necessary before
          // we can claim that later transparent layers form a complete picture.
          if (alpha < .999 || x > .01 || y > .01 || x + width < canvasWidth - .01 || y + height < canvasHeight - .01 || !IsOpaque(layer)) return null;
          // Some encoders leave a few almost-opaque pixels at image seams.
          // Fill underneath with a sampled image color to keep those pixels opaque.
          var backing = layer.GetPixel(layer.Width / 2, layer.Height / 2);
          graphics.Clear(Color.FromArgb(255, backing.R, backing.G, backing.B));
          baseFound = true;
        }
        if (obj.TryGetProperty("name", out var label) && label.ValueKind == JsonValueKind.String &&
            label.GetString() is { } name && (name.Contains("mask", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("matte", StringComparison.OrdinalIgnoreCase) || name.Contains("遮罩") || name.Contains("蒙版"))) return null;
        var destination = new RectangleF((float)(x * outputWidth / canvasWidth), (float)(y * outputHeight / canvasHeight),
          (float)(width * outputWidth / canvasWidth), (float)(height * outputHeight / canvasHeight));
        using var attributes = new ImageAttributes();
        if (alpha < .999)
        {
          var matrix = new ColorMatrix { Matrix33 = (float)alpha };
          attributes.SetColorMatrix(matrix);
        }
        graphics.DrawImage(layer, Rectangle.Round(destination), 0, 0, layer.Width, layer.Height, GraphicsUnit.Pixel, attributes);
      }
      if (!baseFound || OverBudget()) return null;
      var bitmapData = output.LockBits(new Rectangle(0, 0, outputWidth, outputHeight), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
      try
      {
        if (bitmapData.Stride <= 0) return null;
        var result = BitmapSource.Create(outputWidth, outputHeight, 96, 96, PixelFormats.Pbgra32,
          null, bitmapData.Scan0, checked(bitmapData.Stride * outputHeight), bitmapData.Stride);
        result.Freeze();
        return result;
      }
      finally { output.UnlockBits(bitmapData); }
    }
    catch (Exception error) when (error is IOException or InvalidDataException or JsonException or InvalidOperationException or
        KeyNotFoundException or ArgumentException or FormatException or OverflowException or IndexOutOfRangeException or
        System.Runtime.InteropServices.ExternalException or NotSupportedException or OutOfMemoryException)
    { return null; }
  }

  private static bool LayerGeometry(JsonElement obj, int canvasWidth, int canvasHeight,
    out double x, out double y, out double width, out double height, out double alpha)
  {
    x = y = width = height = 0; alpha = 1;
    if (obj.TryGetProperty("parent", out _) ||
        obj.TryGetProperty("alignment", out var alignment) && alignment.GetString() != "center" ||
        obj.TryGetProperty("angles", out _) && !Vector(obj, "angles", 0, 0, 0) ||
        !Numbers(obj, "size", 2, out var size) || !Numbers(obj, "origin", 3, out var origin)) return false;
    var scale = new double[] { 1, 1, 1 };
    if (obj.TryGetProperty("scale", out _) && !Numbers(obj, "scale", 3, out scale)) return false;
    if (scale[0] is < .05 or > 4 || scale[1] is < .05 or > 4 || Math.Abs(scale[0] / scale[1] - 1) > .05 ||
        size[0] <= 0 || size[1] <= 0 || size[0] > canvasWidth * 8d || size[1] > canvasHeight * 8d) return false;
    if (obj.TryGetProperty("alpha", out var a))
    {
      if (a.ValueKind == JsonValueKind.Object && !a.TryGetProperty("value", out a)) return false;
      if (!a.TryGetDouble(out alpha) || !double.IsFinite(alpha) || alpha < 0 || alpha > 1) return false;
    }
    if (obj.TryGetProperty("brightness", out var brightness) && (!brightness.TryGetDouble(out var v) || Math.Abs(v - 1) > .001)) return false;
    if (obj.TryGetProperty("colorBlendMode", out var colorMode) && colorMode.GetInt32() != 0) return false;
    if (obj.TryGetProperty("color", out var color))
    {
      if (color.ValueKind == JsonValueKind.Object && !color.TryGetProperty("value", out color)) return false;
      if (!ParseNumbers(color, 3, out var rgb) || rgb.Any(v => Math.Abs(v - 1) > .001)) return false;
    }
    width = size[0] * scale[0]; height = size[1] * scale[1];
    x = origin[0] - width / 2;
    y = canvasHeight - origin[1] - height / 2;
    return double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(width) && double.IsFinite(height);
  }

  private static bool Numbers(JsonElement obj, string name, int count, out double[] values) =>
    obj.TryGetProperty(name, out var property) && ParseNumbers(property, count, out values) || Empty(out values);

  private static bool Empty(out double[] values) { values = []; return false; }

  private static bool ParseNumbers(JsonElement property, int count, out double[] values)
  {
    values = [];
    if (property.ValueKind != JsonValueKind.String) return false;
    var parts = property.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length != count) return false;
    values = new double[count];
    for (int i = 0; i < count; i++)
      if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i])) return false;
    return true;
  }

  private static bool IdentityShader(JsonElement pass)
  {
    if (pass.TryGetProperty("constantshadervalues", out var constants))
    {
      if (constants.ValueKind != JsonValueKind.Object) return false;
      foreach (var property in constants.EnumerateObject())
        if (!property.Name.Equals("Brightness", StringComparison.OrdinalIgnoreCase) ||
            !property.Value.TryGetDouble(out var value) || Math.Abs(value - 1) > .001) return false;
    }
    if (pass.TryGetProperty("combos", out var combos))
    {
      if (combos.ValueKind != JsonValueKind.Object) return false;
      foreach (var property in combos.EnumerateObject())
        if (!property.Name.Equals("version", StringComparison.OrdinalIgnoreCase)) return false;
    }
    return true;
  }

  private static bool ThumbnailMip(BinaryReader reader, long offset, int length, int edge,
    out int width, out int height, out int encoded)
  {
    width = height = encoded = 0;
    if (length < 87) return false;
    var stream = reader.BaseStream;
    stream.Position = offset;
    Span<byte> header = stackalloc byte[55];
    stream.ReadExactly(header);
    if (!header[..18].SequenceEqual("TEXV0005\0TEXI0001\0"u8)) return false;
    width = BinaryPrimitives.ReadInt32LittleEndian(header[34..]);
    height = BinaryPrimitives.ReadInt32LittleEndian(header[38..]);
    if (!ValidDimensions(width, height)) return false;
    bool version4 = header[46..].SequenceEqual("TEXB0004\0"u8);
    if ((!version4 && !header[46..].SequenceEqual("TEXB0003\0"u8)) || reader.ReadInt32() != 1) return false;
    int format = reader.ReadInt32();
    if (format is not (2 or 13) || version4 && reader.ReadInt32() != 0) return false;
    int levels = reader.ReadInt32();
    if (levels is < 1 or > 16) return false;
    int w = width, h = height, selectedEdge = 0;
    long limit = offset + length;
    for (int i = 0; i < levels; i++)
    {
      if (stream.Position + 20 > limit || reader.ReadInt32() != w || reader.ReadInt32() != h ||
          reader.ReadInt32() != 0 || reader.ReadInt32() != 0) return false;
      int size = reader.ReadInt32();
      if (size < 16 || stream.Position + size > limit) return false;
      if (size <= MaxEncoded && (encoded == 0 || Math.Max(w, h) >= edge)) { encoded = size; selectedEdge = Math.Max(w, h); }
      stream.Position += size;
      w = Math.Max(1, w / 2); h = Math.Max(1, h / 2);
    }
    // JPEG can use WIC's decoder-size request via DecodePixelWidth/Height in
    // ReadTexture. PNG without a small mip stays on the renderer fallback path.
    return stream.Position == limit && encoded is > 0 and <= LayerEncodedLimit &&
      (selectedEdge <= LayerDecodedEdgeLimit || format == 2);
  }

  private static Bitmap? ToDrawingBitmap(BitmapSource source)
  {
    var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
    var result = new Bitmap(converted.PixelWidth, converted.PixelHeight, PixelFormat.Format32bppPArgb);
    try
    {
      var data = result.LockBits(new Rectangle(0, 0, result.Width, result.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
      try { converted.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, checked(data.Stride * data.Height), data.Stride); }
      finally { result.UnlockBits(data); }
      return result;
    }
    catch { result.Dispose(); throw; }
  }

  internal static bool IsOpaque(Bitmap bitmap)
  {
    var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
    try
    {
      int length = checked(data.Stride * data.Height);
      if (length <= 0) return false;
      // Only one row is needed; copying the entire surface creates a large
      // temporary allocation for every layer in a composed scene.
      var pixels = new byte[checked(bitmap.Width * 4)];
      for (int y = 0; y < bitmap.Height; y++)
      {
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, 0, pixels.Length);
        for (int x = 0; x < bitmap.Width; x++)
          if (pixels[x * 4 + 3] < 224) return false;
      }
      return true;
    }
    finally { bitmap.UnlockBits(data); }
  }
}
