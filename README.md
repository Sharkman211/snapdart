<p align="center"><img src="assets/icon.png" width="112" alt="SnapDart icon"></p>
<h1 align="center">SnapDart · 瞬截</h1>
<p align="center"><strong>游戏里按一下 F8（或 Ctrl+Alt+S），屏幕已经存好了。</strong><br>
面向 Windows 10/11 的低延迟一键截屏工具 · 原生约 114 KB exe · 无控制台、无弹窗、不抢焦点</p>
<p align="center">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-22c55e.svg"></a>
  <img alt="Platform: Windows 10/11" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0ea5e9.svg">
  <img alt="Version: v0.1.3" src="https://img.shields.io/badge/version-v0.1.3-f97316.svg">
  <a href="dist/SnapDart-v0.1.3-win64.zip"><img alt="Download portable ZIP" src="https://img.shields.io/badge/download-ZIP%20v0.1.3-6366f1.svg"></a>
</p>

> A low-latency, one-key screenshot tool for Windows 10/11 games: DXGI Desktop Duplication capture, an async JPEG/PNG encoder, a tray icon and a non-activating toast. `F8` / `Ctrl+Alt+S`. See [CHANGELOG.md](CHANGELOG.md) for version history.

---

## 它为什么快

1. **系统级热键，不挂游戏。** 同时注册 `F8` 与备用 `Ctrl+Alt+S`（`RegisterHotKey` + `MOD_NOREPEAT`）；不装键盘钩子、不轮询键鼠、不注入/挂载任何游戏进程。按一下只往队列里放一个请求对象；从触达到抓屏线程开始处理（中位）仅 **0.02 ms**。
2. **抓屏和编码彻底拆开。**
   - 抓屏线程（优先级 AboveNormal）用 **DXGI Desktop Duplication** 取当前桌面画面（2560×1600 实测约 **7 ms**，含拷贝到 CPU 缓冲）。
   - 编码线程（优先级 BelowNormal）把画面写 JPEG/PNG 到磁盘（JPEG q92 约 **11–13 ms**，包含编码与写文件）。
   - 编码再慢也不会挡下一次截屏；连续按三次，三张都会落盘。
3. **默认 JPEG q92，而不是卡在 PNG 上。** 2560×1600 的 PNG 编码约 100 ms；JPEG 只要 11 ms 左右。想无损就把 `format` 改成 `"png"`——它仍在后台线程编码，不会阻塞抓屏。
4. **提示不打扰游戏。** 右上角出现一张深色小卡片：「已保存 2560 × 1600 · 捕获 8 ms · 总 21 ms」。它是 `WS_EX_NOACTIVATE | WS_EX_TRANSPARENT` 的置顶、点击穿透窗口，不会抢焦点，并在显示约 1.3 秒后消失。
5. **提示框不会污染截图。** 先抓屏、后显示提示；并且提示框设置了 `WDA_EXCLUDEFROMCAPTURE`，即使上一张提示还在、马上按下一张，截图里也不会出现提示框。
6. **有保底。** 多显示器、横竖屏旋转、DXGI 初始化失败或访问丢失时，`auto` 会自动回退到覆盖整个虚拟桌面的 GDI BitBlt 后端（2560×1600 实测约 33 ms 抓屏、44 ms 总计）。也可用 `backend: "gdi"` 强制使用。

> 口径：都是**本机实测**，Windows 11 / Intel UHD Graphics / 2560×1600 单显示器 / 32 逻辑核。不同显卡、分辨率、DPI、磁盘速度会不同；PNG 数字尤其受画面复杂度影响。原始 JSON 见 [docs/benchmark-dxgi-jpeg.json](docs/benchmark-dxgi-jpeg.json)、[docs/benchmark-dxgi-png.json](docs/benchmark-dxgi-png.json)、[docs/benchmark-gdi-jpeg.json](docs/benchmark-gdi-jpeg.json)，可自行跑 `--benchmark` 复测。

