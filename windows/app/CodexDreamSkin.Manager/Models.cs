using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodexDreamSkin.Manager;

// Display names are independent of paths, playlist names and package IDs.
// Match the Workshop scanner and PowerShell on Unicode scalar boundaries.
internal static class WallpaperTitle
{
  internal const int MaxCodePoints = 2048;

  // An older gallery kept only 120 UTF-16 units. This is a hint for matching
  // the original media identity, never enough on its own to select a source.
  internal static bool IsLegacyPrefix(string? stored, string title) =>
    stored is { Length: 120 } && title.Length > 120 && title.StartsWith(stored, StringComparison.Ordinal);

  // Workshop authors sometimes pad a title with many spaces before a suffix.
  // Ignore the padding for search only, without changing the persisted name.
  internal static bool Matches(string title, string query)
  {
    if (title.Contains(query, StringComparison.CurrentCultureIgnoreCase)) return true;
    if (!title.Contains("  ") && !query.Contains("  ")) return false;
    static string Compact(string s) => System.Text.RegularExpressions.Regex.Replace(s, " {2,}", " ");
    return Compact(title).Contains(Compact(query), StringComparison.CurrentCultureIgnoreCase);
  }

  internal static string Limit(string title, int max = MaxCodePoints)
  {
    if (title.Length <= max) return title;
    int count = 0, end = 0, last = 0;
    foreach (var rune in title.EnumerateRunes())
    {
      if (++count > max) return title[..last] + "…";
      last = end;
      end += rune.Utf16SequenceLength;
    }
    return title;
  }
}

internal enum WallpaperKind
{
  Image,
  Video,
  Scene,
}

internal enum WallpaperSource
{
  Library,
  WallpaperEngine,
}

internal sealed class WallpaperEngineReference
{
  public string WorkshopId { get; set; } = string.Empty;
  public string WorkshopRoot { get; set; } = string.Empty;
  public string RelativePath { get; set; } = string.Empty;
  public string Name { get; set; } = string.Empty;
}

internal sealed record WallpaperItem(
  string Path,
  string Name,
  string Extension,
  WallpaperKind Kind,
  long Length,
  DateTime LastWriteTime,
  WallpaperSource Source = WallpaperSource.Library,
  WallpaperEngineReference? WallpaperEngineReference = null)
{
  public string TypeLabel => Kind switch
  {
    WallpaperKind.Video => "动态壁纸",
    WallpaperKind.Scene => "场景壁纸",
    _ => "静态壁纸",
  };
  public string SourceLabel => Source == WallpaperSource.WallpaperEngine
    ? $"Wallpaper Engine · {TypeLabel}"
    : TypeLabel;
  public string SizeLabel => Length >= 1024L * 1024L
    ? $"{Length / 1024d / 1024d:0.#} MB"
    : $"{Math.Max(1, Length / 1024d):0} KB";
}

internal sealed record SavedTheme(string Id, string Name, WallpaperKind Kind)
{
  public string TypeLabel => Kind switch
  {
    WallpaperKind.Video => "动态壁纸",
    WallpaperKind.Scene => "场景壁纸",
    _ => "静态壁纸",
  };

  public override string ToString() => $"{Name} · {TypeLabel}";
}

internal sealed record WallpaperEngineItem(
  string WorkshopId,
  string Name,
  string WorkshopRoot,
  string ProjectDirectory,
  string RelativePath,
  string MediaPath,
  WallpaperKind Kind,
  long Length)
{
  public string TypeLabel => Kind switch
  {
    WallpaperKind.Video => "动态壁纸",
    WallpaperKind.Scene => "场景壁纸",
    _ => "静态壁纸",
  };

  public string SizeLabel => Length >= 1024L * 1024L
    ? $"{Length / 1024d / 1024d:0.#} MB"
    : $"{Math.Max(1, Length / 1024d):0} KB";

  public override string ToString() => $"{Name} · {TypeLabel} · {SizeLabel}";
}

