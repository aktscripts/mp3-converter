# MP3 Converter

Local MP3 converter for Spotify and YouTube links.

**[Download the Windows installer](https://github.com/aktscripts/mp3-converter/releases/latest/download/MP3-Converter-Setup.exe)**

Run `MP3-Converter-Setup.exe`, then open **MP3 Converter** from the Start menu. Setup needs internet access to install the audio tools. No API keys or separate runtime installation required.

![MP3 Converter window](preview.png)

## Convert

1. Paste a link, choose your bitrate and click **Convert**. For a playlist, paste the playlist URL. You can also drop local audio or video files into the window.
2. Click **Open folder** to find your MP3s. Use **Change** to pick a different folder.

## Spotify links

The app searches YouTube Music first. It checks several recordings against the title, artist, duration and version, and prefers a matching album. If a recording is unavailable it tries another match, then regular YouTube. When credits differ, the app can compare Spotify’s preview with up to three recordings on your PC.

The MP3 keeps Spotify’s title and artist credits. When available, it also includes the album, album artist, cover art, release year and track number. Playlist entries get their own artwork. The app can fill a missing album name from a matching YouTube Music recording.

Matches can differ, and Spotify may show only part of a playlist. YouTube playlists are limited to 500 entries. Only download content you have permission to save.

Local files stay on your PC. The app saves settings and the last 500 conversions in `Data/library.json`. Clearing history keeps your MP3s.

## Build

Use Windows x64, PowerShell 7 and the .NET 10 SDK. For a development build, install Node.js 24 and WebView2 and run the following commands.

```powershell
./build.ps1
./release/mp3-converter.exe
```

To build the installer, install Inno Setup 6.7.3 and run `./package.ps1`. It includes .NET and Node.js. Setup downloads and verifies [yt-dlp](https://github.com/yt-dlp/yt-dlp) and [FFmpeg](https://github.com/GyanD/codexffmpeg), and installs WebView2 if required.

Run `./tests/check.ps1 -Output ./release` to test conversion and preview matching. Add `-Online` to check public metadata and YouTube matching. The tests generate their own audio and video.

The [Manrope font](web/Manrope-LICENSE.txt) is included under the SIL Open Font License.
