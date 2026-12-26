using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace SnapDart
{
    /// <summary>Synthetic steady-state benchmark: N x (raw GDI capture + encode to memory).</summary>
    public static class Benchmark
    {
        private static double Median(List<double> values)
        {
            List<double> sorted = new List<double>(values);
            sorted.Sort();
            int n = sorted.Count;
            if (n == 0) return 0;
            if (n % 2 == 1) return sorted[n / 2];
            return (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;
        }

        private static double Percentile(List<double> values, double percentile)
        {
            List<double> sorted = new List<double>(values);
            sorted.Sort();
            if (sorted.Count == 0) return 0;
            int index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
            if (index < 0) index = 0;
            if (index >= sorted.Count) index = sorted.Count - 1;
            return sorted[index];
        }

        private static Dictionary<string, object> Summarize(List<double> values)
        {
            double sum = 0;
            foreach (double v in values) sum += v;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["min"] = Math.Round(Min(values), 2);
            d["mean"] = Math.Round(sum / Math.Max(1, values.Count), 2);
            d["p50"] = Math.Round(Median(values), 2);
            d["p95"] = Math.Round(Percentile(values, 0.95), 2);
            d["max"] = Math.Round(Max(values), 2);
            return d;
        }

        private static double Min(List<double> values)
        {
            double m = double.MaxValue;
            foreach (double v in values) if (v < m) m = v;
            return m == double.MaxValue ? 0 : m;
        }

        private static double Max(List<double> values)
        {
            double m = 0;
            foreach (double v in values) if (v > m) m = v;
            return m;
        }

        public static int Run(AppConfig cfg, int iterations, string format, string reportPath)
        {
            if (format == null) format = cfg.format;
            List<double> capture = new List<double>();
            List<double> encode = new List<double>();
            List<double> total = new List<double>();
            List<long> sizes = new List<long>();
            int width = 0, height = 0;
            long firstCaptureTicks = 0, totalElapsedTicks = 0;
            string backendName = "";

            using (IScreenCapturer capturer = new AdaptiveScreenCapturer(cfg))
            {
                backendName = capturer.Name;
                // warm up GDI paths / JPEG codec lookup; not part of the reported percentiles
                {
                    int w0, h0;
                    CapturedImage warm = capturer.Capture(out w0, out h0);
                    using (MemoryStream ms = new MemoryStream()) CapturePipeline.EncodeToStream(warm.Bitmap, ms, format, cfg.jpeg_quality);
                    warm.Dispose();
                }
                long allStart = Stopwatch.GetTimestamp();
                for (int i = 0; i < iterations; i++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    CapturedImage image = capturer.Capture(out width, out height);
                    long t1 = Stopwatch.GetTimestamp();
                    long size;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        CapturePipeline.EncodeToStream(image.Bitmap, ms, format, cfg.jpeg_quality);
                        size = ms.Length;
                    }
                    long t2 = Stopwatch.GetTimestamp();
                    image.Dispose();
                    capture.Add(CapturePipeline.Ms(t0, t1));
                    encode.Add(CapturePipeline.Ms(t1, t2));
                    total.Add(CapturePipeline.Ms(t0, t2));
                    sizes.Add(size);
                    if (i == 0) firstCaptureTicks = t0;
                }
                totalElapsedTicks = Stopwatch.GetTimestamp() - allStart;
                if (firstCaptureTicks == 0) firstCaptureTicks = allStart;
            }

            double meanSize = 0;
            foreach (long s in sizes) meanSize += s;
            meanSize /= Math.Max(1, sizes.Count);

            Dictionary<string, object> report = new Dictionary<string, object>();
            report["tool"] = "SnapDart";
            report["version"] = Program.Version;
            report["timestamp"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            report["format"] = format;
            report["backend"] = backendName;
            report["jpeg_quality"] = cfg.jpeg_quality;
            report["width"] = width;
            report["height"] = height;
            report["iterations"] = iterations;
            report["warmup_excluded"] = true;
            report["capture_ms"] = Summarize(capture);
            report["encode_ms"] = Summarize(encode);
            report["capture_plus_encode_ms"] = Summarize(total);
            report["output_bytes_mean"] = Math.Round(meanSize, 1);
            report["output_bytes_min"] = MinLong(sizes);
            report["output_bytes_max"] = MaxLong(sizes);
            report["cpu_logical_processors"] = Environment.ProcessorCount;
            report["os"] = Environment.OSVersion.VersionString;

            Console.WriteLine("SnapDart benchmark [" + backendName + "] (" + format + ", " + width + " x " + height + ", n=" + iterations + ", warm-up excluded)");
            Console.WriteLine("  capture ms   : " + Describe(Summarize(capture)));
            Console.WriteLine("  encode ms    : " + Describe(Summarize(encode)));
            Console.WriteLine("  total ms     : " + Describe(Summarize(total)));
            Console.WriteLine("  output bytes : mean " + Math.Round(meanSize) + ", min " + MinLong(sizes) + ", max " + MaxLong(sizes));

            if (!string.IsNullOrEmpty(reportPath))
            {
                try
                {
                    string dir = Path.GetDirectoryName(reportPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    File.WriteAllText(reportPath, js.Serialize(report), new UTF8Encoding(false));
                    Console.WriteLine("  report       : " + Path.GetFullPath(reportPath));
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("cannot write report: " + ex.Message);
                    return 1;
                }
            }
            return 0;
        }

        private static long MinLong(List<long> values)
        {
            long m = long.MaxValue;
            foreach (long v in values) if (v < m) m = v;
            return m == long.MaxValue ? 0 : m;
        }

        private static long MaxLong(List<long> values)
        {
            long m = 0;
            foreach (long v in values) if (v > m) m = v;
            return m;
        }

        private static string Describe(Dictionary<string, object> s)
        {
            return "min " + s["min"] + " | mean " + s["mean"] + " | p50 " + s["p50"] +
                   " | p95 " + s["p95"] + " | max " + s["max"];
        }
    }
}
