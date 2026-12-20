; YMM4 Launcher のインストーラー（Inno Setup 6）
; ISCC.exe /DAppVersion=0.1.0 /DSourceDir=<publish の出力先> /DArch=x64 /DOutputDir=<出力先> installer\YMM4Launcher.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #error SourceDir を指定してください（dotnet publish の出力先）
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "YMM4 Launcher"
#define AppExe "YMM4Launcher.exe"
#define AppUrl "https://github.com/CreamDevelopers/ymm4-launcher"

[Setup]
; アップグレード時に同じアプリとして扱うためのID。変えないこと
AppId={{6B0F2B1E-6E0A-4C55-9C7B-3D1E5B9A4F21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=YMM4 Launcher contributors
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
DefaultDirName={autopf}\YMM4 Launcher
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; 管理者権限がなくても入れられるようにし、入れる人がどちらかを選べるようにする
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename=YMM4Launcher-{#AppVersion}-{#Arch}-setup
SetupIconFile=..\src\YMM4Launcher\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#AppExe}
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
MinVersion=10.0.17763
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

; 登録したYMM4の一覧や設定（%LOCALAPPDATA%\YMM4Launcher）は、アンインストールしても残す。YMM4本体とプラグインには触れない
