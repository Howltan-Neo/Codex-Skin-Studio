[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$windowsRoot = Split-Path -Parent $PSScriptRoot
$installerRoot = Join-Path $windowsRoot 'installer'
$definitionPath = Join-Path $installerRoot 'codex-dream-skin.iss'
$builderPath = Join-Path $installerRoot 'build-release.ps1'
$bootstrapPath = Join-Path $installerRoot 'setup-bootstrap.ps1'
$communityApplyPath = Join-Path $windowsRoot 'scripts\apply-community-theme.ps1'
$commonPath = Join-Path $windowsRoot 'scripts\common-windows.ps1'
$manifestPath = Join-Path $installerRoot 'node-runtime.json'

foreach ($scriptPath in @($builderPath, $bootstrapPath, $communityApplyPath, $commonPath)) {
  if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
    throw "Required installer PowerShell does not exist: $scriptPath"
  }
  $tokens = $null
  $parseErrors = $null
  [void][System.Management.Automation.Language.Parser]::ParseFile(
    $scriptPath,
    [ref]$tokens,
    [ref]$parseErrors
  )
  if ($parseErrors.Count -gt 0) {
    throw "Installer PowerShell failed to parse: $scriptPath"
  }
}

$manifest = [System.IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
if ("$($manifest.version)" -cne '22.23.1' -or
  "$($manifest.platform)" -cne 'win' -or
  "$($manifest.architecture)" -cne 'x64' -or
  "$($manifest.url)" -cne 'https://nodejs.org/dist/v22.23.1/node-v22.23.1-win-x64.zip' -or
  "$($manifest.sha256)" -cne '7df0bc9375723f4a86b3aa1b7cc73342423d9677a8df4538aca31a049e309c29' -or
  "$($manifest.nodeEntry)" -cne 'node-v22.23.1-win-x64/node.exe' -or
  "$($manifest.licenseEntry)" -cne 'node-v22.23.1-win-x64/LICENSE') {
  throw 'Pinned Node.js manifest is incomplete or changed unexpectedly.'
}

$definition = [System.IO.File]::ReadAllText($definitionPath)
$builder = [System.IO.File]::ReadAllText($builderPath)
$bootstrap = [System.IO.File]::ReadAllText($bootstrapPath)
$common = [System.IO.File]::ReadAllText($commonPath)
if ($definition.Contains('-ExecutionPolicy Bypass') -or
  $builder.Contains('-ExecutionPolicy Bypass') -or
  $bootstrap.Contains('-ExecutionPolicy Bypass') -or
  $common.Contains('-ExecutionPolicy Bypass')) {
  throw 'The installer layer must never bypass the PowerShell execution policy.'
}
$cleanup = [regex]::Match($definition, '(?s)if CurStep = ssPostInstall then(.*?)if CurStep <> ssInstall then')
if (!$cleanup.Success -or !$cleanup.Value.Contains('-PruneLegacyRuntime') -or $cleanup.Value.Contains('-Install')) {
  throw 'Only cleanup may run after the installer has committed the application files.'
}
# Setup can reconnect the injector and taskbar watchers before committing the app.
# Their inherited working directory must outlive the extracted bootstrap script.
$bootstrapExec = [regex]::Match($definition, '(?s)function RunBootstrap\(.*?Result := Exec\((.*?)\);')
if (!$bootstrapExec.Success -or
    $bootstrapExec.Groups[1].Value -notmatch "PowerShellArguments\(ScriptPath, ActionArguments, Silent\),\s*ExpandConstant\('\{win\}'\),") {
  throw 'Setup must launch the bootstrap from a stable directory even before the app directory exists.'
}
foreach ($requiredDefinition in @(
  'PrivilegesRequired=lowest',
  'ArchitecturesAllowed=x64compatible',
  'ChangesAssociations=yes',
  'OutputBaseFilename=CodexSkinStudio-Setup-v{#AppVersion}',
  'Source: "{#StageRoot}\payload\*"',
  'DestDir: "{app}\payload"',
  'Flags: unchecked',
  '-LaunchTray -ShowWindow"; WorkingDir: "{app}"; Description: "{cm:LaunchStudio}"; Flags: nowait postinstall skipifsilent',
  '#define AppUrl "https://github.com/Howltan-Neo/Codex-Skin-Studio"',
  'AppSupportURL={#AppUrl}/issues',
  'english.ConfirmUninstall=Uninstall will restore the original appearance',
  'Name: "chinesesimplified"; MessagesFile: "{#StageRoot}\languages\ChineseSimplified.isl"',
  'chinesesimplified.ConfirmUninstall=',
  '-ExecutionPolicy RemoteSigned',
  'procedure CurStepChanged(CurStep: TSetupStep);',
  "if CurStep <> ssInstall then",
  "ExtractTemporaryFiles('{tmp}\setup-bootstrap.ps1');",
  "ExtractTemporaryFiles('{tmp}\payload\*');",
  "RunBootstrap(TemporaryBootstrap, '-Install -TargetDirectory '",
  "RaiseException(CustomMessage('InitCouldNotStart'));",
  "FmtMessage(CustomMessage('InitFailed'), [IntToStr(ExitCode)])",
  'if ExitCode = 5 then',
  "RaiseException(CustomMessage('RuntimeBusy'))",
  'english.RuntimeBusy=',
  'chinesesimplified.RuntimeBusy=',
  'chinesesimplified.InitFailed=',
  'procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);',
  'if CurUninstallStep <> usUninstall then',
  "RunBootstrap(ExpandConstant('{app}\setup-bootstrap.ps1'), '-Uninstall', True, ExitCode)",
  "RaiseException(CustomMessage('UninstallRestoreFailed'));",
  'english.UninstallRestoreFailed=Codex Skin Studio could not restore the official appearance. Installed files were kept.',
  'chinesesimplified.UninstallRestoreFailed=',
  '[Registry]',
  'Root: HKCU; Subkey: "Software\Classes\codex-skin-studio"',
  'ValueName: "URL Protocol"; ValueData: ""',
  'Software\Classes\codex-skin-studio\shell\open\command',
  '{localappdata}\CodexSkinStudio\engine\scripts\apply-community-theme.ps1',
  '""%1""'
)) {
  if (-not $definition.Contains($requiredDefinition)) {
    throw "Inno Setup definition is missing a release safety contract: $requiredDefinition"
  }
}
if ($definition.Contains('Root: HKLM') -or
  $definition.Contains('dreamskin://apply?url=') -or
  [regex]::Matches($definition, '(?m)^Root: HKCU; Subkey: "Software\\Classes\\codex-skin-studio').Count -ne 4) {
  throw 'The dreamskin protocol must be a four-entry current-user registration with no arbitrary URL contract.'
}
if (-not $definition.Contains('#define PersistentPowerShellPath "{win}\System32\WindowsPowerShell\v1.0\powershell.exe"')) {
  throw 'Persistent shortcuts and URL handlers must use a System32 PowerShell path that 64-bit launchers can access.'
}
$installedIcon = '{app}\payload\assets\codex-dream-skin.ico'
$iconContracts = @(
  'SetupIconFile={#StageRoot}\payload\assets\codex-dream-skin.ico',
  "UninstallDisplayIcon=$installedIcon",
  ('Root: HKCU; Subkey: "Software\Classes\codex-skin-studio\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "' + $installedIcon + '"')
)
foreach ($contract in $iconContracts) {
  if ($definition -cnotmatch ('(?m)^' + [regex]::Escape($contract) + '\r?$')) {
    throw "Inno Setup definition does not reference the shared Windows icon: $contract"
  }
}
foreach ($shortcutRoot in @('{group}', '{userdesktop}', '{userstartup}')) {
  $shortcutPrefix = 'Name: "' + $shortcutRoot + '\Codex Skin Studio";'
  $iconProperty = 'IconFilename: "' + $installedIcon + '"'
  if ($definition -cnotmatch ('(?m)^' + [regex]::Escape($shortcutPrefix) +
      '[^\r\n]*; ' + [regex]::Escape($iconProperty) + '(?:;|\r?$)')) {
    throw "Installer shortcut does not reference the shared Windows icon: $shortcutRoot"
  }
}
foreach ($shortcutRoot in @('{group}', '{userdesktop}')) {
  $shortcut = [regex]::Match($definition, '(?m)^Name: "' + [regex]::Escape($shortcutRoot) + '\\Codex - 带壁纸启动";[^\r\n]+').Value
  if (-not $shortcut.Contains('Filename: "{app}\payload\CodexSkinStudioManager.exe"; Parameters: "--open-codex";') -or
      -not $shortcut.Contains('IconFilename: "' + $installedIcon + '"')) {
    throw "The managed Codex shortcut must use the GUI manager and Studio icon: $shortcutRoot"
  }
  if ($shortcutRoot -eq '{userdesktop}' -and
      (-not $shortcut.Contains('Tasks: desktopcodex; Flags: uninsneveruninstall; Check: CanCreateDesktopCodexShortcut'))) {
    throw 'The optional desktop shortcut must use the task and ownership safeguards.'
  }
}
if ([regex]::Matches($definition, '(?m)^Name: "desktopcodex";[^\r\n]*Flags: unchecked\r?$').Count -ne 1 -or
    -not $definition.Contains('UsePreviousTasks=yes') -or
    -not $definition.Contains("if (not WizardSilent or ExplicitDesktopTask) and not WizardIsTaskSelected('desktopcodex') then") -or
    -not $definition.Contains('DesktopCodexShortcutName=Codex - 带壁纸启动') -or
    -not $definition.Contains("ExpandConstant('{userdesktop}\{cm:DesktopCodexShortcutName}.lnk')") -or
    -not $definition.Contains("CompareText(TargetPath, ExpandConstant('{app}\payload\CodexSkinStudioManager.exe')) = 0") -or
    -not $definition.Contains("CompareText(WorkingDirectory, ExpandConstant('{app}')) = 0") -or
    -not $definition.Contains("(Arguments = '--open-codex')") -or
    -not $definition.Contains('Folder.ParseName(ExtractFileName(DesktopCodexShortcutPath))') -or
    -not $definition.Contains('Shortcut := Item.GetLink;') -or
    -not $definition.Contains('if WizardSilent and not ExplicitDesktopTask then') -or
    -not $definition.Contains('if not SafeDesktopDirectory then') -or
    -not $definition.Contains("WizardSelectTasks('desktopcodex')") -or
    -not $definition.Contains("WizardSelectTasks('!desktopcodex')") -or
    -not $definition.Contains('(GetShortcutAttributes(DesktopCodexShortcutPath) and $400) <> 0') -or
    -not $definition.Contains('= $FFFFFFFF) or IsOwnedDesktopCodexShortcut') -or
    -not $definition.Contains('if IsOwnedDesktopCodexShortcut then') -or
    -not $definition.Contains('if not DeleteFile(DesktopCodexShortcutPath) then')) {
  throw 'Desktop shortcut selection, upgrade, or ownership safeguards are missing.'
}
$bootstrapSource = [IO.File]::ReadAllText($bootstrapPath)
if (-not $bootstrapSource.Contains('[switch]$LaunchCodex') -or
    -not $bootstrapSource.Contains("Start-Process -FilePath `$managerPath -ArgumentList '--open-codex'")) {
  throw 'The managed Codex shortcut must hand off to the installed manager.'
}

$managerProject = [xml][IO.File]::ReadAllText((Join-Path $windowsRoot 'app\CodexDreamSkin.Manager\CodexDreamSkin.Manager.csproj'))
if ($managerProject.SelectSingleNode('/Project/PropertyGroup/OutputType').InnerText -cne 'WinExe') {
  throw 'Windows login requires a GUI subsystem executable.'
}
$loginEntries = [regex]::Matches($definition, '(?m)^Name: "\{userstartup\}\\Codex Skin Studio";[^\r\n]+')
if ($loginEntries.Count -ne 1 -or
    !$loginEntries[0].Value.Contains('Filename: "{app}\payload\CodexSkinStudioManager.exe"; Parameters: "--minimized --windows-login";') -or
    !$loginEntries[0].Value.EndsWith('; Tasks: startup')) {
  throw 'Startup must invoke the GUI manager directly, once and only when enabled.'
}
$persistentCommandEntries = @(
  'Name: "{group}\Codex Skin Studio"',
  'Subkey: "Software\Classes\codex-skin-studio\shell\open\command"'
)
foreach ($entry in $persistentCommandEntries) {
  $line = ([regex]::Match(
      $definition,
      '(?m)^.*' + [regex]::Escape($entry) + '.*$'
    )).Value
  if (-not $line.Contains('{#PersistentPowerShellPath}')) {
    throw "Persistent command does not use the browser-accessible PowerShell path: $entry"
  }
  if ($line.Contains('{#PowerShellPath}') -or $line.Contains('{sysnative}')) {
    throw "Persistent command still references sysnative, which 64-bit launchers cannot access: $entry"
  }
}

$uninstallStepIndex = $definition.IndexOf(
  'if CurUninstallStep <> usUninstall then',
  [System.StringComparison]::Ordinal
)
$runBootstrapIndex = $definition.IndexOf(
  "RunBootstrap(ExpandConstant('{app}\setup-bootstrap.ps1'), '-Uninstall', True, ExitCode)",
  [System.StringComparison]::Ordinal
)
$uninstallFailureIndex = $definition.LastIndexOf(
  "RaiseException(CustomMessage('UninstallRestoreFailed'));",
  [System.StringComparison]::Ordinal
)
$removeShortcutIndex = $definition.LastIndexOf('RemoveOwnedDesktopCodexShortcut;', [System.StringComparison]::Ordinal)
if ($uninstallStepIndex -lt 0 -or $runBootstrapIndex -le $uninstallStepIndex -or
  $uninstallFailureIndex -le $runBootstrapIndex -or
  $removeShortcutIndex -le $uninstallFailureIndex -or
  $definition.Contains('if CurUninstallStep = usPostUninstall then') -or
  $definition.Contains('function InitializeUninstall(): Boolean;')) {
  throw 'Uninstall restoration must run after confirmation and abort before file deletion on failure.'
}
if ([regex]::Matches($definition, '(?m)^Name: "startup";').Count -ne 1 -or
  [regex]::Matches($definition, '(?m)^Name: "startup";[^\r\n]*Flags: unchecked\r?$').Count -ne 1) {
  throw 'The installer startup task must exist exactly once and remain unchecked by default.'
}
$fileSources = [regex]::Matches($definition, '(?m)^Source: .*$')
if ($fileSources.Count -ne 7 -or
  -not $fileSources[0].Value.Contains('{#StageRoot}\setup-bootstrap.ps1') -or
  -not $fileSources[0].Value.Contains('Flags: dontcopy noencryption') -or
  -not $fileSources[1].Value.Contains('{#StageRoot}\payload\*') -or
  -not $fileSources[1].Value.Contains('Flags: dontcopy noencryption') -or
  -not $fileSources[2].Value.Contains('{#StageRoot}\setup-bootstrap.ps1') -or
  -not $fileSources[3].Value.Contains('{#StageRoot}\LICENSE.txt') -or
  -not $fileSources[4].Value.Contains('{#StageRoot}\NOTICE.md') -or
  -not $fileSources[5].Value.Contains('{#StageRoot}\SCENE-SOURCE-NOTICE.txt') -or
  -not $fileSources[6].Value.Contains('{#StageRoot}\payload\*') -or
  -not $fileSources[6].Value.Contains('Excludes: "\runtime\node\node.exe,\runtime\node\LICENSE,\assets\theme-manager\DreamSkin.ThemeManager.exe"') -or
  $definition.Contains('[UninstallRun]')) {
  throw 'The installed app must contain the bootstrap, notices, and one managed-engine seed payload.'
}

foreach ($requiredBuilderContract in @(
  'Release versions differ:',
  'Get-FileHash -LiteralPath $archivePath -Algorithm SHA256',
  'Copy-ZipEntry -Archive $zip -EntryName "$($manifest.nodeEntry)"',
  'Copy-ZipEntry -Archive $zip -EntryName "$($manifest.licenseEntry)"',
  "Join-Path `$repositoryRoot 'LICENSE'",
  "Join-Path `$windowsRoot 'NOTICE.md'",
  "Join-Path `$windowsRoot 'presets'",
  '$publicPresetImageSha256',
  '$publicPresetThemeSha256',
  '$innoChineseLanguageSha256',
  '$innoSetupLicenseSha256',
  'Copy-Item -LiteralPath $innoChineseLanguagePath',
  "'preset-gothic-void-crusade'",
  "'presets\preset-gothic-void-crusade'",
  "`$publicPresetTheme.image = 'default-preset.jpg'",
  '$stagedPublicImageHash',
  'Staged installer payload did not retain the reviewed public release theme.',
  "'assets\theme-package-validator.mjs'",
  "'assets\safe-css-policy.json'",
  "'assets\safe-css-validator.mjs'",
  "'scripts\validate-safe-css-file.mjs'",
  "'scripts\apply-community-theme.ps1'",
  "'LICENSE.txt'",
  "'NOTICE.md'",
  'Copy-ReleaseDirectory -Source (Join-Path $windowsRoot ''assets'') -Destination (Join-Path $payloadRoot ''assets'')',
  "'assets\codex-dream-skin.ico'",
  '"CodexSkinStudio-Setup-v$version.exe"'
)) {
  if (-not $builder.Contains($requiredBuilderContract)) {
    throw "Windows release builder is missing a required operation: $requiredBuilderContract"
  }
}

foreach ($requiredRepairContract in @(
  '[switch]$Install',
  '$needsInstall = $Install',
  '$requiredEngineFiles',
  'assets\codex-dream-skin.ico',
  'assets\theme-package-validator.mjs',
  'assets\safe-css-policy.json',
  'assets\safe-css-validator.mjs',
  'scripts\validate-safe-css-file.mjs',
  'scripts\apply-community-theme.ps1',
  'scripts\localization-windows.ps1',
  'presets\preset-gothic-void-crusade\theme.json',
  'scripts\start-dream-skin.ps1',
  'scripts\check-update.ps1',
  'runtime\node\node.exe',
  'runtime\node\LICENSE',
  '$missingEngineFiles.Count -eq 0',
  'ReuseInstalledBinaries',
  '$restoreScript = $engine.Restore',
  'Remove-StudioLegacyRuntimeCopies',
  "Data['StudioRuntimeBusy']) { exit 5 }",
  'A newer Codex Dynamic Skin',
  'The installer payload is missing its bundled Node.js runtime'
)) {
  if (-not $bootstrap.Contains($requiredRepairContract)) {
    throw "Installer same-version repair coverage is missing: $requiredRepairContract"
  }
}

foreach ($requiredUninstallBinding in @(
  '$restoreParameters = @{',
  'Uninstall = $true',
  '& $restoreScript @restoreParameters'
)) {
  if (-not $bootstrap.Contains($requiredUninstallBinding)) {
    throw "Installer restore parameter binding is missing: $requiredUninstallBinding"
  }
}
if ($bootstrap.Contains('@restoreArguments') -or $bootstrap -match 'ForceRestart|RestoreBaseTheme|RecoverConfigBackup') {
  throw 'Installer restore must preserve Codex processes and configuration.'
}

foreach ($requiredSecurityBootstrap in @(
  'function Import-DreamSkinPowerShellSecurityModule',
  'Import-Module Microsoft.PowerShell.Security -ErrorAction Stop',
  "Join-Path `$PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1'",
  'Get-Command Get-AuthenticodeSignature -CommandType Cmdlet',
  'Import-DreamSkinPowerShellSecurityModule',
  'Get-AuthenticodeSignature -LiteralPath $Path -ErrorAction Stop'
)) {
  if (-not $common.Contains($requiredSecurityBootstrap)) {
    throw "Node signature validation no longer explicitly loads the PowerShell security module: $requiredSecurityBootstrap"
  }
}
$securityImportIndex = $common.IndexOf('Import-DreamSkinPowerShellSecurityModule', [System.StringComparison]::Ordinal)
$authenticodeIndex = $common.IndexOf('Get-AuthenticodeSignature -LiteralPath $Path -ErrorAction Stop', [System.StringComparison]::Ordinal)
if ($securityImportIndex -lt 0 -or $authenticodeIndex -le $securityImportIndex) {
  throw 'Node signature validation can call Get-AuthenticodeSignature before the security module is loaded.'
}
$unicodeProbeContracts = @(
  'ConvertFrom-DreamSkinUtf8Base64',
  'Buffer.from(process.execPath, ''utf8'').toString(''base64'')',
  'invalid-output', 'path-not-found', 'empty-output', 'probe-exit'
)
foreach ($contract in $unicodeProbeContracts) {
  if (-not $common.Contains($contract)) {
    throw "Unicode-safe bundled Node path validation contract is missing: $contract"
  }
}

$icon = [System.IO.File]::ReadAllBytes((Join-Path $windowsRoot 'assets\codex-dream-skin.ico'))
$sizes = @(16, 24, 32, 48, 64, 256)
$directorySize = 6 + (16 * $sizes.Count)
if ($icon.Length -le $directorySize -or
  [System.BitConverter]::ToUInt16($icon, 0) -ne 0 -or
  [System.BitConverter]::ToUInt16($icon, 2) -ne 1 -or
  [System.BitConverter]::ToUInt16($icon, 4) -ne $sizes.Count) {
  throw 'Shared Windows icon has an invalid ICO directory.'
}
for ($index = 0; $index -lt $sizes.Count; $index++) {
  $entryOffset = 6 + (16 * $index)
  $expectedDimensionByte = if ($sizes[$index] -eq 256) { 0 } else { $sizes[$index] }
  $imageLength = [System.BitConverter]::ToUInt32($icon, $entryOffset + 8)
  $imageOffset = [System.BitConverter]::ToUInt32($icon, $entryOffset + 12)
  if ($icon[$entryOffset] -ne $expectedDimensionByte -or
    $icon[$entryOffset + 1] -ne $expectedDimensionByte -or
    [System.BitConverter]::ToUInt16($icon, $entryOffset + 4) -ne 1 -or
    [System.BitConverter]::ToUInt16($icon, $entryOffset + 6) -ne 32 -or
    $imageLength -le 40 -or $imageOffset -lt $directorySize -or
    $imageOffset + $imageLength -gt $icon.Length -or
    [System.BitConverter]::ToUInt32($icon, $imageOffset) -ne 40 -or
    [System.BitConverter]::ToInt32($icon, $imageOffset + 4) -ne $sizes[$index] -or
    [System.BitConverter]::ToInt32($icon, $imageOffset + 8) -ne (2 * $sizes[$index])) {
    throw "Shared Windows icon contains an invalid $($sizes[$index])px image."
  }
}

if (!$definition.Contains('Flags: nowait skipifnotsilent; Check: IsStudioUpdate') -or
    !$definition.Contains("ExpandConstant('{param:STUDIOUPDATE|0}') = '1'")) {
  throw 'Studio may automatically reopen only after an explicitly requested in-app upgrade.'
}
Write-Host 'PASS: Windows installer manifest, policy, bootstrap, uninstall, startup, icon, and build contracts.'
