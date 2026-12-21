[CmdletBinding()]
param(
    [string]$Version,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [ValidateSet('win-x64')][string]$Runtime = 'win-x64',
    [switch]$SkipTests,
    [switch]$SkipInstaller
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    if (!$Version) { $Version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version }
    if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-(?:(?:0|[1-9]\d*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$') {
        throw "Invalid semantic version: $Version"
    }
    if (!$SkipTests) {
        dotnet test -c $Configuration "-p:Version=$Version"
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    }
    foreach ($project in @('App','Cli')) {
        $output = "artifacts/publish/$Runtime/" + $project.ToLowerInvariant()
        dotnet publish "src/DBI.ModbusSlave.$project" -c $Configuration -r $Runtime --self-contained true "-p:Version=$Version" -o $output
        if ($LASTEXITCODE) { throw "$project publish failed." }
    }
    if (!$SkipInstaller) {
        $compiler = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
        foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, "$env:LOCALAPPDATA/Programs", $env:LOCALAPPDATA)) {
            foreach ($major in @(7,6)) {
                $candidate = Join-Path $base "Inno Setup $major/ISCC.exe"
                if (!$compiler -and (Test-Path $candidate)) { $compiler = $candidate }
            }
        }
        if (!$compiler) { throw 'ISCC.exe not found. Install Inno Setup 6/7 or use -SkipInstaller.' }
        $numericVersion = ($Version -split '[-+]')[0]
        & $compiler "/DProductVersion=$Version" "/DNumericVersion=$numericVersion" "/DTargetRuntime=$Runtime" installer/DBI.ModbusSlave.iss
        if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    }
} finally { Pop-Location }

