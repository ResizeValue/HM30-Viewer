param([switch]$Online, [switch]$Launch)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName PresentationFramework, System.Net.Http
$exe = Join-Path $PSScriptRoot 'dist\HM30-Viewer-win-x64.exe'
$manifest = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'dist\HM30-Viewer-update.txt'))
$payload = [IO.File]::ReadAllBytes($exe)
$asm = [Reflection.Assembly]::LoadFrom($exe)
$type = $asm.GetType('HM30.Updater')
$static = [Reflection.BindingFlags]'NonPublic,Static'
$instance = [Reflection.BindingFlags]'NonPublic,Instance'
$root = Join-Path $PSScriptRoot ("obj\updater-" + [guid]::NewGuid().ToString("N"))
$type.GetField('Root',$static).SetValue($null,$root)
$type.GetField('Failure',$static).SetValue($null,(Join-Path $root 'failed.txt'))
$up = [Activator]::CreateInstance($type)
$stage = $type.GetMethod('Stage',$instance)
$installed = $type.GetMethod('Installed',$instance)
function Assert-Update($value, $name) {
    if (!$value) {throw "Failed $name"}
    Write-Output "PASS $name"
}
Assert-Update (!$stage.Invoke($up,@($manifest,$payload))) 'same version ignored'
$type.GetField('Current',$static).SetValue($null,'99.0.0')
Assert-Update (!$stage.Invoke($up,@($manifest,$payload))) 'downgrade ignored'
$type.GetField('Current',$static).SetValue($null,'1.2.0')
$altered = $manifest.Replace($asm.GetName().Version.ToString(3),'8.0.0')
Assert-Update (!$stage.Invoke($up,@($altered,$payload))) 'tampered manifest rejected'
$payload[25] = $payload[25] -bxor 1
Assert-Update (!$stage.Invoke($up,@($manifest,$payload))) 'tampered payload rejected'
$payload[25] = $payload[25] -bxor 1
if ($Online) {
    $task = $type.GetMethod('Prepare',$instance).Invoke($up,@())
    Assert-Update ($task.GetAwaiter().GetResult()) 'end-to-end download from GitHub'
} else {
    Assert-Update ($stage.Invoke($up,@($manifest,$payload))) 'signed release accepted'
}
Assert-Update ($installed.Invoke($up,@())) 'installed version loads offline'
$candidate = Join-Path $root ($asm.GetName().Version.ToString(3) + '\HM30 Viewer.exe')
Assert-Update ((Get-FileHash $candidate).Hash -eq (Get-FileHash $exe).Hash) 'release bytes unchanged'
if ($Launch) {
    if (Get-Process -Name 'HM30 Viewer' -ErrorAction SilentlyContinue) { throw 'Another viewer is running' }
    $mutex=[Threading.Mutex]::new($true,'Local\HM30Viewer.Windows')
    try {
        Assert-Update ($type.GetMethod('Launch',$instance).Invoke($up,@($mutex))) 'new window reported ready'
        Start-Sleep -Milliseconds 1800
        $app=Get-Process -Name 'HM30 Viewer' | Where-Object Path -eq $candidate
        Assert-Update ($app -and $app.Responding) 'new version running'
        $null=$app.Handle
        $null=$app.CloseMainWindow()
        $exited=$app.WaitForExit(8000)
        Write-Output "Exited=$exited exit code=$($app.ExitCode)"
        Assert-Update ($exited -and $app.ExitCode -eq 0) 'normal close'
    } finally { $mutex.Dispose() }
}
[IO.File]::WriteAllText((Join-Path $root 'failed.txt'),(Get-FileHash $exe).Hash)
Assert-Update (!$installed.Invoke($up,@())) 'failed update skipped on next start'
[IO.File]::WriteAllText((Join-Path $root 'failed.txt'),'')
$payload[25] = $payload[25] -bxor 1
[IO.File]::WriteAllBytes($candidate,$payload)
Assert-Update (!$installed.Invoke($up,@())) 'tampered cached version rejected'
