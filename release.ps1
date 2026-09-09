Set-Location "$PSScriptRoot"
$PSScriptRoot = (Get-Location).Path
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# ============================================================
# CONFIGURATION
# ============================================================

$Version = "8.1.0"
$Tag = "v$Version"

$ExpectedGitHubOwner = "k0ishiii"
$ExpectedRepoName = "SteamAchievementManager"
$ExpectedDefaultBranch = "master"

$slnFile = Get-ChildItem -Path $PSScriptRoot -Filter "*.sln" | Select-Object -First 1
if (-not $slnFile) { throw "Nessun file .sln trovato in $PSScriptRoot" }
$Solution = $slnFile.FullName

$PickerProject = Join-Path $PSScriptRoot "SAM.Picker\SAM.Picker.csproj"
$GameProject   = Join-Path $PSScriptRoot "SAM.Game\SAM.Game.csproj"

$WorkDir = Join-Path $PSScriptRoot ".release-work"
$PublishRoot = Join-Path $WorkDir "publish"
$PackageRoot = Join-Path $WorkDir "package"
$ZipPath = Join-Path $PSScriptRoot "release-assets\SteamAchievementManager-$Version-win-x86.zip"
$ReleaseNotesPath = Join-Path $WorkDir "release-notes.md"

# ============================================================
# LOGGING & HELPERS
# ============================================================

function Write-Step {
    param([string]$Message)
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host $Message -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor Cyan
}

function Write-Ok {
    param([string]$Message)
    Write-Host "[OK] $Message" -ForegroundColor Green
}

function Write-Warn {
    param([string]$Message)
    Write-Host "[WARN] $Message" -ForegroundColor Yellow
}

function Write-Fail {
    param([string]$Message)
    Write-Host "[FAIL] $Message" -ForegroundColor Red
    throw $Message
}

function Invoke-NativeChecked {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string[]]$Arguments,
        [string]$WorkingDirectory = $PSScriptRoot
    )

    Write-Host ""
    Write-Host "> $FilePath $($Arguments -join ' ')" -ForegroundColor DarkGray

    & $FilePath @Arguments

    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code $LASTEXITCODE`: $FilePath $($Arguments -join ' ')"
    }
}

function Get-GitRemote {
    $remote = git config --get remote.origin.url 2>$null
    if ([string]::IsNullOrWhiteSpace($remote)) {
        throw "origin remote is not configured."
    }
    return $remote.Trim()
}

function Parse-GitHubRemote {
    param([string]$Remote)
    $normalized = $Remote.Trim()

    if ($normalized -match '^https://github\.com/([^/]+)/([^/]+?)(?:\.git)?$') {
        return @{ Owner = $Matches[1]; Repo = $Matches[2] }
    }
    if ($normalized -match '^git@github\.com:([^/]+)/([^/]+?)(?:\.git)?$') {
        return @{ Owner = $Matches[1]; Repo = $Matches[2] }
    }

    throw "Remote is not a recognized GitHub URL: $Remote"
}

function Assert-PathExists {
    param(
        [string]$Path,
        [string]$Description
    )
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "$Description not found: $Path"
    }
}

function Get-RelativeFiles {
    param([string]$Root)
    Get-ChildItem -LiteralPath $Root -Recurse -File | ForEach-Object {
        $_.FullName.Substring($Root.Length).TrimStart('\','/')
    }
}

function Get-FileVersion {
    param([string]$Path)
    return [System.Diagnostics.FileVersionInfo]::GetVersionInfo($Path).FileVersion
}

# ============================================================
# START PIPELINE
# ============================================================

Write-Host ""
Write-Host "Steam Achievement Manager" -ForegroundColor Magenta
Write-Host "Release automation: v$Version" -ForegroundColor Magenta
Write-Host ""

# 1. PREREQUISITES
Write-Step "1/16 - Checking prerequisites"

Assert-PathExists $Solution "Solution file"
Assert-PathExists $PickerProject "SAM.Picker project"
Assert-PathExists $GameProject "SAM.Game project"

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw "git is not installed or not in PATH." }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "dotnet SDK is not installed or not in PATH." }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "GitHub CLI (gh) is not installed or not in PATH." }

Write-Host "dotnet: $(dotnet --version)"
Write-Host "gh:     $(gh --version | Select-Object -First 1)"
Write-Ok "Required tools are available."

# 2. REPOSITORY VALIDATION
Write-Step "2/16 - Validating Git repository"

if ((git rev-parse --is-inside-work-tree 2>$null) -ne "true") {
    throw "Current directory is not a Git repository."
}

$currentBranch = git branch --show-current
if ($currentBranch -ne $ExpectedDefaultBranch) {
    throw "Expected branch '$ExpectedDefaultBranch', but current branch is '$currentBranch'."
}

$remote = Get-GitRemote
$remoteInfo = Parse-GitHubRemote $remote

if ($remoteInfo.Owner -ne $ExpectedGitHubOwner) { throw "Unexpected owner: Expected '$ExpectedGitHubOwner', got '$($remoteInfo.Owner)'." }
if ($remoteInfo.Repo -ne $ExpectedRepoName) { throw "Unexpected repository: Expected '$ExpectedRepoName', got '$($remoteInfo.Repo)'." }

Write-Host "Remote: $remote"
Write-Host "Branch: $currentBranch"
Write-Ok "Repository and branch validated."

# 3. GIT IDENTITY & GITHUB ACCOUNT
Write-Step "3/16 - Validating Git and GitHub identity"

$gitName = git config user.name
$gitEmail = git config user.email

if ([string]::IsNullOrWhiteSpace($gitName) -or [string]::IsNullOrWhiteSpace($gitEmail)) {
    throw "Git user.name or user.email is not configured."
}

Write-Host "Git identity: $gitName <$gitEmail>"

$forbiddenPatterns = @("claude", "anthropic", "claude code", "anthropic ai")
foreach ($pattern in $forbiddenPatterns) {
    if ($gitName.ToLowerInvariant().Contains($pattern) -or $gitEmail.ToLowerInvariant().Contains($pattern)) {
        throw "Git identity appears to belong to AI provider ('$gitName <$gitEmail>'). Aborting."
    }
}

$ghUser = gh api user --jq ".login"
if ($ghUser -ne $ExpectedGitHubOwner) {
    throw "Authenticated GitHub account '$ghUser' does not match '$ExpectedGitHubOwner'."
}
Write-Host "GitHub CLI account: $ghUser"
Write-Ok "Identity verified."

# 4. REMOTE / TAG PRECHECK
Write-Step "4/16 - Checking remote state and release tag"

Invoke-NativeChecked git @("fetch", "--tags", "origin")

if (-not [string]::IsNullOrWhiteSpace((git tag --list $Tag))) { throw "Local tag '$Tag' already exists." }
if (-not [string]::IsNullOrWhiteSpace((git ls-remote --tags origin "refs/tags/$Tag"))) { throw "Remote tag '$Tag' already exists." }

$existingRelease = gh release view $Tag --json tagName 2>$null
if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($existingRelease)) {
    throw "GitHub Release '$Tag' already exists."
}
Write-Ok "Tag '$Tag' is available for release."

# 5. CLEAN STALE ARTIFACTS
Write-Step "5/16 - Cleaning stale release artifacts"

$releaseAssetsDir = Split-Path -Parent $ZipPath
if (-not (Test-Path -LiteralPath $releaseAssetsDir)) {
    New-Item -ItemType Directory -Path $releaseAssetsDir | Out-Null
}

$oldZips = Get-ChildItem -Path $releaseAssetsDir -Filter "SteamAchievementManager-*.zip" -ErrorAction SilentlyContinue
foreach ($oldZip in $oldZips) {
    Write-Warn "Removing stale archive: $($oldZip.FullName)"
    Remove-Item -LiteralPath $oldZip.FullName -Force
}

if (Test-Path -LiteralPath $WorkDir) {
    Remove-Item -LiteralPath $WorkDir -Recurse -Force
}

New-Item -ItemType Directory -Path $WorkDir | Out-Null
New-Item -ItemType Directory -Path $PublishRoot | Out-Null
New-Item -ItemType Directory -Path $PackageRoot | Out-Null

Write-Ok "Clean workspace established."

# 6. WORKTREE CHECK
Write-Step "6/16 - Inspecting working tree"

$statusBeforeBuild = git status --short
if (-not [string]::IsNullOrWhiteSpace($statusBeforeBuild)) {
    Write-Host "Uncommitted working tree changes detected:"
    git status --short
    Write-Host "These changes will be included in the release commit." -ForegroundColor Yellow
} else {
    Write-Ok "Working tree clean."
}

# 7. BUILD DEBUG + RELEASE X86
Write-Step "7/16 - Building Debug + Release x86"

# Ripristino eseguito esplicitamente per il runtime win-x86
Invoke-NativeChecked dotnet @("restore", $Solution, "-r", "win-x86")
Invoke-NativeChecked dotnet @("build", $Solution, "-c", "Debug", "-p:Platform=x86", "--no-restore", "--nologo")
Write-Ok "Debug x86 build passed."

Invoke-NativeChecked dotnet @("build", $Solution, "-c", "Release", "-p:Platform=x86", "--no-restore", "--nologo")
Write-Ok "Release x86 build passed."

# 8. TESTS
Write-Step "8/16 - Running Release x86 tests"

Invoke-NativeChecked dotnet @("test", $Solution, "-c", "Release", "--no-build", "--nologo", "--verbosity", "minimal", "--filter", "TestCategory!=Integration")
Write-Ok "Test suite passed."

# 9. PUBLISH PICKER + GAME
Write-Step "9/16 - Publishing SAM.Picker + SAM.Game for win-x86"

$pickerPublishDir = Join-Path $PublishRoot "SAM.Picker"
$gamePublishDir   = Join-Path $PublishRoot "SAM.Game"

New-Item -ItemType Directory -Path $pickerPublishDir -Force | Out-Null
New-Item -ItemType Directory -Path $gamePublishDir -Force | Out-Null

Invoke-NativeChecked dotnet @("publish", $PickerProject, "-c", "Release", "-r", "win-x86", "--no-self-contained", "-o", $pickerPublishDir, "--nologo")
Invoke-NativeChecked dotnet @("publish", $GameProject, "-c", "Release", "-r", "win-x86", "--no-self-contained", "-o", $gamePublishDir, "--nologo")

$pickerExe = Join-Path $pickerPublishDir "SAM.Picker.exe"
$gameExe   = Join-Path $gamePublishDir "SAM.Game.exe"

Assert-PathExists $pickerExe "Published SAM.Picker.exe"
Assert-PathExists $gameExe "Published SAM.Game.exe"

Write-Ok "Applications published."

# 10. VERIFY BINARY VERSION
Write-Step "10/16 - Verifying shipped binary versions"

$pickerVersion = Get-FileVersion $pickerExe
$gameVersion   = Get-FileVersion $gameExe

Write-Host "SAM.Picker.exe: $pickerVersion"
Write-Host "SAM.Game.exe  : $gameVersion"

if ($pickerVersion -notlike "$Version.*") { throw "SAM.Picker.exe version '$pickerVersion' does not match $Version.*" }
if ($gameVersion -notlike "$Version.*")   { throw "SAM.Game.exe version '$gameVersion' does not match $Version.*" }

Write-Ok "Binary versions match v$Version."

# 11. BUILD FINAL ZIP
Write-Step "11/16 - Creating final release ZIP"

$packagePickerDir = Join-Path $PackageRoot "SAM.Picker"
$packageGameDir   = Join-Path $PackageRoot "SAM.Game"

Copy-Item -LiteralPath $pickerPublishDir -Destination $packagePickerDir -Recurse -Force
Copy-Item -LiteralPath $gamePublishDir -Destination $packageGameDir -Recurse -Force

if (Test-Path -LiteralPath $ZipPath) { Remove-Item -LiteralPath $ZipPath -Force }

Compress-Archive -Path (Join-Path $PackageRoot "*") -DestinationPath $ZipPath -CompressionLevel Optimal

Assert-PathExists $ZipPath "Final release ZIP"
$zipInfo = Get-Item -LiteralPath $ZipPath

if ($zipInfo.Length -lt 100KB) { throw "Generated ZIP is suspiciously small ($($zipInfo.Length) bytes)." }

Write-Host "ZIP Path : $ZipPath"
Write-Host "ZIP Size : $($zipInfo.Length) bytes"
Write-Ok "ZIP archive generated."

# 12. VERIFY ZIP CONTENTS + HASH
Write-Step "12/16 - Verifying final ZIP content"

$zipInspection = Join-Path $WorkDir "zip-inspection"
if (Test-Path -LiteralPath $zipInspection) { Remove-Item -LiteralPath $zipInspection -Recurse -Force }
New-Item -ItemType Directory -Path $zipInspection | Out-Null

Expand-Archive -LiteralPath $ZipPath -DestinationPath $zipInspection -Force

Assert-PathExists (Join-Path $zipInspection "SAM.Picker\SAM.Picker.exe") "SAM.Picker.exe in ZIP"
Assert-PathExists (Join-Path $zipInspection "SAM.Game\SAM.Game.exe") "SAM.Game.exe in ZIP"

$zipFiles = Get-RelativeFiles $zipInspection
Write-Host ""
Write-Host "ZIP files structure:"
$zipFiles | Sort-Object | ForEach-Object { Write-Host "  $_" }

$sha = (Get-FileHash -LiteralPath $ZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ""
Write-Host "Calculated SHA-256: $sha"
Write-Ok "ZIP contents verified."

# 13. PREPARE RELEASE NOTES
Write-Step "13/16 - Preparing release notes"

@"
# Steam Achievement Manager v$Version

Steam Achievement Manager v$Version is a maintenance and feature release focusing on robust launcher path resolution, WPF accessibility, and UI polish.

## Key Changes

- **Launcher Resolution**: Resolved game launching issues when binaries reside in split directory structures.
- **Path Resolution**: Enforced absolute executable paths over dynamic working directory reliance.
- **Error Diagnostics**: Clear user feedback for file access, launch failures, and execution errors.
- **Accessibility & UX**: Corrected WPF \`TabItem\` access-key handling (\`Alt+A\`, \`Alt+T\`), enhanced focus indicators, and normalized UI copy.
- **Statistics View**: Improved visual layout, staged value feedback, and statistic tooltips.

## Technical Details

- **Target Framework**: .NET 8 (\`win-x86\`)
- **Deployment**: Framework-dependent
- **Archive**: \`SteamAchievementManager-$Version-win-x86.zip\`

## Package SHA-256

\`$sha\`
"@ | Set-Content -LiteralPath $ReleaseNotesPath -Encoding UTF8

Write-Ok "Release notes generated."

# 14. PRE-COMMIT REVIEW & CONFIRMATION
Write-Step "14/16 - Final pre-commit review"

Write-Host "Git status summary:" -ForegroundColor Yellow
git status --short

Write-Host ""
Write-Host "Target Release:"
Write-Host "  Version : $Version"
Write-Host "  Tag     : $Tag"
Write-Host "  ZIP     : $ZipPath"
Write-Host "  SHA256  : $sha"
Write-Host "  Identity: $gitName <$gitEmail>"
Write-Host ""

$confirmation = Read-Host "Type 'RELEASE $Version' to proceed with push & GitHub publish"

if ($confirmation -cne "RELEASE $Version") {
    Write-Warn "Release cancelled by user. No git commit, tag, or push was performed."
    return
}

# 15. COMMIT, PUSH & TAG
Write-Step "15/16 - Committing, pushing and tagging"

git add -A
$staged = git diff --cached --name-only
if ([string]::IsNullOrWhiteSpace($staged)) { throw "Nothing staged for commit." }

Invoke-NativeChecked git @("commit", "-m", "chore(release): release v$Version")
Write-Ok "Commit created."

Invoke-NativeChecked git @("push", "origin", $ExpectedDefaultBranch)
Write-Ok "Branch master pushed."

Invoke-NativeChecked git @("tag", "-a", $Tag, "-m", "Steam Achievement Manager v$Version")
Invoke-NativeChecked git @("push", "origin", $Tag)
Write-Ok "Tag $Tag pushed."

# 16. GITHUB RELEASE & VERIFICATION
Write-Step "16/16 - Publishing GitHub Release"

Invoke-NativeChecked gh @(
    "release", "create", $Tag, $ZipPath,
    "--repo", "$ExpectedGitHubOwner/$ExpectedRepoName",
    "--title", "Steam Achievement Manager v$Version",
    "--notes-file", $ReleaseNotesPath,
    "--verify-tag",
    "--latest"
)

Write-Ok "GitHub Release created successfully!"

# CLEANUP WORKSPACE
if (Test-Path -LiteralPath $WorkDir) {
    Remove-Item -LiteralPath $WorkDir -Recurse -Force
}

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host "RELEASE v$Version COMPLETED SUCCESSFULLY" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
Write-Host "Release URL: https://github.com/$ExpectedGitHubOwner/$ExpectedRepoName/releases/tag/$Tag"
Write-Host "SHA256     : $sha"
Write-Host ""