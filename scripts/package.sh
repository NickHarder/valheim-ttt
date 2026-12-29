#!/usr/bin/env bash
set -euo pipefail

# Build and verify the POSIX forward-slash Thunderstore release archive:
#   dist/ValheimTTT-<version>.zip
#   dist/ValheimTTT-<version>.zip.sha256
#
# Required Thunderstore entries (per AGENTS.md Rule 2.7.3):
#   manifest.json
#   icon.png
#   README.md
#   CHANGELOG.md
#   plugins/ValheimTTT.dll
#
# Strict validation:
# - packaging/manifest.json: no UTF-8 BOM, valid JSON, name == "ValheimTTT",
#   valid SemVer version_number, non-empty description <= 250 chars
# - packaging/icon.png: valid PNG with exact dimensions 256x256
# - 4-way version parity across packaging/manifest.json, packaging/thunderstore.toml,
#   src/ValheimTTT/ValheimTTT.csproj, and src/ValheimTTT/Core/TttModels.cs
# - README.md, CHANGELOG.md, and Release ValheimTTT.dll exist and are non-empty
# - Exact 5 POSIX forward-slash entries, CRC integrity, exact SHA-256 match for every entry
# - Sidecar SHA-256 checksum file dist/ValheimTTT-<version>.zip.sha256 verified

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

if ! command -v python3 >/dev/null 2>&1; then
  echo "Error: python3 is required to package and verify the Thunderstore zip." >&2
  exit 1
fi

ZIP_PATH="$(python3 - "$REPO_ROOT" <<'PYEOF'
import hashlib
import json
import os
import re
import struct
import sys
import zipfile
from pathlib import Path

EXPECTED_NAME = "ValheimTTT"
MAX_DESCRIPTION_LEN = 250
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"

repo_root = Path(sys.argv[1]).resolve()
manifest_path = repo_root / "packaging" / "manifest.json"
toml_path = repo_root / "packaging" / "thunderstore.toml"
icon_path = repo_root / "packaging" / "icon.png"
readme_path = repo_root / "README.md"
changelog_path = repo_root / "CHANGELOG.md"
csproj_path = repo_root / "src" / "ValheimTTT" / "ValheimTTT.csproj"
models_path = repo_root / "src" / "ValheimTTT" / "Core" / "TttModels.cs"
dll_path = repo_root / "src" / "ValheimTTT" / "bin" / "Release" / "net48" / "ValheimTTT.dll"
dist_dir = repo_root / "dist"


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def fail(msg: str) -> None:
    print(f"[package][ERROR] {msg}", file=sys.stderr)
    raise SystemExit(1)


def validate_non_empty_file(path: Path, label: str, hint: str = "") -> None:
    if not path.is_file():
        suffix = f" ({hint})" if hint else ""
        fail(f"Missing {label}: {path}{suffix}")
    if path.stat().st_size == 0:
        fail(f"{label} is empty: {path}")


# 1. Validate packaging/manifest.json (no UTF-8 BOM, valid JSON, name, SemVer, description <= 250)
if not manifest_path.is_file():
    fail(f"Missing manifest: {manifest_path}")

raw_manifest = manifest_path.read_bytes()
if raw_manifest.startswith(b"\xef\xbb\xbf"):
    fail(f"{manifest_path} must NOT start with a UTF-8 BOM")

try:
    manifest = json.loads(raw_manifest.decode("utf-8"))
except (UnicodeDecodeError, json.JSONDecodeError) as exc:
    fail(f"Invalid UTF-8/JSON in {manifest_path}: {exc}")

if not isinstance(manifest, dict):
    fail(f"{manifest_path} root must be a JSON object")

name = manifest.get("name")
if name != EXPECTED_NAME:
    fail(f"manifest.json 'name' must be '{EXPECTED_NAME}', got '{name}'")

version = manifest.get("version_number")
if not isinstance(version, str) or not version.strip():
    fail("manifest.json 'version_number' must be a non-empty string")
if not re.match(r"^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$", version):
    fail(f"manifest.json 'version_number' is not valid SemVer: '{version}'")

description = manifest.get("description")
if not isinstance(description, str) or not description.strip():
    fail("manifest.json 'description' must be a non-empty string")
if len(description) > MAX_DESCRIPTION_LEN:
    fail(f"manifest.json 'description' exceeds {MAX_DESCRIPTION_LEN} chars ({len(description)})")

# 2. Validate 4-way version parity
validate_non_empty_file(toml_path, "packaging/thunderstore.toml")
validate_non_empty_file(csproj_path, "src/ValheimTTT/ValheimTTT.csproj")
validate_non_empty_file(models_path, "src/ValheimTTT/Core/TttModels.cs")

toml_src = toml_path.read_text(encoding="utf-8")
m_toml = re.search(r'(?:versionNumber|version_number)\s*=\s*"([^"]+)"', toml_src)
if not m_toml:
    fail(f"Could not locate versionNumber/version_number in {toml_path}")
toml_ver = m_toml.group(1).strip()

csproj_src = csproj_path.read_text(encoding="utf-8")
m_csproj = re.search(r"<Version>([^<]+)</Version>", csproj_src)
if not m_csproj:
    fail(f"Could not locate <Version> in {csproj_path}")
