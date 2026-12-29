[CmdletBinding()]
param([Parameter(Mandatory)][string]$SetupPath, [switch]$Fresh)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
  throw 'Run this installation smoke test only on a disposable GitHub-hosted Windows runner.'
}
$setup = Get-Item -LiteralPath $SetupPath
$app = Join-Path $env:RUNNER_TEMP 'Studio custom install\Codex Skin Studio'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Codex Skin Studio.lnk'
$codexLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Codex - 带壁纸启动.lnk'
$engine = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio\engine'
if ((Test-Path $app) -or (Test-Path $engine) -or (Test-Path $desktopLink) -or (Test-Path $codexLink)) { throw 'An installation already exists on the runner.' }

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
  [xml]$manifest = Get-Content -LiteralPath (Join-Path $hostPackage.InstallLocation 'AppxManifest.xml') -Raw -Encoding utf8
  $entries = @($manifest.Package.Applications.Application | Where-Object {
    "$($_.Executable)".Replace('/', '\') -ieq 'app\ChatGPT.exe'
  })
  $baseline = 'public v2.0.1'
  if ($entries.Count -eq 2) {
    # v2.3.6 predates Skydive. Backport only the validated desktop selector
    # to a disposable build, leaving the installer under test untouched.
    $desktop = @($entries | Where-Object { $_.Id -ceq 'App' -and !$_.Parameters })
    $aux = @($entries | Where-Object { $_.Id -ceq 'Skydive' -and $_.Parameters -ceq '--open-skydive' })
    if ($desktop.Count -ne 1 -or $aux.Count -ne 1) { throw 'Unknown Store entry pair.' }
    $baseline = 'v2.3.6 with App/Skydive selection backport'
    $legacy = Join-Path $env:GITHUB_WORKSPACE 'legacy'
    if ((git -C $legacy rev-parse HEAD) -cne 'e8700c14bc8a4adc27000bfe2b60a7e8f745dec5') { throw 'Unexpected fixture revision.' }
    $common = Join-Path $legacy 'windows/scripts/common-windows.ps1'
    $source = [IO.File]::ReadAllText($common)
    $guard = '    if ($applications.Count -ne 1) { return $null }'
    if ($source.Split([string[]]@($guard), [StringSplitOptions]::None).Count -ne 2) { throw 'Legacy selector changed.' }
    $selector = @'
    if ($applications.Count -eq 2) {
      $auxiliary = @($applications | Where-Object { $_.Id -ceq 'Skydive' })
      if ($auxiliary.Count -ne 1 -or $auxiliary[0].Parameters -cne '--open-skydive') { return $null }
      $applications = @($applications | Where-Object { $_.Id -ceq 'App' })
    }
    if ($applications.Count -ne 1 -or $applications[0].Id -cne 'App') { return $null }
    if ($applications[0].PSObject.Properties['Parameters'] -and $applications[0].Parameters) { return $null }
'@
    [IO.File]::WriteAllText($common, $source.Replace($guard, $selector), [Text.UTF8Encoding]::new($true))
    $out = Join-Path $env:RUNNER_TEMP 'legacy-setup'
    Push-Location $legacy
    try {
      node tools/build-theme-manager.mjs
      if ($LASTEXITCODE) { throw 'Legacy theme manager build failed.' }
      ./windows/installer/build-release.ps1 -OutputDirectory $out
    } finally { Pop-Location }
    $previous = Join-Path $out 'CodexSkinStudio-Setup-v2.3.6.exe'
  } else {
    $previous = Join-Path $env:RUNNER_TEMP 'previous-studio-setup.exe'
    Invoke-WebRequest -Uri 'https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.1/CodexSkinStudio-Setup-v2.0.1.exe' -OutFile $previous
    if ((Get-FileHash $previous).Hash -ne '389b06d5234b126daf98585ccfeebc38072a50db1fafa4c57a9724f30a32fef1') { throw 'Prior release checksum mismatch.' }
  }
  Write-Host "Upgrade baseline: $baseline (host $($hostPackage.Version))"
  if ((Invoke-SmokeProcess $previous @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=`"$app`"")) -ne 0) { throw "Failed to install $baseline." }
  $state = Split-Path $engine -Parent
  Measure-Tray (Join-Path $app 'payload/CodexSkinStudioManager.exe') $baseline
  $settings = Join-Path $state 'manager-settings.json'
  # Seeing the previous read-only hint must not hide the new opt-in.
  [IO.File]::WriteAllText("$settings.launch-guide-seen", '')
  $fixtureDir = Join-Path $env:RUNNER_TEMP 'upgrade-wallpapers'
  [void][IO.Directory]::CreateDirectory($fixtureDir)
  @{ LibraryPath = $fixtureDir; InterfaceTheme = 2; PreviewWidth = 371; CompactNavigation = $true } |
    ConvertTo-Json | Set-Content $settings -Encoding utf8
  $active = Join-Path $state 'active-theme/theme.json'
  $theme = Get-Content $active -Raw | ConvertFrom-Json
  $theme.id = 'upgrade-fixture'
  $theme.name = 'Upgrade fixture'
  $identity = 'a' * 64
  $frame = @{ mode = 'cover'; zoom = 1.45; x = 0.25; y = 0.6 }
  $theme | Add-Member -NotePropertyName wallpaperFramingIdentity -NotePropertyValue $identity -Force
  $theme | Add-Member -NotePropertyName wallpaperFraming -NotePropertyValue $frame -Force
  $theme | ConvertTo-Json -Depth 75 | Set-Content $active -Encoding utf8
  $saved = Join-Path $state 'themes/upgrade-fixture'
  Copy-Item (Split-Path $active -Parent) $saved -Recurse
  $savedTheme = Join-Path $saved 'theme.json'
  $archived = Get-ChildItem (Join-Path $state 'images') -File | Select-Object -First 1
  $oldNode = Join-Path $state 'manager-runtime/2.0.1/node/node.exe'
  [void][IO.Directory]::CreateDirectory((Split-Path $oldNode -Parent))
  Copy-Item (Join-Path $engine 'runtime/node/node.exe') $oldNode -Force
  if (!$archived) { throw 'Expected installed image.' }
  $imageHash = (Get-FileHash $archived.FullName).Hash
  $initialTheme = (Get-FileHash $active).Hash
  $initialSettings = (Get-FileHash $settings).Hash
  $personalization = @{
    'theme-preferences.json' = @{ schemaVersion = 1; themes = @{ 'upgrade-fixture' = @{ transparency = 41 } } }
    'studio-appearance.json' = @{
      version = 1; scenePerformance = 4; sceneFps = 45; sceneResolution = 1440
      glass = @{ enabled = $true; blur = 13; gloss = 71; sidebar = $false; titlebar = $true }
    }
    "wallpaper-appearance/$identity.json" = @{ version = 1; settings = @{ 'set-transparency' = 37; 'glass-blur' = 9 } }
    "wallpaper-framing/$identity.json" = $frame
    "scene-widgets/$identity.json" = @{ clock = $false; audio = $true }
  }
  $retained = @{ $savedTheme = (Get-FileHash $savedTheme).Hash }
  foreach ($entry in $personalization.GetEnumerator()) {
    $file = Join-Path $state $entry.Key
    [void][IO.Directory]::CreateDirectory((Split-Path $file -Parent))
    [IO.File]::WriteAllText($file, ($entry.Value | ConvertTo-Json -Depth 8 -Compress), [Text.UTF8Encoding]::new($false))
    $retained[$file] = (Get-FileHash $file).Hash
  }
}
$rule = 'Studio offline setup ' + [Guid]::NewGuid().ToString('N')
# Only the test guest and the two setup entrypoints are affected. The runner
# keeps its connection and the Store host has already been installed.
$programs = @($setup.FullName, "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe")
try {
  foreach ($program in $programs) {
    New-NetFirewallRule -DisplayName $rule -Direction Outbound -Action Block -Program $program | Out-Null
  }
  $task = if ($Fresh) { '!startup,desktopcodex' } else { 'startup' }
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
# Check this run's extraction directory only, while the updated app is still running.
$setupLog = Get-Content -LiteralPath (Join-Path $env:RUNNER_TEMP 'studio-install.log') -Raw
$extraction = [regex]::Matches($setupLog, '(?m)Studio extraction directory: ([^\r\n]+)\r?$')
if ($extraction.Count -ne 1) { throw 'Expected exactly one extraction path in the Studio setup log.' }
$extractedPath = $extraction[0].Groups[1].Value
if (![IO.Path]::IsPathFullyQualified($extractedPath) -or [IO.Path]::GetFileName($extractedPath) -notmatch '^is-[a-z0-9]+\.tmp$') {
  throw 'Unexpected setup extraction path.'
}
# Setup may return before short-lived file handles have closed.
$wait = [Diagnostics.Stopwatch]::StartNew()
while ((Test-Path -LiteralPath $extractedPath) -and $wait.Elapsed.TotalSeconds -lt 15) {
  Start-Sleep -Milliseconds 250
}
if (Test-Path -LiteralPath $extractedPath) {
  $remaining = @(Get-ChildItem -Force -LiteralPath $extractedPath).Count
  throw "Setup extraction directory still present after 15 seconds ($remaining entries)."
}
if (!$Fresh -and ((Get-FileHash $settings).Hash -ne $initialSettings -or (Get-FileHash $active).Hash -ne $initialTheme)) { throw 'Upgrade did not preserve configuration and the active theme.' }
if (!$Fresh) {
  foreach ($entry in $retained.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath $entry.Key).Hash -cne $entry.Value) { throw 'Upgrade changed saved personalization.' }
  }
  Write-Host "PASS: $baseline to candidate retained manager, themes, glass, framing, wallpaper overrides and widgets."
}
$manager = Join-Path $app 'payload\CodexSkinStudioManager.exe'
if ((Test-Path -LiteralPath $codexLink -PathType Leaf) -ne [bool]$Fresh) {
  throw 'Setup did not respect the optional desktop Codex shortcut or added it during a silent upgrade.'
}
function Get-StudioShellLink([string]$Path) {
  $shell = New-Object -ComObject Shell.Application
  $folder = $item = $link = $null
  try {
    $folder = $shell.NameSpace([IO.Path]::GetDirectoryName($Path))
    $item = $folder.ParseName([IO.Path]::GetFileName($Path))
    if (!$item -or !$item.IsLink) { throw 'Expected an installed Shell shortcut.' }
    $link = $item.GetLink
    $icon = ''
    [void]$link.GetIconLocation([ref]$icon)
    return [pscustomobject]@{
      Path = $link.Path; WorkingDirectory = $link.WorkingDirectory; Arguments = $link.Arguments; IconPath = $icon
    }
  } finally {
    foreach ($obj in @($link, $item, $folder, $shell)) {
      if ($null -ne $obj) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj) }
    }
  }
}
if ($Fresh) {
  $codexShortcut = Get-StudioShellLink $codexLink
  $targetOk = $codexShortcut.Path -ieq $manager
  $argsOk = $codexShortcut.Arguments -ceq '--open-codex'
  $dirOk = $codexShortcut.WorkingDirectory -ieq $app
  if (!$targetOk -or !$argsOk -or !$dirOk) {
    throw "Wrong desktop shortcut: target=$targetOk, workingDirectory=$dirOk, arguments=$argsOk"
  }
}
foreach ($file in @($manager,(Join-Path $engine 'runtime\node\node.exe'),(Join-Path $engine 'assets\renderer-inject.js'),(Join-Path $engine 'scripts\manager-command.ps1'))) {
  if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing installed file: $file" }
}
$startup = Join-Path ([Environment]::GetFolderPath('Startup')) 'Codex Skin Studio.lnk'
if ((Test-Path -LiteralPath $startup) -eq [bool]$Fresh) { throw 'Setup did not respect the startup task.' }
if (!$Fresh) {
  $startupLink = Get-StudioShellLink $startup
  if ($startupLink.Arguments -cne '--minimized --windows-login' -or $startupLink.Path -ine $manager) {
    throw 'Startup must launch the GUI manager directly without a console.'
  }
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
  if (!(Test-Path -LiteralPath "$settings.launch-shortcut-guide-v1-seen" -PathType Leaf) -or
      (Test-Path -LiteralPath $codexLink) -or (Get-FileHash -LiteralPath $settings).Hash -ne $initialSettings) {
    throw 'The updated manager must show the shortcut guide without creating a link or rewriting settings.'
  }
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
if (!$Fresh) {
  # Exercise the actual Shell link without supplying a hidden window override.
  $loginInfo = [Diagnostics.ProcessStartInfo]::new($startup)
  $loginInfo.UseShellExecute = $true
  $loginProcess = [Diagnostics.Process]::Start($loginInfo)
  if (!$loginProcess) { throw 'Startup link failed to launch Studio.' }
  try {
    $deadline = [DateTime]::UtcNow.AddSeconds(40)
    do {
      $loginProcess.Refresh()
      if ($loginProcess.HasExited -or $loginProcess.MainWindowHandle -ne 0) {
        throw 'Login exited early or showed a Studio window.'
      }
      $ready = (Invoke-SmokeProcess $manager @('--exit-for-uninstall', "$($loginProcess.Id)")) -eq 0
    } until ($ready -or [DateTime]::UtcNow -ge $deadline)
    if (!$ready -or !$loginProcess.WaitForExit(15000)) { throw 'Login did not reach the tray.' }
    Write-Host 'PASS: native Startup shortcut reached the tray and accepted a graceful exit.'
  } finally { $loginProcess.Dispose() }
}
$repairFile = Join-Path $engine 'assets/theme-preferences.mjs'
$expectedRepairHash = (Get-FileHash $repairFile).Hash
Remove-Item -LiteralPath $repairFile
if (-not (Test-Path -LiteralPath $desktopLink -PathType Leaf)) { throw 'No desktop shortcut was installed.' }
$shortcut = Get-StudioShellLink $desktopLink
if ($shortcut.WorkingDirectory -ne $app -or -not $shortcut.IconPath.StartsWith($app + '\', [StringComparison]::OrdinalIgnoreCase)) {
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
$uninstallLog = Join-Path $env:RUNNER_TEMP 'studio-uninstall.log'
if ((Invoke-SmokeProcess $uninstaller[0].FullName @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/LOG="' + $uninstallLog + '"'))) -ne 0) { throw 'Uninstaller failed.' }
$studio.Refresh()
if (!$studio.HasExited) { throw 'Uninstall did not close its installed manager normally.' }
$remnants = @{
  Startup = $startup; Manager = $manager; Engine = $engine; StudioDesktop = $desktopLink; CodexDesktop = $codexLink
}
$left = @($remnants.Keys | Where-Object { Test-Path -LiteralPath $remnants[$_] })
if ($left.Count) {
  if (Test-Path -LiteralPath $uninstallLog) {
    Select-String -LiteralPath $uninstallLog -Pattern 'Studio shortcut: [a-z ;.]+$' |
      ForEach-Object { Write-Host $_.Matches[0].Value }
  }
  throw "Uninstall left these items: $($left -join ', ')"
}
if (!$Fresh -and ((Get-FileHash $savedTheme).Hash -ne $initialTheme -or (Get-FileHash $archived.FullName).Hash -ne $imageHash)) { throw 'Uninstall changed saved theme or archived image.' }
if (!$Fresh) { Write-Host 'PASS: uninstall preserved saved theme and image.' }
Write-Host "PASS: installed, launched and uninstalled the packaged manager with Store host $($hostPackage.Version)."
