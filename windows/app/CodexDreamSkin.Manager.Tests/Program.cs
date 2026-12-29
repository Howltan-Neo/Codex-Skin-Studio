using System.Diagnostics;
using System.Text.Json;
using CodexDreamSkin.Manager;

await ReleaseClientTests.RunAsync();
await ReleaseTransferTests.RunAsync();
await WallpaperCatalogCacheTests.RunAsync();
await InventoryLoadCoordinatorTests.RunAsync();
await WallpaperAppearanceTests.RunAsync();
PlaylistSyncTests.Run();
SceneWidgetStoreTests.Run();
GalleryLayoutTests.Run();
GallerySortingTests.Run();
WallpaperNextPreloadTests.Run();
StudioUsageTests.Run();
RetiredSceneCacheTests.Run();
const string threadLink = "codex://threads/01234567-89ab-4def-8123-456789abcdef";
if (!StudioThreadLink.TryParse(threadLink, out var parsedThread) || parsedThread.ToString("D") != threadLink[16..] ||
    new[] { "codex://threads/" + Guid.Empty, threadLink + "?prompt=hello", threadLink + "#other",
      "https://example.org", "file:///C:/tmp", threadLink + "/more", "codex://threads/" + threadLink, "" }
    .Any(value => StudioThreadLink.TryParse(value, out _)))
  throw new InvalidOperationException("Only local, unadorned Codex thread URLs are allowed.");
SceneArtworkTests.Run();
SceneLayersTests.Run();
SceneRawTextureTests.Run();
ScenePosterCacheTests.Run();

var sceneSource = Path.GetFullPath("original/scene.pkg");
var sameTitle = new WallpaperEngineGalleryItem("same", "Same title", "scene", "original", null, null, "preview", sceneSource);
var published = new DreamSkinStatus(true, true, false, sameTitle.Title, "art-new.jpg", WallpaperKind.Image,
  100, FramingIdentity: WallpaperEngineGalleryItem.MediaIdentity(sceneSource));
Check(published.MatchesScenePoster(sameTitle), "A verified live scene can rejoin its own first frame.");
var oldPrefix = new string('山', 120);
var oldPoster = published with { ActiveTheme = oldPrefix };
var fullScene = sameTitle with { Title = oldPrefix + "🌄 原版" };
Check(oldPoster.MatchesScenePoster(fullScene) &&
      !oldPoster.MatchesScenePoster(fullScene with { ScenePath = Path.GetFullPath("other/scene.pkg") }) &&
      !(oldPoster with { ActiveTheme = oldPrefix[..119] }).MatchesScenePoster(fullScene),
  "an upgrade recovers old truncated titles only with the exact source identity");
Check(published.MayBeScenePoster &&
      published.MatchPublishedScene([sameTitle with { ScenePath = Path.GetFullPath("other/scene.pkg") },
        sameTitle with { Type = "picture" }, sameTitle]) == sameTitle &&
      published.MatchPublishedScene([sameTitle with { Title = "different" }]) is null,
  "Tray recovery selects the exact published source even with duplicate gallery titles.");
Check(!(published with { MediaPath = "art.png" }).MayBeScenePoster &&
      !(published with { CodexRunning = false }).MayBeScenePoster &&
      !(published with { WatcherRunning = false }).MayBeScenePoster &&
      !(published with { Paused = true }).MayBeScenePoster &&
      !(published with { FramingIdentity = new string('x', 64) }).MayBeScenePoster &&
      !(published with { FramingIdentity = null }).MayBeScenePoster,
  "Unrelated media, invalid identity, paused or disconnected clients never require a tray lookup.");
Check(!published.MatchesScenePoster(sameTitle with { ScenePath = Path.GetFullPath("duplicate/scene.pkg") }) &&
      !published.MatchesScenePoster(sameTitle with { ScenePath = null }) &&
      !published.MatchesScenePoster(sameTitle with { Type = "video" }) &&
      !(published with { FramingIdentity = null }).MatchesScenePoster(sameTitle) &&
      !(published with { Paused = true }).MatchesScenePoster(sameTitle) &&
      !(published with { WatcherRunning = false }).MatchesScenePoster(sameTitle) &&
      !(published with { MediaKind = WallpaperKind.Video }).MatchesScenePoster(sameTitle),
  "No scene restart from a matching title, stopped or paused session, or unverified poster.");

