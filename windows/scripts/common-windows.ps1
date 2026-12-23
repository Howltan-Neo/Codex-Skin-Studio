. (Join-Path $PSScriptRoot 'config-utf8.ps1')

$script:DreamSkinStartResultCategories = @(
  'none',
  'cdp-launch-failed',
  'cdp-direct-access-denied',
  'cdp-endpoint-unavailable',
  'port-unavailable',
  'state-reconciliation-failed',
  'injector-start-failed',
  'renderer-verification-failed',
  'superseded',
  'internal-start-failure'
)
$script:DreamSkinStartAppearanceRecoveryStates = @(
  'not-needed',
  'retained',
  'restored',
  'conflict-preserved',
  'blocked',
  'preserved-rendered'
)

function New-DreamSkinStartException {
  param(
    [Parameter(Mandatory = $true)][string]$Category,
    [Parameter(Mandatory = $true)][string]$Message,
    [AllowNull()][System.Exception]$InnerException
  )
  if ($script:DreamSkinStartResultCategories -cnotcontains $Category -or $Category -ceq 'none') {
    throw 'Invalid Dream Skin start failure category.'
  }
  $exception = if ($null -ne $InnerException) {
    [System.InvalidOperationException]::new($Message, $InnerException)
  } else {
    [System.InvalidOperationException]::new($Message)
  }
  $exception.Data['DreamSkinStartCategory'] = $Category
  return $exception
}

function Get-DreamSkinStartFailureCategory {
  param(
    [Parameter(Mandatory = $true)][System.Exception]$Exception,
    [ValidateSet(
      'cdp-launch-failed', 'cdp-direct-access-denied', 'cdp-endpoint-unavailable',
      'port-unavailable', 'state-reconciliation-failed', 'injector-start-failed',
      'renderer-verification-failed', 'superseded', 'internal-start-failure'
    )]
    [string]$FallbackCategory = 'internal-start-failure'
  )
  $current = $Exception
  while ($null -ne $current) {
    $category = "$($current.Data['DreamSkinStartCategory'])"
    if ($script:DreamSkinStartResultCategories -ccontains $category -and $category -cne 'none') {
      return $category
    }
    $current = $current.InnerException
  }
  return $FallbackCategory
}

function Get-DreamSkinStartResultPath {
  param(
    [Parameter(Mandatory = $true)][string]$StateRoot,
    [Parameter(Mandatory = $true)][string]$Token
  )
  if ($Token -cnotmatch '\A[a-f0-9]{32}\z') {
    throw 'Dream Skin start result token is invalid.'
  }
  $root = [System.IO.Path]::GetFullPath($StateRoot)
  return Join-Path $root ('.start-result-' + $Token + '.json')
}

function Write-DreamSkinStartResult {
  param(
    [Parameter(Mandatory = $true)][string]$StateRoot,
    [Parameter(Mandatory = $true)][string]$Token,
    [Parameter(Mandatory = $true)][ValidateSet('success', 'failure')][string]$Outcome,
    [Parameter(Mandatory = $true)][string]$Category,
    [Parameter(Mandatory = $true)][string]$AppearanceRecovery
  )
  if ($script:DreamSkinStartResultCategories -cnotcontains $Category -or
    $script:DreamSkinStartAppearanceRecoveryStates -cnotcontains $AppearanceRecovery -or
    ($Outcome -ceq 'success' -and $Category -cne 'none') -or
    ($Outcome -ceq 'failure' -and $Category -ceq 'none')) {
    throw 'Dream Skin start result fields are invalid.'
  }
  $path = Get-DreamSkinStartResultPath -StateRoot $StateRoot -Token $Token
  [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetFullPath($StateRoot)) | Out-Null
  if (Get-Command Assert-DreamSkinNoReparseComponents -ErrorAction SilentlyContinue) {
    Assert-DreamSkinNoReparseComponents -Path $path
  }
  $result = [ordered]@{
    schemaVersion = 1
    token = $Token
    outcome = $Outcome
    category = $Category
    appearanceRecovery = $AppearanceRecovery
  }
  $content = (($result | ConvertTo-Json -Compress) + "`r`n")
  if ($script:DreamSkinUtf8NoBom.GetByteCount($content) -gt 4096) {
    throw 'Dream Skin start result exceeded its fixed size limit.'
  }
  Write-DreamSkinUtf8FileAtomically -Path $path -Content $content -ExpectedBytes $null
}

function Read-DreamSkinStartResult {
  param(
    [Parameter(Mandatory = $true)][string]$StateRoot,
    [Parameter(Mandatory = $true)][string]$Token
  )
  $path = Get-DreamSkinStartResultPath -StateRoot $StateRoot -Token $Token
  if (Get-Command Assert-DreamSkinNoReparseComponents -ErrorAction SilentlyContinue) {
    Assert-DreamSkinNoReparseComponents -Path $path
  }
  if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
    throw 'Dream Skin start did not return a structured result.'
  }
  $stream = $null
  try {
    # Hold one non-writable, non-deletable handle from the size check through
    # the read. This prevents a path swap or growth between two file opens.
    $stream = [System.IO.FileStream]::new(
      $path,
      [System.IO.FileMode]::Open,
      [System.IO.FileAccess]::Read,
      [System.IO.FileShare]::Read
    )
    if ($stream.Length -le 0 -or $stream.Length -gt 4096) {
      throw 'Dream Skin start returned an invalid structured result size.'
    }
    $bytes = [byte[]]::new([int]$stream.Length)
    $offset = 0
    while ($offset -lt $bytes.Length) {
      $read = $stream.Read($bytes, $offset, $bytes.Length - $offset)
      if ($read -le 0) {
        throw 'Dream Skin start returned a truncated structured result.'
      }
      $offset += $read
    }
  } finally {
    if ($null -ne $stream) { $stream.Dispose() }
  }
  $json = ConvertFrom-DreamSkinUtf8Bytes -Bytes $bytes -Path $path
  try { $result = $json | ConvertFrom-Json -ErrorAction Stop } catch {
    throw 'Dream Skin start returned invalid structured result JSON.'
  }
  if ($null -eq $result -or $result -is [string] -or $result -is [array]) {
    throw 'Dream Skin start returned an invalid structured result object.'
  }
  $allowed = @('schemaVersion', 'token', 'outcome', 'category', 'appearanceRecovery')
  $properties = @($result.PSObject.Properties)
  if ($properties.Count -ne $allowed.Count) {
    throw 'Dream Skin start returned an unexpected structured result shape.'
  }
  foreach ($property in $properties) {
    if ($allowed -cnotcontains $property.Name) {
      throw 'Dream Skin start returned an unexpected structured result field.'
    }
  }
  if (($result.schemaVersion -isnot [int] -and $result.schemaVersion -isnot [long]) -or
    [int64]$result.schemaVersion -ne 1 -or
    $result.token -isnot [string] -or "$($result.token)" -cne $Token -or
    $result.outcome -isnot [string] -or
    @('success', 'failure') -cnotcontains "$($result.outcome)" -or
    $result.category -isnot [string] -or
    $script:DreamSkinStartResultCategories -cnotcontains "$($result.category)" -or
    $result.appearanceRecovery -isnot [string] -or
    $script:DreamSkinStartAppearanceRecoveryStates -cnotcontains "$($result.appearanceRecovery)" -or
    ("$($result.outcome)" -ceq 'success' -and "$($result.category)" -cne 'none') -or
    ("$($result.outcome)" -ceq 'failure' -and "$($result.category)" -ceq 'none')) {
    throw 'Dream Skin start returned invalid structured result values.'
  }
  return $result
}

function Enter-DreamSkinOperationLock {
  param(
    [ValidateRange(0, 300000)]
    [int]$TimeoutMilliseconds = 0
  )
  $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $mutex = [System.Threading.Mutex]::new($false, "Local\CodexSkinStudio.$sid.Operation")
  $acquired = $false
  try {
    $acquired = $mutex.WaitOne($TimeoutMilliseconds)
  } catch [System.Threading.AbandonedMutexException] {
    $acquired = $true
  }
  if (-not $acquired) {
    $mutex.Dispose()
    if ($TimeoutMilliseconds -eq 0) {
      throw 'Another Codex Dynamic Skin install, start, restore, or verify operation is already running.'
    }
    throw "Another Codex Dynamic Skin operation did not finish within $TimeoutMilliseconds ms."
  }
  return $mutex
}

function Exit-DreamSkinOperationLock {
  param([Parameter(Mandatory = $true)][System.Threading.Mutex]$Mutex)
  try { $Mutex.ReleaseMutex() } finally { $Mutex.Dispose() }
}

function Assert-DreamSkinPort {
  param([Parameter(Mandatory = $true)][int]$Port)
  if ($Port -lt 1024 -or $Port -gt 65535) { throw "Port must be between 1024 and 65535: $Port" }
}

