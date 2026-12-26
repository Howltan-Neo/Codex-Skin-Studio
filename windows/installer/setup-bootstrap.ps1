[CmdletBinding()]
param(
  [switch]$Install,
  [string]$TargetDirectory,
  [switch]$PruneLegacyRuntime,
  [switch]$LaunchTray,
  [switch]$PrepareLogin,
  [switch]$LaunchCodex,
  [switch]$ShowWindow,
  [switch]$Uninstall,
  [switch]$Silent
)

$ErrorActionPreference = 'Stop'
# Setup and Start menu shortcuts run Windows PowerShell, including when their
# parent is PowerShell 7. Resolve inbox cmdlets from this host's own modules.
$inboxModules = Join-Path $PSHOME 'Modules'
$otherModules = @($env:PSModulePath -split ';' | Where-Object { $_ -and $_ -ine $inboxModules })
$env:PSModulePath = (@($inboxModules) + $otherModules) -join ';'
$payloadRoot = Join-Path $PSScriptRoot 'payload'
$payloadScripts = Join-Path $payloadRoot 'scripts'
$commonPath = Join-Path $payloadScripts 'common-windows.ps1'
$themePath = Join-Path $payloadScripts 'theme-windows.ps1'
$stateRoot = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
$startupShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Codex Skin Studio.lnk'
$managerMaintenance = $null

function Show-DreamSkinBootstrapMessage {
  param(
    [Parameter(Mandatory = $true)][string]$Message,
    [ValidateSet('Info', 'Error')][string]$Kind = 'Info'
  )
  if ($Silent) { return }
  Add-Type -AssemblyName System.Windows.Forms
  $icon = if ($Kind -eq 'Error') {
    [System.Windows.Forms.MessageBoxIcon]::Error
  } else {
    [System.Windows.Forms.MessageBoxIcon]::Information
  }
  [void][System.Windows.Forms.MessageBox]::Show(
    $Message,
    'Codex 动态壁纸',
    [System.Windows.Forms.MessageBoxButtons]::OK,
    $icon
  )
}

function Stop-InstalledStudioForMaintenance {
  param([Parameter(Mandatory)][string]$AppDirectory)
  $installedManager = Join-Path $AppDirectory 'payload\CodexSkinStudioManager.exe'
  Assert-DreamSkinNoReparseComponents -Path $installedManager
  $uninstallSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
  $uninstallUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $instances = @(Get-Process -Name 'CodexSkinStudioManager' -ErrorAction SilentlyContinue)
  try {
    # Installations in the same user profile share their engine. Stop before touching
    # that engine if a different installation is still using it.
    foreach ($instance in $instances) {
      if ($instance.HasExited) { continue }
      if ($instance.SessionId -ne $uninstallSession) {
        # A second session of this account shares LocalAppData, but it has its own UI.
        $other = Get-CimInstance Win32_Process -Filter ("ProcessId = " + $instance.Id) -ErrorAction Stop
        if (-not $other -or $instance.HasExited) { continue }
        $owner = Invoke-CimMethod -InputObject $other -MethodName GetOwnerSid -ErrorAction SilentlyContinue
        if (-not $owner -or $owner.ReturnValue -ne 0 -or -not $owner.Sid -or $owner.Sid -eq $uninstallUser -or
            ($instance.Path -and (Test-DreamSkinPathEqual -Left $instance.Path -Right $installedManager))) { exit 4 }
        continue
      }
      if (-not $instance.Path -or
          -not (Test-DreamSkinPathEqual -Left $instance.Path -Right $installedManager)) { exit 4 }
    }
    foreach ($instance in $instances) {
      if ($instance.HasExited -or $instance.SessionId -ne $uninstallSession) { continue }
      # Older managers do not understand a graceful shutdown request.
      if (-not (Test-Path -LiteralPath (Join-Path $AppDirectory 'payload\installed-runtime.txt') -PathType Leaf)) { exit 3 }
      # The installed binary also verifies the receiving PID and executable path.
      # Keep the process handle through shutdown so a reused PID cannot be targeted.
      $null = $instance.Handle
      $request = Start-Process -FilePath $installedManager -ArgumentList @('--exit-for-uninstall', [string]$instance.Id) -WindowStyle Hidden -PassThru
      try {
        if (-not $request.WaitForExit(10000) -or -not $instance.WaitForExit(7000)) { exit 3 }
      } finally { $request.Dispose() }
    }
  } finally {
    foreach ($instance in $instances) { $instance.Dispose() }
  }
}

