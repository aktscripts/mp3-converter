# Run in PowerShell 7 with .NET 10 SDK and Inno Setup 6.7.3.
param(
    [string]$Output = "$PSScriptRoot/release",
    [string]$Compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$dest = (New-Item -ItemType Directory -Force -Path $Output).FullName
$staging = Join-Path $dest ("staging-" + [guid]::NewGuid().ToString("N"))
$payload = Join-Path $staging 'payload'
$tools = Join-Path $payload 'tools'
New-Item -ItemType Directory -Path $tools -Force | Out-Null
dotnet publish "$PSScriptRoot/Mp3Converter.csproj" -c Release -r win-x64 --self-contained true -o $payload -p:DebugType=None -p:DebugSymbols=false -p:CopyDocumentationFilesFromPackages=false -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { throw 'Publish failed' }
$assets = Get-Content "$PSScriptRoot/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$notices = (New-Item -ItemType Directory -Path "$payload/licenses").FullName
function Copy-Notices($package, $files) {
    $dir = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $package } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (!$dir) { throw "Missing dependency notices for $package" }
    foreach ($name in $files) {
        Copy-Item -LiteralPath (Join-Path $dir $name) -Destination "$notices/$($package.Split('/')[0])-$name"
    }
}
$webview = $assets.libraries.Keys | Where-Object { $_ -like 'Microsoft.Web.WebView2/*' }
Copy-Notices $webview @('LICENSE.txt','NOTICE.txt')
foreach ($pkg in $assets.project.frameworks.Values.downloadDependencies) {
    $version = $pkg.version.Trim('[',']').Split(',')[0]
    $id = "$($pkg.name)/$version"
    if ($pkg.name -eq 'Microsoft.NETCore.App.Runtime.win-x64') {Copy-Notices $id @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')}
    if ($pkg.name -eq 'Microsoft.WindowsDesktop.App.Runtime.win-x64') {Copy-Notices $id @('LICENSE')}
}
Set-Content -LiteralPath "$payload/installed.flag" -Value '1.1.0'
function Get-PinnedFile($url, $file, $sha256) {
    Invoke-WebRequest -Uri $url -OutFile $file
    if ((Get-FileHash -LiteralPath $file).Hash -ne $sha256) {throw "Checksum failed for $file"}
}
Get-PinnedFile 'https://nodejs.org/dist/v24.19.0/win-x64/node.exe' "$tools/node.exe" '3602f2bb1a10f2cbab4c36886218a33c1ab3db87290e73b033c46c77147d0237'
Get-PinnedFile 'https://raw.githubusercontent.com/nodejs/node/v24.19.0/LICENSE' "$tools/node-license.txt" '148eacf7863ef4329224a29398623077200a27194aa075569faf4a0a85566ca5'
$bootstrapper = Join-Path $staging MicrosoftEdgeWebview2Setup.exe
Invoke-WebRequest 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
$signature = Get-AuthenticodeSignature $bootstrapper
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Microsoft Corporation,') {throw 'Invalid WebView2 bootstrapper signature'}
& $Compiler /Qp "/O$dest" "/DPayload=$payload" "/DBootstrapper=$bootstrapper" "$PSScriptRoot/installer.iss"
if ($LASTEXITCODE) {throw 'Installer compilation failed'}
Get-FileHash -LiteralPath "$dest/MP3-Converter-Setup.exe"
