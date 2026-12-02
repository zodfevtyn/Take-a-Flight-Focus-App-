param(
    [Parameter(Mandatory = $true)]
    [string]$Name,
    [switch]$IncludeLocalAssets
)

$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$releaseRoot = Join-Path $workspace "artifacts\releases\$Name"
$publish = Join-Path $releaseRoot 'publish'
$packages = Join-Path $env:USERPROFILE '.nuget\packages'

if (Test-Path -LiteralPath $publish) {
    Remove-Item -LiteralPath $publish -Recurse -Force
}
New-Item -ItemType Directory -Path $publish -Force | Out-Null

$publishArguments = @(
    'publish', (Join-Path $workspace 'src\TakeAFlight.App\TakeAFlight.App.csproj'),
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-o', $publish
)
if ($IncludeLocalAssets) {
    $publishArguments += '-p:IncludeLocalAssets=true'
}
dotnet @publishArguments
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

if (-not (Test-Path -LiteralPath (Join-Path $publish 'Assets\Fonts\NOTICE.txt'))) {
    throw 'The published package is missing the fonts notice.'
}

$licenses = Join-Path $publish 'Licenses'
New-Item -ItemType Directory -Path $licenses -Force | Out-Null

function Copy-License($source, $name) {
    if (-not (Test-Path -LiteralPath $source)) { throw "License source not found: $source" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $licenses $name) -Force
}

function Get-LatestPackageVersion($package) {
    $root = Join-Path $packages $package
    $directory = Get-ChildItem -LiteralPath $root -Directory |
        Sort-Object { try { [version]$_.Name } catch { [version]'0.0.0' } } -Descending |
        Select-Object -First 1
    if ($null -eq $directory) { throw "NuGet package not found: $package" }
    return $directory.FullName
}

$netCoreRuntime = Get-LatestPackageVersion 'microsoft.netcore.app.runtime.win-x64'
$windowsDesktopRuntime = Get-LatestPackageVersion 'microsoft.windowsdesktop.app.runtime.win-x64'
$skiaSharp = Get-LatestPackageVersion 'skiasharp'
$webView2 = Get-LatestPackageVersion 'microsoft.web.webview2'

Copy-License (Join-Path $netCoreRuntime 'LICENSE.TXT') 'DotNet-LICENSE.txt'
Copy-License (Join-Path $netCoreRuntime 'THIRD-PARTY-NOTICES.TXT') 'DotNet-ThirdPartyNotices.txt'
Copy-License (Join-Path $windowsDesktopRuntime 'LICENSE') 'WindowsDesktop-LICENSE.txt'
Copy-License (Join-Path $skiaSharp 'LICENSE.txt') 'SkiaSharp-LICENSE.txt'
Copy-License (Join-Path $skiaSharp 'THIRD-PARTY-NOTICES.txt') 'SkiaSharp-ThirdPartyNotices.txt'
Copy-License (Join-Path $webView2 'LICENSE.txt') 'WebView2-LICENSE.txt'
Copy-License (Join-Path $webView2 'NOTICE.txt') 'WebView2-NOTICE.txt'
Copy-License (Join-Path $workspace 'src\TakeAFlight.App\Assets\Map\MapLibre-LICENSE.txt') 'MapLibre-LICENSE.txt'

$zip = Join-Path $releaseRoot "TakeAFlight-$Name-win-x64.zip"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Ship the executable plus the content folders, matching the earlier
# release layout instead of every intermediate publish file.
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $publish -Recurse -File) {
        $relative = $file.FullName.Substring($publish.Length + 1).Replace('\', '/')
        if ($relative -ne 'TakeAFlight.exe' -and
            -not $relative.StartsWith('Assets/', [System.StringComparison]::Ordinal) -and
            -not $relative.StartsWith('Licenses/', [System.StringComparison]::Ordinal)) {
            continue
        }
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive,
            $file.FullName,
            $relative,
            [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $archive.Dispose()
}

$exe = Join-Path $publish 'TakeAFlight.exe'
Write-Output "PUBLISH $publish"
Write-Output "EXE     $([math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1)) MB"
Write-Output "ZIP     $zip ($([math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)) MB)"
