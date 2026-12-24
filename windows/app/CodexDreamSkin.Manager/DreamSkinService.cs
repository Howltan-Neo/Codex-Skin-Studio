using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed class SkinConnectionException(string message) : InvalidOperationException(message);

internal sealed partial class DreamSkinService : IDisposable
{
  private readonly RuntimeProvisioner _runtime;
  private readonly PowerShellRunner _runner;
  private readonly SemaphoreSlim _wallpaperChange = new(1, 1);
  private SceneStreamHost? _sceneStream;
  private SceneStreamHost? _pendingSceneStream;
  private StudioSceneHost? _studioScene;
  private readonly StudioSceneHost.Lifetime _sceneLifetime = new();
  private readonly object _preloadLock = new();
  private PreloadedScene? _preload;
  private WallpaperEngineGalleryItem? _preloadRequested;
  private int _preloadGeneration;
  private bool _disposed;
  private readonly object _updateGate = new();
  private Process? _observedClient;
  private Guid _observedBrowser;
  private (Guid Browser, int Pid, long Ticks) _lastUpdateReconnect;

  private sealed class PreloadedScene
  {
    public required WallpaperEngineGalleryItem Item { get; init; }
    public required string Path { get; init; }
    public required long Length { get; init; }
    public required DateTime Modified { get; init; }
    public StudioSceneHost? Host { get; init; }
    public CancellationTokenSource Cancellation { get; } = new();
    public TaskCompletionSource<WallpaperFraming?> Commit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready { get; set; } = Task.CompletedTask;
    public Task<ProcessResult>? Command { get; set; }
  }

  public DreamSkinService(RuntimeProvisioner runtime)
  {
    _runtime = runtime;
    _runner = new PowerShellRunner(runtime);
  }

  private static void CheckStartupPrerequisites(ProcessResult result)
  {
    if (result.StandardError.Contains("STUDIO_CODEX_PACKAGE_INVALID", StringComparison.Ordinal))
      throw new SkinConnectionException("无法确认 Microsoft Store 版 Codex 的主入口。请先在商店确认已安装并完成更新，再重新应用皮肤。");
    if (result.StandardError.Contains("SOURCE_CODE_ERROR", StringComparison.Ordinal))
      throw new SkinConnectionException("启动组件无法读取临时文件。请检查用户临时目录是否可用。");
  }

  public async Task StartAsync(CancellationToken cancellationToken = default, CodexWindowIdentity? reconnect = null, bool openWindow = false)
  {
    // Both the title-bar action and applying an item come through here.
    // Never request a replacement when recovering an interrupted startup.
    var candidate = await Task.Run(() =>
    {
      if (WatcherIsRunning() || CodexClientViewport.SingleWindow() is not { } target) return null;
      return BindingFor(target) == WindowBinding.Recoverable ? target : null;
    }, cancellationToken);
    if (reconnect is not null && reconnect != candidate)
    {
      if (await Task.Run(() => AlreadyReconnected(reconnect), cancellationToken)) return;
      throw new SkinConnectionException("Codex 窗口已变化，请重新连接。");
    }
    string[] arguments = candidate is null ? (openWindow ? ["-OpenWithSkin"] : []) :
    [
      "-ReconnectCodexPid", candidate.Pid.ToString(CultureInfo.InvariantCulture),
      "-ReconnectCodexStartedTicks", candidate.StartedUtcTicks.ToString(CultureInfo.InvariantCulture),
    ];
    var result = await _runner.RunScriptAsync(
      _runtime.StartScript,
      arguments,
      cancellationToken,
      captureOutput: true,
      timeoutMilliseconds: PowerShellRunner.StartTimeoutMilliseconds);
    if (result.ExitCode != 0)
    {
      CheckStartupPrerequisites(result);
      if (candidate is not null)
      {
        if (await Task.Run(() => AlreadyReconnected(candidate), cancellationToken)) return;
        throw new SkinConnectionException("未能确认当前窗口的连接。窗口已保留，请稍后再点「重新连接」。");
      }
      if (result.StandardError.Contains("A regular ChatGPT session is already running", StringComparison.Ordinal))
        throw new SkinConnectionException("普通 ChatGPT 已在运行。请保存草稿后在 Studio 点「重启并应用」。若窗口已收进托盘，请先从托盘打开它。");
      if (result.StandardError.Contains("Codex must be closed by the user", StringComparison.Ordinal))
        throw new SkinConnectionException(openWindow
          ? "无法确认现有窗口的启动方式，已保留原窗口。请检查其他配置或调试窗口。"
          : "当前窗口还没有加载皮肤。点击 Studio 顶部的蓝色按钮，即可打开带皮肤的 Codex。");
    }
    result.ThrowIfFailed("启动 Codex 动态壁纸");
  }

  private bool AlreadyReconnected(CodexWindowIdentity expected) =>
    CodexClientViewport.SingleWindow() == expected && BindingFor(expected) == WindowBinding.Managed &&
    WatcherIsRunning() && !File.Exists(Path.Combine(_runtime.StateRoot, "paused"));

  internal async Task<(bool Restored, bool Retained, bool Reconnected)> RestartWithSkinAsync(CodexWindowIdentity expected, bool resume, Guid? thread, CancellationToken token)
  {
    if (await Task.Run(() => CodexClientViewport.SingleWindow() != expected || WatcherIsRunning() ||
          BindingFor(expected) != WindowBinding.Ordinary, token))
    {
      // The window the user saw is gone or changed. Do not transfer close
      // consent to its successor. Opening our own profile is still safe.
      if (await Task.Run(() => AlreadyReconnected(expected), token)) return (false, false, true);
      await StartAsync(token, openWindow: true);
      var connected = await Task.Run(() => AlreadyReconnected(expected), token);
      return (false, !connected, connected);
    }
    var arguments = new List<string>
    {
      "-OpenWithSkin",
      "-ReplaceCodexPid", expected.Pid.ToString(CultureInfo.InvariantCulture),
      "-ReplaceCodexStartedTicks", expected.StartedUtcTicks.ToString(CultureInfo.InvariantCulture),
      "-ReplaceCodexWindow", expected.Window.ToInt64().ToString(CultureInfo.InvariantCulture),
    };
    if (resume && thread is { } id && id != Guid.Empty) arguments.AddRange(["-ResumeThreadId", id.ToString("D")]);
    else if (resume)
    {
      try
      {
        var selected = await Task.Run(() => StudioCurrentThread.Capture(expected), token).WaitAsync(TimeSpan.FromSeconds(2), token);
        if (selected is not null) arguments.AddRange(["-ResumeSelection", selected]);
      }
      catch (TimeoutException) { /* Accessibility is optional. Don't hold a restart on another app's UI. */ }
    }
    var result = await _runner.RunScriptAsync(_runtime.StartScript, arguments, token, captureOutput: true,
      timeoutMilliseconds: PowerShellRunner.StartTimeoutMilliseconds);
    if (result.ExitCode != 0)
    {
      CheckStartupPrerequisites(result);
      if (await Task.Run(() => AlreadyReconnected(expected), token)) return (false, false, true);
      var stillOpen = await Task.Run(() => CodexClientViewport.SingleWindow() == expected, token);
      if (!stillOpen && await Task.Run(() => CodexClientViewport.SingleWindow() is { } current &&
          BindingFor(current) == WindowBinding.Recoverable, token))
        throw new SkinConnectionException("Codex 已打开，皮肤还未连接。点击上方「重新连接」即可保留当前会话。");
      throw new SkinConnectionException(stillOpen
        ? "带皮肤的窗口未通过验证，原窗口已保留。请稍后重试。"
        : "未能确认皮肤已经就绪，请稍后再试。");
    }
    return (result.StandardOutput.Contains("studio-selection-restored", StringComparison.Ordinal),
      result.StandardOutput.Contains("studio-original-retained", StringComparison.Ordinal),
      result.StandardOutput.Contains("studio-window-reconnected", StringComparison.Ordinal));
  }

  public (bool Paused, bool Focused) GetPlaybackPreferences()
  {
    try
    {
      using var document = ReadStateFile(Path.Combine(_runtime.StateRoot, "studio-appearance.json"), 1024, optional: true);
      if (document is null) return default;
      var settings = document.RootElement;
      if (settings.ValueKind != JsonValueKind.Object || !settings.TryGetProperty("version", out var version) ||
          version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1)
      {
        return default;
      }
      return (settings.TryGetProperty("paused", out var paused) && paused.ValueKind == JsonValueKind.True,
        settings.TryGetProperty("focused", out var focused) && focused.ValueKind == JsonValueKind.True);
    }
    catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
    {
      return default;
    }
  }

  public async Task SetPlaybackAsync(string action, CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(
      new[] { "-Action", "StudioPlayback", "-PlaybackAction", action }, cancellationToken);
    result.ThrowIfFailed("更新外观播放设置");
  }

