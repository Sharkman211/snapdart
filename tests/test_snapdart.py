#!/usr/bin/env python3
"""SnapDart integration tests (Windows).

Run from the project root:
    python tests/test_snapdart.py -v

Requires Python 3.9+, the already-built dist/SnapDart.exe, and Pillow for image checks.
The tests create a live 2560x1600 screenshot in a temporary folder, exercise the real global hotkey window,
and verify the toast/foreground rules. Close other SnapDart instances before running.
"""
from __future__ import annotations

import ctypes
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
from ctypes import wintypes
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXE = ROOT / "dist" / "SnapDart.exe"
WINDOW_TITLE = "SnapDart.MessageWindow.v1"
TOAST_TITLE = "SnapDart Toast"
WM_HOTKEY = 0x0312
HOTKEY_ID = 0x5344
VK_F8 = 0x77
VK_S = 0x53
MOD_ALT = 0x0001
MOD_CONTROL = 0x0002
MOD_SHIFT = 0x0004

user32 = ctypes.WinDLL("user32", use_last_error=True)
user32.FindWindowW.restype = ctypes.c_void_p
user32.FindWindowW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR]
user32.PostMessageW.restype = wintypes.BOOL
user32.PostMessageW.argtypes = [ctypes.c_void_p, wintypes.UINT, ctypes.c_size_t, ctypes.c_ssize_t]
user32.IsWindowVisible.restype = wintypes.BOOL
user32.IsWindowVisible.argtypes = [ctypes.c_void_p]
user32.GetForegroundWindow.restype = ctypes.c_void_p
user32.RegisterHotKey.restype = wintypes.BOOL
user32.RegisterHotKey.argtypes = [ctypes.c_void_p, ctypes.c_int, wintypes.UINT, wintypes.UINT]
user32.UnregisterHotKey.restype = wintypes.BOOL
user32.UnregisterHotKey.argtypes = [ctypes.c_void_p, ctypes.c_int]
kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)

try:
    from PIL import Image, ImageStat
except Exception:  # pragma: no cover - Pillow is a test-only convenience
    Image = None
    ImageStat = None


def _enable_dpi_awareness():
    try:
        user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
    except Exception:
        pass


def wait_until(fn, timeout=5.0, interval=0.02):
    end = time.monotonic() + timeout
    last = None
    while time.monotonic() < end:
        last = fn()
        if last:
            return last
        time.sleep(interval)
    return last


def read_jsonl(path):
    if not Path(path).exists():
        return []
    rows = []
    for line in Path(path).read_text(encoding="utf-8").splitlines():
        try:
            rows.append(json.loads(line))
        except ValueError:
            pass
    return rows


def write_config(path, save_dir, log_file, **overrides):
    cfg = {
        "hotkey": "F8",
        "hotkey_alt": "Ctrl+Alt+S",
        "save_dir": str(save_dir),
        "format": "jpeg",
        "backend": "auto",
        "jpeg_quality": 92,
        "clipboard": False,
        "toast": True,
        "toast_ms": 250,
        "sound": False,
        "startup_balloon": False,
        "elevate_if_restricted": False,
        "log_file": str(log_file),
        "max_pending": 12,
    }
    cfg.update(overrides)
    Path(path).write_text(json.dumps(cfg, ensure_ascii=False, indent=2), encoding="utf-8")
    return cfg


