using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

// Only expensive scene compositions are persisted. A catalog refresh or
// restart should never need another browser process for an unchanged poster.
// No user path, title or original asset is written to this cache.
internal static class ScenePosterCache
{
  private const int MaxBytes = 192 * 1024;
  private const int MaxFiles = 128;
  private const int MaxStorage = 8 * 1024 * 1024;
  private const string Folder = "studio-posters";
  private const string Extension = ".poster";
  private static readonly object Gate = new();

  internal static string FileKey(string path, long length, DateTime stamp, long widgetRevision = 0)
  {
    string input = FormattableString.Invariant($"poster-v2|{path.ToUpperInvariant()}|{length}|{stamp.Ticks}|{widgetRevision}");
    return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))) + Extension;
  }

  private static bool OwnName(string key) => key.Length == 64 + Extension.Length &&
    key.EndsWith(Extension, StringComparison.Ordinal) && key.AsSpan(0, 64).IndexOfAnyExcept("0123456789ABCDEF") < 0;

  private static bool Regular(string directory) =>
    WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(directory)!, directory, file: false);

  private static bool IsSmallJpeg(ReadOnlySpan<byte> data)
  {
    if (data.Length is < 16 or > MaxBytes || data[0] != 0xff || data[1] != 0xd8 ||
        data[^2] != 0xff || data[^1] != 0xd9) return false;
    // Check encoded dimensions before instantiating the WIC decoder, even
    // when the file's integrity check succeeded.
    for (int p = 2; p + 4 <= data.Length;)
    {
      if (data[p++] != 0xff) return false;
      byte marker = data[p++];
      int length = BinaryPrimitives.ReadUInt16BigEndian(data[p..]);
      if (length < 2 || p + length > data.Length) return false;
      if (marker is 0xc0 or 0xc1 or 0xc2)
      {
        if (length < 8 || data[p + 2] != 8) return false;
        int height = BinaryPrimitives.ReadUInt16BigEndian(data[(p + 3)..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(data[(p + 5)..]);
        return width is >= 2 and <= 512 && height is >= 2 and <= 512;
      }
      if (marker is not (0xdb or 0xc4 or 0xdd or 0xfe or >= 0xe0 and <= 0xef)) return false;
      p += length;
    }
    return false;
  }

  internal static BitmapSource? Read(string stateRoot, string key)
  {
    if (!OwnName(key)) return null;
    try
    {
      var directory = Path.Combine(stateRoot, Folder);
      string? path = WallpaperEngineReferenceCatalog.GetBoundedFile(directory, Path.Combine(directory, key), MaxBytes + 32);
      if (path is null) return null;
      using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
      if (file.Length is < 48 or > MaxBytes + 32) return null;
      Span<byte> hash = stackalloc byte[32];
      file.ReadExactly(hash);
      var data = new byte[file.Length - 32];
      file.ReadExactly(data);
      if (!IsSmallJpeg(data) || !SHA256.HashData(data).AsSpan().SequenceEqual(hash)) return null;
      using var stream = new MemoryStream(data, writable: false);
      var jpeg = new JpegBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
      if (jpeg.Frames.Count != 1) return null;
      var image = jpeg.Frames[0];
      if (image.PixelWidth is < 2 or > 512 || image.PixelHeight is < 2 or > 512) return null;
      image.Freeze();
      return image;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
      NotSupportedException or InvalidOperationException or FormatException or System.Runtime.InteropServices.ExternalException)
    { return null; }
  }

  internal static void Save(string stateRoot, string key, byte[] jpeg)
  {
    if (!OwnName(key) || !IsSmallJpeg(jpeg)) return;
    try
    {
      lock (Gate)
      {
        if (!Regular(stateRoot)) return;
        string directory = Path.Combine(stateRoot, Folder);
        Directory.CreateDirectory(directory);
        if (!Regular(directory)) return;
        var files = new DirectoryInfo(directory).EnumerateFiles("*" + Extension)
          .Take(MaxFiles * 2 + 1).ToArray();
        if (files.Length > MaxFiles * 2 || files.Any(f => !OwnName(f.Name) ||
          (f.Attributes & FileAttributes.ReparsePoint) != 0 || f.Length > MaxBytes + 32)) return;
        string target = Path.Combine(directory, key);
        var entries = files.Where(f => !string.Equals(f.Name, key, StringComparison.Ordinal)).OrderBy(f => f.LastWriteTimeUtc).ToArray();
        long bytes = entries.Sum(f => f.Length) + jpeg.Length + 32;
        int count = entries.Length + 1;
        foreach (var old in entries)
        {
          if (count <= MaxFiles && bytes <= MaxStorage) break;
          bytes -= old.Length;
          count--;
          old.Delete();
        }
        string incoming = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
          using (var file = new FileStream(incoming, FileMode.CreateNew, FileAccess.Write, FileShare.None))
          {
            created = true;
            file.Write(SHA256.HashData(jpeg));
            file.Write(jpeg);
          }
          File.Move(incoming, target, overwrite: true);
          created = false;
        }
        finally { if (created) File.Delete(incoming); }
      }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    { /* A read-only or busy cache must not block a preview. */ }
  }
}
