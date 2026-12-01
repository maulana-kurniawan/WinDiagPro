#!/usr/bin/env bash
set -euo pipefail

# WinDiag Pro - Auto Version, Changelog & Git Tag Release Helper
# Auto-detects current version (git tags + WinDiagPro/WinDiagPro.csproj), increments it
# (or tags an untagged higher version in WinDiagPro.csproj), updates WinDiagPro.csproj,
# WinDiagPro/app.manifest, and CHANGELOG.md, commits, creates the git tag (vX.Y.Z),
# and pushes commit + tag to trigger the GitHub Actions Portable ZIP Release workflow.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

CSPROJ_FILE="WinDiagPro/WinDiagPro.csproj"
MANIFEST_FILE="WinDiagPro/app.manifest"
CHANGELOG_FILE="CHANGELOG.md"

BUMP="auto"
DRY_RUN=0
NO_PUSH=0
AUTO_YES=0
REMOTE="origin"

usage() {
  cat <<'EOF'
Usage: ./release.sh [auto|patch|minor|major|current|X.Y[.Z]] [options]

Version bump modes (default: auto):
  auto           If WinDiagPro.csproj <Version> is newer than latest git tag,
                 tag that version directly; otherwise increment patch (+0.0.1)
  patch          Increment patch version (e.g. 1.0.0 -> 1.0.1)
  minor          Increment minor version (e.g. 1.0.0 -> 1.1.0)
  major          Increment major version (e.g. 1.0.0 -> 2.0.0)
  current        Use current version without incrementing (if untagged)
  X.Y[.Z]        Explicit version (optional leading 'v' and -prerelease allowed)

Options:
  -n, --dry-run  Preview version, changelog, and git tag without modifying anything
  --no-push      Commit and create git tag locally without pushing to remote
  -y, --yes      Skip confirmation prompt
  --remote NAME  Git remote to push to (default: origin)
  -h, --help     Show this help message
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    auto|patch|minor|major|current)
      BUMP="$1"
      shift
      ;;
    -n|--dry-run)
      DRY_RUN=1
      shift
      ;;
    --no-push)
      NO_PUSH=1
      shift
      ;;
    -y|--yes)
      AUTO_YES=1
      shift
      ;;
    --remote)
      if [[ $# -lt 2 ]]; then
        echo "Error: --remote requires a value" >&2
        exit 1
      fi
      REMOTE="$2"
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      if [[ "$1" =~ ^v?[0-9]+\.[0-9]+(\.[0-9]+)?(-[0-9A-Za-z.-]+)?$ ]]; then
        BUMP="$1"
        shift
      else
        echo "Error: Unknown argument '$1'" >&2
        usage
        exit 1
      fi
      ;;
  esac
done

if [[ ! -f "$CSPROJ_FILE" ]]; then
  echo "Error: $CSPROJ_FILE not found. Run this script from the repository root." >&2
  exit 1
fi

if ! git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  echo "Error: This folder is not a git repository yet. Run 'git init' and make an initial commit first." >&2
  exit 1
fi

if [[ "$DRY_RUN" -eq 0 ]] && [[ -n "$(git status --porcelain)" ]]; then
  echo "Error: Working tree has uncommitted changes. Commit or stash them before releasing." >&2
  git status --short >&2
  exit 1
fi

parse_ver_code() {
  local raw="${1#v}"
  local base="${raw%%-*}"
  local maj min pat
  IFS='.' read -r maj min pat _ <<< "$base"
  maj="${maj:-0}"
  min="${min:-0}"
  pat="${pat:-0}"
  echo $((10#$maj * 10000 + 10#$min * 100 + 10#$pat))
}

parse_file_ver() {
  local raw="${1#v}"
  local base="${raw%%-*}"
  local maj min pat
  IFS='.' read -r maj min pat _ <<< "$base"
  maj="${maj:-0}"
  min="${min:-0}"
  pat="${pat:-0}"
  echo "${maj}.${min}.${pat}.0"
}

# 1. Detect latest git tag matching semver
LATEST_TAG=""
while IFS= read -r t; do
  if [[ "$t" =~ ^v?[0-9]+\.[0-9]+(\.[0-9]+)?$ ]]; then
    LATEST_TAG="$t"
    break
  fi
done < <(git tag --list --sort=-v:refname 2>/dev/null || true)

# 2. Detect <Version> in WinDiagPro/WinDiagPro.csproj
PROJ_VER="$(sed -nE 's/.*<Version>([^<]+)<\/Version>.*/\1/p' "$CSPROJ_FILE" | head -n 1)"
PROJ_VER="${PROJ_VER:-0.0.0}"

TAG_VER="${LATEST_TAG#v}"
TAG_CODE=0
if [[ -n "$TAG_VER" ]]; then
  TAG_CODE="$(parse_ver_code "$TAG_VER")"
fi
PROJ_CODE="$(parse_ver_code "$PROJ_VER")"

if (( TAG_CODE >= PROJ_CODE )) && [[ -n "$TAG_VER" ]]; then
  CURRENT_VER="$TAG_VER"
  CURRENT_SOURCE="git tag ($LATEST_TAG)"
else
  CURRENT_VER="$PROJ_VER"
  CURRENT_SOURCE="$CSPROJ_FILE (untagged)"
fi

CUR_BASE="${CURRENT_VER%%-*}"
IFS='.' read -r CUR_MAJOR CUR_MINOR CUR_PATCH _ <<< "$CUR_BASE"
CUR_MAJOR="${CUR_MAJOR:-0}"
CUR_MINOR="${CUR_MINOR:-0}"
CUR_PATCH="${CUR_PATCH:-0}"

case "$BUMP" in
  auto)
    if (( PROJ_CODE > TAG_CODE )); then
      NEW_VER="$PROJ_VER"
    else
      NEW_VER="${CUR_MAJOR}.${CUR_MINOR}.$((10#$CUR_PATCH + 1))"
    fi
    ;;
  patch)
    NEW_VER="${CUR_MAJOR}.${CUR_MINOR}.$((10#$CUR_PATCH + 1))"
    ;;
  minor)
    NEW_VER="${CUR_MAJOR}.$((10#$CUR_MINOR + 1)).0"
    ;;
  major)
    NEW_VER="$((10#$CUR_MAJOR + 1)).0.0"
    ;;
  current)
    NEW_VER="$CURRENT_VER"
    ;;
  *)
    NEW_VER="${BUMP#v}"
    ;;
