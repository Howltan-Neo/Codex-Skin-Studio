using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed record SceneWidgetOption(string Key, string Label, bool Enabled, bool DefaultEnabled, string? Requires = null);

// UI thread only. A slow disk write must not consume the next click. At most
// one pending value per switch, plus a reset which precedes later edits.
internal sealed class SceneWidgetEdits
{
  private readonly List<(string Key, bool? Enabled)> _pending = [];
  internal int Count => _pending.Count;

  internal void Enqueue(string key, bool? enabled)
  {
    if (key == "reset") _pending.Clear();
    else _pending.RemoveAll(entry => entry.Key == key);
    _pending.Add((key, enabled));
  }

  internal (string Key, bool? Enabled) Take()
  {
    var item = _pending[0];
    _pending.RemoveAt(0);
    return item;
  }
}

// Only the manager reads or writes these files. The workspace never supplies
// a path, an author property, a layer ID or an expression to the renderer.
internal static class SceneWidgetStore
{
  internal static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
  {
    ["datetime"] = "时间与日期", ["clock"] = "数字时间", ["clock2"] = "第二时钟", ["seconds"] = "显示秒数", ["date"] = "日期",
    ["weekday"] = "星期", ["jpweek"] = "日文星期", ["hands"] = "时钟指针",
    ["dial"] = "表盘刻度", ["year"] = "干支纪年", ["traditional"] = "传统时辰",
    ["audio"] = "音频响应", ["media"] = "正在播放的曲目", ["stars"] = "流星", ["fog"] = "薄雾",
    ["ornament"] = "纹饰", ["birds"] = "飞鸟", ["flowers"] = "花朵", ["petals"] = "花瓣", ["leaves"] = "树叶",
    ["twinkle"] = "闪烁星光", ["aurora"] = "极光", ["galaxy"] = "银河", ["fireflies"] = "萤火虫",
    ["rays"] = "光束", ["bokeh"] = "散景", ["clouds"] = "云层", ["movingclouds"] = "流动云层",
    ["rain"] = "雨滴", ["snow"] = "雪花", ["smoke"] = "烟雾", ["particles"] = "粒子", ["candle"] = "烛光",
    ["fish"] = "游鱼", ["turbines"] = "风车", ["grass"] = "草丛",
  };

  private static void Check(string path, bool file)
  {
    if (!WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(path)!, path, file))
      throw new InvalidDataException("组件设置不能使用链接。");
  }

  private static string FileFor(string root, string identity)
  {
    if (!WallpaperAppearance.ValidIdentity(identity)) throw new InvalidDataException("无效的壁纸标识。");
    return Path.Combine(root, "scene-widgets", identity + ".json");
  }

  internal static long Revision(string root, string source)
  {
    var file = new FileInfo(FileFor(root, WallpaperAppearance.Identity(source)!));
    return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) ? file.LastWriteTimeUtc.Ticks : 0;
  }

  internal static Dictionary<string, bool> Read(string root, string identity)
  {
    var result = new Dictionary<string, bool>(StringComparer.Ordinal);
    var path = FileFor(root, identity);
    if (!File.Exists(path)) return result;
    try
    {
      Check(path, true);
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1);
      if (stream.Length is < 2 or > 1024) throw new InvalidDataException("组件设置大小无效。");
      var data = new byte[(int)stream.Length];
      stream.ReadExactly(data);
      using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 2 });
      if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("组件设置格式无效。");
      foreach (var entry in doc.RootElement.EnumerateObject())
      {
        if (!Labels.ContainsKey(entry.Name) || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
          || !result.TryAdd(entry.Name, entry.Value.GetBoolean()))
          throw new InvalidDataException("无法识别组件设置。");
      }
    }
    catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
    return result;
  }

  internal static void Save(string root, string identity, Dictionary<string, bool> values)
  {
    if (values.Keys.Any(key => !Labels.ContainsKey(key))) throw new InvalidDataException("无法识别组件。");
    var file = FileFor(root, identity);
    var directory = Path.GetDirectoryName(file)!;
    Check(root, false);
    Directory.CreateDirectory(directory);
    Check(directory, false);
    if (File.Exists(file)) Check(file, true);
    if (values.Count == 0) { File.Delete(file); return; }
    string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
    var created = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    try
    {
      using (created) JsonSerializer.Serialize(created, values);
      File.Move(temp, file, true);
    }
    finally { File.Delete(temp); }
  }
}
