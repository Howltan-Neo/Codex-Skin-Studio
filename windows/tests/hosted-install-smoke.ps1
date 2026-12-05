[CmdletBinding()]
param([Parameter(Mandatory)][string]$SetupPath)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
  throw 'Run this installation smoke test only on a disposable GitHub-hosted Windows runner.'
}
$setup = Get-Item -LiteralPath $SetupPath
$app = Join-Path $env:RUNNER_TEMP 'Studio custom install\Codex Skin Studio'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Codex Skin Studio.lnk'
$engine = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio\engine'
if ((Test-Path $app) -or (Test-Path $engine) -or (Test-Path $desktopLink)) { throw 'An installation already exists on the runner.' }

function Invoke-SmokeProcess([string]$File, [string[]]$Arguments) {
  $process = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru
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

$installResult = Invoke-SmokeProcess $setup.FullName @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=`"$app`"","/LOG=`"$env:RUNNER_TEMP\studio-install.log`"")
if (-not $hostPackage) {
  if ($installResult -eq 0 -or (Test-Path $app)) { throw 'Setup unexpectedly installed without the official desktop client.' }
  throw "Setup returned $installResult on a clean runner without the required Microsoft Store client. Positive install, launch and uninstall remain unverified."
}
if ($installResult -ne 0) { throw "Setup failed with exit code $installResult (host $($hostPackage.Version))." }
$manager = Join-Path $app 'payload\CodexSkinStudioManager.exe'
foreach ($file in @($manager,(Join-Path $engine 'runtime\node\node.exe'),(Join-Path $engine 'assets\renderer-inject.js'),(Join-Path $engine 'scripts\manager-command.ps1'))) {
  if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing installed file: $file" }
}
if ((Invoke-SmokeProcess $manager @('--self-test')) -ne 0) { throw 'Installed manager self-test failed.' }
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
Stop-Process -Id $studio.Id
$studio.WaitForExit(10000) | Out-Null
$uninstaller = @(Get-ChildItem -LiteralPath $app -Filter 'unins*.exe')
if ($uninstaller.Count -ne 1) { throw 'Expected one Inno uninstaller.' }
if ((Invoke-SmokeProcess $uninstaller[0].FullName @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART')) -ne 0) { throw 'Uninstaller failed.' }
if ((Test-Path $manager) -or (Test-Path $engine) -or (Test-Path $desktopLink)) { throw 'Uninstaller left the installed manager or engine.' }
Write-Host "PASS: installed, launched and uninstalled the packaged manager with Store host $($hostPackage.Version)."
