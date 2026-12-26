using System.Security.Cryptography;
using System.Text.Json;
using CodexDreamSkin.Manager;

internal static class WallpaperSwitchTests
{
  internal static void Run(string parent)
  {
    var root = Path.Combine(parent, "switches");
    string Folder(params string[] values) =>
      Directory.CreateDirectory(Path.Combine(root, Path.Combine(values))).FullName;
    var active = Folder("active-theme");
    var themes = Folder("themes");
    var manifest = Path.Combine(active, "theme.json");
    var project = Folder("steamapps", "workshop", "content", "431960", "98765");
    var original = Path.Combine(project, "movie.mp4");
    var scene = Path.Combine(project, "scene.pkg");
    var blank = Path.Combine(root, "blank.png");
    var poster = Path.Combine(Folder("scene-live", Guid.NewGuid().ToString("N")), "first.jpg");
    var jpg = new System.Drawing.Bitmap(100, 60);
    jpg.Save(poster, System.Drawing.Imaging.ImageFormat.Jpeg);
    jpg.Dispose();
    File.WriteAllBytes(scene, [1]);
    File.WriteAllBytes(blank, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAEklEQVR4nGNgGAWjYBSMAggAAAQQAAFVN1rQAAAAAElFTkSuQmCC"));
    File.WriteAllText(manifest, """
      {"schemaVersion":1,"id":"custom","appearance":"none","image":"blank.png","name":"无壁纸",
       "art":{"focusX":0.35,"focusY":0.4},"media":{"type":"image","opacity":0.73,"playbackRate":1},"palette":{}}
      """);
    var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(poster))).ToLowerInvariant();
    var crop = new WallpaperFraming("cover", 1.7, 0.15, 0.6);
    var item = new WallpaperEngineGalleryItem("fixture", "长名字 " + new string('测', 800), "video",
      project, null, original, "reference", Source: "workshop");
    static void Check(bool valid, string scenario)
    {
      if (!valid) throw new Exception(scenario);
      Console.WriteLine("PASS " + scenario);
    }
    JsonElement Active() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(manifest));
    bool Apply(WallpaperFraming? framing = null, CancellationToken token = default) =>
      WallpaperSwitchStore.TryPoster(root, poster, scene, digest, "原画", framing, token);
    void Rejected(Action attempt, string scenario)
    {
      var before = File.ReadAllBytes(manifest);
      var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order().ToArray();
      try { attempt(); throw new Exception("Accepted " + scenario); }
      catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException) { }
      Check(before.SequenceEqual(File.ReadAllBytes(manifest)) &&
        files.SequenceEqual(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order()), scenario);
    }
    Check(Apply(crop) && Active().GetProperty("media").GetProperty("opacity").GetDouble() == 0.73 &&
      Active().GetProperty("wallpaperFramingIdentity").GetString() == WallpaperAppearance.Identity(scene) &&
      WallpaperFraming.Read(Active()) == crop, "empty to validated poster retains crop, source identity and opacity");
    var name = Active().GetProperty("image").GetString()!;
    Check(File.ReadAllBytes(Path.Combine(active, name)).SequenceEqual(File.ReadAllBytes(poster)) &&
      File.ReadAllBytes(Path.Combine(root, "images", name)).SequenceEqual(File.ReadAllBytes(poster)),
      "active and library copies are the exact validated JPEG");
    Rejected(() => WallpaperSwitchStore.TryPoster(root, poster, scene, new string('0', 64), "坏帧", null, default),
      "a replaced first frame never changes the active image");
    Rejected(() => WallpaperSwitchStore.TryPoster(root, poster, scene, digest, "失败帧", crop, default,
      () => throw new IOException("simulated ticket failure")),
      "a lost scene host restores the exact previous manifest and retained files");
    Rejected(() => Apply(null, new CancellationToken(true)), "cancelled staging leaves no orphan files");
    var css = Path.Combine(active, "theme.css");
    File.WriteAllText(css, "/* custom */");
    Check(!Apply() && File.ReadAllText(css) == "/* custom */", "custom CSS requires the existing theme transaction");
    File.Delete(css);
    var journal = Path.Combine(themes, ".theme-replace-" + Guid.NewGuid().ToString("N") + ".json");
    File.WriteAllText(journal, "{}");
    Check(!Apply(), "interrupted imports return to theme recovery");
    File.Delete(journal);
    File.WriteAllBytes(original, new byte[12]);
    Rejected(() => WallpaperSwitchStore.TryVideo(root, item, original, null, default),
      "invalid Workshop video signature preserves the previous selection");
    byte[] sample = [0, 0, 0, 28, 102, 116, 121, 112, 105, 115, 111, 109];
    File.WriteAllBytes(original, sample);
    Check(!WallpaperSwitchStore.TryVideo(root, item with { ProjectDirectory = themes }, original, null, default),
      "Workshop video cannot escape its registered project");
    Check(WallpaperSwitchStore.TryVideo(root, item, original, null, default) &&
      Active().GetProperty("name").GetString() == item.Title && WallpaperFraming.Read(Active()) == WallpaperFraming.Default &&
      Active().GetProperty("media").GetProperty("relativePath").GetString() == "movie.mp4" &&
      !Active().GetProperty("media").TryGetProperty("proxy", out _) &&
      !File.Exists(Path.Combine(active, name)) && File.Exists(Path.Combine(root, "images", name)),
      "direct video removes only the obsolete active copy and restores independent framing");
    Check(Apply() && WallpaperFraming.Read(Active()) == crop && !Active().GetProperty("media").TryGetProperty("source", out _),
      "returning to a scene restores its crop without inheriting the video");
    var cacheName = $"98765-{sample.Length}-{File.GetLastWriteTimeUtc(original).Ticks}-1080p.mp4";
    File.WriteAllBytes(Path.Combine(Folder("media-cache"), cacheName), sample);
    Check(WallpaperSwitchStore.TryVideo(root, item, original, null, default) &&
      Active().GetProperty("media").GetProperty("proxy").GetString() == "media-cache/" + cacheName,
      "valid matching video cache is reused without a transcode");
    Check(WallpaperSwitchStore.TryClear(root, blank, default) && Active().GetProperty("name").GetString() == "无壁纸" &&
      File.Exists(original) && !Directory.EnumerateFiles(root, ".dream-tmp-*", SearchOption.AllDirectories).Any(),
      "clear commits the trusted built-in image and never deletes user media");
    Check(WallpaperSwitchStore.TryLocalAsync(root, original, original, "本地视频", crop, "", "", default)
        .GetAwaiter().GetResult() && Active().GetProperty("media").GetProperty("type").GetString() == "video" &&
        File.ReadAllBytes(Path.Combine(active, Active().GetProperty("image").GetString()!)).SequenceEqual(sample),
      "local video preserves the source, full quality and requested framing");
    var invalid = Path.Combine(root, "invalid.mp4");
    File.WriteAllBytes(invalid, new byte[14]);
    Rejected(() => WallpaperSwitchStore.TryLocalAsync(root, invalid, invalid, "invalid", null, "", "", default)
      .GetAwaiter().GetResult(), "invalid local video leaves the previous selection untouched");
    File.AppendAllText(blank, "modified");
    Rejected(() => WallpaperSwitchStore.TryClear(root, blank, default), "a replaced blank asset is rejected");
  }
}
