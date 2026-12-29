[CmdletBinding()]
param([string]$Root)
$ErrorActionPreference = 'Stop'
if (!$Root) { $Root = Split-Path -Parent $PSScriptRoot }
. (Join-Path $Root 'scripts\common-windows.ps1')
$enumerateReplacement = (Get-Command Get-DreamSkinReplacementProcesses -CommandType Function).ScriptBlock

# Every process and listener in these tests is an in-memory fake. No real
# application process is enumerated, started, closed or signalled.
$script:created = [DateTime]::UtcNow.AddMinutes(-3)
$script:session = [Diagnostics.Process]::GetCurrentProcess().SessionId
$script:install = [pscustomobject]@{ PackageFullName = 'fake-package'; Executable = 'C:\fixture\ChatGPT.exe' }
$script:entry = [pscustomobject]@{ ProcessId = 424242; CommandLine = '"C:\fixture\ChatGPT.exe"';
  CreationDate = $script:created; ExecutablePath = $script:install.Executable }
$script:entries = @($script:entry)
$script:running = $true
$script:closeAccepted = $true
$script:exitAccepted = $true
$script:closeCount = 0
$script:listeners = @()
$script:registered = $true
$script:windowValid = $true
$script:debugged = $false
$script:changeOnRefresh = $false
$script:fake = [pscustomobject]@{ Id = 424242; Path = $script:install.Executable; StartTime = $script:created;
  SessionId = $script:session; MainWindowHandle = [IntPtr]42; HasExited = $false }
$script:fake | Add-Member ScriptMethod Refresh {
  if ($script:changeOnRefresh) { $this.StartTime = $this.StartTime.AddSeconds(1) }
}
$script:fake | Add-Member ScriptMethod CloseMainWindow { $script:closeCount++; return $script:closeAccepted }
$script:fake | Add-Member ScriptMethod WaitForExit {
  param($Milliseconds)
  if ($script:exitAccepted) { $this.HasExited = $true; $script:running = $false; return $true }
  return $false
}
$script:fake | Add-Member ScriptMethod Dispose { }

function Assert-DreamSkinCodexDirectLaunchTarget { param($Codex) }
function Test-DreamSkinPathEqual { param($Left, $Right) return "$Left" -ieq "$Right" }
function Get-DreamSkinRegisteredCodexInstalls { if ($script:registered) { return $script:install }; return @() }
function Get-DreamSkinReplacementProcesses {
  param($Registered)
  if ($script:running) { return $script:entries }; return @()
}
function Get-NetTCPConnection { param($State, $ErrorAction) return $script:listeners }
function Test-DreamSkinOwnedMainWindow { param($ProcessId, $Handle) return $script:windowValid -and $Handle -ne [IntPtr]::Zero }
function Get-DreamSkinNormalQuitCommand { param($Target) return $script:menuAction }
$script:menuAction = $null
function Test-DreamSkinExternalDebugger { param($Process) return $script:debugged }
function Get-Process {
  param($Id, $ErrorAction)
  if ($Id -ne $script:fake.Id -or !$script:running) { throw 'Fake process does not exist.' }
  return $script:fake
}
function Get-CimInstance { param($ClassName, $Filter, $ErrorAction) return $script:cimEntries }
function Get-DreamSkinProcessExecutablePath { param($ProcessInfo) return $ProcessInfo.ExecutablePath }
function Reject-Replacement {
  param([string]$Label, [int]$Id = 424242, [long]$Ticks = $script:created.Ticks, $Previous = $null)
  $before = $script:closeCount
  $rejected = $false
  try {
    Request-DreamSkinAuthorizedReplacement -Codex $script:install -ProcessId $Id -StartedTicks $Ticks -PreviousState $Previous
  } catch { $rejected = $true }
  if (!$rejected -or $script:closeCount -ne $before) { throw "Unsafe replacement accepted: $Label" }
}

