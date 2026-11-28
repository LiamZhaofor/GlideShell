; GlideShell 安装程序（Inno Setup 6）：artifacts/GlideShell-<版本>-win-x64-Setup.exe
; 由 build/installer.ps1 编译（它传入 AppVersion、SourceExe、OutputDir），不要直接用 ISCC 编这个文件。
;
; 与 install.ps1 装出来的完全一样，两条路可以互相覆盖、互相升级：
;   - 装到 %LOCALAPPDATA%\Programs\GlideShell（当前用户，不需要管理员）
;   - 开始菜单快捷方式 %APPDATA%\Microsoft\Windows\Start Menu\Programs\GlideShell.lnk
;   - 开机启动写 HKCU Run 的 GlideShell 值，格式与 GlideShell.Platform.Shell.Autostart 一致（托盘里才显示为已勾选）
;   - 配置（%APPDATA%\GlideShell）与日志（%LOCALAPPDATA%\GlideShell）不在安装目录里，升级 / 卸载都不动
; 另外在「设置 → 应用」里登记，可以从那里卸载。
; 运行中的 GlideShell 用 --quit 正常退出（会还原系统手势），不交给重启管理器强关。
; 静默安装：Setup.exe /VERYSILENT /SUPPRESSMSGBOXES；/TASKS="" 表示不开开机启动。

#ifndef AppVersion
  #error 用 build/installer.ps1 编译（缺 AppVersion）
#endif
#ifndef SourceExe
  #error 用 build/installer.ps1 编译（缺 SourceExe）
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts"
#endif

[Setup]
AppId={{6B0E3C55-2F7A-4C1B-9D57-5A1E2C8F4B21}
AppName=GlideShell
AppVersion={#AppVersion}
AppVerName=GlideShell {#AppVersion}
AppPublisher=LiamZhaofor
AppPublisherURL=https://github.com/LiamZhaofor/GlideShell
AppSupportURL=https://github.com/LiamZhaofor/GlideShell/issues
AppUpdatesURL=https://github.com/LiamZhaofor/GlideShell/releases
AppCopyright=Copyright (c) 2026 LiamZhaofor
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\GlideShell
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
UsePreviousAppDir=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=no
RestartApplications=no
SetupIconFile=..\..\src\GlideShell\Assets\GlideShell.ico
UninstallDisplayIcon={app}\GlideShell.exe
UninstallDisplayName=GlideShell
WizardStyle=modern
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=GlideShell-{#AppVersion}-win-x64-Setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "ChineseSimplified.isl"

[CustomMessages]
en.AutostartTask=Start GlideShell when I sign in to Windows
zh.AutostartTask=登录 Windows 后自动启动 GlideShell
en.QuitFailed=The running GlideShell didn't exit within 10 seconds. Exit it from the tray (right-click the icon in the notification area → Exit) and run Setup again.
zh.QuitFailed=运行中的 GlideShell 没有在 10 秒内退出。请从托盘退出（右键任务栏通知区域的图标 → 退出）后再运行安装程序。
en.ShortcutComment=Touchpad multitasking gestures that follow your fingers
zh.ShortcutComment=跟手的触摸板多任务手势

[Tasks]
Name: "autostart"; Description: "{cm:AutostartTask}"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "GlideShell.exe"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\GlideShell"; Filename: "{app}\GlideShell.exe"; WorkingDir: "{app}"; Comment: "{cm:ShortcutComment}"

[Run]
; 静默安装（应用内自动升级、winget 之类）也重新启动：不加 skipifsilent
Filename: "{app}\GlideShell.exe"; Description: "{cm:LaunchProgram,GlideShell}"; Flags: nowait postinstall

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'GlideShell';

function AutostartCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\GlideShell.exe') + '" --autostart';
end;

// 开机启动的勾选：第一次安装默认勾上；已经装过的（升级）跟着 Run 里实际有没有这一项走——
// 托盘 / 设置里的「开机时启动」改的就是它，升级不擅自打开或关掉。静默安装也一样（向导页不显示，但任务照样生效）。
procedure InitializeWizard();
begin
  if FileExists(AddBackslash(WizardDirValue) + 'GlideShell.exe') and not RegValueExists(HKCU, RunKey, RunValue) then
    WizardSelectTasks('!autostart');
end;

// 运行中的 GlideShell 正常退出（会还原系统手势），否则 exe 被占用无法覆盖。
// 用这次要装的 exe 发 --quit：按窗口类找运行中的实例，装在哪儿都找得到，也不依赖旧版本。
function QuitRunning(Exe: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  // --quit 只等主进程；看门狗子进程（同一个 exe）随后自行退出，等它放开文件
  if Result then Sleep(1500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  ExtractTemporaryFile('GlideShell.exe');
  if not QuitRunning(ExpandConstant('{tmp}\GlideShell.exe')) then Result := CustomMessage('QuitFailed');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Existing: String;
begin
  if CurStep <> ssPostInstall then exit;
  // 与 GlideShell.Platform.Shell.Autostart.Command 的格式一致。
  // 不勾选时只删指向这个安装目录的那一项：别处的安装（例如 Program Files 的 UIAccess 版）的开机启动不动
  if WizardIsTaskSelected('autostart') then RegWriteStringValue(HKCU, RunKey, RunValue, AutostartCommand())
  else if RegQueryStringValue(HKCU, RunKey, RunValue, Existing) and (CompareText(Existing, AutostartCommand()) = 0) then
    RegDeleteValue(HKCU, RunKey, RunValue);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exe, Existing: String;
  Code: Integer;
begin
  if CurUninstallStep <> usUninstall then exit;
  Exe := ExpandConstant('{app}\GlideShell.exe');
  if FileExists(Exe) then
  begin
    if not QuitRunning(Exe) then
    begin
      MsgBox(CustomMessage('QuitFailed'), mbError, MB_OK);
      Abort;
    end;
    // 再确认一次系统手势已还原（崩溃残留的接管记录也会还原；没有记录时什么也不做）
    Exec(Exe, '--restore-native', '', SW_HIDE, ewWaitUntilTerminated, Code);
  end;
  // 只删指向这个安装目录的开机启动项（另一处安装的不动）
  if RegQueryStringValue(HKCU, RunKey, RunValue, Existing) and (CompareText(Existing, AutostartCommand()) = 0) then
    RegDeleteValue(HKCU, RunKey, RunValue);
end;
