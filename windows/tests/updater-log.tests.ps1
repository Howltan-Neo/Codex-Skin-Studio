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
  $failedLine = (Make-Line $new ([DateTimeOffset]::UtcNow)).Replace('outcome=accepted', 'outcome=failed')
  [IO.File]::AppendAllText($log, $failedLine)
  if (Read-DreamSkinUpdaterLog -Cursor $cursor) { throw 'Failed update remained active.' }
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
} finally {
  Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction Stop
}
