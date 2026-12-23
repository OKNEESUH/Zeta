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

[Run]
#ifdef BraveInstaller
Filename: "{tmp}\BraveBrowserStandaloneSilentSetup.exe"; Parameters: "/silent /install"; StatusMsg: "正在安装 Brave 浏览器..."; Flags: waituntilterminated runhidden; Tasks: brave
#endif
Filename: "{app}\Zeta.exe"; Description: "启动仓鼠站"; Flags: nowait postinstall skipifsilent

[Code]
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
