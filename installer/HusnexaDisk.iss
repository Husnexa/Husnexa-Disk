; Husnexa Disk installer (Inno Setup 6). Build it with:  .\scripts\build.ps1 -Installer
; AppName, AppGuid and Source are only given from outside to try an update beside the real app.
#ifndef AppName
  #define AppName "Husnexa Disk"
#endif
#ifndef AppGuid
  #define AppGuid "7D2C1E5B-3A64-4F0E-9B57-6C1D8F20A9E3"
#endif
#ifndef Source
  #define Source "..\publish\small\HusnexaDisk.exe"
#endif
#define Maker   "M. Husnan"
#ifndef AppVersion
  #define AppVersion "1.14.0"
#endif

[Setup]
; Keep this GUID forever: a newer installer finds the older install by it.
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#Maker}
AppPublisherURL=https://github.com/Husnexa
AppCopyright=Copyright (C) 2026 {#Maker}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
; For the current user, without an administrator prompt; "all users" can be chosen.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=HusnexaDisk-Setup-{#AppVersion}
SetupIconFile=..\src\HusnexaDisk\Assets\icon.ico
UninstallDisplayIcon={app}\HusnexaDisk.exe
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#Maker}
VersionInfoDescription={#AppName} Setup

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Files]
Source: "{#Source}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\HusnexaDisk.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\HusnexaDisk.exe"; Tasks: desktopicon

#if AppName == "Husnexa Disk"
[Registry]
; The check for full drives, when it was switched on in the app, must not stay behind.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Husnexa Disk"; Flags: dontcreatekey uninsdeletevalue
; The same for "Scan with Husnexa Disk" in the right-click menu.
Root: HKCU; Subkey: "Software\Classes\Directory\shell\HusnexaDisk"; ValueType: none; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Drive\shell\HusnexaDisk"; ValueType: none; Flags: dontcreatekey uninsdeletekey
#endif

[Run]
; The app updates itself with a silent setup and wants to be opened again.
Filename: "{app}\HusnexaDisk.exe"; Flags: nowait runasoriginaluser; Check: OpenApp
Filename: "{app}\HusnexaDisk.exe"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent
; The undo list in %LOCALAPPDATA%\Husnexa Disk stays when the app is uninstalled.

[Code]
{ The app needs the .NET Desktop Runtime. When this PC has none, it is fetched from Microsoft, about 60 MB, and
  installed by Microsoft's own setup, which Windows asks about. TestDownload is only for trying that out. }
#ifdef TestDownload
  #define RuntimeUrl "https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json"
#else
  #define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"
#endif

var
  Download: TDownloadWizardPage;

function OpenApp: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:OPENAPP|0}') = '1');
end;

function HasRuntime: Boolean;
var
  Found: TFindRec;
  Folder: String;
begin
  Result := False;
#ifndef TestDownload
  Folder := ExpandConstant('{commonpf64}\dotnet\');
  if IsArm64 then Folder := Folder + 'x64\';
  if FindFirst(Folder + 'shared\Microsoft.WindowsDesktop.App\*', Found) then
  try
    repeat
      if StrToIntDef(Copy(Found.Name, 1, Pos('.', Found.Name) - 1), 0) >= 8 then Result := True;
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
#endif
end;

procedure InitializeWizard;
begin
  Download := CreateDownloadPage('Getting .NET from Microsoft', 'Husnexa Disk needs the .NET Desktop Runtime, which this PC does not have yet.', nil);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if HasRuntime then Exit;
  Download.Clear;
  Download.Add('{#RuntimeUrl}', 'dotnet-runtime.exe', '');
  Download.Show;
  try
    try
      Download.Download;
#ifdef TestDownload
      Log('Test: download worked');
#else
      if not ShellExec('', ExpandConstant('{tmp}\dotnet-runtime.exe'), '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code) then
        Log('The .NET setup did not start: ' + SysErrorMessage(Code));
      if Code = 3010 then NeedsRestart := True;
#endif
    except
      Log('The .NET download failed: ' + GetExceptionMessage);
    end;
  finally
    Download.Hide;
  end;
  if HasRuntime then NeedsRestart := False
  else Result := 'The .NET Desktop Runtime could not be installed. Get it from https://dotnet.microsoft.com/download/dotnet/10.0 and start this setup again, or use the portable version of Husnexa Disk, which needs no .NET.';
end;
