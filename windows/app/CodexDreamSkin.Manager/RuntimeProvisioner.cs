using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace CodexDreamSkin.Manager;

internal sealed class RuntimeProvisioner
{
#if STUDIO_INSTALLED
  internal const bool IsInstalledBuild = true;
  // Official v22.23.1 win-x64 node.exe, extracted from the archive pinned in node-runtime.json.
  private static readonly byte[] InstalledNodeHash =
    Convert.FromHexString("F8D162C0641DCEE512132F3BCF8A68169C7ECB852EFD8E1A46C9FEC5A0F469ED");
#else
  internal const bool IsInstalledBuild = false;
  private const string ResourcePrefix = "DreamSkin.";
#endif
  private static readonly IReadOnlyDictionary<string, string> ResourceMap =
    new Dictionary<string, string>(StringComparer.Ordinal)
    {
      ["Engine.assets.blank.png"] = @"payload\assets\blank.png",
      ["Engine.assets.compat-profile-client.mjs"] = @"payload\assets\compat-profile-client.mjs",
      ["Engine.assets.dream-skin.css"] = @"payload\assets\dream-skin.css",
      ["Engine.assets.renderer-inject.js"] = @"payload\assets\renderer-inject.js",
      ["Engine.assets.safe-css-validator.mjs"] = @"payload\assets\safe-css-validator.mjs",
      ["Engine.assets.selectors.json"] = @"payload\assets\selectors.json",
      ["Engine.assets.studio-appearance.js"] = @"payload\assets\studio-appearance.js",
      ["Engine.assets.theme-package-validator.mjs"] = @"payload\assets\theme-package-validator.mjs",
      ["Engine.assets.theme-preferences.mjs"] = @"payload\assets\theme-preferences.mjs",
      ["Engine.assets.theme.json"] = @"payload\assets\theme.json",
      ["Engine.catalog.gallery.mjs"] = @"payload\studio-catalog\gallery.mjs",
      ["Engine.catalog.catalog.mjs"] = @"payload\studio-catalog\catalog.mjs",
      ["Engine.catalog.steam-discovery.mjs"] = @"payload\studio-catalog\vendor\steam-discovery.mjs",
      ["Engine.catalog.wallpaper-scan.mjs"] = @"payload\studio-catalog\vendor\wallpaper-scan.mjs",
      ["Engine.catalog.LICENSE"] = @"payload\studio-catalog\vendor\LICENSE",
      ["Engine.scene.live-host.mjs"] = @"payload\studio-scene\live-host.mjs",
      ["Engine.scene.scene-browser.mjs"] = @"payload\studio-scene\scene-browser.mjs",
      ["Engine.scene.scene-audio-templates.mjs"] = @"payload\studio-scene\scene-audio-templates.mjs",
      ["Engine.scene.live-client.js"] = @"payload\studio-scene\live-client.js",
      ["Engine.scene.webwallgl.global.min.js"] = @"payload\studio-scene\webwallgl.global.min.js",
      ["Engine.scene.WebWallGL-MIT.txt"] = @"payload\studio-scene\licenses\WebWallGL-MIT.txt",
      ["Engine.scene.MediaBunny-MPL-2.0.txt"] = @"payload\studio-scene\licenses\MediaBunny-MPL-2.0.txt",
      ["Engine.scene.SCENE-SOURCE-NOTICE.txt"] = @"payload\studio-scene\licenses\SCENE-SOURCE-NOTICE.txt",
      ["Engine.scene.Dom-webcodecs-MIT.txt"] = @"payload\studio-scene\licenses\Dom-webcodecs-MIT.txt",
      ["Engine.scene.Dom-mediacapture-transform-MIT.txt"] = @"payload\studio-scene\licenses\Dom-mediacapture-transform-MIT.txt",
      ["Engine.scripts.common-windows.ps1"] = @"payload\scripts\common-windows.ps1",
      ["Engine.scripts.config-utf8.ps1"] = @"payload\scripts\config-utf8.ps1",
      ["Engine.scripts.image-metadata.mjs"] = @"payload\scripts\image-metadata.mjs",
      ["Engine.scripts.injector.mjs"] = @"payload\scripts\injector.mjs",
      ["Engine.scripts.install-dream-skin.ps1"] = @"payload\scripts\install-dream-skin.ps1",
      ["Engine.scripts.localization-windows.ps1"] = @"payload\scripts\localization-windows.ps1",
      ["Engine.scripts.manager-command.ps1"] = @"payload\scripts\manager-command.ps1",
      ["Engine.scripts.restore-dream-skin.ps1"] = @"payload\scripts\restore-dream-skin.ps1",
      ["Engine.scripts.start-dream-skin.ps1"] = @"payload\scripts\start-dream-skin.ps1",
      ["Engine.scripts.studio-session.mjs"] = @"payload\scripts\studio-session.mjs",
      ["Engine.scripts.studio-scene-relay.mjs"] = @"payload\scripts\studio-scene-relay.mjs",
      ["Engine.scripts.theme-windows.ps1"] = @"payload\scripts\theme-windows.ps1",
      ["Engine.scripts.tray-dream-skin.ps1"] = @"payload\scripts\tray-dream-skin.ps1",
      ["Engine.scripts.StudioTrayGlyph.cs"] = @"payload\scripts\StudioTrayGlyph.cs",
      ["Engine.scripts.validate-safe-css-file.mjs"] = @"payload\scripts\validate-safe-css-file.mjs",
      ["Engine.scripts.verify-dream-skin.ps1"] = @"payload\scripts\verify-dream-skin.ps1",
      ["Runtime.node.exe"] = @"node\node.exe",
      ["Runtime.NODE-LICENSE.txt"] = @"node\NODE-LICENSE.txt",
    };

#if !STUDIO_INSTALLED
  private readonly Assembly _assembly = Assembly.GetExecutingAssembly();
#endif

