#!/usr/bin/env python3
"""Build a pre-bundled UPM/VCC Unity package zip containing Editor-only LoreVcs
native binaries for Windows (lorelib.dll), Linux (liblorelib.so), and macOS ARM64 (liblorelib.dylib).
"""
from __future__ import annotations

import argparse
import hashlib
import json
import pathlib
import subprocess
import sys
import urllib.error
import urllib.request
import zipfile

PLATFORM_MAP = {
    "win-x64": ("Plugins/x86_64", "Windows", "x86_64", "lorelib.dll"),
    "linux-x64": ("Plugins/Linux/x86_64", "Linux", "x86_64", "liblorelib.so"),
    "osx-arm64": ("Plugins/macOS/arm64", "OSX", "ARM64", "liblorelib.dylib"),
}

INCLUDE_DIRS = ("Runtime", "Editor", "Tests/EditMode")
INCLUDE_FILES = (
    "package.json",
    "package.json.meta",
    "README.md",
    "README.md.meta",
    "tools/lore-version.json",
    "tools/lore-version.json.meta",
    "tools/mcp-tools.json",
    "tools/mcp-tools.json.meta",
)


def deterministic_guid(seed: str) -> str:
    return hashlib.md5(seed.encode("utf-8")).hexdigest().lower()


def folder_meta(seed: str) -> bytes:
    guid = deterministic_guid(seed)
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "folderAsset: yes\n"
        "DefaultImporter:\n"
        "  externalObjects: {}\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    ).encode("utf-8")


