using System.Text.Json;

namespace CodexDreamSkin.Manager;

// Only the labels in this one pipe response may be shortened. The selection,
// search ranks, current wallpaper and inventory are based on the original data.
internal sealed class WorkspaceLibraryReply(object snapshot, string[] labels)
{
  internal const int MaxBytes = 1_500_000; // sendStudioRequest in studio-session.mjs

  internal byte[] Serialize(JsonSerializerOptions options)
  {
    var max = WallpaperTitle.MaxCodePoints;
    while (true)
    {
      // A large library of emoji could expand to over 100 MB as escaped JSON.
      // Avoid allocating that frame just to learn that it cannot fit.
      if (labels.Sum(label => (long)label.Length) <= MaxBytes / 6 || LabelsFit())
      {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { success = true, data = snapshot }, options);
        if (bytes.Length <= MaxBytes) return bytes;
      }
      if (max == 1) throw new InvalidDataException("Workspace metadata exceeds the pipe limit.");
      max /= 2;
      for (var i = 0; i < labels.Length; i++)
        labels[i] = WallpaperTitle.Limit(labels[i], max);
    }
  }

  private bool LabelsFit()
  {
    var remaining = MaxBytes;
    foreach (var label in labels)
    {
      remaining -= JsonEncodedText.Encode(label).EncodedUtf8Bytes.Length;
      if (remaining < 0) return false;
    }
    return true;
  }
}
