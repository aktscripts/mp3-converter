param([string]$Output, [switch]$Online)
$ErrorActionPreference='Stop'
$Output=(Resolve-Path $Output).Path
$runner=Join-Path $Output 'checks-runner'
$checks=Join-Path $runner Checks
New-Item -ItemType Directory -Force $checks | Out-Null
$bin="$Output/tools"
if (!(Test-Path "$bin/ffmpeg.exe")) { $bin="$bin/ffmpeg-9.1-essentials_build/bin" }
$ff="$bin/ffmpeg.exe"
& $ff -v error -y -f lavfi -i "sine=frequency=440:duration=2" -f lavfi -i "color=c=navy:size=160x90:duration=2" -c:v mpeg4 -c:a aac "$checks/sample.mp4"
& $ff -v error -y -f lavfi -i "sine=frequency=400:duration=3" -f lavfi -i "color=c=orange:size=160x160:duration=0.04" -map 0:a -map 1:v -c:v mjpeg -disposition:v attached_pic -metadata title="Tone" -metadata artist="Test" "$checks/tags.mp3"
dotnet publish "$PSScriptRoot/../Mp3Converter.csproj" -c Release -r win-x64 --self-contained false -p:RunChecks=true -o $runner
if ($LASTEXITCODE) {throw 'Check build failed'}
$env:MP3_NETWORK_CHECK=if($Online){'1'}else{'0'}
$process=Start-Process -FilePath "$runner/mp3-converter.exe" -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(95000)) {throw 'Checks timed out'}
Get-Content "$checks/status.txt"
foreach ($entry in (Get-Content -Raw "$runner/Data/library.json" | ConvertFrom-Json).History) {
    $entry.Path
    $details=(& "$bin/ffprobe.exe" -v error -show_entries 'stream=codec_name,bit_rate,duration:format_tags=title,artist:stream_disposition=attached_pic' -of json $entry.Path | ConvertFrom-Json)
    $audio=$details.streams[0]
    if ($audio.codec_name -ne 'mp3' -or $audio.bit_rate -ne 192000 -or [double]$audio.duration -lt 1.95) {throw 'Incomplete MP3'}
    if ($entry.Title -eq 'Test — Tone' -and ($details.format.tags.artist -ne 'Test' -or $details.streams[1].disposition.attached_pic -ne 1 -or [double]$audio.duration -lt 2.95)) {throw 'Tagged MP3 failed'}
}
if (!(Select-String -LiteralPath "$checks/status.txt" -Pattern '^DONE$')) {throw 'Checks failed'}
