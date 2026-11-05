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
$sourceFolder = Join-Path $PSScriptRoot 'source-package\WeChat-SID-Tool-source'
New-Item -ItemType Directory -Path $sourceFolder -Force | Out-Null
$sources = @('SidTool.cs','capture_addon.py','build.ps1','package.ps1','collect_licenses.py','verify_runtime.py','verify_watchdog.py','README.md','LICENSE')
foreach ($file in $sources) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $sourceFolder }
New-Item -ItemType Directory -Path (Join-Path $sourceFolder 'verification') -Force | Out-Null
foreach ($report in @('self-test.json','runtime-verification.json','watchdog-verification.json')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $report) -Destination (Join-Path $sourceFolder 'verification')
}
$sourceArchive = Join-Path $PSScriptRoot 'dist\WeChat-SID-Tool-source-v1.0.0.zip'
Compress-Archive -LiteralPath $sourceFolder -DestinationPath $sourceArchive -CompressionLevel Optimal -Force
foreach ($file in @($archive, $sourceArchive)) {
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $file -Leaf)" | Add-Content -LiteralPath (Join-Path $PSScriptRoot 'dist\SHA256SUMS.txt') -Encoding ascii
}
Get-Item -LiteralPath $archive, $sourceArchive | Select-Object FullName, Length
