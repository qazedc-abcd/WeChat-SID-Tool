param([string]$Output = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
$vendorArchive = Join-Path $PSScriptRoot 'vendor\mitmproxy-12.3.1-windows-x86_64.zip'
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'vendor\mitmproxy\mitmdump.exe'))) {
    New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot 'vendor') -Force | Out-Null
    if (!(Test-Path -LiteralPath $vendorArchive)) {
        Invoke-WebRequest -Uri 'https://downloads.mitmproxy.org/12.3.1/mitmproxy-12.3.1-windows-x86_64.zip' -OutFile $vendorArchive
    }
    Expand-Archive -LiteralPath $vendorArchive -DestinationPath (Join-Path $PSScriptRoot 'vendor\mitmproxy') -Force
}
$package = Join-Path $Output 'WeChat-SID-Tool-windows-x64'
New-Item -ItemType Directory -Path $package -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $package 'runtime') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $package 'licenses') -Force | Out-Null
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.dll /reference:System.Web.Extensions.dll "/out:$(Join-Path $package 'WeChat-SID-Tool.exe')" (Join-Path $PSScriptRoot 'SidTool.cs')
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'capture_addon.py') -Destination $package
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination (Join-Path $package '使用说明.md')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $package 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'vendor\mitmproxy\mitmdump.exe') -Destination (Join-Path $package 'runtime\mitmdump.exe')
Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/mitmproxy/mitmproxy/v12.3.1/LICENSE' -OutFile (Join-Path $package 'licenses\MITMPROXY-LICENSE.txt')
$archiveHash = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'vendor\mitmproxy-12.3.1-windows-x86_64.zip') -Algorithm SHA256).Hash.ToLowerInvariant()
$runtimeHash = (Get-FileHash -LiteralPath (Join-Path $package 'runtime\mitmdump.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
@{
    name = 'WeChat SID Tool'
    version = '1.0.0'
    platform = 'windows-x64'
    runtimeVersion = 'mitmproxy 12.3.1'
    runtimeSource = 'https://downloads.mitmproxy.org/12.3.1/mitmproxy-12.3.1-windows-x86_64.zip'
    runtimeArchiveSha256 = $archiveHash
    runtimeExeSha256 = $runtimeHash
    builtAtUtc = [DateTime]::UtcNow.ToString('o')
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'build-info.json') -Encoding utf8NoBOM
Write-Output $package
