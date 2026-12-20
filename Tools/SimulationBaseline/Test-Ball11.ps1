# Run from the project with the Release build and the extracted reference folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReferenceDirectory,
    [string]$Assembly = (Join-Path $PSScriptRoot "bin/Release/net8.0/SimulationBaseline.dll"),
    [switch]$Scalar
)

$ErrorActionPreference = 'Stop'
$assemblyPath = (Resolve-Path -LiteralPath $Assembly).Path
$reference = (Resolve-Path -LiteralPath $ReferenceDirectory).Path
$work = Join-Path $PSScriptRoot ("obj/ball11-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$previous = $env:DOTNET_EnableHWIntrinsic
Push-Location (Join-Path $PSScriptRoot '../..')
try {
    if ($Scalar) { $env:DOTNET_EnableHWIntrinsic = '0' }
    Write-Output "Results $work"
    foreach ($inputPath in 'Assets/StreamingAssets/GameConfig.json','Assets/StreamingAssets/FM27_Oyun.dat') {
        $expected = (Get-Content -LiteralPath (Join-Path $reference 'inputs.txt') -Encoding UTF8) -match (' ' + [regex]::Escape($inputPath) + '$')
        $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $inputPath).Hash + ' ' + $inputPath
        if (@($expected).Count -ne 1 -or $expected[0] -ne $actual) { throw "Different input $inputPath" }
    }
    foreach ($mode in 'integrity','ball11') {
        $count = if ($mode -eq 'integrity') { 24 } else { 128 }
        $path = Join-Path $work ($mode + '.csv')
        & dotnet $assemblyPath $count ('--' + $mode) $path
        if ($LASTEXITCODE -ne 0) { throw "Simulation failed $mode" }
        # Compare data rows, independent of BOM and platform line endings.
        $expected = @(Get-Content -LiteralPath (Join-Path $reference ($mode + '.csv')) -Encoding UTF8)
        $actual = @(Get-Content -LiteralPath $path -Encoding UTF8)
        if ($actual.Count -ne $expected.Count -or $actual.Count -lt 2) { throw "Row count mismatch $mode" }
        for ($i = 0; $i -lt $actual.Count; $i++) {
            if ($expected[$i] -cne $actual[$i]) {
                throw "$mode row $($i+1) differs. Expected $($expected[$i]) actual $($actual[$i])"
            }
        }
        Write-Output "$mode PASS $($actual.Count-1)"
    }
} finally {
    Pop-Location
    $env:DOTNET_EnableHWIntrinsic = $previous
}
