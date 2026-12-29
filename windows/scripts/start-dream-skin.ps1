[CmdletBinding()]
param(
  [int]$Port = 9335,
  [switch]$RestartExisting,
  [switch]$OpenWithSkin,
  [switch]$PreferExistingWindow,
  [switch]$PromptRestart,
  [string]$ProfilePath,
  [switch]$ForegroundInjector,
  [ValidateRange(0, 300000)][int]$OperationLockTimeoutMilliseconds = 0,
  [switch]$RequireUnpaused,
  [switch]$ExistingManagedSessionOnly,
  [int]$TaskbarWatcherFor,
  [switch]$VerifyUpdateTray,
  [guid]$UpdateAttempt,
  [guid]$UpdateFromBrowser,
  [guid]$RecoverUpdateFrom,
  [guid]$ReconnectFromBrowser,
  [int]$ReplaceCodexPid,
  [long]$ReplaceCodexStartedTicks,
  [long]$ReplaceCodexWindow,
  [int]$ReconnectCodexPid,
  [long]$ReconnectCodexStartedTicks,
  [ValidatePattern('^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$')]
  [string]$ResumeThreadId,
  [ValidatePattern('^[A-F0-9]{96}$')][string]$ResumeSelection,
  [string]$SavedThemeDirectory,
  [ValidatePattern('^[a-f0-9]{32}$')][string]$ResultToken
)

