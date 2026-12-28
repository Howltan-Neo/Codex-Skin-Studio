using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

// Same identity and sparse action map as studio-session.mjs. One small file per
// edited source, independent of its title, preview, playlist and current frame.
internal static class WallpaperAppearance
{
  private const int Limit = 2048;
  private static readonly string[] RegionFields = ["enabled", "blur", "gloss", "transparency"];
  private static readonly string[] ChromeKeys = ["region-menu-enabled", "region-titlebar-enabled", "region-sidebar-enabled"];
  internal static int ChromeEnabledCount(IReadOnlyDictionary<string, int> values) =>
    ChromeKeys.Count(key => values.GetValueOrDefault(key, values.GetValueOrDefault(
      key == "region-sidebar-enabled" ? "glass-sidebar" : "glass-titlebar", 0)) == 1);
  internal static string ThemeIdentity(string id) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("theme:" + id))).ToLowerInvariant();

  internal static string? Identity(string? key)
  {
    if (string.IsNullOrWhiteSpace(key)) return null;
    if (key.StartsWith("theme:", StringComparison.Ordinal)) return ThemeIdentity(key[6..]);
    return Path.IsPathFullyQualified(key) ? WallpaperEngineGalleryItem.MediaIdentity(key).ToLowerInvariant() : null;
  }

  internal static bool ValidIdentity(string? key) =>
    key is { Length: 64 } && key.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

  internal static bool IsGlobal(string key) => key is "set-panel-scale" or "scene-fps" or "scene-resolution" or "scene-performance" or "paused" or "focused";
  private static bool Regional(string key, int value, bool allowReset)
  {
    if (!key.StartsWith("region-", StringComparison.Ordinal) || key.Length > 36) return false;
    var binding = key.AsSpan("region-".Length);
    int dash = binding.IndexOf('-');
    if (dash < 1 || binding[..dash] is not ("sidebar" or "menu" or "titlebar" or "composer" or "assistant" or "user"))
      return false;
    return binding[(dash + 1)..] switch
    {
      "reset" => allowReset && value == 0,
      "enabled" => value is >= -1 and <= 1,
      "breathing" when binding[..dash] is "composer" => value is >= -1 and <= 1,
      "blur" => value is >= -1 and <= 24,
      "gloss" or "transparency" => value is >= -1 and <= 100,
      _ => false,
    };
  }

  private static bool Valid(string key, int value, bool allowCommands = false) => key switch
  {
    "glass-chrome" => allowCommands && value is 0 or 1,
    "accent-color" => value is >= -1 and <= 0xffffff,
    "palette-mode" => value is >= 0 and <= 3,
    "effect-blur" or "glass-blur" => value is >= 0 and <= 24,
    "effect-brightness" => value is >= 25 and <= 175,
    "effect-contrast" => value is >= 50 and <= 150,
    "effect-saturation" => value is >= 0 and <= 200,
    "effect-dim" => value is >= 0 and <= 80,
    "effect-flip" or "glass-enabled" or "glass-sidebar" or "glass-titlebar" or "glass-top-fade" => value is 0 or 1,
    "glass-gloss" or "set-reveal" or "set-transparency" => value is >= 0 and <= 100,
    _ => Regional(key, value, allowCommands),
  };

  internal static void Apply(IDictionary<string, int> values, string key, int value)
  {
    if (key == "glass-chrome")
    {
      if (value is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(value));
      foreach (var regionKey in ChromeKeys) values[regionKey] = value;
      return;
    }
    if (key == "scene-performance")
    {
      if (value is >= 0 and <= 3)
      {
        values["scene-fps"] = value switch { 2 => 30, 3 => 15, _ => 60 };
        values["scene-resolution"] = value switch { 2 => 1080, 3 => 720, _ => 0 };
      }
    }
    else if (key is "scene-fps" or "scene-resolution") values["scene-performance"] = 4;
    if (key == "accent-color")
    {
      if (value < 0) { values.Remove(key); return; }
      if (values.TryGetValue("palette-mode", out var mode) && mode == 1) values["palette-mode"] = 0;
    }
    if (key == "palette-mode" && value == 1) values.Remove("accent-color");
    if (key.StartsWith("region-", StringComparison.Ordinal))
    {
      if (key.EndsWith("-reset", StringComparison.Ordinal))
      {
        foreach (var field in RegionFields) values.Remove(key[..^5] + field);
        if (key == "region-composer-reset") values.Remove("region-composer-breathing");
        return;
      }
      if (value == -1) { values.Remove(key); return; }
    }
    values[key] = value;
  }

  private static string FileFor(string root, string identity)
  {
    if (!ValidIdentity(identity)) throw new ArgumentException("无效的壁纸标识。", nameof(identity));
    return Path.Combine(root, "wallpaper-appearance", identity + ".json");
  }

  private static void CheckPath(string path, bool file)
  {
    if (!WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(path)!, path, file))
      throw new InvalidDataException("壁纸外观目录或文件不能使用链接。");
  }

  private static Dictionary<string, int> Read(string file)
  {
    var result = new Dictionary<string, int>(StringComparer.Ordinal);
    try
    {
      CheckPath(file, true);
      // ReadExactly already has a bounded destination, so no second 4 KiB
      // stream buffer is needed for each small look or quick selection.
      using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);
      if (stream.Length is <= 0 or > Limit) throw new InvalidDataException("壁纸外观文件大小无效。");
      var bytes = new byte[(int)stream.Length];
      stream.ReadExactly(bytes);
      using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 3 });
      var root = document.RootElement;
      if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
          !root.TryGetProperty("version", out var version) ||
          version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 1 ||
          !root.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
        throw new InvalidDataException("无法识别壁纸外观设置。");
      foreach (var property in settings.EnumerateObject())
      {
        string key = property.Name;
        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var n) ||
            !Valid(key, n) || !result.TryAdd(key, n))
          throw new InvalidDataException("壁纸外观设置无效。");
      }
    }
    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
    return result;
  }

  internal static void Load(string root, string? identity, IDictionary<string, int> values)
  {
    if (identity is null) return;
    try
    {
      var file = FileFor(root, identity);
      if (!File.Exists(file)) return;
      foreach (var (key, n) in Read(file)) Apply(values, key, n);
    }
    catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
    {
      // Damaged settings affect only this picture. Do not overwrite them on read.
    }
  }

  // Share an exclusive create lock with the embedded editor. No child process,
  // image decode, full-library serialization or disk write on pointer movement.
  internal static Task SaveAsync(string root, string identity, string key, int value, int baseMode, CancellationToken token) =>
    Task.Run(async () =>
    {
      if (!Valid(key, value, allowCommands: true)) throw new ArgumentOutOfRangeException(nameof(value));
      var file = FileFor(root, identity);
      var directory = Path.GetDirectoryName(file)!;
      CheckPath(root, false);
      Directory.CreateDirectory(directory);
      CheckPath(directory, false);
      using var lease = await AcquireAsync(file + ".lock", token).ConfigureAwait(false);
      for (int attempt = 0; ; attempt++)
      {
        token.ThrowIfCancellationRequested();
        try
        {
          SaveLocked(file, key, value, baseMode, token);
          return;
        }
        catch (Exception error) when (attempt < 5 && error is IOException or UnauthorizedAccessException &&
          (error.HResult & 0xffff) is 5 or 32 or 33)
        {
          // A reader can briefly block replacement on Windows. Hold the lease
          // and revalidate the file on retry, without waiting on the UI thread.
          await Task.Delay(5 << attempt, token).ConfigureAwait(false);
          CheckPath(directory, false);
        }
      }
    }, token);

  private static void SaveLocked(string file, string key, int value, int baseMode, CancellationToken token)
  {
    var settings = Read(file);
    if (key == "glass-chrome")
    {
      if (ChromeKeys.All(regionKey => settings.TryGetValue(regionKey, out var stored) && stored == value)) return;
      Apply(settings, key, value);
    }
    else if (key.EndsWith("-reset", StringComparison.Ordinal))
    {
      // -1 also removes a regional value inherited from the legacy defaults.
      foreach (var field in RegionFields) settings[key[..^5] + field] = -1;
      if (key == "region-composer-reset") settings["region-composer-breathing"] = -1;
    }
    else if (key == "accent-color" && value == -1)
    {
      if (!settings.Remove(key)) return;
    }
    else
    {
      if (settings.TryGetValue(key, out var stored) && stored == value) return;
      if (key == "accent-color" && settings.GetValueOrDefault("palette-mode", baseMode) == 1) settings["palette-mode"] = 0;
      if (key == "palette-mode" && value == 1) settings.Remove("accent-color");
      settings[key] = value;
    }
    token.ThrowIfCancellationRequested();
    if (settings.Count == 0) File.Delete(file);
    else Write(file, settings, overwrite: true);
  }

  private static void Write(string file, Dictionary<string, int> settings, bool overwrite)
  {
    var bytes = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, settings });
    if (bytes.Length > Limit) throw new InvalidDataException("壁纸外观设置过大。");
    var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
    var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1);
    try
    {
      using (stream) stream.Write(bytes);
      File.Move(temp, file, overwrite);
    }
    catch { File.Delete(temp); throw; }
  }

  // Saving the current look as a named theme creates an independent snapshot.
  // No appearance data is embedded in an imported or exported theme package.
  internal static void SaveThemeCopy(string root, string? source, string themeId)
  {
    if (!ValidIdentity(source)) return;
    var original = FileFor(root, source!);
    if (!File.Exists(original)) return;
    var settings = Read(original);
    if (settings.Count != 0) Write(FileFor(root, ThemeIdentity(themeId)), settings, overwrite: false);
  }

  private static async Task<FileStream> AcquireAsync(string path, CancellationToken token)
  {
    for (int attempt = 0; ; attempt++)
    {
      token.ThrowIfCancellationRequested();
      try
      {
        var mode = FileMode.CreateNew;
        if (attempt == 1)
        {
          var file = new FileInfo(path);
          if (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 && file.Length == 0 &&
              file.LastWriteTimeUtc < DateTime.UtcNow.AddMinutes(-10))
          {
            // Reclaim only an empty, abandoned Node lease. Exclusive access
            // still prevents entry while another process owns the file.
            mode = FileMode.Open;
          }
        }
        return new FileStream(path, mode, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
      }
      catch (Exception error) when (attempt < 30 && error is IOException or UnauthorizedAccessException)
      { await Task.Delay(12, token).ConfigureAwait(false); }
    }
  }
}
