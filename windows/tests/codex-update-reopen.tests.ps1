[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Root)
$ErrorActionPreference = 'Stop'
. (Join-Path $Root 'scripts/common-windows.ps1')
. (Join-Path $Root 'scripts/theme-windows.ps1')

$family = 'OpenAI.Codex_2p2nqsd0c76g0'
$exe = 'C:\Program Files\WindowsApps\OpenAI.Codex_26.1209.2770.0_x64__2p2nqsd0c76g0\app\ChatGPT.exe'
$attempt = [guid]::NewGuid()
$command = '"' + $exe + '" --codex-update-attempt=' + $attempt.ToString('D')
$good = [pscustomobject]@{ ProcessId = 123; ExecutablePath = $exe; CommandLine = $command }
$child = [pscustomobject]@{ ProcessId = 124; ExecutablePath = $exe; CommandLine = "`"$exe`" --type=renderer" }
if (!(Get-DreamSkinUpdateRestartProcess -Processes @($good, $child) -AttemptId $attempt -Executable $exe)) {
  throw 'The exact updater process was not recognized.'
}
foreach ($bad in @(
    [pscustomobject]@{ ProcessId = 1; ExecutablePath = $exe; CommandLine = "$command --new-window" },
    [pscustomobject]@{ ProcessId = 2; ExecutablePath = 'C:\other.exe'; CommandLine = $command },
    [pscustomobject]@{ ProcessId = 3; ExecutablePath = $exe; CommandLine = "`"$exe`"" })) {
  if (Get-DreamSkinUpdateRestartProcess -Processes @($bad) -AttemptId $attempt -Executable $exe) {
    throw 'An unrelated process was accepted.'
  }
}
if (Get-DreamSkinUpdateRestartProcess -Processes @($good, $good) -AttemptId $attempt -Executable $exe) {
  throw 'An ambiguous updater process was accepted.'
}

$script:fixtureState = [pscustomobject]@{
  browserId = 'browser'; injectorStartedAt = 'injector'; managedCodexStartedAt = 'browser-start'
  managedCodexPid = 123; codexPackageFamilyName = $family; codexVersion = '26.1201.5006.0'
  profilePath = 'C:\fixture'
}
$script:fixtureCurrent = $script:fixtureState
$script:fixturePaused = $false
$script:fixtureCalls = 0
$script:fixtureLaunched = 0
function Test-DreamSkinPaused { param($StateRoot) return $script:fixturePaused }
function Read-DreamSkinState { param($Path) return $script:fixtureCurrent }
function Get-DreamSkinRegisteredCodexInstalls {
  return [pscustomobject]@{ PackageFamilyName = $family; Version = '26.1209.2770.0'; Executable = $exe }
}
function Get-DreamSkinCodexProcesses { param($Codex) return $script:fixtureProcesses }
function Start-Process { $script:fixtureLaunched++ }
function Get-Process { param($Id) return $script:fixtureTarget }
function Start-Sleep {
  $script:fixtureCalls++
  if ($script:fixtureExitAfterClose) { $script:fixtureProcesses = @() }
  if ($script:fixtureRealWait) {
    Microsoft.PowerShell.Utility\Start-Sleep -Milliseconds 2100
    return
  }
  if (!$script:fixturePermitSecondPass -or $script:fixtureCalls -ge 3) { $script:fixtureCurrent = $null }
}
function Assert-NoLaunch([string]$scenario) {
  $script:fixtureLaunched = 0
  $script:fixtureCalls = 0
  Invoke-DreamSkinUpdateReopen -State $script:fixtureState -Root 'C:\fixture' -AttemptId $attempt `
    -AcceptedAt ([DateTimeOffset]::UtcNow.AddSeconds(-20)) -Launcher 'C:\fixture\start.ps1'
  if ($script:fixtureLaunched) { throw "$scenario unexpectedly launched Codex." }
}
$script:fixturePaused = $true
Assert-NoLaunch 'Paused'
$script:fixturePaused = $false
$script:fixtureCurrent = [pscustomobject]@{ browserId = 'different' }
Assert-NoLaunch 'Replaced state'
$script:fixtureCurrent = $script:fixtureState
$script:fixtureProcesses = @([pscustomobject]@{ ProcessId = 999; ExecutablePath = $exe; CommandLine = "`"$exe`"" })
Assert-NoLaunch 'Unrelated window'
$script:fixtureCurrent = $script:fixtureState
$script:fixtureProcesses = @()
Assert-NoLaunch 'Transient empty process list'

$created = [DateTime]::UtcNow
$good | Add-Member -NotePropertyName CreationDate -NotePropertyValue $created
$script:fixtureTarget = [pscustomobject]@{
  StartTime = $created; SessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
  Path = $exe; MainWindowHandle = [IntPtr]::new(101); CloseCalls = 0; AllowClose = $true
}
$script:fixtureTarget | Add-Member -MemberType ScriptMethod -Name CloseMainWindow -Value {
  $this.CloseCalls++
  if ($this.AllowClose) { $this.MainWindowHandle = [IntPtr]::Zero }
  return $this.AllowClose
}
$script:fixtureTarget | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($timeout) return $false }
$script:fixtureTarget | Add-Member -MemberType ScriptMethod -Name Dispose -Value { }
$script:fixtureCurrent = $script:fixtureState
$script:fixtureProcesses = @($good)
$script:fixtureLaunched = 0; $script:fixtureCalls = 0; $script:fixturePermitSecondPass = $true
Invoke-DreamSkinUpdateReopen -State $script:fixtureState -Root 'C:\fixture' -AttemptId $attempt `
  -AcceptedAt ([DateTimeOffset]::UtcNow) -Launcher 'C:\fixture\start.ps1'
if ($script:fixtureTarget.CloseCalls -ne 1 -or $script:fixtureLaunched -ne 1) {
  throw 'A verified replacement that entered the tray was not relaunched exactly once.'
}
$script:fixtureCurrent = $script:fixtureState
$script:fixtureTarget.MainWindowHandle = [IntPtr]::new(101)
$script:fixtureTarget.CloseCalls = 0
$script:fixtureProcesses = @($good)
$script:fixtureLaunched = 0; $script:fixtureCalls = 0; $script:fixtureExitAfterClose = $true
Invoke-DreamSkinUpdateReopen -State $script:fixtureState -Root 'C:\fixture' -AttemptId $attempt `
  -AcceptedAt ([DateTimeOffset]::UtcNow.AddSeconds(-20)) -Launcher 'C:\fixture\start.ps1'