Reject-Replacement -Label 'a different PID' -Id 424243
$script:fake.MainWindowHandle = [IntPtr]::Zero
Reject-Replacement -Label 'a tray-only process'
$script:fake.MainWindowHandle = [IntPtr]42
Reject-Replacement -Label 'a reused PID' -Ticks ($script:created.Ticks + 1)
Reject-Replacement -Label 'a recorded managed PID' -Previous @{ managedCodexPid = 424242 }
$script:registered = $false
Reject-Replacement -Label 'an unregistered package'
$script:registered = $true
$script:fake.Path = 'C:\fixture\imposter.exe'
Reject-Replacement -Label 'an executable mismatch'
$script:fake.Path = $script:install.Executable
$script:changeOnRefresh = $true
Reject-Replacement -Label 'a changed process between validation and close'
$script:changeOnRefresh = $false
$script:fake.StartTime = $script:created
$script:fake.SessionId = $script:session + 1
Reject-Replacement -Label 'a different logon session'
$script:fake.SessionId = $script:session
$script:windowValid = $false
Reject-Replacement -Label 'a missing or foreign window'
$script:windowValid = $true
$script:debugged = $true
Reject-Replacement -Label 'an attached native debugger'
$script:debugged = $false
$script:entry.CommandLine = '"C:\fixture\ChatGPT.exe" --remote-debugging-port=9222'
Reject-Replacement -Label 'an externally debugged instance'
$script:entry.CommandLine = '"C:\fixture\ChatGPT.exe" codex://--remote-debugging-port%3D9222'
Reject-Replacement -Label 'a URL-encoded debugger argument'
$script:entry.CommandLine = '"C:\fixture\ChatGPT.exe" --user-data-dir=C:\fixture\other'
Reject-Replacement -Label 'a separate profile'
$script:entry.CommandLine = '"C:\fixture\ChatGPT.exe"'
$script:listeners = @([pscustomobject]@{ OwningProcess = 424242 })
Reject-Replacement -Label 'an existing listener'
$script:listeners = @()
$script:entries = @($script:entry, [pscustomobject]@{ ProcessId = 424244; CommandLine = '"C:\fixture\ChatGPT.exe"'; CreationDate = $script:created })
Reject-Replacement -Label 'multiple main instances'
$script:entries = @($script:entry, [pscustomobject]@{ ProcessId = 424244; CommandLine = '"C:\fixture\ChatGPT.exe" --type=renderer --user-data-dir=C:\fixture\profile'; CreationDate = $script:created })
$script:closeAccepted = $false
try {
  Request-DreamSkinAuthorizedReplacement -Codex $script:install -ProcessId 424242 -StartedTicks $script:created.Ticks -PreviousState $null
  throw 'A vetoed close was accepted.'
} catch { if ($_.Exception.Message -eq 'A vetoed close was accepted.') { throw } }
if ($script:closeCount -ne 1 -or !$script:running) { throw 'A close veto did not preserve the fake process.' }
$script:closeAccepted = $true
$script:exitAccepted = $false
try {
  Request-DreamSkinAuthorizedReplacement -Codex $script:install -ProcessId 424242 -StartedTicks $script:created.Ticks -PreviousState $null
  throw 'A timed-out close was accepted.'
} catch { if ($_.Exception.Message -eq 'A timed-out close was accepted.') { throw } }
if ($script:closeCount -ne 2 -or !$script:running) { throw 'Timeout did not preserve the fake process.' }
$script:exitAccepted = $true
Request-DreamSkinAuthorizedReplacement -Codex $script:install -ProcessId 424242 -StartedTicks $script:created.Ticks -PreviousState $null
if ($script:closeCount -ne 3 -or $script:running) { throw 'Verified normal close did not finish.' }

# A recognized app menu must get one ordinary Quit. Never follow a rejected
# or delayed invocation with a second request to close the same window.
if (!(Test-DreamSkinQuitMenuItem 'Quit ChatGPT Ctrl+Q') -or !(Test-DreamSkinQuitMenuItem 'Exit Codex' 'Ctrl+Q') -or
    (Test-DreamSkinQuitMenuItem 'Close Window Ctrl+W') -or (Test-DreamSkinQuitMenuItem 'Quit Codex Ctrl+Q now') -or
    (Test-DreamSkinQuitMenuItem 'Quit Codex' 'Ctrl+W')) { throw 'Quit menu command validation failed.' }
$script:running = $true
$script:fake.HasExited = $false
$script:menuAction = [pscustomobject]@{ Cancelled = $true }
Reject-Replacement -Label 'a dismissed file menu'
$script:invoked = 0
$cmd = [pscustomobject]@{}
$cmd | Add-Member ScriptMethod Invoke { $script:invoked++ }
$script:menuAction = [pscustomobject]@{ Cancelled = $false; Window = [IntPtr]43; Command = $cmd }
Reject-Replacement -Label 'a different application window'
$script:menuAction.Window = [IntPtr]42
$script:exitAccepted = $false
Reject-Replacement -Label 'a declined normal quit'
if ($script:invoked -ne 1 -or !$script:running) { throw 'Quit rejection did not preserve the process.' }
$script:exitAccepted = $true
Request-DreamSkinAuthorizedReplacement -Codex $script:install -ProcessId 424242 -StartedTicks $script:created.Ticks -PreviousState $null
if ($script:invoked -ne 2 -or $script:closeCount -ne 3 -or $script:running) { throw 'Quit was not the only exit request.' }
$script:menuAction = $null