### 实测数据（热路径）

| 后端 / 格式 | 抓屏 p50 | 编码（到内存）p50 | 抓屏+编码 p50 | p95 |
| --- | ---: | ---: | ---: | ---: |
| **DXGI + JPEG q92（默认）** | 6.50 ms | 11.45 ms | **17.85 ms** | 20.79 ms |
| DXGI + PNG | 10.71 ms | 99.66 ms | 109.33 ms | 117.96 ms |
| GDI + JPEG q92 | 32.73 ms | 11.22 ms | 43.69 ms | 47.85 ms |

真实托盘进程、按热键到文件落盘的端到端测量（12 次连续触发、每次间隔 150 ms、全部成功）：

| 指标 | p50 | p95 |
| --- | ---: | ---: |
| 触发 → 开始抓屏 | 0.02 ms | 0.10 ms |
| 抓屏（DXGI） | 7.77 ms | 11.15 ms |
| 编码 + 写文件 | 13.26 ms | 15.05 ms |
| **触发 → 文件落盘** | **21.16 ms** | **24.53 ms** |

（`docs/benchmark-e2e.json`；该测量的 12 次是连发，所以 `queue_ms` 会随排队略升，反而更接近「手速快」的场景。此前系统较忙的一轮同机同分辨率测得 p50 31.0 ms，v0.1.1 复测为 21.16 ms——延迟受系统负载影响，但量级稳定在几十毫秒内。）

---

## 30 秒上手

**直接运行：** 双击 `SnapDart.exe`（源码目录里在 `dist\SnapDart.exe`；便携压缩包内就在根目录）。没有窗口，只有系统托盘里的一个闪电图标。

1. **按 `F8` 或 `Ctrl+Alt+S`** —— 屏幕右上角（鼠标所在的显示器）弹出提示并保存截图。部分笔记本（如联想 Legion）的 F8 默认是多媒体键，这时直接按 **Ctrl+Alt+S**，或按 **Fn+F8**。
2. 截图默认保存在 `%USERPROFILE%\Pictures\SnapDart\SnapDart_YYYYMMDD_HHmmss_fff.jpg`。
3. **右键托盘图标**：`立即截屏` / `显示使用提示` / `打开截图文件夹` / `打开配置文件` / `查看性能日志` / `退出 SnapDart`。双击托盘图标也能截屏；从菜单点「立即截屏」会等 180 ms 让菜单收起再抓，不会把菜单截进去。
4. 首次启动自动生成配置：`%APPDATA%\SnapDart\config.json`；性能日志：`%LOCALAPPDATA%\SnapDart\capture.log`（JSONL，每张图一行耗时）。
5. 启动成功时右上角会弹出 **「SnapDart 已启动 · 按 F8 / Ctrl+Alt+S 截屏」** 提示卡约 3 秒（不是主窗口；SnapDart 只驻留托盘）。再次双击 exe 会提示 **「SnapDart 已在运行」**，不会静默重开。

> **配置/图片目录不可写时自动回退。** 若 `%APPDATA%\SnapDart` 拒绝访问（受限沙盒、锁定配置、部分安全软件等），程序会依次尝试 `%LOCALAPPDATA%\SnapDart` → exe 同目录的 `config.json` → `%TEMP%\SnapDart`。首次回退会在 exe 同目录生成 `config.json`、`captures\` 和 `capture.log`。如果已配置的截图目录或日志路径不可写，也会自动回退到 exe 同目录下的 `captures\` / `capture.log`（日志记 `save_dir_fallback`）。想主动启用便携模式：`SnapDart.exe --portable`。
>
> **关闭已有 SnapDart 实例**：第二次双击 exe 不会开第二个实例，只会让托盘里的那个弹一句「已在运行」。
> **F8 被别的程序占用**：会自动改用备用 `hotkey_alt`；两者都不可用才会弹出提示并退出。可在配置里改 `hotkey` / `hotkey_alt`。
> **如果游戏以管理员身份运行**：也请右键 `SnapDart.exe` →「以管理员身份运行」，否则高完整性的游戏窗口可能收不到低权限进程的全局热键。
> **低权限启动自动提升**：如果 SnapDart 被以低完整性（受限权限）启动——例如从聊天窗口里的文件链接点开——Windows 会拦截托盘图标和全局热键。v0.1.3 起会自动请求管理员权限重启（UAC 点「是」）。想确保正常启动，最稳妥的是在文件资源管理器里打开 exe 所在文件夹，直接双击 `SnapDart.exe`。

### 直接看它跑

```powershell
# 立即截一张，不启动托盘（冷启动包含 DXGI 初始化，会慢一点）
.\dist\SnapDart.exe --once

