using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmrTweak.Modules
{
    public sealed class SystemMetricsSnapshot
    {
        public DateTime CapturedAt { get; set; }
        public double FreeDiskGb { get; set; }
        public int ProcessCount { get; set; }
        public double UsedRamGb { get; set; }
        public double TotalRamGb { get; set; }
        public double RamUsagePercent { get; set; }
        public int StartupAppCount { get; set; }
        public double BestDnsMs { get; set; }
        public string BestDnsName { get; set; }

        public SystemMetricsSnapshot()
        {
            CapturedAt = DateTime.Now;
            BestDnsName = string.Empty;
        }

        public static SystemMetricsSnapshot Capture(double bestDnsMs, string bestDnsName)
        {
            SystemMetricsSnapshot snapshot = new SystemMetricsSnapshot();
            snapshot.CapturedAt = DateTime.Now;
            snapshot.BestDnsMs = bestDnsMs;
            snapshot.BestDnsName = string.IsNullOrEmpty(bestDnsName) ? "-" : bestDnsName;

            try
            {
                DriveInfo drive = new DriveInfo("C");
                if (drive.IsReady)
                {
                    snapshot.FreeDiskGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 2);
                }
            }
            catch
            {
                snapshot.FreeDiskGb = 0.0;
            }

            try
            {
                Process[] processes = Process.GetProcesses();
                snapshot.ProcessCount = processes.Length;
                for (int i = 0; i < processes.Length; i++)
                {
                    try
                    {
                        processes[i].Dispose();
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                snapshot.ProcessCount = 0;
            }

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem"))
                {
                    using (ManagementObjectCollection results = searcher.Get())
                    {
                        foreach (ManagementBaseObject obj in results)
                        {
                            try
                            {
                                double totalKb = Convert.ToDouble(obj["TotalVisibleMemorySize"], CultureInfo.InvariantCulture);
                                double freeKb = Convert.ToDouble(obj["FreePhysicalMemory"], CultureInfo.InvariantCulture);
                                double usedKb = totalKb - freeKb;
                                if (usedKb < 0.0)
                                {
                                    usedKb = 0.0;
                                }

                                snapshot.TotalRamGb = Math.Round(totalKb / (1024.0 * 1024.0), 2);
                                snapshot.UsedRamGb = Math.Round(usedKb / (1024.0 * 1024.0), 2);
                                snapshot.RamUsagePercent = totalKb > 0.0 ? Math.Round((usedKb / totalKb) * 100.0, 1) : 0.0;
                                break;
                            }
                            finally
                            {
                                IDisposable disp = obj as IDisposable;
                                if (disp != null)
                                {
                                    disp.Dispose();
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                snapshot.TotalRamGb = 0.0;
                snapshot.UsedRamGb = 0.0;
                snapshot.RamUsagePercent = 0.0;
            }

            try
            {
                snapshot.StartupAppCount = StartupBloatManager.ScanStartupItems().Count;
            }
            catch
            {
                snapshot.StartupAppCount = 0;
            }

            return snapshot;
        }

        public static string BuildMarkdownReport(SystemMetricsSnapshot before, SystemMetricsSnapshot after, bool isEnglish)
        {
            SystemMetricsSnapshot b = before != null ? before : new SystemMetricsSnapshot();
            SystemMetricsSnapshot a = after != null ? after : new SystemMetricsSnapshot();

            StringBuilder sb = new StringBuilder();
            if (isEnglish)
            {
                sb.AppendLine("# EmrTweak Optimization Report");
                sb.AppendLine();
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "- **Before:** {0:yyyy-MM-dd HH:mm:ss}", b.CapturedAt));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "- **After:** {0:yyyy-MM-dd HH:mm:ss}", a.CapturedAt));
                sb.AppendLine();
                sb.AppendLine("| Metric | Before | After | Delta |");
                sb.AppendLine("| :--- | ---: | ---: | ---: |");
            }
            else
            {
                sb.AppendLine("# EmrTweak Optimizasyon Raporu");
                sb.AppendLine();
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "- **Önce:** {0:yyyy-MM-dd HH:mm:ss}", b.CapturedAt));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "- **Sonra:** {0:yyyy-MM-dd HH:mm:ss}", a.CapturedAt));
                sb.AppendLine();
                sb.AppendLine("| Metrik | Önce | Sonra | Fark |");
                sb.AppendLine("| :--- | ---: | ---: | ---: |");
            }

            double diskDelta = a.FreeDiskGb - b.FreeDiskGb;
            int procDelta = a.ProcessCount - b.ProcessCount;
            double ramGbDelta = a.UsedRamGb - b.UsedRamGb;
            double ramPctDelta = a.RamUsagePercent - b.RamUsagePercent;
            int startupDelta = a.StartupAppCount - b.StartupAppCount;

            string diskLabel = isEnglish ? "Free Disk (C:)" : "Boş Disk (C:)";
            string procLabel = isEnglish ? "Running Processes" : "Çalışan İşlemler";
            string ramLabel = isEnglish ? "RAM Usage" : "RAM Kullanımı";
            string startupLabel = isEnglish ? "Startup Apps" : "Başlangıç Uygulamaları";
            string dnsLabel = isEnglish ? "Best DNS" : "En İyi DNS";

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1:0.00} GB | {2:0.00} GB | {3} GB |",
                diskLabel,
                b.FreeDiskGb,
                a.FreeDiskGb,
                FormatSignedDouble(diskDelta, "0.00")));

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1} | {2} | {3} |",
                procLabel,
                b.ProcessCount,
                a.ProcessCount,
                FormatSignedInt(procDelta)));

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1:0.00}/{2:0.00} GB ({3:0.0}%) | {4:0.00}/{5:0.00} GB ({6:0.0}%) | {7} GB ({8}%) |",
                ramLabel,
                b.UsedRamGb,
                b.TotalRamGb,
                b.RamUsagePercent,
                a.UsedRamGb,
                a.TotalRamGb,
                a.RamUsagePercent,
                FormatSignedDouble(ramGbDelta, "0.00"),
                FormatSignedDouble(ramPctDelta, "0.0")));

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1} | {2} | {3} |",
                startupLabel,
                b.StartupAppCount,
                a.StartupAppCount,
                FormatSignedInt(startupDelta)));

            string dnsBeforeText = FormatDnsDisplay(b.BestDnsMs, b.BestDnsName);
            string dnsAfterText = FormatDnsDisplay(a.BestDnsMs, a.BestDnsName);
            string dnsDeltaText = "-";
            if (b.BestDnsMs > 0.0 && a.BestDnsMs > 0.0 && b.BestDnsMs < 9000.0 && a.BestDnsMs < 9000.0)
            {
                dnsDeltaText = string.Format(CultureInfo.InvariantCulture, "{0} ms", FormatSignedDouble(a.BestDnsMs - b.BestDnsMs, "0.0"));
            }

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1} | {2} | {3} |",
                dnsLabel,
                dnsBeforeText,
                dnsAfterText,
                dnsDeltaText));

            return sb.ToString();
        }

        public static string SaveComparisonPng(SystemMetricsSnapshot before, SystemMetricsSnapshot after, bool isEnglish, string outputPath)
        {
            if (string.IsNullOrEmpty(outputPath))
            {
                throw new ArgumentException("outputPath cannot be empty.", "outputPath");
            }

            SystemMetricsSnapshot b = before != null ? before : new SystemMetricsSnapshot();
            SystemMetricsSnapshot a = after != null ? after : new SystemMetricsSnapshot();

            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                RenderCardToPng(b, a, isEnglish, outputPath);
                return outputPath;
            }

            Exception renderException = null;
            Thread staThread = new Thread(delegate()
            {
                try
                {
                    RenderCardToPng(b, a, isEnglish, outputPath);
                }
                catch (Exception ex)
                {
                    renderException = ex;
                }
            });
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.IsBackground = true;
            staThread.Start();
            staThread.Join();

            if (renderException != null)
            {
                throw new InvalidOperationException("Failed to render comparison PNG.", renderException);
            }

            return outputPath;
        }

        private static void RenderCardToPng(SystemMetricsSnapshot b, SystemMetricsSnapshot a, bool isEnglish, string outputPath)
        {
            const int width = 900;
            const int height = 480;

            Brush bgBrush = CreateFrozenBrush(13, 17, 23);         // #0D1117
            Brush cardBrush = CreateFrozenBrush(22, 27, 34);       // #161B22
            Brush borderBrush = CreateFrozenBrush(48, 54, 61);     // #30363D
            Brush dividerBrush = CreateFrozenBrush(33, 38, 45);    // #21262D
            Brush accentBrush = CreateFrozenBrush(52, 211, 153);   // #34D399
            Brush negativeBrush = CreateFrozenBrush(248, 113, 113);// #F87171
            Brush titleBrush = CreateFrozenBrush(240, 246, 252);   // #F0F6FC
            Brush textBrush = CreateFrozenBrush(201, 209, 217);    // #C9D1D9
            Brush mutedBrush = CreateFrozenBrush(139, 148, 158);   // #8B949E
            Brush badgeBgBrush = CreateFrozenBrush(20, 48, 38);

            Pen borderPen = new Pen(borderBrush, 1.0);
            borderPen.Freeze();
            Pen dividerPen = new Pen(dividerBrush, 1.0);
            dividerPen.Freeze();

            Typeface boldFont = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            Typeface semiBoldFont = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            Typeface regularFont = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                // Background canvas
                dc.DrawRectangle(bgBrush, null, new Rect(0, 0, width, height));

                // Top accent bar
                dc.DrawRectangle(accentBrush, null, new Rect(0, 0, width, 4));

                // Header
                DrawText(dc, "EMR TWEAK", boldFont, 24, titleBrush, 36, 26);

                string subtitle = isEnglish ? "Before & After Optimization Summary" : "Önce & Sonra Optimizasyon Özeti";
                DrawText(dc, subtitle, regularFont, 14, mutedBrush, 36, 58);

                // Badge on top right
                Rect badgeRect = new Rect(width - 226, 28, 190, 32);
                dc.DrawRoundedRectangle(badgeBgBrush, new Pen(accentBrush, 1.0), badgeRect, 6, 6);
                string timestampText = a.CapturedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                DrawText(dc, timestampText, semiBoldFont, 13, accentBrush, width - 208, 35);

                // Main table card
                Rect cardRect = new Rect(36, 94, width - 72, 336);
                dc.DrawRoundedRectangle(cardBrush, borderPen, cardRect, 12, 12);

                // Column X positions
                double colMetric = 60;
                double colBefore = 330;
                double colAfter = 530;
                double colDelta = 710;

                // Table header row
                string hMetric = isEnglish ? "METRIC" : "METRİK";
                string hBefore = isEnglish ? "BEFORE" : "ÖNCE";
                string hAfter = isEnglish ? "AFTER" : "SONRA";
                string hDelta = isEnglish ? "DELTA" : "FARK";

                DrawText(dc, hMetric, semiBoldFont, 12, mutedBrush, colMetric, 114);
                DrawText(dc, hBefore, semiBoldFont, 12, mutedBrush, colBefore, 114);
                DrawText(dc, hAfter, semiBoldFont, 12, mutedBrush, colAfter, 114);
                DrawText(dc, hDelta, semiBoldFont, 12, mutedBrush, colDelta, 114);

                dc.DrawLine(dividerPen, new Point(52, 142), new Point(width - 52, 142));

                // Rows data
                double diskDelta = a.FreeDiskGb - b.FreeDiskGb;
                int procDelta = a.ProcessCount - b.ProcessCount;
                double ramDelta = a.UsedRamGb - b.UsedRamGb;
                int startupDelta = a.StartupAppCount - b.StartupAppCount;
                bool hasDnsDelta = b.BestDnsMs > 0.0 && a.BestDnsMs > 0.0 && b.BestDnsMs < 9000.0 && a.BestDnsMs < 9000.0;
                double dnsDelta = hasDnsDelta ? (a.BestDnsMs - b.BestDnsMs) : 0.0;

                string[] labels = new string[]
                {
                    isEnglish ? "Free Disk (C:)" : "Boş Disk (C:)",
                    isEnglish ? "Running Processes" : "Çalışan İşlemler",
                    isEnglish ? "RAM Usage" : "RAM Kullanımı",
                    isEnglish ? "Startup Apps" : "Başlangıç Uygulamaları",
                    isEnglish ? "Best DNS Latency" : "En İyi DNS Gecikmesi"
                };

                string[] beforeVals = new string[]
                {
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", b.FreeDiskGb),
                    b.ProcessCount.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB ({1:0.0}%)", b.UsedRamGb, b.RamUsagePercent),
                    b.StartupAppCount.ToString(CultureInfo.InvariantCulture),
                    FormatDnsDisplay(b.BestDnsMs, b.BestDnsName)
                };

                string[] afterVals = new string[]
                {
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", a.FreeDiskGb),
                    a.ProcessCount.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB ({1:0.0}%)", a.UsedRamGb, a.RamUsagePercent),
                    a.StartupAppCount.ToString(CultureInfo.InvariantCulture),
                    FormatDnsDisplay(a.BestDnsMs, a.BestDnsName)
                };

                string[] deltaVals = new string[]
                {
                    string.Format(CultureInfo.InvariantCulture, "{0} GB", FormatSignedDouble(diskDelta, "0.00")),
                    FormatSignedInt(procDelta),
                    string.Format(CultureInfo.InvariantCulture, "{0} GB", FormatSignedDouble(ramDelta, "0.00")),
                    FormatSignedInt(startupDelta),
                    hasDnsDelta ? string.Format(CultureInfo.InvariantCulture, "{0} ms", FormatSignedDouble(dnsDelta, "0.0")) : "-"
                };

                // Positive improvement indicators:
                // 0: disk higher is better (>0)
                // 1: processes lower is better (<0)
                // 2: RAM lower is better (<0)
                // 3: startup lower is better (<0)
                // 4: DNS lower is better (<0)
                int[] sentiment = new int[]
                {
                    diskDelta > 0.005 ? 1 : (diskDelta < -0.005 ? -1 : 0),
                    procDelta < 0 ? 1 : (procDelta > 0 ? -1 : 0),
                    ramDelta < -0.005 ? 1 : (ramDelta > 0.005 ? -1 : 0),
                    startupDelta < 0 ? 1 : (startupDelta > 0 ? -1 : 0),
                    hasDnsDelta ? (dnsDelta < -0.05 ? 1 : (dnsDelta > 0.05 ? -1 : 0)) : 0
                };

                double rowStartY = 158;
                double rowHeight = 54;

                for (int i = 0; i < labels.Length; i++)
                {
                    double y = rowStartY + (i * rowHeight);
                    DrawText(dc, labels[i], semiBoldFont, 15, titleBrush, colMetric, y);
                    DrawText(dc, beforeVals[i], regularFont, 14, mutedBrush, colBefore, y + 1);
                    DrawText(dc, afterVals[i], semiBoldFont, 14, textBrush, colAfter, y + 1);

                    Brush deltaColor = mutedBrush;
                    if (sentiment[i] > 0)
                    {
                        deltaColor = accentBrush;
                    }
                    else if (sentiment[i] < 0)
                    {
                        deltaColor = negativeBrush;
                    }

                    DrawText(dc, deltaVals[i], boldFont, 15, deltaColor, colDelta, y);

                    if (i < labels.Length - 1)
                    {
                        double lineY = y + 38;
                        dc.DrawLine(dividerPen, new Point(52, lineY), new Point(width - 52, lineY));
                    }
                }

                // Footer
                string footerLeft = isEnglish ? "Generated by EmrTweak — Windows Optimization Utility" : "EmrTweak tarafından oluşturuldu — Windows Optimizasyon Aracı";
                DrawText(dc, footerLeft, regularFont, 12, mutedBrush, 36, 444);
                DrawText(dc, "github.com/halilemret/emr-tweak", semiBoldFont, 12, accentBrush, width - 234, 444);
            }

            RenderTargetBitmap rtb = new RenderTargetBitmap(width, height, 96.0, 96.0, PixelFormats.Pbgra32);
            rtb.Render(visual);

            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));

            using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                encoder.Save(fs);
            }
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static void DrawText(DrawingContext dc, string text, Typeface typeface, double fontSize, Brush brush, double x, double y)
        {
#pragma warning disable 618
            FormattedText ft = new FormattedText(
                text != null ? text : string.Empty,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                brush);
#pragma warning restore 618
            dc.DrawText(ft, new Point(x, y));
        }

        private static string FormatSignedDouble(double value, string format)
        {
            if (Math.Abs(value) < 0.0001)
            {
                return (0.0).ToString(format, CultureInfo.InvariantCulture);
            }
            string prefix = value > 0.0 ? "+" : string.Empty;
            return prefix + value.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string FormatSignedInt(int value)
        {
            if (value == 0)
            {
                return "0";
            }
            string prefix = value > 0 ? "+" : string.Empty;
            return prefix + value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatDnsDisplay(double ms, string name)
        {
            if (ms <= 0.0 || ms >= 9000.0)
            {
                return "-";
            }
            if (string.IsNullOrEmpty(name) || name == "-")
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms", ms);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms ({1})", ms, name);
        }
    }
}
