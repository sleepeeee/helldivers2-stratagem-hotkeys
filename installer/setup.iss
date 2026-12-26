; 安裝檔設定。用 tools/build.sh 產生，不要直接編譯。
#define Exe "..\src\bin\Release\net472\HD2Hotkeys.exe"
#define Ver GetVersionNumbersString(Exe)
#define Short Copy(Ver, 1, RPos(".", Ver) - 1)
#define Name "絕地自動戰備快捷鍵"

[Setup]
AppId={{7C1B0B0E-52C5-4E0B-9B53-2B7F6E0A5D21}
AppName={#Name}
AppVersion={#Short}
AppVerName={#Name} {#Short}
AppPublisher=非官方玩家工具
VersionInfoVersion={#Ver}
VersionInfoDescription={#Name} 安裝程式
DefaultDirName={localappdata}\Programs\HD2Hotkeys
DefaultGroupName={#Name}
UsePreviousGroup=no
; 免管理員：只裝在自己的 Windows 帳號
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17134
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
DisableWelcomePage=no
WizardStyle=modern
SetupIconFile=..\data\app.ico
UninstallDisplayIcon={app}\HD2Hotkeys.exe
UninstallDisplayName={#Name}
OutputDir=..\dist
OutputBaseFilename=HD2Hotkeys_Setup
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
ShowLanguageDialog=no

[Languages]
Name: "cht"; MessagesFile: "compiler:Languages\ChineseTraditional.isl"

[Messages]
cht.WelcomeLabel2=這會把 [name/ver] 裝到你的電腦。%n%n不需要管理員，也不用另外裝東西。

[Tasks]
Name: "desktop"; Description: "在桌面放捷徑"

[Files]
Source: "{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Exe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSES\*"; DestDir: "{app}\LICENSES"; Flags: ignoreversion
Source: "..\docs\使用說明.html"; DestDir: "{app}"; Flags: ignoreversion

; 1.1.1 以前叫「絕地戰備快捷鍵」，更新時拿掉舊名字的捷徑
[InstallDelete]
Type: files; Name: "{userprograms}\絕地戰備快捷鍵\絕地戰備快捷鍵.lnk"
Type: files; Name: "{userprograms}\絕地戰備快捷鍵\使用說明.lnk"
Type: files; Name: "{userprograms}\絕地戰備快捷鍵\移除 絕地戰備快捷鍵.lnk"
Type: dirifempty; Name: "{userprograms}\絕地戰備快捷鍵"
Type: files; Name: "{autodesktop}\絕地戰備快捷鍵.lnk"

[Icons]
Name: "{group}\{#Name}"; Filename: "{app}\HD2Hotkeys.exe"
Name: "{group}\使用說明"; Filename: "{app}\使用說明.html"
Name: "{group}\移除 {#Name}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\HD2Hotkeys.exe"; Tasks: desktop

[Run]
Filename: "{app}\HD2Hotkeys.exe"; Description: "現在打開"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\HD2Hotkeys.exe"; Parameters: "--quit"; RunOnceId: "quit"; Flags: runhidden

[Code]
function InitializeSetup(): Boolean;
var v: Cardinal;
begin
  { Windows 10 1803 以後都內建 .NET Framework 4.7.2 }
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', v) and (v >= 461808);
  if not Result then
    SuppressibleMsgBox('這台電腦的 Windows 太舊，請先執行 Windows Update，再裝一次。', mbError, MB_OK, IDOK);
end;

{ 更新時先請舊的關掉，不然檔案換不掉 }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var r: Integer;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\HD2Hotkeys.exe')) then
    if not Exec(ExpandConstant('{app}\HD2Hotkeys.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, r) or (r <> 0) then
      Result := '「{#Name}」還開著。請在右下角的圖示按右鍵，選「離開」，再裝一次。';
end;

procedure CurUninstallStepChanged(s: TUninstallStep);
var d: String;
begin
  if s <> usPostUninstall then exit;
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'HD2Hotkeys');
  d := ExpandConstant('{userappdata}\HD2Hotkeys');
  if DirExists(d) and (SuppressibleMsgBox('要連你的設定一起刪掉嗎？' + #13#10#13#10 + '之後可能再裝，請選「否」。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
    DelTree(d, True, True, True);
end;
