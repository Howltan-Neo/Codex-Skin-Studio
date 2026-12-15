using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexDreamSkin.Manager;

internal static class ScenePosterCacheTests
{
  internal static void Run()
  {
    var root = Path.Combine(Path.GetTempPath(), "SkinStudio-posters-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
      string Key(int n) => ScenePosterCache.FileKey("example.pkg", n, DateTime.UnixEpoch);
      byte[] Encode(int width, int height)
      {
        var b = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null,
          new byte[width * height * 3], width * 3);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(b));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
      }
      if (Key(1) == ScenePosterCache.FileKey("example.pkg", 1, DateTime.UnixEpoch, 42))
        throw new InvalidOperationException("Widget edits must invalidate the preview.");
      var jpeg = Encode(480, 270);
      ScenePosterCache.Save(root, Key(1), jpeg);
      if (ScenePosterCache.Read(root, Key(1)) is not { PixelWidth: 480, PixelHeight: 270, IsFrozen: true } ||
          ScenePosterCache.Read(root, Key(2)) is not null ||
          ScenePosterCache.Read(root, ScenePosterCache.FileKey("example.pkg", 1, DateTime.UnixEpoch.AddTicks(1))) is not null)
        throw new InvalidOperationException("A poster did not round-trip or leaked across revisions.");
      ScenePosterCache.Save(root, Key(2), Encode(513, 10));
      ScenePosterCache.Save(root, "../unrelated.poster", jpeg);
      var folder = Path.Combine(root, "studio-posters");
      if (Directory.GetFiles(folder).Length != 1 || File.Exists(Path.Combine(root, "unrelated.poster")))
        throw new InvalidOperationException("Invalid poster dimensions or file name accepted.");
      var path = Path.Combine(folder, Key(1));
      var changed = File.ReadAllBytes(path);
      changed[0] ^= 1;
      File.WriteAllBytes(path, changed);
      if (ScenePosterCache.Read(root, Key(1)) is not null) throw new InvalidOperationException("Invalid poster digest.");
      File.WriteAllBytes(path, [0xff, 0xd8]);
      if (ScenePosterCache.Read(root, Key(1)) is not null) throw new InvalidOperationException("Short poster read.");
      ScenePosterCache.Save(root, Key(1), jpeg);
      if (ScenePosterCache.Read(root, Key(1)) is null) throw new InvalidOperationException("Cannot regenerate a broken poster.");
      File.WriteAllText(Path.Combine(folder, "unrelated.txt"), "unmanaged");
      for (int i = 2; i <= 132; i++) ScenePosterCache.Save(root, Key(i), jpeg);
      if (Directory.GetFiles(folder, "*.poster").Length != 128 ||
          File.ReadAllText(Path.Combine(folder, "unrelated.txt")) != "unmanaged")
        throw new InvalidOperationException("Poster retention must stay bounded and scoped.");
    }
    finally { Directory.Delete(root, recursive: true); }
  }
}
