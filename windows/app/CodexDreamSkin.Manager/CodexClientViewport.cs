using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexDreamSkin.Manager;

internal enum CodexRecallResult { Unavailable, Presented, Background }

internal static class CodexClientViewport
{
  private const string PackageName = "OpenAI.Codex";
  private const string PublisherId = "2p2nqsd0c76g0";

  // A hint for choosing the action in Studio, never authorization to take
  // over a window. PowerShell rechecks the process, profile and endpoint.
  internal static bool OwnsStudioPort(int pid, int port)
  {
    if (pid <= 0 || port is < 1024 or > 65535) return false;
    // AF_INET / TCP_TABLE_OWNER_PID_LISTENER. Studio launches on 127.0.0.1.
    const int rowSize = 24;
    int size = 4096;
    for (int attempt = 0; attempt < 3 && size is >= 4 and <= 4 * 1024 * 1024; attempt++)
    {
      var rows = new byte[size];
      var result = GetExtendedTcpTable(rows, ref size, false, 2, 3, 0);
      if (result == 122) continue;
      if (result != 0 || size < 4 || size > rows.Length) return false;
      int count = BitConverter.ToInt32(rows, 0);
      if (count < 0 || count > (size - 4) / rowSize) return false;
      for (int i = 0; i < count; i++)
      {
        int start = 4 + i * rowSize;
        if (rows[start + 8] * 256 + rows[start + 9] == port &&
            BitConverter.ToUInt32(rows, start + 4) == 0x0100007f &&
            BitConverter.ToInt32(rows, start + 20) == pid) return true;
      }
      break;
    }
    return false;
  }

  [DllImport("iphlpapi.dll", ExactSpelling = true)]
  private static extern uint GetExtendedTcpTable([Out] byte[] rows, ref int size,
    [MarshalAs(UnmanagedType.Bool)] bool sorted, int family, int table, uint reserved);

  // Only offer a normal restart when there is exactly one registered app
  // window in our session. The startup script revalidates before closing.
  internal static CodexWindowIdentity? SingleWindow() => Inspect().Window;

  // Only foreground an existing visible browser window. A hidden tray
  // profile may no longer own a usable HWND and needs the verified wake path.
  internal static CodexRecallResult TryPresent(CodexWindowIdentity target)
  {
    if (target.Pid <= 0 || target.Window == 0) return CodexRecallResult.Unavailable;
    try
    {
      using var current = Process.GetCurrentProcess();
      using var host = Process.GetProcessById(target.Pid);
      var name = new StringBuilder(64);
      var window = target.Window;
      if (host.SessionId != current.SessionId || host.StartTime.ToUniversalTime().Ticks != target.StartedUtcTicks ||
          !IsCodexProcess(host.Id) || !host.ProcessName.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) ||
          !IsWindowVisible(window) || GetWindow(window, 4 /* GW_OWNER */) != 0 ||
          (GetWindowLongW(window, -20 /* GWL_EXSTYLE */) & 0x80 /* WS_EX_TOOLWINDOW */) != 0 ||
          GetClassNameW(window, name, name.Capacity) == 0 ||
          name.ToString() != "Chrome_WidgetWin_1" || host.MainWindowHandle != window || host.HasExited ||
          GetWindowThreadProcessId(window, out var owner) == 0 || owner != target.Pid)
        return CodexRecallResult.Unavailable;
      return PresentVerifiedWindow(window);
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
    { return CodexRecallResult.Unavailable; }
  }

  private static CodexRecallResult PresentVerifiedWindow(nint window)
  {
    if (IsIconic(window) && !ShowWindowAsync(window, 9)) return CodexRecallResult.Background; // SW_RESTORE
    // Windows may deny focus if the user started interacting elsewhere.
    // A foreground refusal must never result in another launch.
    return GetForegroundWindow() == window || SetForegroundWindow(window)
      ? CodexRecallResult.Presented : CodexRecallResult.Background;
  }

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern nint GetForegroundWindow();

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern nint GetWindow(nint window, uint command);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern int GetWindowLongW(nint window, int index);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool IsWindowVisible(nint window);

