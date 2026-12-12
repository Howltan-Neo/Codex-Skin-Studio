namespace CodexDreamSkin.Manager;

internal static class WallpaperCatalogCacheTests
{
  public static async Task RunAsync()
  {
    var directory = Directory.CreateTempSubdirectory("dreamskin-catalog-cache-");
    var moved = directory.FullName + "-moved";
    try
    {
      using var catalog = new WallpaperCatalog();
      var settings = new AppSettings { LibraryPath = directory.FullName, WallpaperSourcePath = "" };
      var old = Path.Combine(directory.FullName, "unique-oldest.png");
      File.WriteAllBytes(old, [0]);
      File.SetLastWriteTime(old, DateTime.Now.AddDays(-2));
      for (var i = 0; i < 510; i++)
        File.WriteAllBytes(Path.Combine(directory.FullName, $"other-{i:D3}.png"), [0]);
      var first = await catalog.LoadSourcesAsync(settings, null, default, refresh: false);
      Check(first.Count == 500 && first.All(item => item.Path != old), "fixture starts outside first 500");
      var whole = await catalog.LoadSourcesAsync(settings, null, default, maxResults: int.MaxValue);
      Check(whole.Count == 511 && whole[^1].Path == old, "virtualized library includes every page");
      Check(ReferenceEquals(whole, await catalog.LoadSourcesAsync(settings, null, default, maxResults: int.MaxValue)),
        "unchanged full inventory shares the same read-only snapshot");
      var cacheField = typeof(WallpaperCatalog).GetField("_items",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
      var cached = cacheField.GetValue(catalog);
      var scanned = await catalog.LoadAsync(directory.FullName, null);
      Check(first.Select(item => item.Path).SequenceEqual(scanned.Select(item => item.Path)), "sorting matches direct scanning");
      var search = await catalog.LoadSourcesAsync(settings, "unique-oldest", default, refresh: false);
      Check(search.Count == 1 && search[0].Path == old, "search covers the full cached inventory");
      Check(cached is not null && ReferenceEquals(cached, cacheField.GetValue(catalog)),
        "repeated queries reuse the cached inventory");
      var nested = Directory.CreateDirectory(Path.Combine(directory.FullName, "nested-source"));
      var duplicate = Path.Combine(nested.FullName, "dedupe-target.png");
      File.WriteAllBytes(duplicate, [0]);
      settings.WallpaperSourcePath = nested.FullName;
      var both = await catalog.LoadSourcesAsync(settings, "dedupe-target", default, refresh: true);
      Check(both.Count == 1 && both[0].Path == duplicate, "overlapping sources are deduplicated");
      var earlier = Path.Combine(nested.FullName, "sort-target-earlier.png");
      var later = Path.Combine(directory.FullName, "sort-target-later.png");
      File.WriteAllBytes(earlier, [0]);
      File.WriteAllBytes(later, [0]);
      File.SetLastWriteTime(earlier, DateTime.Now.AddDays(-1));
      File.SetLastWriteTime(later, DateTime.Now);
      var sorted = await catalog.LoadSourcesAsync(settings, "sort-target", default, refresh: true);
      Check(sorted.Count == 2 && sorted[0].Path == later && sorted[1].Path == earlier,
        "merged sources are sorted by last modification time");
      settings.WallpaperSourcePath = "";
      File.SetAttributes(old, FileAttributes.System);
      var deadline = DateTime.UtcNow.AddSeconds(5);
      while ((await catalog.LoadSourcesAsync(settings, "unique-oldest", default, refresh: false)).Count != 0 && DateTime.UtcNow < deadline)
        await Task.Delay(40);
      Check((await catalog.LoadSourcesAsync(settings, "unique-oldest", default, refresh: false)).Count == 0,
        "system attribute invalidates the cached file");
      File.SetAttributes(old, FileAttributes.Normal);
      deadline = DateTime.UtcNow.AddSeconds(5);
      while ((await catalog.LoadSourcesAsync(settings, "unique-oldest", default, refresh: false)).Count != 1 && DateTime.UtcNow < deadline)
        await Task.Delay(40);
      Check((await catalog.LoadSourcesAsync(settings, "unique-oldest", default, refresh: false)).Count == 1,
        "removing system attribute restores the cached file");
      var hidden = Path.Combine(directory.FullName, "hidden-fixture.png");
      var system = Path.Combine(directory.FullName, "system-fixture.png");
      File.WriteAllBytes(hidden, [0]); File.WriteAllBytes(system, [0]);
      File.SetAttributes(hidden, FileAttributes.Hidden);
      File.SetAttributes(system, FileAttributes.System);
      var attributeScan = await catalog.LoadAsync(directory.FullName, "fixture");
      Check(attributeScan.Any(item => item.Path == hidden) && attributeScan.All(item => item.Path != system),
        "enumeration keeps hidden files and skips system files");
      File.SetAttributes(hidden, FileAttributes.Normal); File.SetAttributes(system, FileAttributes.Normal);
      File.Delete(hidden); File.Delete(system);
      var added = Path.Combine(directory.FullName, "new-unique.png");
      File.WriteAllBytes(added, [0]);
      deadline = DateTime.UtcNow.AddSeconds(5);
      while ((await catalog.LoadSourcesAsync(settings, "new-unique", default, refresh: false)).Count == 0 && DateTime.UtcNow < deadline)
        await Task.Delay(40);
      Check((await catalog.LoadSourcesAsync(settings, "new-unique", default, refresh: false)).Count == 1,
        "external change invalidates cached inventory");
      File.Delete(added);
      Check((await catalog.LoadSourcesAsync(settings, "new-unique", default, refresh: true)).Count == 0,
        "manual refresh always scans again");
      Directory.Move(directory.FullName, moved);
      Directory.CreateDirectory(directory.FullName);
      File.WriteAllBytes(Path.Combine(directory.FullName, "replacement.png"), [0]);
      deadline = DateTime.UtcNow.AddSeconds(5);
      while ((await catalog.LoadSourcesAsync(settings, "replacement", default, refresh: false)).Count == 0 && DateTime.UtcNow < deadline)
        await Task.Delay(40);
      Check((await catalog.LoadSourcesAsync(settings, "replacement", default, refresh: false)).Count == 1,
        "replacing the library directory invalidates cached inventory");
      using var cancel = new CancellationTokenSource();
      cancel.Cancel();
      try { await catalog.LoadSourcesAsync(settings, null, cancel.Token, refresh: false); throw new Exception("cancellation ignored"); }
      catch (OperationCanceledException) { }
      catalog.Dispose();
      try { await catalog.LoadSourcesAsync(settings, null, default); throw new Exception("disposed catalog accepted a request"); }
      catch (ObjectDisposedException) { }
      Check(cacheField.GetValue(catalog) is null, "disposing drops the cached inventory");
      Console.WriteLine("PASS cached catalog full search, external change, refresh and cancellation");
    }
    finally
    {
      if (Directory.Exists(directory.FullName)) Directory.Delete(directory.FullName, true);
      if (Directory.Exists(moved)) Directory.Delete(moved, true);
    }
  }

  private static void Check(bool condition, string message)
  {
    if (!condition) throw new Exception(message);
  }
}
