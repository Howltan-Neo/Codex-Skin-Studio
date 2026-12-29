[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Root)

# A verify can fail while the theme is demonstrably on screen: the renderer
# reports the document visible, the viewport sized and the shell structure
# present, and only Browser.getWindowForTarget -- which some Codex builds never
# resolve for a real window -- comes back false. Startup used to force-restart
# Codex in that state, taking a working skinned window away from the user and
# returning them to the stock appearance about 90 seconds after they applied a
# theme (#267). Keep the verified client in both cases and remove a failed
# injection only when there is no positive renderer evidence.

$ErrorActionPreference = 'Stop'
. (Join-Path $Root 'scripts\common-windows.ps1')
. (Join-Path $Root 'scripts\localization-windows.ps1')
# This lifecycle fixture stubs config I/O; never resolve the real user home.
function Resolve-DreamSkinConfigPaths {
  param([string]$StateRoot, [switch]$BindBackup)
  return [pscustomobject]@{
    ConfigPath = (Join-Path $StateRoot 'fixture-config.toml')
    BackupPath = (Join-Path $StateRoot 'fixture-backup.toml')
  }
}
$startPath = Join-Path $Root 'scripts\start-dream-skin.ps1'
$rawSource = [System.IO.File]::ReadAllText($startPath)
$dotSourcePattern = '(?m)^\.\s+\(Join-Path \$PSScriptRoot ''(?:common-windows|theme-windows|localization-windows)\.ps1''\)\r?\n'
if ([regex]::Matches($rawSource, $dotSourcePattern).Count -ne 3) {
  throw 'Preserved-skin fixture could not isolate the three runtime imports.'
}
$rawSource = [regex]::Replace($rawSource, $dotSourcePattern, '')
$rawSource = $rawSource.Replace(". (Join-Path (Split-Path -Parent `$Injector) 'apply-community-theme.ps1') -FunctionsOnly", '')
$rawSource = $rawSource.Replace('exit 0', 'return')
$rawSource = $rawSource.Replace(
  '$Injector = Join-Path $PSScriptRoot ''injector.mjs''',
  '$Injector = ''mock-injector.mjs'''
)
$rawSource = $rawSource.Replace(
  '(Split-Path -Parent $PSScriptRoot)',
  '''mock-skill-root'''
)
if ($rawSource.Contains('$PSScriptRoot')) {
  throw 'Preserved-skin fixture left a real script-root dependency in the isolated source.'
}

