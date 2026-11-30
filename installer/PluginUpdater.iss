#define AppVer GetEnv("APP_VERSION")
#if AppVer == ""
  #define AppVer "1.0.0"
#endif

[Setup]
AppId={{3F6A2C1E-8B4D-4A7E-9C21-5D0A7E3B1C42}
AppName=PluginUpdater
AppVersion={#AppVer}
AppPublisher=Ireground
DefaultDirName={localappdata}\Programs\PluginUpdater
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=PluginUpdater-Setup-{#AppVer}
SetupIconFile=..\src\PluginUpdater\app.ico
UninstallDisplayIcon={app}\PluginUpdater.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "..\publish\PluginUpdater.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\PluginUpdater"; Filename: "{app}\PluginUpdater.exe"
Name: "{userdesktop}\PluginUpdater"; Filename: "{app}\PluginUpdater.exe"; Tasks: desktopicon

[Registry]
; removed on uninstall (the app itself creates it when "Check when Windows starts" is on)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "PluginUpdater"; Flags: uninsdeletevalue dontcreatekey

[Run]
; normal install: offer to open it. Silent self-update: always reopen it.
Filename: "{app}\PluginUpdater.exe"; Description: "Open PluginUpdater"; Flags: nowait postinstall skipifsilent
Filename: "{app}\PluginUpdater.exe"; Flags: nowait; Check: WizardSilent