function Remove-StudioLegacyRuntimeCopies {
  # Delete only retired files. A standalone Studio or a recorded injector may
  # still use a previous self-extracted Node until it next exits.
  $legacyAppFiles = @(
    'payload\runtime\node\node.exe',
    'payload\runtime\node\LICENSE',
    'payload\assets\theme-manager\DreamSkin.ThemeManager.exe'
  )
  $paths = @($legacyAppFiles | ForEach-Object { Join-Path $PSScriptRoot $_ })
  $legacyRoot = Join-Path $stateRoot 'manager-runtime'
  if (Test-Path -LiteralPath $legacyRoot -PathType Container) {
    try { Assert-DreamSkinNoReparseComponents -Path $legacyRoot }
    catch {
      Write-Warning 'Skipped legacy runtime cleanup because the directory could not be validated.'
      return
    }
    if (-not @(Get-Process -Name 'CodexSkinStudioManager' -ErrorAction SilentlyContinue |
          Where-Object { -not $_.Path -or -not (Test-DreamSkinPathEqual -Left $_.Path -Right (Join-Path $payloadRoot 'CodexSkinStudioManager.exe')) }).Count) {
      foreach ($version in Get-ChildItem -LiteralPath $legacyRoot -Directory) {
        if ($version.Name -cmatch '^\d+\.\d+\.\d+$') {
          $paths += Join-Path $version.FullName 'node\node.exe'
        }
      }
    }
  }
  $paths = @($paths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
  if (!$paths.Count) { return }
  $running = @(Get-Process -Name 'node', 'DreamSkin.ThemeManager' -ErrorAction SilentlyContinue)
  try {
    foreach ($path in $paths) {
      try { Assert-DreamSkinNoReparseComponents -Path $path }
      catch {
        Write-Warning 'Skipped an obsolete runtime file because its path could not be validated.'
        continue
      }
      if (@($running | Where-Object { -not $_.HasExited -and
            (-not $_.Path -or (Test-DreamSkinPathEqual -Left $_.Path -Right $path)) }).Count) { continue }
      try {
        Remove-Item -LiteralPath $path -Force -ErrorAction Stop
      } catch [IO.IOException] {
        Write-Warning 'An obsolete Studio runtime file is still in use. Cleanup will retry at the next launch.'
      } catch [UnauthorizedAccessException] {
        Write-Warning 'An obsolete Studio runtime file could not be removed. Cleanup will retry at the next launch.'
      }
    }
  } finally {
    foreach ($process in $running) { $process.Dispose() }
  }
}

try {
  if (@($PruneLegacyRuntime, $Install, $LaunchTray, $PrepareLogin, $LaunchCodex, $Uninstall | Where-Object { $_ }).Count -gt 1) {
    throw 'Choose exactly one installer bootstrap action.'
  }
  if (-not (Test-Path -LiteralPath $commonPath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $themePath -PathType Leaf)) {
    throw 'The installer payload is incomplete.'
  }
  . $commonPath
  . $themePath

  $engine = Get-DreamSkinRuntimeEnginePaths -StateRoot $stateRoot
  if ($Install) {
    if (-not $TargetDirectory -or -not [IO.Path]::IsPathRooted($TargetDirectory)) {
      throw 'Setup must supply an absolute installation directory.'
    }
    Assert-DreamSkinNoReparseComponents -Path $TargetDirectory
    Stop-InstalledStudioForMaintenance -AppDirectory $TargetDirectory
  }
  if ($PruneLegacyRuntime) {
    Sync-DreamSkinNotificationShortcut
    Remove-StudioLegacyRuntimeCopies
    exit 0
  }
  if ($Uninstall) {
    Stop-InstalledStudioForMaintenance -AppDirectory $PSScriptRoot
    Stop-DreamSkinTrayProcess -ScriptPaths @($engine.Tray) -RequireStopped
    Stop-DreamSkinThemeManagerProcess -StateRoot $stateRoot
    $managerMaintenance = Enter-DreamSkinThemeManagerMaintenance
    $restoreRequired = Test-Path -LiteralPath $engine.Root -PathType Container
    $restoreScript = $engine.Restore
    if ($restoreRequired -and -not (Test-Path -LiteralPath $restoreScript -PathType Leaf)) {
      throw 'The restore script is missing from the installer payload.'
    }
    if ($restoreRequired) {
      $restoreParameters = @{
        Uninstall = $true
      }
      & $restoreScript @restoreParameters
    }
    if (Test-Path -LiteralPath $engine.Root -PathType Container) {
      Remove-DreamSkinRuntimeTree -Path $engine.Root -StateRoot $stateRoot
    }
    Remove-StudioLegacyRuntimeCopies
    Remove-Item -LiteralPath $startupShortcut -Force -ErrorAction SilentlyContinue
    exit 0
  }

  $payloadNode = Join-Path $payloadRoot 'runtime\node\node.exe'
  $payloadNodeLicense = Join-Path $payloadRoot 'runtime\node\LICENSE'
  if ($Install -and (-not (Test-Path -LiteralPath $payloadNode -PathType Leaf) -or
    -not (Test-Path -LiteralPath $payloadNodeLicense -PathType Leaf))) {
    throw 'The installer payload is missing its bundled Node.js runtime. Re-download Setup.exe.'
  }
  $payloadVersion = ([System.IO.File]::ReadAllText((Join-Path $payloadRoot 'VERSION'))).Trim()
  if ($payloadVersion -cnotmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw "The installer payload version is invalid: $payloadVersion"
  }
  $installedVersion = if (Test-Path -LiteralPath $engine.Version -PathType Leaf) {
    ([System.IO.File]::ReadAllText($engine.Version)).Trim()
  } else { '' }
  if ($installedVersion -cmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$' -and
    ([version]$installedVersion) -gt ([version]$payloadVersion)) {
    throw "A newer Codex Dynamic Skin v$installedVersion is already installed. Download that version or newer instead of downgrading to v$payloadVersion."
  }
  $requiredEngineFiles = @(
    'VERSION',
    'assets\codex-dream-skin.ico',
    'scripts\StudioTrayGlyph.cs',
    'assets\blank.png',
    'assets\default-preset.jpg',
    'assets\dream-skin.css',
    'assets\renderer-inject.js',
    'assets\safe-css-policy.json',
    'assets\safe-css-validator.mjs',
    'assets\selectors.json',
    'assets\studio-appearance.js',
    'assets\theme-package-validator.mjs',
    'assets\theme.json',
    'presets\preset-gothic-void-crusade\background.jpg',
    'presets\preset-gothic-void-crusade\theme.json',
    'scripts\apply-community-theme.ps1',
    'scripts\check-update.ps1',
    'scripts\common-windows.ps1',
    'scripts\config-utf8.ps1',
    'scripts\image-metadata.mjs',
    'scripts\injector.mjs',
    'scripts\install-dream-skin.ps1',
    'scripts\localization-windows.ps1',
    'scripts\manager-command.ps1',
    'scripts\restore-dream-skin.ps1',
    'scripts\start-dream-skin.ps1',
    'scripts\studio-session.mjs',
    'scripts\studio-scene-relay.mjs',
    'scripts\theme-windows.ps1',
    'assets\theme-manager\DreamSkin.ThemeManager.exe',
    'scripts\tray-dream-skin.ps1',
    'scripts\validate-safe-css-file.mjs',
    'scripts\verify-dream-skin.ps1',
    'studio-catalog\gallery.mjs',
    'studio-catalog\catalog.mjs',
    'studio-catalog\vendor\steam-discovery.mjs',
    'studio-catalog\vendor\wallpaper-scan.mjs',
    'studio-catalog\vendor\LICENSE',
    'runtime\node\node.exe',
    'runtime\node\LICENSE',
    'installed-runtime.txt',
    'studio-scene\live-host.mjs',
    'studio-scene\scene-browser.mjs',
    'studio-scene\live-client.js',
    'studio-scene\scene-audio-templates.mjs',
    'studio-scene\webwallgl.global.min.js',
    'studio-scene\licenses\WebWallGL-MIT.txt',
    'studio-scene\licenses\MediaBunny-MPL-2.0.txt',
    'studio-scene\licenses\SCENE-SOURCE-NOTICE.txt',
    'studio-scene\licenses\Dom-webcodecs-MIT.txt',
    'studio-scene\licenses\Dom-mediacapture-transform-MIT.txt',
    'assets\compat-profile-client.mjs',
    'assets\theme-preferences.mjs'
  )
  $missingEngineFiles = @($requiredEngineFiles | Where-Object {
    -not (Test-Path -LiteralPath (Join-Path $engine.Root $_) -PathType Leaf)
  })
  $engineComplete = $missingEngineFiles.Count -eq 0
  $needsInstall = $Install -or $payloadVersion -cne $installedVersion -or -not $engineComplete

  if ($needsInstall) {
    Stop-DreamSkinTrayProcess -ScriptPaths @($engine.Tray) -RequireStopped
    # Close before install acquires Operation: FormClosing must be able to
    # acquire that lock itself to save a pending transparency adjustment.
    Stop-DreamSkinThemeManagerProcess -StateRoot $stateRoot
    $options = @{ NoShortcuts = $true }
    if (-not $Install) {
      foreach ($file in @('runtime\node\node.exe', 'runtime\node\LICENSE', 'assets\theme-manager\DreamSkin.ThemeManager.exe')) {
        if (-not (Test-Path -LiteralPath (Join-Path $engine.Root $file) -PathType Leaf)) {
          throw 'Studio 运行时缺少必需文件。请重新运行离线安装包修复。 / Studio runtime files are missing. Run offline Setup to repair.'
        }
      }
      $options.ReuseInstalledBinaries = $true
    }
    & (Join-Path $payloadScripts 'install-dream-skin.ps1') @options
    $engine = Get-DreamSkinRuntimeEnginePaths -StateRoot $stateRoot
    $committedVersion = if (Test-Path -LiteralPath $engine.Version -PathType Leaf) {
      ([System.IO.File]::ReadAllText($engine.Version)).Trim()
    } else { '' }
    $missingEngineFiles = @($requiredEngineFiles | Where-Object {
      -not (Test-Path -LiteralPath (Join-Path $engine.Root $_) -PathType Leaf)
    })
    if ($committedVersion -cne $payloadVersion -or $missingEngineFiles.Count -gt 0) {
      throw 'Runtime installation did not commit a complete managed engine.'
    }
  }

  # The GUI login process owns the manager mutex. Do not launch it recursively.
  if ($PrepareLogin) {
    Remove-StudioLegacyRuntimeCopies
    Sync-DreamSkinNotificationShortcut
    exit 0
  }

  if ($LaunchTray -or $LaunchCodex) {
    Remove-StudioLegacyRuntimeCopies
    $managerPath = Join-Path $payloadRoot 'CodexSkinStudioManager.exe'
    if (-not (Test-Path -LiteralPath $managerPath -PathType Leaf)) {
      throw 'The wallpaper manager is missing. Run offline Setup to repair.'
    }
    if ($LaunchCodex) {
      Start-Process -FilePath $managerPath -ArgumentList '--open-codex' | Out-Null
    } elseif ($ShowWindow) {
      Start-Process -FilePath $managerPath | Out-Null
    } else {
      # Compatibility for older Startup shortcuts without ShowWindow.
      # Maintenance launches using --minimized alone must stay in the tray.
      Start-Process -FilePath $managerPath -ArgumentList @('--minimized', '--windows-login') | Out-Null
    }
    Sync-DreamSkinNotificationShortcut
  }
} catch {
  if ($Install -and $_.Exception.Data['StudioRuntimeBusy']) { exit 5 }
  Show-DreamSkinBootstrapMessage -Message $_.Exception.Message -Kind Error
  Write-Error $_
  exit 1
} finally {
  if ($null -ne $managerMaintenance) {
    $managerMaintenance.ReleaseMutex()
    $managerMaintenance.Dispose()
  }
}
