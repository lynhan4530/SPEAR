param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power',
    [string]$AnchorChainDll
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
python (Join-Path $root 'tools\generate_cec_tables.py') --check
if ($LASTEXITCODE -ne 0) { throw 'CEC generation check failed' }

foreach ($pillar in 'Core','IR','EW','CEC') {
    $project = Join-Path $root "tests\SPEAR.$pillar.Tests"
    $arguments = @('run', '--project', $project, '-c', 'Release')
    if ($pillar -eq 'CEC') {
        # The project reference builds the Release game DLL used for packaging.
        $arguments += "-p:GameDir=$GameDir"
        if ($AnchorChainDll) { $arguments += "-p:AnchorChainDll=$AnchorChainDll" }
    }
    Write-Output "Running SPEAR.$pillar.Tests"
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "SPEAR.$pillar.Tests failed with exit code $LASTEXITCODE" }
}
