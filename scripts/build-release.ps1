[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidatePattern('^\d+\.\d+\.\d+(?:\.\d+)?$')]
    [string]$Version = '1.0.0',

    [ValidateSet('win-x64')]
    [string]$Runtime = 'win-x64',

    [switch]$SkipTests,

    [switch]$NoInstaller
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $repoRoot 'MaterialSteam.sln'
$appProject = Join-Path $repoRoot 'src\MaterialSteam.App\MaterialSteam.App.csproj'
$installerScript = Join-Path $repoRoot 'installer\MaterialSteam.iss'
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$publishDir = Join-Path (Join-Path $artifactsRoot 'publish') $Runtime
$installerDir = Join-Path $artifactsRoot 'installer'
$installerPath = Join-Path $installerDir 'MaterialSteam-Setup.exe'

function Assert-PathWithinRepository {
    param([Parameter(Mandatory)][string]$Path)

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $rootPrefix = $repoRoot.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if (-not $fullPath.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to modify a path outside the repository: $fullPath"
    }

    return $fullPath
}

function Invoke-NativeCommand {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    Write-Host "> $FilePath $($Arguments -join ' ')" -ForegroundColor DarkGray
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $FilePath"
    }
}

function Find-InnoCompiler {
    $candidates = [System.Collections.Generic.List[string]]::new()

    if (-not [string]::IsNullOrWhiteSpace($env:ISCC_PATH)) {
        $candidates.Add($env:ISCC_PATH)
    }

    $pathCommand = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -ne $pathCommand -and -not [string]::IsNullOrWhiteSpace($pathCommand.Source)) {
        $candidates.Add($pathCommand.Source)
    }

    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $candidates.Add((Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'))
    }

    $programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    if (-not [string]::IsNullOrWhiteSpace($programFilesX86)) {
        $candidates.Add((Join-Path $programFilesX86 'Inno Setup 6\ISCC.exe'))
    }

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return [System.IO.Path]::GetFullPath($candidate)
        }
    }

    throw 'Inno Setup 6 was not found. Install it, add ISCC.exe to PATH, or set ISCC_PATH.'
}

foreach ($requiredPath in @($solution, $appProject, $installerScript)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Required file was not found: $requiredPath"
    }
}

$dotnetCommand = Get-Command 'dotnet.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $dotnetCommand) {
    throw '.NET SDK 9 is required, but dotnet.exe was not found on PATH.'
}

$publishDir = Assert-PathWithinRepository $publishDir
$installerDir = Assert-PathWithinRepository $installerDir
$installerPath = Assert-PathWithinRepository $installerPath

if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
New-Item -ItemType Directory -Path $installerDir -Force | Out-Null

if (Test-Path -LiteralPath $installerPath) {
    Remove-Item -LiteralPath $installerPath -Force
}

$versionParts = @($Version.Split('.'))
while ($versionParts.Count -lt 4) {
    $versionParts += '0'
}
$versionInfoVersion = $versionParts -join '.'

Push-Location $repoRoot
try {
    Invoke-NativeCommand $dotnetCommand.Source @('restore', $solution)
    Invoke-NativeCommand $dotnetCommand.Source @('build', $solution, '--configuration', $Configuration, '--no-restore')

    if (-not $SkipTests) {
        Invoke-NativeCommand $dotnetCommand.Source @(
            'test', $solution,
            '--configuration', $Configuration,
            '--no-build',
            '--no-restore',
            '--logger', 'console;verbosity=normal'
        )
    }

    Invoke-NativeCommand $dotnetCommand.Source @(
        'publish', $appProject,
        '--configuration', $Configuration,
        '--runtime', $Runtime,
        '--self-contained', 'true',
        '--output', $publishDir,
        '-p:PublishSingleFile=false',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        "-p:Version=$Version"
    )

    $publishedExe = Join-Path $publishDir 'MaterialSteam.exe'
    if (-not (Test-Path -LiteralPath $publishedExe -PathType Leaf)) {
        throw "Publish completed without the expected executable: $publishedExe"
    }

    if ($NoInstaller) {
        Write-Host "Self-contained publish created at $publishDir" -ForegroundColor Green
        return
    }

    $isccPath = Find-InnoCompiler
    Invoke-NativeCommand $isccPath @(
        "/DSourceDir=$publishDir",
        "/DOutputDir=$installerDir",
        "/DAppVersion=$Version",
        "/DVersionInfoVersion=$versionInfoVersion",
        $installerScript
    )

    if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
        throw "Inno Setup completed without the expected installer: $installerPath"
    }

    Write-Host "Installer created at $installerPath" -ForegroundColor Green
}
finally {
    Pop-Location
}
