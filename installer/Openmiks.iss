; Inno Setup script for Openmiks. Build with installer\build-installer.ps1, which publishes
; the app first and passes its version and output folder:
;   ISCC.exe /DAppVersion=0.1.0 /DSourceDir=..\artifacts\publish installer\Openmiks.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif

[Setup]
; Keep this AppId for every release: it is how an update finds (and replaces) the old install.
AppId={{6F1C2B7A-4D3E-4E8B-9A51-0E5C7D2F9B13}
AppName=Openmiks
AppVersion={#AppVersion}
AppVerName=Openmiks {#AppVersion}
AppPublisher=Openmiks
AppPublisherURL=https://github.com/hulkganteng/openmiks
AppSupportURL=https://github.com/hulkganteng/openmiks/issues
AppUpdatesURL=https://github.com/hulkganteng/openmiks/releases
DefaultDirName={autopf}\Openmiks
DefaultGroupName=Openmiks
DisableProgramGroupPage=yes
; Installs for all users (admin) or, when the user picks it, only for themselves without admin.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\artifacts
OutputBaseFilename=Openmiks-Setup-{#AppVersion}-x64
SetupIconFile=..\Assets\openmiks_icon.ico
UninstallDisplayIcon={app}\Openmiks.exe
InfoAfterFile=BACA-SAYA.txt
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\Openmiks.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\Assets\*"; DestDir: "{app}\Assets"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist
Source: "{#SourceDir}\Titles\*"; DestDir: "{app}\Titles"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist
Source: "{#SourceDir}\VirtualSets\*"; DestDir: "{app}\VirtualSets"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist
Source: "BACA-SAYA.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Openmiks"; Filename: "{app}\Openmiks.exe"
Name: "{autoprograms}\Baca Saya (Openmiks)"; Filename: "{app}\BACA-SAYA.txt"
Name: "{autodesktop}\Openmiks"; Filename: "{app}\Openmiks.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Openmiks.exe"; Description: "{cm:LaunchProgram,Openmiks}"; Flags: nowait postinstall skipifsilent
