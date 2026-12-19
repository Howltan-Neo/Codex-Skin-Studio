[CmdletBinding()]
param([ValidateRange(2,30)][int]$Rounds = 4)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
. (Join-Path $Root 'scripts/common-windows.ps1')
. (Join-Path $Root 'scripts/theme-windows.ps1')

# Compile exactly the interop code shipped with the taskbar watcher.
if (!('CodexDreamSkin.TaskbarWindow' -as [type])) {
  $source = [IO.File]::ReadAllText((Join-Path $Root 'scripts/common-windows.ps1'))
  $head = $source.IndexOf('  public static class TaskbarWindow')
  $start = $source.LastIndexOf('using System;', $head)
  $end = $source.IndexOf("'@", $head)
  $compiler = Get-DreamSkinTaskbarCompilerOptions
  Add-Type @compiler -TypeDefinition $source.Substring($start, $end - $start)
}
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('studio-toast-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($scratch)
$children = @()
$events = $null
function Wait-ForMarker([string]$name) {
  $path = Join-Path $scratch $name
  $deadline = [datetime]::UtcNow.AddSeconds(5)
  while ([datetime]::UtcNow -lt $deadline) {
    if ([IO.File]::Exists($path)) {
      try {
        $value = [IO.File]::ReadAllText($path)
        if ($value) { return $value }
      } catch [IO.IOException] {}
    }
    Start-Sleep -Milliseconds 5
  }
  throw "Missing fixture marker $name"
}
function New-Marker([string]$name) { [IO.File]::WriteAllText((Join-Path $scratch $name), 'go') }
try {
  $exe = Join-Path $scratch 'TestNotify.exe'
  & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$exe" (Join-Path $PSScriptRoot 'fixtures\NotificationWindow.cs')
  if ($LASTEXITCODE) { throw 'Native notification fixture compilation failed' }
  foreach ($role in 'primary','toast') {
    $children += Start-Process -FilePath $exe -ArgumentList $role -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
    $null = $children[-1].Handle
    [void](Wait-ForMarker "$role.handle")
  }
  $main, $other = $children
  New-Marker 'primary.show.1'
  [void](Wait-ForMarker 'primary.shown.1')
  $mainHandle = [IntPtr][long](Wait-ForMarker 'primary.handle')
  $otherHandle = [IntPtr][long](Wait-ForMarker 'toast.handle')
  $type = [CodexDreamSkin.TaskbarWindow]
  $identity = @{ ProcessId=$other.Id; SessionId=$other.SessionId; ExecutablePath=$exe; CreationDate=$other.StartTime.AddTicks(-9) }
  if (!(Test-DreamSkinToastServiceIdentity $identity)) { throw 'Rejected sub-microsecond rounding' }
  foreach ($change in 'CreationDate','ExecutablePath','SessionId','ProcessId') {
    $changed = $identity.Clone()
    $changed[$change] = @{ CreationDate=$other.StartTime.AddTicks(-10); ExecutablePath=($exe+'.old')
      SessionId=($other.SessionId+1); ProcessId=0 }[$change]
    if (Test-DreamSkinToastServiceIdentity $changed) { throw "Reused changed process $change" }
  }
  'PASS query-only process handle, PID, generation, session and image identity'
  # Exercise the bounded x64 parser even on older Windows where the basic
  # snapshot is unavailable. PID and image checks use only the live fixture.
  & {
    $marshal=[Runtime.InteropServices.Marshal]
    $read=$type.GetMethod('ReadBasicRelay', [Reflection.BindingFlags]'NonPublic,Static')
    $fresh=$type.GetMethod('FreshRelay', [Reflection.BindingFlags]'NonPublic,Static')
    $born=$other.StartTime.ToFileTimeUtc()
    $session=[uint32]$other.SessionId
    $label=[IO.Path]::GetFileName($exe)
    $bytes=[Text.Encoding]::Unicode.GetBytes($label)
    $mem=$marshal::AllocHGlobal(256)
    try {
      $marshal::Copy([byte[]]::new(256),0,$mem,256)
      # First entry has an unrelated parent, second entry points to its own name.
      $marshal::WriteInt32($mem,0,64)
      $marshal::WriteInt64($mem,72,[long]$other.Id)
      $marshal::WriteInt64($mem,80,[long]$PID)
      $marshal::WriteInt16($mem,96,[int16]$bytes.Length)
      $marshal::WriteInt16($mem,98,[int16]$bytes.Length)
      $marshal::WriteInt64($mem,104,$mem.ToInt64()+112)
      $marshal::Copy($bytes,0,[IntPtr]::Add($mem,112),$bytes.Length)
      $valid=[object[]]@($mem,[uint32]256,[uint32]$PID,[int]$other.Id,$session,$exe.psobject.BaseObject,$label.psobject.BaseObject,[long]$born,$true)
      if ($read.Invoke($null,$valid) -ne $born) { throw 'Verified tray preflight failed' }
      $relayArgs=$valid.Clone()
      $relayArgs[3]=[int]$main.Id
      $relayArgs[8]=$false
      if ($read.Invoke($null,$relayArgs) -ne $born) { throw 'Live service relay not recognized' }
      foreach ($case in 'short','large','parent','client','session','path','name','recycled') {
        $bad=$relayArgs.Clone()
        switch ($case) {
          'short' { $bad[1]=[uint32]47 }
          'large' { $bad[1]=[uint32]262145 }
          'parent' { $bad[2]=[uint32]$main.Id }
          'client' { $bad[3]=[int]$other.Id }
          'session' { $bad[4]=[uint32]($session+1) }
          'path' { $bad[5]=$exe+'.other' }
          'name' { $bad[6]='not-an-app.exe' }
          'recycled' { $bad[7]=[long]($born-1) }
        }
        if ($read.Invoke($null,$bad)) { throw "Untrusted basic snapshot accepted: $case" }
      }
      foreach ($delta in -8,8,49,216,264) {
        $marshal::WriteInt32($mem,0,$delta)
        if ($read.Invoke($null,$relayArgs)) { throw 'Invalid next record offset' }
      }
      $marshal::WriteInt32($mem,0,64)
      foreach ($delta in -2,48,110,113,254,256) {
        $marshal::WriteInt64($mem,104,$mem.ToInt64()+$delta)
        if ($read.Invoke($null,$relayArgs)) { throw 'Out-of-range name pointer' }
      }
      $marshal::WriteInt64($mem,104,$mem.ToInt64()+112)
      $marshal::WriteInt16($mem,98,[int16]2)
      if ($read.Invoke($null,$relayArgs)) { throw 'Truncated process name' }
      foreach ($ms in -17,-16,0,419,420) {
        $validAge=$fresh.Invoke($null,[object[]]@([long]$born,[long]($born+$ms*10000L)))
        if ($validAge -ne ($ms -ge -16 -and $ms -lt 420)) { throw "Relay age limit at $ms" }
      }
    } finally { $marshal::FreeHGlobal($mem) }
    'PASS basic relay snapshot bounds, pinned process, file identity and freshness'
  }
  $logs = Join-Path $scratch 'logs'
  $day = Join-Path $logs (Get-Date).ToString('yyyy/MM/dd')
  [void][IO.Directory]::CreateDirectory($day)
  $log = Join-Path $day ("codex-desktop-test-" + $main.Id + '-t0-i1-000000-0.log')
  [IO.File]::WriteAllText($log, '')
  $cursor = New-DreamSkinUpdaterLogCursor -LogRoot $logs -ProcessId $main.Id -Family 'OpenAI.Codex_2p2nqsd0c76g0' -Version '1.2.3.4'
  $events = [CodexDreamSkin.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id, $logs)
  $cursor.Signals = $events
  if ($events.TakeActivation() -or $type::ClearActiveOverlays([uint32]$main.Id)) { throw 'Unfocused fixture was treated as foreground' }
  $newLog = Join-Path $day ("codex-desktop-test-" + $other.Id + '-t0-i1-000000-0.log')
  [IO.File]::WriteAllText($newLog, '')
  $events.Wait(800)
  if ($events.TakeNewProcess() -ne $other.Id -or $events.TakeNewProcess()) { throw 'Unexpected cold launch hint' }
  $rotatedLog = Join-Path $day ("codex-desktop-test-" + $main.Id + '-t0-i1-000000-1.log')
  [IO.File]::WriteAllText($rotatedLog, '')
  $events.Wait(800)
  if (!$events.TakeRotation() -or $events.TakeRotation() -or $events.TakeNewProcess()) { throw 'Main log rotation was confused with a launch' }
  $null=Read-DreamSkinUpdaterLog $cursor
  if ($cursor.MainLog -ine $rotatedLog) { throw 'New active journal was not selected' }
  $log=$rotatedLog
  if (Test-DreamSkinNewToastOffer $cursor) { throw 'Probed an unchanged journal' }
  $issued=[DateTimeOffset]::UtcNow.ToString('o')
  $uuid='11111111-2222-4333-8444-555555555555'
  $sampleOffer=$issued+' info [desktop-notifications] show notification actionCount=0 kind=turn-complete notificationId=turn-["'+$uuid+'","fixture","local","'+$uuid+'","'+$uuid+'"]'
  [IO.File]::AppendAllText($log,'unrelated'+[Environment]::NewLine+$sampleOffer.Substring(0,42))
  $cursor.NextOfferProbe=$null
  if (Test-DreamSkinNewToastOffer $cursor) { throw 'Probed an incomplete marker' }
  $null=Read-DreamSkinUpdaterLog $cursor
  [IO.File]::AppendAllText($log,$sampleOffer.Substring(42)+[Environment]::NewLine)
  if (Test-DreamSkinNewToastOffer $cursor) { throw 'Probe ignored its cooldown' }
  $cursor.NextOfferProbe=$null
  if (!(Test-DreamSkinNewToastOffer $cursor) -or $cursor.NewOffers -or $cursor.OfferProof) {
    throw 'Probe missed a split marker or authorized it without the cursor'
  }
  $cursor.NextOfferProbe=$null
  if (Test-DreamSkinNewToastOffer $cursor) { throw 'Probed the same tail twice' }
  $null=Read-DreamSkinUpdaterLog $cursor
  if ($cursor.NewOffers -ne 1 -or !$cursor.OfferProof) { throw 'Missed the fresh notification before the idle sweep' }
  $cursor.NewOffers=0
  $cursor.OfferedTicks=0L
  $cursor.OfferProof=$null
  'PASS quick click lookahead, split journal line, cooldown and single-use hint'
  $events.WatchToast([uint32]$other.Id)
  # Only the two fixture windows are eligible. No shell properties on real clients.
  [void]$type::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
  if ($type::NewToastCandidate) { throw 'Pre-existing window selected' }
  $state = @{browserId='fixture'; managedCodexPid=$main.Id; injectorPid=$PID}
  $owner = Get-Process -Id $PID
  $params = @{Cursor=$cursor;Browser=$main;Owner=$owner;State=$state;Root=$scratch;Codex=@{Executable=$exe}}
  # Real process, handles, PID reuse protections, log cursor and native messages.
  # Only the parent identity, app-owned state and the CDP endpoint are fixtures.
  $guard = @{ current=$true; endpoint=$true; fromNotification=$false; inquiries=0 }
  function Test-DreamSkinUpdateSessionCurrent { return $guard.current }
  function Test-DreamSkinToastEndpoint { return $guard.endpoint }
  # A deterministic ordinary launch. A slow system-wide WMI query here can
  # exceed the click freshness window and obscure the behavior under test.
  function Get-DreamSkinToastProcessRecord {
    param($ProcessId, $ImageName)
    $guard.inquiries++
    if ($ProcessId -eq $other.Id -and $ImageName -ieq [IO.Path]::GetFileName($exe)) {
      $cmd = '"' + $exe + '"'
      if ($guard.fromNotification) { $cmd += ' type=click&tag=42' }
      return @{ProcessId=$other.Id; ParentProcessId=$PID; SessionId=$other.SessionId
        ExecutablePath=$exe; CommandLine=$cmd; CreationDate=$other.StartTime}
    }
    if ($ProcessId -eq $PID -and $ImageName -ieq 'svchost.exe') {
      $service = Join-Path ([Environment]::SystemDirectory) 'svchost.exe'
      return @{ProcessId=$PID; ExecutablePath=$service; CreationDate=$owner.StartTime; SessionId=$owner.SessionId
        CommandLine="$service -k UnistackSvcGroup -s WpnUserService"}
    }
    throw 'Unexpected process inquiry'
  }
  $elapsed = @()
  # A real CREATE followed by SHOW on a process whose identity was already
  # checked. No extra call into the tested watcher between SHOW and the hide.
  $cold=Start-Process -FilePath $exe -ArgumentList cold -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
  $children+=$cold
  $null=$cold.Handle
  [void](Wait-ForMarker 'cold.started')
  New-Marker 'state.json'
  $coldEvents=[CodexDreamSkin.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id,'')
  try {
    $coldEvents.WatchToast([uint32]$cold.Id)
    $coldEvents.Arm($main,$owner,$cold,$scratch,$owner.Id,$owner.StartTime)
    $coldEvents.SetJournal($log,$cursor.Started.UtcTicks,0L)
    [IO.File]::AppendAllText($log,[DateTimeOffset]::UtcNow.ToString('o') + ' info [desktop-notifications] notification click open notificationId=turn-["cold"]' + [Environment]::NewLine)
    New-Marker 'cold.create'
    $coldHandle=[IntPtr][long](Wait-ForMarker 'cold.handle')
    $coldEvents.Wait(35)
    $handleField=$coldEvents.GetType().GetField('preparedHandle',[Reflection.BindingFlags]'Instance,NonPublic')
    if (!$handleField -or $handleField.GetValue($coldEvents) -ne $coldHandle -or $coldEvents.HasShow -or
        (Test-Path -LiteralPath (Join-Path $scratch 'cold.hidden.1'))) { throw 'CREATE classification failed' }
    New-Marker 'cold.show.1'
    $coldEvents.Wait(800)
    $coldNotice=$coldEvents.TakeShow()
    if (!$coldNotice -or !$coldNotice.Delayed -or $coldNotice.Handle -ne $coldHandle) { throw 'Cold preflight did not cover the first frame' }
    $coldTicks=[long](Wait-ForMarker 'cold.hidden.1')
    if (Test-Path -LiteralPath (Join-Path $scratch 'cold.closed.1')) { throw 'Cold preflight closed on hint alone' }
    $null=Read-DreamSkinUpdaterLog $cursor
    if (!(Test-DreamSkinToastPair $cursor $coldNotice.Shown ([DateTimeOffset]$cold.StartTime) ([DateTimeOffset]::UtcNow) $cold.Id) -or
        !$coldNotice.Confirm([uint32]$main.Id)) { throw 'Cold return failed' }
    [void](Wait-ForMarker 'cold.closed.1')
    if (Test-Path -LiteralPath (Join-Path $scratch 'cold.restored.1')) { throw 'Cold notification flashed again after confirmation' }
    $cursor.ClickAt=$null
    "PASS preflight on native CREATE, cold SHOW to HIDE ms: $([Math]::Round($coldTicks * 1000.0 / [Diagnostics.Stopwatch]::Frequency,1))"
  } finally { $coldEvents.Dispose() }
  for ($round=1; $round -le $Rounds; $round++) {
    if ($round -eq 2) {
      New-Marker 'minimize'
      [void](Wait-ForMarker 'minimized')
    }
    if ($round -gt 1) {
      [IO.File]::AppendAllText($log, [DateTimeOffset]::UtcNow.ToString('o') + ' info [desktop-notifications] notification click open notificationId=turn-["test"]' + [Environment]::NewLine)
    }
    New-Marker "toast.show.$round"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
      # Foreground and file hints can wake the same thread first.
      $events.Wait(1000)
      $wake = $timer.ElapsedMilliseconds
      $m0 = [Diagnostics.Stopwatch]::StartNew()
      [void]$type::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
    } while (!$type::NewToastCandidate -and $wake -lt 900)
    $enum = $m0.ElapsedMilliseconds
    if ($wake -ge 900 -or $type::NewToastCandidate -ne $other.Id) { throw "Show $round missed (waited $wake ms)" }
    if ($round -eq 1) {
      New-Marker 'two'
      [void](Wait-ForMarker 'two.ready')
      if ($type::ReturnFromNotification($main.Id,$other.Id,$otherHandle)) { throw 'A multi-window client was closed' }
      New-Marker 'one'
      [void](Wait-ForMarker 'one.ready')
      if ($type::ReturnFromNotification($main.Id,$main.Id,$mainHandle) -or
          $type::ReturnFromNotification($main.Id,$other.Id,$mainHandle)) { throw 'Misrouted notification close' }
      Resolve-DreamSkinToastWindow @params
      if ($cursor.PendingWindow -or $other.HasExited) { throw 'Ordinary client was accepted as a notification' }
      if ($cursor.ToastProcess) { throw 'Ordinary process was pinned' }
      $guard.fromNotification = $true
      Resolve-DreamSkinToastWindow @params
      if (!$cursor.PendingWindow -or $cursor.ToastProcess.Id -ne $other.Id) { throw 'Late click was not deferred and pinned' }
      $guard.fromNotification = $false
      [IO.File]::AppendAllText($log, [DateTimeOffset]::UtcNow.ToString('o') + ' info [desktop-notifications] notification click open notificationId=turn-["test"]' + [Environment]::NewLine)
      $null = Read-DreamSkinUpdaterLog $cursor
      foreach ($key in 'current','endpoint') {
        $guard[$key] = $false
        Resolve-DreamSkinToastWindow @params
        if (!$cursor.ClickAt -or [IO.File]::Exists((Join-Path $scratch "toast.hidden.$round"))) { throw "Failed $key guard" }
        $guard[$key] = $true
      }
    }
    $null = Read-DreamSkinUpdaterLog $cursor
    $tlog = $m0.ElapsedMilliseconds
    Resolve-DreamSkinToastWindow @params
    $tsend = $m0.ElapsedMilliseconds
    Write-Verbose "wake=$wake enum=$enum log=$tlog done=$tsend"
    if ($cursor.ClickAt -or $cursor.PendingWindow) { throw 'Verified click was not consumed' }
    $hidden = [long](Wait-ForMarker "toast.hidden.$round")
    $elapsed += [Math]::Round($hidden * 1000.0 / [Diagnostics.Stopwatch]::Frequency, 1)
    [void](Wait-ForMarker "toast.closed.$round")
    if ($main.HasExited -or $other.HasExited -or [IO.File]::Exists((Join-Path $scratch 'primary.hidden.1'))) { throw 'Wrong owner or tray lifetime' }
    if ([IO.File]::Exists((Join-Path $scratch "toast.late.$round"))) { throw 'The slow close ran before the hide' }
    # Alternate rapid reactivation without an intervening sweep with the
    # ordinary idle path where the watcher sees the hidden tray window.
    if ($round % 2 -eq 0) {
      [void]$type::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      if ($type::NewToastCandidate) { throw 'Duplicate event after close' }
    }
  }
  # The duplicate may already have lived in the tray for hours. Simulate
  # the Windows notification parent with this fixture's own process, and a
  # short-lived second invocation of the identical, off-screen test binary.
  New-Marker 'state.json'
  $cooldown = 2350 - [int]([DateTime]::Now - $other.StartTime).TotalMilliseconds
  if ($cooldown -gt 0) { [void]$other.WaitForExit($cooldown) }
  function Start-NotifyInvocation([int]$n) {
    $relay = Start-Process -FilePath $exe -ArgumentList "relay$n" -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
    $null = $relay.Handle
    $script:children += $relay
    # The forwarded activation may exit before it has a frame. Pin the real
    # process handle, not the completion of an unrelated CLR/UI startup.
    if ($relay.HasExited -or !$relay.Handle) { throw 'Relay did not start' }
  }
  function Start-ExistingWindow([int]$n, [DateTime]$serviceTime) {
    $events.Arm($main,$owner,$other,$scratch,$owner.Id,$serviceTime)
    $type::ResetToastCandidate()
    New-Marker "toast.show.$n"
    $deadline = [DateTime]::UtcNow.AddSeconds(1)
    do { $events.Wait(120) } while (!$events.HasShow -and [DateTime]::UtcNow -lt $deadline)
    if (!$events.HasShow) { throw "No tray show event for $n" }
  }
  function Remove-FixtureShow([int]$n) {
    New-Marker "toast.dismiss.$n"
    [void](Wait-ForMarker "toast.dismissed.$n")
    [void]$type::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
    if ($type::NewToastCandidate) { throw 'A dismissed test window was selected' }
  }
  $n=$Rounds+1
  foreach ($case in 'ordinary','service-replaced','paused') {
    if ($case -ne 'ordinary') { Start-NotifyInvocation $n }
    if ($case -eq 'paused') { New-Marker 'paused' }
    $born=if($case -eq 'service-replaced'){$owner.StartTime.AddSeconds(-1)}else{$owner.StartTime}
    Start-ExistingWindow $n $born
    $notice=$events.TakeShow()
    if (!$notice -or $notice.Delayed -or [IO.File]::Exists((Join-Path $scratch "toast.hidden.$n"))) {
      throw "Presentation was changed for $case"
    }
    $notice.Dispose()
    Remove-FixtureShow $n
    if ($case -eq 'paused') { [IO.File]::Delete((Join-Path $scratch 'paused')) }
    $n++
  }
  # A prior activation must not affect a later, unrelated manual open.
  Start-NotifyInvocation $n
  [void]$other.WaitForExit(560)
  Start-ExistingWindow $n $owner.StartTime
  $manual=$events.TakeShow()
  if (!$manual -or $manual.Delayed) { throw 'Older service invocation affected an ordinary window' }
  $manual.Dispose()
  Remove-FixtureShow $n
  $n++
  # Delay the click journal on purpose. The helper must already be hidden
  # before the managed click is delivered, but not closed until verified.
  $delays=@()
  for ($burst=0; $burst -lt 5; $burst++) {
    Start-NotifyInvocation $n
    Start-ExistingWindow $n $owner.StartTime
    Resolve-DreamSkinToastWindow @params
    if (!$cursor.PendingWindow.Notice.Delayed) {
      $failedNotice=$cursor.PendingWindow.Notice
      throw "A proven WPN reactivation was not covered (burst=$burst, pending=$([bool]$failedNotice), input=$($failedNotice.InputUnchanged), existing=$($failedNotice.WasVisible), activation=$($failedNotice.WindowsActivation))"
    }
    $instantTicks = [long](Wait-ForMarker "toast.hidden.$n")
    [void]$other.WaitForExit(145)
    if ([IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw 'Early presentation delay authorized a close' }
    [IO.File]::AppendAllText($log, [DateTimeOffset]::UtcNow.ToString('o') + ' info [desktop-notifications] notification click open notificationId=turn-["test"]' + [Environment]::NewLine)
    $null=Read-DreamSkinUpdaterLog $cursor
    Resolve-DreamSkinToastWindow @params
    [void](Wait-ForMarker "toast.closed.$n")
    if ($cursor.ClickAt -or $cursor.PendingWindow -or [IO.File]::Exists((Join-Path $scratch "toast.restored.$n"))) { throw 'Confirmed tray window was re-shown' }
    $delay=[Math]::Round($instantTicks * 1000.0 / [Diagnostics.Stopwatch]::Frequency,1)
    $delays += $delay
    $n++
  }
  "PASS delayed clicks, hide times in ms: $($delays -join ', '); close only after confirmation"
  # Chromium may show a second time during a navigation. This is the same
  # owned activation and must keep its original input stamp and timeout.
  Start-NotifyInvocation $n
  Start-ExistingWindow $n $owner.StartTime
  Resolve-DreamSkinToastWindow @params
  $hold=$cursor.PendingWindow.Notice
  if (!$hold.Delayed) { throw 'Missing repeat-show hold' }
  [void](Wait-ForMarker "toast.hidden.$n")
  [IO.File]::Delete((Join-Path $scratch "toast.hidden.$n"))
  New-Marker "toast.again.$n"
  $events.Wait(160)
  [void](Wait-ForMarker "toast.again-shown.$n")
  [void](Wait-ForMarker "toast.hidden.$n")
  if (!$hold.Delayed -or $events.HasShow -or (Test-Path (Join-Path $scratch "toast.closed.$n"))) {
    throw 'Repeated SHOW escaped the first hold or closed without a receipt'
  }
  [IO.File]::AppendAllText($log, [DateTimeOffset]::UtcNow.ToString('o') + ' info [desktop-notifications] notification click open notificationId=turn-["test"]' + [Environment]::NewLine)
  $null=Read-DreamSkinUpdaterLog $cursor
  Resolve-DreamSkinToastWindow @params
  [void](Wait-ForMarker "toast.closed.$n")
  if ($cursor.PendingWindow -or $cursor.ClickAt) { throw 'Duplicate activation was left pending' }
  'PASS repeated SHOW covered by a single hold and closed only after confirmation'
  $n++
  Start-NotifyInvocation $n
  Start-ExistingWindow $n $owner.StartTime
  $pending=$events.TakeShow()
  if (!$pending.Delayed) { throw 'Missing timeout fixture hold' }
  [void](Wait-ForMarker "toast.restored.$n")
  $events.Wait(120)
  $other.Refresh()
  if ($pending.Delayed -or $events.HasShow -or $other.MainWindowHandle -ne $otherHandle -or $pending.Confirm($main.Id) -or
      [IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw 'Unconfirmed window stayed hidden or was closed' }
  Remove-FixtureShow $n
  "PASS ordinary tray re-open, service PID reuse, pause and unconfirmed activation restored exactly once"
  # When the click reached the live journal before the SHOW, the forwarding
  # process may already be gone. The hint still requires the full PS checks.
  [void]$other.WaitForExit(1250)
  $fast=@()
  for ($k=0; $k -lt 5; $k++) {
    $n++
    $events.SetJournal($cursor.MainLog,$cursor.Started.UtcTicks,$cursor.LastReturned.Click.UtcTicks)
    [IO.File]::AppendAllText($log,[DateTimeOffset]::UtcNow.ToString('o') + ' info [desktop-notifications] notification click open notificationId=turn-["test"]' + [Environment]::NewLine)
    Start-ExistingWindow $n $owner.StartTime
    $ticks = [long](Wait-ForMarker "toast.hidden.$n")
    if ([IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw 'Journal hint authorized a close' }
    $fast += [Math]::Round($ticks * 1000.0 / [Diagnostics.Stopwatch]::Frequency,1)
    $null = Read-DreamSkinUpdaterLog $cursor
    Resolve-DreamSkinToastWindow @params
    [void](Wait-ForMarker "toast.closed.$n")
    if ($cursor.ClickAt -or $cursor.PendingWindow -or [IO.File]::Exists((Join-Path $scratch "toast.restored.$n"))) { throw 'Early journal case failed' }
  }
  $n++
  Start-ExistingWindow $n $owner.StartTime
  $stale=$events.TakeShow()
  if ($stale.Delayed -or [IO.File]::Exists((Join-Path $scratch "toast.hidden.$n"))) { throw 'Consumed journal hint was reused' }
  $stale.Dispose()
  Remove-FixtureShow $n
  "PASS journal-first clicks, hide times in ms: $($fast -join ', '); no replay"
  # Exercise the callback-free activation using real hidden/visible fixture
  # HWNDs. Only foreground policy and OS journal input are simulated: never
  # take keyboard focus from the person running the test.
  $matcher = [CodexDreamSkin.TaskbarWindow+ShellNotification]
  $launch = [DateTimeOffset]::UtcNow
  $offer = $launch.AddSeconds(-3).UtcTicks
  $removed = $launch.AddMilliseconds(5)
  $show = $launch.AddMilliseconds(250)
  if (!$matcher::Match($show,$offer,0,$launch,$removed,$false) -or
      !$matcher::Match($show.AddSeconds(3),$offer,0,$launch,$removed,$true)) { throw 'Contemporaneous activation rejected' }
  if ($matcher::Match($show,0,0,$launch,$removed,$false) -or
      $matcher::Match($show,$offer,$launch.UtcTicks,$launch,$removed,$false) -or
      $matcher::Match($show,$offer,0,$launch,$launch.AddMilliseconds(-1),$false) -or
      $matcher::Match($show,$offer,0,$launch,$launch.AddMilliseconds(28),$false) -or
      $matcher::Match($show.AddSeconds(2),$offer,0,$launch,$removed,$false) -or
      $matcher::Match($show,$launch.AddHours(-2).UtcTicks,0,$launch,$removed,$false) -or
      $matcher::Match($show,$launch.AddSeconds(1).UtcTicks,0,$launch,$removed,$false)) {
    throw 'Ambiguous, expired or unrelated Windows events were accepted'
  }
  if (!('StudioFixture.TaskbarWindow' -as [type])) {
    $content=[IO.File]::ReadAllText((Join-Path $Root 'scripts/common-windows.ps1'))
    $head=$content.IndexOf('  public static class TaskbarWindow')
    $start=$content.LastIndexOf('using System;', $head)
    $body=$content.Substring($start,$content.IndexOf("'@", $head)-$start)
    $body=$body.Replace('namespace CodexDreamSkin {','namespace StudioFixture {')
    # No subscription to the desktop's notification logs. Feed only synthetic
    # metadata into the production one-shot signal, then require a real read.
    $body=$body.Replace('private void Observe(int id, string provider) {',@"
        internal Arrival(System.Threading.AutoResetEvent signal) { wake = signal; }
        internal void Feed(int id, string provider) { Observe(id,provider); }
        private void Observe(int id, string provider) {
"@)
    $body=$body.Replace('internal bool CanReadShell() {',@"
      public static bool PairSignals(int first, bool changeInput) {
        using (var ready = new System.Threading.AutoResetEvent(false))
        using (var sample = new NotificationShow(1,IntPtr.Zero,DateTimeOffset.UtcNow.AddMilliseconds(-540))) {
          var pair = sample.arrival = new ShellNotification.Arrival(ready);
          string app = "Microsoft-Windows-AppModel-Runtime";
          string push = "Microsoft-Windows-PushNotifications-Platform";
          if (!sample.CanReadShell() || sample.CanReadShell() || sample.ShellWait != 65) return false;
          pair.Feed(first,first == 201 ? app : push);
          pair.Feed(first,first == 201 ? app : push);
          pair.Feed(201,push); pair.Feed(3055,app);
          if (ready.WaitOne(0) || sample.CanReadShell()) return false;
          if (changeInput) LastAction++;
          pair.Feed(first == 201 ? 3055 : 201,first == 201 ? push : app);
          if (!ready.WaitOne(0) || sample.CanReadShell() == changeInput || sample.CanReadShell()) return false;
          pair.Feed(201,app); pair.Feed(3055,push);
          if (ready.WaitOne(0) || sample.WindowsActivation || sample.Delayed || sample.CanReturn) return false;
          sample.StopListening();
          using (var unused = new ShellNotification.Arrival(ready)) {
            unused.Feed(201,app); unused.Dispose(); unused.Feed(3055,push);
            return !ready.WaitOne(0) && (changeInput || sample.AwaitingShell);
          }
        }
      }
      internal bool CanReadShell() {
"@)
    $body=$body.Replace('private bool CanReuseRelay(long relay, long lastOffer, DateTimeOffset shown) {',@"
      public bool CheckPreparedRelay() {
        var moment = DateTimeOffset.UtcNow;
        var offer = moment.AddSeconds(-1).UtcTicks;
        var relay = moment.AddMilliseconds(-48).UtcDateTime.ToFileTimeUtc();
        if (!CanReuseRelay(relay,offer,moment) || CanReuseRelay(0,offer,moment) ||
            CanReuseRelay(relay,0,moment) || CanReuseRelay(relay,moment.AddHours(-2).UtcTicks,moment) ||
            CanReuseRelay(relay,moment.AddMilliseconds(-1).UtcTicks,moment) ||
            CanReuseRelay(relay,offer,moment.AddMilliseconds(372)) ||
            CanReuseRelay(relay,offer,moment.AddMilliseconds(-65))) return false;
        lastActivation = relay;
        return !CanReuseRelay(relay,offer,moment);
      }
      private bool CanReuseRelay(long relay, long lastOffer, DateTimeOffset shown) {
"@)
    $body=$body.Replace('[DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();',@"
    public static IntPtr Foreground;
    public static bool AllowFocus;
    public static int Requests;
    private static IntPtr GetForegroundWindow() { return Foreground; }
    public static NotificationShow NewNotice(uint client, IntPtr handle, bool existing) {
      var item = new NotificationShow(client, handle, DateTimeOffset.UtcNow);
      item.ShellTicks = item.Shown.UtcTicks;
      item.AlreadyVisible = existing;
      item.RecordFocus();
      return item;
    }
    public static void Delay(NotificationShow item, uint managed) { item.Defer(managed); }
"@)
    $body=$body.Replace('[DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);',@"
    private static bool SetForegroundWindow(IntPtr window) {
      Requests++;
      if (AllowFocus) Foreground = window;
      return AllowFocus;
    }
"@)
    $body=$body.Replace('private static uint InputStamp() {','public static uint LastAction = 1; private static uint InputStamp() { return LastAction; } private static uint SystemInputStamp() {')
    $body=$body.Replace('[DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);',@"
      public static bool Attached, RequireAttach;
      private static bool AttachThreadInput(uint from, uint to, bool attach) {
        Attached = attach;
        return true;
      }
"@)
    if ($body.Contains('extern bool AttachThreadInput')) { throw 'Test fixture must not attach to real input queues' }
    $body=$body.Replace('if (AllowFocus) Foreground = window;', 'if (AllowFocus && (!NotificationSignals.RequireAttach || NotificationSignals.Attached)) Foreground = window;')
    # Substitute only the shell coordinates and foreground policy. The two
    # Chrome_WidgetWin_1 fixture HWNDs, ownership, visibility and hides are real.
    $body=$body.Replace('private static extern IntPtr GetShellWindow();','private static extern IntPtr UnusedShellWindow(); public static IntPtr Shell; private static IntPtr GetShellWindow() { return Shell; }')
    $body=$body.Replace('private static extern bool GetCursorPos(out TrayPoint point);','private static extern bool UnusedPoint(out TrayPoint point); public static bool OverTray; private static bool GetCursorPos(out TrayPoint point) { TrayBox b; GetWindowRect(Shell,out b); point = new TrayPoint { X = OverTray ? b.Left : b.Right, Y = b.Top }; return true; }')
    $body=$body.Replace('private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);',@"
      private static extern IntPtr UnusedFind(IntPtr p, IntPtr a, string cls, string title);
      private static IntPtr FindWindowExW(IntPtr p, IntPtr a, string cls, string title) {
        return cls == "Shell_TrayWnd" || cls == "TrayNotifyWnd" ? Shell : IntPtr.Zero;
      }
      public void TrayFocus(IntPtr window, uint age, uint flyoutAge) {
        uint now = unchecked((uint)Environment.TickCount);
        LastAction = unchecked(now - age);
        overflowTime = flyoutAge == 0 ? 0 : unchecked(now - flyoutAge);
        Receive(trayHook, 3, window, 0, 0, 0, now);
      }
"@)
    $body=$body.Replace('private long ReadShell(DateTimeOffset shown) {',@"
      public int Reads;
      public bool Delivered;
      public bool PairFixture;
      public bool InvalidPair;
      public void ExistingFocus(IntPtr handle) {
        Receive(resumeHook,3,handle,0,0,0,unchecked((uint)Environment.TickCount));
      }
      private long ReadShell(DateTimeOffset shown) {
        Reads++;
        if (PairFixture) {
          var launch = shown.AddMilliseconds(-153);
          return Delivered && ShellNotification.Match(shown, offered, lastShell, launch,
            launch.AddMilliseconds(InvalidPair ? 25 : 5), false) ? launch.UtcTicks : 0;
        }
        return Delivered ? shown.UtcTicks : 0;
      }
      private long ProductionReadShell(DateTimeOffset shown) {
"@)
    if ($body.Contains('extern bool SetForegroundWindow') -or !$body.Contains('static int Requests')) { throw 'Fixture must not change desktop focus' }
    $compiler=Get-DreamSkinTaskbarCompilerOptions
    Add-Type @compiler -TypeDefinition $body
  }
  $fake=[StudioFixture.TaskbarWindow]
  foreach ($first in 201,3055) {
    foreach ($changed in $true,$false) {
      if (![StudioFixture.TaskbarWindow+NotificationShow]::PairSignals($first,$changed)) {
        throw "Unexpected one-shot wake or window action for $first, input changed=$changed"
      }
    }
  }
  $prepared=[StudioFixture.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id, $null)
  try { if (!$prepared.CheckPreparedRelay()) { throw 'Stale or unrelated CREATE relay' } }
  finally { $prepared.Dispose() }
  'PASS both notification signal orders, duplicate, wrong provider, expiry, input and prepared relay bounds'
  $cursor.Signals=$null
  $events.Dispose()
  $events=$null
  $type::ResetToastCandidate()
  # The original was minimized earlier. Restore it off-screen without activation.
  New-Marker 'resume'
  [void](Wait-ForMarker 'resumed')
  $plain = @{ ProcessId=$other.Id; SessionId=$main.SessionId; CreationDate=$other.StartTime
    CommandLine=('"'+$exe+'" '); ExecutablePath=$exe }
  if (!(Test-DreamSkinTrayClient $plain $main $exe)) { throw 'Bare shell activation rejected' }
  foreach ($key in 'SessionId','ProcessId','CreationDate','ExecutablePath','CommandLine') {
    $bad=$plain.Clone()
    $bad[$key]=@{SessionId=($main.SessionId+1);ProcessId=$main.Id;CreationDate=$null
      ExecutablePath=($exe+'.old');CommandLine=($plain.CommandLine+'type=click&tag=123')}[$key]
    if (Test-DreamSkinTrayClient $bad $main $exe) { throw "Accepted unrelated tray client for $key" }
  }
  $trayType=[StudioFixture.TaskbarWindow+NotificationSignals]
  $trayType::Shell=$mainHandle
  $tray=[StudioFixture.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id, $null)
  try {
    $tray.WatchTray([uint32]$other.Id)
    foreach ($case in 'outside','old-flyout','stale','input','denied','existing','flyout','retry','direct') {
      $trayType::RequireAttach=$case -eq 'retry'
      [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      $n++
      New-Marker "toast.show.$n"
      [void](Wait-ForMarker "toast.shown.$n")
      if ($case -eq 'existing') { [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false) }
      $fake::Foreground=$otherHandle
      $fake::Requests=0
      $fake::AllowFocus=$case -ne 'denied'
      $trayType::OverTray=$case -notin 'outside','old-flyout','flyout'
      $age=if ($case -eq 'stale') { 900 } else { 50 }
      $flyout=if ($case -eq 'old-flyout') { 800 } elseif ($case -eq 'flyout') { 75 } else { 0 }
      $tray.TrayFocus($otherHandle,$age,$flyout)
      if ($case -eq 'input') { $fake::LastAction++ }
      $expected=$case -in 'direct','flyout','existing','retry'
      if ($tray.RestoreTray($other.Id) -ne $expected -or $tray.HasTray -or $tray.RestoreTray($other.Id)) {
        throw "Tray result or replay for $case"
      }
      if ($expected -and $fake::Foreground -ne $mainHandle) { throw "Wrong tray target for $case" }
      if (!$expected -and $case -ne 'denied' -and $fake::Requests) { throw "Unexpected focus for $case" }
      if ($trayType::Attached -or ($case -eq 'retry' -and $fake::Requests -ne 2)) { throw "Unbalanced or missing focus retry for $case" }
      if ($case -in 'direct','flyout','retry') { [void](Wait-ForMarker "toast.hidden.$n") }
      else { Remove-FixtureShow $n }
      if ([IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw "Closed tray fixture for $case" }
    }
  } finally { $tray.Dispose(); $trayType::RequireAttach=$false; $fake::LastAction=1; $trayType::Shell=[IntPtr]::Zero }
  'PASS tray client identity, pinned and overflow restore, ordinary focus, stale input, denied focus, visible window and replay'
  foreach ($case in 'tray','already-visible','focus-moved','input-changed','focus-denied','paused','endpoint','owner','updating') {
    $n++
    New-Marker "toast.show.$n"
    [void](Wait-ForMarker "toast.shown.$n")
    $fake::Requests=0
    $fake::AllowFocus=$case -ne 'focus-denied'
    $fake::Foreground=$otherHandle
    $existing=$case -eq 'already-visible'
    $notice=$fake::NewNotice($other.Id,$otherHandle,$existing)
    if ($existing -and $notice.Confirm($main.Id)) { throw 'Pre-existing window accepted a close' }
    if ($case -eq 'input-changed') { $fake::LastAction++ }
    if ($case -eq 'focus-moved') {
      $fake::Foreground=$mainHandle
      $notice=$fake::NewNotice($other.Id,$otherHandle,$false)
      $fake::Foreground=[IntPtr]9876
    }
    $fake::Delay($notice,$main.Id)
    if (!$existing) { [void](Wait-ForMarker "toast.hidden.$n") }
    if ($case -eq 'paused') { New-Marker 'paused' }
    if ($case -eq 'endpoint') { $guard.endpoint=$false }
    if ($case -eq 'owner') { $guard.current=$false }
    if ($case -eq 'updating') { $cursor.Attempt='in-progress' }
    $cursor.PendingWindow=@{ Id=$other.Id; At=$notice.Shown; Handle=$otherHandle; Notice=$notice }
    Resolve-DreamSkinToastWindow @params
    $guard.current=$guard.endpoint=$true
    $cursor.Attempt=$null
    if ($case -eq 'paused') { [IO.File]::Delete((Join-Path $scratch 'paused')) }
    if ($case -in 'tray','already-visible') {
      if ($cursor.PendingWindow -or $fake::Requests -ne 1 -or $fake::Foreground -ne $mainHandle) {
        throw "No return for $case"
      }
      if ($existing) { Remove-FixtureShow $n }
    } else {
      if ($fake::Requests -ne [int]($case -eq 'focus-denied')) { throw "Unsafe foreground attempt for $case" }
      if ($cursor.PendingWindow) { $cursor.PendingWindow=$null; $notice.Dispose() }
      [void](Wait-ForMarker "toast.restored.$n")
      Remove-FixtureShow $n
    }
    if ([IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw "OS signals alone closed the $case window" }
  }
  "PASS shell return, existing windows, stale and repeated signals, changed input or focus, denied focus, pause, endpoint, owner, update; no close"
  # A newly discovered click client may have presented while its identity
  # was being checked. Exercise a real file signal and a real off-screen
  # frame. Simulate only the foreground policy, input and event delivery.
  foreach ($role in 'first','touched','no-offer','old-service') {
    $watch=[StudioFixture.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id,$logs)
    try {
      $offer=[DateTimeOffset]::UtcNow.AddSeconds(-20).UtcTicks
      $watch.SetJournal($null,$offer-10000,0)
      if ($role -eq 'no-offer') { $offer=0L }
      $watch.SetApplication('pkg','app','test.exe',$offer)
      $fake::Requests=0
      [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      $fresh=Start-Process -FilePath $exe -ArgumentList $role -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
      $children+=$fresh
      $hwnd=[IntPtr][long](Wait-ForMarker "$role.handle")
      [IO.File]::WriteAllText((Join-Path $day ("codex-desktop-test-" + $fresh.Id + '-t0-i1-000000-0.log')), '')
      $watch.Wait(800)
      if ($watch.TakeNewProcess() -ne $fresh.Id) { throw 'Missing cold discovery' }
      if ($role -eq 'touched') { $fake::LastAction++ }
      $fake::Foreground=$hwnd
      New-Marker "$role.show.1"
      [void](Wait-ForMarker "$role.shown.1")
      [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      $watch.WatchToast([uint32]$fresh.Id)
      $notice=$watch.CaptureSweep([uint32]$fresh.Id,$hwnd,[DateTimeOffset]::UtcNow)
      if (!$notice -or $notice.Delayed) { throw 'Sweep without preflight changed a window' }
      $born=$owner.StartTime
      if ($role -eq 'old-service') { $born=$born.AddSeconds(-1) }
      $watch.Arm($main,$owner,$fresh,$scratch,$owner.Id,$born)
      $watch.RefreshActivation($notice,$offer)
      if ($notice.Delayed -ne ($role -eq 'first') -or $notice.WindowsActivation -or $fake::Requests) {
        throw "Unexpected cold sweep behavior for $role"
      }
      if ($role -eq 'first') { [void](Wait-ForMarker "$role.hidden.1") }
      $notice.Dispose()
      if ($role -eq 'first') { [void](Wait-ForMarker "$role.restored.1") }
      elseif ([IO.File]::Exists((Join-Path $scratch "$role.hidden.1"))) { throw "Hid $role" }
      New-Marker "$role.dismiss.1"
      [void](Wait-ForMarker "$role.dismissed.1")
      if ([IO.File]::Exists((Join-Path $scratch "$role.closed.1"))) { throw "Closed $role" }
    } finally { $watch.Dispose() }
  }
  'PASS first-sweep hold and rollback, changed input, missing offer and stale service'
  # Reproduce a cold process visible before hook installation, then publish
  # the OS event pair on a later pump. Use real off-screen frame handles and
  # a mock foreground policy so an interactive desktop is never activated.
  $late=[StudioFixture.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id, $null)
  try {
    $cursor.Signals=$late
    $cursor.OfferedTicks=[DateTimeOffset]::UtcNow.AddSeconds(-113).UtcTicks
    $late.SetJournal($null,$cursor.OfferedTicks-10000000,0)
    foreach ($case in 'late','new-input','rejected','missing') {
      $n++
      $late.WatchToast(0)
      $late.Reads=0
      $late.Delivered=$false
      $fake::Requests=0
      $fake::AllowFocus=$case -ne 'rejected'
      $fake::Foreground=$otherHandle
      [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      New-Marker "toast.show.$n"
      [void](Wait-ForMarker "toast.shown.$n")
      [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      $late.WatchToast([uint32]$other.Id)
      $late.Arm($main,$owner,$other,$scratch,$owner.Id,$owner.StartTime)
      $notice=$late.CaptureSweep([uint32]$other.Id,$otherHandle,[DateTimeOffset]::UtcNow)
      if (!$notice -or $late.CaptureSweep([uint32]$main.Id,$otherHandle,$notice.Shown)) { throw 'Unverified sweep identity' }
      $cursor.PendingWindow=@{Id=$other.Id;At=$notice.Shown;Handle=$otherHandle;Notice=$notice}
      Resolve-DreamSkinToastWindow @params
      if ($late.Reads -ne 1 -or $notice.Delayed -or $notice.WindowsActivation -or $fake::Requests) { throw 'Unproved sweep changed focus' }
      if ($case -eq 'new-input') { $fake::LastAction++ }
      $late.Delivered=$case -ne 'missing'
      [void]$other.WaitForExit(45)
      for ($pass=0; $pass -lt 12 -and $cursor.PendingWindow; $pass++) {
        # Keep this assertion on the three fast reads. The separate delayed
        # delivery cases below cover the remaining four journal slots.
        if (([DateTimeOffset]::UtcNow-$notice.Shown).TotalMilliseconds -ge 205) { break }
        Resolve-DreamSkinToastWindow @params
        [void]$other.WaitForExit(11)
      }
      if ($case -eq 'late') {
        if ($cursor.PendingWindow -or $fake::Requests -ne 1 -or $fake::Foreground -ne $mainHandle -or
            !$notice.WindowsActivation) { throw 'No return after late Windows activation' }
        [void](Wait-ForMarker "toast.hidden.$n")
      } else {
        if ($fake::Requests -ne [int]($case -eq 'rejected') -or $notice.Delayed -or
            [IO.File]::Exists((Join-Path $scratch "toast.hidden.$n"))) { throw "Unconfirmed sweep affected $case, focus=$($fake::Requests), hidden=$($notice.Delayed), activation=$($notice.WindowsActivation), reads=$($late.Reads), pending=$([bool]$cursor.PendingWindow), same=$($cursor.PendingWindow.Notice -eq $notice), age=$(([DateTimeOffset]::UtcNow - $notice.Shown).TotalMilliseconds)" }
        $notice.Dispose()
        $cursor.PendingWindow=$null
        Remove-FixtureShow $n
      }
      if ($late.Reads -gt 3 -or [IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw "Unbounded or destructive retry for $case" }
    }
    "PASS late Windows evidence after missed SHOW, input change, denied focus, missing events and bounded retries"
  } finally { $late.Dispose(); $cursor.Signals=$null }
  # Delivery lag is not the difference between the two event timestamps.
  # Exercise the real SHOW hook, parent/process checks, rollback timer and
  # PS dispatcher. Only the OS event records and foreground are fixtures.
  $machine=[StudioFixture.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id,$null)
  # Keep the native owner checks in Resolve. At the CLI boundary use the
  # fixture's runtime paths and a single synthetic disappearing tag. The
  # real selection code must consume the right proof exactly once.
  $dispatch=@{calls=0}
  $engine=Get-DreamSkinRuntimeEnginePaths $scratch
  $state.nodePath=Join-Path $engine.Runtime 'node\node.exe'
  $state.injectorPath=Join-Path $engine.Scripts 'injector.mjs'
  $state.port=5555
  $selection=${function:Invoke-DreamSkinToastSelection}
  $tagHistory=@{tags=@{}}
  function Get-DreamSkinToastTags { return $tagHistory.tags.Clone() }
  function Invoke-DreamSkinNative {
    param($FilePath,$ArgumentList,[switch]$DiscardStderr)
    $dispatch.calls++
    $dispatch.args=@($ArgumentList)
  }
  function Invoke-DreamSkinToastSelection {
    param($Cursor,$Notice,$Browser,$Owner,$State,$Root,$Codex)
    & $selection $Cursor $Notice $Browser @{Path=$State.nodePath; HasExited=$Owner.HasExited} $State $Root $Codex
  }
  try {
    $cursor.Signals=$machine
    $cursor.OfferedTicks=[DateTimeOffset]::UtcNow.AddSeconds(-113).UtcTicks
    $cursor.ClickAt=$null
    $machine.SetJournal($null,$cursor.OfferedTicks-10000000,0)
    $machine.SetApplication('pkg','app','test.exe',$cursor.OfferedTicks)
    $machine.PairFixture=$true
    foreach ($case in 'tray-200','tray-500','tray-1000','existing-500','input-500','invalid-200','missing-2000','offer-1000') {
      $n++
      $delay=[int]$case.Split('-')[1]
      $existing=$case.StartsWith('existing-')
      $machine.WatchToast(0)
      $machine.Reads=0
      $machine.Delivered=$false
      $machine.InvalidPair=$case.StartsWith('invalid-')
      $dispatch.calls=0
      $proof=New-DreamSkinToastTarget $sampleOffer
      if (!$proof) { throw 'Missing fixture proof' }
      $cursor.ToastTags=@{([string]$n)=$true}
      $cursor.ToastTargets=@{([string]$n)=@{Proof=$proof;Expires=[DateTimeOffset]::UtcNow.AddMinutes(1)}}
      $lateOffer=$case.StartsWith('offer-')
      if ($lateOffer) {
        # The client wrote its earlier offer after SHOW. The tag already
        # vanished, so the original may return but navigation must abstain.
        $machine.SetJournal($null,$cursor.Started.UtcTicks,0)
        $cursor.ToastTargets=@{}
        $cursor.ToastTags=@{}
        $cursor.OfferedTicks=0L
        $cursor.NewOffers=0
      }
      $fake::Requests=0
      $fake::AllowFocus=$true
      $fake::Foreground=$otherHandle
      [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      if ($existing) {
        New-Marker "toast.show.$n"
        [void](Wait-ForMarker "toast.shown.$n")
        [void]$fake::UpdateWindows([uint32]::MaxValue,'test',$exe,$false)
      }
      $machine.WatchToast([uint32]$other.Id)
      $machine.Arm($main,$owner,$other,$scratch,$owner.Id,$owner.StartTime)
      if ($existing) { $machine.ExistingFocus($otherHandle) }
      else { Start-NotifyInvocation $n; New-Marker "toast.show.$n" }
      $limit=[DateTime]::UtcNow.AddMilliseconds(900)
      do { $machine.Wait(35) } while (!$machine.HasShow -and [DateTime]::UtcNow -lt $limit)
      $notice=$machine.TakeShow()
      if (!$notice -or $notice.WasVisible -ne $existing -or $notice.Delayed -eq $existing -or
          $notice.WindowsActivation -or $fake::Requests) { throw "Incorrect provisional state for $case" }
      $hidden='none'
      if (!$existing) {
        $ticks=[long](Wait-ForMarker "toast.hidden.$n")
        $hidden=[Math]::Round($ticks*1000.0/[Diagnostics.Stopwatch]::Frequency,1)
      }
      $cursor.PendingWindow=@{Id=$other.Id; At=$notice.Shown; Handle=$otherHandle; Notice=$notice}
      $changed=$false
      do {
        $age=([DateTimeOffset]::UtcNow-$notice.Shown).TotalMilliseconds
        $machine.Delivered=$age -ge $delay
        if ($lateOffer -and !$cursor.OfferedTicks -and $age -ge 190) {
          $line=$sampleOffer.Replace($issued,$notice.Shown.AddMilliseconds(-400).ToString('o'))
          [IO.File]::AppendAllText($log,$line+[Environment]::NewLine)
          $null=Read-DreamSkinUpdaterLog $cursor
          if (!$cursor.OfferedTicks -or !$cursor.NewOffers) { throw 'Late offer not observed by the pending cursor' }
        }
        if (!$changed -and $case.StartsWith('input-') -and $age -ge 350) { $fake::LastAction++; $changed=$true }
        Resolve-DreamSkinToastWindow @params
        if (!$machine.Delivered -and $fake::Requests) { throw "Premature activation for $case" }
        if (!$cursor.PendingWindow) { break }
        $machine.Wait($(if ($age -lt 120){12}elseif ($notice.CanReturn){16}else{$notice.ShellWait}))
      } while ($age -lt 1420)
      if ($case.StartsWith('tray-') -or $existing -or $lateOffer) {
        if ($dispatch.calls -ne [int](!$lateOffer) -or $cursor.ToastTargets.Count -or
            (!$lateOffer -and ($dispatch.args[1] -cne 'notification-selection' -or $dispatch.args[4] -cne $proof))) {
          throw "Wrong dispatch for $case, calls=$($dispatch.calls), remaining tickets=$($cursor.ToastTargets.Count)"
        }
        if ($cursor.PendingWindow -or $fake::Requests -ne 1 -or $fake::Foreground -ne $mainHandle -or
            !$notice.WindowsActivation -or [IO.File]::Exists((Join-Path $scratch "toast.restored.$n"))) {
          throw "Late evidence did not return to the original for $case, reads=$($machine.Reads)"
        }
        if ($existing) {
          if ([IO.File]::Exists((Join-Path $scratch "toast.hidden.$n"))) { throw 'Existing window hidden' }
          Remove-FixtureShow $n
        }
      } else {
        if ($notice.WindowsActivation -or $fake::Requests -or $dispatch.calls -or $fake::Foreground -ne $otherHandle) {
          throw "Unsafe foreground change for $case"
        }
        [void](Wait-ForMarker "toast.restored.$n")
        # A rollback must retire the missing tag. Otherwise the next offer
        # appears to add and remove tags at once and loses its destination.
        if ($cursor.PendingWindow) { Resolve-DreamSkinToastWindow @params }
        if ($cursor.PendingWindow -or $cursor.ToastTargets.Count -or $cursor.ToastTags.Count) {
          throw "Canceled notification blocked the next offer for $case"
        }
        $tagHistory.tags=@{'900'=$true}
        $cursor.OfferProof=New-DreamSkinToastTarget $sampleOffer
        $nextProof=$cursor.OfferProof
        $cursor.NewOffers=1
        Sync-DreamSkinToastTags $cursor 'fixture'
        $tagHistory.tags=@{}
        if (!$nextProof -or (Sync-DreamSkinToastTags $cursor 'fixture' -Activated) -cne $nextProof -or
            (Sync-DreamSkinToastTags $cursor 'fixture' -Activated)) { throw "Second notification lost or replayed for $case" }
        $notice.Dispose()
        $machine.Wait(35)
        if ($machine.HasShow) { throw "A rollback became a second activation for $case" }
        Remove-FixtureShow $n
      }
      if ($machine.Reads -gt 7 -or [IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) {
        throw "Excessive reads or destructive return for $case, reads=$($machine.Reads)"
      }
      "PASS Windows delivery $case, reads=$($machine.Reads), hidden ms=$hidden, focus requests=$($fake::Requests)"
    }
  } finally {
    ${function:Invoke-DreamSkinToastSelection}=$selection
    $machine.Dispose()
    $cursor.Signals=$null
    $cursor.ToastTargets=@{}
  }
  # An older tray client creates a fresh frame while its service relay is
  # still alive. The relay exits before SHOW. No real notifications, input,
  # journal writes or foreground changes are needed to exercise this path.
  $frame=Start-Process -FilePath $exe -ArgumentList preframe -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
  $children+=$frame
  $null=$frame.Handle
  [void](Wait-ForMarker 'preframe.started')
  $warmup=2340-[int]([DateTime]::Now-$frame.StartTime).TotalMilliseconds
  if ($warmup -gt 0) { [void]$frame.WaitForExit($warmup) }
  $prepared=[StudioFixture.TaskbarWindow+NotificationSignals]::new([uint32]$main.Id, $null)
  try {
    $fake::Requests=0
    $offer=[DateTimeOffset]::UtcNow.AddSeconds(-5).UtcTicks
    $prepared.SetJournal($null,$offer-10000000,0)
    $prepared.SetApplication('pkg','app','test.exe',$offer)
    $prepared.WatchToast([uint32]$frame.Id)
    $prepared.Arm($main,$owner,$frame,$scratch,$owner.Id,$owner.StartTime)
    $relay=Start-Process -FilePath $exe -ArgumentList relayOnly -WorkingDirectory $scratch -WindowStyle Hidden -PassThru
    $children+=$relay
    $null=$relay.Handle
    $stamp=$relay.StartTime.ToFileTimeUtc()
    New-Marker 'preframe.create'
    $handle=[IntPtr][long](Wait-ForMarker 'preframe.handle')
    $prepared.Wait(35)
    $seen=$prepared.GetType().GetField('preparedRelay',[Reflection.BindingFlags]'Instance,NonPublic')
    if (!$seen -or $seen.GetValue($prepared) -ne $stamp -or $prepared.HasShow -or $fake::Requests) {
      throw 'CREATE must only pin the exact live relay'
    }
    New-Marker 'relayOnly.exit'
    if (!$relay.WaitForExit(1800) -or $relay.ExitCode -ne 0) { throw 'The service relay did not exit cleanly' }
    $fake::Foreground=$handle
    New-Marker 'preframe.show.1'
    $prepared.Wait(800)
    $notice=$prepared.TakeShow()
    if (!$notice -or !$notice.Delayed -or $notice.WindowsActivation -or $fake::Requests) {
      throw 'Exited relay was not held safely on presentation'
    }
    $elapsedTicks=[long](Wait-ForMarker 'preframe.hidden.1')
    $notice.Dispose()
    [void](Wait-ForMarker 'preframe.restored.1')
    if (Test-Path -LiteralPath (Join-Path $scratch 'preframe.closed.1')) { throw 'Relay hint authorized a close' }
    New-Marker 'preframe.dismiss.1'
    [void](Wait-ForMarker 'preframe.dismissed.1')
    "PASS relay exited between CREATE and SHOW, restored without receipt, hide ms=$([math]::Round(1000*$elapsedTicks/[Diagnostics.Stopwatch]::Frequency,1))"
  } finally { $prepared.Dispose() }
  if ($guard.inquiries -ne 4) { throw "Unexpected identity lookup count $($guard.inquiries)" }
  "PASS native notification return, $Rounds shows, first includes negative tests, show-to-hide ms: $($elapsed -join ', ')"
} finally {
  if ($events) { $events.Dispose() }
  if ($owner) { $owner.Dispose() }
  if ($cursor -and $cursor.ToastProcess) { $cursor.ToastProcess.Dispose() }
  New-Marker 'stop'
  foreach ($child in $children) {
    if (!$child.WaitForExit(63000)) { throw 'Fixture did not exit' }
    if ($identity -and $child.Id -eq $identity.ProcessId -and (Test-DreamSkinToastServiceIdentity $identity)) {
      throw 'Retained an exited process'
    }
    $child.Dispose()
  }
  Assert-DreamSkinNoReparseComponents $scratch
  if ([IO.Path]::GetDirectoryName($scratch).TrimEnd('\') -ine [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or
      [IO.Path]::GetFileName($scratch) -cnotmatch '^studio-toast-[0-9a-f]{32}$') { throw 'Unsafe test path' }
  Remove-Item -LiteralPath $scratch -Recurse -Force
}
