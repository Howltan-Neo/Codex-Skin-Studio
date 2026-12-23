<# Run explicitly in a fresh, interactive Windows PowerShell process with Explorer.
   This fixture owns its hidden window and its own test GUID. It never removes,
   moves, or signals a running client's icon. #>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$common = Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts/common-windows.ps1'
. $common
Initialize-DreamSkinProcessTemp
$source = [IO.File]::ReadAllText($common)
$head = $source.IndexOf('  public static class TaskbarWindow')
$start = $source.LastIndexOf('using System;', $head)
$end = $source.IndexOf("'@", $head)
$compiler = Get-DreamSkinTaskbarCompilerOptions
Add-Type @compiler -TypeDefinition $source.Substring($start, $end - $start)
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class StudioTrayFixture {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct WindowClass {
    public uint style; public Callback callback; public int clsExtra, wndExtra;
    public IntPtr instance, icon, cursor, background; public string menu, name;
  }
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct Notice {
    public uint size; public IntPtr window; public uint id, flags, message; public IntPtr icon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string tip;
    public uint state, mask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string info;
    public uint timeout;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string title;
    public uint infoFlags; public Guid guid; public IntPtr balloon;
  }
  delegate IntPtr Callback(IntPtr w, uint message, IntPtr wp, IntPtr lp);
  const string Name = "OwlElectron_NotifyIconHostWindow";
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass cls);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool UnregisterClass(string name, IntPtr instance);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string name, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr w, uint message, IntPtr wp, IntPtr lp);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
  [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr w);
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint op, ref Notice notice);
  static readonly IntPtr instance = GetModuleHandle(null);
  static readonly Callback callback = OnMessage;
  static readonly uint created = RegisterWindowMessage("TaskbarCreated");
  static Notice notice;
  public static int Posts;
  public static bool Added;
  static IntPtr OnMessage(IntPtr w, uint message, IntPtr wp, IntPtr lp) {
    if (message == created && w == notice.window) {
      Posts++;
      if (!Added) Added = Shell_NotifyIcon(0, ref notice);
      return IntPtr.Zero;
    }
    return DefWindowProc(w, message, wp, lp);
  }
  public static void Start(Guid id) {
    var cls = new WindowClass { instance=instance, name=Name, callback=callback };
    if (created == 0 || RegisterClass(ref cls)==0) throw new Exception("Cannot register test host");
    var handle = CreateWindowEx(0, Name, "Studio update fixture", 0, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
    if (handle == IntPtr.Zero) throw new Exception("Cannot create test window");
    notice = new Notice { size=(uint)Marshal.SizeOf(typeof(Notice)), window=handle, id=1, flags=0x26, guid=id,
      icon=LoadIcon(IntPtr.Zero, new IntPtr(32512)), tip="Skin Studio update test" };
  }
  public static void Remove() {
    if (Added && !Shell_NotifyIcon(2, ref notice)) throw new Exception("Test icon cleanup failed");
    Added=false;
  }
  public static void Close() {
    try { Remove(); } finally { DestroyWindow(notice.window); UnregisterClass(Name, instance); }
  }
}
'@
Add-Type -AssemblyName System.Windows.Forms
$script:id = [guid]::NewGuid()
$script:available = $false
$script:current = $true
function Test-DreamSkinUpdateSessionCurrent { return $script:current }
function Get-DreamSkinTrayIconId { if ($script:available) { return $script:id } }
$browser = [Diagnostics.Process]::GetCurrentProcess()
$state = @{ managedCodexPid=$browser.Id; managedCodexStartedAt=$browser.StartTime.ToUniversalTime().ToString('o') }
$codex = @{ Executable=$browser.Path }
$schedule = @{ Round=0; Next=[datetime]::MinValue; Done=$false }
function Step-Registration {
  $schedule.Next = [datetime]::MinValue
  Sync-DreamSkinUpdatedTray $codex $browser $state 'fixture' $schedule
  [System.Windows.Forms.Application]::DoEvents()
}
function Assert-Registration([bool]$Present) {
  $until = [datetime]::UtcNow.AddSeconds(4)
  do {
    [System.Windows.Forms.Application]::DoEvents()
    if ([CodexDreamSkin.TaskbarWindow]::HasTrayIcon($script:id) -eq $Present) { return }
    Start-Sleep -Milliseconds 70
  } while ([datetime]::UtcNow -lt $until)
  throw "Explorer did not report expected icon registration: $Present"
}
Assert-Registration $false
try {
  [StudioTrayFixture]::Start($script:id)
  Step-Registration
  if ([StudioTrayFixture]::Posts) { throw 'Posted without a registered GUID.' }
  $script:available = $true
  Step-Registration
  Assert-Registration $true
  if ([StudioTrayFixture]::Posts -ne 1) { throw 'Missing icon did not recover once.' }
  if ([CodexDreamSkin.TaskbarWindow]::RefreshMissingTrayIcon($browser.Id,$script:id)) { throw 'Posted for a healthy icon.' }
  [StudioTrayFixture]::Remove()
  Assert-Registration $false
  Step-Registration
  Assert-Registration $true
  Step-Registration
  if (!$schedule.Done -or [StudioTrayFixture]::Posts -ne 2) { throw 'Late removal or bounded recheck failed.' }
  [StudioTrayFixture]::Remove()
  Assert-Registration $false
  $script:current = $false
  $schedule = @{ Round=0; Next=[datetime]::MinValue; Done=$false }
  Step-Registration
  if (!$schedule.Done -or [StudioTrayFixture]::Posts -ne 2) { throw 'Posted for a superseded session.' }
} finally { [StudioTrayFixture]::Close(); $browser.Dispose() }
Assert-Registration $false
'PASS Explorer: delayed registration, missing icon, late removal, healthy icon, cancellation and cleanup.'
