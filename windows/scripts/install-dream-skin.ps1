[CmdletBinding()]
param(
  [int]$Port = 9335,
  [switch]$NoShortcuts,
  [switch]$ReuseInstalledBinaries
)

$ErrorActionPreference = 'Stop'
$PortExplicit = $PSBoundParameters.ContainsKey('Port')
$SkillRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'common-windows.ps1')
. (Join-Path $PSScriptRoot 'theme-windows.ps1')

$operationLock = Enter-DreamSkinOperationLock
try {
  Assert-DreamSkinPort -Port $Port
  $StateRoot = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
  if ($ReuseInstalledBinaries) {
    $installedEngine = Get-DreamSkinRuntimeEnginePaths -StateRoot $StateRoot
    $installedNode = Join-Path $installedEngine.Runtime 'node\node.exe'
    Assert-DreamSkinNoReparseComponents -Path $installedNode
    $null = Get-DreamSkinValidatedNodeRuntime -Path $installedNode
  } else {
    $null = Get-DreamSkinNodeRuntime
  }
  $registeredInstalls = @(Get-DreamSkinRegisteredCodexInstalls)
  if ($registeredInstalls.Count -eq 0) {
    throw 'The official Microsoft Store version of Codex is missing or could not be verified. Install or update Codex through Microsoft Store, then run Setup again.'
  }

  $themePaths = Get-DreamSkinThemePaths -StateRoot $StateRoot
  Ensure-DreamSkinManagedDirectory -Path $themePaths.Root -Root $themePaths.Root
  $StatePath = Join-Path $StateRoot 'state.json'
  $existingState = Read-DreamSkinState -Path $StatePath
  $savedPathCandidate = Get-DreamSkinCodexStatePathCandidate -State $existingState
  $savedCodex = Resolve-DreamSkinCodexInstallFromState -State $existingState -RegisteredInstalls $registeredInstalls
  if ($null -ne $savedPathCandidate -and $null -eq $savedCodex -and
    (Get-DreamSkinCodexProcesses -Codex $savedPathCandidate).Count -gt 0) {
    throw 'The saved Codex path is still running but no longer matches a registered Store package. Close it manually before installing.'
  }
  if (Test-DreamSkinTrayActive) {
    throw 'Exit the Codex Dynamic Skin tray before reinstalling so every shortcut can move to the new runtime safely.'
  }
  $resumeWatcher = $NoShortcuts -and (Suspend-DreamSkinUpgradeWatcher -State $existingState -Codex $savedCodex -StateRoot $StateRoot)
  try {
    $engine = Install-DreamSkinRuntimeEngine -SkillRoot $SkillRoot -StateRoot $StateRoot `
      -ReuseInstalledBinaries:$ReuseInstalledBinaries
    $null = Initialize-DreamSkinThemeStore -SkillRoot $engine.Root -StateRoot $StateRoot
  } finally {
    if ($resumeWatcher) {
      try { Resume-DreamSkinUpgradeWatcher -State $existingState -StateRoot $StateRoot }
      catch { Write-Warning 'Studio could not reconnect to the previous window. Reapply the wallpaper from Studio.' }
    }
  }

  if (-not $NoShortcuts) {
    $shell = New-Object -ComObject WScript.Shell
    $desktop = [Environment]::GetFolderPath('Desktop')
    $startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
    $powershell = (Get-Command powershell.exe -ErrorAction Stop).Source
    $startScript = $engine.Start
    $restoreScript = $engine.Restore
    $trayScript = $engine.Tray
    $iconPath = Join-Path $engine.Root 'assets\codex-dream-skin.ico'
    $portArgument = if ($PortExplicit) { " -Port $Port" } else { '' }

    foreach ($folder in @($desktop, $startMenu)) {
      $shortcut = $shell.CreateShortcut((Join-Path $folder 'Codex Skin Studio.lnk'))
      $shortcut.TargetPath = $powershell
      $shortcut.Arguments = "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File `"$trayScript`"$portArgument -ShowWindow"
      $shortcut.WorkingDirectory = $engine.Root
      $shortcut.Description = '启动 Codex 并应用动态壁纸'
      if (Test-Path -LiteralPath $iconPath -PathType Leaf) { $shortcut.IconLocation = "$iconPath,0" }
      $shortcut.Save()
    }

    $restore = $shell.CreateShortcut((Join-Path $desktop 'Codex Skin Studio - 恢复官方外观.lnk'))
    $restore.TargetPath = $powershell
    $restore.Arguments = "-NoProfile -ExecutionPolicy RemoteSigned -File `"$restoreScript`"$portArgument"
    $restore.WorkingDirectory = $engine.Root
    $restore.Description = 'Restore the official Codex appearance without closing Codex'
    if (Test-Path -LiteralPath $iconPath -PathType Leaf) { $restore.IconLocation = "$iconPath,0" }
    $restore.Save()

    foreach ($folder in @($desktop, $startMenu)) {
      $tray = $shell.CreateShortcut((Join-Path $folder 'Codex Skin Studio - 托盘控制.lnk'))
      $tray.TargetPath = $powershell
      $tray.Arguments = "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File `"$trayScript`"$portArgument"
      $tray.WorkingDirectory = $engine.Root
      $tray.Description = '打开 Codex 动态壁纸托盘控制'
      if (Test-Path -LiteralPath $iconPath -PathType Leaf) { $tray.IconLocation = "$iconPath,0" }
      $tray.Save()
    }
    Start-Process -FilePath $powershell -ArgumentList `
      "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File `"$trayScript`"$portArgument" `
      -WindowStyle Hidden | Out-Null
  }

  if ($NoShortcuts) {
    Write-Host "Codex 动态壁纸已安装到 $($engine.Root)。运行 $($engine.Start) 即可启动。"
  } else {
    Write-Host 'Codex Skin Studio 已安装。首次接入前，请手动退出普通 Codex 窗口。'
  }
} finally {
  Exit-DreamSkinOperationLock -Mutex $operationLock
}
