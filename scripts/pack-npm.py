#!/usr/bin/env python3
"""Pack the npm packages of gramps-web-mcp from the binary archives of a release.

    python3 scripts/pack-npm.py ARCHIVES [--version X.Y.Z] [--only RID ...]

ARCHIVES is a folder with the gramps-web-mcp-<rid>.tar.gz and .zip files that
scripts/pack-release.sh makes and every GitHub release carries, so the packages
hold the very binaries that were tested and attested. When the folder has the
release's SHA256SUMS too, the archives must match it.

Writes to dist/npm, which it empties first:

- @scormave/gramps-web-mcp-<platform>, one package per archive with the binary;
  npm installs only the one that fits the computer (os, cpu and libc in its
  package.json);
- gramps-web-mcp, the package users name: npm/launcher.js, npm/README.md and
  npm/package.json, with the version (default: the csproj <Version>) in place
  of 0.0.0. It lists the others as optional dependencies.

--only packs just the named runtimes, to try the packages on one computer; such
a set must not be published. Nothing is published here.

Needs Python 3.9 or later and npm.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROJECT = ROOT / "GrampsWeb.Mcp" / "GrampsWeb.Mcp.csproj"
SOURCE = ROOT / "npm"
OUTPUT = ROOT / "dist" / "npm"
NOTICES = ("LICENSE", "THIRD-PARTY-NOTICES.txt")
PLACEHOLDER_VERSION = "0.0.0"

# .NET runtime identifier -> the names Node.js uses in process.platform and process.arch.
PLATFORMS = {
    "osx-arm64": ("darwin", "arm64"),
    "osx-x64": ("darwin", "x64"),
    "linux-arm64": ("linux", "arm64"),
    "linux-x64": ("linux", "x64"),
    "win-x64": ("win32", "x64"),
}


class PackFailed(Exception):
    pass


def project_version() -> str:
    match = re.search(r"<Version>([^<]+)</Version>", PROJECT.read_text(encoding="utf-8"))
    if not match:
        raise PackFailed(f"no <Version> in {PROJECT}")
    return match.group(1).strip()


def archive_name(rid: str) -> str:
    return f"gramps-web-mcp-{rid}.{'zip' if rid.startswith('win-') else 'tar.gz'}"


def read_checksums(archives: Path) -> dict[str, str] | None:
    path = archives / "SHA256SUMS"
    if not path.is_file():
        return None
    lines = (line.split(maxsplit=1) for line in path.read_text(encoding="utf-8").splitlines() if line.strip())
    return {name.lstrip("*").strip(): digest for digest, name in lines}


def verify(archive: Path, checksums: dict[str, str] | None) -> None:
    if not archive.is_file():
        raise PackFailed(f"{archive} does not exist")
    if checksums is None:
        return
    with archive.open("rb") as file:
        digest = hashlib.sha256()
        while chunk := file.read(1 << 20):
            digest.update(chunk)
    if checksums.get(archive.name) != digest.hexdigest():
        raise PackFailed(f"{archive.name} does not match SHA256SUMS")


def read_archive(archive: Path, names: tuple[str, ...]) -> dict[str, bytes]:
    """The archive's files, which must be exactly the named ones, all at its root."""
    if archive.suffix == ".zip":
        with zipfile.ZipFile(archive) as zipped:
            files = {info.filename: zipped.read(info) for info in zipped.infolist() if not info.is_dir()}
    else:
        with tarfile.open(archive) as tar:
            files = {member.name: tar.extractfile(member).read() for member in tar if member.isfile()}
    if sorted(files) != sorted(names):
        raise PackFailed(f"{archive.name} holds {sorted(files)}, expected {sorted(names)}")
    return files


