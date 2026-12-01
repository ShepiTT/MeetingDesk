[Setup]
AppId={{CF135EDA-1C28-4873-8F17-9CF78F6A55A3}
AppName=听记
AppVersion=1.3.0
AppPublisher=听记
DefaultDirName={localappdata}\Programs\MeetingDesk
DefaultGroupName=听记
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=assets\MeetingDesk.ico
UninstallDisplayIcon={app}\MeetingDesk.exe
OutputDir=..\outputs
OutputBaseFilename=听记-1.3.0-Windows-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
[Files]
Source: "_build\runtime\MeetingDesk.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "_build\runtime\audiocpp_cli.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "_build\runtime\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "_build\runtime\example.m4a"; DestDir: "{app}"; Flags: ignoreversion
Source: "_build\runtime\LICENSE"; DestDir: "{app}"; DestName: "audio.cpp-LICENSE.txt"; Flags: ignoreversion
Source: "assets\NAudio-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
[Icons]
Name: "{group}\听记"; Filename: "{app}\MeetingDesk.exe"
[Run]
Filename: "{app}\MeetingDesk.exe"; Description: "启动听记"; Flags: postinstall nowait skipifsilent