function Invoke-DreamSkinStartupFixture {
  param(
    [Parameter(Mandatory = $true)][string[]]$VerifyPayloads,
    [Parameter(Mandatory = $true)][string]$OncePayload,
    [switch]$ReuseExistingCdp,
    [ValidateSet('visible','hidden','tray','cold','paused','stale','wrongNode','otherSession','unavailable','explicit')][string]$Shortcut,
    [switch]$WithResultToken,
    [switch]$ExplicitRestart,
    [switch]$PromptForRestart,
    [switch]$DeclineRestart,
    [switch]$ChangeIdentityAfterConsent,
    [switch]$SelectTheme,
    [string]$SavedMediaType = 'image',
    [switch]$SupersedeTheme,
    [switch]$WriteThemeFailure,
    [switch]$PrivateSwitch,
    [long]$RequestedWindow = 77,
    [switch]$SuccessfulVerification
  )

  $script:daemon = [pscustomobject]@{ Id = 4242; HasExited = $false }
  $script:daemon | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value {
    param([int]$Milliseconds)
    return $this.HasExited
  }
  $script:dateCall = 0
  $script:codexStopped = $false
  $script:codexStarted = $false
  $script:directStarts = 0
  $script:wakes = $script:activations = $script:stops = $script:stateWrites = $script:unlocks = 0
  $launchOutput = @()
  $script:cdpReady = [bool]$ReuseExistingCdp
  $script:codexProcessRunning = [bool]$ReuseExistingCdp
  $script:appearanceInstallCalls = 0
  $script:appearanceRestoreCalls = 0
  $script:removeCalls = 0
  $script:verifyPayloads = @($VerifyPayloads)
  $script:verifyPayloadIndex = 0
  $script:oncePayload = $OncePayload
  $script:lastError = '(no error)'
  $script:resultAppearanceRecovery = $null
  $script:restartPromptCalls = 0
  $script:switchCount = 0
  $script:verifiedBeforeSwitch = $false
  function Get-DreamSkinAuthorizedReplacement {
    param($Codex, $ProcessId, $StartedTicks, $PreviousState)
    if (!$PrivateSwitch -or $ProcessId -ne 404 -or $StartedTicks -ne 505) { throw 'Unexpected close candidate.' }
    $original = [pscustomobject]@{MainWindowHandle = [IntPtr]77}
    $original | Add-Member ScriptMethod Dispose {}
    return $original
  }
  function Test-DreamSkinUpdateSessionCurrent { param($Root,$Original) return $true }
  function Complete-DreamSkinWindowSwitch {
    param($Codex,$ProcessId,$StartedTicks,$Window,$ManagedId,$ManagedStartedAt,[switch]$QuitOriginal)
    if (!$QuitOriginal) { throw "Missing client exit request." }
    $script:switchCount++
    $script:verifiedBeforeSwitch = $SuccessfulVerification -and $script:verifyPayloadIndex -gt 0 -and
      $ProcessId -eq 404 -and $StartedTicks -eq 505 -and $Window -eq [IntPtr]77 -and $ManagedId -eq 909
    return $true
  }
  $script:browserId = 'fixture-browser'
  $script:themeFingerprint = 'previous'
  $script:themeWriteCalls = 0
  $script:themeRestoreCalls = 0
  $script:snapshotRemoved = $false

  function Confirm-DreamSkinRestart {
    param([string]$Message)
    $script:restartPromptCalls += 1
    if ($ChangeIdentityAfterConsent) { $script:browserId = 'replacement-browser' }
    return -not $DeclineRestart
  }
  function Get-DreamSkinThemeRuntimeContentFingerprint {
    param([string]$ThemeDirectory)
    if ([IO.Path]::GetFileName($ThemeDirectory).StartsWith('.tray-apply-')) { return 'previous' }
    return $script:themeFingerprint
  }
  function Copy-DreamSkinActiveThemeSnapshot { param($Paths, $Destination) }
  function Read-DreamSkinSavedTheme {
    param($ThemeDirectory, $StateRoot, [switch]$SkipImageMetadata)
    return [pscustomobject]@{ MediaType = $SavedMediaType }
  }
  function Use-DreamSkinSavedTheme {
    param($ThemeDirectory, $StateRoot)
    $script:themeWriteCalls += 1
    $script:themeFingerprint = 'selected'
    if ($WriteThemeFailure) { throw 'fixture-theme-write-failure' }
  }
  function Restore-DreamSkinActiveThemeSnapshot {
    param($SnapshotDirectory, $StateRoot, $ExpectedContentFingerprint)
    $script:themeRestoreCalls += 1
    $script:themeFingerprint = $ExpectedContentFingerprint
  }
  function Remove-DreamSkinManagedDirectoryVerified {
    param($Path, $Root)
    $script:snapshotRemoved = $true
  }

  function Enter-DreamSkinOperationLock { param([int]$TimeoutMilliseconds); return 'mock-lock' }
  function Exit-DreamSkinOperationLock { param([object]$Mutex) $script:unlocks++ }
  function Assert-DreamSkinPort { param([int]$Port) }
  function Get-DreamSkinNodeRuntime {
    return [pscustomobject]@{ Path = 'mock-node.exe'; Version = '22.23.1' }
  }
  function Start-DreamSkinDetachedNodeDaemon {
    param([string]$NodePath, [object[]]$ArgumentList, [string]$StdoutPath, [string]$StderrPath)
    return $script:daemon
  }
  function Get-DreamSkinCodexInstall {
    return [pscustomobject]@{
      Executable = 'C:\Program Files\WindowsApps\OpenAI.Codex\app\ChatGPT.exe'
      PackageRoot = 'C:\Program Files\WindowsApps\OpenAI.Codex'
      PackageFullName = 'OpenAI.Codex_fixture'
      PackageFamilyName = 'OpenAI.Codex_fixture'
      Version = '26.707.9981.0'
    }
  }
  function Get-DreamSkinThemePaths {
    param([string]$StateRoot)
    return [pscustomobject]@{
      Root = $StateRoot
      Active = (Join-Path $StateRoot 'active-theme')
      PauseFile = (Join-Path $StateRoot 'paused')
    }
  }
  function Ensure-DreamSkinManagedDirectory { param([string]$Path, [string]$Root) }
  function Initialize-DreamSkinThemeStore {
    param([string]$SkillRoot, [string]$StateRoot)
    return Get-DreamSkinThemePaths -StateRoot $StateRoot
  }
  function Test-DreamSkinPaused { param([string]$StateRoot); return $Shortcut -eq 'paused' }
  function Test-DreamSkinPendingAppearanceTransaction { param([string]$BackupPath); return $false }
  function Read-DreamSkinState {
    param([string]$Path)
    if (-not $ReuseExistingCdp) { return $null }
    return [pscustomobject]@{port = 9335; browserId = 'fixture-browser'; managedCodexPid = 909;
      managedCodexStartedAt = '2026-07-25T00:00:00.0000000Z'
      injectorPid = 707; injectorStartedAt = '2026-07-25T00:00:00.0000000Z'
      watcherStopped = $false; profilePath = 'fixture-profile'; injectorPath = 'mock-injector.mjs'; nodePath = 'mock-node.exe'}
  }
  function Get-DreamSkinCodexStatePathCandidate { param([object]$State); return $null }
  function Get-DreamSkinCodexInstallFromState {
    param([object]$State)
    if ($State) { return Get-DreamSkinCodexInstall }
  }
  function Test-DreamSkinPathEqual { param([string]$Left, [string]$Right); return $Left -ne 'other-node.exe' }
  function Stop-DreamSkinRecordedInjector { param([object]$State); $script:stops++; return $true }
  function Set-DreamSkinPaused { param([bool]$Paused, [string]$StateRoot); return $true }
  function Get-Process {
    param([int]$Id)
    if ($Id -eq 707) {
      $process = [pscustomobject]@{
        SessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
        StartTime = [datetime]::new(2026, 7, 25, 0, 0, 0, [DateTimeKind]::Utc)
        Path = 'mock-node.exe'; HasExited = $false
      }
      if ($Shortcut -eq 'stale') { $process.StartTime = $process.StartTime.AddSeconds(1) }
      if ($Shortcut -eq 'wrongNode') { $process.Path = 'other-node.exe' }
      if ($Shortcut -eq 'otherSession') { $process.SessionId++ }
      $process | Add-Member ScriptMethod Dispose {}
      return $process
    }
    if ($Id -ne 909) { throw 'Unexpected process lookup' }
    $window = if ($Shortcut -in @('hidden','tray','unavailable')) { [IntPtr]::Zero } else { [IntPtr]77 }
    $process = [pscustomobject]@{ Id = $Id; MainWindowHandle = $window; HasExited = $false }
    $process | Add-Member ScriptMethod Dispose {}
    return $process
  }
  function Invoke-DreamSkinHiddenProfileWake {
    param($Browser, $State, $Root, $Codex)
    if ($Browser.Id -ne 909 -or $State.managedCodexPid -ne 909) { throw 'Wrong private profile' }
    if ($script:activations -ne 1) { throw 'A tray wake must follow exactly one original window lookup.' }
    $script:wakes++
  }
  function Invoke-DreamSkinCodexWindowActivation {
    param($Codex, $ProcessId, $StartedAt)
    if ($ProcessId -ne 909 -or $StartedAt -cne '2026-07-25T00:00:00.0000000Z') { throw 'Wrong activation target' }
    $script:activations++
    return $Shortcut -ne 'unavailable' -and ($Shortcut -ne 'tray' -or $script:activations -ge 3)
  }
  function ConvertTo-DreamSkinProcessArgument { param([string]$Value); return $Value }
  function Get-DreamSkinProcessStartedAt {
    param([int]$ProcessId)
    return '2026-07-25T00:00:00.0000000Z'
  }
  function Write-DreamSkinState { param([string]$Path, [object]$State); $script:stateWrites++ }
  function Write-DreamSkinUtf8FileAtomically { param([string]$Path, [string]$Content) }

  # No Codex is running yet, so startup launches it with the debug port itself.
  # That is the branch that used to force-restart on any verify failure.
  function Get-DreamSkinCodexProcesses {
    param([object]$Codex)
    if ($script:codexProcessRunning) { return @([pscustomobject]@{ ProcessId = 909 }) }
    if ($PrivateSwitch) {
      return [pscustomobject]@{ ProcessId = 404; CreationDate = [DateTime]::new(505,[DateTimeKind]::Utc); CommandLine = ('"' + $Codex.Executable + '"'); ExecutablePath = $Codex.Executable }
    }
    return @()
  }
  function Get-DreamSkinVerifiedCdpIdentity {
    param([int]$Port, [object]$Codex)
    if (-not $script:cdpReady) { return $null }
    return [pscustomobject]@{ BrowserId = $script:browserId }
  }
  function Get-DreamSkinVerifiedCdpIdentityForAnyRegistered { param([int]$Port); return $null }
  function Test-DreamSkinPortAvailable { param([int]$Port); return $true }
  function Get-DreamSkinActiveThemeAppearance { param([string]$ThemeDirectory); return 'dark' }
  function Install-DreamSkinBaseTheme {
    param(
      [string]$ConfigPath, [string]$BackupPath, [string]$AppearanceTheme,
      [switch]$PassThruTransaction
    )
    $script:appearanceInstallCalls += 1
    return [pscustomobject]@{ SchemaVersion = 1 }
  }
  function Restore-DreamSkinManagedAppearanceSnapshot {
    param([string]$ConfigPath, [string]$BackupPath, [object]$Transaction)
    $script:appearanceRestoreCalls += 1
    return [pscustomobject]@{ ConflictedKeys = @(); MarkerStatus = 'restored' }
  }
  function Complete-DreamSkinAppearanceTransaction { param([string]$BackupPath, [object]$Transaction) }
  function Get-DreamSkinRegisteredCodexInstalls { return @(Get-DreamSkinCodexInstall) }
  function Get-DreamSkinPortListeners { param([int]$Port); return @([pscustomobject]@{OwningProcess = 909}) }
  function Start-DreamSkinCodexDirect {
    param([object]$Codex, [string[]]$Arguments)
    $script:directStarts++
    $script:cdpReady = $true
    $script:codexProcessRunning = $true
    return 909
  }
  function Stop-DreamSkinCodex {
    param([object]$Codex, [int[]]$PreserveProcessIds, [switch]$AllowForce)
    $script:codexStopped = $true
    $script:cdpReady = $false
    $script:codexProcessRunning = $false
  }
  function Start-DreamSkinCodex {
    param([object]$Codex)
    $script:codexStarted = $true
    $script:codexProcessRunning = $true
    return [pscustomobject]@{ Id = 909 }
  }
  function Get-DreamSkinStartFailureCategory {
    param([System.Exception]$Exception, [string]$FallbackCategory)
    return $FallbackCategory
  }
  function Write-DreamSkinStartResult {
    param(
      [string]$StateRoot, [string]$Token, [string]$Outcome,
      [string]$Category, [string]$AppearanceRecovery
    )
    $script:resultAppearanceRecovery = $AppearanceRecovery
  }

  function Invoke-DreamSkinNative {
    param([string]$FilePath, [object[]]$ArgumentList, [switch]$DiscardStderr)
    if ($ArgumentList -contains '--verify') {
      if ($SupersedeTheme -and $script:themeWriteCalls -gt 0) { $script:themeFingerprint = 'newer' }
      $index = [Math]::Min($script:verifyPayloadIndex, $script:verifyPayloads.Count - 1)
      $script:verifyPayloadIndex += 1
      $verifyCode = if ($SuccessfulVerification) { 0 } else { 2 }
      return [pscustomobject]@{ ExitCode = $verifyCode; Output = @($script:verifyPayloads[$index]) }
    }
    if ($ArgumentList -contains '--once') {
      return [pscustomobject]@{ ExitCode = 2; Output = @($script:oncePayload) }
    }
    if ($ArgumentList -contains '--remove') {
      $script:removeCalls += 1
      return [pscustomobject]@{ ExitCode = 0; Output = @() }
    }
    throw 'The preserved-skin fixture received an unexpected native command.'
  }
  function Start-Process {
    [CmdletBinding()]
    param(
      [string]$FilePath,
      [object[]]$ArgumentList,
      [string]$WindowStyle,
      [switch]$PassThru,
      [string]$RedirectStandardOutput,
      [string]$RedirectStandardError
    )
    return $script:daemon
  }
  function Stop-Process {
    [CmdletBinding()]
    param([object]$InputObject, [switch]$Force)
    $InputObject.HasExited = $true
  }
  function Remove-Item {
    [CmdletBinding()]
    param([string]$LiteralPath, [switch]$Force)
  }
  function Write-Host {
    param([Parameter(ValueFromRemainingArguments = $true)][object[]]$Object)
  }
  # The launch and verify deadlines share the first two timestamps. Permit one
  # retry at +30 seconds, then cross the 90-second verification deadline.
  function Get-Date {
    $script:dateCall += 1
    $offsets = @(0, 0, 30, 120)
    $index = [Math]::Min($script:dateCall - 1, $offsets.Count - 1)
    return [DateTime]::new(2026, 7, 25, 0, 0, 0, [DateTimeKind]::Utc).AddSeconds($offsets[$index])
  }
  function Start-Sleep { param([int]$Milliseconds, [int]$Seconds) }

  $originalLocalAppData = $env:LOCALAPPDATA
  $env:LOCALAPPDATA = Join-Path ([System.IO.Path]::GetTempPath()) 'dreamskin-preserved-skin-fixture'
  $failed = $false
  try {
    $startBlock = [scriptblock]::Create($rawSource)
    try {
      $startParameters = @{ Port = 9335; RestartExisting = $ExplicitRestart; PromptRestart = $PromptForRestart }
      if ($Shortcut) {
        $startParameters = @{OpenWithSkin = $true}
        if ($Shortcut -ne 'explicit') { $startParameters.PreferExistingWindow = $true }
      }
      if ($PrivateSwitch) { $startParameters = @{OpenWithSkin = $true; ReplaceCodexPid = 404; ReplaceCodexStartedTicks = 505; ReplaceCodexWindow = $RequestedWindow} }
      if ($WithResultToken) { $startParameters.ResultToken = '0123456789abcdef0123456789abcdef' }
      if ($SelectTheme) { $startParameters.SavedThemeDirectory = 'fixture-saved-theme' }
      $launchOutput = @(& $startBlock @startParameters)
    } catch {
      $script:lastError = $_.Exception.Message
      $failed = $_.Exception.Message -like 'Dream Skin verification failed.*'
    }
  } finally {
    $env:LOCALAPPDATA = $originalLocalAppData
  }

  return [pscustomobject]@{
    Failed = $failed
    CodexStopped = $script:codexStopped
    CodexStarted = $script:codexStarted
    DirectStarts = $script:directStarts
    Recalled = $launchOutput -contains 'studio-window-recalled'
    Wakes = $script:wakes
    Activations = $script:activations
    Stops = $script:stops
    StateWrites = $script:stateWrites
    Unlocks = $script:unlocks
    OriginalRetained = $launchOutput -contains 'studio-original-retained'
    AppearanceInstallCalls = $script:appearanceInstallCalls
    AppearanceRestoreCalls = $script:appearanceRestoreCalls
    RemoveCalls = $script:removeCalls
    ResultAppearanceRecovery = $script:resultAppearanceRecovery
    LastError = $script:lastError
    RestartPromptCalls = $script:restartPromptCalls
    SwitchCount = $script:switchCount
    VerifiedBeforeSwitch = $script:verifiedBeforeSwitch
    ThemeFingerprint = $script:themeFingerprint
    ThemeWriteCalls = $script:themeWriteCalls
    ThemeRestoreCalls = $script:themeRestoreCalls
    SnapshotRemoved = $script:snapshotRemoved
  }
}

