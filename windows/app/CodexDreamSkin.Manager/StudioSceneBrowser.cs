using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace CodexDreamSkin.Manager;

// One headless Chromium installation per active manager. The page, cookies,
// network proxy and origin stay private to each scene. No TCP control port.
internal sealed class StudioSceneBrowser : IDisposable
{
  private const int IdleMs = 5000;
  private readonly object _gate = new();
  private readonly Dictionary<string, Action?> _leases = new(StringComparer.Ordinal);
  private readonly HashSet<Task> _retiring = [];
  private readonly System.Threading.Timer _idle;
  private Process? _controller;
  private string _root = "", _profile = "";
  private bool _closed;
  private long _idleUntil, _retryAfter;

  internal StudioSceneBrowser() => _idle = new(_ => OnIdle(), null, Timeout.Infinite, Timeout.Infinite);

  internal Process? ProcessSnapshot { get { lock (_gate) return _controller; } }

  // Load the controller while the worker validates the package. The browser
  // only starts after the worker has published its temporary loopback route.
  internal bool Reserve(RuntimeProvisioner runtime, string root, string id)
  {
    lock (_gate)
    {
      if (_closed || _leases.Count >= 4 || Environment.TickCount64 < _retryAfter) return false;
      if (_controller is null)
      {
        var script = Path.Combine(runtime.StudioSceneRoot, "scene-browser.mjs");
        if (!File.Exists(script)) return false;
        var profile = Guid.NewGuid().ToString("N");
        var dir = Path.Combine(root, profile);
        bool owned = false;
        try
        {
          if (Directory.Exists(dir) || File.Exists(dir)) return false;
          Directory.CreateDirectory(dir);
          if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) return false;
          owned = true;
          var start = new ProcessStartInfo(runtime.NodePath)
          {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = runtime.StudioSceneRoot,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
          };
          start.Environment["CODEX_SKIN_STUDIO_PARENT_PIPE"] = "1";
          start.ArgumentList.Add("--max-semi-space-size=2");
          start.ArgumentList.Add(script);
          start.ArgumentList.Add(dir);
          var process = Process.Start(start) ?? throw new InvalidOperationException();
          _controller = process;
          _root = root;
          _profile = profile;
          process.ErrorDataReceived += (_, _) => { };
          process.OutputDataReceived += (_, args) => Receive(process, args.Data);
          process.BeginErrorReadLine();
          process.BeginOutputReadLine();
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
          _retryAfter = Environment.TickCount64 + 30000;
          if (_controller is not null) RetireLocked();
          else if (owned) _ = RetiredSceneCache.CleanAsync(root, profile);
          return false;
        }
      }
      _idle.Change(Timeout.Infinite, Timeout.Infinite);
      _leases.Add(id, null);
      return true;
    }
  }

  internal bool Open(string id, string route, int width, int height, Action onLost)
  {
    var fields = route.Split(' ');
    if (fields.Length != 2 || fields[0].Length is < 4 or > 5 ||
        !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
        port is < 1024 or > 65535 || fields[1].Length != 48 || !fields[1].All(char.IsAsciiHexDigitLower))
      return false;
    lock (_gate)
    {
      if (_controller is null || !_leases.TryGetValue(id, out var existing) || existing is not null) return false;
      if (!SendLocked(FormattableString.Invariant($"open {id} {port} {fields[1]} {width} {height}"))) return false;
      _leases[id] = onLost;
      return true;
    }
  }

  private bool SendLocked(string message)
  {
    try
    {
      if (_controller is null || _controller.HasExited) return false;
      _controller.StandardInput.WriteLine(message);
      return true;
    }
    catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception) { return false; }
  }

  private void Receive(Process process, string? line)
  {
    Action? fallback = null;
    lock (_gate)
    {
      if (_controller != process) return;
      if (line is null)
      {
        // Only a closed control channel can fail over every scene. Do not
        // create a second browser for a normal disposal or a stale callback.
        var callbacks = _leases.Values.OfType<Action>().ToArray();
        // Chromium can exit normally with its last window. Do not put
        // the next independent launch into the failure backoff.
        if (_leases.Count != 0) _retryAfter = Environment.TickCount64 + 30000;
        _leases.Clear();
        RetireLocked();
        foreach (var onLost in callbacks) _ = Task.Run(onLost);
      }
      else if (line.Length == 39 && line.StartsWith("failed ", StringComparison.Ordinal) &&
               _leases.Remove(line[7..], out fallback)) ArmIdleLocked();
    }
    fallback?.Invoke();
  }

  internal void Release(string id)
  {
    lock (_gate)
    {
      if (!_leases.Remove(id, out var opened)) return;
      if (opened is not null) SendLocked("drop " + id);
      ArmIdleLocked();
    }
  }

  private void ArmIdleLocked()
  {
    if (_closed || _leases.Count != 0 || _controller is null) return;
    _idleUntil = Environment.TickCount64 + IdleMs;
    _idle.Change(IdleMs, Timeout.Infinite);
  }

  private void OnIdle()
  {
    lock (_gate)
    {
      if (_closed || _leases.Count != 0 || _controller is null) return;
      long remaining = _idleUntil - Environment.TickCount64;
      if (remaining > 0) _idle.Change((int)remaining, Timeout.Infinite);
      else RetireLocked();
    }
  }

  private void RetireLocked()
  {
    var process = _controller;
    if (process is null) return;
    _controller = null;
    var root = _root;
    var profile = _profile;
    var stop = Task.Run(async () =>
    {
      try
      {
        if (!process.HasExited)
        {
          try { process.StandardInput.Close(); }
          catch (Exception error) when (error is IOException or InvalidOperationException) { }
          if (!process.WaitForExit(650)) process.Kill(entireProcessTree: true);
        }
        if (!process.WaitForExit(800)) return;
      }
      catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException) { return; }
      finally { process.Dispose(); }
      await RetiredSceneCache.CleanAsync(root, profile).ConfigureAwait(false);
    });
    _retiring.Add(stop);
    _ = stop.ContinueWith(t => { lock (_gate) _retiring.Remove(t); }, CancellationToken.None,
      TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
  }

  public void Dispose()
  {
    Task[] pending;
    lock (_gate)
    {
      if (_closed) return;
      _closed = true;
      _idle.Dispose();
      _leases.Clear();
      RetireLocked();
      pending = _retiring.ToArray();
    }
    try { Task.WaitAll(pending, 1800); }
    catch (AggregateException) { }
  }
}