class SnapDartTestCase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if sys.platform != "win32":
            raise unittest.SkipTest("SnapDart is a Windows application.")
        if not EXE.exists():
            raise unittest.SkipTest("dist/SnapDart.exe not found; run build.ps1 first.")
        _enable_dpi_awareness()

    def setUp(self):
        base = os.environ.get("SNAPDART_TEST_DIR") or tempfile.gettempdir()
        # os.makedirs (not mkdtemp) keeps inherited Windows permissions intact in restricted sandboxes.
        self.tmp = Path(base) / ("snapdart-test-%d-%d" % (os.getpid(), time.time_ns()))
        self.tmp.mkdir(parents=True, exist_ok=False)
        self._procs = []
        self.addCleanup(self._cleanup)

    def _cleanup(self):
        for p in self._procs:
            try:
                if p.poll() is None:
                    p.kill()
                    p.wait(timeout=5)
                if getattr(p, "stderr", None) is not None:
                    p.stderr.close()
            except Exception:
                pass
        shutil.rmtree(self.tmp, ignore_errors=True)

    def run_cli(self, *args, timeout=90):
        p = subprocess.run(
            [str(EXE), *args],
            cwd=str(ROOT),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=timeout,
        )
        p.out = p.stdout.decode("utf-8", "replace")
        p.err = p.stderr.decode("utf-8", "replace")
        return p

    def start_tray(self, cfg_path, env=None):
        p = subprocess.Popen(
            [str(EXE), "--config", str(cfg_path)],
            cwd=str(ROOT),
            stdout=subprocess.DEVNULL,
            stderr=subprocess.PIPE,
            env=env,
        )
        self._procs.append(p)
        hwnd = wait_until(lambda: user32.FindWindowW(None, WINDOW_TITLE) or 0, timeout=6.0, interval=0.05)
        self.assertTrue(hwnd, "SnapDart tray message window did not appear; exit=%r stderr=%r" % (p.poll(), p.stderr.read().decode("utf-8", "replace")[:500] if p.poll() is not None else ""))
        return p, hwnd

    def assert_image_ok(self, path, width, height, expected_format):
        path = Path(path)
        self.assertTrue(path.exists(), "screenshot was not written: %s" % path)
        self.assertGreater(path.stat().st_size, 10000)
        if expected_format == "png":
            self.assertEqual(path.read_bytes()[:8], b"\x89PNG\r\n\x1a\n")
        else:
            self.assertEqual(path.read_bytes()[:2], b"\xff\xd8")
        if Image is not None:
            with Image.open(path) as im:
                im.load()
                self.assertEqual(im.size, (width, height))
                self.assertEqual(im.format, "PNG" if expected_format == "png" else "JPEG")
                gray = im.convert("L")
                stat = ImageStat.Stat(gray)
                self.assertGreater(stat.stddev[0], 1.0, "screenshot looks blank")


