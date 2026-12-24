param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power',
    [string]$DefaultPayloadPath = '',
    [switch]$SinglePayload
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'test-offline.ps1') -GameDir $GameDir

$package = Join-Path $root 'dist\SPEAR'
$tables = Join-Path $package 'rcs_tables'
if (Test-Path -LiteralPath $package) {
    Remove-Item -LiteralPath $package -Recurse -Force
}
New-Item -ItemType Directory -Path $tables -Force | Out-Null

$builtGameDll = Join-Path $root 'src\SPEAR.Game\bin\Release\netstandard2.1\SPEAR.Game.dll'

if ($SinglePayload) {
    Copy-Item -LiteralPath $builtGameDll -Destination (Join-Path $package 'SPEAR.Game.dll') -Force
} else {
    $resolvedDefault = if (-not [string]::IsNullOrWhiteSpace($DefaultPayloadPath)) {
        $DefaultPayloadPath
    } else {
        Join-Path $root '.game-ref\bins\default\SPEAR.Game.default-0.9.3.dll'
    }
    if (-not (Test-Path -LiteralPath $resolvedDefault)) {
        throw "Default branch payload not found at '$resolvedDefault'. Pass -DefaultPayloadPath or -SinglePayload."
    }

    $loaderCsproj = Join-Path $root 'src\SPEAR.Loader\SPEAR.Loader.csproj'
    dotnet build $loaderCsproj -c Release -p:GameDir="$GameDir" --nologo -v minimal
    if ($LASTEXITCODE -ne 0) {
        throw "SPEAR.Loader build failed with exit code $LASTEXITCODE"
    }

    $loaderDll = Join-Path $root 'src\SPEAR.Loader\bin\Release\netstandard2.1\SPEAR.Loader.dll'
    Copy-Item -LiteralPath $loaderDll -Destination (Join-Path $package 'SPEAR.Game.dll') -Force
    Copy-Item -LiteralPath $builtGameDll -Destination (Join-Path $package 'SPEAR.stable.bin') -Force
    Copy-Item -LiteralPath $resolvedDefault -Destination (Join-Path $package 'SPEAR.default.bin') -Force
}

Copy-Item -LiteralPath (Join-Path $root 'workshop\_info.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\preview.jpg') -Destination $package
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

Write-Output "SPEAR package built at $package ($(if ($SinglePayload) { 'single payload' } else { 'dual payload: default + stable' }))"