$script:cimEntries = @([pscustomobject]@{ ProcessId = 1; ExecutablePath = $null })
$rejected = $false
try { $null = & $enumerateReplacement -Registered @($script:install) } catch { $rejected = $true }
if (!$rejected) { throw 'Uninspectable process enumeration was treated as safe.' }
$script:cimEntries = @([pscustomobject]@{ ProcessId = 2; ExecutablePath = 'C:\other\ChatGPT.exe' }, $script:entry)
if (@(& $enumerateReplacement -Registered @($script:install)).Count -ne 1) {
  throw 'Registered executable filtering did not isolate the Codex package.'
}

$source = [IO.File]::ReadAllText((Join-Path $Root 'scripts\start-dream-skin.ps1'))
$end = $source.IndexOf('$Injector =', [StringComparison]::Ordinal)
if ($end -lt 0) { throw 'Cannot inspect startup authorization.' }
$entrypoint = [scriptblock]::Create($source.Substring(0, $end) + "`nreturn [bool]`$replacementRequested")
if (& $entrypoint) { throw 'Ordinary launch unexpectedly authorizes replacement.' }
if (& $entrypoint -OpenWithSkin -PreferExistingWindow) { throw 'A shortcut must not authorize replacement.' }
foreach ($bad in @(
  @{ PreferExistingWindow = $true },
  @{ OpenWithSkin = $true; PreferExistingWindow = $true; ReplaceCodexPid = 7; ReplaceCodexStartedTicks = 11 },
  @{ OpenWithSkin = $true; PreferExistingWindow = $true; ResumeThreadId = [guid]::NewGuid() },
  @{ OpenWithSkin = $true; PreferExistingWindow = $true; ResultToken = ('a' * 32) },
  @{ OpenWithSkin = $true; Port = 9335 },
  @{ OpenWithSkin = $true; ProfilePath = 'C:\fixture' },
  @{ OpenWithSkin = $true; RestartExisting = $true },
  @{ OpenWithSkin = $true; ExistingManagedSessionOnly = $true },
  @{ OpenWithSkin = $true; ReconnectCodexPid = 7; ReconnectCodexStartedTicks = 11 },
  @{ OpenWithSkin = $true; UpdateAttempt = [guid]::NewGuid() },
  @{ OpenWithSkin = $true; ResumeSelection = ('A' * 96) },
  @{ ResumeSelection = ('A' * 96) },
  @{ ReplaceCodexPid = 1; ReplaceCodexStartedTicks = 1; ResumeSelection = 'bad' },
  @{ ReplaceCodexPid = 1; ReplaceCodexStartedTicks = 1; ResumeSelection = ('A' * 96); ResumeThreadId = '01234567-89ab-cdef-0123-456789abcdef' },
  @{ ReplaceCodexPid = 1 },
  @{ ReplaceCodexStartedTicks = 1 },
  @{ ResumeThreadId = '01234567-89ab-cdef-0123-456789abcdef' },
  @{ ReplaceCodexPid = 1; ReplaceCodexStartedTicks = 1; ResumeThreadId = 'not-a-guid' },
  @{ ReplaceCodexPid = 1; ReplaceCodexStartedTicks = 1; RestartExisting = $true }
)) {
  $rejected = $false
  try { $null = & $entrypoint @bad } catch { $rejected = $true }
  if (!$rejected) { throw 'Startup accepted an invalid authorization or thread link.' }
}
if (!(& $entrypoint -ReplaceCodexPid 1 -ReplaceCodexStartedTicks 1 -ResumeThreadId '01234567-89ab-cdef-0123-456789abcdef')) {
  throw 'Paired authorization was not accepted.'
}
if ($source -notmatch 'codex://threads/' -or $source -notmatch 'Start-DreamSkinCodexDirect') {
  throw 'The validated thread link is not forwarded to the direct launcher.'
}
$guardFrom = $source.IndexOf('  if ($replacementRequested) {', $source.IndexOf('$debugReady ='))
$guardTo = $source.IndexOf('  if (-not $debugReady) {', $guardFrom)
if ($guardFrom -lt 0 -or $guardTo -le $guardFrom) { throw 'Cannot locate replacement launch guard.' }
$guard = [scriptblock]::Create($source.Substring($guardFrom, $guardTo - $guardFrom) + "`n`$script:launchCount++")
function Test-DreamSkinPortAvailable { param($Port) return $script:portFree }
$replacementRequested = $true; $debugReady = $false; $PortExplicit = $true; $Port = 9335
$currentCodex = $script:install; $ReplaceCodexPid = 424242; $ReplaceCodexStartedTicks = $script:created.Ticks
$previousState = $null; $script:launchCount = 0
$script:running = $true; $script:fake.HasExited = $false; $script:closeCount = 0
$ordinaryFrom = $source.IndexOf('  if (-not $debugReady) {', $guardTo)
$ordinaryTo = $source.IndexOf('  $launchedWithCdp = $false', $ordinaryFrom)
if ($ordinaryFrom -lt 0 -or $ordinaryTo -le $ordinaryFrom) { throw 'Cannot locate ordinary startup guard.' }
$ordinary = [scriptblock]::Create($source.Substring($ordinaryFrom, $ordinaryTo - $ordinaryFrom) + "`n`$script:launchCount++")
function Get-DreamSkinCodexProcesses { param($Codex) if ($script:running) { return $script:entries }; return @() }
$RestartExisting = $true; $UpdateAttempt = [guid]::Empty
$ordinaryRejected = $false
try { & $ordinary } catch { $ordinaryRejected = $true }
if (!$ordinaryRejected -or $script:closeCount -ne 0 -or $script:launchCount -ne 0) {
  throw 'Ordinary RestartExisting did not preserve an unskinned Codex instance.'
}
$RestartExisting = $false
$script:portFree = $false
try { & $guard } catch { }
if ($script:closeCount -ne 0 -or $script:launchCount -ne 0) { throw 'An occupied port did not block close and launch.' }
$script:portFree = $true
$ReplaceCodexStartedTicks++
try { & $guard } catch { }
if ($script:closeCount -ne 0 -or $script:launchCount -ne 0) { throw 'A stale identity did not block close and launch.' }
$ReplaceCodexStartedTicks = $script:created.Ticks
$script:exitAccepted = $false
try { & $guard } catch { }
if ($script:closeCount -ne 1 -or $script:launchCount -ne 0) { throw 'An incomplete normal exit allowed launch.' }
$script:exitAccepted = $true
& $guard
if ($script:closeCount -ne 2 -or $script:launchCount -ne 1) { throw 'A completed authorized exit did not advance to launch.' }
$launchFrom = $source.IndexOf("`$arguments = @('--remote-debugging-address")
$launchTo = $source.IndexOf('$debugLaunchAttempted = $true', $launchFrom)
if ($launchFrom -lt 0 -or $launchTo -le $launchFrom) { throw 'Cannot locate direct launch arguments.' }
$argumentsBlock = [scriptblock]::Create($source.Substring($launchFrom, $launchTo - $launchFrom) + "`n`$arguments")
$replacementRequested = $false
$ProfilePath = 'C:\fixture\profile'
$ResumeThreadId = '01234567-89AB-CDEF-0123-456789ABCDEF'
$launchArguments = @(& $argumentsBlock)
if ($launchArguments.Count -ne 4 -or $launchArguments[3] -cne 'codex://threads/01234567-89ab-cdef-0123-456789abcdef') {
  throw 'Thread navigation must remain one independent, normalized launch argument.'
}
Write-Host 'PASS authorized replacement identity, normal-close veto, timeout, arguments and GUID checks.'