# 测试抓屏 + 编码性能（n 次循环，首轮 warm-up 不计入）
.\dist\SnapDart.exe --benchmark 20 --format jpeg --backend auto --report bench.json

# 让已经在托盘里的 SnapDart 立刻截一张；适合 AutoHotkey / Stream Deck / 宏
.\dist\SnapDart.exe --trigger
```

`--once` / `--benchmark` 会尝试把结果打印到父控制台，同时可用 `--report <file>` 写 JSON，便于脚本读取。

---

## 配置

完整字段如下（[`configs/default.json`](configs/default.json) 是同样内容的参考文件；首次启动时会生成到 `%APPDATA%\SnapDart\config.json`，可改后重启；托盘菜单可一键打开）：

```json
{
  "hotkey": "F8",
  "hotkey_alt": "Ctrl+Alt+S",
  "save_dir": "%USERPROFILE%\\Pictures\\SnapDart",
  "format": "jpeg",
  "backend": "auto",
  "jpeg_quality": 92,
  "clipboard": false,
  "toast": true,
  "toast_ms": 1300,
  "sound": false,
  "startup_balloon": true,
  "elevate_if_restricted": true,
  "log_file": "%LOCALAPPDATA%\\SnapDart\\capture.log",
  "max_pending": 12
}
```

| 字段 | 说明 |
| --- | --- |
| `hotkey` | 全局热键。`F8`（默认）；支持 `F1`–`F24`、`A`–`Z`、`0`–`9`、`PrintScreen`、`Space` 等按键名，可加 `Ctrl` / `Alt` / `Shift` / `Win`，例如 `"Ctrl+Shift+F9"`。 |
| `hotkey_alt` | 备用热键，默认 `Ctrl+Alt+S`（同时生效）。适合 F8 是多媒体键的笔记本；设为空字符串可关闭。 |
| `save_dir` | 截图保存目录，支持 `%ENV%` 环境变量。不存在会自动创建。 |
| `format` | `"jpeg"`（默认，约 0.85 MB / 张）或 `"png"`（无损，约 4 MB / 张）。 |
| `backend` | `auto`（默认）：单显示器横屏用 DXGI，否则回退 GDI；`dxgi` 优先 DXGI；`gdi` 强制全虚拟桌面 BitBlt。 |
| `jpeg_quality` | JPEG 质量 1–100，默认 92。 |
| `clipboard` | `true` 时保存后再把图放进剪贴板（编码线程 STA 上执行；会额外占用约 0.2 s，但不会阻塞下一次抓屏）。默认 `false`。 |
| `toast` / `toast_ms` | 右上角提示卡开关与停留时间（200–15000 ms）。 |
| `sound` | 保存成功后播放系统提示音，默认关。 |
| `startup_balloon` | 启动时显示右上角欢迎提示卡（toast 关掉时退化为托盘气泡），默认开。 |
| `elevate_if_restricted` | 检测到以低完整性（受限权限）启动时，自动弹出 UAC 请求管理员权限重启（默认 `true`）。普通权限启动不会弹 UAC。设为 `false` 可禁用（但低权限下托盘/热键可能失效）。 |
| `log_file` | JSONL 性能日志路径；留空用默认，写不进去也不会影响截屏。 |
| `max_pending` | 最多允许多少个请求在排队（默认 12），超过会提示「截屏太快了」，防止狂按爆内存。 |

`%APPDATA%` 默认是 `C:\Users\<你>\AppData\Roaming`；`%LOCALAPPDATA%` 是 `...\AppData\Local`。

**安全边界小提醒**：`clipboard: true` 会覆盖你当前剪贴板内容；截图里**不绘制鼠标指针**。不要用本工具截取 DRM 保护内容；尊重游戏厂商与平台规则。

---

## 命令行选项

| 选项 | 作用 |
| --- | --- |
| `--once` | 立即截一张，写完文件就退出；不显示提示、不常驻。 |
| `--benchmark N` | 测 N 次「抓屏 + 编码到内存」的 min / mean / p50 / p95 / max；可配 `--format` 与 `--backend`。 |
| `--trigger` | 向正在运行的实例投递热键消息，立即截屏。 |
| `--portable` | 便携模式：配置、截图、日志都放在 exe 同目录（`config.json` / `captures\` / `capture.log`）。 |
| `--config <path>` | 使用指定配置文件（不存在会生成一份默认的）。 |
| `--save-dir <path>` / `--format <jpeg\|png>` / `--backend <auto\|dxgi\|gdi>` / `--hotkey <keys>` | 临时覆盖对应配置项。 |
| `--report <path>` | 把 `--once` / `--benchmark` 结果写成 JSON。 |
| `--version` / `--help` | 版本 / 帮助。 |

---

## 游戏兼容性与限制（先看这段）

- **推荐无边框窗口（Borderless）或窗口化全屏**；DXGI Desktop Duplication 在窗口化游戏、大多数无边框全屏、普通桌面应用下工作良好。
- **独占全屏（Exclusive Fullscreen）**：DirectX 交换链可能暂时接管显示输出，导致桌面复制返回黑帧/访问丢失。`auto` 会回退 GDI，但 GDI 对独占全屏 DirectX 同样可能只能抓到黑屏。这不是 bug，而是 Windows 桌面捕获模型的边界——**请把游戏设为无边框窗口**（90% 的竞技游戏都支持）。检测到访问丢失时日志会记 `dxgi_lost_fallback_gdi`。
- **多显示器 / 旋转**：`auto` 在检测到多显示器或旋转时直接用 GDI，一次截整个虚拟桌面；想强制 DXGI 只截主显示器可用 `--backend dxgi`（只选输出 0）。DXGI 路径对多屏混合 DPI 未做逐屏适配。
- **HDR**：DXGI 路径请求的是 `B8G8R8A8_UNORM`，得到的是 SDR 合成后的桌面；与 HDR 截图工具的结果可能不同。
- **光标**：本版本不把鼠标指针画进截图（桌面复制本身也不含硬件光标层）。
- **反作弊 / 全屏独占**：SnapDart 不挂钩、不注入、不修改任何游戏文件，只用系统全局热键与公开截图 API；但个别反作弊仍可能限制第三方截图工具，请遵守游戏规则。
- **启动前的预热**：托盘常驻时 DXGI 设备在后台先初始化（本机约 100–250 ms），按热键走的是 20 ms 级热路径；`--once` 是冷启动，所以会多 100–250 ms。
- **报错处理**：磁盘满/目录无权限时会弹「截屏失败」提示卡并写日志，不会静默丢图或崩溃。
- **版本**：仅 Windows 10/11（x64）测试；依赖系统自带的 .NET Framework 4.8 与 `d3d11.dll` / `dxgi.dll`。

---

## 常见问题

**Windows SmartScreen 提示「Windows 已保护你的电脑」**：SnapDart 没有商业代码签名证书，新编译的未签名 exe 会被 SmartScreen 拦一下，并不等于报毒。确认来源可信后：点 **「更多信息」→「仍要运行」**。如果压缩包来自网络、反复弹提示，可右键 zip → 属性 → 勾选「解除锁定」后再解压；或对解压目录里的文件执行 `Get-ChildItem -LiteralPath '解压目录' -File | Unblock-File`。不建议为此全局关闭 SmartScreen。

**双击后看不到窗口，以为没启动**：SnapDart 是托盘常驻工具，**没有主窗口**。启动成功时右上角会弹出「SnapDart 已启动」提示卡（v0.1.2 起）；Windows 11 可能把新的托盘图标收进右下角 `^`（显示隐藏的图标）里，展开就能看到闪电图标。确认方法：按 F8 或 Ctrl+Alt+S 是否弹「已保存」提示卡；或看 exe 同目录的 `capture.log` 有没有新增记录。退出：右键托盘闪电图标 → 退出 SnapDart（或任务管理器结束 SnapDart）。

**提示「读取配置失败：对路径 ...AppData\Roaming\SnapDart 的访问被拒绝」**：这是 v0.1.0 初始版本在 AppData 不可写的环境下的问题；当前版本已修复。现在会自动回退到 exe 同目录的 `config.json` 和 `captures\`，也可以显式运行 `SnapDart.exe --portable`。如果目录和 exe 都不可写，可把整个文件夹放到 `D:\SnapDart` 这类你有写权限的位置。

**按 F8 没反应 / 右下角没有闪电图标**：

- **先看是不是被低权限启动了。** 从聊天窗口里的文件链接点开、或宿主程序本身是受限权限时，SnapDart 会继承 Windows 的低完整性令牌：这种进程会被系统拦截托盘图标，也收不到全局热键。**v0.1.3 起**检测到这种情况会自动弹出 UAC（用户账户控制）请求管理员权限重启，请点「是」；若点了「否」，请右键 `SnapDart.exe` →「以管理员身份运行」，或用文件资源管理器打开 exe 所在文件夹后直接双击它。
- **联想 Legion 等笔记本的 F8 常常是多媒体/功能键**，默认只发功能键动作。请直接按备用热键 **Ctrl+Alt+S**，或按 **Fn+F8**，或先按 **Fn+Esc** 切换 FnLock 再按 F8。
- **Windows 11 的新托盘图标默认藏在右下角 `^` 里**；先展开看看。
- 如果游戏以管理员身份运行，SnapDart 也要以管理员身份运行。
- 仍无反应时，看 exe 同目录的 `capture.log` 有没有新增记录（v0.1.3 还会在启动异常时记录事件）；把最后几行发我即可继续定位。

---

## 从源码构建 & 测试

无需 Visual Studio、.NET SDK 或 NuGet；只需要 Windows 自带的 .NET Framework 4.x C# 编译器（`csc.exe`）。`lib/` 里带了 SharpDX 4.2.0 的四个 net45 DLL。

```powershell
cd snapdart
# 方式一：双击 build.cmd
# 方式二：
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

