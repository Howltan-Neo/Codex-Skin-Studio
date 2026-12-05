using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal readonly record struct WallpaperFraming(string Mode, double Zoom, double X, double Y)
{
  public static WallpaperFraming Default { get; } = new("cover", 1, 0.5, 0.5);

  public WallpaperFraming Normalize() => Mode == "contain"
    ? new("contain", 1, 0.5, 0.5)
    : new("cover", Clamp(Zoom, 1, 3, 1), Clamp(X, 0, 1, 0.5), Clamp(Y, 0, 1, 0.5));

  public static WallpaperFraming Read(JsonElement theme)
  {
    if (theme.ValueKind != JsonValueKind.Object)
    {
      return Default;
    }
    if (theme.TryGetProperty("wallpaperFraming", out var framing) && ReadPreference(framing) is { } preference)
      return preference;
    return theme.TryGetProperty("art", out var art) && art.ValueKind == JsonValueKind.Object
      ? new WallpaperFraming("cover", 1, ReadNumber(art, "focusX", 0.5), ReadNumber(art, "focusY", 0.5)).Normalize()
      : Default;
  }

  public static WallpaperFraming? ReadPreference(JsonElement framing)
  {
    var mode = Property(framing, "mode");
    if (mode.ValueKind != JsonValueKind.String || mode.GetString() is not ("cover" or "contain")) return null;
    return new WallpaperFraming(mode.GetString()!, ReadNumber(framing, "zoom", 1),
      ReadNumber(framing, "x", 0.5), ReadNumber(framing, "y", 0.5)).Normalize();
  }

  // PowerShell's serialized property lookup is case-insensitive.
  internal static JsonElement Property(JsonElement obj, string name)
  {
    if (obj.ValueKind != JsonValueKind.Object) return default;
    if (obj.TryGetProperty(name, out var value)) return value;
    foreach (var entry in obj.EnumerateObject())
      if (entry.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return entry.Value;
    return default;
  }

  private static double ReadNumber(JsonElement framing, string name, double fallback)
  {
    var value = Property(framing, name);
    return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : fallback;
  }

  private static double Clamp(double value, double min, double max, double fallback) =>
    double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
