using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace SnapDart
{
    /// <summary>JSON config. Property names are lowercase on purpose (they are the JSON keys).</summary>
    public sealed class AppConfig
    {
        public string hotkey { get; set; }
        public string hotkey_alt { get; set; }
        public string save_dir { get; set; }
        public string format { get; set; }
        public string backend { get; set; }
        public int jpeg_quality { get; set; }
        public bool clipboard { get; set; }
        public bool toast { get; set; }
        public int toast_ms { get; set; }
        public bool sound { get; set; }
        public bool startup_balloon { get; set; }
        public bool elevate_if_restricted { get; set; }
        public string log_file { get; set; }
        public int max_pending { get; set; }

        public AppConfig()
        {
            hotkey = "F8";
            hotkey_alt = "Ctrl+Alt+S";
            save_dir = @"%USERPROFILE%\Pictures\SnapDart";
            format = "jpeg";
            backend = "auto";
            jpeg_quality = 92;
            clipboard = false;
            toast = true;
            toast_ms = 1300;
            sound = false;
            startup_balloon = true;
            elevate_if_restricted = true;
            log_file = @"%LOCALAPPDATA%\SnapDart\capture.log";
            max_pending = 12;
        }
    }

    public static class ConfigStore
    {
        public const string AppFolderName = "SnapDart";

        public static string DefaultConfigPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);
                return Path.Combine(dir, "config.json");
            }
        }

        public static string LocalConfigPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);
                return Path.Combine(dir, "config.json");
            }
        }

        public static string PortableConfigPath
        {
            get { return Path.Combine(AppDirectory, "config.json"); }
        }

        public static string TempConfigPath
        {
            get
            {
                return Path.Combine(Path.GetTempPath(), AppFolderName, "config.json");
            }
        }

        public static string AppDirectory
        {
            get
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                return string.IsNullOrEmpty(dir) ? Directory.GetCurrentDirectory() : dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        public static string DefaultLogPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);
                return Path.Combine(dir, "capture.log");
            }
        }

        public static AppConfig Load(string path, out bool created)
        {
            created = false;
            AppConfig cfg = new AppConfig();
            if (File.Exists(path))
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    AppConfig loaded = js.Deserialize<AppConfig>(text);
                    if (loaded != null) cfg = loaded;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("配置文件不是有效的 JSON 或字段类型不对：" + path + "（" + ex.Message + "）");
                }
            }
            else
            {
                created = true;
                Save(path, cfg);
            }
            Normalize(cfg);
            return cfg;
        }

        public static void Normalize(AppConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(cfg.hotkey)) cfg.hotkey = "F8";
            if (cfg.hotkey_alt == null) cfg.hotkey_alt = "";
            else cfg.hotkey_alt = cfg.hotkey_alt.Trim();
            if (string.IsNullOrWhiteSpace(cfg.save_dir)) cfg.save_dir = @"%USERPROFILE%\Pictures\SnapDart";
            cfg.save_dir = Environment.ExpandEnvironmentVariables(cfg.save_dir.Trim());
            if (cfg.format == null) cfg.format = "jpeg";
            cfg.format = cfg.format.Trim().ToLowerInvariant();
            if (cfg.format == "jpg") cfg.format = "jpeg";
            if (cfg.format != "jpeg" && cfg.format != "png")
                throw new InvalidOperationException("配置项 format 只能是 \"jpeg\"（也接受 jpg）或 \"png\"。");
            if (string.IsNullOrWhiteSpace(cfg.backend)) cfg.backend = "auto";
            cfg.backend = cfg.backend.Trim().ToLowerInvariant();
            if (cfg.backend != "auto" && cfg.backend != "dxgi" && cfg.backend != "gdi")
                throw new InvalidOperationException("配置项 backend 只能是 auto / dxgi / gdi。");
            if (cfg.jpeg_quality < 1) cfg.jpeg_quality = 1;
            if (cfg.jpeg_quality > 100) cfg.jpeg_quality = 100;
            if (cfg.toast_ms < 200) cfg.toast_ms = 200;
            if (cfg.toast_ms > 15000) cfg.toast_ms = 15000;
            if (cfg.max_pending < 1) cfg.max_pending = 1;
            if (cfg.max_pending > 64) cfg.max_pending = 64;
            if (string.IsNullOrWhiteSpace(cfg.log_file)) cfg.log_file = ConfigStore.DefaultLogPath;
            else cfg.log_file = Environment.ExpandEnvironmentVariables(cfg.log_file.Trim());
        }

        /// <summary>
        /// New config files written in a fallback location (portable/temp instead of Roaming AppData)
        /// keep their captures and log beside the config: robust in sandboxed/locked-down environments.
        /// </summary>
        public static void UseAdjacentDefaults(AppConfig cfg, string configFilePath)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(configFilePath));
            if (string.IsNullOrEmpty(dir)) dir = AppDirectory;
            cfg.save_dir = Path.Combine(dir, "captures");
            cfg.log_file = Path.Combine(dir, "capture.log");
            Normalize(cfg);
        }

        private static bool CanWriteDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            string probe = null;
            try
            {
                Directory.CreateDirectory(dir);
                probe = Path.Combine(dir, ".snapdart-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                try { if (probe != null && File.Exists(probe)) File.Delete(probe); } catch { }
                return false;
            }
        }

        private static bool CanWriteFile(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) return false;
            try
            {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (FileStream fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    fs.Flush();
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// If the configured save folder or log file is not writable (e.g. a sandboxed launch, a locked-down
        /// profile, or a removed drive), fall back to the exe folder / LocalAppData / TEMP in that order.
        /// Updates cfg in memory; callers show/use the effective path.
        /// </summary>
        public static void EnsureWritablePaths(AppConfig cfg)
        {
            if (!CanWriteDirectory(cfg.save_dir))
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] dirs = new[]
                {
                    Path.Combine(AppDirectory, "captures"),
                    Path.Combine(local, AppFolderName, "captures"),
                    Path.Combine(Path.GetTempPath(), AppFolderName, "captures")
                };
                foreach (string dir in dirs)
                {
                    if (CanWriteDirectory(dir)) { cfg.save_dir = dir; break; }
                }
            }

            if (!CanWriteFile(cfg.log_file))
            {
                string[] files = new[]
                {
                    Path.Combine(Path.GetDirectoryName(cfg.save_dir) ?? AppDirectory, "capture.log"),
                    Path.Combine(AppDirectory, "capture.log"),
                    Path.Combine(Path.GetTempPath(), AppFolderName, "capture.log")
                };
                foreach (string file in files)
                {
                    if (CanWriteFile(file)) { cfg.log_file = file; break; }
                }
            }
        }

        public static void Save(string path, AppConfig cfg)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            JavaScriptSerializer js = new JavaScriptSerializer();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            AppendString(sb, "hotkey", cfg.hotkey, js, true);
            AppendString(sb, "hotkey_alt", cfg.hotkey_alt ?? "", js, true);
            AppendString(sb, "save_dir", cfg.save_dir, js, true);
            AppendString(sb, "format", cfg.format, js, true);
            AppendString(sb, "backend", cfg.backend, js, true);
            AppendNumber(sb, "jpeg_quality", cfg.jpeg_quality, true);
            AppendBool(sb, "clipboard", cfg.clipboard, true);
            AppendBool(sb, "toast", cfg.toast, true);
            AppendNumber(sb, "toast_ms", cfg.toast_ms, true);
            AppendBool(sb, "sound", cfg.sound, true);
            AppendBool(sb, "startup_balloon", cfg.startup_balloon, true);
            AppendBool(sb, "elevate_if_restricted", cfg.elevate_if_restricted, true);
            AppendString(sb, "log_file", cfg.log_file, js, true);
            AppendNumber(sb, "max_pending", cfg.max_pending, false);
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void AppendString(StringBuilder sb, string key, string value, JavaScriptSerializer js, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(js.Serialize(value ?? ""));
            sb.Append(comma ? "," : "").AppendLine();
        }

        private static void AppendNumber(StringBuilder sb, string key, int value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(comma ? "," : "").AppendLine();
        }

        private static void AppendBool(StringBuilder sb, string key, bool value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value ? "true" : "false");
            sb.Append(comma ? "," : "").AppendLine();
        }
    }
}
