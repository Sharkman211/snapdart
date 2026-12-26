using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace SnapDart
{
    /// <summary>One capture attempt, from trigger to saved file. Units are milliseconds.</summary>
    public sealed class CaptureResult
    {
        public bool Ok;
        public string Source = "";
        public string Backend = "";
        public string Path = "";
        public string FileName = "";
        public string Format = "";
        public int Width;
        public int Height;
        public long Bytes;
        public double TriggerToCaptureMs;
        public double CaptureMs;
        public double QueueMs;
        public double SaveMs;
        public double TotalMs;
        public bool ClipboardTried;
        public bool ClipboardOk;
        public string ClipboardError = "";
        public string Error = "";
    }

    public interface IScreenCapturer : IDisposable
    {
        string Name { get; }
        CapturedImage Capture(out int width, out int height);
    }

    /// <summary>
    /// Owns a GDI+ bitmap for the encoder thread. DXGI frames are wrapped directly around their pinned BGRA buffer
    /// (zero extra pixel copy); GDI frames own a Bitmap copied out of the HBITMAP.
    /// </summary>
    public sealed class CapturedImage : IDisposable
    {
        public Bitmap Bitmap { get; private set; }
        private GCHandle _pinned;

        public CapturedImage(Bitmap bitmap)
        {
            Bitmap = bitmap;
        }

        public CapturedImage(byte[] bgra32, int width, int height)
        {
            _pinned = GCHandle.Alloc(bgra32, GCHandleType.Pinned);
            try
            {
                Bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, _pinned.AddrOfPinnedObject());
            }
            catch
            {
                _pinned.Free();
                throw;
            }
        }

        public void Dispose()
        {
            if (Bitmap != null) { Bitmap.Dispose(); Bitmap = null; }
            if (_pinned.IsAllocated) _pinned.Free();
        }
    }

    /// <summary>Persistent GDI capture surface for the whole virtual desktop.</summary>
    public sealed class ScreenCapturer : IScreenCapturer
    {
        private IntPtr _screenDc;
        private IntPtr _memDc;
        private IntPtr _bitmap;
        private IntPtr _oldBitmap;
        private int _width;
        private int _height;

        public string Name { get { return "GDI BitBlt"; } }

        public CapturedImage Capture(out int width, out int height)
        {
            Rectangle bounds = Native.GetVirtualScreenBounds();
            EnsureResources(bounds.Width, bounds.Height);
            bool ok = Native.BitBlt(_memDc, 0, 0, _width, _height, _screenDc, bounds.X, bounds.Y,
                                    Native.SRCCOPY | Native.CAPTUREBLT);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                Reset();
                throw new InvalidOperationException("屏幕抓取失败（BitBlt 错误 " + err.ToString(CultureInfo.InvariantCulture) +
                                                    "）。若游戏处于独占全屏，请改用无边框窗口模式。");
            }
            width = _width;
            height = _height;
            // GDI+ copies the pixels out of the HBITMAP, so the capture surface can be reused immediately.
            return new CapturedImage(Image.FromHbitmap(_bitmap));
        }

        private void EnsureResources(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new InvalidOperationException("没有可抓取的屏幕。");
            if (_screenDc == IntPtr.Zero)
            {
                _screenDc = Native.GetDC(IntPtr.Zero);
                if (_screenDc == IntPtr.Zero) throw new InvalidOperationException("无法取得屏幕设备上下文。");
            }
            if (_memDc == IntPtr.Zero)
            {
                _memDc = Native.CreateCompatibleDC(_screenDc);
                if (_memDc == IntPtr.Zero) { Reset(); throw new InvalidOperationException("CreateCompatibleDC 失败。"); }
            }
            if (_bitmap == IntPtr.Zero || _width != width || _height != height)
            {
                ReleaseBitmap();
                _bitmap = Native.CreateCompatibleBitmap(_screenDc, width, height);
                if (_bitmap == IntPtr.Zero) { Reset(); throw new InvalidOperationException("CreateCompatibleBitmap 失败，内存不足？"); }
                _oldBitmap = Native.SelectObject(_memDc, _bitmap);
                _width = width;
                _height = height;
            }
        }

        private void ReleaseBitmap()
        {
            if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
            {
                Native.SelectObject(_memDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }
            if (_bitmap != IntPtr.Zero)
            {
                Native.DeleteObject(_bitmap);
                _bitmap = IntPtr.Zero;
            }
        }

        public void Reset()
        {
            ReleaseBitmap();
            if (_memDc != IntPtr.Zero) { Native.DeleteDC(_memDc); _memDc = IntPtr.Zero; }
            if (_screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
            _width = 0;
            _height = 0;
        }

        public void Dispose() { Reset(); }
    }

    /// <summary>
    /// Two-stage asynchronous pipeline:
    /// hotkey thread -> capture thread (only BitBlt + pixel copy) -> encoder thread (encode, write, clipboard).
    /// The hotkey handler never encodes or touches disk, and a slow PNG encode never delays the next capture.
    /// </summary>
    public sealed class CapturePipeline : IDisposable
    {
        private sealed class Request
        {
            public long TriggerTicks;
            public string Source;
        }

        private sealed class Frame
        {
            public long TriggerTicks;
            public long CapturedAtTicks;
            public DateTime CapturedAt;
            public int Width;
            public int Height;
            public double TriggerToCaptureMs;
            public double CaptureMs;
            public CapturedImage Image;
            public string Backend;
            public string Source;
        }

        private readonly AppConfig _cfg;
        private readonly Action<CaptureResult> _onCompleted;
        private readonly BlockingCollection<Request> _triggers = new BlockingCollection<Request>();
        private readonly BlockingCollection<Frame> _frames = new BlockingCollection<Frame>();
        private readonly Thread _captureThread;
        private readonly Thread _encodeThread;
        private int _pending;
        private volatile bool _disposed;

        public CapturePipeline(AppConfig cfg, Action<CaptureResult> onCompleted)
        {
            _cfg = cfg;
            _onCompleted = onCompleted;
            _captureThread = new Thread(CaptureLoop);
            _captureThread.IsBackground = true;
            _captureThread.Name = "SnapDart.Capture";
            try { _captureThread.Priority = ThreadPriority.AboveNormal; } catch { }
            _encodeThread = new Thread(EncodeLoop);
            _encodeThread.IsBackground = true;
            _encodeThread.Name = "SnapDart.Encode";
            try { _encodeThread.Priority = ThreadPriority.BelowNormal; } catch { }
            try { _encodeThread.SetApartmentState(ApartmentState.STA); } catch { }
            _captureThread.Start();
            _encodeThread.Start();
        }

        public bool Trigger(string source)
        {
            if (_disposed) return false;
            int pending = Interlocked.Increment(ref _pending);
            if (pending > _cfg.max_pending)
            {
                Interlocked.Decrement(ref _pending);
                return false;
            }
            try
            {
                Request request = new Request();
                request.TriggerTicks = Stopwatch.GetTimestamp();
                request.Source = source ?? "";
                _triggers.Add(request);
                return true;
            }
            catch (Exception) { Interlocked.Decrement(ref _pending); return false; }
        }

        private void CaptureLoop()
        {
            try
            {
                using (IScreenCapturer capturer = new AdaptiveScreenCapturer(_cfg))
                {
                    foreach (Request request in _triggers.GetConsumingEnumerable())
                    {
                        long start = Stopwatch.GetTimestamp();
                        DateTime capturedAt = DateTime.Now;
                        CapturedImage image = null;
                        try
                        {
                            int width, height;
                            image = capturer.Capture(out width, out height);
                            long done = Stopwatch.GetTimestamp();
                            Frame frame = new Frame();
                            frame.TriggerTicks = request.TriggerTicks;
                            frame.CapturedAtTicks = done;
                            frame.CapturedAt = capturedAt;
                            frame.Width = width;
                            frame.Height = height;
                            frame.TriggerToCaptureMs = Ms(request.TriggerTicks, start);
                            frame.CaptureMs = Ms(start, done);
                            frame.Image = image;
                            frame.Backend = capturer.Name;
                            frame.Source = request.Source;
                            _frames.Add(frame);
                            image = null; // ownership transferred to the encoder thread
                        }
                        catch (Exception ex)
                        {
                            if (image != null) { try { image.Dispose(); } catch { } }
                            Interlocked.Decrement(ref _pending);
                            if (!_disposed)
                            {
                                CaptureResult failed = new CaptureResult();
                                failed.Ok = false;
                                failed.Error = ex.Message;
                                failed.Source = request.Source;
                                CaptureLogger.Write(_cfg.log_file, failed);
                                Notify(failed);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CaptureResult failed = new CaptureResult();
                failed.Ok = false;
                failed.Error = "抓取线程停止：" + ex.Message;
                CaptureLogger.Write(_cfg.log_file, failed);
                Notify(failed);
            }
            finally
            {
                try { _frames.CompleteAdding(); } catch { }
            }
        }

        private void EncodeLoop()
        {
            try
            {
                foreach (Frame frame in _frames.GetConsumingEnumerable())
                {
                    long encodeStart = Stopwatch.GetTimestamp();
                    CaptureResult result = new CaptureResult();
                    result.Source = frame.Source;
                    result.Width = frame.Width;
                    result.Height = frame.Height;
                    result.Backend = frame.Backend ?? "";
                    result.Format = _cfg.format;
                    result.TriggerToCaptureMs = frame.TriggerToCaptureMs;
                    result.CaptureMs = frame.CaptureMs;
                    result.QueueMs = Ms(frame.CapturedAtTicks, encodeStart);
                    try
                    {
                        Directory.CreateDirectory(_cfg.save_dir);
                        string path = BuildFilePath(_cfg.save_dir, frame.CapturedAt, _cfg.format);
                        result.Path = path;
                        result.FileName = Path.GetFileName(path);
                        EncodeAndSave(frame.Image.Bitmap, path, _cfg.format, _cfg.jpeg_quality);
                        long saved = Stopwatch.GetTimestamp();
                        result.SaveMs = Ms(encodeStart, saved);
                        result.Bytes = new FileInfo(path).Length;
                        result.Ok = true;

                        if (_cfg.clipboard)
                        {
                            result.ClipboardTried = true;
                            string clipError;
                            result.ClipboardOk = TryCopyToClipboard(frame.Image.Bitmap, out clipError);
                            result.ClipboardError = clipError ?? "";
                        }
                        result.TotalMs = Ms(frame.TriggerTicks, Stopwatch.GetTimestamp());
                    }
                    catch (Exception ex)
                    {
                        result.Ok = false;
                        result.Error = ex.Message;
                        result.SaveMs = Ms(encodeStart, Stopwatch.GetTimestamp());
                        result.TotalMs = Ms(frame.TriggerTicks, Stopwatch.GetTimestamp());
                    }

                    if (result.Ok && _cfg.sound)
                    {
                        try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                    }

                    try { frame.Image.Dispose(); } catch { }
                    Interlocked.Decrement(ref _pending);
                    CaptureLogger.Write(_cfg.log_file, result);
                    Notify(result);
                }
            }
            catch (Exception ex)
            {
                CaptureResult failed = new CaptureResult();
                failed.Ok = false;
                failed.Error = "编码线程停止：" + ex.Message;
                CaptureLogger.Write(_cfg.log_file, failed);
                Notify(failed);
            }
        }

        private void Notify(CaptureResult result)
        {
            if (_onCompleted == null) return;
            try { _onCompleted(result); } catch { }
        }

        private static bool TryCopyToClipboard(Bitmap bitmap, out string error)
        {
            error = "";
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    Clipboard.SetImage(bitmap);
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    Thread.Sleep(12);
                }
            }
            return false;
        }

        public static string BuildFilePath(string directory, DateTime capturedAt, string format)
        {
            string ext = format == "png" ? ".png" : ".jpg";
            string stamp = capturedAt.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            string stem = Path.Combine(directory, "SnapDart_" + stamp);
            string path = stem + ext;
            int n = 2;
            while (File.Exists(path))
            {
                path = stem + "_" + n.ToString(CultureInfo.InvariantCulture) + ext;
                n++;
            }
            return path;
        }

        public static void EncodeAndSave(Bitmap bitmap, string path, string format, int jpegQuality)
        {
            string tmp = path + ".tmp";
            try
            {
                using (FileStream stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    EncodeToStream(bitmap, stream, format, jpegQuality);
                }
                File.Move(tmp, path);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        public static void EncodeToStream(Bitmap bitmap, Stream stream, string format, int jpegQuality)
        {
            if (format == "png")
            {
                bitmap.Save(stream, ImageFormat.Png);
                return;
            }
            ImageCodecInfo codec = null;
            foreach (ImageCodecInfo candidate in ImageCodecInfo.GetImageEncoders())
            {
                if (candidate.FormatID == ImageFormat.Jpeg.Guid) { codec = candidate; break; }
            }
            if (codec == null) throw new InvalidOperationException("找不到 JPEG 编码器。");
            using (EncoderParameters parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)jpegQuality);
                bitmap.Save(stream, codec, parameters);
            }
        }

        public static double Ms(long fromTicks, long toTicks)
        {
            return (toTicks - fromTicks) * 1000.0 / Stopwatch.Frequency;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _triggers.CompleteAdding(); } catch { }
            try { if (_captureThread.IsAlive) _captureThread.Join(2000); } catch { }
            try { _frames.CompleteAdding(); } catch { }
            try { if (_encodeThread.IsAlive) _encodeThread.Join(5000); } catch { }
        }
    }

    /// <summary>Append-only JSONL perf log. Logging failures must never break a capture.</summary>
    public static class CaptureLogger
    {
        private static readonly object Gate = new object();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public static void Write(string file, CaptureResult result)
        {
            if (string.IsNullOrEmpty(file) || result == null) return;
            Dictionary<string, object> row = new Dictionary<string, object>();
            row["ts"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            row["ok"] = result.Ok;
            row["source"] = result.Source ?? "";
            if (!string.IsNullOrEmpty(result.Backend)) row["backend"] = result.Backend;
            if (result.Ok)
            {
                row["path"] = result.Path;
                row["file"] = result.FileName;
                row["format"] = result.Format;
                row["width"] = result.Width;
                row["height"] = result.Height;
                row["bytes"] = result.Bytes;
                row["trigger_to_capture_ms"] = Round(result.TriggerToCaptureMs);
                row["capture_ms"] = Round(result.CaptureMs);
                row["queue_ms"] = Round(result.QueueMs);
                row["save_ms"] = Round(result.SaveMs);
                row["total_ms"] = Round(result.TotalMs);
                row["clipboard_tried"] = result.ClipboardTried;
                row["clipboard_ok"] = result.ClipboardOk;
                if (!string.IsNullOrEmpty(result.ClipboardError)) row["clipboard_error"] = result.ClipboardError;
            }
            else
            {
                row["error"] = result.Error ?? "unknown error";
                row["total_ms"] = Round(result.TotalMs);
            }
            WriteLine(file, row);
        }

        public static void WriteEvent(string file, string name)
        {
            WriteEvent(file, name, null);
        }

        public static void WriteEvent(string file, string name, string detail)
        {
            if (string.IsNullOrEmpty(file)) return;
            Dictionary<string, object> row = new Dictionary<string, object>();
            row["ts"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.333", CultureInfo.InvariantCulture);
            row["event"] = name;
            if (!string.IsNullOrEmpty(detail)) row["detail"] = detail;
            WriteLine(file, row);
        }

        private static double Round(double value) { return Math.Round(value, 2); }

        private static void WriteLine(string file, Dictionary<string, object> row)
        {
            lock (Gate)
            {
                try
                {
                    string dir = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(file, Json.Serialize(row) + "\n", new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }
}
