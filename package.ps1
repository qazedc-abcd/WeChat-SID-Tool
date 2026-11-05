$ErrorActionPreference = 'Stop'
$package = Join-Path $PSScriptRoot 'dist\WeChat-SID-Tool-windows-x64'
if (!(Test-Path -LiteralPath (Join-Path $package 'WeChat-SID-Tool.exe'))) { throw 'Run build.ps1 first.' }
$manifest = Join-Path $package 'SHA256SUMS.txt'
$lines = Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object FullName -ne $manifest | Sort-Object FullName | ForEach-Object {
    $relative = [IO.Path]::GetRelativePath($package, $_.FullName).Replace('\', '/')
    $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $relative"
}
$lines | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
$archive = Join-Path $PSScriptRoot 'dist\WeChat-SID-Tool-windows-x64-v1.0.0.zip'
Compress-Archive -LiteralPath $package -DestinationPath $archive -CompressionLevel Optimal -Force
$sourceArchive = Join-Path $PSScriptRoot 'dist\WeChat-SID-Tool-source-v1.0.0.zip'
$gitAvailable = Get-Command git -ErrorAction SilentlyContinue
if ($gitAvailable -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot '.git'))) {
    & git -C $PSScriptRoot archive --format=zip --prefix=WeChat-SID-Tool-source/ --output=$sourceArchive HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Source archive failed.' }
} else {
    $sourceFolder = Join-Path $PSScriptRoot 'source-package\WeChat-SID-Tool-source'
    New-Item -ItemType Directory -Path $sourceFolder -Force | Out-Null
    $sources = @('.gitignore','SidTool.cs','capture_addon.py','build.ps1','package.ps1','collect_licenses.py','verify_runtime.py','verify_watchdog.py','README.md','TECHNICAL_HANDOFF.md','RELEASE_NOTES.md','requirements-build.txt','LICENSE')
    foreach ($file in $sources) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $sourceFolder }
    Compress-Archive -LiteralPath $sourceFolder -DestinationPath $sourceArchive -CompressionLevel Optimal -Force
}
$archiveChecksums = @()
foreach ($file in @($archive, $sourceArchive)) {
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $archiveChecksums += "$hash  $(Split-Path $file -Leaf)"
}
$archiveChecksums | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'dist\SHA256SUMS.txt') -Encoding ascii
Get-Item -LiteralPath $archive, $sourceArchive | Select-Object FullName, Length