$ErrorActionPreference = 'Stop'
if ($VerifyUpdateTray -and ($TaskbarWatcherFor -le 0 -or $PSBoundParameters.Count -ne 2)) {
  throw 'Tray verification requires the existing taskbar watcher.'
}
$PortExplicit = $PSBoundParameters.ContainsKey('Port')
$ProfilePathExplicit = $PSBoundParameters.ContainsKey('ProfilePath') -and [bool]$ProfilePath
$replacementRequested = $PSBoundParameters.ContainsKey('ReplaceCodexPid') -or $PSBoundParameters.ContainsKey('ReplaceCodexStartedTicks')
$reconnectRequested = $PSBoundParameters.ContainsKey('ReconnectCodexPid') -or $PSBoundParameters.ContainsKey('ReconnectCodexStartedTicks')
if ($PreferExistingWindow -and (!$OpenWithSkin -or $PSBoundParameters.Count -ne 2)) {
  throw 'PreferExistingWindow requires an ordinary open-with-skin request.'
}
if ($PSBoundParameters.ContainsKey('ReconnectFromBrowser') -and
    (!$reconnectRequested -or !$RequireUnpaused -or $ReconnectFromBrowser -eq [guid]::Empty)) {
  throw 'Update reconnect requires an unpaused session and a specific window.'
}
if ($OpenWithSkin -and ($PortExplicit -or $ProfilePathExplicit -or $RestartExisting -or $PromptRestart -or
    $reconnectRequested -or $ExistingManagedSessionOnly -or $ForegroundInjector -or $UpdateAttempt -or
    $UpdateFromBrowser -or $TaskbarWatcherFor -or $SavedThemeDirectory -or $RequireUnpaused)) {
  throw 'Open with skin only supports the default private Studio profile.'
}
if ($reconnectRequested -and ($ReconnectCodexPid -le 0 -or $ReconnectCodexStartedTicks -le 0 -or
    $replacementRequested -or $RestartExisting -or $PromptRestart -or $ExistingManagedSessionOnly -or
    $ForegroundInjector -or $UpdateAttempt -or $UpdateFromBrowser -or $TaskbarWatcherFor -or
    $SavedThemeDirectory -or $PortExplicit -or $ProfilePathExplicit)) {
  throw 'Reconnect requires one specific window and cannot launch or replace a client.'
}
if ($PSBoundParameters.ContainsKey('ReplaceCodexWindow') -and (!$OpenWithSkin -or !$replacementRequested -or $ReplaceCodexWindow -le 0)) {
  throw 'A window handle must belong to a specific open-with-skin request.'
}
if ($replacementRequested -and (!$PSBoundParameters.ContainsKey('ReplaceCodexPid') -or
    !$PSBoundParameters.ContainsKey('ReplaceCodexStartedTicks') -or $ReplaceCodexPid -le 0 -or $ReplaceCodexStartedTicks -le 0)) {
  throw 'Authorized replacement requires both a process ID and its creation time.'
}
if ($ResumeSelection -and (!$replacementRequested -or $ResumeThreadId)) {
  throw 'Automatic selection requires a confirmed replacement without a manual link.'
}
if ($ResumeThreadId -and (!$replacementRequested -or [guid]$ResumeThreadId -eq [guid]::Empty)) {
  throw 'A thread link requires an authorized replacement and a nonempty GUID.'
}
if ($replacementRequested -and ($RestartExisting -or $PromptRestart -or $ExistingManagedSessionOnly -or
    $ForegroundInjector -or $UpdateAttempt -or $UpdateFromBrowser -or $TaskbarWatcherFor -or $SavedThemeDirectory)) {
  throw 'Authorized replacement cannot be combined with another startup operation.'
}
$Injector = Join-Path $PSScriptRoot 'injector.mjs'
. (Join-Path $PSScriptRoot 'common-windows.ps1')
. (Join-Path $PSScriptRoot 'theme-windows.ps1')
if ($PSBoundParameters.ContainsKey('RecoverUpdateFrom')) {
  if ($PSBoundParameters.Count -ne 1 -or $RecoverUpdateFrom -eq [guid]::Empty) {
    throw 'Update recovery must run independently for one saved browser.'
  }
  $root = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
  $state = Read-DreamSkinState -Path (Join-Path $root 'state.json')
  if (!$state -or $state.watcherStopped -or "$RecoverUpdateFrom" -cne "$($state.browserId)" -or
      !(Test-DreamSkinPathEqual -Left $state.profilePath -Right (Join-Path $root 'cdp-profile')) -or
      (Test-DreamSkinPaused -StateRoot $root) -or
      (Get-DreamSkinProcessStartedAt -ProcessId $state.managedCodexPid) -ceq $state.managedCodexStartedAt) { return }
  $handoff = Get-DreamSkinRecentHandoff -State $state -LogRoot (Join-Path $env:LOCALAPPDATA 'Codex\Logs')
  if ($handoff) {
    Invoke-DreamSkinUpdateReopen -State $state -Root $root -AttemptId $handoff.Attempt -AcceptedAt $handoff.AttemptAt `
      -HandoffAt $handoff.HandoffAt -Launcher $PSCommandPath -ObserveOnly
  } else {
    Invoke-DreamSkinUpdateReopen -State $state -Root $root -Launcher $PSCommandPath -PrivateOnly
  }
  return
}
if ($TaskbarWatcherFor) {
  $root = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
  $state = Read-DreamSkinState -Path (Join-Path $root 'state.json')
  if (!$state -or $TaskbarWatcherFor -ne $state.injectorPid) { return }
  $owner = Get-Process -Id $TaskbarWatcherFor -ErrorAction SilentlyContinue
  if (!$owner) { return }
  try {
    if ($owner.StartTime.ToUniversalTime().ToString('o') -cne $state.injectorStartedAt) { return }
    $codex = Get-DreamSkinCodexInstallFromState -State $state
    $candidate = Get-DreamSkinCodexStatePathCandidate -State $state
    if (!$candidate -or !(Test-DreamSkinCodexPortOwner -Port $state.port -Codex $candidate)) { return }
    $identity = Get-DreamSkinVerifiedCdpIdentity -Port $state.port -Codex $candidate
    if (!$identity -or $identity.BrowserId -cne "$($state.browserId)") { return }
    $browser = Get-Process -Id $state.managedCodexPid -ErrorAction Stop
    $updateLogCursor = $null
    try {
      if ($browser.StartTime.ToUniversalTime().ToString('o') -cne $state.managedCodexStartedAt -or
          !(Test-DreamSkinPathEqual -Left $browser.Path -Right $candidate.Executable)) { return }
      if ($codex) { Assert-DreamSkinCodexDirectLaunchTarget -Codex $codex }
      $shortcutCache = @{}
      $nextUpdateCheck = [DateTime]::MinValue
      $updatePath = Join-Path $root 'studio-codex-update.json'
      $updateLogCursor = New-DreamSkinUpdaterLogCursor -LogRoot (Join-Path $env:LOCALAPPDATA 'Codex\Logs') `
        -ProcessId $browser.Id -Family "$($state.codexPackageFamilyName)" -Version "$($state.codexVersion)"
      $preflightDone = $false
      $trayCheck = if ($VerifyUpdateTray) { @{ Round=0; Next=[DateTime]::UtcNow.AddSeconds(2); Done=$false } }
      $attemptId = $null
      $nextLogRead = [DateTime]::UtcNow
      do {
        # A show is time critical. Process it before any scheduled package or
        # shortcut checks, or the shell's taskbar property sweep.
        $enabled = $codex -and !(Test-DreamSkinPaused -StateRoot $root)
        $urgent = $enabled -and $updateLogCursor.Signals -and $updateLogCursor.Signals.HasShow
        # An event-log wake can arrive between two regular sweeps. Resolve the
        # current handoff first instead of enumerating windows, shortcuts and
        # packages on every short retry. The bounded log read below still runs.
        $returning = $enabled -and $updateLogCursor.PendingWindow -and $updateLogCursor.PendingWindow.Notice -and
          ($updateLogCursor.PendingWindow.Notice.CanReturn -or $updateLogCursor.PendingWindow.Notice.AwaitingShell)
        # Identify a new client before a scheduled package or shortcut check
        # can block its first SHOW. Still read updater transitions as usual.
        $attaching = $false
        if ($enabled -and !$urgent -and $updateLogCursor.Signals) {
          $launchedPid = $updateLogCursor.Signals.TakeNewProcess()
          if ($launchedPid) {
            try {
              Watch-DreamSkinToastProcess -Cursor $updateLogCursor -Browser $browser -Codex $codex -NewId $launchedPid
              $attaching = $updateLogCursor.ToastProcess -and $updateLogCursor.ToastProcess.Id -eq $launchedPid
            } catch { Write-Verbose 'New notification client could not be confirmed.' }
          }
        }
        if ($updateLogCursor.Signals -and $updateLogCursor.Signals.HasTray) {
          try {
            if ($enabled -and !$urgent -and !$returning -and !$attemptId -and !$updateLogCursor.PendingWindow) {
              $attemptId = Read-DreamSkinUpdaterLog -Cursor $updateLogCursor
              if (!$attemptId) {
                $null = Restore-DreamSkinTrayWindow $updateLogCursor $browser $owner $state $root $codex
              }
            }
          } catch { Write-Verbose 'Tray restore was not confirmed; preserving the original window.' }
          finally { $updateLogCursor.Signals.DropTray() }
        }
        $rotate = !$urgent -and !$returning -and $updateLogCursor.Signals -and $updateLogCursor.Signals.TakeRotation()
        if (!$urgent -and !$returning -and ($rotate -or [DateTime]::UtcNow -ge $nextLogRead -or
            ($enabled -and $updateLogCursor.Signals -and (Test-DreamSkinNewToastOffer $updateLogCursor)))) {
          $attemptId = Read-DreamSkinUpdaterLog -Cursor $updateLogCursor
          if (!$attaching -and [DateTime]::UtcNow -ge $nextLogRead) {
            Sync-DreamSkinNotificationShortcut -Cache $shortcutCache
            $nextLogRead = [DateTime]::UtcNow.AddSeconds(5)
          }
        }
        if (!$urgent -and !$returning -and !$attaching -and [DateTime]::UtcNow -ge $nextUpdateCheck) {
          $nextUpdateCheck = [DateTime]::UtcNow.AddMinutes(1)
          try {
            $update = Get-DreamSkinInstalledCodexUpdate -State $state -Installs @(Get-DreamSkinRegisteredCodexInstalls)
          } catch { $update = @{ available = $false } }
          $update.browserId = $state.browserId
          try {
            Assert-DreamSkinNoReparseComponents -Path $updatePath
            Write-DreamSkinUtf8FileAtomically -Path $updatePath -Content ($update | ConvertTo-Json -Compress)
          } catch { Write-Verbose 'Unable to write Codex update status.' }
        }
        if ($enabled) {
          if ($urgent -or $returning) {
            [CodexDreamSkin.TaskbarWindow]::ResetToastCandidate()
          } elseif ('CodexDreamSkin.TaskbarWindow' -as [type]) {
            [void][CodexDreamSkin.TaskbarWindow]::UpdateWindows([uint32]$browser.Id, $codex.AppUserModelId, $codex.Executable, $false)
          } else {
            [void](Set-DreamSkinManagedTaskbarIcon -Codex $codex -ProcessId $browser.Id -StartedAt $state.managedCodexStartedAt)
          }
          if ($trayCheck -and !$trayCheck.Done -and !$urgent -and !$returning -and !$attaching -and
              [DateTime]::UtcNow -ge $trayCheck.Next) {
            try { Sync-DreamSkinUpdatedTray $codex $browser $state $root $trayCheck }
            catch { Write-Verbose 'Tray registration check deferred.' }
          }
          if (!$preflightDone -and ('CodexDreamSkin.TaskbarWindow' -as [type])) {
            $preflightDone = $true
            try {
              Assert-DreamSkinNoReparseComponents -Path $updateLogCursor.Root
              $updateLogCursor.Signals = [CodexDreamSkin.TaskbarWindow+NotificationSignals]::new(
                [uint32]$browser.Id, $updateLogCursor.Root)
              Watch-DreamSkinToastProcess -Cursor $updateLogCursor -Browser $browser -Codex $codex
              Sync-DreamSkinToastTags $updateLogCursor $codex.AppUserModelId -Baseline
            } catch { Write-Verbose 'Notification preflight unavailable; using the verified window sweep.' }
          }
          if (('CodexDreamSkin.TaskbarWindow' -as [type]) -and
              ($urgent -or [CodexDreamSkin.TaskbarWindow]::NewToastCandidate -or $updateLogCursor.PendingWindow)) {
            try {
              $attemptId = Read-DreamSkinUpdaterLog -Cursor $updateLogCursor
              if ($attemptId -and $urgent) {
                $deferred = $updateLogCursor.Signals.TakeShow()
                if ($deferred) { $deferred.Dispose() }
              } elseif (!$attemptId) {
                Resolve-DreamSkinToastWindow -Cursor $updateLogCursor -Browser $browser -Owner $owner -State $state -Root $root -Codex $codex
              }
            } catch { Write-Verbose 'Unable to verify a duplicate notification window.' }
          }
          if ($updateLogCursor.Signals -and $updateLogCursor.Signals.HasStartupDialog) {
            try {
              $attemptId = Read-DreamSkinUpdaterLog -Cursor $updateLogCursor
              if (!$attemptId) {
                Resolve-DreamSkinToastFailure $updateLogCursor $browser $owner $state $root $codex
              } else { $null = $updateLogCursor.Signals.TakeStartupDialog() }
            } catch { Write-Verbose 'Unverified startup dialog preserved.' }
          }
          if ($updateLogCursor.NewOffers -and !$updateLogCursor.PendingWindow -and !$urgent) {
            Sync-DreamSkinToastTags $updateLogCursor $codex.AppUserModelId
          }
          try {
            $null = Sync-DreamSkinTaskbarBadge -Cursor $updateLogCursor -Browser $browser -Owner $owner -State $state -Root $root -Codex $codex
          } catch { Write-Verbose 'Unable to acknowledge the foreground taskbar overlay.' }
        }
        if ((!$enabled -or $attemptId) -and $updateLogCursor.PendingWindow) {
          if ($updateLogCursor.PendingWindow.Notice) { $updateLogCursor.PendingWindow.Notice.Dispose() }
          $updateLogCursor.PendingWindow = $null
        }
        if ($updateLogCursor.Signals) {
          if ($enabled -and !$attemptId -and !$updateLogCursor.HasMore -and $updateLogCursor.ToastProcess -and
              $updateLogCursor.ToastServiceId -and !$updateLogCursor.ToastProcess.HasExited -and
              !$owner.HasExited -and !$browser.HasExited) {
            $consumed = if ($updateLogCursor.LastReturned) { $updateLogCursor.LastReturned.Click.UtcTicks } else { 0L }
            $updateLogCursor.Signals.SetApplication($codex.PackageFullName, $codex.AppUserModelId,
              [IO.Path]::GetFileName($codex.Executable), $updateLogCursor.OfferedTicks)
            $updateLogCursor.Signals.SetJournal($updateLogCursor.MainLog, $updateLogCursor.Started.UtcTicks, $consumed)
            $updateLogCursor.Signals.Arm($browser, $owner, $updateLogCursor.ToastProcess,
              $root, $updateLogCursor.ToastServiceId, $updateLogCursor.ToastServiceCreated)
          } else { $updateLogCursor.Signals.Disarm() }
        }
        $waitMs = 750
        if ($updateLogCursor.PendingWindow) {
          $age = ([DateTimeOffset]::UtcNow - $updateLogCursor.PendingWindow.At).TotalMilliseconds
          $notice = $updateLogCursor.PendingWindow.Notice
          if ($age -lt 120) { $waitMs = 12 }
          elseif ($notice -and ($notice.CanReturn -or ($updateLogCursor.OfferedTicks -and $notice.AwaitingShell))) {
            $waitMs = if ($notice.CanReturn) { 16 } else { $notice.ShellWait }
          } elseif ($age -lt 500) { $waitMs = 80 }
        }
        if ($owner.HasExited) { Start-Sleep -Milliseconds 750 }
        elseif ($updateLogCursor.Signals) { $updateLogCursor.Signals.Wait($waitMs) }
        else { [void]$owner.WaitForExit($waitMs) }
      } while (!$browser.HasExited -and (!$owner.HasExited -or $attemptId))
      # Drain a bounded backlog once more after process exit.
      for ($drain = 0; $drain -lt 16; $drain++) {
        $attemptId = Read-DreamSkinUpdaterLog -Cursor $updateLogCursor
        if (!$updateLogCursor.HasMore) { break }
      }
      # Once the original verified browser has exited, require both its own
      # explicit accepted update and a newer registered package.
      if ($attemptId -and !$updateLogCursor.HasMore -and ($browser.HasExited -or $browser.WaitForExit(30000))) {
        # A final cancellation or handoff may be flushed while the old browser exits.
        $attemptId = Read-DreamSkinUpdaterLog -Cursor $updateLogCursor
        if (!$attemptId -or $updateLogCursor.HasMore) { return }
        Invoke-DreamSkinUpdateReopen -State $state -Root $root -AttemptId $attemptId -AcceptedAt $updateLogCursor.AttemptAt -HandoffAt $updateLogCursor.HandoffAt -Launcher $PSCommandPath
      } elseif ($browser.HasExited -and !$attemptId -and !$updateLogCursor.HasMore) {
        Invoke-DreamSkinUpdateReopen -State $state -Root $root -Launcher $PSCommandPath -PrivateOnly
      }
    } finally {
      if ($updateLogCursor -and $updateLogCursor.PendingWindow -and $updateLogCursor.PendingWindow.Notice) {
        $updateLogCursor.PendingWindow.Notice.Dispose()
      }
      if ($updateLogCursor -and $updateLogCursor.Signals) { $updateLogCursor.Signals.Dispose() }
      if ($updateLogCursor -and $updateLogCursor.ToastProcess) { $updateLogCursor.ToastProcess.Dispose() }
      if ($updateLogCursor -and $updateLogCursor.TrayProcess) { $updateLogCursor.TrayProcess.Dispose() }
      $browser.Dispose()
    }
  } finally { $owner.Dispose() }
  return
}
. (Join-Path $PSScriptRoot 'localization-windows.ps1')

