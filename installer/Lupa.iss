; Lupa installer (Inno Setup 6). Build: tools\build-setup.ps1
; Installs just for the current user, no admin prompt.

#ifndef AppVersion
  #define AppVersion "1.3.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif

[Setup]
AppId={{FA7C4238-2A67-48E7-9481-C13C617D6E85}
AppName=Lupa
AppVersion={#AppVersion}
AppVerName=Lupa {#AppVersion}
AppPublisher=Malthen
AppPublisherURL=https://github.com/mustafamelihcetin/Lupa
DefaultDirName={autopf}\Lupa
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts
OutputBaseFilename=Lupa-Setup-{#AppVersion}
SetupIconFile=..\src\Lupa\Assets\lupa.ico
UninstallDisplayIcon={app}\Lupa.exe
UninstallDisplayName=Lupa
WizardStyle=modern dynamic
WizardSmallImageFile=small-light-55.bmp,small-light-110.bmp
WizardSmallImageFileDynamicDark=small-dark-55.bmp,small-dark-110.bmp
DisableWelcomePage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
ShowLanguageDialog=auto
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=force
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[Messages]
en.ReadyLabel2b=Click Install. It takes a few seconds, then Lupa opens by itself.
tr.ReadyLabel2b=Kur'a tıkla. Birkaç saniye sürer, sonra Lupa kendiliğinden açılır.

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Lupa"; Filename: "{app}\Lupa.exe"
Name: "{autodesktop}\Lupa"; Filename: "{app}\Lupa.exe"

[Registry]
; Lupa adds itself to sign-in when you ask it to; take that away on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Lupa"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\Lupa.exe"; Flags: nowait skipifsilent
; A silent install is an automatic update: bring the watcher back in the tray.
Filename: "{app}\Lupa.exe"; Parameters: "--tray"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
// Lupa was called Crashlens before 1.3. Take the old install away first, so there are never two copies,
// and keep "Start with Windows" if it was on. The user's settings stay; Lupa moves them on first start.
const
  OldUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{2862E206-A44D-5C63-9C9B-784E46C578BC}_is1';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
var
  OldStartedWithWindows: Boolean;

procedure RemoveCrashlens();
var
  Uninstaller: String;
  Code: Integer;
begin
  OldStartedWithWindows := RegValueExists(HKCU, RunKey, 'Crashlens');
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Crashlens.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if RegQueryStringValue(HKCU, OldUninstallKey, 'UninstallString', Uninstaller) then
    Exec(RemoveQuotes(Uninstaller), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code);
  RegDeleteValue(HKCU, RunKey, 'Crashlens');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    RemoveCrashlens();
  if (CurStep = ssPostInstall) and OldStartedWithWindows then
    RegWriteStringValue(HKCU, RunKey, 'Lupa', '"' + ExpandConstant('{app}\Lupa.exe') + '" --tray');
end;