using CodexDreamSkin.Manager;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class WallpaperAppearanceTests
{
  internal static async Task RunAsync()
  {
    static void Check(bool ok, string label)
    {
      if (!ok) throw new InvalidOperationException(label);
    }
    Check(WallpaperAppearance.IsGlobal("scene-performance") && WallpaperAppearance.IsGlobal("scene-resolution"), "Scene settings are global");
    var scene = new Dictionary<string, int>();
    foreach (var (mode, fps, resolution) in new[] { (0, 60, 0), (1, 60, 0), (2, 30, 1080), (3, 15, 720) })
    {
      WallpaperAppearance.Apply(scene, "scene-performance", mode);
      Check(scene["scene-performance"] == mode && scene["scene-fps"] == fps && scene["scene-resolution"] == resolution, "Mode updates both limits");
    }
    WallpaperAppearance.Apply(scene, "scene-fps", 45);
    Check(scene["scene-performance"] == 4 && scene["scene-resolution"] == 720, "Manual FPS preserves resolution");
    WallpaperAppearance.Apply(scene, "scene-resolution", 1440);
    WallpaperAppearance.Apply(scene, "scene-performance", 4);
    Check(scene["scene-fps"] == 45 && scene["scene-resolution"] == 1440 && scene["scene-performance"] == 4, "Custom preserves both limits");
    var chrome = new Dictionary<string, int> { ["glass-titlebar"] = 1, ["glass-sidebar"] = 0 };
    Check(WallpaperAppearance.ChromeEnabledCount(chrome) == 2, "Chrome state includes inherited defaults");
    WallpaperAppearance.Apply(chrome, "glass-chrome", 1);
    Check(WallpaperAppearance.ChromeEnabledCount(chrome) == 3 && !chrome.ContainsKey("glass-chrome") &&
      chrome["glass-sidebar"] == 0 && chrome["glass-titlebar"] == 1, "Chrome preview expands without changing defaults");
    WallpaperAppearance.Apply(chrome, "region-titlebar-enabled", 0);
    Check(WallpaperAppearance.ChromeEnabledCount(chrome) == 2, "Individual edits produce a mixed state");
    var root = Directory.CreateTempSubdirectory("studio-looks-").FullName;
    try
    {
      var a = WallpaperAppearance.Identity(Path.Combine(root, "壁纸", "scene.pkg"))!;
      var b = WallpaperAppearance.Identity(Path.Combine(root, "同名", "scene.pkg"))!;
      var theme = WallpaperAppearance.Identity("theme:MyTheme")!;
      Check(a != b && a == WallpaperAppearance.Identity(Path.Combine(root, "壁纸", "SCENE.PKG")) &&
        WallpaperAppearance.ValidIdentity(a) && WallpaperAppearance.ValidIdentity(b), "Use the stable Windows media path");
      Check(theme == Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("theme:MyTheme"))).ToLowerInvariant(),
        "Saved theme identity must match PowerShell and the watcher");
      Check(!WallpaperAppearance.ValidIdentity(a + "/") && !WallpaperAppearance.ValidIdentity("..") &&
        WallpaperAppearance.Identity("entry:missing") is null, "Do not use gallery names or arbitrary paths as keys");
      var folder = Path.Combine(root, "wallpaper-appearance");
      string FileOf(string id) => Path.Combine(folder, id + ".json");
      Dictionary<string, int> Read(string id)
      {
        var defaults = new Dictionary<string, int> { ["palette-mode"] = 1, ["region-user-blur"] = 17 };
        WallpaperAppearance.Load(root, id, defaults);
        return defaults;
      }
      Task Save(string id, string key, int n) => WallpaperAppearance.SaveAsync(root, id, key, n, 1, CancellationToken.None);
      var initial = Read(a);
      Check(!Directory.Exists(folder), "Reading an unedited wallpaper cannot create an appearance profile");
      await Save(a, "region-composer-breathing", 0);
      Check(Read(a)["region-composer-breathing"] == 0 && !Read(b).ContainsKey("region-composer-breathing"),
        "Composer breathing is stored only for the selected wallpaper");
      await Save(a, "region-composer-breathing", 1);
      Check(Read(a)["region-composer-breathing"] == 1, "Composer breathing can be re-enabled");
      await Save(a, "region-composer-breathing", -1);
      Check(!Read(a).ContainsKey("region-composer-breathing"), "Individual reset restores the default");
      await Save(a, "region-composer-breathing", 0);
      await Save(a, "region-user-blur", 6);
      await Save(a, "region-composer-reset", 0);
      Check(!Read(a).ContainsKey("region-composer-breathing") && Read(a)["region-user-blur"] == 6,
        "Composer reset clears breathing without changing other regions");
      await Save(a, "region-user-reset", 0);
      await Save(a, "glass-top-fade", 0);
      await Save(a, "region-titlebar-reset", 0);
      await Save(a, "region-menu-blur", 7);
      await Save(a, "glass-chrome", 1);
      var enabledChrome = Read(a);
      Check(WallpaperAppearance.ChromeEnabledCount(enabledChrome) == 3 && enabledChrome["region-menu-blur"] == 7 &&
        enabledChrome["glass-top-fade"] == 0 && !enabledChrome.ContainsKey("glass-chrome") &&
        WallpaperAppearance.ChromeEnabledCount(Read(b)) == 0, "Chrome saves three regions only for the selected wallpaper");
      using (var profile = JsonDocument.Parse(await File.ReadAllTextAsync(FileOf(a))))
      {
        var settings = profile.RootElement.GetProperty("settings");
        Check(!settings.TryGetProperty("glass-chrome", out _) &&
          new[] { "region-menu-enabled", "region-titlebar-enabled", "region-sidebar-enabled" }
            .All(key => settings.GetProperty(key).GetInt32() == 1), "Persist all three values without a derived field");
      }
      await Save(a, "glass-chrome", 0);
      Check(WallpaperAppearance.ChromeEnabledCount(Read(a)) == 0 && Read(a)["region-menu-blur"] == 7,
        "Turning chrome off preserves other region settings");
      Check(Read(a)["glass-top-fade"] == 0 && !Read(b).ContainsKey("glass-top-fade"),
        "The top fade is independent of the titlebar glass and follows only its own wallpaper");
      await Task.WhenAll(Save(a, "accent-color", 0), Save(b, "accent-color", 0xffffff),
        Save(a, "region-sidebar-gloss", 18), Save(a, "region-user-reset", 0), Save(a, "effect-flip", 1));
      var result = Read(a);
      Check(result["accent-color"] == 0 && result["palette-mode"] == 0 && result["region-sidebar-gloss"] == 18 &&
        result["effect-flip"] == 1 && !result.ContainsKey("region-user-blur"), "Independent properties must survive a concurrent save");
      Check(Read(b)["accent-color"] == 0xffffff && Read(b)["region-user-blur"] == 17 && initial.SequenceEqual(Read(theme)),
        "A look can neither override a different picture nor change defaults");
      Check(new FileInfo(FileOf(a)).Length < 2048 && Directory.GetFiles(folder).Length == 2, "No abandoned temp files or locks");
      var copy = WallpaperAppearance.ThemeIdentity("SavedCopy");
      WallpaperAppearance.SaveThemeCopy(root, a, "SavedCopy");
      Check(Read(copy).SequenceEqual(result), "Save as theme includes all current overrides");
      var staleLease = FileOf(theme) + ".lock";
      File.WriteAllBytes(staleLease, []);
      File.SetLastWriteTimeUtc(staleLease, DateTime.UtcNow.AddHours(-1));
      Task SaveColor(int rgb) => WallpaperAppearance.SaveAsync(root, theme, "accent-color", rgb, 0, CancellationToken.None);
      await SaveColor(0x123456);
      Check(!File.Exists(staleLease), "Recover an empty lease abandoned by a stopped watcher");
      if (OperatingSystem.IsWindows())
      {
        Task replacing;
        using (var reader = File.Open(FileOf(theme), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
          replacing = SaveColor(0x345678);
          await Task.Delay(35);
        }
        await replacing;
        Check(Read(theme)["accent-color"] == 0x345678, "A short read lock must not lose the last color");
        using (var reader = File.Open(FileOf(theme), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
          try { await SaveColor(0x998877); throw new InvalidOperationException("Replaced locked file"); }
          catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        Check(Read(theme)["accent-color"] == 0x345678 && !File.Exists(staleLease) &&
          !Directory.EnumerateFiles(folder, "*.tmp").Any(), "An extended lock must preserve the previous color and release its lease");
      }
      await Save(theme, "accent-color", -1);
      Check(!File.Exists(FileOf(theme)), "Clearing the last custom color removes an empty profile");
      await Save(a, "accent-color", -1);
      Check(!Read(a).ContainsKey("accent-color"), "A second click restores the automatic palette");
      Check(Read(copy)["accent-color"] == 0, "A named theme and its original stay independent");
      await Save(a, "accent-color", 0xaabbcc);
      await Save(a, "palette-mode", 1);
      Check(!Read(a).ContainsKey("accent-color") && Read(a)["palette-mode"] == 1, "Respect native colors");
      await File.WriteAllTextAsync(FileOf(theme),
        """{"version":1,"settings":{"palette-mode":3,"accent-color":66051,"set-reveal":0,"region-menu-blur":7}}""");
      var imported = Read(theme);
      Check(imported["accent-color"] == 0x010203 && imported["set-reveal"] == 0 && imported["palette-mode"] == 3,
        "Read the compact format used in the embedded inspector");
      foreach (var (key, n) in new[] { ("glass-chrome", -1), ("glass-chrome", 2), ("accent-color", 0x1000000), ("region-menu-blur", 25),
        ("region-composer-breathing", -2), ("region-composer-breathing", 2), ("region-user-breathing", 1),
        ("region--blur", 1), ("region-user", 1), ("region-user-blur-extra", 1), ("region-unknown-gloss", 1),
        ("scene-fps", 15), ("unknown", 1) })
      {
        try { await Save(a, key, n); throw new InvalidOperationException("Invalid setting accepted"); }
        catch (ArgumentOutOfRangeException) { }
      }
      foreach (var damaged in new[] { new string('x', 2049), "[]",
        """{"version":1,"settings":{"glass-chrome":1}}""", """{"version":1,"settings":{"effect-flip":2}}""" })
      {
        await File.WriteAllTextAsync(FileOf(theme), damaged);
        Check(Read(theme).SequenceEqual(initial), "A damaged profile must fall back to shared defaults");
        try { await Save(theme, "glass-enabled", 1); throw new InvalidOperationException("Replaced damaged settings"); }
        catch (Exception e) when (e is InvalidDataException or JsonException) { }
        Check(await File.ReadAllTextAsync(FileOf(theme)) == damaged, "Never overwrite invalid input");
      }
    }
    finally { Directory.Delete(root, recursive: true); }
    Console.WriteLine("PASS independent wallpaper looks, atomic writes, named copies and invalid settings");
  }
}