# The exact renderer output from #267: theme installed and painted, every
# readiness signal true except the native-window probe.
$renderedPayload = @'
{"mode":"verify","port":9335,"targets":[{"targetId":"fixture-target","result":{
"installed":true,"version":"1.5.11","stylePresent":true,"homePresent":true,
"nativeWindow":{"pass":false,"bound":false,"reason":"target-window-unavailable"},
"documentVisibility":"visible","documentHidden":false,"viewport":{"width":1289,"height":829},
"readiness":{"windowPass":false,"documentPass":true,"viewportPass":true,"structurePass":true},
"pass":false}}]}
'@
$hiddenPayload = @'
{"mode":"verify","port":9335,"targets":[{"targetId":"fixture-target","result":{
"installed":true,"stylePresent":true,
"documentVisibility":"hidden","documentHidden":true,
"readiness":{"windowPass":false,"documentPass":false,"viewportPass":true,"structurePass":true},
"pass":false}}]}
'@
$malformedPayload = '{not-json'

foreach ($mode in 'visible','hidden','tray','unavailable','cold','stale','wrongNode','otherSession','paused','explicit') {
  $result = Invoke-DreamSkinStartupFixture -VerifyPayloads @($renderedPayload) -OncePayload $renderedPayload -SuccessfulVerification -ReuseExistingCdp:($mode -ne 'cold') -Shortcut $mode
  if ($result.Unlocks -ne 1 -or $result.CodexStopped -or $result.SwitchCount -or $result.RestartPromptCalls -or
      $result.DirectStarts -ne [int]($mode -eq 'cold')) {
    throw "Unsafe shortcut handling for $mode ($($result.LastError))"
  }
  if ($mode -in 'visible','hidden','tray','unavailable') {
    if ($result.Stops -or $result.StateWrites -or $result.Wakes -ne [int]($mode -in 'tray','unavailable') -or
        $result.Recalled -ne ($mode -ne 'unavailable') -or $result.Activations -lt 1) {
      throw "Recall disturbed a live profile for $mode ($($result.LastError))"
    }
    if ($mode -eq 'unavailable' -and $result.LastError -ne 'STUDIO_WINDOW_NOT_PRESENTED') {
      throw 'A missing window must report the failure without launching another client.'
    }
  } elseif ($result.Recalled -or $result.StateWrites -ne 1 -or $result.Stops -ne 1 -or $result.LastError -ne '(no error)') {
    throw "Normal startup or recovery did not run for $mode ($($result.LastError))"
  }
}

