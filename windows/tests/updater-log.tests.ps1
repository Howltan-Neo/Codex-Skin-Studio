[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Root)
$ErrorActionPreference = 'Stop'
. (Join-Path $Root 'scripts/common-windows.ps1')
. (Join-Path $Root 'scripts/theme-windows.ps1')
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('skinstudio-updater-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($scratch) | Out-Null
try {
  $directory = Join-Path $scratch (Get-Date -Format 'yyyy/MM/dd')
  New-Item -ItemType Directory -Path $directory -Force | Out-Null
  $log = Join-Path $directory 'codex-desktop-test-9999-t0-i1-000000-0.log'
  $family = 'OpenAI.Codex_2p2nqsd0c76g0'
  $version = '26.1201.5006.0'
  function Make-Line([string]$id, [DateTimeOffset]$time, [string]$trigger = 'user') {
    return "$($time.ToString('o')) info [windows-updater] Windows update attempt acceptedAtMs=$($time.ToUnixTimeMilliseconds()) attemptId=$id clickedAtMs=1 family=$family from=$version handoffAtMs=undefined outcome=accepted preparation=windows source=store sourceBuildNumber=1 target=null trigger=$trigger`n"
  }
  $old = [guid]::NewGuid().ToString()
  [IO.File]::WriteAllText($log, (Make-Line $old ([DateTimeOffset]::UtcNow)))
  $cursor = New-DreamSkinUpdaterLogCursor -LogRoot $scratch -ProcessId 9999 -Family $family -Version $version
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Existing update was replayed.' }
  $new = [guid]::NewGuid().ToString()
  $line = Make-Line $new ([DateTimeOffset]::UtcNow)
  [IO.File]::AppendAllText($log, $line.Substring(0, 75))
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Incomplete line was accepted.' }
  [IO.File]::AppendAllText($log, $line.Substring(75))
  if ((Read-DreamSkinUpdaterLog -Cursor $cursor) -ne $new) { throw 'Accepted user update was missed.' }
  $handoffTime = [DateTimeOffset]::UtcNow
  $handoffLine = $line.Replace('handoffAtMs=undefined outcome=accepted', "handoffAtMs=$($handoffTime.ToUnixTimeMilliseconds()) outcome=handoff")
  [IO.File]::AppendAllText($log, $handoffLine.Replace($new, $old))
  $null = Read-DreamSkinUpdaterLog -Cursor $cursor
  if ($cursor.HandoffAt) { throw 'Handoff accepted for another attempt.' }
  [IO.File]::AppendAllText($log, $handoffLine)
  $null = Read-DreamSkinUpdaterLog -Cursor $cursor
  if (!$cursor.HandoffAt -or $cursor.HandoffAt.ToUnixTimeMilliseconds() -ne $handoffTime.ToUnixTimeMilliseconds()) {
    throw 'The completed Store handoff was not paired with its own accepted record.'
  }
  $saved = @{ managedCodexStartedAt = $cursor.Started.AddSeconds(-5).ToString('o'); managedCodexPid = 9999
    codexPackageFamilyName = $family; codexVersion = $version }
  $recovered = Get-DreamSkinRecentHandoff -State $saved -LogRoot $scratch
  if (!$recovered -or $recovered.Attempt -cne $new) { throw 'The manager exit fallback missed a flushed handoff.' }
  $failedLine = (Make-Line $new ([DateTimeOffset]::UtcNow)).Replace('outcome=accepted', 'outcome=failed')
  [IO.File]::AppendAllText($log, $failedLine)
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Failed update remained active.' }
  if ($cursor.HandoffAt -or (Get-DreamSkinRecentHandoff -State $saved -LogRoot $scratch)) { throw 'A canceled handoff was replayed.' }
  $replay = (Make-Line $old ([DateTimeOffset]::UtcNow)) -replace 'acceptedAtMs=\d+', 'acceptedAtMs=1'
  [IO.File]::AppendAllText($log, $replay)
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Replayed historical attempt was accepted.' }
  $otherProcess = Join-Path $directory 'codex-desktop-test-9998-t0-i1-000000-0.log'
  [IO.File]::WriteAllText($otherProcess, (Make-Line $old ([DateTimeOffset]::UtcNow)))
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Another process was accepted.' }
  $cursor.Attempt = $new
  $cursor.AttemptAt = [DateTimeOffset]::UtcNow.AddMinutes(-3)
  if ((Read-DreamSkinUpdaterLog -Cursor $cursor) -ne $new) { throw 'Long update was lost.' }
  $cursor.AttemptAt = [DateTimeOffset]::UtcNow.AddHours(-25)
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Expired update remained active.' }
  $longId = [guid]::NewGuid().ToString()
  $cursor.Started = [DateTimeOffset]::UtcNow.AddMinutes(-5)
  [IO.File]::AppendAllText($log, (Make-Line $longId ([DateTimeOffset]::UtcNow.AddMinutes(-3))))
  if ((Read-DreamSkinUpdaterLog -Cursor $cursor) -ne $longId) { throw 'Delayed accepted log was missed.' }
  $cursor.Attempt = $null; $cursor.AttemptAt = $null
  $rotated = Join-Path $directory 'codex-desktop-test-9999-t0-i2-000001-0.log'
  $wrong = [guid]::NewGuid().ToString()
  [IO.File]::WriteAllText($rotated, (Make-Line $wrong ([DateTimeOffset]::UtcNow) 'idle'))
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Automatic update was accepted.' }
  $rotatedId = [guid]::NewGuid().ToString()
  [IO.File]::AppendAllText($rotated, ('x' * 270000 + "`n" + (Make-Line $rotatedId ([DateTimeOffset]::UtcNow))))
  [void](Read-DreamSkinUpdaterLog -Cursor $cursor)
  if ((Read-DreamSkinUpdaterLog -Cursor $cursor) -ne $rotatedId) { throw 'Rotation or bounded backlog lost the update.' }
  $cursor.Attempt = $null; $cursor.AttemptAt = $null
  $previousDay = Join-Path $scratch ((Get-Date).AddDays(-1).ToString('yyyy/MM/dd'))
  New-Item -ItemType Directory -Path $previousDay -Force | Out-Null
  $previousLog = Join-Path $previousDay 'codex-desktop-test-9999-t0-i9-000009-0.log'
  $previousId = [guid]::NewGuid().ToString()
  [IO.File]::WriteAllText($previousLog, (Make-Line $previousId ([DateTimeOffset]::UtcNow)))
  if ((Read-DreamSkinUpdaterLog -Cursor $cursor) -ne $previousId) { throw 'Previous day log was missed.' }
  $cancelId = [guid]::NewGuid().ToString()
  $acceptedAt = [DateTimeOffset]::UtcNow
  [IO.File]::AppendAllText($rotated, (Make-Line $cancelId $acceptedAt) + ('x' * 270000) + "`n" + ((Make-Line $cancelId $acceptedAt).Replace('outcome=accepted', 'outcome=cancelled')))
  for ($i = 0; $i -lt 16; $i++) {
    $result = Read-DreamSkinUpdaterLog -Cursor $cursor
    if (!$cursor.HasMore) { break }
  }
  if ($cursor.HasMore -or $result) { throw 'Backlogged cancellation was missed.' }
  'PASS updater log baseline, long update, expiry, rotation and backlog cancellation'
  # The same click is delivered to the running renderer and separately to
  # Windows' app activator. Only the log of the managed browser counts.
  $clickLog = Join-Path $directory 'codex-desktop-events-9999-t0-i1-000001-0.log'
  $now = [DateTimeOffset]::UtcNow
  $clickLine = ' info [desktop-notifications] notification click open notificationId=turn-["fixture"]'
  [IO.File]::WriteAllText($clickLog, $now.ToString('o') + $clickLine + "`n")
  $events = New-DreamSkinUpdaterLogCursor -LogRoot $scratch -ProcessId 9999 -Family $family -Version $version
  $click = [DateTimeOffset]::UtcNow.AddMilliseconds(1)
  $record = $click.ToString('o') + $clickLine
  [IO.File]::AppendAllText($otherProcess, $record + "`n")
  [IO.File]::AppendAllText($clickLog, $now.AddMinutes(-1).ToString('o') + $clickLine + "`n" + $record)
  $null = Read-DreamSkinUpdaterLog -Cursor $events
  if ($events.ClickAt) { throw 'Historical, partial or wrong-process click was accepted' }
  [IO.File]::AppendAllText($clickLog, "`n")
  if ((Read-DreamSkinUpdaterLog -Cursor $events) -or $events.ClickAt -ne $click) { throw 'Click was missed or treated as an update' }
  $offer = ' info [desktop-notifications] show notification actionCount=0'
  [IO.File]::AppendAllText($otherProcess, $click.ToString('o') + $offer + "`n")
  [IO.File]::AppendAllText($clickLog, $now.AddMinutes(-1).ToString('o') + $offer + "`n" +
    $click.AddMinutes(1).ToString('o') + $offer + "`n" + $click.ToString('o') + $offer + "X`n" +
    $click.ToString('o') + $offer)
  $null = Read-DreamSkinUpdaterLog -Cursor $events
  if ($events.OfferedTicks) { throw 'An unrelated, malformed, future or incomplete offer was accepted' }
  [IO.File]::AppendAllText($clickLog, "`n")
  $null = Read-DreamSkinUpdaterLog -Cursor $events
  if ($events.OfferedTicks -ne $click.UtcTicks -or $events.ClickAt -ne $click) { throw 'Offer was not tracked independently of click' }
  $launch = $click.AddMilliseconds(-32)
  $shown = $click.AddSeconds(6)
  if (!(Test-DreamSkinToastPair $events $shown $launch $shown)) { throw 'Cold toast launch was missed' }
  if (!(Test-DreamSkinToastPair $events $click.AddMilliseconds(500) $click.AddHours(-1) $click.AddSeconds(1))) { throw 'Tray reactivation was missed' }
  if ((Test-DreamSkinToastPair $events $shown $launch $shown.AddSeconds(4)) -or
      (Test-DreamSkinToastPair $events $shown $click.AddHours(-1) $shown) -or
      (Test-DreamSkinToastPair $events $shown $click.AddSeconds(4) $shown)) { throw 'Unrelated window was paired' }
  $events.LastReturned = @{ Id=42; Created=$launch; Click=$click }
  $events.ClickAt = $click.AddSeconds(4)
  $again = $click.AddMilliseconds(4100)
  if (!(Test-DreamSkinToastPair $events $again $launch $again 42) -or
      (Test-DreamSkinToastPair $events $again $launch $again 43) -or
      (Test-DreamSkinToastPair $events $again $launch.AddMilliseconds(1) $again 42)) {
    throw 'Rapid tray reactivation must match an acknowledged PID and creation time'
  }
  $events.ClickAt = $null
  [IO.File]::AppendAllText($clickLog, $record + "`n")
  $null = Read-DreamSkinUpdaterLog -Cursor $events
  if ($events.ClickAt) { throw 'Duplicate click was replayed' }

  # Verify all fields used by the launch checks against the independent
  # CIM provider path without exposing the test process command line.
  $self = Get-CimInstance Win32_Process -Filter "ProcessId=$PID" -ErrorAction Stop
  $keyed = Get-DreamSkinToastProcessRecord $PID $self.Name
  $snapshot = Get-DreamSkinToastProcessSnapshot "ProcessId=$PID"
  foreach ($record in $keyed,$snapshot) {
    if ($record.CreationDate.Kind -eq [DateTimeKind]::Unspecified -or
        $record.CreationDate.ToFileTimeUtc() -ne $self.CreationDate.ToFileTimeUtc()) {
      throw 'WMI local creation did not preserve the UTC identity'
    }
  }
  foreach ($field in 'ProcessId','ParentProcessId','SessionId','CreationDate','ExecutablePath','CommandLine') {
    if (!$keyed -or !$snapshot -or $keyed.$field -cne $self.$field -or
        $snapshot.$field -cne $self.$field) { throw "Process identity mismatch in $field" }
  }
  if ((Get-DreamSkinToastProcessRecord $PID 'not-this-process.exe') -or
      (Get-DreamSkinToastProcessRecord 0 $self.Name)) { throw 'Wrong process accepted' }
  'PASS keyed notification process identity, creation precision and image checks'

  $exe = 'C:\Store App\ChatGPT.exe'
  $service = Join-Path ([Environment]::SystemDirectory) 'svchost.exe'
  $parent = @{ProcessId=11;SessionId=2;CreationDate=$launch.AddDays(-1);ExecutablePath=$service;CommandLine="$service -k UnistackSvcGroup -s WpnUserService"}
  & {
    $saved = $parent.Clone()
    $saved.Name = 'svchost.exe'
    $saved.CreationDate = $saved.CreationDate.UtcDateTime
    $probe = @{ Signals=$true; ToastServiceHint=$null }
    $stats = @{ queries=0; refresh=0; verified=0; active=$true }
    function Get-DreamSkinToastProcessSnapshot {
      param($Filter)
      if ($Filter -notlike '*WpnUserService*' -or
          $Filter -notlike '*SessionId=2*' -or $Filter -notlike "*Name='ChatGPT.exe'*") { throw 'Unscoped attach' }
      $stats.queries++
      return $saved
    }
    function Test-DreamSkinToastServiceIdentity {
      param($Known)
      if (![object]::ReferenceEquals($saved, $Known)) { throw 'Unexpected identity' }
      $stats.verified++
      return $stats.active
    }
    function Get-DreamSkinToastProcessRecord { param($ProcessId, $ImageName) $stats.refresh++ }
    Watch-DreamSkinToastProcess $probe @{HasExited=$false; SessionId=2; Id=8} @{Executable=$exe}
    if (![object]::ReferenceEquals($saved, (Get-DreamSkinToastParent $probe 11 2)) -or
        $stats.queries -ne 1 -or $stats.refresh -or $stats.verified -ne 1) { throw 'Missed live push service' }
    if ((Get-DreamSkinToastParent $probe 12 2) -or (Get-DreamSkinToastParent $probe 11 3) -or
        $stats.refresh -ne 2 -or $stats.verified -ne 1) { throw 'Used a hint from the wrong process or session' }
    $stats.active=$false
    if ((Get-DreamSkinToastParent $probe 11 2) -or $probe.ToastServiceHint -or
        $stats.refresh -ne 3 -or $stats.verified -ne 2) { throw 'Stale service hint survived a fresh lookup' }
  }
  'PASS verified service hint, wrong PID, different session and stale service recheck'
  $child = @{ProcessId=12;ParentProcessId=11;SessionId=2;CreationDate=$launch;ExecutablePath=$exe;CommandLine=('"'+$exe+'" type=click&tag=12345678901234567890')}
  if (!(Test-DreamSkinToastLaunch $child $parent $exe 2 8)) { throw 'Exact Windows notification launch was rejected' }
  foreach ($argsText in '', ' --user-data-dir=other', ' type=click&tag=x', ' type=click&tag=5 --other', ' type=click&tag=1&open=2', (' type=click&tag=3' + [char]10)) {
    $bad = $child.Clone()
    $bad.CommandLine = '"' + $exe + '"' + $argsText
    if (Test-DreamSkinToastLaunch $bad $parent $exe 2 8) { throw 'Non-toast arguments were accepted' }
  }
  foreach ($badKey in 'ProcessId','ParentProcessId','SessionId','ExecutablePath') {
    $bad = $child.Clone()
    $bad[$badKey] = 8
    if (Test-DreamSkinToastLaunch $bad $parent $exe 2 8) { throw "Invalid identity $badKey was accepted" }
  }
  $parent.CreationDate = $launch.AddSeconds(1)
  if (Test-DreamSkinToastLaunch $child $parent $exe 2 8) { throw 'Parent PID reuse was accepted' }
  $parent.CreationDate = $launch.AddDays(-1)
  $parent.CommandLine = "$service -k different-service"
  if (Test-DreamSkinToastLaunch $child $parent $exe 2 8) { throw 'Ordinary parent was accepted' }
  'PASS scoped notification click, duplicate suppression, freshness and process identity'

  & {
    $pinned = @{ Id=9; StartTime=[DateTime]::Now; Path=$exe; HasExited=$false }
    $state = @{ managedCodexPid=9; managedCodexStartedAt=$pinned.StartTime.ToUniversalTime().ToString('o'); port=1234; browserId='original' }
    $state.injectorStartedAt=$pinned.StartTime.ToUniversalTime().AddTicks(-1).ToString('o')
    $original=$state.Clone()
    $stateFile=Join-Path $scratch 'state.json'
    Write-DreamSkinState $stateFile $state
    $state=Read-DreamSkinState $stateFile
    if ($state.managedCodexStartedAt -isnot [string] -or $state.injectorStartedAt -isnot [string] -or
        $state.managedCodexStartedAt -cne $original.managedCodexStartedAt -or
        $state.injectorStartedAt -cne $original.injectorStartedAt -or
        !(Test-DreamSkinUpdateSessionCurrent $scratch $original)) {
      throw 'Notification session lost the original process timestamps on JSON round-trip'
    }
    foreach ($key in 'managedCodexStartedAt','injectorStartedAt') {
      $changed=$original.Clone()
      $changed[$key]=([DateTimeOffset]::Parse($original[$key])).UtcDateTime.AddTicks(1).ToString('o')
      if (Test-DreamSkinUpdateSessionCurrent $scratch $changed) { throw 'A replaced process timestamp was accepted' }
    }
    $app = @{ Executable=$exe }
    $probe = @{ pass=0; changeAt=3; page=$true; browser='original' }
    function Get-DreamSkinPortListeners {
      $probe.pass++
      $owner = if ($probe.pass -eq $probe.changeAt) { 10 } else { 9 }
      return @(@{ LocalAddress='127.0.0.1'; OwningProcess=$owner })
    }
    function Get-DreamSkinCdpBrowserIdentity { return @{ BrowserId=$probe.browser } }
    function Get-DreamSkinCdpTargets { if ($probe.page) { [pscustomobject]@{ type='page' } } }
    if (!(Test-DreamSkinToastEndpoint $state $pinned $app) -or $probe.pass -ne 2) { throw 'Single-page managed session was missed' }
    foreach ($at in 1,2) {
      $probe.pass=0; $probe.changeAt=$at
      if (Test-DreamSkinToastEndpoint $state $pinned $app) { throw 'Changed port owner was accepted' }
    }
    $probe.changeAt=0; $probe.page=$false
    if (Test-DreamSkinToastEndpoint $state $pinned $app) { throw 'Missing page was accepted' }
    $probe.page=$true; $probe.browser='other'
    if (Test-DreamSkinToastEndpoint $state $pinned $app) { throw 'Browser replacement was accepted' }
  }
  'PASS pinned notification endpoint checks before and after single-page detection'
} finally {
  Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction Stop
}
