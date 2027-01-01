@echo off
setlocal
set "RELEASE_SCRIPT_DIR=%~dp0"
set "RELEASE_SCRIPT_FILE=%~f0"
powershell -NoProfile -ExecutionPolicy Bypass -Command "& { $raw = [System.IO.File]::ReadAllText($env:RELEASE_SCRIPT_FILE, [System.Text.Encoding]::UTF8); $code = ($raw -split '(?m)^#__PS_BODY__\r?$', 2)[1]; & ([ScriptBlock]::Create($code)) @args }" -- %*
exit /b %ERRORLEVEL%
#__PS_BODY__
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $env:RELEASE_SCRIPT_DIR

$cargoFile = 'Cargo.toml'
$manifestFile = 'app.manifest'
$changelogFile = 'CHANGELOG.md'
$bump = 'auto'
$dryRun = $false
$noPush = $false
$forcePush = $false
$autoYes = $false
$remote = ''

function Show-Usage {
@'
Usage: release.bat [auto|patch|minor|major|current|X.Y[.Z]] [options]

Version bump modes (default: auto):
  auto           If Cargo.toml version is newer than latest git tag,
                 tag that version directly; otherwise increment patch (+0.0.1)
  patch          Increment patch version (e.g. 2.0.0 -> 2.0.1)
  minor          Increment minor version (e.g. 2.0.0 -> 2.1.0)
  major          Increment major version (e.g. 2.0.0 -> 3.0.0)
  current        Use current version without incrementing (if untagged)
  X.Y[.Z]        Explicit version (optional leading 'v' and -prerelease allowed)

Options:
  -n, --dry-run  Preview version, changelog, and git tag without modifying anything
  --no-push      Commit and create git tag locally without pushing to remote
  -f, --force    Allow overwriting existing tag & force-push commit/tag (--force-push)
  -y, --yes      Skip confirmation prompt
  --remote NAME  Git remote to push to (default: tracked branch remote or origin)
  -h, --help     Show this help message
'@ | Write-Host
}

$i = 0
while ($i -lt $args.Count) {
  $a = [string]$args[$i]
  if ($a -eq '--') { $i++; continue }
  switch -Regex ($a) {
    '^(auto|patch|minor|major|current)$' { $bump = $a }
    '^(-n|--dry-run)$'                   { $dryRun = $true }
    '^--no-push$'                        { $noPush = $true }
    '^(-f|--force|--force-push)$'        { $forcePush = $true }
    '^(-y|--yes)$'                       { $autoYes = $true }
    '^--remote$' {
      if ($i + 1 -ge $args.Count) { throw '--remote requires a value' }
      $i++
      $remote = [string]$args[$i]
    }
    '^(-h|--help|/\?)$' { Show-Usage; exit 0 }
    '^v?[0-9]+\.[0-9]+(\.[0-9]+)?(-[0-9A-Za-z.-]+)?$' { $bump = $a }
    default {
      Write-Host ("Error: Unknown argument '$a'") -ForegroundColor Red
      Show-Usage
      exit 1
    }
  }
  $i++
}

if (-not (Test-Path -LiteralPath $cargoFile)) {
  Write-Host "Error: $cargoFile not found. Run this script from the repository root." -ForegroundColor Red
  exit 1
}

$prevPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$inGitRepo = ((git rev-parse --is-inside-work-tree 2>$null) -eq 'true')
$ErrorActionPreference = $prevPref

if (-not $inGitRepo -and -not $dryRun) {
  Write-Host 'Error: This folder is not a git repository yet. Run `git init` and make an initial commit first.' -ForegroundColor Red
  exit 1
}

if (-not $dryRun) {
  $dirty = git status --porcelain
  if ($dirty) {
    Write-Host 'Error: Working tree has uncommitted changes. Commit or stash them before releasing.' -ForegroundColor Red
    git status --short
    exit 1
  }
}

function Get-VersionParts([string]$ver) {
  $clean = $ver -replace '^v', ''
  $base = ($clean -split '-', 2)[0]
  $parts = $base -split '\.'
  $maj = if ($parts.Length -ge 1 -and $parts[0] -ne '') { [int]$parts[0] } else { 0 }
  $min = if ($parts.Length -ge 2 -and $parts[1] -ne '') { [int]$parts[1] } else { 0 }
  $pat = if ($parts.Length -ge 3 -and $parts[2] -ne '') { [int]$parts[2] } else { 0 }
  return @{
    Major = $maj
    Minor = $min
    Patch = $pat
    FileVer = "$maj.$min.$pat.0"
    Code = ($maj * 10000 + $min * 100 + $pat)
  }
}

