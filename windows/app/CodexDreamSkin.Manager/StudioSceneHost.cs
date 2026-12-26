using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed class StudioSceneHost : IDisposable, IAsyncDisposable
{
  private readonly RuntimeProvisioner _runtime;
  private readonly string _id = Guid.NewGuid().ToString("N");
  private readonly string _root;
  private readonly string _directory;
  private Process? _process;
  private bool _ownsDirectory, _published, _sharedBrowser;
  private Task? _retirement;
  private readonly Lifetime _lifetime;
  private readonly object _input = new();
  private string? _widgetIdentity;
  private bool _audioEnabled, _mediaEnabled, _inspecting;
  private readonly SemaphoreSlim _stillGate = new(1, 1);
  private bool _widgetsChanged, _stillPipeUnavailable;
  private int _stillWidth, _stillHeight;
  private long _checkActivity;
  private volatile bool _playing;

  private bool SendWidgetMessage(string message)
  {
    // Never hold the lifetime lock during pipe I/O. A closing inspector
    // can retire independently while the current wallpaper stays active.
    lock (_input)
    {
      try
      {
        if (_process is not { HasExited: false } process) return false;
        process.StandardInput.WriteLine(message);
        return true;
      }
      catch (Exception error) when (error is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
      return false;
    }
  }

  // Only the published host uses this channel after the initial ready line.
  // Drain the reply even if Studio changes selection mid-read. A late JPEG
  // must never be interpreted as the next request's response.
  internal async Task<System.Windows.Media.Imaging.BitmapSource?> ReadWidgetStillAsync(CancellationToken token)
  {
    await _stillGate.WaitAsync(token).ConfigureAwait(false);
    try
    {
      token.ThrowIfCancellationRequested();
      if (_stillPipeUnavailable || _process is not { HasExited: false } process ||
          !SendWidgetMessage("{\"still\":true}")) return null;
      var frame = new ScenePreviewFrame(_stillWidth, _stillHeight);
      await frame.ReadAsync(process.StandardOutput.BaseStream, CancellationToken.None)
        .WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
      token.ThrowIfCancellationRequested();
      return frame.FrozenImage();
    }
    catch (TimeoutException) { _stillPipeUnavailable = true; return null; }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException
      or NotSupportedException or System.ComponentModel.Win32Exception) { return null; }
    finally { _stillGate.Release(); }
  }

  private bool IsPlaying()
  {
    if (_inspecting) return true;
    long now = Environment.TickCount64;
    if (now >= _checkActivity)
    {
      _checkActivity = now + 700;
      try { _playing = File.GetLastWriteTimeUtc(Path.Combine(_directory, "playing")) > DateTime.UtcNow.AddSeconds(-3); }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _playing = false; }
    }
    return _playing;
  }

  // Include inspection, not-yet-published and preheated scenes in shutdown.
  // Waiting only for hosts already being cleaned misses a session in Launch.
  internal sealed class Lifetime : IDisposable
  {
    internal readonly StudioSceneBrowser Browser = new();
    internal readonly HashSet<Task> Retiring = [];
    internal readonly HashSet<StudioSceneHost> Live = [];
    internal bool Closed, RecoveryStarted;
    private bool _meterRunning, _mediaRunning;

    internal StudioSceneHost? WidgetPreview(string? identity)
    {
      lock (this)
        return Closed || identity is null ? null : Live.FirstOrDefault(host =>
          host._published && host._widgetsChanged && host._widgetIdentity == identity);
    }

    internal void SetWidgets(string identity, Dictionary<string, bool> settings)
    {
      StudioSceneHost[] targets;
      lock (this)
      {
        if (Closed) return;
        targets = Live.Where(host => host._widgetIdentity == identity).ToArray();
        foreach (var host in targets)
        {
          host._widgetsChanged = true;
          host._audioEnabled = settings.GetValueOrDefault("audio");
          host._mediaEnabled = settings.GetValueOrDefault("media");
        }
        EnsureWidgetWorkers();
      }
      var message = JsonSerializer.Serialize(new { settings });
      foreach (var host in targets) host.SendWidgetMessage(message);
      lock (this) Monitor.PulseAll(this);
    }

    private static bool WantsTrack(StudioSceneHost host) => host._mediaEnabled && (host._published || host._inspecting);
    private static bool WantsMeter(StudioSceneHost host) => host._audioEnabled && (host._published || host._inspecting);

    // One MTA worker for the entire app, only while a visible consumer
    // explicitly requests the meter. Warm, unpublished scenes never start it.
    internal void EnsureWidgetWorkers()
    {
      if (!_mediaRunning && !Closed && Live.Any(WantsTrack))
      {
        _mediaRunning = true;
        new Thread(ReadTracks) { IsBackground = true, Name = "Studio media title" }.Start();
      }
      if (_meterRunning || Closed || !Live.Any(WantsMeter)) return;
      _meterRunning = true;
      new Thread(ReadLevels) { IsBackground = true, Name = "Studio output level" }.Start();
    }

    private void ReadTracks()
    {
      using var reader = new NowPlayingReader();
      while (true)
      {
        StudioSceneHost[] targets;
        lock (this)
        {
          targets = Live.Where(WantsTrack).ToArray();
          if (Closed || targets.Length == 0) { _mediaRunning = false; return; }
        }
        if (targets.Any(host => host.IsPlaying()))
        {
          var (title, artist) = reader.Read();
          string track = title.Length == 0 ? "" : artist.Length == 0 ? title : title + " · " + artist;
          var message = JsonSerializer.Serialize(new { track });
          foreach (var host in targets)
          {
            lock (this) { if (Closed || !Live.Contains(host) || !WantsTrack(host)) continue; }
            if (host.IsPlaying()) host.SendWidgetMessage(message);
          }
        }
        lock (this) { if (!Closed && Live.Any(WantsTrack)) Monitor.Wait(this, 1800); }
      }
    }

    private void ReadLevels()
    {
      using var meter = new OutputPeakMeter();
      int last = -1, count = 0;
      while (true)
      {
        StudioSceneHost[] targets;
        lock (this)
        {
          targets = Live.Where(WantsMeter).ToArray();
          if (Closed || targets.Length == 0) { _meterRunning = false; return; }
        }
        if (!targets.Any(host => host.IsPlaying())) { Thread.Sleep(440); continue; }
        int peak = meter.ReadPercent();
        if (peak != 0 || last != peak || ++count >= 16)
        {
          string message = JsonSerializer.Serialize(new { peak });
          foreach (var host in targets) if (host.IsPlaying()) host.SendWidgetMessage(message);
          last = peak;
          count = 0;
        }
        Thread.Sleep(60);
      }
    }

    internal StudioUsageRoot[] Snapshot()
    {
      Process?[] hosts;
      lock (this) hosts = Live.Select(host => host._process).Append(Browser.ProcessSnapshot).ToArray();
      return hosts.Select(StudioUsage.Identify).OfType<StudioUsageRoot>().ToArray();
    }

    public void Dispose()
    {
      Task[] pending;
      lock (this)
      {
        if (Closed) return;
        Closed = true;
        foreach (var host in Live.ToArray()) host.Dispose();
        pending = Retiring.ToArray();
      }
      Browser.Dispose();
      try { Task.WaitAll(pending, 1800); }
      catch (AggregateException) { }
    }
  }

  public StudioSceneHost(RuntimeProvisioner runtime, Lifetime lifetime)
  {
    _lifetime = lifetime;
    _runtime = runtime;
    _root = Path.Combine(runtime.StateRoot, "scene-live");
    _directory = Path.Combine(_root, _id);
  }

  internal string? PosterDigest { get; private set; }
  internal bool PrimeEncoder { get; init; }
  public string FirstFrame => Path.Combine(_directory, "first.jpg");
  public bool IsReady => _process is { HasExited: false } && File.Exists(FirstFrame);
  private string Ticket => Path.Combine(_runtime.StateRoot, "studio-scene-active.json");

  private (int Width, int Height) Launch(string source, int previewEdge = 0)
  {
    var resolution = SceneStreamResolution.ForStudioPackage(source);
    lock (_lifetime)
    {
      ObjectDisposedException.ThrowIf(_lifetime.Closed || _retirement is not null, this);
      if (_ownsDirectory) throw new InvalidOperationException("场景已启动。");
      return LaunchProcess(source, previewEdge, resolution);
    }
  }

  private (int Width, int Height) LaunchProcess(string source, int previewEdge, (int Width, int Height) resolution)
  {
    Directory.CreateDirectory(_root);
    if (File.GetAttributes(_root).HasFlag(FileAttributes.ReparsePoint))
      throw new IOException("场景运行目录无效。");
    if (Directory.Exists(_directory) || File.Exists(_directory))
      throw new IOException("场景会话目录已存在。");
    Directory.CreateDirectory(_directory);
    if (File.GetAttributes(_directory).HasFlag(FileAttributes.ReparsePoint))
      throw new IOException("场景运行目录无效。");
    if (!_lifetime.RecoveryStarted)
    {
      _lifetime.RecoveryStarted = true;
      _ = Task.Run(() => RetiredSceneCache.Recover(_root));
    }
    _ownsDirectory = true;
    _lifetime.Live.Add(this);
    var launch = new ProcessStartInfo(_runtime.NodePath)
    {
      CreateNoWindow = true,
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      RedirectStandardInput = true,
      WorkingDirectory = _runtime.StudioSceneRoot,
    };
    launch.Environment["CODEX_SKIN_STUDIO_PARENT_PIPE"] = "1";
    launch.Environment["CODEX_SKIN_STUDIO_POSTER_RECEIPT"] = "1";
    launch.Environment["CODEX_SKIN_STUDIO_PRIME_ENCODER"] = PrimeEncoder && previewEdge <= 0 ? "1" : "0";
    launch.StandardInputEncoding = new System.Text.UTF8Encoding(false);
    _widgetIdentity = WallpaperAppearance.Identity(source);
    try
    {
      if (_widgetIdentity is not null)
      {
        var settings = SceneWidgetStore.Read(_runtime.StateRoot, _widgetIdentity);
        launch.Environment["STUDIO_SCENE_WIDGETS"] = JsonSerializer.Serialize(settings);
        _widgetsChanged = settings.Count > 0;
        _audioEnabled = settings.GetValueOrDefault("audio");
        _mediaEnabled = settings.GetValueOrDefault("media");
      }
    }
    catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
    { /* Unreadable optional settings must not prevent playback. */ }
    // The live stream creates many short-lived packet strings. Keep V8's
    // young generation small without limiting the size of a loaded scene.
    if (previewEdge <= 0) launch.ArgumentList.Add("--max-semi-space-size=4");
    launch.ArgumentList.Add(Path.Combine(_runtime.StudioSceneRoot, "live-host.mjs"));
    launch.ArgumentList.Add(source);
    launch.ArgumentList.Add(_directory);
    var (width, height) = resolution;
    _stillWidth = Math.Max(2, width / 2);
    _stillHeight = Math.Max(2, height / 2);
    if (previewEdge > 0)
    {
      var scale = Math.Min(Math.Clamp(previewEdge, 480, 1280) / (double)Math.Max(width, height),
        Math.Sqrt(1280d * 720 / (width * height)));
      width = Math.Max(2, 2 * (int)Math.Floor(width * scale / 2));
      height = Math.Max(2, 2 * (int)Math.Floor(height * scale / 2));
    }
    launch.ArgumentList.Add(width.ToString(CultureInfo.InvariantCulture));
    launch.ArgumentList.Add(height.ToString(CultureInfo.InvariantCulture));
    if (previewEdge > 0) launch.ArgumentList.Add("--inspect-scene");
    // An inspector owns its own binary output pipe. Only a full scene
    // accepts an authenticated, one-line route before its readiness receipt.
    _sharedBrowser = previewEdge <= 0 && _lifetime.Browser.Reserve(_runtime, _root, _id);
    launch.Environment["CODEX_SKIN_STUDIO_SHARED_BROWSER"] = _sharedBrowser ? "1" : "0";
    _process = Process.Start(launch) ?? throw new InvalidOperationException("场景进程启动失败。");
    if (_sharedBrowser)
    {
      // A worker can exit while a wallpaper is still selected. In that case
      // the pooled page must not outlive the worker that owns its server.
      _process.Exited += (_, _) => _lifetime.Browser.Release(_id);
      _process.EnableRaisingEvents = true;
    }
    _process.ErrorDataReceived += (_, args) =>
    {
      if (_sharedBrowser && args.Data == "studio-scene-route-failed") _lifetime.Browser.Release(_id);
    };
    _process.BeginErrorReadLine();
    return (width, height);
  }

  public async Task StartAsync(string source, CancellationToken cancellationToken)
  {
    var (width, height) = await Task.Run(() => Launch(source), cancellationToken).ConfigureAwait(false);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(20));
    try
    {
      var signal = await _process!.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
      const string route = "studio-scene-route:";
      if (_sharedBrowser && signal?.StartsWith(route, StringComparison.Ordinal) == true)
      {
        void Fallback()
        {
          lock (_lifetime) { if (_lifetime.Closed || _retirement is not null) return; }
          SendWidgetMessage("{\"dedicated\":true}");
        }
        if (!_lifetime.Browser.Open(_id, signal[route.Length..], width, height, Fallback))
        {
          _lifetime.Browser.Release(_id);
          Fallback();
        }
        signal = await _process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
      }
      const string prefix = "studio-scene-ready:";
      if (signal?.StartsWith(prefix, StringComparison.Ordinal) == true &&
          WallpaperAppearance.ValidIdentity(signal[prefix.Length..]))
        PosterDigest = signal[prefix.Length..];
      if ((PosterDigest is null && signal != "studio-scene-ready") || _process.HasExited || !File.Exists(FirstFrame))
        throw new InvalidOperationException("场景未能生成首帧。");
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
      throw new TimeoutException("场景首帧准备超时。");
    }
  }

  internal async Task InspectAsync(string source, int previewEdge, Func<ScenePreviewFrame, Task> present, CancellationToken token,
    bool firstOnly = false)
  {
    token.ThrowIfCancellationRequested();
    var (width, height) = Launch(source, previewEdge);
    if (!firstOnly)
    {
      lock (_lifetime) { _inspecting = true; _lifetime.EnsureWidgetWorkers(); }
    }
    var stream = _process!.StandardOutput.BaseStream;
    var reader = new ScenePreviewFrame(width, height);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
    using var signal = timeout.Token.Register(() =>
    {
      // A synchronous Windows pipe read can outlive cancellation. Closing
      // our end of the parent pipe also releases the renderer in that case.
      try { _process?.StandardInput.Close(); }
      catch (Exception error) when (error is IOException or InvalidOperationException) { }
    });
    timeout.CancelAfter(TimeSpan.FromSeconds(20));
    while (true)
    {
      await reader.ReadAsync(stream, timeout.Token).ConfigureAwait(false);
      timeout.CancelAfter(TimeSpan.FromSeconds(5));
      await present(reader).ConfigureAwait(false);
      if (firstOnly) return;
    }
  }

  public void Publish(string? existingPoster = null)
  {
    if (_process is null || _process.HasExited) throw new InvalidOperationException("场景进程已结束。");
    using var file = File.OpenRead(existingPoster ?? FirstFrame);
    if (file.Length is < 1 or > 10 * 1024 * 1024) throw new IOException("场景首帧尺寸无效。");
    var sha256 = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
    var temporary = Ticket + "." + _id + ".tmp";
    bool created = false;
    try
    {
      using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
      {
        created = true;
        JsonSerializer.Serialize(stream, new { id = _id, sha256 });
      }
      lock (_lifetime)
      {
        if (_retirement is not null || _lifetime.Closed || _process.HasExited)
          throw new IOException("场景进程已结束。");
        File.Move(temporary, Ticket, overwrite: existingPoster is null);
        created = false;
        _published = true;
        _lifetime.EnsureWidgetWorkers();
      }
    }
    finally
    {
      if (created)
        try { File.Delete(temporary); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
  }

  public void Dispose() => _ = Retire();
  public ValueTask DisposeAsync() => new(Retire());

  private Task Retire()
  {
    lock (_lifetime)
    {
      if (_retirement is not null) return _retirement;
      if (!_ownsDirectory) return _retirement = Task.CompletedTask;
      _lifetime.Live.Remove(this);
      if (_mediaEnabled) Monitor.PulseAll(_lifetime);
      // Retire our own publication before returning. A delayed cleanup must
      // never remove the ticket of a later wallpaper.
      if (_published)
      {
        try
        {
          if (new FileInfo(Ticket) is { Exists: true, Length: <= 1024 } &&
              File.ReadAllText(Ticket).Contains(_id, StringComparison.Ordinal)) File.Delete(Ticket);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
      }
      _retirement = Task.Run(StopAndCleanAsync);
      _lifetime.Retiring.Add(_retirement);
      _ = _retirement.ContinueWith(task =>
      {
        lock (_lifetime) _lifetime.Retiring.Remove(task);
      }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
      return _retirement;
    }
  }

  private async Task StopAndCleanAsync()
  {
    if (_sharedBrowser) _lifetime.Browser.Release(_id);
    bool exited = _process is null;
    if (_process is { } process)
    {
      try
      {
        if (!process.HasExited) process.Kill(entireProcessTree: true);
        exited = process.WaitForExit(800);
      }
      catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception
        or AggregateException or NotSupportedException)
      { }
      finally { process.Dispose(); }
    }
    if (!exited) return;
    await RetiredSceneCache.CleanAsync(_root, _id).ConfigureAwait(false);
  }
}