$failedSwitch = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) -OncePayload $hiddenPayload -PrivateSwitch
if ($failedSwitch.LastError -notlike 'Dream Skin verification failed.*' -or $failedSwitch.SwitchCount -ne 0) {
  throw "A failed skin check must not close the original app: $($failedSwitch.LastError)"
}
$changedWindow = Invoke-DreamSkinStartupFixture -VerifyPayloads @($renderedPayload) -OncePayload $renderedPayload -PrivateSwitch -SuccessfulVerification -RequestedWindow 78
if ($changedWindow.LastError -notlike 'A regular ChatGPT session is already running*' -or
    $changedWindow.SwitchCount -ne 0 -or $changedWindow.DirectStarts -ne 0) {
  throw 'A different window appearing in the same process must never inherit permission to close.'
}
$readySwitch = Invoke-DreamSkinStartupFixture -VerifyPayloads @($renderedPayload) -OncePayload $renderedPayload -PrivateSwitch -SuccessfulVerification
if ($readySwitch.LastError -cne '(no error)' -or $readySwitch.SwitchCount -ne 1 -or $readySwitch.DirectStarts -ne 1 -or
    $readySwitch.OriginalRetained -or !$readySwitch.VerifiedBeforeSwitch -or $readySwitch.RestartPromptCalls) {
  throw "One click must switch the pinned ordinary window once, after verification: $($readySwitch.LastError), $($readySwitch.SwitchCount), $($readySwitch.VerifiedBeforeSwitch)"
}