csproj_ver = m_csproj.group(1).strip()

models_src = models_path.read_text(encoding="utf-8")
m_models = re.search(r'\bPluginVersion\s*=\s*"([^"]+)"', models_src)
if not m_models:
    fail(f"Could not locate PluginVersion constant in {models_path}")
models_ver = m_models.group(1).strip()

if not (version == toml_ver == csproj_ver == models_ver):
    fail(
        "4-way version mismatch: "
        f"manifest.json={version}, thunderstore.toml={toml_ver}, "
        f"ValheimTTT.csproj={csproj_ver}, TttModels.cs(PluginVersion)={models_ver}"
    )

# 3. Validate packaging/icon.png is a valid 256x256 PNG
validate_non_empty_file(icon_path, "packaging/icon.png")
png_bytes = icon_path.read_bytes()
if len(png_bytes) < 24 or png_bytes[:8] != PNG_SIGNATURE or png_bytes[12:16] != b"IHDR":
    fail(f"{icon_path} is not a valid PNG image")
width, height = struct.unpack(">II", png_bytes[16:24])
if (width, height) != (256, 256):
    fail(f"{icon_path} must be 256x256 PNG, got {width}x{height}")

# 4. Validate README.md, CHANGELOG.md, and Release ValheimTTT.dll
validate_non_empty_file(readme_path, "README.md")
validate_non_empty_file(changelog_path, "CHANGELOG.md")
validate_non_empty_file(
    dll_path,
    "Release ValheimTTT.dll",
    hint="run 'dotnet build ValheimTTT.sln -c Release' first",
)

# 5. Build deterministic POSIX forward-slash zip archive atomically
dist_dir.mkdir(parents=True, exist_ok=True)
zip_name = f"{EXPECTED_NAME}-{version}.zip"
zip_path = dist_dir / zip_name
tmp_zip_path = dist_dir / f".{zip_name}.tmp"
sha_path = dist_dir / f"{zip_name}.sha256"

entries = [
    ("manifest.json", manifest_path),
    ("icon.png", icon_path),
    ("README.md", readme_path),
    ("CHANGELOG.md", changelog_path),
    ("plugins/ValheimTTT.dll", dll_path),
]

expected_hashes = {}
for arcname, src_path in entries:
    if "\\" in arcname or arcname.startswith("/"):
        fail(f"Archive path must be relative POSIX forward-slash: '{arcname}'")
    expected_hashes[arcname] = sha256_file(src_path)

try:
    with zipfile.ZipFile(tmp_zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for arcname, src_path in entries:
            zf.write(src_path, arcname=arcname)
    os.replace(tmp_zip_path, zip_path)
except Exception as exc:
    if tmp_zip_path.exists():
        tmp_zip_path.unlink()
    fail(f"Failed creating zip archive: {exc}")

zip_sha256 = sha256_file(zip_path)
sha_path.write_text(f"{zip_sha256}  {zip_name}\n", encoding="utf-8")

# 6. Re-open archive and verify CRC, exact 5 entries, zero backslashes, and SHA-256 parity
with zipfile.ZipFile(zip_path, "r") as zf:
    bad_member = zf.testzip()
    if bad_member is not None:
        fail(f"Corrupt CRC in archive member: {bad_member}")

    names = zf.namelist()
    bad_paths = [n for n in names if "\\" in n or n.startswith("/")]
    if bad_paths:
        fail(f"Non-POSIX path(s) found in archive: {bad_paths}")

    expected_names = [arc for arc, _ in entries]
    if len(names) != 5 or sorted(names) != sorted(expected_names):
        fail(f"Archive entry mismatch: expected {expected_names}, got {names}")

    for arcname in names:
        archived_sha = sha256_bytes(zf.read(arcname))
        if archived_sha != expected_hashes[arcname]:
            fail(
                f"SHA-256 mismatch for '{arcname}': "
                f"zip={archived_sha}, source={expected_hashes[arcname]}"
            )

recorded_line = sha_path.read_text(encoding="utf-8").strip()
expected_line = f"{zip_sha256}  {zip_name}"
if recorded_line != expected_line:
    fail(f"SHA-256 sidecar verification failed: '{recorded_line}' != '{expected_line}'")

dll_sha256 = expected_hashes["plugins/ValheimTTT.dll"]
print(f"[package] Built & verified : {zip_path}", file=sys.stderr)
print(f"[package] SHA-256 sidecar  : {sha_path}", file=sys.stderr)
print(f"[package] Version          : {version} (4-way parity verified)", file=sys.stderr)
print(f"[package] Icon             : 256x256 PNG verified", file=sys.stderr)
print(f"[package] Entries (5)      : {names}", file=sys.stderr)
print(f"[package] Zip SHA-256      : {zip_sha256}", file=sys.stderr)
print(f"[package] DLL SHA-256      : {dll_sha256} (exact parity verified)", file=sys.stderr)
print(str(zip_path))
PYEOF
)"

if command -v unzip >/dev/null 2>&1; then
  unzip -l "$ZIP_PATH"
fi