esac

NEW_FILE_VER="$(parse_file_ver "$NEW_VER")"
NEW_TAG="v${NEW_VER}"
TODAY="$(date +%Y-%m-%d)"

if git rev-parse -q --verify "refs/tags/${NEW_TAG}" >/dev/null 2>&1; then
  echo "Error: Git tag '${NEW_TAG}' already exists." >&2
  exit 1
fi

if [[ -n "$LATEST_TAG" ]]; then
  COMMIT_BULLETS="$(git log "${LATEST_TAG}..HEAD" --no-merges --pretty=format:"- %s" 2>/dev/null || true)"
else
  COMMIT_BULLETS="$(git log -n 20 --no-merges --pretty=format:"- %s" 2>/dev/null || true)"
fi
if [[ -z "$COMMIT_BULLETS" ]]; then
  COMMIT_BULLETS="- Maintenance release ${NEW_TAG}"
fi

CHANGELOG_ACTION="create"
if [[ -f "$CHANGELOG_FILE" ]]; then
  if grep -Eq "^##[[:space:]]+\[?v?${NEW_VER}\]?([[:space:]]|$)" "$CHANGELOG_FILE"; then
    CHANGELOG_ACTION="keep"
  else
    CHANGELOG_ACTION="insert_commits"
  fi
fi

REMOTE_URL="$(git remote get-url "$REMOTE" 2>/dev/null || echo "(not configured)")"

echo "========================================"
echo " WinDiag Pro Release (GitHub ZIP)"
echo "========================================"
echo " Current version : ${CURRENT_VER} (from ${CURRENT_SOURCE})"
echo " Release version : ${NEW_VER} (Assembly/File ${NEW_FILE_VER})"
echo " Git tag         : ${NEW_TAG}"
echo " Changelog       : ${CHANGELOG_ACTION}"
echo " Push remote     : $( [[ "$NO_PUSH" -eq 1 ]] && echo "disabled (--no-push)" || echo "${REMOTE} -> ${REMOTE_URL}" )"
if [[ "$DRY_RUN" -eq 1 ]]; then
  echo " Mode            : DRY RUN (no changes will be made)"
