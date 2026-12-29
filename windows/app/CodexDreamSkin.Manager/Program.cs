using System.Reflection;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CodexDreamSkin.Manager;

internal static class Program
{
  private const string MutexName = @"Local\CodexSkinStudio.Manager";
  private const string ProductName = "Codex Skin Studio";

  [STAThread]
  private static int Main(string[] args)
  {
    // Align native controls and the hosted WPF canvas to the destination
    // monitor. Per-monitor metrics are recomputed only at the DPI boundary.
    Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
    Application.EnableVisualStyles();
    Application.SetCompatibleTextRenderingDefault(false);

    // A read-only check for installed builds. Staged packages do not yet have an uninstall record.
    if (args.Length == 1 && args[0] == "--check-update-installation")
    {
      try
      {
        _ = StudioUpdateInstaller.InstallRoot();
        return AutoStartManager.TryReadEnabled(out _) ? 0 : 1;
      }
      catch { return 1; }
    }

    if (args.Length == 2 && args[0] == "--exit-for-uninstall")
    {
      return int.TryParse(args[1], out var targetPid) && targetPid > 0 &&
        SendToRunningManagerAsync("exit-for-uninstall", targetPid).GetAwaiter().GetResult() ? 0 : 1;
    }

    if (args.Length > 0 && args[0].Equals("--self-test", StringComparison.OrdinalIgnoreCase))
    {
      if (args.Length > 2 ||
          (args.Length == 2 && (!RuntimeProvisioner.IsInstalledBuild || !Path.IsPathFullyQualified(args[1]))))
        return 1;
      var testRoot = Directory.CreateTempSubdirectory("codex-skin-studio-self-test-");
      try
      {
        var testRuntime = new RuntimeProvisioner(testRoot.FullName, args.Length == 2 ? args[1] : null);
        testRuntime.EnsureExtracted();
        return SelfTest.Run(testRuntime);
      }
      catch
      {
        return 1;
      }
      finally
      {
        try { testRoot.Delete(recursive: true); } catch (IOException) { }
      }
    }

    var login = args.Contains("--windows-login", StringComparer.OrdinalIgnoreCase);
    var openCodex = !login && args.Contains("--open-codex", StringComparer.OrdinalIgnoreCase);
    using var mutex = new Mutex(true, MutexName, out var createdNew);
    if (!createdNew)
    {
      if (login) return SendToRunningManager("windows-login") ? 0 : 1;
      if (!openCodex && args.Contains("--minimized", StringComparer.OrdinalIgnoreCase)) return 0;
      var operation = openCodex ? "open-codex" : "show";
      if (SendToRunningManager(operation)) return 0;
      MessageBox.Show("无法联系正在运行的 Skin Studio。请稍候重试，或从系统托盘打开。",
        ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
      return 1;
    }

    try
    {
#if STUDIO_INSTALLED
      // The direct GUI shortcut replaces the PowerShell launcher. Keep its
      // shared-engine repair on cold starts, never on a running manager's IPC path.
      if (login || openCodex) AutoStartManager.PrepareLogin(StudioUpdateInstaller.InstallRoot());
#endif
      var runtime = new RuntimeProvisioner();
      // Prepare local UI resources while validating files. Do not start a service
      // or expose any controls until the runtime has passed validation.
      var validation = Task.Run(runtime.EnsureExtracted);
      var settings = new SettingsStore();
      _ = StudioTypography.Body;
      _ = StudioTheme.Current;
      validation.GetAwaiter().GetResult();
#if STUDIO_INSTALLED
      AutoStartManager.MigrateLegacyShortcut();
#endif
      var service = new DreamSkinService(runtime);
      var minimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
      var window = new MainForm(service, settings, minimized || login, login, openCodex);
      Application.Run(window);
      return 0;
    }
    catch (Exception exception)
    {
      var logPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CodexSkinStudio",
        "manager-error.log");
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}] {exception}\r\n");
      }
      catch
      {
        // The original exception is more important than secondary logging.
      }

      if (login) return 1;
      MessageBox.Show(
        $"启动失败：{exception.Message}\r\n\r\n日志：{logPath}",
        ProductName,
        MessageBoxButtons.OK,
        MessageBoxIcon.Error);
      return 1;
    }
  }

  private static bool SendToRunningManager(string operation)
    => SendToRunningManagerAsync(operation).GetAwaiter().GetResult();

  [DllImport("kernel32.dll", SetLastError = true)]
  private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int pid);

  [DllImport("user32.dll")]
  private static extern bool AllowSetForegroundWindow(int pid);

  // Explorer grants foreground permission to the shortcut process. Pass it
  // only to our existing manager, never to an arbitrary same-user pipe host.
  private static void GrantForegroundToManager(NamedPipeClientStream pipe)
  {
    try
    {
      if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid <= 0) return;
      using var manager = Process.GetProcessById(pid);
      using var current = Process.GetCurrentProcess();
      if (manager.SessionId == current.SessionId && Environment.ProcessPath is { } exe &&
          string.Equals(manager.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase) && !manager.HasExited)
        AllowSetForegroundWindow(pid);
    }
    catch (Exception e) when (e is ArgumentException or InvalidOperationException or
      System.ComponentModel.Win32Exception or NotSupportedException) { /* Activation is best effort. */ }
  }

  private static async Task<bool> SendToRunningManagerAsync(string operation, int? targetPid = null)
  {
    try
    {
      using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
      using var pipe = new NamedPipeClientStream(".", "CodexSkinStudio.Workspace.v1",
        PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
      await pipe.ConnectAsync(timeout.Token);
      if (operation == "open-codex") GrantForegroundToManager(pipe);
      pipe.ReadMode = PipeTransmissionMode.Byte;
      var request = targetPid.HasValue
        ? JsonSerializer.SerializeToUtf8Bytes(new { operation, targetPid, executable = Environment.ProcessPath })
        : JsonSerializer.SerializeToUtf8Bytes(new { operation });
      var prefix = new byte[4];
      BinaryPrimitives.WriteInt32LittleEndian(prefix, request.Length);
      await pipe.WriteAsync(prefix, timeout.Token);
      await pipe.WriteAsync(request, timeout.Token);
      await pipe.FlushAsync(timeout.Token);
      await pipe.ReadExactlyAsync(prefix, timeout.Token);
      var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
      if (length is <= 0 or > 4096) return false;
      var response = new byte[length];
      await pipe.ReadExactlyAsync(response, timeout.Token);
      using var document = JsonDocument.Parse(response);
      return document.RootElement.TryGetProperty("success", out var success) &&
        success.ValueKind == JsonValueKind.True;
    }
    catch (Exception error) when (error is IOException or TimeoutException or OperationCanceledException or
      UnauthorizedAccessException or JsonException)
    {
      return false;
    }
  }
}

