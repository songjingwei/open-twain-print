; OpenTwainPrint per-user installer (no admin / not a Windows service).
; Compiled from tools/package-win-x64.ps1. Override version and payload:
;   ISCC.exe /DMyAppVersion=0.1.0 /DSourceDir=C:\path\to\OpenTwainPrint win-installer.iss
;
; Silent (IT):  OpenTwainPrint-win-x64-setup.exe /VERYSILENT /NORESTART
; Headless:     ... /VERYSILENT /NORESTART /TASKS="autostart,headless"

#define MyAppName "OpenTwainPrint"
#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#define MyAppPublisher "OpenTwainPrint"
#define MyAppURL "https://github.com/songjingwei/open-twain-print"
#define MyAppExeName "OpenTwainPrint.Agent.exe"
#ifndef SourceDir
  #define SourceDir "..\artifacts\win-x64\OpenTwainPrint"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
; Stable per-user AppId — do not change once you ship.
AppId={{A7E4C5B1-8D2F-4A91-9C3E-1B6F0E8A4D27}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\OpenTwainPrint\app
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=OpenTwainPrint-win-x64-setup
SetupIconFile=..\src\OpenTwainPrint.Agent\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE
CloseApplications=force
CloseApplicationsFilter=OpenTwainPrint.Agent.exe,OpenTwainPrint.Desktop.exe,NAPS2.Worker.exe
UsePreviousAppDir=yes
MinVersion=10.0
AllowNoIcons=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:TaskGroupStartup}"; Flags: checkedonce
Name: "headless"; Description: "{cm:TaskHeadless}"; GroupDescription: "{cm:TaskGroupStartup}"; Flags: unchecked
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[CustomMessages]
english.TaskGroupStartup=When I sign in:
english.TaskAutostart=Start OpenTwainPrint automatically (current user, not a Windows service)
english.TaskHeadless=Do not open the desktop window (browser console at http://127.0.0.1:19876/ still works)
english.LaunchAfterInstall=Start OpenTwainPrint now
chinesesimplified.TaskGroupStartup=登录后：
chinesesimplified.TaskAutostart=当前用户登录时自动启动（不是 Windows 服务）
chinesesimplified.TaskHeadless=不打开桌面窗口（仍可用浏览器控制台 http://127.0.0.1:19876/）
chinesesimplified.LaunchAfterInstall=立即启动 OpenTwainPrint

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\OpenTwainPrint"; Filename: "{sys}\wscript.exe"; Parameters: "//B //nologo ""{app}\start-agent.vbs"""; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "OpenTwainPrint Agent"; Check: not IsHeadlessTask
Name: "{group}\OpenTwainPrint"; Filename: "{sys}\wscript.exe"; Parameters: "//B //nologo ""{app}\start-agent.vbs"" headless"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "OpenTwainPrint Agent"; Check: IsHeadlessTask
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\OpenTwainPrint"; Filename: "{sys}\wscript.exe"; Parameters: "//B //nologo ""{app}\start-agent.vbs"""; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Check: not IsHeadlessTask
Name: "{userdesktop}\OpenTwainPrint"; Filename: "{sys}\wscript.exe"; Parameters: "//B //nologo ""{app}\start-agent.vbs"" headless"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Check: IsHeadlessTask

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "OpenTwainPrintAgent"; ValueData: """{sys}\wscript.exe"" //B //nologo ""{app}\start-agent.vbs"""; Flags: uninsdeletevalue; Tasks: autostart; Check: not IsHeadlessTask
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "OpenTwainPrintAgent"; ValueData: """{sys}\wscript.exe"" //B //nologo ""{app}\start-agent.vbs"" headless"; Flags: uninsdeletevalue; Tasks: autostart; Check: IsHeadlessTask

[Run]
Filename: "{sys}\wscript.exe"; Parameters: "//B //nologo ""{app}\start-agent.vbs"""; WorkingDir: "{app}"; Flags: nowait postinstall runhidden; Description: "{cm:LaunchAfterInstall}"; Check: not IsHeadlessTask
Filename: "{sys}\wscript.exe"; Parameters: "//B //nologo ""{app}\start-agent.vbs"" headless"; WorkingDir: "{app}"; Flags: nowait postinstall runhidden; Description: "{cm:LaunchAfterInstall}"; Check: IsHeadlessTask

[UninstallRun]
Filename: "{cmd}"; Parameters: "/C taskkill /F /IM OpenTwainPrint.Desktop.exe /T >nul 2>&1"; Flags: runhidden; RunOnceId: "StopDesktop"
Filename: "{cmd}"; Parameters: "/C taskkill /F /IM NAPS2.Worker.exe /T >nul 2>&1"; Flags: runhidden; RunOnceId: "StopWorker"
Filename: "{cmd}"; Parameters: "/C taskkill /F /IM OpenTwainPrint.Agent.exe /T >nul 2>&1"; Flags: runhidden; RunOnceId: "StopAgent"

[UninstallDelete]
Type: files; Name: "{app}\start-agent.ps1"
Type: files; Name: "{app}\otp-user.env"

[Code]
function IsHeadlessTask: Boolean;
begin
  Result := WizardIsTaskSelected('headless');
end;
