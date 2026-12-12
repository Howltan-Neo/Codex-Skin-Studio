$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/common-windows.ps1')
$state = [pscustomobject]@{codexVersion='26.1201.5006.0';codexPackageFamilyName='OpenAI.Codex_test'}
$older = [pscustomobject]@{Version='26.1101.1.0';PackageFamilyName='OpenAI.Codex_test'}
$newer = [pscustomobject]@{Version='26.1209.2770.0';PackageFamilyName='OpenAI.Codex_test'}
$other = [pscustomobject]@{Version='99.0.0.0';PackageFamilyName='Other'}
$result=Get-DreamSkinInstalledCodexUpdate -State $state -Installs @($older,$newer,$other)
if (!$result.available -or $result.runningVersion -ne '26.1201.5006.0' -or $result.installedVersion -ne '26.1209.2770.0') {throw 'Newer registered package was not reported.'}
if ((Get-DreamSkinInstalledCodexUpdate -State $state -Installs @($older,$other)).available) {throw 'Older or unrelated package was reported.'}
if ((Get-DreamSkinInstalledCodexUpdate -State $state -Installs @()).available) {throw 'Unknown package state was reported as an update.'}
$state.codexVersion='invalid'
if ((Get-DreamSkinInstalledCodexUpdate -State $state -Installs @($newer)).available) {throw 'Invalid running version was reported.'}
'Codex update detection passed.'
