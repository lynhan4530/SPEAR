param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power',
    [string]$DefaultPayloadPath = '',
    [string]$DefaultBranch = 'release/default-0.9.3',
    [switch]$RebuildDefault,
    [switch]$SinglePayload
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Get-SpearSourceVersion {
    param(
        [string]$FilePath,
        [string]$ConstName
    )
    if (-not (Test-Path -LiteralPath $FilePath)) {
        throw "Source version file not found: '$FilePath'."
    }
    $content = Get-Content -LiteralPath $FilePath -Raw
    $pattern = "internal\s+const\s+string\s+$([regex]::Escape($ConstName))\s*=\s*""(\d+\.\d+\.\d+\.\d+)"""
    $match = [regex]::Match($content, $pattern)
    if (-not $match.Success) {
        throw "Could not parse $ConstName from '$FilePath'."
    }
    return $match.Groups[1].Value
}

function Get-EmbeddedSpearPluginVersion {
    param(
        [string]$DllPath
    )
    if (-not (Test-Path -LiteralPath $DllPath)) {
        return $null
    }
    $bytes = [System.IO.File]::ReadAllBytes($DllPath)
    $ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
    $match = [regex]::Match($ascii, 'com\.spear\.seapower[\x01-\x7F]SPEAR[\x01-\x7F](\d+\.\d+\.\d+\.\d+)')
    if (-not $match.Success) {
        return $null
    }
    return $match.Groups[1].Value
}

