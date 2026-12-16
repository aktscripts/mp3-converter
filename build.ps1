param([string]$Output = "$PSScriptRoot/release")
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$tools = Join-Path $Output tools
New-Item -ItemType Directory -Force $tools | Out-Null

function Get-VerifiedAsset($repo, $tag, $asset, $target) {
    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/$tag"
    $file = $release.assets | Where-Object name -eq $asset
    if (!$file -or $file.digest -notmatch '^sha256:[0-9a-f]{64}$') { throw "No checksum for $asset" }
    Invoke-WebRequest $file.browser_download_url -OutFile "$target.tmp"
    if ("sha256:$((Get-FileHash -LiteralPath "$target.tmp").Hash)" -ne $file.digest) { throw "Checksum failed for $asset" }
    Move-Item -LiteralPath "$target.tmp" -Destination $target -Force
}

if (!(Test-Path "$tools/yt-dlp.exe")) {
    # Use the directory build so each link skips unpacking the runtime on startup.
    Get-VerifiedAsset 'yt-dlp/yt-dlp' 'latest' 'yt-dlp_win.zip' "$tools/yt-dlp_win.zip"
    [IO.Compression.ZipFile]::ExtractToDirectory("$tools/yt-dlp_win.zip", $tools, $true)
    if (!(Test-Path "$tools/_internal") -or !(Test-Path "$tools/yt-dlp.exe")) {
        throw 'Unexpected yt-dlp archive layout'
    }
    Remove-Item -LiteralPath "$tools/yt-dlp_win.zip"
}
if (!(Test-Path "$tools/ffmpeg.exe") -or !(Test-Path "$tools/ffprobe.exe")) {
    Get-VerifiedAsset 'yt-dlp/FFmpeg-Builds' 'latest' 'ffmpeg-master-latest-win64-gpl-shared.zip' "$tools/ff.zip"
    $archive = [IO.Compression.ZipFile]::OpenRead("$tools/ff.zip")
    try {
        foreach ($item in $archive.Entries) {
            if ($item.FullName -match '/bin/(ffmpeg\.exe|ffprobe\.exe|[\w.-]+\.dll)$') {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($item, (Join-Path $tools $item.Name), $true)
            }
        }
    } finally { $archive.Dispose() }
    Remove-Item -LiteralPath "$tools/ff.zip"
}
foreach ($tool in 'ffmpeg','ffprobe','yt-dlp') {
    if (!(Test-Path "$tools/$tool.exe")) { throw "$tool is missing" }
}
dotnet publish "$PSScriptRoot/Mp3Converter.csproj" -c Release -o $Output -r win-x64 --self-contained false
if ($LASTEXITCODE) { throw 'Build failed' }
