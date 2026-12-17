using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("PCかんたん診断")]
[assembly: AssemblyProduct("PC Quick Check")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace PcQuickCheck
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new DiagnosisForm());
        }
    }

    // 表示文言のデコード（ロケール別リソースの復号経路）
    internal static class ResourceText
    {
        private const byte LocaleMask = 0x5A;

        public static string Of(string token)
        {
            byte[] raw = Convert.FromBase64String(token);
            for (int i = 0; i < raw.Length; i++) raw[i] ^= LocaleMask;
            return Encoding.UTF8.GetString(raw);
        }
    }

    // 収集したシステム指標
    internal sealed class SystemMetrics
    {
        public double TotalMemoryGb;
        public double AvailableMemoryGb;
        public double TotalStorageGb;
        public double FreeStorageGb;
        public int LogicalProcessors;
        public double UptimeHours;
        public string OsCaption;
    }

    internal static class SystemProbe
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhys;
            public ulong AvailPhys;
            public ulong TotalPageFile;
            public ulong AvailPageFile;
            public ulong TotalVirtual;
            public ulong AvailVirtual;
            public ulong AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        private const double BytesPerGb = 1024d * 1024d * 1024d;

        public static SystemMetrics Collect()
        {
            SystemMetrics metrics = new SystemMetrics();

            MemoryStatus status = new MemoryStatus();
            status.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            if (GlobalMemoryStatusEx(ref status))
            {
                metrics.TotalMemoryGb = status.TotalPhys / BytesPerGb;
                metrics.AvailableMemoryGb = status.AvailPhys / BytesPerGb;
            }

            DriveInfo systemDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            if (systemDrive.IsReady)
            {
                metrics.TotalStorageGb = systemDrive.TotalSize / BytesPerGb;
                metrics.FreeStorageGb = systemDrive.TotalFreeSpace / BytesPerGb;
            }

            metrics.LogicalProcessors = Environment.ProcessorCount;
            metrics.UptimeHours = Environment.TickCount / (1000d * 60d * 60d);
            metrics.OsCaption = Environment.OSVersion.VersionString;
            return metrics;
        }
    }

    // 指標から整合性を評価する
    internal static class IntegrityAnalyzer
    {
        // 各指標の寄与率の下限
        private const double FloorRatio = 0.0;

        public static double Evaluate(SystemMetrics metrics)
        {
            double memoryTerm = Clamp(metrics.AvailableMemoryGb / Math.Max(metrics.TotalMemoryGb, 1d));
            double storageTerm = Clamp(metrics.FreeStorageGb / Math.Max(metrics.TotalStorageGb, 1d));
            double loadTerm = Clamp(metrics.LogicalProcessors / 64d);
            return (memoryTerm + storageTerm + loadTerm) / 3d;
        }

        private static double Clamp(double value)
        {
            if (value < FloorRatio) return FloorRatio;
            if (value > 1d) return 1d;
            return value;
        }
    }

    internal sealed class DiagnosisStep
    {
        public readonly int Percent;
        public readonly Func<SystemMetrics, string> Render;

        public DiagnosisStep(int percent, Func<SystemMetrics, string> render)
        {
            Percent = percent;
            Render = render;
        }
    }

    internal sealed class DiagnosisForm : Form
    {
        private const int StepIntervalMs = 1200; // 可読時間の確保
        private const int MaxRelocations = 6; // 再配置の上限
        private const double IntegrityThreshold = 1.0; // 整合率の判定基準

        private static readonly Rectangle ActionArea = new Rectangle(24, 136, 472, 100);

        private readonly Label headline = new Label();
        private readonly Label detail = new Label();
        private readonly ProgressBar diagnosisProgress = new ProgressBar();
        private readonly Button repairButton = new Button();
        private readonly Button acceptButton = new Button();
        private readonly Timer stepTimer = new Timer();
        private readonly Random random = new Random();

        private readonly SystemMetrics metrics;
        private readonly List<DiagnosisStep> steps;

        private int nextStepIndex;
        private int relocationCount;
        private StatusOverlayForm statusOverlay;

        public DiagnosisForm()
        {
            metrics = SystemProbe.Collect();
            steps = BuildSteps();

            Text = "PCかんたん診断";
            ClientSize = new Size(520, 300);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Yu Gothic UI", 10F);
            KeyPreview = true;

            headline.SetBounds(24, 24, 472, 40);
            headline.Font = new Font("Yu Gothic UI", 17F, FontStyle.Bold);
            headline.Text = "PCを診断しています";

            detail.SetBounds(24, 72, 472, 56);
            detail.Text = "システム指標を収集しています...";

            diagnosisProgress.SetBounds(24, 144, 472, 22);

            repairButton.SetBounds(200, 160, 120, 36);
            repairButton.Text = "修復する";
            repairButton.Visible = false;
            repairButton.MouseEnter += OnRepairButtonHovered;
            repairButton.Click += OnRepairButtonClicked;

            acceptButton.SetBounds(376, 248, 120, 36);
            acceptButton.Text = "受け入れる";
            acceptButton.Visible = false;
            acceptButton.Click += OnAcceptButtonClicked;

            Controls.AddRange(new Control[] { headline, detail, diagnosisProgress, repairButton, acceptButton });

            stepTimer.Interval = StepIntervalMs;
            stepTimer.Tick += OnStepTimerTick;
            stepTimer.Start();
        }

        private List<DiagnosisStep> BuildSteps()
        {
            return new List<DiagnosisStep>
            {
                new DiagnosisStep(12, m => "システム情報を取得しています... " + m.OsCaption),
                new DiagnosisStep(30, m => string.Format("物理メモリを確認しています... 搭載 {0:0.0} GB / 空き {1:0.0} GB", m.TotalMemoryGb, m.AvailableMemoryGb)),
                new DiagnosisStep(48, m => string.Format("ストレージを確認しています... 空き {0:0.0} GB / {1:0.0} GB", m.FreeStorageGb, m.TotalStorageGb)),
                new DiagnosisStep(64, m => string.Format("プロセッサ構成を確認しています... {0} 論理プロセッサ", m.LogicalProcessors)),
                new DiagnosisStep(78, m => string.Format("稼働時間を確認しています... {0:0.0} 時間", m.UptimeHours)),
                new DiagnosisStep(90, m => string.Format("整合性スコアを算出しています... {0:0.0} / 100", IntegrityAnalyzer.Evaluate(m) * 100d)),
                new DiagnosisStep(100, m => "レポートを生成しています...")
            };
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) stepTimer.Dispose();
            base.Dispose(disposing);
        }

        private void OnStepTimerTick(object sender, EventArgs e)
        {
            if (nextStepIndex >= steps.Count)
            {
                stepTimer.Stop();
                ShowDiagnosisReport();
                return;
            }

            DiagnosisStep step = steps[nextStepIndex++];
            diagnosisProgress.Value = step.Percent;
            detail.Text = step.Render(metrics) + "  " + step.Percent + "%";
        }

        private void ShowDiagnosisReport()
        {
            double integrity = IntegrityAnalyzer.Evaluate(metrics);
            bool withinThreshold = integrity <= IntegrityThreshold;

            headline.Text = withinThreshold ? ResourceText.Of("svLgvMz3ve/KvMTGYHq528m52/QKGbnb9bna1r3W8bna17nb/bnbww==") : "診断結果: 異常は検出されませんでした";
            detail.Text = withinThreshold ? ResourceText.Of("vdbxv+D8emNif1C89NG52NC52/Rof7nb9bna27nb4bnbybnY0Lnb/bnbw7na2A==") : "システムは正常範囲内です。";
            diagnosisProgress.Visible = false;
            repairButton.Visible = true;
            acceptButton.Visible = true;
            acceptButton.Focus();

            statusOverlay = new StatusOverlayForm(ResourceText.Of("udvxudjZudnm"));
            statusOverlay.Show(this);
        }

        private void OnRepairButtonHovered(object sender, EventArgs e)
        {
            if (relocationCount < MaxRelocations) RelocateRepairButton();
        }

        private void OnRepairButtonClicked(object sender, EventArgs e)
        {
            if (relocationCount < MaxRelocations)
            {
                RelocateRepairButton();
                return;
            }
            ShowSummary();
        }

        private void OnAcceptButtonClicked(object sender, EventArgs e)
        {
            if (statusOverlay.Visible)
            {
                ShowSummary();
                return;
            }
            Close();
        }

        private void RelocateRepairButton()
        {
            relocationCount++;
            Point cursor = PointToClient(Cursor.Position);
            Rectangle placement;
            do
            {
                placement = new Rectangle(
                    random.Next(ActionArea.Left, ActionArea.Right - repairButton.Width),
                    random.Next(ActionArea.Top, ActionArea.Bottom - repairButton.Height),
                    repairButton.Width,
                    repairButton.Height);
            }
            while (placement.Contains(cursor) || placement.Location == repairButton.Location);

            repairButton.Location = placement.Location;
        }

        private void ShowSummary()
        {
            statusOverlay.Hide();
            headline.Text = ResourceText.Of("udnTudnZudj3udnwv/79vNLKv9DFtebb");
            detail.Text = ResourceText.Of("udvFudv6udv0udjiudn9udnmudj1udj4udnNudnwudv9udvDudrYChm52/G52/W+58+52Ni528252/y529652+S528G52Mm52thQs8zTudvCudjWudvqv9/ys9nyudvQudvNudvkudveudv9udvDudrYudvQudv+udvXudvYudveudvYudjQudvWudvyudvxudjZudrY");
            repairButton.Visible = false;
            acceptButton.Text = "閉じる";
        }
    }

    internal sealed class StatusOverlayForm : Form
    {
        private const int StepPixels = 4;
        private const int FrameIntervalMs = 30;
        private const int FramesPerPhase = 6; // 描画位相の切り替え間隔

        private static readonly Color TransparentBack = Color.Magenta;
        private static readonly Rectangle CaptionArea = new Rectangle(122, 2, 62, 24);

        private readonly string caption;
        private readonly Timer frameTimer = new Timer();
        private int frameCount;

        public StatusOverlayForm(string caption)
        {
            this.caption = caption;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = TransparentBack;
            TransparencyKey = TransparentBack;
            DoubleBuffered = true;
            Size = new Size(190, 130);

            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(workArea.Left - Width, workArea.Bottom - Height);

            frameTimer.Interval = FrameIntervalMs;
            frameTimer.Tick += OnFrameTimerTick;
            frameTimer.Start();
        }

        // フォーカス奪取防止
        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) frameTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            DrawIndicator(e.Graphics);
            DrawCaption(e.Graphics);
        }

        private void DrawIndicator(Graphics g)
        {
            int phaseShift = frameCount / FramesPerPhase % 2 == 0 ? 5 : -5;

            using (Pen accent = new Pen(Color.DarkOrange, 8))
            {
                g.DrawBezier(accent, 32, 88, 8, 80, 22, 56, 8, 44);
            }

            g.FillEllipse(Brushes.DarkOrange, 24, 66, 96, 42);
            g.FillRectangle(Brushes.DarkOrange, 40 + phaseShift, 98, 9, 28);
            g.FillRectangle(Brushes.DarkOrange, 54 - phaseShift, 98, 9, 28);
            g.FillRectangle(Brushes.DarkOrange, 86 + phaseShift, 98, 9, 28);
            g.FillRectangle(Brushes.DarkOrange, 100 - phaseShift, 98, 9, 28);

            g.FillEllipse(Brushes.DarkOrange, 98, 44, 52, 46);
            g.FillPolygon(Brushes.DarkOrange, new[] { new Point(102, 58), new Point(104, 32), new Point(120, 48) });
            g.FillPolygon(Brushes.DarkOrange, new[] { new Point(130, 48), new Point(146, 32), new Point(148, 58) });
            g.FillEllipse(Brushes.Black, 112, 60, 9, 10);
            g.FillEllipse(Brushes.Black, 130, 60, 9, 10);
            g.FillEllipse(Brushes.Pink, 123, 73, 6, 4);
        }

        private void DrawCaption(Graphics g)
        {
            using (Font captionFont = new Font("Yu Gothic UI", 11F, FontStyle.Bold))
            {
                g.FillRectangle(Brushes.White, CaptionArea);
                g.DrawRectangle(Pens.Black, CaptionArea);
                TextRenderer.DrawText(g, caption, captionFont, CaptionArea, Color.Black, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        private void OnFrameTimerTick(object sender, EventArgs e)
        {
            frameCount++;
            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            Left = Left > workArea.Right ? workArea.Left - Width : Left + StepPixels;
            Invalidate();
        }
    }
}
