param(
    [Parameter(Mandatory = $true)]
    [string]$TaskName,

    [ValidateSet('RCS', 'IR', 'CEC', 'EW', 'Radar', 'Seeker', 'Guns', 'CIC', 'Custom')]
    [string]$Pillar = 'Custom',

    [string]$BriefFile,
    [string[]]$ExtraAllowedPaths = @(),
    [string]$BaseRef = 'HEAD',
    [string]$Model = 'gpt-6.3-astra',
    [ValidateSet('low', 'medium', 'high')]
    [string]$ReasoningEffort = 'high',
    [ValidateSet('read-only', 'workspace-write', 'danger-full-access')]
    [string]$Sandbox = 'workspace-write',
    [string]$CodexExe,
    [switch]$ReuseWorktree,
    [switch]$SkipOfflineTests,
    [switch]$DryRun,
    [switch]$Cleanup,
    [switch]$DeleteBranch
)

$ErrorActionPreference = 'Stop'

if ($TaskName -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$') {
    throw "Invalid TaskName '$TaskName'. Use letters, digits, '-' or '_'."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$parentDir = Split-Path -Parent $repoRoot
$branchName = "codex/$TaskName"
$worktreeDir = Join-Path $parentDir "SPEAR-wt-$TaskName"

function Resolve-StandaloneCodex {
    param([string]$Override)
    if ($Override) {
        if (-not (Test-Path -LiteralPath $Override)) {
            throw "Specified Codex CLI not found at: $Override"
        }
        return (Resolve-Path -LiteralPath $Override).Path
    }

    $onPath = Get-Command codex -ErrorAction SilentlyContinue
    if ($onPath -and $onPath.Source -and $onPath.Source -notmatch '\\\.vscode\\') {
        return $onPath.Source
    }

    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\OpenAI\Codex\bin\codex.exe'),
        (Join-Path $env:USERPROFILE '.local\bin\codex.exe'),
        (Join-Path $env:APPDATA 'npm\codex.cmd')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    }

    throw 'Standalone Codex CLI not found. Pass -CodexExe or ensure %LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe exists.'
}

