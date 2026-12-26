using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("SnapDart 瞬截")]
[assembly: AssemblyDescription("Low-latency one-key screenshot tool for games.")]
[assembly: AssemblyCompany("SnapDart")]
[assembly: AssemblyProduct("SnapDart")]
[assembly: AssemblyVersion("0.1.3.0")]
[assembly: AssemblyFileVersion("0.1.3.0")]

namespace SnapDart
{
    internal sealed class CliOptions
    {
        public bool Help;
        public bool Version;
        public bool Once;
        public bool Trigger;
        public bool Portable;
        public int BenchmarkCount;
        public string ConfigPath;
        public string SaveDir;
        public string Format;
        public string Backend;
        public string ReportPath;
        public string Hotkey;
    }

    internal static class Program
    {
        public const string Version = "0.1.3";
        public const string WindowTitle = "SnapDart.MessageWindow.v1";
        public const int WM_SHOWINFO = 0x8000 + 2;
        private const string MutexName = "Local\\SnapDart.SingleInstance.v1";

        [STAThread]
        private static int Main(string[] args)
        {
            CliOptions opts;
            string error;
            if (!ParseArgs(args, out opts, out error))
            {
                InitCliConsole();
                Console.Error.WriteLine(error);
                PrintHelp();
                return 2;
            }
            if (opts.Help) { InitCliConsole(); PrintHelp(); return 0; }
            if (opts.Version) { InitCliConsole(); Console.WriteLine("SnapDart 瞬截 " + Version); return 0; }

            EnableDpiAwareness();

            if (opts.Trigger) return SendTrigger();

            AppConfig cfg;
            string configPath;
            bool created;
            try
            {
                cfg = LoadConfig(opts, out configPath, out created);
                if (opts.SaveDir != null) cfg.save_dir = opts.SaveDir;
                if (opts.Format != null) cfg.format = opts.Format;
                if (opts.Backend != null) cfg.backend = opts.Backend;
                if (opts.Hotkey != null) cfg.hotkey = opts.Hotkey;
                ConfigStore.Normalize(cfg);
                string oldSaveDir = cfg.save_dir;
                string oldLogFile = cfg.log_file;
                ConfigStore.EnsureWritablePaths(cfg);
                if (!string.Equals(oldSaveDir, cfg.save_dir, StringComparison.OrdinalIgnoreCase))
                    CaptureLogger.WriteEvent(cfg.log_file, "save_dir_fallback", oldSaveDir + " -> " + cfg.save_dir);
                if (!string.Equals(oldLogFile, cfg.log_file, StringComparison.OrdinalIgnoreCase))
                    CaptureLogger.WriteEvent(cfg.log_file, "log_file_fallback", oldLogFile + " -> " + cfg.log_file);
            }
            catch (Exception ex)
            {
                return Fatal(opts, "读取配置失败：" + ex.Message);
            }

            try
            {
                if (opts.Once) return RunOnce(cfg, opts);
                if (opts.BenchmarkCount > 0) return RunBenchmark(cfg, opts);
                return RunTray(cfg, configPath);
            }
            catch (Exception ex)
            {
                return Fatal(opts, ex.Message);
            }
        }