internal sealed record WallpaperEngineGalleryItem(
  string Id, string Title, string Type, string ProjectDirectory,
  string? PreviewPath, string? ApplyPath, string? ApplyMode, string? ScenePath = null,
  string? Source = null, string? Rating = null, string? PosterPath = null)
{
  public bool CanApply => ApplyMode is not null || ScenePath is not null;
  internal static string MediaIdentity(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes("media:" + Path.GetFullPath(path).ToUpperInvariant())));
  public string TypeLabel => Type switch
  {
    "video" => "视频",
    "scene" => "场景",
    "web" => "网页",
    "slideshow" => "幻灯片",
    "empty" => "无壁纸",
    "application" => "应用程序",
    _ => "图片",
  };
}

internal sealed record WallpaperPlaylist(string Id, string Name, string[] WallpaperIds, int IntervalMinutes, bool Shuffle)
{
  internal const string FavoritesId = "studio-favorites";

  // An edit is tied to one immutable snapshot, including when a record is
  // replaced using "with". Do not serialize this transient token to settings.
  private sealed class Stamp { public string Value { get; } = Guid.NewGuid().ToString("N"); }
  private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WallpaperPlaylist, Stamp> Versions = new();
  internal string EditVersion => Versions.GetValue(this, static _ => new Stamp()).Value;

  public override string ToString() => $"{Name} · {WallpaperIds.Length} 张";
}

internal sealed record PlaylistSnapshot(string Status, int UnresolvedCount);
internal sealed record WallpaperEngineLibrary(WallpaperEngineGalleryItem[] Items, WallpaperPlaylist[] Playlists,
  PlaylistSnapshot? PlaylistSnapshot = null);

internal sealed record CodexWindowIdentity(int Pid, long StartedUtcTicks, nint Window);

internal static class StudioThreadLink
{
  internal static bool TryParse(string? input, out Guid thread)
  {
    const string prefix = "codex://threads/";
    thread = Guid.Empty;
    if (input is null || input.Length > 128) return false;
    var value = input.Trim();
    return value.Length == prefix.Length + 36 && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
      Guid.TryParseExact(value.AsSpan(prefix.Length), "D", out thread) && thread != Guid.Empty;
  }
}

internal sealed record DreamSkinStatus(
  bool WatcherRunning,
  bool CodexRunning,
  bool Paused,
  string? ActiveTheme,
  string? MediaPath,
  WallpaperKind? MediaKind,
  int RevealPercent,
  int? PanelTransparencyPercent = null,
  string? FramingIdentity = null,
  string? ActiveThemeId = null)
{
  internal CodexWindowIdentity? RestartTarget { get; init; }
  internal CodexWindowIdentity? ReconnectTarget { get; init; }
  internal string LaunchLabel => ReconnectTarget is not null ? "重新连接" :
    RestartTarget is not null ? "重启并应用" : ResumeWithSkin ? "恢复并应用" :
    SkinActive ? "重新应用" : CodexRunning ? "带皮肤打开" : "启动 Codex";
  internal bool ResumeWithSkin => WatcherRunning && CodexRunning && Paused;
  internal bool SkinActive => WatcherRunning && CodexRunning && !Paused;
  internal string? AppearanceIdentity => WallpaperAppearance.ValidIdentity(FramingIdentity)
    ? FramingIdentity : ActiveThemeId is { Length: > 0 and <= 80 } id ? WallpaperAppearance.ThemeIdentity(id) : null;

  // A live Studio scene is represented by its committed JPEG first frame.
  // Match only the validated scene source, never a same-named static cover.
  internal bool MayBeScenePoster =>
    WatcherRunning && CodexRunning && !Paused && MediaKind == WallpaperKind.Image &&
    MediaPath is not null && Path.GetExtension(MediaPath).Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
    !string.IsNullOrEmpty(ActiveTheme) && FramingIdentity is { Length: 64 } key && key.All(Uri.IsHexDigit);

  internal bool MatchesScenePoster(WallpaperEngineGalleryItem? item) =>
    MayBeScenePoster &&
    item is { Type: "scene", ScenePath: { } scene } && Path.IsPathFullyQualified(scene) &&
    (item.Title == ActiveTheme || WallpaperTitle.IsLegacyPrefix(ActiveTheme, item.Title)) &&
    FramingIdentity is { Length: 64 } identity &&
    identity.Equals(WallpaperEngineGalleryItem.MediaIdentity(scene), StringComparison.OrdinalIgnoreCase);

  internal WallpaperEngineGalleryItem? MatchPublishedScene(IEnumerable<WallpaperEngineGalleryItem> items) =>
    MayBeScenePoster ? items.FirstOrDefault(MatchesScenePoster) : null;

  // Compare the media, not the display name. A playlist may contain different
  // wallpapers with identical titles. Saved themes can share their source file.
  public bool HasSameWallpaper(DreamSkinStatus other) =>
    (ActiveThemeId is not null || MediaPath is not null || FramingIdentity is not null) &&
    ActiveThemeId == other.ActiveThemeId && FramingIdentity == other.FramingIdentity &&
    string.Equals(MediaPath, other.MediaPath, StringComparison.OrdinalIgnoreCase);

  public string Summary => Paused
    ? CodexRunning
      ? "Codex 已打开 · 壁纸已暂停"
      : "Codex 未打开 · 壁纸已暂停"
    : WatcherRunning
      ? CodexRunning
        ? "Codex 已连接 · 壁纸运行中"
        : "Codex 未打开 · 壁纸服务运行中"
      : CodexRunning
        ? "Codex 已打开 · 壁纸未启动"
        : "Codex 未打开 · 壁纸未启动";

  public string CurrentWallpaperLabel => !string.IsNullOrWhiteSpace(ActiveTheme)
    ? ActiveTheme
    : !string.IsNullOrWhiteSpace(MediaPath)
      ? Path.GetFileNameWithoutExtension(MediaPath)
      : "未设置";
}

