; Invoke build-offline.ps1 to generate a validated model list or an empty compact include.
#ifndef ModelList
  #error Run build-offline.ps1 to generate the validated model include.
#endif
#define ProductName "Syllamend Avalonia"
#define Launcher "app\Syllamend.Avalonia.exe"

[Setup]
AppId={{163FC85C-4EC5-4DAA-9425-0B4A6DB66504}
AppName={#ProductName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}.0
AppPublisher=MatSoftAI
DefaultDirName={localappdata}\Programs\Syllamend-Avalonia
DefaultGroupName={#ProductName}
PrivilegesRequired=lowest
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
AllowNoIcons=yes
WizardStyle=modern
SetupIconFile=..\..\..\assets\syllamend.ico
UninstallDisplayIcon={app}\{#Launcher}
OutputDir=..\..\release
OutputBaseFilename=Syllamend-Avalonia-Setup-{#AppVersion}-Offline-win-x64
Compression=lzma2/fast
SolidCompression=yes
LZMANumBlockThreads=4
DiskSpanning=no
CloseApplications=yes
RestartApplications=no
LanguageDetectionMethod=none
UsePreviousLanguage=no
ShowLanguageDialog=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#BundleRoot}\app\*"; DestDir: "{app}\app"; Excludes: "*.pdb,*.log"; Flags: ignoreversion recursesubdirs
Source: "{#BundleRoot}\engine\*"; DestDir: "{app}\engine"; Excludes: "\_internal\models\*,\_internal\assets\benchmarks\*,\_internal\assets\screenshots\*,*.log,*.pdb,*.pyc"; Flags: ignoreversion recursesubdirs
Source: "{#BundleRoot}\demo\Voice in noise.wav"; DestDir: "{app}\demo"; Flags: ignoreversion
Source: "{#BundleRoot}\demo\Stereo test.wav"; DestDir: "{app}\demo"; Flags: ignoreversion
Source: "{#BundleRoot}\demo\deepfilter.npy"; DestDir: "{app}\demo"; Flags: ignoreversion
Source: "{#BundleRoot}\demo\source.npy"; DestDir: "{app}\demo"; Flags: ignoreversion
Source: "{#BundleRoot}\demo\transcript.json"; DestDir: "{app}\demo"; Flags: ignoreversion
Source: "..\..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
#include ModelList

[Icons]
Name: "{group}\{#ProductName}"; Filename: "{app}\{#Launcher}"; WorkingDir: "{app}\app"
Name: "{autodesktop}\{#ProductName}"; Filename: "{app}\{#Launcher}"; WorkingDir: "{app}\app"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Launcher}"; WorkingDir: "{app}\app"; Description: "{cm:LaunchProgram,{#ProductName}}"; Flags: nowait postinstall skipifsilent
