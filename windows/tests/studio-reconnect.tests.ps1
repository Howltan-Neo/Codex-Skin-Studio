[CmdletBinding()]
param([string]$Root = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
. (Join-Path $Root 'scripts\common-windows.ps1')

# Exercise the actual Windows PowerShell CodeDom path, without changing the
# user's temp settings or relying on the parent test runner's environment.
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
  Initialize-DreamSkinProcessTemp
  if (!(Test-DreamSkinPathEqual (Join-Path ([Environment]::GetFolderPath('Windows')) 'Temp') $oldTmp) -and
      ($env:TMP -cne $oldTmp -or $env:TEMP -cne $oldTemp)) { throw 'Custom staging directory was changed.' }
  $env:TEMP = $env:TMP = Join-Path ([Environment]::GetFolderPath('Windows')) 'TEMP'
  Initialize-DreamSkinProcessTemp
  $expected = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Temp'
  if (!(Test-DreamSkinPathEqual $expected ([IO.Path]::GetTempPath())) -or
      !(Test-DreamSkinPathEqual $expected $env:TEMP)) { throw 'Inherited machine temp leaked to the compiler.' }
  if (!('StudioTest.UserTemp' -as [type])) {
    Add-Type -TypeDefinition 'namespace StudioTest { public class UserTemp { public const int Test = 42; } }'
  }
  if ([StudioTest.UserTemp]::Test -ne 42) { throw 'In-process compiler probe failed.' }
} finally {
  $env:TEMP = $oldTemp
  $env:TMP = $oldTmp
}

# No real processes or HTTP endpoints are touched below.
$script:birth = [DateTime]::UtcNow.AddMinutes(-2)
$dir = 'C:\fixture path\CodexSkinStudio'
$script:profile = Join-Path $dir 'cdp-profile'
$script:exe = 'C:\fixture path\ChatGPT.exe'
$script:line = '"' + $exe + '" --remote-debugging-address=127.0.0.1 --remote-debugging-port=9335 "--user-data-dir=' + $profile + '"'
$script:sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
function Assert-DreamSkinNoReparseComponents { param($Path) if ($Path -cne $script:profile) { throw 'wrong profile' } }
function Assert-DreamSkinCodexDirectLaunchTarget { param($Codex) if ($Codex.Executable -cne $script:exe) { throw 'wrong app' } }
function Get-DreamSkinProcessStartedAt { param($ProcessId) if ($ProcessId -eq $script:active) { return 'alive' } }
function Get-Process { param($Id,$ErrorAction) if ($Id -ne 925) { throw 'unknown PID' }; return $script:window }
function Get-CimInstance { param($ClassName,$Filter,$ErrorAction) return $script:process }
function Test-DreamSkinOwnedMainWindow { param($ProcessId,$Handle) return $Handle -eq 417 -and $ProcessId -eq 925 }
function Test-DreamSkinExternalDebugger { param($Process) return $script:external }
function Get-DreamSkinPortListeners {
  param($Port)
  $script:reads++
  if ($Port -ne 9335) { throw 'wrong port' }
  if ($script:reads -eq $script:change) { return @{OwningProcess=100;LocalAddress='127.0.0.1'} }
  return $script:listeners
}
function Test-DreamSkinCodexPortOwner { param($Port,$Codex) return $true }
function Get-DreamSkinCdpBrowserIdentity { param($Port) return @{BrowserId=$script:browser} }
function Get-DreamSkinCdpTargets { param($Port) if ($script:page -and $script:reads -gt $script:delay) { [pscustomobject]@{type='page'} } }
function Get-DreamSkinVerifiedExecutionAlias { param($Codex) return $script:aliasPath }

