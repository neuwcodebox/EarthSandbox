# Run from PowerShell 7 on Windows. Keep timing and screenshot runs separate.
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string] $Build='EarthSandbox-Play',
    [ValidateSet('Performance','Impacts','Play')][string] $Group='Play',
    [switch] $ReportOnly
)
$ErrorActionPreference='Stop'
$timed=$Group -ne 'Play'
$root=Join-Path (Split-Path -Parent $PSScriptRoot) "Artifacts/$Build"
$player=Join-Path $PSScriptRoot 'CheckPlayer.ps1'
$modes=if ($Group -eq 'Impacts') {
    'quiet maximum big bigForest bigLake burstLoad burstTrain cascade'
} elseif ($timed) {
    'quiet mixed rock wildfire melt entry big maximum bigForest bigLake burstLoad burstTrain quake pines weather cabin storm coast'
} else {
    'works away climate rapid live blastUI pose basin window focus cycles grip slow faultUI disasterUI'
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
        if ($mode -in 'works','away') {
            $trace=Join-Path $dir 'outcome.txt'
            # Matching hashes alone cannot distinguish a complete pair from two empty traces.
            if (!(Select-String -LiteralPath $trace -Pattern '^\w+ \d+ -?\d+ -?\d+ ' -Quiet) -or
                !(Select-String -LiteralPath $trace -Pattern '^\d+ \w+ \w+ ' -Quiet)) {
                throw "Missing events or supports in $trace"
            }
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
    $frameLog=Join-Path $dir 'frames.csv'
    if ([Linq.Enumerable]::Count([IO.File]::ReadLines($frameLog)) -ne (1 + [int]$timing[2])) {
        throw "Frame count mismatch in $frameLog"
    }
    $memory=Import-Csv -LiteralPath (Join-Path $dir 'memory.csv')
    $ram=($memory | Measure-Object residentMiB -Maximum).Maximum
    $dedicated=($memory | Where-Object dedicatedMiB | Measure-Object dedicatedMiB -Maximum).Maximum
    $result=[ordered]@{
        Scene=$mode; Ticks=$timing[1]; Frames=[int]$timing[2]; Fps=[double]$timing[3]
        P99ms=[double]$timing[4]; LongestMs=[double]$timing[5]; Speed=[double]$timing[6]; Limited=[int]$timing[7]
        MainMs=[double]$device[1]; RenderMs=[double]$device[2]
        GpuMs=if ([int]$device[4]) { [double]$device[3] }; GpuSamples=[int]$device[4]
        PeakMiB=$ram; DedicatedMiB=$dedicated
        PeakAwake=[int]$peak[1]; PeakQuads=[int]$peak[2]; PeakFire=[int]$peak[3]; PeakSmoke=[int]$peak[4]
    }
    if ($Group -eq 'Impacts' -and $mode -ne 'quiet') {
        # Partition whole displayed frames by the last completed step.
        # The train's first flash is 42 steps after input. Cascade starts
        # with the same flight as maximum in the same generated world.
        $start=[int]$timing[1].Split('.')[0]
        if ($mode -in 'burstLoad','burstTrain') {
            $at=$start+42
        } else {
            $flight=if ($mode -eq 'cascade') {
                Get-Content -LiteralPath (Join-Path $root 'maximum/report.txt') -Raw
            } else { $report }
            if ($flight -notmatch 'impact=([0-9.]+)s') { throw "No arrival in $dir" }
            $at=[int][Math]::Ceiling([double]$Matches[1]*60)
        }
        $before=$start
        $span=$count=$slow=$early=0
        $seconds=$onset=0.0
        foreach ($f in (Import-Csv -LiteralPath $frameLog)) {
            $tick=[int]$f.tick
            if ($tick -ge $at) {
                $span+=$tick-$before
                $seconds+=[double]$f.ms/1000
                $count++
                $slow+=[int]$f.limited
                if ($tick -lt $at+108) {
                    $onset+=[double]$f.ms/1000
                    $early++
                }
            }
            $before=$tick
        }
        if ($onset -le 0 -or $seconds -le $onset) { throw "No impact interval in $dir" }
        $result.ContactTick=$at
        $result.FirstFps=[Math]::Round($early/$onset,2)
        $result.LaterFps=[Math]::Round(($count-$early)/($seconds-$onset),2)
        $result.ImpactFps=[Math]::Round($count/$seconds,2)
        $result.ImpactSpeed=[Math]::Round($span/(60*$seconds),5)
        $result.ImpactLimited=$slow
    }
    [pscustomobject]$result
}
if (!$timed) {
    $visible=(Get-FileHash -LiteralPath (Join-Path $root 'works/outcome.txt')).Hash
    $other=(Get-FileHash -LiteralPath (Join-Path $root 'away/outcome.txt')).Hash
    if ($visible -ne $other) { throw "Compare the event and support traces under $root" }
    "Same event and support traces, SHA-256 $visible"
}