internal sealed class AppSettings
{
  public string LibraryPath { get; set; } = string.Empty;
  public string WallpaperSourcePath { get; set; } = string.Empty;
  public bool StartWithWindows { get; set; }
  public bool OpenCodexAtLogin { get; set; }
  public bool PreferExistingCodex { get; set; } = true;
  public int InterfaceTheme { get; set; }
  public int GalleryDensity { get; set; }
  public int GalleryView { get; set; }
  public int GallerySort { get; set; }
  public int PlaylistSort { get; set; } = (int)CodexDreamSkin.Manager.GallerySort.Original;
  public int FavoritesSort { get; set; } = (int)CodexDreamSkin.Manager.GallerySort.Original;
  public bool ApplyOnClick { get; set; }
  public int PreviewWidth { get; set; }
  public bool CompactNavigation { get; set; }
  public int WindowWidth { get; set; }
  public int WindowHeight { get; set; }
  public List<WallpaperEngineReference> WallpaperEngineImports { get; set; } = new();
  public List<WallpaperPlaylist> WallpaperPlaylists { get; set; } = new();
  public WallpaperPlaylist? FavoriteWallpapers { get; set; }
  public string? ActiveWallpaperPlaylist { get; set; }
  public int AllRotationMinutes { get; set; } = 5;
  public bool AllRotationShuffle { get; set; }
  public bool WallpaperRotationEnabled { get; set; }
  public bool FavoriteRotationEnabled { get; set; }
  // Preserve options introduced by a newer Studio when rolling back and upgrading again.
  [JsonExtensionData]
  public Dictionary<string, JsonElement>? AdditionalSettings { get; set; }
}