# RDP sessions composite through WARP (software D3D): a full-window video
# wallpaper there burns CPU in the fake GPU process and floods the remote
# stream. Flag the injector so video themes degrade to one captured poster
# frame; console sessions keep full playback.
if (Test-DreamSkinRemoteSession) { $env:CODEX_DREAM_SKIN_POSTER = '1' }
else { Remove-Item Env:CODEX_DREAM_SKIN_POSTER -ErrorAction SilentlyContinue }

function Test-DreamSkinRenderedVerificationOutput {
  param([AllowEmptyCollection()][object[]]$Output)
  try {
    $payload = ($Output -join "`n") | ConvertFrom-Json -ErrorAction Stop
    foreach ($target in @($payload.targets)) {
      $result = $target.result
      $readiness = $result.readiness
      $documentRendered = ($readiness.documentPass -is [bool] -and [bool]$readiness.documentPass) -or
        ($readiness.visibilityDeferred -is [bool] -and [bool]$readiness.visibilityDeferred)
      if ($result.installed -is [bool] -and [bool]$result.installed -and
        $result.stylePresent -is [bool] -and [bool]$result.stylePresent -and
        $documentRendered -and
        $readiness.viewportPass -is [bool] -and [bool]$readiness.viewportPass -and
        $readiness.structurePass -is [bool] -and [bool]$readiness.structurePass) {
        return $true
      }
    }
  } catch {
    return $false
  }
  return $false
}

