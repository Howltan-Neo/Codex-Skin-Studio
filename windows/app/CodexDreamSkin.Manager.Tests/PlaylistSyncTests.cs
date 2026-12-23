using CodexDreamSkin.Manager;
using System.Windows.Media.Imaging;
using System.Windows.Media;

internal static class PlaylistSyncTests
{
  internal static void Run()
  {
    static void Require(bool pass, string message)
    {
      if (!pass) throw new InvalidOperationException(message);
    }
    var old = new WallpaperPlaylist("steam-" + new string('1', 24), "Sea", ["a","b"], 5, true);
    var legacy = new WallpaperPlaylist(Guid.NewGuid().ToString("N"), "Sea", ["a","b","c","d","e"], 10, false);
    var local = legacy with { Id = "local-test" };
    var different = legacy with { Id = Guid.NewGuid().ToString("N"), WallpaperIds = ["x"] };
    var latest = legacy with { Id = "steam-" + new string('2', 24), WallpaperIds = ["d","c","b","a","f"] };
    var favorite = old with { Id = WallpaperPlaylist.FavoritesId };
    var settings = new AppSettings { WallpaperPlaylists = [legacy, old, local, different],
      ActiveWallpaperPlaylist = old.Id, WallpaperRotationEnabled = true, FavoriteWallpapers = favorite };
    var library = new WallpaperEngineLibrary([], [latest], new("complete", 0));
    var plan = PlaylistSync.Plan(settings, library);
    Require(plan.Lists.SequenceEqual([latest, local, different]) && plan.Selected == latest.Id &&
      plan.Enabled && plan.Removed == 1 && settings.FavoriteWallpapers == favorite, "Replace imported copies only");
    settings.WallpaperPlaylists = plan.Lists;
    settings.ActiveWallpaperPlaylist = plan.Selected;
    var again = PlaylistSync.Plan(settings, library with { Playlists = [latest with { WallpaperIds = [.. latest.WallpaperIds] }] });
    Require(ReferenceEquals(again.Lists[0], latest) && again.Removed == 0, "Repeat sync must preserve draft versions");
    var deleted = PlaylistSync.Plan(settings, library with { Playlists = [] });
    Require(deleted.Selected is null && !deleted.Enabled && deleted.Lists.SequenceEqual([local,different]),
      "Deleting a source must stop its rotation, not silently rotate the entire library");
    var empty = PlaylistSync.Plan(settings, library with { Playlists = [latest with { WallpaperIds = [] }] });
    Require(empty.Selected == latest.Id && !empty.Enabled, "An empty list cannot rotate");
    foreach (var invalid in new[] {
      library with { PlaylistSnapshot = new("missing", 0) },
      library with { PlaylistSnapshot = new("invalid", 0) },
      library with { PlaylistSnapshot = new("partial", 0) },
      library with { Playlists = [latest, latest] },
    })
    {
      try { PlaylistSync.Plan(settings, invalid); }
      catch (InvalidOperationException) { continue; }
      throw new InvalidOperationException($"Accepted untrusted snapshot {invalid.PlaylistSnapshot?.Status} with {invalid.Playlists.Length} rows");
    }
    using var gif = new MemoryStream();
    var encoder = new GifBitmapEncoder();
    foreach (var colors in new[] { new int[4], new[] { 0x000080, 0x00ffff, 0xffffff, 0x428aff } })
    {
      var frame = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null, colors, 8);
      encoder.Frames.Add(BitmapFrame.Create(frame));
    }
    encoder.Save(gif);
    gif.Position = 0;
    var sample = StudioSwatches.GifSample(gif, CancellationToken.None);
    Require(sample is not null && StudioSwatches.Extract(sample).Length >= 3, "Skip the black GIF leader");
    Console.WriteLine("Playlist sync, legacy migration, strict snapshots and animated palette passed.");
  }
}
