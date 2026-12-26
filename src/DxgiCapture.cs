using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using D3D11Device = SharpDX.Direct3D11.Device;
using DeviceContext = SharpDX.Direct3D11.DeviceContext;
using DxgiDevice = SharpDX.DXGI.Device;
using DxgiResource = SharpDX.DXGI.Resource;
using DxgiSurface = SharpDX.DXGI.Surface;
using DxgiMapFlags = SharpDX.DXGI.MapFlags;

namespace SnapDart
{
    public sealed class CaptureBackendLostException : Exception
    {
        public CaptureBackendLostException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Fast single-monitor capture through DXGI Desktop Duplication (SharpDX).
    /// Captures the latest presented desktop image; on untouched/pointer-only updates it reuses the last frame.
    /// </summary>
    public sealed class DxgiScreenCapturer : IScreenCapturer
    {
        private D3D11Device _device;
        private DeviceContext _context;
        private OutputDuplication _duplication;
        private Texture2D _staging;
        private int _width;
        private int _height;
        private byte[] _latest;
        private bool _hasFrame;
        private bool _disposed;

        public string Name { get { return "DXGI Desktop Duplication"; } }

        public DxgiScreenCapturer(bool singleMonitorOnly)
        {
            try
            {
                Initialize(singleMonitorOnly);
                Prime(700);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Initialize(bool singleMonitorOnly)
        {
            // Same feature levels / flags dxcam uses for its DXGI backend.
            _device = new D3D11Device(DriverType.Hardware, DeviceCreationFlags.None, new[]
            {
                FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0
            });
            _context = _device.ImmediateContext;

            using (DxgiDevice dxgiDevice = _device.QueryInterface<DxgiDevice>())
            using (Adapter adapter = dxgiDevice.Adapter)
            {
                int outputCount = adapter.GetOutputCount();
                if (outputCount < 1) throw new NotSupportedException("没有可用的显示输出。");
                if (singleMonitorOnly && outputCount != 1)
                    throw new NotSupportedException("检测到 " + outputCount + " 个显示器；auto 模式改用可截整张虚拟桌面的 GDI 后端。");

                using (Output output = adapter.GetOutput(0))
                {
                    OutputDescription description = output.Description;
                    if (description.Rotation != DisplayModeRotation.Identity)
                        throw new NotSupportedException("当前显示方向不是横屏，DXGI 后端暂不处理旋转。");
                    _width = description.DesktopBounds.Right - description.DesktopBounds.Left;
                    _height = description.DesktopBounds.Bottom - description.DesktopBounds.Top;
                    if (_width <= 0 || _height <= 0) throw new NotSupportedException("显示输出尺寸无效。");

                    using (Output1 output1 = output.QueryInterface<Output1>())
                    {
                        try
                        {
                            using (Output5 output5 = output.QueryInterface<Output5>())
                            {
                                _duplication = output5.DuplicateOutput1(_device, 0, 1, new[] { Format.B8G8R8A8_UNorm });
                            }
                        }
                        catch (Exception)
                        {
                            _duplication = output1.DuplicateOutput(_device);
                        }
                    }
                }
            }

            if (_duplication == null) throw new InvalidOperationException("DuplicateOutput 返回了空对象。");
            Texture2DDescription stagingDescription = new Texture2DDescription
            {
                Width = _width,
                Height = _height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                BindFlags = BindFlags.None,
                CpuAccessFlags = CpuAccessFlags.Read,
                OptionFlags = ResourceOptionFlags.None
            };
            _staging = new Texture2D(_device, stagingDescription);
            _latest = new byte[_width * _height * 4];
        }

        private enum AcquireOutcome { GotDesktopFrame, Timeout, PointerOnly }

        private AcquireOutcome Acquire(int timeoutMs)
        {
            OutputDuplicateFrameInformation info;
            DxgiResource resource;
            try
            {
                _duplication.AcquireNextFrame(timeoutMs, out info, out resource);
            }
            catch (SharpDXException ex)
            {
                if (ex.ResultCode.Code == SharpDX.DXGI.ResultCode.WaitTimeout.Result.Code)
                    return AcquireOutcome.Timeout;
                throw new CaptureBackendLostException("DXGI 画面获取中断：" + ex.Message, ex);
            }

            try
            {
                using (resource)
                {
                    bool hasDesktopUpdate = info.AccumulatedFrames > 0 || info.LastPresentTime != 0;
                    if (!hasDesktopUpdate) return AcquireOutcome.PointerOnly;

                    using (Texture2D texture = resource.QueryInterface<Texture2D>())
                    {
                        // SharpDX argument order is (source, destination) - verified against SharpDX 4.2.
                        _context.CopyResource(texture, _staging);
                        _context.Flush();
                    }
                    using (DxgiSurface surface = _staging.QueryInterface<DxgiSurface>())
                    {
                        DataRectangle rect = surface.Map(DxgiMapFlags.Read);
                        try
                        {
                            byte[] fresh = new byte[_width * _height * 4];
                            int stride = _width * 4;
                            for (int y = 0; y < _height; y++)
                            {
                                Marshal.Copy(IntPtr.Add(rect.DataPointer, y * rect.Pitch), fresh, y * stride, stride);
                            }
                            _latest = fresh; // swap reference; any frame still held by the encoder keeps the old array alive
                            _hasFrame = true;
                        }
                        finally
                        {
                            surface.Unmap();
                        }
                    }
                }
            }
            catch (CaptureBackendLostException) { throw; }
            catch (SharpDXException ex)
            {
                throw new CaptureBackendLostException("DXGI 帧处理失败：" + ex.Message, ex);
            }
            finally
            {
                try { _duplication.ReleaseFrame(); } catch { }
            }
            return AcquireOutcome.GotDesktopFrame;
        }

        private void Prime(int milliseconds)
        {
            long deadline = Stopwatch.GetTimestamp() + (long)(milliseconds / 1000.0 * Stopwatch.Frequency);
            while (!_hasFrame)
            {
                int remainingMs = (int)Math.Max(1, (deadline - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency);
                AcquireOutcome outcome = Acquire(Math.Min(120, remainingMs));
                if (outcome == AcquireOutcome.GotDesktopFrame) return;
                if (Stopwatch.GetTimestamp() >= deadline) return;
                if (outcome == AcquireOutcome.PointerOnly) Thread.Sleep(1);
            }
        }

        public CapturedImage Capture(out int width, out int height)
        {
            if (_disposed) throw new ObjectDisposedException("DxgiScreenCapturer");
            width = _width;
            height = _height;

            if (!_hasFrame)
            {
                // The first frames after DuplicateOutput can be pointer-only; wait briefly for a real desktop present.
                long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
                while (!_hasFrame)
                {
                    AcquireOutcome outcome = Acquire(120);
                    if (outcome == AcquireOutcome.GotDesktopFrame) break;
                    if (Stopwatch.GetTimestamp() >= deadline)
                        throw new InvalidOperationException("DXGI 还没收到第一帧桌面画面；可以试 GDI 后端。");
                    if (outcome == AcquireOutcome.PointerOnly) Thread.Sleep(1);
                }
            }
            else
            {
                // 0 ms: take a newer frame if present, otherwise reuse the last valid desktop frame.
                AcquireOutcome outcome = Acquire(0);
                if (outcome == AcquireOutcome.GotDesktopFrame) return new CapturedImage(_latest, _width, _height);
            }

            byte[] copy = new byte[_latest.Length];
            System.Buffer.BlockCopy(_latest, 0, copy, 0, _latest.Length);
            return new CapturedImage(copy, _width, _height);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_staging != null) _staging.Dispose(); } catch { }
            try { if (_duplication != null) _duplication.Dispose(); } catch { }
            try { if (_context != null) _context.Dispose(); } catch { }
            try { if (_device != null) _device.Dispose(); } catch { }
            _staging = null;
            _duplication = null;
            _context = null;
            _device = null;
            _latest = null;
        }
    }