# 1. Detect latest semver git tag
$prevPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$tags = @(git tag --list --sort=-v:refname 2>$null)
$ErrorActionPreference = $prevPref
$latestTag = ''
foreach ($t in $tags) {
  if ($t -match '^v?[0-9]+\.[0-9]+(\.[0-9]+)?$') {
    $latestTag = $t.Trim()
    break
  }
}

# 2. Detect version in Cargo.toml
$cargoPath = (Resolve-Path -LiteralPath $cargoFile).Path
$cargoText = [System.IO.File]::ReadAllText($cargoPath, [System.Text.Encoding]::UTF8)
$projVer = '0.0.0'
if ($cargoText -match '(?m)^version\s*=\s*"([^"]+)"') {
  $projVer = $Matches[1].Trim()
}

$tagVer = $latestTag -replace '^v', ''
$tagCode = if ($tagVer) { (Get-VersionParts $tagVer).Code } else { 0 }
$projCode = (Get-VersionParts $projVer).Code

if ($tagVer -and $tagCode -ge $projCode) {
  $currentVer = $tagVer
  $currentSource = "git tag ($latestTag)"
} else {
  $currentVer = $projVer
  $currentSource = "$cargoFile (untagged)"
}

$cur = Get-VersionParts $currentVer
switch ($bump) {
  'auto' {
    if ($projCode -gt $tagCode) {
      $newVer = $projVer
    } else {
      $newVer = "$($cur.Major).$($cur.Minor).$($cur.Patch + 1)"
    }
  }
  'patch'   { $newVer = "$($cur.Major).$($cur.Minor).$($cur.Patch + 1)" }
  'minor'   { $newVer = "$($cur.Major).$($cur.Minor + 1).0" }
  'major'   { $newVer = "$($cur.Major + 1).0.0" }
  'current' { $newVer = $currentVer }
  default   { $newVer = ($bump -replace '^v', '') }
}

$newParts = Get-VersionParts $newVer
$newFileVer = $newParts.FileVer
$newTag = "v$newVer"
$today = Get-Date -Format 'yyyy-MM-dd'

$prevPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
git rev-parse -q --verify "refs/tags/$newTag" 2>$null | Out-Null
$tagExists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prevPref
if ($tagExists -and -not $forcePush) {
  Write-Host "Error: Git tag '$newTag' already exists. Use --force to overwrite the tag and force-push." -ForegroundColor Red
  exit 1
}

$prevPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$bullets = if ($latestTag) {
  @(git log "$latestTag..HEAD" --no-merges --pretty=format:'- %s' 2>$null)
} else {
  @(git log -n 20 --no-merges --pretty=format:'- %s' 2>$null)
}
$ErrorActionPreference = $prevPref
$bullets = @($bullets | Where-Object { $_ -and $_.Trim().Length -gt 0 })
if ($bullets.Count -eq 0) {
  $bullets = @("- Maintenance release $newTag")
}
$bulletsBlock = ($bullets -join "`n")

$changelogAction = 'create'
$changelogText = ''
if (Test-Path -LiteralPath $changelogFile) {
  $changelogPath = (Resolve-Path -LiteralPath $changelogFile).Path
  $changelogText = [System.IO.File]::ReadAllText($changelogPath, [System.Text.Encoding]::UTF8)
  $verEsc = [regex]::Escape($newVer)
  if ($changelogText -match "(?m)^##\s+\[?v?$verEsc\]?(\s|$)") {
    $changelogAction = 'keep'
  } else {
    $changelogAction = 'insert_commits'
  }
}

$prevPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
if (-not $remote) {
  $curBranch = (git rev-parse --abbrev-ref HEAD 2>$null)
  if ($curBranch -and $curBranch -ne 'HEAD') {
    $trackedRemote = (git config --get "branch.$curBranch.remote" 2>$null)
    if ($trackedRemote) { $remote = $trackedRemote.Trim() }
  }
  if (-not $remote) { $remote = 'origin' }
}
$remoteUrl = (git remote get-url $remote 2>$null)
$ErrorActionPreference = $prevPref
if (-not $remoteUrl) { $remoteUrl = '(not configured)' }

