; Astetrisk 一键安装包（Inno Setup 6）
; 由 installer\build.ps1 调用，版本号通过 /DAppVersion 传入。
;
; 设计目标：双击 → 直接装 → 装完自动启动，中间不需要点任何"下一步"。
; 缺 .NET 10 桌面运行时时自动下载并静默安装，失败才弹提示。

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#define AppName "Λstetrisk"
#define AppFolder "Astetrisk"
#define AppPublisher "Anmin"
#define AppExeName "Astetrisk.exe"
#define PublishDir "..\dist\publish"

[Setup]
; 换名字时换一个 AppId，装到一个干净的新目录（不会和旧的 ALTETR 混在一起）
AppId={{3B8D2C71-5E44-4A9E-B0F1-2A7C9E6D4B33}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppFolder}
DefaultGroupName={#AppName}
OutputDir=..\dist
OutputBaseFilename=Astetrisk-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes

; —— 和游戏一样的暗色：强制 dark 外观，背景用 Catppuccin 的 crust 色 ——
WizardStyle=modern dark includetitlebar hidebevels
WizardBackColor=#11111b
WizardBackColorDynamicDark=#11111b
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#AppExeName}
SetupIconFile=..\src\Astetrisk.App\app.ico
WizardSmallImageFile=assets\wizard-small.png
WindowResizable=no
AllowNoIcons=no
CloseApplications=yes
RestartApplications=no

; —— 一键安装：把所有向导页都关掉，只剩进度条 ——
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes

; 按用户安装，装到 %LOCALAPPDATA%\Programs\Astetrisk，不需要管理员权限。
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=

[Messages]
SetupAppTitle=Λstetrisk
SetupWindowTitle=Λstetrisk 安装程序
UninstallAppFullTitle=卸载 Astetrisk
UninstallAppTitle=卸载 Astetrisk

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "{#PublishDir}\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\Assets\*"; DestDir: "{app}\Assets"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"

[Run]
Filename: "{app}\{#AppExeName}"; Flags: nowait

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Assets"

[Code]
const
  { aka.ms 的通道链接永远指向 10.0 最新的补丁版。 }
  DotNetUrl = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe';

function URLDownloadToFile(pCaller: Longint; szURL: String; szFileName: String;
  dwReserved: Longint; lpfnCB: Longint): Longint;
  external 'URLDownloadToFileW@urlmon.dll stdcall';

function Version10ExistsIn(const BaseDir: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(BaseDir + '\10.*', FindRec) then
  begin
    Result := True;
    FindClose(FindRec);
  end;
end;

function IsDotNetDesktopRuntimeInstalled: Boolean;
begin
  Result :=
    Version10ExistsIn(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App')) or
    Version10ExistsIn(ExpandConstant('{commonpf32}\dotnet\shared\Microsoft.WindowsDesktop.App')) or
    Version10ExistsIn(ExpandConstant('{localappdata}\Microsoft\dotnet\shared\Microsoft.WindowsDesktop.App')) or
    Version10ExistsIn(ExpandConstant('{localappdata}\dotnet\shared\Microsoft.WindowsDesktop.App'));
end;

procedure SetStatus(const Text: String);
begin
  { 进度页不一定已经创建好，调用失败也不影响安装。 }
  try
    WizardForm.StatusLabel.Caption := Text;
  except
  end;
end;

{ 需要一个可用的 .NET 10 桌面运行时；没有就下载 + 静默安装。 }
function EnsureDotNetRuntime: Boolean;
var
  Target: String;
  DownloadResult: Longint;
  ResultCode: Integer;
begin
  Result := True;
  if IsDotNetDesktopRuntimeInstalled then Exit;

  Target := ExpandConstant('{tmp}\windowsdesktop-runtime-10-win-x64.exe');

  if not FileExists(Target) then
  begin
    SetStatus('正在下载 .NET 10 桌面运行时（约 55 MB）...');
    DownloadResult := URLDownloadToFile(0, DotNetUrl, Target, 0, 0);

    if (DownloadResult <> 0) or (not FileExists(Target)) then
    begin
      MsgBox('无法自动下载 .NET 10 桌面运行时。' + #13#10#13#10 +
             '请手动安装后重新运行本安装包：' + #13#10 +
             'https://dotnet.microsoft.com/download/dotnet/10.0',
             mbCriticalError, MB_OK);
      Result := False;
      Exit;
    end;
  end;

  SetStatus('正在安装 .NET 10 桌面运行时...');

  { 运行时安装程序需要管理员权限：先直接执行，失败再走一次 UAC。 }
  if Exec(Target, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := (ResultCode = 0) or (ResultCode = 3010)
  else
    Result := ShellExec('runas', Target, '/install /quiet /norestart', '',
                        SW_HIDE, ewWaitUntilTerminated, ResultCode)
              and ((ResultCode = 0) or (ResultCode = 3010));

  if (not Result) and (not IsDotNetDesktopRuntimeInstalled) then
  begin
    MsgBox('安装 .NET 10 桌面运行时失败。' + #13#10#13#10 +
           '请手动安装后重新运行本安装包：' + #13#10 +
           'https://dotnet.microsoft.com/download/dotnet/10.0',
           mbCriticalError, MB_OK);
  end
  else
  begin
    Result := True;
  end;
end;

{ AllPages 全关掉时 Inno 会强制显示"准备安装"页（文档里写明的行为）。
  这里把它的文案改成我们自己的，然后立刻按下"安装"——用户双击就看到进度条。 }
procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpReady then
  begin
    { 全部向导页关掉后这一页是强制出现的：把文案改成"马上开始"，
      再直接按下去，用户就只会看到一闪而过的提示和进度条。 }
    try
      WizardForm.PageDescriptionLabel.Caption := '安装 Λstetrisk';
      WizardForm.ReadyLabel.Caption := '正在准备安装，马上开始。';
    except
    end;

    WizardForm.NextButton.OnClick(WizardForm.NextButton);
  end
  else if CurPageID = wpInstalling then
  begin
    try
      WizardForm.StatusLabel.Caption := '正在安装 Λstetrisk...';
      { 把进度条染成主题的青色（#94e2d5）。自定义样式会自己绘制，消息被忽略也无妨。 }
      SendMessage(WizardForm.ProgressGauge.Handle, $0409, 0, $94E2D5);
      SendMessage(WizardForm.ProgressGauge.Handle, $2001, 0, $11111B);
    except
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if EnsureDotNetRuntime then
    Result := ''
  else
    Result := '缺少 .NET 10 桌面运行时，安装已中止。';
end;
