using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CodexDreamSkin.Manager;

// The common interactive selections need no theme import, script interpreter
// or transcoder. Leave custom themes, migrations and recovery to the full
// manager-command.ps1 path. A false return is only possible BEFORE publication.
internal static class WallpaperSwitchStore
{
  private const string BlankHash = "50B068E07B4BF235705C19B77DA49FDBBC7E98DDC0A46F1C6659CCA98C963904";
  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
  private static readonly Regex ManagedArt = new(
    @"^art-[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9a-f]{8}\.(jpg|jpeg|webp|png|gif|mp4|webm)\z",
    RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

  private static bool Regular(string path, bool file = true) =>
    WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(path)!, path, file);

  private static void EnsureDirectory(string path)
  {
    if (!Directory.Exists(path))
    {
      if (!Regular(Path.GetDirectoryName(path)!, false)) throw new IOException("壁纸库路径无效。");
      Directory.CreateDirectory(path);
    }
    if (!Regular(path, false)) throw new IOException("壁纸库路径无效。");
  }

  private static bool PlainStore(string root)
  {
    string active = Path.Combine(root, "active-theme"), saved = Path.Combine(root, "themes");
    return File.Exists(Path.Combine(active, "theme.json")) && Directory.Exists(saved) &&
      Regular(active, false) && Regular(saved, false) && !File.Exists(Path.Combine(active, "theme.css")) &&
      !Directory.EnumerateFileSystemEntries(saved, ".theme-replace-*.json").Any();
  }

  // A live host checks the JPEG with the injector's metadata parser before
  // sending its digest through its private stdout. Re-check both copies; the
  // shared directory is not a trusted transport. Never accept arbitrary JPEGs
  // or a caller-provided path as the source of an authenticated blank.
  internal static bool TryPoster(string root, string poster, string source, string? digest,
    string title, WallpaperFraming? framing, CancellationToken token, Action? publishTicket = null)
  {
    if (digest is null || !WallpaperAppearance.ValidIdentity(digest)) return false;
    var relative = Path.GetRelativePath(Path.Combine(root, "scene-live"), poster).Split(Path.DirectorySeparatorChar);
    if (relative.Length != 2 || relative[1] != "first.jpg" || !Guid.TryParseExact(relative[0], "N", out _) ||
        !Path.IsPathFullyQualified(poster) || !Regular(source)) throw new InvalidDataException("场景来源无效。");
    return InstallImage(root, poster, source, digest, title, framing, token, publishTicket);
  }

  internal static bool TryClear(string root, string blank, CancellationToken token) =>
    InstallImage(root, blank, blank, BlankHash, "无壁纸", null, token);

