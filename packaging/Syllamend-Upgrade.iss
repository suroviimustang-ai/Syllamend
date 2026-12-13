; Retire only old launchers when updating an existing VoxLoom installation in place.
[InstallDelete]
Type: files; Name: "{app}\VoxLoom.exe"; Check: UpgradingVoxLoom
Type: files; Name: "{userprograms}\VoxLoom Studio\VoxLoom Studio.lnk"; Check: UpgradingVoxLoom
Type: dirifempty; Name: "{userprograms}\VoxLoom Studio"; Check: UpgradingVoxLoom
Type: files; Name: "{userdesktop}\VoxLoom Studio.lnk"; Check: UpgradingVoxLoom

[Code]
function UpgradingVoxLoom(): Boolean;
var
  DisplayName, InstallDir: String;
  UninstallKey: String;
begin
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{E7154787-0A29-47F9-AC3F-031CA0F2C83A}_is1';
  Result := RegQueryStringValue(HKCU, UninstallKey, 'DisplayName', DisplayName)
    and (Pos('VoxLoom Studio', DisplayName) = 1)
    and RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', InstallDir)
    and (CompareText(RemoveBackslashUnlessRoot(InstallDir), ExpandConstant('{app}')) = 0);
end;
