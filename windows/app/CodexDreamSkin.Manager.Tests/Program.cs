using System.Diagnostics;
using CodexDreamSkin.Manager;

await ReleaseClientTests.RunAsync();

if (ScenePreviewTests.RunSidecarFixture())
{
  return;
}

var fixture = Directory.CreateTempSubdirectory("dreamskin-workshop-tests-");
try
{
  var startup = Path.Combine(fixture.FullName, "Studio startup.lnk");
  File.WriteAllText(Path.Combine(fixture.FullName, "setup-bootstrap.ps1"), "# fixture");
  bool Startup(bool? desired) => AutoStartManager.ConfigureShortcut(fixture.FullName, startup, desired);
  Check(!Startup(null) && Startup(true) && Startup(null) && Startup(true), "installed startup shortcut is detected and idempotent");
  try
  {
    AutoStartManager.ConfigureShortcut(Path.Combine(fixture.FullName, "other"), startup, false);
    throw new InvalidOperationException("Another installation removed a foreign startup shortcut.");
  }
  catch (IOException) { Check(Startup(null), "other installations cannot remove startup links"); }
  Check(!Startup(false) && !File.Exists(startup), "disabling startup removes the owned link");
  File.Delete(Path.Combine(fixture.FullName, "setup-bootstrap.ps1"));
  var catalog = new WallpaperCatalog();
  var settings = new AppSettings();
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
