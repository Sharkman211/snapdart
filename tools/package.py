#!/usr/bin/env python3
"""Create the portable release ZIP from a built dist/ directory.

Usage (from anywhere):
    python tools/package.py

Reads the version from src/Program.cs, so only the single Version constant
needs to be bumped for a release.
"""
from __future__ import annotations

import hashlib
import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def main() -> int:
    program = (ROOT / "src" / "Program.cs").read_text(encoding="utf-8")
    match = re.search(r'public const string Version = "([^"]+)"', program)
    if not match:
        raise SystemExit("cannot read Version from src/Program.cs")
    version = match.group(1)

    exe = ROOT / "dist" / "SnapDart.exe"
    if not exe.exists():
        raise SystemExit("dist/SnapDart.exe is missing - run build.ps1 first")

    items = [
        ("dist/SnapDart.exe", "SnapDart/SnapDart.exe"),
        ("dist/SharpDX.dll", "SnapDart/SharpDX.dll"),
        ("dist/SharpDX.DXGI.dll", "SnapDart/SharpDX.DXGI.dll"),
        ("dist/SharpDX.Direct3D11.dll", "SnapDart/SharpDX.Direct3D11.dll"),
        ("dist/SharpDX.Mathematics.dll", "SnapDart/SharpDX.Mathematics.dll"),
        ("README.md", "SnapDart/README.md"),
        ("CHANGELOG.md", "SnapDart/CHANGELOG.md"),
        ("LICENSE", "SnapDart/LICENSE"),
        ("THIRD-PARTY-NOTICES.md", "SnapDart/THIRD-PARTY-NOTICES.md"),
        ("configs/default.json", "SnapDart/configs/default.json"),
        ("assets/icon.png", "SnapDart/assets/icon.png"),
    ]
    for doc in sorted((ROOT / "docs").glob("*.json")):
        items.append(("docs/" + doc.name, "SnapDart/docs/" + doc.name))

    missing = [src for src, _ in items if not (ROOT / src).exists()]
    if missing:
        raise SystemExit("missing required files: " + ", ".join(missing))

    out = ROOT / "dist" / ("SnapDart-v%s-win64.zip" % version)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for src, dst in items:
            z.write(ROOT / src, dst)

    with zipfile.ZipFile(out) as z:
        bad = z.testzip()
        if bad:
            raise SystemExit("zip verification failed at " + bad)

    print("packaged %s (%d entries, %d bytes)" % (out, len(items), out.stat().st_size))
    print("sha256(exe) = " + hashlib.sha256(exe.read_bytes()).hexdigest())
    print("sha256(zip) = " + hashlib.sha256(out.read_bytes()).hexdigest())
    return 0


if __name__ == "__main__":
    sys.exit(main())
