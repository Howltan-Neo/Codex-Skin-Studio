using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodexDreamSkin.Manager;

// Both choices share a single startup entry. A shortcut created by Setup
// predates the Codex option and means tray-only, even on a fresh profile.
internal readonly record struct LoginOptions(bool Tray, bool Codex)
{
  internal bool Enabled => Tray || Codex;
  internal static LoginOptions Read(AppSettings settings, bool registered) => registered
    ? new(!settings.OpenCodexAtLogin || settings.StartWithWindows, settings.OpenCodexAtLogin)
    : default;

  internal static void Apply(AppSettings settings, bool registered, LoginOptions next,
    Action<bool> register, Action<AppSettings> save)
  {
    var previous = (settings.StartWithWindows, settings.OpenCodexAtLogin);
    if (next.Enabled != registered || next.Codex) register(next.Enabled);
    (settings.StartWithWindows, settings.OpenCodexAtLogin) = (next.Tray, next.Codex);
    try { save(settings); }
    catch
    {
      (settings.StartWithWindows, settings.OpenCodexAtLogin) = previous;
      if (next.Enabled != registered) register(registered);
      throw;
    }
  }
}

internal enum DesktopShortcutState { Missing, Owned, Conflict }

internal static class AutoStartManager
{
  private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
  private const string ValueName = "CodexSkinStudioManager";

  private static string Command => $"\"{Environment.ProcessPath ?? throw new InvalidOperationException("无法确定管理器路径。")}\" --minimized";
  private static bool OwnsCommand(object? value) => value is string command &&
    (command.Equals(Command, StringComparison.OrdinalIgnoreCase) ||
     command.Equals(Command + " --windows-login", StringComparison.OrdinalIgnoreCase));
  private static string StartupFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
    "Codex Skin Studio.lnk");
  private static string InstallRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));

  public static bool TryReadEnabled(out bool enabled)
  {
    enabled = false;
    try
    {
      using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
      enabled = OwnsCommand(key?.GetValue(ValueName));
#if STUDIO_INSTALLED
      enabled |= ConfigureShortcut(InstallRoot, StartupFile, null);
#endif
      return true;
    }
    catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException
      or IOException or COMException or InvalidOperationException)
    {
      return false;
    }
  }

  public static void SetEnabled(bool enabled)
  {
    using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true)
      ?? throw new InvalidOperationException("无法打开当前用户启动项。");
    var existing = key.GetValue(ValueName);
    bool ours = OwnsCommand(existing);
#if STUDIO_INSTALLED
    ConfigureShortcut(InstallRoot, StartupFile, enabled);
    // Retire only the exact legacy entry for this install after the shortcut succeeds.
    if (ours) key.DeleteValue(ValueName, false);
#else
    if (enabled)
    {
      if (existing != null && !ours) throw new InvalidOperationException("另一个版本已配置开机启动。");
      key.SetValue(ValueName, Command + " --windows-login", RegistryValueKind.String);
    }
    else if (ours) key.DeleteValue(ValueName, false);
