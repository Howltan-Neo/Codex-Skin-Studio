using CodexDreamSkin.Manager;

internal static class GallerySortingTests
{
  internal static void Run()
  {
    var items = new[] {
      Item("a", "Zebra", "video"),
      Item("b", "apple", "scene"),
      Item("c", "Apple", "video"),
      Item("d", "Beta", "picture"),
    };
    var added = new Dictionary<string, long> { ["a"] = 100, ["b"] = 200, ["c"] = 200, ["d"] = 0 };
    Check(GallerySort.AddedNewest, ["b", "c", "a", "d"]);
    Check(GallerySort.AddedOldest, ["a", "b", "c", "d"]);
    Check(GallerySort.NameAscending, ["b", "c", "d", "a"]);
    Check(GallerySort.NameDescending, ["a", "d", "b", "c"]);
    Check(GallerySort.Original, ["a", "b", "c", "d"]);
    var byType = GallerySorting.Order(items, GallerySort.Type, added, default);
    if (byType.Select(i => i.Id).Distinct().Count() != items.Length ||
        Array.IndexOf(byType, items[0]) > Array.IndexOf(byType, items[2]))
      throw new Exception("Type ordering must retain all entries and preserve stable ties.");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try { _ = GallerySorting.Order(items, GallerySort.AddedNewest, added, cancelled.Token); throw new Exception("Cancellation ignored."); }
    catch (OperationCanceledException) { }
    if (!items.Select(i => i.Id).SequenceEqual(["a", "b", "c", "d"]))
      throw new Exception("Sorting changed the original inventory.");

    var ready = items.Select(row => row with { ApplyMode = "preview" }).ToArray();
    var available = ready.ToDictionary(row => row.Id);
    var saved = new[] { "d", "missing", "c", "b", "b" };
    foreach (var sort in Enum.GetValues<GallerySort>())
    {
      var display = GallerySorting.Order(ready, sort, added, default);
      var ids = GallerySorting.PlayableIds(display, null, sort, available);
      if (!ids.SequenceEqual(display.Select(row => row.Id)))
        throw new Exception($"Playback disagrees with the {sort} gallery.");
      for (int i = 0; i < ids.Length; i++)
      {
        var sequence = GallerySorting.OrderedCandidates(ids, ids[i], false, new()).ToArray();
        if (sequence.First() != ids[(i + 1) % ids.Length] || sequence.Contains(ids[i]) ||
            sequence.Distinct().Count() != ids.Length - 1)
          throw new Exception($"{sort} skipped, repeated or failed to wrap a wallpaper.");
      }
      var members = GallerySorting.PlayableIds(display, saved, sort, available);
      string[] expected = sort == GallerySort.Original ? ["d", "c", "b"] : ids.Where(saved.Contains).ToArray();
      if (!members.SequenceEqual(expected)) throw new Exception($"Wrong playlist order for {sort}.");
    }
    if (!saved.SequenceEqual(["d", "missing", "c", "b", "b"]))
      throw new Exception("Sorting must not rewrite the saved playlist.");
    var mixed = new[] { ready[1], items[0], ready[1], ready[2] };
    if (!GallerySorting.PlayableIds(mixed, null, GallerySort.Original, available).SequenceEqual(["b", "c"]) ||
        GallerySorting.PlayableIds(ready, [], GallerySort.AddedNewest, available).Length != 0 ||
        GallerySorting.OrderedCandidates(["a"], "a", false, new()).Any() ||
        GallerySorting.OrderedCandidates(["b", "c"], "missing", false, new()).First() != "b")
      throw new Exception("Unavailable, empty or single-item playback regression.");
    var bag = new Queue<string>();
    var preview = GallerySorting.OrderedCandidates(["a", "b", "c"], "b", true, bag).First();
    var actualPick = GallerySorting.OrderedCandidates(["c", "b", "a"], "b", true, bag).ToArray();
    if (actualPick[0] != preview || actualPick.Contains("b") || actualPick.Distinct().Count() != 2)
      throw new Exception("Changing the view must not reshuffle an existing bag.");
    var ranks = GallerySorting.Ranks(items, row => row.Title, default);
    if (ranks[1] != ranks[2] || !items.OrderByDescending(row => ranks[Array.IndexOf(items, row)])
        .SequenceEqual(GallerySorting.Order(items, GallerySort.NameDescending, added, default)))
      throw new Exception("Workspace and Studio name collation must agree, including ties.");
    if (Enum.GetValues<GallerySort>().Select(GallerySorting.Key).Distinct().Count() != 6 ||
        new AppSettings() is not { GallerySort: 0, FavoritesSort: 5, PlaylistSort: 5 })
      throw new Exception("Saved settings must default to date for all and saved order for playlists.");
    Console.WriteLine("PASS gallery and sequential playback agree for all six sorts, wrap, unavailable entries, lists and shuffle");

    void Check(GallerySort mode, string[] expected)
    {
      var actual = GallerySorting.Order(items, mode, added, default).Select(i => i.Id).ToArray();
      if (!actual.SequenceEqual(expected))
        throw new Exception($"Unexpected {mode} order: {string.Join(", ", actual)}");
    }
  }

  private static WallpaperEngineGalleryItem Item(string id, string title, string type) =>
    new(id, title, type, "", null, null, null);
}
