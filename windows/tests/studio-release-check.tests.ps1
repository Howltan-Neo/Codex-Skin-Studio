[CmdletBinding()]
param([string]$Root)
$ErrorActionPreference = 'Stop'
if (!$Root) { $Root = Split-Path -Parent $PSScriptRoot }
. (Join-Path $Root 'scripts/check-update.ps1') -FunctionsOnly

$tagUrl = 'https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.4'
if ((Get-DreamSkinStableRedirectTag -StatusCode 302 -Location $tagUrl) -cne 'v1.9.4') { throw 'Stable tag was not parsed.' }
foreach ($bad in @(
    'https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.4-rc.1',
    'https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.4?x=1',
    'https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v01.9.4',
    'https://github.com.evil.test/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.4',
    'https://github.com/other/Codex-Skin-Studio/releases/tag/v1.9.4',
    '/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.4', '')) {
  $rejected = $false
  try { Get-DreamSkinStableRedirectTag -StatusCode 302 -Location $bad | Out-Null } catch { $rejected = $true }
  if (!$rejected) { throw "Invalid redirect was accepted: $bad" }
}
$rejected = $false
try { Get-DreamSkinStableRedirectTag -StatusCode 200 -Location $tagUrl | Out-Null } catch { $rejected = $true }
if (!$rejected) { throw 'A non-redirect response was accepted.' }

Add-Type -TypeDefinition @'
using System;
using System.Net;
public sealed class FakeReleaseResponse {
  public int StatusCode { get; set; }
  public WebHeaderCollection Headers { get; set; }
  public FakeReleaseResponse() { Headers = new WebHeaderCollection(); }
}
public sealed class FakeReleaseException : Exception {
  public FakeReleaseResponse Response { get; set; }
}
'@
$script:apiStatus = 200
$script:remaining = '0'
$script:headCalled = 0
function Invoke-RestMethod {
  if ($script:apiStatus -eq 200) { return @{ tag_name = 'v1.9.3' } }
  $response = [FakeReleaseResponse]::new()
  $response.StatusCode = $script:apiStatus
  $response.Headers['X-RateLimit-Remaining'] = $script:remaining
  $failure = [FakeReleaseException]::new()
  $failure.Response = $response
  throw $failure
}
function Invoke-DreamSkinLatestHead { $script:headCalled++; return 'v1.9.4' }
if ((Get-DreamSkinLatestReleaseTag -Headers @{}) -cne 'v1.9.3' -or $script:headCalled) { throw 'API success failed.' }
foreach ($status in @(403, 429)) {
  $script:apiStatus = $status
  if ((Get-DreamSkinLatestReleaseTag -Headers @{}) -cne 'v1.9.4') { throw "Fallback failed for $status." }
}
if ($script:headCalled -ne 2) { throw 'Fallback count incorrect.' }
foreach ($status in @(401, 404, 500)) {
  $script:apiStatus = $status
  $failed = $false
  try { Get-DreamSkinLatestReleaseTag -Headers @{} | Out-Null } catch { $failed = $true }
  if (!$failed) { throw "HTTP $status did not fail." }
}
$script:apiStatus = 403; $script:remaining = '3'
$failed = $false
try { Get-DreamSkinLatestReleaseTag -Headers @{} | Out-Null } catch { $failed = $true }
if (!$failed -or $script:headCalled -ne 2) { throw 'Non-rate-limit 403 was concealed.' }
$script:apiStatus = 429
function Invoke-DreamSkinLatestHead { throw 'HEAD unavailable' }
$failed = $false
try { Get-DreamSkinLatestReleaseTag -Headers @{} | Out-Null } catch { $failed = $true }
if (!$failed) { throw 'HEAD failure did not propagate.' }
'PASS stable latest redirect, API success, rate limits and failures'
