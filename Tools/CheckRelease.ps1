# Run from PowerShell 7 on Windows. Keep timing and screenshot runs separate.
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string] $Build='EarthSandbox',
    [ValidateSet('Performance','Play')][string] $Group='Play',
    [switch] $ReportOnly
)
$ErrorActionPreference='Stop'
$timed=$Group -eq 'Performance'
$root=Join-Path (Split-Path -Parent $PSScriptRoot) "Artifacts/$Build"
$player=Join-Path $PSScriptRoot 'CheckPlayer.ps1'
$modes=if ($timed) {
    'quiet quietBare mixed mixedBare rock wildfire melt entry quake replay pines weather cabin storm coast'
} else {
    'works away climate rapid archive pose basin window focus cycles grip slow'
}
foreach ($mode in $modes.Split(' ')) {
    if (!$ReportOnly) {
        Write-Host "Running $Build / $mode"
        & $player -Build $Build -Test $mode -Isolated -SampleGpu:$timed | Write-Verbose
    }
    $dir=Join-Path $root $mode
    $report=Get-Content -LiteralPath (Join-Path $dir 'report.txt') -Raw -Encoding utf8
    if ($report -notmatch 'errors=0 end=' -or $report -notmatch 'requests=[1-9]\d* mode=Window' -or
        $report -notmatch "mode=$mode pid=" -or $report -notmatch 'display=1920x1080 render=1920x1080 seed=1729') {
        throw "Check scenario, render size, seed or errors in $dir/report.txt"
    }
    if (!$timed) {
        if ($report -notmatch 'focused=True frames=\d+ pointer=True keyboard=True') { throw "Input unavailable in $dir" }
        if ($mode -eq 'archive') {
            if ($report -notmatch 'export=(.+) frames=10') { throw 'Missing frame sequence' }
            $folder=$Matches[1]
            $frames=Get-ChildItem -LiteralPath $folder -Filter 'frame_*.png'
            $meta=Get-Content -LiteralPath (Join-Path $folder 'capture.json') -Raw | ConvertFrom-Json
            if ($frames.Count -ne 10 -or $meta.frames.Count -ne 10) { throw 'Incomplete export' }
        }
        if ($mode -eq 'cycles' -and ([regex]::Matches($report,'(?m)^cycle=').Count -ne 8)) { throw 'Incomplete cycles' }
        "$mode OK"
        continue
    }

    # Zero GPU time means the driver supplied no sample. The Player excludes
    # these rows from the mean but keeps them in the frame count.
    if ($report -notmatch 'tick=(\d+\.\.\d+) samples=(\d+) seconds=\S+ fps=(\S+) p99=(\S+)ms max=(\S+)ms speed=(\S+) limited=(\d+)') {
        throw "Incomplete timing in $dir"
    }
    $timing=$Matches
    if ($report -notmatch 'cpu=(\S+) render=(\S+) wait=\S+ gpu=(\S+) ms gpuSamples=(\d+)') {
        throw "Missing device times in $dir"
    }
    $device=$Matches
    if ($report -notmatch 'peakAwake=(\d+) peakQuads=(\d+) peakFire=(\d+) peakSmoke=(\d+)') { throw "Missing activity in $dir" }
    $peak=$Matches
    if ($report -notmatch 'history=(True|False) range=\S+ retainedMiB=(\S+)') { throw "Missing history usage in $dir" }
    $history=$Matches
    if (($history[1] -eq 'False') -ne $mode.EndsWith('Bare')) { throw "Unexpected recording state in $dir" }
    $frameLog=Join-Path $dir 'frames.csv'
    if ([Linq.Enumerable]::Count([IO.File]::ReadLines($frameLog)) -ne (1 + [int]$timing[2])) {
        throw "Frame count mismatch in $frameLog"
    }
    $memory=Import-Csv -LiteralPath (Join-Path $dir 'memory.csv')
    $ram=($memory | Measure-Object residentMiB -Maximum).Maximum
    $dedicated=($memory | Where-Object dedicatedMiB | Measure-Object dedicatedMiB -Maximum).Maximum
    [pscustomobject]@{
        Scene=$mode; Ticks=$timing[1]; Frames=[int]$timing[2]; Fps=[double]$timing[3]
        P99ms=[double]$timing[4]; LongestMs=[double]$timing[5]; Speed=[double]$timing[6]; Limited=[int]$timing[7]
        MainMs=[double]$device[1]; RenderMs=[double]$device[2]
        GpuMs=if ([int]$device[4]) { [double]$device[3] }; GpuSamples=[int]$device[4]
        PeakMiB=$ram; DedicatedMiB=$dedicated; RetainedMiB=[double]$history[2]
        PeakAwake=[int]$peak[1]; PeakQuads=[int]$peak[2]; PeakFire=[int]$peak[3]; PeakSmoke=[int]$peak[4]
    }
}
if (!$timed) {
    $visible=(Get-FileHash -LiteralPath (Join-Path $root 'works/outcome.txt')).Hash
    $other=(Get-FileHash -LiteralPath (Join-Path $root 'away/outcome.txt')).Hash
    if ($visible -ne $other) { throw "Compare the event and support traces under $root" }
    "Same event and support traces, SHA-256 $visible"
}
