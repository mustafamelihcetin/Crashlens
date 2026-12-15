; Crashlens installer (Inno Setup 6). Build: tools\build-setup.ps1
; Installs just for the current user, no admin prompt.

#ifndef AppVersion
  #define AppVersion "1.0.2"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif

[Setup]
AppId={{2862E206-A44D-5C63-9C9B-784E46C578BC}
AppName=Crashlens
AppVersion={#AppVersion}
AppVerName=Crashlens {#AppVersion}
AppPublisher=Malthen
AppPublisherURL=https://github.com/mustafamelihcetin/Crashlens
DefaultDirName={autopf}\Crashlens
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts
OutputBaseFilename=Crashlens-Setup-{#AppVersion}
SetupIconFile=..\src\Crashlens\Assets\crashlens.ico
UninstallDisplayIcon={app}\Crashlens.exe
UninstallDisplayName=Crashlens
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
en.ReadyLabel2b=Click Install. It takes a few seconds, then Crashlens opens by itself.
tr.ReadyLabel2b=Kur'a tıkla. Birkaç saniye sürer, sonra Crashlens kendiliğinden açılır.

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Crashlens"; Filename: "{app}\Crashlens.exe"
Name: "{autodesktop}\Crashlens"; Filename: "{app}\Crashlens.exe"

[Registry]
; Crashlens adds itself to sign-in when you ask it to; take that away on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Crashlens"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\Crashlens.exe"; Flags: nowait skipifsilent
; A silent install is an automatic update: bring the watcher back in the tray.
Filename: "{app}\Crashlens.exe"; Parameters: "--tray"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