python tests\test_snapdart.py -v

# 重新生成便携 zip（版本号自动取 src/Program.cs 的 Version）
python tools\package.py
```

构建产物：

```
dist/
├─ SnapDart.exe            # 约 114 KB，图标和 DPI manifest 已内嵌
├─ SharpDX.dll             # 以下四个是 DXGI 后端的托管绑定（MIT）
├─ SharpDX.DXGI.dll
├─ SharpDX.Direct3D11.dll
└─ SharpDX.Mathematics.dll
```

集成测试（8 个用例，约 6 秒）会真的启动托盘、占用 F8、通过 `--trigger` 和 `WM_HOTKEY` 触发截屏、验证图片可打开、提示框不抢焦点且自动隐藏、连按三次三张都成功、第二实例退出前显示「已在运行」、热键释放；还会测启动欢迎提示、自定义组合键、GDI+PNG、质量报告，以及 `--portable` 是否在 exe 同目录生成配置/截图/日志。测试需要 Python 3.9+ 与 Pillow（没装 Pillow 时仍会校验文件头，但会跳过像素方差检查）。**跑测试前退出已有 SnapDart；若 F8/Ctrl+Shift+F9 等被你的系统占用，对应用例会跳过并说明。**

### 目录结构

```
snapdart/
├─ src/
│  ├─ Program.cs          # 入口、参数、--once / --benchmark / --trigger
│  ├─ App.cs              # 托盘、隐藏消息窗口、菜单、单实例
│  ├─ Capture.cs          # 两段异步队列、GDI 后端、JPEG/PNG 编码、JSONL 日志
│  ├─ DxgiCapture.cs      # DXGI Desktop Duplication 后端（SharpDX）
│  ├─ ToastForm.cs        # 不抢焦点的自绘提示卡
│  ├─ Config.cs           # JSON 配置 + 默认值 + 环境变量展开
│  ├─ Hotkey.cs           # "F8"/"Ctrl+Shift+F9" → RegisterHotKey
│  ├─ Integrity.cs        # 检测低完整性（受限）启动 → 触发 UAC 重启
│  ├─ Native.cs           # Win32 P/Invoke
│  └─ Benchmark.cs        # 合成基准
├─ lib/                   # SharpDX 4.2.0 net45 DLL
├─ assets/icon.ico|png    # 闪电应用图标
├─ dist/                  # 构建好的可运行版本与便携 zip
├─ tests/test_snapdart.py # 真实桌面集成测试
├─ docs/benchmark-*.json  # 本机基准原始数据
├─ tools/package.py       # 生成便携 zip（读取 Program.Version）
├─ .github/workflows/     # GitHub Actions：Windows 构建 + 打包 + CLI 冒烟
├─ app.manifest           # PerMonitorV2 DPI + Common Controls
├─ build.ps1 / build.cmd
├─ CHANGELOG.md
├─ CONTRIBUTING.md
├─ LICENSE
└─ THIRD-PARTY-NOTICES.md # SharpDX（MIT）
```

### 架构一句话

```
RegisterHotKey(F8 / Ctrl+Alt+S) ──WM_HOTKEY──▶ 只入队（<0.2 ms）
        │
        ▼ 抓屏线程（AboveNormal）        ▼ 编码线程（BelowNormal, STA）
 AcquireNextFrame / BitBlt        JPEG/PNG → 原子落盘 → 可选剪贴板
        └──── 内存 BGRA 帧 ───────────────▶ JSONL 日志 + 提示卡（UI 线程 BeginInvoke）
