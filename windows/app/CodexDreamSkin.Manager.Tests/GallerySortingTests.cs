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