var playlistDraft = new WallpaperPlaylist("test", "草稿", ["first"], 5, false);
var draftVersion = playlistDraft.EditVersion;
Check(draftVersion.Length == 32 && playlistDraft.EditVersion == draftVersion,
  "Reading an unchanged playlist preserves the draft version.");
Check((playlistDraft with { Shuffle = true }).EditVersion != draftVersion,
  "An independent edit must invalidate an older draft.");
Check(!System.Text.Json.JsonSerializer.Serialize(playlistDraft).Contains("EditVersion", StringComparison.OrdinalIgnoreCase),
  "Playlist draft versions must never become part of a saved profile.");
await ScenePreviewFrameTests.RunAsync();

if (ScenePreviewTests.RunSidecarFixture())
{
  return;
}

CheckWorkspaceTitles();

static void CheckWorkspaceTitles()
{
  var maxTitle = string.Concat(Enumerable.Repeat("🌙", 2048));
  foreach (var size in new[] { 1, 215, 5000 })
  {
    var labels = Enumerable.Repeat(maxTitle, size).Append("短标题").ToArray();
    var snapshot = new
    {
      current = new { title = maxTitle },
      items = labels.Select((title, index) => new { id = $"workshop-{index}", title, type = "scene" }),
    };
    var bytes = new WorkspaceLibraryReply(snapshot, labels).Serialize(new JsonSerializerOptions(JsonSerializerDefaults.Web));
    using var parsed = JsonDocument.Parse(bytes);
    var data = parsed.RootElement.GetProperty("data");
    var items = data.GetProperty("items");
    var first = items[0].GetProperty("title").GetString()!;
    Check(bytes.Length <= 1_500_000 && items.GetArrayLength() == size + 1 &&
      items[size].GetProperty("title").GetString() == "短标题" && items[size].GetProperty("id").GetString() == $"workshop-{size}" &&
      data.GetProperty("current").GetProperty("title").GetString() == maxTitle &&
      (size == 1 ? first == maxTitle : first.EndsWith('…') && !first.Contains('\ufffd')),
      $"workspace keeps every ID and the full current name for {size} long titles in a bounded reply");
  }
}