Write-Host '========================================' -ForegroundColor Cyan
Write-Host ' WinDiag Pro Release (Rust Single EXE)' -ForegroundColor Cyan
Write-Host '========================================' -ForegroundColor Cyan
Write-Host " Current version : $currentVer (from $currentSource)"
Write-Host " Release version : $newVer (Manifest $newFileVer)" -ForegroundColor Green
Write-Host " Git tag         : $newTag$(if ($tagExists) { ' (will overwrite existing local tag)' } else { '' })" -ForegroundColor Green
Write-Host " Changelog       : $changelogAction"
if ($noPush) {
  Write-Host ' Push remote     : disabled (--no-push)'
} else {
  Write-Host " Push remote     : $remote -> $remoteUrl"
  if ($forcePush) {
    Write-Host ' Push mode       : FORCE (--force)' -ForegroundColor Yellow
  }
}
if ($dryRun) {
  Write-Host ' Mode            : DRY RUN (no changes will be made)' -ForegroundColor Yellow
}
Write-Host '========================================' -ForegroundColor Cyan

if ($changelogAction -eq 'insert_commits' -or $changelogAction -eq 'create') {
  Write-Host ''
  Write-Host 'Auto-generated changelog entries:'
  Write-Host $bulletsBlock
}

if ($dryRun) { exit 0 }

if (-not $autoYes) {
  Write-Host ''
  $reply = Read-Host "Create release & git tag ${newTag}? [y/N]"
  if ($reply -notmatch '^[Yy]$') {
    Write-Host 'Aborted.'
    exit 0
  }
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

Write-Host ''
Write-Host "[1/4] Updating $cargoFile, $manifestFile, and $changelogFile..."
$rxCargo = [regex]'(?m)^version\s*=\s*"[^"]+"'
$updatedCargo = $rxCargo.Replace($cargoText, "version = `"$newVer`"", 1)
[System.IO.File]::WriteAllText($cargoPath, $updatedCargo, $utf8NoBom)

if (Test-Path -LiteralPath $manifestFile) {
  $manifestPath = (Resolve-Path -LiteralPath $manifestFile).Path
  $manifestText = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8)
  $updatedManifest = [regex]::Replace($manifestText, '(<assemblyIdentity\s+version=")[^"]+(")', "`${1}$newFileVer`$2")
  [System.IO.File]::WriteAllText($manifestPath, $updatedManifest, $utf8NoBom)
}

switch ($changelogAction) {
  'keep' {
    Write-Host "      Keeping existing [$newVer] section in $changelogFile."
  }
  'insert_commits' {
    $newSection = "## [$newVer] - $today`n`n### Changes`n$bulletsBlock`n`n"
    if ($changelogText -match '(?m)^##\s+') {
      $rx = [regex]'(?m)^##\s+'
      $updatedCl = $rx.Replace($changelogText, { param($m) $newSection + $m.Value }, 1)
    } else {
      $updatedCl = $changelogText.TrimEnd() + "`n`n" + $newSection.TrimEnd() + "`n"
    }
    [System.IO.File]::WriteAllText($changelogPath, $updatedCl, $utf8NoBom)
  }
  'create' {
    $freshCl = "# Changelog`n`n## [$newVer] - $today`n`n### Changes`n$bulletsBlock`n"
    [System.IO.File]::WriteAllText((Join-Path $PWD $changelogFile), $freshCl, $utf8NoBom)
  }
}

Write-Host '[2/4] Committing version/changelog updates...'
git add $cargoFile $manifestFile $changelogFile
$ErrorActionPreference = 'Continue'
git diff --cached --quiet
$hasStaged = ($LASTEXITCODE -ne 0)
$ErrorActionPreference = 'Stop'
if ($hasStaged) {
  git commit -m "release: $newTag"
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
  Write-Host "      No file changes to commit (already at $newVer)."
}

Write-Host "[3/4] Creating annotated git tag $newTag..." -ForegroundColor Green
if ($forcePush) {
  git tag -f -a $newTag -m "Release $newTag"
} else {
  git tag -a $newTag -m "Release $newTag"
}
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $noPush) {
  if ($forcePush) {
    Write-Host "[4/4] Force-pushing commit and tag $newTag to $remote..." -ForegroundColor Yellow
    git push --force $remote HEAD
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    git push --force $remote $newTag
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  } else {
    Write-Host "[4/4] Pushing commit and tag $newTag to $remote..."
    git push $remote HEAD
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    git push $remote $newTag
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  }
  Write-Host "Done! Tag $newTag pushed to $remote (GitHub Actions release triggered)." -ForegroundColor Green
} else {
  $forceFlag = if ($forcePush) { ' --force' } else { '' }
  Write-Host '[4/4] Skipped push (--no-push). Push manually with:'
  Write-Host "      git push$forceFlag $remote HEAD && git push$forceFlag $remote $newTag"
}
