namespace CodexDreamSkin.Manager;

// Browsing order only. Playlist membership and rotation order are independent.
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