function Restore-DreamSkinStartupThemeSelection {
  param([object]$Transaction, [object]$Paths, [string]$StateRoot)
  # Caller holds the operation lock. External changes must still win.
  $current = Get-DreamSkinThemeRuntimeContentFingerprint -ThemeDirectory $Paths.Active
  if ($current -cne $Transaction.SelectedFingerprint) { return 'superseded' }
  if ((Get-DreamSkinThemeRuntimeContentFingerprint -ThemeDirectory $Transaction.Snapshot) -cne
    $Transaction.PreviousFingerprint) { throw 'The rollback snapshot changed; current theme was preserved.' }
  $null = Restore-DreamSkinActiveThemeSnapshot -SnapshotDirectory $Transaction.Snapshot `
    -StateRoot $StateRoot -ExpectedContentFingerprint $Transaction.PreviousFingerprint
  return 'restored'
}

function Test-StudioShortcutWatcher {
  param([object]$State, [string]$NodePath, [string]$InjectorPath)
  if (!$State -or $State.watcherStopped -or !$State.injectorPid -or !$State.injectorStartedAt -or
      !(Test-DreamSkinPathEqual $State.injectorPath $InjectorPath) -or
      !(Test-DreamSkinPathEqual $State.nodePath $NodePath)) { return $false }
  $watcher = Get-Process -Id $State.injectorPid -ErrorAction SilentlyContinue
  if (!$watcher) { return $false }
  try {
    return !$watcher.HasExited -and $watcher.SessionId -eq [Diagnostics.Process]::GetCurrentProcess().SessionId -and
      $watcher.StartTime.ToUniversalTime().ToString('o') -ceq $State.injectorStartedAt -and
      (Test-DreamSkinPathEqual $watcher.Path $NodePath)
  } catch { return $false }
  finally { $watcher.Dispose() }
}

$StateRoot = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
$operationLock = $null
$startFailureCategory = 'internal-start-failure'
$appearanceRecovery = 'not-needed'
$themeSelectionTransaction = $null
# The visible button and the update watcher may race an apply finishing. Wait
# briefly under the existing locks instead of requiring another click.
if (($OpenWithSkin -or $reconnectRequested) -and !$PSBoundParameters.ContainsKey('OperationLockTimeoutMilliseconds')) {
  $OperationLockTimeoutMilliseconds = 10000
}
try {
  $operationLock = Enter-DreamSkinOperationLock `
    -TimeoutMilliseconds $OperationLockTimeoutMilliseconds
  Assert-DreamSkinPort -Port $Port
  if ($SavedThemeDirectory -and $ForegroundInjector) {
    throw 'Saved-theme selection requires the verified background startup operation.'
  }
  if ($SavedThemeDirectory) {
    $selected = Read-DreamSkinSavedTheme -ThemeDirectory $SavedThemeDirectory -StateRoot $StateRoot -SkipImageMetadata
    if ($selected.MediaType -ceq 'scene') {
      throw (Get-DreamSkinText -Key 'SceneRequiresManager')
    }
  }
  $node = Get-DreamSkinNodeRuntime
  $currentCodex = Get-DreamSkinCodexInstall
  $codex = $currentCodex
  $language = Resolve-DreamSkinLanguage -StateRoot $StateRoot
  $themePaths = Get-DreamSkinThemePaths -StateRoot $StateRoot
  Ensure-DreamSkinManagedDirectory -Path $themePaths.Root -Root $themePaths.Root
  $ProfilePath = if ($ProfilePathExplicit) {
    [System.IO.Path]::GetFullPath($ProfilePath)
  } else { Join-Path $StateRoot 'cdp-profile' }
  if (-not (Test-DreamSkinPathWithin -Path $ProfilePath -Root $StateRoot)) {
    throw 'The Codex debugging profile must be inside the Skin Studio data directory.'
  }
  Ensure-DreamSkinManagedDirectory -Path $ProfilePath -Root $StateRoot
  $StatePath = Join-Path $StateRoot 'state.json'
  $StdoutPath = Join-Path $StateRoot 'injector.log'
  $StderrPath = Join-Path $StateRoot 'injector-error.log'
  $VerifyPath = Join-Path $StateRoot 'verify.log'
  $initOptions = @{}
  if ($OpenWithSkin -or $reconnectRequested -or $UpdateAttempt) {
    $initOptions.RecoveryTimeoutMilliseconds = [Math]::Min(10000, $OperationLockTimeoutMilliseconds)
  }
  $themePaths = Initialize-DreamSkinThemeStore -SkillRoot (Split-Path -Parent $PSScriptRoot) -StateRoot $StateRoot @initOptions
  $pauseWasSet = Test-DreamSkinPaused -StateRoot $StateRoot
  if ($RequireUnpaused -and $pauseWasSet) {
    $startFailureCategory = 'superseded'
    throw 'A newer pause request superseded this theme apply before renderer verification.'
  }

  $previousState = Read-DreamSkinState -Path $StatePath
  if ($ReconnectFromBrowser -and (!$previousState -or $previousState.watcherStopped -or
      "$ReconnectFromBrowser" -cne "$($previousState.browserId)" -or
      !(Test-DreamSkinSuccessorPackage $previousState $currentCodex))) {
    throw 'The update reconnect was superseded or belongs to a different package.'
  }
  if ($UpdateAttempt -or $UpdateFromBrowser) {
    $installedUpdate = Get-DreamSkinInstalledCodexUpdate -State $previousState -Installs @($currentCodex)
    if (!$UpdateAttempt -or !$UpdateFromBrowser -or !$installedUpdate.available -or $pauseWasSet -or
        !$previousState -or "$UpdateFromBrowser" -cne "$($previousState.browserId)" -or
        !(Test-DreamSkinPathEqual -Left $ProfilePath -Right $previousState.profilePath) -or
        (Get-DreamSkinProcessStartedAt -ProcessId $previousState.managedCodexPid) -ceq $previousState.managedCodexStartedAt) {
      throw 'The update no longer belongs to the saved session.'
    }
  }
  if (-not $PortExplicit -and $null -ne $previousState -and $previousState.port) {
    $savedPort = [int]$previousState.port
    Assert-DreamSkinPort -Port $savedPort
    $Port = $savedPort
  }
  $savedPathCandidate = Get-DreamSkinCodexStatePathCandidate -State $previousState
  $savedCodex = Get-DreamSkinCodexInstallFromState -State $previousState
  $candidateMatchesCurrent = [bool]($null -ne $savedPathCandidate -and
    (Test-DreamSkinPathEqual -Left $savedPathCandidate.PackageRoot -Right $currentCodex.PackageRoot) -and
    (Test-DreamSkinPathEqual -Left $savedPathCandidate.Executable -Right $currentCodex.Executable))
  if ($null -ne $savedPathCandidate -and $null -eq $savedCodex -and -not $candidateMatchesCurrent) {
    $unverifiedSavedRunning = (Get-DreamSkinCodexProcesses -Codex $savedPathCandidate).Count -gt 0
    $unverifiedSavedOwnsPort = Test-DreamSkinCodexPortOwner -Port $Port -Codex $savedPathCandidate
    if ($unverifiedSavedRunning -or $unverifiedSavedOwnsPort) {
      throw 'The saved Codex path is still active but no longer matches a registered OpenAI.Codex package. Close it manually; state was preserved.'
    }
  }

  $cdpIdentity = $null
  if ($null -ne $savedCodex -and [int]$previousState.port -eq $Port -and $previousState.browserId -and
    $previousState.managedCodexPid -and $previousState.managedCodexStartedAt) {
    $expectedPid = [int]$previousState.managedCodexPid
    $listeners = @(Get-DreamSkinPortListeners -Port $Port)
    if ($listeners.Count -gt 0 -and @($listeners | Where-Object { [int]$_.OwningProcess -ne $expectedPid }).Count -eq 0 -and
      (Get-DreamSkinProcessStartedAt -ProcessId $expectedPid) -ceq "$($previousState.managedCodexStartedAt)") {
      $candidate = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $savedCodex
      if ($null -ne $candidate -and $candidate.BrowserId -ceq "$($previousState.browserId)") {
        $cdpIdentity = $candidate
        $codex = $savedCodex
      }
    }
  }
  $expectedStartedAt = "$($previousState.managedCodexStartedAt)"
  # A click can race Store registration or an earlier status read. Once the
  # selected window owns the saved endpoint, it can only be reconnected. Never
  # transfer a close request or a navigation hint to this private session.
  if ($OpenWithSkin -and !$cdpIdentity -and $previousState) {
    $hint = Get-DreamSkinPrivateWindowHint $previousState $currentCodex $StateRoot
    if ($hint) {
      if ($replacementRequested -and ($hint.Id -ne $ReplaceCodexPid -or $hint.StartedTicks -ne $ReplaceCodexStartedTicks -or
          ($ReplaceCodexWindow -and $hint.Window.ToInt64() -ne $ReplaceCodexWindow))) {
        throw 'The selected Studio window has changed.'
      }
      $ReconnectCodexPid = $hint.Id
      $ReconnectCodexStartedTicks = $hint.StartedTicks
      $reconnectRequested = $true
      $replacementRequested = $false
    }
  }
  if ($reconnectRequested) {
    if ($cdpIdentity) { throw 'The saved Studio connection has changed.' }
    if ($candidateMatchesCurrent) { $codex = $savedCodex }
    elseif (!(Test-DreamSkinSuccessorPackage $previousState $currentCodex)) {
      throw 'The registered Studio package has changed unexpectedly.'
    }
    $cdpIdentity = Get-DreamSkinReconnectIdentity -Codex $codex -PreviousState $previousState -StateRoot $StateRoot `
      -ProcessId $ReconnectCodexPid -StartedTicks $ReconnectCodexStartedTicks -ExpectedWindow $ReplaceCodexWindow
    if (!$cdpIdentity) { throw 'The requested Studio window could not be reconnected.' }
    $expectedPid = $ReconnectCodexPid
    $expectedStartedAt = [DateTime]::new($ReconnectCodexStartedTicks, [DateTimeKind]::Utc).ToString('o')
  }
  $debugReady = $null -ne $cdpIdentity
  # A tray-only profile may not yet have a visible main window. This path
  # runs under the startup lock after package, PID, port and browser checks.
  # A wake is not a request to replace the watcher or restart the client.
  if ($PreferExistingWindow -and $debugReady -and !$reconnectRequested -and !$pauseWasSet -and
      (Test-DreamSkinPathEqual $previousState.profilePath $ProfilePath) -and
      (Test-StudioShortcutWatcher $previousState $node.Path $Injector) -and
      (Test-DreamSkinUpdateSessionCurrent $StateRoot $previousState)) {
    $existingBrowser = Get-Process -Id $expectedPid -ErrorAction SilentlyContinue
    if (!$existingBrowser) { throw 'STUDIO_WINDOW_NOT_PRESENTED' }
    try {
      for ($attempt = 0; $attempt -lt 24; $attempt++) {
        if ($existingBrowser.HasExited) { break }
        if (Invoke-DreamSkinCodexWindowActivation -Codex $codex -ProcessId $expectedPid -StartedAt $expectedStartedAt) {
          Write-Output 'studio-window-recalled'
          return
        }
        # MainWindowHandle is zero for both a hidden frame and a tray-only
        # process. Try the existing frame before asking Electron to wake.
        if ($attempt -eq 0 -and $existingBrowser.MainWindowHandle -eq [IntPtr]::Zero) {
          Invoke-DreamSkinHiddenProfileWake $existingBrowser $previousState $StateRoot $codex
        }
        Start-Sleep -Milliseconds 100
      }
      throw 'STUDIO_WINDOW_NOT_PRESENTED'
    } finally { $existingBrowser.Dispose() }
  }
  if ($ExistingManagedSessionOnly -and -not $debugReady) {
    throw 'An active, identity-verified Skin Studio session is required. No Codex process was launched.'
  }
  if ($RestartExisting -and $debugReady) {
    throw 'A managed Codex session is already active. Stop it explicitly before requesting a new session.'
  }
  $originalWindow = [IntPtr]::Zero
  $updateSwitch = $false
  if ($replacementRequested) {
    if ($debugReady) { throw 'An existing managed Codex session cannot be replaced.' }
    if ($PortExplicit -and -not (Test-DreamSkinPortAvailable -Port $Port)) {
      throw 'The requested debugging port is unavailable. Codex was not closed.'
    }
    if ($OpenWithSkin) {
      # Keep the original alive until a new, independently verified renderer exists.
      # Refuse a second session if the authorized owner changes before launch.
      try {
        $original = Get-DreamSkinAuthorizedReplacement -Codex $currentCodex -ProcessId $ReplaceCodexPid -StartedTicks $ReplaceCodexStartedTicks -PreviousState $previousState
        try {
          $handle = $original.MainWindowHandle
          if (!$ReplaceCodexWindow -or $handle.ToInt64() -eq $ReplaceCodexWindow) { $originalWindow = $handle }
        } finally { $original.Dispose() }
      } catch { Write-Verbose 'Original window will be preserved.' }
    } else {
      Request-DreamSkinAuthorizedReplacement -Codex $currentCodex -ProcessId $ReplaceCodexPid -StartedTicks $ReplaceCodexStartedTicks -PreviousState $previousState
    }
  }
  if (-not $debugReady) {
    foreach ($registeredCodex in @(Get-DreamSkinRegisteredCodexInstalls)) {
      $running = @(Get-DreamSkinCodexProcesses -Codex $registeredCodex)
      if ($running.Count -gt 0) {
        if ($OpenWithSkin -and $registeredCodex.PackageFullName -ceq $currentCodex.PackageFullName -and
            (Test-DreamSkinPlainClients -Processes $running -Executable $currentCodex.Executable)) {
          # A hidden tray process still owns conversations. Only a user-requested
          # restart can overlap the two browsers during renderer verification.
          $owners = @($running | Where-Object { "$($_.CommandLine)" -notmatch '(?i)(?:^|[\s"])--type(?:=|\s)' })
          if ($replacementRequested -and $originalWindow -ne [IntPtr]::Zero -and $owners.Count -eq 1 -and
              $owners[0].ProcessId -eq $ReplaceCodexPid -and $owners[0].CreationDate -is [datetime] -and
              [Math]::Abs($owners[0].CreationDate.ToUniversalTime().Ticks - $ReplaceCodexStartedTicks) -lt 10000) { continue }
          if (!$UpdateAttempt) { throw 'A regular ChatGPT session is already running. Existing processes were preserved.' }
        }
        if ($UpdateAttempt -and $registeredCodex.PackageFullName -ceq $currentCodex.PackageFullName) {
          $replacement = Get-DreamSkinUpdateRestartProcess -Processes $running -AttemptId $UpdateAttempt -Executable $registeredCodex.Executable
          if (Test-DreamSkinPathEqual -Left $ProfilePath -Right (Join-Path $StateRoot 'cdp-profile')) {
            # Re-read the old browser's own update log under the startup lock.
            $handoff = Get-DreamSkinRecentHandoff -State $previousState -LogRoot (Join-Path $env:LOCALAPPDATA 'Codex\Logs')
            if ($handoff -and $handoff.Attempt -ceq "$UpdateAttempt" -and
                (Test-DreamSkinHandoffClient -Processes $running -Codex $currentCodex -HandoffAt $handoff.HandoffAt -AttemptId $UpdateAttempt)) {
              # Only the updater's exact, labelled process is eligible for a
              # close after verification. A bare Store launch is left alone.
              if ($replacement) {
                try {
                  $target = Get-Process -Id $replacement.ProcessId -ErrorAction Stop
                  try {
                    $ReplaceCodexPid = $target.Id
                    $ReplaceCodexStartedTicks = $target.StartTime.ToUniversalTime().Ticks
                    if ([Math]::Abs(($target.StartTime.ToUniversalTime() - $replacement.CreationDate.ToUniversalTime()).TotalMilliseconds) -ge 1) {
                      throw 'Updater process identity changed.'
                    }
                  } finally { $target.Dispose() }
                  $original = Get-DreamSkinAuthorizedReplacement -Codex $currentCodex -ProcessId $ReplaceCodexPid -StartedTicks $ReplaceCodexStartedTicks -PreviousState $previousState
                  try { $originalWindow = $original.MainWindowHandle; $updateSwitch = $true } finally { $original.Dispose() }
                } catch { Write-Verbose 'The update window will be preserved.' }
              }
              continue
            }
          }
          if ($replacement) {
            $trayProcess = Get-Process -Id $replacement.ProcessId -ErrorAction SilentlyContinue
            if ($trayProcess) {
              try {
                # Launch the user's original private profile alongside the confirmed
                # Store tray process. Never attach to that process or terminate it.
                if ($trayProcess.MainWindowHandle -eq [IntPtr]::Zero -and
                    $trayProcess.SessionId -eq [Diagnostics.Process]::GetCurrentProcess().SessionId -and
                    (Test-DreamSkinPathEqual -Left $trayProcess.Path -Right $registeredCodex.Executable)) { continue }
              } finally { $trayProcess.Dispose() }
            }
          }
        }
        throw 'Codex must be closed by the user before first-time managed startup. Existing processes were preserved.'
      }
    }
  }

  $launchedWithCdp = $false
  $debugLaunchAttempted = $false
  $debugLaunch = $null
  # Set by the verify loop when the renderer reports a visible, structurally
  # complete skin even though verification did not pass overall.
  $skinLooksRendered = $false
  try {
    if ($SavedThemeDirectory) {
      # Selection belongs to this locked child, after consent and before launch.
      # Reuse the community apply snapshot contract without its UI entry point.
      . (Join-Path (Split-Path -Parent $Injector) 'apply-community-theme.ps1') -FunctionsOnly
      $snapshot = Join-Path $StateRoot ('.tray-apply-' + [guid]::NewGuid().ToString('N'))
      $previousFingerprint = Get-DreamSkinThemeRuntimeContentFingerprint -ThemeDirectory $themePaths.Active
      $null = Copy-DreamSkinActiveThemeSnapshot -Paths $themePaths -Destination $snapshot
      if ((Get-DreamSkinThemeRuntimeContentFingerprint -ThemeDirectory $snapshot) -cne $previousFingerprint) {
        throw 'The active theme changed while its rollback snapshot was being copied.'
      }
      try {
        $null = Use-DreamSkinSavedTheme -ThemeDirectory $SavedThemeDirectory -StateRoot $StateRoot
        $selectedFingerprint = Get-DreamSkinThemeRuntimeContentFingerprint -ThemeDirectory $themePaths.Active
      } catch {
        # A partial write is still ours: no lock has been released since snapshot.
        $selectionError = $_
        $null = Restore-DreamSkinActiveThemeSnapshot -SnapshotDirectory $snapshot `
          -StateRoot $StateRoot -ExpectedContentFingerprint $previousFingerprint
        Remove-DreamSkinManagedDirectoryVerified -Path $snapshot -Root $StateRoot
        throw $selectionError
      }
      $themeSelectionTransaction = [pscustomobject]@{
        Snapshot = $snapshot; PreviousFingerprint = $previousFingerprint
        SelectedFingerprint = $selectedFingerprint
      }
    }
    if (-not $debugReady) {
      $startFailureCategory = 'port-unavailable'
      if (-not (Test-DreamSkinPortAvailable -Port $Port)) {
        if ($PortExplicit) { throw "Port $Port is already occupied by an unverified listener. Choose another port." }
        $Port = Select-DreamSkinPort -PreferredPort $Port
      }
      $arguments = @('--remote-debugging-address=127.0.0.1', "--remote-debugging-port=$Port")
      $arguments += "--user-data-dir=$ProfilePath"
      if ($ResumeThreadId) { $arguments += "codex://threads/$($ResumeThreadId.ToLowerInvariant())" }
      if ($replacementRequested -and !$OpenWithSkin) {
        if (@(Get-DreamSkinReplacementProcesses -Registered @(Get-DreamSkinRegisteredCodexInstalls)).Count -gt 0) {
          throw 'Another Codex process appeared before launch. The replacement was not started.'
        }
      }
      $debugLaunchAttempted = $true
      $startFailureCategory = 'cdp-launch-failed'
      $debugProcessId = Start-DreamSkinCodexDirect -Codex $codex -Arguments $arguments
      $debugLaunch = [pscustomobject]@{ ProcessId = $debugProcessId; Strategy = 'direct-store-executable' }
      $launchedWithCdp = $true
      Write-Verbose 'Codex launched directly from the validated Store executable with the CDP endpoint.'
    }

    $expectedBrowserId = if ($debugReady) { $cdpIdentity.BrowserId } else { $null }
    $startFailureCategory = 'cdp-endpoint-unavailable'
    $deadline = (Get-Date).AddSeconds(45)
    $cdpIdentity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $codex
    while ($null -eq $cdpIdentity) {
      $argumentStatus = Get-DreamSkinCodexDebugArgumentStatus `
        -Processes @(Get-DreamSkinCodexProcesses -Codex $codex) -Port $Port
      if ($argumentStatus -eq 'protocol-redirected') {
        throw "Codex $($codex.Version) converted the CDP argument into a codex:// navigation path instead of opening a debugging endpoint."
      }
      if ((Get-Date) -ge $deadline) {
        if ($null -ne $debugLaunch -and $debugLaunch.Strategy -eq 'direct-store-executable') {
          throw "The validated direct Store executable fallback did not expose a verified loopback CDP endpoint on port $Port within 45 seconds. Codex $($codex.Version) may disable CDP in this production runtime; no protected app files or permissions were changed."
        }
        throw "Codex did not expose a verified loopback CDP endpoint on port $Port within 45 seconds."
      }
      Start-Sleep -Milliseconds 400
      $cdpIdentity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $codex
    }
    if ($launchedWithCdp) {
      $expectedPid = [int]$debugLaunch.ProcessId
    } elseif ($cdpIdentity.BrowserId -cne $expectedBrowserId) {
      throw 'The managed browser identity changed during startup.'
    }
    $listeners = @(Get-DreamSkinPortListeners -Port $Port)
    if ($listeners.Count -eq 0 -or @($listeners | Where-Object { [int]$_.OwningProcess -ne $expectedPid }).Count -gt 0) {
      throw 'The verified endpoint does not belong to the Skin Studio launched process.'
    }
    $managedCodexStartedAt = Get-DreamSkinProcessStartedAt -ProcessId $expectedPid
    if (-not $managedCodexStartedAt -or ($debugReady -and $managedCodexStartedAt -cne $expectedStartedAt)) {
      throw 'The managed Codex process creation time could not be verified.'
    }
  } catch {
    if ($debugLaunchAttempted) {
      Write-Warning 'The existing client processes were preserved after the failed launch.'
    }
    throw
  }

  $startFailureCategory = 'state-reconciliation-failed'
  $pauseCleared = $false
  try {
    $recordedInjectorStopped = Stop-DreamSkinRecordedInjector -State $previousState
    if (-not $recordedInjectorStopped) {
      $staleStatePath = Archive-DreamSkinStateFile -Path $StatePath
      Write-Warning "Archived stale Dream Skin state at $staleStatePath"
    }
    # Keep a paused, already-running watcher paused until all state checks and
    # restart consent have succeeded. A cancelled prompt stays side-effect free.
    Set-DreamSkinPaused -Paused $false -StateRoot $StateRoot | Out-Null
    $pauseCleared = $true
  } catch {
    if ($pauseWasSet) {
      try { Set-DreamSkinPaused -Paused $true -StateRoot $StateRoot | Out-Null } catch {
        Write-Warning 'State validation rollback could not restore the existing paused state.'
      }
    }
    throw
  }

  # Frame packets are short-lived. Bound only the watcher's young generation,
  # leaving room for large themes and keeping other Node processes unchanged.
  $injectorArgs = @('--max-semi-space-size=4', $Injector, '--watch', '--port', "$Port",
    '--browser-id', $cdpIdentity.BrowserId, '--theme-dir', $themePaths.Active,
    '--pause-file', $themePaths.PauseFile)

  if ($ForegroundInjector) {
    $startFailureCategory = 'injector-start-failed'
    $foregroundStopwatch = $null
    $foregroundSuperseded = $true
    $foregroundLockReleased = $false
    $foregroundBaselinePause = $null
    $foregroundBaselineFingerprint = $null
    try {
      Remove-Item -LiteralPath $StatePath -Force -ErrorAction SilentlyContinue
      $foregroundBaselinePause = [bool](Test-DreamSkinPaused -StateRoot $StateRoot)
      $foregroundBaselineFingerprint = Get-DreamSkinThemeRuntimeContentFingerprint `
        -ThemeDirectory $themePaths.Active
      Exit-DreamSkinOperationLock -Mutex $operationLock
      $operationLock = $null
      $foregroundLockReleased = $true
      $foregroundStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
      & $node.Path @injectorArgs
      $foregroundExitCode = $LASTEXITCODE
      if ($foregroundExitCode -ne 0) {
        throw "The foreground injector exited during startup (exit code $foregroundExitCode)."
      }
      if ($ResultToken) {
        Write-DreamSkinStartResult -StateRoot $StateRoot -Token $ResultToken `
          -Outcome 'success' -Category 'none' -AppearanceRecovery $appearanceRecovery
      }
      exit 0
    } catch {
      $foregroundError = $_
      $foregroundImmediateFailure = $null -eq $foregroundStopwatch -or
        $foregroundStopwatch.Elapsed.TotalSeconds -lt 10
      if (-not $foregroundImmediateFailure) {
        Write-Warning 'The foreground injector ended after its startup window; current Codex and appearance state were preserved.'
        throw $foregroundError
      }
      if ($null -eq $operationLock) {
        try {
          $operationLock = Enter-DreamSkinOperationLock `
            -TimeoutMilliseconds $OperationLockTimeoutMilliseconds
        } catch {
          Write-Warning 'Foreground startup recovery could not reacquire the operation lock.'
        }
      }
      if ($null -ne $operationLock) {
        if (-not $foregroundLockReleased) {
          $foregroundSuperseded = $false
        } else {
          try {
            $foregroundCurrentPause = [bool](Test-DreamSkinPaused -StateRoot $StateRoot)
            $foregroundCurrentFingerprint = Get-DreamSkinThemeRuntimeContentFingerprint `
              -ThemeDirectory $themePaths.Active
            $foregroundSuperseded = $null -ne (Read-DreamSkinState -Path $StatePath) -or
              $foregroundCurrentPause -ne $foregroundBaselinePause -or
              "$foregroundCurrentFingerprint" -cne "$foregroundBaselineFingerprint"
          } catch {
            $foregroundSuperseded = $true
          }
        }
      }
      if ($pauseWasSet -and $null -ne $operationLock -and -not $foregroundSuperseded) {
        try { Set-DreamSkinPaused -Paused $true -StateRoot $StateRoot | Out-Null } catch {
          Write-Warning 'Foreground startup rollback could not restore the existing paused state.'
        }
      }
      throw $foregroundError
    }
  }

  $state = $null
  $daemon = $null
  $startFailureCategory = 'injector-start-failed'
  try {
    # The watcher is long-lived: spawn it fully detached (explicit file stdio,
    # no handle inheritance) so it can never pin this script's stdout/stderr
    # pipes -- a pinned pipe keeps every output-reading caller (bash "| tail",
    # the Manager's PowerShellRunner) blocked until the daemon exits.
    $daemon = Start-DreamSkinDetachedNodeDaemon -NodePath $node.Path -ArgumentList $injectorArgs `
      -StdoutPath $StdoutPath -StderrPath $StderrPath
    if ($daemon.WaitForExit(100)) { throw "The injector exited during startup. See $StderrPath" }

    $injectorStartedAt = Get-DreamSkinProcessStartedAt -ProcessId $daemon.Id
    if (-not $injectorStartedAt) { throw 'The injector process identity could not be recorded safely.' }
    $state = [pscustomobject]@{
      schemaVersion = 3
      platform = 'windows'
      port = $Port
      injectorPid = $daemon.Id
      injectorStartedAt = $injectorStartedAt
      injectorPath = $Injector
      nodePath = $node.Path
      nodeVersion = $node.Version
      codexExe = $codex.Executable
      codexPackageRoot = $codex.PackageRoot
      codexPackageFullName = $codex.PackageFullName
      codexPackageFamilyName = $codex.PackageFamilyName
      codexVersion = $codex.Version
      browserId = $cdpIdentity.BrowserId
      managedCodexPid = $expectedPid
      managedCodexStartedAt = $managedCodexStartedAt
      profilePath = $ProfilePath
      themeDir = $themePaths.Active
      pauseFile = $themePaths.PauseFile
      createdAt = (Get-Date).ToUniversalTime().ToString('o')
    }
    Write-DreamSkinState -Path $StatePath -State $state

    $startFailureCategory = 'renderer-verification-failed'
    # The one-shot verify races Codex's first paint: on a slow machine the
    # shell markers are not rendered yet when the daemon has barely started,
    # and a single early miss used to tear the whole startup down.  The
    # watcher keeps applying in the background, so retry until a deadline.
    if (($OpenWithSkin -or $UpdateAttempt -or $reconnectRequested) -and !$ReconnectFromBrowser) {
      $presented = Invoke-DreamSkinCodexWindowActivation -Codex $codex -ProcessId $expectedPid -StartedAt $managedCodexStartedAt
      if (!$presented -and $OpenWithSkin -and $debugReady) {
        $existingBrowser = Get-Process -Id $expectedPid -ErrorAction SilentlyContinue
        if ($existingBrowser) {
          try { Invoke-DreamSkinHiddenProfileWake $existingBrowser $state $StateRoot $codex }
          finally { $existingBrowser.Dispose() }
        }
      }
    }
    $verifyDeadline = (Get-Date).AddSeconds(90)
    $retryDelay = 250
    $forceInjectedAfterVerifyFailure = $false
    while ($true) {
      $verify = Invoke-DreamSkinNative -FilePath $node.Path -ArgumentList @(
        $Injector, '--verify', '--port', "$Port",
        '--browser-id', $cdpIdentity.BrowserId, '--theme-dir', $themePaths.Active,
        '--timeout-ms', '30000')
      Write-DreamSkinUtf8FileAtomically -Path $VerifyPath -Content (($verify.Output -join "`r`n") + "`r`n")
      if ($daemon.HasExited) { throw "The injector exited during verification. See $StderrPath" }
      if ($verify.ExitCode -eq 0) { break }
      # A verify can fail while the theme is demonstrably on screen: the
      # renderer reports the document visible, the viewport sized and the shell
      # structure present, and only the native-window probe -- which some Codex
      # builds never resolve -- comes back false.  Killing Codex in that state
      # destroys a working skin the user is looking at, so remember it and let
      # the rollback below leave the app alone (#267).
      if (Test-DreamSkinRenderedVerificationOutput -Output $verify.Output) {
        # Latch positive evidence. A later transient or malformed probe must not
        # erase proof that a complete skin was already visible on screen.
        $skinLooksRendered = $true
      }
      if (-not $forceInjectedAfterVerifyFailure) {
        $forceInjectedAfterVerifyFailure = $true
        if (!$ExistingManagedSessionOnly -and !$ReconnectFromBrowser) {
          [void](Invoke-DreamSkinCodexWindowActivation -Codex $codex -ProcessId $expectedPid -StartedAt $managedCodexStartedAt)
        }
        $once = Invoke-DreamSkinNative -FilePath $node.Path -ArgumentList @(
          $Injector, '--once', '--port', "$Port",
          '--browser-id', $cdpIdentity.BrowserId, '--theme-dir', $themePaths.Active,
          '--timeout-ms', '15000')
        Write-DreamSkinUtf8FileAtomically -Path $VerifyPath -Content (
          (($verify.Output + $once.Output) -join "`r`n") + "`r`n"
        )
        if (Test-DreamSkinRenderedVerificationOutput -Output $once.Output) {
          $skinLooksRendered = $true
        }
        if ($daemon.HasExited) { throw "The injector exited during reapplication. See $StderrPath" }
        if ($once.ExitCode -eq 0) { break }
      }
      if ($daemon.HasExited) { throw "The injector exited during startup. See $StderrPath" }
      if ((Get-Date) -ge $verifyDeadline) { throw "Dream Skin verification failed. See $VerifyPath" }
      Start-Sleep -Milliseconds $retryDelay
      $retryDelay = [Math]::Min(3000, $retryDelay * 2)
    }
    try {
      [void](Set-DreamSkinManagedTaskbarIcon -Codex $codex -ProcessId $expectedPid -StartedAt $managedCodexStartedAt)
      if ($reconnectRequested -or $UpdateAttempt) {
        try {
          $trayId = Get-DreamSkinTrayIconId $codex.Executable
          if ($trayId -and (Get-DreamSkinProcessStartedAt $expectedPid) -ceq $managedCodexStartedAt) {
            [void][CodexDreamSkin.TaskbarWindow]::RefreshMissingTrayIcon([uint32]$expectedPid, $trayId)
          }
        } catch { Write-Verbose 'The native tray registration could not be confirmed.' }
      }
      Clear-DreamSkinStandardHandleInheritance
      $watchOptions = @('-NoProfile','-NonInteractive','-File',$PSCommandPath,'-TaskbarWatcherFor',"$($daemon.Id)")
      if ($reconnectRequested -or $UpdateAttempt) { $watchOptions += '-VerifyUpdateTray' }
      $watchArgs = ConvertTo-DreamSkinArgumentLine -Arguments $watchOptions
      Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe') -WindowStyle Hidden -ArgumentList $watchArgs
    } catch {
      Write-Verbose 'Windows did not accept the managed window taskbar icon.'
    }
    # The session is committed and verified: release the operation lock before
    # any tail-end console/file work. A blocked writer (e.g. a full output
    # pipe) must never keep the mutex hostage; the finally below stays as a
    # backstop for every other path.
    if ($null -ne $operationLock) {
      Exit-DreamSkinOperationLock -Mutex $operationLock
      $operationLock = $null
    }
  } catch {
    $startupError = $_
    # We own the daemon Process object, so stop it directly: the object is
    # immune to PID reuse, and identity re-validation cannot spuriously
    # refuse.  Slow machines also need more than a moment for teardown; a
    # premature "did not stop" here is what used to leave duelling watchers.
    $injectorStopped = $true
    if ($null -ne $daemon) {
      if (-not $daemon.HasExited) {
        try {
          Stop-Process -InputObject $daemon -Force -ErrorAction Stop
        } catch {
          Write-Warning 'The newly created injector could not be signalled during startup rollback.'
        }
      }
      [void]$daemon.WaitForExit(15000)
      $injectorStopped = $daemon.HasExited
      if (-not $injectorStopped) {
        Write-Warning "The rollback injector has not exited yet: PID $($daemon.Id). State was preserved so the next start can reconcile it."
      }
    }
    if ($injectorStopped -and -not $skinLooksRendered) {
      try {
        $rollbackIdentity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $codex
        if ($null -ne $rollbackIdentity -and $rollbackIdentity.BrowserId -ceq $cdpIdentity.BrowserId) {
          $removal = Invoke-DreamSkinNative -FilePath $node.Path -ArgumentList @(
            $Injector, '--remove', '--port', "$Port",
            '--browser-id', $cdpIdentity.BrowserId, '--timeout-ms', '5000') -DiscardStderr
          if ($removal.ExitCode -ne 0) { throw 'Injector removal returned a failure status.' }
        }
      } catch {
        Write-Warning 'Startup rollback could not remove the partially applied live skin; reload or close Codex to clear it.'
      }
    }
    if ($skinLooksRendered) {
      Write-Warning 'Codex kept running after the renderer verification failure. Restore the original appearance from the manager.'
    }
    # Keep the verified process and browser binding available to a retry or
    # recovery. A stopped injector must never be reported as an active skin.
    if ($injectorStopped -and $null -ne $state) {
      try {
        $state | Add-Member -NotePropertyName watcherStopped -NotePropertyValue $true -Force
        Write-DreamSkinState -Path $StatePath -State $state
      } catch {
        Write-Warning 'Startup rollback could not record the stopped watcher.'
      }
    }
    if ($pauseWasSet -and $pauseCleared) {
      try {
        Set-DreamSkinPaused -Paused $true -StateRoot $StateRoot | Out-Null
      } catch {
        Write-Warning 'Startup rollback could not restore the existing paused state.'
      }
    }
    throw $startupError
  }

  if ($reconnectRequested -and $OpenWithSkin) { Write-Output 'studio-window-reconnected' }
  if (($OpenWithSkin -and $replacementRequested) -or $updateSwitch) {
    $switched = $false
    try {
      if ($launchedWithCdp -and $originalWindow -ne [IntPtr]::Zero -and !$daemon.HasExited -and
          (Test-DreamSkinUpdateSessionCurrent -Root $StateRoot -Original $state)) {
        $switched = Complete-DreamSkinWindowSwitch -Codex $codex -ProcessId $ReplaceCodexPid -StartedTicks $ReplaceCodexStartedTicks `
          -Window $originalWindow -ManagedId $expectedPid -ManagedStartedAt $managedCodexStartedAt -QuitOriginal:(!$updateSwitch)
      }
    } catch { Write-Verbose 'The original window is no longer safe to close.' }
    if (!$switched) { Write-Output 'studio-original-retained' }
  }

  if ($replacementRequested -and $ResumeSelection -and (!$OpenWithSkin -or $switched)) {
    # Navigation is best-effort. Failure must not roll back a good startup.
    try {
      $resume = Invoke-DreamSkinNative -FilePath $node.Path -ArgumentList @(
        (Join-Path (Split-Path -Parent $Injector) 'studio-session.mjs'), 'resume-selection', "$Port",
        $cdpIdentity.BrowserId, $ResumeSelection) -DiscardStderr
      if ($resume.ExitCode -eq 0 -and $resume.Output -contains 'selected') { Write-Output 'studio-selection-restored' }
    } catch { Write-Verbose 'Selection could not be restored.' }
  }
  Write-Host "Codex 动态壁纸已激活，验证回环端口 $Port。"
  if ($ResultToken) {
    Write-DreamSkinStartResult -StateRoot $StateRoot -Token $ResultToken `
      -Outcome 'success' -Category 'none' -AppearanceRecovery $appearanceRecovery
  }
  if ($null -ne $themeSelectionTransaction) {
    $completedSnapshot = $themeSelectionTransaction.Snapshot
    $themeSelectionTransaction = $null
    try { Remove-DreamSkinManagedDirectoryVerified -Path $completedSnapshot -Root $StateRoot } catch {
      Write-Warning 'The verified theme is active, but its completed rollback snapshot could not be removed.'
    }
  }
} catch {
  $startError = $_
  if ($null -ne $themeSelectionTransaction -and $null -ne $operationLock) {
    try {
      if ($appearanceRecovery -in @('blocked', 'conflict-preserved')) {
        throw 'Appearance recovery is unresolved; theme rollback snapshot must be retained.'
      }
      $selectionRecovery = Restore-DreamSkinStartupThemeSelection `
        -Transaction $themeSelectionTransaction -Paths $themePaths -StateRoot $StateRoot
      if ($selectionRecovery -ceq 'restored' -and $null -ne $cdpIdentity -and
        -not (Test-DreamSkinPaused -StateRoot $StateRoot)) {
        $restoreIdentity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $codex
        if ($null -ne $restoreIdentity -and $restoreIdentity.BrowserId -ceq $cdpIdentity.BrowserId) {
          $restoredInjection = Invoke-DreamSkinNative -FilePath $node.Path -ArgumentList @(
            $Injector, '--once', '--port', "$Port", '--browser-id', $restoreIdentity.BrowserId,
            '--theme-dir', $themePaths.Active, '--timeout-ms', '15000')
          if ($restoredInjection.ExitCode -ne 0) { Write-Warning 'The previous theme files were restored, but their live appearance could not be verified.' }
        }
      }
      Remove-DreamSkinManagedDirectoryVerified -Path $themeSelectionTransaction.Snapshot -Root $StateRoot
      $themeSelectionTransaction = $null
    } catch {
      Write-Warning 'Theme selection recovery was blocked; its private rollback snapshot was retained.'
    }
  }
  if ($ResultToken) {
    try {
      $reportedCategory = Get-DreamSkinStartFailureCategory `
        -Exception $startError.Exception -FallbackCategory $startFailureCategory
      Write-DreamSkinStartResult -StateRoot $StateRoot -Token $ResultToken `
        -Outcome 'failure' -Category $reportedCategory -AppearanceRecovery $appearanceRecovery
    } catch {
      Write-Warning 'Dream Skin could not write its bounded child-start result.'
    }
  }
  throw $startError
} finally {
  if ($null -ne $operationLock) { Exit-DreamSkinOperationLock -Mutex $operationLock }
}
