[CmdletBinding()]
param(
  [int]$Port = 9335,
  [switch]$Uninstall,
  [switch]$RestoreBaseTheme,
  [switch]$RecoverConfigBackup,
  [switch]$PromptRestart,
  [switch]$ForceRestart,
  [switch]$NoRelaunch,
  [switch]$ExitManagedSession
)

$ErrorActionPreference = 'Stop'
$PortExplicit = $PSBoundParameters.ContainsKey('Port')
. (Join-Path $PSScriptRoot 'common-windows.ps1')
. (Join-Path $PSScriptRoot 'theme-windows.ps1')
. (Join-Path $PSScriptRoot 'localization-windows.ps1')

$operationLock = Enter-DreamSkinOperationLock
try {
  if ($RecoverConfigBackup) {
    throw 'Restoring a Codex configuration backup is not supported. The configuration was preserved.'
  }
  $StateRoot = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
  $StatePath = Join-Path $StateRoot 'state.json'
  $state = Read-DreamSkinState -Path $StatePath
  if (-not $PortExplicit -and $null -ne $state -and $state.port) { $Port = [int]$state.port }
  Assert-DreamSkinPort -Port $Port

  $identity = $null
  $codex = $null
  if ($null -ne $state -and $state.port -and [int]$state.port -eq $Port -and $state.browserId) {
    $codex = Get-DreamSkinCodexInstallFromState -State $state
    if ($null -ne $codex) { $identity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $codex }
    if ($null -ne $identity -and $identity.BrowserId -cne "$($state.browserId)") {
      throw 'The managed browser identity changed; the live session was preserved.'
    }
  }
  if ($null -ne $state -and $null -eq $identity -and -not (Test-DreamSkinPortAvailable -Port $Port)) {
    throw 'The saved session cannot be verified; the listener and state were preserved.'
  }

  if ($ExitManagedSession) {
    if (-not $ForceRestart -and -not $PromptRestart) {
      throw 'Exiting the managed session requires explicit confirmation.'
    }
    $exitMessage = if ($NoRelaunch) {
      '退出受管运行环境会关闭此受管 Codex 窗口。是否继续？'
    } else {
      '退出受管运行环境会关闭受管 Codex 窗口，再以官方方式重新打开 Codex。是否继续？'
    }
    if ($PromptRestart -and -not (Confirm-DreamSkinRestart -Message $exitMessage)) {
      Write-Host '已取消退出受管运行环境。'
      return
    }
  }

  # The watcher observes this marker before any live removal, so it cannot
  # reapply the skin after a successful restore. The marker is kept for resume.
  Set-DreamSkinPaused -Paused $true -StateRoot $StateRoot | Out-Null
  if ($null -ne $identity) {
    $removal = Invoke-DreamSkinLiveRemove -StateRoot $StateRoot
    if (-not $removal.Removed) { throw $removal.Message }
  }

  if ($ExitManagedSession) {
    if ($null -eq $identity -or -not $state.managedCodexPid -or -not $state.managedCodexStartedAt) {
      throw 'The managed process identity is unavailable; close the managed Codex window manually.'
    }
    $managedPid = [int]$state.managedCodexPid
    $listeners = @(Get-DreamSkinPortListeners -Port $Port)
    $startedAt = Get-DreamSkinProcessStartedAt -ProcessId $managedPid
    if ($listeners.Count -eq 0 -or @($listeners | Where-Object { [int]$_.OwningProcess -ne $managedPid }).Count -gt 0 -or
      $startedAt -cne "$($state.managedCodexStartedAt)") {
      throw 'The managed process identity changed; no Codex process was closed.'
    }
    $handle = Get-Process -Id $managedPid -ErrorAction Stop
    $latestIdentity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $codex
    if ($null -eq $latestIdentity -or $latestIdentity.BrowserId -cne "$($state.browserId)" -or
      (Get-DreamSkinProcessStartedAt -ProcessId $managedPid) -cne "$($state.managedCodexStartedAt)") {
      throw 'The managed session changed before shutdown; no Codex process was closed.'
    }
    try { [void](Set-DreamSkinManagedTaskbarIcon -Codex $codex -ProcessId $managedPid -StartedAt $startedAt -Restore) }
    catch { Write-Verbose 'Windows could not release the managed taskbar icon before exit.' }
    Stop-Process -InputObject $handle -Force -ErrorAction Stop
    [void]$handle.WaitForExit(15000)
    if (-not $handle.HasExited -or -not (Wait-DreamSkinPortAvailable -Port $Port -TimeoutSeconds 5)) {
      throw 'The managed session did not exit completely; state was preserved.'
    }
  }

  if ($Uninstall -or $ExitManagedSession) {
    if ($Uninstall -and -not $ExitManagedSession -and $identity -and $state.managedCodexPid -and $state.managedCodexStartedAt) {
      $recordedOwner = [int]$state.managedCodexPid
      $listeners = @(Get-DreamSkinPortListeners -Port $Port)
      if ($listeners.Count -gt 0 -and @($listeners | Where-Object OwningProcess -ne $recordedOwner).Count -eq 0) {
        try {
          [void](Set-DreamSkinManagedTaskbarIcon -Codex $codex -ProcessId $recordedOwner `
            -StartedAt "$($state.managedCodexStartedAt)" -Restore)
        } catch { Write-Verbose 'Windows could not release the managed taskbar icon during uninstall.' }
      }
    }
    $null = Stop-DreamSkinRecordedInjector -State $state
    Stop-DreamSkinTrayProcess
    Remove-Item -LiteralPath $StatePath -Force -ErrorAction SilentlyContinue
  }
  if ($Uninstall) {
    Remove-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' `
      -Name 'CodexSkinStudioManager' -ErrorAction SilentlyContinue
    $desktop = [Environment]::GetFolderPath('Desktop')
    $startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
    @(
      (Join-Path $desktop 'Codex Skin Studio.lnk'),
      (Join-Path $desktop 'Codex Skin Studio - 恢复官方外观.lnk'),
      (Join-Path $desktop 'Codex Skin Studio - 托盘控制.lnk'),
      (Join-Path $startMenu 'Codex Skin Studio.lnk'),
      (Join-Path $startMenu 'Codex Skin Studio - 托盘控制.lnk')
    ) | ForEach-Object { Remove-Item -LiteralPath $_ -Force -ErrorAction SilentlyContinue }
  }
  if ($ExitManagedSession) {
    if (-not $NoRelaunch) {
      try { $null = Start-DreamSkinCodex -Codex $codex } catch {
        Write-Warning '受管会话已退出，但无法自动重新打开 Codex。'
      }
    }
    Write-Host '已退出受管运行环境。'
  } else {
    Write-Host '已暂停个性化外观。Codex 和受管调试会话继续运行。'
  }
} finally {
  Exit-DreamSkinOperationLock -Mutex $operationLock
}
