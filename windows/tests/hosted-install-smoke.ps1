[CmdletBinding()]
param([Parameter(Mandatory)][string]$SetupPath, [switch]$Fresh)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
  throw 'Run this installation smoke test only on a disposable GitHub-hosted Windows runner.'
}
$setup = Get-Item -LiteralPath $SetupPath
$app = Join-Path $env:RUNNER_TEMP 'Studio custom install\Codex Skin Studio'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Codex Skin Studio.lnk'
$engine = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio\engine'
if ((Test-Path $app) -or (Test-Path $engine) -or (Test-Path $desktopLink)) { throw 'An installation already exists on the runner.' }

function Measure-Tray([string]$binary, [string]$label) {
  $probe = Start-Process -FilePath $binary -ArgumentList '--minimized' -PassThru -WindowStyle Hidden
  try {
    Start-Sleep -Seconds 5
    $probe.Refresh()
    if ($probe.HasExited) { throw "Tray start failed ($label, exit $($probe.ExitCode))." }
    $values = @(1..4 | ForEach-Object {
      $counter = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter ("IDProcess=" + $probe.Id)
      if ($counter) { [long]$counter.WorkingSetPrivate }
      Start-Sleep -Milliseconds 500
    })
    if ($values.Count -eq 4) {
      $peak = ($values | Measure-Object -Maximum).Maximum
      Write-Host ("STUDIO_TRAY " + (@{ label=$label; samples=$values; privateWorkingSetBytes=$values[-1]; peakBytes=$peak } | ConvertTo-Json -Compress))
    }
  } finally {
    if (!$probe.HasExited) {
      Stop-Process -InputObject $probe
      if (!$probe.WaitForExit(10000)) { throw 'Tray sample did not end.' }
    }
    $probe.Dispose()
  }
}

function Invoke-SmokeProcess([string]$File, [string[]]$Arguments) {
  $process = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru -WindowStyle Hidden
  if (-not $process.WaitForExit(180000)) { throw "Timed out waiting for $([IO.Path]::GetFileName($File))" }
  return $process.ExitCode
}
# Microsoft Store product 9PLM9XGG6VKS registers the OpenAI.Codex package family.
function Get-OfficialHost {
  Get-AppxPackage -Name OpenAI.Codex | Where-Object PackageFamilyName -eq 'OpenAI.Codex_2p2nqsd0c76g0'
}
$hostPackage = Get-OfficialHost
if (-not $hostPackage -and (Get-Command winget.exe -ErrorAction SilentlyContinue)) {
  & winget.exe install --id 9PLM9XGG6VKS --exact --source msstore --silent --disable-interactivity --accept-source-agreements --accept-package-agreements
  Write-Host "Microsoft Store provisioning exit code: $LASTEXITCODE"
  $hostPackage = Get-OfficialHost
}