$expectedVersion = Get-SpearSourceVersion -FilePath (Join-Path $root 'src\SPEAR.Game\SpearPlugin.cs') -ConstName 'Version'
if (-not $SinglePayload) {
    $loaderSourceVersion = Get-SpearSourceVersion -FilePath (Join-Path $root 'src\SPEAR.Loader\SpearLoaderPlugin.cs') -ConstName 'PluginVersion'
    if ($loaderSourceVersion -ne $expectedVersion) {
        throw "Version mismatch: SpearLoaderPlugin.PluginVersion ($loaderSourceVersion) != SpearPlugin.Version ($expectedVersion)."
    }

    $resolvedDefaultEarly = if (-not [string]::IsNullOrWhiteSpace($DefaultPayloadPath)) {
        $DefaultPayloadPath
    } else {
        Join-Path $root '.game-ref\bins\default\SPEAR.Game.default-0.9.3.dll'
    }

    if (-not $RebuildDefault) {
        if (-not (Test-Path -LiteralPath $resolvedDefaultEarly)) {
            throw "Default branch payload not found at '$resolvedDefaultEarly'. Pass -DefaultPayloadPath, -RebuildDefault, or -SinglePayload."
        }
        $earlyDefaultVer = Get-EmbeddedSpearPluginVersion -DllPath $resolvedDefaultEarly
        if ($earlyDefaultVer -ne $expectedVersion) {
            throw "Default branch payload version mismatch: '$resolvedDefaultEarly' embeds '$earlyDefaultVer' but SpearPlugin.Version is '$expectedVersion'. Sync '$DefaultBranch' and re-run with -RebuildDefault."
        }
    }
}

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

    if ($RebuildDefault) {
        $defaultScriptsDll = Join-Path $root '.game-ref\bins\default\Seapower-Scripts.dll'
        if (-not (Test-Path -LiteralPath $defaultScriptsDll)) {
            throw "Default branch Seapower-Scripts.dll not found at '$defaultScriptsDll'."
        }

        $tempWorktree = Join-Path ([System.IO.Path]::GetTempPath()) ("spear-default-build-" + [guid]::NewGuid().ToString('N'))
        Write-Output "Rebuilding default payload from '$DefaultBranch' in temp worktree '$tempWorktree'..."
        git -C $root worktree add --detach $tempWorktree $DefaultBranch
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to create temp worktree for '$DefaultBranch' (exit code $LASTEXITCODE)."
        }

        try {
            $defaultCsproj = Join-Path $tempWorktree 'src\SPEAR.Game\SPEAR.Game.csproj'
            dotnet build $defaultCsproj -c Release -p:GameDir="$GameDir" -p:SeapowerScriptsDll="$defaultScriptsDll" --nologo -v minimal
            if ($LASTEXITCODE -ne 0) {
                throw "Default branch SPEAR.Game build failed with exit code $LASTEXITCODE."
            }

            $tempBuiltDll = Join-Path $tempWorktree 'src\SPEAR.Game\bin\Release\netstandard2.1\SPEAR.Game.dll'
            if (-not (Test-Path -LiteralPath $tempBuiltDll)) {
                throw "Expected built default DLL not found at '$tempBuiltDll'."
            }

            $defaultParent = Split-Path -Parent $resolvedDefault
            if (-not (Test-Path -LiteralPath $defaultParent)) {
                New-Item -ItemType Directory -Path $defaultParent -Force | Out-Null
            }
            Copy-Item -LiteralPath $tempBuiltDll -Destination $resolvedDefault -Force
        }
        finally {
            git -C $root worktree remove --force $tempWorktree
            if (Test-Path -LiteralPath $tempWorktree) {
                Remove-Item -LiteralPath $tempWorktree -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }

    if (-not (Test-Path -LiteralPath $resolvedDefault)) {
        throw "Default branch payload not found at '$resolvedDefault'. Pass -DefaultPayloadPath, -RebuildDefault, or -SinglePayload."
    }

    $stableEmbeddedVer = Get-EmbeddedSpearPluginVersion -DllPath $builtGameDll
    if ($stableEmbeddedVer -ne $expectedVersion) {
        throw "Stable payload version mismatch: '$builtGameDll' embeds '$stableEmbeddedVer' but SpearPlugin.Version is '$expectedVersion'."
    }

    $defaultEmbeddedVer = Get-EmbeddedSpearPluginVersion -DllPath $resolvedDefault
    if ($defaultEmbeddedVer -ne $expectedVersion) {
        throw "Default branch payload version mismatch: '$resolvedDefault' embeds '$defaultEmbeddedVer' but SpearPlugin.Version is '$expectedVersion'. Sync '$DefaultBranch' and re-run with -RebuildDefault."
    }

    $loaderCsproj = Join-Path $root 'src\SPEAR.Loader\SPEAR.Loader.csproj'
    dotnet build $loaderCsproj -c Release -p:GameDir="$GameDir" --nologo -v minimal
    if ($LASTEXITCODE -ne 0) {
        throw "SPEAR.Loader build failed with exit code $LASTEXITCODE"
    }

    $loaderDll = Join-Path $root 'src\SPEAR.Loader\bin\Release\netstandard2.1\SPEAR.Loader.dll'
    $loaderEmbeddedVer = Get-EmbeddedSpearPluginVersion -DllPath $loaderDll
    if ($loaderEmbeddedVer -ne $expectedVersion) {
        throw "SPEAR.Loader embedded version mismatch: '$loaderDll' embeds '$loaderEmbeddedVer' but SpearPlugin.Version is '$expectedVersion'."
    }

    Copy-Item -LiteralPath $loaderDll -Destination (Join-Path $package 'SPEAR.Game.dll') -Force
    Copy-Item -LiteralPath $builtGameDll -Destination (Join-Path $package 'SPEAR.stable.bin') -Force
    Copy-Item -LiteralPath $resolvedDefault -Destination (Join-Path $package 'SPEAR.default.bin') -Force
    Write-Output "Version parity verified: Loader=$loaderEmbeddedVer, stable=$stableEmbeddedVer, default=$defaultEmbeddedVer"
}

Copy-Item -LiteralPath (Join-Path $root 'workshop\_info.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\preview.jpg') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\cec_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\ew_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\radar_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\rcs_profiles.template.ini') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'workshop\MODDER_COMPATIBILITY.md') -Destination $package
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
