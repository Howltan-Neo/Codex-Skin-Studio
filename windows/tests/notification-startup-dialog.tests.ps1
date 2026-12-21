# Run under Windows PowerShell, matching the installed taskbar watcher.
# Only the disposable fixture PID and its own native TaskDialog are targeted.
param([string]$Pwsh = 'pwsh.exe')
$ErrorActionPreference = 'Stop'
$common = Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts/common-windows.ps1'
. $common
$source = [IO.File]::ReadAllText($common)
$head = $source.IndexOf('  public static class TaskbarWindow')
$first = $source.LastIndexOf('using System;', $head)
$last = $source.IndexOf("'@", $head)
$compiler = Get-DreamSkinTaskbarCompilerOptions
Add-Type @compiler -TypeDefinition $source.Substring($first, $last - $first)
$fixture = @'
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
[Windows.Forms.Application]::EnableVisualStyles()
$page = [Windows.Forms.TaskDialogPage]::new()
$page.Caption = 'ChatGPT'
$page.Heading = 'ChatGPT failed to start.'
$page.Text = 'RPC session was shut down by disposing the main stub'
$exit = [Windows.Forms.TaskDialogButton]::new('Quit')
$page.Buttons.Add([Windows.Forms.TaskDialogButton]::new('Check for Updates'))
$page.Buttons.Add($exit)
$page.AllowCancel = $true
$timer = [Windows.Forms.Timer]::new()
$timer.Interval = 5000
$timer.Add_Tick({ $timer.Stop(); $page.BoundDialog.Close() })
$timer.Start()
# Consume STARTF_USESHOWWINDOW from the hidden console, then show only the
# test dialog without activation. The fixture must emit a real SHOW event.
Add-Type -Namespace Demo -Name Native -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr w,int n);'
$ready = [Windows.Forms.Timer]::new()
$ready.Interval = 100
$ready.Add_Tick({ $ready.Stop(); [void][Demo.Native]::ShowWindow($page.BoundDialog.Handle,4) })
$ready.Start()
if ([Windows.Forms.TaskDialog]::ShowDialog($page) -eq $exit) { exit 27 }
exit 29
'@
$browser = [Diagnostics.Process]::GetCurrentProcess()
function Test-DreamSkinToastEndpoint { return $true }
function Test-DreamSkinUpdateSessionCurrent { return $true }
function Test-DreamSkinPaused { return $false }
foreach ($case in 'exact','other-error') {
  $text = $fixture
  if ($case -eq 'other-error') { $text = $text.Replace('disposing the main stub','another reason') }
  $child = Start-Process -FilePath $Pwsh -ArgumentList @('-NoProfile','-NonInteractive','-EncodedCommand',[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($text))) -WindowStyle Hidden -PassThru
  $signals = [CodexDreamSkin.TaskbarWindow+NotificationSignals]::new([uint32]$browser.Id,'')
  try {
    $signals.WatchToast([uint32]$child.Id)
    $stamp = [DateTimeOffset]$child.StartTime
    $cursor = @{ToastProcess=$child; Signals=$signals; Started=$stamp.AddSeconds(-20); LastClick=$stamp; ToastInvocation=@{Id=$child.Id;Born=$stamp.UtcTicks}}
    $owner = @{Id=999;HasExited=$false}
    $state = @{managedCodexPid=$browser.Id;injectorPid=$owner.Id}
    $codex = @{Executable=$child.Path}
    $params = @($cursor,$child,$browser,$owner,$state,$codex)
    if (!(Test-DreamSkinToastFailurePair @params -Now $stamp)) { throw 'Valid pair rejected' }
    $cursor.LastClick = $stamp.AddSeconds(-5)
    if (Test-DreamSkinToastFailurePair @params -Now $stamp) { throw 'Stale click accepted' }
    $cursor.LastClick = $stamp
    $cursor.ToastInvocation.Born++
    if (Test-DreamSkinToastFailurePair @params -Now $stamp) { throw 'Reused PID accepted' }
    $cursor.ToastInvocation.Born--
    $cursor.Attempt = 'updating'
    if (Test-DreamSkinToastFailurePair @params -Now $stamp) { throw 'Update accepted' }
    $cursor.Attempt = $null
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    while (!$signals.HasStartupDialog -and !$child.HasExited -and [DateTime]::UtcNow -lt $deadline) { $signals.Wait(40) }
    if (!$signals.HasStartupDialog) { throw 'Fixture did not raise a native dialog' }
    Resolve-DreamSkinToastFailure $cursor $browser $owner $state $PSScriptRoot $codex
    if (!$child.WaitForExit(9000)) { throw 'Fixture timeout' }
    if ($child.ExitCode -ne $(if ($case -eq 'exact') {27} else {29})) { throw "Unexpected result for $case ($($child.ExitCode))" }
    Write-Host "PASS notification fixture $case, generation, stale receipt and update guards"
  } finally {
    $signals.Dispose()
    [void]$child.WaitForExit(8500)
    $child.Dispose()
  }
}
