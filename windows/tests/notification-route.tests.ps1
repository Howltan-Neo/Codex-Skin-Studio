[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
. (Join-Path (Split-Path $PSScriptRoot) 'scripts/common-windows.ps1')
. (Join-Path (Split-Path $PSScriptRoot) 'scripts/theme-windows.ps1')

# No real toasts, client, user conversations or app data. Verify the proof
# schema with the same local identity used by the renderer test.
$id='01234567-89ab-4cde-8fab-0123456789ab'
$instance='11111111-2222-4333-8444-555555555555'
$header=[DateTimeOffset]::UtcNow.ToString('o')+' info [desktop-notifications] show notification actionCount=0 kind='
$fields='["'+$instance+'","fixture","local","'+$id+'","'+$instance+'"'
$line=$header+'turn-complete notificationId=turn-'+$fields+']'
$proof=New-DreamSkinToastTarget $line
if ($proof -cnotmatch '^[A-F0-9]{96}$' -or !$proof -or (New-DreamSkinToastTarget $line) -ceq $proof) {
  throw 'Missing one-use digest'
}
$sha=[Security.Cryptography.SHA256]::Create()
try {
  $want=$sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($proof.Substring(0,32)+'local:'+$id))
  if ($proof.Substring(32) -cne [BitConverter]::ToString($want).Replace('-','')) { throw 'Wrong local thread' }
} finally { $sha.Dispose() }
if (!(New-DreamSkinToastTarget ($header+'question notificationId=async-question-'+$fields+',"fixture"]'))) {
  throw 'Question route not recognized'
}
foreach ($invalid in $line.Replace('"local"','"remote"'), $line.Replace('actionCount=0','actionCount=1'),
   $line.Replace($id,'bad'), $line.Replace($id,[guid]::Empty.ToString()), ($line+' extra'), ($line+'x'*8200),
   $line.Replace('turn-complete','permission'), $line.Replace('notificationId=turn-','notificationId=other-')) {
  if (New-DreamSkinToastTarget $invalid) { throw 'Ambiguous or unsupported notification was accepted' }
}
if (Get-DreamSkinToastTags 'not-the-client') { throw 'Unexpected application queried' }
$fixture=@{ history=@{}; reads=0; forwarded=0 }
function Get-DreamSkinToastTags { param($Application) $fixture.reads++; return $fixture.history }
$cursor=@{}
$application='fixture-app'
Sync-DreamSkinToastTags $cursor $application -Baseline
for($i=0;$i -lt 100;$i++){Sync-DreamSkinToastTags $cursor $application}
if ($fixture.reads -ne 1) { throw 'Idle history polling' }
function Set-FixtureOffers($Tags,$Count=1) {
  $fixture.history=$Tags; $cursor.NewOffers=$Count; $cursor.OfferProof=$proof
  Sync-DreamSkinToastTags $cursor $application
}
function Resolve-FixtureTag($Tags){
  $fixture.history=$Tags
  Sync-DreamSkinToastTags $cursor $application -Activated
}
Set-FixtureOffers @{'41'=$true}
if ((Resolve-FixtureTag @{}) -cne $proof -or (Resolve-FixtureTag @{})) { throw 'Route missing or replayed' }
Set-FixtureOffers @{'42'=$true}
$cursor.RequiredTag='43'
if (Resolve-FixtureTag @{}) { throw 'Tag mismatch' }
Set-FixtureOffers @{'43'=$true;'44'=$true}
if (Resolve-FixtureTag @{}) { throw 'Multiple tags were guessed' }
Set-FixtureOffers @{'45'=$true} 2
if (Resolve-FixtureTag @{}) { throw 'Multiple offers were guessed' }
Set-FixtureOffers @{'46'=$true}
$cursor.ToastTargets['46'].Expires=[DateTimeOffset]::UtcNow.AddMinutes(-1)
if (Resolve-FixtureTag @{}) { throw 'Expired target used' }
Set-FixtureOffers @{'47'=$true}
$cursor.Attempt='updating'
if (Resolve-FixtureTag @{}) { throw 'Update in progress' }
$cursor.Attempt=$null
Set-FixtureOffers @{'48'=$true}
if (Resolve-FixtureTag $null) { throw 'Inaccessible history treated as a confirmed removal' }
if ($cursor.ToastTargets.Count) { throw 'Stale identities retained' }
'PASS local notification tickets, unique tags, bounded lookups, expiry, ambiguity, update and replay rejection'