#endif
  }

  private const string LoginArguments = "--minimized --windows-login";
  private static string PowerShell => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

  // Explorer starts our WinExe. Hiding PowerShell after console allocation is too late.
  internal static void PrepareLogin(string app)
  {
    var script = new FileInfo(Path.Combine(app, "setup-bootstrap.ps1"));
    if (!script.Exists || script.Attributes.HasFlag(FileAttributes.ReparsePoint))
      throw new IOException("无法验证开机启动脚本，请修复安装。");
    var info = new ProcessStartInfo(PowerShell)
    {
      UseShellExecute = false,
      CreateNoWindow = true,
      WorkingDirectory = app,
      ArgumentList = { "-NoProfile", "-NonInteractive", "-STA", "-ExecutionPolicy", "RemoteSigned",
        "-File", script.FullName, "-PrepareLogin", "-Silent" }
    };
    using var process = Process.Start(info) ?? throw new IOException("无法准备开机启动环境。");
    process.WaitForExit();
    if (process.ExitCode != 0) throw new IOException($"开机启动环境检查失败 ({process.ExitCode})。");
  }

  // Migrate only existing shortcuts owned by this installation.
  internal static void MigrateLegacyShortcut()
  {
    try { ConfigureShortcut(InstallRoot, StartupFile, true, migrateOnly: true); }
    catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException
      or IOException or COMException or InvalidOperationException) { }
  }

  internal static bool ConfigureShortcut(string app, string file, bool? enabled, bool migrateOnly = false)
    => ConfigureLink(app, file, enabled, migrateOnly, desktopCodex: false);

  private static string DesktopShortcutPath(string directory) =>
    Path.Combine(directory, "Codex - 带壁纸启动.lnk");

  internal static DesktopShortcutState InspectCodexDesktopShortcut(string app, string directory)
  {
    var file = DesktopShortcutPath(directory);
    if (!Path.IsPathFullyQualified(file) || !Directory.Exists(directory))
      throw new IOException("无法访问桌面目录。");
    if (Directory.Exists(file)) return DesktopShortcutState.Conflict;
    if (!File.Exists(file)) return DesktopShortcutState.Missing;
    return ConfigureLink(app, file, null, false, desktopCodex: true)
      ? DesktopShortcutState.Owned : DesktopShortcutState.Conflict;
  }

  internal static void CreateCodexDesktopShortcut(string app, string directory)
    => ConfigureLink(app, DesktopShortcutPath(directory), true, false, desktopCodex: true);

  private static bool ConfigureLink(string app, string file, bool? enabled, bool migrateOnly, bool desktopCodex)
  {
    if (!Path.IsPathFullyQualified(file)) throw new IOException("无法确定快捷方式目录。");
    var arguments = desktopCodex ? "--open-codex" : LoginArguments;
    bool exists = File.Exists(file);
    if (!exists && (enabled != true || migrateOnly)) return false;
    var directory = Path.GetDirectoryName(file)!;
    for (var parent = new DirectoryInfo(directory); parent != null; parent = parent.Parent)
      if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("快捷方式目录受重定向。");
    if (exists && File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
      throw new IOException("启动快捷方式受重定向。");
    string target = Path.Combine(app, @"payload\CodexSkinStudioManager.exe");
    string bootstrap = Path.Combine(app, "setup-bootstrap.ps1");
    string legacyArgs = $"-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File \"{bootstrap}\" -LaunchTray";
    var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("无法访问 Windows 快捷方式。");
    dynamic shell = Activator.CreateInstance(type)!;
    string path = Path.Combine(directory, $"Studio-{Guid.NewGuid():N}.lnk");
    try
    {
      if (exists)
      {
        dynamic current = shell.CreateShortcut(file);
        try
        {
          string exe = current.TargetPath;
          string args = current.Arguments;
          bool native = target.Equals(exe, StringComparison.OrdinalIgnoreCase)
            && arguments.Equals(args, StringComparison.OrdinalIgnoreCase);
          bool legacy = !desktopCodex && PowerShell.Equals(exe, StringComparison.OrdinalIgnoreCase)
            && legacyArgs.Equals(args, StringComparison.OrdinalIgnoreCase);
          if (!native && !legacy)
          {
            if (enabled == null || migrateOnly) return false;
            if (desktopCodex) throw new IOException("桌面已有同名快捷方式，已保留原文件。");
            throw new IOException("同名开机启动项指向其他程序，请先检查启动文件夹。");
          }
          if (enabled == null || (native && enabled == true)) return true;
        }
        finally { Marshal.FinalReleaseComObject((object)current); }
        if (enabled == false)
        {
          File.Delete(file);
          return false;
        }
      }
      if (!File.Exists(bootstrap) || !File.Exists(target))
        throw new IOException("缺少启动文件，请修复安装。");
      dynamic link = shell.CreateShortcut(path);
      try
      {
        link.TargetPath = target;
        link.Arguments = arguments;
        link.WorkingDirectory = app;
        link.IconLocation = Path.Combine(app, @"payload\assets\codex-dream-skin.ico");
        link.Save();
      }
      finally { Marshal.FinalReleaseComObject((object)link); }
      if (exists) File.Replace(path, file, null);
      else File.Move(path, file);
      return true;
    }
    finally
    {
      Marshal.FinalReleaseComObject((object)shell);
      if (File.Exists(path)) File.Delete(path);
    }
  }
}