function Set-UpdateFixture($state, $codex) {
  $state.codexPackageFamilyName = $codex.PackageFamilyName = 'OpenAI.Codex_2p2nqsd0c76g0'
  $state.codexVersion = '26.1215.8310.0'
  $state.codexPackageFullName = 'OpenAI.Codex_26.1215.8310.0_x64__2p2nqsd0c76g0'
  $state.codexPackageRoot = Join-Path 'C:\Program Files\WindowsApps' $state.codexPackageFullName
  $state.codexExe = Join-Path $state.codexPackageRoot 'app\ChatGPT.exe'
  $state.managedCodexStartedAt = $script:birth.AddMinutes(-15).ToString('o')
  $codex.Version = '26.1218.5643.0'
  $codex.SignatureKind = 'Store'
  $codex.PackageFullName = 'OpenAI.Codex_26.1218.5643.0_x64__2p2nqsd0c76g0'
  $codex.PackageRoot = Join-Path 'C:\Program Files\WindowsApps' $codex.PackageFullName
  $codex.Executable = Join-Path $codex.PackageRoot 'app\ChatGPT.exe'
}

function Test-Recovery([scriptblock]$Change, [switch]$Accept, [switch]$Upgrade) {
  $script:aliasPath = 'C:\fixture\chatgpt-desktop.exe'
  $expectedWindow = 0L
  $script:delay = 0
  $script:exe = 'C:\fixture path\ChatGPT.exe'
  $script:process = @{ProcessId=925; CreationDate=$script:birth; SessionId=$script:sessionId;
    ExecutablePath=$script:exe; CommandLine=$script:line}
  $script:window = [pscustomobject]@{Id=925; Handle=19; StartTime=$script:birth; MainWindowHandle=417;
    Path=$script:exe; SessionId=$script:sessionId; HasExited=$false}
  $script:window | Add-Member ScriptMethod Refresh { if ($script:swap) { $this.MainWindowHandle=418 } }
  $script:window | Add-Member ScriptMethod Dispose { $script:disposed++ }
  $script:change = $script:active = $script:reads = $script:disposed = 0
  $script:external = $script:swap = $false
  $script:listeners = @(@{OwningProcess=925; LocalAddress='127.0.0.1'})
  $script:page = $true
  $script:browser = 'new'
  $state = @{port=9335; managedCodexPid=900; managedCodexStartedAt='alive'; injectorPid=901;
    injectorStartedAt='alive'; profilePath=$script:profile; codexPackageFullName='store'; browserId='old'}
  $codex = @{Executable=$script:exe; PackageFullName='store'; RegisteredPackageVerified=$true}
  if ($Upgrade) {
    Set-UpdateFixture $state $codex
    $script:exe = $script:process.ExecutablePath = $script:window.Path = $codex.Executable
    $script:process.CommandLine = $script:line.Replace('C:\fixture path\ChatGPT.exe', $script:aliasPath)
  }
  $ticks = $script:birth.Ticks
  . $Change
  $result = $null
  try { $result = Get-DreamSkinReconnectIdentity $codex $state $dir 925 $ticks $expectedWindow }
  catch { if ($Accept) { throw } }
  if ($Accept) {
    if ($result.BrowserId -cne 'new' -or $result.TargetCount -ne 1 -or
        $script:reads -ne (2 + $script:delay) -or $script:disposed -ne 1) { throw 'Single page was not recovered safely.' }
  } elseif ($result) { throw "Invalid reconnect accepted: $Change" }
}
Test-Recovery {} -Accept
Test-Recovery { $script:process.CommandLine += ' codex://threads/00000000-1234-1234-1234-000000000001 ' } -Accept
Test-Recovery { $script:process.CommandLine = $null }
Test-Recovery { $script:process.CommandLine += ' --inspect' }
Test-Recovery { $script:process.CommandLine = $script:line.Replace('9335','9336') }
Test-Recovery { $script:process.CommandLine = $script:line.Replace('cdp-profile','other') }
Test-Recovery { $script:process.CommandLine = $script:line.Replace('127.0.0.1','0.0.0.0') }
Test-Recovery { $script:process.CreationDate = $script:birth.AddMinutes(1) }
Test-Recovery { $script:process.SessionId++ }
Test-Recovery { $script:process.ExecutablePath = 'C:\other\ChatGPT.exe' }
Test-Recovery { $script:active = 900 }
Test-Recovery { $script:active = 901 }
Test-Recovery { $state.profilePath = 'C:\other' }
Test-Recovery { $state.codexPackageFullName = 'old' }
Test-Recovery { $codex.RegisteredPackageVerified = $false }
Test-Recovery { $ticks++ }
Test-Recovery { $script:change = 1 }
Test-Recovery { $script:change = 2 }
Test-Recovery { $script:listeners += $script:listeners[0] }
Test-Recovery { $script:listeners[0].LocalAddress='0.0.0.0' }
Test-Recovery { $script:external = $true }
Test-Recovery { $script:swap = $true }
Test-Recovery { $script:browser = $null }
Test-Recovery { $script:page = $false }
Test-Recovery { $script:process.CommandLine = $script:line.Replace($script:exe, $script:aliasPath) } -Accept
Test-Recovery { $expectedWindow = 417 } -Upgrade -Accept
Test-Recovery { $script:process.CommandLine = $script:line.Replace('C:\fixture path\ChatGPT.exe', $script:exe) } -Upgrade -Accept
Test-Recovery { $script:delay = 1 } -Upgrade -Accept
Test-Recovery { $script:delay = 1; $script:change = 2 } -Upgrade
Test-Recovery { $script:aliasPath = $null } -Upgrade
Test-Recovery { $script:process.CommandLine += ' --user-data-dir=C:\other' } -Upgrade
Test-Recovery { $expectedWindow = 418 } -Upgrade
Test-Recovery { $script:browser = 'old' } -Upgrade
Test-Recovery { $state.codexPackageFamilyName = 'OpenAI.Codex_other' } -Upgrade
Test-Recovery { $state.codexPackageFullName = $state.codexPackageFullName.Replace('x64','arm64') } -Upgrade
Test-Recovery { $state.codexExe = 'C:\other\app\ChatGPT.exe' } -Upgrade
Test-Recovery { $state.codexVersion = '27.1.1.0' } -Upgrade
Test-Recovery { $state.managedCodexStartedAt = $script:birth.AddMinutes(1).ToString('o') } -Upgrade
Test-Recovery { $codex.RegisteredPackageVerified = $false } -Upgrade
Test-Recovery { $script:active = 901 } -Upgrade

