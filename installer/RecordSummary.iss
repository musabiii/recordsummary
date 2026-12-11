#ifndef AppVersion
  #error AppVersion must be supplied by build.ps1.
#endif
#ifndef PublishDir
  #error PublishDir must be supplied by build.ps1.
#endif

#define AppName "RecordSummary"
#define AppExe "RecordSummary.exe"
#define AppUrl "https://github.com/musabiii/recordsummary"
#define StartupKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{49F9338E-4DB7-433B-BE3D-4ACEF885EEFA}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=musabiii
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\app.ico
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=bin
#ifdef FromVersion
OutputBaseFilename={#AppName}-{#AppVersion}-win-x64-from-{#FromVersion}-update
DisableDirPage=yes
#else
OutputBaseFilename={#AppName}-{#AppVersion}-win-x64-setup
#endif
Compression=lzma2/fast
SolidCompression=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.StartAtLogon=Запускать при входе в Windows (в трее)
english.StartAtLogon=Start at Windows sign-in (in the system tray)
#ifdef FromVersion
russian.WrongUpdateVersion=Этот пакет предназначен для RecordSummary {#FromVersion}. Скачайте полный установщик с GitHub.
english.WrongUpdateVersion=This update is for RecordSummary {#FromVersion}. Download the full installer from GitHub.
#endif

#ifndef FromVersion
[Tasks]
Name: "autostart"; Description: "{cm:StartAtLogon}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
#endif

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,\runtimes\vulkan\linux-x64\*"; Flags: ignoreversion recursesubdirs createallsubdirs

#ifndef FromVersion
[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Parameters: "--show"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Parameters: "--show"; WorkingDir: "{app}"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{autodesktop}\{#AppName}.lnk"; Tasks: not desktopicon

[Registry]
Root: HKCU; Subkey: "{#StartupKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"" --background"; Tasks: autostart
#endif

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--show"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
procedure DisableInstalledAutostart;
var
  Command, Executable: String;
begin
  if RegQueryStringValue(HKCU, '{#StartupKey}', '{#AppName}', Command) then
  begin
    Executable := '"' + ExpandConstant('{app}\{#AppExe}') + '"';
    if (CompareText(Command, Executable) = 0) or
       (CompareText(Command, Executable + ' --background') = 0) then
      RegDeleteValue(HKCU, '{#StartupKey}', '{#AppName}');
  end;
end;

#ifdef FromVersion
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  InstalledVersion: String;
begin
  Result := '';
  if not FileExists(ExpandConstant('{app}\unins000.exe')) or
     not GetVersionNumbersString(ExpandConstant('{app}\{#AppExe}'), InstalledVersion) or
     (InstalledVersion <> '{#FromVersion}.0') then
    Result := CustomMessage('WrongUpdateVersion');
end;
#else
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('autostart') then
    DisableInstalledAutostart;
end;
#endif

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    DisableInstalledAutostart;
end;