# Exercise the very same launch guards with an explicit one-click request.
$script:launchCount = 0; $script:closeCount = 0; $script:running = $true
$script:fake.HasExited = $false; $script:fake.MainWindowHandle = [IntPtr]42
$script:entry.CommandLine = '"' + $script:install.Executable + '"'
$script:entries = @($script:entry)
$OpenWithSkin = $true; $PortExplicit = $false; $replacementRequested = $true
$ResumeThreadId = $null; $ReplaceCodexWindow = 42
. $guard
& $ordinary
$null = & $argumentsBlock
if ($script:launchCount -ne 2 -or $script:closeCount) { throw 'Private launch closed the original before verification.' }
$replacementRequested = $false; $UpdateAttempt = $null
foreach ($handle in @(42,0)) {
  $script:fake.MainWindowHandle = [IntPtr]$handle
  $blocked = $false
  try { & $ordinary } catch { $blocked = $_.Exception.Message -like 'A regular ChatGPT session is already running*' }
  if (!$blocked -or $script:launchCount -ne 2 -or $script:closeCount) { throw 'A visible or hidden ordinary owner allowed a second session.' }
}
$replacementRequested = $true
$script:entry.CreationDate = $script:created.AddSeconds(1)
$blocked = $false
try { & $ordinary } catch { $blocked = $_.Exception.Message -like 'A regular ChatGPT session is already running*' }
if (!$blocked -or $script:launchCount -ne 2 -or $script:closeCount) { throw 'Reused PID inherited restart authorization.' }
$script:entry.CreationDate = $script:created
foreach ($bad in @(' --remote-debugging-port=9311', ' %2D%2Dinspect=9335', ' --user-data-dir=another')) {
  $script:entry.CommandLine = '"' + $script:install.Executable + '"' + $bad
  $denied = $false
  try { & $ordinary } catch { $denied = $true }
  if (!$denied -or $script:closeCount) { throw 'An unverifiable separate client allowed a takeover.' }
}
$verified = $source.IndexOf('if ($verify.ExitCode -eq 0) { break }')
$complete = $source.IndexOf('$switched = Complete-DreamSkinWindowSwitch')
if ($verified -lt 0 -or $complete -le $verified -or $source.IndexOf('throw $startupError') -ge $complete -or
    !$source.Contains('Invoke-DreamSkinCodexWindowActivation -Codex $codex -ProcessId $expectedPid -StartedAt $managedCodexStartedAt')) {
  throw 'The old window may only be asked to close after the pinned browser has passed verification.'
}
Write-Host 'PASS open first, scoped activation, tray-only startup and guarded handover.'

