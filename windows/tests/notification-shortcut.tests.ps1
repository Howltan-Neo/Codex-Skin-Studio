$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts\common-windows.ps1')
. (Join-Path $root 'scripts\theme-windows.ps1')

# Exercise real filesystem attributes without changing the user's shell.
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('studio-menu-' + [guid]::NewGuid().ToString('N'))
$shortcut = Join-Path $scratch 'ChatGPT.lnk'
$appDir = Join-Path $scratch 'app'
$exe = Join-Path $appDir 'ChatGPT.exe'
$package = @{
  PackageRoot = $scratch; Executable = $exe; SignatureKind = 'Store'; PackageFullName = 'OpenAI.Codex_test'
  PackageFamilyName = 'OpenAI.Codex_2p2nqsd0c76g0'; ApplicationId = 'App'
  AppUserModelId = 'OpenAI.Codex_2p2nqsd0c76g0!App'
}
$expected = @{
  Id = 'com.openai.codex'; Target = $exe; Directory = $appDir; Arguments = ''
  Description = 'ChatGPT'; Icon = ',0'; Hotkey = ''; Style = 1
}
$script:checks = $script:notifications = 0
$packages = @($package)
$metadata = $expected
function Get-DreamSkinNotificationShortcutPath { return $shortcut }
function Get-DreamSkinRegisteredCodexInstalls { $script:checks++; return $packages }
function Get-DreamSkinNotificationShortcutInfo { param($Path, $StoreId) return $metadata }
function Send-DreamSkinShortcutChange { param($Path) $script:notifications++ }
function Assert-VisibleShortcut {
  if ([IO.File]::GetAttributes($shortcut) -band 2) { throw 'Unexpected change to a non-matching link.' }
}
try {
  [void][IO.Directory]::CreateDirectory($appDir)
  [IO.File]::WriteAllBytes($exe, [byte[]]::new(1))
  $cache = @{}
  Sync-DreamSkinNotificationShortcut -Cache $cache
  if ($script:checks) { throw 'Missing shortcut triggered package discovery.' }
  [IO.File]::WriteAllBytes($shortcut, [byte[]]::new(320))
  $hash = (Get-FileHash -LiteralPath $shortcut).Hash
  foreach ($bad in @(@{ Id = 'other' }, @{ Target = "$exe.bak" }, @{ Directory = $scratch },
      @{ Arguments = '--custom' }, @{ Description = 'Custom' }, @{ Icon = 'custom,1' },
      @{ Hotkey = 'CTRL+F1' }, @{ Style = 3 }, @{ Id = '' })) {
    $metadata = $expected + @{}
    foreach ($key in $bad.Keys) { $metadata[$key] = $bad[$key] }
    Sync-DreamSkinNotificationShortcut
    Assert-VisibleShortcut
  }
  $metadata = $null
  Sync-DreamSkinNotificationShortcut
  Assert-VisibleShortcut
  $metadata = $expected
  $packages = @()
  Sync-DreamSkinNotificationShortcut
  Assert-VisibleShortcut
  $packages = @($package, $package)
  Sync-DreamSkinNotificationShortcut
  Assert-VisibleShortcut
  $packages = @($package)
  $package.SignatureKind = 'Developer'
  Sync-DreamSkinNotificationShortcut
  Assert-VisibleShortcut
  $package.SignatureKind = 'Store'
  $busy = [IO.File]::Open($shortcut, 'Open', 'ReadWrite', 'None')
  try { Sync-DreamSkinNotificationShortcut -Cache $cache } finally { $busy.Dispose() }
  Assert-VisibleShortcut
  $count = $script:checks
  Sync-DreamSkinNotificationShortcut -Cache $cache
  if ($script:checks -ne $count) { throw 'Busy shortcut was retried too early.' }
  $cache.Retry = [datetime]::MinValue
  foreach ($round in 1, 2) {
    [IO.File]::SetAttributes($shortcut, 'Archive')
    $count = $script:checks
    Sync-DreamSkinNotificationShortcut -Cache $cache
    Sync-DreamSkinNotificationShortcut -Cache $cache
    if ([IO.File]::GetAttributes($shortcut) -ne ([IO.FileAttributes]::Archive -bor [IO.FileAttributes]::Hidden) -or
        $script:checks -ne ($count + 1) -or $script:notifications -ne $round -or
        (Get-FileHash -LiteralPath $shortcut).Hash -ne $hash) {
      throw 'The duplicate must be hidden exactly once per reappearance, with its contents intact.'
    }
  }
  $bootstrap = [IO.File]::ReadAllText((Join-Path $root 'installer\setup-bootstrap.ps1'))
  $start = [IO.File]::ReadAllText((Join-Path $root 'scripts\start-dream-skin.ps1'))
  if ($bootstrap -notmatch 'if \(\$PruneLegacyRuntime\) \{\s+Sync-DreamSkinNotificationShortcut' -or
      $bootstrap -notmatch '(?s)if \(\$LaunchTray -or \$LaunchCodex\).*?Sync-DreamSkinNotificationShortcut' -or
      $start -notmatch 'Sync-DreamSkinNotificationShortcut -Cache \$shortcutCache\s+\$nextLogRead') {
    throw 'Installer, activation and managed-session reconciliation must stay connected.'
  }
  Write-Host 'PASS: notification shortcut identity, busy retry, preservation, reappearance and integration.'
} finally {
  [IO.File]::Delete($shortcut)
  [IO.File]::Delete($exe)
  [IO.Directory]::Delete($appDir)
  [IO.Directory]::Delete($scratch)
}