$rendered = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($renderedPayload, $malformedPayload) -OncePayload $malformedPayload
if (-not $rendered.Failed) {
  throw "A failed verify must still abort startup even when the skin is rendered: $($rendered.LastError)"
}
if ($rendered.CodexStopped -or $rendered.CodexStarted) {
  throw 'Startup force-restarted Codex even though the renderer reported a visible, structurally complete skin.'
}
if ($rendered.AppearanceInstallCalls -ne 0 -or $rendered.AppearanceRestoreCalls -ne 0 -or $rendered.RemoveCalls -ne 0) {
  throw 'Rendered-but-unverified startup removed the visible skin or changed existing user configuration.'
}

$onceRendered = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($malformedPayload, $malformedPayload) -OncePayload $renderedPayload
if (-not $onceRendered.Failed -or $onceRendered.CodexStopped -or
  $onceRendered.AppearanceRestoreCalls -ne 0 -or $onceRendered.RemoveCalls -ne 0) {
  throw 'Visible evidence returned by the one-shot injection was not latched.'
}

$communityRendered = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($renderedPayload, $malformedPayload) -OncePayload $malformedPayload `
  -WithResultToken
if (-not $communityRendered.Failed -or $communityRendered.CodexStopped -or
  $communityRendered.CodexStarted -or $communityRendered.AppearanceRestoreCalls -ne 0 -or
  "$($communityRendered.ResultAppearanceRecovery)" -cne 'not-needed' -or $communityRendered.RemoveCalls -ne 0) {
  throw 'The result-token path did not preserve visible appearance and the open Codex process.'
}

$broken = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($hiddenPayload, $malformedPayload) -OncePayload $hiddenPayload
if (-not $broken.Failed -or $broken.CodexStopped -or $broken.CodexStarted -or
  $broken.AppearanceRestoreCalls -ne 0 -or $broken.RemoveCalls -ne 1) {
  throw 'Failed startup did not remove only the hidden partial injection.'
}

$reused = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($renderedPayload, $malformedPayload) -OncePayload $malformedPayload `
  -ReuseExistingCdp
