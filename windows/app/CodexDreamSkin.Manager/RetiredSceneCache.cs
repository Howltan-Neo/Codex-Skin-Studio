namespace CodexDreamSkin.Manager;

// A sandbox profile can stay locked briefly after the scene worker exits.
// Record only processes whose exit we observed. Never infer ownership from
// the age of a directory, its name, or the absence of a current ticket.
internal static class RetiredSceneCache
{
  private const string Suffix = ".retired";
  private const string Header = "CodexSkinStudio/scene-retired/1/";
  private static bool Linked(FileSystemInfo item) => (item.Attributes & FileAttributes.ReparsePoint) != 0;
  private static bool IsSession(string id) =>
    Guid.TryParseExact(id, "N", out var guid) && id == guid.ToString("N");
  private static bool IsRoot(DirectoryInfo root) =>
    root.Exists && root.Name == "scene-live" && !Linked(root) && root.Parent is { } parent && !Linked(parent);

  internal static async Task CleanAsync(string root, string id)
  {
    if (!IsSession(id) || !IsRoot(new DirectoryInfo(root))) return;
    string directory = Path.Combine(root, id);
    string? retirement = null;
    // The renderer can exit before its file locks disappear. Retry only the
    // generated directory that this instance created, off the UI thread.
    foreach (int wait in new[] { 70, 110, 220, 380, 680 })
    {
      await Task.Delay(wait).ConfigureAwait(false);
      try
      {
        if (!Directory.Exists(directory) || Path.GetDirectoryName(directory) != root ||
            Path.GetFileName(directory) != id || File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)
            || File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) return;
        if (wait == 220) retirement = RetiredSceneCache.Record(root, id);
        Directory.Delete(directory, recursive: true);
        if (retirement is not null) File.Delete(retirement);
        return;
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
  }

  internal static string? Record(string root, string id)
  {
    try
    {
      if (!IsSession(id) || !IsRoot(new DirectoryInfo(root))) return null;
      var marker = Path.Combine(root, id + Suffix);
      using var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
      stream.Write(System.Text.Encoding.ASCII.GetBytes(Header + id));
      return marker;
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
  }

  internal static void Recover(string root)
  {
    try
    {
      var directory = new DirectoryInfo(root);
      if (!IsRoot(directory)) return;
      var cutoff = DateTime.UtcNow.AddHours(-1);
      foreach (var marker in directory.EnumerateFiles("*" + Suffix).Take(32))
      {
        try
        {
          var id = marker.Name[..^Suffix.Length];
          if (!IsSession(id) || marker.Name != id + Suffix || Linked(marker) || marker.LastWriteTimeUtc > cutoff ||
              marker.Length != Header.Length + 32 || File.ReadAllText(marker.FullName) != Header + id) continue;
          var session = new DirectoryInfo(Path.Combine(root, id));
          if (session.Exists)
          {
            if (session.LastWriteTimeUtc > cutoff || !IsRetiredProfile(session, cutoff)) continue;
            var ticket = new FileInfo(Path.Combine(directory.Parent!.FullName, "studio-scene-active.json"));
            if (ticket.Exists && (Linked(ticket) || ticket.Length > 1024 ||
                File.ReadAllText(ticket.FullName).Contains(id, StringComparison.OrdinalIgnoreCase))) continue;
            directory.Refresh();
            session.Refresh();
            if (!IsRoot(directory) || !session.Exists || Linked(session)) continue;
            session.Delete(recursive: true);
          }
          marker.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
      }
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
  }

  // Refuse links, writes since retirement and content not created by the renderer.
  private static bool IsRetiredProfile(DirectoryInfo session, DateTime cutoff)
  {
    if (Linked(session)) return false;
    var pending = new Stack<DirectoryInfo>();
    pending.Push(session);
    int remaining = 4096;
    while (pending.TryPop(out var directory))
    {
      foreach (var item in directory.EnumerateFileSystemInfos())
      {
        if (--remaining < 0 || Linked(item) || item.LastWriteTimeUtc > cutoff) return false;
        if (item is DirectoryInfo folder)
        {
          if (directory == session && folder.Name != "profile") return false;
          pending.Push(folder);
        }
        else if (directory == session && item.Name is not ("first.jpg" or "playing" or "packet-index.json") &&
          !(item.Name.StartsWith("packet-", StringComparison.Ordinal) && item.Name.EndsWith(".json", StringComparison.Ordinal) &&
            item.Name.Length > 12 && item.Name[7..^5].All(char.IsAsciiDigit))) return false;
      }
    }
    return true;
  }
}
