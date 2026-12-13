# Run real D3D12 frames in a separate Windows Player. Output stays under Artifacts/.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Build,
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Test = 'quiet',
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Label = '',
    [int]$Width = 1920,
    [int]$Height = 1080,
    [switch]$SampleGpu,
    [switch]$SampleLoad,
    [switch]$ImpactFrames,
    [switch]$Window,
    [switch]$Isolated,
    [switch]$DefaultSize,
    [switch]$D3D11
)
$ErrorActionPreference = 'Stop'
if ($Window -and $Isolated) { throw 'Choose either -Window or -Isolated' }
if ($DefaultSize -and !$Isolated) { throw '-DefaultSize needs -Isolated' }
if ($Test -eq 'display' -and !$Isolated) { throw 'An embedded Player cannot own the resolution. Use -Isolated.' }
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$exe = (Resolve-Path -LiteralPath (Join-Path $root "Builds/$Build/EarthSandbox.exe")).Path
if (-not $Label) { $Label = $Test }
$folder = Join-Path $root "Artifacts/$Build/$Label"
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$log = Join-Path $folder 'player.log'
$report = Join-Path $folder 'report.txt'
$start = [DateTime]::UtcNow
# Keep the normal Windows graphics threading model without taking foreground focus.
# -Window shows the real swapchain outside the desktop with UI.
# -Isolated uses a regular window on a private test desktop. It never switches desktops.
# Otherwise the Player submits one offscreen HDRP request every frame.
Add-Type -AssemblyName System.Windows.Forms
$hostWindow = New-Object System.Windows.Forms.Form
$hostWindow.ShowInTaskbar = $false
if ($Window) {
    if (-not ('PlayerHost' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PlayerHost.cs') }
    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $hostWindow.StartPosition = 'Manual'
    $hostWindow.FormBorderStyle = 'None'
    $hostWindow.Location = [System.Drawing.Point]::new($bounds.Right + 10,$bounds.Bottom + 10)
    $attached = $false
}
$hostWindow.ClientSize = New-Object System.Drawing.Size($Width,$Height)
$arguments = @()
if (!$Isolated) { $arguments += @('-parentHWND', $hostWindow.Handle.ToInt64().ToString(), 'delayed') }
if (!$DefaultSize) { $arguments += @('-screen-fullscreen','0','-screen-width',"$Width",'-screen-height',"$Height") }
$arguments += @('-earth-verify', $Test, '-earth-out', ('"' + $folder + '"'), '-logFile', ('"' + $log + '"'))
if ($Window -or $Isolated) { $arguments += '-earth-window' }
if ($SampleLoad) { $arguments += '-earth-load' }
if ($ImpactFrames) { $arguments += '-earth-frames' }
if ($D3D11) { $arguments += '-force-d3d11' }
$privateDesktop = $null
try {
    if ($Isolated) {
        if (-not ('PlayerDesktop' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PlayerDesktop.cs') }
        $privateDesktop = [PlayerDesktop]::new()
        $player = $privateDesktop.Launch($root,$exe,($arguments -join ' '))
    } else {
        $player = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -WorkingDirectory $root -PassThru
    }
    Write-Output "Player $($player.Id)   $Build/$Test   ${Width}x${Height}"
    $gpu = $SampleGpu -and (Get-Command 'nvidia-smi.exe' -ErrorAction SilentlyContinue)
    if ($gpu) {
        $gpuPath = Join-Path $folder 'device.csv'
        Set-Content -LiteralPath $gpuPath -Encoding utf8 -Value 'time,gpuPercent,totalUsedMiB,powerW'
    }
    $memoryPath = Join-Path $folder 'memory.csv'
    Set-Content -LiteralPath $memoryPath -Encoding utf8 -Value 'elapsedMs,residentMiB,dedicatedMiB'
    $lastSample = [DateTime]::MinValue
    while (-not $player.WaitForExit(80)) {
        [System.Windows.Forms.Application]::DoEvents()
        if ($Window -and -not $attached) {
            $attached = [PlayerHost]::Attach($player,$hostWindow.Handle,$Width,$Height,$bounds.Right + 10,$bounds.Bottom + 10)
            if ($attached) { Write-Output 'Hosting Unity Player window outside desktop' }
        }
        if (([DateTime]::UtcNow - $lastSample).TotalSeconds -ge 1.2) {
            $lastSample = [DateTime]::UtcNow
            $player.Refresh()
            if ($player.HasExited) { break }
            $working = [int]($player.WorkingSet64 / 1MB)
            $vram = ''
            if ($gpu) {
                $sample = & nvidia-smi.exe --query-gpu=timestamp,utilization.gpu,memory.used,power.draw --format=csv,noheader,nounits
                Add-Content -LiteralPath $gpuPath -Encoding utf8 -Value $sample
                try {
                    $counter = Get-Counter -Counter "\GPU Process Memory(pid_$($player.Id)_*)\Dedicated Usage" -ErrorAction Stop
                    $vram = [int](($counter.CounterSamples | Measure-Object CookedValue -Sum).Sum / 1MB)
                } catch { $vram = '' }
            }
            $stamp = [int](($lastSample - $start).TotalMilliseconds)
            Add-Content -LiteralPath $memoryPath -Encoding utf8 -Value "$stamp,$working,$vram"
        }
        if (([DateTime]::UtcNow - $start).TotalSeconds -gt 300) {
            $player.Refresh()
            if (-not $player.HasExited -and $player.MainModule.FileName -eq $exe) { $player.Kill() }
            throw "Player check timed out, inspect $log"
        }
    }
    $player.WaitForExit()
    $code = if ($Isolated) { $privateDesktop.ExitCode() } else { $player.ExitCode }
} finally {
    $hostWindow.Dispose()
    if ($privateDesktop) { $privateDesktop.Dispose() }
}
if ((Test-Path -LiteralPath $report) -and (Get-Item -LiteralPath $report).LastWriteTimeUtc -ge $start) {
    Get-Content -LiteralPath $report -Encoding utf8
} else {
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 35 }
    throw "Player did not write a fresh report, inspect $log"
}
if ($Window -and -not $attached) { throw 'Unity Player window was never attached' }
if ($code -ne 0) { throw "Player exited with code $code, inspect $log" }