if (-not $reused.Failed -or $reused.CodexStopped -or $reused.CodexStarted -or
  $reused.AppearanceInstallCalls -ne 0 -or $reused.AppearanceRestoreCalls -ne 0 -or
  $reused.RemoveCalls -ne 0) {
  throw 'A visible reused CDP session was removed or treated as a new appearance transaction.'
}

$reusedHidden = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($hiddenPayload, $malformedPayload) -OncePayload $hiddenPayload `
  -ReuseExistingCdp
if (-not $reusedHidden.Failed -or $reusedHidden.CodexStopped -or
  $reusedHidden.CodexStarted -or $reusedHidden.AppearanceInstallCalls -ne 0 -or
  $reusedHidden.AppearanceRestoreCalls -ne 0 -or $reusedHidden.RemoveCalls -ne 1) {
  throw 'A hidden reused CDP session did not remove only its failed live injection.'
}
$explicitRestart = Invoke-DreamSkinStartupFixture `
  -VerifyPayloads @($renderedPayload, $malformedPayload) -OncePayload $malformedPayload `
  -ReuseExistingCdp -ExplicitRestart
if ($explicitRestart.CodexStopped -or $explicitRestart.AppearanceInstallCalls -ne 0 -or
  $explicitRestart.LastError -notlike '*session is already active*') {
  throw "Explicit restart was not rejected for a still-live CDP session: $($explicitRestart.LastError)"
}
$promptedHidden = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload, $renderedPayload) `
  -OncePayload $renderedPayload -ReuseExistingCdp -PromptForRestart -SelectTheme -SuccessfulVerification
