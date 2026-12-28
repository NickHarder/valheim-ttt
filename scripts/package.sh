#!/usr/bin/env bash
set -euo pipefail

# Build and verify the POSIX forward-slash Thunderstore release archive:
#   dist/ValheimTTT-<version>.zip
#
# Required entries:
#   manifest.json
#   icon.png
#   README.md
#   plugins/ValheimTTT.dll

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

MANIFEST_PATH="${REPO_ROOT}/packaging/manifest.json"
ICON_PATH="${REPO_ROOT}/packaging/icon.png"
README_PATH="${REPO_ROOT}/README.md"
DLL_PATH="${REPO_ROOT}/src/ValheimTTT/bin/Release/net48/ValheimTTT.dll"
STAGING_DIR="${REPO_ROOT}/staging"
DIST_DIR="${REPO_ROOT}/dist"

if ! command -v python3 >/dev/null 2>&1; then
  echo "Error: python3 is required to package and verify the Thunderstore zip." >&2
  exit 1
fi

for required_file in "$MANIFEST_PATH" "$ICON_PATH" "$README_PATH" "$DLL_PATH"; do
  if [[ ! -f "$required_file" ]]; then
    echo "Error: Required packaging input not found: ${required_file}" >&2
    echo "Run 'dotnet build src/ValheimTTT/ValheimTTT.csproj -c Release' first." >&2
    exit 1
  fi
done

VERSION="$(python3 -c '
import json, sys
with open(sys.argv[1], "r", encoding="utf-8") as fh:
    data = json.load(fh)
version = data.get("version_number", "").strip()
if not version:
    raise SystemExit("version_number missing in manifest.json")
print(version)
' "$MANIFEST_PATH")"

ZIP_PATH="${DIST_DIR}/ValheimTTT-${VERSION}.zip"

rm -rf "$STAGING_DIR"
trap 'rm -rf "$STAGING_DIR"' EXIT
mkdir -p "${STAGING_DIR}/plugins" "$DIST_DIR"
rm -f "$ZIP_PATH"

cp "$MANIFEST_PATH" "${STAGING_DIR}/manifest.json"
cp "$ICON_PATH" "${STAGING_DIR}/icon.png"
cp "$README_PATH" "${STAGING_DIR}/README.md"
cp "$DLL_PATH" "${STAGING_DIR}/plugins/ValheimTTT.dll"

# Create deterministic POSIX forward-slash zip archive
python3 -c '
import os, sys, zipfile

staging_dir, zip_path = sys.argv[1], sys.argv[2]
entries = [
    ("manifest.json", os.path.join(staging_dir, "manifest.json")),
    ("icon.png", os.path.join(staging_dir, "icon.png")),
    ("README.md", os.path.join(staging_dir, "README.md")),
    ("plugins/ValheimTTT.dll", os.path.join(staging_dir, "plugins", "ValheimTTT.dll")),
]

with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    for arcname, src in entries:
        zf.write(src, arcname=arcname)
' "$STAGING_DIR" "$ZIP_PATH"

if command -v unzip >/dev/null 2>&1; then
  unzip -l "$ZIP_PATH"
fi

# Verify zero backslashes, all 4 required entries, and matching SHA-256 of plugins/ValheimTTT.dll
python3 -c '
import hashlib, sys, zipfile

zip_path, dll_path = sys.argv[1], sys.argv[2]
required = ("manifest.json", "icon.png", "README.md", "plugins/ValheimTTT.dll")

with open(dll_path, "rb") as fh:
    expected_sha256 = hashlib.sha256(fh.read()).hexdigest()

with zipfile.ZipFile(zip_path, "r") as zf:
    names = zf.namelist()
    bad_paths = [n for n in names if "\\" in n]
    assert not bad_paths, f"Backslash path(s) found in archive: {bad_paths}"
    for req in required:
        assert req in names, f"Missing required Thunderstore entry: {req}"
    zipped_sha256 = hashlib.sha256(zf.read("plugins/ValheimTTT.dll")).hexdigest()
    assert zipped_sha256 == expected_sha256, (
        f"SHA-256 mismatch for plugins/ValheimTTT.dll: "
        f"zip={zipped_sha256} expected={expected_sha256}"
    )

print(f"POSIX Thunderstore zip verified: {zip_path}")
print(f"Entries: {names}")
print(f"plugins/ValheimTTT.dll SHA-256: {zipped_sha256}")
' "$ZIP_PATH" "$DLL_PATH"
