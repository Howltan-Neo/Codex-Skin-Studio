[CmdletBinding()]
param([Parameter(Mandatory=$true)][scriptblock]$Action)

# A lease lives outside its scratch tree so another build can distinguish an
# abandoned run from a concurrent one, even after the owner was terminated.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$work = Join-Path $repo '.studio-work'
. (Join-Path $repo 'windows\scripts\theme-windows.ps1')

function Remove-StudioScratchTree {
  param([string]$Path, [string]$Parent)
  $tree = [IO.Path]::GetFullPath($Path)
  if ([IO.Path]::GetDirectoryName($tree) -ine [IO.Path]::GetFullPath($Parent)) { throw 'Invalid scratch parent.' }
  Assert-DreamSkinNoReparseComponents $tree
  # Enumerate one level at a time. Never enter a directory link.
  $queue = [Collections.Generic.Stack[string]]::new()
  $queue.Push($tree)
  while ($queue.Count) {
    foreach ($child in Get-ChildItem -Force -LiteralPath $queue.Pop()) {
      if ($child.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Linked scratch entry; inspect before cleanup: $($child.FullName)"
      }
      if ($child.PSIsContainer) { $queue.Push($child.FullName) }
    }
  }
  Remove-Item -LiteralPath $tree -Recurse -Force -ErrorAction Stop
}

function Clear-StudioFinishedRuns {
  foreach ($entry in Get-ChildItem -LiteralPath $work -Filter '*.lease' -File -Force) {
    if ($entry.Name -cnotmatch '^[a-f0-9]{32}\.lease$') { continue }
    Assert-DreamSkinNoReparseComponents $entry.FullName
    try { $handle = [IO.File]::Open($entry.FullName, 'Open', 'ReadWrite', 'None') }
    catch [IO.IOException] { continue }
    $done = $false
    try {
      if ($handle.Length -ne 1 -or $handle.ReadByte() -ne 1) { continue }
      $tree = [IO.Path]::GetFullPath((Join-Path $work $entry.BaseName))
      if ([IO.Path]::GetDirectoryName($tree) -ine $work) { throw 'Invalid scratch path' }
      if ([IO.Directory]::Exists($tree)) {
        Remove-StudioScratchTree -Path $tree -Parent $work
      }
      $done = $true
    } catch { Write-Warning "Scratch retained for retry. $($_.Exception.Message)" }
    finally { $handle.Dispose() }
    if ($done) { try { [IO.File]::Delete($entry.FullName) } catch [IO.IOException] { } }
  }
}

Assert-DreamSkinNoReparseComponents $work
[void][IO.Directory]::CreateDirectory($work)
Clear-StudioFinishedRuns
$id = [guid]::NewGuid().ToString('N')
$scratch = Join-Path $work $id
$lease = [IO.File]::Open((Join-Path $work "$id.lease"), 'CreateNew', 'ReadWrite', 'None')
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$oldHome = $env:DOTNET_CLI_HOME
$oldCert = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
$oldBundle = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
try {
  $lease.WriteByte(1)
  $lease.Flush()
  [void][IO.Directory]::CreateDirectory($scratch)
  $env:TEMP = $scratch
  $env:TMP = $scratch
  $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $scratch 'dotnet-bundles'
  $env:DOTNET_CLI_HOME = Join-Path $scratch 'dotnet-home'
  $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
  & (Join-Path $PSScriptRoot 'with-dotnet-env.ps1') { & $Action $scratch }
} finally {
  $env:DOTNET_CLI_HOME = $oldHome
  $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $oldCert
  $env:TEMP = $oldTemp
  $env:TMP = $oldTmp
  $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $oldBundle
  $lease.Dispose()
  Clear-StudioFinishedRuns
}
