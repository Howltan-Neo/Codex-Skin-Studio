[CmdletBinding()]
param([string]$Root)
$ErrorActionPreference = 'Stop'
if (!$Root) { $Root = Split-Path -Parent $PSScriptRoot }
. (Join-Path $Root 'scripts\common-windows.ps1')
. (Join-Path $Root 'scripts\theme-windows.ps1')
Initialize-DreamSkinProcessTemp
$base = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$dir = Join-Path $base ('studio-upgrade-' + [Guid]::NewGuid().ToString('N'))
try {
  $paths = Initialize-DreamSkinThemeStore -SkillRoot $Root -StateRoot $dir
  $active = Set-DreamSkinActiveThemeMediaOpacity -StateRoot $dir -Opacity 0.63
  $identity = Get-DreamSkinWallpaperFramingIdentity -ThemeId $active.Theme.id
  $active.Theme.appearance = 'auto'
  Set-DreamSkinWallpaperSelectionFraming -Theme $active.Theme -Paths $paths -Identity $identity `
    -Framing ([pscustomobject]@{ mode = 'cover'; zoom = 1.45; x = 0.25; y = 0.6 })
  Write-DreamSkinSelectedTheme -Paths $paths -Theme $active.Theme
  foreach ($run in 1, 2) {
    $null = Initialize-DreamSkinThemeStore -SkillRoot $Root -StateRoot $dir
    $theme = (Read-DreamSkinTheme -ThemeDirectory $paths.Active).Theme
    if ($theme.appearance -cne 'none' -or $theme.media.opacity -ne 0.63 -or
        $theme.wallpaperFramingIdentity -cne $identity -or $theme.wallpaperFraming.zoom -ne 1.45 -or
        $theme.wallpaperFraming.x -ne 0.25 -or $theme.wallpaperFraming.y -ne 0.6) {
      throw 'Preset upgrade lost personalized framing or opacity, or kept obsolete metadata.'
    }
    $hash = (Get-FileHash -LiteralPath $active.ThemePath).Hash
    if ($run -eq 2 -and $hash -cne $previousHash) { throw 'Second upgrade was not idempotent.' }
    $previousHash = $hash
  }
  # A replacement image inherits the preset ID. The ID alone cannot identify the artwork.
  $image = Join-Path $Root 'presets\preset-gothic-void-crusade\background.jpg'
  $null = Set-DreamSkinActiveThemeImage -StateRoot $dir -ImagePath $image
  $null = Initialize-DreamSkinThemeStore -SkillRoot $Root -StateRoot $dir
  $after = Read-DreamSkinTheme -ThemeDirectory $paths.Active
  if ($after.Theme.wallpaperFramingIdentity -cne (Get-DreamSkinWallpaperFramingIdentity -MediaPath $image) -or
      (Get-FileHash -LiteralPath $after.ImagePath).Hash -cne (Get-FileHash -LiteralPath $image).Hash) {
    throw 'Preset refresh replaced user-selected artwork.'
  }
  'PASS: preset migration, framing, opacity, second upgrade, replacement artwork.'
} finally {
  if ((Split-Path -Parent $dir) -ceq $base -and (Split-Path -Leaf $dir) -cmatch '^studio-upgrade-[a-f0-9]{32}$' -and
      (Test-Path -LiteralPath $dir)) {
    Assert-DreamSkinNoReparseComponents -Path $dir
    Remove-Item -LiteralPath $dir -Recurse -Force
  }
}
