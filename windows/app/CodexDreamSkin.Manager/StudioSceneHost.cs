using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal sealed class StudioSceneHost : IDisposable
{
  private readonly RuntimeProvisioner _runtime;
  private readonly string _id = Guid.NewGuid().ToString("N");
  private readonly string _root;
  private readonly string _directory;
  private Process? _process;

  public StudioSceneHost(RuntimeProvisioner runtime)
  {
    _runtime = runtime;
    _root = Path.Combine(runtime.StateRoot, "scene-live");
    _directory = Path.Combine(_root, _id);
  }

  public string FirstFrame => Path.Combine(_directory, "first.jpg");
  public bool IsReady => _process is { HasExited: false } && File.Exists(FirstFrame);
  private string Ticket => Path.Combine(_runtime.StateRoot, "studio-scene-active.json");

  public async Task StartAsync(string source, CancellationToken cancellationToken)
  {
    Directory.CreateDirectory(_root);
    if (File.GetAttributes(_root).HasFlag(FileAttributes.ReparsePoint))
      throw new IOException("场景运行目录无效。");
    Directory.CreateDirectory(_directory);
    if (File.GetAttributes(_directory).HasFlag(FileAttributes.ReparsePoint))
      throw new IOException("场景运行目录无效。");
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
    var (width, height) = SceneStreamResolution.ForStudioPackage(source);
    launch.ArgumentList.Add(width.ToString(CultureInfo.InvariantCulture));
    launch.ArgumentList.Add(height.ToString(CultureInfo.InvariantCulture));
    _process = Process.Start(launch) ?? throw new InvalidOperationException("场景进程启动失败。");
    _process.ErrorDataReceived += (_, _) => { };
    _process.BeginErrorReadLine();
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(20));
    try
    {
      if (await _process.StandardOutput.ReadLineAsync(timeout.Token) != "studio-scene-ready" ||
          _process.HasExited || !File.Exists(FirstFrame))
        throw new InvalidOperationException("场景未能生成首帧。");
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
      throw new TimeoutException("场景首帧准备超时。");
    }
  }

  public void Publish()
  {
    if (_process is null || _process.HasExited) throw new InvalidOperationException("场景进程已结束。");
    using var file = File.OpenRead(FirstFrame);
    var sha256 = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
    var temporary = Ticket + "." + _id + ".tmp";
    try
    {
      File.WriteAllText(temporary, JsonSerializer.Serialize(new { id = _id, sha256 }));
      File.Move(temporary, Ticket, overwrite: true);
    }
    finally { File.Delete(temporary); }
  }

  public void Dispose()
  {
    if (_process is { } process)
    {
      try
      {
        if (!process.HasExited) process.Kill(entireProcessTree: true);
        process.WaitForExit(800);
      }
      catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
      process.Dispose();
      _process = null;
    }
    try
    {
      if (new FileInfo(Ticket) is { Exists: true, Length: <= 1024 } &&
          File.ReadAllText(Ticket).Contains(_id, StringComparison.Ordinal)) File.Delete(Ticket);
      if (Path.GetDirectoryName(_directory) == _root && Path.GetFileName(_directory) == _id &&
          Directory.Exists(_directory) && !File.GetAttributes(_directory).HasFlag(FileAttributes.ReparsePoint))
        Directory.Delete(_directory, recursive: true);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
  }
}
