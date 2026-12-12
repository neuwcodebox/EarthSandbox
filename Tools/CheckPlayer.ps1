# Run real D3D12 frames in a separate Windows Player. Output stays under Artifacts/.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Build,
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Test = 'quiet',
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Label = '',
    [int]$Width = 1920,
    [int]$Height = 1080,
    [switch]$SampleGpu,
    [switch]$Window,
    [switch]$D3D11
)
$ErrorActionPreference = 'Stop'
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
$arguments = @('-parentHWND', $hostWindow.Handle.ToInt64().ToString(), 'delayed', '-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height",
    '-earth-verify', $Test, '-earth-out', ('"' + $folder + '"'), '-logFile', ('"' + $log + '"'))
if ($Window) { $arguments += '-earth-window' }
if ($D3D11) { $arguments += '-force-d3d11' }
$player = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -WorkingDirectory $root -PassThru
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
$hostWindow.Dispose()
if ((Test-Path -LiteralPath $report) -and (Get-Item -LiteralPath $report).LastWriteTimeUtc -ge $start) {
    Get-Content -LiteralPath $report -Encoding utf8
} else {
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 35 }
    throw "Player did not write a fresh report, inspect $log"
}
if ($Window -and -not $attached) { throw 'Unity Player window was never attached' }
if ($player.ExitCode -ne 0) { throw "Player exited with code $($player.ExitCode), inspect $log" }