  internal Dictionary<string, int> ReadStudioSettings(string? identity, DreamSkinStatus? status, WallpaperFraming framing)
  {
    var values = new Dictionary<string, int>(StringComparer.Ordinal)
    {
      ["set-fit"] = framing.Mode == "contain" ? 1 : 0,
      ["set-zoom"] = (int)Math.Round(framing.Zoom * 100),
      ["set-x"] = (int)Math.Round(framing.X * 100),
      ["set-y"] = (int)Math.Round(framing.Y * 100),
    };
    if (identity == status?.AppearanceIdentity && status is not null)
    {
      values["set-reveal"] = status.RevealPercent;
      if (status.PanelTransparencyPercent is int percent) values["set-transparency"] = percent;
    }
    ReadStudioDefaults(values);
    WallpaperAppearance.Load(_runtime.StateRoot, identity, values);
    return values;
  }

  private void ReadStudioDefaults(Dictionary<string, int> values)
  {
    try
    {
      using var document = ReadStateFile(Path.Combine(_runtime.StateRoot, "studio-appearance.json"), 1024, optional: true);
      if (document is null) return;
      var root = document.RootElement;
      if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var v) || v != 1) return;
      void Read(JsonElement source, string property, string action)
      {
        if (!source.TryGetProperty(property, out var value)) return;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) values[action] = value.GetBoolean() ? 1 : 0;
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) values[action] = n;
      }
      Read(root, "paused", "paused");
      Read(root, "focused", "focused");
      Read(root, "paletteMode", "palette-mode");
      Read(root, "sceneFps", "scene-fps");
      Read(root, "sceneResolution", "scene-resolution");
      if (root.TryGetProperty("scenePerformance", out var mode) && mode.ValueKind == JsonValueKind.Number &&
          mode.TryGetInt32(out var performance) && performance is >= 0 and <= 4)
        values["scene-performance"] = performance;
      if (!values.ContainsKey("scene-resolution") && values.GetValueOrDefault("scene-performance") is 2 or 3)
      {
        bool balanced = values["scene-performance"] == 2;
        values["scene-fps"] = Math.Min(values.GetValueOrDefault("scene-fps", 60), balanced ? 30 : 15);
        values["scene-resolution"] = balanced ? 1080 : 720;
      }
      Read(root, "panelScale", "set-panel-scale");
      if (root.TryGetProperty("glass", out var glass) && glass.ValueKind == JsonValueKind.Object)
      {
        foreach (var field in new[] { "enabled", "blur", "gloss", "sidebar", "titlebar" }) Read(glass, field, "glass-" + field);
        if (glass.TryGetProperty("topFade", out var topFade) && topFade.ValueKind is JsonValueKind.True or JsonValueKind.False)
          values["glass-top-fade"] = topFade.GetBoolean() ? 1 : 0;
        if (glass.TryGetProperty("regions", out var regions) && regions.ValueKind == JsonValueKind.Object)
          foreach (var name in new[] { "sidebar", "menu", "titlebar", "composer", "assistant", "user" })
          {
            if (!regions.TryGetProperty(name, out var region) || region.ValueKind != JsonValueKind.Object) continue;
            if (region.TryGetProperty("enabled", out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
              values[$"region-{name}-enabled"] = enabled.GetBoolean() ? 1 : 0;
            foreach (var field in new[] { "blur", "gloss", "transparency" })
              if (region.TryGetProperty(field, out var number) && number.ValueKind == JsonValueKind.Number &&
                  number.TryGetInt32(out var value) && value >= 0 && value <= (field == "blur" ? 24 : 100))
                values[$"region-{name}-{field}"] = value;
          }
      }
      if (root.TryGetProperty("effects", out var effects) && effects.ValueKind == JsonValueKind.Object)
        foreach (var field in new[] { "blur", "brightness", "contrast", "saturation", "dim", "flip" }) Read(effects, field, "effect-" + field);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
    {
      // During replacement or recovery, keep the current wallpaper framing and use appearance defaults.
    }
  }

  public async Task SetStudioSettingAsync(string kind, int value, string? identity, int mode, CancellationToken cancellationToken)
  {
    if (!WallpaperAppearance.IsGlobal(kind))
    {
      if (identity is null) throw new InvalidOperationException("请先选择一张壁纸。");
      await WallpaperAppearance.SaveAsync(_runtime.StateRoot, identity, kind, value, mode, cancellationToken);
      return;
    }
    var launch = new ProcessStartInfo(_runtime.NodePath) { UseShellExecute = false, CreateNoWindow = true };
    launch.ArgumentList.Add(Path.Combine(_runtime.ScriptsRoot, "studio-session.mjs"));
    launch.ArgumentList.Add("setting");
    launch.ArgumentList.Add(Path.Combine(_runtime.StateRoot, "paused"));
    launch.ArgumentList.Add(kind);
    launch.ArgumentList.Add(value.ToString(CultureInfo.InvariantCulture));
    using var process = Process.Start(launch) ?? throw new IOException("无法打开播放设置服务。");
    await process.WaitForExitAsync(cancellationToken);
    if (process.ExitCode != 0) throw new IOException("无法保存播放设置。");
  }

  public async Task ExitManagedSessionAsync(CancellationToken cancellationToken)
  {
    var result = await _runner.RunScriptAsync(_runtime.RestoreScript,
      new[] { "-ExitManagedSession", "-ForceRestart" }, cancellationToken,
      timeoutMilliseconds: PowerShellRunner.RestoreTimeoutMilliseconds);
    result.ThrowIfFailed("退出受管会话");
    await StopSceneStreamAsync();
  }

  public Task ApplyWallpaperAsync(string path, CancellationToken cancellationToken = default) =>
    ApplyWallpaperCoreAsync(path, null, cancellationToken);

  public Task ApplyWallpaperAsync(string path, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplyWallpaperCoreAsync(path, framing, cancellationToken);

  public Task ClearWallpaperAsync(CancellationToken cancellationToken) =>
    ApplyWallpaperCoreAsync(Path.Combine(_runtime.PayloadRoot, "assets", "blank.png"), null,
      cancellationToken, displayName: "无壁纸");

  private async Task ApplyWallpaperCoreAsync(
    string path, WallpaperFraming? framing, CancellationToken cancellationToken, string? framingSourcePath = null,
    string? displayName = null)
  {
    if (!File.Exists(path) || !WallpaperCatalog.IsSupported(path))
    {
      throw new InvalidOperationException("请选择有效的 PNG、JPEG、WebP、MP4 或 WebM 文件。");
    }

    await RunWallpaperChangeAsync(async () =>
    {
      var arguments = new List<string> { "-Action", "SetWallpaper", "-Path", path };
      if (!string.IsNullOrWhiteSpace(displayName)) arguments.AddRange(new[] { "-Name", displayName });
      if (framingSourcePath is not null)
      {
        arguments.AddRange(new[] { "-FramingSourcePath", framingSourcePath });
      }
      var result = await ApplyNonSceneCommandAsync(
        WithFraming(arguments, framing), "切换壁纸", cancellationToken);
      await EnsureWatcherAsync(cancellationToken);
      return result;
    }, cancellationToken);
  }

  public async Task<IReadOnlyList<WallpaperEngineItem>> ListWallpaperEngineAsync(
    CancellationToken cancellationToken = default)
  {
    var result = await RunManagerCommandAsync(
      new[] { "-Action", "ListWallpaperEngine" },
      cancellationToken);
    result.ThrowIfFailed("读取 Wallpaper Engine 本地壁纸");
    using var response = JsonDocument.Parse(result.StandardOutput);
    if (!response.RootElement.TryGetProperty("items", out var items) ||
        items.ValueKind != JsonValueKind.Array)
    {
      throw new InvalidOperationException("Wallpaper Engine 壁纸列表响应无效。");
    }
    return items.EnumerateArray().Select(ParseWallpaperEngineItem).ToArray();
  }

  internal const string GalleryUnavailable = "无法读取 Wallpaper Engine 壁纸库。请确认 Steam 库可读且壁纸已下载，再点刷新。也可使用本地壁纸。";

  public async Task<WallpaperEngineLibrary> ListWallpaperEngineGalleryAsync(CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "ListStudioGallery" }, cancellationToken)
      .ConfigureAwait(false);
    cancellationToken.ThrowIfCancellationRequested();
    if (result.ExitCode != 0)
    {
      throw new InvalidOperationException(GalleryUnavailable);
    }
    return JsonSerializer.Deserialize<WallpaperEngineLibrary>(result.StandardOutput,
      new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
      ?? new WallpaperEngineLibrary([], []);
  }

  internal (string? Original, string? Proxy) GetVideoPreview(WallpaperEngineGalleryItem item)
  {
    var original = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath,
      item.ApplyMode == "reference" ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes : 128 * 1024 * 1024);
    return (original, original is null ? null :
      WallpaperEngineReferenceCatalog.FindPreviewProxy(_runtime.StateRoot, item, original));
  }

  public void PreloadGalleryWallpaper(WallpaperEngineGalleryItem? item)
  {
    lock (_preloadLock)
    {
      if (_disposed) return;
      if (item == _preloadRequested) return;
      _preloadRequested = item;
      var generation = ++_preloadGeneration;
      var previous = _preload;
      _preload = null;
      if (previous is not null) DiscardPreload(previous);
      if (item is null) return;
      // Resolve the path on a worker so interacting with the gallery is never
      // held up by a slow workshop disk or scene package.
      _ = Task.Run(() =>
      {
        try { BeginPreload(item, generation); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
          lock (_preloadLock)
            if (generation == _preloadGeneration && _preload is null) _preloadRequested = null;
        }
      });
    }
  }

  private void BeginPreload(WallpaperEngineGalleryItem item, int generation)
  {
    var scene = item.ScenePath is not null &&
      File.Exists(Path.Combine(_runtime.StudioSceneRoot, "webwallgl.global.min.js"));
    var maxBytes = item.ApplyMode == "reference" ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes
      : scene ? WallpaperEngineReferenceCatalog.SceneLimit(item)
      : item.ApplyMode == "video" ? 128 * 1024 * 1024 : 10 * 1024 * 1024;
    // A poster is only a fallback for the original scene. Never preload a
    // poster under its own identity when the live renderer is unavailable.
    var path = item.ScenePath is not null && !scene ? null :
      WallpaperEngineReferenceCatalog.GetGalleryFile(item, scene ? item.ScenePath : item.ApplyPath, maxBytes);
    if (path is null || (!scene && item.ApplyMode == "preview" &&
        Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase)))
    {
      lock (_preloadLock) if (generation == _preloadGeneration) _preloadRequested = null;
      return;
    }
    var file = new FileInfo(path);
    if (!file.Exists)
    {
      lock (_preloadLock) if (generation == _preloadGeneration) _preloadRequested = null;
      return;
    }
    var candidate = new PreloadedScene
    {
      Item = item,
      Path = path,
      Length = file.Length,
      Modified = file.LastWriteTimeUtc,
      Host = scene ? new StudioSceneHost(_runtime, _sceneLifetime) : null,
    };
    lock (_preloadLock)
    {
      if (_disposed || generation != _preloadGeneration || _preload is not null)
      {
        candidate.Cancellation.Dispose();
        candidate.Host?.Dispose();
        return;
      }
      _preload = candidate;
      candidate.Ready = Task.Run(async () =>
      {
        var preparation = candidate.Host?.StartAsync(path, candidate.Cancellation.Token) ?? Task.CompletedTask;
        var action = item.ApplyMode == "reference" && !scene ? "UseWallpaperEngine" : "SetWallpaper";
        var args = new List<string> { "-Action", action, "-Path", candidate.Host?.FirstFrame ?? path };
        if (scene) args.AddRange(new[] { "-FramingSourcePath", path });
        args.AddRange(new[] { "-Name", item.Title });
        args.Add("-WaitForSceneReady");
        var video = item.ApplyMode is "reference" or "video";
        candidate.Command = _runner.RunScriptAsync(_runtime.ManagerCommandScript, args,
          candidate.Cancellation.Token, readyToCommit: candidate.Commit.Task,
          readyForPreflight: preparation, waitIndefinitelyForCommit: true,
          preflightMarker: video && !scene ? "studio-media-preflight" : "studio-scene-preflight");
        await preparation;
      });
    }
    _ = ObservePreloadAsync(candidate);
  }

  private async Task ObservePreloadAsync(PreloadedScene candidate)
  {
    try
    {
      await candidate.Ready;
      if (candidate.Command is not null)
      {
        var result = await candidate.Command;
        result.ThrowIfFailed("准备壁纸");
      }
    }
    catch
    {
      lock (_preloadLock)
      {
        if (!ReferenceEquals(_preload, candidate)) return;
        _preload = null;
        _preloadRequested = null;
      }
      DiscardPreload(candidate);
    }
  }

  private static void DiscardPreload(PreloadedScene candidate)
  {
    candidate.Cancellation.Cancel();
    _ = Task.Run(async () =>
    {
      try { await candidate.Ready; } catch { }
      if (candidate.Command is not null) try { await candidate.Command; } catch { }
      candidate.Host?.Dispose();
      candidate.Cancellation.Dispose();
    });
  }

  private PreloadedScene? TakePreloadedScene(WallpaperEngineGalleryItem item, string path)
  {
    lock (_preloadLock)
    {
      var candidate = _preload;
      _preload = null;
      _preloadRequested = null;
      ++_preloadGeneration;
      if (candidate is null) return null;
      try
      {
        var source = new FileInfo(path);
        if (candidate.Item == item && candidate.Path.Equals(path, StringComparison.OrdinalIgnoreCase) &&
            source.Exists && source.Length == candidate.Length && source.LastWriteTimeUtc == candidate.Modified)
          return candidate;
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
      DiscardPreload(candidate);
      return null;
    }
  }

  private async Task<bool> TryApplyPreloadedMediaAsync(
    WallpaperEngineGalleryItem item, string path, WallpaperFraming? framing, CancellationToken cancellationToken)
  {
    var warm = TakePreloadedScene(item, path);
    if (warm is null) return false;
    var committed = false;
    try
    {
      await warm.Ready.WaitAsync(cancellationToken);
      var source = new FileInfo(path);
      if (warm.Host is not null || warm.Command is null || warm.Command.IsCompleted ||
          !source.Exists || source.Length != warm.Length || source.LastWriteTimeUtc != warm.Modified)
        return false;
      return await RunWallpaperChangeAsync(async () =>
      {
        using var registration = cancellationToken.Register(warm.Cancellation.Cancel);
        cancellationToken.ThrowIfCancellationRequested();
        source.Refresh();
        if (!source.Exists || source.Length != warm.Length || source.LastWriteTimeUtc != warm.Modified ||
            WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath,
              item.ApplyMode == "reference" ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes :
              item.ApplyMode == "video" ? 128 * 1024 * 1024 : 10 * 1024 * 1024) is null)
          return false;
        committed = true;
        warm.Commit.TrySetResult(framing);
        var result = await warm.Command;
        result.ThrowIfFailed("切换壁纸");
        await StopSceneStreamAsync();
        await EnsureWatcherAsync(cancellationToken);
        return true;
      }, cancellationToken);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
    catch when (!committed) { return false; }
    finally
    {
      if (!committed) DiscardPreload(warm);
      else warm.Cancellation.Dispose();
    }
  }

  private static int GalleryMediaLimit(WallpaperEngineGalleryItem item) => item.ApplyMode switch
  {
    "reference" => WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes,
    "video" => 128 * 1024 * 1024,
    _ => 10 * 1024 * 1024,
  };

  // Resolve framing with the same validated source identity used at commit. A
  // scene poster and an animated cover are not the wallpaper's persistent id.
  internal Task<WallpaperFraming?> GetGalleryFramingAsync(WallpaperEngineGalleryItem item, CancellationToken token) =>
    Task.Run<WallpaperFraming?>(() =>
    {
      if (!item.CanApply) return null;
      var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item));
      path ??= WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath, GalleryMediaLimit(item));
      return path is null ? null : ReadMediaFraming(item.ScenePath ?? path, token);
    }, token);

  public async Task<string> ApplyGalleryWallpaperAsync(
    WallpaperEngineGalleryItem item, CancellationToken cancellationToken, WallpaperFraming? framing = null)
  {
    // Preparation depends on the source, not the crop. Send the final crop only
    // after the prepared media is matched and revalidated at commit.
    var scenePath = item.ScenePath is null ? null : await Task.Run(() =>
      WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item)), cancellationToken);
    if (scenePath is not null && File.Exists(Path.Combine(_runtime.StudioSceneRoot, "webwallgl.global.min.js")))
    {
      var applied = await RunWallpaperChangeAsync(async () =>
      {
        var warm = TakePreloadedScene(item, scenePath);
        if (warm is not null)
        {
          try
          {
            await warm.Ready.WaitAsync(cancellationToken);
            var source = new FileInfo(scenePath);
            if (warm.Host?.IsReady != true || warm.Command is null || warm.Command.IsCompleted ||
                !source.Exists || source.Length != warm.Length || source.LastWriteTimeUtc != warm.Modified)
              throw new InvalidOperationException("预加载场景已失效。");
          }
          catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
          {
            DiscardPreload(warm);
            throw;
          }
          catch
          {
            DiscardPreload(warm);
            warm = null;
          }
        }
        var candidate = warm?.Host ?? new StudioSceneHost(_runtime, _sceneLifetime);
        var kept = false;
        try
        {
          using var cancelWarm = cancellationToken.Register(() => warm?.Cancellation.Cancel());
          var preparation = warm?.Ready ?? candidate.StartAsync(scenePath, cancellationToken);
          var command = warm?.Command;
          if (warm is null) command = _runner.RunScriptAsync(_runtime.ManagerCommandScript, WithFraming(new[] {
            "-Action", "SetWallpaper", "-Path", candidate.FirstFrame, "-FramingSourcePath", scenePath,
            "-Name", item.Title, "-WaitForSceneReady", "-PrepareGeneratedPoster",
          }, framing), cancellationToken, readyToCommit: preparation);
          try { await preparation; }
          catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException)
          {
            if (command is not null) try { await command; } catch { }
            if (item.ApplyPath is null) throw;
            return false;
          }
          catch
          {
            if (command is not null) try { await command; } catch { }
            throw;
          }
          if (warm is not null)
          {
            command = warm.Command;
            if (!candidate.IsReady) throw new InvalidOperationException("预加载场景已结束。");
            warm.Commit.TrySetResult(framing);
          }
          var result = await (command ?? throw new InvalidOperationException("场景应用服务不可用。"));
          result.ThrowIfFailed("应用实时场景首帧");
          candidate.Publish();
          await StopSceneStreamAsync();
          _studioScene = candidate;
          kept = true;
          await EnsureWatcherAsync(cancellationToken);
          return true;
        }
        finally
        {
          if (!kept && warm is not null) DiscardPreload(warm);
          else
          {
            if (!kept) candidate.Dispose();
            warm?.Cancellation.Dispose();
          }
        }
      }, cancellationToken);
      if (applied) return "scene-live";
    }
    var path = await Task.Run(() => WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath, GalleryMediaLimit(item)),
      cancellationToken) ?? throw new InvalidOperationException("壁纸文件已移动或不可用。请刷新壁纸库。");
    if (await TryApplyPreloadedMediaAsync(item, path, framing, cancellationToken))
      return item.ApplyMode ?? "image";
    if (item.ApplyMode == "reference")
    {
      await ApplyWallpaperEngineCoreAsync(path, framing, cancellationToken, item.Title);
    }
    else if (item.ApplyMode == "preview" && Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
    {
      var temporary = Directory.CreateTempSubdirectory("codex-studio-preview-");
      var still = Path.Combine(temporary.FullName, "preview.png");
      try
      {
        await Task.Run(() => SaveGifPreviewFrame(path, still), cancellationToken);
        await ApplyWallpaperCoreAsync(still, framing, cancellationToken, item.ScenePath ?? path, item.Title);
      }
      finally
      {
        try
        {
          File.Delete(still);
          temporary.Delete();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
      }
    }
    else
    {
      await ApplyWallpaperCoreAsync(path, framing, cancellationToken, item.ScenePath, item.Title);
    }
    return item.ApplyMode ?? "image";
  }

  internal static void SaveGifPreviewFrame(string source, string destination)
  {
    using var file = File.OpenRead(source);
    Span<byte> header = stackalloc byte[10];
    if (file.Length < header.Length || file.Length > 10 * 1024 * 1024)
      throw new InvalidDataException("GIF 预览大小无效。");
    file.ReadExactly(header);
    var width = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
    var height = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
    if ((!header[..6].SequenceEqual("GIF87a"u8) && !header[..6].SequenceEqual("GIF89a"u8)) ||
        width is 0 or > 4096 || height is 0 or > 4096 || width * height > 12_000_000)
      throw new InvalidDataException("GIF 预览格式或尺寸无效。");
    file.Position = 0;
    using var sourceImage = Image.FromStream(file, useEmbeddedColorManagement: false, validateImageData: true);
    using var frame = new Bitmap(sourceImage);
    frame.Save(destination, System.Drawing.Imaging.ImageFormat.Png);
  }

  public Task<SavedTheme> ApplyWallpaperEngineAsync(string mediaPath, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineCoreAsync(mediaPath, null, cancellationToken);

  public Task<SavedTheme> ApplyWallpaperEngineAsync(
    string mediaPath, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineCoreAsync(mediaPath, framing, cancellationToken);

  private async Task<SavedTheme> ApplyWallpaperEngineCoreAsync(
    string mediaPath, WallpaperFraming? framing, CancellationToken cancellationToken, string? displayName = null)
  {
    if (string.IsNullOrWhiteSpace(mediaPath))
    {
      throw new ArgumentException("Wallpaper Engine 媒体路径不能为空。", nameof(mediaPath));
    }
    return await RunWallpaperChangeAsync(async () =>
    {
      const string operation = "应用 Wallpaper Engine 本地壁纸";
      ProcessResult result;
      if (string.Equals(Path.GetFileName(mediaPath), "scene.pkg", StringComparison.OrdinalIgnoreCase))
      {
        result = await ApplyNonSceneCommandAsync(
          WithFraming(new[] { "-Action", "UseScenePreview", "-Path", mediaPath }, framing),
          "应用 Wallpaper Engine 场景预览", cancellationToken);
      }
      else
      {
        var arguments = new List<string> { "-Action", "UseWallpaperEngine", "-Path", mediaPath };
        if (!string.IsNullOrWhiteSpace(displayName)) arguments.AddRange(new[] { "-Name", displayName });
        result = await ApplyNonSceneCommandAsync(WithFraming(arguments, framing), operation, cancellationToken);
      }
      var theme = ParseThemeResult(result.StandardOutput);
      await EnsureWatcherAsync(cancellationToken);
      return theme;
    }, cancellationToken);
  }

  // Falls back to the scene's static preview image after the live stream path
  // failed; keeps the desktop usable instead of leaving a dead stream theme.
  public Task ApplyWallpaperEngineSceneFallbackAsync(
    string mediaPath, Exception origin, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineSceneFallbackCoreAsync(mediaPath, origin, null, cancellationToken);

  public Task ApplyWallpaperEngineSceneFallbackAsync(
    string mediaPath, Exception origin, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplyWallpaperEngineSceneFallbackCoreAsync(mediaPath, origin, framing, cancellationToken);

  private Task ApplyWallpaperEngineSceneFallbackCoreAsync(
    string mediaPath, Exception origin, WallpaperFraming? framing, CancellationToken cancellationToken)
  {
    var previewPath = FindWallpaperEngineScenePreview(mediaPath)
      ?? throw new InvalidOperationException($"{origin.Message}；也未找到可回退的静态预览图。", origin);
    return ApplyWallpaperCoreAsync(previewPath, framing, cancellationToken, mediaPath);
  }

  private readonly SemaphoreSlim _inspectorSlot = new(1, 1);

  internal async Task InspectSceneAsync(WallpaperEngineGalleryItem item, int edge,
    Func<ScenePreviewFrame, Task> present, CancellationToken token)
  {
    await TakeInspectorAsync(token).ConfigureAwait(false);
    try
    {
      await Task.Run(async () =>
      {
        var source = WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ScenePath, WallpaperEngineReferenceCatalog.SceneLimit(item))
          ?? throw new InvalidDataException("无法读取场景素材。");
        await using var host = new StudioSceneHost(_runtime, _sceneLifetime);
        await host.InspectAsync(source, Math.Clamp(edge, 480, 1280), present, token).ConfigureAwait(false);
      }, token).ConfigureAwait(false);
    }
    finally { _inspectorSlot.Release(); }
  }

  public Task<Bitmap> CaptureScenePreviewAsync(string scenePath, CancellationToken cancellationToken) =>
    ScenePreview.CaptureAsync(_runtime.StateRoot, scenePath, _sceneStream, cancellationToken);

  private static string? FindWallpaperEngineScenePreview(string mediaPath)
  {
    var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(mediaPath));
    if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
    {
      return null;
    }
    var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      ".jpg", ".jpeg", ".png", ".webp",
    };
    try
    {
      return Directory
        .EnumerateFiles(projectDirectory, "preview.*", SearchOption.TopDirectoryOnly)
        .FirstOrDefault(path => extensions.Contains(Path.GetExtension(path)));
    }
    catch (IOException)
    {
      return null;
    }
    catch (UnauthorizedAccessException)
    {
      return null;
    }
  }

  // Reuse the installed helper and its existing per-user activation event.
  // Never use the selected theme directory or shell associations as a launch path.
  internal Process StartThemeManager()
  {
    var path = WallpaperEngineReferenceCatalog.GetBoundedFile(_runtime.PayloadRoot,
      Path.Combine(_runtime.PayloadRoot, "assets", "theme-manager", "DreamSkin.ThemeManager.exe"), 150 * 1024 * 1024);
    if (path is null || FileVersionInfo.GetVersionInfo(path).OriginalFilename != "DreamSkin.ThemeManager.dll")
      throw new InvalidOperationException("未找到已安装的主题管理器。");
    var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! };
    start.Environment["DREAMSKIN_LANG"] = "zh";
    return Process.Start(start) ?? throw new InvalidOperationException("主题管理器没有启动。");
  }

  public async Task<IReadOnlyList<SavedTheme>> ListSavedThemesAsync(
    CancellationToken cancellationToken = default)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "ListThemes" }, cancellationToken);
    result.ThrowIfFailed("读取 DreamSkin主题");
    using var response = JsonDocument.Parse(result.StandardOutput);
    if (!response.RootElement.TryGetProperty("themes", out var themes) ||
        themes.ValueKind != JsonValueKind.Array)
    {
      throw new InvalidOperationException("主题列表响应无效。");
    }
    return themes.EnumerateArray().Select(ParseSavedTheme).ToArray();
  }

  // Only create previews for themes returned by ListThemes. Keep validation
  // and application in the existing theme manager, including its CSS policy.
  internal (WallpaperEngineGalleryItem Item, WallpaperFraming Framing) SavedThemePreview(SavedTheme theme)
  {
    string? image = null;
    var framing = WallpaperFraming.Default;
    bool blank = false;
    string directory = string.Empty;
    try
    {
      if (theme.Id.Length is > 0 and <= 128 && !theme.Id.StartsWith('.') && !theme.Id.EndsWith('.') &&
          !theme.Id.EndsWith(' ') && theme.Id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
      {
        directory = Path.Combine(_runtime.StateRoot, "themes", theme.Id);
        var manifest = WallpaperEngineReferenceCatalog.GetBoundedFile(directory, Path.Combine(directory, "theme.json"), 1024 * 1024);
        if (manifest is not null)
        {
          using var doc = ReadStateFile(manifest, 1024 * 1024);
          if (doc?.RootElement is { ValueKind: JsonValueKind.Object } root &&
              root.TryGetProperty("id", out var id) && id.GetString() == theme.Id &&
              root.TryGetProperty("image", out var file) && file.GetString() is { Length: > 0 and <= 1024 } relative &&
              !Path.IsPathRooted(relative) && WallpaperCatalog.IsSupported(relative))
          {
            bool video = WallpaperCatalog.GetKind(relative) == WallpaperKind.Video;
            image = WallpaperEngineReferenceCatalog.GetBoundedFile(directory, Path.Combine(directory, relative),
              video ? 128 * 1024 * 1024 : 10 * 1024 * 1024);
            framing = WallpaperFraming.Read(root);
            // A plain black image may be intentional. Only the bundled transparent
            // placeholder gets a distinct tile and no composition controls.
            if (image is not null && string.Equals(relative, "blank.png", StringComparison.OrdinalIgnoreCase))
              blank = IsEmptyBackdrop(image);
          }
        }
      }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
      NotSupportedException or InvalidOperationException or JsonException or InvalidDataException)
    {
      // The directory may have changed since the validated list was produced.
    }
    var type = blank ? "empty" : theme.Kind == WallpaperKind.Video ? "video" : theme.Kind == WallpaperKind.Scene ? "scene" : "picture";
    var mode = image is not null && WallpaperCatalog.GetKind(image) == WallpaperKind.Video ? "video" : "image";
    return (new WallpaperEngineGalleryItem(theme.Id, theme.Name, type, directory, image, image, mode, Source: "saved-theme"), framing);
  }

  private bool IsEmptyBackdrop(string path)
  {
    using var picture = File.OpenRead(path);
    var length = picture.Length;
    if (length is <= 0 or > 1024) return false;
    using var preset = File.OpenRead(Path.Combine(_runtime.PayloadRoot, "assets", "blank.png"));
    if (length != preset.Length) return false;
    Span<byte> actual = stackalloc byte[(int)length];
    Span<byte> expected = stackalloc byte[actual.Length];
    picture.ReadExactly(actual);
    preset.ReadExactly(expected);
    return actual.SequenceEqual(expected);
  }

  public async Task<SavedTheme> SaveCurrentThemeAsync(
    string name,
    CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(name))
    {
      throw new ArgumentException("主题名称不能为空。", nameof(name));
    }
    return await RunWallpaperChangeAsync(async () =>
    {
      var source = await Task.Run(() => GetStatus().AppearanceIdentity, cancellationToken);
      var result = await RunManagerCommandAsync(
        new[] { "-Action", "SaveTheme", "-Name", name.Trim() }, cancellationToken);
      result.ThrowIfFailed("保存当前主题");
      var theme = ParseThemeResult(result.StandardOutput);
      try { await Task.Run(() => WallpaperAppearance.SaveThemeCopy(_runtime.StateRoot, source, theme.Id)); }
      catch (Exception error) when (error is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
      {
        throw new IOException("主题已保存，但未能复制壁纸的配色与玻璃设置。请刷新主题列表。", error);
      }
      return theme;
    }, cancellationToken);
  }

  public Task<SavedTheme> ApplySavedThemeAsync(string themeId, CancellationToken cancellationToken = default) =>
    ApplySavedThemeCoreAsync(themeId, null, cancellationToken);

  public Task<SavedTheme> ApplySavedThemeAsync(
    string themeId, WallpaperFraming framing, CancellationToken cancellationToken = default) =>
    ApplySavedThemeCoreAsync(themeId, framing, cancellationToken);

  private async Task<SavedTheme> ApplySavedThemeCoreAsync(
    string themeId, WallpaperFraming? framing, CancellationToken cancellationToken)
  {
    if (string.IsNullOrWhiteSpace(themeId))
    {
      throw new ArgumentException("主题标识不能为空。", nameof(themeId));
    }
    return await RunWallpaperChangeAsync(async () =>
    {
      const string operation = "应用 DreamSkin主题";
      var selection = new[] { "-ThemeId", themeId };
      var scenePath = await ResolveScenePathAsync(selection, cancellationToken);
      var arguments = WithFraming(new[] { "-Action", "UseTheme", "-ThemeId", themeId }, framing);
      var result = scenePath is null
        ? await ApplyNonSceneCommandAsync(arguments, operation, cancellationToken)
        : await ApplySceneStreamAsync(scenePath, arguments, operation, cancellationToken);
      var theme = ParseThemeResult(result.StandardOutput);
      await EnsureWatcherAsync(cancellationToken);
      return theme;
    }, cancellationToken);
  }

  public Task<WallpaperFraming> GetWallpaperFramingAsync(string path, CancellationToken cancellationToken = default) =>
    Task.Run(() => ReadMediaFraming(path, cancellationToken), cancellationToken);

  private WallpaperFraming ReadMediaFraming(string mediaPath, CancellationToken token) =>
    ReadFraming(WallpaperRotation.MediaIdentity(mediaPath).ToLowerInvariant(), WallpaperFraming.Default, token);

  internal Task<WallpaperFraming> ReadSavedFramingAsync(string id, WallpaperFraming fallback, CancellationToken token) =>
    Task.Run(() => ReadFraming(WallpaperAppearance.ThemeIdentity(id), fallback, token), token);

  private WallpaperFraming ReadFraming(string identity, WallpaperFraming fallback, CancellationToken token)
  {
    // The active entry is the last committed value, including after an interrupted archive write.
    using var active = ReadStateFile(Path.Combine(_runtime.StateRoot, "active-theme", "theme.json"), 1024 * 1024, optional: true);
    if (active?.RootElement is { ValueKind: JsonValueKind.Object } theme)
    {
      var version = WallpaperFraming.Property(theme, "schemaVersion");
      var image = WallpaperFraming.Property(theme, "image");
      var id = WallpaperFraming.Property(theme, "wallpaperFramingIdentity");
      if (version.ValueKind == JsonValueKind.Number && version.TryGetDouble(out var number) && number == 1 &&
          image.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(image.GetString()) &&
          id.ValueKind == JsonValueKind.String && id.GetString() == identity)
        return WallpaperFraming.Read(theme);
    }

    token.ThrowIfCancellationRequested();
    using var archived = ReadStateFile(Path.Combine(_runtime.StateRoot, "wallpaper-framing", identity + ".json"), 1024);
    return archived is null ? fallback : WallpaperFraming.ReadPreference(archived.RootElement) ?? fallback;
  }

  private static JsonDocument? ReadStateFile(string path, int limit, bool optional = false)
  {
    try
    {
      if (!WallpaperEngineReferenceCatalog.HasRegularPathComponents(Path.GetPathRoot(path)!, path, file: true))
        throw new InvalidDataException("设置文件路径包含重解析点或不是常规文件。");
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);
      var length = stream.Length;
      if (length is 0 || length > limit) return null;
      var bytes = new byte[(int)length];
      stream.ReadExactly(bytes);
      var offset = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
      return JsonDocument.Parse(bytes.AsMemory(offset));
    }
    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException)
    {
      return null;
    }
    catch (Exception error) when (optional && error is (IOException or UnauthorizedAccessException or InvalidDataException))
    {
      return null;
    }
  }

  public Task<WallpaperFraming> GetSavedThemeFramingAsync(string themeId, CancellationToken cancellationToken = default) =>
    GetWallpaperFramingCoreAsync(new[] { "-ThemeId", themeId }, cancellationToken);

  public WallpaperFraming GetActiveWallpaperFraming()
  {
    try
    {
      var path = Path.Combine(_runtime.StateRoot, "active-theme", "theme.json");
      using var theme = ReadStateFile(path, 1024 * 1024, optional: true);
      return theme is null ? WallpaperFraming.Default : WallpaperFraming.Read(theme.RootElement);
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
    {
      return WallpaperFraming.Default;
    }
  }

  private async Task<WallpaperFraming> GetWallpaperFramingCoreAsync(
    string[] selection, CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "GetFraming" }.Concat(selection), cancellationToken);
    result.ThrowIfFailed("读取画面设置");
    using var response = JsonDocument.Parse(result.StandardOutput);
    return WallpaperFraming.Read(response.RootElement);
  }

  private static string[] WithFraming(IEnumerable<string> arguments, WallpaperFraming? framing)
  {
    if (framing is not { } value)
    {
      return arguments.ToArray();
    }
    var normalized = value.Normalize();
    return arguments.Concat(new[]
    {
      "-FramingMode", normalized.Mode,
      "-FramingZoom", normalized.Zoom.ToString("R", CultureInfo.InvariantCulture),
      "-FramingX", normalized.X.ToString("R", CultureInfo.InvariantCulture),
      "-FramingY", normalized.Y.ToString("R", CultureInfo.InvariantCulture),
    }).ToArray();
  }

  // A user can change media while a prior slider gesture is still saving.
  // Serialize media-scoped writes with apply / rotation, then compare the
  // captured target inside the gate. Other appearance writes target their
  // own files directly, so a switch never redirects an in-flight edit.
  internal Task<bool> SaveWallpaperFramingAsync(WallpaperFraming framing, DreamSkinStatus? target,
    CancellationToken token) => WriteActiveSettingAsync(
      WithFraming(["-Action", "SetWallpaperFraming"], framing), "保存壁纸取景", target, token);

  private Task<bool> WriteActiveSettingAsync(string[] command, string label, DreamSkinStatus? target,
    CancellationToken token) =>
    RunWallpaperChangeAsync(async () =>
    {
      if (target is null || !target.HasSameWallpaper(await Task.Run(GetStatus, token))) return false;
      if (target.AppearanceIdentity is { } identity) command = [.. command, "-ExpectedWallpaperIdentity", identity];
      var result = await RunManagerCommandAsync(command, token);
      result.ThrowIfFailed(label);
      return true;
    }, token);

  private string ThemePreferencesPath => Path.Combine(_runtime.StateRoot, "theme-preferences.json");

  private static int? ReadPanelTransparencyPercent(string? preferencesPath, string? themeId)
  {
    if (string.IsNullOrWhiteSpace(themeId) || !File.Exists(preferencesPath))
    {
      return null;
    }
    try
    {
      using var document = ReadStateFile(preferencesPath, 256 * 1024, optional: true);
      if (document is null) return null;
      var root = document.RootElement;
      if (!root.TryGetProperty("schemaVersion", out var schema) ||
          schema.ValueKind != JsonValueKind.Number ||
          schema.GetInt32() != 1 ||
          !root.TryGetProperty("themes", out var themes) ||
          themes.ValueKind != JsonValueKind.Object ||
          !themes.TryGetProperty(themeId, out var entry) ||
          entry.ValueKind != JsonValueKind.Object ||
          !entry.TryGetProperty("transparency", out var transparency) ||
          !transparency.TryGetInt32(out var percent) ||
          percent is < 0 or > 100)
      {
        return null;
      }
      return percent;
    }
    catch
    {
      // Status rendering stays available even while the preferences file is
      // being replaced atomically or holds a partially written document.
      return null;
    }
  }

  public async Task SetPausedAsync(bool paused, CancellationToken cancellationToken = default)
  {
    await RunWallpaperChangeAsync(async () =>
    {
      if (!paused && await RefreshActiveSceneStreamAsync(cancellationToken)) await EnsureWatcherAsync(cancellationToken);
      var result = await RunManagerCommandAsync(
        new[] { "-Action", paused ? "Pause" : "Resume" }, cancellationToken);
      result.ThrowIfFailed(paused ? "暂停皮肤" : "恢复皮肤");
      if (paused)
      {
        await StopSceneStreamAsync();
      }
      return result;
    }, cancellationToken);
  }

  public async Task RestoreAsync(CancellationToken cancellationToken = default)
  {
    await RunWallpaperChangeAsync(async () =>
    {
      var result = await _runner.RunScriptAsync(
        _runtime.RestoreScript,
        Array.Empty<string>(),
        cancellationToken,
        timeoutMilliseconds: PowerShellRunner.RestoreTimeoutMilliseconds);
      result.ThrowIfFailed("恢复 Codex 官方外观");
      await StopSceneStreamAsync();
      return result;
    }, cancellationToken);
  }

  public string? GetActivePreviewImage(DreamSkinStatus status) =>
    status.MediaKind == WallpaperKind.Image
      ? WallpaperEngineReferenceCatalog.GetBoundedFile(Path.Combine(_runtime.StateRoot, "active-theme"),
        status.MediaPath, 10 * 1024 * 1024)
      : null;

  // Applying an item needs the watcher identity only. Do not enumerate the
  // process list, parse both themes or query TCP listeners on the UI thread.
  private async Task EnsureWatcherAsync(CancellationToken token)
  {
    if (!await Task.Run(WatcherIsRunning, token)) await StartAsync(token);
  }

  private sealed record UsageWatcher(StudioUsageRoot Root);
  private volatile UsageWatcher? _usageWatcher;

  internal StudioUsage CreateUsageSampler() => new(() =>
  {
    var roots = new List<StudioUsageRoot>(_sceneLifetime.Snapshot());
    if (Volatile.Read(ref _sceneStream)?.UsageRoot is { } stream) roots.Add(stream);
    if (Volatile.Read(ref _pendingSceneStream)?.UsageRoot is { } pending) roots.Add(pending);
    return roots;
  }, () => _usageWatcher?.Root);

  private bool WatcherIsRunning()
  {
    UsageWatcher? verifiedWatcher = null;
    try
    {
      using var state = ReadStateFile(Path.Combine(_runtime.StateRoot, "state.json"), 1024 * 1024, optional: true);
      if (state is null || state.RootElement.ValueKind != JsonValueKind.Object) return false;
      var root = state.RootElement;
      if ((root.TryGetProperty("watcherStopped", out var stopped) && stopped.ValueKind == JsonValueKind.True) ||
          !root.TryGetProperty("port", out var port) || !port.TryGetInt32(out int cdpPort) || cdpPort is < 1024 or > 65535 ||
          !root.TryGetProperty("managedCodexPid", out var client) || !client.TryGetInt32(out int clientPid) || clientPid <= 0 ||
          !root.TryGetProperty("managedCodexStartedAt", out var born) || born.ValueKind != JsonValueKind.String ||
          !DateTimeOffset.TryParse(born.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var clientStarted) ||
          !root.TryGetProperty("injectorPid", out var id) || !id.TryGetInt32(out var pid) || pid <= 0 ||
          !root.TryGetProperty("injectorStartedAt", out var time) || time.ValueKind != JsonValueKind.String ||
          !DateTimeOffset.TryParse(time.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var started))
        return false;
      using var process = Process.GetProcessById(pid);
      // A dying watcher and a new client can briefly coexist on the same
      // port. Do not show "connected" or dismiss recovery instructions until
      // the recorded client itself owns that listener.
      using var host = Process.GetProcessById(clientPid);
      var active = !process.HasExited &&
        process.ProcessName.Equals("node", StringComparison.OrdinalIgnoreCase) &&
        process.StartTime.ToUniversalTime() == started.UtcDateTime &&
        !host.HasExited && host.StartTime.ToUniversalTime() == clientStarted.UtcDateTime &&
        CodexClientViewport.OwnsStudioPort(clientPid, cdpPort);
      if (active)
      {
        try
        {
          if (string.Equals(process.MainModule?.FileName, _runtime.NodePath, StringComparison.OrdinalIgnoreCase))
          {
            verifiedWatcher = new UsageWatcher(new StudioUsageRoot(pid, started.UtcDateTime.Ticks));
            if (root.TryGetProperty("browserId", out var browser) && browser.ValueKind == JsonValueKind.String &&
                browser.TryGetGuid(out Guid browserGuid) && browserGuid != Guid.Empty)
              ObserveClientExit(clientPid, clientStarted.UtcDateTime.Ticks, browserGuid);
          }
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        { /* Optional metering never affects the connection status. */ }
      }
      return active;
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or
      System.ComponentModel.Win32Exception or NotSupportedException or UnauthorizedAccessException)
    {
      // The watcher may have exited between reading its identity and opening it.
      return false;
    }
    finally
    {
      // Do not briefly drop a healthy watcher from the meter during a status read.
      _usageWatcher = verifiedWatcher;
    }
  }

  // One process-exit notification, including when Studio is in the tray. No
  // polling or additional helper while the browser is running. If an update
  // took down the taskbar watcher as well, its handoff can still be recovered.
  private void ObserveClientExit(int pid, long ticks, Guid browser)
  {
    lock (_updateGate)
    {
      if (_disposed || _observedBrowser == browser) return;
      var client = Process.GetProcessById(pid);
      try
      {
        if (client.StartTime.ToUniversalTime().Ticks != ticks || client.HasExited) { client.Dispose(); return; }
        _observedClient?.Dispose();
        _observedClient = client;
        _observedBrowser = browser;
        client.Exited += ClientExited;
        client.EnableRaisingEvents = true;
      }
      catch
      {
        if (_observedClient == client) { _observedClient = null; _observedBrowser = Guid.Empty; }
        client.Dispose();
        throw;
      }
    }
  }

  private void ClientExited(object? sender, EventArgs args)
  {
    Guid browser;
    lock (_updateGate)
    {
      if (_disposed || sender != _observedClient) return;
      browser = _observedBrowser;
      _observedClient?.Dispose();
      _observedClient = null;
    }
    _ = CheckUpdateHandoffAsync(browser);
  }

  private async Task CheckUpdateHandoffAsync(Guid browser)
  {
    try
    {
      // Give the primary watcher a head start and let the Store flush its log.
      await Task.Delay(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
      lock (_updateGate)
        if (_disposed || browser != _observedBrowser) return;
      // A regular exit has no verified handoff and returns immediately.
      // Do not terminate a newly started browser when Studio itself exits.
      await _runner.RunScriptAsync(_runtime.StartScript, ["-RecoverUpdateFrom", browser.ToString("D")],
        CancellationToken.None, captureOutput: false, timeoutMilliseconds: PowerShellRunner.StartTimeoutMilliseconds)
        .ConfigureAwait(false);
    }
    catch (Exception error) when (error is InvalidOperationException or IOException or TimeoutException or
      System.ComponentModel.Win32Exception or UnauthorizedAccessException or OperationCanceledException)
    { /* Manual open is still available. No automatic retries on a user exit. */ }
  }

  public DreamSkinStatus GetStatus() => ReadStatus(out _, out _);

  internal (DreamSkinStatus Status, Dictionary<string, int>? Settings) ReadManagerStatus(bool visible, string? previewIdentity)
  {
    var status = ReadStatus(out var framing, out var window);
    if (!status.WatcherRunning && window is { } target)
    {
      var binding = BindingFor(target, out var predecessor);
      status = binding switch
      {
        WindowBinding.Ordinary => status with { RestartTarget = target },
        WindowBinding.Recoverable => status with { ReconnectTarget = target },
        _ => status,
      };
      if (!status.Paused && binding == WindowBinding.Recoverable && predecessor != Guid.Empty)
        _ = ReconnectUpdatedWindowAsync(predecessor, target);
    }
    return (status, visible ? ReadStudioSettings(previewIdentity ?? status.AppearanceIdentity, status, framing) : null);
  }

  private enum WindowBinding { Ordinary, Managed, Recoverable, Unknown }

  // Also works if Studio was closed during the Store update. Use the existing
  // status read to schedule one bounded recovery per successor. Only
  // PowerShell can authorize the new version, private profile and browser.
  private async Task ReconnectUpdatedWindowAsync(Guid previous, CodexWindowIdentity target)
  {
    var key = (previous, target.Pid, target.StartedUtcTicks);
    lock (_updateGate)
    {
      if (_disposed || _lastUpdateReconnect == key) return;
      _lastUpdateReconnect = key;
    }
    try
    {
      // The tray has no status timer. Retry independently of the UI when
      // the new browser owns the port but has not finished loading a page.
      for (var attempt = 0; attempt < 3; attempt++)
      {
        if (attempt > 0)
        {
          await Task.Delay(TimeSpan.FromSeconds(attempt * 2)).ConfigureAwait(false);
          lock (_updateGate)
            if (_disposed || _lastUpdateReconnect != key) return;
          if (File.Exists(Path.Combine(_runtime.StateRoot, "paused")) || WatcherIsRunning() ||
              CodexClientViewport.SingleWindow() != target ||
              BindingFor(target, out var current) != WindowBinding.Recoverable || current != previous) return;
        }
        var result = await _runner.RunScriptAsync(_runtime.StartScript, [
          "-RequireUnpaused", "-ReconnectFromBrowser", previous.ToString("D"),
          "-ReconnectCodexPid", target.Pid.ToString(CultureInfo.InvariantCulture),
          "-ReconnectCodexStartedTicks", target.StartedUtcTicks.ToString(CultureInfo.InvariantCulture)
        ], CancellationToken.None, captureOutput: false, timeoutMilliseconds: PowerShellRunner.StartTimeoutMilliseconds)
          .ConfigureAwait(false);
        if (result.ExitCode == 0) { WatcherIsRunning(); return; }
      }
    }
    catch (Exception error) when (error is InvalidOperationException or IOException or TimeoutException or
      System.ComponentModel.Win32Exception or UnauthorizedAccessException or OperationCanceledException)
    { /* A manual reconnect remains available. */ }
  }

  private WindowBinding BindingFor(CodexWindowIdentity target) => BindingFor(target, out _);

  private WindowBinding BindingFor(CodexWindowIdentity target, out Guid predecessor)
  {
    predecessor = Guid.Empty;
    try
    {
      using var state = ReadStateFile(Path.Combine(_runtime.StateRoot, "state.json"), 1024 * 1024, optional: true);
      if (state is null) return WindowBinding.Ordinary;
      var root = state.RootElement;
      if (!root.TryGetProperty("managedCodexPid", out var pid) || !pid.TryGetInt32(out var id) || id <= 0 ||
          !root.TryGetProperty("managedCodexStartedAt", out var time) || time.ValueKind != JsonValueKind.String ||
          !DateTimeOffset.TryParse(time.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var started))
        return WindowBinding.Unknown;
      if (id == target.Pid && started.UtcDateTime.Ticks == target.StartedUtcTicks) return WindowBinding.Managed;
      if (root.TryGetProperty("profilePath", out var profile) &&
          string.Equals(profile.GetString(), Path.Combine(_runtime.StateRoot, "cdp-profile"), StringComparison.OrdinalIgnoreCase) &&
          root.TryGetProperty("port", out var port) && port.TryGetInt32(out var number) &&
          CodexClientViewport.OwnsStudioPort(target.Pid, number))
      {
        if ((!root.TryGetProperty("watcherStopped", out var stopped) || stopped.ValueKind == JsonValueKind.False) &&
            root.TryGetProperty("browserId", out var browser) && browser.ValueKind == JsonValueKind.String &&
            browser.TryGetGuid(out var previous) && root.TryGetProperty("codexExe", out var oldPath) &&
            oldPath.ValueKind == JsonValueKind.String && target.StartedUtcTicks > started.UtcDateTime.Ticks)
        {
          try
          {
            using var client = Process.GetProcessById(target.Pid);
            if (client.StartTime.ToUniversalTime().Ticks == target.StartedUtcTicks &&
                client.MainModule?.FileName is { } path && !string.Equals(path, oldPath.GetString(), StringComparison.OrdinalIgnoreCase))
              predecessor = previous;
          }
          catch (Exception error) when (error is ArgumentException or InvalidOperationException or
            System.ComponentModel.Win32Exception or NotSupportedException) { /* Optional hint only. */ }
        }
        return WindowBinding.Recoverable;
      }
      return WindowBinding.Ordinary;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
    { return WindowBinding.Unknown; }
  }

  private DreamSkinStatus ReadStatus(out WallpaperFraming framing, out CodexWindowIdentity? window)
  {
    framing = WallpaperFraming.Default;
    var themePath = Path.Combine(_runtime.StateRoot, "active-theme", "theme.json");
    var paused = File.Exists(Path.Combine(_runtime.StateRoot, "paused"));
    var watcherRunning = WatcherIsRunning();
    string? activeTheme = null;
    string? activeThemeId = null;
    string? framingIdentity = null;
    string? mediaPath = null;
    WallpaperKind? mediaKind = null;
    var reveal = 100;

    try
    {
      using var theme = ReadStateFile(themePath, 1024 * 1024, optional: true);
      if (theme?.RootElement.ValueKind == JsonValueKind.Object)
      {
        framing = WallpaperFraming.Read(theme.RootElement);
        if (theme.RootElement.TryGetProperty("name", out var nameElement))
        {
          if (nameElement.GetString() is { } name) activeTheme = WallpaperTitle.Limit(name);
        }
        if (theme.RootElement.TryGetProperty("id", out var idElement) &&
            idElement.ValueKind == JsonValueKind.String)
        {
          activeThemeId = idElement.GetString();
        }
        if (theme.RootElement.TryGetProperty("wallpaperFramingIdentity", out var identityElement) &&
            identityElement.ValueKind == JsonValueKind.String)
          framingIdentity = identityElement.GetString();
        if (theme.RootElement.TryGetProperty("image", out var imageElement))
        {
          var image = imageElement.GetString();
          if (!string.IsNullOrWhiteSpace(image))
          {
            mediaPath = Path.Combine(Path.GetDirectoryName(themePath)!, image);
            mediaKind = WallpaperCatalog.GetKind(mediaPath);
          }
        }
        if (theme.RootElement.TryGetProperty("media", out var mediaElement) &&
            mediaElement.TryGetProperty("opacity", out var opacityElement) &&
            opacityElement.TryGetDouble(out var opacity))
        {
          reveal = Math.Clamp((int)Math.Round(opacity * 100), 0, 100);
        }
        if (theme.RootElement.TryGetProperty("media", out mediaElement) &&
            mediaElement.TryGetProperty("type", out var mediaTypeElement) &&
            mediaTypeElement.ValueKind == JsonValueKind.String &&
            mediaTypeElement.GetString()?.Equals("scene", StringComparison.OrdinalIgnoreCase) == true)
        {
          mediaKind = WallpaperKind.Scene;
          if (mediaElement.TryGetProperty("scenePath", out var scenePathElement) &&
              scenePathElement.ValueKind == JsonValueKind.String &&
              File.Exists(scenePathElement.GetString()))
          {
            mediaPath = scenePathElement.GetString();
          }
        }
      }
    }
    catch
    {
      // Status rendering stays available even if an external process is replacing state atomically.
    }

    // A CLI process named codex.exe is not a desktop window. Reuse the
    // already-verified watcher identity on the normal, connected path.
    var client = watcherRunning ? (Running: true, Window: (CodexWindowIdentity?)null) : CodexClientViewport.Inspect();
    window = client.Window;
    var codexRunning = client.Running;
    return new DreamSkinStatus(
      watcherRunning,
      codexRunning,
      paused,
      activeTheme,
      mediaPath,
      mediaKind,
      reveal,
      ReadPanelTransparencyPercent(ThemePreferencesPath, activeThemeId),
      framingIdentity,
      activeThemeId);
  }

  private Task<ProcessResult> RunManagerCommandAsync(
    IEnumerable<string> arguments,
    CancellationToken cancellationToken) =>
    _runner.RunScriptAsync(
      _runtime.ManagerCommandScript,
      arguments,
      cancellationToken,
      timeoutMilliseconds: PowerShellRunner.DefaultTimeoutMilliseconds);

  private static SavedTheme ParseThemeResult(string json)
  {
    using var response = JsonDocument.Parse(json);
    return ParseSavedTheme(response.RootElement);
  }

  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }
    lock (_updateGate)
    {
      _disposed = true;
      _observedClient?.Dispose();
      _observedClient = null;
    }
    lock (_preloadLock)
    {
      if (_preload is { } pending) DiscardPreload(pending);
      _preload = null;
      _preloadRequested = null;
      ++_preloadGeneration;
    }
    _pendingSceneStream?.Dispose();
    _pendingSceneStream = null;
    _sceneStream?.Dispose();
    _sceneStream = null;
    _studioScene?.Dispose();
    _studioScene = null;
    _sceneLifetime.Dispose();
  }

  private async Task<T> RunWallpaperChangeAsync<T>(Func<Task<T>> change, CancellationToken cancellationToken)
  {
    await _wallpaperChange.WaitAsync(cancellationToken);
    try
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      return await change();
    }
    finally
    {
      _wallpaperChange.Release();
    }
  }

  private async Task<string?> ResolveScenePathAsync(
    IEnumerable<string> selection,
    CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(new[] { "-Action", "ResolveScene" }.Concat(selection), cancellationToken);
    result.ThrowIfFailed("读取 Wallpaper Engine 场景来源");
    using var response = JsonDocument.Parse(result.StandardOutput);
    var path = response.RootElement.GetProperty("scenePath");
    return path.ValueKind == JsonValueKind.Null ? null : path.GetString();
  }

  private async Task<bool> RefreshActiveSceneStreamAsync(CancellationToken cancellationToken)
  {
    var scenePath = await ResolveScenePathAsync(Array.Empty<string>(), cancellationToken);
    if (scenePath is null)
    {
      return false;
    }
    await ApplySceneStreamAsync(
      scenePath, new[] { "-Action", "UseSceneStream", "-RefreshActiveScene" },
      "恢复 Wallpaper Engine 场景", cancellationToken);
    return true;
  }

  private async Task<ProcessResult> ApplySceneStreamAsync(
    string scenePath,
    string[] arguments,
    string operation,
    CancellationToken cancellationToken)
  {
    ObjectDisposedException.ThrowIf(_disposed, this);
    var candidate = new SceneStreamHost(_runtime.StateRoot);
    _pendingSceneStream = candidate;
    try
    {
      var streamUrl = await candidate.StartAsync(scenePath, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      ObjectDisposedException.ThrowIf(_disposed, this);
      // Once publication begins, wait for the result before deciding which host to keep.
      var result = await RunManagerCommandAsync(
        arguments.Concat(new[] { "-Path", scenePath, "-StreamUrl", streamUrl }), CancellationToken.None);
      result.ThrowIfFailed(operation);
      await StopSceneStreamAsync();
      ObjectDisposedException.ThrowIf(_disposed, this);
      _sceneStream = candidate;
      return result;
    }
    catch
    {
      candidate.Dispose();
      throw;
    }
    finally
    {
      _pendingSceneStream = null;
    }
  }

  private async Task<ProcessResult> ApplyNonSceneCommandAsync(
    string[] arguments,
    string operation,
    CancellationToken cancellationToken)
  {
    var result = await RunManagerCommandAsync(arguments, cancellationToken);
    result.ThrowIfFailed(operation);
    await StopSceneStreamAsync();
    return result;
  }

  private async Task StopSceneStreamAsync()
  {
    _studioScene?.Dispose();
    _studioScene = null;
    var previous = _sceneStream;
    if (previous is null)
    {
      return;
    }
    try
    {
      await previous.StopAsync();
    }
    catch
    {
      // The theme change is already committed. Disposal retries cleanup.
    }
    finally
    {
      previous.Dispose();
      _sceneStream = null;
    }
  }

  private static SavedTheme ParseSavedTheme(JsonElement element)
  {
    return new SavedTheme(
      RequireJsonString(element, "themeId", "id"),
      RequireJsonString(element, "name"),
      ParseWallpaperKind(RequireJsonString(element, "mediaType")));
  }

  private static WallpaperEngineItem ParseWallpaperEngineItem(JsonElement element)
  {
    if (!element.TryGetProperty("length", out var lengthElement) || !lengthElement.TryGetInt64(out var length) ||
        length < 1)
    {
      throw new InvalidOperationException("Wallpaper Engine 条目缺少有效的媒体大小。");
    }
    return new WallpaperEngineItem(
      RequireJsonString(element, "workshopId"),
      RequireJsonString(element, "name"),
      RequireJsonString(element, "workshopRoot"),
      RequireJsonString(element, "projectDirectory"),
      RequireJsonString(element, "relativePath"),
      RequireJsonString(element, "mediaPath"),
      ParseWallpaperKind(RequireJsonString(element, "mediaType")),
      length);
  }

  private static string RequireJsonString(
    JsonElement element,
    string property,
    string? fallbackProperty = null)
  {
    if (element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()))
    {
      return value.GetString()!;
    }
    if (fallbackProperty is not null && element.TryGetProperty(fallbackProperty, out value) &&
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
    {
      return value.GetString()!;
    }
    throw new InvalidOperationException($"主题响应缺少有效字段：{property}。");
  }

  private static WallpaperKind ParseWallpaperKind(string mediaType) =>
    mediaType.Equals("video", StringComparison.OrdinalIgnoreCase)
      ? WallpaperKind.Video
      : mediaType.Equals("scene", StringComparison.OrdinalIgnoreCase)
        ? WallpaperKind.Scene
      : mediaType.Equals("image", StringComparison.OrdinalIgnoreCase)
        ? WallpaperKind.Image
        : throw new InvalidOperationException($"主题响应包含未知媒体类型：{mediaType}。");


}
