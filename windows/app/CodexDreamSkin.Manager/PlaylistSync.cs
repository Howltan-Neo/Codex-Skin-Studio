namespace CodexDreamSkin.Manager;

internal sealed record PlaylistSync(List<WallpaperPlaylist> Lists, string? Selected, bool Enabled,
  int SourceCount, int Removed, int Unresolved)
{
  internal string Message => $"已同步 {SourceCount} 个 WE 列表" +
    (Removed == 0 ? "" : $"，移除 {Removed} 个旧列表") +
    (Unresolved == 0 ? "" : $"，{Unresolved} 个条目未下载");

  internal static PlaylistSync Plan(AppSettings settings, WallpaperEngineLibrary library)
  {
    var source = library.Playlists;
    if (library.PlaylistSnapshot is not { Status: "complete", UnresolvedCount: >= 0 } snapshot ||
        source is not { Length: <= 60 } || source.Any(p => p is null ||
          p.Id is not { Length: 30 } || !p.Id.StartsWith("steam-", StringComparison.Ordinal) ||
          p.Id.AsSpan(6).ContainsAnyExcept("0123456789abcdef") ||
          string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 80 || p.IntervalMinutes is < 1 or > 1440 ||
          p.WallpaperIds is not { Length: <= 1000 } || p.WallpaperIds.Any(id => id is not { Length: > 0 and <= 64 })) ||
        source.DistinctBy(p => p.Id).Count() != source.Length)
      throw new InvalidOperationException("没有读到完整的 WE 播放列表，已保留原列表。请检查 Wallpaper Engine 后重试。");

    var old = settings.WallpaperPlaylists;
    var names = source.ToLookup(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase);
    var ids = source.ToDictionary(p => p.Id);
    var local = new List<WallpaperPlaylist>();
    var mapped = new HashSet<string>();
    string? selected = null;
    int removed = 0;
    foreach (var entry in old)
    {
      var sameName = names[entry.Name.Trim()].ToArray();
      var linked = entry.Id.StartsWith("steam-", StringComparison.Ordinal);
      // Older Studio imports were saved as fresh GUIDs with no origin.
      // Never migrate by name alone. New local lists use an explicit prefix.
      var legacy = !linked && Guid.TryParseExact(entry.Id, "N", out _) &&
        sameName.Length == 1 && LooksLikeImport(entry, sameName[0]);
      if (!linked && !legacy)
      {
        local.Add(entry);
        if (settings.ActiveWallpaperPlaylist == entry.Id) selected = entry.Id;
        continue;
      }
      var target = ids.GetValueOrDefault(entry.Id) ?? (sameName.Length == 1 ? sameName[0] : null);
      if (target is null || !mapped.Add(target.Id)) removed++;
      if (settings.ActiveWallpaperPlaylist == entry.Id) selected = target?.Id;
    }
    if (source.Length + local.Count > 60)
      throw new InvalidOperationException("同步后将超过 60 个播放列表，已保留原列表。");
    // Keep unchanged snapshots (and open draft tokens) stable across repeated syncs.
    var lists = source.Select(p => old.FirstOrDefault(q => q.Id == p.Id && q.Name == p.Name &&
      q.IntervalMinutes == p.IntervalMinutes && q.Shuffle == p.Shuffle &&
      q.WallpaperIds.SequenceEqual(p.WallpaperIds)) ?? p).Concat(local).ToList();
    var enabled = settings.WallpaperRotationEnabled && (settings.ActiveWallpaperPlaylist is null ||
      lists.Any(p => p.Id == selected && p.WallpaperIds.Length > 0));
    return new(lists, selected, enabled, source.Length, removed, snapshot.UnresolvedCount);
  }

  private static bool LooksLikeImport(WallpaperPlaylist old, WallpaperPlaylist latest)
  {
    if (old.Shuffle != latest.Shuffle || old.IntervalMinutes != latest.IntervalMinutes) return false;
    if (old.WallpaperIds.SequenceEqual(latest.WallpaperIds)) return true;
    return old.WallpaperIds.Length >= 5 &&
      old.WallpaperIds.Intersect(latest.WallpaperIds).Count() * 5 >= old.WallpaperIds.Length * 4;
  }
}
