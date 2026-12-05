#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$')]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'Switcheroo\Switcheroo.csproj'
$output = Join-Path $PSScriptRoot 'Output'
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ([System.Guid]::NewGuid().ToString('N'))
$iscc = Join-Path $PSScriptRoot 'InnoSetup\ISCC.exe'
$setupName = 'switcheroo-setup.exe'
$zipName = 'switcheroo-portable.zip'

function Publish-Switcheroo {
    param([string] $Variant, [switch] $Portable)

    $variantRoot = Join-Path $stage $Variant
    $publishDir = Join-Path $variantRoot 'publish'
    $publishArgs = @(
        'publish', $project, '--configuration', 'Release', '--runtime', 'win-x64',
        '--self-contained', 'true', '--output', $publishDir,
        '--artifacts-path', (Join-Path $variantRoot 'build'),
        # Redirecting SDK outputs also changes its default bin/obj glob exclusions.
        '-p:DefaultItemExcludesInProjectFolder=bin/**%3Bobj/**'
    )
    if ($Version) {
        $publishArgs += "-p:Version=$Version", "-p:AssemblyVersion=$Version", "-p:FileVersion=$Version"
    }
    if ($Portable) {
        $publishArgs += '-p:PortableBuild=true'
    }

    & dotnet @publishArgs | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $Variant (exit code $LASTEXITCODE)."
    }

    $exe = Get-Item -LiteralPath (Join-Path $publishDir 'switcheroo.exe')
    if ($Version) {
        $info = $exe.VersionInfo
        $actualVersion = '{0}.{1}.{2}.{3}' -f $info.FileMajorPart, $info.FileMinorPart,
            $info.FileBuildPart, $info.FilePrivatePart
        if ([version] $actualVersion -ne [version] $Version) {
            throw "$Variant switcheroo.exe has file version $actualVersion, expected $Version."
        }
    }
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE.txt') -Destination $publishDir
    return $publishDir
}

New-Item -ItemType Directory -Path $stage | Out-Null
try {
    # Resolve the SDK from the same directory regardless of the caller's location.
    Push-Location -LiteralPath $repo
    try {
        $installerPublish = Publish-Switcheroo -Variant 'installed'
        $portablePublish = Publish-Switcheroo -Variant 'portable' -Portable
    }
    finally {
        Pop-Location
    }

    & $iscc "/DMyAppPath=$installerPublish" "/O$stage" (Join-Path $PSScriptRoot 'Installer.iss')
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compilation failed (exit code $LASTEXITCODE)."
    }

    # Windows PowerShell's ZIP API otherwise writes legacy backslash separators.
    [System.AppContext]::SetSwitch('Switch.System.IO.Compression.ZipFile.UseBackslash', $false)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $stage $zipName
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $portablePublish, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    $setup = Get-Item -LiteralPath (Join-Path $stage $setupName)
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    Copy-Item -LiteralPath $setup.FullName, $zip -Destination $output -Force
    Write-Host "Packages written to $output"
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
