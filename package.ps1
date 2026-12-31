$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$exe = Join-Path $PSScriptRoot 'bin\Release\net472\HM30 Viewer.exe'
$version = [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3)
$zip = Join-Path $dist "HM30-Viewer-$version-Windows-x64.zip"
$media = Join-Path $PSScriptRoot 'obj\media'
$source = Join-Path $media 'ffmpeg-8.1.4.tar.xz'
if ((Get-FileHash $source).Hash -ne '8155BDAF6640BFCEC206D543A152832D1737A225EB64EDF7D9E4F912F0F04BAC') { throw 'Unexpected FFmpeg source' }
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$stream = [IO.File]::Create($zip)
try {
    $bundle = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($bundle,$exe,'HM30 Viewer.exe')
    foreach($file in @('README.md','build-media.sh','obj\media\COPYING.LGPLv2.1','obj\media\ffmpeg-8.1.4.tar.xz')) {
        $path = Join-Path $PSScriptRoot $file
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($bundle,$path,('Info/' + [IO.Path]::GetFileName($file)))
    }
} finally {
    if ($bundle) { $bundle.Dispose() }
    $stream.Dispose()
}
Get-Item $zip | Select-Object FullName,Length
Get-FileHash $zip | Format-List Hash
