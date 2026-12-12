using CodexDreamSkin.Manager;

internal static class RetiredSceneCacheTests
{
  internal static void Run()
  {
    var state = Directory.CreateTempSubdirectory("studio-retired-").FullName;
    var root = Directory.CreateDirectory(Path.Combine(state, "scene-live")).FullName;
    var old = DateTime.UtcNow.AddHours(-3);
    string Session(bool record = true, string file = "first.jpg")
    {
      var id = Guid.NewGuid().ToString("N");
      var session = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
      var profile = Directory.CreateDirectory(Path.Combine(session, "profile")).FullName;
      var frame = Path.Combine(session, file);
      File.WriteAllText(frame, "fixture");
      File.SetLastWriteTimeUtc(frame, old);
      Directory.SetLastWriteTimeUtc(profile, old);
      Directory.SetLastWriteTimeUtc(session, old);
      if (record) File.SetLastWriteTimeUtc(RetiredSceneCache.Record(root, id)!, old);
      return session;
    }
    try
    {
      var stale = Session(file: "packet-31.json");
      var current = Session();
      var unknown = Session(file: "other.txt");
      var legacy = Session(false);
      var bogus = Session();
      var inUse = Session();
      var changed = Session();
      var recent = Session();
      var file = Path.Combine(inUse, "first.jpg");
      File.SetLastWriteTimeUtc(recent + ".retired", DateTime.UtcNow);
      File.SetLastWriteTimeUtc(Path.Combine(changed, "first.jpg"), DateTime.UtcNow);
      File.WriteAllText(bogus + ".retired", "invalid");
      File.SetLastWriteTimeUtc(bogus + ".retired", old);
      var ticket = Path.Combine(state, "studio-scene-active.json");
      File.WriteAllText(ticket, System.Text.Json.JsonSerializer.Serialize(new { id = Path.GetFileName(current) }));
      if (RetiredSceneCache.Record(root, "../other") != null || RetiredSceneCache.Record(state, Guid.NewGuid().ToString("N")) != null)
        throw new Exception("Invalid scene cache identity");
      using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
      {
        RetiredSceneCache.Recover(root);
        if (Directory.Exists(stale) || File.Exists(stale + ".retired") ||
            !new[] { current, unknown, legacy, bogus, changed, recent, inUse }.All(Directory.Exists))
          throw new Exception("Invalid retired scene selection");
      }
      File.Delete(ticket);
      Directory.SetLastWriteTimeUtc(inUse, old);
      RetiredSceneCache.Recover(root);
      if (Directory.Exists(current) || Directory.Exists(inUse) || File.Exists(inUse + ".retired"))
        throw new Exception("Released scene was not recovered");
    }
    finally { Directory.Delete(state, true); }
  }
}
