[Setup]
AppId={{411A641A-FCF4-44A2-88A2-EF8BB64AF2BD}
AppName=DBI Modbus Slave
AppVersion={#ProductVersion}
VersionInfoVersion={#NumericVersion}
VersionInfoProductVersion={#NumericVersion}
AppPublisher=DBI
AppPublisherURL=https://dbivn.com/
DefaultDirName={autopf}\DBI Modbus Slave
DefaultGroupName=DBI Modbus Slave
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
SetupIconFile=..\src\DBI.ModbusSlave.App\App.ico
UninstallDisplayIcon={app}\DBI.ModbusSlave.App.exe
OutputDir=..\artifacts\installer
OutputBaseFilename=DBI-ModbusSlave-Setup-{#ProductVersion}
Compression=lzma2
SolidCompression=yes

[Files]
Source: "..\artifacts\publish\{#TargetRuntime}\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\artifacts\publish\{#TargetRuntime}\cli\*"; DestDir: "{app}\cli"; Flags: ignoreversion recursesubdirs

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; Flags: unchecked

[Icons]
Name: "{group}\DBI Modbus Slave"; Filename: "{app}\DBI.ModbusSlave.App.exe"
Name: "{autodesktop}\DBI Modbus Slave"; Filename: "{app}\DBI.ModbusSlave.App.exe"; Tasks: desktopicon

[Registry]
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\DBI.ModbusSlave.App.exe"; ValueType: string; ValueData: "{app}\DBI.ModbusSlave.App.exe"; Flags: uninsdeletekey
