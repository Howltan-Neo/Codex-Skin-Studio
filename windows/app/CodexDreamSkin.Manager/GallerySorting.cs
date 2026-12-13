namespace CodexDreamSkin.Manager;

// Each library view owns a sort. The stored membership order stays intact.
internal enum GalleryScope { Library, Playlist, Favorites }

internal enum GallerySort
{
  AddedNewest = 0,
  AddedOldest = 1,
  NameAscending = 2,
  NameDescending = 3,
  Type = 4,
  Original = 5,
}

internal static class GallerySorting
{
  internal static string Key(GallerySort sort) => sort switch
  {
    GallerySort.AddedNewest => "newest",
    GallerySort.AddedOldest => "oldest",
    GallerySort.NameAscending => "az",
    GallerySort.NameDescending => "za",
    GallerySort.Type => "kind",
    GallerySort.Original => "source",
    _ => throw new ArgumentOutOfRangeException(nameof(sort)),
  };

  // Compact keys let Chromium match Windows collation even on machines
  // whose locale differs from the workspace language. Equal keys stay stable
  // in both directions. Only full inventory snapshots need these arrays.
  internal static int[] Ranks(IReadOnlyList<WallpaperEngineGalleryItem> rows,
    Func<WallpaperEngineGalleryItem, string> key, CancellationToken token)
  {
    var comparer = StringComparer.CurrentCultureIgnoreCase;
    var rank = new Dictionary<string, int>(comparer);
    foreach (var text in rows.Select(key).Distinct(comparer).Order(comparer))
    {
      token.ThrowIfCancellationRequested();
      rank.Add(text, rank.Count);
    }
    return rows.Select(row => rank[key(row)]).ToArray();
  }

  internal static string[] PlayableIds(IReadOnlyList<WallpaperEngineGalleryItem> ordered,
    string[]? members, GallerySort sort, IReadOnlyDictionary<string, WallpaperEngineGalleryItem> available)
  {
    // Explicit list order is authoritative in Original mode, including when
    // the physical catalog was refreshed in a different order.
    if (members is not null && sort == GallerySort.Original)
      return members.Where(available.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    var allowed = members?.ToHashSet(StringComparer.OrdinalIgnoreCase);
    return ordered.Where(item => item.CanApply && available.ContainsKey(item.Id) &&
        (allowed is null || allowed.Contains(item.Id)))
      .Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
  }

  internal static IEnumerable<string> OrderedCandidates(string[] candidates, string? currentId, bool random, Queue<string> shuffle)
  {
    if (random)
    {
      var remaining = candidates.Where(id => id != currentId).ToHashSet();
      if (!shuffle.Any(remaining.Contains))
      {
        shuffle.Clear();
        var randomized = candidates.ToArray();
        Random.Shared.Shuffle(randomized);
        foreach (var id in randomized)
          if (remaining.Contains(id)) shuffle.Enqueue(id);
      }
      while (shuffle.Count > 0 && !remaining.Contains(shuffle.Peek())) shuffle.Dequeue();
      foreach (var id in shuffle.ToArray())
        if (remaining.Remove(id)) yield return id;
      // Exhausting the old bag with failed assets should still try newly
      // available or previously played members, once each in this attempt.
      foreach (var id in candidates)
        if (remaining.Remove(id)) yield return id;
      yield break;
    }
    var current = Array.IndexOf(candidates, currentId);
    for (var offset = 1; offset <= candidates.Length; offset++)
    {
      var id = candidates[(current + offset) % candidates.Length];
      if (id != currentId) yield return id;
    }
  }

  internal static Dictionary<string, long> ReadAddedTimes(
    IReadOnlyList<WallpaperEngineGalleryItem> items, CancellationToken token)
  {
    var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    foreach (var item in items)
    {
      token.ThrowIfCancellationRequested();
      if (result.ContainsKey(item.Id)) continue;
      long timestamp = 0;
      try
      {
        // A Workshop directory records when this computer acquired the item.
        // Local files have no corresponding per-item directory.
        FileSystemInfo info = item.Source == "manager-local" && item.ApplyPath is { Length: > 0 } file
          ? new FileInfo(file) : new DirectoryInfo(item.ProjectDirectory);
        if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0)
        {
          var seconds = new DateTimeOffset(info.CreationTimeUtc).ToUnixTimeSeconds();
          if (seconds > 0) timestamp = seconds;
        }
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
      {
        // Offline or inaccessible items remain in the catalog at the end.
      }
      result[item.Id] = timestamp;
    }
    return result;
  }

  internal static WallpaperEngineGalleryItem[] Order(IReadOnlyList<WallpaperEngineGalleryItem> items,
    GallerySort sort, IReadOnlyDictionary<string, long> addedAt, CancellationToken token)
  {
    var indexed = new (WallpaperEngineGalleryItem Item, int Index, long Added)[items.Count];
    for (int i = 0; i < items.Count; i++)
    {
      token.ThrowIfCancellationRequested();
      var item = items[i];
      indexed[i] = (item, i, addedAt.TryGetValue(item.Id, out var time) ? time : 0);
    }
    IOrderedEnumerable<(WallpaperEngineGalleryItem Item, int Index, long Added)> ordered = sort switch
    {
      GallerySort.AddedNewest => indexed.OrderBy(row => row.Added <= 0).ThenByDescending(row => row.Added),
      GallerySort.AddedOldest => indexed.OrderBy(row => row.Added <= 0).ThenBy(row => row.Added),
      GallerySort.NameAscending => indexed.OrderBy(row => row.Item.Title, StringComparer.CurrentCultureIgnoreCase),
      GallerySort.NameDescending => indexed.OrderByDescending(row => row.Item.Title, StringComparer.CurrentCultureIgnoreCase),
      GallerySort.Type => indexed.OrderBy(row => row.Item.TypeLabel, StringComparer.CurrentCultureIgnoreCase),
      _ => indexed.OrderBy(row => row.Index),
    };
    var sorted = ordered.ThenBy(row => row.Index).Select(row => row.Item).ToArray();
    token.ThrowIfCancellationRequested();
    return sorted;
  }
}