  private static string DefaultStateRoot => Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexSkinStudio");

  public RuntimeProvisioner(string? stateRoot = null, string? installedStateRoot = null)
  {
    StateRoot = stateRoot ?? DefaultStateRoot;
#if STUDIO_INSTALLED
    RuntimeRoot = Path.Combine(installedStateRoot ?? DefaultStateRoot, "engine");
    PayloadRoot = RuntimeRoot;
    NodePath = Path.Combine(RuntimeRoot, "runtime", "node", "node.exe");
#else
    var version = _assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    RuntimeRoot = Path.Combine(StateRoot, "manager-runtime", version);
    PayloadRoot = Path.Combine(RuntimeRoot, "payload");
    NodePath = Path.Combine(RuntimeRoot, "node", "node.exe");
#endif
    ScriptsRoot = Path.Combine(PayloadRoot, "scripts");
  }

  public string StateRoot { get; }
  public string RuntimeRoot { get; }
  public string PayloadRoot { get; }
  public string ScriptsRoot { get; }
  public string NodePath { get; }
  public string StartScript => Path.Combine(ScriptsRoot, "start-dream-skin.ps1");
  public string RestoreScript => Path.Combine(ScriptsRoot, "restore-dream-skin.ps1");
  public string ManagerCommandScript => Path.Combine(ScriptsRoot, "manager-command.ps1");
  public string StudioSceneRoot => Path.Combine(PayloadRoot, "studio-scene");

  public void EnsureExtracted()
  {
#if !STUDIO_INSTALLED
    EnsureSafeDirectory(StateRoot, StateRoot);
    EnsureSafeDirectory(Path.Combine(StateRoot, "manager-runtime"), StateRoot);
    EnsureSafeDirectory(RuntimeRoot, StateRoot);

    foreach (var entry in ResourceMap)
    {
      var destination = Path.Combine(RuntimeRoot, entry.Value);
      ExtractAtomically(ResourcePrefix + entry.Key, destination);
    }
    ExtractAtomically("CodexDreamSkin.Brand.ico", Path.Combine(PayloadRoot, "assets", "codex-dream-skin.ico"));
#endif
    ValidateExtractedPayload();
  }

