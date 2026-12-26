using CodexDreamSkin.Manager;

internal static class WallpaperNextPreloadTests
{
  internal static void Run()
  {
    // Preparation peeks at exactly the same ordering as a real Next operation.
    // Repeated hints must not advance the bag. Only an actual attempt consumes it.
    string[] ids = ["a", "b", "c", "d"];
    var bag = new Queue<string>();
    string current = "a";
    for (int i = 0; i < 12; i++)
    {
      var preview = GallerySorting.OrderedCandidates(ids, current, true, bag).First();
      var repeat = GallerySorting.OrderedCandidates(ids, current, true, bag).First();
      var actual = GallerySorting.OrderedCandidates(ids, current, true, bag).First();
      if (preview != repeat || preview != actual || actual == current)
        throw new Exception("A next-wallpaper preview must match the next shuffled attempt.");
      if (bag.Count > 0 && bag.Peek() == actual) bag.Dequeue();
      current = actual;
    }

    foreach (var currentId in ids)
    {
      var preview = GallerySorting.OrderedCandidates(ids, currentId, false, new()).First();
      var actual = GallerySorting.OrderedCandidates(ids, currentId, false, new()).First();
      if (preview != actual || preview != ids[(Array.IndexOf(ids, currentId) + 1) % ids.Length])
        throw new Exception("Sequential next-wallpaper preview must wrap and match playback.");
    }
    if (GallerySorting.OrderedCandidates([], null, true, new()).Any() ||
        GallerySorting.OrderedCandidates(["a"], "a", true, new()).Any())
      throw new Exception("Empty and single-current lists must not prepare a next wallpaper.");
    Console.WriteLine("PASS next-wallpaper preview agrees with sequential and shuffled playback");
  }
}
