$ErrorActionPreference = 'Stop'
$asm = [Reflection.Assembly]::LoadFrom("$PSScriptRoot\bin\Release\net472\HM30 Viewer.exe")
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$static = [Reflection.BindingFlags]'Static,NonPublic'
$adapter = $asm.GetType('HM30.LinkAdapter')
$mode = $asm.GetType('HM30.LinkMode')
$plan = $asm.GetType('HM30.LinkPlan')
function New-TestAdapter([hashtable]$values) {
    $item = [Activator]::CreateInstance($adapter,$true)
    $adapter.GetField('Id',$instance).SetValue($item,[guid]::NewGuid())
    $adapter.GetField('Up',$instance).SetValue($item,$true)
    foreach ($key in $values.Keys) { $adapter.GetField($key,$instance).SetValue($item,$values[$key]) }
    $item
}
function Confirm-Plan($label,$selection,$items,$expected,$device,$hop='0.0.0.0',$add=$false,$pin=[guid]::Empty) {
    $typed = [Array]::CreateInstance($adapter,$items.Length)
    for ($i=0;$i -lt $items.Length;$i++) { $typed.SetValue($items[$i],$i) }
    $argsList = @([Enum]::Parse($mode,$selection),$pin,$typed)
    $result = $plan.GetMethod('Choose',$static).Invoke($null,$argsList)
    if (!$expected) {
        if ($null -ne $result) { throw "Unexpected adapter for $label" }
    } elseif ($null -eq $result -or
              $plan.GetField('Mode',$instance).GetValue($result).ToString() -ne $expected -or
              $plan.GetField('Adapter',$instance).GetValue($result) -ne $device -or
              $plan.GetField('Hop',$instance).GetValue($result) -ne $hop -or
              $plan.GetProperty('AddAddress',$instance).GetValue($result) -ne $add) {
        throw "Incorrect plan for $label"
    }
    "PASS $label"
}
$wired = New-TestAdapter @{RoutedVia='192.168.1.254'}
$wifi = New-TestAdapter @{Wifi=$true; Gateway='192.168.0.1'}
$localWifi = New-TestAdapter @{Wifi=$true; Local=$true}
$localLan = New-TestAdapter @{Local=$true}
$other = New-TestAdapter @{}
$vpn = New-TestAdapter @{Virtual=$true; Local=$true}
$offline = New-TestAdapter @{Up=$false}
Confirm-Plan 'Unreachable router with direct cable' Auto @($vpn,$wifi,$wired) Direct $wired '0.0.0.0' $true
Confirm-Plan 'Ambiguous cable' Auto @($wired,$other)
Confirm-Plan 'Joined HM30 Wi-Fi' Auto @($wired,$localWifi) Wifi $localWifi
Confirm-Plan 'Reuse existing Ethernet IP' Direct @($wifi,$localLan) Direct $localLan
Confirm-Plan 'Ignore non-HM30 Wi-Fi' Wifi @($wifi,$localLan)
Confirm-Plan 'Force Wi-Fi' Wifi @($localLan,$localWifi) Wifi $localWifi
Confirm-Plan 'Honor explicit router' Router @($wifi,$wired) Router $wired '192.168.1.254'
Confirm-Plan 'Wireless router' Router @($wifi) Router $wifi '192.168.0.1'
Confirm-Plan 'Bridged LAN' Router @($localLan) Router $localLan
Confirm-Plan 'No gateway' Router @($other)
Confirm-Plan 'Pinned cable disconnected' Direct @($offline,$other) -pin ($adapter.GetField('Id',$instance).GetValue($offline))
Confirm-Plan 'Pin second cable' Direct @($wired,$other) Direct $other '0.0.0.0' $true ($adapter.GetField('Id',$instance).GetValue($other))
$adapter.GetField('GatewayOnline',$instance).SetValue($wired,$true)
Confirm-Plan 'Reachable configured route' Auto @($wifi,$wired) Router $wired '192.168.1.254'
$ip = $asm.GetType('HM30.IpRoutes')
$lookup = @('127.0.0.1',$null)
$null = $ip.GetMethod('Best',$static).Invoke($null,$lookup)
if ($lookup[1] -ne '127.0.0.1' -or !$ip.GetMethod('Table',$static).Invoke($null,@()).Length) { throw 'Route lookup' }
'PASS Windows IPv4 route lookup'
