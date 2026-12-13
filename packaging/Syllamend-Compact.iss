#ifndef AppVersion
#define AppVersion "0.9.0"
#endif
#ifndef BundleDir
  #define BundleDir "..\dist-native\Syllamend"
#endif
[Setup]
AppId={{E7154787-0A29-47F9-AC3F-031CA0F2C83A}
AppName=Syllamend
AppVersion={#AppVersion}
AppPublisher=MatSoftAI
AppPublisherURL=https://github.com/suroviimustang-ai/Syllamend
AppUpdatesURL=https://github.com/suroviimustang-ai/Syllamend/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Syllamend
DefaultGroupName=Syllamend
UsePreviousGroup=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\release-native
OutputBaseFilename=Syllamend-{#AppVersion}-windows-x64
SetupIconFile=..\assets\syllamend.ico
UninstallDisplayIcon={app}\Syllamend.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
LanguageDetectionMethod=none

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#BundleDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Syllamend"; Filename: "{app}\Syllamend.exe"
Name: "{autodesktop}\Syllamend"; Filename: "{app}\Syllamend.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Syllamend.exe"; Description: "{cm:LaunchProgram,Syllamend}"; Flags: nowait postinstall skipifsilent

#include "Syllamend-Upgrade.iss"
