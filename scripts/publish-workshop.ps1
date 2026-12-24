param(
    [string]$Note = "",
    [switch]$DryRun,
    [switch]$SkipBuild,
    [switch]$MetadataOnly,
    [switch]$UpdatePreview,
    [switch]$Yes,
    [switch]$Create,
    [ValidateSet("Public", "FriendsOnly", "Private", "Unlisted")]
    [string]$Visibility = "",
    [string]$Title = "",
    [string]$DescriptionFile = "",
    [string[]]$AddPreviews = @(),
    [string]$AddPreviewDir = "",
    [string]$ContentDir = "",
    [string]$ItemId = "3861854208",
    [uint32]$AppId = 1286220,
    [string]$GameDir = "G:\Program Files (x86)\Steam\steamapps\common\Sea Power"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

if (-not $Create -and ([string]::IsNullOrWhiteSpace($ItemId) -or $ItemId -notmatch '^\d+$')) {
    throw "Invalid ItemId '$ItemId'. Pass a numeric Steam Workshop ID or use -Create."
}

$DistDir = if (-not [string]::IsNullOrWhiteSpace($ContentDir)) {
    $ContentDir
} else {
    Join-Path $RepoRoot "dist\SPEAR"
}

$SteamApiDll = Join-Path $GameDir "Sea Power_Data\Plugins\x86_64\steam_api64.dll"
$UploaderCsproj = Join-Path $RepoRoot "tools\WorkshopUploader\WorkshopUploader.csproj"
$UploaderExe = Join-Path $RepoRoot "tools\WorkshopUploader\bin\Release\net8.0\WorkshopUploader.exe"

Write-Host "=== SPEAR Steam Workshop Publisher ===" -ForegroundColor Cyan

# 1. Check Steam and Sea Power process state
$steamProc = Get-Process -Name "steam" -ErrorAction SilentlyContinue
if (-not $steamProc) {
    throw "Steam desktop client is not running. Please open Steam (logged into your mod author account) and try again."
}

$gameProc = Get-Process -Name "Sea Power" -ErrorAction SilentlyContinue
if ($gameProc) {
    if ($DryRun) {
        Write-Warning "Sea Power is currently running. Close Sea Power before running a real upload (two active AppId $AppId sessions can conflict)."
    } else {
        throw "Sea Power is currently running. Close Sea Power first so Steam can safely open a Workshop upload session for AppId $AppId."
    }
}

if (-not (Test-Path -LiteralPath $SteamApiDll)) {
    throw "steam_api64.dll not found at '$SteamApiDll'. Pass -GameDir if Sea Power is installed elsewhere."
}

# 2. Build package unless skipped
if (-not $MetadataOnly -and -not $SkipBuild -and [string]::IsNullOrWhiteSpace($ContentDir)) {
    Write-Host "[1/4] Building SPEAR package via build-package.ps1..." -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "build-package.ps1") -GameDir $GameDir
    if ($LASTEXITCODE -ne 0) {
        throw "build-package.ps1 failed with exit code $LASTEXITCODE"
    }
} else {
    Write-Host ("[1/4] Skipping package build ({0})..." -f ($(if ($MetadataOnly) { "metadata-only update" } else { "using existing content folder: $DistDir" }))) -ForegroundColor DarkCyan
}

# 3. Pre-flight safety checks
Write-Host "[2/4] Running pre-flight safety checks..." -ForegroundColor Cyan
$stagedFiles = @()
if (-not $MetadataOnly) {
    if (-not (Test-Path -LiteralPath $DistDir)) {
        throw "Content folder does not exist: $DistDir"
    }
    $stagedFiles = Get-ChildItem -LiteralPath $DistDir -Recurse -File
    if ($stagedFiles.Count -eq 0) {
        throw "Content folder is empty: $DistDir"
    }
    $forbidden = @("SeaPowerTestBridge.dll", "SPEAR.QA.dll", "SPEAR.QA.pdb")
    foreach ($file in $stagedFiles) {
        foreach ($bad in $forbidden) {
            if ($file.Name -ieq $bad) {
                throw "BLOCKED: Forbidden QA file detected in upload folder: $($file.FullName)"
            }
        }
    }
}

$resolvedDescFile = ""
if (-not [string]::IsNullOrWhiteSpace($DescriptionFile)) {
    $resolvedDescFile = if ([System.IO.Path]::IsPathRooted($DescriptionFile)) { $DescriptionFile } else { Join-Path $RepoRoot $DescriptionFile }
    if (-not (Test-Path -LiteralPath $resolvedDescFile)) {
        throw "Description file not found: $resolvedDescFile"
    }
}

$resolvedAddPreviews = @()
if (-not [string]::IsNullOrWhiteSpace($AddPreviewDir)) {
    $fullAddDir = if ([System.IO.Path]::IsPathRooted($AddPreviewDir)) { $AddPreviewDir } else { Join-Path $RepoRoot $AddPreviewDir }
    if (-not (Test-Path -LiteralPath $fullAddDir)) {
        throw "AddPreviewDir not found: $fullAddDir"
    }
    $dirImgs = Get-ChildItem -LiteralPath $fullAddDir -File | Where-Object { $_.Extension -match '^\.(jpg|jpeg|png)$' } | Sort-Object Name
    foreach ($img in $dirImgs) {
        $AddPreviews += $img.FullName
    }
}
foreach ($apRaw in $AddPreviews) {
    if ([string]::IsNullOrWhiteSpace($apRaw)) { continue }
    foreach ($ap in ($apRaw -split ',')) {
        $apTrim = $ap.Trim()
        if ([string]::IsNullOrWhiteSpace($apTrim)) { continue }
        $fullAp = if ([System.IO.Path]::IsPathRooted($apTrim)) { $apTrim } else { Join-Path $RepoRoot $apTrim }
        if (-not (Test-Path -LiteralPath $fullAp)) {
            throw "Additional preview image not found: $fullAp"
        }
        $apLen = (Get-Item -LiteralPath $fullAp).Length
        if ($apLen -gt 1000000) {
            throw "Additional preview image ($apLen bytes) exceeds Steam Workshop's 1,000,000-byte limit: $fullAp"
        }
        $resolvedAddPreviews += $fullAp
    }
}

