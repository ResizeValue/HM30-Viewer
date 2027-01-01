param([switch]$CheckLink, [switch]$LocalesOnly, [string]$SimulatedLanguage)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$build = Join-Path $PSScriptRoot 'bin\Release\net472\HM30 Viewer.exe'
$clean = Join-Path $PSScriptRoot ("obj\test-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $clean | Out-Null
Copy-Item -LiteralPath $build -Destination $clean
Set-Location $clean
$env:PATH = "$env:SystemRoot\System32"
$asm = [Reflection.Assembly]::LoadFrom("$clean\HM30 Viewer.exe")
[Windows.Application]::ResourceAssembly = $asm
$app = [Windows.Application]::new()
$decoder = $asm.GetType('HM30.Startup').GetMethod("ExtractDecoder",[Reflection.BindingFlags]"Static,NonPublic").Invoke($null,@())
$strings=$asm.GetType('HM30.Localization')
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$strings.GetField('FileName',$flags).SetValue($null,"$clean\language.txt")
$pref=$asm.GetType('HM30.LinkPreference')
$pref.GetField('FileName',$flags).SetValue($null,"$clean\connection.txt")
if ($SimulatedLanguage) {[Threading.Thread]::CurrentThread.CurrentUICulture=[Globalization.CultureInfo]::GetCultureInfo($SimulatedLanguage)}
$win = [Activator]::CreateInstance($asm.GetType('HM30.Viewer'),@($decoder))
$win.WindowStartupLocation = 'Manual'
$win.Top = -4000
$win.Left = -4000
$win.ShowInTaskbar = $false
$win.ShowActivated = $false
$win.Show()
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new($win.Dispatcher))
function Get-Control($name){ $win.FindName($name) }
function Invoke-Control($name){
    $ctrl=Get-Control $name
    if(!$ctrl.IsEnabled){ throw "$name disabled" }
    $ctrl.GetType().GetMethod('OnClick',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($ctrl,@())
}
function Wait-Ui([int]$ms) {
    $frame = [Windows.Threading.DispatcherFrame]::new()
    $timer = [Windows.Threading.DispatcherTimer]::new([Windows.Threading.DispatcherPriority]::Normal)
    $timer.Interval = [TimeSpan]::FromMilliseconds($ms)
    $timer.add_Tick({$timer.Stop(); $frame.Continue=$false})
    $timer.Start()
    [Windows.Threading.Dispatcher]::PushFrame($frame)
}
function Wait-Condition([scriptblock]$condition,[int]$limit=7000) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (!(& $condition) -and $clock.ElapsedMilliseconds -lt $limit) { Wait-Ui 80 }
}
function Save-Ui($name){
    $win.UpdateLayout()
    $c=$win
    $b=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]$c.ActualWidth,[int]$c.ActualHeight,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $b.Render($c.Content.Parent)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
    $file=[IO.File]::Create("$PSScriptRoot\obj\$name.png")
    $png.Save($file)
    $file.Dispose()
}
function Confirm-State([bool]$ok,$msg) {
    if(!$ok){throw "$msg | $((Get-Control Status).Text) $((Get-Control Hint).Text) $((Get-Control Instruction).Text) $((Get-Control DeviceInfo).Text)"}
    Write-Output "PASS $msg"
}
try {
    Wait-Ui 250
    Save-Ui idle
    $picker=Get-Control Languages
    $resolve=$strings.GetMethod('Resolve',$flags)
    $auto=$resolve.Invoke($null,@([Globalization.CultureInfo]::CurrentUICulture.Name))
    Confirm-State ($picker.SelectedIndex -eq 0 -and $win.Language.IetfLanguageTag -eq $auto) "Auto $auto"
    $mode = Get-Control ModeBox
    Confirm-State ($mode.SelectedIndex -eq 0 -and (Get-Control NicPanel).Visibility -eq 'Collapsed') 'Auto connection default'
    foreach ($choice in 1,2,3,0) {
        $mode.SelectedIndex = $choice
        $saved=$pref.GetMethod('Load',$flags).Invoke($null,@())
        Confirm-State ([int]$pref.GetField('Mode',[Reflection.BindingFlags]'Instance,NonPublic').GetValue($saved) -eq $choice) "Connection preference $choice"
    }
    Confirm-State ((Get-Control Restore).Visibility -eq 'Collapsed') 'Switching modes is passive'
    if ($LocalesOnly) {
        foreach ($pair in @{ 'uk-UA'='uk'; 'zh-TW'='zh-Hant'; 'zh-CN'='zh-Hans'; 'zh-HK'='zh-Hant'; 'pt-BR'='pt'; 'en-GB'='en'; 'fr-CA'='fr'; 'de-AT'='de'; 'id-ID'='en' }.GetEnumerator()) {
            Confirm-State ($resolve.Invoke($null,@($pair.Key)) -eq $pair.Value) "Windows $($pair.Key)"
        }
        $win.Width=830
        $win.Height=620
        for($i=1;$i -lt $picker.Items.Count;$i++) {
            $code=$picker.Items[$i].Tag
            if (!$asm.GetManifestResourceNames().Contains("language.$code")) { throw "Missing resource $code" }
            $picker.SelectedIndex=$i
            Wait-Ui 65
            $expected=@{}
            Get-Content "$PSScriptRoot\Languages\$code.txt" -Encoding UTF8 | ForEach-Object {
                $pair=$_ -split '=',2
                $expected[$pair[0]]=$pair[1]
            }
            $ok=((Get-Control Connect).Content -ceq $expected.Connect -and (Get-Control Instruction).Text -ceq $expected.Instruction -and (Get-Control SourceBox).SelectionBoxItem -ceq $expected.Scan -and (Get-Control CameraTab).Content -ceq $expected.Camera -and (Get-Control LightTitle).Text.StartsWith($expected.Brightness) -and $strings.GetMethod('Preference',$flags).Invoke($null,@()) -eq $code)
            $ok=$ok -and (Get-Control Diagnose).Content -ceq $expected.RunDiagnostics -and $mode.Items[1].Content -ceq $expected.DirectLink
            Confirm-State $ok "Labels and saved preference $code"
            Save-Ui "language-$code"
        }
        $picker.SelectedIndex=0
        Confirm-State ($win.Language.IetfLanguageTag -eq $auto -and $strings.GetMethod('Preference',$flags).Invoke($null,@()) -eq '') 'Restore Auto'
        return
    }
    if ($CheckLink) {
        Wait-Ui 900
        Write-Output "Ground .12 $((Get-Control Ground).Text) | Air .11 $((Get-Control Air).Text)"
        Invoke-Control Connect
        Wait-Ui 3900
        Write-Output "Video active $($null -ne (Get-Control Video).Source) | $((Get-Control Welcome).Text)"
        if ($null -eq (Get-Control Video).Source) { Save-Ui link }
        Invoke-Control Connect
        Wait-Ui 400
    }
    $siyi=$asm.GetType('HM30.Siyi')
    $known=$siyi.GetMethod("Packet",[Reflection.BindingFlags]"Static,NonPublic").Invoke($null,@([byte]8,[uint16]0,[byte[]]@(1)))
    Confirm-State ([BitConverter]::ToString($known) -eq '55-66-01-01-00-00-00-08-01-D1-12') 'SIYI CRC example'
    $replace=$win.GetType().GetMethod('ReplaceIp',[Reflection.BindingFlags]'Static,NonPublic')
    $edited=$replace.Invoke($null,@(("IP = 192.168.144.25"+[Environment]::NewLine),'192.168.144.26'))
    Confirm-State ($edited -eq ("IP = 192.168.144.26"+[Environment]::NewLine)) 'SD card IP'
    $blank=$replace.Invoke($null,@("IP = ",'192.168.144.25'))
    Confirm-State ($blank -eq 'IP = 192.168.144.25') 'Blank SIYI template'
    (Get-Control SourceBox).SelectedIndex=3
    (Get-Control Custom).Text='rtsp://127.0.0.1:18554/main.264'
    Invoke-Control Connect
    Wait-Condition { (Get-Control Rate).Text -eq '3000' -and (Get-Control Profile).IsEnabled }
    Save-Ui live
    Confirm-State ((Get-Control Video).Source.PixelWidth -eq 1280) 'TCP 720p'
    Confirm-State (!$mode.IsEnabled) 'Mode locked while streaming'
    $probe = [Windows.Threading.DispatcherTimer]::new()
    $probe.Interval = [TimeSpan]::FromMilliseconds(80)
    $probe.add_Tick({
        foreach ($dialog in @($win.OwnedWindows)) {
            if ($null -eq $dialog -or !$dialog.IsVisible) { continue }
            $probe.Stop()
            try { $probe.Tag = ($dialog.Content.Content.Children | ForEach-Object { $_.Text }) -join ' ' }
            finally { $dialog.Close() }
        }
    })
    $probe.Start()
    Invoke-Control Diagnose
    Wait-Condition { !$probe.IsEnabled }
    $probe.Stop()
    Confirm-State ($probe.Tag -like '*127.0.0.1*18554*1280*720*' -and (Get-Control Diagnose).IsEnabled) 'Live route and video diagnostics'
    Confirm-State ((Get-Control Rate).Text -eq '3000') 'SIYI read, invalid CRC ignored'
    $picker.SelectedIndex=2
    Wait-Ui 150
    Confirm-State ((Get-Control Video).Source.PixelHeight -eq 720 -and $win.Language.IetfLanguageTag -eq 'uk' -and (Get-Control DeviceInfo).Text.Contains('3000')) 'Switch during streaming'
    $picker.SelectedIndex=0
    Invoke-Control CameraTab
    Save-Ui camera
    Confirm-State ((Get-Control CameraId).Text -like '*A8 mini*v0.3.3*') 'Camera model and firmware'
    (Get-Control Profile).SelectedIndex=1
    Wait-Ui 350
    Confirm-State ((Get-Control Rate).Text -eq '12000' -and (Get-Control FourK).Visibility -eq 'Visible') 'Separate SD profile and A8 modes'
    Invoke-Control Capture
    Wait-Ui 250
    Confirm-State ((Get-Control CaptureInfo).Text -eq $win.Resources['UI.PhotoDone']) 'Photo feedback'
    Invoke-Control Record
    Wait-Condition { (Get-Control CardStatus).Text -eq $win.Resources['UI.RecordActive'] }
    Confirm-State ((Get-Control CardStatus).Text -eq $win.Resources['UI.RecordActive'] -and !(Get-Control Apply).IsEnabled) 'Record state confirmed and settings locked'
    Save-Ui recording
    Invoke-Control Record
    Wait-Condition { (Get-Control CardStatus).Text -eq $win.Resources['UI.RecordReady'] }
    Confirm-State ((Get-Control Apply).IsEnabled -and (Get-Control CardStatus).Text -eq $win.Resources['UI.RecordReady']) 'Stop recording confirmed'
    $sd=[Activator]::CreateInstance($asm.GetType('HM30.StreamSettings'))
    foreach ($k in @{Width=3840;Height=2160;Codec=[byte]2;Kbps=20000;Stream=[byte]0}.GetEnumerator()) {
        $sd.GetType().GetField($k.Key,[Reflection.BindingFlags]'Instance,NonPublic').SetValue($sd,$k.Value)
    }
    $writeSd=$siyi.GetMethod('Write',$flags).Invoke($null,@('127.0.0.1',$sd))
    Wait-Ui 250
    Confirm-State ($writeSd.IsCompleted -and $writeSd.Result) 'Recording stream 4K request'
    Invoke-Control ReadButton
    Wait-Ui 300
    Confirm-State ((Get-Control Rate).Text -eq '20000' -and (Get-Control Resolution).SelectedIndex -eq 3) 'SD readback'
    Invoke-Control Record
    Wait-Condition { (Get-Control CardStatus).Text -eq $win.Resources['UI.UnknownResult'] }
    Confirm-State ((Get-Control CardStatus).Text -eq $win.Resources['UI.UnknownResult'] -and !(Get-Control Record).IsEnabled) 'Unconfirmed toggle is not repeated'
    (Get-Control Profile).SelectedIndex=0
    Wait-Ui 300
    Confirm-State ((Get-Control Rate).Text -eq '3000' -and (Get-Control FourK).Visibility -eq 'Collapsed') 'SD write preserved main stream'
    $wrong=$siyi.GetMethod('Read',$flags).Invoke($null,@('127.0.0.1',[byte]2))
    Wait-Ui 200
    Confirm-State ($wrong.IsFaulted) 'Wrong stream response rejected'
    $target=[Activator]::CreateInstance($asm.GetType('HM30.StreamSettings'))
    foreach ($k in @{Width=1920;Height=1080;Codec=[byte]2;Kbps=4200}.GetEnumerator()) {
        $target.GetType().GetField($k.Key,[Reflection.BindingFlags]'Instance,NonPublic').SetValue($target,$k.Value)
    }
    $write=$siyi.GetMethod('Write',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@('127.0.0.1',$target))
    Wait-Ui 300
    Confirm-State ($write.IsCompleted -and $write.Result) 'SIYI write'
    Invoke-Control ReadButton
    Wait-Ui 300
    Confirm-State ((Get-Control Rate).Text -eq '4200' -and (Get-Control Resolution).SelectedIndex -eq 1) 'SIYI read back'
    Invoke-Control ImageTab
    Invoke-Control Rotate
    (Get-Control Light).Value=20
    Wait-Ui 400
    Save-Ui view
    $win.GetType().GetMethod('SaveFrame',[Reflection.BindingFlags]'Instance,NonPublic').Invoke($win,@("$clean\snap.png"))
    Confirm-State ((Get-Item "$clean\snap.png").Length -gt 5000) 'PNG snapshot'
    Invoke-Control ConnectTab
    Invoke-Control Connect
    Wait-Ui 400
    Confirm-State ($null -eq (Get-Control Video).Source) 'Stop'
    (Get-Control Transport).SelectedIndex=2
    Invoke-Control Connect
    Wait-Condition { (Get-Control Video).Source.PixelHeight -eq 720 }
    Confirm-State ((Get-Control Video).Source.PixelHeight -eq 720) 'UDP 720p'
    Invoke-Control Connect
    Wait-Ui 300
    (Get-Control Transport).SelectedIndex=1
    (Get-Control Custom).Text='rtsp://127.0.0.1:18554/hevc'
    Invoke-Control Connect
    Wait-Condition { (Get-Control Video).Source.PixelHeight -eq 1080 }
    Confirm-State ((Get-Control Video).Source.PixelHeight -eq 1080) 'HEVC 1080p'
    Invoke-Control Connect
    Wait-Ui 300
    (Get-Control Custom).Text='rtsp://127.0.0.1:18554/drop'
    Invoke-Control Connect
    Wait-Condition { $null -ne (Get-Control Video).Source }
    Confirm-State ($null -ne (Get-Control Video).Source) 'Stream before dropout'
    Wait-Condition { $null -eq (Get-Control Video).Source } 12000
    Confirm-State ($null -eq (Get-Control Video).Source) 'Stale frame cleared'
    Wait-Condition { $null -ne (Get-Control Video).Source } 12000
    Confirm-State ($null -ne (Get-Control Video).Source) 'Reconnected'
    Invoke-Control Connect
    Wait-Ui 400
    (Get-Control Custom).Text='rtsp://127.0.0.1:18555/offline'
    (Get-Control Retry).IsChecked=$false
    Invoke-Control Connect
    Wait-Condition { (Get-Control Inputs).IsEnabled }
    Confirm-State ((Get-Control Inputs).IsEnabled -and $null -eq (Get-Control Video).Source) 'Offline without retry'
} finally {
    $win.Close()
}
