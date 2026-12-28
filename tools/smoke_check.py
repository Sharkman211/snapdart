#!/usr/bin/env python3
"""Post-build smoke check used locally and by GitHub Actions (no display required)."""
from __future__ import annotations

import py_compile
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def main() -> int:
    exe = ROOT / "dist" / "SnapDart.exe"
    if not exe.exists():
        raise SystemExit("dist/SnapDart.exe not found - run build.ps1 first")
    r = subprocess.run([str(exe), "--version"], stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=30)
    out = r.stdout.decode("utf-8", "replace").strip()
    err = r.stderr.decode("utf-8", "replace").strip()
    print(out)
    if err:
        print(err, file=sys.stderr)
    if r.returncode != 0 or "SnapDart" not in out:
        raise SystemExit("--version smoke test failed: rc=%r out=%r" % (r.returncode, out))
    py_compile.compile(str(ROOT / "tests" / "test_snapdart.py"), doraise=True)
    print("smoke check OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
