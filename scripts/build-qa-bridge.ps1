param(
    [string]$QaRepo = 'G:\Project\SeaPowerAgyMCP',
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('dist\qa-bridge-' + [guid]::NewGuid().ToString('N'))
$bridgeOut = Join-Path $work 'out'
$probeOut = Join-Path $root 'dist\qa-probe'

New-Item -ItemType Directory -Path $bridgeOut -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $bridgeOut 'probes') -Force | Out-Null
New-Item -ItemType Directory -Path $probeOut -Force | Out-Null

# Build SeaPowerTestBridge cleanly with zero source patching.
$bridgeProj = Join-Path $QaRepo 'src\SeaPowerTestBridge\SeaPowerTestBridge.csproj'
dotnet build $bridgeProj -c Release -m:1 "-p:GameDir=$GameDir" -clp:ErrorsOnly | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'SPEAR QA bridge build failed.'
}

$bridgeBin = Join-Path $QaRepo 'src\SeaPowerTestBridge\bin\Release'
foreach ($dll in @('SeaPowerTestBridge.dll', 'SeaPowerMcpContracts.dll')) {
    Copy-Item -LiteralPath (Join-Path $bridgeBin $dll) -Destination (Join-Path $bridgeOut $dll) -Force
}

# Build QA-only SPEAR.QA.dll (never copied into dist\SPEAR\).
$probeProj = Join-Path $root 'tools\SPEAR.QA\SPEAR.QA.csproj'
dotnet build $probeProj -c Release -m:1 "-p:GameDir=$GameDir" -clp:ErrorsOnly | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'SPEAR.QA probe build failed.'
}

$probeBin = Join-Path $root 'tools\SPEAR.QA\bin\Release'
foreach ($file in @('SPEAR.QA.dll', 'SPEAR.QA.pdb')) {
    $src = Join-Path $probeBin $file
    if (Test-Path $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $probeOut $file) -Force
    }
}
Copy-Item -LiteralPath (Join-Path $probeBin 'SPEAR.QA.dll') -Destination (Join-Path $bridgeOut 'probes\SPEAR.QA.dll') -Force

# Zero Workshop pollution guard.
foreach ($forbidden in @('SeaPowerTestBridge.dll', 'SeaPowerMcpContracts.dll', 'SPEAR.QA.dll')) {
    $leaked = Join-Path $root "dist\SPEAR\$forbidden"
    if (Test-Path $leaked) {
        throw "QA artifact leaked into dist\SPEAR: $leaked"
    }
}

Write-Output $bridgeOut