internal sealed class SettingsStore
{
  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
  };

  private bool _readFailed;
  private bool _loadedExisting;
  public SettingsStore() : this(Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      "CodexSkinStudio",
      "manager-settings.json")) { }

  internal SettingsStore(string settingsPath)
  {
    SettingsPath = settingsPath;
    LaunchGuideShown = File.Exists(LaunchGuideMarker);
  }

  public string SettingsPath { get; }
  // The old passive tip did not offer a shortcut. Key this decision to the
  // feature, independent of the app version and of later shortcut deletion.
  private string LaunchGuideMarker => SettingsPath + ".launch-shortcut-guide-v1-seen";
  internal bool LaunchGuideShown { get; private set; }

  // An upgrade can reopen Studio before the user interacts with it. Recording
  // an informational hint must not rewrite or migrate their personalization.
  internal void MarkLaunchGuideShown(bool persist = true)
  {
    if (LaunchGuideShown) return;
    LaunchGuideShown = true;
    if (!persist) return;
    try
    {
      var directory = new DirectoryInfo(Path.GetDirectoryName(SettingsPath)!);
      for (var current = directory; current is not null; current = current.Parent)
        if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
      directory.Create();
      using var marker = new FileStream(LaunchGuideMarker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
    { /* Read-only or already marked. A hint never prevents launching Studio. */ }
  }

  public AppSettings Load()
  {
    _readFailed = true;
    _loadedExisting = false;
    try
    {
      var file = new FileInfo(SettingsPath);
      if ((File.GetAttributes(SettingsPath) & FileAttributes.ReparsePoint) != 0 || file.Length > 4 * 1024 * 1024)
      {
        return new AppSettings();
      }

      var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions)
        ?? throw new JsonException("Empty settings.");
      if (string.IsNullOrWhiteSpace(settings.LibraryPath))
      {
        settings.LibraryPath = string.Empty;
      }
      settings.AllRotationMinutes = Math.Clamp(settings.AllRotationMinutes, 1, 1440);
      if (settings.GallerySort is < 0 or > 5) settings.GallerySort = 0;
      if (settings.PlaylistSort is < 0 or > 5) settings.PlaylistSort = (int)GallerySort.Original;
      if (settings.FavoritesSort is < 0 or > 5) settings.FavoritesSort = (int)GallerySort.Original;
      settings.WallpaperEngineImports ??= new List<WallpaperEngineReference>();
      settings.WallpaperPlaylists = (settings.WallpaperPlaylists ?? [])
        .Where(item => item is not null && item.Id is { Length: > 0 and <= 64 } &&
          item.Id != WallpaperPlaylist.FavoritesId &&
          item.Name is { Length: > 0 and <= 80 } && item.WallpaperIds is { Length: <= 1000 } &&
          (item.WallpaperIds.Length > 0 || item.Id.StartsWith("steam-", StringComparison.Ordinal)) &&
          item.WallpaperIds.All(id => id is { Length: > 0 and <= 64 }) && item.IntervalMinutes is >= 1 and <= 1440)
        .DistinctBy(item => item.Id).Take(60).ToList();
      if (settings.FavoriteWallpapers is { } favorites)
      {
        settings.FavoriteWallpapers = new WallpaperPlaylist(WallpaperPlaylist.FavoritesId, "收藏",
          (favorites.WallpaperIds ?? []).Where(id => id is { Length: > 0 and <= 64 })
            .Distinct(StringComparer.Ordinal).Take(1000).ToArray(),
          Math.Clamp(favorites.IntervalMinutes, 1, 1440), favorites.Shuffle);
      }
      if (settings.ActiveWallpaperPlaylist == WallpaperPlaylist.FavoritesId)
      {
        settings.FavoriteRotationEnabled = settings.WallpaperRotationEnabled;
        settings.ActiveWallpaperPlaylist = null;
        settings.WallpaperRotationEnabled = false;
      }
      if (settings.FavoriteRotationEnabled && settings.FavoriteWallpapers is { WallpaperIds.Length: > 0 })
        settings.WallpaperRotationEnabled = false;
      else settings.FavoriteRotationEnabled = false;
      _readFailed = false;
      _loadedExisting = true;
      return settings;
    }
    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
    {
      _readFailed = false;
      return new AppSettings();
    }
    catch
    {
      return new AppSettings();
    }
  }

  public void Save(AppSettings settings)
  {
    // Automatic window/playlist saves must not commit fallback values after a failed upgrade read.
    if (_readFailed) throw new IOException("暂时无法读取原有设置，已保留原文件。请稍后重新打开 Studio。");
    var directory = Path.GetDirectoryName(SettingsPath)!;
    Directory.CreateDirectory(directory);
    var temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
      var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions);
      if (bytes.Length > 4 * 1024 * 1024) throw new IOException("设置文件过大，已保留原文件。");
      File.WriteAllBytes(temporary, bytes);
      File.Move(temporary, SettingsPath, _loadedExisting);
      _loadedExisting = true;
    }
    finally
    {
      if (File.Exists(temporary))
      {
        File.Delete(temporary);
      }
    }
  }
}
