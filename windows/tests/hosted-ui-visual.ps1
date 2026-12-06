$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class StudioCapture {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
'@
$evidence = Join-Path $env:RUNNER_TEMP 'studio-visual-evidence'
New-Item -ItemType Directory -Path $evidence -Force | Out-Null
$script:notes = [Collections.Generic.List[object]]::new()

function Find-Window([string]$kind) {
  $until = [DateTime]::UtcNow.AddSeconds(30)
  do {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($window in $windows) {
      $name = $window.Current.Name
      if ($name -like '*Codex Skin Studio*' -and !$window.Current.IsOffscreen) { return $window }
    }
    Start-Sleep -Milliseconds 250
  } while ([DateTime]::UtcNow -lt $until)
  throw "No visible $kind window on hosted desktop"
}

function Save-Window($window, [string]$name, [string]$origin) {
  Start-Sleep -Milliseconds 900
  $handle = [IntPtr]$window.Current.NativeWindowHandle
  [void][StudioCapture]::SetForegroundWindow($handle)
  Start-Sleep -Milliseconds 300
  $rect = [StudioCapture+RECT]::new()
  if (![StudioCapture]::GetClientRect($handle, [ref]$rect)) { throw 'Cannot get client rectangle' }
  $point = [StudioCapture+POINT]::new()
  if (![StudioCapture]::ClientToScreen($handle, [ref]$point)) { throw 'Cannot map client rectangle' }
  $width = $rect.Right - $rect.Left
  $height = $rect.Bottom - $rect.Top
  if ($width -lt 200 -or $height -lt 100) { throw "Invalid client dimensions $width x $height" }
  $bitmap = [Drawing.Bitmap]::new($width, $height)
  $graphics = [Drawing.Graphics]::FromImage($bitmap)
  try {
    $graphics.CopyFromScreen($point.X, $point.Y, 0, 0, [Drawing.Size]::new($width,$height))
    $bitmap.Save((Join-Path $evidence "$name.png"), [Drawing.Imaging.ImageFormat]::Png)
  } finally { $graphics.Dispose(); $bitmap.Dispose() }
  $children = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  $captions = @($children | ForEach-Object { $_.Current.Name } | Where-Object { $_ -and $_.Length -le 160 })
  $script:notes.Add([pscustomobject]@{ image="$name.png"; origin=$origin; window=$window.Current.Name; width=$width; height=$height; labels=$captions })
  $script:notes | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $evidence 'provenance.json') -Encoding utf8
}

function Invoke-Button($window, [string[]]$patterns) {
  $buttons = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))
  foreach ($pattern in $patterns) {
    foreach ($button in $buttons) {
      if ($button.Current.IsEnabled -and $button.Current.Name -like $pattern) {
        $invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $invoke.Invoke()
        return
      }
    }
  }
  $names = @($buttons | ForEach-Object { $_.Current.Name }) -join ', '
  throw "Missing button $($patterns -join '/') among: $names"
}

