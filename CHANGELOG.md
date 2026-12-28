# Changelog

All notable changes to SnapDart are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions use [Semantic Versioning](https://semver.org/).

## [0.1.3] - 2026-12-26

### Fixed

- **Low-integrity launches** (e.g. opening the exe from a sandboxed chat/file link) are detected via `TokenIntegrityLevel`. Such a process cannot create a tray icon or reliably receive global hotkeys (UIPI), so SnapDart now uses `ShellExecute(..., "runas")` to relaunch itself once with normal/elevated rights. Declining UAC shows an explanation instead of silently doing nothing.
- Added a second default hotkey **`Ctrl+Alt+S`**. Some laptops (Lenovo Legion etc.) send a media action for F8 unless Fn is held; both hotkeys are registered together.

### Changed

- Startup, the tray menu, tooltips and the second-instance toast show all active hotkeys.
- README troubleshooting for SmartScreen, hidden tray icons, Fn-locked F8, and low-integrity launches.

## [0.1.2] - 2026-12-26

### Fixed

- The tray process started but gave no obvious feedback: Windows may suppress the system tray balloon and hide new tray icons in the `^` overflow. Startup now shows a topmost **“SnapDart 已启动 · 按 … 截屏”** toast for 3 seconds.
- Double-clicking the exe while SnapDart is already running now shows **“SnapDart 已在运行”** instead of appearing to do nothing.
- Tray menu: added **显示使用提示**.

## [0.1.1] - 2026-12-26

### Fixed

- If `%APPDATA%\SnapDart` is not writable, config loading no longer fails with “访问被拒绝”. SnapDart tries `%LOCALAPPDATA%`, then `config.json` beside the exe, then `%TEMP%`; a newly created fallback config keeps `captures\` and `capture.log` beside it.
- Configured save/log directories that are not writable now fall back to the exe folder, LocalAppData, or TEMP.
- Added `--portable` to explicitly keep config, captures and log beside the exe.

## [0.1.0] - 2026-12-26

### Added

- First release: `F8` global hotkey, DXGI Desktop Duplication capture with GDI BitBlt fallback, all-monitor GDI capture.
- Two-stage asynchronous pipeline (capture thread + low-priority encoder thread); default JPEG quality 92, optional lossless PNG.
- Non-activating, click-through toast card excluded from future captures with `WDA_EXCLUDEFROMCAPTURE`.
- Tray menu, single-instance guard, JSON config, JSONL performance log, `--once`, `--benchmark`, `--trigger`.
- 8 real-desktop integration tests (global hotkey registration, toast/foreground behavior, rapid bursts, hotkey release, portable mode).
- Measured benchmarks on 2560×1600: DXGI + JPEG p50 17.85 ms for capture+encode; end-to-end hotkey to file p50 ~21 ms (see `docs/`).