# Recovery from a canceled SHOW must only subtract old, missing tags.
# Keep another live notification clickable. Don't consume a new arrival
# whose client journal entry hasn't reached the watcher yet.
$fixture.history=@{}
Sync-DreamSkinToastTags $cursor $application -Baseline
$first=New-DreamSkinToastTarget $line
$cursor.NewOffers=1; $cursor.OfferProof=$first
$fixture.history=@{'101'=$true}
Sync-DreamSkinToastTags $cursor $application
Set-FixtureOffers @{'101'=$true;'102'=$true}
$fixture.history=@{'102'=$true;'103'=$true}
$before=$fixture.reads
if (Remove-DreamSkinDismissedToastTags $cursor $application) { throw 'Removal returned a click' }
if ($fixture.reads -ne $before+1 -or $cursor.ToastTags.Count -ne 1 -or !$cursor.ToastTags.ContainsKey('102') -or
    $cursor.ToastTargets.Count -ne 1 -or $cursor.ToastTargets['102'].Proof -cne $proof) { throw 'Canceled offer corrupted unrelated tags' }
$third=New-DreamSkinToastTarget $line
$cursor.NewOffers=1; $cursor.OfferProof=$third
Remove-DreamSkinDismissedToastTags $cursor $application
if ($fixture.reads -ne $before+1) { throw 'Read history across an unprocessed offer' }
Sync-DreamSkinToastTags $cursor $application
if ((Resolve-FixtureTag @{'102'=$true}) -cne $third -or (Resolve-FixtureTag @{}) -cne $proof) {
  throw 'An unrelated live tag or a concurrent arrival was lost'
}
Set-FixtureOffers @{'104'=$true}
$fixture.history=$null
Remove-DreamSkinDismissedToastTags $cursor $application
if ($cursor.ToastTargets.Count -or $null -ne $cursor.ToastTags) { throw 'Inaccessible history left an actionable target' }
$before=$fixture.reads
Remove-DreamSkinDismissedToastTags $cursor $application
if ($fixture.reads -ne $before) { throw 'Read history without a live ticket' }
'PASS canceled activation clears only missing tags and preserves subsequent unique offers'

# Exercise the actual dispatch, including the last-second ownership and input
# checks. The CLI is a test double: do not connect to a running application.
$fixture.history=@{}
Sync-DreamSkinToastTags $cursor $application -Baseline
function Test-DreamSkinUpdateSessionCurrent { return !$fixture.disconnected }
function Test-DreamSkinToastEndpoint { return !$fixture.untrusted }
function Invoke-DreamSkinNative {
  param($FilePath,$ArgumentList,[switch]$DiscardStderr)
  $fixture.forwarded++
  $fixture.last=@($ArgumentList)
  $fixture.executable=$FilePath
}
$engine=Get-DreamSkinRuntimeEnginePaths $PSScriptRoot
$node=Join-Path $engine.Runtime 'node\node.exe'
$state=@{port=5555;browserId='test-browser';nodePath=$node;injectorPath=(Join-Path $engine.Scripts 'injector.mjs')}
$owner=@{Path=$node;HasExited=$false}
$browser=@{HasExited=$false}
$client=@{AppUserModelId=$application}
$i=50
foreach ($case in 'unconfirmed','stale-receipt','delivered','wrong-tag','disconnected','untrusted',
                  'input','timeout','wrong-owner','exited','valid') {
  $i++
  $now=[DateTimeOffset]::UtcNow
  $notice=@{ProcessId=777;ActivatedTicks=$now.UtcTicks;Shown=$now;InputUnchanged=($case -ne 'input')
            WindowsActivation=($case -ne 'unconfirmed')}
  $cursor.ToastInvocation=@{Id=777;Born=$now.UtcTicks;Tag=[string]$i}
  $cursor.ClickAt=$null
  $fixture.disconnected=$case -eq 'disconnected'
  $fixture.untrusted=$case -eq 'untrusted'
  $owner.Path=$node
  $browser.HasExited=$case -eq 'exited'
  switch ($case) {
    'delivered' { $cursor.ClickAt=$now.AddMilliseconds(-2) }
    'stale-receipt' { $cursor.ClickAt=$now.AddSeconds(-20) }
    'wrong-tag' { $cursor.ToastInvocation.Tag='999' }
    'timeout' { $notice.Shown=$now.AddSeconds(-2) }
    'wrong-owner' { $owner.Path=$state.injectorPath }
  }
  Set-FixtureOffers @{([string]$i)=$true}
  $fixture.history=@{}
  $before=$fixture.forwarded
  Invoke-DreamSkinToastSelection $cursor $notice $browser $owner $state $PSScriptRoot $client
  Invoke-DreamSkinToastSelection $cursor $notice $browser $owner $state $PSScriptRoot $client
  $expect=[int]($case -in @('valid','stale-receipt'))
  if ($fixture.forwarded-$before -ne $expect) { throw "Unexpected selection count for $case" }
  if ($expect -and ($fixture.executable -ine $node -or $fixture.last.Count -ne 6 -or
      $fixture.last[1] -cne 'notification-selection' -or $fixture.last[4] -cne $proof -or
      ([string]::Join(' ',$fixture.last)).Contains($id))) { throw "Incorrect dispatch for $case" }
  $null=Sync-DreamSkinToastTags $cursor $application -Activated
}
'PASS checked selection dispatch, distinct activation, stale receipt, interruption, ownership and expiry'