```

细节见代码注释与 [`docs/benchmark-e2e.json`](docs/benchmark-e2e.json)。性能日志一行示例（实际输出，路径省略）：

```json
{"ts":"2026-12-26 16:45:00.123","ok":true,"source":"hotkey","backend":"DXGI Desktop Duplication","format":"jpeg","width":2560,"height":1600,"bytes":872984,"trigger_to_capture_ms":0.02,"capture_ms":7.77,"queue_ms":0.04,"save_ms":13.26,"total_ms":21.16}
```

---

## 路线图（还没做的）

- [ ] 多显示器同步 DXGI 捕获 & 逐显示器 DPI 适配；DPI 变化时无感重建 duplication
- [ ] Windows Graphics Capture 后端（对独占全屏/HDR 更友好）
- [ ] 按前台游戏进程自动分目录 / 命名（`CS2/2026-12-26_...jpg`）
- [ ] 最近 30 秒回放缓冲（ShadowPlay 式「保存刚才那一波」——需要 Media Foundation / NVENC）
- [ ] 区域截图、窗口截图、取景框
- [ ] 托盘里可视化设置热键 / 自定义文件名模板
- [ ] 一键分享 / 上传（可选 Webhook）

## License

[MIT](LICENSE) © 2026 SnapDart contributors。DXGI 后端使用 [SharpDX](https://github.com/sharpdx/SharpDX) 4.2.0（MIT，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)）。版本记录见 [CHANGELOG.md](CHANGELOG.md)，参与贡献见 [CONTRIBUTING.md](CONTRIBUTING.md)。
