; Inno Setup 6 script for the Neptune Launcher Windows installer.
; Build from the repository root after publishing:
;   dotnet publish src/NeptuneLauncher -c Release -r win-x64 --self-contained true -o dist/windows/publish
;   ISCC.exe /DMyAppVersion=0.6.11 installer\windows\neptune-launcher.iss

#ifndef MyAppVersion
  #define MyAppVersion "0.6.11"
#endif

#define MyAppName "Neptune Launcher"
#define MyAppPublisher "Neptune Launcher contributors"
#define MyAppURL "https://github.com/haxygame-coding/Neptune-Launcher"
#define MyAppExeName "NeptuneLauncher.exe"
#define PublishDir "..\..\dist\windows\publish"

[Setup]
AppId={{88874a0d-7e98-4dac-8f26-5c24be2cc99b}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersion}.0
VersionInfoTextVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoDescription=Installer for {#MyAppName}
VersionInfoCompany={#MyAppPublisher}
VersionInfoCopyright=MIT License. Not affiliated with, endorsed by or sponsored by Mojang Studios or Microsoft.
DefaultDirName={autopf}\Neptune Launcher
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
LicenseFile=TERMS.txt
InfoBeforeFile=LEGAL.txt
WizardStyle=modern
WizardImageFile=assets\wizard-large.bmp
WizardSmallImageFile=assets\wizard-small.bmp
SetupIconFile=..\..\Neptune-Launcher-Brand-Pack\icons\installer\neptune-launcher-installer.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
OutputDir=..\..\dist\windows
OutputBaseFilename=NeptuneLauncher-{#MyAppVersion}-win-x64-setup
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
RestartApplications=no
MinVersion=10.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\TERMS.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\..\LEGAL.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall
