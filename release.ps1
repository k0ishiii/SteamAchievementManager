#Requires -Version 7.0
<#
.SYNOPSIS
    Builds, tests, packages and (optionally) publishes a Steam Achievement Manager release.

.DESCRIPTION
    Every run builds Debug and Release for x86, runs the test suite, publishes both shells for
    win-x86 (framework-dependent), merges them into the single-folder layout the README
    documents, verifies the result -- file list, version stamp, x86 image, runtime config,
    shared assemblies identical between the two shells -- and writes the ZIP, its SHA-256
    sidecar and the release notes.

    Without -PackageOnly it then shows a summary and, only after you type the confirmation
    phrase, commits and pushes; once CI has passed on that very commit, it tags it and creates
    the GitHub release.

.PARAMETER PackageOnly
    Stop after the package has been built and verified: no identity checks, no commit, no tag,
    no push, no GitHub release. Safe to run at any time.

.EXAMPLE
    ./release.ps1 -PackageOnly

.EXAMPLE
    ./release.ps1
#>
[CmdletBinding()]
param(
    [switch]$PackageOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ============================================================
# CONFIGURATION
# ============================================================

$Version = '8.3.0'
$Tag = "v$Version"

$ExpectedGitHubOwner = 'k0ishiii'
$ExpectedRepoName = 'SteamAchievementManager'
$ExpectedDefaultBranch = 'master'

# The script's own folder, whatever directory it was started from. (The previous version
# hard-coded a path on one machine and then overwrote the automatic $PSScriptRoot with it.)
$RepoRoot = $PSScriptRoot

$Solution = Join-Path $RepoRoot 'SAM.sln'
$PickerProject = Join-Path $RepoRoot 'SAM.Picker\SAM.Picker.csproj'
$GameProject = Join-Path $RepoRoot 'SAM.Game\SAM.Game.csproj'
$BuildProps = Join-Path $RepoRoot 'Directory.Build.props'
$Changelog = Join-Path $RepoRoot 'CHANGELOG.md'

$PackageName = "SteamAchievementManager-$Version-win-x86"
$AssetsDir = Join-Path $RepoRoot 'release-assets'
$ZipPath = Join-Path $AssetsDir "$PackageName.zip"
$ShaPath = "$ZipPath.sha256"

# Scratch space; ignored by git, so staging everything can never sweep it into a commit.
$WorkDir = Join-Path $RepoRoot '.release-work'
$PublishRoot = Join-Path $WorkDir 'publish'
$PackageRoot = Join-Path $WorkDir 'package'
$InspectionRoot = Join-Path $WorkDir 'zip-inspection'
$ReleaseNotesPath = Join-Path $WorkDir 'release-notes.md'

# Documents shipped beside the binaries.
$ShippedDocuments = @('LICENSE.txt', 'README.md', 'CHANGELOG.md', 'SECURITY.md')

# Exactly what the archive must contain: both shells in one folder, their shared assemblies
# once, the documents, and nothing else (no symbols, no stray build output).
$ExpectedPackageFiles = @(
    'SAM.API.dll',
    'SAM.Core.dll',
    'SAM.UI.dll',
    'SAM.Game.dll',
    'SAM.Game.exe',
    'SAM.Game.deps.json',
    'SAM.Game.runtimeconfig.json',
    'SAM.Picker.dll',
    'SAM.Picker.exe',
    'SAM.Picker.deps.json',
    'SAM.Picker.runtimeconfig.json'
) + $ShippedDocuments

# ============================================================
# LOGGING & HELPERS
# ============================================================

$script:StepNumber = 0

function Write-Step {
    param([string]$Message)
    $script:StepNumber++
    Write-Host ''
    Write-Host '============================================================' -ForegroundColor Cyan
    Write-Host ("{0}. {1}" -f $script:StepNumber, $Message) -ForegroundColor Cyan
    Write-Host '============================================================' -ForegroundColor Cyan
}

function Write-Ok {
    param([string]$Message)
    Write-Host "[OK] $Message" -ForegroundColor Green
}

function Write-Warn {
    param([string]$Message)
    Write-Host "[WARN] $Message" -ForegroundColor Yellow
}

function Invoke-NativeChecked {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    Write-Host ''
    Write-Host "> $FilePath $($Arguments -join ' ')" -ForegroundColor DarkGray

    & $FilePath @Arguments

    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code $LASTEXITCODE`: $FilePath $($Arguments -join ' ')"
    }
}

# Blocks until the CI workflow run for a pushed commit has finished, and throws unless it passed.
function Wait-CiSuccess {
    param([Parameter(Mandatory)][string]$Commit)

    $repository = "$ExpectedGitHubOwner/$ExpectedRepoName"

    # GitHub starts the run a few seconds after the push; five minutes is more than enough.
    $runId = $null
    for ($attempt = 0; $attempt -lt 30 -and [string]::IsNullOrWhiteSpace($runId); $attempt++) {
        Start-Sleep -Seconds 10
        $runIds = @(gh run list --repo $repository --workflow ci.yml --commit $Commit --event push --json databaseId --jq '.[].databaseId')
        if ($LASTEXITCODE -ne 0) { throw 'gh run list failed.' }
        $runId = $runIds | Select-Object -First 1
    }
    if ([string]::IsNullOrWhiteSpace($runId)) {
        throw "No CI run started for $Commit within five minutes."
    }

    Invoke-NativeChecked gh @('run', 'watch', "$runId", '--repo', $repository, '--exit-status', '--interval', '30')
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

function Get-GitHubRemote {
    $remote = git config --get remote.origin.url 2>$null
    if ([string]::IsNullOrWhiteSpace($remote)) {
        throw 'The origin remote is not configured.'
    }

    $remote = $remote.Trim()
    if ($remote -match '^https://github\.com/([^/]+)/([^/]+?)(?:\.git)?$' -or
        $remote -match '^git@github\.com:([^/]+)/([^/]+?)(?:\.git)?$') {
        return @{ Url = $remote; Owner = $Matches[1]; Repo = $Matches[2] }
    }

    throw "The origin remote is not a recognised GitHub URL: $remote"
}

function Get-DeclaredVersion {
    [xml]$props = Get-Content -LiteralPath $BuildProps -Raw
    $node = $props.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $node) {
        throw "Directory.Build.props declares no <Version>."
    }
    return $node.InnerText.Trim()
}

function Get-ChangelogSection {
    param([string]$ForVersion)

    $lines = Get-Content -LiteralPath $Changelog -Encoding UTF8
    $heading = '^## \[' + [regex]::Escape($ForVersion) + '\]'

    $start = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $heading) {
            $start = $i
            break
        }
    }
    if ($start -lt 0) {
        throw "CHANGELOG.md has no section for $ForVersion."
    }

    $end = $lines.Count
    for ($j = $start + 1; $j -lt $lines.Count; $j++) {
        if ($lines[$j] -match '^## \[' -or $lines[$j] -match '^\[[^\]]+\]: ') {
            $end = $j
            break
        }
    }

    if ($end -le $start + 1) {
        throw "The CHANGELOG.md section for $ForVersion is empty."
    }

    return ($lines[($start + 1)..($end - 1)] -join "`n").Trim()
}

function Get-FileSha256 {
    param([string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# What an image is built for: the PE machine, and -- for a managed assembly -- whether it is
# flagged as requiring a 32-bit process. steamclient.dll is 32-bit, so every shipped binary has
# to be, and an AnyCPU assembly that would run 64-bit is as wrong here as an x64 one.
function Get-ImageArchitecture {
    param([string]$Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $reader = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $headers = $reader.PEHeaders
            $machine = $headers.CoffHeader.Machine
            $isManaged = $null -ne $headers.CorHeader
            $requires32Bit = $isManaged -and
                (($headers.CorHeader.Flags -band [System.Reflection.PortableExecutable.CorFlags]::Requires32Bit) -ne 0)

            return [pscustomobject]@{
                Machine = $machine
                IsManaged = $isManaged
                Requires32Bit = $requires32Bit
            }
        }
        finally {
            $reader.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

# ============================================================
# PIPELINE
# ============================================================

Push-Location $RepoRoot
try {
    Write-Host ''
    Write-Host 'Steam Achievement Manager' -ForegroundColor Magenta
    Write-Host ("Release automation: v{0}{1}" -f $Version, $(if ($PackageOnly) { ' (package only)' } else { '' })) -ForegroundColor Magenta

    # ------------------------------------------------------------
    Write-Step 'Checking prerequisites'

    Assert-PathExists $Solution 'Solution file'
    Assert-PathExists $PickerProject 'SAM.Picker project'
    Assert-PathExists $GameProject 'SAM.Game project'
    foreach ($document in $ShippedDocuments) {
        Assert-PathExists (Join-Path $RepoRoot $document) $document
    }

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'The dotnet SDK is not installed or not on PATH.' }
    Write-Host "dotnet: $(dotnet --version)"

    if (-not $PackageOnly) {
        if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw 'git is not installed or not on PATH.' }
        if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'The GitHub CLI (gh) is not installed or not on PATH.' }
        Write-Host "gh:     $(gh --version | Select-Object -First 1)"
    }

    Write-Ok 'Required tools are available.'

    # ------------------------------------------------------------
    Write-Step 'Checking the version is declared consistently'

    $declared = Get-DeclaredVersion
    if ($declared -ne $Version) {
        throw "Directory.Build.props declares $declared, but this script releases $Version."
    }

    $null = Get-ChangelogSection -ForVersion $Version
    Write-Ok "Directory.Build.props and CHANGELOG.md both describe v$Version."

    # ------------------------------------------------------------
    if (-not $PackageOnly) {
        Write-Step 'Validating the repository, identity and release tag'

        if ((git rev-parse --is-inside-work-tree 2>$null) -ne 'true') {
            throw 'The script is not inside a Git repository.'
        }

        $currentBranch = git branch --show-current
        if ($currentBranch -ne $ExpectedDefaultBranch) {
            throw "Expected branch '$ExpectedDefaultBranch', but the current branch is '$currentBranch'."
        }

        $remote = Get-GitHubRemote
        if ($remote.Owner -ne $ExpectedGitHubOwner) { throw "Unexpected owner: expected '$ExpectedGitHubOwner', got '$($remote.Owner)'." }
        if ($remote.Repo -ne $ExpectedRepoName) { throw "Unexpected repository: expected '$ExpectedRepoName', got '$($remote.Repo)'." }
        Write-Host "Remote: $($remote.Url)"
        Write-Host "Branch: $currentBranch"

        $gitName = git config user.name
        $gitEmail = git config user.email
        if ([string]::IsNullOrWhiteSpace($gitName) -or [string]::IsNullOrWhiteSpace($gitEmail)) {
            throw 'git user.name or user.email is not configured.'
        }

        foreach ($pattern in @('claude', 'anthropic')) {
            if ($gitName.ToLowerInvariant().Contains($pattern) -or $gitEmail.ToLowerInvariant().Contains($pattern)) {
                throw "The git identity appears to belong to an AI provider ('$gitName <$gitEmail>'). Aborting."
            }
        }

        # Commits are published with their author's address. The owner's GitHub no-reply address
        # keeps a personal one out of the public history.
        $noReply = '^\d+\+' + [regex]::Escape($ExpectedGitHubOwner) + '@users\.noreply\.github\.com$'
        if ($gitEmail -notmatch $noReply) {
            throw "The git email '$gitEmail' is not the GitHub no-reply address of '$ExpectedGitHubOwner'."
        }
        Write-Host "Git identity: $gitName <$gitEmail>"

        $ghUser = gh api user --jq '.login'
        if ($LASTEXITCODE -ne 0 -or $ghUser -ne $ExpectedGitHubOwner) {
            throw "The GitHub CLI is signed in as '$ghUser', not '$ExpectedGitHubOwner'."
        }
        Write-Host "GitHub CLI account: $ghUser"

        Invoke-NativeChecked git @('fetch', '--tags', 'origin')
        if (-not [string]::IsNullOrWhiteSpace((git tag --list $Tag))) { throw "Local tag '$Tag' already exists." }
        if (-not [string]::IsNullOrWhiteSpace((git ls-remote --tags origin "refs/tags/$Tag"))) { throw "Remote tag '$Tag' already exists." }

        $null = gh release view $Tag --repo "$ExpectedGitHubOwner/$ExpectedRepoName" --json tagName 2>$null
        if ($LASTEXITCODE -eq 0) { throw "GitHub release '$Tag' already exists." }

        Write-Ok "Repository, identity and tag '$Tag' are ready."
    }

    # ------------------------------------------------------------
    Write-Step 'Cleaning stale release artifacts'

    if (-not (Test-Path -LiteralPath $AssetsDir)) {
        New-Item -ItemType Directory -Path $AssetsDir | Out-Null
    }

    # Anything left from another version: archives, their checksums, and extracted copies.
    Get-ChildItem -LiteralPath $AssetsDir -Filter 'SteamAchievementManager-*' |
        Where-Object { $_.Name -notlike "$PackageName*" } |
        ForEach-Object {
            Write-Warn "Removing stale release artifact: $($_.Name)"
            Remove-Item -LiteralPath $_.FullName -Recurse -Force
        }

    foreach ($path in @($ZipPath, $ShaPath)) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }

    if (Test-Path -LiteralPath $WorkDir) {
        Remove-Item -LiteralPath $WorkDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $PublishRoot, $PackageRoot, $InspectionRoot | Out-Null

    Write-Ok 'Clean workspace established.'

    # ------------------------------------------------------------
    Write-Step 'Restoring and building Debug + Release for x86'

    Invoke-NativeChecked dotnet @('restore', $Solution, '-r', 'win-x86', '--nologo')
    Invoke-NativeChecked dotnet @('build', $Solution, '-c', 'Debug', '-p:Platform=x86', '--no-restore', '--nologo')
    Write-Ok 'Debug x86 build passed.'
    Invoke-NativeChecked dotnet @('build', $Solution, '-c', 'Release', '-p:Platform=x86', '--no-restore', '--nologo')
    Write-Ok 'Release x86 build passed.'

    # ------------------------------------------------------------
    Write-Step 'Running the test suite (Release, x86)'

    # The tests that write to the real Steam account are left out by name, not only by their
    # opt-in switch: a SAM_STEAM_REAL left set in this shell must not turn a release into a run
    # of real writes.
    Invoke-NativeChecked dotnet @('test', $Solution, '-c', 'Release', '--no-build', '--nologo', '--verbosity', 'minimal', '--filter', 'Category!=SteamReal')
    Write-Ok 'Test suite passed (SteamReal tests excluded).'

    # ------------------------------------------------------------
    Write-Step 'Publishing SAM.Picker and SAM.Game for win-x86'

    $pickerPublishDir = Join-Path $PublishRoot 'SAM.Picker'
    $gamePublishDir = Join-Path $PublishRoot 'SAM.Game'

    Invoke-NativeChecked dotnet @('publish', $PickerProject, '-c', 'Release', '-p:Platform=x86', '-r', 'win-x86', '--no-self-contained', '-o', $pickerPublishDir, '--nologo')
    Invoke-NativeChecked dotnet @('publish', $GameProject, '-c', 'Release', '-p:Platform=x86', '-r', 'win-x86', '--no-self-contained', '-o', $gamePublishDir, '--nologo')

    Assert-PathExists (Join-Path $pickerPublishDir 'SAM.Picker.exe') 'Published SAM.Picker.exe'
    Assert-PathExists (Join-Path $gamePublishDir 'SAM.Game.exe') 'Published SAM.Game.exe'
    Write-Ok 'Both shells published.'

    # ------------------------------------------------------------
    Write-Step 'Assembling the single-folder package'

    # Both shells go into one folder, which is the layout the README describes and the one the
    # launchers look in first. Symbols stay out of the package.
    $sources = @{}
    foreach ($publishDir in @($pickerPublishDir, $gamePublishDir)) {
        Get-ChildItem -LiteralPath $publishDir -File |
            Where-Object { $_.Extension -ne '.pdb' } |
            ForEach-Object {
                $destination = Join-Path $PackageRoot $_.Name
                if ($sources.ContainsKey($_.Name)) {
                    # A file both shells ship -- the shared assemblies -- must be the same build
                    # in both, or one shell would run against the other's copy of it.
                    $existing = Get-FileSha256 $destination
                    $incoming = Get-FileSha256 $_.FullName
                    if ($existing -ne $incoming) {
                        throw "The two shells published different copies of $($_.Name)."
                    }
                    return
                }

                Copy-Item -LiteralPath $_.FullName -Destination $destination
                $sources[$_.Name] = $_.FullName
            }
    }

    foreach ($document in $ShippedDocuments) {
        Copy-Item -LiteralPath (Join-Path $RepoRoot $document) -Destination (Join-Path $PackageRoot $document)
    }

    Write-Ok 'Package folder assembled; shared assemblies are identical in both shells.'

    # ------------------------------------------------------------
    Write-Step 'Verifying the shipped binaries'

    Add-Type -AssemblyName System.Reflection.Metadata
    $expectedFileVersion = "$Version.0"
    foreach ($binary in Get-ChildItem -LiteralPath $PackageRoot -File | Where-Object { $_.Extension -in '.exe', '.dll' }) {
        $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($binary.FullName)
        if ($info.FileVersion -ne $expectedFileVersion) {
            throw "$($binary.Name) is stamped $($info.FileVersion), not $expectedFileVersion."
        }

        $image = Get-ImageArchitecture $binary.FullName
        if ($image.Machine -ne [System.Reflection.PortableExecutable.Machine]::I386) {
            throw "$($binary.Name) is built for $($image.Machine), not x86."
        }
        if ($image.IsManaged -and -not $image.Requires32Bit) {
            throw "$($binary.Name) is not flagged as requiring a 32-bit process."
        }

        $kind = if ($image.IsManaged) { 'managed, 32-bit required' } else { 'native apphost' }
        Write-Host ("  {0,-30} {1}  x86 ({2})" -f $binary.Name, $info.FileVersion, $kind)
    }

    foreach ($runtimeConfig in Get-ChildItem -LiteralPath $PackageRoot -Filter '*.runtimeconfig.json') {
        $options = (Get-Content -LiteralPath $runtimeConfig.FullName -Raw | ConvertFrom-Json).runtimeOptions
        if ($options.PSObject.Properties.Name -contains 'includedFrameworks') {
            throw "$($runtimeConfig.Name) describes a self-contained app; the package is meant to be framework-dependent."
        }

        $frameworks = @()
        if ($options.PSObject.Properties.Name -contains 'frameworks') { $frameworks += $options.frameworks }
        if ($options.PSObject.Properties.Name -contains 'framework') { $frameworks += $options.framework }

        $desktop = $frameworks | Where-Object { $_.name -eq 'Microsoft.WindowsDesktop.App' -and $_.version -like '10.0.*' }
        if (-not $desktop) {
            throw "$($runtimeConfig.Name) does not target the .NET 10 Desktop Runtime."
        }
    }

    Write-Ok "Every binary is x86 and stamped $expectedFileVersion; both shells target the .NET 10 Desktop Runtime."

    # ------------------------------------------------------------
    Write-Step 'Checking the package names no folder of this machine'

    # Release builds map their own paths to /_/ (Directory.Build.props); this catches anything
    # that still carries the folder the release was built in, or the builder's user profile,
    # whose name is the account name. Searched as bytes, as 8-bit and as UTF-16 text, either
    # slash, any case.
    $latin1 = [System.Text.Encoding]::GetEncoding(28591)
    $localPaths = @($RepoRoot, $env:USERPROFILE) |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        ForEach-Object { $_.TrimEnd('\', '/') } |
        ForEach-Object { $_, $_.Replace('\', '/') } |
        Select-Object -Unique
    foreach ($file in Get-ChildItem -LiteralPath $PackageRoot -File) {
        $content = $latin1.GetString([System.IO.File]::ReadAllBytes($file.FullName))
        foreach ($path in $localPaths) {
            $wide = -join ($path.ToCharArray() | ForEach-Object { [string]$_ + [char]0 })
            foreach ($form in @($path, $wide)) {
                if ($content.IndexOf($form, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    throw "$($file.Name) contains a local path of this machine ($path)."
                }
            }
        }
    }

    Write-Ok 'No shipped file names the build folder or the user profile.'

    # ------------------------------------------------------------
    Write-Step 'Creating the release ZIP'

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $PackageRoot,
        $ZipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    $zipInfo = Get-Item -LiteralPath $ZipPath
    if ($zipInfo.Length -lt 100KB) {
        throw "The generated ZIP is suspiciously small ($($zipInfo.Length) bytes)."
    }

    Write-Host "ZIP : $ZipPath"
    Write-Host "Size: $($zipInfo.Length) bytes"
    Write-Ok 'ZIP archive created.'

    # ------------------------------------------------------------
    Write-Step 'Verifying the ZIP from the outside'

    [System.IO.Compression.ZipFile]::ExtractToDirectory($ZipPath, $InspectionRoot)

    $actualFiles = @(Get-ChildItem -LiteralPath $InspectionRoot -Recurse -File |
        ForEach-Object { [System.IO.Path]::GetRelativePath($InspectionRoot, $_.FullName) } |
        Sort-Object)
    $expectedFiles = @($ExpectedPackageFiles | Sort-Object)

    $difference = Compare-Object -ReferenceObject $expectedFiles -DifferenceObject $actualFiles
    if ($difference) {
        $difference | ForEach-Object {
            $side = if ($_.SideIndicator -eq '<=') { 'missing' } else { 'unexpected' }
            Write-Host "  $side`: $($_.InputObject)" -ForegroundColor Red
        }
        throw 'The ZIP does not contain exactly the expected files.'
    }

    foreach ($file in $actualFiles) {
        if ((Get-FileSha256 (Join-Path $InspectionRoot $file)) -ne (Get-FileSha256 (Join-Path $PackageRoot $file))) {
            throw "$file did not survive the round trip through the ZIP intact."
        }
        Write-Host "  $file"
    }

    Write-Ok "The ZIP holds exactly the $($expectedFiles.Count) expected files, flat, byte-identical to the package."

    # ------------------------------------------------------------
    Write-Step 'Writing the SHA-256 checksum'

    $sha = Get-FileSha256 $ZipPath
    # The format sha256sum -c reads: the hash, two spaces, the file name -- ended with a bare LF.
    # A CRLF, which is what Set-Content writes on Windows, leaves a carriage return on the end
    # of the file name, and sha256sum then reports the archive as missing.
    [System.IO.File]::WriteAllText(
        $ShaPath,
        ("{0}  {1}`n" -f $sha, (Split-Path -Leaf $ZipPath)),
        [System.Text.Encoding]::ASCII)

    Write-Host "SHA-256: $sha"
    Write-Ok "Checksum written to $(Split-Path -Leaf $ShaPath)."

    # ------------------------------------------------------------
    Write-Step 'Preparing the release notes'

    # Built from the changelog rather than a copy of it kept here, and assembled from literal
    # (single-quoted) fragments: the here-string this replaces escaped its Markdown backticks
    # with backslashes, which PowerShell reads as an escape of the character after it -- so the
    # published v8.1.0 notes showed "\$sha\" where the checksum should have been.
    $section = Get-ChangelogSection -ForVersion $Version
    $notes = @(
        "# Steam Achievement Manager v$Version",
        '',
        $section,
        '',
        '## Package',
        '',
        ('- **Archive**: `{0}` ({1:N0} bytes)' -f (Split-Path -Leaf $ZipPath), $zipInfo.Length),
        '- **Layout**: both executables in one folder; extract the whole archive and run `SAM.Picker.exe`',
        '- **Runtime**: framework-dependent; requires the .NET 10 Desktop Runtime **(x86)**',
        ('- **SHA-256**: `{0}`' -f $sha)
    ) -join "`n"

    Set-Content -LiteralPath $ReleaseNotesPath -Value $notes -Encoding utf8

    Write-Ok "Release notes written to $ReleaseNotesPath."

    # ------------------------------------------------------------
    Write-Step 'Summary'

    Write-Host "  Version : $Version"
    Write-Host "  ZIP     : $ZipPath"
    Write-Host "  SHA-256 : $sha"
    Write-Host "  Notes   : $ReleaseNotesPath"

    if ($PackageOnly) {
        Write-Host ''
        Write-Host '============================================================' -ForegroundColor Green
        Write-Host "PACKAGE v$Version BUILT AND VERIFIED (no commit, tag, push or release)" -ForegroundColor Green
        Write-Host '============================================================' -ForegroundColor Green
        return
    }

    Write-Host ''
    Write-Host 'Git status:' -ForegroundColor Yellow
    git status --short

    Write-Host ''
    $confirmation = Read-Host "Type 'RELEASE $Version' to commit and push, wait for CI, then tag and publish the GitHub release"
    if ($confirmation -cne "RELEASE $Version") {
        Write-Warn 'Release cancelled. No commit, tag, push or release was made.'
        return
    }

    # ------------------------------------------------------------
    Write-Step 'Committing, pushing and tagging'

    # .release-work is ignored, but ignoring only affects untracked files, and the v8.1.0
    # release commit tracked it. Untracking whatever of it is still in the index is what lets
    # the ignore rule take effect -- after that, staging everything cannot sweep it in again.
    Invoke-NativeChecked git @('rm', '-r', '--cached', '--ignore-unmatch', '--quiet', '--', '.release-work')

    # Staging everything would also take any new file nobody meant to publish. Those most likely
    # to hold something private are refused outright: screenshots (SAM's show the account),
    # environment and key files, and local tool settings. One that belongs in the release is
    # added by hand first.
    $risky = @(git ls-files --others --exclude-standard) | Where-Object {
        $_ -match '\.(png|jpe?g|gif|bmp|webp|pfx|p12|pem|key)$' -or
        $_ -match '(^|/)\.env(\.|$)' -or
        $_ -match '(^|/)(settings\.local\.json|CLAUDE\.local\.md)$'
    }
    if ($risky) {
        $risky | ForEach-Object { Write-Host "  untracked: $_" -ForegroundColor Red }
        throw 'Untracked files that may hold private data would be swept into the release commit.'
    }

    Invoke-NativeChecked git @('add', '-A')
    $staged = git diff --cached --name-only
    if ([string]::IsNullOrWhiteSpace($staged)) { throw 'Nothing is staged for the release commit.' }

    Invoke-NativeChecked git @('commit', '-m', "chore(release): release v$Version")
    Invoke-NativeChecked git @('push', 'origin', $ExpectedDefaultBranch)
    $releaseCommit = (git rev-parse HEAD).Trim()
    Write-Ok "Release commit $releaseCommit pushed."

    # ------------------------------------------------------------
    Write-Step 'Waiting for CI on the release commit'

    # The tag and the release name the commit CI has passed on, never one it has not seen. If CI
    # fails, the commit stays on master untagged: fix forward, then tag and publish by hand
    # (docs/engineering/RELEASE_PROCESS.md).
    try {
        Wait-CiSuccess -Commit $releaseCommit
    }
    catch {
        throw "CI did not pass on $releaseCommit, so nothing was tagged or published: $($_.Exception.Message)"
    }
    Write-Ok "CI passed on $releaseCommit."

    Invoke-NativeChecked git @('tag', '-a', $Tag, '-m', "Steam Achievement Manager v$Version")
    Invoke-NativeChecked git @('push', 'origin', $Tag)
    Write-Ok "Tag $Tag pushed."

    # ------------------------------------------------------------
    Write-Step 'Publishing the GitHub release'

    # The archive sat on disk through the confirmation prompt and the push. What is uploaded
    # must still be what was verified, and what the checksum file and the notes describe.
    if ((Get-FileSha256 $ZipPath) -ne $sha) {
        throw "$(Split-Path -Leaf $ZipPath) changed after it was verified; nothing was uploaded."
    }
    if ([System.IO.File]::ReadAllText($ShaPath) -ne ("{0}  {1}`n" -f $sha, (Split-Path -Leaf $ZipPath))) {
        throw "$(Split-Path -Leaf $ShaPath) no longer matches the verified archive; nothing was uploaded."
    }

    Invoke-NativeChecked gh @(
        'release', 'create', $Tag, $ZipPath, $ShaPath,
        '--repo', "$ExpectedGitHubOwner/$ExpectedRepoName",
        '--title', "Steam Achievement Manager v$Version",
        '--notes-file', $ReleaseNotesPath,
        '--verify-tag',
        '--latest'
    )

    Remove-Item -LiteralPath $WorkDir -Recurse -Force

    Write-Host ''
    Write-Host '============================================================' -ForegroundColor Green
    Write-Host "RELEASE v$Version COMPLETED" -ForegroundColor Green
    Write-Host '============================================================' -ForegroundColor Green
    Write-Host "Release: https://github.com/$ExpectedGitHubOwner/$ExpectedRepoName/releases/tag/$Tag"
    Write-Host "SHA-256: $sha"
}
finally {
    Pop-Location
}