  public void ValidateExtractedPayload()
  {
#if STUDIO_INSTALLED
    var markerPath = Path.Combine(RuntimeRoot, "installed-runtime.txt");
    var files = ResourceMap.Values.Where(path => path.StartsWith(@"payload\", StringComparison.Ordinal))
      .Select(path => Path.Combine(RuntimeRoot, path[@"payload\".Length..]))
      .Concat([NodePath, Path.Combine(RuntimeRoot, @"runtime\node\LICENSE"),
        Path.Combine(RuntimeRoot, @"assets\theme-manager\DreamSkin.ThemeManager.exe"),
        markerPath]);
    var checkedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var path in files)
    {
      var file = new FileInfo(path);
      if (!file.Exists || file.Length == 0 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
        throw new IOException("Studio 的共享运行时缺失或已损坏。请重新运行离线安装包来修复。");

      for (var directory = file.Directory; directory is not null && checkedDirectories.Add(directory.FullName);
        directory = directory.Parent)
      {
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
          throw new IOException("Studio 的共享运行时路径指向链接。请重新运行离线安装包来修复。");
      }
    }
    using var marker = File.OpenRead(markerPath);
    Span<byte> format = stackalloc byte[64];
    var formatLength = marker.ReadAtLeast(format, format.Length, false);
    if (formatLength == format.Length || System.Text.Encoding.UTF8.GetString(format[..formatLength]).Trim() != "shared-engine-v1")
      throw new IOException("Studio 的共享运行时版本不匹配。请重新运行离线安装包来修复。");

    using var node = new FileStream(NodePath, FileMode.Open, FileAccess.Read, FileShare.Read,
      bufferSize: 64 * 1024, FileOptions.SequentialScan);
    if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(node), InstalledNodeHash))
      throw new IOException("Studio 的 Node.js 运行时校验失败。请重新运行离线安装包来修复。");
#else
    foreach (var relativePath in ResourceMap.Values)
    {
      var path = Path.Combine(RuntimeRoot, relativePath);
      if (!File.Exists(path) || new FileInfo(path).Length == 0)
      {
        throw new InvalidOperationException($"嵌入运行时文件缺失：{relativePath}");
      }
    }
#endif
  }

#if !STUDIO_INSTALLED
  private void ExtractAtomically(string resourceName, string destination)
  {
    using var resource = _assembly.GetManifestResourceStream(resourceName)
      ?? throw new InvalidOperationException($"EXE 缺少嵌入资源：{resourceName}");

    var directory = Path.GetDirectoryName(destination)
      ?? throw new InvalidOperationException("嵌入资源目标目录无效。");
    EnsureSafeDirectory(directory, StateRoot);

    if (File.Exists(destination) && StreamsMatch(resource, destination))
    {
      return;
    }

    resource.Position = 0;
    var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
      using (var output = new FileStream(
        temporary,
        FileMode.CreateNew,
        FileAccess.Write,
        FileShare.None,
        1024 * 1024,
        FileOptions.WriteThrough))
      {
        resource.CopyTo(output);
        output.Flush(true);
      }

      File.Move(temporary, destination, true);
    }
    finally
    {
      if (File.Exists(temporary))
      {
        File.Delete(temporary);
      }
    }
  }

  private static bool StreamsMatch(Stream resource, string destination)
  {
    if (!resource.CanSeek)
    {
      return false;
    }

    var info = new FileInfo(destination);
    if (resource.Length != info.Length)
    {
      return false;
    }

    using var resourceHash = SHA256.Create();
    var expected = resourceHash.ComputeHash(resource);
    resource.Position = 0;
    using var file = File.OpenRead(destination);
    var actual = SHA256.HashData(file);
    return CryptographicOperations.FixedTimeEquals(expected, actual);
  }

  private static void EnsureSafeDirectory(string path, string root)
  {
    var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
    var fullPath = Path.GetFullPath(path);
    if (!fullPath.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) &&
        !fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
    {
      throw new InvalidOperationException($"运行时目录越过受管根目录：{fullPath}");
    }

    var current = fullPath;
    while (!string.IsNullOrEmpty(current))
    {
      if (Directory.Exists(current))
      {
        var attributes = File.GetAttributes(current);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
          throw new InvalidOperationException($"运行时目录包含重解析点：{current}");
        }
      }

      if (current.Equals(fullRoot, StringComparison.OrdinalIgnoreCase))
      {
        break;
      }

      current = Path.GetDirectoryName(current) ?? string.Empty;
    }

    Directory.CreateDirectory(fullPath);
  }
#endif
}
