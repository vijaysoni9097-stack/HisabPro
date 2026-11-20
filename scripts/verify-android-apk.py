#!/usr/bin/env python3
"""Check packaged native libraries for Android 16 KB page compatibility."""

import argparse
import json
import struct
import zipfile
from pathlib import Path


def load_alignments(data):
    if data[:4] != b"\x7fELF" or data[5] != 1:
        raise ValueError("Expected a little-endian ELF native library")
    if data[4] == 2:
        offset = struct.unpack_from("<Q", data, 32)[0]
        entry_size, count = struct.unpack_from("<HH", data, 54)
        alignment_offset, alignment_format = 48, "<Q"
    elif data[4] == 1:
        offset = struct.unpack_from("<I", data, 28)[0]
        entry_size, count = struct.unpack_from("<HH", data, 42)
        alignment_offset, alignment_format = 28, "<I"
    else:
        raise ValueError("Unsupported ELF class")
    return [
        struct.unpack_from(alignment_format, data, start + alignment_offset)[0]
        for start in (offset + index * entry_size for index in range(count))
        if struct.unpack_from("<I", data, start)[0] == 1  # PT_LOAD
    ]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    libraries = []
    with zipfile.ZipFile(args.apk) as apk:
        if apk.testzip() is not None:
            raise ValueError("The APK contains a corrupt entry")
        if "AndroidManifest.xml" not in apk.namelist():
            raise ValueError("Android manifest is missing")
        for name in sorted(apk.namelist()):
            if name.startswith("lib/") and name.endswith(".so"):
                alignments = load_alignments(apk.read(name))
                libraries.append({
                    "path": name,
                    "load_segment_alignments": alignments,
                    "supports_16kb_pages": bool(alignments) and min(alignments) >= 16384,
                })
    if not libraries:
        raise ValueError("The APK contains no native libraries")
    report = {"apk": str(args.apk), "native_libraries": libraries}
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(json.dumps(report, indent=2) + "\n")
    failed = [item["path"] for item in libraries if not item["supports_16kb_pages"]]
    if failed:
        raise ValueError("Native libraries lack 16 KB alignment: " + ", ".join(failed))
    print(f"APK integrity and 16 KB ELF alignment passed for {len(libraries)} native libraries.")


if __name__ == "__main__":
    main()
