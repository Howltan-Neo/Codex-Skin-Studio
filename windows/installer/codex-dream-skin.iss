#ifndef AppVersion
  #error AppVersion must be supplied by build-release.ps1
#endif
#ifndef StageRoot
  #error StageRoot must be supplied by build-release.ps1
#endif
#ifndef OutputDir
  #error OutputDir must be supplied by build-release.ps1
#endif

#if !FileExists(StageRoot + "\payload\assets\theme-manager\DreamSkin.ThemeManager.exe")
  #error Build the native theme manager with node tools/build-theme-manager.mjs before packaging
#endif

#define AppName "Codex Skin Studio"
#define AppPublisher "Codex Skin Studio contributors"
#define AppUrl "https://github.com/Howltan-Neo/Codex-Skin-Studio"
#define PowerShellPath "{sysnative}\WindowsPowerShell\v1.0\powershell.exe"
#define PersistentPowerShellPath "{win}\System32\WindowsPowerShell\v1.0\powershell.exe"

[Setup]
AppId={{6D78B418-9032-4E57-9F9D-6EB83FEE8E6E}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
DefaultDirName={localappdata}\Programs\CodexSkinStudio
DisableDirPage=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
WizardStyle=modern dynamic
WizardBackColor=#EAF3FA
WizardBackColorDynamicDark=#15151C
WizardImageFile={#SourcePath}\assets\wizard-panel-light.bmp
WizardImageFileDynamicDark={#SourcePath}\assets\wizard-panel-dark.bmp
WizardSmallImageFile={#SourcePath}\assets\wizard-mark-light.bmp
WizardSmallImageFileDynamicDark={#SourcePath}\assets\wizard-mark-dark.bmp
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=CodexSkinStudio-Setup-v{#AppVersion}
SetupIconFile={#StageRoot}\payload\assets\codex-dream-skin.ico
UninstallDisplayIcon={app}\payload\assets\codex-dream-skin.ico
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} installer
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
CloseApplications=no
RestartApplications=no
RestartIfNeededByRun=no
ChangesAssociations=yes
ChangesEnvironment=no
UsePreviousTasks=yes
SetupLogging=yes
MinVersion=10.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "{#StageRoot}\languages\ChineseSimplified.isl"

[Messages]
english.ConfirmUninstall=Uninstall will restore the original appearance, remove the dynamic wallpaper runtime, and keep saved themes and images. Codex will remain open.%n%nContinue?
chinesesimplified.ConfirmUninstall=卸载将恢复官方外观并移除动态壁纸运行时；Codex 保持打开，已保存主题和图片会保留。%n%n是否继续？

[CustomMessages]
english.StartupTaskDescription=Start Codex Skin Studio when I sign in
chinesesimplified.StartupTaskDescription=登录时启动 Codex Skin Studio
english.StartupTaskGroupDescription=Startup
chinesesimplified.StartupTaskGroupDescription=启动选项
english.LaunchStudio=Open Codex Skin Studio
chinesesimplified.LaunchStudio=打开 Codex Skin Studio
english.InitFailed=Codex Skin Studio setup failed (code %1). Installed application files were kept. Check that the Microsoft Store version of Codex is installed, then run Setup again.
chinesesimplified.InitFailed=Codex Skin Studio 安装失败（代码 %1）。已保留原有安装文件。请确认已安装 Microsoft Store 版 Codex，再运行安装程序。
english.InitCouldNotStart=Could not start Codex Skin Studio setup. Run the installer again.
chinesesimplified.InitCouldNotStart=无法启动 Codex Skin Studio 安装。请重新运行安装程序。
english.UninstallRestoreFailed=Codex Skin Studio could not restore the official appearance. Installed files were kept. Open Studio, choose Restore official appearance, then try uninstalling again.
chinesesimplified.UninstallRestoreFailed=Codex Skin Studio 未能恢复官方外观，已保留安装文件。请在 Studio 中恢复官方外观后重试卸载。
english.UninstallBusy=Studio is processing an operation or adjusting the screen. Save or cancel the current operation, exit Studio from the tray, then try uninstalling again.
chinesesimplified.UninstallBusy=Studio 正在处理操作或调整画面。请保存或取消当前操作，从托盘退出 Studio，再重试卸载。
english.UninstallOtherInstance=Another Codex Skin Studio installation is using this runtime. Exit that Studio from the tray, then try uninstalling again.
chinesesimplified.UninstallOtherInstance=另一位置的 Codex Skin Studio 正在使用此运行时。请从托盘退出该 Studio，再重试卸载。

english.InstallBusy=Exit Codex Skin Studio from the system tray, then run Setup again. Codex can stay open.
chinesesimplified.InstallBusy=请从系统托盘退出 Codex Skin Studio，再运行安装程序。Codex 可以继续打开。
english.RuntimeBusy=Studio could not replace its runtime. Close tools using the Studio files and retry. You can leave Codex open.
chinesesimplified.RuntimeBusy=Studio 的运行文件被占用或无法访问。请关闭正在使用这些文件的工具后重试，Codex 可以保持打开。
english.InstallOtherInstance=Another Codex Skin Studio installation is using this runtime. Exit that Studio from the tray, then run Setup again.
chinesesimplified.InstallOtherInstance=另一位置的 Codex Skin Studio 正在使用此运行时。请从托盘退出该 Studio，再运行安装程序。

[Tasks]
Name: "startup"; Description: "{cm:StartupTaskDescription}"; GroupDescription: "{cm:StartupTaskGroupDescription}"; Flags: unchecked

[Files]
; Keep a second, temporary copy so initialization runs before Inno starts
; copying/registering the installed application files. Exceptions from
; CurStepChanged(ssInstall) are fatal and therefore stop Setup cleanly.
Source: "{#StageRoot}\setup-bootstrap.ps1"; DestDir: "{tmp}"; Flags: dontcopy noencryption
Source: "{#StageRoot}\payload\*"; DestDir: "{tmp}\payload"; Flags: dontcopy noencryption recursesubdirs createallsubdirs
Source: "{#StageRoot}\setup-bootstrap.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageRoot}\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageRoot}\NOTICE.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageRoot}\SCENE-SOURCE-NOTICE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#StageRoot}\payload\*"; DestDir: "{app}\payload"; Excludes: "\runtime\node\node.exe,\runtime\node\LICENSE,\assets\theme-manager\DreamSkin.ThemeManager.exe"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Codex Skin Studio"; Filename: "{#PersistentPowerShellPath}"; Parameters: "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File ""{app}\setup-bootstrap.ps1"" -LaunchTray -ShowWindow"; WorkingDir: "{app}"; IconFilename: "{app}\payload\assets\codex-dream-skin.ico"
Name: "{group}\Codex - 带壁纸启动"; Filename: "{#PersistentPowerShellPath}"; Parameters: "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File ""{app}\setup-bootstrap.ps1"" -LaunchCodex"; WorkingDir: "{app}"; IconFilename: "{app}\payload\assets\codex-dream-skin.ico"
Name: "{userdesktop}\Codex Skin Studio"; Filename: "{#PersistentPowerShellPath}"; Parameters: "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File ""{app}\setup-bootstrap.ps1"" -LaunchTray -ShowWindow"; WorkingDir: "{app}"; IconFilename: "{app}\payload\assets\codex-dream-skin.ico"
Name: "{userstartup}\Codex Skin Studio"; Filename: "{app}\payload\CodexSkinStudioManager.exe"; Parameters: "--minimized --windows-login"; WorkingDir: "{app}"; IconFilename: "{app}\payload\assets\codex-dream-skin.ico"; Tasks: startup

[Registry]
Root: HKCU; Subkey: "Software\Classes\codex-skin-studio"; ValueType: string; ValueName: ""; ValueData: "URL:DreamSkin Protocol"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\codex-skin-studio"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\codex-skin-studio\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\payload\assets\codex-dream-skin.ico"
Root: HKCU; Subkey: "Software\Classes\codex-skin-studio\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{#PersistentPowerShellPath}"" -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File ""{localappdata}\CodexSkinStudio\engine\scripts\apply-community-theme.ps1"" ""%1"""

[Run]
Filename: "{app}\payload\CodexSkinStudioManager.exe"; WorkingDir: "{app}"; Flags: nowait skipifnotsilent; Check: IsStudioUpdate
Filename: "{#PowerShellPath}"; Parameters: "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File ""{app}\setup-bootstrap.ps1"" -LaunchTray -ShowWindow"; WorkingDir: "{app}"; Description: "{cm:LaunchStudio}"; Flags: nowait postinstall skipifsilent

[Code]
function IsStudioUpdate: Boolean;
begin
  Result := ExpandConstant('{param:STUDIOUPDATE|0}') = '1';
end;

function PowerShellArguments(
  const ScriptPath: String;
  const ActionArguments: String;
  const Silent: Boolean
): String;
begin
  Result := '-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File ' +
    AddQuotes(ScriptPath) + ' ' + ActionArguments;
  if Silent then
    Result := Result + ' -Silent';
end;

function RunBootstrap(
  const ScriptPath: String;
  const ActionArguments: String;
  const Silent: Boolean;
  var ExitCode: Integer
): Boolean;
begin
  { Upgrade can restart long-lived watchers. Do not let them inherit the
    extraction directory as their working directory and block its removal.
    The script path is absolute and the app directory may not exist yet. }
  Result := Exec(
    ExpandConstant('{#PowerShellPath}'),
    PowerShellArguments(ScriptPath, ActionArguments, Silent),
    ExpandConstant('{win}'),
    SW_HIDE,
    ewWaitUntilTerminated,
    ExitCode
  );
end;

function InstallInitializationFailureMessage(const ExitCode: Integer): String;
begin
  Result := FmtMessage(CustomMessage('InitFailed'), [IntToStr(ExitCode)]);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
  TemporaryBootstrap: String;
begin
  if CurStep = ssPostInstall then
  begin
    { Only retire legacy copies when the new app was installed. }
    if not RunBootstrap(ExpandConstant('{app}\setup-bootstrap.ps1'), '-PruneLegacyRuntime', True, ExitCode) then
      Log('Could not start legacy runtime cleanup.')
    else if ExitCode <> 0 then
      Log('Legacy runtime cleanup has pending files.');
    exit;
  end;
  if CurStep <> ssInstall then
    exit;

  Log('Studio extraction directory: ' + ExpandConstant('{tmp}'));
  ExtractTemporaryFiles('{tmp}\setup-bootstrap.ps1');
  ExtractTemporaryFiles('{tmp}\payload\*');
  TemporaryBootstrap := ExpandConstant('{tmp}\setup-bootstrap.ps1');
  if not RunBootstrap(TemporaryBootstrap, '-Install -TargetDirectory ' + AddQuotes(ExpandConstant('{app}')), True, ExitCode) then
    RaiseException(CustomMessage('InitCouldNotStart'));
  if ExitCode = 3 then
    RaiseException(CustomMessage('InstallBusy'));
  if ExitCode = 4 then
    RaiseException(CustomMessage('InstallOtherInstance'));
  if ExitCode = 5 then
    RaiseException(CustomMessage('RuntimeBusy'));
  if ExitCode <> 0 then
    RaiseException(InstallInitializationFailureMessage(ExitCode));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ExitCode: Integer;
begin
  if CurUninstallStep <> usUninstall then
    exit;

  { The standard Inno confirmation has completed before usUninstall. }
  if not RunBootstrap(ExpandConstant('{app}\setup-bootstrap.ps1'), '-Uninstall', True, ExitCode) then
    RaiseException(CustomMessage('UninstallRestoreFailed'));
  if ExitCode <> 0 then
  begin
    Log('Studio uninstall restore exit code: ' + IntToStr(ExitCode));
    if ExitCode = 3 then
      RaiseException(CustomMessage('UninstallBusy'));
    if ExitCode = 4 then
      RaiseException(CustomMessage('UninstallOtherInstance'));
    RaiseException(CustomMessage('UninstallRestoreFailed'));
  end;
end;
