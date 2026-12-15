using CodexDreamSkin.Manager;

internal static class SceneWidgetStoreTests
{
  internal static void Run()
  {
    static void Check(bool ok, string message)
    {
      if (!ok) throw new InvalidOperationException(message);
    }
    static void Reject(Action read)
    {
      try { read(); }
      catch (InvalidDataException) { return; }
      throw new InvalidOperationException("Widget data should have been rejected.");
    }

    var edits = new SceneWidgetEdits();
    edits.Enqueue("clock", false);
    edits.Enqueue("audio", true);
    edits.Enqueue("clock", true);
    Check(edits.Count == 2 && edits.Take() == ("audio", true) && edits.Take() == ("clock", true),
      "Fast changes preserve unrelated switches and the final value of each switch.");
    edits.Enqueue("media", true);
    edits.Enqueue("reset", null);
    edits.Enqueue("date", false);
    Check(edits.Count == 2 && edits.Take() == ("reset", (bool?)null) && edits.Take() == ("date", false),
      "Reset supersedes pending changes, never subsequent edits.");
    Console.WriteLine("PASS rapid scene switch edits coalesce without losing reset order");
    var root = Directory.CreateTempSubdirectory("studio-widgets-").FullName;
    try
    {
      string a = WallpaperAppearance.Identity(Path.Combine(root, "A", "scene.pkg"))!;
      string b = WallpaperAppearance.Identity(Path.Combine(root, "B", "scene.pkg"))!;
      string path = Path.Combine(root, "scene-widgets", a + ".json");
      Check(SceneWidgetStore.Read(root, a).Count == 0 && !File.Exists(path), "A fresh wallpaper needs no state file.");
      SceneWidgetStore.Save(root, a, new() { ["datetime"] = false, ["media"] = true });
      SceneWidgetStore.Save(root, b, new() { ["audio"] = true });
      Check(SceneWidgetStore.Revision(root, Path.Combine(root, "A", "scene.pkg")) > 0, "An edit must invalidate its cached frame.");
      var saved = SceneWidgetStore.Read(root, a);
      Check(saved.Count == 2 && saved["media"] && !saved["datetime"], "Options must stay local to one scene.");
      SceneWidgetStore.Save(root, a, new() { ["year"] = true });
      Check(SceneWidgetStore.Read(root, a).Count == 1, "Replacing the sparse settings should remove stale keys.");
      Reject(() => SceneWidgetStore.Save(root, a, new() { ["authorScript"] = true }));
      Reject(() => SceneWidgetStore.Read(root, "../other"));
      foreach (var invalid in new[] { "{\"clock\":true,\"clock\":false}", "{\"audio\":1}", "{\"eval\":true}", "[]", new string(' ', 1025) })
      {
        File.WriteAllText(path, invalid);
        Reject(() => SceneWidgetStore.Read(root, a));
      }
      SceneWidgetStore.Save(root, a, new());
      Check(!File.Exists(path) && SceneWidgetStore.Read(root, b)["audio"], "Reset must clear only this scene.");
    }
    finally { Directory.Delete(root, recursive: true); }
  }
}