# Both the approved handoff watcher and a missed Store handoff must select
# the same reconnect-only route. No fresh launch is allowed on a plain exit.
$script:prior = @{ port=9335; browserId=[guid]::NewGuid().ToString('D'); profilePath=$script:profile;
  injectorPid=901; injectorStartedAt='old'; managedCodexPid=900 }
$script:next = @{ RegisteredPackageVerified=$true }
Set-UpdateFixture $script:prior $script:next
function Get-DreamSkinRegisteredCodexInstalls {
  $script:polls++
  if ($case -eq 'registering') {
    if ($script:polls -eq 1) { return @{PackageFamilyName=$script:prior.codexPackageFamilyName; Version=$script:prior.codexVersion} }
    if ($script:polls -eq 2) { return }
  }
  return $script:next
}
function Test-DreamSkinUpdateSessionCurrent { return $script:current }
function Get-DreamSkinCodexProcesses { throw 'Private reconnect fell through to a replacement.' }
function Start-Process {
  param($FilePath,$WindowStyle,$ArgumentList,[switch]$PassThru)
  $script:launched += ,$ArgumentList
  if (!$PassThru) { return }
  $failed = $case -in 'cancel-retry','replace-retry','failed','late-page' -and
    ($case -ne 'late-page' -or $script:launched.Count -eq 1)
  $child = [pscustomobject]@{ExitCode=[int]$failed}
  $child | Add-Member ScriptMethod WaitForExit { param($timeout) return $case -ne 'still-running' }
  $child | Add-Member ScriptMethod Dispose { $script:released++ }
  return $child
}
function Start-Sleep {
  if ($case -eq 'replace-retry') { $script:window.StartTime = $script:birth.AddSeconds(1) }
  if ($case -notin 'registering','late-page','failed','replace-retry' -or $script:polls -gt 8) { $script:current = $false }
}
foreach ($case in 'registering','private','handoff','changed','no-listener','ordinary-exit','stopped','wrong-path',
    'late-page','cancel-retry','replace-retry','failed','still-running') {
  $script:polls = $script:released = 0
  $script:window.StartTime = $script:birth
  $script:current = $case -ne 'changed'
  $script:launched = @()
  $script:active = $script:reads = $script:change = 0
  $script:prior.watcherStopped = $case -eq 'stopped'
  $script:next.Version = if ($case -eq 'ordinary-exit') { $script:prior.codexVersion } else { '26.1218.5643.0' }
  $script:window.Path = if ($case -eq 'wrong-path') { 'C:\other\ChatGPT.exe' } else { $script:next.Executable }
  $script:listeners = @(@{OwningProcess=925; LocalAddress='127.0.0.1'})
  if ($case -eq 'no-listener') { $script:listeners = @() }
  Invoke-DreamSkinUpdateReopen -State $script:prior -Root $dir -Launcher 'C:\fixture\start.ps1' -PrivateOnly:($case -ne 'handoff')
  $expected = switch ($case) {
    'failed' { 3 }
    'late-page' { 2 }
    default { [int]($case -in 'registering','private','handoff','cancel-retry','replace-retry','still-running') }
  }
  if ($script:launched.Count -ne $expected -or $script:released -ne $expected) { throw "Unexpected recovery for $case. Attempts=$($script:launched.Count) released=$script:released expected=$expected." }
  if ($expected -gt 1 -and @($script:launched | Select-Object -Unique).Count -ne 1) { throw 'Retry changed the target.' }
  if ($case -eq 'registering' -and $script:polls -ne 3) { throw 'Did not wait for the Store package swap.' }
  if ($script:launched.Count -and ($script:launched[0] -notmatch '-RequireUnpaused -ReconnectFromBrowser [a-f0-9-]+ -ReconnectCodexPid 925 -ReconnectCodexStartedTicks \d+$' -or
      $script:launched[0] -match 'ReplaceCodex|UpdateAttempt|OpenWithSkin')) { throw 'Wrong recovery command.' }
}

