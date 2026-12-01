param([switch]$IncludeLocalAssets)

$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$artifactRoot = Join-Path $workspace 'artifacts'
$slots = foreach ($name in 'app-a', 'app-b') {
    $path = Join-Path $artifactRoot $name
    $output = Join-Path $path 'bin/TakeAFlight.App/debug'
    $assembly = Get-Item -LiteralPath (Join-Path $output 'TakeAFlight.dll') -ErrorAction SilentlyContinue
    [pscustomobject]@{
        Path = $path
        Output = $output
        BuiltAt = if ($null -eq $assembly) { [datetime]::MinValue } else { $assembly.LastWriteTimeUtc }
    }
}

function Test-BuildSlotAvailable($slot) {
    foreach ($name in 'TakeAFlight.exe', 'TakeAFlight.dll') {
        $file = Join-Path $slot.Output $name
        if (Test-Path -LiteralPath $file -PathType Leaf) {
            try {
                $stream = [IO.File]::Open($file, 'Open', 'ReadWrite', 'None')
                $stream.Dispose()
            }
            catch [IO.IOException], [UnauthorizedAccessException] {
                return $false
            }
        }
    }
    return $true
}

$slot = $slots | Sort-Object BuiltAt | Where-Object { Test-BuildSlotAvailable $_ } | Select-Object -First 1
if ($null -eq $slot) {
    throw 'Both application build folders are in use. Close one running copy before rebuilding.'
}

$buildArguments = @('build', (Join-Path $workspace 'TakeAFlight.sln'), '-t:Rebuild', '--artifacts-path', $slot.Path)
if ($IncludeLocalAssets) {
    $buildArguments += '-p:IncludeLocalAssets=true'
}
dotnet @buildArguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output (Join-Path $slot.Output 'TakeAFlight.exe')
