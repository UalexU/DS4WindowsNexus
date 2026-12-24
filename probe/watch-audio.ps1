# Records which sound devices and apps change while a controller connects. Read-only: it changes no setting.
param([int]$Seconds = 300)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'NAudio.Core.dll')
Add-Type -Path (Join-Path $PSScriptRoot 'NAudio.Wasapi.dll')
$log = Join-Path $PSScriptRoot 'audio-watch.log'
$enum = New-Object NAudio.CoreAudioApi.MMDeviceEnumerator
$render = [NAudio.CoreAudioApi.DataFlow]::Render; $capture = [NAudio.CoreAudioApi.DataFlow]::Capture
$plugged = [NAudio.CoreAudioApi.DeviceState]'Active, Unplugged, Disabled'
function Write-Line($text) { $line = '{0:HH:mm:ss.f}  {1}' -f (Get-Date), $text; Write-Host $line; Add-Content -LiteralPath $log -Value $line -Encoding UTF8 }
function Get-State {
    $s = @{}
    foreach ($role in 'Multimedia', 'Communications') {
        foreach ($flow in @(@('output', $render), @('input', $capture))) {
            $name = 'none'
            try { $name = $enum.GetDefaultAudioEndpoint($flow[1], [NAudio.CoreAudioApi.Role]$role).FriendlyName } catch { }
            $s["Default $($flow[0]) ($role)"] = $name
        }
    }
    foreach ($d in $enum.EnumerateAudioEndPoints($render, $plugged)) {
        $name = $d.FriendlyName; $s["Device [$name]"] = "$($d.State)"
        if ("$($d.State)" -ne 'Active') { continue }
        try { $v = $d.AudioEndpointVolume; $s["Volume [$name]"] = '{0:P0} muted={1}' -f $v.MasterVolumeLevelScalar, $v.Mute } catch { }
        try {
            $m = $d.AudioSessionManager; $m.RefreshSessions()
            for ($i = 0; $i -lt $m.Sessions.Count; $i++) {
                $x = $m.Sessions[$i]; $p = 'system'
                try { if ($x.GetProcessID) { $p = (Get-Process -Id $x.GetProcessID).ProcessName } } catch { $p = 'ended' }
                if ($p -eq 'ended') { continue }
                $sound = if ("$($x.State)" -like '*Active') { 'playing' } else { 'idle' }
                $s["App $p on [$name]"] = '{0} volume={1:P0} muted={2}' -f $sound, $x.SimpleAudioVolume.Volume, $x.SimpleAudioVolume.Mute
            }
        } catch { }
    }
    $s
}
Set-Content -LiteralPath $log -Value ("Audio watch started {0:yyyy-MM-dd HH:mm:ss}" -f (Get-Date)) -Encoding UTF8
$old = Get-State
foreach ($k in $old.Keys | Sort-Object) { Write-Line "START  $k = $($old[$k])" }
Write-Host "`nNow connect the controller and play for a minute. Close this window when done.`n" -ForegroundColor Green
$end = (Get-Date).AddSeconds($Seconds)
while ((Get-Date) -lt $end) {
    Start-Sleep -Milliseconds 700
    try { $new = Get-State } catch { Write-Line "ERROR $($_.Exception.Message)"; continue }
    foreach ($k in @($old.Keys) + @($new.Keys) | Sort-Object -Unique) {
        $a = if ($old.ContainsKey($k)) { $old[$k] } else { '(absent)' }; $b = if ($new.ContainsKey($k)) { $new[$k] } else { '(gone)' }
        if ($a -ne $b) { Write-Line "CHANGE $k : $a -> $b" }
    }
    $old = $new
}
Write-Line 'Finished'