$entry = Join-Path $Root 'scripts\start-dream-skin.ps1'
foreach ($pair in @(@{ReconnectCodexPid=925},@{ReconnectCodexStartedTicks=1},
  @{ReconnectCodexPid=925;ReconnectCodexStartedTicks=1;ExistingManagedSessionOnly=$true},
  @{ReconnectCodexPid=925;ReconnectCodexStartedTicks=1;ReplaceCodexPid=925;ReplaceCodexStartedTicks=1})) {
  $blocked=$false
  try { & $entry @pair } catch { $blocked = $_.Exception.Message -match '^Reconnect requires' }
  if (!$blocked) { throw 'Invalid or combined reconnect request was not rejected before startup.' }
}
foreach ($pair in @(@{ReconnectFromBrowser=[guid]::NewGuid();RequireUnpaused=$true},
    @{ReconnectFromBrowser=[guid]::NewGuid();ReconnectCodexPid=925;ReconnectCodexStartedTicks=1},
    @{ReconnectFromBrowser=[guid]::Empty;RequireUnpaused=$true;ReconnectCodexPid=925;ReconnectCodexStartedTicks=1})) {
  $blocked=$false
  try { & $entry @pair } catch { $blocked = $_.Exception.Message -match '^Update reconnect requires' }
  if (!$blocked) { throw 'Automatic reconnect requires a previous browser, target and pause guard.' }
}
'PASS per-user compiler, startup, verified alias, Store successor, delayed page, manual and automatic identity guards.'