$script:fixtureExitAfterClose = $false
if ($script:fixtureTarget.CloseCalls -ne 1 -or $script:fixtureLaunched -ne 1) {
  throw 'A verified replacement that exited was not relaunched exactly once.'
}
$script:fixtureCurrent = $script:fixtureState
$script:fixtureProcesses = @($good)
$script:fixtureTarget.MainWindowHandle = [IntPtr]::Zero
$script:fixtureTarget.CloseCalls = 0
$script:fixtureLaunched = 0; $script:fixtureCalls = 0; $script:fixtureRealWait = $true
Invoke-DreamSkinUpdateReopen -State $script:fixtureState -Root 'C:\fixture' -AttemptId $attempt `
  -AcceptedAt ([DateTimeOffset]::UtcNow.AddSeconds(-20)) -Launcher 'C:\fixture\start.ps1'
$script:fixtureRealWait = $false
if ($script:fixtureCalls -lt 4 -or $script:fixtureLaunched -ne 1 -or $script:fixtureTarget.CloseCalls) {
  throw 'A persistent tray-only replacement did not wait before relaunching.'
}
$script:fixtureCurrent = $script:fixtureState
$script:fixtureTarget.MainWindowHandle = [IntPtr]::new(101)
$script:fixtureTarget.AllowClose = $false
$script:fixtureTarget.CloseCalls = 0
Assert-NoLaunch 'Application veto'
if ($script:fixtureTarget.CloseCalls -ne 1) { throw 'The application veto was not observed.' }
$script:fixtureCurrent = $script:fixtureState
$script:fixtureTarget.AllowClose = $true
$script:fixtureTarget.CloseCalls = 0
$good.CreationDate = $created.AddSeconds(-2)
Assert-NoLaunch 'PID creation time mismatch'
if ($script:fixtureTarget.CloseCalls) { throw 'A process with mismatched creation time was touched.' }
# New Store builds may omit --codex-update-attempt. Preserve such a window,
# and allow only a separate open tied to an actual, recent signed-package upgrade.
$plain = [pscustomobject]@{ ProcessId = 744; ExecutablePath = $exe; CommandLine = ('"' + $exe + '"'); CreationDate = $created }
$script:fixtureProcesses = @($plain, $child)
$script:fixtureTarget.CloseCalls = 0
$script:fixtureTarget.AllowClose = $true
function Check-Handoff([string]$Label, [object]$Handoff, [int]$Count) {
  $script:fixtureLaunched = 0; $script:fixtureCurrent = $script:fixtureState; $script:fixtureCalls = 0
  Invoke-DreamSkinUpdateReopen -State $script:fixtureState -Root 'C:\fixture' -AttemptId $attempt `
    -AcceptedAt ([DateTimeOffset]$created).AddSeconds(-60) -HandoffAt $Handoff -ObserveOnly -Launcher 'C:\fixture\start.ps1'
  if ($script:fixtureLaunched -ne $Count -or $script:fixtureTarget.CloseCalls) { throw "$Label did not preserve the unmarked window." }
}
$done = ([DateTimeOffset]$created).AddSeconds(-3)
$good.CreationDate = $created
$script:fixtureProcesses = @($good, $child)
Check-Handoff 'Matching updater after watcher exit' $done 1
$good.CommandLine = $command.Replace("$attempt", [guid]::NewGuid().ToString())
Check-Handoff 'Another updater attempt' $done 0
$good.CommandLine = $command
$script:fixtureProcesses = @($plain, $child)
Check-Handoff 'Fresh default profile' $done 1
Check-Handoff 'Missing handoff' $null 0
Check-Handoff 'Expired handoff' $done.AddMinutes(-10) 0
Check-Handoff 'Older window' ([DateTimeOffset]$created).AddSeconds(3) 0
$plain.CommandLine += ' codex://threads/00000000-0000-4000-8000-000000000001'
Check-Handoff 'Unrelated forwarded URL' $done 0
$plain.CommandLine = '"' + $exe + '"'
$plain.CreationDate = $created.AddSeconds(-3)
Check-Handoff 'Process identity changed' $done 0
$plain.CreationDate = $created
$script:fixturePaused = $true
Check-Handoff 'User paused' $done 0
$script:fixturePaused = $false
$script:fixtureProcesses = @($plain, $plain)
Check-Handoff 'Ambiguous clients' $done 0
Remove-Item function:Get-Process

