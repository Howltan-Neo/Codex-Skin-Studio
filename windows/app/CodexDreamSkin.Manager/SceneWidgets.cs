using System.Diagnostics;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed partial class DreamSkinService
{
  private sealed record WidgetCatalog(long Length, long Changed, long ManifestChanged, SceneWidgetOption[] Defaults);
  private readonly Dictionary<string, WidgetCatalog> _widgetsBySource = new(StringComparer.Ordinal);
  private readonly SemaphoreSlim _widgetAccess = new(1, 1);
  internal event Action<string>? SceneWidgetsChanged;

  internal Task<SceneWidgetOption[]> GetSceneWidgetsAsync(WallpaperEngineGalleryItem? item, CancellationToken token) =>
    item?.ScenePath is null ? Task.FromResult(Array.Empty<SceneWidgetOption>()) :
    Task.Run(() => AccessWidgetsAsync(item, null, null, token), token);

  internal Task<SceneWidgetOption[]> SetSceneWidgetAsync(WallpaperEngineGalleryItem item, string key, bool? enabled, CancellationToken token) =>
    Task.Run(() => AccessWidgetsAsync(item, key, enabled, token), token);

  private async Task<SceneWidgetOption[]> AccessWidgetsAsync(WallpaperEngineGalleryItem item, string? key, bool? enabled,
    CancellationToken token)
  {
    await _widgetAccess.WaitAsync(token).ConfigureAwait(false);
    try
    {
      var source = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item));
      if (source is null || !Path.GetExtension(source).Equals(".pkg", StringComparison.OrdinalIgnoreCase))
      {
        if (key is null) return [];
        throw new InvalidOperationException("场景文件已移动。");
      }
      var identity = WallpaperAppearance.Identity(source)!;
      var info = new FileInfo(source);
      long changed = info.LastWriteTimeUtc.Ticks, length = info.Length;
      var manifest = Path.Combine(Path.GetDirectoryName(source)!, "project.json");
      var manifestChanged = File.GetLastWriteTimeUtc(manifest).Ticks;
      if (!_widgetsBySource.TryGetValue(identity, out var entry) || entry.Changed != changed || entry.Length != length ||
          entry.ManifestChanged != manifestChanged)
      {
        var defaults = await DiscoverWidgetsAsync(source, token).ConfigureAwait(false);
        if (_widgetsBySource.Count >= 128) _widgetsBySource.Remove(_widgetsBySource.Keys.First());
        _widgetsBySource[identity] = entry = new(length, changed, manifestChanged, defaults);
      }
      if (entry.Defaults.Length == 0 && key is null) return [];
      var settings = key == "reset" ? new Dictionary<string, bool>() : SceneWidgetStore.Read(_runtime.StateRoot, identity);
      if (key is not null)
      {
        if (key != "reset")
        {
          var option = entry.Defaults.SingleOrDefault(value => value.Key == key);
          if (option is null || !enabled.HasValue) throw new InvalidOperationException("该壁纸不支持这个组件。");
          if (enabled.Value == option.DefaultEnabled) settings.Remove(key);
          else settings[key] = enabled.Value;
        }
        token.ThrowIfCancellationRequested();
        SceneWidgetStore.Save(_runtime.StateRoot, identity, settings);
        // A preflight may already have sent its first JPEG to the installer.
        // Retire only that scene's warm candidate. Live previews update in place.
        lock (_preloadLock)
        {
          if (_preload?.Host is not null && string.Equals(_preload.Path, source, StringComparison.OrdinalIgnoreCase))
          {
            DiscardPreload(_preload);
            _preload = null;
            _preloadRequested = null;
            ++_preloadGeneration;
          }
        }
        _sceneLifetime.SetWidgets(identity, settings);
        SceneWidgetsChanged?.Invoke(item.Id);
      }
      return entry.Defaults.Select(option => option with
        { Enabled = settings.GetValueOrDefault(option.Key, option.DefaultEnabled) }).ToArray();
    }
    finally { _widgetAccess.Release(); }
  }

  // This path indexes only scene.json. It never loads a browser or decodes textures.
  private async Task<SceneWidgetOption[]> DiscoverWidgetsAsync(string source, CancellationToken token)
  {
    var launch = new ProcessStartInfo(_runtime.NodePath)
    {
      CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
      RedirectStandardError = true, WorkingDirectory = _runtime.StudioSceneRoot,
    };
    launch.ArgumentList.Add(Path.Combine(_runtime.StudioSceneRoot, "live-host.mjs"));
    launch.ArgumentList.Add(source);
    launch.ArgumentList.Add("--widget-options");
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
    deadline.CancelAfter(TimeSpan.FromSeconds(5));
    using var process = Process.Start(launch) ?? throw new InvalidOperationException("组件读取失败。");
    try
    {
      var data = new byte[2049];
      int n = await process.StandardOutput.BaseStream.ReadAtLeastAsync(data, data.Length, false, deadline.Token).ConfigureAwait(false);
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      if (n is < 2 or > 2048 || process.ExitCode != 0) throw new InvalidDataException("组件数据无效。");
      using var doc = JsonDocument.Parse(data.AsMemory(0, n), new JsonDocumentOptions { MaxDepth = 3 });
      var found = new Dictionary<string, SceneWidgetOption>(StringComparer.Ordinal);
      foreach (var node in doc.RootElement.EnumerateArray())
      {
        string name = node.GetProperty("key").GetString() ?? "";
        bool active = node.GetProperty("defaultEnabled").GetBoolean();
        var requires = node.TryGetProperty("requires", out var dependency) ? dependency.GetString() : null;
        if (node.EnumerateObject().Count() != (requires is null ? 2 : 3) ||
            (requires is not null && requires is not ("clock" or "datetime")) ||
            !SceneWidgetStore.Labels.TryGetValue(name, out var label) ||
            !found.TryAdd(name, new(name, label, active, active, requires)))
          throw new InvalidDataException("组件名称无效。");
      }
      if (found.Values.Any(w => w.Requires is not null && (!found.ContainsKey(w.Requires) || w.Requires == w.Key)))
        throw new InvalidDataException("无效的组件分组。");
      if (found.Values.Any(w => w.Requires == "datetime" && w.Key != "seconds"))
        found["datetime"] = found["datetime"] with { Label = "时间组件总开关" };
      return found.Values.ToArray();
    }
    finally
    {
      try { if (!process.HasExited) process.Kill(); }
      catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
  }
}