fi
echo "========================================"

if [[ "$CHANGELOG_ACTION" == "insert_commits" || "$CHANGELOG_ACTION" == "create" ]]; then
  echo ""
  echo "Auto-generated changelog entries:"
  echo "$COMMIT_BULLETS"
fi

if [[ "$DRY_RUN" -eq 1 ]]; then
  exit 0
fi

if [[ "$AUTO_YES" -eq 0 ]]; then
  echo ""
  read -r -p "Create release & git tag ${NEW_TAG}? [y/N] " REPLY
  if [[ ! "$REPLY" =~ ^[Yy]$ ]]; then
    echo "Aborted."
    exit 0
  fi
fi

echo ""
echo "[1/4] Updating ${CSPROJ_FILE}, ${MANIFEST_FILE}, and ${CHANGELOG_FILE}..."
sed -i -E \
  -e "s|<Version>[^<]+</Version>|<Version>${NEW_VER}</Version>|" \
  -e "s|<AssemblyVersion>[^<]+</AssemblyVersion>|<AssemblyVersion>${NEW_FILE_VER}</AssemblyVersion>|" \
  -e "s|<FileVersion>[^<]+</FileVersion>|<FileVersion>${NEW_FILE_VER}</FileVersion>|" \
  -e "s|<InformationalVersion>[^<]+</InformationalVersion>|<InformationalVersion>${NEW_VER}</InformationalVersion>|" \
  "$CSPROJ_FILE"

if [[ -f "$MANIFEST_FILE" ]]; then
  sed -i -E "s|(<assemblyIdentity[[:space:]]+version=\")[^\"]+(\")|\1${NEW_FILE_VER}\2|" "$MANIFEST_FILE"
fi

case "$CHANGELOG_ACTION" in
  keep)
    echo "      Keeping existing [${NEW_VER}] section in ${CHANGELOG_FILE}."
    ;;
  insert_commits)
    TMP_CL="$(mktemp)"
    BULLETS_FILE="$(mktemp)"
    printf '%s\n' "$COMMIT_BULLETS" > "$BULLETS_FILE"
    awk -v ver="$NEW_VER" -v today="$TODAY" -v bf="$BULLETS_FILE" '
      /^##[[:space:]]+/ && !done {
        print "## [" ver "] - " today
        print ""
        print "### Changes"
        while ((getline line < bf) > 0) print line
        close(bf)
        print ""
        done=1
      }
      { print }
      END {
        if (!done) {
          print ""
          print "## [" ver "] - " today
          print ""
          print "### Changes"
          while ((getline line < bf) > 0) print line
          close(bf)
        }
      }
    ' "$CHANGELOG_FILE" > "$TMP_CL"
    rm -f "$BULLETS_FILE"
    mv "$TMP_CL" "$CHANGELOG_FILE"
    ;;
  create)
    {
      echo "# Changelog"
      echo ""
      echo "## [${NEW_VER}] - ${TODAY}"
      echo ""
      echo "### Changes"
      echo "${COMMIT_BULLETS}"
    } > "$CHANGELOG_FILE"
    ;;
esac

echo "[2/4] Committing version/changelog updates..."
git add "$CSPROJ_FILE" "$MANIFEST_FILE" "$CHANGELOG_FILE"
if ! git diff --cached --quiet; then
  git commit -m "release: ${NEW_TAG}"
else
  echo "      No file changes to commit (already at ${NEW_VER})."
fi

echo "[3/4] Creating annotated git tag ${NEW_TAG}..."
git tag -a "$NEW_TAG" -m "Release ${NEW_TAG}"

if [[ "$NO_PUSH" -eq 0 ]]; then
  echo "[4/4] Pushing commit and tag ${NEW_TAG} to ${REMOTE}..."
  git push "$REMOTE" HEAD
  git push "$REMOTE" "$NEW_TAG"
  echo "Done! Tag ${NEW_TAG} pushed to ${REMOTE} (GitHub Actions ZIP release triggered)."
else
  echo "[4/4] Skipped push (--no-push). Push manually with:"
  echo "      git push ${REMOTE} HEAD && git push ${REMOTE} ${NEW_TAG}"
fi
