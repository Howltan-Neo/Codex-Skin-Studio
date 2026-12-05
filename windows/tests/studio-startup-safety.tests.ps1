$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
foreach ($name in @('install-dream-skin.ps1', 'start-dream-skin.ps1', 'restore-dream-skin.ps1')) {
  $entry = [IO.File]::ReadAllText((Join-Path $root "scripts\$name"))
  if ($entry -match 'Resolve-DreamSkinConfigPaths|(?:Install|Restore)-DreamSkinBaseTheme|Restore-DreamSkinConfigBackup|config\.toml') {
    throw "$name must keep regular startup, installation and recovery independent of the Codex configuration."
  }
}
$startSource = [IO.File]::ReadAllText((Join-Path $root 'scripts\start-dream-skin.ps1'))
if ($startSource -match 'Stop-DreamSkinCodex\b|Stop-Process\s+-Id\b|Get-DreamSkinVerifiedCdpIdentityForAnyRegistered') {
  throw 'Startup must preserve all existing Codex processes and only adopt an explicitly recorded Studio session.'
}
$restoreSource = [IO.File]::ReadAllText((Join-Path $root 'scripts\restore-dream-skin.ps1'))
$restoreSource = [regex]::Replace($restoreSource, '(?m)^\. \(Join-Path \$PSScriptRoot ''[^'']+''\)\r?\n', '')
$restore = [scriptblock]::Create($restoreSource)
$originalLocalAppData = $env:LOCALAPPDATA
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('studio-safety-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($testRoot) | Out-Null
$env:LOCALAPPDATA = $testRoot
$script:paused = $false
$script:removed = 0
$script:stopped = 0
$script:injectorStops = 0
$script:trayStops = 0
$script:deletedPaths = @()
$script:deletedRunValue = $null
$script:browserId = 'browser-1'
$script:available = $false
$script:state = [pscustomobject]@{ port = 9335; browserId = 'browser-1'; managedCodexPid = 1234; managedCodexStartedAt = 'created-1' }
function Enter-DreamSkinOperationLock { return 'mock-lock' }
function Exit-DreamSkinOperationLock { param($Mutex) }
function Assert-DreamSkinPort { param($Port) }
function Read-DreamSkinState { param($Path) return $script:state }
function Get-DreamSkinCodexInstallFromState { param($State) return @{ Executable = 'mock' } }
function Get-DreamSkinVerifiedCdpIdentity { param($Port, $Codex) return @{ BrowserId = $script:browserId } }
function Test-DreamSkinPortAvailable { param($Port) return $script:available }
function Set-DreamSkinPaused { param($Paused, $StateRoot) $script:paused = $Paused }
function Invoke-DreamSkinLiveRemove { param($StateRoot) $script:removed++; return @{ Removed = $true } }
function Get-DreamSkinPortListeners { param($Port) return @{ OwningProcess = 1234 } }
function Get-DreamSkinProcessStartedAt { param($ProcessId) return 'created-1' }
function Confirm-DreamSkinRestart { param($Message) return $true }
function Stop-DreamSkinRecordedInjector { param($State) $script:injectorStops++; return $true }
function Stop-DreamSkinTrayProcess { $script:trayStops++ }
function Remove-Item { param($LiteralPath, [switch]$Force, $ErrorAction) $script:deletedPaths += $LiteralPath }
function Remove-ItemProperty { param($LiteralPath, $Name, $ErrorAction) $script:deletedRunValue = $Name }
function Get-Process {
  param($Id, $ErrorAction)
  if ($Id -ne 1234) { throw 'Unexpected process ID.' }
  $handle = [pscustomobject]@{ HasExited = $false }
  $handle | Add-Member ScriptMethod WaitForExit { param($Milliseconds) return $this.HasExited }
  return $handle
}
function Stop-Process {
  param($InputObject, [switch]$Force, $ErrorAction)
  $script:stopped++
  $InputObject.HasExited = $true
}
function Wait-DreamSkinPortAvailable { param($Port, $TimeoutSeconds) return $true }
function Start-DreamSkinCodex { param($Codex) return 9876 }

try {
  & $restore
  if (-not $script:paused -or $script:removed -ne 1 -or $script:stopped -ne 0) {
    throw 'Default restore did not remove the appearance without terminating Codex.'
  }
  $script:browserId = 'unexpected-browser'
  $rejected = $false
  try { & $restore } catch { $rejected = $_.Exception.Message -match 'identity changed' }
  if (-not $rejected -or $script:removed -ne 1) { throw 'A changed browser identity was not rejected.' }
  $script:browserId = 'browser-1'
  $rejected = $false
  try { & $restore -ExitManagedSession } catch { $rejected = $_.Exception.Message -match 'requires explicit confirmation' }
  if (-not $rejected -or $script:stopped -ne 0) { throw 'Unconfirmed managed-session exit was not rejected.' }
  $script:state.managedCodexStartedAt = 'different-creation-time'
  $rejected = $false
  try { & $restore -ExitManagedSession -ForceRestart } catch { $rejected = $_.Exception.Message -match 'process identity changed' }
  if (-not $rejected -or $script:stopped -ne 0) { throw 'A mismatched managed process was not rejected.' }
  $script:state.managedCodexStartedAt = 'created-1'
  & $restore -ExitManagedSession -ForceRestart
  if ($script:stopped -ne 1) { throw 'The verified managed process was not stopped.' }
  $script:stopped = 0
  $script:deletedPaths = @()
  & $restore -Uninstall
  if ($script:stopped -ne 0 -or $script:injectorStops -ne 2 -or $script:trayStops -ne 2) {
    throw 'Uninstall did not preserve Codex while stopping the recorded injector.'
  }
  if ($script:deletedRunValue -cne 'CodexSkinStudioManager') {
    throw 'Uninstall did not remove the isolated Studio startup entry.'
  }
  foreach ($deletedPath in $script:deletedPaths) {
    if ($deletedPath -match '(?i)theme|wallpaper|config|cache') {
      throw 'Uninstall attempted to remove saved user data.'
    }
  }
  $script:state = $null
  & $restore
  if ($script:stopped -ne 0 -or $script:trayStops -ne 2) {
    throw 'Ordinary restore without a recorded session touched another process.'
  }
  Write-Host 'PASS: live restore and managed-session identity checks.'
} finally {
  $env:LOCALAPPDATA = $originalLocalAppData
  if ((Split-Path -Parent $testRoot) -eq [IO.Path]::GetTempPath().TrimEnd('\')) {
    Microsoft.PowerShell.Management\Remove-Item -LiteralPath $testRoot -Recurse -Force
  }
}
