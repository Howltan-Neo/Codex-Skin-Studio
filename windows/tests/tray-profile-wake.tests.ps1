$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/common-windows.ps1')
. (Join-Path $root 'scripts/theme-windows.ps1')

# Verify profile dispatch without creating a real client or touching its data.
$base = Join-Path $env:TEMP ('studio-profile-' + [guid]::NewGuid().ToString('N'))
$profile = Join-Path $base 'cdp-profile'
$exe = Join-Path $base 'Store App/ChatGPT.exe'
$aliasPath = 'C:\StudioFixture\chatgpt-desktop.exe'
$born = [DateTime]::UtcNow
$client = [pscustomobject]@{ Id=77; SessionId=1; Path=$exe; StartTime=$born; HasExited=$false; MainWindowHandle=[IntPtr]::Zero }
$client | Add-Member ScriptMethod Refresh {}
$state = @{ managedCodexPid=77; managedCodexStartedAt=$born.ToString('o'); profilePath=$profile; port=9335; codexPackageFullName='test' }
$codex = @{ Executable=$exe; PackageFullName='test'; RegisteredPackageVerified=$true }
$signals = [pscustomobject]@{ Valid=$true }
$signals | Add-Member ScriptMethod CanRestoreTray { param($plainId) return $this.Valid -and $plainId -eq 45 }
$control = @{ Calls=0; Current=$true }
function Get-DreamSkinToastProcessRecord {
  param($ProcessId,$ImageName)
  if ($ProcessId -ne 77 -or $ImageName -ne 'ChatGPT.exe') { throw 'Unexpected client' }
  @{ ExecutablePath=$exe; SessionId=1; CommandLine=$control.Line }
}
function Get-DreamSkinVerifiedExecutionAlias { param($Codex) return 'C:\StudioFixture\chatgpt-desktop.exe' }
function Test-DreamSkinUpdateSessionCurrent { return $control.Current }
function Start-DreamSkinCodexDirect {
  param($Codex,$Arguments)
  $control.Calls++
  $control.Args=$Arguments
}
[void][IO.Directory]::CreateDirectory($profile)
try {
  foreach ($case in 'normal','alias','visible','expired','wrong-profile','paused','reused','debug-override','unknown') {
    $control.Calls=0
    $control.Current=$case -ne 'paused'
    $signals.Valid=$case -ne 'expired'
    $client.MainWindowHandle=if ($case -eq 'visible') { [IntPtr]1 } else { [IntPtr]::Zero }
    $client.StartTime=if ($case -eq 'reused') { $born.AddSeconds(1) } else { $born }
    $image=if ($case -eq 'alias') { $aliasPath } elseif ($case -eq 'unknown') { 'other.exe' } else { $exe }
    $path=if ($case -eq 'wrong-profile') { $profile+'.wrong' } else { $profile }
    $control.Line='"'+$image+'" '+(ConvertTo-DreamSkinArgumentLine @(
      '--remote-debugging-address=127.0.0.1','--remote-debugging-port=9335',"--user-data-dir=$path"))
    if ($case -eq 'debug-override') { $control.Line+=' --remote-debugging-port=9336' }
    Invoke-DreamSkinHiddenProfileWake $client $state $base $codex $signals 45
    if ($control.Calls -ne [int]($case -in 'normal','alias')) { throw "Unexpected profile wake for $case" }
    if ($control.Calls -and ($control.Args.Count -ne 1 -or $control.Args[0] -cne "--user-data-dir=$profile")) {
      throw "Unexpected profile arguments for $case"
    }
  }
  'PASS hidden private client, verified alias, visible, expired, wrong profile, paused, reused PID and unexpected switches'
} finally {
  [IO.Directory]::Delete($profile,$false)
  [IO.Directory]::Delete($base,$false)
}