        private static bool ParseArgs(string[] args, out CliOptions opts, out string error)
        {
            opts = new CliOptions();
            error = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                switch (a)
                {
                    case "--help":
                    case "-h":
                        opts.Help = true;
                        break;
                    case "--version":
                        opts.Version = true;
                        break;
                    case "--once":
                        opts.Once = true;
                        break;
                    case "--trigger":
                        opts.Trigger = true;
                        break;
                    case "--portable":
                        opts.Portable = true;
                        break;
                    case "--benchmark":
                    {
                        if (i + 1 >= args.Length) { error = "--benchmark 需要一个次数，例如 --benchmark 10"; return false; }
                        int n;
                        if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 1 || n > 1000)
                        { error = "--benchmark 次数应为 1–1000 的整数。"; return false; }
                        opts.BenchmarkCount = n;
                        break;
                    }
                    case "--config":
                        if (i + 1 >= args.Length) { error = "--config 需要一个路径"; return false; }
                        opts.ConfigPath = args[++i];
                        break;
                    case "--save-dir":
                        if (i + 1 >= args.Length) { error = "--save-dir 需要一个路径"; return false; }
                        opts.SaveDir = args[++i];
                        break;
                    case "--format":
                        if (i + 1 >= args.Length) { error = "--format 需要 jpeg 或 png"; return false; }
                        opts.Format = args[++i];
                        break;
                    case "--backend":
                        if (i + 1 >= args.Length) { error = "--backend 需要 auto、dxgi 或 gdi"; return false; }
                        opts.Backend = args[++i];
                        break;
                    case "--report":
                        if (i + 1 >= args.Length) { error = "--report 需要一个路径"; return false; }
                        opts.ReportPath = args[++i];
                        break;
                    case "--hotkey":
                        if (i + 1 >= args.Length) { error = "--hotkey 需要一个按键，例如 F8 或 Ctrl+Shift+F8"; return false; }
                        opts.Hotkey = args[++i];
                        break;
                    default:
                        error = "未知参数：" + a;
                        return false;
                }
            }
            if (opts.Once && opts.BenchmarkCount > 0) { error = "--once 和 --benchmark 不能同时使用。"; return false; }
            if (opts.Trigger && (opts.Once || opts.BenchmarkCount > 0)) { error = "--trigger 不能和 --once/--benchmark 同时使用。"; return false; }
            return true;
        }

        /// <summary>
        /// Find a usable config without assuming %APPDATA% is writable:
        /// explicit --config / --portable first, then a portable config.json beside the exe if present,
        /// then Roaming AppData -> LocalAppData -> exe folder -> TEMP. New fallback configs keep outputs beside them.
        /// </summary>
        private static AppConfig LoadConfig(CliOptions opts, out string configPath, out bool created)
        {
            created = false;
            if (opts.ConfigPath != null)
            {
                configPath = Path.GetFullPath(opts.ConfigPath);
                return ConfigStore.Load(configPath, out created);
            }
            if (opts.Portable)
            {
                configPath = ConfigStore.PortableConfigPath;
                AppConfig portable = ConfigStore.Load(configPath, out created);
                if (created)
                {
                    ConfigStore.UseAdjacentDefaults(portable, configPath);
                    ConfigStore.Save(configPath, portable);
                }
                return portable;
            }

            string portablePath = ConfigStore.PortableConfigPath;
            if (File.Exists(portablePath))
            {
                configPath = portablePath;
                return ConfigStore.Load(portablePath, out created);
            }

            string appPath = ConfigStore.DefaultConfigPath;
            string localPath = ConfigStore.LocalConfigPath;
            string tempPath = ConfigStore.TempConfigPath;
            string[] candidates = new[] { appPath, localPath, portablePath, tempPath };
            Exception lastError = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                string candidate = candidates[i];
                try
                {
                    bool made;
                    AppConfig cfg = ConfigStore.Load(candidate, out made);
                    configPath = candidate;
                    created = made;
                    if (made && i > 0)
                    {
                        ConfigStore.UseAdjacentDefaults(cfg, candidate);
                        ConfigStore.Save(candidate, cfg);
                    }
                    return cfg;
                }
                catch (UnauthorizedAccessException ex) { lastError = ex; }
                catch (IOException ex) { lastError = ex; }
            }
            throw new InvalidOperationException(
                "无法读取或创建配置文件（已尝试 " + string.Join("、", candidates) + "）：" +
                (lastError != null ? lastError.Message : "未知错误"));
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4; required for true 4K coordinates.
                if (!Native.SetProcessDpiAwarenessContext(new IntPtr(-4))) Native.SetProcessDPIAware();
            }
            catch (EntryPointNotFoundException)
            {
                try { Native.SetProcessDPIAware(); } catch { }
            }
            catch { }
        }

        private static bool _consoleReady;
        private static void InitCliConsole()
        {
            if (_consoleReady) return;
            _consoleReady = true;
            try { Native.AttachConsole(-1); } catch { }
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        }

        private static int SendTrigger()
        {
            InitCliConsole();
            IntPtr hwnd = Native.FindWindow(null, WindowTitle);
            if (hwnd == IntPtr.Zero)
            {
                Console.Error.WriteLine("SnapDart 没有在运行。");
                return 4;
            }
            if (!Native.PostMessage(hwnd, Native.WM_HOTKEY, new IntPtr(Native.HOTKEY_ID), IntPtr.Zero))
            {
                Console.Error.WriteLine("无法通知正在运行的 SnapDart。");
                return 5;
            }
            Console.WriteLine("OK");
            return 0;
        }

        private static int RunOnce(AppConfig cfg, CliOptions opts)
        {
            InitCliConsole();
            CaptureResult result = new CaptureResult();
            result.Source = "once";
            result.Format = cfg.format;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                DateTime capturedAt = DateTime.Now;
                using (IScreenCapturer capturer = new AdaptiveScreenCapturer(cfg))
                {
                    int w, h;
                    CapturedImage image = capturer.Capture(out w, out h);
                    result.Backend = capturer.Name;
                    long captured = Stopwatch.GetTimestamp();
                    result.Width = w;
                    result.Height = h;
                    result.TriggerToCaptureMs = CapturePipeline.Ms(t0, t0);
                    result.CaptureMs = CapturePipeline.Ms(t0, captured);
                    Directory.CreateDirectory(cfg.save_dir);
                    string path = CapturePipeline.BuildFilePath(cfg.save_dir, capturedAt, cfg.format);
                    result.Path = path;
                    result.FileName = Path.GetFileName(path);
                    try
                    {
                        CapturePipeline.EncodeAndSave(image.Bitmap, path, cfg.format, cfg.jpeg_quality);
                    }
                    finally
                    {
                        image.Dispose();
                    }
                    long saved = Stopwatch.GetTimestamp();
                    result.SaveMs = CapturePipeline.Ms(captured, saved);
                    result.TotalMs = CapturePipeline.Ms(t0, saved);
                    result.Bytes = new FileInfo(path).Length;
                    result.Ok = true;
                }
                CaptureLogger.Write(cfg.log_file, result);
                Console.WriteLine("OK " + result.Width + " x " + result.Height + " | capture " +
                                  result.CaptureMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms | total " +
                                  result.TotalMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms | " +
                                  result.Bytes + " bytes | " + result.Backend + " | " + result.Path);
                WriteSingleReport(opts.ReportPath, result);
                return 0;
            }
            catch (Exception ex)
            {
                result.Ok = false;
                result.Error = ex.Message;
                result.TotalMs = CapturePipeline.Ms(t0, Stopwatch.GetTimestamp());
                CaptureLogger.Write(cfg.log_file, result);
                Console.Error.WriteLine("ERROR " + ex.Message);
                WriteSingleReport(opts.ReportPath, result);
                return 1;
            }
        }

        private static void WriteSingleReport(string path, CaptureResult r)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["ok"] = r.Ok;
                if (r.Ok)
                {
                    d["path"] = r.Path;
                    d["file"] = r.FileName;
                    d["format"] = r.Format;
                    d["backend"] = r.Backend;
                    d["width"] = r.Width;
                    d["height"] = r.Height;
                    d["bytes"] = r.Bytes;
                    d["capture_ms"] = Math.Round(r.CaptureMs, 2);
                    d["save_ms"] = Math.Round(r.SaveMs, 2);
                    d["total_ms"] = Math.Round(r.TotalMs, 2);
                }
                else
                {
                    d["error"] = r.Error;
                }
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(d), new UTF8Encoding(false));
            }
            catch (Exception ex) { Console.Error.WriteLine("无法写 report：" + ex.Message); }
        }

        private static int RunBenchmark(AppConfig cfg, CliOptions opts)
        {
            InitCliConsole();
            return Benchmark.Run(cfg, opts.BenchmarkCount, opts.Format, opts.ReportPath);
        }

        private static int RunTray(AppConfig cfg, string configPath)
        {
            // If another instance is already alive, notify it instead of starting a second one.
            IntPtr runningWindow = Native.FindWindow(null, WindowTitle);
            if (runningWindow != IntPtr.Zero)
            {
                Native.PostMessage(runningWindow, WM_SHOWINFO, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }

            // A Low-integrity launch cannot add a tray icon and may not receive global hotkeys (UIPI).
            // Do not try to run crippled: ask Windows to relaunch us with normal/elevated rights (UAC once).
            if (cfg.elevate_if_restricted && Integrity.IsLowIntegrity())
                return RelaunchElevated(configPath);

            List<HotkeySpec> hotkeys = new List<HotkeySpec>();
            try { hotkeys.Add(HotkeySpec.Parse(cfg.hotkey)); }
            catch (Exception ex) { return Fatal(null, "热键配置错误：" + ex.Message); }
            if (!string.IsNullOrWhiteSpace(cfg.hotkey_alt))
            {
                try
                {
                    HotkeySpec alt = HotkeySpec.Parse(cfg.hotkey_alt);
                    bool duplicate = false;
                    foreach (HotkeySpec existingSpec in hotkeys)
                        if (existingSpec.Modifiers == alt.Modifiers && existingSpec.VirtualKey == alt.VirtualKey) duplicate = true;
                    if (!duplicate) hotkeys.Add(alt);
                }
                catch (Exception ex) { return Fatal(null, "备用热键 hotkey_alt 配置错误：" + ex.Message); }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    IntPtr existing = Native.FindWindow(null, WindowTitle);
                    if (existing != IntPtr.Zero) Native.PostMessage(existing, WM_SHOWINFO, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (TrayAppContext context = new TrayAppContext(cfg, configPath, hotkeys))
                    {
                        Application.Run(context);
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    return Fatal(null, ex.Message);
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        private static int RelaunchElevated(string configPath)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Arguments = "--config \"" + configPath.Replace("\"", "\\\"") + "\"";
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                Process.Start(psi);
                return 0;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: user declined the UAC prompt
                {
                    try
                    {
                        MessageBox.Show("SnapDart 现在是以低权限被启动的（例如从聊天里的文件链接点开）。\n" +
                            "在这种权限下，Windows 会屏蔽托盘图标和全局热键，所以刚才看不到图标、按 F8 也没反应。\n\n" +
                            "刚才没有获得管理员权限，无法自动重启。\n请右键 SnapDart.exe →「以管理员身份运行」，" +
                            "或者用文件资源管理器打开 exe 所在文件夹后直接双击它。",
                            "SnapDart 需要正常权限", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch { }
                    return 1;
                }
                return Fatal(null, "需要管理员权限重新启动失败：" + ex.Message);
            }
            catch (Exception ex)
            {
                return Fatal(null, "需要管理员权限重新启动失败：" + ex.Message);
            }
        }

        private static int Fatal(CliOptions opts, string message)
        {
            bool cli = opts != null && (opts.Once || opts.BenchmarkCount > 0);
            if (cli)
            {
                InitCliConsole();
                Console.Error.WriteLine("ERROR " + message);
                return 2;
            }
            try
            {
                if (Environment.UserInteractive)
                    MessageBox.Show(message, "SnapDart 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
            return 3;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("SnapDart 瞬截 " + Version + " - 游戏用低延迟一键截屏");
            Console.WriteLine();
            Console.WriteLine("用法：");
            Console.WriteLine("  SnapDart.exe                     启动托盘，按 F8 截屏（默认）");
            Console.WriteLine("  SnapDart.exe --portable          配置、截图、日志都放在 exe 同目录");
            Console.WriteLine("  SnapDart.exe --once              立即截一张并退出（不显示界面）");
            Console.WriteLine("  SnapDart.exe --benchmark 10      测量 N 次「抓屏 + 编码」耗时");
            Console.WriteLine("  SnapDart.exe --trigger           让正在运行的 SnapDart 马上截一张");
            Console.WriteLine("  SnapDart.exe --version | --help");
            Console.WriteLine();
            Console.WriteLine("选项：");
            Console.WriteLine("  --config <path>    指定配置文件（默认 %APPDATA%\\SnapDart\\config.json）");
            Console.WriteLine("                     %APPDATA% 不可写时自动改用 exe 同目录的 config.json");
            Console.WriteLine("  --save-dir <path>  覆盖截图目录");
            Console.WriteLine("  --format <fmt>     jpeg（默认，快）或 png（无损）");
            Console.WriteLine("  --backend <name>   auto（默认）/ dxgi（最快，单屏）/ gdi（全屏 BitBlt）");
            Console.WriteLine("  --hotkey <keys>    覆盖热键，例如 F8 / Ctrl+Shift+F8");
            Console.WriteLine("  --report <path>    --once / --benchmark 的结果写入 JSON 文件");
            Console.WriteLine();
            Console.WriteLine("配置字段（JSON）：");
            Console.WriteLine("  hotkey, hotkey_alt, save_dir, format, backend, jpeg_quality, clipboard, toast, toast_ms,");
            Console.WriteLine("  sound, startup_balloon, elevate_if_restricted, log_file, max_pending");
            Console.WriteLine("详细说明见 README.md。");
        }
    }
}
