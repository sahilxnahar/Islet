; Islet — per-user Windows installer.
;
; Built by packaging\publish.ps1, which passes the version and the publish folder
; in. To build it by hand:
;
;   iscc /DAppVersion=0.1.0 /DSourceDir="..\out\Islet-0.1.0-win-x64" packaging\installer\Islet.iss
;
; Why Inno Setup and not WiX: packaging\README.md, "Why Inno Setup".
;
; The one rule this script must never break: %APPDATA%\Islet holds the user's
; replacement list, clipboard history, settings and log. Nothing here writes to it,
; and nothing here deletes it. Uninstalling Islet removes the program, not the
; user's data. Search this file for APPDATA before changing anything.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\out\Islet-" + AppVersion + "-win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define AppName        "Islet"
#define AppPublisher   "Sahil Nahar"
#define AppUrl         "https://github.com/sahilxnahar/Islet"
#define AppExeName     "Islet.exe"

; A stable identity for the lifetime of the product. Changing it makes Windows
; treat the next release as a different program: a second Add/Remove Programs
; entry, a second install folder, and winget losing track of the package. It is
; also the ProductCode winget matches on, as "{<this GUID>}_is1".
;
; The doubled opening brace is required, not a typo. Inno reads "{" as the start of
; a constant like {app}, so a bare "{4D4EBC71-...}" does not compile — it fails with
; Unknown constant "4D4EBC71-D8C5-4753-ACBF-1A7D95C98783". "{{" is the escape for a
; literal "{", and the AppId that reaches the registry is the single-brace GUID. The
; uninstall key really is {4D4EBC71-D8C5-4753-ACBF-1A7D95C98783}_is1, which is what
; the winget manifest's ProductCode and Islet's own updater both look for.
#define AppId          "{{4D4EBC71-D8C5-4753-ACBF-1A7D95C98783}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
LicenseFile=..\..\LICENSE

; ---------------------------------------------------------------------------
; Per-user, and only per-user.
;
; "lowest" means Setup never requests elevation, so there is no UAC prompt and no
; "Unknown publisher" yellow banner on an unsigned build. Everything it writes
; lands under the user's own profile: the program in %LOCALAPPDATA%\Programs\Islet
; and the Add/Remove Programs entry in HKCU.
;
; This matches what the app itself promises — app.manifest is asInvoker and the
; README says "No administrator rights, ever". An installer that asked for
; administrator would be the only part of Islet that did.
;
; PrivilegesRequiredOverridesAllowed is deliberately left unset. Allowing an
; all-users install would mean two possible install locations, an HKLM uninstall
; entry winget would have to disambiguate, and a per-machine copy that the app's
; own updater could not replace without elevation.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes

; 1809 is the floor the app enforces at runtime (WindowsVersion.IsSupported) and
; the floor Directory.Build.props sets. Stopping here is friendlier than letting
; someone install it and meet a message box.
MinVersion=10.0.17763

; The publish is win-x64. x64compatible also covers Windows on Arm, which runs
; x64 through emulation — slower, but it runs, and refusing to install would be
; worse than being slow.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; ---------------------------------------------------------------------------
; Replacing a running Islet.
;
; CloseApplications uses the Restart Manager to find what is holding files in the
; install folder and ask it to close. With /SILENT /CLOSEAPPLICATIONS that happens
; without a prompt, which is what the in-app updater needs.
;
; AppMutex is deliberately NOT set to Local\Islet.SingleInstance. It would give a
; nicer message on an interactive install, but a silent install with the mutex held
; aborts, and that is exactly the case the updater has to survive.
CloseApplications=yes
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no

OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\..\assets\icon.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

