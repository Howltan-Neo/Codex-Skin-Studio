[CmdletBinding()]
param(
  [ValidateRange(3, 20)][int]$Rounds = 3,
  [switch]$IncludeManagerTests
)

$ErrorActionPreference = 'Stop'
$windows = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $windows
$workspace = Join-Path $windows 'dev\with-build-workspace.ps1'
$project = Join-Path $windows 'theme-manager\Tests\DreamSkin.ThemeManager.Tests.csproj'

function Get-PathSnapshot {
  foreach ($entry in @(
    @{ Root = [Microsoft.Win32.Registry]::CurrentUser; Key = 'Environment'; Scope = 'User' }
    @{ Root = [Microsoft.Win32.Registry]::LocalMachine; Key = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'; Scope = 'Machine' }
  )) {
    $key = $entry.Root.OpenSubKey($entry.Key, $false)
    if (!$key) { throw "Cannot inspect $($entry.Scope) environment" }
    try {
      $kind = $null
      if ($key.GetValueNames() -contains 'Path') {
        $kind = $key.GetValueKind('Path')
        if ($kind -notin 'String', 'ExpandString') { throw "Unexpected $($entry.Scope) Path type" }
      }
      $raw = $key.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
      [pscustomobject]@{ Scope = $entry.Scope; Kind = $kind; Raw = $raw }
    } finally { $key.Dispose() }
  }
}

function Assert-PathUnchanged($Before) {
  $after = @(Get-PathSnapshot)
  foreach ($i in 0, 1) {
    if ($Before[$i].Kind -ne $after[$i].Kind -or
        ![string]::Equals($Before[$i].Raw, $after[$i].Raw, [StringComparison]::Ordinal)) {
      throw "$($after[$i].Scope) Path value or type changed. Stopping without writing the registry."
    }
  }
}

function Get-BuildEnvironment {
  $saved = @{}
  foreach ($name in 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH','DOTNET_CLI_HOME','DOTNET_GENERATE_ASPNET_CERTIFICATE',
                    'DOTNET_BUNDLE_EXTRACT_BASE_DIR','TEMP','TMP','Path') {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name)
  }
  return $saved
}

function Assert-BuildEnvironment($Before) {
  foreach ($name in $Before.Keys) {
    if (![string]::Equals($Before[$name], [Environment]::GetEnvironmentVariable($name), [StringComparison]::Ordinal)) {
      throw "Process environment not restored: $name"
    }
  }
}

