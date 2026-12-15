param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power',
    [string]$OutDir = '',
    [switch]$Force,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $root '.game-ref'
}

$managedDir = Join-Path $GameDir 'Sea Power_Data\Managed'
$assemblyName = 'Seapower-Scripts'
$dllPath = Join-Path $managedDir "$assemblyName.dll"

if (-not (Test-Path -LiteralPath $dllPath)) {
    throw "Could not find $dllPath. Pass -GameDir pointing to your Sea Power installation."
}

$ilspy = Get-Command ilspycmd -ErrorAction SilentlyContinue
if (-not $ilspy) {
    throw "ilspycmd not found on PATH. Install it with: dotnet tool install -g ilspycmd"
}

$dllItem = Get-Item -LiteralPath $dllPath
$dllHash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash
$ilspyVersion = (& ilspycmd --version --disable-updatecheck 2>&1 | Select-Object -First 1).ToString().Trim()

$manifestPath = Join-Path $OutDir 'manifest.json'
$targetDir = Join-Path $OutDir $assemblyName

$isUpToDate = $false
if (-not $Force -and (Test-Path -LiteralPath $manifestPath) -and (Test-Path -LiteralPath $targetDir)) {
    try {
        $existing = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        if ($existing.dllSha256 -eq $dllHash -and $existing.ilspyVersion -eq $ilspyVersion) {
            $isUpToDate = $true
        }
    } catch {
        $isUpToDate = $false
    }
}

if ($isUpToDate) {
    Write-Output "Game reference is up to date ($targetDir, SHA256: $($dllHash.Substring(0, 12)))"
    exit 0
}

if ($CheckOnly) {
    Write-Output "Game reference is missing or stale ($targetDir). Run .\scripts\sync-game-ref.ps1 to refresh."
    exit 2
}

Write-Output "Decompiling $assemblyName.dll from $managedDir ..."
$sw = [System.Diagnostics.Stopwatch]::StartNew()

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$stagingRoot = Join-Path $OutDir '.staging'
$stagingTarget = Join-Path $stagingRoot $assemblyName
if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $stagingTarget -Force | Out-Null

& ilspycmd --nested-directories -p --disable-updatecheck -r $managedDir -o $stagingTarget $dllPath
if ($LASTEXITCODE -ne 0) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
    throw "ilspycmd failed with exit code $LASTEXITCODE"
}

if (Test-Path -LiteralPath $targetDir) {
    Remove-Item -LiteralPath $targetDir -Recurse -Force
}
Move-Item -LiteralPath $stagingTarget -Destination $targetDir
Remove-Item -LiteralPath $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue

$csCount = (Get-ChildItem -LiteralPath $targetDir -Filter '*.cs' -Recurse -File).Count
$sw.Stop()

$manifest = [ordered]@{
    assembly        = "$assemblyName.dll"
    gameDir         = $GameDir
    dllSha256       = $dllHash
    dllLength       = $dllItem.Length
    dllLastWriteUtc = $dllItem.LastWriteTimeUtc.ToString('o')
    ilspyVersion    = $ilspyVersion
    fileCount       = $csCount
    generatedAtUtc  = (Get-Date).ToUniversalTime().ToString('o')
}
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $manifestPath -Encoding UTF8

Write-Output "Synced $csCount C# files to $targetDir in $([math]::Round($sw.Elapsed.TotalSeconds, 1))s (SHA256: $($dllHash.Substring(0, 12)))"
