#ifndef AppVersion
  #define AppVersion "1.0.2"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\app"
#endif

[Setup]
AppId={{8F3B9F02-2C9E-4B1B-9E88-7E6D4A1F1001}
AppName=Open Space
AppVersion={#AppVersion}
AppPublisher=Open Space Contributors
AppPublisherURL=https://github.com/giorgiopennisi/open-space
AppSupportURL=https://github.com/giorgiopennisi/open-space/issues
AppUpdatesURL=https://github.com/giorgiopennisi/open-space/releases
DefaultDirName={localappdata}\Programs\Open Space
DefaultGroupName=Open Space
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=OpenSpace-Setup-{#AppVersion}-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE
UninstallDisplayIcon={app}\OpenSpace.App.exe

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Open Space"; Filename: "{app}\OpenSpace.App.exe"
Name: "{autodesktop}\Open Space"; Filename: "{app}\OpenSpace.App.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OpenSpace.App.exe"; Description: "{cm:LaunchProgram,Open Space}"; Flags: nowait postinstall skipifsilent