def plugin_meta(seed: str, editor_os: str, editor_cpu: str) -> bytes:
    guid = deterministic_guid(seed)
    return (
        "fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        "PluginImporter:\n"
        "  externalObjects: {}\n"
        "  serializedVersion: 2\n"
        "  iconMap: {}\n"
        "  executionOrder: {}\n"
        "  defineConstraints: []\n"
        "  isPreloaded: 0\n"
        "  isOverridable: 0\n"
        "  isExplicitlyReferenced: 0\n"
        "  validateReferences: 1\n"
        "  platformData:\n"
        "  - first:\n"
        "      Any: \n"
        "    second:\n"
        "      enabled: 0\n"
        "      settings: {}\n"
        "  - first:\n"
        "      Editor: Editor\n"
        "    second:\n"
        "      enabled: 1\n"
        "      settings:\n"
        f"        CPU: {editor_cpu}\n"
        "        DefaultValueInitialized: true\n"
        f"        OS: {editor_os}\n"
        "  - first:\n"
        "      Standalone: Linux64\n"
        "    second:\n"
        "      enabled: 0\n"
        "      settings:\n"
        "        CPU: x86_64\n"
        "  - first:\n"
        "      Standalone: OSXUniversal\n"
        "    second:\n"
        "      enabled: 0\n"
        "      settings:\n"
        "        CPU: AnyCPU\n"
        "  - first:\n"
        "      Standalone: Win64\n"
        "    second:\n"
        "      enabled: 0\n"
        "      settings:\n"
        "        CPU: x86_64\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    ).encode("utf-8")


def download_nupkg(base_url: str, rid: str, version: str, cache_dir: pathlib.Path) -> pathlib.Path:
    pkg_id = f"lorevcs.runtime.{rid.lower()}"
    ver = version.lower()
    out_path = cache_dir / f"{pkg_id}.{ver}.zip"
    if out_path.exists() and out_path.stat().st_size > 0:
        print(f"Using cached {out_path.name} ({out_path.stat().st_size:,} B)")
        return out_path

    url = f"{base_url.rstrip('/')}/{pkg_id}/{ver}/{pkg_id}.{ver}.nupkg"
    part_path = cache_dir / f"{pkg_id}.{ver}.zip.part"
    cache_dir.mkdir(parents=True, exist_ok=True)
    print(f"Downloading {url}...")
    try:
        req = urllib.request.Request(url, headers={"User-Agent": "com.lore.unity-bundle-builder"})
        with urllib.request.urlopen(req, timeout=120) as resp, part_path.open("wb") as fh:
            while True:
                chunk = resp.read(65536)
                if not chunk:
                    break
                fh.write(chunk)
    except urllib.error.URLError as exc:
        print(f"urllib failed ({exc}); falling back to curl...", file=sys.stderr)
        subprocess.run(["curl", "-fsSL", url, "-o", str(part_path)], check=True)

    part_path.replace(out_path)
    return out_path


def add_dir_with_metas(zf: zipfile.ZipFile, added: set[str], rel_dir: str) -> None:
    parts = [p for p in rel_dir.replace("\\", "/").split("/") if p]
    current = ""
    for part in parts:
        current = f"{current}/{part}" if current else part
        meta_path = f"{current}.meta"
        if meta_path not in added:
            zf.writestr(meta_path, folder_meta(f"com.lore.unity:dir:{current}"))
            added.add(meta_path)


def main() -> int:
    repo_root = pathlib.Path(__file__).resolve().parent.parent
    pkg_json = json.loads((repo_root / "package.json").read_text(encoding="utf-8"))
    ver_cfg = json.loads((repo_root / "tools" / "lore-version.json").read_text(encoding="utf-8"))

    pkg_version = pkg_json["version"]
    lore_version = ver_cfg["loreVcsVersion"]
    base_url = ver_cfg["nugetBaseUrl"]
    rids = ver_cfg.get("rids", list(PLATFORM_MAP.keys()))

    parser = argparse.ArgumentParser(description="Build pre-bundled com.lore.unity UPM/VCC zip.")
    parser.add_argument(
        "--output",
        default=str(repo_root / "dist" / f"com.lore.unity-{pkg_version}.zip"),
        help="Destination zip path.",
    )
    args = parser.parse_args()

    out_zip = pathlib.Path(args.output)
    out_zip.parent.mkdir(parents=True, exist_ok=True)
    cache_dir = repo_root / "tools" / ".cache"

    nupkgs: dict[str, pathlib.Path] = {}
    for rid in rids:
        if rid not in PLATFORM_MAP:
            continue
        nupkgs[rid] = download_nupkg(base_url, rid, lore_version, cache_dir)

    added: set[str] = set()
    file_count = 0

    with zipfile.ZipFile(out_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for rel in INCLUDE_FILES:
            fp = repo_root / rel
            if fp.is_file() and rel not in added:
                parent = str(pathlib.PurePosixPath(rel).parent)
                if parent not in (".", ""):
                    add_dir_with_metas(zf, added, parent)
                zf.write(fp, rel)
                added.add(rel)
                file_count += 1

        for rel_dir in INCLUDE_DIRS:
            root_dir = repo_root / rel_dir
            if not root_dir.is_dir():
                continue
            add_dir_with_metas(zf, added, rel_dir)
            for fp in sorted(root_dir.rglob("*")):
                if fp.is_dir():
                    rel_sub = fp.relative_to(repo_root).as_posix()
                    add_dir_with_metas(zf, added, rel_sub)
                elif fp.is_file():
                    rel_file = fp.relative_to(repo_root).as_posix()
                    if rel_file not in added:
                        zf.write(fp, rel_file)
                        added.add(rel_file)
                        file_count += 1

        for rid, nupkg_path in nupkgs.items():
            plugin_dir, editor_os, editor_cpu, expected_bin = PLATFORM_MAP[rid]
            prefix = f"runtimes/{rid}/native/"
            add_dir_with_metas(zf, added, plugin_dir)
            found_bin = False

            with zipfile.ZipFile(nupkg_path, "r") as nzf:
                for info in nzf.infolist():
                    norm = info.filename.replace("\\", "/")
                    if not norm.lower().startswith(prefix.lower()):
                        continue
                    rel_under = norm[len(prefix):]
                    if not rel_under or rel_under.endswith("/") or "/" in rel_under or ".." in rel_under:
                        continue
                    dest_rel = f"{plugin_dir}/{rel_under}"
                    data = nzf.read(info)
                    zf.writestr(dest_rel, data)
                    added.add(dest_rel)
                    file_count += 1

                    meta_rel = f"{dest_rel}.meta"
                    zf.writestr(meta_rel, plugin_meta(f"com.lore.unity:{rid}:{rel_under}", editor_os, editor_cpu))
                    added.add(meta_rel)
                    file_count += 1

                    if rel_under == expected_bin and len(data) > 0:
                        found_bin = True

            if not found_bin:
                raise RuntimeError(f"Missing expected binary {prefix}{expected_bin} in {nupkg_path.name}")

    sha256 = hashlib.sha256()
    with out_zip.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1024 * 1024), b""):
            sha256.update(chunk)

    size_mb = out_zip.stat().st_size / (1024 * 1024)
    print(f"Built {out_zip} ({file_count} files, {size_mb:.2f} MB, SHA-256: {sha256.hexdigest()})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