def write_json(path: Path, value: dict) -> None:
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def pack(folder: Path) -> str:
    # npm is npm.cmd on Windows, which subprocess finds only by its full path.
    npm = shutil.which("npm")
    if npm is None:
        raise PackFailed("npm is not on PATH")
    result = subprocess.run([npm, "pack", str(folder), "--json", "--ignore-scripts", "--pack-destination", str(OUTPUT)],
                            capture_output=True, text=True, encoding="utf-8")
    if result.returncode != 0:
        raise PackFailed(f"npm pack {folder.name} failed:\n{result.stderr.strip()}")
    packages = json.loads(result.stdout)
    # npm 12 answers with an object by package name instead of a list.
    package = (list(packages.values()) if isinstance(packages, dict) else packages)[0]
    print(f"{package['filename']}  {package['size'] / 1e6:.1f} MB, {package['unpackedSize'] / 1e6:.1f} MB unpacked",
          flush=True)
    return package["filename"]


def pack_platform(rid: str, archives: Path, checksums: dict[str, str] | None, main: dict, version: str) -> str:
    system, cpu = PLATFORMS[rid]
    name = f"@scormave/gramps-web-mcp-{system}-{cpu}"
    binary = "GrampsWeb.Mcp.exe" if system == "win32" else "GrampsWeb.Mcp"
    archive = archives / archive_name(rid)
    verify(archive, checksums)

    folder = OUTPUT / "packages" / f"{system}-{cpu}"
    folder.mkdir(parents=True)
    for file, content in read_archive(archive, (binary, *NOTICES)).items():
        (folder / file).write_bytes(content)
    (folder / binary).chmod(0o755)
    package = {
        "name": name,
        "version": version,
        "description": f"The {system}-{cpu} binary of gramps-web-mcp",
        "homepage": main["homepage"],
        "bugs": main["bugs"],
        "repository": main["repository"],
        "license": main["license"],
        "files": [binary, "THIRD-PARTY-NOTICES.txt"],
        # Yarn starts the binary from a real folder, not from its zip cache.
        "preferUnplugged": True,
        "os": [system],
        "cpu": [cpu],
    }
    if system == "linux":
        package["libc"] = ["glibc"]
    write_json(folder / "package.json", package)
    (folder / "README.md").write_text(
        f"# {name}\n\nThe {system}-{cpu} binary of [gramps-web-mcp](https://www.npmjs.com/package/gramps-web-mcp), "
        "an MCP server for\nGramps Web. Install that package; it brings this one along.\n", encoding="utf-8")
    return pack(folder)


def pack_main(main: dict, version: str) -> str:
    folder = OUTPUT / "packages" / "gramps-web-mcp"
    folder.mkdir(parents=True)
    package = {**main, "version": version,
               "optionalDependencies": dict.fromkeys(main["optionalDependencies"], version)}
    write_json(folder / "package.json", package)
    for file in ("launcher.js", "README.md"):
        shutil.copyfile(SOURCE / file, folder / file)
    for file in NOTICES:
        shutil.copyfile(ROOT / file, folder / file)
    return pack(folder)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("archives", type=Path, help="the folder with the release's binary archives")
    parser.add_argument("--version", help="the version of the packages (default: the csproj <Version>)")
    parser.add_argument("--only", nargs="+", choices=PLATFORMS, metavar="RID", help="pack only these runtimes")
    args = parser.parse_args()

    try:
        version = args.version or project_version()
        main_package = json.loads((SOURCE / "package.json").read_text(encoding="utf-8"))
        expected = {f"@scormave/gramps-web-mcp-{system}-{cpu}": PLACEHOLDER_VERSION
                    for system, cpu in PLATFORMS.values()}
        if main_package["optionalDependencies"] != expected or main_package["version"] != PLACEHOLDER_VERSION:
            raise PackFailed(f"npm/package.json must have version {PLACEHOLDER_VERSION} and these optional "
                             f"dependencies: {json.dumps(expected, indent=2)}")
        shutil.rmtree(OUTPUT, ignore_errors=True)
        OUTPUT.mkdir(parents=True)
        checksums = read_checksums(args.archives)
        # npm compresses each package in its own process.
        with ThreadPoolExecutor(max_workers=3) as pool:
            list(pool.map(lambda rid: pack_platform(rid, args.archives, checksums, main_package, version),
                          args.only or PLATFORMS))
        pack_main(main_package, version)
    except (PackFailed, OSError, KeyError, ValueError, tarfile.TarError, zipfile.BadZipFile) as ex:
        print(f"error: {ex if isinstance(ex, PackFailed) else f'{type(ex).__name__}: {ex}'}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
