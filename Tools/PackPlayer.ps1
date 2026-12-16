# Run in PowerShell 7 after a clean Windows x64 Player build.
param(
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Build = 'EarthSandbox-Play',
    [switch]$GuideOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$builds = Join-Path $root 'Builds'
$source = (Resolve-Path -LiteralPath (Join-Path $builds $Build)).ProviderPath
$zip = Join-Path $builds "$Build-Windows-x64.zip"
$check = Join-Path $builds ("Verify-" + [guid]::NewGuid().ToString('N').Substring(0,8))
$notices = 'EarthSandbox_Data/StreamingAssets/Notices'
foreach ($name in 'EarthSandbox.exe','UnityPlayer.dll','EarthSandbox_Data/level0',
    'EarthSandbox_Data/Plugins/x86_64/lib_burst_generated.dll','MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll',
    "$notices/FieldRecordings.txt","$notices/Pretendard-OFL.txt","$notices/LiberationSans - OFL.txt") {
    if ((Get-Item -LiteralPath (Join-Path $source $name)).Length -eq 0) { throw "Empty $name" }
}

# The guide shipped alongside the executable follows the controls in README.
$readme = Get-Content -LiteralPath (Join-Path $root 'README.md') -Raw -Encoding utf8
$guide = ($readme -split '(?m)^## Unity')[0].Trim()
$screens = Join-Path $source 'docs/screenshots'
New-Item -ItemType Directory -Path $screens -Force | Out-Null
foreach ($image in [regex]::Matches($guide, '!\[[^\[\]\r\n]*\]\((docs/screenshots/[\w-]+\.webp)\)')) {
    Copy-Item -LiteralPath (Join-Path $root $image.Groups[1].Value) -Destination $screens
}
$guide += "`n`n## 글꼴과 현장 녹음 자료`n`n저작자와 사용 조건은 $notices 폴더에서 확인할 수 있습니다.`n"
Set-Content -LiteralPath (Join-Path $source 'README.md') -Value $guide -Encoding utf8NoBOM
if ($GuideOnly) { return }
$files = Get-ChildItem -LiteralPath $source -File -Recurse | Where-Object {
    $_.FullName -notmatch '_BackUpThisFolder_ButDontShipItWithYourGame[\\/]' -and $_.Extension -ne '.pdb'
}
$temp = "$check.zip"
$archive = [IO.Compression.ZipFile]::Open($temp,'Create')
try {
    foreach ($file in $files) {
        $rel = [IO.Path]::GetRelativePath($source,$file.FullName).Replace('\','/')
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$rel,'Optimal')
    }
} finally { $archive.Dispose() }

[IO.Compression.ZipFile]::ExtractToDirectory($temp,$check)
foreach ($file in $files) {
    $rel = [IO.Path]::GetRelativePath($source,$file.FullName)
    $copy = Join-Path $check $rel
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
        throw "Package verification failed for $rel"
    }
}
Move-Item -LiteralPath $temp -Destination $zip -Force
$sha = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$zip.sha256" -Encoding ascii -Value "$sha  $(Split-Path -Leaf $zip)"
"Checked $($files.Count) files in $check"
"$zip, $((Get-Item -LiteralPath $zip).Length) bytes, SHA-256 $sha"
"Player check: .\Tools\CheckPlayer.ps1 -Build $(Split-Path -Leaf $check) -Test live -Isolated"