  // Run the bundled metadata parser with a stable, bounded read lease.
  // The same lease remains open until the managed copies have been checked.
  internal static async Task<bool> TryLocalAsync(string root, string file, string source, string title,
    WallpaperFraming? framing, string node, string parser, CancellationToken token)
  {
    if (!PlainStore(root) || !WallpaperCatalog.IsSupported(file) || !Path.IsPathFullyQualified(file) ||
        !Regular(file) || !Regular(source)) return false;
    using var original = File.OpenRead(file);
    bool video = WallpaperCatalog.GetKind(file) == WallpaperKind.Video;
    if (original.Length < 1 || original.Length > (video ? 128 : 10) * 1024 * 1024)
      throw new InvalidDataException("壁纸文件大小超出限制。");
    token.ThrowIfCancellationRequested();
    if (video) CheckVideoHeader(original, file);
    else
    {
      if (!Regular(node) || !Regular(parser)) throw new IOException("壁纸校验组件不可用。");
      var start = new ProcessStartInfo(node) { CreateNoWindow = true, UseShellExecute = false,
        RedirectStandardOutput = true, RedirectStandardError = true };
      start.ArgumentList.Add(parser);
      start.ArgumentList.Add("--check");
      start.ArgumentList.Add(file);
      using var validator = Process.Start(start) ?? throw new IOException("无法启动图片校验。");
      try { await validator.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(8), token).ConfigureAwait(false); }
      catch
      {
        try { if (!validator.HasExited) validator.Kill(); } catch (InvalidOperationException) { }
        throw;
      }
      if (validator.ExitCode != 0) throw new InvalidDataException("图片格式无效或尺寸超出限制。");
    }
    original.Position = 0;
    return InstallCopy(root, original, source, null, title, framing, token, video);
  }

  private static bool InstallImage(string root, string file, string source, string digest,
    string title, WallpaperFraming? framing, CancellationToken token, Action? publishTicket = null)
  {
    if (!PlainStore(root)) return false;
    if (!Regular(file)) throw new IOException("壁纸来源无效。");
    using var original = File.OpenRead(file);
    if (original.Length is < 16 or > 1_500_000) throw new InvalidDataException("壁纸首帧大小无效。");
    return InstallCopy(root, original, source, Convert.FromHexString(digest), title, framing, token, false, publishTicket);
  }

  private static bool InstallCopy(string root, FileStream original, string source, byte[]? expected,
    string title, WallpaperFraming? framing, CancellationToken token, bool video, Action? publishTicket = null)
  {
    var file = original.Name;
    var name = FormattableString.Invariant($"art-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..8]}{Path.GetExtension(file).ToLowerInvariant()}");
    string active = Path.Combine(root, "active-theme", name), images = Path.Combine(root, "images");
    EnsureDirectory(images);
    var archive = Path.Combine(images, name);
    bool ownActive = false, ownArchive = false, published = false;
    // Read the source once, fan out to both destinations and keep the leases
    // until publication. Bound cancellation latency even for large local videos.
    var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(128 * 1024);
    byte[] Digest(Stream input, Stream? first = null, Stream? second = null)
    {
      using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
      input.Position = 0;
      while (true)
      {
        token.ThrowIfCancellationRequested();
        int count = input.Read(buffer, 0, buffer.Length);
        if (count == 0) return sha.GetHashAndReset();
        sha.AppendData(buffer, 0, count);
        first?.Write(buffer, 0, count);
        second?.Write(buffer, 0, count);
      }
    }
    FileStream Verify(string path, byte[] hash)
    {
      var lease = File.OpenRead(path);
      try
      {
        if (!Regular(path) || lease.Length != original.Length ||
            !CryptographicOperations.FixedTimeEquals(Digest(lease), hash))
          throw new IOException("壁纸副本校验失败。");
        return lease;
      }
      catch { lease.Dispose(); throw; }
    }
    try
    {
      token.ThrowIfCancellationRequested();
      byte[] hash;
      using (var first = new FileStream(active, FileMode.CreateNew, FileAccess.Write, FileShare.None))
      {
        ownActive = true;
        using var second = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        ownArchive = true;
        hash = Digest(original, first, second);
      }
      if (expected is not null && !CryptographicOperations.FixedTimeEquals(hash, expected))
        throw new InvalidDataException("场景首帧已变更，请重新应用。");
      using var activeLease = Verify(active, hash);
      using var archiveLease = Verify(archive, hash);
      published = Commit(root, source, title, name, null, framing, token, video, publishTicket);
      return published;
    }
    catch (IncompleteRollbackException)
    {
      // Keep both copies if the previous manifest could not be restored.
      published = true;
      throw;
    }
    finally
    {
      System.Buffers.ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
      if (!published)
      {
        if (ownActive) RemoveCopy(active);
        if (ownArchive) RemoveCopy(archive);
      }
    }
  }

  private static void CheckVideoHeader(FileStream lease, string original)
  {
    if (lease.Length < 12) throw new InvalidDataException("视频文件不完整。");
    Span<byte> header = stackalloc byte[12];
    lease.ReadExactly(header);
    if (Path.GetExtension(original).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
        ? !header[4..8].SequenceEqual("ftyp"u8) : !header[..4].SequenceEqual(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }))
      throw new InvalidDataException("视频格式无效。");
  }

  internal static bool TryVideo(string root, WallpaperEngineGalleryItem item, string original,
    WallpaperFraming? framing, CancellationToken token)
  {
    if (item is not { Source: "workshop", ApplyMode: "reference" } || !PlainStore(root)) return false;
    var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.ProjectDirectory));
    var workshop = Path.GetFileName(directory);
    var parent = Path.GetDirectoryName(directory);
    var relative = Path.GetRelativePath(directory, original);
    if (parent is null || parent.Length > 1024 || relative.Length > 240 ||
        !WallpaperEngineReferenceCatalog.ValidWorkshopVideo(directory, original, relative)) return false;
    var info = new FileInfo(original);
    long size = info.Length, stamp = info.LastWriteTimeUtc.Ticks;
    using var lease = File.OpenRead(original);
    if (lease.Length != size || size is < 12 or > WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes)
      throw new InvalidDataException("工坊视频大小无效。");
    CheckVideoHeader(lease, original);
    var media = new JsonObject {
      ["type"] = "video", ["playbackRate"] = 1, ["opacity"] = 1, ["source"] = "wallpaper-engine-local",
      ["workshopId"] = workshop, ["workshopRoot"] = parent, ["relativePath"] = relative
    };
    // Never block the click on a full transcoding pass. Honor an existing
    // matching cache, otherwise use the verified original at its full quality.
    var proxy = WallpaperEngineReferenceCatalog.FindPreviewProxy(root, item, original);
    if (proxy is not null) media["proxy"] = "media-cache/" + Path.GetFileName(proxy);
    if (!Regular(original) || File.GetLastWriteTimeUtc(original).Ticks != stamp)
      throw new IOException("工坊视频已变更，请刷新壁纸库。");
    return Commit(root, original, item.Title, relative, media, framing, token);
  }

  private static bool Commit(string root, string source, string title, string image, JsonObject? video,
    WallpaperFraming? overrideCrop, CancellationToken token, bool localVideo = false, Action? publishTicket = null)
  {
    if (string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl) || title.Contains('\uFFFD') || title.Contains('锟'))
      return false;
    using var user = WindowsIdentity.GetCurrent();
    var sid = user.User!.Value;
    // Match the script's import and selection mutexes. No awaits inside:
    // Win32 mutex ownership is thread-affine. Only handle a healthy store.
    using var import = new Mutex(false, $@"Local\CodexSkinStudio.{sid}.ThemeImport");
    using var operation = new Mutex(false, $@"Local\CodexSkinStudio.{sid}.Operation");
    if (!Acquire(import, 0)) return false;
    try
    {
      if (!Acquire(operation, 3000)) throw new IOException("正在更新主题，请稍后再试。");
      try
      {
        if (!PlainStore(root) || !Regular(source)) return false;
        var active = Path.Combine(root, "active-theme", "theme.json");
        using var doc = ReadStateFile(active, 1024 * 1024);
        if (doc?.RootElement is not { ValueKind: JsonValueKind.Object } current ||
            !current.TryGetProperty("schemaVersion", out var version) || !version.TryGetInt32(out int v) || v != 1 ||
            !current.TryGetProperty("media", out var oldMedia) || oldMedia.ValueKind != JsonValueKind.Object ||
            !current.TryGetProperty("image", out var previous) || previous.ValueKind != JsonValueKind.String ||
            !current.TryGetProperty("appearance", out var appearance) || appearance.GetString() != "none" ||
            !current.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
            !current.TryGetProperty("art", out var art) || art.ValueKind != JsonValueKind.Object ||
            !oldMedia.TryGetProperty("type", out var type) || type.GetString() is not ("video" or "image"))
          return false;
        var identity = WallpaperAppearance.Identity(source)!;
        string? oldId = current.TryGetProperty("wallpaperFramingIdentity", out var key) &&
          key.ValueKind == JsonValueKind.String ? key.GetString() : null;
        var framingDirectory = Path.Combine(root, "wallpaper-framing");
        EnsureDirectory(framingDirectory);
        if (WallpaperAppearance.ValidIdentity(oldId) && oldId != identity &&
            current.TryGetProperty("wallpaperFraming", out var oldCrop) &&
            WallpaperFraming.ReadPreference(oldCrop) is { } saved)
          SaveCrop(framingDirectory, oldId!, saved);
        var crop = overrideCrop?.Normalize() ?? ReadFraming(root, identity, WallpaperFraming.Default, token);
        JsonObject theme;
        if (video is not null)
        {
          theme = new JsonObject {
            ["schemaVersion"] = 1, ["id"] = "wallpaper-engine-" + video["workshopId"]!.GetValue<string>(),
            ["appearance"] = "none", ["palette"] = new JsonObject(),
            ["art"] = new JsonObject { ["focusX"] = null, ["focusY"] = null, ["safeArea"] = "auto", ["taskMode"] = "auto" },
            ["media"] = video
          };
        }
        else
        {
          // SetWallpaper inherits the active appearance, never a stale media
          // reference or proxy. Per-source looks are resolved by the watcher.
          theme = JsonNode.Parse(current.GetRawText())!.AsObject();
          var old = theme["media"]!.AsObject();
          theme["media"] = new JsonObject { ["type"] = localVideo ? "video" : "image",
            ["playbackRate"] = old["playbackRate"]?.DeepClone() ?? 1, ["opacity"] = old["opacity"]?.DeepClone() ?? 1 };
        }
        theme["name"] = WallpaperTitle.Limit(title.Trim());
        theme["image"] = image;
        theme["wallpaperFramingIdentity"] = identity;
        theme["wallpaperFraming"] = JsonSerializer.SerializeToNode(crop, Json);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(theme);
        if (bytes.Length > 1024 * 1024) throw new InvalidDataException("主题配置过大。");
        token.ThrowIfCancellationRequested();
        AtomicWrite(active, bytes, publishTicket);
        // Nothing after this point may turn a successful publication into a
        // fallback or delete its files. The active crop repairs a failed archive.
        try { SaveCrop(framingDirectory, identity, crop); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        if (!oldMedia.TryGetProperty("source", out _) && previous.GetString() is { Length: < 80 } name &&
            ManagedArt.IsMatch(name) && !name.Equals(image, StringComparison.OrdinalIgnoreCase))
          RemoveCopy(Path.Combine(root, "active-theme", name));
        return true;
      }
      finally { operation.ReleaseMutex(); }
    }
    finally { import.ReleaseMutex(); }
  }

  internal static WallpaperFraming ReadFraming(string root, string identity, WallpaperFraming fallback, CancellationToken token)
  {
    // The active entry is the last committed value, including after an interrupted archive write.
    using var active = ReadStateFile(Path.Combine(root, "active-theme", "theme.json"), 1024 * 1024, optional: true);
    if (active?.RootElement is { ValueKind: JsonValueKind.Object } theme)
    {
      var version = WallpaperFraming.Property(theme, "schemaVersion");
      var image = WallpaperFraming.Property(theme, "image");
      var id = WallpaperFraming.Property(theme, "wallpaperFramingIdentity");
      if (version.ValueKind == JsonValueKind.Number && version.TryGetDouble(out var number) && number == 1 &&
          image.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(image.GetString()) &&
          id.ValueKind == JsonValueKind.String && id.GetString() == identity)
        return WallpaperFraming.Read(theme);
    }

    token.ThrowIfCancellationRequested();
    using var archived = ReadStateFile(Path.Combine(root, "wallpaper-framing", identity + ".json"), 1024);
    return archived is null ? fallback : WallpaperFraming.ReadPreference(archived.RootElement) ?? fallback;
  }

  internal static JsonDocument? ReadStateFile(string path, int limit, bool optional = false)
  {
    try
    {
      if (!WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(path)!, path, file: true))
        throw new InvalidDataException("设置文件路径包含重解析点或不是常规文件。");
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);
      var length = stream.Length;
      if (length is 0 || length > limit) return null;
      var bytes = new byte[(int)length];
      stream.ReadExactly(bytes);
      var offset = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
      return JsonDocument.Parse(bytes.AsMemory(offset));
    }
    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException)
    {
      return null;
    }
    catch (Exception error) when (optional && error is (IOException or UnauthorizedAccessException or InvalidDataException))
    {
      return null;
    }
  }

  private static bool Acquire(Mutex mutex, int ms)
  {
    try { return mutex.WaitOne(ms); }
    catch (AbandonedMutexException) { return true; }
  }

  private static void SaveCrop(string directory, string identity, WallpaperFraming crop)
  {
    var path = Path.Combine(directory, identity + ".json");
    using var old = ReadStateFile(path, 1024);
    if (old is not null && WallpaperFraming.ReadPreference(old.RootElement) == crop) return;
    AtomicWrite(path, JsonSerializer.SerializeToUtf8Bytes(crop, Json));
  }

  private sealed class IncompleteRollbackException(Exception inner)
    : IOException("场景启动失败，原壁纸配置已保留在恢复文件中。", inner);

  private static void AtomicWrite(string path, byte[] bytes, Action? publishTicket = null)
  {
    var directory = Path.GetDirectoryName(path)!;
    var staged = Path.Combine(directory, $".dream-tmp-{Guid.NewGuid():N}.json");
    bool created = false;
    try
    {
      if (!Regular(directory, false)) throw new IOException("无效的壁纸目录。");
      using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
      {
        created = true;
        file.Write(bytes);
        file.Flush(true);
      }
      if (!Regular(staged) || (File.Exists(path) && !Regular(path))) throw new IOException("无效的壁纸配置文件。");
      if (publishTicket is null)
      {
        File.Move(staged, path, overwrite: true);
        created = false;
        return;
      }
      // Keep the exact previous manifest and image until the new host has
      // taken ownership. A lost host must not strand a poster as a live scene.
      var backup = Path.Combine(directory, $".dream-backup-{Guid.NewGuid():N}.json");
      File.Replace(staged, path, backup);
      created = false;
      try { publishTicket(); }
      catch
      {
        try { File.Move(backup, path, overwrite: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new IncompleteRollbackException(error); }
        throw;
      }
      RemoveCopy(backup);
    }
    finally { if (created) RemoveCopy(staged); }
  }

  private static void RemoveCopy(string path)
  {
    try { if (Regular(path)) File.Delete(path); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
  }
}
