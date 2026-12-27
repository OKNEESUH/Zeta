; Zeta Windows User-Mode Installer (Inno Setup 6)
; All paths and version metadata are injected via ISCC /D defines; no machine-local paths.

#ifndef AppVersion
#define AppVersion "0.0.6"
#endif
#ifndef BuildNumber
  #error "BuildNumber must be provided via /DBuildNumber=..."
#endif
#ifndef SourceDir
  #error "SourceDir must be provided via /DSourceDir=..."
#endif
#ifndef OutputDir
  #error "OutputDir must be provided via /DOutputDir=..."
#endif
#ifndef OutputBaseFilename
  #error "OutputBaseFilename must be provided via /DOutputBaseFilename=..."
#endif

[Setup]
AppId={{8E74A2B1-5C19-4F3A-9D82-6B01E4C92710}
AppName=仓鼠站
AppVersion={#AppVersion}
AppVerName=仓鼠站 v{#AppVersion}
AppPublisher=仓鼠站项目
AppPublisherURL=https://github.com/OKNEESUH/Zeta
AppSupportURL=https://github.com/OKNEESUH/Zeta/issues
DefaultDirName={autopf}\Zeta
DefaultGroupName=仓鼠站
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
LicenseFile={#SourceDir}\assets\LICENSE
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
SetupIconFile={#SourceDir}\Branding\app.ico
UninstallDisplayIcon={app}\Branding\app-{#AppVersion}-{#BuildNumber}.ico
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "brave"; Description: "同时安装 Brave 浏览器（安装包已内置）"; Flags: checkedonce; Check: NeedsBrave

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\Branding\app.ico"; DestDir: "{app}\Branding"; DestName: "app-{#AppVersion}-{#BuildNumber}.ico"; Flags: ignoreversion
#ifdef BraveInstaller
Source: "{#BraveInstaller}"; DestDir: "{tmp}"; Flags: deleteafterinstall ignoreversion
#endif

[Icons]
Name: "{group}\仓鼠站"; Filename: "{app}\Zeta.exe"; IconFilename: "{app}\Branding\app-{#AppVersion}-{#BuildNumber}.ico"
Name: "{autodesktop}\仓鼠站"; Filename: "{app}\Zeta.exe"; IconFilename: "{app}\Branding\app-{#AppVersion}-{#BuildNumber}.ico"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{group}\仓鼠站.lnk"
Type: files; Name: "{autodesktop}\仓鼠站.lnk"
Type: files; Name: "{autoprograms}\Zeta\Zeta.lnk"
Type: files; Name: "{autodesktop}\Zeta.lnk"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Zeta\downloads"; Check: ShouldDeleteDownloads

[Run]
#ifdef BraveInstaller
Filename: "{tmp}\BraveBrowserStandaloneSilentSetup.exe"; Parameters: "/silent /install"; StatusMsg: "正在安装 Brave 浏览器..."; Flags: waituntilterminated runhidden; Tasks: brave
#endif
Filename: "{app}\Zeta.exe"; Description: "启动仓鼠站"; Flags: nowait postinstall skipifsilent

[Code]
var
  DeleteDownloadsOnUninstall: Boolean;

function BraveInstallPath(): String;
var
  Candidate: String;
begin
  Candidate := ExpandConstant('{localappdata}\BraveSoftware\Brave-Browser\Application\brave.exe');
  if FileExists(Candidate) Then
  begin
    Result := Candidate;
    Exit;
  end;
  Candidate := ExpandConstant('{pf}\BraveSoftware\Brave-Browser\Application\brave.exe');
  if FileExists(Candidate) Then
  begin
    Result := Candidate;
    Exit;
  end;
  Candidate := ExpandConstant('{pf32}\BraveSoftware\Brave-Browser\Application\brave.exe');
  if FileExists(Candidate) Then
  begin
    Result := Candidate;
    Exit;
  end;
  Result := '';
end;

function NeedsBrave(): Boolean;
begin
  Result := BraveInstallPath() = '';
end;

function ShouldDeleteDownloads(): Boolean;
begin
  Result := DeleteDownloadsOnUninstall;
end;

function InitializeUninstall(): Boolean;
var
  Form: TSetupForm;
  Description: TNewStaticText;
  DeleteDownloadsCheck: TNewCheckBox;
  ContinueButton: TNewButton;
  CancelButton: TNewButton;
begin
  DeleteDownloadsOnUninstall := False;
  Result := True;
  if UninstallSilent then Exit;

  Form := CreateCustomForm(460, 190, False, False);
  try
    Form.Caption := '卸载仓鼠站';
    Form.CenterOnShow := True;

    Description := TNewStaticText.Create(Form);
    Description.Parent := Form;
    Description.Left := ScaleX(16);
    Description.Top := ScaleY(14);
    Description.Width := Form.ClientWidth - ScaleX(32);
    Description.Height := ScaleY(58);
    Description.WordWrap := True;
    Description.Caption := '默认会保留下载内容。勾选后会在卸载时永久删除本机默认下载目录中的文件；账号、设置和其他本地数据会保留。';

    DeleteDownloadsCheck := TNewCheckBox.Create(Form);
    DeleteDownloadsCheck.Parent := Form;
    DeleteDownloadsCheck.Left := ScaleX(16);
    DeleteDownloadsCheck.Top := ScaleY(82);
    DeleteDownloadsCheck.Width := Form.ClientWidth - ScaleX(32);
    DeleteDownloadsCheck.Height := ScaleY(24);
    DeleteDownloadsCheck.Caption := '删除应用默认下载内容';
    DeleteDownloadsCheck.Checked := False;

    ContinueButton := TNewButton.Create(Form);
    ContinueButton.Parent := Form;
    ContinueButton.Caption := '继续卸载';
    ContinueButton.Width := ScaleX(104);
    ContinueButton.Height := ScaleY(28);
    ContinueButton.Left := Form.ClientWidth - ScaleX(228);
    ContinueButton.Top := Form.ClientHeight - ScaleY(44);
    ContinueButton.ModalResult := mrOk;
    ContinueButton.Default := True;

    CancelButton := TNewButton.Create(Form);
    CancelButton.Parent := Form;
    CancelButton.Caption := '取消';
    CancelButton.Width := ScaleX(104);
    CancelButton.Height := ScaleY(28);
    CancelButton.Left := Form.ClientWidth - ScaleX(116);
    CancelButton.Top := Form.ClientHeight - ScaleY(44);
    CancelButton.ModalResult := mrCancel;
    CancelButton.Cancel := True;

    Form.ActiveControl := DeleteDownloadsCheck;
    if Form.ShowModal() = mrOk then
      DeleteDownloadsOnUninstall := DeleteDownloadsCheck.Checked
    else
      Result := False;
  finally
    Form.Free();
  end;
end;
