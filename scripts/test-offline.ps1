param(
    [string]$GameDir = 'G:\Program Files (x86)\Steam\steamapps\common\Sea Power'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
python -B (Join-Path $root 'tools\spear_qa.py') check
if ($LASTEXITCODE -ne 0) { throw 'SPEAR QA contract check failed' }
python -B -m unittest discover -s (Join-Path $root 'tests') -p 'test_spear_qa.py'
if ($LASTEXITCODE -ne 0) { throw 'SPEAR QA regression tests failed' }
python (Join-Path $root 'tools\generate_cec_tables.py') --check
if ($LASTEXITCODE -ne 0) { throw 'CEC generation check failed' }

# Naming hygiene guardrail: roadmap labels (Phase/Stage/Epic/Bucket/[P#]) belong in docs & comments only.
$phaseLeakPattern = '\b\w*(?:Phase|Stage|Epic|Bucket)[0-9]\w*\b|(?:Phase|Stage|Epic|Bucket) [0-9]|\[P[0-9]\]|\(P[0-9]\)'
$phaseLeaks = New-Object System.Collections.Generic.List[string]
foreach ($scanRoot in (Join-Path $root 'src'), (Join-Path $root 'tests')) {
    Get-ChildItem -Path $scanRoot -Recurse -File -Filter '*.cs' |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.Name -ne 'CecDataTables.g.cs' } |
        ForEach-Object {
            $filePath = $_.FullName
            $lineNo = 0
            foreach ($rawLine in Get-Content -LiteralPath $filePath) {
                $lineNo++
                $trimmed = $rawLine.TrimStart()
                if ($trimmed.StartsWith('//') -or $trimmed.StartsWith('*') -or $trimmed.StartsWith('/*')) {
                    continue
                }
                $codePart = $rawLine -replace '\s+//.*$', ''
                if ($codePart -cmatch $phaseLeakPattern -and $codePart -notmatch '\b[Pp]hase01\b') {
                    $relPath = $filePath.Substring($root.Length + 1)
                    $phaseLeaks.Add("${relPath}:${lineNo}: $($codePart.Trim())")
                }
            }
        }
}
if ($phaseLeaks.Count -gt 0) {
    Write-Error ("Phase/Stage/Epic/Bucket naming leaked into non-comment C# code (use domain names instead):`n" + ($phaseLeaks -join "`n"))
    throw 'Domain naming hygiene check failed'
}
Write-Output 'Domain naming hygiene check passed (0 phase/stage/epic/bucket code leaks)'

foreach ($pillar in 'Core','Radar','Seeker','IR','EW','Guns','CEC') {
    $project = Join-Path $root "tests\SPEAR.$pillar.Tests"
    $arguments = @('run', '--project', $project, '-c', 'Release')
    if ($pillar -in 'Guns','CEC') {
        # Guns verifies the installed IL. CEC also builds the Release game DLL for packaging.
        $arguments += "-p:GameDir=$GameDir"
    }
    Write-Output "Running SPEAR.$pillar.Tests"
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "SPEAR.$pillar.Tests failed with exit code $LASTEXITCODE" }
}