# Exercise entrypoints with stand-ins only. Never run an unguarded SDK control.
function Test-EntryGuards {
  param($Folder)
  $probeFile = Join-Path $Folder 'fake-probe.ps1'
  @'
if ($args[0] -ne '--list-sdks' -or $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -cne 'false') {
  throw 'SDK discovery was not guarded'
}
throw 'expected guarded probe failure'
'@ | Set-Content -LiteralPath $probeFile
  function Get-Command($Name, $ErrorAction) {
    if ($Name -ne 'dotnet.exe') { throw 'Unexpected discovery' }
    [pscustomobject]@{ Source = $probeFile }
  }

  $savedFlag = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
  $savedExe = $env:DOTNET
  $savedOptions = $env:NODE_OPTIONS
  $PSNativeCommandUseErrorActionPreference = $false
  try {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $null
    try {
      & (Join-Path $windows 'app\build-manager.ps1') -SkipWindowsTests -Installed -OutputDirectory $Folder
      throw 'Expected discovery failure'
    } catch {
      if ($_.Exception.Message -cne 'expected guarded probe failure') { throw }
    }
    if ($null -ne $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH) { throw 'Probe leaked its guard' }

    # Substitute Node for the SDK and exit before loading a project.
    $env:DOTNET = (Microsoft.PowerShell.Core\Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
    $hook = Join-Path $Folder 'probe.cjs'
    @'
if (process.argv.includes("-p:PublishSingleFile=true")) {
  process.exit(process.env.DOTNET_ADD_GLOBAL_TOOLS_TO_PATH === "false" ? 37 : 38);
}
'@ | Set-Content -LiteralPath $hook -Encoding ascii
    $env:NODE_OPTIONS = '--require="' + $hook.Replace('\','/') + '"'
    & node.exe (Join-Path $repoRoot 'tools\build-theme-manager.mjs')
    if ($LASTEXITCODE -ne 37) { throw 'Theme publisher guard or exit code failed' }
  } finally {
    $env:NODE_OPTIONS = $savedOptions
    $env:DOTNET = $savedExe
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $savedFlag
  }
}

$initial = Get-BuildEnvironment
$baseline = @(Get-PathSnapshot)
try {
  $failure = @{}
  try {
    & $workspace {
      param($folder)
      $failure.path = $folder
      Test-EntryGuards $folder
      throw 'expected scratch failure'
    }
  } catch {
    if ($_.Exception.Message -cne 'expected scratch failure') { throw }
  }
  if (!$failure.path -or (Test-Path -LiteralPath $failure.path)) { throw 'Failed run leaked its scratch directory' }
  Assert-BuildEnvironment $initial
  Assert-PathUnchanged $baseline
  Write-Host 'PASS: manager discovery, Node publisher, failure cleanup and environment restoration.'

  $homes = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
  foreach ($round in 1..$Rounds) {
    $before = @(Get-PathSnapshot)
    try {
      & $workspace {
        param($folder)
        $homePath = $env:DOTNET_CLI_HOME
        if ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -cne 'false' -or
            $homePath -ne (Join-Path $folder 'dotnet-home') -or (Test-Path -LiteralPath $homePath) -or
            !$homes.Add($homePath)) { throw 'Expected guarded fresh CLI home before probing SDK' }
        $sdk = & dotnet.exe --version
        if ($LASTEXITCODE) { throw 'SDK version probe failed' }
        $artifacts = Join-Path $folder 'artifacts'
        & dotnet.exe build $project -c Release --artifacts-path $artifacts --disable-build-servers --verbosity quiet
        if ($LASTEXITCODE) { throw 'Theme manager test build failed' }
        $dll = Join-Path $artifacts 'bin\DreamSkin.ThemeManager.Tests\release\DreamSkin.ThemeManager.Tests.dll'
        Push-Location $folder
        try {
          $report = & dotnet.exe $dll
          if ($LASTEXITCODE -or $report[-1] -notmatch '^\d+ checks passed\.$') { throw 'Theme manager tests failed' }
        } finally { Pop-Location }
        # Optional on desktop Windows: these tests require native media decoders.
        if ($IncludeManagerTests) {
          $managerProject = Join-Path $windows 'app\CodexDreamSkin.Manager.Tests\CodexDreamSkin.Manager.Tests.csproj'
          & dotnet.exe build $managerProject -c Release --artifacts-path $artifacts --disable-build-servers --verbosity quiet
          if ($LASTEXITCODE) { throw 'Studio manager test build failed' }
          $managerDll = Join-Path $artifacts 'bin\CodexDreamSkin.Manager.Tests\release\CodexDreamSkin.Manager.Tests.dll'
          $managerReport = & dotnet.exe $managerDll
          if ($LASTEXITCODE) { throw 'Studio manager tests failed' }
          Write-Host "Studio manager: $(@($managerReport -match '^PASS ').Count) PASS lines."
        }
        $sdkHome = Join-Path $homePath '.dotnet'
        if (!(Test-Path -LiteralPath $sdkHome) -or
            ($sdk -match '^8\.' -and !(Test-Path -LiteralPath (Join-Path $sdkHome "$sdk.dotnetFirstUseSentinel"))) -or
            (Get-ChildItem -LiteralPath $sdkHome -Force -Filter '*.toolpath.sentinel')) {
          throw 'Missing SDK first-use marker or unexpected tool-path first-run sentinel'
        }
        Write-Host "Round $round, SDK $sdk, $($report[-1])"
      }
    } finally {
      Assert-PathUnchanged $before
      Assert-BuildEnvironment $initial
    }
    Write-Host "Round $round PASS: raw user and machine Path values and types identical."
  }
  foreach ($dir in $homes) {
    if (Test-Path -LiteralPath (Split-Path -Parent $dir)) { throw 'Scratch directory retained' }
  }
} finally {
  Assert-PathUnchanged $baseline
  Assert-BuildEnvironment $initial
}