if ($promptedHidden.RestartPromptCalls -ne 0 -or $promptedHidden.CodexStopped -or
  $promptedHidden.ThemeFingerprint -cne 'selected' -or -not $promptedHidden.SnapshotRemoved) {
  throw "Verified application did not commit independently of the obsolete restart prompt: $($promptedHidden.LastError)"
}
$declined = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) `
  -OncePayload $hiddenPayload -ReuseExistingCdp -PromptForRestart -DeclineRestart -SelectTheme
if ($declined.RestartPromptCalls -ne 0 -or $declined.CodexStopped -or $declined.ThemeFingerprint -cne 'previous') {
  throw 'Failed hidden-session application did not restore the previous selection while keeping Codex open.'
}
$replaced = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) `
  -OncePayload $hiddenPayload -ReuseExistingCdp -PromptForRestart -ChangeIdentityAfterConsent -SelectTheme
if ($replaced.RestartPromptCalls -ne 0 -or $replaced.CodexStopped -or $replaced.ThemeFingerprint -cne 'previous') {
  throw 'The obsolete consent callback was reached or failed selection was retained.'
}
foreach ($probe in @($renderedPayload, $malformedPayload, '{"targets":[]}',
  ('{"targets":[' + ((ConvertFrom-Json $hiddenPayload).targets[0] | ConvertTo-Json -Depth 8 -Compress) + ',{}]}'))) {
  $visibleApply = Invoke-DreamSkinStartupFixture -VerifyPayloads @($probe, $renderedPayload) `
    -OncePayload $renderedPayload -ReuseExistingCdp -PromptForRestart -SuccessfulVerification
  if ($visibleApply.RestartPromptCalls -ne 0 -or $visibleApply.CodexStopped) {
    throw 'Visible, malformed, empty or mixed target evidence triggered a restart prompt.'
  }
}
$sceneSelection = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) `
  -OncePayload $hiddenPayload -ReuseExistingCdp -PromptForRestart -SelectTheme -SavedMediaType 'scene'
$managerMessages = @('en-US', 'zh-CN') | ForEach-Object { Get-DreamSkinText -Key 'SceneRequiresManager' -Language $_ }
if ($sceneSelection.LastError -cnotin $managerMessages -or
  $sceneSelection.RestartPromptCalls -ne 0 -or $sceneSelection.CodexStopped -or
  $sceneSelection.CodexStarted -or $sceneSelection.ThemeWriteCalls -ne 0) {
  throw "Standalone scene selection reached the wrong startup path: $($sceneSelection.LastError)"
}
$failedSelection = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) `
  -OncePayload $hiddenPayload -ReuseExistingCdp -SelectTheme -WithResultToken
if (-not $failedSelection.Failed -or $failedSelection.ThemeFingerprint -cne 'previous' -or
  $failedSelection.ThemeRestoreCalls -ne 1 -or -not $failedSelection.SnapshotRemoved) {
  throw "Failed verification did not roll back its selection: $($failedSelection.LastError)"
}
$supersededSelection = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) `
  -OncePayload $hiddenPayload -ReuseExistingCdp -SelectTheme -SupersedeTheme
