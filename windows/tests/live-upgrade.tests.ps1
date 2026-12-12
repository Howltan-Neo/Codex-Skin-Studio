[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/common-windows.ps1')
. (Join-Path $root 'scripts/theme-windows.ps1')

# No real process, managed profile or network is used for these identity tests.
$base = Join-Path $PSScriptRoot 'fixture-state'
$layout = Get-DreamSkinRuntimeEnginePaths -StateRoot $base
$saved = [pscustomobject]@{
  managedCodexPid = 101; managedCodexStartedAt = 'host-start'; port = 9335; browserId = 'browser'
  injectorPid = 102; injectorStartedAt = 'watch-start'; profilePath = (Join-Path $base 'cdp-profile')
  nodePath = (Join-Path $layout.Runtime 'node\node.exe'); injectorPath = (Join-Path $layout.Scripts 'injector.mjs')
}
$script:paused = $false
$script:owner = 101
$script:stopped = 0
$script:reconnected = 0
$script:current = $saved.PSObject.Copy()
function Get-DreamSkinProcessStartedAt($ProcessId) {
  if ($ProcessId -eq 101) { return 'host-start' }
  if ($ProcessId -eq 102) { return 'watch-start' }
}
function Get-DreamSkinPortListeners($Port) { [pscustomobject]@{ OwningProcess = $script:owner } }
function Get-DreamSkinVerifiedCdpIdentity($Port,$Codex) { [pscustomobject]@{BrowserId = 'browser'} }
function Stop-DreamSkinRecordedInjector($State) { $script:stopped++; return $true }
function Test-DreamSkinPaused($StateRoot) { return $script:paused }
function Read-DreamSkinState($Path) { return $script:current }
function Invoke-TestReconnect($Port,$ProfilePath,[switch]$ExistingManagedSessionOnly,[switch]$RequireUnpaused) {
  if (!$ExistingManagedSessionOnly -or !$RequireUnpaused -or $Port -ne 9335 -or $ProfilePath -cne $saved.profilePath) {
    throw 'Reconnect did not constrain the host or profile.'
  }
  $script:reconnected++
}
function Get-DreamSkinRuntimeEnginePaths($StateRoot) {
  $copy = $layout.PSObject.Copy()
  $copy.Start = 'Invoke-TestReconnect'
  return $copy
}
foreach ($bad in @('injectorPath','nodePath','injectorStartedAt','managedCodexStartedAt','browserId')) {
  $foreign = $saved.PSObject.Copy()
  $foreign.$bad = 'different'
  if (Suspend-DreamSkinUpgradeWatcher $foreign @{} $base) { throw "Accepted foreign $bad" }
}
$script:owner = 103
if ((Suspend-DreamSkinUpgradeWatcher $saved @{} $base) -or $script:stopped) { throw 'Stopped a foreign watcher.' }
$script:owner = 101
if (!(Suspend-DreamSkinUpgradeWatcher $saved @{} $base) -or $script:stopped -ne 1) { throw 'Active watcher not released.' }
Resume-DreamSkinUpgradeWatcher $saved $base
if ($script:reconnected -ne 1) { throw 'Original window not restored.' }
foreach ($key in @('browserId','profilePath','port','managedCodexStartedAt','injectorPid')) {
  $script:current = $saved.PSObject.Copy()
  $script:current.$key = 'replaced'
  Resume-DreamSkinUpgradeWatcher $saved $base
}
$script:current = $saved.PSObject.Copy()
$script:paused = $true
if (Suspend-DreamSkinUpgradeWatcher $saved @{} $base) { throw 'Paused watcher should not request reconnect.' }
Resume-DreamSkinUpgradeWatcher $saved $base
if ($script:stopped -ne 2 -or $script:reconnected -ne 1) { throw 'Paused or replaced session resumed.' }
Write-Host 'PASS live Studio upgrade: verified watcher only, original session only, pause preserved.'