var fixture = Directory.CreateTempSubdirectory("dreamskin-workshop-tests-");
try
{
  WallpaperSwitchTests.Run(fixture.FullName);
  var config = Path.Combine(fixture.FullName, "manager-settings.json");
  File.WriteAllText(config + ".launch-guide-seen", "");
  var development = new SettingsStore(config);
  development.MarkLaunchGuideShown(persist: false);
  Check(development.LaunchGuideShown && !new SettingsStore(config).LaunchGuideShown,
    "previewing a development build cannot consume the installed upgrade choice");
  var settingsStore = new SettingsStore(config);
  settingsStore.Save(settingsStore.Load());
  File.WriteAllText(config, """{"InterfaceTheme":2,"PreviewWidth":371,"OpenCodexAtLogin":true,"NextVersion":{"mode":7}}""");
  var options = settingsStore.Load();
  Check(options.PreferExistingCodex && !settingsStore.LaunchGuideShown, "an older passive hint does not suppress the new shortcut choice");
  var beforeGuide = File.ReadAllBytes(config);
  settingsStore.MarkLaunchGuideShown();
  settingsStore.MarkLaunchGuideShown();
  Check(new SettingsStore(config).LaunchGuideShown && beforeGuide.SequenceEqual(File.ReadAllBytes(config)),
    "first launch after upgrade marks the guide without touching the original settings bytes");
  options.PreferExistingCodex = false;
  options.WindowWidth = 1200;
  settingsStore.Save(options);
  var kept = new SettingsStore(config).Load();
  Check(!kept.PreferExistingCodex && new SettingsStore(config).LaunchGuideShown, "launch preference and guidance survive reload");
  using (var current = Process.GetCurrentProcess())
    Check(CodexClientViewport.TryPresent(new(0, 0, 0)) == CodexRecallResult.Unavailable &&
      CodexClientViewport.TryPresent(new(current.Id, 0, 1)) == CodexRecallResult.Unavailable &&
      CodexClientViewport.TryPresent(new(current.Id, current.StartTime.ToUniversalTime().Ticks, 1)) == CodexRecallResult.Unavailable,
      "shortcut rejects stale identities and non-Codex processes");
  if (!kept.OpenCodexAtLogin || kept.InterfaceTheme != 2 || kept.PreviewWidth != 371 || kept.WindowWidth != 1200 ||
      kept.AdditionalSettings?["NextVersion"].GetProperty("mode").GetInt32() != 7)
    throw new InvalidOperationException("Upgrade lost Studio options.");
  foreach (var broken in new[] { "null", "{", """{"PreviewWidth":"future"}""" })
  {
    File.WriteAllText(config, broken);
    var fallback = settingsStore.Load();
    try { settingsStore.Save(fallback); throw new InvalidOperationException("Saved fallback settings."); }
    catch (IOException) { }
    if (File.ReadAllText(config) != broken) throw new InvalidOperationException("Overwrote unreadable settings.");
  }
  File.WriteAllText(config, """{"InterfaceTheme":1}""");
  settingsStore.Save(settingsStore.Load());
  if (settingsStore.Load().InterfaceTheme != 1) throw new InvalidOperationException("Retry failed.");
  Console.WriteLine("PASS: Studio preferences survive version changes, read failures and retry.");
  var previewSource = Directory.CreateDirectory(Path.Combine(fixture.FullName, "steamapps", "workshop", "content", "431960", "8721"));
  var proxySource = new FileInfo(Path.Combine(previewSource.FullName, "sample.mp4"));
  File.WriteAllText(proxySource.FullName, "original");
  var mediaCache = Directory.CreateDirectory(Path.Combine(fixture.FullName, "media-cache"));
  var proxy = Path.Combine(mediaCache.FullName, $"8721-{proxySource.Length}-{proxySource.LastWriteTimeUtc.Ticks}-1080p.mp4");
  var previewItem = new WallpaperEngineGalleryItem("workshop:8721", "Preview", "video", previewSource.FullName,
    null, proxySource.FullName, "reference", Source: "workshop");
  string? GetProxy() => WallpaperEngineReferenceCatalog.FindPreviewProxy(fixture.FullName, previewItem, proxySource.FullName);
  Check(GetProxy() is null, "no proxy is generated by gallery browsing");
  File.WriteAllText(proxy, "invalid input");
  Check(GetProxy() is null, "reject cache entry with invalid signature");
  File.WriteAllBytes(proxy, new byte[] { 0, 0, 0, 20, 102, 116, 121, 112, 105, 115, 111, 109 });
  Check(GetProxy() == proxy, "match proxy by original Workshop ID, size and last modification time");
  File.AppendAllText(proxySource.FullName, "changed");
  Check(GetProxy() is null, "changed original invalidates the preview proxy");
  File.Delete(proxySource.FullName);
  Check(GetProxy() is null, "a missing original cannot be replaced by a proxy");
  var startup = Path.Combine(fixture.FullName, "Studio startup.lnk");
  var startupScript = Path.Combine(fixture.FullName, "setup-bootstrap.ps1");
  var loginManager = Path.Combine(Directory.CreateDirectory(Path.Combine(fixture.FullName, "payload")).FullName,
    "CodexSkinStudioManager.exe");
  File.WriteAllText(loginManager, "fixture");
  File.WriteAllText(startupScript, """
    param([switch]$PrepareLogin, [switch]$Silent)
    $ErrorActionPreference = 'Stop'
    if (!$PrepareLogin -or !$Silent) { exit 11 }
    Add-Type -Name ConsoleProbe -Namespace StudioTest -MemberDefinition '[System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern System.IntPtr GetConsoleWindow();'
    if ([StudioTest.ConsoleProbe]::GetConsoleWindow() -ne [IntPtr]::Zero) { exit 12 }
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'login-ready'), 'yes')
    """);
  AutoStartManager.PrepareLogin(fixture.FullName);
  Check(File.Exists(Path.Combine(fixture.FullName, "login-ready")), "login bootstrap runs without a console or UI");
  File.WriteAllText(startupScript, "exit 13");
  try
  {
    AutoStartManager.PrepareLogin(fixture.FullName);
    throw new InvalidOperationException("Login ignored bootstrap failure.");
  }
  catch (IOException e) { Check(e.Message.Contains("13"), "failed login preparation stops startup"); }
  bool Migrate() => AutoStartManager.ConfigureShortcut(fixture.FullName, startup, true, migrateOnly: true);
  Check(!Migrate() && !File.Exists(startup), "startup migration never enables an absent link");
  void InspectLink(string file, string expectedRoot, string expectedArgs, string scenario)
  {
    // Read through Explorer's automation interface, independent of the
    // manager's IShellLinkW implementation. Never print real profile paths.
    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
    object? folder = null, item = null, shortcut = null;
    try
    {
      folder = shell.NameSpace(Path.GetDirectoryName(file));
      item = ((dynamic)folder).ParseName(Path.GetFileName(file));
      shortcut = ((dynamic)item).GetLink;
      dynamic link = shortcut;
      bool target = Path.Combine(expectedRoot, @"payload\CodexSkinStudioManager.exe")
        .Equals((string)link.Path, StringComparison.OrdinalIgnoreCase);
      bool workingDirectory = expectedRoot.Equals((string)link.WorkingDirectory, StringComparison.OrdinalIgnoreCase);
      bool arguments = (string)link.Arguments == expectedArgs;
      Check(target && workingDirectory && arguments,
        $"{scenario} GUI shortcut: target={target}, workingDirectory={workingDirectory}, arguments={arguments}");
    }
    finally
    {
      foreach (var value in new object?[] { shortcut, item, folder, shell })
        if (value is not null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value);
    }
  }
  void InspectLoginLink() => InspectLink(startup, fixture.FullName, "--minimized --windows-login", "Startup");
  bool Startup(bool? desired) => AutoStartManager.ConfigureShortcut(fixture.FullName, startup, desired);
  var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
  WindowsShortcut.Save(startup, powershell, fixture.FullName,
    $"-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File \"{startupScript}\" -LaunchTray", powershell);
  var oldBytes = File.ReadAllBytes(startup);
  Check(Startup(null) && oldBytes.SequenceEqual(File.ReadAllBytes(startup)), "legacy startup detection is read-only");
  Check(!AutoStartManager.ConfigureShortcut(Path.Combine(fixture.FullName, "other"), startup, true, migrateOnly: true)
    && oldBytes.SequenceEqual(File.ReadAllBytes(startup)), "migration leaves unrelated shortcuts intact");
  Check(Migrate() && Migrate(), "legacy startup migrates idempotently");
  InspectLoginLink();
  Check(!Startup(false), "migrated startup can be disabled");
  Check(!Startup(null) && Startup(true) && Startup(null) && Startup(true), "installed startup shortcut is detected and idempotent");
  try
  {
    InspectLoginLink();
    AutoStartManager.ConfigureShortcut(Path.Combine(fixture.FullName, "other"), startup, false);
    throw new InvalidOperationException("Another installation removed a foreign startup shortcut.");
  }
  catch (IOException) { Check(Startup(null), "other installations cannot remove startup links"); }
  Check(!Startup(false) && !File.Exists(startup), "disabling startup removes the owned link");
  var desktopLink = Path.Combine(fixture.FullName, "Codex - 带壁纸启动.lnk");
  void CreateDesktopLink() => AutoStartManager.CreateCodexDesktopShortcut(fixture.FullName, fixture.FullName);
  DesktopShortcutState InspectDesktopLink() => AutoStartManager.InspectCodexDesktopShortcut(fixture.FullName, fixture.FullName);
  Check(InspectDesktopLink() == DesktopShortcutState.Missing && !File.Exists(desktopLink),
    "showing the upgrade choice does not create a desktop shortcut");
  CreateDesktopLink();
  InspectLink(desktopLink, fixture.FullName, "--open-codex", "Desktop");
  var desktopBytes = File.ReadAllBytes(desktopLink);
  Check(InspectDesktopLink() == DesktopShortcutState.Owned && desktopBytes.SequenceEqual(File.ReadAllBytes(desktopLink)),
    "upgrade guide recognizes the installed desktop launcher without rewriting it");
  CreateDesktopLink();
  Check(!File.Exists(startup) && desktopBytes.SequenceEqual(File.ReadAllBytes(desktopLink)),
    "creating a desktop link twice is idempotent and independent from sign-in");
  File.WriteAllBytes(desktopLink, oldBytes);
  Check(InspectDesktopLink() == DesktopShortcutState.Conflict && oldBytes.SequenceEqual(File.ReadAllBytes(desktopLink)),
    "upgrade guide never claims an unrelated desktop link");
  try
  {
    CreateDesktopLink();
    throw new InvalidOperationException("Desktop shortcut overwrote an unrelated link.");
  }
  catch (IOException) { Check(oldBytes.SequenceEqual(File.ReadAllBytes(desktopLink)), "desktop link preserves a foreign shortcut"); }
  File.WriteAllText(desktopLink, "not a shell link");
  Check(InspectDesktopLink() == DesktopShortcutState.Conflict, "unreadable desktop shortcut is not owned");
  try { CreateDesktopLink(); throw new InvalidOperationException("Replaced an unreadable desktop file."); }
  catch (IOException) { Check(File.ReadAllText(desktopLink) == "not a shell link", "unreadable desktop file preserved"); }
  foreach (var (scenario, suffix) in new[] { ("Chinese", "桌面"), ("Korean", "꿈"), ("Supplementary", "🏝️") })
  {
    var app = Directory.CreateDirectory(Path.Combine(fixture.FullName, "Studio " + suffix)).FullName;
    var desktop = Directory.CreateDirectory(Path.Combine(fixture.FullName, "Desktop-" + suffix)).FullName;
    var target = Path.Combine(Directory.CreateDirectory(Path.Combine(app, "payload")).FullName, "CodexSkinStudioManager.exe");
    File.WriteAllText(target, "fixture");
    File.WriteAllText(Path.Combine(app, "setup-bootstrap.ps1"), "# fixture");
    var file = Path.Combine(desktop, "Codex - 带壁纸启动.lnk");
    var login = Path.Combine(app, "Startup.lnk");
    bool SetLogin(bool? enabled) => AutoStartManager.ConfigureShortcut(app, login, enabled);
    void Create() => AutoStartManager.CreateCodexDesktopShortcut(app, desktop);
    DesktopShortcutState Inspect() => AutoStartManager.InspectCodexDesktopShortcut(app, desktop);
    Check(SetLogin(true) && Inspect() == DesktopShortcutState.Missing && !File.Exists(file),
      $"{scenario}: login does not opt into the desktop launcher");
    InspectLink(login, app, "--minimized --windows-login", scenario + " startup");
    var loginBytes = File.ReadAllBytes(login);
    Create();
    InspectLink(file, app, "--open-codex", scenario + " desktop");
    var original = File.ReadAllBytes(file);
    Create();
    Check(Inspect() == DesktopShortcutState.Owned && original.SequenceEqual(File.ReadAllBytes(file)) &&
      loginBytes.SequenceEqual(File.ReadAllBytes(login)) && !SetLogin(false) && !File.Exists(login) && File.Exists(file),
      $"{scenario}: repeated creation and login changes preserve owned shortcuts");
    foreach (var (field, exe, dir, argsValue) in new[] {
      ("target", loginManager, app, "--open-codex"),
      ("directory", target, fixture.FullName, "--open-codex"),
      ("arguments", target, app, "--open-codex --extra"),
    })
    {
      File.Delete(file);
      WindowsShortcut.Save(file, exe, dir, argsValue, exe);
      var foreign = File.ReadAllBytes(file);
      Check(Inspect() == DesktopShortcutState.Conflict, $"{scenario}: different {field} is a conflict");
      try { Create(); throw new InvalidOperationException("Replaced a foreign desktop link."); }
      catch (IOException) { Check(foreign.SequenceEqual(File.ReadAllBytes(file)), $"{scenario}: preserved foreign {field}"); }
    }
  }
  File.Delete(startupScript);
  using var catalog = new WallpaperCatalog();
  var settings = new AppSettings();
  Check(LoginOptions.Read(settings, true) == new LoginOptions(true, false), "existing shortcuts stay tray-only by default");
  var registered = false;
  void Register(bool enabled) => registered = enabled;
  LoginOptions.Apply(settings, registered, new(false, true), Register, _ => { });
  Check(registered && LoginOptions.Read(settings, registered) == new LoginOptions(false, true),
    "Codex login alone creates one startup entry");
  LoginOptions.Apply(settings, registered, new(true, true), Register, _ => { });
  LoginOptions.Apply(settings, registered, new(true, false), Register, _ => { });
  Check(registered && settings.StartWithWindows && !settings.OpenCodexAtLogin,
    "turning off Codex login keeps an independently enabled tray");
  try
  {
    LoginOptions.Apply(settings, registered, default, Register, _ => throw new IOException("fixture"));
    throw new InvalidOperationException("failed login save reported success");
  }
  catch (IOException) { Check(registered && settings.StartWithWindows, "failed save restores login registration"); }
  LoginOptions.Apply(settings, registered, default, Register, _ => { });
  Check(!registered && !settings.OpenCodexAtLogin && !settings.StartWithWindows, "both login settings off remove the entry");
  Check(settings.LibraryPath == "" && (await catalog.LoadSourcesAsync(settings, null, default)).Count == 0,
    "a new profile has no implicit wallpaper library");
  settings.LibraryPath = Path.Combine(fixture.FullName, "offline-library");
  settings.WallpaperSourcePath = Directory.CreateDirectory(Path.Combine(fixture.FullName, "source")).FullName;
  var sourceFile = Path.Combine(settings.WallpaperSourcePath, "external.png");
  File.WriteAllBytes(sourceFile, [0]);
  Check((await catalog.LoadSourcesAsync(settings, null, default)).Single().Path == sourceFile &&
    !Directory.Exists(settings.LibraryPath), "read an external source without creating an offline library");
  settings.LibraryPath = fixture.FullName;
  Check((await catalog.LoadSourcesAsync(settings, "external", default)).Count == 1,
    "overlapping library and source folders show a wallpaper once");

  settings.LibraryPath = Directory.CreateDirectory(Path.Combine(fixture.FullName, "imports")).FullName;
  var importedFile = Path.Combine(settings.LibraryPath, "imported.png");
  File.WriteAllBytes(importedFile, [0]);
  settings.WallpaperSourcePath = "";
  Check((await catalog.LoadSourcesAsync(settings, null, default)).Single().Path == importedFile &&
    File.Exists(sourceFile), "no local source keeps imported wallpapers and leaves source files on disk");

  var workshopRoot = Path.Combine(fixture.FullName, "steamapps", "workshop", "content", "431960");
  var video = Reference("1001", Path.Combine("videos", "wallpaper.mp4"), "Workshop Video");
  var scene = Reference("1002", "scene.pkg", "Workshop Scene");
  var imports = new List<WallpaperEngineReference> { video, scene };
  var videoPath = WriteFixture(video);
  WriteFixture(scene);

  Check(Resolve(imports, out var changed).Count == 2 && !changed, "online imports resolve");
  var originalName = string.Concat(Enumerable.Repeat("🌙", 2046)) + "后缀";
  var named = Reference("1002", "scene.pkg", originalName);
  Check(Resolve([named], out changed, "后缀").Single().Name == originalName && !changed,
    "a 2048-scalar title remains searchable and is not replaced by the scene file name");
  named.Name = "Night train" + new string(' ', 48) + "[4K]";
  Check(Resolve([named], out changed, "TRAIN [4K]").Single().Name == named.Name && !changed,
    "single-space search finds a padded title and preserves its original spacing");
  named.Name = string.Concat(Enumerable.Repeat("🌙", 2049));
  var shortened = Resolve([named], out changed).Single();
  Check(shortened.Name == string.Concat(Enumerable.Repeat("🌙", 2047)) + "…" &&
    shortened.WallpaperEngineReference == named && !changed && named.Name.Length == 4098,
    "an oversized title only shortens its display copy, never the stored reference");
  named.Name = "bad\u0000name";
  Check(Resolve([named], out changed).Single().Name == "scene" && !changed,
    "invalid control characters still use a safe display name");
  var offlineRoot = Path.Combine(fixture.FullName, "offline");
  Directory.Move(workshopRoot, offlineRoot);
  Check(Resolve(imports, out changed).Count == 0 && !changed && imports.SequenceEqual([video, scene]),
    "an offline Workshop hides cards without removing the imports");
  Directory.Move(offlineRoot, workshopRoot);
  var restored = Resolve(imports, out changed, "workshop");
  Check(!changed && restored.Count == 2 &&
    restored.Any(item => item.Kind == WallpaperKind.Video && item.WallpaperEngineReference == video) &&
    restored.Any(item => item.Kind == WallpaperKind.Scene && item.WallpaperEngineReference == scene),
    "restoring the Workshop brings back both original cards");
  Check(Resolve(imports, out changed, "scene").Single().WallpaperEngineReference == scene && !changed &&
    imports.SequenceEqual([video, scene]), "search preserves imports");

  File.Delete(videoPath);
  Check(Resolve(imports, out changed).Single().WallpaperEngineReference == scene && !changed &&
    imports.SequenceEqual([video, scene]), "a missing individual download stays imported");
  WriteFixture(video);
  Check(Resolve(imports, out changed).Count == 2 && !changed, "a redownload restores its card");

  Directory.Move(workshopRoot, offlineRoot);
  var wrongRoot = Reference("1003", "wallpaper.webm", "Wrong root");
  wrongRoot.WorkshopRoot = Path.Combine(fixture.FullName, "not-steamapps", "workshop", "content", "431960");
  var invalidRoot = Reference("1003", "wallpaper.webm", "Invalid path");
  invalidRoot.WorkshopRoot += "\0";
  imports.AddRange([
    wrongRoot,
    invalidRoot,
    Reference("bad-id", "wallpaper.webm", "Invalid ID"),
    Reference("1003", Path.Combine("..", "outside.mp4"), "Traversal"),
    Reference("1003", videoPath, "Absolute media"),
    Reference("1003", "bad?.mp4", "Invalid file name"),
    Reference("1003", "wallpaper.mp4:extra.mp4", "Alternate data stream"),
    Reference("1003", "preview.png", "Unsupported media"),
    null!,
  ]);
  Check(Resolve(imports, out changed).Count == 0 && changed && imports.SequenceEqual([video, scene]),
    "invalid references are pruned even while the legitimate Workshop is offline");
  Check(Resolve(imports, out changed).Count == 0 && !changed,
    "repeated offline refreshes leave the retained imports unchanged");
  Directory.Move(offlineRoot, workshopRoot);

  var directoryMedia = Reference("1003", "wallpaper.webm", "Directory");
  Directory.CreateDirectory(Path.Combine(workshopRoot, directoryMedia.WorkshopId, directoryMedia.RelativePath));
  imports.Add(directoryMedia);
  Check(Resolve(imports, out changed).Count == 2 && changed && imports.SequenceEqual([video, scene]),
    "a directory cannot be registered as a media file");

  var outsideDirectory = Directory.CreateDirectory(Path.Combine(fixture.FullName, "outside"));
  File.WriteAllText(Path.Combine(outsideDirectory.FullName, "wallpaper.webm"), "fixture");
  var redirected = Reference("1004", "wallpaper.webm", "Redirected");
  var projectDirectory = Path.Combine(workshopRoot, redirected.WorkshopId);
  CreateDirectoryLink(projectDirectory, outsideDirectory.FullName);
  try
  {
    imports.Add(redirected);
    Check(Resolve(imports, out changed).Count == 2 && changed && imports.SequenceEqual([video, scene]),
      "a redirected project directory is pruned");
    var missingRedirected = Reference("1004", "missing.webm", "Redirected missing");
    imports.Add(missingRedirected);
    Check(Resolve(imports, out changed).Count == 2 && changed && imports.SequenceEqual([video, scene]),
      "a missing leaf does not hide a redirected project directory");
  }
  finally
  {
    Directory.Delete(projectDirectory);
  }

  WallpaperEngineReference Reference(string id, string relativePath, string name) => new()
  {
    WorkshopId = id,
    WorkshopRoot = workshopRoot,
    RelativePath = relativePath,
    Name = name,
  };

  string WriteFixture(WallpaperEngineReference reference)
  {
    var path = Path.Combine(reference.WorkshopRoot, reference.WorkshopId, reference.RelativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, "fixture");
    return path;
  }
}
finally
{
  fixture.Delete(recursive: true);
}