$previewPath = Join-Path $DistDir "preview.jpg"
if (Test-Path -LiteralPath $previewPath) {
    $previewLen = (Get-Item -LiteralPath $previewPath).Length
    if ($previewLen -gt 1000000) {
        throw "preview.jpg ($previewLen bytes) exceeds Steam Workshop's 1,000,000-byte limit!"
    }
} elseif ($UpdatePreview) {
    throw "UpdatePreview was requested, but preview.jpg was not found in $DistDir"
}

# 4. Build WorkshopUploader
Write-Host "[3/4] Ensuring WorkshopUploader is built..." -ForegroundColor Cyan
dotnet build $UploaderCsproj -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) {
    throw "Failed to build WorkshopUploader (exit code $LASTEXITCODE)"
}
if (-not (Test-Path -LiteralPath $UploaderExe)) {
    throw "WorkshopUploader.exe not found after build: $UploaderExe"
}

if (-not $DryRun -and [string]::IsNullOrWhiteSpace($Note)) {
    $Note = Read-Host "Enter Steam Workshop changelog note (or press Enter for blank)"
}

# Print summary
Write-Host ""
Write-Host "================ UPLOAD SUMMARY ================" -ForegroundColor Yellow
Write-Host ("  Mode:           {0}" -f ($(if ($DryRun) { "DRY RUN (no upload)" } else { "LIVE STEAM WORKSHOP UPLOAD" })))
Write-Host ("  AppId:          {0} (Sea Power)" -f $AppId)
Write-Host ("  Action:         {0}" -f ($(if ($Create) { "CREATE NEW ITEM" } else { "UPDATE ITEM $ItemId" })))
if (-not $Create) {
    Write-Host ("  Workshop URL:   https://steamcommunity.com/sharedfiles/filedetails/?id={0}" -f $ItemId)
}
if (-not [string]::IsNullOrWhiteSpace($Visibility)) {
    Write-Host ("  Visibility:     {0}" -f $Visibility)
}
if (-not [string]::IsNullOrWhiteSpace($Title)) {
    Write-Host ("  Title:          {0}" -f $Title)
}
Write-Host ("  Content Folder: {0}" -f ($(if ($MetadataOnly) { "(unchanged / metadata-only)" } else { $DistDir })))
Write-Host ("  Update Preview: {0}" -f ($(if ($UpdatePreview) { "YES ($previewPath)" } else { "NO (keep existing Steam page thumbnail)" })))
Write-Host ("  Description:    {0}" -f ($(if (-not [string]::IsNullOrWhiteSpace($resolvedDescFile)) { "YES ($resolvedDescFile)" } else { "NO (unchanged)" })))
Write-Host ("  Gallery Images: {0}" -f $resolvedAddPreviews.Count)
Write-Host ("  Change Note:    {0}" -f ($(if ([string]::IsNullOrWhiteSpace($Note)) { "(empty)" } else { $Note })))
if (-not $MetadataOnly) {
    Write-Host "  Files to upload:"
    $stagedFiles | Select-Object @{N='File';E={$_.FullName.Substring($DistDir.Length).TrimStart('\')}}, @{N='SizeBytes';E={$_.Length}}, LastWriteTime | Format-Table -AutoSize
}
Write-Host "================================================" -ForegroundColor Yellow

if (-not $DryRun -and -not $Yes) {
    $confirm = Read-Host "Upload these files to Steam Workshop now? [y/N]"
    if ($confirm -notmatch '^(y|yes)$') {
        Write-Host "Upload cancelled by user." -ForegroundColor Yellow
        exit 0
    }
}

# 5. Invoke WorkshopUploader
Write-Host "[4/4] Connecting to Steam..." -ForegroundColor Cyan
$argList = @(
    "--app-id", $AppId.ToString(),
    "--steam-api", $SteamApiDll,
    "--note", $Note
)
if ($Create) {
    $argList += "--create"
} else {
    $argList += @("--item-id", $ItemId)
}
if (-not [string]::IsNullOrWhiteSpace($Visibility)) {
    $argList += @("--visibility", $Visibility)
}
if (-not [string]::IsNullOrWhiteSpace($Title)) {
    $argList += @("--title", $Title)
}
if (-not $MetadataOnly) {
    $argList += @("--content", $DistDir)
}
if ($UpdatePreview) {
    $argList += @("--preview", $previewPath)
}
if (-not [string]::IsNullOrWhiteSpace($resolvedDescFile)) {
    $argList += @("--description-file", $resolvedDescFile)
}
foreach ($ap in $resolvedAddPreviews) {
    $argList += @("--add-preview", $ap)
}
if ($DryRun) {
    $argList += "--dry-run"
}

& $UploaderExe @argList
if ($LASTEXITCODE -ne 0) {
    throw "WorkshopUploader exited with error code $LASTEXITCODE"
}