if ([Environment]::UserInteractive -and $env:SESSIONNAME -ne 'Services') {
  $scratch = Join-Path ([IO.Path]::GetTempPath()) ('skinstudio-close-' + [guid]::NewGuid().ToString('N'))
  [IO.Directory]::CreateDirectory($scratch) | Out-Null
  try {
  $script = Join-Path $scratch 'close-window-child.ps1'
  @'
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.Text = 'Skin Studio isolated close test'
$form.StartPosition = 'Manual'
$form.Location = New-Object System.Drawing.Point(0, 0)
$form.Size = New-Object System.Drawing.Size(120, 80)
$form.Show()
Add-Type -Namespace SkinStudioFixture -Name Window -MemberDefinition '[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr handle, int command);'
[void][SkinStudioFixture.Window]::ShowWindow($form.Handle, 5)
[System.Windows.Forms.Application]::Run($form)
'@ | Set-Content -LiteralPath $script -Encoding UTF8
  $powershell = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
  $errorPath = Join-Path $scratch 'close-window-error.txt'
  $p = Microsoft.PowerShell.Management\Start-Process -FilePath $powershell -WindowStyle Hidden -PassThru `
    -RedirectStandardError $errorPath -ArgumentList @('-NoProfile', '-STA', '-File', "`"$script`"")
  $other = Microsoft.PowerShell.Management\Start-Process -FilePath $powershell -WindowStyle Hidden -PassThru `
    -ArgumentList @('-NoProfile', '-STA', '-File', "`"$script`"")
  try {
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
      Microsoft.PowerShell.Utility\Start-Sleep -Milliseconds 200
      $p.Refresh()
    } while ($p.MainWindowHandle -eq [IntPtr]::Zero -and !$p.HasExited -and [DateTime]::UtcNow -lt $deadline)
    if ($p.MainWindowHandle -eq [IntPtr]::Zero) {
      throw "Isolated test window did not open. $(Get-Content -LiteralPath $errorPath -Raw)"
    }
    if (!$p.CloseMainWindow() -or !$p.WaitForExit(5000)) { throw 'Isolated test window did not close normally.' }
    $other.Refresh()
    if ($other.HasExited) { throw 'The unrelated isolated process also exited.' }
  } finally {
    if (!$p.HasExited) { $p.Kill(); [void]$p.WaitForExit(5000) }
    $p.Dispose()
    $other.Refresh()
    if (!$other.HasExited) {
      if ($other.MainWindowHandle -ne [IntPtr]::Zero) { [void]$other.CloseMainWindow(); [void]$other.WaitForExit(5000) }
      if (!$other.HasExited) { $other.Kill(); [void]$other.WaitForExit(5000) }
    }
    $other.Dispose()
  }
  } finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction Stop
  }
}
'PASS updater restart identity, paused/replaced/unrelated/empty checks and isolated normal window close'
