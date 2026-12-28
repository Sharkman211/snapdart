# 参与贡献

欢迎提 Issue 和 Pull Request！这是一个 Windows 专用的小工具，代码量不大，保持简单、可复现、可审查。

## 开发环境

- Windows 10/11 x64
- .NET Framework 4.8（Windows 自带 `csc.exe` 即可，无需 Visual Studio / .NET SDK）
- Python 3.9+ 与 Pillow（只用于集成测试；应用本身是 C#）
- 一个可交互的桌面会话（集成测试会真的截屏、注册全局热键）

## 构建与测试

```powershell
cd snapdart
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
python tests\test_snapdart.py -v
```

- `build.ps1` 用系统自带的 .NET Framework `csc.exe` 编译 `src\*.cs`，输出到 `dist\SnapDart.exe`，并从 `lib\` 复制 SharpDX 4.2.0 DLL。
- 打包便携 zip：`python tools\package.py`（版本号取自 `src\Program.cs` 的 `Version` 常量）。
- 跑集成测试前先退出正在运行的 SnapDart；测试会占用 F8 和 Ctrl+Alt+S。
- 测试在一个临时目录里放配置和截图，不会动你真实的 `%APPDATA%` 配置（除非测试被中断）。

## 代码约定

- **C# 5 语法**：项目用 .NET Framework 4.x 自带的旧 `csc.exe` 编译，不要用 C# 6+ 语法（如字符串插值、`?.`、表达式体成员、`nameof`、`out var` 等）。
- 零 NuGet 运行时依赖；DXGI 后端只引用 `lib\SharpDX*.dll`（MIT，见 `THIRD-PARTY-NOTICES.md`）。
- 抓屏线程只做抓屏和拷贝；绝不要在热键/抓屏线程里做编码或磁盘 IO。
- 提示载体必须保持不抢焦点（`ShowWithoutActivation`、`WS_EX_NOACTIVATE`、`WS_EX_TRANSPARENT`、`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`）。
- 修改版本号时同步更新：`src/Program.cs`、`app.manifest`、`tests/test_snapdart.py`、`README.md` 徽章、`CHANGELOG.md`，然后重新编译并重新生成 zip。

## 提交 PR

1. 从 `main` 拉分支，描述清楚要解决的问题（最好链接 Issue）。
2. 附上测试方式；涉及抓屏/热键改动的，请说明你的 Windows 版本、显示器分辨率/数量、显卡、是否有多显示器。
3. 界面或行为改动最好附一张截图/GIF（注意别带个人隐私内容）。
4. 如果你改了抓屏或热键，请同时跑 `--benchmark 10 --format jpeg`，并在 PR 里贴 p50/p95。

## 报告问题

请用仓库的 Issue 模板，至少给出：SnapDart 版本、Windows 版本、显卡与分辨率、复现步骤，以及 `capture.log` 最后几行（位于 exe 旁的 `capture.log`，或 `%LOCALAPPDATA%\SnapDart\capture.log`）。
