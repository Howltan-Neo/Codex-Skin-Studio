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
  function Get-CimInstance {
    param($ClassName, $Filter, $ErrorAction)
    $guard.inquiries++
    if ($Filter -eq "ProcessId=$($other.Id)") {
      $cmd = '"' + $exe + '"'
      if ($guard.fromNotification) { $cmd += ' type=click&tag=42' }
      return @{ProcessId=$other.Id; ParentProcessId=$PID; SessionId=$other.SessionId
        ExecutablePath=$exe; CommandLine=$cmd; CreationDate=$other.StartTime}
    }
    if ($Filter -eq "ProcessId=$PID") {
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
    [void](Wait-ForMarker "relay$n.handle")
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
    if (!$cursor.PendingWindow.Notice.Delayed) { throw 'A proven WPN reactivation was not covered' }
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
  $restored=$events.TakeShow()
  if ($pending.Delayed -or !$restored -or $restored.Delayed -or $pending.Confirm($main.Id) -or
      [IO.File]::Exists((Join-Path $scratch "toast.closed.$n"))) { throw 'Unconfirmed window stayed hidden or was closed' }
  $restored.Dispose()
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
    $body=$body.Replace('private long ReadShell(DateTimeOffset shown) {',@"
      public int Reads;
      public bool Delivered;
      private long ReadShell(DateTimeOffset shown) {
        Reads++;
        return Delivered ? shown.UtcTicks : 0;
      }
      private long ProductionReadShell(DateTimeOffset shown) {
"@)
    if ($body.Contains('extern bool SetForegroundWindow') -or !$body.Contains('static int Requests')) { throw 'Fixture must not change desktop focus' }
    $compiler=Get-DreamSkinTaskbarCompilerOptions
    Add-Type @compiler -TypeDefinition $body
  }
  $fake=[StudioFixture.TaskbarWindow]
  $cursor.Signals=$null
  $events.Dispose()
  $events=$null
  $type::ResetToastCandidate()
  # The original was minimized earlier. Restore it off-screen without activation.
  New-Marker 'resume'
  [void](Wait-ForMarker 'resumed')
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
  if ($guard.inquiries -ne 4) { throw "Unexpected identity lookup count $($guard.inquiries)" }
  "PASS native notification return, $Rounds shows, first includes negative tests, show-to-hide ms: $($elapsed -join ', ')"
} finally {
  if ($events) { $events.Dispose() }
  if ($owner) { $owner.Dispose() }
  if ($cursor -and $cursor.ToastProcess) { $cursor.ToastProcess.Dispose() }
  New-Marker 'stop'
  foreach ($child in $children) {
    if (!$child.WaitForExit(38000)) { throw 'Fixture did not exit' }
    $child.Dispose()
  }
  Assert-DreamSkinNoReparseComponents $scratch
  if ([IO.Path]::GetDirectoryName($scratch).TrimEnd('\') -ine [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or
      [IO.Path]::GetFileName($scratch) -cnotmatch '^studio-toast-[0-9a-f]{32}$') { throw 'Unsafe test path' }
  Remove-Item -LiteralPath $scratch -Recurse -Force
}
