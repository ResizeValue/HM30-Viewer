param([string]$KeyName = 'ResizeValue.HM30Viewer.Release.v1')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$exe = Join-Path $PSScriptRoot 'bin\Release\net472\HM30 Viewer.exe'
$version = [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3)
$zip = Join-Path $PSScriptRoot "dist\HM30-Viewer-$version-Windows-x64.zip"
if (!(Test-Path -LiteralPath $zip)) { throw 'Run package.ps1 first' }
$key = [Security.Cryptography.CngKey]::Open($KeyName)
$rsa = [Security.Cryptography.RSACng]::new($key)
try {
    $expected = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'UpdatePublicKey.xml')).Trim()
    if ($rsa.ToXmlString($false) -ne $expected) { throw 'Signing key mismatch' }
    $asset = Join-Path $PSScriptRoot 'dist\HM30-Viewer-win-x64.exe'
    Copy-Item -LiteralPath $exe -Destination $asset -Force
    $hash = (Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash
    $data = @('HM30-Viewer/windows-x64',$version,(Get-Item $asset).Length,$hash) -join "`n"
    $bytes = [Text.Encoding]::ASCII.GetBytes($data)
    $algorithm = [Security.Cryptography.HashAlgorithmName]::SHA256
    $padding = [Security.Cryptography.RSASignaturePadding]::Pkcs1
    $signature = $rsa.SignData($bytes, $algorithm, $padding)
    if (!$rsa.VerifyData($bytes,$signature,$algorithm,$padding)) { throw 'Signature check failed' }
    $manifest = Join-Path $PSScriptRoot 'dist\HM30-Viewer-update.txt'
    [IO.File]::WriteAllText($manifest, $data + "`n" + [Convert]::ToBase64String($signature), [Text.Encoding]::ASCII)
    Write-Output "Signed HM30 Viewer $version, SHA256 $hash"
} finally {
    $rsa.Dispose()
    $key.Dispose()
}
