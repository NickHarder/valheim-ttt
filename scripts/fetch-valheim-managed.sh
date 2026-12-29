#!/usr/bin/env bash
set -euo pipefail

# Fetch Valheim 1.0 Managed DLLs (Steam app 896660 / depot 896662) into
# .valheim-server/valheim_server_Data/Managed using SteamRE DepotDownloader,
# or copy them from a local Valheim Managed directory / Steam install.
#
# When executed inside the valheim-mods monorepo (i.e. ../scripts/fetch-valheim-managed.sh
# exists) and LOCAL_ONLY is not set, this script populates/delegates to the shared parent
# ../.valheim-server directory so sibling mods do not download duplicate Managed DLL copies.
# Set LOCAL_ONLY=1 to force populating valheim-ttt/.valheim-server instead.
#
# Usage:
#   ./scripts/fetch-valheim-managed.sh [LOCAL_VALHEIM_OR_MANAGED_DIR] [--force]
#
# Environment variables:
#   MANAGED_DIR                Optional local Managed directory to copy DLLs from.
#   LOCAL_ONLY                 Set to 1/true to ignore parent monorepo shared cache.
#   DEPOTDOWNLOADER_VERSION    DepotDownloader release tag version (default: 2.7.4).
#   DEPOTDOWNLOADER_BIN        Optional path to an existing DepotDownloader binary.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PARENT_ROOT="$(cd "${REPO_ROOT}/.." && pwd)"
PARENT_FETCH="${PARENT_ROOT}/scripts/fetch-valheim-managed.sh"
FILELIST="${SCRIPT_DIR}/managed_filelist.txt"
TOOLS_DIR="${REPO_ROOT}/.tools/depotdownloader"
DEPOTDOWNLOADER_VERSION="${DEPOTDOWNLOADER_VERSION:-2.7.4}"

FORCE=false
SOURCE_ARG=""

for arg in "$@"; do
  case "$arg" in
    --force|-f)
      FORCE=true
      ;;
    --help|-h)
      sed -n '4,20p' "$0" | sed 's/^# \{0,1\}//'
      exit 0
      ;;
    *)
      if [[ -z "$SOURCE_ARG" ]]; then
        SOURCE_ARG="$arg"
      else
        echo "Unexpected argument: $arg" >&2
        exit 1
      fi
      ;;
  esac
done

USE_SHARED_PARENT=false
if [[ -f "$PARENT_FETCH" ]]; then
  case "${LOCAL_ONLY:-}" in
    ""|0|false|FALSE|no|NO)
      USE_SHARED_PARENT=true
      ;;
  esac
fi

if [[ "$USE_SHARED_PARENT" == true ]]; then
  SERVER_DIR="${PARENT_ROOT}/.valheim-server"
else
  SERVER_DIR="${REPO_ROOT}/.valheim-server"
fi
TARGET_DIR="${SERVER_DIR}/valheim_server_Data/Managed"

resolve_managed_source() {
  local candidate="$1"
  if [[ -z "$candidate" ]]; then
    return 1
  fi
  if [[ -f "${candidate}/assembly_valheim.dll" ]]; then
    printf '%s\n' "$candidate"
    return 0
  fi
  if [[ -f "${candidate}/valheim_server_Data/Managed/assembly_valheim.dll" ]]; then
    printf '%s\n' "${candidate}/valheim_server_Data/Managed"
    return 0
  fi
  if [[ -f "${candidate}/valheim_Data/Managed/assembly_valheim.dll" ]]; then
    printf '%s\n' "${candidate}/valheim_Data/Managed"
    return 0
  fi
  return 1
}

if [[ "$FORCE" != true && -f "${TARGET_DIR}/assembly_valheim.dll" ]]; then
  DLL_COUNT="$(find "$TARGET_DIR" -maxdepth 1 -name '*.dll' | wc -l | tr -d ' ')"
  if [[ "$USE_SHARED_PARENT" == true ]]; then
    echo "Shared monorepo Valheim Managed DLLs already present at ${TARGET_DIR} (${DLL_COUNT} DLLs). Pass --force to refresh or set LOCAL_ONLY=1 for a local copy."
  else
    echo "Valheim Managed DLLs already present at ${TARGET_DIR} (${DLL_COUNT} DLLs). Pass --force to refresh."
  fi
  exit 0
fi