class TestCli(SnapDartTestCase):
    def test_help_and_version(self):
        p = self.run_cli("--help")
        self.assertEqual(p.returncode, 0, p.err)
        self.assertIn("SnapDart 瞬截", p.out)
        self.assertIn("--once", p.out)
        p = self.run_cli("--version")
        self.assertEqual(p.returncode, 0, p.err)
        self.assertIn("0.1.3", p.out)

    def test_once_auto_writes_report_log_and_image(self):
        cfg_path = self.tmp / "config.json"
        shots = self.tmp / "shots"
        log = self.tmp / "capture.jsonl"
        report = self.tmp / "once.json"
        write_config(cfg_path, shots, log)
        p = self.run_cli("--once", "--config", str(cfg_path), "--report", str(report))
        self.assertEqual(p.returncode, 0, p.out + p.err)
        self.assertIn("OK ", p.out)
        data = json.loads(report.read_text(encoding="utf-8"))
        self.assertTrue(data["ok"])
        self.assertEqual(data["format"], "jpeg")
        self.assertIn(data["backend"], ("DXGI Desktop Duplication", "GDI BitBlt"))
        self.assertGreaterEqual(data["width"], 640)
        self.assertGreaterEqual(data["height"], 480)
        self.assertGreater(data["capture_ms"], 0)
        self.assertGreater(data["total_ms"], 0)
        self.assertEqual(Path(data["path"]).name, data["file"])
        self.assert_image_ok(data["path"], data["width"], data["height"], "jpeg")
        rows = [r for r in read_jsonl(log) if r.get("ok")]
        self.assertTrue(rows)
        self.assertEqual(rows[-1]["path"], data["path"])
        self.assertIn("capture_ms", rows[-1])
        self.assertIn("total_ms", rows[-1])

    def test_once_gdi_png(self):
        cfg_path = self.tmp / "config.json"
        shots = self.tmp / "shots"
        log = self.tmp / "capture.jsonl"
        report = self.tmp / "once-gdi.json"
        write_config(cfg_path, shots, log, backend="gdi", format="png")
        p = self.run_cli("--once", "--config", str(cfg_path), "--report", str(report))
        self.assertEqual(p.returncode, 0, p.out + p.err)
        data = json.loads(report.read_text(encoding="utf-8"))
        self.assertEqual(data["backend"], "GDI BitBlt")
        self.assertEqual(data["format"], "png")
        self.assertTrue(data["path"].endswith(".png"))
        self.assert_image_ok(data["path"], data["width"], data["height"], "png")

    def test_benchmark_reports_statistics(self):
        cfg_path = self.tmp / "config.json"
        report = self.tmp / "bench.json"
        write_config(cfg_path, self.tmp / "shots", self.tmp / "bench.jsonl", startup_balloon=False)
        p = self.run_cli("--benchmark", "5", "--config", str(cfg_path), "--format", "jpeg", "--report", str(report))
        self.assertEqual(p.returncode, 0, p.out + p.err)
        self.assertIn("SnapDart benchmark", p.out)
        data = json.loads(report.read_text(encoding="utf-8"))
        self.assertEqual(data["iterations"], 5)
        self.assertTrue(data["warmup_excluded"])
        self.assertIn(data["backend"], ("DXGI Desktop Duplication", "GDI BitBlt"))
        self.assertGreater(data["width"], 0)
        for key in ("capture_ms", "encode_ms", "capture_plus_encode_ms"):
            stats = data[key]
            self.assertGreater(stats["p50"], 0, key)
            self.assertLess(stats["p50"], 2000, key)
        self.assertGreater(data["output_bytes_mean"], 1000)

    def test_portable_mode_creates_adjacent_config_and_capture(self):
        portable = self.tmp / "portable"
        portable.mkdir()
        for f in [ROOT / "dist" / "SnapDart.exe"] + sorted((ROOT / "dist").glob("SharpDX*.dll")):
            shutil.copy2(f, portable / f.name)
        report = self.tmp / "portable-report.json"
        p = subprocess.run(
            [str(portable / "SnapDart.exe"), "--portable", "--once", "--report", str(report)],
            cwd=str(portable), stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=90,
        )
        out = p.stdout.decode("utf-8", "replace")
        err = p.stderr.decode("utf-8", "replace")
        self.assertEqual(p.returncode, 0, out + err)
        cfg_path = portable / "config.json"
        self.assertTrue(cfg_path.exists(), "portable config was not created beside the exe")
        cfg = json.loads(cfg_path.read_text(encoding="utf-8-sig"))
        self.assertEqual(Path(cfg["save_dir"]).resolve(), (portable / "captures").resolve())
        self.assertEqual(Path(cfg["log_file"]).resolve(), (portable / "capture.log").resolve())
        data = json.loads(report.read_text(encoding="utf-8"))
        self.assertTrue(data["ok"])
        self.assertEqual(Path(data["path"]).parent.resolve(), (portable / "captures").resolve())
        self.assert_image_ok(data["path"], data["width"], data["height"], "jpeg")
        self.assertTrue((portable / "capture.log").exists())