# Use process doubles and the real switch implementation. A successful WM_CLOSE
# is not proof that the tray owner's app server released its conversations.
& {
  $sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
  $born = [DateTime]::UtcNow.AddMinutes(-1)
  $owner = [pscustomobject]@{ Id=91; StartTime=$born; SessionId=$sessionId; Path=$script:install.Executable; MainWindowHandle=[IntPtr]70; HasExited=$false }
  $managed = [pscustomobject]@{ Id=92; StartTime=$born; SessionId=$sessionId; Path=$script:install.Executable; MainWindowHandle=[IntPtr]71; HasExited=$false }
  foreach ($proc in @($owner,$managed)) {
    $proc | Add-Member ScriptMethod Refresh {}
    $proc | Add-Member ScriptMethod Dispose {}
  }
  $owner | Add-Member ScriptMethod WaitForExit { param($ms) return $this.HasExited }
  function Get-Process { param($Id,$ErrorAction) if ($Id -eq 91) { return $owner }; if ($Id -eq 92) { return $managed }; throw 'wrong PID' }
  function Test-DreamSkinOwnedMainWindow { return $true }
  function Test-DreamSkinExternalDebugger { return $false }
  $cmd = [pscustomobject]@{Calls=0; Target=$owner; Accept=$false}
  $cmd | Add-Member ScriptMethod Invoke { $this.Calls++; $this.Target.HasExited = $this.Accept }
  $menu = [pscustomobject]@{}
  $menu | Add-Member ScriptMethod Collapse {}
  function Get-DreamSkinNormalQuitCommand {
    param($Target)
    if ($Target.Id -ne 91 -or $mode -eq 'unavailable') { return }
    if ($mode -eq 'changed') { $managed.HasExited = $true }
    return [pscustomobject]@{Window=[IntPtr]70; Menu=$menu; Command=$cmd; Cancelled=($mode -eq 'cancel')}
  }
  $params = @{Codex=$script:install;ProcessId=91;StartedTicks=$born.Ticks;Window=[IntPtr]70;ManagedId=92;ManagedStartedAt=$born.ToString('o');QuitOriginal=$true}
  foreach ($mode in @('changed','cancel','unavailable','veto','accept')) {
    $managed.HasExited=$false; $cmd.Calls=0; $cmd.Accept=$mode -eq 'accept'
    $didExit=Complete-DreamSkinWindowSwitch @params
    if ($didExit -ne $cmd.Accept -or $cmd.Calls -ne [int]($mode -in @('veto','accept'))) { throw "Incorrect handoff: $mode" }
  }
}
Write-Host 'PASS exact client quit, cancellation, target loss, veto, no fallback or double quit.'
