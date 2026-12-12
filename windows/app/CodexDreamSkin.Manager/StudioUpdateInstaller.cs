using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace CodexDreamSkin.Manager;

internal static class StudioUpdateInstaller
{
  private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6D78B418-9032-4E57-9F9D-6EB83FEE8E6E}_is1";
  internal const string Releases = "https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest";
  private static string Cache => Path.Combine(Environment.GetFolderPath(
    Environment.SpecialFolder.LocalApplicationData), "CodexSkinStudio", "updates");
  internal static Version Current { get; } = Version.Parse(
    typeof(StudioUpdateInstaller).Assembly.GetName().Version!.ToString(3));

  private static void CheckDirectory(string path)
  {
    for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
      if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
        throw new IOException("更新目录无法验证。");
  }

  internal static string InstallRoot()
  {
    if (!IsRegisteredInstallation()) throw new IOException("未找到对应的安装记录。");
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    CheckDirectory(root);
    using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
    if (key?.GetValue("InstallLocation") is not string registered ||
        !Path.IsPathFullyQualified(registered) ||
        !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(registered)), root, StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(key.GetValue("DisplayVersion") as string, Current.ToString(), StringComparison.Ordinal) ||
        !string.Equals(Environment.ProcessPath, Path.Combine(root, "payload", "CodexSkinStudioManager.exe"), StringComparison.OrdinalIgnoreCase) ||
        !File.Exists(Path.Combine(root, "setup-bootstrap.ps1")))
      throw new IOException("安装目录与正在运行的 Studio 不一致。");
    return root;
  }

  internal static bool IsRegisteredInstallation() => RuntimeProvisioner.IsInstalledBuild &&
    File.Exists(Path.Combine(AppContext.BaseDirectory, "installed-runtime.txt"));

  private static string FileName(Version v) => $"CodexSkinStudio-Setup-v{v}.exe";

  internal static string CreateDestination(StudioRelease release)
  {
    if (release.Version <= Current || release.Version.Revision != -1 || release.Version.Build < 0)
      throw new InvalidDataException("仅支持更新到更高的稳定版本。");
    _ = InstallRoot();
    CheckDirectory(Cache);
    var dir = Directory.CreateDirectory(Path.Combine(Cache, Guid.NewGuid().ToString("N")));
    CheckDirectory(dir.FullName);
    return Path.Combine(dir.FullName, FileName(release.Version));
  }

  internal static async Task<Process> LaunchAsync(string path, StudioRelease release, CancellationToken token)
  {
    var parent = Directory.GetParent(path)!;
    if (!Guid.TryParseExact(parent.Name, "N", out _) || parent.Parent?.FullName != Cache ||
        Path.GetFileName(path) != FileName(release.Version) || release.Version <= Current)
      throw new InvalidDataException("安装包路径无效。");
    CheckDirectory(parent.FullName);
    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
    // Keep the image read-locked through ShellExecute so it cannot be replaced
    // between the final digest check and Windows opening the verified installer.
    await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
      131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
    if (file.Length != release.Size || !CryptographicOperations.FixedTimeEquals(
      await SHA256.HashDataAsync(file, token), Convert.FromHexString(release.Sha256)))
      throw new InvalidDataException("更新包校验失败。");
    token.ThrowIfCancellationRequested();
    var root = InstallRoot();
    if (!AutoStartManager.TryReadEnabled(out var startup)) throw new IOException("无法读取开机启动设置。");
    var info = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = parent.FullName };
    info.ArgumentList.Add("/SILENT");
    info.ArgumentList.Add("/NORESTART");
    info.ArgumentList.Add("/STUDIOUPDATE=1");
    info.ArgumentList.Add("/DIR=" + root);
    info.ArgumentList.Add(startup ? "/MERGETASKS=startup" : "/MERGETASKS=!startup");
    return Process.Start(info) ?? throw new IOException("无法打开安装程序。");
  }

  internal static void Discard(string path)
  {
    try
    {
      var dir = Directory.GetParent(path);
      if (dir?.Parent?.FullName != Cache || !Guid.TryParseExact(dir.Name, "N", out _)) return;
      CheckDirectory(dir.FullName);
      if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) File.Delete(path);
      dir.Delete(false);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
  }

  internal static void CleanCompleted()
  {
    try
    {
      CheckDirectory(Cache);
      if (!Directory.Exists(Cache)) return;
      foreach (var folder in new DirectoryInfo(Cache).EnumerateDirectories().Take(64))
      {
        if (!Guid.TryParseExact(folder.Name, "N", out _) || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
        foreach (var entry in folder.EnumerateFiles("CodexSkinStudio-Setup-v*.exe").Take(2))
        {
          var name = Path.GetFileNameWithoutExtension(entry.Name);
          if (Version.TryParse(name.Substring("CodexSkinStudio-Setup-v".Length), out var v) &&
              entry.Name == FileName(v) && (v <= Current || entry.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2)))
            Discard(entry.FullName);
        }
      }
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
  }
}