class TestTrayHotkey(SnapDartTestCase):
    def _acquire_f8_free(self):
        # The test only proceeds when F8 is free before launch.
        kernel32.SetLastError(0)
        ok = user32.RegisterHotKey(None, 0x7E01, 0, VK_F8)
        if ok:
            user32.UnregisterHotKey(None, 0x7E01)
            return True
        return False

    def test_hotkey_registration_trigger_toast_focus_burst_and_release(self):
        if not self._acquire_f8_free():
            self.skipTest("F8 is already taken on this desktop; cannot verify the default hotkey.")
        cfg_path = self.tmp / "tray.json"
        shots = self.tmp / "shots"
        log = self.tmp / "tray.jsonl"
        write_config(cfg_path, shots, log, toast=True, toast_ms=250)
        p, hwnd = self.start_tray(cfg_path)

        toast_hwnd = wait_until(lambda: user32.FindWindowW(None, TOAST_TITLE) or 0, timeout=2.0, interval=0.02)
        self.assertTrue(toast_hwnd, "toast window was not pre-created")
        self.assertFalse(user32.IsWindowVisible(toast_hwnd), "toast should start hidden")

        # Wait for the background capture thread to initialise the graphics device.
        time.sleep(0.7)

        # RegisterHotKey with F8 must now fail with ERROR_HOTKEY_ALREADY_REGISTERED (1409).
        kernel32.SetLastError(0)
        conflict = user32.RegisterHotKey(None, 0x7E02, 0, VK_F8)
        self.assertFalse(conflict, "the app did not register F8 as a global hotkey")
        self.assertEqual(kernel32.GetLastError(), 1409)
        if conflict:
            user32.UnregisterHotKey(None, 0x7E02)

        # The alternate combo must be registered too.
        kernel32.SetLastError(0)
        alt_conflict = user32.RegisterHotKey(None, 0x7E06, MOD_CONTROL | MOD_ALT, VK_S)
        self.assertFalse(alt_conflict, "the app did not register the alternate Ctrl+Alt+S hotkey")
        self.assertEqual(kernel32.GetLastError(), 1409)
        if alt_conflict:
            user32.UnregisterHotKey(None, 0x7E06)

        fg_before = user32.GetForegroundWindow()
        tr = self.run_cli("--trigger")
        self.assertEqual(tr.returncode, 0, tr.err)
        self.assertIn("OK", tr.out)

        row = wait_until(
            lambda: next((r for r in read_jsonl(log) if r.get("ok") and r.get("source") == "hotkey"), None),
            timeout=4.0, interval=0.01,
        )
        self.assertIsNotNone(row, "no success record in capture log after trigger")
        self.assertIn(row["backend"], ("DXGI Desktop Duplication", "GDI BitBlt"))
        self.assertGreater(row["capture_ms"], 0)
        self.assertLess(row["total_ms"], 1000)
        self.assert_image_ok(row["path"], row["width"], row["height"], row["format"])

        self.assertTrue(wait_until(lambda: user32.IsWindowVisible(toast_hwnd), timeout=1.0, interval=0.01),
                        "toast did not become visible")
        self.assertEqual(user32.GetForegroundWindow(), fg_before, "toast stole foreground focus")
        self.assertTrue(wait_until(lambda: not user32.IsWindowVisible(toast_hwnd), timeout=2.0, interval=0.02),
                        "toast did not auto-hide")

        # Rapid-fire: three WM_HOTKEY notifications in a row must produce three distinct files.
        for _ in range(3):
            user32.PostMessageW(hwnd, WM_HOTKEY, HOTKEY_ID, 0)
            time.sleep(0.025)
        done = wait_until(lambda: len([r for r in read_jsonl(log) if r.get("ok")]) >= 4, timeout=5.0, interval=0.02)
        self.assertTrue(done, "rapid triggers did not all finish")
        self.assertTrue(wait_until(lambda: len(list(shots.glob("SnapDart_*.jpg"))) >= 4, timeout=2.0, interval=0.05))
        ok_rows = [r for r in read_jsonl(log) if r.get("ok")]
        self.assertEqual(len({r["path"] for r in ok_rows[:4]}), 4)
        self.assertEqual(user32.GetForegroundWindow(), fg_before, "toast/trigger stole foreground focus")

        # Let the capture-result toasts expire so the next visibility check is caused by the second launch.
        self.assertTrue(wait_until(lambda: not user32.IsWindowVisible(toast_hwnd), timeout=2.0, interval=0.02),
                        "rapid-capture toast did not auto-hide")

        # Second normal launch should signal the running instance and exit immediately.
        p2 = subprocess.Popen([str(EXE), "--config", str(cfg_path)], cwd=str(ROOT), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self._procs.append(p2)
        self.assertEqual(p2.wait(timeout=5), 0, "second instance did not exit cleanly")
        self.assertIsNone(p.poll(), "primary instance exited unexpectedly")
        self.assertTrue(wait_until(lambda: user32.IsWindowVisible(toast_hwnd), timeout=1.5, interval=0.02),
                        "double-clicking again showed no visible 'already running' message")

        # Killing the tray app must release the global hotkey.
        p.kill()
        p.wait(timeout=5)
        freed = wait_until(lambda: self._try_register_after_exit(), timeout=3.0, interval=0.1)
        self.assertTrue(freed, "F8 was not released after SnapDart exited")

    @staticmethod
    def _try_register_after_exit():
        ok = user32.RegisterHotKey(None, 0x7E03, 0, VK_F8)
        if ok:
            user32.UnregisterHotKey(None, 0x7E03)
        return bool(ok)

    def test_custom_modifier_hotkey(self):
        # A second config uses a modifier combo that is free on this desktop; verify parser + RegisterHotKey.
        candidates = [
            ("Ctrl+Shift+F9", MOD_CONTROL | MOD_SHIFT, 0x78),
            ("Ctrl+Alt+F9", MOD_CONTROL | MOD_ALT, 0x78),
            ("Alt+Shift+F11", MOD_ALT | MOD_SHIFT, 0x7A),
            ("Ctrl+Shift+F11", MOD_CONTROL | MOD_SHIFT, 0x7A),
        ]
        chosen = None
        for name, mods, vk in candidates:
            if self._probe_combo(mods, vk):
                chosen = (name, mods, vk)
                break
        if chosen is None:
            self.skipTest("all tested modifier combos are already taken on this desktop.")
        name, mods, vk = chosen
        cfg_path = self.tmp / "tray-combo.json"
        write_config(cfg_path, self.tmp / "shots", self.tmp / "tray-combo.jsonl", hotkey=name)
        p, hwnd = self.start_tray(cfg_path)
        time.sleep(0.4)
        kernel32.SetLastError(0)
        conflict = user32.RegisterHotKey(None, 0x7E04, mods, vk)
        self.assertFalse(conflict, name + " was not registered")
        self.assertEqual(kernel32.GetLastError(), 1409)
        if conflict:
            user32.UnregisterHotKey(None, 0x7E04)
        p.kill()
        p.wait(timeout=5)

    def test_launch_shows_visible_welcome_toast(self):
        cfg_path = self.tmp / "welcome.json"
        write_config(cfg_path, self.tmp / "shots", self.tmp / "welcome.jsonl",
                     toast=True, startup_balloon=True)
        p, hwnd = self.start_tray(cfg_path)
        toast_hwnd = wait_until(lambda: user32.FindWindowW(None, TOAST_TITLE) or 0, timeout=2.0, interval=0.02)
        self.assertTrue(toast_hwnd)
        self.assertTrue(wait_until(lambda: bool(user32.IsWindowVisible(toast_hwnd)), timeout=3.0, interval=0.02),
                        "launch did not show a visible welcome toast")
        p.kill()
        p.wait(timeout=5)

    @staticmethod
    def _probe_combo(mods, vk=VK_F8):
        ok = user32.RegisterHotKey(None, 0x7E05, mods, vk)
        if ok:
            user32.UnregisterHotKey(None, 0x7E05)
        return bool(ok)


if __name__ == "__main__":
    unittest.main(verbosity=2)