# 1. Copy from explicit argument or MANAGED_DIR if provided and distinct from TARGET_DIR
CANDIDATE_SRC="${SOURCE_ARG:-${MANAGED_DIR:-}}"
if [[ -n "$CANDIDATE_SRC" ]]; then
  mkdir -p "$TARGET_DIR"
  if RESOLVED_SRC="$(resolve_managed_source "$CANDIDATE_SRC")"; then
    RESOLVED_SRC_REAL="$(cd "$RESOLVED_SRC" && pwd)"
    TARGET_DIR_REAL="$(cd "$TARGET_DIR" && pwd)"
    if [[ "$RESOLVED_SRC_REAL" != "$TARGET_DIR_REAL" ]]; then
      echo "Copying Valheim Managed DLLs from ${RESOLVED_SRC_REAL} -> ${TARGET_DIR_REAL}..."
      cp -f "${RESOLVED_SRC_REAL}"/*.dll "$TARGET_DIR_REAL/"
    fi
  else
    echo "Error: Could not find assembly_valheim.dll under '${CANDIDATE_SRC}'." >&2
    exit 1
  fi
elif [[ "$USE_SHARED_PARENT" == true ]] && (command -v DepotDownloader >/dev/null 2>&1 || command -v depotdownloader >/dev/null 2>&1); then
  # 2a. Delegate directly to the shared monorepo fetch script when DepotDownloader is on PATH
  echo "Delegating to shared monorepo script: ${PARENT_FETCH}"
  bash "$PARENT_FETCH"
else
  # 2b. Download via SteamRE DepotDownloader (anonymous app 896660 / depot 896662)
  # Targets shared parent ../.valheim-server inside the monorepo, or local .valheim-server standalone.
  if [[ ! -f "$FILELIST" ]]; then
    echo "Error: Missing filelist at ${FILELIST}" >&2
    exit 1
  fi

  mkdir -p "$TARGET_DIR"

  DD_CMD=()
  if [[ -n "${DEPOTDOWNLOADER_BIN:-}" && -x "${DEPOTDOWNLOADER_BIN}" ]]; then
    DD_CMD=("${DEPOTDOWNLOADER_BIN}")
  elif [[ -x "${TOOLS_DIR}/DepotDownloader" ]]; then
    DD_CMD=("${TOOLS_DIR}/DepotDownloader")
  elif [[ -f "${TOOLS_DIR}/DepotDownloader.dll" ]] && command -v dotnet >/dev/null 2>&1; then
    DD_CMD=(dotnet "${TOOLS_DIR}/DepotDownloader.dll")
  elif command -v DepotDownloader >/dev/null 2>&1; then
    DD_CMD=("$(command -v DepotDownloader)")
  elif command -v depotdownloader >/dev/null 2>&1; then
    DD_CMD=("$(command -v depotdownloader)")
  else
    OS_RAW="$(uname -s)"
    ARCH_RAW="$(uname -m)"
    case "${OS_RAW}:${ARCH_RAW}" in
      Linux:x86_64|Linux:amd64)   ASSET="DepotDownloader-linux-x64.zip" ;;
      Linux:aarch64|Linux:arm64)  ASSET="DepotDownloader-linux-arm64.zip" ;;
      Darwin:x86_64)              ASSET="DepotDownloader-macos-x64.zip" ;;
      Darwin:arm64)               ASSET="DepotDownloader-macos-arm64.zip" ;;
      *)                          ASSET="DepotDownloader-framework.zip" ;;
    esac

    URL="https://github.com/SteamRE/DepotDownloader/releases/download/DepotDownloader_${DEPOTDOWNLOADER_VERSION}/${ASSET}"
    TMP_ZIP="$(mktemp "${TMPDIR:-/tmp}/depotdownloader.XXXXXX.zip")"
    trap 'rm -f "$TMP_ZIP"' EXIT

    echo "Downloading SteamRE DepotDownloader (${ASSET})..."
    mkdir -p "$TOOLS_DIR"
    curl -fsSL -o "$TMP_ZIP" "$URL"
    unzip -qo "$TMP_ZIP" -d "$TOOLS_DIR"
    rm -f "$TMP_ZIP"
    trap - EXIT

    if [[ -f "${TOOLS_DIR}/DepotDownloader" ]]; then
      chmod +x "${TOOLS_DIR}/DepotDownloader"
      DD_CMD=("${TOOLS_DIR}/DepotDownloader")
    elif [[ -f "${TOOLS_DIR}/DepotDownloader.dll" ]] && command -v dotnet >/dev/null 2>&1; then
      DD_CMD=(dotnet "${TOOLS_DIR}/DepotDownloader.dll")
    else
      echo "Error: DepotDownloader executable not found in ${TOOLS_DIR} after extraction." >&2
      exit 1
    fi
  fi

  echo "Downloading Valheim 1.0 Managed DLLs (app 896660 / depot 896662) into ${SERVER_DIR}..."
  "${DD_CMD[@]}" \
    -app 896660 \
    -depot 896662 \
    -filelist "$FILELIST" \
    -dir "$SERVER_DIR"
fi

if [[ ! -f "${TARGET_DIR}/assembly_valheim.dll" ]]; then
  echo "Error: Verification failed — ${TARGET_DIR}/assembly_valheim.dll not found." >&2
  exit 1
fi

DLL_COUNT="$(find "$TARGET_DIR" -maxdepth 1 -name '*.dll' | wc -l | tr -d ' ')"
echo "Verified Valheim Managed DLLs at ${TARGET_DIR} (${DLL_COUNT} DLLs, assembly_valheim.dll present)."
