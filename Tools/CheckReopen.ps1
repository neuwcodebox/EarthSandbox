# Supply the path to the Editor version in ProjectSettings/ProjectVersion.txt.
# Run in PowerShell on Windows. Uses HEAD only, in a fresh directory with no Library.
param([Parameter(Mandatory=$true)][string] $Editor)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath $Editor).ProviderPath
$root=Split-Path -Parent $PSScriptRoot
$hash=git -C $root rev-parse --short HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve HEAD' }
$dir=Join-Path $root ("Artifacts/Import-$hash-"+[guid]::NewGuid().ToString('N').Substring(0,6))
$null=New-Item -ItemType Directory -Path $dir
$project=Join-Path $dir 'Project'
$zip=Join-Path $dir 'Sources.zip'
git -C $root archive --format=zip --output $zip HEAD -- Assets Packages ProjectSettings
if ($LASTEXITCODE -ne 0) { throw 'Cannot archive HEAD' }
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip,$project)
$tests=New-Item -ItemType Directory -Path (Join-Path $project 'Assets/Editor')
foreach ($tool in 'CheckReopen.cs','BakeType.cs') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $tool) -Destination $tests.FullName
}
$log=Join-Path $dir 'Unity.log'
$report=Join-Path $project 'Reopen.txt'
"Checking $hash in $dir"
$arguments=@('-batchmode','-quit','-force-d3d12','-projectPath',('"'+$project+'"'),
    '-logFile',('"'+$log+'"'),'-executeMethod','CheckReopen.Run')
$run=Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
if ($run.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
    if (Test-Path -LiteralPath $log) {
        Select-String -LiteralPath $log -Pattern 'error CS|Exception:|Aborting batchmode|error:' | Select-Object -Last 12
    }
    throw "Unity import failed. Inspect $log"
}
Get-Content -LiteralPath $report
