# MP3 Converter

Local MP3 converter for Spotify and YouTube links.

**[Download the Windows installer](https://github.com/aktscripts/mp3-converter/releases/latest/download/MP3-Converter-Setup.exe)**

Run `MP3-Converter-Setup.exe`, then open **MP3 Converter** from the Start menu. Setup needs internet access to install the audio tools. No API keys or separate runtime installation required.

![MP3 Converter window](preview.png)

## Convert

1. Paste a link, choose your bitrate and click **Convert**. For a playlist, paste the playlist URL. You can also drop local audio or video files into the window.
2. Click **Open folder** to find your MP3s. Use **Change** to pick a different folder.

Spotify links use public track information to find matching audio on YouTube. If the artist names differ, the app can compare Spotify’s preview with up to three recordings of similar length. It checks the audio on your PC and keeps the Spotify title and artist. This extra check takes a little longer and needs an available preview.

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
