#ifndef AppVersion
  #error AppVersion must be supplied by package-windows.ps1
#endif
[Setup]
AppId={{99D932E2-D23E-48B9-83D0-BA8F3819EB71}
AppName=HisabERP
AppVersion={#AppVersion}
AppPublisher=EngineerSquare
DefaultDirName={localappdata}\Programs\HisabPro
DefaultGroupName=HisabERP
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#SetupOutputDir}
OutputBaseFilename=HisabPro-Setup-x64
SetupIconFile=..\..\src\HisabPro.Desktop\Assets\hisabpro-app.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\HisabPro.Desktop.exe
CloseApplications=yes

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\HisabERP"; Filename: "{app}\HisabPro.Desktop.exe"

[Run]
Filename: "{app}\HisabPro.Desktop.exe"; Description: "Open HisabERP"; Flags: nowait postinstall skipifsilent