$source = Get-Content 'windows/installer/codex-dream-skin.iss' -Raw -Encoding utf8
$stage = Join-Path $env:RUNNER_TEMP 'studio-visual-fixture'
$payload = Join-Path $stage 'payload/assets/theme-manager'
New-Item -ItemType Directory -Path $payload,(Join-Path $stage 'languages'),(Join-Path $stage 'out') -Force | Out-Null
Copy-Item 'windows/assets/codex-dream-skin.ico' (Join-Path $stage 'payload/assets/codex-dream-skin.ico')
Copy-Item 'windows/installer/languages/ChineseSimplified.isl' (Join-Path $stage 'languages/ChineseSimplified.isl')
Set-Content (Join-Path $payload 'DreamSkin.ThemeManager.exe') -Value 'fixture' -Encoding ascii
Set-Content (Join-Path $stage 'fixture.txt') -Value 'visual fixture' -Encoding ascii
$source = $source.Replace('AppId={{6D78B418-9032-4E57-9F9D-6EB83FEE8E6E}', 'AppId={{1A6D530B-4688-4558-82DF-C98E09425A95}')
$source = $source.Replace('DefaultDirName={localappdata}\Programs\CodexSkinStudio','DefaultDirName={localappdata}\StudioVisualFixture')
$source = [regex]::Replace($source, '(?ms)^\[Files\].*?(?=^\[Icons\])', "[Files]`r`nSource: `"{#StageRoot}\fixture.txt`"; DestDir: `"{app}`"`r`n`r`n")
$source = [regex]::Replace($source, '(?ms)^\[Icons\].*?(?=^\[Run\])', '')
$source = [regex]::Replace($source, '(?ms)^\[Run\].*$', "[Run]`r`nFilename: `"{cmd}`"; Parameters: `"/c exit`"; Description: `"{cm:LaunchStudio}`"; Flags: nowait postinstall skipifsilent unchecked`r`n")
$fixtureIss = Join-Path $stage 'fixture.iss'
[IO.File]::WriteAllText($fixtureIss,$source,[Text.UTF8Encoding]::new($false))
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'
& $iscc '/DAppVersion=1.9.1' "/DStageRoot=$stage" "/DOutputDir=$stage/out" $fixtureIss
if ($LASTEXITCODE) { throw 'Fixture compilation failed' }

$product = Get-ChildItem (Join-Path $env:RUNNER_TEMP 'visual-product') -Filter 'CodexSkinStudio-Setup-*.exe' | Select-Object -First 1
if (!$product) { throw 'Product installer missing' }
$script:notes.Add([pscustomobject]@{ productSha256=(Get-FileHash $product.FullName).Hash; sourceCommit=$env:GITHUB_SHA; fixture='Identical Inno UI strings and layout, separate AppId, dummy file, no product bootstrap or integrations'; os=[Environment]::OSVersion.VersionString })
$run = Start-Process -FilePath $product.FullName -ArgumentList '/LANG=chinesesimplified','/DIR=C:\StudioVisualReview' -PassThru
$productInstalled = $false
try {
  $window = Find-Window 'setup'
  Save-Window $window 'product-directory' 'product installer'
  Invoke-Button $window @('*下一步*','*Next*')
  Start-Sleep -Seconds 1
  Save-Window $window 'product-tasks' 'product installer'
  Invoke-Button $window @('*下一步*','*Next*')
  Start-Sleep -Seconds 1
  Save-Window $window 'product-ready' 'product installer, installation not started'
  $hostPackage = Get-AppxPackage -Name OpenAI.Codex | Where-Object PackageFamilyName -eq 'OpenAI.Codex_2p2nqsd0c76g0'
  if ($hostPackage) {
    Invoke-Button $window @('*安装*','*Install*')
    $deadline = [DateTime]::UtcNow.AddSeconds(150)
    do {
      Start-Sleep -Seconds 2
      $buttons = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))
      $finished = @($buttons | Where-Object { $_.Current.IsEnabled -and ($_.Current.Name -like '*完成*' -or $_.Current.Name -like '*Finish*') }).Count -gt 0
    } until ($finished -or [DateTime]::UtcNow -ge $deadline)
    if (!$finished) { throw 'Product installer did not reach the finished page' }
    Save-Window $window 'product-finished' "product installer with Store host $($hostPackage.Version)"
    $checks = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
      [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::CheckBox))
    foreach ($check in $checks) {
      $toggle = $check.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
      if ($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) { $toggle.Toggle() }
    }
    Invoke-Button $window @('*完成*','*Finish*')
    $run.WaitForExit(15000) | Out-Null
    $productInstalled = Test-Path 'C:\StudioVisualReview\unins000.exe'
    $window = $null
    if (!$productInstalled) { throw 'Product uninstall entry is missing' }
  }
} finally {
  if ($window) { Stop-Process -Id $window.Current.ProcessId -Force -ErrorAction SilentlyContinue }
  if (!$run.HasExited) { Stop-Process -Id $run.Id -Force -ErrorAction SilentlyContinue }
}

if ($productInstalled) {
  $run = Start-Process -FilePath 'C:\StudioVisualReview\unins000.exe' -PassThru
  try {
    $window = Find-Window 'uninstall'
    Save-Window $window 'product-uninstall-confirm' 'product installer with official Store host'
    Invoke-Button $window @('*是*','*Yes*')
    Start-Sleep -Seconds 8
    $window = Find-Window 'uninstall'
    Save-Window $window 'product-uninstall-finished' 'product installer with official Store host'
    Invoke-Button $window @('*确定*','*OK*')
  } finally { if (!$run.HasExited) { Stop-Process -Id $run.Id -Force -ErrorAction SilentlyContinue } }
}

$fixture = Get-ChildItem (Join-Path $stage 'out') -Filter '*.exe' | Select-Object -First 1
$run = Start-Process -FilePath $fixture.FullName -ArgumentList '/LANG=chinesesimplified' -PassThru
try {
  $window = Find-Window 'setup'
  Invoke-Button $window @('*下一步*','*Next*')
  Start-Sleep -Milliseconds 500
  Invoke-Button $window @('*下一步*','*Next*')
  Start-Sleep -Milliseconds 500
  Invoke-Button $window @('*安装*','*Install*')
  Start-Sleep -Seconds 5
  Save-Window $window 'fixture-finished' 'same-source UI fixture'
  Invoke-Button $window @('*完成*','*Finish*')
  $run.WaitForExit(15000) | Out-Null
} finally { if (!$run.HasExited) { Stop-Process -Id $run.Id -Force } }

$uninstall = Join-Path $env:LOCALAPPDATA 'StudioVisualFixture/unins000.exe'
$run = Start-Process -FilePath $uninstall -PassThru
try {
  $window = Find-Window 'uninstall'
  Save-Window $window 'fixture-uninstall-confirm' 'same-source UI fixture'
  Invoke-Button $window @('*是*','*Yes*')
  Start-Sleep -Seconds 3
  $window = Find-Window 'uninstall'
  Save-Window $window 'fixture-uninstall-finished' 'same-source UI fixture'
  Invoke-Button $window @('*确定*','*OK*')
} finally { if (!$run.HasExited) { Stop-Process -Id $run.Id -Force } }