if ($supersededSelection.ThemeFingerprint -cne 'newer' -or $supersededSelection.ThemeRestoreCalls -ne 0) {
  throw 'Theme rollback overwrote a newer theme change.'
}
$partialWrite = Invoke-DreamSkinStartupFixture -VerifyPayloads @($hiddenPayload) `
  -OncePayload $hiddenPayload -ReuseExistingCdp -SelectTheme -WriteThemeFailure
if ($partialWrite.LastError -cne 'fixture-theme-write-failure' -or
  $partialWrite.ThemeFingerprint -cne 'previous' -or $partialWrite.ThemeRestoreCalls -ne 1) {
  throw 'A failed theme write was not restored inside its original operation lock.'
}

# The user-facing warning is asserted statically rather than through the
# fixture: Write-Warning resolves to the real cmdlet inside the script block, so
# a mock defined out here never sees it, and a fixture that silently captures
# nothing would pass no matter what the script does.
$startSource = [System.IO.File]::ReadAllText($startPath)
if (-not $startSource.Contains('Codex kept running after the renderer verification failure')) {
  throw 'Startup no longer explains why Codex was left running unverified.'
}

$startSource = [System.IO.File]::ReadAllText($startPath)
if (-not $startSource.Contains('$injectorStopped -and -not $skinLooksRendered')) {
  throw 'Startup no longer isolates partial-skin removal to unrendered sessions with a stopped watcher.'
}
foreach ($required in @('$payload.targets', '$result.installed', '$result.stylePresent',
  '$readiness.documentPass', '$readiness.viewportPass', '$readiness.structurePass')) {
  if (-not $startSource.Contains($required)) {
    throw "The rendered-skin check no longer requires $required, so a broken session could be mistaken for a working one."
  }
}

Write-Output 'PASS: visible renderer evidence is latched for new and reused CDP sessions.'
