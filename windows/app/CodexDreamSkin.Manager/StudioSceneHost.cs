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
  private bool _ownsDirectory, _published;
  private Task? _retirement;
  private readonly Lifetime _lifetime;

  // Include inspection, not-yet-published and preheated scenes in shutdown.
  // Waiting only for hosts already being cleaned misses a session in Launch.
  internal sealed class Lifetime : IDisposable
  {
    internal readonly HashSet<Task> Retiring = [];
    internal readonly HashSet<StudioSceneHost> Live = [];
    internal bool Closed, RecoveryStarted;

    internal StudioUsageRoot[] Snapshot()
    {
      Process?[] hosts;
      lock (this) hosts = Live.Select(host => host._process).ToArray();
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
    launch.ArgumentList.Add(Path.Combine(_runtime.StudioSceneRoot, "live-host.mjs"));
    launch.ArgumentList.Add(source);
    launch.ArgumentList.Add(_directory);
    var (width, height) = resolution;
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
    _process = Process.Start(launch) ?? throw new InvalidOperationException("场景进程启动失败。");
    _process.ErrorDataReceived += (_, _) => { };
    _process.BeginErrorReadLine();
    return (width, height);
  }

  public async Task StartAsync(string source, CancellationToken cancellationToken)
  {
    await Task.Run(() => Launch(source), cancellationToken).ConfigureAwait(false);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(20));
    try
    {
      if (await _process!.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false) != "studio-scene-ready" ||
          _process.HasExited || !File.Exists(FirstFrame))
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
    try
    {
      File.WriteAllText(temporary, JsonSerializer.Serialize(new { id = _id, sha256 }));
      File.Move(temporary, Ticket, overwrite: existingPoster is null);
      _published = true;
    }
    finally { File.Delete(temporary); }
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
    string? retirement = null;
    // The renderer can exit before its file locks disappear. Retry only the
    // generated directory that this instance created, off the UI thread.
    foreach (int wait in new[] { 70, 110, 220, 380, 680 })
    {
      await Task.Delay(wait).ConfigureAwait(false);
      try
      {
        if (!Directory.Exists(_directory) || Path.GetDirectoryName(_directory) != _root ||
            Path.GetFileName(_directory) != _id || File.GetAttributes(_root).HasFlag(FileAttributes.ReparsePoint)
            || File.GetAttributes(_directory).HasFlag(FileAttributes.ReparsePoint)) return;
        if (wait == 220) retirement = RetiredSceneCache.Record(_root, _id);
        Directory.Delete(_directory, recursive: true);
        if (retirement is not null) File.Delete(retirement);
        return;
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
  }
}
