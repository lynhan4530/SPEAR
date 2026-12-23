param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'test-offline.ps1') -GameDir $GameDir

$package = Join-Path $root 'dist\SPEAR'
$tables = Join-Path $package 'rcs_tables'
New-Item -ItemType Directory -Path $tables -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'src\SPEAR.Game\bin\Release\netstandard2.1\SPEAR.Game.dll') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\_info.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\preview.png') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\cec_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\ew_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\radar_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\seeker_profiles.template.ini') -Destination $package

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