function Get-AllowedPrefixes {
    param([string]$SelectedPillar, [string[]]$Extra)
    $list = New-Object System.Collections.Generic.List[string]
    if ($SelectedPillar -ne 'Custom') {
        $lower = $SelectedPillar.ToLowerInvariant()
        $list.Add("src/SPEAR.$SelectedPillar/")
        $list.Add("data/${lower}_tables/")
        $list.Add("tests/SPEAR.$SelectedPillar.Tests/")
        $list.Add("docs/$SelectedPillar/")
    }
    foreach ($item in $Extra) {
        if (-not [string]::IsNullOrWhiteSpace($item)) {
            $norm = $item.Trim().Replace('\', '/')
            $list.Add($norm)
        }
    }
    return $list.ToArray()
}

function Test-InLane {
    param([string]$RelPath, [string[]]$Allowed)
    if ($Allowed.Count -eq 0) { return $true }
    $norm = $RelPath.Replace('\', '/')
    foreach ($prefix in $Allowed) {
        if ($prefix.EndsWith('/')) {
            if ($norm.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
        } else {
            if ($norm.Equals($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
        }
    }
    return $false
}

function Format-WinArg {
    param([string]$Value)
    if ($Value -match '[\s"]') {
        return '"' + ($Value -replace '"', '\"') + '"'
    }
    return $Value
}

if ($Cleanup) {
    if (Test-Path -LiteralPath $worktreeDir) {
        Write-Output "Removing worktree $worktreeDir"
        & git -C $repoRoot worktree remove $worktreeDir --force
        if ($LASTEXITCODE -ne 0) { throw "Failed to remove worktree $worktreeDir" }
    } else {
        Write-Output "Worktree not present: $worktreeDir"
    }
    if ($DeleteBranch) {
        $exists = & git -C $repoRoot branch --list $branchName
        if ($exists) {
            & git -C $repoRoot branch -d $branchName
            if ($LASTEXITCODE -ne 0) {
                throw "Branch $branchName is not fully merged. Merge first or delete manually."
            }
        }
    }
    exit 0
}

$codexPath = Resolve-StandaloneCodex -Override $CodexExe
$allowedPrefixes = Get-AllowedPrefixes -SelectedPillar $Pillar -Extra $ExtraAllowedPaths

if ($Pillar -eq 'Custom' -and $allowedPrefixes.Count -eq 0) {
    throw 'Specify a -Pillar or pass -ExtraAllowedPaths so lane ownership is explicit.'
}

if (-not $DryRun) {
    if ([string]::IsNullOrWhiteSpace($BriefFile) -or -not (Test-Path -LiteralPath $BriefFile)) {
        throw "BriefFile is required and must exist. Got: '$BriefFile'"
    }
}

$codexVersion = (& $codexPath --version 2>&1) -join ' '
$argList = @(
    'exec',
    '-C', $worktreeDir,
    '-m', $Model,
    '-c', "model_reasoning_effort=`"$ReasoningEffort`"",
    '-s', $Sandbox
)

if ($DryRun) {
    Write-Output "Codex CLI    : $codexPath ($codexVersion)"
    Write-Output "Model        : $Model (reasoning=$ReasoningEffort)"
    Write-Output "Sandbox      : $Sandbox"
    Write-Output "Branch       : $branchName (base=$BaseRef)"
    Write-Output "Worktree     : $worktreeDir"
    Write-Output "Allowed lane : $($allowedPrefixes -join ', ')"
    Write-Output "Dry run complete. No worktree created and Codex was not invoked."
    exit 0
}

# Prepare isolated worktree
if (Test-Path -LiteralPath $worktreeDir) {
    if (-not $ReuseWorktree) {
        throw "Worktree already exists at $worktreeDir. Pass -ReuseWorktree or -Cleanup first."
    }
    Write-Output "Reusing existing worktree $worktreeDir"
} else {
    $branchExists = & git -C $repoRoot branch --list $branchName
    if ($branchExists) {
        & git -C $repoRoot worktree add $worktreeDir $branchName
    } else {
        & git -C $repoRoot worktree add -b $branchName $worktreeDir $BaseRef
    }
    if ($LASTEXITCODE -ne 0) { throw "Failed to create worktree $worktreeDir" }
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$runDir = Join-Path $repoRoot "dist\codex-runs\$TaskName-$stamp"
New-Item -ItemType Directory -Path $runDir -Force | Out-Null

$briefText = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $BriefFile).Path)
$laneBullets = ($allowedPrefixes | ForEach-Object { "- $_" }) -join "`n"
$guardrails = @"
# SPEAR Codex Task Dispatch Guardrails

You are working in an isolated git worktree of SPEAR ($worktreeDir) on branch ``$branchName``.

## Strict Ownership Lane (Allowed Paths ONLY)
$laneBullets

## Non-Negotiable Rules
1. Edit ONLY files inside the Allowed Paths above. Do NOT modify ``src/SPEAR.Core/``, ``src/SPEAR.Game/``, ``CHANGELOG.md``, ``SPEAR_VISION_AND_ARCHITECTURE.md``, ``AGENTS.md``, or ``scripts/`` unless explicitly listed above.
2. Target Unity 2022.3 Mono / .NET Standard 2.1. Keep hot simulation loops on the main thread and allocation-free (no LINQ, closures, or per-frame allocations).
3. **Offline verification ONLY:** Do **NOT** launch Sea Power, do **NOT** run ``run_qa_matrix.py`` or ``run_qa.ps1``, and do **NOT** call any ``seapower-qa`` MCP tools.
4. **Do NOT waste turns fighting Windows sandbox MSBuild restrictions:** The dispatcher automatically runs ``.\scripts\test-offline.ps1`` outside the sandbox immediately after you finish. Only run lightweight checks inside the sandbox if needed, and never create temporary NuGet configs in ``obj/``.
5. Leave changes clean and ready for integrator diff review on branch ``$branchName``. Do **NOT** push or merge into ``main``.

---

$briefText
"@

$promptPath = Join-Path $runDir 'prompt.md'
$lastMsgPath = Join-Path $runDir 'codex-last-message.md'
$stdoutPath = Join-Path $runDir 'codex-output.log'
$diffPath = Join-Path $runDir 'diff.patch'
$summaryPath = Join-Path $runDir 'summary.json'

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($promptPath, $guardrails, $utf8NoBom)

$fullArgs = $argList + @('-o', $lastMsgPath, '-')
$escapedArgs = ($fullArgs | ForEach-Object { Format-WinArg $_ }) -join ' '

Write-Output "Dispatching Codex ($Model / $ReasoningEffort) in $worktreeDir ..."
[Console]::OutputEncoding = $utf8NoBom
Push-Location -LiteralPath $worktreeDir
try {
    & cmd.exe /d /c "`"$codexPath`" $escapedArgs < `"$promptPath`" 2>&1" | Tee-Object -FilePath $stdoutPath
    $codexExit = $LASTEXITCODE
}
finally {
    Pop-Location
}
Write-Output "Codex exited with code $codexExit"

$logContent = if (Test-Path -LiteralPath $stdoutPath) { [IO.File]::ReadAllText($stdoutPath) } else { '' }
$quotaExceeded = $logContent -match "You['’]ve hit your usage limit|usage_limit_reached|rate_limit_exceeded|insufficient_quota"
$statusLabel = if ($quotaExceeded) { 'quota_exceeded' } elseif ($codexExit -eq 0) { 'completed' } else { 'failed' }
if ($quotaExceeded) {
    Write-Output 'FALLBACK TRIGGERED: Codex hit its usage limit. Preserving partial worktree changes for Antigravity takeover.'
}

# Collect changed and untracked files in worktree
$statusLines = @(& git -C $worktreeDir status --porcelain)
$changedFiles = New-Object System.Collections.Generic.List[string]
$outOfLane = New-Object System.Collections.Generic.List[string]

foreach ($line in $statusLines) {
    if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4) { continue }
    $filePart = $line.Substring(3).Trim()
    if ($filePart -match ' -> (.+)$') { $filePart = $Matches[1].Trim() }
    $filePart = $filePart.Trim('"')
    $changedFiles.Add($filePart)
    if (-not (Test-InLane -RelPath $filePart -Allowed $allowedPrefixes)) {
        $outOfLane.Add($filePart)
    }
}

# Also check commits Codex may have made ahead of BaseRef
$committedFiles = @(& git -C $worktreeDir diff --name-only "$BaseRef..HEAD")
foreach ($cf in $committedFiles) {
    if ([string]::IsNullOrWhiteSpace($cf)) { continue }
    if (-not $changedFiles.Contains($cf)) { $changedFiles.Add($cf) }
    if (-not (Test-InLane -RelPath $cf -Allowed $allowedPrefixes) -and -not $outOfLane.Contains($cf)) {
        $outOfLane.Add($cf)
    }
}

# Save full diff against BaseRef
$diffText = (& git -C $worktreeDir diff $BaseRef) -join "`n"
[IO.File]::WriteAllText($diffPath, $diffText, $utf8NoBom)

$offlinePassed = $null
$offlineLogPath = Join-Path $runDir 'offline-tests.log'
if (-not $SkipOfflineTests -and -not $quotaExceeded) {
    Write-Output "Running offline verification in $worktreeDir ..."
    $testScript = Join-Path $worktreeDir 'scripts\test-offline.ps1'
    $testProc = Start-Process -FilePath 'powershell.exe' `
        -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$testScript`"" `
        -WorkingDirectory $worktreeDir `
        -RedirectStandardOutput $offlineLogPath `
        -RedirectStandardError (Join-Path $runDir 'offline-tests.err.log') `
        -NoNewWindow -Wait -PassThru
    $offlinePassed = ($testProc.ExitCode -eq 0)
    Write-Output "Offline tests passed: $offlinePassed (exit $($testProc.ExitCode))"
}

$summary = [ordered]@{
    status             = $statusLabel
    quotaExceeded      = $quotaExceeded
    taskName           = $TaskName
    pillar             = $Pillar
    branch             = $branchName
    worktree           = $worktreeDir
    baseRef            = $BaseRef
    codexExe           = $codexPath
    codexVersion       = $codexVersion
    model              = $Model
    reasoningEffort    = $ReasoningEffort
    codexExitCode      = $codexExit
    allowedLane        = $allowedPrefixes
    changedFiles       = $changedFiles.ToArray()
    outOfLaneFiles     = $outOfLane.ToArray()
    offlineTestsPassed = $offlinePassed
    artifacts          = [ordered]@{
        runDir      = $runDir
        prompt      = $promptPath
        lastMessage = $lastMsgPath
        diff        = $diffPath
        offlineLog  = $offlineLogPath
    }
}
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 5), $utf8NoBom)

Write-Output "=== CODEX DISPATCH SUMMARY ==="
Write-Output "Status       : $statusLabel"
Write-Output "Summary JSON : $summaryPath"
Write-Output "Changed files: $($changedFiles.Count)"
if ($outOfLane.Count -gt 0) {
    Write-Output "WARNING - OUT-OF-LANE FILES: $($outOfLane -join ', ')"
}
Write-Output "Offline tests: $offlinePassed"

if ($quotaExceeded) {
    exit 42
}
if ($codexExit -ne 0 -or $outOfLane.Count -gt 0 -or ($offlinePassed -eq $false)) {
    exit 1
}
exit 0