CoverTests.Run(CreateDirectoryLink);
LayoutTests.Run();
ThemeSwitchTests.Run();
WallpaperEyedropperTests.Run();
SceneStreamResolutionTests.Run();
CheckWebmPreview();
ScenePreviewTests.Run();

static IReadOnlyList<WallpaperItem> Resolve(
  List<WallpaperEngineReference> imports, out bool changed, string? search = null) =>
  WallpaperEngineReferenceCatalog.ResolveAndPrune(imports, search, out changed);

static void CheckWebmPreview()
{
  var path = Path.Combine(AppContext.BaseDirectory, "studio-color-bars.webm");
  var frames = new HashSet<string>();
  using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
  try
  {
    new MediaFoundationPreview().Play(path, frame =>
    {
      Check(frame.PixelWidth == 64 && frame.PixelHeight == 36, "native VP8 frame dimensions");
      var pixels = new byte[64 * 36 * 4];
      frame.CopyPixels(pixels, 64 * 4, 0);
      frames.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
      if (frames.Count >= 3) timeout.Cancel();
    }, timeout.Token);
  }
  catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
  Check(frames.Count >= 3, "native VP8 preview decodes consecutive distinct frames");

  var restored = new MediaFoundationPreview();
  var position = TimeSpan.FromMilliseconds(150);
  using var firstFrame = new CancellationTokenSource(TimeSpan.FromSeconds(8));
  try { restored.Play(path, _ => firstFrame.Cancel(), firstFrame.Token, position); }
  catch (OperationCanceledException) when (firstFrame.IsCancellationRequested) { }
  Check(restored.Position >= position && restored.Position < position + TimeSpan.FromMilliseconds(100),
    "restored video preview starts on the requested frame or its successor");
}

static void Check(bool condition, string message)
{
  if (!condition)
  {
    throw new InvalidOperationException(message);
  }
  Console.WriteLine($"PASS {message}");
}

static void CreateDirectoryLink(string path, string target)
{
  // Junctions exercise reparse-point rejection without granting symlink privileges.
  var startInfo = new ProcessStartInfo
  {
    FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
    Arguments = "/d /c mklink /J \"%DREAMSKIN_TEST_JUNCTION%\" \"%DREAMSKIN_TEST_TARGET%\"",
    RedirectStandardOutput = true,
    UseShellExecute = false,
  };
  startInfo.Environment["DREAMSKIN_TEST_JUNCTION"] = path;
  startInfo.Environment["DREAMSKIN_TEST_TARGET"] = target;
  using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start mklink.");
  process.StandardOutput.ReadToEnd();
  process.WaitForExit();
  Check(process.ExitCode == 0, "created isolated junction fixture");
}
