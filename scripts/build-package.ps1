param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power',
    [string]$AnchorChainDll
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\SPEAR.Game\SPEAR.Game.csproj'
$testProject = Join-Path $root 'tests\SPEAR.Core.Tests\SPEAR.Core.Tests.csproj'
$buildArguments = @('build', $project, '-c', 'Release', "-p:GameDir=$GameDir")
if ($AnchorChainDll) {
    $buildArguments += "-p:AnchorChainDll=$AnchorChainDll"
}

dotnet @buildArguments
if ($LASTEXITCODE -ne 0) {
    throw "SPEAR build failed with exit code $LASTEXITCODE"
}

dotnet run --project $testProject -c Release
if ($LASTEXITCODE -ne 0) {
    throw "SPEAR Core tests failed with exit code $LASTEXITCODE"
}

$package = Join-Path $root 'dist\SPEAR'
$tables = Join-Path $package 'rcs_tables'
New-Item -ItemType Directory -Path $tables -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'src\SPEAR.Game\bin\Release\netstandard2.1\SPEAR.Game.dll') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\_info.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\cec_profiles.template.ini') -Destination $package

$tableNames = @(
    'aircraft_clean_baselines.csv',
    'store_rcs_profiles.csv',
    'missile_rcs_profiles.csv',
    'vessel_rcs_profiles.csv'
)
foreach ($table in $tableNames) {
    Copy-Item -LiteralPath (Join-Path $root "data\rcs_tables\$table") -Destination $tables
}

Write-Output "SPEAR package built at $package"
