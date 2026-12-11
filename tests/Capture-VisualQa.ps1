param(
    [Parameter(Mandatory)]
    [ValidateSet('before', 'after')]
    [string] $Phase,

    [string] $ProductionDirectory,
    [string] $ExpectedProductionSha256
)

$ErrorActionPreference = 'Stop'
$testsRoot = Join-Path $env:LOCALAPPDATA 'SwitcherooDesktopsBuild\tests'
$probes = Join-Path $testsRoot 'probes'
$results = Join-Path $testsRoot "results\visual-$Phase"
$captures = Join-Path $testsRoot "captures\$Phase"
$runner = Join-Path $probes "visual-$Phase"
if (-not $ProductionDirectory) {
    $ProductionDirectory = if ($Phase -eq 'before') {
        Join-Path $probes 'visual-baseline-05bd0a0\portable-publish'
    } else {
        Join-Path (Split-Path $testsRoot) 'portable\publish'
    }
}

function Copy-ProbeFiles($Source, $Destination) {
    Get-ChildItem -LiteralPath $Source -File |
        Where-Object { $_.Name -notlike '*.settings*' } |
        Copy-Item -Destination $Destination -Force
    $runtimes = Join-Path $Source 'runtimes'
    if (Test-Path -LiteralPath $runtimes) {
        Copy-Item -LiteralPath $runtimes -Destination $Destination -Recurse -Force
    }
}

New-Item -ItemType Directory -Path $results, $captures, $runner -Force | Out-Null
$actual = (Get-FileHash -LiteralPath (Join-Path $ProductionDirectory 'switcheroo.dll')).Hash
if ($ExpectedProductionSha256 -and $actual -ne $ExpectedProductionSha256) {
    throw "Unexpected production assembly: $actual"
}
Write-Output "production_sha256=$actual production_directory=$ProductionDirectory"
Copy-ProbeFiles $probes $runner
Copy-ProbeFiles $ProductionDirectory $runner

foreach ($theme in 'Light', 'Dark') {
    foreach ($scale in 100, 150) {
        $fixture = "$($theme.ToLowerInvariant())-$scale"
        $folder = Join-Path $captures $fixture
        $log = Join-Path $results "$fixture.log"
        # Windows PowerShell 5.1 would otherwise stop at the first redirected native stderr line.
        $ErrorActionPreference = 'Continue'
        & (Join-Path $runner 'Switcheroo.Probes.exe') visual-capture $theme "$scale" $folder *> $log
        $exitCode = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        Get-Content -LiteralPath $log
        if ($exitCode -ne 0) { throw "visual-capture failed: $Phase/$fixture ($exitCode)" }
    }
}
