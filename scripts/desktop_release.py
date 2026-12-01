#!/usr/bin/env python3
"""Verify paired desktop packages, install a complete pair, and clean generated files."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import sys
import tempfile
from datetime import datetime, timezone
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
PLATFORMS = {"windows": "win-x64", "macos": "osx-arm64"}
NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,140}\Z")


def sha256(file):
    h = hashlib.sha256()
    with Path(file).open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def version(root=ROOT):
    value = ET.parse(root / "src/HisabPro.Desktop/HisabPro.Desktop.csproj").findtext(".//Version")
    if not value or not re.fullmatch(r"\d+\.\d+\.\d+(?:\.\d+)?", value):
        raise ValueError("The desktop project needs a numeric release version.")
    return value


def source(root=ROOT):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()
    # Documentation is also a build input because the model licence is embedded.
    dirty = subprocess.check_output(["git", "status", "--porcelain", "--untracked-files=all"], cwd=root, text=True)
    return commit, bool(dirty.strip())


def atomic_directory(staged, destination):
    """Leave the previous package intact if promotion fails."""
    staged, destination = Path(staged), Path(destination)
    destination.parent.mkdir(parents=True, exist_ok=True)
    backup = destination.with_name(destination.name + ".previous")
    if backup.exists():
        raise ValueError(f"Previous interrupted promotion needs review: {backup}")
    if destination.exists():
        destination.rename(backup)
    try:
        staged.rename(destination)
    except BaseException:
        if backup.exists():
            backup.rename(destination)
        raise
    if backup.exists():
        shutil.rmtree(backup)


def record(platform, runtime, file, directory, root=ROOT):
    file, directory = Path(file), Path(directory)
    if platform not in PLATFORMS or (runtime != PLATFORMS[platform] and not (platform == "macos" and runtime == "osx-x64")):
        raise ValueError("Release packages must be Windows x64 or Mac arm64.")
    commit, dirty = source(root)
    item = {"platform": platform, "runtime": runtime, "version": version(root), "sourceCommit": commit,
            "sourceDirty": dirty, "file": file.name, "sha256": sha256(file), "bytes": file.stat().st_size}
    check_package(item, file.parent)
    directory.mkdir(parents=True, exist_ok=True)
    (directory / "platform-manifest.json").write_text(json.dumps(item, indent=2) + "\n")
    (directory / "build-info.json").write_text(json.dumps({**item, "configuration": "Release", "selfContained": True,
        "builtAtUtc": datetime.now(timezone.utc).isoformat(), "publisherVerified": False}, indent=2) + "\n")
    return item


def check_package(item, directory):
    name = item.get("file", "")
    if not NAME.fullmatch(name):
        raise ValueError("Package filename must be a plain basename.")
    if item.get("runtime") != PLATFORMS.get(item.get("platform")) and not (item.get("platform") == "macos" and item.get("runtime") == "osx-x64"):
        raise ValueError("Unsupported platform/runtime combination.")
    file = Path(directory) / name
    if file.is_symlink() or not file.is_file() or file.stat().st_size != item.get("bytes") or sha256(file) != item.get("sha256"):
        raise ValueError(f"Package is missing or its size/checksum differs: {name}")
    with file.open("rb") as stream:
        magic = stream.read(4)
    if item["platform"] == "windows":
        if file.suffix.lower() != ".exe" or magic[:2] != b"MZ":
            raise ValueError("Windows release requires a real executable installer.")
    else:
        if file.suffix.lower() != ".zip" or magic[:2] != b"PK":
            raise ValueError("Mac release requires the packaged .app ZIP.")
        with zipfile.ZipFile(file) as archive:
            names = set(archive.namelist())
            required = {"HisabPro.app/Contents/Info.plist", "HisabPro.app/Contents/MacOS/HisabPro.Desktop",
                        "HisabPro.app/Contents/MacOS/HisabPro.UI.dll", "HisabPro.app/Contents/MacOS/libonnxruntime.dylib"}
            if not required.issubset(names):
                raise ValueError("The Mac ZIP does not contain the complete desktop app and AI runtime.")
            for name in names:
                p = PurePosixPath(name)
                if p.is_absolute() or ".." in p.parts or not p.parts or p.parts[0] not in ("HisabPro.app", "__MACOSX"):
                    raise ValueError("Unexpected path inside the Mac app ZIP.")
    return file


def verify(directory, expected_commit=None):
    directory = Path(directory)
    manifest = json.loads((directory / "release-manifest.json").read_text())
    packages = manifest.get("packages", [])
    if len(packages) != 2 or {p.get("platform") for p in packages} != set(PLATFORMS):
        raise ValueError("A release must contain exactly one Windows and one Mac package.")
    for item in packages:
        if item.get("sourceDirty") or not re.fullmatch(r"[0-9a-f]{40}", item.get("sourceCommit", "")):
            raise ValueError("Release source must be a clean Git commit.")
        if item["sourceCommit"] != manifest.get("sourceCommit") or item.get("version") != manifest.get("version"):
            raise ValueError("Both platforms must have the same source commit and app version.")
        check_package(item, directory)
    if expected_commit and manifest["sourceCommit"] != expected_commit:
        raise ValueError("Downloaded packages do not match the requested source commit.")
    return manifest


def combine(inputs, output, expected_commit=None):
    inputs, output = Path(inputs), Path(output)
    manifests = list(inputs.rglob("platform-manifest.json"))
    if len(manifests) != 2:
        raise ValueError("Wait for both native builds; exactly two platform manifests are required.")
    output.parent.mkdir(parents=True, exist_ok=True)
    staged = Path(tempfile.mkdtemp(prefix="pair-", dir=output.parent))
    try:
        items = []
        for file in manifests:
            item = json.loads(file.read_text())
            source_file = check_package(item, file.parent)
            shutil.copyfile(source_file, staged / item["file"])
            items.append(item)
        manifest = {"schemaVersion": 1, "product": "hisabpro", "version": items[0]["version"],
                    "sourceCommit": items[0]["sourceCommit"], "packages": sorted(items, key=lambda p: p["platform"])}
        (staged / "release-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
        (staged / "SHA256SUMS").write_text("".join(f'{p["sha256"]}  {p["file"]}\n' for p in manifest["packages"]))
        verify(staged, expected_commit)
        atomic_directory(staged, output)
    finally:
        if staged.exists(): shutil.rmtree(staged)


def install(archive_file, expected_commit, root=ROOT):
    releases = root / "artifacts/releases"
    releases.mkdir(parents=True, exist_ok=True)
    staged = Path(tempfile.mkdtemp(prefix=".incoming-", dir=releases))
    try:
        with zipfile.ZipFile(archive_file) as archive:
            if len(archive.infolist()) > 8 or sum(i.file_size for i in archive.infolist()) > 1_000_000_000:
                raise ValueError("Unexpected release artifact size or file count.")
            for item in archive.infolist():
                if not NAME.fullmatch(item.filename) or (item.external_attr >> 16) & 0o170000 == 0o120000:
                    raise ValueError("Release artifact contains an unsafe entry.")
            archive.extractall(staged)
        manifest = verify(staged, expected_commit)
        if sys.platform == "darwin":
            mac = next(p for p in manifest["packages"] if p["platform"] == "macos")
            subprocess.run(["ditto", "-x", "-k", str(staged / mac["file"]), str(staged)], check=True)
            subprocess.run(["codesign", "--verify", "--deep", "--strict", str(staged / "HisabPro.app")], check=True)
        atomic_directory(staged, releases / "latest")
    finally:
        if staged.exists(): shutil.rmtree(staged)


def cleanup(root=ROOT, apply=False):
    verify(root / "artifacts/releases/latest") # Never discard a working build until its replacement pair exists.
    candidates = [root / "artifacts" / name for name in ("macos", "windows", "app-archives", "ui-preview", "local-smoke")]
    releases = root / "artifacts/releases"
    candidates += [p for p in releases.iterdir() if p.is_dir() and p.name != "latest" and not p.name.startswith(".")]
    for name in ("src", "tests", "tools"):
        for project in (root / name).rglob("*.csproj"):
            if any(part in ("bin", "obj") for part in project.relative_to(root).parts): continue
            candidates += [project.parent / "bin", project.parent / "obj"]
    running = []
    if sys.platform == "win32":
        result = subprocess.run(["powershell", "-NoProfile", "-Command", "Get-Process | ForEach-Object { try { $_.Path } catch {} }"], capture_output=True, text=True)
        if result.returncode: raise ValueError("Cannot check running apps; cleanup was left unapplied.")
        running = [line.strip() for line in result.stdout.splitlines()]
    else:
        result = subprocess.run(["ps", "-axo", "comm="], capture_output=True, text=True)
        if result.returncode: raise ValueError("Cannot check running apps; cleanup was left unapplied.")
        running = [line.strip() for line in result.stdout.splitlines()]
    protected = {".db", ".sqlite", ".sqlite3", ".pem", ".key", ".pfx", ".p12", ".keystore"}
    removed, skipped, total = [], [], 0
    for directory in sorted(set(candidates)):
        if not directory.exists(): continue
        if directory.is_symlink() or root.resolve() not in directory.resolve().parents:
            skipped.append(str(directory)); continue
        if any(command.casefold().startswith((str(directory) + os.sep).casefold()) for command in running):
            skipped.append(str(directory) + " (running app)"); continue
        files = list(directory.rglob("*"))
        if any(p.is_symlink() or p.suffix.lower() in protected or re.search(r"(private[-_]?key|activation[-_]?ledger|credentials|secrets)\.(json|txt)$", p.name, re.I) for p in files):
            skipped.append(str(directory) + " (protected data)"); continue
        total += sum(p.stat().st_size for p in files if p.is_file())
        removed.append(str(directory.relative_to(root)))
        if apply: shutil.rmtree(directory)
    return {"applied": apply, "generatedDirectories": removed, "skipped": skipped, "bytes": total}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("version")
    p = sub.add_parser("record"); p.add_argument("--platform", required=True); p.add_argument("--runtime", required=True); p.add_argument("--file", required=True); p.add_argument("--directory", required=True)
    p = sub.add_parser("promote"); p.add_argument("--staged", required=True); p.add_argument("--destination", required=True)
    p = sub.add_parser("combine"); p.add_argument("--inputs", required=True); p.add_argument("--output", required=True); p.add_argument("--commit")
    p = sub.add_parser("verify"); p.add_argument("directory"); p.add_argument("--commit")
    p = sub.add_parser("install"); p.add_argument("archive"); p.add_argument("--commit", required=True)
    p = sub.add_parser("clean"); p.add_argument("--apply", action="store_true")
    args = parser.parse_args()
    if args.command == "version": print(version())
    elif args.command == "record": print(json.dumps(record(args.platform, args.runtime, args.file, args.directory)))
    elif args.command == "promote":
        staged, destination = Path(args.staged).resolve(), Path(args.destination).resolve()
        if (ROOT / "artifacts/.staging").resolve() not in staged.parents or destination not in [(ROOT / "artifacts/macos").resolve(), (ROOT / "artifacts/windows/universal").resolve()]:
            raise ValueError("Only fresh platform staging directories may be promoted.")
        atomic_directory(staged, destination)
    elif args.command == "combine": combine(args.inputs, args.output, args.commit)
    elif args.command == "verify": print(json.dumps(verify(args.directory, args.commit)))
    elif args.command == "install": install(args.archive, args.commit)
    elif args.command == "clean": print(json.dumps(cleanup(apply=args.apply), indent=2))


if __name__ == "__main__":
    try: main()
    except (ValueError, OSError, subprocess.CalledProcessError, zipfile.BadZipFile) as error:
        sys.exit(str(error))
