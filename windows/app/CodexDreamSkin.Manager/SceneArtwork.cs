using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

// A project cover is often a separate square illustration. Single-image WE
// scenes already contain a pyramid of the actual, uncropped artwork. Read only
// the useful level, with no extraction or host process. If the visible picture
// depends on layers or transforms, the scene renderer owns the composition.
internal static partial class SceneArtwork
{
  private const int MaxPackage = 192 * 1024 * 1024;
  private const int MaxJson = 4 * 1024 * 1024;
  private const int MaxEncoded = 10 * 1024 * 1024;
  private const int MaxEdge = 4096;
  private static readonly UTF8Encoding StrictUtf8 = new(false, true);
  private readonly record struct Entry(long Offset, int Length);

  internal static BitmapSource? TryLoad(WallpaperEngineGalleryItem item, int edge, CancellationToken token = default)
  {
    token.ThrowIfCancellationRequested();
    try
    {
      if (item.ScenePath is null ||
          WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item)) is not { } file)
        return null;
      using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.RandomAccess);
      return TryRead(stream, edge, token);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    { return null; }
  }

  internal static BitmapSource? TryRead(Stream package, int edge, CancellationToken token = default)
  {
    token.ThrowIfCancellationRequested();
    if (edge < 1 || !package.CanRead || !package.CanSeek) return null;
    try
    {
      if (package.Length is < 16 or > MaxPackage) return null;
      package.Position = 0;
      using var reader = new BinaryReader(package, StrictUtf8, leaveOpen: true);
      Span<byte> bytes = stackalloc byte[1024];
      if (reader.ReadInt32() != 8) return null;
      package.ReadExactly(bytes[..8]);
      if (!bytes[..4].SequenceEqual("PKGV"u8) || bytes[4..8].IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0) return null;
      int count = reader.ReadInt32();
      if (count is < 4 or > 4096) return null;
      var index = new Dictionary<string, Entry>(count, StringComparer.OrdinalIgnoreCase);
      for (int i = 0; i < count; i++)
      {
        token.ThrowIfCancellationRequested();
        int length = reader.ReadInt32();
        if (length < 1 || length > bytes.Length) return null;
        package.ReadExactly(bytes[..length]);
        var name = StrictUtf8.GetString(bytes[..length]);
        int offset = reader.ReadInt32(), size = reader.ReadInt32();
        if (offset < 0 || size < 0 || !IsLocal(name) || !index.TryAdd(name, new Entry(offset, size))) return null;
      }
      long start = package.Position;
      foreach (var entry in index.Values)
        if (entry.Offset + entry.Length > package.Length - start) return null;
      // All references stay inside this validated index. Nothing in JSON is
      // passed to the file system, a script engine, a URL or a shell.
      JsonDocument? Document(string key)
      {
        if (!index.TryGetValue(key, out var entry) || entry.Length is <= 0 or > MaxJson) return null;
        token.ThrowIfCancellationRequested();
        package.Position = start + entry.Offset;
        var content = new byte[entry.Length];
        package.ReadExactly(content);
        return JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 48 });
      }
      using var scene = Document("scene.json");
      if (scene is null) return null;
      var root = scene.RootElement;
      var canvas = root.GetProperty("general").GetProperty("orthogonalprojection");
      int width = canvas.GetProperty("width").GetInt32(), height = canvas.GetProperty("height").GetInt32();
      if (!ValidDimensions(width, height)) return null;
      string? image = null;
      foreach (var obj in root.GetProperty("objects").EnumerateArray())
      {
        if (!Visible(obj)) continue;
        // Clocks, particles and visual effects are animated decorations.
        // A second illustration may be essential; let the renderer compose it.
        if (!obj.TryGetProperty("image", out var value)) continue;
        if (image is not null || !Vector(obj, "size", width, height) ||
            !Vector(obj, "origin", width / 2d, height / 2d, 0) ||
            (obj.TryGetProperty("scale", out _) && !Vector(obj, "scale", 1, 1, 1)) ||
            (obj.TryGetProperty("angles", out _) && !Vector(obj, "angles", 0, 0, 0)) ||
            obj.TryGetProperty("parent", out _) ||
            (obj.TryGetProperty("alignment", out var alignment) && alignment.GetString() != "center")) return null;
        image = value.GetString();
        if (image is null || !Relative(image, "models/", ".json")) return null;
      }
      if (image is null) return null;
      using var model = Document(image);
      if (model?.RootElement.GetProperty("material").GetString() is not { } material ||
          !Relative(material, "materials/", ".json")) return null;
      using var shader = Document(material);
      if (shader is null) return null;
      var passes = shader.RootElement.GetProperty("passes");
      if (passes.GetArrayLength() != 1 ||
          passes[0].GetProperty("shader").GetString() is not ("genericimage4" or "genericimage2" or "genericimage")) return null;
      var textures = passes[0].GetProperty("textures");
      if (textures.GetArrayLength() != 1 || textures[0].GetString() is not { } nameOfTexture ||
          !IsLocal(nameOfTexture) || !index.TryGetValue("materials/" + nameOfTexture + ".tex", out var texture)) return null;
      token.ThrowIfCancellationRequested();
      return ReadTexture(reader, start + texture.Offset, texture.Length, width, height, Math.Min(edge, MaxEdge), token);
    }
    catch (Exception e) when (e is IOException or InvalidDataException or JsonException or InvalidOperationException or
      KeyNotFoundException or ArgumentException or FormatException or OverflowException or IndexOutOfRangeException or
      System.Runtime.InteropServices.ExternalException or NotSupportedException)
    { return null; }
  }

  private static bool IsLocal(string value) => value.Length is > 0 and <= 1024 &&
    value[0] != '/' && !value.Contains('\\') && !value.Contains(':') && !value.Any(char.IsControl) &&
    !value.Split('/').Any(part => part is "" or "." or "..");

  private static bool Relative(string value, string prefix, string suffix) => IsLocal(value) &&
    value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);

  private static bool Visible(JsonElement obj)
  {
    if (!obj.TryGetProperty("visible", out var value)) return true;
    if (value.ValueKind == JsonValueKind.Object) value = value.GetProperty("value");
    return value.GetBoolean();
  }

  private static bool Vector(JsonElement obj, string key, params double[] expected)
  {
    var values = obj.GetProperty(key).GetString()?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (values is null || expected.Length != values.Length) return false;
    for (int i = 0; i < values.Length; i++)
      if (!double.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ||
          !double.IsFinite(v) || Math.Abs(v - expected[i]) > .001) return false;
    return true;
  }

  private static bool ValidDimensions(int w, int h) => w is >= 1 and <= 16384 && h is >= 1 and <= 16384 &&
    (long)w * h <= 50_000_000;

  private static BitmapSource? ReadTexture(BinaryReader reader, long offset, int length, int width, int height,
    int edge, CancellationToken token)
  {
    if (length < 87) return null;
    var stream = reader.BaseStream;
    stream.Position = offset;
    Span<byte> header = stackalloc byte[55];
    stream.ReadExactly(header);
    if (!header[..18].SequenceEqual("TEXV0005\0TEXI0001\0"u8) ||
        BinaryPrimitives.ReadInt32LittleEndian(header[34..]) != width ||
        BinaryPrimitives.ReadInt32LittleEndian(header[38..]) != height) return null;
    bool version4 = header[46..].SequenceEqual("TEXB0004\0"u8);
    if ((!version4 && !header[46..].SequenceEqual("TEXB0003\0"u8)) || reader.ReadInt32() != 1) return null;
    int format = reader.ReadInt32();
    if (format is not (2 or 13) || (version4 && reader.ReadInt32() != 0)) return null;
    int levels = reader.ReadInt32();
    if (levels is < 1 or > 16) return null;
    Entry? selected = null;
    int w = width, h = height, selectedW = 0, selectedH = 0;
    long limit = offset + length;
    for (int i = 0; i < levels; i++)
    {
      if (stream.Position + 20 > limit || reader.ReadInt32() != w || reader.ReadInt32() != h ||
          reader.ReadInt32() != 0 || reader.ReadInt32() != 0) return null;
      int size = reader.ReadInt32();
      if (size < 16 || stream.Position + size > limit) return null;
      if (size <= MaxEncoded && (selected is null || Math.Max(w, h) >= edge))
      {
        selected = new(stream.Position, size);
        selectedW = w;
        selectedH = h;
      }
      stream.Position += size;
      w = Math.Max(1, w / 2);
      h = Math.Max(1, h / 2);
    }
    if (selected is not { } level || stream.Position != limit) return null;
    token.ThrowIfCancellationRequested();
    using var encoded = new TextureStream(stream, level.Offset, level.Length);
    Span<byte> signature = stackalloc byte[8];
    encoded.ReadExactly(signature);
    if (format == 2)
    {
      if (signature[0] != 0xff || signature[1] != 0xd8 || signature[2] != 0xff) return null;
      encoded.Seek(-2, SeekOrigin.End);
      encoded.ReadExactly(signature[..2]);
      if (signature[0] != 0xff || signature[1] != 0xd9) return null;
    }
    else if (!signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return null;
    encoded.Position = 0;
    var frame = BitmapFrame.Create(encoded, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat,
      BitmapCacheOption.None);
    if (frame.PixelWidth != selectedW || frame.PixelHeight != selectedH) return null;
    token.ThrowIfCancellationRequested();
    encoded.Position = 0;
    var image = new BitmapImage();
    image.BeginInit();
    image.StreamSource = encoded;
    image.CacheOption = BitmapCacheOption.OnLoad;
    if (Math.Max(selectedW, selectedH) > edge)
    {
      if (selectedW > selectedH) image.DecodePixelWidth = edge;
      else image.DecodePixelHeight = edge;
    }
    image.EndInit();
    image.Freeze();
    token.ThrowIfCancellationRequested();
    return image;
  }

  // WIC may seek while probing a JPEG/PNG. Expose only the validated mip,
  // without copying up to 10 MiB per layer into a retained MemoryStream.
  // Each reader owns its package cursor until OnLoad has detached the frame.
  internal sealed class TextureStream : Stream
  {
    private Stream? _package;
    private readonly long _offset;
    private long _position;

    internal TextureStream(Stream package, long offset, int length)
    {
      if (!package.CanRead || !package.CanSeek || offset < 0 || length <= 0 || length > MaxEncoded ||
          offset > package.Length - length) throw new InvalidDataException("纹理数据超出场景文件范围。");
      _package = package;
      _offset = offset;
      Length = length;
    }

    public override bool CanRead => _package is not null;
    public override bool CanSeek => _package is not null;
    public override bool CanWrite => false;
    public override long Length { get; }
    public override long Position
    {
      get => _position;
      set => Seek(value, SeekOrigin.Begin);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
      ObjectDisposedException.ThrowIf(_package is null, this);
      long start = origin switch
      {
        SeekOrigin.Begin => 0,
        SeekOrigin.Current => _position,
        SeekOrigin.End => Length,
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
      };
      if (offset < -start || offset > Length - start) throw new IOException("纹理读取位置超出范围。");
      return _position = start + offset;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
      ObjectDisposedException.ThrowIf(_package is null, this);
      int count = (int)Math.Min(buffer.Length, Length - _position);
      if (count == 0) return 0;
      if (_package.Position != _offset + _position) _package.Position = _offset + _position;
      int read = _package.Read(buffer[..count]);
      _position += read;
      return read;
    }

    protected override void Dispose(bool disposing)
    {
      _package = null;
      base.Dispose(disposing);
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
  }
}
