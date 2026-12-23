[CmdletBinding()]
param(
  [string]$OutputDirectory,
  [string]$DesktopOutput,
  [string]$StudioSceneEngine,
  [switch]$Installed,
  [switch]$SkipWindowsTests
)

$ErrorActionPreference = 'Stop'
$windowsRoot = Split-Path -Parent $PSScriptRoot
$OutputDirectory = if ($OutputDirectory) {
  [System.IO.Path]::GetFullPath($OutputDirectory)
} elseif ($Installed) {
  Join-Path $windowsRoot 'dist\installer'
} else {
  Join-Path $windowsRoot 'dist'
}
$project = Join-Path $PSScriptRoot 'CodexDreamSkin.Manager\CodexDreamSkin.Manager.csproj'

function Get-ManagerDotNet {
  $installed = Get-Command dotnet.exe -ErrorAction SilentlyContinue
  $candidates = @()
  if ($null -ne $installed) {
    $candidates += $installed.Source
  }

  foreach ($programFiles in @(
      [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::ProgramFiles),
      [System.Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) {
    $candidates += Join-Path $programFiles 'dotnet\dotnet.exe'
  }

  foreach ($candidate in $candidates | Select-Object -Unique) {
    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
    $sdks = & $candidate --list-sdks
    if (@($sdks | Where-Object { $_ -match '^8\.' }).Count -gt 0) {
      return $candidate
    }
  }

  $cacheRoot = Join-Path (
    [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::UserProfile)
  ) '.cache\codex-runtimes'
  $candidate = Get-ChildItem -LiteralPath $cacheRoot -Directory -Filter 'dotnet-sdk-8.*' `
    -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'dotnet.exe' } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
    Select-Object -First 1
  if ($candidate) { return $candidate }
  throw 'A .NET 8 SDK is required to build Codex Dream Skin Manager.'
}

function Get-ManagerNode {
  $node = Get-Command node.exe -ErrorAction SilentlyContinue
  if ($null -eq $node) { throw 'Node.js 22 or newer is required for the bundled runtime.' }
  $versionText = (& $node.Source --version).TrimStart('v')
  $version = [version]$versionText
  if ($version.Major -lt 22) { throw "Node.js 22 or newer is required; found $versionText." }
  return [pscustomobject]@{ Path = $node.Source; Version = $versionText }
}

& (Join-Path $windowsRoot 'dev\with-dotnet-env.ps1') {
$dotnet = Get-ManagerDotNet
$node = $null
$runtimeProperties = @()
if ($Installed) {
  $runtimeProperties += '-p:StudioInstalled=true'
} else {
  $node = Get-ManagerNode
  $cache = Join-Path $env:LOCALAPPDATA 'CodexSkinStudio\build-cache'
  New-Item -ItemType Directory -Path $cache -Force | Out-Null
  $nodeLicense = Join-Path $cache "node-v$($node.Version)-LICENSE.txt"
  if (-not (Test-Path -LiteralPath $nodeLicense -PathType Leaf)) {
    $licenseUrl = "https://raw.githubusercontent.com/nodejs/node/v$($node.Version)/LICENSE"
    Invoke-WebRequest -Uri $licenseUrl -OutFile $nodeLicense -UseBasicParsing -TimeoutSec 30
  }
  if ((Get-Item -LiteralPath $nodeLicense).Length -lt 1000) {
    throw 'The downloaded Node.js license file is incomplete.'
  }
  $runtimeProperties += @("-p:NodeExe=$($node.Path)", "-p:NodeLicense=$nodeLicense")
}

if (-not $SkipWindowsTests) {
  & powershell.exe -NoProfile -ExecutionPolicy RemoteSigned `
    -File (Join-Path $windowsRoot 'tests\run-tests.ps1')
  if ($LASTEXITCODE -ne 0) { throw 'Windows regression tests failed.' }
}

$buildTemp = [IO.Path]::GetFullPath($env:TEMP).TrimEnd([IO.Path]::DirectorySeparatorChar)
$staging = Join-Path $buildTemp ('codex-dream-skin-manager-publish-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging -Force | Out-Null
try {
  if ($StudioSceneEngine) {
    $StudioSceneEngine = (Resolve-Path -LiteralPath $StudioSceneEngine -ErrorAction Stop).ProviderPath
  } else {
    $archivePath = Join-Path $staging 'webwallgl-3.1.1.tgz'
    Invoke-WebRequest -Uri 'https://registry.npmjs.org/webwallgl/-/webwallgl-3.1.1.tgz' `
      -OutFile $archivePath -UseBasicParsing -TimeoutSec 45
    $sha512 = [Security.Cryptography.SHA512]::Create()
    $archiveStream = [IO.File]::OpenRead($archivePath)
    try { $actual = [Convert]::ToBase64String($sha512.ComputeHash($archiveStream)) }
    finally { $archiveStream.Dispose(); $sha512.Dispose() }
    if ($actual -cne 'ATab0jDEWFMyMRBlrb8Dk3yFbCruS8uJ/yuH7UzOcpjoKPa0M5jZRssmxtKZ9vi1I3a3Wk4ySW5uErFhuL/Gdg==') {
      throw 'WebWallGL package integrity check failed.'
    }
    & tar.exe -xzf $archivePath -C $staging 'package/webwallgl.global.min.js'
    if ($LASTEXITCODE -ne 0) { throw 'Could not extract the verified scene renderer.' }
    $StudioSceneEngine = Join-Path $staging 'package/webwallgl.global.min.js'
  }
  $expectedEngine = '469e79fb50ba2991ce1e26af967ccffb797c8937fa927fce148e9340dae85d43'
  if ((Get-FileHash -LiteralPath $StudioSceneEngine -Algorithm SHA256).Hash -ine $expectedEngine) {
    throw 'Expected the pinned WebWallGL 3.1.1 bundle.'
  }
  & $dotnet clean $project `
    --configuration Release `
    --runtime win-x64 @runtimeProperties
  if ($LASTEXITCODE -ne 0) { throw '.NET clean failed.' }

  & $dotnet restore $project @runtimeProperties
  if ($LASTEXITCODE -ne 0) { throw '.NET restore failed.' }

  & $dotnet publish $project `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --no-restore `
    --output $staging `
    @runtimeProperties `
    "-p:StudioSceneEngine=$StudioSceneEngine" `
    '-p:PublishSingleFile=true' `
    '-p:IncludeNativeLibrariesForSelfExtract=true'
  if ($LASTEXITCODE -ne 0) { throw '.NET publish failed.' }

  $publishedExe = Join-Path $staging 'CodexSkinStudioManager.exe'
  if (-not (Test-Path -LiteralPath $publishedExe -PathType Leaf)) {
    throw 'Single-file publish did not produce CodexSkinStudioManager.exe.'
  }
  if (!$Installed) {
    $selfTest = Start-Process -FilePath $publishedExe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
    if ($selfTest.ExitCode -ne 0) {
      throw "Published manager self-test failed with exit code $($selfTest.ExitCode)."
    }
  }

  New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
  if ($Installed) {
    # Setup runs the installed executable's self-test once the complete engine exists.
    $sceneOutput = Join-Path $OutputDirectory 'studio-scene'
    New-Item -ItemType Directory -Path $sceneOutput -Force | Out-Null
    Copy-Item -LiteralPath $StudioSceneEngine -Destination (Join-Path $sceneOutput 'webwallgl.global.min.js') -Force
  }
  $outputExe = Join-Path ([System.IO.Path]::GetFullPath($OutputDirectory)) 'CodexSkinStudioManager.exe'
  Copy-Item -LiteralPath $publishedExe -Destination $outputExe -Force
  $hash = Get-FileHash -Algorithm SHA256 -LiteralPath $outputExe
  [System.IO.File]::WriteAllText(
    "$outputExe.sha256",
    "$($hash.Hash.ToLowerInvariant())  CodexSkinStudioManager.exe`r`n",
    [System.Text.UTF8Encoding]::new($false))

  $sceneNotice = Join-Path $windowsRoot 'studio-scene\licenses\SCENE-SOURCE-NOTICE.txt'
  Copy-Item -LiteralPath $sceneNotice -Destination $OutputDirectory -Force

  if ($DesktopOutput) {
    $desktopPath = [System.IO.Path]::GetFullPath($DesktopOutput)
    $desktopDirectory = Split-Path -Parent $desktopPath
    New-Item -ItemType Directory -Path $desktopDirectory -Force | Out-Null
    Copy-Item -LiteralPath $outputExe -Destination $desktopPath -Force
    Copy-Item -LiteralPath $sceneNotice -Destination $desktopDirectory -Force
  }

  [pscustomobject]@{
    output = $outputExe
    desktopOutput = if ($DesktopOutput) { [System.IO.Path]::GetFullPath($DesktopOutput) } else { $null }
    bytes = (Get-Item -LiteralPath $outputExe).Length
    sha256 = $hash.Hash.ToLowerInvariant()
    nodeVersion = if ($node) { $node.Version } else { $null }
    dotnet = $dotnet
  } | ConvertTo-Json -Depth 4
} finally {
  if (Test-Path -LiteralPath $staging) {
    $cleanup = Get-Item -LiteralPath $staging -Force
    if ($cleanup.Parent.FullName -ieq $buildTemp -and $cleanup.Name -cmatch '^codex-dream-skin-manager-publish-[a-f0-9]{32}$' -and
        0 -eq ($cleanup.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
      Remove-Item -LiteralPath $cleanup.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
  }
}
}
