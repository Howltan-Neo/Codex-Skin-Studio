[CmdletBinding()]
param(
  [switch]$Json,
  [switch]$Interactive,
  [switch]$FunctionsOnly
)

$ErrorActionPreference = 'Stop'
$engineRoot = Split-Path -Parent $PSScriptRoot
$versionPath = Join-Path $engineRoot 'VERSION'
$repository = 'Howltan-Neo/Codex-Skin-Studio'
$releasePage = "https://github.com/$repository/releases/latest"
. (Join-Path $PSScriptRoot 'localization-windows.ps1')
$stateRoot = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'
$language = Resolve-DreamSkinLanguage -StateRoot $stateRoot

function Get-DreamSkinUpdateText {
  param([Parameter(Mandatory = $true)][string]$Key, [object[]]$FormatArguments = @())
  Get-DreamSkinText -Key $Key -Language $language -FormatArguments $FormatArguments
}

function ConvertTo-DreamSkinVersion {
  param([Parameter(Mandatory = $true)][string]$Value)
  $normalized = $Value.Trim()
  if ($normalized.StartsWith('v', [System.StringComparison]::OrdinalIgnoreCase)) {
    $normalized = $normalized.Substring(1)
  }
  if ($normalized -cnotmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw "Invalid release version: $Value"
  }
  $parsed = $null
  if (-not [version]::TryParse($normalized, [ref]$parsed)) {
    throw "Invalid release version: $Value"
  }
  return $parsed
}

function Get-DreamSkinStableRedirectTag {
  param([int]$StatusCode, [string]$Location)
  if ($StatusCode -notin @(301, 302, 307, 308) -or
      $Location -cnotmatch '^https://github\.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/(v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*))$') {
    throw 'GitHub latest release redirect was invalid.'
  }
  $tag = $Matches[1]
  [void](ConvertTo-DreamSkinVersion -Value $tag)
  return $tag
}

function Invoke-DreamSkinLatestHead {
  $request = [System.Net.HttpWebRequest]::Create($releasePage)
  $request.Method = 'HEAD'
  $request.UserAgent = 'CodexSkinStudio'
  $request.AllowAutoRedirect = $false
  $request.Timeout = 12000
  $response = $request.GetResponse()
  try {
    return Get-DreamSkinStableRedirectTag -StatusCode ([int]$response.StatusCode) -Location $response.Headers['Location']
  } finally { $response.Dispose() }
}

function Get-DreamSkinLatestReleaseTag {
  param([hashtable]$Headers)
  try {
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/releases/latest" `
      -Headers $Headers -Method Get -TimeoutSec 12
    if (-not $release.tag_name) { throw 'GitHub did not return a release tag.' }
    [void](ConvertTo-DreamSkinVersion -Value "$($release.tag_name)")
    return "$($release.tag_name)"
  } catch {
    $response = $_.Exception.Response
    if (!$response) { throw }
    $status = [int]$response.StatusCode
    $limited = $status -eq 429 -or ($status -eq 403 -and
      ($response.Headers['X-RateLimit-Remaining'] -ceq '0' -or $response.Headers['Retry-After']))
    if (!$limited) { throw }
    return Invoke-DreamSkinLatestHead
  }
}

function Show-DreamSkinUpdateResult {
  param([Parameter(Mandatory = $true)][object]$Result)
  Add-Type -AssemblyName System.Windows.Forms
  if ($Result.updateAvailable) {
    $choice = [System.Windows.Forms.MessageBox]::Show(
      ((Get-DreamSkinUpdateText -Key 'UpdateAvailable' -FormatArguments @($Result.latestVersion)) +
        [Environment]::NewLine + [Environment]::NewLine +
        (Get-DreamSkinUpdateText -Key 'UpdateQuestion')),
      (Get-DreamSkinUpdateText -Key 'UpdateTitle'),
      [System.Windows.Forms.MessageBoxButtons]::YesNo,
      [System.Windows.Forms.MessageBoxIcon]::Information
    )
    if ($choice -eq [System.Windows.Forms.DialogResult]::Yes) {
      Start-Process -FilePath $Result.releaseUrl | Out-Null
    }
    return
  }
  [void][System.Windows.Forms.MessageBox]::Show(
    (Get-DreamSkinUpdateText -Key 'UpToDate' -FormatArguments @($Result.currentVersion)),
    (Get-DreamSkinUpdateText -Key 'UpdateTitle'),
    [System.Windows.Forms.MessageBoxButtons]::OK,
    [System.Windows.Forms.MessageBoxIcon]::Information
  )
}

if ($FunctionsOnly) { return }

try {
  if (-not (Test-Path -LiteralPath $versionPath -PathType Leaf)) {
    throw "Installed version file is missing: $versionPath"
  }
  $currentText = ([System.IO.File]::ReadAllText($versionPath)).Trim()
  $current = ConvertTo-DreamSkinVersion -Value $currentText
  $headers = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'CodexSkinStudio' }
  $previousProtocol = [Net.ServicePointManager]::SecurityProtocol
  try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $releaseTag = Get-DreamSkinLatestReleaseTag -Headers $headers
  } finally {
    [Net.ServicePointManager]::SecurityProtocol = $previousProtocol
  }
  $latest = ConvertTo-DreamSkinVersion -Value $releaseTag
  $result = [pscustomobject]@{
    currentVersion = "v$currentText"
    latestVersion = "v$($latest.ToString())"
    updateAvailable = $latest -gt $current
    releaseUrl = $releasePage
  }
  if ($Json) { $result | ConvertTo-Json -Compress }
  if ($Interactive) { Show-DreamSkinUpdateResult -Result $result }
  if (-not $Json -and -not $Interactive) {
    Write-Host "$($result.currentVersion) -> $($result.latestVersion); update=$($result.updateAvailable)"
  }
} catch {
  if ($Json) {
    [pscustomobject]@{ error = $_.Exception.Message; releaseUrl = $releasePage } | ConvertTo-Json -Compress
  }
  if ($Interactive) {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show(
      ((Get-DreamSkinUpdateText -Key 'UpdateFailed') + [Environment]::NewLine +
        [Environment]::NewLine + $_.Exception.Message),
      (Get-DreamSkinUpdateText -Key 'UpdateTitle'),
      [System.Windows.Forms.MessageBoxButtons]::OK,
      [System.Windows.Forms.MessageBoxIcon]::Warning
    )
  }
  if (-not $Json -and -not $Interactive) { throw }
  exit 1
}
