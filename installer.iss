[Setup]
AppId={{6D2DBB85-0610-4317-9BA8-1B883CF257DA}
AppName=MP3 Converter
AppVersion=1.0.1
AppPublisher=aktscripts
AppPublisherURL=https://github.com/aktscripts/mp3-converter
AppSupportURL=https://github.com/aktscripts/mp3-converter/issues
DefaultDirName={localappdata}\Programs\MP3 Converter
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
DisableProgramGroupPage=yes
DisableDirPage=no
UninstallDisplayIcon={app}\mp3-converter.exe
SetupIconFile=app.ico
OutputBaseFilename=MP3-Converter-Setup
Compression=lzma2/fast
SolidCompression=yes
ArchiveExtraction=full
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp_win.zip"; DestName: "yt-dlp_win.zip"; DestDir: "{app}\tools"; ExternalSize: 70000000; Hash: "838224680e56894d2873fad6441c29a6f52641d96f7ecfd03dd3c799be53a9d7"; Flags: external download extractarchive ignoreversion recursesubdirs createallsubdirs
Source: "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip"; DestName: "ffmpeg.zip"; DestDir: "{app}\tools"; ExternalSize: 390000000; Hash: "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd"; Flags: external download extractarchive ignoreversion recursesubdirs createallsubdirs
Source: "{#Bootstrapper}"; DestDir: "{tmp}"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\MP3 Converter"; Filename: "{app}\mp3-converter.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\MP3 Converter"; Filename: "{app}\mp3-converter.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\mp3-converter.exe"; Description: "Launch MP3 Converter"; Flags: nowait postinstall skipifsilent

[Code]
function HasWebView(Root: Integer): Boolean;
var Version: String;
begin
  Result := RegQueryStringValue(Root, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version)
    and (Version <> '') and (Version <> '0.0.0.0');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var ExitCode: Integer;
begin
  Result := '';
  if HasWebView(HKLM32) or HasWebView(HKCU32) then Exit;
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ExitCode)
    or not (HasWebView(HKLM32) or HasWebView(HKCU32)) then
    Result := 'Microsoft Edge WebView2 could not be installed. Check your internet connection and retry.';
end;