  [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
  private static extern int GetClassNameW(nint window, StringBuilder name, int length);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern uint GetWindowThreadProcessId(nint window, out int processId);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool ShowWindowAsync(nint window, int command);

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern bool SetForegroundWindow(nint window);

  internal static (bool Running, CodexWindowIdentity? Window) Inspect()
  {
    var running = false;
    using var current = Process.GetCurrentProcess();
    CodexWindowIdentity? identity = null;
    var candidates = Process.GetProcessesByName("ChatGPT");
    try
    {
      foreach (var candidate in candidates)
      {
        try
        {
          if (candidate.SessionId != current.SessionId || !IsCodexProcess(candidate.Id)) continue;
          running = true;
          var handle = candidate.MainWindowHandle;
          if (handle == 0) continue;
          if (identity is not null) return (true, null);
          identity = new CodexWindowIdentity(candidate.Id, candidate.StartTime.ToUniversalTime().Ticks, handle);
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
        { /* Process exited during enumeration. */ }
      }
      return (running, identity);
    }
    finally { foreach (var candidate in candidates) candidate.Dispose(); }
  }

  public static Size Find()
  {
    var largest = Size.Empty;
    foreach (var process in Process.GetProcessesByName("ChatGPT"))
    {
      using (process)
      {
        try
        {
          var window = process.MainWindowHandle;
          if (window == IntPtr.Zero || IsIconic(window) ||
              !GetClientRect(window, out var client) || !IsCodexProcess(process.Id))
          {
            continue;
          }
          var size = new Size(client.Right - client.Left, client.Bottom - client.Top);
          if (size.Width > 0 && size.Height > 0 && (long)size.Width * size.Height > (long)largest.Width * largest.Height)
          {
            largest = size;
          }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
          // The process can exit while enumerating windows.
        }
      }
    }
    return largest;
  }

  private static bool IsCodexProcess(int processId)
  {
    const int queryLimitedInformation = 0x1000;
    using var process = OpenProcess(queryLimitedInformation, false, processId);
    if (process.IsInvalid)
    {
      return false;
    }
    var family = new StringBuilder(128);
    var length = (uint)family.Capacity;
    var result = GetPackageFamilyName(process, ref length, family);
    if (result == 0)
    {
      return family.ToString().Equals($"{PackageName}_{PublisherId}", StringComparison.OrdinalIgnoreCase);
    }

    // Directly launched Store executables can run without a package identity.
    const int noPackageIdentity = 15700;
    var imagePath = new StringBuilder(1024);
    length = (uint)imagePath.Capacity;
    return result == noPackageIdentity && QueryFullProcessImageName(process, 0, imagePath, ref length) &&
      IsCodexStoreExecutable(imagePath.ToString());
  }

  private static bool IsCodexStoreExecutable(string path)
  {
    var appDirectory = Path.GetDirectoryName(path);
    var packageDirectory = Path.GetDirectoryName(appDirectory);
    var packageName = Path.GetFileName(packageDirectory);
    var windowsApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
    return string.Equals(Path.GetFileName(path), "ChatGPT.exe", StringComparison.OrdinalIgnoreCase) &&
      string.Equals(Path.GetFileName(appDirectory), "app", StringComparison.OrdinalIgnoreCase) &&
      string.Equals(Path.GetDirectoryName(packageDirectory), windowsApps, StringComparison.OrdinalIgnoreCase) &&
      packageName is not null && packageName.StartsWith($"{PackageName}_", StringComparison.OrdinalIgnoreCase) &&
      packageName.EndsWith($"_{PublisherId}", StringComparison.OrdinalIgnoreCase);
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct ClientRect
  {
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
  }

  [DllImport("kernel32.dll", ExactSpelling = true)]
  private static extern SafeProcessHandle OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

  [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
  private static extern int GetPackageFamilyName(SafeProcessHandle process, ref uint length, StringBuilder family);

  [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool QueryFullProcessImageName(
    SafeProcessHandle process, int flags, StringBuilder path, ref uint length);

  [DllImport("user32.dll", ExactSpelling = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool IsIconic(IntPtr window);

  [DllImport("user32.dll", ExactSpelling = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool GetClientRect(IntPtr window, out ClientRect client);
}
