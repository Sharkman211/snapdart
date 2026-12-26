using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SnapDart
{
    /// <summary>Hidden top-level window: receives WM_HOTKEY and lets other instances signal the tray app.</summary>
    public sealed class SnapDartWindow : Form
    {
        public event Action HotkeyPressed;
        public event Action InfoRequested;

        public SnapDartWindow()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(1, 1);
            Text = Program.WindowTitle;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                Action handler = HotkeyPressed;
                if (handler != null) handler();
                return;
            }
            if (m.Msg == Program.WM_SHOWINFO)
            {
                Action handler = InfoRequested;
                if (handler != null) handler();
                return;
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>Tray icon, menu, hotkey lifecycle and UI-thread callbacks for the capture pipeline.</summary>
    public sealed class TrayAppContext : ApplicationContext
    {
        private readonly AppConfig _cfg;
        private readonly string _configPath;
        private readonly List<HotkeySpec> _hotkeys;
        private readonly string _hotkeyText;
        private readonly SnapDartWindow _window;
        private readonly NotifyIcon _icon;
        private readonly ToastForm _toast;
        private readonly CapturePipeline _pipeline;
        private bool _cleaned;

        public TrayAppContext(AppConfig cfg, string configPath, IList<HotkeySpec> hotkeys)
        {
            _cfg = cfg;
            _configPath = configPath;
            _hotkeys = new List<HotkeySpec>();
            if (hotkeys != null) foreach (HotkeySpec hk in hotkeys) if (hk != null) _hotkeys.Add(hk);
            try
            {
                _window = new SnapDartWindow();
                IntPtr handle = _window.Handle; // forces handle creation while hidden
                _window.HotkeyPressed += delegate { Trigger("hotkey"); };
                _window.InfoRequested += delegate { ShowAlreadyRunningToast(); };

                List<string> active = new List<string>();
                List<string> failed = new List<string>();
                for (int i = 0; i < _hotkeys.Count; i++)
                {
                    HotkeySpec hk = _hotkeys[i];
                    if (Native.RegisterHotKey(handle, Native.HOTKEY_ID + i,
                            hk.Modifiers | Native.MOD_NOREPEAT, hk.VirtualKey))
                        active.Add(hk.Text);
                    else
                        failed.Add(hk.Text + " (Win32 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + ")");
                }
                if (active.Count == 0)
                    throw new InvalidOperationException("无法注册任何全局热键：" + string.Join("；", failed.ToArray()) +
                        "。可能已被其他程序或游戏占用；请修改配置文件里的 hotkey / hotkey_alt 后重试。");
                _hotkeyText = string.Join(" / ", active.ToArray());
                if (failed.Count > 0)
                    CaptureLogger.WriteEvent(_cfg.log_file, "hotkey_conflict", string.Join("；", failed.ToArray()));

                if (_cfg.toast)
                {
                    _toast = new ToastForm();
                    IntPtr unused = _toast.Handle; // pre-create so the first capture has no window-creation delay
                }
                _pipeline = new CapturePipeline(_cfg, OnCaptureCompleted);
                _icon = CreateTrayIcon();
                if (_cfg.startup_balloon) ShowWelcomeToast();
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        private NotifyIcon CreateTrayIcon()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem captureItem = new ToolStripMenuItem("立即截屏  " + _hotkeyText);
            try { captureItem.Font = new Font(menu.Font, FontStyle.Bold); } catch { }
            captureItem.Click += delegate { DelayTrigger("tray"); };
            menu.Items.Add(captureItem);
            ToolStripMenuItem helpItem = new ToolStripMenuItem("显示使用提示");
            helpItem.Click += delegate { ShowWelcomeToast(); };
            menu.Items.Add(helpItem);
            ToolStripMenuItem openItem = new ToolStripMenuItem("打开截图文件夹");
            openItem.Click += delegate { OpenFolder(); };
            menu.Items.Add(openItem);
            ToolStripMenuItem configItem = new ToolStripMenuItem("打开配置文件");
            configItem.Click += delegate { OpenConfig(); };
            menu.Items.Add(configItem);
            ToolStripMenuItem logItem = new ToolStripMenuItem("查看性能日志");
            logItem.Click += delegate { OpenLog(); };
            menu.Items.Add(logItem);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出 SnapDart");
            exitItem.Click += delegate { ExitThread(); };
            menu.Items.Add(exitItem);

            NotifyIcon icon = new NotifyIcon();
            try { icon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            if (icon.Icon == null) icon.Icon = SystemIcons.Application;
            string tip = "SnapDart 瞬截 · " + _hotkeyText + " 截屏";
            icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            icon.ContextMenuStrip = menu;
            icon.Visible = true;
            icon.DoubleClick += delegate { Trigger("tray-doubleclick"); };
            return icon;
        }

        private void DelayTrigger(string source)
        {
            // Let the tray menu finish closing before grabbing pixels, otherwise the menu itself would be in the shot.
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 180;
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                Trigger(source);
            };
            timer.Start();
        }

        private void Trigger(string source)
        {
            if (_cleaned) return;
            if (!_pipeline.Trigger(source))
            {
                CaptureLogger.WriteEvent(_cfg.log_file, "queue_full");
                ShowToast("截屏太快了", "前面的截图还在保存，请稍候再按。", 1100);
            }
        }

        private void OnCaptureCompleted(CaptureResult result)
        {
            if (_cleaned || _window.IsDisposed) return;
            try
            {
                if (_window.InvokeRequired)
                    _window.BeginInvoke(new Action<CaptureResult>(HandleCaptureCompleted), result);
                else
                    HandleCaptureCompleted(result);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void HandleCaptureCompleted(CaptureResult result)
        {
            if (_cleaned) return;
            if (result.Ok)
            {
                string detail = result.FileName + "  ·  捕获 " + result.CaptureMs.ToString("0") +
                                " ms  ·  总 " + result.TotalMs.ToString("0") + " ms";
                if (result.ClipboardTried)
                    detail += result.ClipboardOk ? "  ·  已复制" : "  ·  剪贴板被占用";
                ShowToast("已保存  " + result.Width + " × " + result.Height, detail, _cfg.toast_ms);
            }
            else
            {
                ShowToast("截屏失败", result.Error ?? "未知错误", Math.Max(2200, _cfg.toast_ms));
            }
        }

        private void ShowToast(string title, string detail, int milliseconds)
        {
            if (_toast != null && _cfg.toast)
            {
                try { _toast.ShowToast(title, detail, milliseconds); } catch { }
            }
            else if (_icon != null)
            {
                try { _icon.ShowBalloonTip(2500, title, detail, ToolTipIcon.Warning); } catch { }
            }
        }

        /// <summary>After launch: a topmost, click-through card (more visible than a system balloon notification).</summary>
        private void ShowWelcomeToast()
        {
            if (_cleaned) return;
            try
            {
                if (_toast != null && _cfg.toast)
                    _toast.ShowToast("SnapDart 已启动 · 按 " + _hotkeyText + " 截屏", _cfg.save_dir, 3000);
                else if (_icon != null)
                    _icon.ShowBalloonTip(2500, "SnapDart 已启动", "按 " + _hotkeyText + " 截屏 · 截图存到 " + _cfg.save_dir, ToolTipIcon.Info);
            }
            catch { }
        }

        /// <summary>When the exe is double-clicked again while already running, show this instead of doing nothing.</summary>
        private void ShowAlreadyRunningToast()
        {
            if (_cleaned) return;
            try
            {
                if (_toast != null && _cfg.toast)
                    _toast.ShowToast("SnapDart 已在运行 · 按 " + _hotkeyText + " 截屏",
                        "右下角托盘的闪电图标：右键可打开文件夹、配置或退出", 2800);
                else if (_icon != null)
                    _icon.ShowBalloonTip(2500, "SnapDart 已在运行", "按 " + _hotkeyText + " 截屏 · 右键托盘闪电图标可打开文件夹或退出", ToolTipIcon.Info);
            }
            catch { }
        }

        private void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(_cfg.save_dir);
                Process.Start(new ProcessStartInfo { FileName = _cfg.save_dir, UseShellExecute = true });
            }
            catch (Exception ex) { ShowError("无法打开截图文件夹：" + ex.Message); }
        }

        private void OpenConfig()
        {
            try
            {
                if (!File.Exists(_configPath))
                {
                    AppConfig copy = new AppConfig();
                    ConfigStore.Save(_configPath, copy);
                }
                Process.Start(new ProcessStartInfo { FileName = "notepad.exe", Arguments = "\"" + _configPath + "\"", UseShellExecute = true });
            }
            catch (Exception ex) { ShowError("无法打开配置文件：" + ex.Message); }
        }

        private void OpenLog()
        {
            try
            {
                if (!File.Exists(_cfg.log_file))
                {
                    ShowToast("还没有性能日志", "截第一张图后这里会记录毫秒耗时。", 1400);
                    return;
                }
                Process.Start(new ProcessStartInfo { FileName = "notepad.exe", Arguments = "\"" + _cfg.log_file + "\"", UseShellExecute = true });
            }
            catch (Exception ex) { ShowError("无法打开日志：" + ex.Message); }
        }

        private void ShowError(string message)
        {
            try { MessageBox.Show(message, "SnapDart", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
        }

        private void Cleanup()
        {
            if (_cleaned) return;
            _cleaned = true;
            try { if (_pipeline != null) _pipeline.Dispose(); } catch { }
            try
            {
                if (_window != null)
                {
                    Native.UnregisterHotKey(_window.Handle, Native.HOTKEY_ID);
                    _window.Dispose();
                }
            }
            catch { }
            try { if (_toast != null) _toast.Dispose(); } catch { }
            try
            {
                if (_icon != null)
                {
                    _icon.Visible = false;
                    _icon.Dispose();
                }
            }
            catch { }
        }

        protected override void ExitThreadCore()
        {
            Cleanup();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Cleanup();
            base.Dispose(disposing);
        }
    }
}
