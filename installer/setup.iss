; BluetoothEditor Installer — Inno Setup Script
; Requires Inno Setup 6+: https://jrsoftware.org/isdl.php

#define MyAppName "BluetoothEditor"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Ofek"
#define MyAppURL ""
#define MyAppExeName "BluetoothEditor.exe"
#define PublishDir "..\publish-portable-fdd"

[Setup]
AppId={{B7E3F2A1-4D6C-4E8F-9A2B-1C3D5E7F9A0B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\installer-output
OutputBaseFilename=BluetoothEditor-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
UninstallDisplayName={#MyAppName}
; Uncomment and set path if you have a custom icon:
; SetupIconFile=..\assets\app.ico

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startupentry"; Description: "Start with Windows (launch minimized to tray)"; GroupDescription: "Startup:"

[Files]
; Main application
Source: "{#PublishDir}\BluetoothEditor.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.pdb"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion

; Elevated helper
Source: "{#PublishDir}\BluetoothEditor.ElevatedHelper.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.ElevatedHelper.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.ElevatedHelper.pdb"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.ElevatedHelper.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\BluetoothEditor.ElevatedHelper.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion

; Dependencies
Source: "{#PublishDir}\CommunityToolkit.Mvvm.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\Microsoft.Windows.SDK.NET.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\WinRT.Runtime.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.Asio.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.Midi.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.Wasapi.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.WinForms.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\NAudio.WinMM.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\System.Diagnostics.EventLog.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\System.ServiceProcess.ServiceController.dll"; DestDir: "{app}"; Flags: ignoreversion
; WMI — how the elevated helper locates the Bluetooth radio (System.CodeDom is its dependency)
Source: "{#PublishDir}\System.Management.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\System.CodeDom.dll"; DestDir: "{app}"; Flags: ignoreversion

; Runtime-specific assemblies
Source: "{#PublishDir}\runtimes\win\lib\net9.0\*"; DestDir: "{app}\runtimes\win\lib\net9.0"; Flags: ignoreversion recursesubdirs

; Custom icons live in {userappdata}\BluetoothEditor\Icons — the app creates it on first run.
; They used to sit under {app}, which a standard user cannot write to and which upgrades wipe.

[Icons]
; Start menu
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
; Desktop
Name: "{commondesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Start with Windows (only if the user checked the startup task).
; --minimized is what actually makes it launch to the tray instead of showing the window.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: startupentry

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Kill the app before uninstalling
Filename: "taskkill"; Parameters: "/F /IM BluetoothEditor.exe"; Flags: runhidden; RunOnceId: "KillApp"

[Code]
// Check if the .NET 9 Desktop Runtime is installed.
// findstr treats a space-separated pattern as several alternatives, so the search string has to be
// passed with /C: — otherwise "Microsoft.WindowsDesktop.App 9." also matches a .NET 8 install.
function IsDotNet9Installed(): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec('dotnet', '--list-runtimes', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
  if Result then
  begin
    Result := Exec('cmd', '/c dotnet --list-runtimes | findstr /C:"Microsoft.WindowsDesktop.App 9."', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not IsDotNet9Installed() then
  begin
    if MsgBox('BluetoothEditor requires the .NET 9 Desktop Runtime, which was not found on this system.' + #13#10 + #13#10 +
              'Would you like to continue anyway? (You can install the runtime from https://dotnet.microsoft.com/download/dotnet/9.0)',
              mbConfirmation, MB_YESNO) = IDNO then
    begin
      Result := False;
    end;
  end;
end;

// Kill running instances before install
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssInstall then
  begin
    Exec('taskkill', '/F /IM BluetoothEditor.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

// Offer to clear settings and custom icons on uninstall; keeping them by default means an
// uninstall/reinstall cycle doesn't lose the user's rotation, hotkeys, and aliases.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\BluetoothEditor');
    if DirExists(DataDir) then
    begin
      if MsgBox('Also remove your BluetoothEditor settings and custom icons?' + #13#10 + #13#10 +
                DataDir, mbConfirmation, MB_YESNO) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
