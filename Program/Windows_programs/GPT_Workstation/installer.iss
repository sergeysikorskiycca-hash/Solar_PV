#define AppName "GPT Workstation"
#define AppVersion "0.1.0"
#define AppPublisher "GPT Workstation"

[Setup]
AppId={{8E5C8D35-0E8A-4E0C-9C83-6D78A82E9C10}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\GPT Workstation
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
OutputDir=installer-output
OutputBaseFilename=GPT_Workstation_Setup
SetupLogging=yes
WizardStyle=modern
Compression=lzma2/fast
UninstallDisplayIcon={app}\GPT_Workstation.exe
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Dirs]
Name: "{app}\Data"; Flags: uninsneveruninstall

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "Data\*"

[Icons]
Name: "{autoprograms}\GPT Workstation"; Filename: "{app}\GPT_Workstation.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\GPT Workstation"; Filename: "{app}\GPT_Workstation.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\GPT_Workstation.exe"; Description: "Launch GPT Workstation"; Flags: postinstall nowait skipifsilent