function Test-DreamSkinPathEqual {
  param([string]$Left, [string]$Right)
  if (-not $Left -or -not $Right) { return $false }
  try {
    return ([System.IO.Path]::GetFullPath($Left).TrimEnd('\') -ieq [System.IO.Path]::GetFullPath($Right).TrimEnd('\'))
  } catch {
    return $false
  }
}

function Initialize-DreamSkinProcessTemp {
  # Explorer and packaged apps can pass the machine TEMP to a non-elevated
  # PowerShell 5.1 child. CodeDom then creates a .cs file csc cannot reopen.
  # Preserve working custom directories (including installer/test staging).
  $machineTemp = Join-Path ([Environment]::GetFolderPath('Windows')) 'Temp'
  if (!(Test-DreamSkinPathEqual ([IO.Path]::GetTempPath()) $machineTemp)) { return }
  $local = [Environment]::GetFolderPath('LocalApplicationData')
  if (!$local) { throw 'Studio could not resolve the current user temporary directory.' }
  $userTemp = Join-Path $local 'Temp'
  if (!(Test-Path -LiteralPath $userTemp -PathType Container)) {
    [void][IO.Directory]::CreateDirectory($userTemp)
  }
  $item = Get-Item -LiteralPath $userTemp -Force -ErrorAction Stop
  if (!$item.PSIsContainer -or $item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Studio requires a regular per-user temporary directory.'
  }
  $env:TMP = $userTemp
  $env:TEMP = $userTemp
}

# Only the engine entry points opt in, never an interactive dot-source.
if ($MyInvocation.ScriptName -and
    (Test-DreamSkinPathEqual ([IO.Path]::GetDirectoryName($MyInvocation.ScriptName)) $PSScriptRoot)) {
  Initialize-DreamSkinProcessTemp
}

function Resolve-DreamSkinConfigPaths {
  [CmdletBinding()]
  param(
    [Parameter(Mandatory = $true)][string]$StateRoot,
    [switch]$BindBackup,
    [switch]$AllowMissingConfig
  )

  $defaultHome = Join-Path $HOME '.codex'
  $configuredHome = [Environment]::GetEnvironmentVariable('CODEX_HOME', 'Process')
  $codexHome = $defaultHome
  if ($null -ne $configuredHome -and $configuredHome.Length -gt 0) {
    # GetFullPath alone accepts drive-relative and rooted-on-current-drive paths.
    if ($configuredHome -notmatch '^[A-Za-z]:[\\/]' -or
      $configuredHome.Substring(2) -match '[:*?"<>|\x00-\x1f]') {
      throw 'CODEX_HOME must be an absolute local directory path (for example D:\Codex Home).'
    }
    $codexHome = $configuredHome
  }
  $codexHome = [System.IO.Path]::GetFullPath($codexHome)
  $configPath = Join-Path $codexHome 'config.toml'
  Assert-DreamSkinNoReparseComponents -Path $configPath
  if (-not (Test-Path -LiteralPath $codexHome -PathType Container) -or
    ((Test-Path -LiteralPath $configPath) -and -not (Test-Path -LiteralPath $configPath -PathType Leaf)) -or
    (-not $AllowMissingConfig -and -not (Test-Path -LiteralPath $configPath -PathType Leaf))) {
    throw 'Codex config not found in the selected CODEX_HOME (or default .codex directory). Open official Codex with that home first.'
  }
  $backupPath = Join-Path $StateRoot 'config.before-dream-skin.toml'
  $originPath = "$backupPath.origin.json"
  $artifacts = @($backupPath, (Get-DreamSkinAppearanceMarkerPath -BackupPath $backupPath),
    (Get-DreamSkinAppearanceTransactionPath -BackupPath $backupPath))
  $hasBackupState = $false
  foreach ($path in @($artifacts) + @($originPath)) {
    Assert-DreamSkinNoReparseComponents -Path $path
    if ((Test-Path -LiteralPath $path) -and -not (Test-Path -LiteralPath $path -PathType Leaf)) {
      throw 'The Codex config backup state must contain ordinary files.'
    }
    if ($path -ne $originPath -and (Test-Path -LiteralPath $path)) { $hasBackupState = $true }
  }
  if ((Test-Path -LiteralPath $originPath) -and (Get-Item -LiteralPath $originPath).Length -gt 16384) {
    throw 'Invalid Codex config backup origin.'
  }
  if ($hasBackupState) {
    if (Test-Path -LiteralPath $originPath) {
      try { $origin = (Read-DreamSkinUtf8File -Path $originPath) | ConvertFrom-Json -ErrorAction Stop } catch {
        throw 'Invalid Codex config backup origin.'
      }
      if ($origin.version -ne 1 -or $origin.configPath -isnot [string] -or
        -not (Test-DreamSkinPathEqual -Left $origin.configPath -Right $configPath)) {
        throw 'The config backup belongs to a different CODEX_HOME. Restore using the original home before switching homes.'
      }
    } elseif (-not (Test-DreamSkinPathEqual -Left $configPath -Right (Join-Path $defaultHome 'config.toml'))) {
      throw 'The legacy config backup belongs to the default .codex home. Restore that home before switching CODEX_HOME.'
    }
  }
  if ($BindBackup -and (-not $hasBackupState -or -not (Test-Path -LiteralPath $originPath))) {
    $null = Read-DreamSkinUtf8File -Path $configPath
    $originBytes = if (Test-Path -LiteralPath $originPath) { [System.IO.File]::ReadAllBytes($originPath) } else { $null }
    Write-DreamSkinUtf8FileAtomically -Path $originPath -ExpectedBytes $originBytes -Content (
      [ordered]@{ version = 1; configPath = $configPath } | ConvertTo-Json -Compress)
  }
  return [pscustomobject]@{ Home = $codexHome; ConfigPath = $configPath; BackupPath = $backupPath }
}

function Test-DreamSkinPathWithin {
  param([string]$Path, [string]$Root)
  if (-not $Path -or -not $Root) { return $false }
  try {
    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $prefix = [System.IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
    return $fullPath.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)
  } catch {
    return $false
  }
}

function Get-DreamSkinRuntimeEnginePaths {
  param([string]$StateRoot = (Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'))
  $root = Join-Path ([System.IO.Path]::GetFullPath($StateRoot)) 'engine'
  $scripts = Join-Path $root 'scripts'
  return [pscustomobject]@{
    Root = $root
    Scripts = $scripts
    Runtime = Join-Path $root 'runtime'
    Version = Join-Path $root 'VERSION'
    CommunityApply = Join-Path $scripts 'apply-community-theme.ps1'
    Start = Join-Path $scripts 'start-dream-skin.ps1'
    Restore = Join-Path $scripts 'restore-dream-skin.ps1'
    Tray = Join-Path $scripts 'tray-dream-skin.ps1'
    CheckUpdate = Join-Path $scripts 'check-update.ps1'
  }
}

function Test-DreamSkinTrayActive {
  $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $mutex = [System.Threading.Mutex]::new($false, "Local\CodexSkinStudio.$sid.Tray")
  $acquired = $false
  try {
    try { $acquired = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] {
      $acquired = $true
    }
    if ($acquired) {
      $mutex.ReleaseMutex()
      $acquired = $false
      return $false
    }
    return $true
  } finally {
    if ($acquired) { try { $mutex.ReleaseMutex() } catch {} }
    $mutex.Dispose()
  }
}

function Stop-DreamSkinTrayProcess {
  param(
    [string[]]$ScriptPaths = @(),
    [switch]$RequireStopped
  )
  if ($ScriptPaths.Count -eq 0) {
    $ScriptPaths = @((Get-DreamSkinRuntimeEnginePaths).Tray)
  }
  $normalized = @($ScriptPaths | ForEach-Object {
    try { [System.IO.Path]::GetFullPath($_) } catch { $null }
  } | Where-Object { $_ })
  $failures = @()
  try {
    $processes = Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe' OR Name = 'pwsh.exe'" `
      -ErrorAction Stop
    foreach ($process in $processes) {
      if ($process.ProcessId -eq $PID -or -not $process.CommandLine) { continue }
      $matchesTray = $false
      foreach ($scriptPath in $normalized) {
        if ($process.CommandLine.IndexOf($scriptPath, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
          $matchesTray = $true
          break
        }
      }
      if (-not $matchesTray) { continue }
      try {
        Stop-Process -Id $process.ProcessId -Force -ErrorAction Stop
        Wait-Process -Id $process.ProcessId -Timeout 5 -ErrorAction SilentlyContinue
      } catch {
        $failures += "PID $($process.ProcessId): $($_.Exception.Message)"
      }
    }
  } catch {
    $failures += $_.Exception.Message
  }
  if ($failures.Count -gt 0) {
    $message = 'Could not close the Dream Skin tray automatically: ' + ($failures -join '; ')
    if ($RequireStopped) { throw $message }
    Write-Warning $message
  }
  if ($RequireStopped -and (Test-DreamSkinTrayActive)) {
    throw 'The Dream Skin tray is still active. Exit it and retry the operation.'
  }
}

function Stop-DreamSkinThemeManagerProcess {
  param([string]$StateRoot = (Join-Path $env:LOCALAPPDATA 'CodexSkinStudio'))

  $engine = Get-DreamSkinRuntimeEnginePaths -StateRoot $StateRoot
  $manager = Join-Path $engine.Root 'assets\theme-manager\DreamSkin.ThemeManager.exe'
  # Never close by process name alone. Check the complete managed path before
  # sending WM_CLOSE; the manager's FormClosing handler flushes pending settings.
  Assert-DreamSkinNoReparseComponents -Path $manager
  $processes = @(Get-Process -Name 'DreamSkin.ThemeManager' -ErrorAction SilentlyContinue)
  try {
    foreach ($process in $processes) {
      if ($process.HasExited) { continue }
      if (-not (Test-DreamSkinPathEqual -Left $process.Path -Right $manager)) {
        throw 'A theme manager outside the installed runtime is running. Close it manually before continuing.'
      }
    }
    foreach ($process in $processes) {
      if ($process.HasExited) { continue }
      if (-not $process.CloseMainWindow() -or -not $process.WaitForExit(5000)) {
        throw 'The theme manager could not close normally. Close it manually and retry; the runtime was not replaced.'
      }
    }
  } finally {
    foreach ($process in $processes) { $process.Dispose() }
  }
}

function Enter-DreamSkinThemeManagerMaintenance {
  # Hold the same single-instance mutex through replacement, so a shortcut
  # cannot reopen the old executable between the close and the atomic swap.
  $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $mutex = [System.Threading.Mutex]::new($false, "Local\CodexSkinStudio.$sid.ThemeManager")
  try {
    $acquired = $false
    try { $acquired = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $acquired = $true }
    if (-not $acquired) { throw 'Close the DreamSkin theme manager before replacing the runtime.' }
    return $mutex
  } catch {
    $mutex.Dispose()
    throw
  }
}

function Assert-DreamSkinRuntimeTree {
  param([Parameter(Mandatory = $true)][string]$Path)
  $root = [System.IO.Path]::GetFullPath($Path)
  if (-not (Test-Path -LiteralPath $root -PathType Container)) {
    throw "Dream Skin runtime directory does not exist: $root"
  }
  if (-not (Get-Command Assert-DreamSkinNoReparseComponents -ErrorAction SilentlyContinue)) {
    throw 'Dream Skin managed-path validation is unavailable.'
  }
  Assert-DreamSkinNoReparseComponents -Path $root
  foreach ($item in Get-ChildItem -LiteralPath $root -Recurse -Force -ErrorAction Stop) {
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
      throw "Dream Skin runtime contains a junction or symbolic link: $($item.FullName)"
    }
  }
}

function Remove-DreamSkinRuntimeTree {
  param(
    [Parameter(Mandatory = $true)][string]$Path,
    [Parameter(Mandatory = $true)][string]$StateRoot
  )
  $fullPath = [System.IO.Path]::GetFullPath($Path)
  $fullStateRoot = [System.IO.Path]::GetFullPath($StateRoot)
  if (-not (Test-DreamSkinPathWithin -Path $fullPath -Root $fullStateRoot)) {
    throw "Refusing to remove a runtime path outside the Dream Skin state root: $fullPath"
  }
  if (-not (Test-Path -LiteralPath $fullPath)) { return }
  Assert-DreamSkinRuntimeTree -Path $fullPath
  Remove-Item -LiteralPath $fullPath -Recurse -Force -ErrorAction Stop
}

function Suspend-DreamSkinUpgradeWatcher {
  param([object]$State, [object]$Codex, [string]$StateRoot)
  # Setup holds the operation mutex. Only the bundled watcher can hold the
  # engine image open. Never stop Codex, a source build, or an unrelated Node.
  if (!$State -or !$Codex -or !$State.injectorPid -or !$State.injectorStartedAt -or
      !$State.managedCodexPid -or !$State.managedCodexStartedAt -or !$State.port -or
      !$State.browserId -or !$State.nodePath -or !$State.injectorPath) { return $false }
  $engine = Get-DreamSkinRuntimeEnginePaths -StateRoot $StateRoot
  $node = Join-Path $engine.Runtime 'node\node.exe'
  $scriptFile = Join-Path $engine.Scripts 'injector.mjs'
  if (!(Test-DreamSkinPathEqual $State.nodePath $node) -or
      !(Test-DreamSkinPathEqual $State.injectorPath $scriptFile) -or
      (Get-DreamSkinProcessStartedAt -ProcessId $State.injectorPid) -cne "$($State.injectorStartedAt)" -or
      (Get-DreamSkinProcessStartedAt -ProcessId $State.managedCodexPid) -cne "$($State.managedCodexStartedAt)") {
    return $false
  }
  Assert-DreamSkinNoReparseComponents $node
  Assert-DreamSkinNoReparseComponents $scriptFile
  Assert-DreamSkinPort -Port $State.port
  $listeners = @(Get-DreamSkinPortListeners -Port $State.port)
  if (!$listeners.Count -or @($listeners | Where-Object { $_.OwningProcess -ne $State.managedCodexPid }).Count) {
    return $false
  }
  $identity = Get-DreamSkinVerifiedCdpIdentity -Port $State.port -Codex $Codex
  if (!$identity -or $identity.BrowserId -cne "$($State.browserId)") { return $false }
  $resume = !(Test-DreamSkinPaused -StateRoot $StateRoot)
  # This rechecks the process handle, start time, image and full watcher arguments.
  if (!(Stop-DreamSkinRecordedInjector -State $State)) { throw 'Studio watcher did not stop.' }
  return $resume
}

function Resume-DreamSkinUpgradeWatcher {
  param([object]$State, [string]$StateRoot)
  if (Test-DreamSkinPaused -StateRoot $StateRoot) { return }
  $current = Read-DreamSkinState -Path (Join-Path $StateRoot 'state.json')
  if (!$current) { return }
  foreach ($key in @('managedCodexPid','managedCodexStartedAt','browserId','port','profilePath','injectorPid','injectorStartedAt')) {
    if ("$($current.$key)" -cne "$($State.$key)") { return }
  }
  if ((Get-DreamSkinProcessStartedAt -ProcessId $State.managedCodexPid) -cne "$($State.managedCodexStartedAt)") { return }
  $engine = Get-DreamSkinRuntimeEnginePaths -StateRoot $StateRoot
  Assert-DreamSkinNoReparseComponents $engine.Start
  # Running in this PowerShell thread keeps the same reentrant operation
  # mutex until the verified start is complete, including after a rollback.
  & $engine.Start -Port $State.port -ProfilePath $State.profilePath -ExistingManagedSessionOnly -RequireUnpaused
}

# Windows PowerShell's Move-Item can fall back to a recursive file-by-file
# move when an executable is in use. Never split a live engine across folders.
function Rename-DreamSkinRuntimeDirectory {
  param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Destination,
    [Parameter(Mandatory = $true)][string]$StateRoot
  )
  $root = [IO.Path]::GetFullPath($StateRoot).TrimEnd('\')
  $from = [IO.Path]::GetFullPath($Source)
  $to = [IO.Path]::GetFullPath($Destination)
  $a = [IO.Path]::GetFileName($from)
  $b = [IO.Path]::GetFileName($to)
  $backup = $a -ceq 'engine' -and $b -cmatch '^\.engine-backup-[0-9a-f]{32}\z'
  $commit = $a -cmatch '^\.engine-(?:staging|backup)-[0-9a-f]{32}\z' -and $b -ceq 'engine'
  if ((!$backup -and !$commit) -or [IO.Path]::GetDirectoryName($from) -ine $root -or
      [IO.Path]::GetDirectoryName($to) -ine $root) { throw 'Invalid runtime rename boundary.' }

  # All three names are siblings. Directory.Move only renames on this volume,
  # fails if a target exists, and cannot fall back to copying individual files.
  $delays = @(80, 150, 280, 500, 800, 1200)
  for ($i = 0; ; $i++) {
    Assert-DreamSkinNoReparseComponents -Path $from
    Assert-DreamSkinNoReparseComponents -Path $to
    if (![IO.Directory]::Exists($from) -or [IO.Directory]::Exists($to) -or [IO.File]::Exists($to)) {
      throw 'The managed runtime changed during installation.'
    }
    try {
      [IO.Directory]::Move($from, $to)
      return
    } catch {
      $cause = $_.Exception.GetBaseException()
      if (($cause.HResult -band 0xffff) -notin @(5, 32, 33)) { throw }
      if ($i -ge $delays.Count) {
        $failure = [IO.IOException]::new('The Studio runtime is busy or access was denied. Close tools using its files and try again.', $cause)
        $failure.Data['StudioRuntimeBusy'] = $true
        throw $failure
      }
      Start-Sleep -Milliseconds $delays[$i]
    }
  }
}

function Install-DreamSkinRuntimeEngine {
  param(
    [Parameter(Mandatory = $true)][string]$SkillRoot,
    [Parameter(Mandatory = $true)][string]$StateRoot,
    [switch]$ReuseInstalledBinaries
  )
  if (-not (Get-Command Ensure-DreamSkinManagedDirectory -ErrorAction SilentlyContinue)) {
    throw 'Dream Skin managed-directory validation is unavailable.'
  }

  $sourceRoot = [System.IO.Path]::GetFullPath($SkillRoot)
  $fullStateRoot = [System.IO.Path]::GetFullPath($StateRoot)
  $engine = Get-DreamSkinRuntimeEnginePaths -StateRoot $fullStateRoot
  $required = @(
    'VERSION',
    'assets\blank.png',
    'assets\compat-profile-client.mjs',
    'assets\dream-skin.css',
    'assets\renderer-inject.js',
    'assets\safe-css-policy.json',
    'assets\safe-css-validator.mjs',
    'assets\selectors.json',
    'assets\studio-appearance.js',
    'assets\theme-package-validator.mjs',
    'assets\theme.json',
    'presets\preset-gothic-void-crusade\background.jpg',
    'presets\preset-gothic-void-crusade\theme.json',
    'scripts\apply-community-theme.ps1',
    'scripts\common-windows.ps1',
    'scripts\check-update.ps1',
    'scripts\config-utf8.ps1',
    'scripts\image-metadata.mjs',
    'scripts\injector.mjs',
    'scripts\install-dream-skin.ps1',
    'scripts\localization-windows.ps1',
    'scripts\manager-command.ps1',
    'scripts\restore-dream-skin.ps1',
    'scripts\start-dream-skin.ps1',
    'scripts\studio-session.mjs',
    'scripts\studio-scene-relay.mjs',
    'scripts\theme-windows.ps1',
    'scripts\tray-dream-skin.ps1',
    'scripts\StudioTrayGlyph.cs',
    'assets\theme-manager\DreamSkin.ThemeManager.exe',
    'scripts\validate-safe-css-file.mjs',
    'scripts\verify-dream-skin.ps1',
    'studio-catalog\gallery.mjs',
    'studio-catalog\catalog.mjs',
    'studio-catalog\vendor\steam-discovery.mjs',
    'studio-catalog\vendor\wallpaper-scan.mjs',
    'studio-catalog\vendor\LICENSE'
  )
  $sourceHasBundledRuntime = Test-Path -LiteralPath (Join-Path $sourceRoot 'runtime') `
    -PathType Container
  $bundledNodeFiles = @('runtime\node\node.exe', 'runtime\node\LICENSE')
  if ($sourceHasBundledRuntime -or $ReuseInstalledBinaries) {
    $required += $bundledNodeFiles
  }

  # The slim installed payload can repair scripts and assets with the same
  # version's original executables. An update always comes from the full Setup.
  $rootFiles = @('VERSION')
  $layoutMarker = 'installed-runtime.txt'
  $sourceMarker = Join-Path $sourceRoot $layoutMarker
  $engineMarker = Join-Path $engine.Root $layoutMarker
  Assert-DreamSkinNoReparseComponents -Path $sourceMarker
  $sourceHasSharedLayout = Test-Path -LiteralPath $sourceMarker -PathType Leaf
  if ($sourceHasSharedLayout) {
    if ((Read-DreamSkinUtf8File -Path $sourceMarker).Trim() -cne 'shared-engine-v1') {
      throw 'The Dream Skin runtime layout could not be verified. Run the offline installer again.'
    }
    $rootFiles += $layoutMarker
  }

  $reusedFiles = @()
  if ($ReuseInstalledBinaries) {
    Assert-DreamSkinNoReparseComponents -Path $engineMarker
    Assert-DreamSkinNoReparseComponents -Path $engine.Version
    Assert-DreamSkinNoReparseComponents -Path (Join-Path $sourceRoot 'VERSION')
    if (-not $sourceHasSharedLayout -or
        -not (Test-Path -LiteralPath $engineMarker -PathType Leaf) -or
        (Read-DreamSkinUtf8File -Path $engineMarker).Trim() -cne 'shared-engine-v1' -or
        -not (Test-Path -LiteralPath $engine.Version -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $sourceRoot 'VERSION') -PathType Leaf) -or
        (Read-DreamSkinUtf8File -Path $engine.Version).Trim() -cne
          (Read-DreamSkinUtf8File -Path (Join-Path $sourceRoot 'VERSION')).Trim()) {
      throw 'The installed Dream Skin runtime cannot be repaired from this payload. Run the offline installer again.'
    }
    $reusedFiles = $bundledNodeFiles + @('assets\theme-manager\DreamSkin.ThemeManager.exe')
    foreach ($relative in $reusedFiles) {
      if (Test-Path -LiteralPath (Join-Path $sourceRoot $relative)) {
        throw "The slim repair payload unexpectedly contains a bundled executable or license: $relative"
      }
    }
  }
  foreach ($relative in $required) {
    $requiredRoot = $sourceRoot
    if ($relative -in $reusedFiles) {
      $requiredRoot = $engine.Root
      Assert-DreamSkinNoReparseComponents -Path (Join-Path $requiredRoot $relative)
    }
    if (-not (Test-Path -LiteralPath (Join-Path $requiredRoot $relative) -PathType Leaf)) {
      throw "Dream Skin runtime source is incomplete: $relative"
    }
  }
  $sourceDirectories = @('assets', 'scripts', 'presets', 'studio-catalog')
  if (Test-Path -LiteralPath (Join-Path $sourceRoot 'studio-scene')) {
    $sourceDirectories += 'studio-scene'
  }
  if ($sourceHasBundledRuntime) {
    $sourceDirectories += 'runtime'
  }
  foreach ($directoryName in $sourceDirectories) {
    $sourceDirectory = Join-Path $sourceRoot $directoryName
    if ((Test-DreamSkinPathEqual -Left $fullStateRoot -Right $sourceDirectory) -or
      (Test-DreamSkinPathWithin -Path $fullStateRoot -Root $sourceDirectory)) {
      throw "Dream Skin state root cannot be created inside its runtime source: $fullStateRoot"
    }
    Assert-DreamSkinRuntimeTree -Path $sourceDirectory
  }

  Ensure-DreamSkinManagedDirectory -Path $fullStateRoot -Root $fullStateRoot
  $token = [guid]::NewGuid().ToString('N')
  $stagingRoot = Join-Path $fullStateRoot ".engine-staging-$token"
  $backupRoot = Join-Path $fullStateRoot ".engine-backup-$token"
  Ensure-DreamSkinManagedDirectory -Path $stagingRoot -Root $fullStateRoot

  $managerMaintenance = $null
  try {
    $managerMaintenance = Enter-DreamSkinThemeManagerMaintenance
    foreach ($name in $rootFiles) {
      Copy-Item -LiteralPath (Join-Path $sourceRoot $name) -Destination $stagingRoot -Force -ErrorAction Stop
    }
    foreach ($directoryName in $sourceDirectories) {
      Copy-Item -LiteralPath (Join-Path $sourceRoot $directoryName) -Destination $stagingRoot `
        -Recurse -Force -ErrorAction Stop
    }
    $reusedSourceHashes = @{}
    foreach ($relative in $reusedFiles) {
      $installedFile = Join-Path $engine.Root $relative
      Assert-DreamSkinNoReparseComponents -Path $installedFile
      $reusedSourceHashes[$relative] = (Get-FileHash -LiteralPath $installedFile -Algorithm SHA256).Hash
      $stagedFile = Join-Path $stagingRoot $relative
      Ensure-DreamSkinManagedDirectory -Path (Split-Path -Parent $stagedFile) -Root $stagingRoot
      Copy-Item -LiteralPath $installedFile -Destination $stagedFile -ErrorAction Stop
    }
    Assert-DreamSkinRuntimeTree -Path $stagingRoot
    foreach ($relative in $required) {
      if (-not (Test-Path -LiteralPath (Join-Path $stagingRoot $relative) -PathType Leaf)) {
        throw "Staged Dream Skin runtime is incomplete: $relative"
      }
    }

    $sourcePrefix = $sourceRoot.TrimEnd('\') + '\'
    $sourceFileRoots = @($sourceDirectories | ForEach-Object { Join-Path $sourceRoot $_ })
    $stagedDirectories = $sourceDirectories
    if ($ReuseInstalledBinaries -and -not $sourceHasBundledRuntime) {
      $stagedDirectories += 'runtime'
    }
    $stagedFileRoots = @($stagedDirectories | ForEach-Object { Join-Path $stagingRoot $_ })
    $sourceFiles = @($rootFiles | ForEach-Object { Get-Item -LiteralPath (Join-Path $sourceRoot $_) }) + @(
      Get-ChildItem -LiteralPath $sourceFileRoots -Recurse -File -Force -ErrorAction Stop
    )
    $stagedFiles = @($rootFiles | ForEach-Object { Get-Item -LiteralPath (Join-Path $stagingRoot $_) }) + @(
      Get-ChildItem -LiteralPath $stagedFileRoots -Recurse -File -Force -ErrorAction Stop
    )
    if (($sourceFiles.Count + $reusedFiles.Count) -ne $stagedFiles.Count) {
      throw 'Staged Dream Skin runtime file count does not match its source.'
    }
    foreach ($sourceFile in $sourceFiles) {
      $relative = $sourceFile.FullName.Substring($sourcePrefix.Length)
      $stagedFile = Join-Path $stagingRoot $relative
      if (-not (Test-Path -LiteralPath $stagedFile -PathType Leaf) -or
        (Get-FileHash -Algorithm SHA256 -LiteralPath $sourceFile.FullName).Hash -cne
        (Get-FileHash -Algorithm SHA256 -LiteralPath $stagedFile).Hash) {
        throw "Staged Dream Skin runtime failed hash verification: $relative"
      }
    }

    foreach ($relative in $reusedFiles) {
      $stagedFile = Join-Path $stagingRoot $relative
      if ((Get-FileHash -LiteralPath $stagedFile -Algorithm SHA256).Hash -cne $reusedSourceHashes[$relative]) {
        throw "Staged Dream Skin runtime failed hash verification: $relative"
      }
    }
    if ($ReuseInstalledBinaries) {
      Assert-DreamSkinTrustedNodeImage -Path (Join-Path $stagingRoot 'runtime\node\node.exe')
    }

    # Unblock only verified managed copies so shortcuts can honor RemoteSigned instead of bypassing policy.
    foreach ($runtimeScript in Get-ChildItem -LiteralPath (Join-Path $stagingRoot 'scripts') `
      -Filter '*.ps1' -Recurse -File -Force -ErrorAction Stop) {
      Unblock-File -LiteralPath $runtimeScript.FullName -ErrorAction Stop
    }
    if (Test-Path -LiteralPath (Join-Path $stagingRoot 'runtime') -PathType Container) {
      foreach ($runtimeFile in Get-ChildItem -LiteralPath (Join-Path $stagingRoot 'runtime') `
        -Recurse -File -Force -ErrorAction Stop) {
        Unblock-File -LiteralPath $runtimeFile.FullName -ErrorAction Stop
      }
    }

    $hasBackup = $false
    if (Test-Path -LiteralPath $engine.Root) {
      Assert-DreamSkinRuntimeTree -Path $engine.Root
      Rename-DreamSkinRuntimeDirectory -Source $engine.Root -Destination $backupRoot -StateRoot $fullStateRoot
      $hasBackup = $true
    }
    try {
      Rename-DreamSkinRuntimeDirectory -Source $stagingRoot -Destination $engine.Root -StateRoot $fullStateRoot
    } catch {
      $installError = $_.Exception.Message
      if ($hasBackup -and -not (Test-Path -LiteralPath $engine.Root)) {
        try {
          Rename-DreamSkinRuntimeDirectory -Source $backupRoot -Destination $engine.Root -StateRoot $fullStateRoot
          $hasBackup = $false
        } catch {
          throw "Dream Skin runtime update failed and its previous engine could not be restored. Backup preserved at ${backupRoot}: $installError"
        }
      }
      throw
    }
    if ($hasBackup) {
      try { Remove-DreamSkinRuntimeTree -Path $backupRoot -StateRoot $fullStateRoot } catch {
        try {
          Write-Warning "Installed the new runtime but could not remove its previous backup: $($_.Exception.Message)"
        } catch {
          # Cleanup must never make a committed runtime update look unsuccessful.
        }
      }
    }
    return Get-DreamSkinRuntimeEnginePaths -StateRoot $fullStateRoot
  } finally {
    if ($null -ne $managerMaintenance) {
      $managerMaintenance.ReleaseMutex()
      $managerMaintenance.Dispose()
    }
    if (Test-Path -LiteralPath $stagingRoot) {
      try { Remove-DreamSkinRuntimeTree -Path $stagingRoot -StateRoot $fullStateRoot } catch {
        try {
          Write-Warning "Could not remove the staged Dream Skin runtime: $($_.Exception.Message)"
        } catch {
          # Cleanup must never mask the runtime installation result.
        }
      }
    }
  }
}

function Test-DreamSkinCommandLineToken {
  param([string]$CommandLine, [string]$Token)
  if (-not $CommandLine -or -not $Token) { return $false }
  $pattern = '(?i)(?:^|[\s"])' + [regex]::Escape($Token) + '(?=$|[\s"])'
  return [regex]::IsMatch($CommandLine, $pattern)
}

function Get-DreamSkinCodexDebugArgumentStatus {
  param(
    [Parameter(Mandatory = $true)][AllowEmptyCollection()][object[]]$Processes,
    [Parameter(Mandatory = $true)][int]$Port
  )
  Assert-DreamSkinPort -Port $Port
  $flag = "--remote-debugging-port=$Port"
  $encodedFlag = [Uri]::EscapeDataString($flag)
  $sawReadableCommandLine = $false
  $sawProtocolRedirect = $false
  foreach ($process in $Processes) {
    $commandLine = "$($process.CommandLine)"
    if (-not $commandLine) { continue }
    $sawReadableCommandLine = $true
    $protocolPattern = '(?i)(?<!\S)"?(?<url>codex://[^\s"]*)"?'
    $protocolMatches = [regex]::Matches($commandLine, $protocolPattern)
    foreach ($protocolMatch in $protocolMatches) {
      $protocolArgument = $protocolMatch.Groups['url'].Value
      if ($protocolArgument.IndexOf($encodedFlag, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $protocolArgument.IndexOf($flag, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        $sawProtocolRedirect = $true
      }
    }
    $rawArguments = [regex]::Replace($commandLine, $protocolPattern, ' ')
    if (Test-DreamSkinCommandLineToken -CommandLine $rawArguments -Token $flag) {
      return 'forwarded'
    }
  }
  if ($sawProtocolRedirect) { return 'protocol-redirected' }
  if ($sawReadableCommandLine) { return 'not-forwarded' }
  return 'uninspectable'
}

function ConvertTo-DreamSkinProcessArgument {
  param([Parameter(Mandatory = $true)][AllowEmptyString()][string]$Value)
  if ($Value.Contains('"')) { throw 'Process arguments containing a double quote are not supported.' }
  if ($Value.Length -eq 0) { return '""' }
  if ($Value -notmatch '\s') { return $Value }
  $escaped = [regex]::Replace($Value, '(\\+)$', '$1$1')
  return '"' + $escaped + '"'
}

function ConvertTo-DreamSkinArgumentLine {
  param([AllowEmptyCollection()][string[]]$Arguments = @())
  return (($Arguments | ForEach-Object { ConvertTo-DreamSkinProcessArgument -Value $_ }) -join ' ')
}

function Get-DreamSkinProcessExecutablePath {
  param([Parameter(Mandatory = $true)][object]$ProcessInfo)
  if ($ProcessInfo.ExecutablePath) { return "$($ProcessInfo.ExecutablePath)" }
  try {
    $process = Get-Process -Id ([int]$ProcessInfo.ProcessId) -ErrorAction Stop
    if ($process.Path) { return "$($process.Path)" }
    return "$($process.MainModule.FileName)"
  } catch {
    return $null
  }
}

# Windows PowerShell 5.1 promotes redirected native-command stderr lines to
# ErrorRecords; while $ErrorActionPreference is 'Stop' the first stderr line
# becomes a terminating NativeCommandError before the exit code can be read.
# Run the command with the preference relaxed and report output + exit code.
function Invoke-DreamSkinNative {
  param(
    [Parameter(Mandatory = $true)][string]$FilePath,
    [string[]]$ArgumentList = @(),
    [switch]$DiscardStderr
  )
  $previousPreference = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try {
    if ($DiscardStderr) {
      $nativeOutput = @(& $FilePath @ArgumentList 2>$null)
    } else {
      $nativeOutput = @(& $FilePath @ArgumentList 2>&1)
    }
    $exitCode = $LASTEXITCODE
    $output = @($nativeOutput | ForEach-Object { "$_" })
    return [pscustomobject]@{ Output = $output; ExitCode = $exitCode }
  } finally {
    $ErrorActionPreference = $previousPreference
  }
}

function ConvertFrom-DreamSkinUtf8Base64 {
  param(
    [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Value
  )
  try {
    $bytes = [Convert]::FromBase64String($Value.Trim())
    return ([System.Text.UTF8Encoding]::new($false, $true)).GetString($bytes)
  } catch {
    throw 'The native UTF-8 probe returned invalid data.'
  }
}

function Import-DreamSkinPowerShellSecurityModule {
  $command = Get-Command Get-AuthenticodeSignature -CommandType Cmdlet -ErrorAction SilentlyContinue
  if ($command) { return }
  try {
    Import-Module Microsoft.PowerShell.Security -ErrorAction Stop
  } catch {
    $modulePath = Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1'
    if (-not (Test-Path -LiteralPath $modulePath -PathType Leaf)) {
      throw "PowerShell security module is unavailable: $($_.Exception.Message)"
    }
    Import-Module $modulePath -ErrorAction Stop
  }
  $command = Get-Command Get-AuthenticodeSignature -CommandType Cmdlet -ErrorAction SilentlyContinue
  if (-not $command) {
    throw 'PowerShell security module loaded, but Get-AuthenticodeSignature is unavailable.'
  }
}

function Assert-DreamSkinTrustedNodeImage {
  param([Parameter(Mandatory = $true)][string]$Path)

  # Runs BEFORE the binary is ever executed. Get-DreamSkinValidatedNodeRuntime
  # learns the version by running `node -p`, so any authenticity check placed
  # after that point would already have executed attacker-controlled code.
  Import-DreamSkinPowerShellSecurityModule
  $signature = Get-AuthenticodeSignature -LiteralPath $Path -ErrorAction Stop
  if ("$($signature.Status)" -ine 'Valid') {
    throw "The Node.js runtime is not validly signed: $Path ($($signature.Status))."
  }
  $subject = "$($signature.SignerCertificate.Subject)"
  # Publisher names observed on official Node.js builds. The subject is echoed
  # in the failure so an unexpected-but-legitimate publisher can be identified
  # and added deliberately, rather than the check being loosened blindly.
  if ($subject -notmatch '(?i)O=("?)(OpenJS Foundation|Node\.js Foundation|Microsoft Corporation|GitHub, Inc\.)') {
    throw "The Node.js runtime is signed by an unexpected publisher: $subject"
  }
}

function Get-DreamSkinValidatedNodeRuntime {
  param(
    [Parameter(Mandatory = $true)][string]$Path,
    [int]$MinimumMajor = 22
  )
  $candidate = [System.IO.Path]::GetFullPath($Path)
  if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
    throw "Node.js runtime does not exist: $candidate"
  }
  Assert-DreamSkinTrustedNodeImage -Path $candidate
  # Windows PowerShell 5.1 decodes redirected native stdout through the active
  # console code page. Node writes UTF-8, so a non-ASCII temporary path can be
  # corrupted before Test-Path sees it. Keep the transport ASCII-only and
  # decode the original UTF-8 bytes explicitly; never fall back to the
  # candidate when the identity probe is invalid.
  $pathProbe = Invoke-DreamSkinNative -FilePath $candidate -ArgumentList @(
    '-e', "process.stdout.write(process.versions.node + '|' + Buffer.from(process.execPath, 'utf8').toString('base64'))"
  ) -DiscardStderr
  $probeOutput = ($pathProbe.Output -join '').Trim() -split '\|', 2
  $version = if ($probeOutput.Count -eq 2) { $probeOutput[0] } else { '' }
  $encodedRuntimePath = if ($probeOutput.Count -eq 2) { $probeOutput[1] } else { '' }
  if ($pathProbe.ExitCode -ne 0 -or -not $version) { throw 'The Node.js runtime could not be validated.' }
  $runtimePath = ''
  if ($pathProbe.ExitCode -eq 0 -and $encodedRuntimePath) {
    try {
      $runtimePath = ConvertFrom-DreamSkinUtf8Base64 -Value $encodedRuntimePath
    } catch {
      $runtimePath = ''
    }
  }
  $runtimePathExists = $false
  if ($runtimePath) {
    try { $runtimePathExists = Test-Path -LiteralPath $runtimePath -PathType Leaf } catch {}
  }
  if ($pathProbe.ExitCode -ne 0 -or -not $runtimePath -or -not $runtimePathExists) {
    $reason = 'path-not-found'
    if ($pathProbe.ExitCode -ne 0) { $reason = 'probe-exit' }
    elseif (-not $encodedRuntimePath) { $reason = 'empty-output' }
    elseif (-not $runtimePath) { $reason = 'invalid-output' }
    throw "The Node.js executable path could not be validated ($reason)."
  }
  $major = 0
  if (-not [int]::TryParse(($version -split '\.')[0], [ref]$major) -or $major -lt $MinimumMajor) {
    throw "Node.js $MinimumMajor or newer is required; found $version at $runtimePath."
  }
  return [pscustomobject]@{ Path = $runtimePath; Version = $version; Major = $major }
}

function Get-DreamSkinNodeRuntime {
  param([int]$MinimumMajor = 22)

  # The runtime that runs Safe CSS validation, theme-package validation, image
  # metadata limits and the injector must not be redirectable: anyone able to
  # write HKCU\Environment (no admin needed) could otherwise point every
  # validator at their own node.exe and bypass all of them at once. So there is
  # no environment-variable override.
  #
  # The installed engine must use its own Node.js. The repository and the
  # portable manager retain the signature-checked PATH fallback.
  $runtimeRoot = Split-Path -Parent $PSScriptRoot
  $bundledNode = Join-Path $runtimeRoot 'runtime\node\node.exe'
  $installedEngine = Get-DreamSkinRuntimeEnginePaths
  if (Test-DreamSkinPathEqual -Left $runtimeRoot -Right $installedEngine.Root) {
    Assert-DreamSkinNoReparseComponents -Path $bundledNode
    if (-not (Test-Path -LiteralPath $bundledNode -PathType Leaf)) {
      throw 'The installed Dream Skin Node.js runtime is missing. Run the offline installer again.'
    }
  }
  if (Test-Path -LiteralPath $bundledNode -PathType Leaf) {
    return Get-DreamSkinValidatedNodeRuntime -Path $bundledNode -MinimumMajor $MinimumMajor
  }

  $command = Get-Command node.exe -ErrorAction SilentlyContinue
  if (-not $command) { $command = Get-Command node -ErrorAction SilentlyContinue }
  if (-not $command) {
    throw "The bundled Node.js runtime is missing ($bundledNode) and Node.js $MinimumMajor or newer was not found in PATH."
  }
  return Get-DreamSkinValidatedNodeRuntime -Path $command.Source -MinimumMajor $MinimumMajor
}

function ConvertTo-DreamSkinCodexInstall {
  param(
    [Parameter(Mandatory = $true)][object]$Package,
    [AllowNull()][object]$Manifest
  )
  if ("$($Package.Name)" -ine 'OpenAI.Codex' -or -not $Package.InstallLocation -or
    -not $Package.PackageFullName -or -not $Package.PackageFamilyName -or
    "$($Package.SignatureKind)" -ine 'Store' -or [bool]$Package.IsDevelopmentMode) {
    return $null
  }
  $packageRoot = "$($Package.InstallLocation)"
  $executable = Join-Path $packageRoot 'app\ChatGPT.exe'
  if (-not (Test-Path -LiteralPath $executable)) { return $null }
  try {
    if (-not $PSBoundParameters.ContainsKey('Manifest')) {
      $Manifest = Get-AppxPackageManifest -Package $Package -ErrorAction Stop
    }
    $applications = @($Manifest.Package.Applications.Application | Where-Object {
      "$($_.Executable)".Replace('/', '\') -ieq 'app\ChatGPT.exe'
    })
    # Store builds with Skydive register two launch modes for ChatGPT.exe.
    # Only the parameterless App is the desktop client. Do not pick by order
    # or treat arbitrary extra executable matches as trusted aliases.
    if ($applications.Count -eq 2) {
      $auxiliary = @($applications | Where-Object { $_.Id -ceq 'Skydive' })
      if ($auxiliary.Count -ne 1 -or $auxiliary[0].Parameters -cne '--open-skydive') { return $null }
      $applications = @($applications | Where-Object { $_.Id -ceq 'App' })
    }
    if ($applications.Count -ne 1 -or $applications[0].Id -cne 'App') { return $null }
    if ($applications[0].PSObject.Properties['Parameters'] -and $applications[0].Parameters) { return $null }
    $applicationId = "$($applications[0].Id)"
  } catch {
    return $null
  }
  $packageFamilyName = "$($Package.PackageFamilyName)"
  if ($packageFamilyName -cnotmatch '^[A-Za-z0-9._-]{1,128}$' -or
    $applicationId -cnotmatch '^[A-Za-z0-9._-]{1,64}$') {
    return $null
  }
  return [pscustomobject]@{
    PackageRoot = $packageRoot
    Executable = $executable
    Version = "$($Package.Version)"
    PackageFullName = "$($Package.PackageFullName)"
    PackageFamilyName = $packageFamilyName
    ApplicationId = $applicationId
    AppUserModelId = "$packageFamilyName!$applicationId"
    SignatureKind = "$($Package.SignatureKind)"
  }
}

function Get-DreamSkinRegisteredCodexInstalls {
  $packages = @(Get-AppxPackage -Name 'OpenAI.Codex' -ErrorAction Stop | Sort-Object Version -Descending)
  $installs = @()
  foreach ($package in $packages) {
    $install = ConvertTo-DreamSkinCodexInstall -Package $package
    if ($null -ne $install) {
      $install | Add-Member -NotePropertyName RegisteredPackageVerified -NotePropertyValue $true
      $installs += $install
    }
  }
  return $installs
}

function Get-DreamSkinCodexInstall {
  $installs = @(Get-DreamSkinRegisteredCodexInstalls)
  if ($installs.Count -eq 0) { throw 'STUDIO_CODEX_PACKAGE_INVALID: The official OpenAI.Codex Store package is not installed or its identity cannot be validated.' }
  return $installs[0]
}

function Get-DreamSkinNotificationShortcutPath {
  # Never change the host Start menu from a staged or isolated installation.
  if ($env:LOCALAPPDATA -ine [Environment]::GetFolderPath('LocalApplicationData') -or
      $env:APPDATA -ine [Environment]::GetFolderPath('ApplicationData')) { return }
  $programs = [Environment]::GetFolderPath('Programs')
  if ($programs -and $programs -match '^[A-Za-z]:\\') {
    return [IO.Path]::Combine($programs, 'ChatGPT.lnk')
  }
}

function Get-DreamSkinNotificationShortcutInfo {
  param([string]$Path, [string]$StoreId)
  $shell = $apps = $app = $folder = $item = $wsh = $link = $null
  try {
    $shell = New-Object -ComObject Shell.Application
    $apps = $shell.NameSpace('shell:AppsFolder')
    $app = $apps.ParseName($StoreId)
    if (!$app -or $app.Path -cne $StoreId -or $app.Name -cne 'ChatGPT' -or
        $app.ExtendedProperty('System.AppUserModel.ID') -cne $StoreId) { return }
    $folder = $shell.NameSpace([IO.Path]::GetDirectoryName($Path))
    $item = $folder.ParseName([IO.Path]::GetFileName($Path))
    if (!$item -or $item.Path -ine $Path) { return }
    $wsh = New-Object -ComObject WScript.Shell
    $link = $wsh.CreateShortcut($Path)
    return @{
      Id = $item.ExtendedProperty('System.AppUserModel.ID')
      Target = $link.TargetPath
      Directory = $link.WorkingDirectory
      Arguments = $link.Arguments
      Description = $link.Description
      Icon = $link.IconLocation
      Hotkey = $link.Hotkey
      Style = $link.WindowStyle
    }
  } finally {
    foreach ($obj in @($link, $wsh, $item, $folder, $app, $apps, $shell)) {
      if ($null -ne $obj) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($obj) }
    }
  }
}

function Send-DreamSkinShortcutChange {
  param([string]$Path)
  if (!('CodexDreamSkin.StartMenu' -as [type])) {
    Initialize-DreamSkinProcessTemp
    Add-Type -Namespace CodexDreamSkin -Name StartMenu -MemberDefinition @"
[System.Runtime.InteropServices.DllImport("shell32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
public static extern void SHChangeNotify(int eventId, uint flags, string path, System.IntPtr extra);
"@
  }
  [CodexDreamSkin.StartMenu]::SHChangeNotify(0x2000, 0x2005, $Path, [IntPtr]::Zero)
  [CodexDreamSkin.StartMenu]::SHChangeNotify(0x1000, 0x2005, [IO.Path]::GetDirectoryName($Path), [IntPtr]::Zero)
}

function Sync-DreamSkinNotificationShortcut {
  param([hashtable]$Cache = @{})
  # Desktop notifications can recreate a Win32 link alongside the registered
  # Store entry. Preserve the link (including its notification identity) intact.
  try {
    $path = Get-DreamSkinNotificationShortcutPath
    if (!$path) { return }
    $file = [IO.FileInfo]::new($path)
    $skip = [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::ReadOnly
    if (!$file.Exists -or ($file.Attributes -band $skip) -or $file.Length -lt 76 -or $file.Length -gt 65536) {
      $Cache.Clear()
      return
    }
    $stamp = "$($file.LastWriteTimeUtc.Ticks)/$($file.Length)"
    if ($Cache.ContainsKey('Stamp') -and $Cache.Stamp -eq $stamp -and $Cache.Retry -gt [datetime]::UtcNow) { return }
    $Cache.Stamp = $stamp
    $Cache.Retry = [datetime]::UtcNow.AddMinutes(1)
    Assert-DreamSkinNoReparseComponents -Path $path
    $registered = @(Get-DreamSkinRegisteredCodexInstalls)
    if ($registered.Count -ne 1 -or $registered[0].AppUserModelId -cne 'OpenAI.Codex_2p2nqsd0c76g0!App') { return }
    $codex = $registered[0]
    Assert-DreamSkinCodexDirectLaunchTarget -Codex $codex
    $stream = [IO.File]::Open($path, 'Open', 'Read', 'Read')
    try {
      $file.Refresh()
      if (($file.Attributes -band $skip) -or $stamp -ne "$($file.LastWriteTimeUtc.Ticks)/$($stream.Length)" -or
          (Get-Item -LiteralPath $path -Force).LinkType) { return }
      $info = Get-DreamSkinNotificationShortcutInfo -Path $path -StoreId $codex.AppUserModelId
      if (!$info -or !$info.Id) { return }
      if ($info.Id -cne 'com.openai.codex' -or $info.Target -ine $codex.Executable -or
          $info.Directory -ine [IO.Path]::GetDirectoryName($codex.Executable) -or
          $info.Arguments -cne '' -or $info.Hotkey -cne '' -or $info.Description -cne 'ChatGPT' -or
          $info.Icon -cne ',0' -or $info.Style -ne 1) {
        $Cache.Retry = [datetime]::MaxValue
        return
      }
      [IO.File]::SetAttributes($path, ($file.Attributes -bor [IO.FileAttributes]::Hidden))
      $Cache.Clear()
    } finally { $stream.Dispose() }
    Send-DreamSkinShortcutChange -Path $path
  } catch {
    # A busy shell, unavailable AppX provider or in-progress update is nonfatal.
    Write-Verbose 'Start menu shortcut reconciliation deferred.'
  }
}

function Get-DreamSkinInstalledCodexUpdate {
  param([AllowNull()][object]$State, [AllowEmptyCollection()][object[]]$Installs)
  $running = $null
  if (-not [version]::TryParse("$($State.codexVersion)", [ref]$running) -or
      -not $State.codexPackageFamilyName) { return @{ available = $false } }
  $newest = $null
  foreach ($install in $Installs) {
    $version = $null
    if ("$($install.PackageFamilyName)" -ine "$($State.codexPackageFamilyName)" -or
        -not [version]::TryParse("$($install.Version)", [ref]$version)) { continue }
    if ($null -eq $newest -or $version -gt $newest) { $newest = $version }
  }
  if ($null -eq $newest -or $newest -le $running) { return @{ available = $false } }
  return @{ available = $true; runningVersion = $running.ToString(); installedVersion = $newest.ToString() }
}

function New-DreamSkinUpdaterLogCursor {
  param([Parameter(Mandatory = $true)][string]$LogRoot, [int]$ProcessId,
    [string]$Family, [string]$Version)
  if ($ProcessId -le 0 -or $Family -cnotmatch '^OpenAI\.Codex_[A-Za-z0-9]{13}$' -or
      $Version -cnotmatch '^\d+(?:\.\d+){3}$') { throw 'Invalid updater log identity.' }
  $cursor = @{ Root = $LogRoot; Pid = $ProcessId; Family = $Family; Version = $Version
    Started = [DateTimeOffset]::UtcNow; Files = @{}; Attempt = $null; AttemptAt = $null; HandoffAt = $null; HasMore = $false
    NewOffers = 0; OfferProof = $null; ToastTags = $null; ToastTargets = @{}; ToastInvocation = $null
    OfferedTicks = 0L; ClickAt = $null; LastClick = [DateTimeOffset]::MinValue; PendingWindow = $null
    LastReturned = $null; MainLog = $null; Signals = $null; ToastProcess = $null; TrayProcess = $null
    ToastServiceHint = $null; ToastServiceId = 0; ToastServiceCreated = $null }
  Read-DreamSkinUpdaterLog -Cursor $cursor -Baseline | Out-Null
  return $cursor
}

# The click path can run between a window-show event and the next display
# frame. Check each existing ancestor without creating PowerShell provider
# objects for every parent on every file. Missing/unreadable paths fail closed.
function Test-DreamSkinEventLogPath {
  param([string]$Path)
  try {
    $current = [IO.Path]::GetFullPath($Path)
    while ($current) {
      if ([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) { return $false }
      $current = [IO.Path]::GetDirectoryName($current)
    }
    return $true
  } catch { return $false }
}

# The five-second updater sweep is too slow to pair a freshly posted toast
# with its tag before a quick click. Reuse the existing idle wakeup. Check
# metadata on just the verified t0 log and only read newly appended bytes
# when its length changes. This hint cannot select a thread or move focus.
function Test-DreamSkinNewToastOffer {
  param([hashtable]$Cursor)
  if (!$Cursor.MainLog -or $Cursor.Attempt -or $Cursor.PendingWindow -or $Cursor.HasMore) { return $false }
  $now = [DateTimeOffset]::UtcNow
  if ($Cursor.NextOfferProbe -and $Cursor.NextOfferProbe -gt $now) { return $false }
  $Cursor.NextOfferProbe = $now.AddMilliseconds(650)
  try {
    $path = $Cursor.MainLog
    $entry = $Cursor.Files[$path]
    if (!$entry -or [IO.Path]::GetFileName($path) -cnotlike "codex-desktop-*-$($Cursor.Pid)-t0-*.log" -or
        !(Test-DreamSkinEventLogPath $path)) { return $false }
    $file = [IO.FileInfo]::new($path)
    $length = $file.Length
    if ($entry.Creation -ne $file.CreationTimeUtc -or $length -le $entry.Offset -or
        ($Cursor.ProbedLog -eq $path -and $Cursor.ProbedLength -eq $length)) { return $false }
    $stream = [IO.File]::Open($path,'Open','Read','ReadWrite, Delete')
    try {
      $count = [int][Math]::Min(16384L, $length - [long]$entry.Offset)
      $stream.Position = $length - $count
      $bytes = [byte[]]::new($count)
      if ($stream.Read($bytes, 0, $count) -ne $count) { return $false }
    } finally { $stream.Dispose() }
    $Cursor.ProbedLog = $path
    $Cursor.ProbedLength = $length
    $tail = $entry.Pending + [Text.Encoding]::UTF8.GetString($bytes)
    return $tail.Contains(' info [desktop-notifications] show notification actionCount=')
  } catch { return $false }
}

function Read-DreamSkinUpdaterLog {
  param([Parameter(Mandatory = $true)][hashtable]$Cursor, [switch]$Baseline)
  $now = [DateTimeOffset]::UtcNow
  if ($Cursor.AttemptAt -and ($now - $Cursor.AttemptAt).TotalHours -gt 24) {
    $Cursor.Attempt = $null; $Cursor.AttemptAt = $null; $Cursor.HandoffAt = $null
  }
  $Cursor.HasMore = $false
  foreach ($day in @((Get-Date).Date.AddDays(-1), (Get-Date).Date)) {
    $directory = Join-Path $Cursor.Root ($day.ToString('yyyy/MM/dd', [Globalization.CultureInfo]::InvariantCulture))
    if (!(Test-DreamSkinEventLogPath $directory)) {
      if ([IO.Directory]::Exists($directory)) { $Cursor.HasMore = $true }
      continue
    }
    try {
      $pattern = "codex-desktop-*-$($Cursor.Pid)-t0-*.log"
      $files = @([IO.DirectoryInfo]::new($directory).EnumerateFiles($pattern) |
        Where-Object { $_.Name -clike $pattern } | Sort-Object LastWriteTimeUtc | Select-Object -Last 32)
    } catch { $Cursor.HasMore = $true; continue }
    foreach ($file in $files) {
      try {
        if (!(Test-DreamSkinEventLogPath $file.FullName)) { $Cursor.HasMore = $true; continue }
        $Cursor.MainLog = $file.FullName
        $entry = $Cursor.Files[$file.FullName]
        if (!$entry) {
          $entry = @{ Offset = 0L; Pending = ''; Creation = $file.CreationTimeUtc }
          $Cursor.Files[$file.FullName] = $entry
          if ($Baseline) { $entry.Offset = $file.Length; continue }
        }
        if ($entry.Creation -ne $file.CreationTimeUtc -or $file.Length -lt $entry.Offset) {
          $entry.Offset = 0L; $entry.Pending = ''; $entry.Creation = $file.CreationTimeUtc
        }
        if ($Baseline) { $entry.Offset = $file.Length; continue }
        if ($file.Length -eq $entry.Offset) { continue }
        $fileStream = [IO.File]::Open($file.FullName, 'Open', 'Read', 'ReadWrite')
        try {
          [void]$fileStream.Seek($entry.Offset, 'Begin')
          $buffer = New-Object byte[] 262144
          $count = $fileStream.Read($buffer, 0, $buffer.Length)
          $entry.Offset += $count
          if ($fileStream.Length -gt $entry.Offset) { $Cursor.HasMore = $true }
        } finally { $fileStream.Dispose() }
        $content = $entry.Pending + [Text.Encoding]::UTF8.GetString($buffer, 0, $count)
        $lines = $content -split "`n", 0, 'SimpleMatch'
        $entry.Pending = $lines[-1]
        if ($entry.Pending.Length -gt 8192) { $entry.Pending = '' }
        for ($i = 0; $i -lt $lines.Count - 1; $i++) {
          $line = $lines[$i]
          # Keep the timestamp and at most one salted target in memory. Do not
          # persist notification contents, tags or conversation identifiers.
          if ($line.Length -le 8192 -and $line -cmatch '^([^ ]+) info \[desktop-notifications\] show notification actionCount=[0-9]{1,3}(?:\s|$)') {
            $sent = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParse($Matches[1], [ref]$sent) -and $sent -gt $Cursor.Started -and
                $sent -le $now.AddSeconds(1)) {
              $Cursor.NewOffers = [Math]::Min(2, [int]$Cursor.NewOffers + 1)
              $Cursor.OfferProof = if ($Cursor.NewOffers -eq 1) { New-DreamSkinToastTarget $line }
              $Cursor.OfferedTicks = [Math]::Max([long]$Cursor.OfferedTicks, $sent.UtcTicks)
            }
            continue
          }
          if ($line.Length -le 8192 -and $line -cmatch '^([^ ]+) info \[desktop-notifications\] notification click open notificationId=[a-z-]+\[.+\]\r?$') {
            $clicked = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParse($Matches[1], [ref]$clicked) -and
                $clicked -gt $Cursor.Started -and $clicked -le $now.AddSeconds(1) -and
                ($now - $clicked).TotalSeconds -le 12 -and $clicked -gt $Cursor.LastClick) {
              $Cursor.ClickAt = $clicked
              $Cursor.LastClick = $clicked
            }
            continue
          }
          if ($line.Length -gt 8192 -or $line -cnotmatch '^([^ ]+) .*\[windows-updater\] Windows update attempt acceptedAtMs=(\d{1,16}) attemptId=([0-9a-f-]{36}) .*family=([^ ]+) from=([^ ]+) .*outcome=([^ ]+) .*trigger=user(?:\s|$)') { continue }
          $timestampText = $Matches[1]; $acceptedText = $Matches[2]; $id = $Matches[3]
          $family = $Matches[4]; $version = $Matches[5]; $outcome = $Matches[6]
          $timestamp = [DateTimeOffset]::MinValue
          $guid = [guid]::Empty
          $accepted = 0L
          if ($family -cne $Cursor.Family -or $version -cne $Cursor.Version -or
              ![DateTimeOffset]::TryParse($timestampText, [ref]$timestamp) -or
              $timestamp -lt $Cursor.Started -or ($now - $timestamp).TotalHours -gt 24 -or
              $timestamp -gt $now.AddSeconds(5) -or ![guid]::TryParseExact($id, 'D', [ref]$guid) -or
              ![long]::TryParse($acceptedText, [ref]$accepted) -or
              $accepted -lt $Cursor.Started.ToUnixTimeMilliseconds() -or
              $accepted -gt $now.AddSeconds(5).ToUnixTimeMilliseconds() -or
              $accepted -lt $now.AddHours(-24).ToUnixTimeMilliseconds()) { continue }
          if ($outcome -in @('failed', 'cancelled', 'canceled', 'aborted')) {
            if ($Cursor.Attempt -ceq $guid.ToString()) { $Cursor.Attempt = $null; $Cursor.AttemptAt = $null; $Cursor.HandoffAt = $null }
            continue
          }
          if ($outcome -ceq 'handoff' -and $Cursor.Attempt -ceq $guid.ToString() -and
              $Cursor.AttemptAt -and $Cursor.AttemptAt.ToUnixTimeMilliseconds() -eq $accepted -and
              $line -cmatch ' handoffAtMs=(\d{1,16}) ' -and [long]$Matches[1] -ge $accepted -and
              [Math]::Abs([long]$Matches[1] - $timestamp.ToUnixTimeMilliseconds()) -le 5000) {
            $Cursor.HandoffAt = [DateTimeOffset]::FromUnixTimeMilliseconds([long]$Matches[1])
            continue
          }
          if ($outcome -cne 'accepted') { continue }
          if ($Cursor.Attempt -cne $guid.ToString() -or !$Cursor.AttemptAt -or
              $Cursor.AttemptAt.ToUnixTimeMilliseconds() -ne $accepted) { $Cursor.HandoffAt = $null }
          $Cursor.Attempt = $guid.ToString()
          $Cursor.AttemptAt = [DateTimeOffset]::FromUnixTimeMilliseconds($accepted)
        }
      } catch {
        # Do not hand off while a log file could not be completely inspected.
        $Cursor.HasMore = $true
        continue
      }
    }
  }
  return $Cursor.Attempt
}

# Only a local thread with a well-formed managed notification may be restored.
# Keep a one-use, salted digest in memory. Never pass the log line, title, UUID,
# toast XML, request details or reply text to the renderer or to a file.
function New-DreamSkinToastTarget {
  param([string]$Line)
  if (!$Line -or $Line.Length -gt 8192) { return }
  $uuid = '[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}'
  $prefix = '^\S+ info \[desktop-notifications\] show notification actionCount=0 kind=(?:turn-complete notificationId=turn-|question notificationId=async-question-)'
  if ($Line -cnotmatch ($prefix + '\["' + $uuid + '","[^"\\\x00-\x1f]{1,128}","local","(?<thread>' + $uuid + ')","' + $uuid + '"(?:,"(?:[^"\\\x00-\x1f]|\\.){1,4096}")?\]\r?$')) { return }
  $id = $Matches.thread
  if ([guid]$id -eq [guid]::Empty) { return }
  $salt = [guid]::NewGuid().ToString('N').ToUpperInvariant()
  $sha = [Security.Cryptography.SHA256]::Create()
  try {
    $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($salt + 'local:' + $id))
    return $salt + [BitConverter]::ToString($hash).Replace('-','')
  } finally { $sha.Dispose() }
}

# Snapshot numeric tags for the verified package only. No system-wide listener,
# notification text, user data directory access or idle history polling.
function Get-DreamSkinToastTags {
  param([string]$Application)
  if ($Application -cne 'OpenAI.Codex_2p2nqsd0c76g0!App') { return }
  try {
    $api = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType=WindowsRuntime]
    $tags = @{}
    foreach ($item in $api::History.GetHistory($Application)) {
      $tag = [string]$item.Tag
      if ($tag -cnotmatch '^[0-9]{1,20}$' -or $tags.ContainsKey($tag) -or $tags.Count -ge 64) { return }
      $tags[$tag] = $true
    }
    return $tags
  } catch { return }
}

function Sync-DreamSkinToastTags {
  param([hashtable]$Cursor, [string]$Application, [switch]$Baseline, [switch]$Activated)
  if (!$Baseline -and !$Activated -and !$Cursor.NewOffers) { return }
  $previous = $Cursor.ToastTags
  $current = Get-DreamSkinToastTags $Application
  $ticket = $null
  if (!$Cursor.ToastTargets -or !$previous -or !$current -or $Baseline -or $Cursor.HasMore -or $Cursor.Attempt) {
    $Cursor.ToastTargets = @{}
  } else {
    $added = @($current.Keys | Where-Object { !$previous.ContainsKey($_) })
    $removed = @($previous.Keys | Where-Object { !$current.ContainsKey($_) })
    # Do not guess from the most recent conversation. Only an unambiguous
    # newly issued tag followed by one contemporaneous removal can match.
    if ($Activated -and !$Cursor.NewOffers -and !$added.Count -and $removed.Count -eq 1) {
      $matched = $Cursor.ToastTargets[$removed[0]]
      if ($matched -and $matched.Expires -gt [DateTimeOffset]::UtcNow -and
          (!$Cursor.RequiredTag -or $Cursor.RequiredTag -ceq $removed[0])) { $ticket = $matched.Proof }
    } elseif (!$Activated -and $Cursor.NewOffers -eq 1 -and $Cursor.OfferProof -and
              $added.Count -eq 1 -and !$removed.Count) {
      $Cursor.ToastTargets[$added[0]] = @{ Proof = $Cursor.OfferProof; Expires = [DateTimeOffset]::UtcNow.AddHours(1) }
    }
    foreach ($tag in @($Cursor.ToastTargets.Keys)) {
      if (!$current.ContainsKey($tag) -or $Cursor.ToastTargets[$tag].Expires -le [DateTimeOffset]::UtcNow) {
        $Cursor.ToastTargets.Remove($tag)
      }
    }
  }
  $Cursor.ToastTags = $current
  $Cursor.NewOffers = 0
  $Cursor.OfferProof = $null
  if ($Activated) { $Cursor.RequiredTag = $null }
  return $ticket
}

# A canceled presentation is not a click. Only retire old tags which have
# disappeared. Do not absorb a concurrently arriving tag before its offer,
# consume an unrelated live ticket, or ask the renderer to navigate.
function Remove-DreamSkinDismissedToastTags {
  param([hashtable]$Cursor, [string]$Application)
  if (!$Cursor.ToastTargets.Count -or $Cursor.NewOffers -or $Cursor.HasMore -or $Cursor.Attempt) { return }
  $visible = Get-DreamSkinToastTags $Application
  if ($null -eq $visible) {
    $Cursor.ToastTargets = @{}
    $Cursor.ToastTags = $null
    return
  }
  foreach ($tag in @($Cursor.ToastTags.Keys)) {
    if (!$visible.ContainsKey($tag)) {
      $Cursor.ToastTags.Remove($tag)
      $Cursor.ToastTargets.Remove($tag)
    }
  }
}

function Invoke-DreamSkinToastSelection {
  param([hashtable]$Cursor, [object]$Notice, [object]$Browser, [object]$Owner,
        [object]$State, [string]$Root, [object]$Codex)
  if (!$Cursor.ToastTargets -or !$Cursor.ToastTargets.Count -or !$Notice.WindowsActivation) { return }
  try {
    # A successful managed click can have no duplicate at all. Never let a
    # stale receipt from that earlier click block this Windows-only activation.
    # A contemporaneous callback, however, already owns the navigation.
    $delivered = $Cursor.ClickAt -and $Cursor.ClickAt.UtcTicks -ge ($Notice.ActivatedTicks - 1200000L)
    if ($Cursor.ToastInvocation -and $Cursor.ToastInvocation.Id -eq $Notice.ProcessId -and
        [Math]::Abs($Notice.ActivatedTicks - $Cursor.ToastInvocation.Born) -le 1200000L) {
      $Cursor.RequiredTag = $Cursor.ToastInvocation.Tag
    }
    $proof = Sync-DreamSkinToastTags $Cursor $Codex.AppUserModelId -Activated
    if ($delivered -or $proof -cnotmatch '^[0-9A-F]{96}$' -or !$proof -or $Cursor.HasMore -or $Cursor.Attempt -or
        $Browser.HasExited -or $Owner.HasExited -or !$Notice.InputUnchanged -or
        !(Test-DreamSkinUpdateSessionCurrent $Root $State) -or
        !(Test-DreamSkinToastEndpoint $State $Browser $Codex)) { return }
    $engine = Get-DreamSkinRuntimeEnginePaths $Root
    $scriptFile = Join-Path $engine.Scripts 'studio-session.mjs'
    $node = Join-Path $engine.Runtime 'node\node.exe'
    if (!(Test-DreamSkinPathEqual $State.nodePath $node) -or !(Test-DreamSkinPathEqual $Owner.Path $node) -or
        !(Test-DreamSkinPathEqual $State.injectorPath (Join-Path $engine.Scripts 'injector.mjs'))) { return }
    Assert-DreamSkinNoReparseComponents -Path $node
    Assert-DreamSkinNoReparseComponents -Path $scriptFile
    if (!$Notice.InputUnchanged -or $Browser.HasExited -or $Owner.HasExited -or
        !(Test-DreamSkinUpdateSessionCurrent $Root $State)) { return }
    $deadline = $Notice.Shown.AddMilliseconds(1500).ToUnixTimeMilliseconds()
    if ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() -ge $deadline) { return }
    $null = Invoke-DreamSkinNative -FilePath $node -ArgumentList @(
      $scriptFile, 'notification-selection', "$($State.port)", $State.browserId, $proof, "$deadline") -DiscardStderr
  } catch { Write-Verbose 'The notification could not be matched to one visible local thread.' }
}

# Windows can launch the Store executable with a bare notification argument
# even though the running, isolated profile already handled that same click.
# We never replay notification data or take ownership of a regular Codex.
function Test-DreamSkinToastService {
  param([object]$Parent, [int]$Session)
  $service = Join-Path ([Environment]::SystemDirectory) 'svchost.exe'
  return $Parent -and $Parent.ProcessId -and $Parent.CreationDate -and $Parent.SessionId -eq $Session -and
    $Parent.ExecutablePath -ieq $service -and
    $Parent.CommandLine -match ('\A"?' + [regex]::Escape($service) + '"? -k UnistackSvcGroup(?: -p)? -s WpnUserService(?:_[0-9a-f]+)?\z')
}

function Test-DreamSkinToastLaunch {
  param([object]$Child, [object]$Parent, [string]$Executable, [int]$Session, [int]$ManagedPid)
  if (!$Child -or !$Parent -or !$Executable -or !$Child.ProcessId -or !$Parent.ProcessId -or
      $Child.ProcessId -eq $ManagedPid -or
      $Child.SessionId -ne $Session -or $Parent.SessionId -ne $Session -or
      $Child.ParentProcessId -ne $Parent.ProcessId -or !$Parent.CreationDate -or
      !$Child.CreationDate -or $Parent.CreationDate -gt $Child.CreationDate -or
      $Child.ExecutablePath -ine $Executable) { return $false }
  if (!(Test-DreamSkinToastService $Parent $Session)) { return $false }
  return $Child.CommandLine -cmatch ('\A"' + [regex]::Escape($Executable) + '" type=click&tag=[0-9]{1,20}\z')
}

function Test-DreamSkinToastPair {
  param([hashtable]$Cursor, [DateTimeOffset]$Shown, [DateTimeOffset]$Created, [DateTimeOffset]$Now, [int]$ProcessId = 0)
  $click = $Cursor.ClickAt
  if (!$click -or $click -le $Cursor.Started -or $Cursor.HasMore -or $Cursor.Attempt -or
      $click -gt $Now -or $Shown -gt $Now -or $Created -gt $Shown -or
      ($Now - $Shown).TotalSeconds -gt 3 -or ($Now - $click).TotalSeconds -gt 12 -or
      ($click - $Shown).TotalSeconds -gt 1) { return $false }
  # A cold launch may take several seconds to draw. A tray process coming
  # back into view must coincide with a new click, not its original launch.
  $returned = $Cursor.LastReturned
  $sameTray = $ProcessId -gt 0 -and $returned -and $returned.Id -eq $ProcessId -and
    $returned.Created -eq $Created -and $click -gt $returned.Click
  return [Math]::Abs(($Created - $click).TotalSeconds) -le 2 -or
    (($sameTray -or ($click - $Created).TotalSeconds -gt 12) -and ($Shown - $click).TotalSeconds -le 2)
}

function Test-DreamSkinToastEndpoint {
  param([object]$State, [object]$Browser, [object]$Codex)
  # The watcher already holds this exact process. Verify both live listener
  # snapshots against it, without rediscovering the same Store process via CIM.
  if ($Browser.HasExited -or $Browser.Id -ne $State.managedCodexPid -or
      $Browser.StartTime.ToUniversalTime().ToString('o') -cne $State.managedCodexStartedAt -or
      $Browser.Path -ine $Codex.Executable -or !$State.browserId) { return $false }
  for ($pass = 0; $pass -lt 2; $pass++) {
    $listeners = Get-DreamSkinPortListeners -Port $State.port
    if (!$listeners.Count -or $Browser.HasExited) { return $false }
    foreach ($listener in $listeners) {
      if ($listener.LocalAddress -notin @('127.0.0.1','::1') -or
          $listener.OwningProcess -ne $Browser.Id) { return $false }
    }
    if ($pass -eq 0) {
      $identity = Get-DreamSkinCdpBrowserIdentity -Port $State.port
      if (!$identity -or $identity.BrowserId -cne $State.browserId -or
          @(Get-DreamSkinCdpTargets -Port $State.port).Count -eq 0) { return $false }
    }
  }
  return $true
}

function ConvertFrom-DreamSkinToastProcess {
  param([object]$Row)
  if (!$Row['ProcessId'] -or !$Row['CreationDate']) { return }
  # The .NET Framework converter returns local time with Unspecified kind.
  # Stamp it explicitly before comparing it with a native UTC FILETIME.
  $created = [System.Management.ManagementDateTimeConverter]::ToDateTime($Row['CreationDate'])
  if ($created.Kind -eq [DateTimeKind]::Unspecified) { $created = [DateTime]::SpecifyKind($created, [DateTimeKind]::Local) }
  [pscustomobject]@{
    Name = $Row['Name']
    ProcessId = $Row['ProcessId']
    ParentProcessId = $Row['ParentProcessId']
    SessionId = $Row['SessionId']
    CreationDate = $created
    ExecutablePath = $Row['ExecutablePath']
    CommandLine = $Row['CommandLine']
  }
}

# Reuse the same local provider for the initial session check and the first
# click. Materialize the small result before releasing every provider handle.
function Get-DreamSkinToastProcessSnapshot {
  param([string]$Filter)
  $fields = 'Name','ProcessId','ParentProcessId','SessionId','CreationDate','ExecutablePath','CommandLine'
  $query = $results = $null
  try {
    $query = [System.Management.ManagementObjectSearcher]::new("SELECT $($fields -join ',') FROM Win32_Process WHERE $Filter")
    $results = $query.Get()
    $records = foreach ($row in $results) {
      try { ConvertFrom-DreamSkinToastProcess $row } finally { $row.Dispose() }
    }
    return $records
  } catch {
    Get-CimInstance Win32_Process -Filter $Filter -Property $fields -ErrorAction Stop
  } finally {
    if ($null -ne $results) { $results.Dispose() }
    if ($null -ne $query) { $query.Dispose() }
  }
}

# A newly created journal already identifies a candidate PID. Bind directly
# to that local Win32_Process key instead of running two process queries as
# the window opens. Accessing the first property loads the instance once.
# The caller must still pin the client and validate the full launch pair.
function Get-DreamSkinToastProcessRecord {
  param([int]$ProcessId, [string]$ImageName)
  if ($ProcessId -le 0 -or !$ImageName) { return }
  $row = $null
  try {
    $row = [System.Management.ManagementObject]::new("Win32_Process.Handle='$ProcessId'")
    if ($row['ProcessId'] -ne $ProcessId -or $row['Name'] -ine $ImageName) { return }
    return ConvertFrom-DreamSkinToastProcess $row
  } catch {
    # Retain the CIM path for hosts without the management assembly.
    $fields = 'Name','ProcessId','ParentProcessId','SessionId','CreationDate','ExecutablePath','CommandLine'
    $record = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcessId" -Property $fields -ErrorAction Stop
    if ($record -and $record.ProcessId -eq $ProcessId -and $record.Name -ieq $ImageName) { return $record }
  } finally { if ($null -ne $row) { $row.Dispose() } }
}

function Test-DreamSkinToastServiceIdentity {
  param([object]$Known)
  return [CodexDreamSkin.TaskbarWindow]::MatchesProcess(
    $Known.ProcessId, $Known.SessionId, $Known.ExecutablePath, $Known.CreationDate)
}

# A service record can save a second provider round-trip, but a PID alone
# is never a cache key.
function Get-DreamSkinToastParent {
  param([hashtable]$Cursor, [int]$ProcessId, [int]$Session)
  $known = $Cursor.ToastServiceHint
  if ($known -and $known.ProcessId -eq $ProcessId -and (Test-DreamSkinToastService $known $Session)) {
    if (Test-DreamSkinToastServiceIdentity $known) { return $known }
    $Cursor.ToastServiceHint = $null
  }
  $parent = Get-DreamSkinToastProcessRecord $ProcessId 'svchost.exe'
  if (Test-DreamSkinToastService $parent $Session) { $Cursor.ToastServiceHint = $parent; return $parent }
}

# Cache only a proven, still-live WPN process. No click is inferred from a
# filename, a PID, a new window, or the fact that a second client is running.
# A shell-started desktop client can outlive its window in the notification
# area. A bare launch is never a toast and never authorizes a close.
function Test-DreamSkinTrayClient {
  param($Client, $Browser, [string]$Executable)
  if (!$Client -or !$Client.CreationDate -or $Client.ProcessId -le 0 -or
      $Client.ProcessId -eq $Browser.Id -or $Client.SessionId -ne $Browser.SessionId -or
      $Client.ExecutablePath -ine $Executable -or !$Executable) { return $false }
  $line = "$($Client.CommandLine)".Trim()
  return ($line -ieq ('"' + $Executable + '"') -or $line -ieq $Executable)
}

function Watch-DreamSkinTrayClient {
  param($Cursor, $Browser, $Codex, $Candidates)
  if ($Cursor.TrayProcess) {
    if (!$Cursor.TrayProcess.HasExited) { return }
    $Cursor.Signals.WatchTray(0)
    $Cursor.TrayProcess.Dispose()
    $Cursor.TrayProcess = $null
  }
  foreach ($entry in $Candidates) {
    if (!(Test-DreamSkinTrayClient $entry $Browser $Codex.Executable)) { continue }
    $client = Get-Process -Id $entry.ProcessId -ErrorAction SilentlyContinue
    if (!$client) { continue }
    try {
      $null = $client.Handle
      if ($client.HasExited -or $Browser.HasExited -or $client.Path -ine $Codex.Executable -or
          $client.SessionId -ne $Browser.SessionId -or
          [Math]::Abs(($client.StartTime.ToUniversalTime() - $entry.CreationDate.ToUniversalTime()).Ticks) -ge 10) { continue }
      $Cursor.Signals.WatchTray([uint32]$client.Id)
      $Cursor.TrayProcess = $client
      $client = $null
      break
    } finally { if ($client) { $client.Dispose() } }
  }
}

# SW_SHOW alone can leave Electron's document hidden and video suspended.
# Forward a normal open to the already running private profile, never to the
# default Store client. Only a verified, previously hidden session needs this.
function Invoke-DreamSkinHiddenProfileWake {
  param($Browser, $State, $Root, $Codex, $Signals = $null, [uint32]$PlainId = 0)
  try {
    $Browser.Refresh()
    if ($Browser.HasExited -or $Browser.MainWindowHandle -ne [IntPtr]::Zero -or
        $Browser.Id -ne $State.managedCodexPid -or $Browser.Path -ine $Codex.Executable -or
        $Browser.StartTime.ToUniversalTime().ToString('o') -cne $State.managedCodexStartedAt -or
        !$Codex.RegisteredPackageVerified -or $Codex.PackageFullName -cne $State.codexPackageFullName) { return }
    $profile = Join-Path $Root 'cdp-profile'
    if (!(Test-DreamSkinPathEqual $profile $State.profilePath)) { return }
    Assert-DreamSkinNoReparseComponents -Path $profile
    $entry = Get-DreamSkinToastProcessRecord $Browser.Id ([IO.Path]::GetFileName($Codex.Executable))
    if (!$entry -or $entry.ExecutablePath -ine $Codex.Executable -or $entry.SessionId -ne $Browser.SessionId) { return }
    if (!(Test-DreamSkinStudioLaunchCommand $entry.CommandLine $Codex $State.port $profile)) { return }
    if ($Browser.HasExited -or !(Test-DreamSkinUpdateSessionCurrent $Root $State) -or
        ($Signals -and !$Signals.CanRestoreTray($PlainId))) { return }
    $null = Start-DreamSkinCodexDirect -Codex $Codex -Arguments @("--user-data-dir=$profile")
  } catch { Write-Verbose 'Private profile wake unavailable; keeping the existing windows.' }
}

function Restore-DreamSkinTrayWindow {
  param($Cursor, $Browser, $Owner, $State, $Root, $Codex)
  $other = $Cursor.TrayProcess
  if (!$other -or $other.HasExited -or $Owner.HasExited -or $Cursor.HasMore -or
      $Cursor.PendingWindow -or $other.Path -ine $Codex.Executable -or
      !(Test-DreamSkinToastEndpoint $State $Browser $Codex) -or
      !(Test-DreamSkinUpdateSessionCurrent -Root $Root -Original $State) -or
      $other.HasExited -or $Browser.HasExited -or $Owner.HasExited) { return $false }
  Invoke-DreamSkinHiddenProfileWake $Browser $State $Root $Codex $Cursor.Signals $other.Id
  if ($other.HasExited -or $Browser.HasExited -or $Owner.HasExited) { return $false }
  return $Cursor.Signals.RestoreTray([uint32]$other.Id)
}

function Watch-DreamSkinToastProcess {
  param([hashtable]$Cursor, [object]$Browser, [object]$Codex, [int]$NewId = 0)
  if (!$Cursor.Signals -or $Browser.HasExited -or !$Codex) { return }
  if ($Cursor.ToastProcess -and !$Cursor.ToastProcess.HasExited -and
      $Cursor.TrayProcess -and !$Cursor.TrayProcess.HasExited) { return }
  if ($Cursor.ToastProcess -and $Cursor.ToastProcess.HasExited) {
    $Cursor.Signals.WatchToast(0)
    $Cursor.ToastProcess.Dispose()
    $Cursor.ToastProcess = $null
  }
  $exeName = [IO.Path]::GetFileName($Codex.Executable)
  if ($exeName -notin @('ChatGPT.exe','Codex.exe')) { return }
  if ($NewId) {
    if ($NewId -le 0 -or $NewId -eq $Browser.Id) { return }
    $candidates = Get-DreamSkinToastProcessRecord $NewId $exeName
  } else {
    # Use the existing one-time attach query to also identify this session's
    # push service. Never poll for it or keep a handle across service restarts.
    $service = "Name='svchost.exe' AND CommandLine LIKE '% -s WpnUserService%'"
    $rows = Get-DreamSkinToastProcessSnapshot "SessionId=$([int]$Browser.SessionId) AND (Name='$exeName' OR ($service))"
    $hosts = @($rows | Where-Object { $_.Name -ieq 'svchost.exe' -and (Test-DreamSkinToastService $_ $Browser.SessionId) })
    if ($hosts.Count -eq 1) { $Cursor.ToastServiceHint = $hosts[0] }
    $candidates = $rows | Where-Object { $_.Name -ieq $exeName }
  }
  try { Watch-DreamSkinTrayClient $Cursor $Browser $Codex $candidates } catch { Write-Verbose 'Tray client could not be verified.' }
  if ($Cursor.ToastProcess) { return }
  foreach ($child in $candidates) {
    if (!$child.ParentProcessId -or $child.SessionId -ne $Browser.SessionId -or
        $child.ProcessId -eq $Browser.Id -or $child.ExecutablePath -ine $Codex.Executable -or
        $child.CommandLine -cnotmatch '" type=click&tag=[0-9]{1,20}\z') { continue }
    $other = Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue
    if (!$other) { continue }
    try {
      $null = $other.Handle
      if ($other.HasExited -or $other.Path -ine $Codex.Executable -or !$child.CreationDate -or
          [Math]::Abs(($other.StartTime - $child.CreationDate).TotalMilliseconds) -ge 1) { continue }
      $parent = Get-DreamSkinToastParent $Cursor $child.ParentProcessId $Browser.SessionId
      if (!(Test-DreamSkinToastLaunch $child $parent $Codex.Executable $Browser.SessionId $Browser.Id) -or
          $other.HasExited -or $Browser.HasExited) { continue }
      $Cursor.Signals.WatchToast([uint32]$other.Id)
      $Cursor.ToastServiceId = $parent.ProcessId
      $Cursor.ToastServiceCreated = $parent.CreationDate
      if ($child.CommandLine -cmatch ' type=click&tag=([0-9]{1,20})\z') {
        $Cursor.ToastInvocation = @{ Id = $other.Id; Born = $other.StartTime.ToUniversalTime().Ticks; Tag = $Matches[1] }
      }
      $Cursor.ToastProcess = $other
      $other = $null
      break
    } finally { if ($other) { $other.Dispose() } }
  }
}

function Sync-DreamSkinTaskbarBadge {
  param([hashtable]$Cursor, [object]$Browser, [object]$Owner, [object]$State, [string]$Root, [object]$Codex)
  if (!$Cursor.Signals -or !$Cursor.Signals.TakeActivation() -or $Owner.HasExited -or
      $Browser.HasExited -or $Cursor.Attempt -or $State.injectorPid -ne $Owner.Id -or
      $State.managedCodexPid -ne $Browser.Id -or $Browser.Path -ine $Codex.Executable -or
      !(Test-DreamSkinUpdateSessionCurrent -Root $Root -Original $State)) { return }
  return [CodexDreamSkin.TaskbarWindow]::ClearActiveOverlays([uint32]$Browser.Id)
}

# A WPN cold launch can fail before Chromium even shows its window. Only
# acknowledge this exact startup dialog after the managed app logged the click.
function Test-DreamSkinToastFailurePair {
  param($Cursor, $Other, $Browser, $Owner, $State, $Codex, [DateTimeOffset]$Now)
  $invocation = $Cursor.ToastInvocation
  $click = $Cursor.LastClick
  if (!$Other -or $Other.HasExited -or !$invocation -or !$click -or $Cursor.Attempt -or $Cursor.HasMore -or
      $Browser.HasExited -or $Owner.HasExited -or $Other.Id -eq $Browser.Id -or
      $Other.Id -ne $invocation.Id -or $Other.StartTime.ToUniversalTime().Ticks -ne $invocation.Born -or
      $Other.SessionId -ne $Browser.SessionId -or $Other.Path -ine $Codex.Executable -or
      $Browser.Id -ne $State.managedCodexPid -or $Owner.Id -ne $State.injectorPid -or
      $click -le $Cursor.Started -or $click -gt $Now -or ($Now - $click).TotalSeconds -gt 10 -or
      [Math]::Abs(($click - [DateTimeOffset]$Other.StartTime).TotalSeconds) -gt 2) { return $false }
  return $true
}

function Get-DreamSkinToastFailureQuit {
  param([IntPtr]$Handle, [int]$ProcessId)
  if (![CodexDreamSkin.TaskbarWindow]::IsStartupDialog($Handle, $ProcessId)) { return }
  Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes -ErrorAction Stop
  $element = [System.Windows.Automation.AutomationElement]
  $root = $element::FromHandle($Handle)
  if (!$root -or $root.Current.ProcessId -ne $ProcessId -or $root.Current.Name -cne 'ChatGPT' -or
      !$root.Current.IsEnabled -or $root.Current.IsOffscreen) { return }
  $nodes = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  if ($nodes.Count -gt 64) { return }
  $title = $false; $rpc = $false; $quit = $null; $update = $false
  foreach ($n in $nodes) {
    $data = $n.Current
    if ($data.ProcessId -ne $ProcessId -or $data.IsOffscreen) { continue }
    if ($data.ControlType -eq [System.Windows.Automation.ControlType]::Text) {
      if ($data.Name -ceq 'ChatGPT failed to start.') { $title = $true }
      if ($data.Name -ceq 'RPC session was shut down by disposing the main stub') { $rpc = $true }
    } elseif ($data.ControlType -eq [System.Windows.Automation.ControlType]::Button -or
              ($data.ControlType -eq [System.Windows.Automation.ControlType]::Pane -and $data.ClassName -ceq 'CCPushButton')) {
      if ($data.Name -ceq 'Check for Updates') { $update = $true }
      if ($data.Name -ceq 'Quit' -and $data.IsEnabled) {
        if ($quit) { return }
        $quit = $n
      }
    }
  }
  if ($title -and $rpc -and $quit -and $update) {
    return $quit
  }
}

function Resolve-DreamSkinToastFailure {
  param($Cursor, $Browser, $Owner, $State, $Root, $Codex)
  $other = $Cursor.ToastProcess
  $handle = $Cursor.Signals.TakeStartupDialog()
  if (!$handle -or !(Test-DreamSkinToastFailurePair $Cursor $other $Browser $Owner $State $Codex ([DateTimeOffset]::UtcNow))) { return }
  $quit = Get-DreamSkinToastFailureQuit $handle $other.Id
  if (!$quit -or !(Test-DreamSkinToastEndpoint $State $Browser $Codex) -or
      !(Test-DreamSkinUpdateSessionCurrent $Root $State) -or (Test-DreamSkinPaused -StateRoot $Root) -or
      !(Test-DreamSkinToastFailurePair $Cursor $other $Browser $Owner $State $Codex ([DateTimeOffset]::UtcNow)) -or
      ![CodexDreamSkin.TaskbarWindow]::IsStartupDialog($handle, $other.Id)) { return }
  # No global keys, process termination, or action on the managed client.
  if ($quit.Current.Name -cne 'Quit' -or $quit.Current.ProcessId -ne $other.Id) { return }
  if ($quit.Current.ClassName -ceq 'CCPushButton') {
    [void][CodexDreamSkin.TaskbarWindow]::ClickTaskDialogButton($handle, $other.Id, [IntPtr]$quit.Current.NativeWindowHandle)
  } else {
    $quit.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  }
}

function Resolve-DreamSkinToastWindow {
  param([hashtable]$Cursor, [object]$Browser, [object]$Owner, [object]$State,
        [string]$Root, [object]$Codex)
  $shown = [CodexDreamSkin.TaskbarWindow]::NewToastCandidate
  $notice = if ($Cursor.Signals) { $Cursor.Signals.TakeShow() }
  if ($notice) {
    if ($Cursor.PendingWindow -and $Cursor.PendingWindow.Notice) { $Cursor.PendingWindow.Notice.Dispose() }
    $Cursor.PendingWindow = @{ Id = $notice.ProcessId; At = $notice.Shown; Handle = $notice.Handle; Notice = $notice }
  } elseif ($shown -and (!$Cursor.PendingWindow -or $Cursor.PendingWindow.Handle -ne [CodexDreamSkin.TaskbarWindow]::NewToastHandle)) {
    if ($Cursor.PendingWindow -and $Cursor.PendingWindow.Notice) { $Cursor.PendingWindow.Notice.Dispose() }
    $Cursor.PendingWindow = @{ Id = $shown; At = [DateTimeOffset]::UtcNow
      Handle = [CodexDreamSkin.TaskbarWindow]::NewToastHandle }
    # A cold window may already be visible by the time its per-process hook
    # is installed. Remember the input/focus boundary now, before preflight.
    if ($Cursor.Signals) {
      $Cursor.PendingWindow.Notice = $Cursor.Signals.CaptureSweep([uint32]$shown, $Cursor.PendingWindow.Handle, $Cursor.PendingWindow.At)
    }
  }
  $pending = $Cursor.PendingWindow
  if (!$pending) { return }
  $Cursor.PendingWindow = $null
  if (([DateTimeOffset]::UtcNow - $pending.At).TotalSeconds -gt 3 -or
      $Browser.HasExited -or $Owner.HasExited -or !$Codex) {
    if ($pending.Notice) { $pending.Notice.Dispose() }
    if ($pending.Verified -and $Codex -and !$Browser.HasExited -and !$Owner.HasExited) {
      Remove-DreamSkinDismissedToastTags $Cursor $Codex.AppUserModelId
    }
    return
  }
  $cached = $Cursor.ToastProcess
  $pinned = $cached -and $cached.Id -eq $pending.Id -and !$cached.HasExited
  $other = if ($pinned) { $cached } else { Get-Process -Id $pending.Id -ErrorAction SilentlyContinue }
  if (!$other) { if ($pending.Notice) { $pending.Notice.Dispose() }; return }
  $pruneDismissed = $false
  try {
    $null = $other.Handle
    if (!$pending.Handle -or $other.HasExited -or $other.SessionId -ne $Browser.SessionId -or $other.Id -eq $Browser.Id -or
        $other.Path -ine $Codex.Executable) { return }
    $created = [DateTimeOffset]$other.StartTime
    if (!$pending.Verified -and !$pinned) {
      $child = Get-DreamSkinToastProcessRecord $other.Id ([IO.Path]::GetFileName($Codex.Executable))
      if (!$child -or !$child.ParentProcessId -or $other.HasExited -or !$child.CreationDate -or
          [Math]::Abs(($other.StartTime - $child.CreationDate).TotalMilliseconds) -ge 1) { return }
      $parent = Get-DreamSkinToastParent $Cursor $child.ParentProcessId $Browser.SessionId
      if (!(Test-DreamSkinToastLaunch $child $parent $Codex.Executable $Browser.SessionId $Browser.Id) -or
          $other.HasExited -or $other.MainWindowHandle -ne $pending.Handle) { return }
      # If file creation was missed, keep the same verified process for the
      # next tray activation. A replacement process must pass preflight again.
      if ($Cursor.Signals -and (!$cached -or $cached.HasExited)) {
        $Cursor.Signals.WatchToast([uint32]$other.Id)
        $Cursor.ToastServiceId = $parent.ProcessId
        $Cursor.ToastServiceCreated = $parent.CreationDate
        if ($child.CommandLine -cmatch ' type=click&tag=([0-9]{1,20})\z') {
          $Cursor.ToastInvocation = @{ Id = $other.Id; Born = $other.StartTime.ToUniversalTime().Ticks; Tag = $Matches[1] }
        }
        if ($cached) { $cached.Dispose() }
        $Cursor.ToastProcess = $other
        $pinned = $true
      }
    }
    # The preflight retains a process handle through reuse of the hidden tray
    # window. The native return path checks the exact HWND, owner and count again.
    if (!$pending.Verified) { $pending.Verified = $created }
    if ($created -ne $pending.Verified -or (!$pinned -and $pending.Handle -ne $other.MainWindowHandle)) { return }
    # The caller has just read this same bounded cursor, including any updater
    # transition. Allow a short delay for the click line to flush.
    # The default-profile client can receive the Windows activation alone.
    # No callback means NO WM_CLOSE. An already visible client may only yield
    # focus. For a tray re-open, require a verified original in foreground
    # before leaving it in its previous hidden state.
    $wasVisible = $pending.Notice -and $pending.Notice.WasVisible
    $confirmed = !$wasVisible -and (Test-DreamSkinToastPair $Cursor $pending.At $created ([DateTimeOffset]::UtcNow) $other.Id)
    if (!$confirmed -and $pinned -and $Cursor.Signals -and $pending.Notice -and
        !$pending.Notice.WindowsActivation -and !$Cursor.HasMore -and !$Cursor.Attempt -and
        $pending.Notice.AwaitingShell) {
      # The Windows event pair and the client's notification-offered record
      # can both be committed AFTER the first SHOW. Never invent a click.
      $Cursor.Signals.RefreshActivation($pending.Notice, [long]$Cursor.OfferedTicks)
    }
    if (!$confirmed -and $pinned -and $pending.Notice -and $pending.Notice.WindowsActivation -and
        !$Cursor.HasMore -and !$Cursor.Attempt -and
        $pending.Notice.CanReturn) {
      if (!(Test-DreamSkinUpdateSessionCurrent -Root $Root -Original $State) -or
          $State.managedCodexPid -ne $Browser.Id -or $State.injectorPid -ne $Owner.Id -or
          (Test-DreamSkinPaused -StateRoot $Root) -or $Browser.HasExited -or $Owner.HasExited -or $other.HasExited) { return }
      if (!$pending.CheckedAt -or ([DateTimeOffset]::UtcNow - $pending.CheckedAt).TotalMilliseconds -gt 130) {
        if (!(Test-DreamSkinToastEndpoint $State $Browser $Codex)) { return }
        $pending.CheckedAt = [DateTimeOffset]::UtcNow
      }
      if ($Browser.HasExited -or $Owner.HasExited -or $other.HasExited -or
          !(Test-DreamSkinUpdateSessionCurrent -Root $Root -Original $State) -or (Test-DreamSkinPaused -StateRoot $Root)) { return }
      if (!$pending.Notice.CompleteActivation([uint32]$Browser.Id)) { $Cursor.PendingWindow = $pending }
      else {
        # When the official window was already visible, return focus without
        # hiding it. A unique, verified local ticket can still identify the
        # conversation; a managed callback always owns its own navigation.
        Invoke-DreamSkinToastSelection $Cursor $pending.Notice $Browser $Owner $State $Root $Codex
      }
      return
    }
    if ($wasVisible) {
      if (!$Cursor.Attempt -and !$Cursor.HasMore -and $Cursor.Signals -and
          $pending.Notice.AwaitingShell) { $Cursor.PendingWindow = $pending }
      else { $pruneDismissed = $true }
      return
    }
    if (!$confirmed) {
      if ($pending.Notice -and (!$pending.Notice.InFlight -or !$pending.Notice.InputUnchanged -or $Cursor.Attempt -or
          ($pending.Notice.WindowsActivation -and !$pending.Notice.CanReturn))) {
        $pruneDismissed = $true
        return
      }
      $Cursor.PendingWindow = $pending
      return
    }
    if (!(Test-DreamSkinUpdateSessionCurrent -Root $Root -Original $State) -or
        $Browser.HasExited -or $Owner.HasExited -or $other.HasExited -or
        $State.managedCodexPid -ne $Browser.Id -or $State.injectorPid -ne $Owner.Id) { return }
    # Both long-lived handles were pinned and checked at watcher startup.
    # Recheck the current endpoint before asking a second window to close.
    if (!(Test-DreamSkinToastEndpoint $State $Browser $Codex) -or
        $Browser.HasExited -or $Owner.HasExited -or $other.HasExited -or
        !(Test-DreamSkinToastPair $Cursor $pending.At $created ([DateTimeOffset]::UtcNow) $other.Id)) { return }
    $returned = if ($pending.Notice) { $pending.Notice.Confirm([uint32]$Browser.Id) }
    else { [CodexDreamSkin.TaskbarWindow]::ReturnFromNotification([uint32]$Browser.Id, [uint32]$other.Id, $pending.Handle) }
    if ($returned) {
      $Cursor.LastReturned = @{ Id=$other.Id; Created=$created; Click=$Cursor.ClickAt }
      $Cursor.ClickAt = $null
      # Advance the history baseline only after returning the original window.
      # A native receipt consumes its ticket without triggering a second click.
      if ($Cursor.ToastTargets -and $Cursor.ToastTargets.Count) {
        $null = Sync-DreamSkinToastTags $Cursor $Codex.AppUserModelId -Activated
      }
    } elseif (([DateTimeOffset]::UtcNow - $pending.At).TotalMilliseconds -lt 450) {
      # The managed window may still be restoring from the tray. No close is
      # attempted until one visible original and a single copy are proven.
      $Cursor.PendingWindow = $pending
    }
  } finally {
    if (!$pinned) { $other.Dispose() }
    # Restore first. Reading notification history must not extend the hold.
    if ($pending.Notice -and !$Cursor.PendingWindow) { $pending.Notice.Dispose() }
    if ($pruneDismissed) { Remove-DreamSkinDismissedToastTags $Cursor $Codex.AppUserModelId }
  }
}

function Get-DreamSkinUpdateRestartProcess {
  param([AllowEmptyCollection()][object[]]$Processes, [guid]$AttemptId, [string]$Executable)
  if ($AttemptId -eq [guid]::Empty -or !$Executable) { return }
  # A Store relaunch passes precisely the update attempt to the browser process.
  # Do not take ownership of independently opened windows or forwarded file/URL opens.
  $expected = '"' + $Executable + '" --codex-update-attempt=' + $AttemptId.ToString('D')
  $main = @($Processes | Where-Object { !$_.CommandLine -or $_.CommandLine -notmatch '(?:^|\s)--type=\S+' })
  if ($main.Count -ne 1 -or $main[0].CommandLine -ine $expected -or
      !(Test-DreamSkinPathEqual -Left $main[0].ExecutablePath -Right $Executable)) { return }
  return $main[0]
}

# Some Store builds launch a normal browser without forwarding the update GUID.
# A separate private launch requires a *completed* recent handoff from our old
# browser. The unmarked browser is never authorized for a close or attachment.
function Get-DreamSkinRecentHandoff {
  param([object]$State, [string]$LogRoot)
  $started = [DateTimeOffset]::MinValue
  if (!$State -or ![DateTimeOffset]::TryParse("$($State.managedCodexStartedAt)", [ref]$started)) { return }
  $cursor = New-DreamSkinUpdaterLogCursor -LogRoot $LogRoot -ProcessId $State.managedCodexPid `
    -Family $State.codexPackageFamilyName -Version $State.codexVersion
  $cursor.Started = $started
  foreach ($entry in $cursor.Files.Values) { $entry.Offset = [Math]::Max(0L, $entry.Offset - 2097152L) }
  for ($i = 0; $i -lt 9; $i++) {
    $null = Read-DreamSkinUpdaterLog -Cursor $cursor
    if (!$cursor.HasMore) { break }
  }
  if (!$cursor.HasMore -and $cursor.Attempt -and $cursor.HandoffAt -and
      ([DateTimeOffset]::UtcNow - $cursor.HandoffAt).TotalSeconds -le 240) { return $cursor }
}

function Test-DreamSkinHandoffClient {
  param([object[]]$Processes, [object]$Codex, [object]$HandoffAt, [guid]$AttemptId)
  if (!$HandoffAt -or $HandoffAt -isnot [DateTimeOffset] -or
      ([DateTimeOffset]::UtcNow - $HandoffAt).TotalSeconds -gt 240 -or
      $HandoffAt -gt [DateTimeOffset]::UtcNow.AddSeconds(5) -or
      !(Test-DreamSkinPlainClients -Processes $Processes -Executable $Codex.Executable)) { return $false }
  $main = @($Processes | Where-Object { $_.CommandLine -notmatch '(?:^|\s)--type=\S+' })
  if ($main.Count -ne 1 -or !$main[0].CreationDate -or !$main[0].ProcessId) { return $false }
  if ($main[0].CommandLine.Trim() -notin @($Codex.Executable, ('"' + $Codex.Executable + '"')) -and
      (!$AttemptId -or !(Get-DreamSkinUpdateRestartProcess -Processes $Processes -AttemptId $AttemptId -Executable $Codex.Executable))) {
    return $false
  }
  $target = Get-Process -Id $main[0].ProcessId -ErrorAction SilentlyContinue
  if (!$target) { return $false }
  try {
    $created = $target.StartTime.ToUniversalTime()
    return !$target.HasExited -and
      $target.SessionId -eq [Diagnostics.Process]::GetCurrentProcess().SessionId -and
      $created -ge $HandoffAt.UtcDateTime.AddSeconds(-1) -and $created -le $HandoffAt.UtcDateTime.AddMinutes(3) -and
      [Math]::Abs(($created - $main[0].CreationDate.ToUniversalTime()).TotalMilliseconds) -lt 1 -and
      (Test-DreamSkinPathEqual -Left $target.Path -Right $Codex.Executable)
  } catch { return $false } finally { $target.Dispose() }
}

function Test-DreamSkinUpdateSessionCurrent {
  param([string]$Root, [object]$Original)
  if (Test-DreamSkinPaused -StateRoot $Root) { return $false }
  $current = Read-DreamSkinState -Path (Join-Path $Root 'state.json')
  return [bool]($current -and !$current.watcherStopped -and $current.browserId -ceq $Original.browserId -and
    $current.injectorStartedAt -ceq $Original.injectorStartedAt -and
    $current.managedCodexStartedAt -ceq $Original.managedCodexStartedAt -and
    $current.managedCodexPid -eq $Original.managedCodexPid)
}

function Invoke-DreamSkinUpdateReopen {
  param([object]$State, [string]$Root, [guid]$AttemptId, [DateTimeOffset]$AcceptedAt, [string]$Launcher,
    [object]$HandoffAt, [switch]$ObserveOnly, [switch]$PrivateOnly)
  # Without a completed updater handoff we may only reconnect to an already
  # running private successor. A normal exit must never cause a new launch.
  if ($PrivateOnly -and ($State.watcherStopped -or !$State.browserId -or
      !(Test-DreamSkinPathEqual $State.profilePath (Join-Path $Root 'cdp-profile')))) { return }
  $until = if ($PrivateOnly) { [DateTime]::UtcNow.AddSeconds(35) } else { [DateTime]::UtcNow.AddMinutes(3) }
  $registrationDelay = 2
  $pendingWindow = $null
  $attempts = 0
  $quietSince = $null
  $hiddenSince = $null
  $closeRequested = $false
  do {
    if (!(Test-DreamSkinUpdateSessionCurrent -Root $root -Original $state)) { break }
    # Registration can disappear briefly while the Store swaps packages.
    try { $installs = @(Get-DreamSkinRegisteredCodexInstalls) }
    catch { Start-Sleep -Seconds 2; continue }
    $update = Get-DreamSkinInstalledCodexUpdate -State $state -Installs $installs
    # The browser can exit before the old registration goes away. Only the
    # reconnect-only observer may wait without a confirmed update handoff.
    if ($PrivateOnly -and !$update.available) {
      Start-Sleep -Seconds $registrationDelay
      $registrationDelay = [Math]::Min(8, $registrationDelay * 2)
      continue
    }
    if ($update.available) {
      $newCodex = $installs | Where-Object { $_.PackageFamilyName -ceq $state.codexPackageFamilyName -and
        "$($_.Version)" -ceq "$($update.installedVersion)" } | Select-Object -First 1
      if ($newCodex) {
        if (Test-DreamSkinSuccessorPackage $state $newCodex) {
          $hint = Get-DreamSkinPrivateWindowHint $state $newCodex $root
          if ($hint) {
            if (!(Test-DreamSkinUpdateSessionCurrent $root $state) -or $state.watcherStopped) { return }
            if ((Get-DreamSkinProcessStartedAt $state.injectorPid) -ceq $state.injectorStartedAt) {
              Start-Sleep -Seconds 1
              continue
            }
            $arguments = @('-NoProfile','-NonInteractive','-File',$Launcher,'-RequireUnpaused',
              '-ReconnectFromBrowser',"$($state.browserId)",'-ReconnectCodexPid',"$($hint.Id)",
              '-ReconnectCodexStartedTicks',"$($hint.StartedTicks)")
            # A private window can exist before its page is ready. Never
            # overlap workers, switch owners, or fall back to a fresh launch
            # after the first reconnect. The child repeats all identity checks.
            if ($pendingWindow -and ($pendingWindow.Id -ne $hint.Id -or
                $pendingWindow.StartedTicks -ne $hint.StartedTicks -or $pendingWindow.Window -ne $hint.Window)) { return }
            $pendingWindow = $hint
            $attempts++
            $worker = Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe') -WindowStyle Hidden -ArgumentList (ConvertTo-DreamSkinArgumentLine -Arguments $arguments) -PassThru
            try {
              if (!$worker.WaitForExit(30000) -or $worker.ExitCode -eq 0 -or $attempts -ge 3) { return }
            } finally { $worker.Dispose() }
            Start-Sleep -Seconds (2 * $attempts)
            continue
          }
        }
        if ($pendingWindow) { return }
        if ($PrivateOnly) { Start-Sleep -Seconds 2; continue }
        $processes = @(Get-DreamSkinCodexProcesses -Codex $newCodex)
        $ready = $false
        if ($processes.Count -eq 0) {
          # Give Windows time to launch the replacement before starting a second window.
          if (!$quietSince) { $quietSince = [DateTime]::UtcNow }
          $ready = $closeRequested -or ([DateTime]::UtcNow - $quietSince).TotalSeconds -ge 15
        } else {
          $quietSince = $null
          $replacement = Get-DreamSkinUpdateRestartProcess -Processes $processes -AttemptId $attemptId -Executable $newCodex.Executable
          if ($HandoffAt -and $HandoffAt -ge $AcceptedAt -and
              (Test-DreamSkinHandoffClient -Processes $processes -Codex $newCodex -HandoffAt $HandoffAt -AttemptId $attemptId)) {
            # Both watchers can recover the handoff. The launch lock and saved browser ID
            # make the second request a no-op. Never close anything from the observer.
            $ready = $true
          } elseif ($replacement) {
            $target = Get-Process -Id $replacement.ProcessId -ErrorAction SilentlyContinue
            if ($target) {
              try {
                $created = $target.StartTime.ToUniversalTime()
                if (!$replacement.CreationDate -or
                    [Math]::Abs(($created - $replacement.CreationDate.ToUniversalTime()).TotalMilliseconds) -ge 1 -or
                    $target.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
                    $created -lt $AcceptedAt.UtcDateTime.AddSeconds(-1) -or
                    !(Test-DreamSkinPathEqual -Left $target.Path -Right $newCodex.Executable)) { break }
                if ($target.MainWindowHandle -eq [IntPtr]::Zero) {
                  if (!$hiddenSince) { $hiddenSince = [DateTime]::UtcNow }
                  $ready = $closeRequested -or ([DateTime]::UtcNow - $hiddenSince).TotalSeconds -ge 8
                } elseif (!$closeRequested -and !$ObserveOnly) {
                  # The user already chose Install and restart in the old window.
                  # Respect application vetoes and tray preferences.
                  $hiddenSince = $null
                  $closeRequested = $target.CloseMainWindow()
                  if (!$closeRequested) { break }
                  [void]$target.WaitForExit(1500)
                }
              } finally { $target.Dispose() }
            }
          }
        }
        if ($ready -and (Test-DreamSkinUpdateSessionCurrent -Root $root -Original $state)) {
          $arguments = @('-NoProfile','-NonInteractive','-File',$Launcher,'-RequireUnpaused',
            '-OperationLockTimeoutMilliseconds','10000','-UpdateFromBrowser',"$($state.browserId)",
            '-UpdateAttempt',"$attemptId",'-ProfilePath',"$($state.profilePath)")
          Start-Process -FilePath (Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe') -WindowStyle Hidden -ArgumentList (ConvertTo-DreamSkinArgumentLine -Arguments $arguments)
          break
        }
      }
    }
    Start-Sleep -Seconds 2
  } while ([DateTime]::UtcNow -lt $until)
}

function Initialize-DreamSkinPackageLauncher {
  if ('CodexDreamSkin.PackageLauncher' -as [type]) { return }
  Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace CodexDreamSkin {
  [Flags]
  internal enum ActivateOptions : uint {
    None = 0
  }

  [ComImport]
  [Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  internal interface IApplicationActivationManager {
    [PreserveSig]
    int ActivateApplication(
      [MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
      [MarshalAs(UnmanagedType.LPWStr)] string arguments,
      ActivateOptions options,
      out uint processId);
  }

  [ComImport]
  [Guid("45ba127d-10a8-46ea-8ab7-56ea9078943c")]
  internal class ApplicationActivationManager {}

  public static class PackageLauncher {
    public static uint Launch(string appUserModelId, string arguments) {
      var manager = (IApplicationActivationManager)new ApplicationActivationManager();
      try {
        uint processId;
        int result = manager.ActivateApplication(
          appUserModelId,
          arguments ?? string.Empty,
          ActivateOptions.None,
          out processId);
        Marshal.ThrowExceptionForHR(result);
        return processId;
      } finally {
        if (Marshal.IsComObject(manager)) Marshal.FinalReleaseComObject(manager);
      }
    }
  }
}
'@
}

function Invoke-DreamSkinCodexWindowSummon {
  param([Parameter(Mandatory = $true)][object]$Codex)
  # A relaunched Codex can start tray-minimized or behind the foreground
  # window; verification treats a hidden document as a failure, so summon
  # and foreground the main window. Package activation on a running
  # single-instance app shows and focuses its window even from a
  # background service context. The final foreground step uses the input
  # attach bypass because plain SetForegroundWindow/AppActivate are
  # denied to background callers by the OS foreground lock, which would
  # leave the window fully occluded and the document hidden.
  if (-not ('DreamSkin.WindowSummon' -as [type])) {
    Add-Type -Namespace DreamSkin -Name WindowSummon -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
[DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
[DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
'@
  }
  $appUserModelId = "$($Codex.AppUserModelId)"
  $deadline = (Get-Date).AddSeconds(15)
  $activations = 0
  while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 700
    $codexProcesses = @(Get-DreamSkinCodexProcesses -Codex $Codex)
    if ($codexProcesses.Count -eq 0) { continue }
    $windowHandles = @($codexProcesses | ForEach-Object {
      try { (Get-Process -Id ([int]$_.ProcessId) -ErrorAction Stop).MainWindowHandle } catch { [IntPtr]::Zero }
    })
    $hasWindow = @($windowHandles | Where-Object { $_ -ne [IntPtr]::Zero }).Count -gt 0
    if (-not $hasWindow) {
      # Tray-minimized with no window at all: package activation makes the
      # single-instance app create and show its main window.
      if ($activations -lt 2) {
        $activations += 1
        try { $null = [CodexDreamSkin.PackageLauncher]::Launch($appUserModelId, '') } catch {}
      }
      continue
    }
    if ($activations -lt 1) {
      # A window exists but may sit behind the caller: activate once so
      # the shell foregrounds it.
      $activations += 1
      try { $null = [CodexDreamSkin.PackageLauncher]::Launch($appUserModelId, '') } catch {}
      Start-Sleep -Milliseconds 800
    }
    $windowed = @($codexProcesses | ForEach-Object {
      try { Get-Process -Id ([int]$_.ProcessId) -ErrorAction Stop } catch { $null }
    } | Where-Object { $null -ne $_ -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1)
    if ($null -eq $windowed) { continue }
    $handle = $windowed.MainWindowHandle
    if ([DreamSkin.WindowSummon]::IsIconic($handle)) {
      [void][DreamSkin.WindowSummon]::ShowWindow($handle, 9)
    }
    $foreground = [DreamSkin.WindowSummon]::GetForegroundWindow()
    $foregroundPid = [uint32]0
    $foregroundThread = [DreamSkin.WindowSummon]::GetWindowThreadProcessId($foreground, [ref]$foregroundPid)
    $ownThread = [DreamSkin.WindowSummon]::GetCurrentThreadId()
    $attached = $foregroundThread -ne 0 -and
      [DreamSkin.WindowSummon]::AttachThreadInput($ownThread, $foregroundThread, $true)
    [void][DreamSkin.WindowSummon]::BringWindowToTop($handle)
    [void][DreamSkin.WindowSummon]::SetForegroundWindow($handle)
    if ($attached) {
      [void][DreamSkin.WindowSummon]::AttachThreadInput($ownThread, $foregroundThread, $false)
    }
    if ([DreamSkin.WindowSummon]::GetForegroundWindow() -eq $handle) { return $true }
  }
  return $false
}

function Start-DreamSkinCodex {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [AllowEmptyCollection()][string[]]$Arguments = @()
  )
  $appUserModelId = "$($Codex.AppUserModelId)"
  if ($appUserModelId -cnotmatch '^[A-Za-z0-9._-]{1,128}![A-Za-z0-9._-]{1,64}$') {
    throw 'The registered Codex AppUserModelId is unavailable or invalid.'
  }
  Initialize-DreamSkinPackageLauncher
  $argumentLine = ConvertTo-DreamSkinArgumentLine -Arguments $Arguments
  $processId = [CodexDreamSkin.PackageLauncher]::Launch($appUserModelId, $argumentLine)
  if ($processId -le 0) { throw 'Windows did not return a Codex process ID after package activation.' }
  try { [void](Invoke-DreamSkinCodexWindowSummon -Codex $Codex) } catch {}
  return $processId
}

function Assert-DreamSkinCodexDirectLaunchTarget {
  param([Parameter(Mandatory = $true)][object]$Codex)
  $expectedExecutable = if ($Codex.PackageRoot) {
    Join-Path "$($Codex.PackageRoot)" 'app\ChatGPT.exe'
  } else {
    $null
  }
  $expectedAppUserModelId = if ($Codex.PackageFamilyName -and $Codex.ApplicationId) {
    "$($Codex.PackageFamilyName)!$($Codex.ApplicationId)"
  } else {
    $null
  }
  if ("$($Codex.SignatureKind)" -ine 'Store' -or -not $Codex.PackageFullName -or
    -not $expectedExecutable -or -not $expectedAppUserModelId -or
    "$($Codex.AppUserModelId)" -cne $expectedAppUserModelId -or
    -not (Test-DreamSkinPathEqual -Left "$($Codex.Executable)" -Right $expectedExecutable) -or
    -not (Test-Path -LiteralPath $expectedExecutable -PathType Leaf)) {
    throw 'Direct launch requires the exact executable from the validated OpenAI.Codex Store package.'
  }
}

function Get-DreamSkinTaskbarCompilerOptions {
  # Windows PowerShell provides EventLogReader in-box. PowerShell 7 ships
  # the forwarded type separately from its default compiler reference set.
  if ($PSVersionTable.PSEdition -eq 'Core') {
    $refs = @((Get-ChildItem -LiteralPath (Join-Path $PSHOME 'ref') -File -Filter '*.dll').FullName)
    return @{ ReferencedAssemblies = $refs + @([System.Diagnostics.Eventing.Reader.EventLogReader].Assembly.Location) }
  }
  return @{}
}

function Get-DreamSkinTrayIconId {
  param([string]$Executable)
  # Explorer may encode the Program Files prefix using its known-folder ID.
  $paths = @($Executable)
  $programs = [Environment]::GetFolderPath('ProgramFiles') + '\'
  if ($Executable.StartsWith($programs, [StringComparison]::OrdinalIgnoreCase)) {
    $paths += '{6D809377-6AF0-444B-8957-A3773F02200E}\' + $Executable.Substring($programs.Length)
  }
  $matchesFound = @()
  $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Control Panel\NotifyIconSettings')
  if (!$key) { return }
  try {
    if ($key.SubKeyCount -gt 2048) { return }
    foreach ($name in $key.GetSubKeyNames()) {
      $child = $key.OpenSubKey($name)
      if (!$child) { continue }
      try {
        $path = $child.GetValue('ExecutablePath', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $id = [guid]::Empty
        if ($path -is [string] -and $path -in $paths -and
            [guid]::TryParse([string]$child.GetValue('IconGuid'), [ref]$id) -and $id -ne [guid]::Empty) {
          $matchesFound += $id
        }
      } finally { $child.Dispose() }
    }
  } finally { $key.Dispose() }
  $unique = @($matchesFound | Select-Object -Unique)
  if ($unique.Count -eq 1) { return $unique[0] }
}

# A successful post to Electron is asynchronous. Recheck from the existing
# watcher after registration and once the retiring client has released its
# icon. Never poll beyond this startup window or touch another application.
function Sync-DreamSkinUpdatedTray {
  param([object]$Codex, [object]$Browser, [object]$State, [string]$Root, [hashtable]$Schedule)
  if (!$Schedule -or $Schedule.Done -or [DateTime]::UtcNow -lt $Schedule.Next) { return }
  $Schedule.Round++
  $Schedule.Done = $Schedule.Round -ge 4
  $Schedule.Next = [DateTime]::UtcNow.AddSeconds([Math]::Pow(2, $Schedule.Round))
  if ($Browser.HasExited -or $Browser.Id -ne $State.managedCodexPid -or
      $Browser.StartTime.ToUniversalTime().ToString('o') -cne $State.managedCodexStartedAt -or
      !(Test-DreamSkinPathEqual $Browser.Path $Codex.Executable) -or
      !(Test-DreamSkinUpdateSessionCurrent $Root $State)) {
    $Schedule.Done = $true
    return
  }
  $id = Get-DreamSkinTrayIconId $Codex.Executable
  if (!$id -or $Browser.HasExited) { return }
  if ([CodexDreamSkin.TaskbarWindow]::HasTrayIcon($id)) {
    if ($Schedule.Round -ge 3) { $Schedule.Done = $true }
    return
  }
  [void][CodexDreamSkin.TaskbarWindow]::RefreshMissingTrayIcon([uint32]$Browser.Id, $id)
}

function Set-DreamSkinManagedTaskbarIcon {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][string]$StartedAt,
    [switch]$Restore
  )
  Assert-DreamSkinCodexDirectLaunchTarget -Codex $Codex
  if ((Get-DreamSkinProcessStartedAt -ProcessId $ProcessId) -cne $StartedAt) { return $false }
  try { $process = Get-Process -Id $ProcessId -ErrorAction Stop } catch { return $false }
  try {
    if (-not (Test-DreamSkinPathEqual -Left $process.Path -Right $Codex.Executable)) { return $false }
    if (-not ('CodexDreamSkin.TaskbarWindow' -as [type])) {
      $taskbarCompiler = Get-DreamSkinTaskbarCompilerOptions
      Add-Type @taskbarCompiler -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics.Eventing.Reader;
using System.Security.Principal;

namespace CodexDreamSkin {
  public static class TaskbarWindow {
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue {
      [FieldOffset(0)] public ushort Type;
      [FieldOffset(8)] public IntPtr String;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore {
      [PreserveSig] int GetCount(out uint count);
      [PreserveSig] int GetAt(uint index, out PropertyKey key);
      [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
      [PreserveSig] int SetValue(ref PropertyKey key, ref PropertyValue value);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, out IPropertyStore store);
    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropertyValue value);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    private delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    // Explorer can keep the new registration in NotifyIconSettings even when
    // the old host removed the shared icon late during a Store handoff.
    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier { public uint Size; public IntPtr Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconRect { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll", ExactSpelling=true)]
    private static extern int Shell_NotifyIconGetRect(ref IconIdentifier icon, out IconRect rect);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    public static bool HasTrayIcon(Guid iconId) {
      if (iconId == Guid.Empty) return false;
      var icon = new IconIdentifier { Size = (uint)Marshal.SizeOf(typeof(IconIdentifier)), Guid = iconId };
      IconRect rect;
      return Shell_NotifyIconGetRect(ref icon, out rect) >= 0;
    }

    public static bool RefreshMissingTrayIcon(uint process, Guid iconId) {
      if (process == 0 || iconId == Guid.Empty || HasTrayIcon(iconId)) return false;
      IntPtr host = IntPtr.Zero;
      if (!EnumWindows(delegate(IntPtr window, IntPtr data) {
        uint pid;
        if (GetWindowThreadProcessId(window, out pid) == 0 || pid != process || IsWindowVisible(window)) return true;
        var cls = new System.Text.StringBuilder(80);
        if (GetClassName(window, cls, cls.Capacity) == 0 || cls.ToString() != "OwlElectron_NotifyIconHostWindow") return true;
        if (host != IntPtr.Zero) return false;
        host = window;
        return true;
      }, IntPtr.Zero) || host == IntPtr.Zero) return false;
      // Ask only the verified client's own existing tray host to re-register.
      // Never broadcast, create an imitation icon or change user preferences.
      uint owner;
      uint message = RegisterWindowMessage("TaskbarCreated");
      return message != 0 && GetWindowThreadProcessId(host, out owner) != 0 && owner == process &&
        !HasTrayIcon(iconId) && PostMessage(host, message, IntPtr.Zero, IntPtr.Zero);
    }

    // Reuse the taskbar sweep. No idle CIM queries, second timer, or resident
    // helper. A process with an already visible window is never a candidate.
    private static HashSet<uint> previous;
    private static HashSet<uint> current = new HashSet<uint>();
    public static uint NewToastCandidate { get; private set; }
    public static IntPtr NewToastHandle { get; private set; }
    public static void ResetToastCandidate() {
      NewToastCandidate = 0;
      NewToastHandle = IntPtr.Zero;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr button, uint flags);
    public static bool ClickTaskDialogButton(IntPtr dialog, uint process, IntPtr button) {
      uint owner;
      var name = new System.Text.StringBuilder(64);
      if (button == IntPtr.Zero || !IsStartupDialog(dialog, process) ||
          GetAncestor(button, 2) != dialog || GetWindowThreadProcessId(button, out owner) == 0 ||
          owner != process || !IsWindowVisible(button) || GetClassName(button, name, name.Capacity) == 0 ||
          name.ToString() != "Button") return false;
      // DirectUI exposes a native button with no ID or UIA InvokePattern.
      // Address its verified HWND, never the dialog default or a keyboard shortcut.
      return PostMessage(button, 0x00F5 /* BM_CLICK */, IntPtr.Zero, IntPtr.Zero);
    }
    public static bool IsStartupDialog(IntPtr window, uint process) {
      uint owner;
      if (window == IntPtr.Zero || process == 0 || !IsWindowVisible(window) ||
          GetWindowThreadProcessId(window, out owner) == 0 || owner != process) return false;
      var name = new System.Text.StringBuilder(64);
      return GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "#32770";
    }
    private static bool MainWindow(IntPtr window) {
      return IsWindowVisible(window) && BrowserFrame(window);
    }
    private static bool BrowserFrame(IntPtr window) {
      if (GetWindow(window, 4) != IntPtr.Zero ||
          (GetWindowLong(window, -20) & 0x80) != 0) return false;
      var name = new System.Text.StringBuilder(64);
      return GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "Chrome_WidgetWin_1";
    }

    // Package activation without a profile can open an unskinned instance.
    // Only restore a real main window owned by the verified private browser.
    public static bool Present(uint process) {
      IntPtr visible = IntPtr.Zero, hidden = IntPtr.Zero;
      int hiddenCount = 0;
      if (!EnumWindows(delegate(IntPtr window, IntPtr ignored) {
        uint pid;
        if (GetWindowThreadProcessId(window, out pid) == 0 || pid != process) return true;
        if (MainWindow(window)) {
          if (visible == IntPtr.Zero) visible = window;
        } else if (!IsWindowVisible(window) && GetWindow(window, 4) == IntPtr.Zero &&
                   (GetWindowLong(window, -20) & 0x80) == 0 && GetWindowTextLengthW(window) > 0) {
          var name = new System.Text.StringBuilder(64);
          if (GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "Chrome_WidgetWin_1") {
            hiddenCount++;
            hidden = window;
          }
        }
        return true;
      }, IntPtr.Zero)) return false;
      IntPtr target = visible != IntPtr.Zero ? visible : (hiddenCount == 1 ? hidden : IntPtr.Zero);
      uint owner;
      if (target == IntPtr.Zero || GetWindowThreadProcessId(target, out owner) == 0 || owner != process) return false;
      if (IsIconic(target)) ShowWindowAsync(target, 9);
      else if (!IsWindowVisible(target)) ShowWindowAsync(target, 5);
      SetForegroundWindow(target);
      return true;
    }
    [DllImport("user32.dll", ExactSpelling=true)] private static extern int GetWindowTextLengthW(IntPtr window);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
    private static uint InputStamp() {
      var info = new LastInput { Size = 8 };
      return GetLastInputInfo(ref info) ? info.Time : 0;
    }

    // The notification client is a separate Windows activation, sometimes a second
    // invocation that just forwards to a tray window. Only delay presentation when
    // we see a fresh managed click or a new activation by the same live service.
    // A delay is reversible. It never authorizes a close or replays a notification.
    public sealed class NotificationShow : IDisposable {
      public readonly uint ProcessId;
      public readonly IntPtr Handle;
      public readonly DateTimeOffset Shown;
      private bool delayed, finished;
      private readonly object gate = new object();
      private System.Threading.Timer timeout;
      internal NotificationShow(uint pid, IntPtr hwnd, DateTimeOffset at) {
        ProcessId = pid; Handle = hwnd; Shown = at;
        RecordFocus();
      }
      // Windows can reactivate its existing tray client without the managed
      // process receiving a click callback. Restore only the preceding state:
      // never close a window on OS evidence, and roll back unless the original
      // has actually become foreground. Do not chase focus across user input.
      internal long ShellTicks;
      internal bool AlreadyVisible;
      internal bool FirstSweep;
      private IntPtr priorFocus;
      private uint inputAtShow;
      private bool requested, restoring, waitingForOffer;
      private uint restoreTick, requestedTick;
      private int shellChecks, redisplays;
      private bool subscribed;
      private ShellNotification.Arrival arrival;
      // Event 3055 is stamped at removal but can be readable nearly a second
      // later. Retry this one SHOW, not the event channels in the background.
      // Match() still checks the original timestamps to the millisecond.
      private static readonly int[] ShellChecksAt = { 0, 35, 105, 218, 515, 800, 1060 };
      private const int LookupLimit = 1210, ReturnLimit = 1320;
      private bool StillCurrent(int limit) {
        double age = (DateTimeOffset.UtcNow - Shown).TotalMilliseconds;
        return !finished && age >= 0 && age < limit && InputUnchanged;
      }
      public bool AwaitingShell {
        get { lock (gate) return !WindowsActivation && shellChecks < ShellChecksAt.Length && StillCurrent(LookupLimit); }
      }
      public int ShellWait {
        get {
          lock (gate) {
            if (!AwaitingShell || shellChecks == 0) return 65;
            double age = (DateTimeOffset.UtcNow - Shown).TotalMilliseconds;
            return Math.Max(8, Math.Min(65, (int)Math.Ceiling(ShellChecksAt[shellChecks] - age)));
          }
        }
      }
      internal void ListenOnce(uint service, System.Threading.AutoResetEvent wake) {
        lock (gate) {
          if (subscribed || AlreadyVisible || delayed || !AwaitingShell) return;
          subscribed = true;
          int remaining = LookupLimit - (int)(DateTimeOffset.UtcNow - Shown).TotalMilliseconds;
          if (remaining < 1 || remaining > LookupLimit) return;
          try { arrival = new ShellNotification.Arrival(Shown, service, remaining, wake); }
          catch (Exception) { /* Missing or restricted channel: keep the existing timed fallback. */ }
        }
      }
      internal void StopListening() {
        lock (gate) {
          if (arrival != null) { arrival.Dispose(); arrival = null; }
        }
      }
      public bool CanReturn {
        get { lock (gate) return WindowsActivation && StillCurrent(ReturnLimit) &&
          (!requested || unchecked((uint)Environment.TickCount - requestedTick) < 165); }
      }
      internal bool ConsumeRestore(uint eventTime) {
        lock (gate) {
          if (!restoring || unchecked(eventTime - restoreTick) > 450) return false;
          restoring = false;
          return true;
        }
      }
      internal bool CanReadShell() {
        lock (gate) {
          if (!AwaitingShell) return false;
          double age = (DateTimeOffset.UtcNow - Shown).TotalMilliseconds;
          // Bring the next scheduled read forward once. Keep the last fallback
          // and the seven-read ceiling even for a stale or ambiguous signal.
          bool signal = arrival != null && shellChecks < ShellChecksAt.Length - 1 && arrival.Take();
          if (age < ShellChecksAt[shellChecks] && !signal) return false;
          // A busy event pump may have missed slots. Never replay missed reads.
          do { shellChecks++; } while (shellChecks < ShellChecksAt.Length && age >= ShellChecksAt[shellChecks]);
          return true;
        }
      }
      public bool InFlight { get { lock (gate) return !finished; } }
      public bool WindowsActivation { get { return ShellTicks != 0; } }
      public long ActivatedTicks { get { return ShellTicks; } }
      public bool InputUnchanged { get { return inputAtShow != 0 && InputStamp() == inputAtShow; } }
      internal void RecordFocus() {
        priorFocus = GetForegroundWindow();
        inputAtShow = InputStamp();
      }
      public bool CompleteActivation(uint managed) {
        lock (gate) {
          if (!CanReturn) return false;
          IntPtr original;
          if (!FindPair(managed, ProcessId, Handle, delayed, out original, true)) return false;
          var active = GetForegroundWindow();
          if (active != original || IsIconic(original)) {
            if (requested || (active != Handle && (AlreadyVisible || !delayed ||
                (active != priorFocus && active != IntPtr.Zero)))) return false;
            requested = true;
            requestedTick = unchecked((uint)Environment.TickCount);
            if (IsIconic(original)) ShowWindowAsync(original, 9);
            SetForegroundWindow(original);
            if (GetForegroundWindow() != original || IsIconic(original)) return false;
          }
          // With no managed receipt, hiding the foreground copy first can
          // hand focus to an unrelated app. Get a verified foreground result
          // before requesting a hide. The timer still rolls back any failure.
          if (!AlreadyVisible && !delayed) {
            if (InputStamp() != inputAtShow || GetForegroundWindow() != original) return false;
            Defer(managed);
            if (!delayed) return false;
          }
          if ((delayed && IsWindowVisible(Handle)) || GetForegroundWindow() != original ||
              IsIconic(original) || InputStamp() != inputAtShow) return false;
          finished = true;
          if (timeout != null) timeout.Dispose();
          StopListening();
          if (delayed && previous != null) previous.Remove(ProcessId);
          return true;
        }
      }
      public bool WasVisible { get { return AlreadyVisible; } }
      public bool Delayed { get { lock (gate) return delayed && !finished; } }
      internal void HoldRedisplay(uint managed) {
        // Some Electron launches show, focus and show again while their first
        // navigation is pending. Reuse the original hold, never extend its
        // deadline or start hiding windows on an unrelated user action.
        lock (gate) {
          IntPtr original;
          if (finished || !delayed || AlreadyVisible || redisplays >= 2 || !InputUnchanged ||
              !FindPair(managed, ProcessId, Handle, false, out original, WindowsActivation)) return;
          var active = GetForegroundWindow();
          if (active != original && active != Handle && active != priorFocus && active != IntPtr.Zero) return;
          if (ShowWindowAsync(Handle, 0)) redisplays++;
        }
      }
      internal void Defer(uint managed, bool serviceLaunch = false, bool uniqueOriginal = false) {
        lock (gate) {
          IntPtr original;
          if (finished || delayed || AlreadyVisible || !FindPair(managed, ProcessId, Handle, false, out original, WindowsActivation || uniqueOriginal)) return;
          if (uniqueOriginal && !InputUnchanged) return;
          // The app may be busy with an update or a profile handover. Never
          // depend on PowerShell, a successful endpoint probe, or a close to undo this.
          waitingForOffer = serviceLaunch;
          timeout = new System.Threading.Timer(delegate(object ignored) { Dispose(); }, null, 450, -1);
          delayed = ShowWindowAsync(Handle, 0);
        }
      }
      internal void NoteOffer(long offered) {
        lock (gate) {
          // The original post can flush after SHOW. Only a proven service
          // launch with a prior offer may keep its existing hold while the
          // event pair is pending. One fixed deadline from SHOW, no renewal.
          if (!waitingForOffer || !delayed || !StillCurrent(450) ||
              offered <= 0 || offered > Shown.UtcTicks || Shown.UtcTicks - offered > TimeSpan.TicksPerHour) return;
          int remaining = ReturnLimit + 30 - (int)(DateTimeOffset.UtcNow - Shown).TotalMilliseconds;
          if (remaining <= 0 || remaining > ReturnLimit + 30) return;
          waitingForOffer = false;
          timeout.Change(remaining, -1);
        }
      }
      public bool Confirm(uint managed) {
        lock (gate) {
          if (finished || AlreadyVisible) return false;
          if (!ReturnToOriginal(managed, ProcessId, Handle, true, delayed)) return false;
          finished = true;
          if (timeout != null) timeout.Dispose();
          StopListening();
          return true;
        }
      }
      public void Dispose() {
        lock (gate) {
          if (finished) return;
          finished = true;
          if (timeout != null) timeout.Dispose();
          StopListening();
          uint pid;
          if (delayed && GetWindowThreadProcessId(Handle, out pid) != 0 && pid == ProcessId && BrowserFrame(Handle)) {
            restoreTick = unchecked((uint)Environment.TickCount);
            restoring = ShowWindowAsync(Handle, 4 /* SW_SHOWNOACTIVATE */);
          }
        }
      }
    }

    // A fast parent lookup for the notification service only. Its PID and
    // creation time were verified against the signed app, session and command
    // line during preflight. Do not subscribe to system-wide process events.
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct ProcessEntry {
      public uint size, usage, id;
      public UIntPtr heap;
      public uint module, threads, parent;
      public int priority;
      public uint flags;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string name;
    }
    [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint id);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created,
      out long ended, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern bool QueryFullProcessImageName(
      IntPtr process, int flags, System.Text.StringBuilder path, ref int size);

    private static long LiveCreation(uint id, uint session, string expectedImage) {
      // Query-only handles. Inspect only the validated parent or its matching app.
      IntPtr handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, id);
      if (handle == IntPtr.Zero) return 0;
      try {
        long created, ended, kernel, user;
        uint actual;
        if (!GetProcessTimes(handle, out created, out ended, out kernel, out user) || ended != 0 ||
            !ProcessIdToSessionId(id, out actual) || actual != session) return 0;
        if (expectedImage != null) {
          var buffer = new System.Text.StringBuilder(1024);
          int size = buffer.Capacity;
          if (!QueryFullProcessImageName(handle, 0, buffer, ref size) ||
              !String.Equals(buffer.ToString(), expectedImage, StringComparison.OrdinalIgnoreCase)) return 0;
        }
        return created;
      } finally { CloseHandle(handle); }
    }
    public static bool MatchesProcess(uint pid, uint session, string path, DateTime expected) {
      if (pid == 0 || String.IsNullOrEmpty(path)) return false;
      long current = LiveCreation(pid, session, path);
      // WMI rounds creation time to microseconds. The live handle is in 100ns.
      return current != 0 && Math.Abs(current - expected.ToFileTimeUtc()) < 10;
    }
    // A second Electron invocation can exit within a few milliseconds of
    // forwarding a toast to the existing tray process. Capture the same live
    // parent/child proof before journal I/O. This never authorizes navigation.
    // https://learn.microsoft.com/windows/win32/api/winternl/nf-winternl-ntquerysysteminformation
    [DllImport("ntdll.dll", ExactSpelling=true)]
    private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, uint size, out uint used);

    private static bool FreshRelay(long created, long shown) {
      return created > 0 && created <= shown + 16L * TimeSpan.TicksPerMillisecond &&
             shown - created < 420L * TimeSpan.TicksPerMillisecond;
    }

    // Only use the documented x64 SYSTEM_BASICPROCESS_INFORMATION layout.
    // Skip unrelated names and never follow a pointer outside its own entry.
    private const int BasicRelayBytes = 256 * 1024;
    private static long ReadBasicRelay(IntPtr data, uint used, uint parent, int client, uint session,
                                       string path, string name, long before, bool preflight) {
      const int header = 48;
      if (data == IntPtr.Zero || used < header || used > BasicRelayBytes) return 0;
      long latest = 0;
      for (int offset = 0; offset <= used - header; ) {
        int next = Marshal.ReadInt32(data, offset);
        if (next != 0 && (next < header || (next & 7) != 0 || next > used - offset - header)) return 0;
        if (Marshal.ReadInt64(data, offset + 16) == parent) {
          long pid = Marshal.ReadInt64(data, offset + 8);
          if (pid > 0 && pid <= UInt32.MaxValue && (pid == client) == preflight) {
            int bytes = (ushort)Marshal.ReadInt16(data, offset + 32);
            if (bytes == name.Length * 2) {
              if ((ushort)Marshal.ReadInt16(data, offset + 34) < bytes) return 0;
              long address = Marshal.ReadInt64(data, offset + 40);
              long start = data.ToInt64() + offset;
              long end = data.ToInt64() + (next == 0 ? used : offset + (long)next);
              if ((address & 1) != 0 || address < start + header || address > end - bytes) return 0;
              if (String.Equals(Marshal.PtrToStringUni(new IntPtr(address), name.Length), name,
                                StringComparison.OrdinalIgnoreCase)) {
                long born = LiveCreation((uint)pid, session, path);
                // A recycled PID opened after this snapshot is not its child.
                if (born > latest && born <= before) latest = born;
              }
            }
          }
        }
        if (next == 0) return latest;
        offset += next;
      }
      return 0;
    }

    private static long BasicRelay(uint parent, int client, uint session, string path, string name, bool preflight) {
      if (IntPtr.Size != 8 || parent == 0 || String.IsNullOrEmpty(name) || name.Length > 260) return 0;
      const int SystemBasicProcessInformation = 252; // Windows 11 build 26100.4770+
      IntPtr data = IntPtr.Zero;
      try {
        data = Marshal.AllocHGlobal(BasicRelayBytes);
        uint used;
        long before = DateTime.UtcNow.ToFileTimeUtc();
        if (NtQuerySystemInformation(SystemBasicProcessInformation, data, BasicRelayBytes, out used) != 0) return 0;
        return ReadBasicRelay(data, used, parent, client, session, path, name, before, preflight);
      } catch (Exception) {
        // Unavailable, incompatible or oversized snapshots use Toolhelp.
        return 0;
      } finally { if (data != IntPtr.Zero) Marshal.FreeHGlobal(data); }
    }

    private const int ColdLaunchMs = 2200;
    private static long Activation(System.Diagnostics.Process client, uint parent,
        DateTime serviceCreated, DateTimeOffset shown) {
      if (parent == 0 || client == null || client.HasExited) return 0;
      uint session = (uint)client.SessionId;
      long started = LiveCreation(parent, session, null);
      // CIM timestamps have microsecond resolution, FILETIMEs 100 ns.
      if (started == 0 || Math.Abs(started - serviceCreated.ToFileTimeUtc()) >= 10) return 0;
      long now = shown.UtcDateTime.ToFileTimeUtc();
      long born = client.StartTime.ToFileTimeUtc();
      // Cold launch: the exact type=click command has already been checked.
      if (born <= now && now - born < ColdLaunchMs * TimeSpan.TicksPerMillisecond) return born;
      // Warm launch: a notification client can survive in the tray. The
      // original command line alone never authorizes a later presentation delay.
      string path = client.MainModule.FileName, name = System.IO.Path.GetFileName(path);
      IntPtr snap = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
      if (snap == new IntPtr(-1)) return 0;
      long latest = 0;
      try {
        var entry = new ProcessEntry { size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
        if (!Process32FirstW(snap, ref entry)) return 0;
        do {
          if (entry.parent != parent || entry.id == client.Id ||
              !String.Equals(entry.name, name, StringComparison.OrdinalIgnoreCase)) continue;
          var stamp = LiveCreation(entry.id, session, path);
          if (stamp > latest && FreshRelay(stamp, now)) latest = stamp;
        } while (Process32NextW(snap, ref entry));
      } finally { CloseHandle(snap); }
      return latest;
    }

    // The bare Store activation can finish forwarding to its tray process
    // before SHOW. Look up just the package-launch and notification-removal
    // metadata for this activation. No persistent log subscription or toast
    // contents. Neither record alone is a click receipt or permission to close.
    public static class ShellNotification {
      // One bounded wake-up for a tray relay that exited before SHOW. Windows
      // publishes the launch and removal channels independently. Neither the
      // subscription nor the callbacks can authorize a window operation.
      internal sealed class Arrival : IDisposable {
        private readonly System.Threading.AutoResetEvent wake;
        private EventLogWatcher listener;
        private System.Threading.Timer lifetime;
        private int launch, removal, ready, ended;
        internal Arrival(DateTimeOffset shown, uint service, int lifetimeMs,
                         System.Threading.AutoResetEvent signal) {
          wake = signal;
          var bounds = " and TimeCreated[@SystemTime&gt;='" + Stamp(shown.AddMilliseconds(-805)) +
            "' and @SystemTime&lt;='" + Stamp(shown.AddMilliseconds(71)) + "']";
          var expression = "<QueryList><Query Id='0'>" +
            "<Select Path='Microsoft-Windows-AppModel-Runtime/Admin'>*[System[EventID=201" + bounds +
            "] and EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']]</Select>" +
            "<Select Path='Microsoft-Windows-PushNotification-Platform/Operational'>*[System[EventID=3055" +
            " and Execution[@ProcessID=" + service.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            "]" + bounds + "]]</Select></Query></QueryList>";
          try {
            // Read existing records within the same narrow time range, too.
            // One of the channels may have arrived before we subscribed.
            listener = new EventLogWatcher(new EventLogQuery(null, PathType.LogName, expression), null, true);
            listener.EventRecordWritten += Written;
            listener.Enabled = true;
            lifetime = new System.Threading.Timer(delegate(object state) { Dispose(); }, null, -1, -1);
            lifetime.Change(lifetimeMs, -1);
          } catch (Exception) { Dispose(); throw; }
        }
        private void Written(object sender, EventRecordWrittenEventArgs args) {
          try {
            using (var record = args.EventRecord) {
              if (record == null || System.Threading.Volatile.Read(ref ended) != 0) return;
              Observe(record.Id, record.ProviderName);
            }
          } catch (Exception) { /* The timed reads remain available. */ }
        }
        private void Observe(int id, string provider) {
          if (System.Threading.Volatile.Read(ref ended) != 0) return;
          if (id == 201 && provider == AppSource) System.Threading.Interlocked.Exchange(ref launch, 1);
          else if (id == 3055 && provider == PushSource) System.Threading.Interlocked.Exchange(ref removal, 1);
          else return;
          if (System.Threading.Volatile.Read(ref launch) != 0 &&
              System.Threading.Volatile.Read(ref removal) != 0 &&
              System.Threading.Interlocked.CompareExchange(ref ready, 1, 0) == 0) wake.Set();
        }
        internal bool Take() { return System.Threading.Interlocked.CompareExchange(ref ready, 2, 1) == 1; }
        public void Dispose() {
          if (System.Threading.Interlocked.Exchange(ref ended, 1) != 0) return;
          if (lifetime != null) lifetime.Dispose();
          if (listener == null) return;
          try { listener.EventRecordWritten -= Written; listener.Dispose(); }
          catch (Exception) { /* Never keep a window hidden on cleanup failure. */ }
        }
      }
      private const string AppSource = "Microsoft-Windows-AppModel-Runtime";
      private const string PushSource = "Microsoft-Windows-PushNotifications-Platform";
      private static string Stamp(DateTimeOffset at) {
        return at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ",
          System.Globalization.CultureInfo.InvariantCulture);
      }
      private static EventLogReader Open(string log, int id, DateTimeOffset from, DateTimeOffset to, string filter) {
        var expression = "*[System[EventID=" + id +
          " and TimeCreated[@SystemTime>='" + Stamp(from) + "' and @SystemTime<='" + Stamp(to) + "']]" + filter + "]";
        var query = new EventLogQuery(log, PathType.LogName, expression);
        query.ReverseDirection = true;
        return new EventLogReader(query) { BatchSize = 2 };
      }
      public static bool Match(DateTimeOffset shown, long offered, long used, DateTimeOffset launched,
                               DateTimeOffset removed, bool cold) {
        // Reject ambiguous bursts, old activations, future clocks and stale
        // toasts. Historical offers predating attachment are never replayed.
        double delta = (removed - launched).TotalMilliseconds;
        double age = (shown - launched).TotalMilliseconds;
        return offered > 0 && offered <= launched.UtcTicks && launched.UtcTicks - offered <= TimeSpan.TicksPerHour &&
               launched.UtcTicks > used && delta >= 0 && delta <= 24 && age >= -16 && age <= (cold ? 10000 : 750);
      }
      public static long Read(DateTimeOffset shown, long offered, long used, string package, string app,
                              string image, uint browser, uint tray, uint service, uint session, DateTime born) {
        if (offered <= 0 || offered > shown.UtcTicks || shown.UtcTicks - offered > TimeSpan.TicksPerHour ||
            String.IsNullOrEmpty(package) || app != "OpenAI.Codex_2p2nqsd0c76g0!App" ||
            (image != "ChatGPT.exe" && image != "Codex.exe") ||
            service == 0 || tray == 0 || browser == 0 || tray == browser) return 0;
        try {
          var timeout = TimeSpan.FromMilliseconds(20);
          DateTimeOffset launch;
          bool cold;
          // For a cold notification the exact type=click process was pinned
          // by preflight. For tray reuse, require a separate, new launch.
          var created = new DateTimeOffset(born.ToUniversalTime());
          var from = shown.AddMilliseconds(-750);
          if (created > shown.AddSeconds(-10) && created < from) from = created.AddMilliseconds(-120);
          using (var reader = Open(AppSource + "/Admin", 201, from, shown.AddMilliseconds(16),
              " and EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']"))
          using (var ev = reader.ReadEvent(timeout)) {
            if (ev == null || ev.ProviderName != AppSource || !ev.TimeCreated.HasValue ||
                ev.UserId == null || !ev.UserId.IsWellKnown(WellKnownSidType.LocalSystemSid)) return 0;
            var fields = ev.Properties;
            if (fields.Count != 5 || !(fields[0].Value is uint) || (string)fields[1].Value != package ||
                (string)fields[2].Value != image || (string)fields[3].Value != app ||
                (string)fields[4].Value != "[LaunchProcess]") return 0;
            uint process = (uint)fields[0].Value;
            if (process == 0 || process == browser) return 0;
            launch = new DateTimeOffset(ev.TimeCreated.Value.ToUniversalTime());
            cold = process == tray;
            if (cold ? Math.Abs((launch - created).TotalMilliseconds) > 120 : launch <= created) return 0;
            using (var extra = reader.ReadEvent(timeout)) { if (extra != null) return 0; }
          }
          using (var reader = Open("Microsoft-Windows-PushNotification-Platform/Operational", 3055,
                    launch.AddMilliseconds(-55), launch.AddMilliseconds(55), ""))
          using (var ev = reader.ReadEvent(timeout)) {
            if (ev == null || ev.ProviderName != PushSource || !ev.TimeCreated.HasValue ||
                ev.ProcessId != service || ev.UserId == null) return 0;
            using (var user = WindowsIdentity.GetCurrent()) if (!ev.UserId.Equals(user.User)) return 0;
            var fields = ev.Properties;
            if (fields.Count != 1 || !(fields[0].Value is uint) || (uint)fields[0].Value != session) return 0;
            var removed = new DateTimeOffset(ev.TimeCreated.Value.ToUniversalTime());
            if (!Match(shown, offered, used, launch, removed, cold)) return 0;
            using (var extra = reader.ReadEvent(timeout)) { if (extra != null) return 0; }
            return launch.UtcTicks;
          }
        } catch (Exception) {
          // The channel can be unavailable or restricted. Leave the app alone.
          return 0;
        }
      }
    }

    // Only listen to our validated browser and notification-only helper. WinEvents
    // run out of process on the watcher's existing thread. They wake the normal
    // checks; a show event or an untrusted log filename never authorizes a close.
    public sealed class NotificationSignals : IDisposable {
      [StructLayout(LayoutKind.Sequential)]
      private struct Message {
        public IntPtr Hwnd; public uint Id; public UIntPtr WParam; public IntPtr LParam;
        public uint Time; public int X, Y; public uint Private;
      }
      private delegate void WinEvent(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time);
      [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last,
        IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
      [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
      [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count,
        IntPtr[] handles, uint timeout, uint mask, uint flags);
      [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message msg,
        IntPtr window, uint first, uint last, uint remove);
      [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Message msg);

      private readonly WinEvent onEvent;
      private readonly uint browser;
      private readonly System.Threading.AutoResetEvent launched = new System.Threading.AutoResetEvent(false);
      private System.IO.FileSystemWatcher files;
      private IntPtr focusHook, showHook, resumeHook;
      private uint toast;
      private bool wake, entered, wasActive;
      private int rotated;
      private sealed class Discovery {
        internal int Pid;
        internal uint Input;
        internal DateTimeOffset At;
      }
      private Discovery nextDiscovery, discovery;

      private System.Diagnostics.Process managedProcess, hostProcess, clientProcess;
      private string stateRoot;
      private uint serviceId;
      private DateTime serviceCreated, lastArm;
      private NotificationShow pendingShow, observed;
      private long lastActivation;
      private string packageName, appId, imageName;
      private long offered, lastShell;
      private IntPtr preparedHandle;
      private long preparedClick, preparedRelay;
      private uint preparedInput;
      private DateTimeOffset preparedAt;
      public void SetApplication(string package, string app, string image, long lastOffer) {
        packageName = package; appId = app; imageName = image;
        offered = Math.Max(offered, lastOffer);
      }
      private long ReadShell(DateTimeOffset shown) {
        if (offered <= baseline || serviceId == 0) return 0;
        uint session = (uint)clientProcess.SessionId;
        var created = LiveCreation(serviceId, session, null);
        if (created == 0 || Math.Abs(created - serviceCreated.ToFileTimeUtc()) >= 10) return 0;
        return ShellNotification.Read(shown, offered, lastShell, packageName, appId, imageName,
          browser, toast, serviceId, session, clientProcess.StartTime);
      }

      // Inspect only the active, pre-validated main-process log on window
      // creation or presentation, never on idle. A hint cannot authorize a close.
      private string journal;
      private long baseline, consumedClick;
      public void SetJournal(string path, long start, long consumed) {
        journal = path; baseline = start; consumedClick = Math.Max(consumedClick, consumed);
      }
      private long RecentClick(DateTimeOffset shown) {
        const string token = " info [desktop-notifications] notification click open notificationId=";
        if (String.IsNullOrEmpty(journal)) return 0;
        try {
          string path = System.IO.Path.GetFullPath(journal);
          if (System.IO.Path.GetFileName(path).IndexOf("-" + browser + "-t0-", StringComparison.Ordinal) < 0) return 0;
          for (string dir = path; !String.IsNullOrEmpty(dir); dir = System.IO.Path.GetDirectoryName(dir))
            if ((System.IO.File.GetAttributes(dir) & System.IO.FileAttributes.ReparsePoint) != 0) return 0;
          using (var stream = System.IO.File.Open(path, System.IO.FileMode.Open, System.IO.FileAccess.Read,
                  System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) {
            long offset = Math.Max(0L, stream.Length - 16384);
            stream.Position = offset;
            byte[] buffer = new byte[16384];
            var text = System.Text.Encoding.UTF8.GetString(buffer, 0, stream.Read(buffer, 0, buffer.Length));
            // An immediate click can precede the next five-second cursor read.
            const string offer = " info [desktop-notifications] show notification actionCount=";
            int sent = text.LastIndexOf(offer, StringComparison.Ordinal);
            if (sent > 0) {
              int first = text.LastIndexOf('\n', sent) + 1, complete = text.IndexOf('\n', sent);
              DateTimeOffset issued;
              if ((first > 0 || offset == 0) && sent - first >= 20 && sent - first <= 40 &&
                  complete > sent + offer.Length && complete - first <= 8192 &&
                  text[sent + offer.Length] >= '0' && text[sent + offer.Length] <= '9' &&
                  DateTimeOffset.TryParse(text.Substring(first, sent - first), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out issued) && issued <= shown)
                offered = Math.Max(offered, issued.UtcTicks);
            }
            int marker = text.LastIndexOf(token, StringComparison.Ordinal);
            if (marker < 1 || text.IndexOf("[windows-updater]", StringComparison.Ordinal) >= 0) return 0;
            int end = text.IndexOf('\n', marker);
            int line = text.LastIndexOf('\n', marker) + 1;
            if ((line == 0 && offset != 0) || marker - line < 20 || marker - line > 40 ||
                end < 0 || end - line > 8192 || end - marker <= token.Length ||
                text.IndexOf("-[", marker, end - marker, StringComparison.Ordinal) < 0 ||
                text[text[end - 1] == '\r' ? end - 2 : end - 1] != ']') return 0;
            DateTimeOffset clicked;
            if (!DateTimeOffset.TryParse(text.Substring(line, marker - line),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out clicked)) return 0;
            var stamp = clicked.UtcTicks;
            var age = (shown - clicked).TotalMilliseconds;
            if (stamp <= baseline || stamp <= consumedClick || age < -32 || age > 320) return 0;
            return stamp;
          }
        } catch (Exception) { return 0; }
      }

      private string relayPath, relayName;
      private uint relaySession;

      // One preflight per pinned process pair, never on idle watcher ticks.
      // Require an exact match for the known tray process before trusting this
      // OS layout. Older Windows versions keep the original lookup.
      private void PrepareRelay(System.Diagnostics.Process client, uint service) {
        relayPath = null;
        try {
          if (client == null || client.Id != toast || IntPtr.Size != 8 || service == 0) return;
          string path = client.MainModule.FileName;
          string name = System.IO.Path.GetFileName(path);
          uint session = (uint)client.SessionId;
          long born = BasicRelay(service, client.Id, session, path, name, true);
          if (born == 0 || born != client.StartTime.ToFileTimeUtc()) return;
          relayName = name; relaySession = session; relayPath = path;
        } catch (Exception) { relayPath = null; }
      }

      private long CaptureRelay() {
        if (relayPath == null || (DateTime.UtcNow - lastArm).TotalMilliseconds > 1550) return 0;
        long born = BasicRelay(serviceId, (int)toast, relaySession, relayPath, relayName, false);
        if (born <= lastActivation) return 0;
        long parent = LiveCreation(serviceId, relaySession, null);
        return parent != 0 && born >= parent && Math.Abs(parent - serviceCreated.ToFileTimeUtc()) < 10 ? born : 0;
      }

      public void Arm(System.Diagnostics.Process managed, System.Diagnostics.Process host,
                      System.Diagnostics.Process client, string root, uint service, DateTime started) {
        if (client != clientProcess || service != serviceId || serviceCreated != started.ToUniversalTime())
          PrepareRelay(client, service);
        managedProcess = managed; hostProcess = host; clientProcess = client;
        stateRoot = root; serviceId = service; serviceCreated = started.ToUniversalTime();
        lastArm = DateTime.UtcNow;
      }
      public void Disarm() {
        serviceId = 0; relayPath = null;
        preparedClick = preparedRelay = 0;
        preparedHandle = IntPtr.Zero;
        if (observed != null) observed.StopListening();
        if (pendingShow != null) { pendingShow.Dispose(); pendingShow = null; }
      }
      public bool HasShow { get { return pendingShow != null; } }
      public NotificationShow TakeShow() {
        var notice = pendingShow; pendingShow = null; return notice;
      }
      public NotificationShow CaptureSweep(uint pid, IntPtr hwnd, DateTimeOffset at) {
        if (pid == 0 || pid == browser || hwnd == IntPtr.Zero ||
            NewToastCandidate != pid || NewToastHandle != hwnd) return null;
        return observed = new NotificationShow(pid, hwnd, at) { FirstSweep = true };
      }

      private bool Armed() {
        return serviceId != 0 &&
          clientProcess != null && managedProcess != null && hostProcess != null &&
          (DateTime.UtcNow - lastArm).TotalMilliseconds <= 1550 &&
          clientProcess.Id == toast && managedProcess.Id == browser &&
          !managedProcess.HasExited && !hostProcess.HasExited && !clientProcess.HasExited &&
          !String.IsNullOrEmpty(stateRoot) && !System.IO.File.Exists(System.IO.Path.Combine(stateRoot, "paused")) &&
          System.IO.File.Exists(System.IO.Path.Combine(stateRoot, "state.json"));
      }
      private bool ArmedFor(NotificationShow item) {
        return item != null && item == observed && item.ProcessId == toast && Armed();
      }

      // On a cold launch Win32 creates the browser frame before it paints.
      // Use that lead time for the journal lookup. CREATE alone must never
      // change window state, and a delayed/recycled HWND cannot reuse a hint.
      private void PrepareFrame(IntPtr hwnd) {
        try {
          if (previous == null || previous.Contains(toast) || !Armed() ||
              !BrowserFrame(hwnd) || IsWindowVisible(hwnd)) return;
          preparedAt = DateTimeOffset.UtcNow;
          preparedInput = InputStamp();
          // A single-instance relay can exit between CREATE and SHOW. Pin
          // only a live, verified service child for this exact, still-hidden
          // frame. The snapshot itself cannot hide a window or switch focus.
          preparedRelay = 0;
          if (preparedInput != 0 && offered > baseline && offered <= preparedAt.UtcTicks &&
              preparedAt.UtcTicks - offered <= TimeSpan.TicksPerHour &&
              (preparedAt.UtcDateTime - clientProcess.StartTime.ToUniversalTime()).TotalMilliseconds >= ColdLaunchMs) {
            preparedRelay = CaptureRelay();
            if (relayPath == null)
              preparedRelay = Activation(clientProcess, serviceId, serviceCreated, preparedAt);
          }
          preparedClick = RecentClick(preparedAt);
          preparedHandle = hwnd;
        } catch (Exception) { preparedHandle = IntPtr.Zero; }
      }

      // The client can present between journal creation and hook installation.
      // A sweep alone is never enough. Require the same fresh, fully verified
      // type=click launch as SHOW, an earlier offer and unchanged input from
      // discovery. This permits only a reversible hold, never a focus change.
      private void HoldMissedShow(NotificationShow item) {
        if (!item.FirstSweep) return;
        item.FirstSweep = false;
        var hint = discovery;
        if (hint == null || hint.Pid != toast || item.WindowsActivation ||
            hint.Input == 0 || hint.Input != InputStamp() || !item.InputUnchanged) return;
        discovery = null;
        var now = DateTimeOffset.UtcNow;
        var born = new DateTimeOffset(clientProcess.StartTime);
        long stamp = born.UtcDateTime.ToFileTimeUtc();
        // The normal taskbar sweep can win the race even after the hook was
        // installed. Apply the same cold-launch bound on either path.
        if (born > hint.At || hint.At > item.Shown || item.Shown > now ||
            (now - item.Shown).TotalMilliseconds > 90 || (now - born).TotalMilliseconds >= ColdLaunchMs ||
            stamp <= lastActivation ||
            offered > born.UtcTicks || born.UtcTicks - offered > TimeSpan.TicksPerHour ||
            Activation(clientProcess, serviceId, serviceCreated, item.Shown) != stamp) return;
        lastActivation = stamp;
        item.Defer(browser, true, true);
      }

      public void RefreshActivation(NotificationShow item, long lastOffer) {
        try {
          if (!ArmedFor(item)) return;
          offered = Math.Max(offered, lastOffer);
          if (offered <= baseline) return;
          HoldMissedShow(item);
          item.NoteOffer(offered);
          if (!item.CanReadShell()) return;
          long shell = ReadShell(item.Shown);
          if (!item.InFlight || !ArmedFor(item)) return;
          if (shell == 0) {
            if (appId == "OpenAI.Codex_2p2nqsd0c76g0!App" && !String.IsNullOrEmpty(packageName) &&
                (imageName == "ChatGPT.exe" || imageName == "Codex.exe") && offered <= item.Shown.UtcTicks &&
                item.Shown.UtcTicks - offered <= TimeSpan.TicksPerHour &&
                (item.Shown.UtcDateTime - clientProcess.StartTime.ToUniversalTime()).TotalMilliseconds >= ColdLaunchMs)
              item.ListenOnce(serviceId, launched);
            return;
          }
          item.StopListening();
          lastShell = shell;
          item.ShellTicks = shell;
          lastActivation = Math.Max(lastActivation, item.Shown.UtcDateTime.ToFileTimeUtc());
        } catch (Exception) {
          // A disappearing process or unreadable journal cannot authorize a return.
        }
      }

      private void CheckNotificationShow(IntPtr hwnd, uint time) {
        int lag = unchecked((int)((uint)Environment.TickCount - time));
        if (lag < 0 || lag > 450 || serviceId == 0 ||
            previous == null || clientProcess == null) return;
        bool existing = previous.Contains(toast);
        var now = DateTimeOffset.UtcNow;
        // SHOW and FOREGROUND can be delivered in separate message pumps.
        // Keep the first input stamp and the initial visibility classification.
        if (observed != null && observed.ProcessId == toast && observed.Handle == hwnd &&
            observed.InFlight && ((now - observed.Shown).TotalMilliseconds < 400 ||
              (observed.Delayed && observed.AwaitingShell))) {
          if (ArmedFor(observed)) observed.HoldRedisplay(browser);
          return;
        }
        if (pendingShow != null) return;
        // Only the first eligible presentation needs a snapshot. Capture it
        // before crossing into the slower journal and session checks.
        ProcessPresentation(hwnd, now, lag, existing, existing ? 0 : CaptureRelay());
      }

      private void ProcessPresentation(IntPtr hwnd, DateTimeOffset now, int lag, bool existing, long earlyRelay) {
        var notice = observed = new NotificationShow(toast, hwnd, now.AddMilliseconds(-lag));
        notice.AlreadyVisible = existing;
        if (!existing) pendingShow = notice;
        try {
          if (!ArmedFor(notice)) return;
          bool sameFrame = !existing && preparedHandle == hwnd && preparedInput != 0 &&
            preparedInput == InputStamp() && notice.Shown >= preparedAt;
          long pendingRelay = sameFrame && CanReuseRelay(preparedRelay, offered, notice.Shown) ? preparedRelay : 0;
          var click = sameFrame && preparedClick > consumedClick && preparedClick > baseline &&
            notice.Shown.UtcTicks - preparedClick <= TimeSpan.TicksPerMillisecond * 320L
            ? preparedClick : RecentClick(notice.Shown);
          preparedHandle = IntPtr.Zero;
          preparedRelay = 0;
          if (existing) {
            RefreshActivation(notice, offered);
            if (notice.WindowsActivation || offered > baseline) pendingShow = notice;
            return;
          }
          // Look for a verified, short-lived service relay while it is still
          // alive. Reading the event channels first can lose this process and
          // leave the tray window visible while the journals catch up.
          var proof = click != 0 ? 0 :
            FreshRelay(earlyRelay, notice.Shown.UtcDateTime.ToFileTimeUtc()) ? earlyRelay :
            pendingRelay != 0 ? pendingRelay :
            Activation(clientProcess, serviceId, serviceCreated, notice.Shown);
          if ((click != 0 || proof > lastActivation) && !managedProcess.HasExited &&
              !hostProcess.HasExited && !clientProcess.HasExited && notice.InputUnchanged) {
            if (click != 0) {
              consumedClick = Math.Max(consumedClick, click);
              lastActivation = Math.Max(lastActivation, now.UtcDateTime.ToFileTimeUtc());
            } else lastActivation = proof;
            // A service launch only permits a reversible hold. Without a
            // current notification offer keep the original short timeout.
            notice.Defer(browser, click == 0);
          }
          if (click == 0) RefreshActivation(notice, offered);
          if (notice.WindowsActivation && !notice.Delayed) {
            uint active;
            if (GetWindowThreadProcessId(GetForegroundWindow(), out active) != 0 && active == browser)
              notice.Defer(browser);
          }
        } catch (Exception) {
          // Process exit or inaccessible metadata: leave the window visible.
          // A later verified click can still use the normal return path.
        }
      }

      private bool CanReuseRelay(long relay, long lastOffer, DateTimeOffset shown) {
        return lastOffer > baseline && relay > lastActivation && lastOffer <= shown.UtcTicks &&
          shown.UtcTicks - lastOffer <= TimeSpan.TicksPerHour &&
          FreshRelay(relay, shown.UtcDateTime.ToFileTimeUtc()) &&
          DateTime.FromFileTimeUtc(relay).Ticks >= lastOffer;
      }

      public NotificationSignals(uint browserId, string logRoot) {
        if (browserId == 0) throw new ArgumentOutOfRangeException("browserId");
        browser = browserId;
        onEvent = Receive;
        focusHook = SetWinEventHook(3, 3, IntPtr.Zero, onEvent, browser, 0, 0);
        // Creation only, never the stream of log writes. A cold client normally
        // opens its own t0 log well before it creates its browser window.
        if (!String.IsNullOrEmpty(logRoot)) {
          try {
            files = new System.IO.FileSystemWatcher(logRoot, "codex-desktop-*-t0-*.log");
            files.IncludeSubdirectories = true;
            files.NotifyFilter = System.IO.NotifyFilters.FileName;
            files.Created += OnCreated;
            files.EnableRaisingEvents = true;
          } catch (Exception) { if (files != null) files.Dispose(); files = null; }
        }
      }

      private void OnCreated(object sender, System.IO.FileSystemEventArgs args) {
        var name = System.IO.Path.GetFileName(args.Name);
        if (String.IsNullOrEmpty(name) || name.Length > 180) return;
        int end = name.IndexOf("-t0-", StringComparison.Ordinal);
        if (end < 2) return;
        int start = name.LastIndexOf('-', end - 1) + 1, pid;
        if (start <= 0 || start >= end || !Int32.TryParse(name.Substring(start, end - start), out pid)
            || pid <= 0) return;
        // A rotated main journal (including the midnight change) requires a
        // fresh, path-checked cursor, not a new notification process lookup.
        if ((uint)pid == browser) System.Threading.Interlocked.Exchange(ref rotated, 1);
        else System.Threading.Interlocked.Exchange(ref nextDiscovery,
          new Discovery { Pid = pid, Input = InputStamp(), At = DateTimeOffset.UtcNow });
        try { launched.Set(); } catch (ObjectDisposedException) {}
      }

      public bool TakeRotation() { return System.Threading.Interlocked.Exchange(ref rotated, 0) != 0; }
      public int TakeNewProcess() {
        var hint = System.Threading.Interlocked.Exchange(ref nextDiscovery, null);
        if (hint == null) return 0;
        discovery = hint;
        return hint.Pid;
      }

      // Observe only the verified plain client's foreground events. A location
      // in an Explorer-owned tray is required, never just a SHOW or Alt+Tab.
      [StructLayout(LayoutKind.Sequential)] private struct TrayPoint { public int X, Y; }
      [StructLayout(LayoutKind.Sequential)] private struct TrayBox { public int Left, Top, Right, Bottom; }
      [DllImport("user32.dll")] private static extern bool GetCursorPos(out TrayPoint point);
      [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out TrayBox rect);
      [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
      [DllImport("user32.dll", CharSet=CharSet.Unicode)]
      private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
      private IntPtr trayHook, overflowHook, trayFrame;
      private uint trayPid, shellPid, trayTime, trayInput, overflowTime;
      private bool trayWasVisible;
      private static bool InTray(IntPtr hwnd, uint shell, TrayPoint point) {
        uint pid;
        TrayBox box;
        return hwnd != IntPtr.Zero && shell != 0 && GetWindowThreadProcessId(hwnd, out pid) != 0 &&
          pid == shell && GetWindowRect(hwnd, out box) && point.X >= box.Left && point.X < box.Right &&
          point.Y >= box.Top && point.Y < box.Bottom;
      }
      private bool AtTray(uint time) {
        TrayPoint point;
        uint shell;
        if (GetWindowThreadProcessId(GetShellWindow(), out shell) == 0 || shell == 0 ||
            !GetCursorPos(out point)) return false;
        if (shell == shellPid && overflowTime != 0 && unchecked(time - overflowTime) <= 500) return true;
        IntPtr taskbar = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        if (taskbar != IntPtr.Zero && InTray(FindWindowExW(taskbar, IntPtr.Zero, "TrayNotifyWnd", null), shell, point))
          return true;
        foreach (string name in new string[] { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" }) {
          IntPtr overflow = FindWindowExW(IntPtr.Zero, IntPtr.Zero, name, null);
          if (IsWindowVisible(overflow) && InTray(overflow, shell, point)) return true;
        }
        return false;
      }
      public void WatchTray(uint pid) {
        if (trayHook != IntPtr.Zero) UnhookWinEvent(trayHook);
        if (overflowHook != IntPtr.Zero) UnhookWinEvent(overflowHook);
        trayHook = overflowHook = trayFrame = IntPtr.Zero;
        trayPid = overflowTime = shellPid = 0;
        if (pid == 0 || pid == browser) return;
        trayPid = pid;
        trayHook = SetWinEventHook(3, 3, IntPtr.Zero, onEvent, pid, 0, 0);
        // The hidden-icons flyout may vanish just before the app gains focus.
        if (GetWindowThreadProcessId(GetShellWindow(), out shellPid) != 0 && shellPid != 0)
          overflowHook = SetWinEventHook(0x8003, 0x8003, IntPtr.Zero, onEvent, shellPid, 0, 0);
      }
      public bool HasTray { get { return trayFrame != IntPtr.Zero; } }
      public void DropTray() { trayFrame = IntPtr.Zero; }
      [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
      [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hwnd);
      [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
      private void RetryTrayFocus(IntPtr frame) {
        // A watcher runs in the background. Share input only with the exact
        // foreground ChatGPT frame that the tray just restored, never with
        // Explorer, another app or an unrelated window of the same client.
        uint pid;
        uint thread = GetWindowThreadProcessId(frame, out pid);
        uint currentThread = GetCurrentThreadId();
        if (thread == 0 || thread == currentThread || pid != trayPid || IsHungAppWindow(frame) ||
            GetForegroundWindow() != frame || InputStamp() != trayInput ||
            !AttachThreadInput(currentThread, thread, true)) return;
        try {
          if (GetForegroundWindow() == frame && InputStamp() == trayInput &&
              GetWindowThreadProcessId(frame, out pid) == thread && pid == trayPid)
            Present(browser);
        } finally { AttachThreadInput(currentThread, thread, false); }
      }
      public bool CanRestoreTray(uint pid) {
        uint owner;
        return trayFrame != IntPtr.Zero && pid != 0 && pid == trayPid && pid != browser &&
          unchecked((uint)Environment.TickCount - trayTime) <= 1200 && trayInput == InputStamp() &&
          GetForegroundWindow() == trayFrame && MainWindow(trayFrame) &&
          GetWindowThreadProcessId(trayFrame, out owner) != 0 && owner == pid;
      }
      public bool RestoreTray(uint pid) {
        IntPtr frame = trayFrame;
        DropTray();
        uint owner;
        if (frame == IntPtr.Zero || pid == 0 || pid != trayPid || pid == browser ||
            unchecked((uint)Environment.TickCount - trayTime) > 1200 || trayInput != InputStamp() ||
            !MainWindow(frame) || GetWindowThreadProcessId(frame, out owner) == 0 || owner != pid) return false;
        if (GetForegroundWindow() == frame && !Present(browser)) return false;
        // SW_SHOW is asynchronous. Never hide a pre-existing window or leave
        // the user without a usable foreground window if Windows denies focus.
        for (int attempt = 0; attempt < 25; attempt++) {
          IntPtr active = GetForegroundWindow();
          if (InputStamp() != trayInput || active == IntPtr.Zero) return false;
          if (active != frame) {
            if (GetWindowThreadProcessId(active, out owner) == 0 || owner != browser ||
                !MainWindow(active) || IsIconic(active)) return false;
            if (!trayWasVisible && GetForegroundWindow() == active && InputStamp() == trayInput &&
                GetWindowThreadProcessId(frame, out owner) != 0 && owner == pid && MainWindow(frame))
              ShowWindowAsync(frame, 0);
            return true;
          }
          System.Threading.Thread.Sleep(10);
          if (attempt == 3) RetryTrayFocus(frame);
        }
        return false;
      }

      private IntPtr startupDialog;
      public bool HasStartupDialog { get { return startupDialog != IntPtr.Zero; } }
      public IntPtr TakeStartupDialog() {
        var dialog = startupDialog;
        startupDialog = IntPtr.Zero;
        return dialog;
      }
      public void WatchToast(uint pid) {
        if (toast == pid && showHook != IntPtr.Zero) return;
        if (showHook != IntPtr.Zero) UnhookWinEvent(showHook);
        if (resumeHook != IntPtr.Zero) UnhookWinEvent(resumeHook);
        resumeHook = IntPtr.Zero;
        Disarm(); clientProcess = null;
        startupDialog = IntPtr.Zero;
        showHook = IntPtr.Zero; toast = pid;
        if (pid != 0 && pid != browser) {
          showHook = SetWinEventHook(0x8000, 0x8003, IntPtr.Zero, onEvent, pid, 0, 0);
          resumeHook = SetWinEventHook(3, 3, IntPtr.Zero, onEvent, pid, 0, 0);
        }
      }

      private void Receive(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time) {
        uint owner;
        if (hwnd == IntPtr.Zero || obj != 0 || child != 0 ||
            GetWindowThreadProcessId(hwnd, out owner) == 0) return;
        if (hook == overflowHook && owner == shellPid && kind == 0x8003) {
          var cls = new System.Text.StringBuilder(64);
          TrayPoint pt;
          if (GetClassName(hwnd, cls, cls.Capacity) > 0 &&
              (cls.ToString() == "TopLevelWindowForOverflowXamlIsland" || cls.ToString() == "NotifyIconOverflowWindow") &&
              GetCursorPos(out pt) && InTray(hwnd, shellPid, pt)) overflowTime = time;
          return;
        }
        if (hook == trayHook && owner == trayPid && kind == 3) {
          uint input = InputStamp();
          int elapsed = unchecked((int)(time - input));
          if (input != 0 && elapsed >= -80 && elapsed <= 600 && MainWindow(hwnd) &&
              GetForegroundWindow() == hwnd && AtTray(time)) {
            trayFrame = hwnd; trayTime = time; trayInput = input;
            trayWasVisible = previous == null || previous.Contains(owner);
            overflowTime = 0;
            wake = true;
          }
          return;
        }
        if (hook == showHook && owner == toast && kind == 0x8002 && IsStartupDialog(hwnd, toast)) {
          startupDialog = hwnd;
          wake = true;
          return;
        }
        if (hook == showHook && owner == toast && kind == 0x8000) { PrepareFrame(hwnd); return; }
        if (hook == showHook && owner == toast && kind == 0x8001) {
          if (preparedHandle == hwnd) preparedHandle = IntPtr.Zero;
          return;
        }
        if (kind == 0x8003 && hook == showHook && owner == toast) {
          // A tray hide and reopen may both fall between periodic sweeps.
          // Only forget a confirmed hidden frame when no sibling is visible.
          if (previous != null && previous.Contains(toast) && !IsWindowVisible(hwnd) && BrowserFrame(hwnd)) {
            bool other = false;
            if (EnumWindows(delegate(IntPtr window, IntPtr ignored) {
              uint pid;
              if (GetWindowThreadProcessId(window, out pid) != 0 && pid == toast && MainWindow(window)) other = true;
              return true;
            }, IntPtr.Zero) && !other) previous.Remove(toast);
          }
          return;
        }
        if (!MainWindow(hwnd)) return;
        if (hook == focusHook && owner == browser && kind == 3) entered = wake = true;
        if (hook == showHook && owner == toast && kind == 0x8002) {
          // A rollback is our own non-activating SHOW. Never turn it into
          // another candidate or restart the event-log lookup for it.
          if (observed != null && observed.ProcessId == owner && observed.Handle == hwnd &&
              observed.ConsumeRestore(time)) {
            if (previous != null) previous.Add(owner);
            return;
          }
          wake = true;
          CheckNotificationShow(hwnd, time);
        } else if (hook == resumeHook && owner == toast && kind == 3) {
          CheckNotificationShow(hwnd, time);
          if (pendingShow != null) wake = true;
        }
      }

      // SetOverlayIcon applies to a taskbar group. Clear all of *our* main
      // windows once on entry, never every sweep while new messages arrive.
      public bool TakeActivation() {
        IntPtr foreground = GetForegroundWindow();
        uint pid;
        bool active = foreground != IntPtr.Zero && GetWindowThreadProcessId(foreground, out pid) != 0 &&
                      pid == browser && MainWindow(foreground) && !IsIconic(foreground);
        bool result = active && (!wasActive || entered);
        wasActive = active; entered = false;
        return result;
      }

      public void Wait(int milliseconds) {
        if (milliseconds < 1 || milliseconds > 1000) throw new ArgumentOutOfRangeException("milliseconds");
        var handles = new IntPtr[] { launched.SafeWaitHandle.DangerousGetHandle() };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!wake && clock.ElapsedMilliseconds < milliseconds) {
          uint result = MsgWaitForMultipleObjectsEx(1, handles,
            (uint)Math.Max(1L, milliseconds - clock.ElapsedMilliseconds), 0x04ff, 4);
          if (result == 0xffffffff) {
            System.Threading.Thread.Sleep((int)Math.Max(1L, milliseconds - clock.ElapsedMilliseconds));
            break;
          }
          if (result != 1) break;
          Message msg;
          for (int i = 0; i < 32 && PeekMessageW(out msg, IntPtr.Zero, 0, 0, 1); i++) {
            if (msg.Id == 0x0012) { wake = true; break; }
            DispatchMessageW(ref msg);
          }
        }
        wake = false;
      }

      public void Dispose() {
        WatchTray(0);
        if (focusHook != IntPtr.Zero) UnhookWinEvent(focusHook);
        if (showHook != IntPtr.Zero) UnhookWinEvent(showHook);
        if (resumeHook != IntPtr.Zero) UnhookWinEvent(resumeHook);
        focusHook = showHook = resumeHook = IntPtr.Zero;
        Disarm();
        if (files != null) files.Dispose();
        launched.Dispose();
        GC.KeepAlive(onEvent);
      }
    }

    // ITaskbarList3 inherits ITaskbarList and ITaskbarList2. Keep the vtable
    // order intact. No window icon, notification history or chat state changes.
    [ComImport, Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    private class TaskbarList {}
    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3 {
      [PreserveSig] int HrInit();
      void AddTab(IntPtr w); void DeleteTab(IntPtr w); void ActivateTab(IntPtr w); void SetActiveAlt(IntPtr w);
      void MarkFullscreenWindow(IntPtr w, bool fullscreen);
      void SetProgressValue(IntPtr w, ulong complete, ulong total); void SetProgressState(IntPtr w, uint flags);
      void RegisterTab(IntPtr tab, IntPtr owner); void UnregisterTab(IntPtr tab);
      void SetTabOrder(IntPtr tab, IntPtr before); void SetTabActive(IntPtr tab, IntPtr owner, uint flags);
      void ThumbBarAddButtons(IntPtr w, uint count, IntPtr buttons);
      void ThumbBarUpdateButtons(IntPtr w, uint count, IntPtr buttons);
      void ThumbBarSetImageList(IntPtr w, IntPtr list);
      [PreserveSig] int SetOverlayIcon(IntPtr window, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
    }

    public static int ClearActiveOverlays(uint process) {
      IntPtr foreground = GetForegroundWindow();
      uint pid;
      if (process == 0 || GetWindowThreadProcessId(foreground, out pid) == 0 ||
          pid != process || !MainWindow(foreground) || IsIconic(foreground)) return 0;
      ITaskbarList3 taskbar = null;
      int cleared = 0;
      try {
        taskbar = (ITaskbarList3)new TaskbarList();
        if (taskbar.HrInit() < 0) return 0;
        EnumWindows(delegate(IntPtr window, IntPtr ignored) {
          uint owner;
          if (GetWindowThreadProcessId(window, out owner) == 0 || owner != process || !MainWindow(window)) return true;
          if (GetForegroundWindow() != foreground) return false;
          if (taskbar.SetOverlayIcon(window, IntPtr.Zero, null) >= 0) cleared++;
          return true;
        }, IntPtr.Zero);
      } catch (COMException) {} catch (InvalidCastException) {}
      finally { if (taskbar != null) Marshal.ReleaseComObject(taskbar); }
      return cleared;
    }

    public static bool ReturnFromNotification(uint managed, uint duplicate, IntPtr candidate) {
      return ReturnToOriginal(managed, duplicate, candidate, true);
    }

    public static bool ReturnToOriginal(uint managed, uint duplicate, IntPtr candidate) {
      return ReturnToOriginal(managed, duplicate, candidate, false);
    }

    private static bool FindPair(uint managed, uint duplicate, IntPtr candidate, bool allowHidden, out IntPtr target, bool uniqueOriginal = false) {
      target = IntPtr.Zero;
      if (managed == 0 || duplicate == 0 || managed == duplicate || candidate == IntPtr.Zero ||
          !BrowserFrame(candidate) || (!allowHidden && !IsWindowVisible(candidate))) return false;
      IntPtr original = IntPtr.Zero;
      bool otherCopy = false;
      if (!EnumWindows(delegate(IntPtr window, IntPtr ignored) {
        uint pid;
        if (GetWindowThreadProcessId(window, out pid) != 0 &&
            (pid == managed || pid == duplicate) && MainWindow(window)) {
          if (pid == duplicate) { if (window != candidate) otherCopy = true; }
          else if (original == IntPtr.Zero) original = window;
          else if (uniqueOriginal) otherCopy = true;
        }
        return true;
      }, IntPtr.Zero)) return false;
      uint owner;
      if (original == IntPtr.Zero || otherCopy ||
          GetWindowThreadProcessId(original, out owner) == 0 || owner != managed ||
          GetWindowThreadProcessId(candidate, out owner) == 0 || owner != duplicate ||
          (!allowHidden && !IsWindowVisible(candidate))) return false;
      target = original;
      return true;
    }

    private static bool ReturnToOriginal(uint managed, uint duplicate, IntPtr candidate, bool notification, bool deferred = false) {
      IntPtr original;
      uint owner;
      if (!FindPair(managed, duplicate, candidate, deferred, out original)) return false;
      // Leave focus alone if the user has already moved to another app.
      bool focus = GetForegroundWindow() == candidate;
      // A notification has already reached the managed client. Remove the
      // transient surface before Electron runs its potentially slow close logic.
      // Never pre-hide a normal window used by the explicit replacement flow.
      // Electron can issue another Show while the original is navigating.
      // Re-hide only this still-verified copy before posting a confirmed close.
      bool hidden = (deferred && !IsWindowVisible(candidate)) ||
        (notification && ShowWindowAsync(candidate, 0 /* SW_HIDE */));
      if (hidden) {
        // Cross-thread SW_HIDE can otherwise arrive *after* a posted WM_CLOSE.
        // Give only this verified browser a bounded chance to process the hide.
        var start = System.Diagnostics.Stopwatch.StartNew();
        while (IsWindowVisible(candidate) && start.ElapsedMilliseconds < 32) System.Threading.Thread.Sleep(1);
        if (GetWindowThreadProcessId(candidate, out owner) == 0 || owner != duplicate) return false;
      }
      if (!PostMessage(candidate, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero)) {
        if (hidden && !deferred && GetWindowThreadProcessId(candidate, out owner) != 0 && owner == duplicate)
          ShowWindowAsync(candidate, 4 /* SW_SHOWNOACTIVATE */);
        return false;
      }
      // A second click can re-show the same tray process before the next
      // periodic sweep has seen the first hide. Re-arm only after a real hide.
      if (hidden && !IsWindowVisible(candidate) && previous != null) previous.Remove(duplicate);
      if (focus) {
        if (IsIconic(original)) ShowWindowAsync(original, 9 /* SW_RESTORE */);
        SetForegroundWindow(original);
      }
      return true;
    }


    public static bool UpdateWindows(uint process, string appId, string executable, bool restore) {
      bool updated = false;
      current.Clear();
      ResetToastCandidate();
      bool complete = EnumWindows(delegate(IntPtr window, IntPtr data) {
        uint owner;
        if (GetWindowThreadProcessId(window, out owner) == 0) return true;
        if (owner != process) {
          if (!restore && MainWindow(window) && current.Add(owner) &&
              previous != null && !previous.Contains(owner)) {
            try {
              using (var other = System.Diagnostics.Process.GetProcessById((int)owner)) {
                var module = other.MainModule;
                if (module != null && String.Equals(module.FileName, executable, StringComparison.OrdinalIgnoreCase)) {
                  NewToastCandidate = owner;
                  NewToastHandle = window;
                }
              }
            } catch (System.ComponentModel.Win32Exception) {} catch (InvalidOperationException) {}
              catch (ArgumentException) {}
          }
          return true;
        }
        int style = GetWindowLong(window, -20);
        if ((!restore && !IsWindowVisible(window)) || (style & 0x80) != 0 ||
            (GetWindow(window, 4) != IntPtr.Zero && (style & 0x40000) == 0)) return true;
        // A window can disappear while Explorer is creating another taskbar button.
        try { updated |= Update(window, process, appId, executable, restore); }
        catch (COMException) {} catch (InvalidOperationException) {}
        return true;
      }, IntPtr.Zero);
      var old = previous;
      previous = complete && !restore ? current : null;
      if (previous == null) NewToastCandidate = 0;
      current = old ?? new HashSet<uint>();
      return updated;
    }

    private static readonly Guid AppIdentity = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private const ushort StringType = 31;

    private static string Read(IPropertyStore store, uint id) {
      var key = new PropertyKey { Format = AppIdentity, Id = id };
      PropertyValue value;
      Marshal.ThrowExceptionForHR(store.GetValue(ref key, out value));
      try {
        if (value.Type == 0) return null;
        if (value.Type != StringType) throw new InvalidOperationException("Unexpected taskbar property type.");
        return Marshal.PtrToStringUni(value.String);
      } finally { PropVariantClear(ref value); }
    }

    private static void Write(IPropertyStore store, uint id, string text) {
      var key = new PropertyKey { Format = AppIdentity, Id = id };
      var value = new PropertyValue();
      if (text != null) {
        value.Type = StringType;
        value.String = Marshal.StringToCoTaskMemUni(text);
      }
      try { Marshal.ThrowExceptionForHR(store.SetValue(ref key, ref value)); }
      finally { PropVariantClear(ref value); }
    }

    public static bool Update(IntPtr window, uint process, string appId, string executable, bool restore) {
      uint owner;
      if (GetWindowThreadProcessId(window, out owner) == 0 || owner != process) return false;
      var iid = typeof(IPropertyStore).GUID;
      IPropertyStore store;
      Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(window, ref iid, out store));
      try {
        uint[] keys = { 2, 3, 4, 5 };
        string[] desired = { "shell:AppsFolder\\" + appId, executable + ",0", "ChatGPT", appId };
        var old = new string[keys.Length];
        bool hasExistingProperties = false;
        bool different = false;
        for (int i = 0; i < keys.Length; i++) {
          old[i] = Read(store, keys[i]);
          if (old[i] != null) hasExistingProperties = true;
          if (old[i] != desired[i]) different = true;
        }
        if (restore ? different : hasExistingProperties) return !restore && !different;
        if (GetWindowThreadProcessId(window, out owner) == 0 || owner != process) return false;
        var applied = new List<int>();
        try {
          // Apply the app ID last so Explorer reads a complete icon and launch tuple.
          for (int i = 0; i < keys.Length; i++) {
            string next = restore ? null : desired[i];
            if (old[i] == next) continue;
            Write(store, keys[i], next);
            applied.Add(i);
            if (Read(store, keys[i]) != next) throw new InvalidOperationException("Taskbar property readback failed.");
          }
          return true;
        } catch {
          foreach (int i in applied) {
            try { Write(store, keys[i], old[i]); } catch (COMException) { }
          }
          throw;
        }
      } finally { Marshal.ReleaseComObject(store); }
    }
  }
}
'@
    }
    if ((Get-DreamSkinProcessStartedAt -ProcessId $ProcessId) -cne $StartedAt) { return $false }
    return [CodexDreamSkin.TaskbarWindow]::UpdateWindows([uint32]$ProcessId, "$($Codex.AppUserModelId)",
      "$($Codex.Executable)", $Restore.IsPresent)
  } finally { $process.Dispose() }
}

function Invoke-DreamSkinCodexWindowActivation {
  param([object]$Codex, [int]$ProcessId, [string]$StartedAt)
  if (!$StartedAt -or $ProcessId -le 0) { return $false }
  $target = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (!$target) { return $false }
  try {
    if ($target.StartTime.ToUniversalTime().ToString('o') -cne $StartedAt -or
        $target.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
        !(Test-DreamSkinPathEqual -Left $target.Path -Right $Codex.Executable)) { return $false }
    if (!('CodexDreamSkin.TaskbarWindow' -as [type])) {
      [void](Set-DreamSkinManagedTaskbarIcon -Codex $Codex -ProcessId $ProcessId -StartedAt $StartedAt)
    }
    return !$target.HasExited -and [CodexDreamSkin.TaskbarWindow]::Present([uint32]$ProcessId)
  } catch { return $false }
  finally { $target.Dispose() }
}

function Get-DreamSkinVerifiedExecutionAlias {
  param([Parameter(Mandatory = $true)][object]$Codex)
  Assert-DreamSkinCodexDirectLaunchTarget -Codex $Codex
  if ("$($Codex.PackageFamilyName)" -cnotmatch '^OpenAI\.Codex_[A-Za-z0-9]{13}$') { return $null }
  $directory = Join-Path (Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps') "$($Codex.PackageFamilyName)"
  $alias = Join-Path $directory 'chatgpt-desktop.exe'
  try {
    Assert-DreamSkinNoReparseComponents -Path $directory
    if (-not ('CodexDreamSkin.ExecutionAlias' -as [type])) {
      Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
namespace CodexDreamSkin {
  public static class ExecutionAlias {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
      uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr input, uint inputLength,
      byte[] output, uint outputLength, out uint bytes, IntPtr overlapped);
    public static bool Matches(string path, string family, string appId, string executable) {
      using (var handle = CreateFile(path, 0, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero)) {
        if (handle.IsInvalid) return false;
        var data = new byte[16384];
        uint bytes;
        if (!DeviceIoControl(handle, 0x000900A8, IntPtr.Zero, 0, data, (uint)data.Length, out bytes, IntPtr.Zero)
            || bytes < 14 || BitConverter.ToUInt32(data, 0) != 0x8000001B) return false;
        int length = BitConverter.ToUInt16(data, 4);
        if (length < 6 || length + 8 > bytes || BitConverter.ToUInt32(data, 8) != 3 || (length - 4) % 2 != 0) return false;
        var parts = Encoding.Unicode.GetString(data, 12, length - 4).Split('\0');
        return parts.Length >= 4 && parts[0] == family && parts[1] == appId &&
          String.Equals(Path.GetFullPath(parts[2]), Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase);
      }
    }
  }
}
'@
    }
    if ([CodexDreamSkin.ExecutionAlias]::Matches($alias, "$($Codex.PackageFamilyName)",
        "$($Codex.AppUserModelId)", "$($Codex.Executable)")) { return $alias }
  } catch { return $null }
  return $null
}

function Start-DreamSkinCodexDirect {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [Parameter(Mandatory = $true)][AllowEmptyCollection()][string[]]$Arguments
  )
  Assert-DreamSkinCodexDirectLaunchTarget -Codex $Codex
  $argumentLine = ConvertTo-DreamSkinArgumentLine -Arguments $Arguments
  $launchPath = Get-DreamSkinVerifiedExecutionAlias -Codex $Codex
  # Do this before the first long-lived child, not just before the watchers.
  try { Clear-DreamSkinStandardHandleInheritance } catch { Write-Verbose 'Standard handles could not be isolated.' }
  if ($launchPath) {
    # Launch through the package's executable alias with CreateProcess. Shell
    # activation can reinterpret Electron arguments as URLs instead.
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $launchPath
    $startInfo.Arguments = $argumentLine
    $startInfo.UseShellExecute = $false
    $process = [Diagnostics.Process]::Start($startInfo)
  } else {
    $process = Start-Process -FilePath "$($Codex.Executable)" -ArgumentList $argumentLine `
      -PassThru -ErrorAction Stop
  }
  try {
    if ($process.Id -le 0) { throw 'Windows did not return a Codex process ID after direct launch.' }
    return $process.Id
  } finally {
    $process.Dispose()
  }
}

function Get-DreamSkinDirectLaunchFailureKind {
  param([Parameter(Mandatory = $true)][System.Exception]$Exception)
  $current = $Exception
  while ($null -ne $current) {
    if ($current -is [System.UnauthorizedAccessException] -or
      ($current -is [System.ComponentModel.Win32Exception] -and $current.NativeErrorCode -eq 5) -or
      $current.HResult -eq -2147024891) {
      return 'access-denied'
    }
    $current = $current.InnerException
  }
  return 'start-failed'
}

function Wait-DreamSkinCodexDebugArgumentStatus {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [Parameter(Mandatory = $true)][int]$Port,
    [int]$TimeoutSeconds = 5
  )
  $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
  $lastStatus = 'uninspectable'
  do {
    $processes = @(Get-DreamSkinCodexProcesses -Codex $Codex)
    $lastStatus = Get-DreamSkinCodexDebugArgumentStatus -Processes $processes -Port $Port
    if ($lastStatus -in @('forwarded', 'protocol-redirected')) { return $lastStatus }
    if ((Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
  } while ((Get-Date) -lt $deadline)
  return $lastStatus
}

function Start-DreamSkinCodexForDebugging {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [Parameter(Mandatory = $true)][AllowEmptyCollection()][string[]]$Arguments,
    [Parameter(Mandatory = $true)][int]$Port,
    [AllowEmptyCollection()][int[]]$PreserveProcessIds
  )
  $preservedProcessIds = if ($PSBoundParameters.ContainsKey('PreserveProcessIds')) {
    @($PreserveProcessIds)
  } else {
    @(Get-DreamSkinCodexProcesses -Codex $Codex | ForEach-Object { [int]$_.ProcessId })
  }

  # Package activation rewrites --remote-debugging-port into a codex://
  # navigation, so the previous flow launched Codex twice on every start: one
  # package-activated instance, a forced close, then the validated direct
  # launch. That flashed two Codex windows before the skin settled. Launch the
  # validated Store executable directly and keep package activation out of the
  # success path.
  try {
    $directProcessId = Start-DreamSkinCodexDirect -Codex $Codex -Arguments $Arguments
  } catch {
    $failureKind = Get-DreamSkinDirectLaunchFailureKind -Exception $_.Exception
    $category = if ($failureKind -ceq 'access-denied') {
      'cdp-direct-access-denied'
    } else {
      'cdp-launch-failed'
    }
    throw (New-DreamSkinStartException -Category $category `
      -Message "Direct launch of the validated Store executable failed ($failureKind), so Codex $($Codex.Version) cannot expose the Dream Skin debugging endpoint without modifying the protected app package." `
      -InnerException $_.Exception)
  }
  $directStatus = Wait-DreamSkinCodexDebugArgumentStatus -Codex $Codex -Port $Port
  if ($directStatus -in @('protocol-redirected', 'not-forwarded')) {
    try {
      Stop-DreamSkinCodex -Codex $Codex -PreserveProcessIds $preservedProcessIds -AllowForce
    } catch {
      throw (New-DreamSkinStartException -Category 'cdp-endpoint-unavailable' `
        -Message 'Direct Codex launch did not retain the CDP arguments and could not be closed safely.' `
        -InnerException $_.Exception)
    }
    throw (New-DreamSkinStartException -Category 'cdp-endpoint-unavailable' `
      -Message "Codex $($Codex.Version) did not retain the CDP argument during validated direct launch. Dream Skin cannot run without modifying the protected app package." `
      -InnerException $null)
  }
  return [pscustomobject]@{
    ProcessId = $directProcessId
    Strategy = 'direct-store-executable'
    ArgumentStatus = $directStatus
    PackageArgumentStatus = 'skipped'
  }
}
function Get-DreamSkinCodexStatePathCandidate {
  param([AllowNull()][object]$State)
  if ($null -eq $State -or -not $State.codexExe -or -not $State.codexPackageRoot) { return $null }
  $executable = "$($State.codexExe)"
  $packageRoot = "$($State.codexPackageRoot)"
  $expectedExecutable = Join-Path $packageRoot 'app\ChatGPT.exe'
  if (-not (Test-DreamSkinPathEqual -Left $executable -Right $expectedExecutable)) { return $null }
  return [pscustomobject]@{
    PackageRoot = $packageRoot
    Executable = $executable
    Version = "$($State.codexVersion)"
    FromState = $true
    RegisteredPackageVerified = $false
  }
}

function Resolve-DreamSkinCodexInstallFromState {
  param(
    [AllowNull()][object]$State,
    [Parameter(Mandatory = $true)][AllowEmptyCollection()][object[]]$RegisteredInstalls
  )
  $candidate = Get-DreamSkinCodexStatePathCandidate -State $State
  if ($null -eq $candidate) { return $null }

  $hasFullName = [bool]$State.codexPackageFullName
  $hasFamilyName = [bool]$State.codexPackageFamilyName
  if ($hasFullName -xor $hasFamilyName) { return $null }
  foreach ($install in $RegisteredInstalls) {
    $pathMatches = (Test-DreamSkinPathEqual -Left $candidate.PackageRoot -Right $install.PackageRoot) -and
      (Test-DreamSkinPathEqual -Left $candidate.Executable -Right $install.Executable)
    if (-not $pathMatches) { continue }
    if ($hasFullName -and ("$($State.codexPackageFullName)" -ine $install.PackageFullName -or
      "$($State.codexPackageFamilyName)" -ine $install.PackageFamilyName)) {
      continue
    }
    return [pscustomobject]@{
      PackageRoot = $install.PackageRoot
      Executable = $install.Executable
      Version = $install.Version
      PackageFullName = $install.PackageFullName
      PackageFamilyName = $install.PackageFamilyName
      ApplicationId = $install.ApplicationId
      AppUserModelId = $install.AppUserModelId
      SignatureKind = $install.SignatureKind
      FromState = $true
      RegisteredPackageVerified = $true
    }
  }
  return $null
}

function Get-DreamSkinCodexInstallFromState {
  param([AllowNull()][object]$State)
  try { $installs = @(Get-DreamSkinRegisteredCodexInstalls) } catch { return $null }
  return Resolve-DreamSkinCodexInstallFromState -State $State -RegisteredInstalls $installs
}

function Test-DreamSkinWebSocketUrl {
  param([string]$Value, [int]$Port)
  try {
    $uri = [Uri]$Value
    $hostName = $uri.Host.ToLowerInvariant()
    return ($uri.IsAbsoluteUri -and $uri.Scheme -eq 'ws' -and $uri.Port -eq $Port -and
      $hostName -in @('127.0.0.1', 'localhost', '::1', '[::1]') -and -not $uri.UserInfo -and
      -not $uri.Query -and -not $uri.Fragment -and
      $uri.AbsolutePath -cmatch '^/devtools/(?:page|browser)/[A-Za-z0-9._-]{1,200}$')
  } catch {
    return $false
  }
}

function Test-DreamSkinCdpPageTarget {
  param([AllowNull()][object]$Target, [int]$Port)
  if ($null -eq $Target -or "$($Target.type)" -cne 'page' -or
    "$($Target.url)" -notlike 'app://*') {
    return $false
  }
  if ($Target.id -isnot [string]) { return $false }
  $targetId = "$($Target.id)"
  $webSocketUrl = "$($Target.webSocketDebuggerUrl)"
  if (-not (Test-DreamSkinBrowserId -Value $targetId) -or
    -not (Test-DreamSkinWebSocketUrl -Value $webSocketUrl -Port $Port)) {
    return $false
  }
  try {
    return ([Uri]$webSocketUrl).AbsolutePath -ceq "/devtools/page/$targetId"
  } catch {
    return $false
  }
}

function Get-DreamSkinCdpTargets {
  param([int]$Port)
  try {
    $targets = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/json/list" -TimeoutSec 2 `
      -MaximumRedirection 0 -ErrorAction Stop
    return @($targets | Where-Object { Test-DreamSkinCdpPageTarget -Target $_ -Port $Port })
  } catch {
    return @()
  }
}

function Test-DreamSkinBrowserId {
  param([string]$Value)
  return [bool]($Value -and $Value.Length -le 200 -and $Value -cmatch '^[A-Za-z0-9._-]+$')
}

function Get-DreamSkinCdpBrowserIdentity {
  param([int]$Port)
  try {
    $version = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/json/version" -TimeoutSec 2 `
      -MaximumRedirection 0 -ErrorAction Stop
    $webSocketUrl = "$($version.webSocketDebuggerUrl)"
    if (-not (Test-DreamSkinWebSocketUrl -Value $webSocketUrl -Port $Port)) { return $null }
    $uri = [Uri]$webSocketUrl
    $match = [regex]::Match($uri.AbsolutePath, '^/devtools/browser/(?<id>[A-Za-z0-9._-]{1,200})$')
    if (-not $match.Success -or $uri.Query -or $uri.Fragment) { return $null }
    $browserId = $match.Groups['id'].Value
    if (-not (Test-DreamSkinBrowserId -Value $browserId)) { return $null }
    return [pscustomobject]@{
      BrowserId = $browserId
      WebSocketDebuggerUrl = $webSocketUrl
      Browser = "$($version.Browser)"
    }
  } catch {
    return $null
  }
}

function Get-DreamSkinPortListeners {
  param([int]$Port)
  # Keep every ownership check live. The NetTCPIP provider can take close to a
  # second per call, even when verifying the same local endpoint twice.
  if (-not $script:DreamSkinListenerFallback) {
    try {
      if (-not ('DreamSkin.LocalOwner' -as [type])) {
        Add-Type -ErrorAction Stop -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
namespace DreamSkin {
  public sealed class LocalOwner {
    public string LocalAddress { get; private set; }
    public uint OwningProcess { get; private set; }
    [DllImport("iphlpapi.dll", ExactSpelling=true)]
    private static extern uint GetExtendedTcpTable([Out] byte[] buffer, ref int bytes,
      bool sorted, int family, int table, uint reserved);
    public static LocalOwner[] ForPort(int port) {
      var matches = new List<LocalOwner>();
      Read(matches, port, false);
      Read(matches, port, true);
      return matches.ToArray();
    }
    private static void Read(List<LocalOwner> matches, int port, bool v6) {
      // MIB_TCPROW_OWNER_PID / MIB_TCP6ROW_OWNER_PID. TCP ports are network order.
      int stride = v6 ? 56 : 24, family = v6 ? 23 : 2, size = 4096;
      for (int attempt=0; attempt<4 && size>=4 && size<=4194304; attempt++) {
        byte[] rows = new byte[size];
        uint result = GetExtendedTcpTable(rows, ref size, false, family, 3, 0);
        if (result == 122) continue; // Table grew between calls.
        if (result != 0 || size<4 || size>rows.Length) break;
        int count = BitConverter.ToInt32(rows, 0);
        if (count<0 || count>(size-4)/stride) break;
        for (int i=0; i<count; i++) {
          int start = 4 + i*stride, p = start + (v6 ? 20 : 8);
          if (rows[p]*256 + rows[p+1] != port) continue;
          byte[] address = new byte[v6 ? 16 : 4];
          Buffer.BlockCopy(rows, start + (v6 ? 0 : 4), address, 0, address.Length);
          IPAddress ip = v6 ? new IPAddress(address, BitConverter.ToUInt32(rows,start+16)) : new IPAddress(address);
          matches.Add(new LocalOwner { LocalAddress = ip.ToString(),
            OwningProcess = BitConverter.ToUInt32(rows,start+stride-4) });
        }
        return;
      }
      throw new InvalidOperationException("Local listener ownership unavailable.");
    }
  }
}
'@
      }
      return [DreamSkin.LocalOwner]::ForPort($Port)
    } catch {
      $script:DreamSkinListenerFallback = $true
    }
  }
  # A failed query must never be interpreted as an unused port.
  return @(Get-NetTCPConnection -State Listen -ErrorAction Stop | Where-Object { $_.LocalPort -eq $Port })
}

function Test-DreamSkinPortAvailable {
  param([int]$Port)
  return (Get-DreamSkinPortListeners -Port $Port).Count -eq 0
}

function Test-DreamSkinCodexPortOwner {
  param([int]$Port, [Parameter(Mandatory = $true)][object]$Codex)
  $listeners = Get-DreamSkinPortListeners -Port $Port
  if ($listeners.Count -eq 0) { return $false }
  foreach ($listener in $listeners) {
    if ($listener.LocalAddress -notin @('127.0.0.1', '::1')) { return $false }
    $process = Get-CimInstance Win32_Process -Filter "ProcessId = $([int]$listener.OwningProcess)" -ErrorAction SilentlyContinue
    $processPath = if ($process) { Get-DreamSkinProcessExecutablePath -ProcessInfo $process } else { $null }
    if (-not $processPath -or -not (Test-DreamSkinPathEqual -Left $processPath -Right $Codex.Executable)) {
      return $false
    }
  }
  return $true
}

function Get-DreamSkinVerifiedCdpIdentity {
  param([int]$Port, [Parameter(Mandatory = $true)][object]$Codex)
  if (-not (Test-DreamSkinCodexPortOwner -Port $Port -Codex $Codex)) { return $null }
  $browser = Get-DreamSkinCdpBrowserIdentity -Port $Port
  if ($null -eq $browser) { return $null }
  $targets = @(Get-DreamSkinCdpTargets -Port $Port)
  if ($targets.Count -eq 0) { return $null }
  if (-not (Test-DreamSkinCodexPortOwner -Port $Port -Codex $Codex)) { return $null }
  return [pscustomobject]@{
    BrowserId = $browser.BrowserId
    BrowserWebSocketDebuggerUrl = $browser.WebSocketDebuggerUrl
    Browser = $browser.Browser
    TargetCount = $targets.Count
  }
}

function Test-DreamSkinCodexCdpEndpoint {
  param([int]$Port, [Parameter(Mandatory = $true)][object]$Codex)
  return $null -ne (Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $Codex)
}

function Get-DreamSkinVerifiedCdpIdentityForAnyRegistered {
  # A Store auto-update replaces the "current" package directory while the
  # older version keeps running and owning the verified endpoint.  Accepting
  # any registered OpenAI.Codex install keeps the strict owner validation
  # (every candidate passed the same package identity checks) without
  # restarting a healthy skinned Codex just because the Store updated.
  param([int]$Port)
  foreach ($install in @(Get-DreamSkinRegisteredCodexInstalls)) {
    $identity = Get-DreamSkinVerifiedCdpIdentity -Port $Port -Codex $install
    if ($null -ne $identity) {
      return [pscustomobject]@{
        Identity = $identity
        Codex = $install
      }
    }
  }
  return $null
}

function Select-DreamSkinPort {
  param([int]$PreferredPort)
  for ($candidate = $PreferredPort; $candidate -le [Math]::Min(65535, $PreferredPort + 100); $candidate++) {
    if (Test-DreamSkinPortAvailable -Port $candidate) { return $candidate }
  }
  throw "No free loopback port was found between $PreferredPort and $([Math]::Min(65535, $PreferredPort + 100))."
}

function Wait-DreamSkinPortAvailable {
  param([int]$Port, [int]$TimeoutSeconds = 5)
  $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
  do {
    if (Test-DreamSkinPortAvailable -Port $Port) { return $true }
    Start-Sleep -Milliseconds 200
  } while ((Get-Date) -lt $deadline)
  return $false
}

function Read-DreamSkinState {
  param([Parameter(Mandatory = $true)][string]$Path)
  if (-not (Test-Path -LiteralPath $Path)) { return $null }
  try {
    # The watcher compares the exact persisted UTC strings, including all
    # seven fractional digits. Never round an identity through a locale.
    $json = Read-DreamSkinUtf8File -Path $Path
    if ($PSVersionTable.PSVersion -ge [version]'7.5') {
      $state = ConvertFrom-Json -InputObject $json -DateKind String -ErrorAction Stop
    } else {
      $state = ConvertFrom-Json -InputObject $json -ErrorAction Stop
    }
    if ($null -eq $state -or $state -is [string] -or $state -is [array]) { throw 'State root must be an object.' }
    $properties = @($state.PSObject.Properties.Name)
    if ($properties -contains 'platform' -and "$($state.platform)" -ine 'windows') {
      throw 'State platform is not Windows.'
    }
    $schemaVersion = 1
    if ($properties -contains 'schemaVersion') {
      $schemaVersion = 0
      if (-not [int]::TryParse("$($state.schemaVersion)", [ref]$schemaVersion) -or
        $schemaVersion -lt 1 -or $schemaVersion -gt 3) {
        throw 'State schema is not supported.'
      }
    }
    if ($schemaVersion -ge 3) {
      foreach ($required in @(
        'platform', 'port', 'injectorPid', 'injectorStartedAt', 'injectorPath', 'nodePath',
        'codexExe', 'codexPackageRoot', 'codexPackageFullName', 'codexPackageFamilyName', 'browserId'
      )) {
        if ($properties -notcontains $required -or -not $state.$required) {
          throw "State schema 3 is missing required field: $required"
        }
      }
    }
    if ($properties -contains 'port') {
      $statePort = 0
      if (-not [int]::TryParse("$($state.port)", [ref]$statePort)) { throw 'State port is invalid.' }
      Assert-DreamSkinPort -Port $statePort
    }
    if ($properties -contains 'injectorPid' -and $null -ne $state.injectorPid) {
      $statePid = 0
      if (-not [int]::TryParse("$($state.injectorPid)", [ref]$statePid) -or $statePid -le 0) {
        throw 'State injector PID is invalid.'
      }
    }
    if ($properties -contains 'browserId' -and $state.browserId -and
      -not (Test-DreamSkinBrowserId -Value "$($state.browserId)")) {
      throw 'State browser ID is invalid.'
    }
    return $state
  } catch {
    throw "Dream Skin state is unreadable; it was preserved for inspection: $Path"
  }
}

function Write-DreamSkinState {
  param([Parameter(Mandatory = $true)][string]$Path, [Parameter(Mandatory = $true)][object]$State)
  $json = $State | ConvertTo-Json -Depth 6
  Write-DreamSkinUtf8FileAtomically -Path $Path -Content ($json + "`r`n")
}

function Archive-DreamSkinStateFile {
  param([Parameter(Mandatory = $true)][string]$Path)
  if (-not (Test-Path -LiteralPath $Path)) { return $null }
  $directory = [System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($Path))
  $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss-fff')
  $archivePath = Join-Path $directory "state.stale-$stamp-$([guid]::NewGuid().ToString('N')).json"
  Move-Item -LiteralPath $Path -Destination $archivePath -ErrorAction Stop
  return $archivePath
}

function Get-DreamSkinProcessStartedAt {
  param([int]$ProcessId)
  try {
    return (Get-Process -Id $ProcessId -ErrorAction Stop).StartTime.ToUniversalTime().ToString('o')
  } catch {
    return $null
  }
}

# Best-effort: drop the inheritable flag from this process's standard handles
# so a later Start-Process can never pass them down a spawn chain. Windows
# PowerShell 5.1 launches every UseShellExecute=$false child with
# bInheritHandles=TRUE, and any child created through its -RedirectStandard*
# machinery also receives the raw std handles via STARTF_USESTDHANDLES (the
# duplicates are marked inheritable), so a long-lived grandchild would keep
# this script's stdout/stderr pipe open forever and leave callers that read
# our output to EOF (bash "| tail", PowerShellRunner ReadToEndAsync) hanging.
function Clear-DreamSkinStandardHandleInheritance {
  if (-not ('DreamSkin.NativeHandles' -as [type])) {
    Add-Type -Namespace DreamSkin -Name NativeHandles -MemberDefinition @'
[DllImport("kernel32.dll", SetLastError = true)]
public static extern IntPtr GetStdHandle(int nStdHandle);
[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool SetHandleInformation(IntPtr hObject, int dwMask, int dwFlags);
'@
  }
  foreach ($stdHandle in @(-10, -11, -12)) {
    try {
      $handle = [DreamSkin.NativeHandles]::GetStdHandle($stdHandle)
      if ($handle -ne [IntPtr]::Zero -and $handle -ne [IntPtr](-1)) {
        [void][DreamSkin.NativeHandles]::SetHandleInformation($handle, 1, 0)
      }
    } catch {
      # Handle hygiene is an optimization; startup must not depend on it.
    }
  }
}

# Starts a long-lived daemon (the injector watcher) without leaking this
# script's stdout/stderr/stdin handles into it. A plain Start-Process with
# -RedirectStandardOutput/-RedirectStandardError cannot do that: the redirect
# machinery injects the caller's raw std handles into the spawn chain, so the
# daemon pins our output pipe and every pipe reader blocks until the daemon
# dies. Instead, a short-lived bootstrap node process -- started WITHOUT any
# redirection, which is empirically handle-clean -- spawns the daemon itself
# with detached:true and explicit file stdio, reports the daemon PID through
# a result file, and exits. Returns the daemon's Process object (liveness
# checks via HasExited keep working exactly like a Start-Process -PassThru
# result).
function Start-DreamSkinDetachedNodeDaemon {
  param(
    [Parameter(Mandatory = $true)][string]$NodePath,
    [Parameter(Mandatory = $true)][AllowEmptyCollection()][string[]]$ArgumentList,
    [Parameter(Mandatory = $true)][string]$StdoutPath,
    [Parameter(Mandatory = $true)][string]$StderrPath,
    [ValidateRange(1000, 60000)][int]$BootstrapTimeoutMilliseconds = 15000
  )
  Clear-DreamSkinStandardHandleInheritance

  $infoPath = "$StdoutPath.bootstrap-result.json"
  Remove-Item -LiteralPath $infoPath -Force -ErrorAction SilentlyContinue
  $spawnSpec = @{
    file = $NodePath
    arguments = @($ArgumentList)
    stdout = $StdoutPath
    stderr = $StderrPath
  } | ConvertTo-Json -Compress -Depth 3

  # No double quotes anywhere in the bootstrap source so it survives both the
  # argument-line quoting and node's own argv parsing intact.
  $bootstrapScript = 'const fs=require(''fs''),cp=require(''child_process'');const result={pid:0,error:null};try{const spec=JSON.parse(process.env.DREAMSKIN_DAEMON_SPAWN);const out=fs.openSync(spec.stdout,''w''),err=fs.openSync(spec.stderr,''w'');const child=cp.spawn(spec.file,spec.arguments,{stdio:[''ignore'',out,err],detached:true,windowsHide:true});child.unref();result.pid=child.pid;}catch(error){result.error=String(error&&error.stack||error);}try{fs.writeFileSync(process.env.DREAMSKIN_DAEMON_INFO,JSON.stringify(result));}catch(error){}process.exit(result.error?1:0);'
  $quotedBootstrapScript = '"' + ($bootstrapScript -replace '(\\+)$', '$1$1') + '"'

  $env:DREAMSKIN_DAEMON_SPAWN = $spawnSpec
  $env:DREAMSKIN_DAEMON_INFO = $infoPath
  $bootstrap = $null
  try {
    $bootstrap = Start-Process -FilePath $NodePath `
      -ArgumentList @('-e', $quotedBootstrapScript) -WindowStyle Hidden -PassThru
    if (-not $bootstrap.WaitForExit($BootstrapTimeoutMilliseconds)) {
      try { Stop-Process -InputObject $bootstrap -Force -ErrorAction SilentlyContinue } catch {}
      throw 'The Dream Skin daemon bootstrap did not exit in time; the daemon was not started.'
    }
  } finally {
    Remove-Item Env:DREAMSKIN_DAEMON_SPAWN -ErrorAction SilentlyContinue
    Remove-Item Env:DREAMSKIN_DAEMON_INFO -ErrorAction SilentlyContinue
  }
  if ($bootstrap.ExitCode -ne 0) {
    throw "The Dream Skin daemon bootstrap failed (exit $($bootstrap.ExitCode)); the daemon was not started."
  }

  $daemonResult = $null
  try {
    $daemonResult = Get-Content -LiteralPath $infoPath -Raw -ErrorAction Stop | ConvertFrom-Json
  } catch {
    throw 'The Dream Skin daemon bootstrap did not report a daemon identity.'
  }
  if ($daemonResult.error) {
    throw "The Dream Skin daemon could not be spawned: $($daemonResult.error)"
  }
  if (-not $daemonResult.pid -or [int]$daemonResult.pid -le 0) {
    throw 'The Dream Skin daemon bootstrap reported an invalid daemon PID.'
  }

  $daemon = $null
  $deadline = (Get-Date).AddSeconds(5)
  while ($null -eq $daemon -and (Get-Date) -lt $deadline) {
    $daemon = Get-Process -Id ([int]$daemonResult.pid) -ErrorAction SilentlyContinue
    if ($null -eq $daemon) { Start-Sleep -Milliseconds 200 }
  }
  if ($null -eq $daemon) {
    throw "The Dream Skin daemon exited immediately after being spawned (pid $($daemonResult.pid)). See $StderrPath"
  }
  return $daemon
}

function Stop-DreamSkinRecordedInjector {
  param([AllowNull()][object]$State)
  if ($null -eq $State -or -not $State.injectorPid) { return $true }
  $processId = [int]$State.injectorPid
  $processHandle = Get-Process -Id $processId -ErrorAction SilentlyContinue
  if (-not $processHandle) { return $true }
  $process = Get-CimInstance Win32_Process -Filter "ProcessId = $processId" -ErrorAction SilentlyContinue
  if (-not $process) {
    if ($processHandle.HasExited) { return $true }
    throw "The recorded injector PID $processId is running, but its identity cannot be inspected. State was preserved."
  }

  $expectedInjector = if ($State.injectorPath) {
    "$($State.injectorPath)"
  } elseif ($State.skillRoot) {
    Join-Path "$($State.skillRoot)" 'scripts\injector.mjs'
  } else {
    $null
  }
  $processPath = Get-DreamSkinProcessExecutablePath -ProcessInfo $process
  $commandLine = "$($process.CommandLine)"
  if (-not $processPath -or -not $commandLine) {
    throw "The recorded injector PID $processId is running, but its identity cannot be inspected. State was preserved."
  }
  $isNodeExecutable = [System.IO.Path]::GetFileName("$processPath") -ieq 'node.exe'
  $nodeMatches = -not $State.nodePath -or
    (Test-DreamSkinPathEqual -Left $processPath -Right "$($State.nodePath)")
  $injectorMatches = [bool]($expectedInjector -and
    (Test-DreamSkinCommandLineToken -CommandLine $commandLine -Token $expectedInjector) -and
    (Test-DreamSkinCommandLineToken -CommandLine $commandLine -Token '--watch'))
  if ($State.port) {
    $portPattern = '(?i)(?:^|\s)--port(?:=|\s+)' + [regex]::Escape("$($State.port)") + '(?=$|\s)'
    $injectorMatches = $injectorMatches -and [regex]::IsMatch($commandLine, $portPattern)
  } else {
    $injectorMatches = $false
  }
  if ($State.browserId) {
    $browserPattern = '(?:^|\s)(?i:--browser-id)(?:=|\s+)' + [regex]::Escape("$($State.browserId)") + '(?=$|\s)'
    $injectorMatches = $injectorMatches -and [regex]::IsMatch($commandLine, $browserPattern)
  }
  try {
    $startedAt = $processHandle.StartTime.ToUniversalTime().ToString('o')
  } catch {
    if ($processHandle.HasExited) { return $true }
    throw "The recorded injector PID $processId is running, but its start time cannot be inspected. State was preserved."
  }
  $startMatches = -not $State.injectorStartedAt -or $startedAt -eq "$($State.injectorStartedAt)"
  $identityMatches = [bool]($isNodeExecutable -and $nodeMatches -and $injectorMatches -and $startMatches)

  if (-not $identityMatches) {
    throw "The recorded injector PID $processId is running, but its visible identity does not match the saved Dream Skin process. State was preserved."
  }

  Stop-Process -InputObject $processHandle -Force -ErrorAction Stop
  [void]$processHandle.WaitForExit(15000)
  if (-not $processHandle.HasExited) {
    throw "The recorded Dream Skin injector did not stop: PID $processId"
  }
  return $true
}

function Get-DreamSkinCodexProcesses {
  param([Parameter(Mandatory = $true)][object]$Codex)
  return @(Get-CimInstance Win32_Process -Filter "Name = 'ChatGPT.exe'" -ErrorAction SilentlyContinue |
    Where-Object {
      $processPath = Get-DreamSkinProcessExecutablePath -ProcessInfo $_
      Test-DreamSkinPathEqual -Left $processPath -Right $Codex.Executable
    })
}

function Initialize-DreamSkinWindowValidationNative {
  if (-not ('DreamSkin.WindowOwner' -as [type])) {
    Add-Type -Namespace DreamSkin -Name WindowOwner -MemberDefinition @'
[DllImport("user32.dll", SetLastError = true)]
public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
[DllImport("kernel32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
public static extern bool CheckRemoteDebuggerPresent(IntPtr process, [MarshalAs(UnmanagedType.Bool)] out bool debuggerPresent);
'@
  }
}

function Test-DreamSkinOwnedMainWindow {
  param([int]$ProcessId, [IntPtr]$Handle)
  if ($ProcessId -le 0 -or $Handle -eq [IntPtr]::Zero) { return $false }
  Initialize-DreamSkinWindowValidationNative
  $owner = [uint32]0
  return [DreamSkin.WindowOwner]::GetWindowThreadProcessId($Handle, [ref]$owner) -ne 0 -and
    $owner -eq [uint32]$ProcessId
}

function Test-DreamSkinExternalDebugger {
  param([Parameter(Mandatory = $true)][object]$Process)
  Initialize-DreamSkinWindowValidationNative
  $present = $false
  if (![DreamSkin.WindowOwner]::CheckRemoteDebuggerPresent($Process.Handle, [ref]$present)) {
    throw 'The Codex debugger status could not be verified.'
  }
  return $present
}

function Get-DreamSkinReplacementProcesses {
  param([Parameter(Mandatory = $true)][AllowEmptyCollection()][object[]]$Registered)
  $entries = @(Get-CimInstance Win32_Process -Filter "Name = 'ChatGPT.exe'" -ErrorAction Stop)
  $matched = @()
  foreach ($entry in $entries) {
    $path = Get-DreamSkinProcessExecutablePath -ProcessInfo $entry
    if (!$path) { throw 'A running ChatGPT process could not be identified.' }
    if (@($Registered | Where-Object { Test-DreamSkinPathEqual -Left $path -Right $_.Executable }).Count) {
      $matched += $entry
    }
  }
  return $matched
}

# A failed launch can leave an intact Studio window on screen before the
# watcher and state.json have been committed. Never treat an arbitrary CDP
# listener, a URL containing debug flags, or another profile as that window.
function Test-DreamSkinReconnectCommand {
  param([string]$Command, [string]$Executable, [int]$Port, [string]$Profile)
  if (!$Command -or !$Executable -or !$Profile -or $Command.Length -gt 32768) { return $false }
  $expected = ConvertTo-DreamSkinArgumentLine @(
    $Executable, '--remote-debugging-address=127.0.0.1', "--remote-debugging-port=$Port", "--user-data-dir=$Profile")
  return $Command.TrimEnd() -imatch ('\A' + [regex]::Escape($expected) +
    '(?: codex://threads/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})?\z')
}

function Test-DreamSkinStudioLaunchCommand {
  param([string]$Command, [object]$Codex, [int]$Port, [string]$Profile)
  if (Test-DreamSkinReconnectCommand $Command $Codex.Executable $Port $Profile) { return $true }
  if (!$Command -or $Command.Length -gt 32768) { return $false }
  # CreateProcess can quote the verified package execution alias even without
  # spaces. Normalize argv[0] alone, leaving every argument and quote intact.
  $aliasPath = Get-DreamSkinVerifiedExecutionAlias -Codex $Codex
  if (!$aliasPath) { return $false }
  $prefix = '"' + $aliasPath + '" '
  if ($aliasPath -notmatch '\s' -and $Command.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
    $Command = $aliasPath + ' ' + $Command.Substring($prefix.Length)
  }
  return Test-DreamSkinReconnectCommand $Command $aliasPath $Port $Profile
}

function Test-DreamSkinSuccessorPackage {
  param([object]$State, [object]$Codex)
  # The Store replaces the version component of both the full name and
  # installation directory. No other change of identity is accepted.
  if (!$State -or !$Codex.RegisteredPackageVerified -or $Codex.SignatureKind -cne 'Store' -or
      $Codex.PackageFamilyName -cne 'OpenAI.Codex_2p2nqsd0c76g0' -or
      $State.codexPackageFamilyName -cne $Codex.PackageFamilyName -or
      !(Get-DreamSkinCodexStatePathCandidate $State)) { return $false }
  $update = Get-DreamSkinInstalledCodexUpdate -State $State -Installs @($Codex)
  if (!$update.available -or $update.runningVersion -cne "$($State.codexVersion)" -or
      $update.installedVersion -cne "$($Codex.Version)" -or
      $Codex.PackageFullName -cnotmatch '^OpenAI\.Codex_\d+\.\d+\.\d+\.\d+_(x64|arm64)__2p2nqsd0c76g0$') { return $false }
  $previous = $Codex.PackageFullName.Replace("_$($update.installedVersion)_", "_$($update.runningVersion)_")
  if ($previous -ceq $Codex.PackageFullName -or $previous -cne $State.codexPackageFullName -or
      [IO.Path]::GetFileName($Codex.PackageRoot) -cne $Codex.PackageFullName) { return $false }
  return Test-DreamSkinPathEqual $State.codexPackageRoot (Join-Path (Split-Path $Codex.PackageRoot -Parent) $previous)
}

# A hint for selecting the non-destructive branch only. The operation lock,
# current Store identity, exact command and endpoint are checked at reconnect.
function Get-DreamSkinPrivateWindowHint {
  param([object]$State, [object]$Codex, [string]$Root)
  if (!$State.port -or !$State.browserId -or !$Codex.RegisteredPackageVerified -or
      !(Test-DreamSkinPathEqual (Join-Path $Root 'cdp-profile') $State.profilePath)) { return }
  $listeners = @(Get-DreamSkinPortListeners -Port $State.port)
  if ($listeners.Count -ne 1 -or $listeners[0].LocalAddress -cne '127.0.0.1') { return }
  $client = Get-Process -Id $listeners[0].OwningProcess -ErrorAction SilentlyContinue
  if (!$client) { return }
  try {
    if ($client.HasExited -or $client.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
        !(Test-DreamSkinPathEqual $client.Path $Codex.Executable) -or
        $client.MainWindowHandle -eq [IntPtr]::Zero) { return }
    return [pscustomobject]@{ Id = $client.Id; StartedTicks = $client.StartTime.ToUniversalTime().Ticks; Window = $client.MainWindowHandle }
  } finally { $client.Dispose() }
}

function Get-DreamSkinReconnectIdentity {
  param([object]$Codex, [object]$PreviousState, [string]$StateRoot,
        [int]$ProcessId, [long]$StartedTicks, [long]$ExpectedWindow = 0)
  $profile = Join-Path $StateRoot 'cdp-profile'
  $upgraded = $PreviousState.codexPackageFullName -cne $Codex.PackageFullName
  $oldStart = [DateTimeOffset]::MinValue
  if (!$PreviousState -or !$Codex -or !$Codex.RegisteredPackageVerified -or
      !$PreviousState.managedCodexPid -or !$PreviousState.managedCodexStartedAt -or
      !$PreviousState.browserId -or ($upgraded -and (!(Test-DreamSkinSuccessorPackage $PreviousState $Codex) -or
        ![DateTimeOffset]::TryParse("$($PreviousState.managedCodexStartedAt)", [ref]$oldStart) -or
        $StartedTicks -le $oldStart.UtcTicks)) -or
      !(Test-DreamSkinPathEqual $profile $PreviousState.profilePath) -or
      (Get-DreamSkinProcessStartedAt $PreviousState.managedCodexPid) -ceq $PreviousState.managedCodexStartedAt -or
      ($PreviousState.injectorStartedAt -and
        (Get-DreamSkinProcessStartedAt $PreviousState.injectorPid) -ceq $PreviousState.injectorStartedAt)) {
    throw 'Studio reconnect requires an inactive recorded session and its registered package and profile.'
  }
  Assert-DreamSkinNoReparseComponents -Path $profile
  Assert-DreamSkinCodexDirectLaunchTarget -Codex $Codex
  $port = [int]$PreviousState.port
  Assert-DreamSkinPort -Port $port
  $target = Get-Process -Id $ProcessId -ErrorAction Stop
  try {
    $null = $target.Handle
    $created = $target.StartTime.ToUniversalTime()
    $window = $target.MainWindowHandle
    if ($target.HasExited -or $created.Ticks -ne $StartedTicks -or ($ExpectedWindow -and $window -ne $ExpectedWindow) -or
        $target.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
        !(Test-DreamSkinPathEqual $target.Path $Codex.Executable) -or
        !(Test-DreamSkinOwnedMainWindow $ProcessId $window) -or (Test-DreamSkinExternalDebugger $target)) {
      throw 'The requested Studio window could not be verified.'
    }
    $entry = Get-CimInstance Win32_Process -Filter "ProcessId = $ProcessId" -ErrorAction Stop
    if (!$entry -or !$entry.CreationDate -or $entry.ProcessId -ne $ProcessId -or
        $entry.SessionId -ne $target.SessionId -or
        [Math]::Abs(($created - $entry.CreationDate.ToUniversalTime()).TotalMilliseconds) -ge 1 -or
        !(Test-DreamSkinPathEqual $entry.ExecutablePath $Codex.Executable) -or
        !(Test-DreamSkinStudioLaunchCommand $entry.CommandLine $Codex $port $profile)) {
      throw 'The window was not started with the exact Studio profile and loopback arguments.'
    }
    # During a Store relaunch the native window can precede its app:// page.
    # Only wait for a missing page, checking owner and window on every retry.
    $identity = $null
    $pageDeadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
      $listeners = @(Get-DreamSkinPortListeners -Port $port)
      if ($listeners.Count -ne 1 -or $listeners[0].OwningProcess -ne $ProcessId -or
          $listeners[0].LocalAddress -cne '127.0.0.1' -or $target.HasExited) {
        throw 'The Studio loopback listener changed.'
      }
      if ($null -ne $identity) { break }
      $identity = Get-DreamSkinVerifiedCdpIdentity -Port $port -Codex $Codex
      if (!$identity) {
        if (!$upgraded -or [DateTime]::UtcNow -ge $pageDeadline) { break }
        Start-Sleep -Milliseconds 350
        $target.Refresh()
        if ($target.MainWindowHandle -ne $window) { throw 'The Studio window changed during startup.' }
      }
    } while ($true)
    $target.Refresh()
    if (!$identity -or !$identity.BrowserId -or $identity.TargetCount -lt 1 -or $target.HasExited -or
        ($upgraded -and $identity.BrowserId -ceq $PreviousState.browserId) -or
        $target.MainWindowHandle -ne $window -or !(Test-DreamSkinOwnedMainWindow $ProcessId $window)) {
      throw 'The Studio browser did not retain the verified window and page.'
    }
    return $identity
  } finally { $target.Dispose() }
}

function Get-DreamSkinAuthorizedReplacement {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][long]$StartedTicks,
    [AllowNull()][object]$PreviousState
  )
  if ($ProcessId -le 0 -or $StartedTicks -le 0) { throw 'Invalid authorized Codex identity.' }
  Assert-DreamSkinCodexDirectLaunchTarget -Codex $Codex
  $registered = @(Get-DreamSkinRegisteredCodexInstalls)
  $matchingInstall = @($registered | Where-Object {
    $_.PackageFullName -ceq $Codex.PackageFullName -and
      (Test-DreamSkinPathEqual -Left $_.Executable -Right $Codex.Executable)
  })
  if ($matchingInstall.Count -ne 1) { throw 'The authorized Codex installation is no longer uniquely registered.' }
  if ($PreviousState -and [int]$PreviousState.managedCodexPid -eq $ProcessId) {
    throw 'A previously managed Codex process cannot be replaced by this operation.'
  }
  $all = @(Get-DreamSkinReplacementProcesses -Registered $registered)
  $all = @($all | Sort-Object ProcessId -Unique)
  if ($all.Count -eq 0) { throw 'The authorized Codex process is no longer running.' }
  foreach ($entry in $all) {
    $commandLine = "$($entry.CommandLine)"
    if (!$commandLine -or $commandLine.Length -gt 32768) { throw 'A Codex command line could not be verified.' }
    try { $decoded = [Uri]::UnescapeDataString($commandLine) } catch { throw 'A Codex command line could not be verified.' }
    if ($decoded -match '(?i)--(?:remote-debugging(?:-port|-pipe|-address)?|inspect(?:-brk|-port)?)(?:[=\s"]|$)' -or
        ($decoded -notmatch '(?i)(?:^|[\s"])--type(?:=|\s)' -and
          $decoded -match '(?i)--user-data-dir(?:[=\s"]|$)')) {
      throw 'A debugging or separate-profile Codex process is active.'
    }
  }
  $main = @($all | Where-Object { "$($_.CommandLine)" -notmatch '(?i)(?:^|[\s"])--type(?:=|\s)' })
  if ($main.Count -ne 1 -or [int]$main[0].ProcessId -ne $ProcessId) {
    throw 'The authorized Codex process is not the only main instance.'
  }
  # A listening socket could be a separately enabled debugger. If ownership
  # cannot be inspected, fail closed rather than assume it is an ordinary app.
  $ids = @{}; foreach ($entry in $all) { $ids[[int]$entry.ProcessId] = $true }
  $listeners = @(Get-NetTCPConnection -State Listen -ErrorAction Stop)
  if (@($listeners | Where-Object { $ids.ContainsKey([int]$_.OwningProcess) }).Count) {
    throw 'A Codex process has an active listening endpoint.'
  }
  $target = Get-Process -Id $ProcessId -ErrorAction Stop
  try {
    $created = $target.StartTime.ToUniversalTime()
    if ($target.HasExited -or $created.Ticks -ne $StartedTicks -or
        !$main[0].CreationDate -or
        [Math]::Abs(($created - $main[0].CreationDate.ToUniversalTime()).TotalMilliseconds) -ge 1 -or
        $target.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
        !(Test-DreamSkinPathEqual -Left $target.Path -Right $Codex.Executable) -or (Test-DreamSkinExternalDebugger -Process $target) -or
        !(Test-DreamSkinOwnedMainWindow -ProcessId $ProcessId -Handle $target.MainWindowHandle)) {
      throw 'The authorized Codex window identity changed.'
    }
    return $target
  } catch {
    $target.Dispose()
    throw
  }
}

# A private launch is not authorization to attach to a running browser. Allow
# ordinary Store clients to stay alive, including clients hidden in the tray.
function Test-DreamSkinPlainClients {
  param([object[]]$Processes, [string]$Executable)
  $mains = 0
  foreach ($entry in $Processes) {
    $line = "$($entry.CommandLine)"
    if (!$line -or $line.Length -gt 32768 -or !(Test-DreamSkinPathEqual -Left $entry.ExecutablePath -Right $Executable)) { return $false }
    if ($line -match '(?i)(?:^|[\s"])--type(?:=|\s)') { continue }
    try { $decoded = [Uri]::UnescapeDataString($line).Replace('"', '') } catch { return $false }
    if ($decoded -match '(?i)--(?:remote-debugging(?:-port|-pipe|-address)?|inspect(?:-brk|-port)?|user-data-dir)(?:[=\s]|$)') { return $false }
    $mains++
  }
  return ($mains -gt 0)
}

# File > Quit is scoped to the explicitly authorized original client.
# Updating and notification routing never inherit permission to quit.
function Complete-DreamSkinWindowSwitch {
  param([object]$Codex, [int]$ProcessId, [long]$StartedTicks, [IntPtr]$Window,
    [int]$ManagedId, [string]$ManagedStartedAt, [switch]$QuitOriginal)
  if (!$Window -or $ProcessId -le 0 -or $ManagedId -le 0 -or $ProcessId -eq $ManagedId -or !$ManagedStartedAt) { return $false }
  $old = $null
  $new = $null
  try {
    $new = Get-Process -Id $ManagedId -ErrorAction Stop
    $old = Get-Process -Id $ProcessId -ErrorAction Stop
    $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
    if ($new.StartTime.ToUniversalTime().ToString('o') -cne $ManagedStartedAt -or
        $old.StartTime.ToUniversalTime().Ticks -ne $StartedTicks -or
        $old.SessionId -ne $session -or $new.SessionId -ne $session -or
        !(Test-DreamSkinPathEqual -Left $new.Path -Right $Codex.Executable) -or
        !(Test-DreamSkinPathEqual -Left $old.Path -Right $Codex.Executable) -or
        $old.MainWindowHandle -ne $Window -or (Test-DreamSkinExternalDebugger $old) -or
        !(Test-DreamSkinOwnedMainWindow $ProcessId $Window) -or
        !(Test-DreamSkinOwnedMainWindow $ManagedId $new.MainWindowHandle) -or
        $old.HasExited -or $new.HasExited) { return $false }
    if ($QuitOriginal) {
      # Closing a window can leave both the tray icon and the session lock alive.
      $quit = Get-DreamSkinNormalQuitCommand -Target $old
      if (!$quit -or $quit.Cancelled) { return $false }
      try {
        $old.Refresh()
        $new.Refresh()
        if ($quit.Window -ne $Window -or $old.HasExited -or $new.HasExited -or
            $old.MainWindowHandle -ne $Window -or $old.StartTime.ToUniversalTime().Ticks -ne $StartedTicks -or
            $new.StartTime.ToUniversalTime().ToString('o') -cne $ManagedStartedAt -or
            (Test-DreamSkinExternalDebugger $old) -or
            !(Test-DreamSkinOwnedMainWindow $ProcessId $Window) -or
            !(Test-DreamSkinOwnedMainWindow $ManagedId $new.MainWindowHandle)) { return $false }
        # Invoke once, even if the accessibility provider disconnects while exiting.
        try { $quit.Command.Invoke() } catch { Write-Verbose 'Checking whether the original client exited.' }
        return ($old.WaitForExit(12000) -and $old.HasExited -and !$new.HasExited)
      } finally { if (!$old.HasExited) { try { $quit.Menu.Collapse() } catch {} } }
    }
    return [CodexDreamSkin.TaskbarWindow]::ReturnToOriginal([uint32]$ManagedId, [uint32]$ProcessId, $Window)
  } catch { return $false }
  finally {
    if ($old) { $old.Dispose() }
    if ($new) { $new.Dispose() }
  }
}

function Test-DreamSkinQuitMenuItem {
  param([string]$Name, [string]$Accelerator)
  # Match the app's Quit command, never Close Window, Close Tab or a
  # similarly named user document. Do not dispatch global keyboard input.
  $caption = ($Name -replace '\s+', ' ').Trim()
  return $caption -match '^(?:退出|Quit|Exit) (?:ChatGPT|Codex) Ctrl\+Q$' -or
    ($caption -match '^(?:退出|Quit|Exit) (?:ChatGPT|Codex)$' -and $Accelerator -eq 'Ctrl+Q')
}

function Get-DreamSkinNormalQuitCommand {
  param([Parameter(Mandatory = $true)][object]$Target)
  # CloseMainWindow may only hide the last window. Prefer the app's own
  # File > Quit when its accessibility tree exposes the exact command.
  # Only a previously authorized, visible Store window can get here.
  $menu = $null
  $found = $false
  try {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes -ErrorAction Stop
    $element = [System.Windows.Automation.AutomationElement]
    $control = [System.Windows.Automation.ControlType]
    $scope = [System.Windows.Automation.TreeScope]
    $root = $element::FromHandle($Target.MainWindowHandle)
    if (!$root -or $root.Current.ProcessId -ne $Target.Id -or !$root.Current.IsEnabled -or $root.Current.IsOffscreen) { return }
    $barCondition = [System.Windows.Automation.PropertyCondition]::new($element::ControlTypeProperty, $control::MenuBar)
    $itemCondition = [System.Windows.Automation.PropertyCondition]::new($element::ControlTypeProperty, $control::MenuItem)
    $popupCondition = [System.Windows.Automation.PropertyCondition]::new($element::ControlTypeProperty, $control::Menu)
    $bars = $root.FindAll($scope::Descendants, $barCondition)
    if ($bars.Count -ne 1 -or $bars[0].Current.ProcessId -ne $Target.Id -or
        $bars[0].Current.BoundingRectangle.Top -gt $root.Current.BoundingRectangle.Top + 160) { return }
    $file = @($bars[0].FindAll($scope::Children, $itemCondition) | Where-Object {
      $_.Current.ProcessId -eq $Target.Id -and $_.Current.IsEnabled -and !$_.Current.IsOffscreen -and
        $_.Current.Name -in @('文件', 'File')
    })
    if ($file.Count -ne 1 -or $root.FindAll($scope::Descendants, $popupCondition).Count -ne 0) { return }
    $menu = $file[0].GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($menu.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) { $menu = $null; return }
    $menu.Expand()
    for ($i = 0; $i -lt 10; $i++) {
      Start-Sleep -Milliseconds 100
      $popups = $root.FindAll($scope::Descendants, $popupCondition)
      if ($popups.Count -eq 0) {
        if ($menu.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
          return [pscustomobject]@{ Cancelled = $true }
        }
        continue
      }
      if ($popups.Count -ne 1 -or $popups[0].Current.ProcessId -ne $Target.Id -or
          $menu.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { return }
      $commands = @($popups[0].FindAll($scope::Children, $itemCondition) | Where-Object {
        $_.Current.ProcessId -eq $Target.Id -and $_.Current.IsEnabled -and !$_.Current.IsOffscreen -and
          (Test-DreamSkinQuitMenuItem -Name $_.Current.Name -Accelerator $_.Current.AcceleratorKey)
      })
      if ($commands.Count -eq 0) { continue }
      if ($commands.Count -ne 1) { return }
      $action = $commands[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
      if (!$action) { return }
      $found = $true
      return [pscustomobject]@{ Cancelled = $false; Command = $action; Menu = $menu; Window = $Target.MainWindowHandle }
    }
  } catch {
    # Accessibility is optional. No quit has been requested at this point.
    return
  } finally {
    if ($menu -and !$found) { try { $menu.Collapse() } catch {} }
  }
}

function Request-DreamSkinAuthorizedReplacement {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [Parameter(Mandatory = $true)][int]$ProcessId,
    [Parameter(Mandatory = $true)][long]$StartedTicks,
    [AllowNull()][object]$PreviousState
  )
  $target = Get-DreamSkinAuthorizedReplacement -Codex $Codex -ProcessId $ProcessId -StartedTicks $StartedTicks -PreviousState $PreviousState
  try {
    $target.Refresh()
    if ($target.HasExited -or $target.StartTime.ToUniversalTime().Ticks -ne $StartedTicks -or (Test-DreamSkinExternalDebugger -Process $target) -or
        !(Test-DreamSkinOwnedMainWindow -ProcessId $ProcessId -Handle $target.MainWindowHandle)) {
      throw 'The authorized Codex window identity changed.'
    }
    $window = $target.MainWindowHandle
    $quit = Get-DreamSkinNormalQuitCommand -Target $target
    if ($quit -and $quit.Cancelled) { throw 'The Quit menu was dismissed. Codex was left open.' }
    $target.Refresh()
    if ($target.HasExited -or $target.StartTime.ToUniversalTime().Ticks -ne $StartedTicks -or
        $target.MainWindowHandle -ne $window -or (Test-DreamSkinExternalDebugger -Process $target) -or
        !(Test-DreamSkinOwnedMainWindow -ProcessId $ProcessId -Handle $window)) {
      if ($quit) { try { $quit.Menu.Collapse() } catch {} }
      throw 'The authorized Codex window changed while selecting the quit command.'
    }
    if ($quit) {
      # Invoke exactly once. Do not follow with WM_CLOSE if the app declines
      # or the accessibility provider disconnects during shutdown.
      if ($quit.Window -ne $window) { throw 'Unexpected quit command window.' }
      try { $quit.Command.Invoke() } catch {
        if (!$target.WaitForExit(1000)) { throw 'Codex did not accept the normal Quit command.' }
      }
    } elseif (!$target.CloseMainWindow()) { throw 'Codex did not accept the normal close request.' }
    if (!$target.WaitForExit(15000) -or !$target.HasExited) {
      throw 'Codex did not exit. It may have been minimized to the tray or the close was cancelled.'
    }
  } finally { $target.Dispose() }
  # No forcing or second close request. Descendant shutdown may take a moment.
  $deadline = [DateTime]::UtcNow.AddSeconds(5)
  do {
    $remaining = @(Get-DreamSkinReplacementProcesses -Registered @(Get-DreamSkinRegisteredCodexInstalls))
    if ($remaining.Count -eq 0) { return }
    if ([DateTime]::UtcNow -ge $deadline) { break }
    Start-Sleep -Milliseconds 200
  } while ($true)
  throw 'Codex did not completely exit. The existing session was preserved.'
}

function Get-DreamSkinCodexProcessesExcept {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [AllowEmptyCollection()][int[]]$PreserveProcessIds = @()
  )
  $preserved = @{}
  foreach ($processId in $PreserveProcessIds) {
    if ($processId -gt 0) { $preserved[$processId] = $true }
  }
  return @(
    Get-DreamSkinCodexProcesses -Codex $Codex | Where-Object {
      -not $preserved.ContainsKey([int]$_.ProcessId)
    }
  )
}

function Stop-DreamSkinCodex {
  param(
    [Parameter(Mandatory = $true)][object]$Codex,
    [AllowEmptyCollection()][int[]]$PreserveProcessIds = @(),
    [switch]$AllowForce
  )
  $processes = Get-DreamSkinCodexProcessesExcept -Codex $Codex -PreserveProcessIds $PreserveProcessIds
  if ($processes.Count -eq 0) { return }
  foreach ($item in $processes) {
    try { [void](Get-Process -Id $item.ProcessId -ErrorAction Stop).CloseMainWindow() } catch {}
  }

  $deadline = (Get-Date).AddSeconds(15)
  while ((Get-DreamSkinCodexProcessesExcept -Codex $Codex `
      -PreserveProcessIds $PreserveProcessIds).Count -gt 0 -and (Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 250
  }
  $remaining = Get-DreamSkinCodexProcessesExcept -Codex $Codex -PreserveProcessIds $PreserveProcessIds
  if ($remaining.Count -eq 0) { return }
  if (-not $AllowForce) {
    throw 'Codex did not close within 15 seconds. Close it manually or explicitly authorize a forced restart.'
  }
  foreach ($item in $remaining) {
    $current = Get-CimInstance Win32_Process -Filter "ProcessId = $([int]$item.ProcessId)" -ErrorAction SilentlyContinue
    $currentPath = if ($current) { Get-DreamSkinProcessExecutablePath -ProcessInfo $current } else { $null }
    if ($currentPath -and (Test-DreamSkinPathEqual -Left $currentPath -Right $Codex.Executable)) {
      Stop-Process -Id $item.ProcessId -Force -ErrorAction SilentlyContinue
    }
  }
  Start-Sleep -Milliseconds 500
  if ((Get-DreamSkinCodexProcessesExcept -Codex $Codex `
      -PreserveProcessIds $PreserveProcessIds).Count -gt 0) {
    throw 'Codex could not be stopped safely.'
  }
}

function Confirm-DreamSkinRestart {
  param([string]$Message)
  $shell = New-Object -ComObject WScript.Shell
  return $shell.Popup($Message, 0, 'Codex 动态壁纸', 52) -eq 6
}

function Test-DreamSkinRemoteSession {
  # RDP sessions render through WARP (software D3D) instead of the physical
  # GPU, so a full-window video wallpaper there costs heavy CPU compositing
  # and floods the remote stream. WTSIsRemoteSession (class 16) is true
  # exactly when the calling session is remoted; fall back to SESSIONNAME if
  # the pinvoke is unavailable.
  try {
    if (-not ('DreamSkin.Wts' -as [type])) {
      Add-Type -Namespace DreamSkin -Name Wts -MemberDefinition @'
[DllImport("wtsapi32.dll", SetLastError = true)]
public static extern bool WTSQuerySessionInformation(IntPtr hServer, int sessionId, int infoClass, out IntPtr buffer, out int bytesReturned);
[DllImport("wtsapi32.dll")]
public static extern void WTSFreeMemory(IntPtr buffer);
'@
    }
    $buffer = [IntPtr]::Zero
    $bytes = 0
    $ok = [DreamSkin.Wts]::WTSQuerySessionInformation([IntPtr]::Zero, -1, 16, [ref]$buffer, [ref]$bytes)
    if ($ok -and $buffer -ne [IntPtr]::Zero) {
      try {
        return ([System.Runtime.InteropServices.Marshal]::ReadInt32($buffer) -ne 0)
      } finally {
        [DreamSkin.Wts]::WTSFreeMemory($buffer)
      }
    }
  } catch {}
  return ($env:SESSIONNAME -like 'RDP*')
}
