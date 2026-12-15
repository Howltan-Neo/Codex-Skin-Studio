[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'scripts/common-windows.ps1')
. (Join-Path $root 'scripts/theme-windows.ps1')

# Exercise actual sharing violations on the same volume used for a staged
# installation. Neither stand-in binary is executed by the copy transaction.
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('studio-runtime-' + [guid]::NewGuid().ToString('N'))
$state = Join-Path $scratch 'state'
$src = Join-Path $scratch 'payload'
$runtime = Join-Path $state 'engine'
[void][IO.Directory]::CreateDirectory($src)

function Get-EngineInventory {
  $items = foreach ($file in Get-ChildItem -LiteralPath $runtime -Recurse -Force -File) {
    $file.FullName.Substring($runtime.Length) + ':' + (Get-FileHash -LiteralPath $file.FullName).Hash
  }
  return (($items | Sort-Object) -join '|')
}

function Assert-PreservedEngine {
  if (!$before -or (Get-EngineInventory) -cne $before) { throw 'Failed update split or changed the live engine.' }
  if (@(Get-ChildItem -LiteralPath $state -Force | Where-Object Name -like '.engine-*').Count) {
    throw 'An interrupted update left staging or backup fragments.'
  }
}

try {
  foreach ($name in 'VERSION','scripts','assets','presets','studio-catalog') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $src -Recurse -Force
  }
  foreach ($name in 'runtime\node\node.exe','runtime\node\LICENSE','assets\theme-manager\DreamSkin.ThemeManager.exe') {
    $path = Join-Path $src $name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    if (![IO.File]::Exists($path)) { [IO.File]::WriteAllText($path, 'inert test fixture') }
  }
  $null = Install-DreamSkinRuntimeEngine -SkillRoot $src -StateRoot $state
  $before = Get-EngineInventory
  [IO.File]::WriteAllText((Join-Path $src 'scripts\new-version.txt'), 'new')
  $node = Join-Path $runtime 'runtime\node\node.exe'
  $held = [IO.File]::Open($node, 'Open', 'Read', 'Read')
  try {
    try {
      $null = Install-DreamSkinRuntimeEngine -SkillRoot $src -StateRoot $state
      throw 'An engine locked against deletion was unexpectedly replaced.'
    } catch {
      if (!$_.Exception.Data['StudioRuntimeBusy']) { throw }
    }
  } finally { $held.Dispose() }
  Assert-PreservedEngine

  # Fail the second rename after the old engine has moved. The third
  # rename must put back exactly the same runtime, including both binaries.
  & {
    $realRename = (Get-Command Rename-DreamSkinRuntimeDirectory -CommandType Function).ScriptBlock
    function Rename-DreamSkinRuntimeDirectory($Source, $Destination, $StateRoot) {
      if ([IO.Path]::GetFileName($Source) -like '.engine-staging-*') { throw 'test blocked commit' }
      & $realRename -Source $Source -Destination $Destination -StateRoot $StateRoot
    }
    try {
      $null = Install-DreamSkinRuntimeEngine -SkillRoot $src -StateRoot $state
      throw 'Failed to exercise the backup restore path.'
    } catch {
      if ($_.Exception.Message -cne 'test blocked commit') { throw }
    }
  }
  Assert-PreservedEngine
  $null = Install-DreamSkinRuntimeEngine -SkillRoot $src -StateRoot $state
  if (![IO.File]::Exists((Join-Path $runtime 'scripts\new-version.txt'))) { throw 'Upgrade after unlock failed.' }
  $escaped = Join-Path $scratch ('.engine-backup-' + [guid]::NewGuid().ToString('N'))
  try {
    Rename-DreamSkinRuntimeDirectory -Source $runtime -Destination $escaped -StateRoot $state
    throw 'Out-of-root rename was accepted.'
  } catch {
    if ($_.Exception.Message -cne 'Invalid runtime rename boundary.') { throw }
  }
  'PASS runtime sharing violation, complete rollback, retry and directory boundary'
} finally {
  Assert-DreamSkinRuntimeTree -Path $scratch
  if ([IO.Path]::GetDirectoryName($scratch).TrimEnd('\') -ine [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or
      [IO.Path]::GetFileName($scratch) -cnotmatch '^studio-runtime-[0-9a-f]{32}$') { throw 'Unsafe test path' }
  Remove-Item -LiteralPath $scratch -Recurse -Force
}