internal static class SelfTest
{
  public static int Run(RuntimeProvisioner runtime)
  {
    try
    {
      if (!WallpaperCatalog.IsSupported("sample.mp4") ||
          !WallpaperCatalog.IsSupported("sample.webp") ||
          WallpaperCatalog.IsSupported("sample.exe"))
      {
        return 2;
      }

      var version = Assembly.GetExecutingAssembly().GetName().Version;
      if (version is null)
      {
        return 3;
      }
      if (!RunnerCanSetPlayback(runtime))
      {
        return 6;
      }
      return RunnerReturnsAfterParentExit(runtime) ? 0 : 5;
    }
    catch
    {
      return 4;
    }
  }

  private static bool RunnerCanSetPlayback(RuntimeProvisioner runtime)
  {
    using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var result = new PowerShellRunner(runtime).RunScriptAsync(
      runtime.ManagerCommandScript,
      new[] { "-Action", "StudioPlayback", "-PlaybackAction", "focus", "-StateRoot", runtime.StateRoot },
      cancellation.Token).GetAwaiter().GetResult();
    if (result.ExitCode != 0) return false;
    using var settings = System.Text.Json.JsonDocument.Parse(result.StandardOutput);
    return settings.RootElement.GetProperty("focused").GetBoolean();
  }

  private static bool RunnerReturnsAfterParentExit(RuntimeProvisioner runtime)
  {
    var temporary = Path.Combine(
      Path.GetTempPath(),
      "codex-dream-skin-runner-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temporary);
    var script = Path.Combine(temporary, "parent-exits-first.ps1");
    int? childProcessId = null;
    try
    {
      File.WriteAllText(
        script,
        """
        $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $stdout = Join-Path $PSScriptRoot 'child-stdout.log'
        $stderr = Join-Path $PSScriptRoot 'child-stderr.log'
        $pidFile = Join-Path $PSScriptRoot 'child.pid'
        $child = Start-Process -FilePath $powershell -ArgumentList @(
          '-NoProfile', '-Command', 'Start-Sleep -Seconds 5'
        ) -WindowStyle Hidden -PassThru `
          -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        Set-Content -LiteralPath $pidFile -Value $child.Id -Encoding Ascii
        """,
        new System.Text.UTF8Encoding(false));

      using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
      var stopwatch = System.Diagnostics.Stopwatch.StartNew();
      var result = new PowerShellRunner(runtime)
        .RunScriptAsync(
          script,
          Array.Empty<string>(),
          cancellation.Token,
          captureOutput: false)
        .GetAwaiter()
        .GetResult();
      stopwatch.Stop();

      var pidFile = Path.Combine(temporary, "child.pid");
      if (File.Exists(pidFile) &&
          int.TryParse(File.ReadAllText(pidFile).Trim(), out var parsedProcessId))
      {
        childProcessId = parsedProcessId;
      }

      return result.ExitCode == 0 &&
        childProcessId.HasValue &&
        stopwatch.Elapsed < TimeSpan.FromSeconds(3);
    }
    finally
    {
      if (childProcessId.HasValue)
      {
        try
        {
          using var child = System.Diagnostics.Process.GetProcessById(childProcessId.Value);
          if (!child.HasExited &&
              child.ProcessName.Equals("powershell", StringComparison.OrdinalIgnoreCase))
          {
            child.Kill(entireProcessTree: true);
            child.WaitForExit(1000);
          }
        }
        catch
        {
          // The short-lived test child may have already exited.
        }
      }
      Directory.Delete(temporary, true);
    }
  }
}