$state = Split-Path $engine -Parent
if ($hostPackage -and !$Fresh) {
  $previous = Join-Path $env:RUNNER_TEMP 'previous-studio-setup.exe'
  Invoke-WebRequest -Uri 'https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v1.9.4/CodexSkinStudio-Setup-v1.9.4.exe' -OutFile $previous
  if ((Get-FileHash $previous).Hash -ne '101e527ccb2dea7784c502ec4bbdd6ea13798106a36bc1004412532664bfee8a') { throw 'Prior release checksum mismatch.' }
  if ((Invoke-SmokeProcess $previous @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=`"$app`"")) -ne 0) { throw 'Prior public release did not install.' }
  $state = Split-Path $engine -Parent
  Measure-Tray (Join-Path $app 'payload/CodexSkinStudioManager.exe') 'public-installed'
  $settings = Join-Path $state 'manager-settings.json'
  $fixtureDir = Join-Path $env:RUNNER_TEMP 'upgrade-wallpapers'
  [void][IO.Directory]::CreateDirectory($fixtureDir)
  @{ LibraryPath = $fixtureDir } | ConvertTo-Json | Set-Content $settings -Encoding utf8
  $active = Join-Path $state 'active-theme/theme.json'
  $theme = Get-Content $active -Raw | ConvertFrom-Json
  $theme.id = 'upgrade-fixture'
  $theme.name = 'Upgrade fixture'
  $theme | ConvertTo-Json -Depth 75 | Set-Content $active -Encoding utf8
  $saved = Join-Path $state 'themes/upgrade-fixture'
  Copy-Item (Split-Path $active -Parent) $saved -Recurse
  $savedTheme = Join-Path $saved 'theme.json'
  $archived = Get-ChildItem (Join-Path $state 'images') -File | Select-Object -First 1
  $oldNode = Join-Path $state 'manager-runtime/1.9.4/node/node.exe'
  [void][IO.Directory]::CreateDirectory((Split-Path $oldNode -Parent))
  Copy-Item (Join-Path $engine 'runtime/node/node.exe') $oldNode -Force
  if (!$archived) { throw 'Expected installed image.' }
  $imageHash = (Get-FileHash $archived.FullName).Hash
  $initialTheme = (Get-FileHash $active).Hash
  $initialSettings = (Get-FileHash $settings).Hash
}
$rule = 'Studio offline setup ' + [Guid]::NewGuid().ToString('N')
# Only the test guest and the two setup entrypoints are affected. The runner
# keeps its connection and the Store host has already been installed.
$programs = @($setup.FullName, "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe")
try {
  foreach ($program in $programs) {
    New-NetFirewallRule -DisplayName $rule -Direction Outbound -Action Block -Program $program | Out-Null
  }
  $task = if ($Fresh) { '!startup' } else { 'startup' }
  $updateMode = if ($Fresh) { '/STUDIOUPDATE=0' } else { '/STUDIOUPDATE=1' }
  $installResult = Invoke-SmokeProcess $setup.FullName @($updateMode,"/MERGETASKS=$task",'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=`"$app`"","/LOG=`"$env:RUNNER_TEMP\studio-install.log`"")
} finally {
  Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
}
if (-not $hostPackage) {
  if ($installResult -eq 0 -or (Test-Path $app)) { throw 'Setup unexpectedly installed without the official desktop client.' }
  throw "Setup returned $installResult on a clean runner without the required Microsoft Store client. Positive install, launch and uninstall remain unverified."
}
if ($installResult -ne 0) { throw "Setup failed with exit code $installResult (host $($hostPackage.Version))." }
if (!$Fresh -and ((Get-FileHash $settings).Hash -ne $initialSettings -or (Get-FileHash $active).Hash -ne $initialTheme)) { throw 'Upgrade did not preserve configuration and the active theme.' }
if (!$Fresh) { Write-Host 'PASS: prior public v1.9.4 to candidate retained manager settings and active theme.' }
$manager = Join-Path $app 'payload\CodexSkinStudioManager.exe'
foreach ($file in @($manager,(Join-Path $engine 'runtime\node\node.exe'),(Join-Path $engine 'assets\renderer-inject.js'),(Join-Path $engine 'scripts\manager-command.ps1'))) {
  if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing installed file: $file" }
}
$startup = Join-Path ([Environment]::GetFolderPath('Startup')) 'Codex Skin Studio.lnk'
if ((Test-Path -LiteralPath $startup) -eq [bool]$Fresh) { throw 'Setup did not respect the startup task.' }
if (!$Fresh) {
  $startupLink = (New-Object -ComObject WScript.Shell).CreateShortcut($startup)
  $expectedArgs = '-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "' + (Join-Path $app 'setup-bootstrap.ps1') + '" -LaunchTray'
  if ($startupLink.Arguments -ine $expectedArgs -or $startupLink.TargetPath -ine "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe") { throw 'Invalid startup command.' }
}
if ((Get-Content (Join-Path $engine 'VERSION') -Raw).Trim() -cne $env:PRODUCT_VERSION -or
    (Get-Item $manager).VersionInfo.ProductVersion.Split('+')[0] -cne $env:PRODUCT_VERSION) { throw 'Installed version mismatch.' }
if (!$Fresh) {
  $deadline = [DateTime]::UtcNow.AddSeconds(45)
  do {
    Start-Sleep -Milliseconds 300
    $reopened = Get-Process CodexSkinStudioManager -ErrorAction SilentlyContinue |
      Where-Object { $_.Path -eq $manager -and $_.MainWindowTitle -eq 'Codex Skin Studio' } | Select-Object -First 1
  } until ($reopened -or [DateTime]::UtcNow -ge $deadline)
  if (!$reopened) { throw 'The in-app update did not reopen the new manager.' }
  Start-Sleep -Seconds 3
  if ((Invoke-SmokeProcess $manager @('--exit-for-uninstall', "$PID")) -eq 0) {
    throw 'Maintenance request accepted an unrelated process ID.'
  }
  $reopened.Refresh()
  if ($reopened.HasExited) { throw 'Maintenance request for an unrelated PID closed the manager.' }
  if ((Invoke-SmokeProcess $manager @('--exit-for-uninstall', "$($reopened.Id)")) -ne 0 -or
      !$reopened.WaitForExit(15000)) { throw 'Updated manager did not respond to maintenance request.' }
  Write-Host 'PASS: silent Studio update reopened the installed manager and accepted a graceful exit.'
} elseif (Get-Process CodexSkinStudioManager -ErrorAction SilentlyContinue | Where-Object Path -eq $manager) {
  throw 'An ordinary silent install unexpectedly reopened Studio.'
}
function Measure-StudioFiles {
  $owned = @(Get-ChildItem -LiteralPath $app,$state -File -Recurse)
  $nodes = @($owned | Where-Object Name -eq 'node.exe')
  $themeworkers = @($owned | Where-Object Name -eq 'DreamSkin.ThemeManager.exe')
  if ($nodes.Count -ne 1 -or $themeworkers.Count -ne 1 -or
      $nodes[0].FullName -ine (Join-Path $engine 'runtime/node/node.exe') -or
      $themeworkers[0].FullName -ine (Join-Path $engine 'assets/theme-manager/DreamSkin.ThemeManager.exe')) {
    throw "Expected a single Node and ThemeManager ($($nodes.Count) and $($themeworkers.Count) found)."
  }
  $bytes = ($owned | Measure-Object Length -Sum).Sum
  Write-Host ("STUDIO_FILES " + (@{ setupBytes=$setup.Length; installedBytes=$bytes; nodeBytes=$nodes[0].Length; themeManagerBytes=$themeworkers[0].Length; managerBytes=(Get-Item $manager).Length } | ConvertTo-Json -Compress))
}
Measure-StudioFiles
if ((Invoke-SmokeProcess $manager @('--check-update-installation')) -ne 0) { throw 'Studio cannot verify its own update target.' }
if ((Invoke-SmokeProcess $manager @('--self-test')) -ne 0) { throw 'Installed manager self-test failed.' }
Measure-Tray $manager 'shared-runtime'
$repairFile = Join-Path $engine 'assets/theme-preferences.mjs'
$expectedRepairHash = (Get-FileHash $repairFile).Hash
Remove-Item -LiteralPath $repairFile
if (-not (Test-Path -LiteralPath $desktopLink -PathType Leaf)) { throw 'No desktop shortcut was installed.' }
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($desktopLink)
if ($shortcut.WorkingDirectory -ne $app -or -not $shortcut.IconLocation.StartsWith($app + '\', [StringComparison]::OrdinalIgnoreCase)) {
  throw 'The desktop shortcut does not use the selected installation directory.'
}
Start-Process -FilePath $desktopLink
$deadline = [DateTime]::UtcNow.AddSeconds(60)
do {
  Start-Sleep -Milliseconds 250
  $studio = Get-Process -Name CodexSkinStudioManager -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $manager -and $_.MainWindowTitle -eq 'Codex Skin Studio' } | Select-Object -First 1
} until ($studio -or [DateTime]::UtcNow -ge $deadline)
if (-not $studio) { throw 'The desktop shortcut did not open the installed manager window.' }
if ((Get-FileHash $repairFile).Hash -ne $expectedRepairHash) { throw 'Shortcut failed to restore a missing engine asset.' }
Write-Host 'PASS: desktop shortcut repaired a missing lightweight file.'
Start-Sleep -Seconds 3
$studio.Refresh()
$counter=Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object IDProcess -eq $studio.Id | Select-Object -First 1
if ($counter) { Write-Host "STUDIO_VISIBLE_PRIVATE_WORKING_SET_BYTES $($counter.WorkingSetPrivate)" }
Measure-StudioFiles
$uninstaller = @(Get-ChildItem -LiteralPath $app -Filter 'unins*.exe')
if ($uninstaller.Count -ne 1) { throw 'Expected one Inno uninstaller.' }
if ((Invoke-SmokeProcess $uninstaller[0].FullName @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART')) -ne 0) { throw 'Uninstaller failed.' }
$studio.Refresh()
if (!$studio.HasExited) { throw 'Uninstall did not close its installed manager normally.' }
if ((Test-Path $startup) -or (Test-Path $manager) -or (Test-Path $engine) -or (Test-Path $desktopLink)) { throw 'Uninstaller left the installed manager or engine.' }
if (!$Fresh -and ((Get-FileHash $savedTheme).Hash -ne $initialTheme -or (Get-FileHash $archived.FullName).Hash -ne $imageHash)) { throw 'Uninstall changed saved theme or archived image.' }
if (!$Fresh) { Write-Host 'PASS: uninstall preserved saved theme and image.' }
Write-Host "PASS: installed, launched and uninstalled the packaged manager with Store host $($hostPackage.Version)."