    /// <summary>Chooses the capture backend from config and falls back from DXGI to GDI if it is unavailable/lost.</summary>
    public sealed class AdaptiveScreenCapturer : IScreenCapturer
    {
        private IScreenCapturer _inner;
        private readonly string _preference;
        private readonly string _logFile;

        public AdaptiveScreenCapturer(AppConfig cfg)
        {
            _preference = cfg.backend;
            _logFile = cfg.log_file;
            if (_preference == "gdi")
            {
                _inner = new ScreenCapturer();
                return;
            }
            try
            {
                _inner = new DxgiScreenCapturer(_preference == "auto");
            }
            catch (Exception ex)
            {
                CaptureLogger.WriteEvent(_logFile, "dxgi_unavailable_fallback_gdi", _preference + ": " + ex.Message);
                _inner = new ScreenCapturer();
            }
        }

        public string Name { get { return _inner.Name; } }

        public CapturedImage Capture(out int width, out int height)
        {
            if (_inner is DxgiScreenCapturer)
            {
                try
                {
                    return _inner.Capture(out width, out height);
                }
                catch (Exception ex)
                {
                    CaptureLogger.WriteEvent(_logFile, "dxgi_lost_fallback_gdi", ex.Message);
                    try { _inner.Dispose(); } catch { }
                    _inner = new ScreenCapturer();
                }
            }
            return _inner.Capture(out width, out height);
        }

        public void Dispose()
        {
            try { if (_inner != null) _inner.Dispose(); } catch { }
        }
    }
}