; An upgrade keeps the folder and the tick-boxes the user chose last time, so
; "start with Windows" survives an update instead of silently turning itself off.
UsePreviousAppDir=yes
UsePreviousTasks=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
; Unchecked by default. Islet is a tray app and most people will want it at login,
; but turning that on is the user's decision to make, not the installer's.
Name: "startupicon"; Description: "Start {#AppName} when I sign in"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
; Everything dotnet publish produced, whatever shape it is. A self-contained
; single-file publish is Islet.exe plus the handful of native libraries that
; cannot be embedded, plus Islet.Sensors.exe; a framework-dependent one is a
; folder of assemblies. Recursing the publish folder keeps this script correct
; either way, so changing the publish profile does not mean editing the installer.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; No separate .ico is shipped any more. Islet.App now sets <ApplicationIcon> to
; assets\icon.ico, so Islet.exe carries the icon itself and every shortcut below
; inherits it by pointing at the executable. Shipping a second copy was how the
; shortcuts ended up showing a *different* icon from the executable and the tray:
; packaging\Islet.ico is a 10,892-byte pill drawn from TrayIcon.CreateIcon, while
; assets\icon.ico is 117,559 bytes and is the real one. One icon, one source.

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Comment: "Small, free utilities for Windows, in one tray icon"
Name: "{autoprograms}\{#AppName} Settings"; Filename: "{app}\{#AppExeName}"; Parameters: "--settings"; Comment: "Open Islet's settings window"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

; The same folder, filename and target that Islet.Core\StartupShortcut.cs uses, on
; purpose. StartupShortcut treats the presence of %APPDATA%\...\Startup\Islet.lnk
; as the truth about whether start-at-login is on, so an entry made here shows up
; correctly ticked in the settings window, and the user can turn it off there. Give
; it a different name and the app and the installer would disagree about a setting
; the user can see.
; Comment is "Islet" rather than the longer description used above because that is
; the literal string StartupShortcut.CreateShortcut writes into link.Description.
; Nothing reads it, but matching it means a shortcut made here and one made by the
; settings window are indistinguishable, so neither can be told apart by a user
; looking at the properties sheet.
Name: "{userstartup}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Parameters: "--background"; Comment: "{#AppName}"; Tasks: startupicon; Flags: uninsneveruninstall

[Run]
; Interactive install: offer to start it, ticked.
Filename: "{app}\{#AppExeName}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent

; Silent install with /RELAUNCH: start it without asking. This is the path the
; in-app updater takes — it quits Islet, runs Setup silently, and wants the new
; copy running when Setup is done. skipifsilent on the entry above means the two
; can never both fire.
Filename: "{app}\{#AppExeName}"; Flags: nowait runasoriginaluser; Check: WantsRelaunch

; The startup shortcut is removed by RemoveStartupShortcut in [Code], and only if it
; starts the copy being uninstalled. The app writes the same file, so it may belong
; to a portable Islet somewhere else that the user is keeping.

; Nothing below this line, and nothing anywhere else in this file, touches
; {userappdata}\Islet. That folder holds settings.json, the text-replacement list,
; the clipboard history and the log. Removing a program is not consent to delete
; the data it made, and a user who uninstalls to reinstall a working version would
; lose everything. If a "remove my data too" option is ever wanted it belongs on
; an explicit, unticked page of the uninstaller, not here.

[Code]
function WantsRelaunch(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), '/RELAUNCH') = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

// Whether Setup made the shortcut or the user ticked "Start at login" later, one left
// behind would point at a deleted executable and show an error at every sign-in. One
// that points somewhere else is not ours to remove.
procedure RemoveStartupShortcut();
var
  Shell, Shortcut: Variant;
  Path, Target, Folder: String;
begin
  Path := ExpandConstant('{userstartup}\{#AppName}.lnk');
  if not FileExists(Path) then
    Exit;

  try
    Shell := CreateOleObject('WScript.Shell');
    Shortcut := Shell.CreateShortcut(Path);
    Target := Shortcut.TargetPath;
  except
    Log('Could not read the startup shortcut: ' + GetExceptionMessage);
    Exit;
  end;

  Folder := AddBackslash(ExpandConstant('{app}'));
  if CompareText(Copy(Target, 1, Length(Folder)), Folder) = 0 then
    DeleteFile(Path)
  else
    Log('Leaving the startup shortcut, which starts ' + Target);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RemoveStartupShortcut();
end;

// Islet holds a low-level keyboard hook while the text-replacement module runs.
// The hook belongs to the process and dies with it, so there is nothing to release
// here — but the process does have to actually be gone before its files can be
// replaced, which is what CloseApplications above arranges.
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    Log('Islet installed to ' + ExpandConstant('{app}'));
end;
