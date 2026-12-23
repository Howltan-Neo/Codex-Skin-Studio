<# Opt-in, with a single healthy Studio-managed Store window. Simulate only the
   previous version record. Never stop an app, write state, or launch a watcher.
   The registered package, process, profile, window and target must all be real. #>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][version]$PreviousVersion)
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts\common-windows.ps1')
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts\theme-windows.ps1')
Initialize-DreamSkinProcessTemp
$stateRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CodexSkinStudio'
$stateFile = Join-Path $stateRoot 'state.json'
$live = Read-DreamSkinState -Path $stateFile
$registered = Get-DreamSkinCodexInstall
if (!$live -or $live.watcherStopped -or (Test-DreamSkinPaused -StateRoot $stateRoot) -or
    $live.codexPackageFullName -cne $registered.PackageFullName -or
    $PreviousVersion.Revision -lt 0 -or $PreviousVersion -ge [version]$registered.Version) {
  throw 'Use a lower four-part version and an active Studio-managed Store window.'
}
$previous = $live.PSObject.Copy()
$previous.codexPackageFullName = $live.codexPackageFullName.Replace("_$($live.codexVersion)_", "_$($PreviousVersion)_")
$previous.codexPackageRoot = Join-Path (Split-Path $live.codexPackageRoot -Parent) $previous.codexPackageFullName
$previous.codexExe = Join-Path $previous.codexPackageRoot 'app\ChatGPT.exe'
$previous.codexVersion = "$PreviousVersion"
foreach ($key in 'managedCodexStartedAt', 'injectorStartedAt') {
  $previous.$key = ([DateTimeOffset]::Parse($live.$key)).UtcDateTime.AddMinutes(-20).ToString('o')
}
$previous.browserId = [guid]::NewGuid().ToString('D')
if (!(Test-DreamSkinSuccessorPackage $previous $registered)) { throw 'Version transition rejected.' }
$observed = Get-DreamSkinPrivateWindowHint $previous $registered $stateRoot
if (!$observed -or $observed.Id -ne $live.managedCodexPid) { throw 'No matching private window.' }
$script:accepted = 0
& {
  function Read-DreamSkinState { param($Path) return $previous }
  function Start-Process {
    param($FilePath, $WindowStyle, $ArgumentList, [switch]$PassThru)
    if (!$PassThru -or $ArgumentList -notmatch '-ReconnectFromBrowser' -or
        !$ArgumentList.Contains($previous.browserId) -or !$ArgumentList.Contains("$($observed.Id)") -or
        !$ArgumentList.Contains("$($observed.StartedTicks)") -or $ArgumentList -match '-Replace|-Restart|-OpenCodex') {
      throw 'Expected a reconnect-only worker.'
    }
    $verified = Get-DreamSkinReconnectIdentity $registered $previous $stateRoot $observed.Id $observed.StartedTicks $observed.Window
    if ($verified.TargetCount -lt 1 -or $verified.BrowserId -cne $live.browserId) { throw 'Target mismatch.' }
    $script:accepted++
    $child = [pscustomobject]@{ ExitCode=0 }
    $child | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { return $true }
    $child | Add-Member -MemberType ScriptMethod -Name Dispose -Value {}
    return $child
  }
  Invoke-DreamSkinUpdateReopen -State $previous -Root $stateRoot -Launcher 'fixture-start.ps1' -PrivateOnly
}
$after = Read-DreamSkinState -Path $stateFile
if ($script:accepted -ne 1 -or $after.browserId -cne $live.browserId -or
    $after.managedCodexStartedAt -cne $live.managedCodexStartedAt -or $after.injectorStartedAt -cne $live.injectorStartedAt) {
  throw 'Expected one reconnect decision and an unchanged live session.'
}
"PASS simulated $PreviousVersion to registered $($registered.Version): real window and page verified, worker intercepted."
