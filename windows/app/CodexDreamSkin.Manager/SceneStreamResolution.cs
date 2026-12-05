using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal static class SceneStreamResolution
{
  private const int LongEdge = 1280;
  private const int ShortEdge = 720;
  private const string DefaultResolution = "1280x720";
  private const int MaxEntries = 4096;
  private const int MaxEntryNameBytes = 1024;
  private const int MaxSceneJsonBytes = 4 * 1024 * 1024;

  public static string ForPackage(string packagePath)
  {
    if (TryReadCanvas(packagePath) is not { } canvas || (long)canvas.Width * 9 == (long)canvas.Height * 16)
    {
      return DefaultResolution;
    }
    var portrait = canvas.Height > canvas.Width;
    var maxWidth = portrait ? ShortEdge : LongEdge;
    var maxHeight = portrait ? LongEdge : ShortEdge;
    var scale = Math.Min(1d, Math.Min((double)maxWidth / canvas.Width, (double)maxHeight / canvas.Height));
    var width = Math.Max(2, 2 * (int)Math.Round(canvas.Width * scale / 2));
    var height = Math.Max(2, 2 * (int)Math.Round(canvas.Height * scale / 2));
    return FormattableString.Invariant($"{width}x{height}");
  }

  internal static (int Width, int Height) ForStudioPackage(string packagePath)
  {
    // The producer preserves the author's canvas. Codex performs the final crop
    // independently, so moving the app between portrait and landscape screens
    // never crops the scene before the user can adjust its framing.
    var canvas = TryReadCanvas(packagePath) ?? (Width: 2560, Height: 1440);
    var scale = Math.Min(2560d / Math.Max(canvas.Width, canvas.Height),
      Math.Sqrt(2560d * 1440 / ((double)canvas.Width * canvas.Height)));
    return (Math.Max(2, 2 * (int)Math.Floor(canvas.Width * scale / 2)),
      Math.Max(2, 2 * (int)Math.Floor(canvas.Height * scale / 2)));
  }

  private static (int Width, int Height)? TryReadCanvas(string packagePath)
  {
    try
    {
      using var package = File.OpenRead(packagePath);
      return ReadCanvas(package);
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
    {
      return null;
    }
  }

  private static (int Width, int Height)? ReadCanvas(Stream package)
  {
    // The Workshop package index locates the root scene.json. Only read that
    // entry's metadata; the sidecar still owns loading and rendering the scene.
    using var reader = new BinaryReader(package);
    Span<byte> version = stackalloc byte[8];
    if (reader.ReadInt32() != version.Length)
    {
      return null;
    }
    package.ReadExactly(version);
    if (!version[..4].SequenceEqual("PKGV"u8) || version[4..].IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0)
    {
      return null;
    }

    var entryCount = reader.ReadInt32();
    if (entryCount is < 1 or > MaxEntries)
    {
      return null;
    }
    Span<byte> name = stackalloc byte[MaxEntryNameBytes];
    uint? sceneOffset = null;
    uint sceneLength = 0;
    for (var entry = 0; entry < entryCount; entry++)
    {
      var nameLength = reader.ReadInt32();
      if (nameLength is < 1 or > MaxEntryNameBytes)
      {
        return null;
      }
      var entryName = name[..nameLength];
      package.ReadExactly(entryName);
      var offset = reader.ReadUInt32();
      var length = reader.ReadUInt32();
      if (entryName.SequenceEqual("scene.json"u8))
      {
        if (sceneOffset.HasValue || length is < 1 or > MaxSceneJsonBytes)
        {
          return null;
        }
        sceneOffset = offset;
        sceneLength = length;
      }
    }

    var payloadLength = package.Length - package.Position;
    if (!sceneOffset.HasValue || (long)sceneOffset.Value + sceneLength > payloadLength)
    {
      return null;
    }
    package.Seek(sceneOffset.Value, SeekOrigin.Current);
    var sceneJson = new byte[sceneLength];
    package.ReadExactly(sceneJson);
    using var scene = JsonDocument.Parse(sceneJson);
    var root = scene.RootElement;
    if (root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty("general", out var general) && general.ValueKind == JsonValueKind.Object &&
        general.TryGetProperty("orthogonalprojection", out var projection) && projection.ValueKind == JsonValueKind.Object &&
        projection.TryGetProperty("width", out var widthValue) && widthValue.ValueKind == JsonValueKind.Number &&
        projection.TryGetProperty("height", out var heightValue) && heightValue.ValueKind == JsonValueKind.Number &&
        widthValue.TryGetInt32(out var width) && width > 0 &&
        heightValue.TryGetInt32(out var height) && height > 0)
    {
      return (width, height);
    }
    return null;
  }
}
