using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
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
            Application.Run(new DiagnosisForm(MessageCatalog.LoadEmbedded()));
        }
    }

    internal sealed class DiagnosisStep
    {
        public readonly int Percent;
        public readonly string Message;

        public DiagnosisStep(int percent, string message)
        {
            Percent = percent;
            Message = message;
        }
    }

    // 表示文言の外部化
    internal sealed class MessageCatalog
    {
        private const string ResourceName = "Messages.ja.txt";
        private const string StepKey = "step";

        private readonly Dictionary<string, string> messages = new Dictionary<string, string>();
        public readonly List<DiagnosisStep> Steps = new List<DiagnosisStep>();

        public string this[string key]
        {
            get { return messages[key]; }
        }

        public static MessageCatalog LoadEmbedded()
        {
            MessageCatalog catalog = new MessageCatalog();
            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            using (StreamReader reader = new StreamReader(resource, Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null) catalog.AddEntry(line);
            }
            return catalog;
        }

        private void AddEntry(string line)
        {
            string[] entry = line.Split(new[] { '=' }, 2);
            if (entry.Length < 2) return;

            if (entry[0] == StepKey)
            {
                string[] step = entry[1].Split(new[] { '|' }, 2);
                Steps.Add(new DiagnosisStep(int.Parse(step[0]), step[1]));
                return;
            }
            messages[entry[0]] = entry[1].Replace("\\n", "\n");
        }
    }

    internal sealed class DiagnosisForm : Form
    {
        private const int StepIntervalMs = 1300; // 可読時間の確保
        private const int MaxRelocations = 6; // 再配置の上限

        private static readonly Rectangle ActionArea = new Rectangle(24, 136, 472, 100);

        private readonly MessageCatalog catalog;
        private readonly Label headline = new Label();
        private readonly Label detail = new Label();
        private readonly ProgressBar diagnosisProgress = new ProgressBar();
        private readonly Button repairButton = new Button();
        private readonly Button acceptButton = new Button();
        private readonly Timer stepTimer = new Timer();
        private readonly Random random = new Random();

        private int nextStepIndex;
        private int relocationCount;
        private StatusOverlayForm statusOverlay;

        public DiagnosisForm(MessageCatalog catalog)
        {
            this.catalog = catalog;

            Text = catalog["app.title"];
            ClientSize = new Size(520, 300);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Yu Gothic UI", 10F);
            KeyPreview = true;

            headline.SetBounds(24, 24, 472, 40);
            headline.Font = new Font("Yu Gothic UI", 17F, FontStyle.Bold);
            headline.Text = catalog["progress.headline"];

            detail.SetBounds(24, 72, 472, 56);
            detail.Text = catalog["progress.preparing"];

            diagnosisProgress.SetBounds(24, 144, 472, 22);

            repairButton.SetBounds(200, 160, 120, 36);
            repairButton.Text = catalog["action.repair"];
            repairButton.Visible = false;
            repairButton.MouseEnter += OnRepairButtonHovered;
            repairButton.Click += OnRepairButtonClicked;

            acceptButton.SetBounds(376, 248, 120, 36);
            acceptButton.Text = catalog["action.accept"];
            acceptButton.Visible = false;
            acceptButton.Click += OnAcceptButtonClicked;

            Controls.AddRange(new Control[] { headline, detail, diagnosisProgress, repairButton, acceptButton });

            stepTimer.Interval = StepIntervalMs;
            stepTimer.Tick += OnStepTimerTick;
            stepTimer.Start();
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
            if (nextStepIndex >= catalog.Steps.Count)
            {
                stepTimer.Stop();
                ShowDiagnosisReport();
                return;
            }

            DiagnosisStep step = catalog.Steps[nextStepIndex++];
            diagnosisProgress.Value = step.Percent;
            detail.Text = step.Message + "  " + step.Percent + "%";
        }

        private void ShowDiagnosisReport()
        {
            headline.Text = catalog["report.headline"];
            detail.Text = catalog["report.detail"];
            diagnosisProgress.Visible = false;
            repairButton.Visible = true;
            acceptButton.Visible = true;
            acceptButton.Focus();

            statusOverlay = new StatusOverlayForm(catalog["overlay.caption"]);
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
            repairButton.Text = catalog[relocationCount < MaxRelocations ? "action.repair" : "action.repair.final"];
        }

        private void ShowSummary()
        {
            statusOverlay.Hide();
            headline.Text = catalog["summary.headline"];
            detail.Text = catalog["summary.detail"];
            repairButton.Visible = false;
            acceptButton.Text = catalog["action.close"];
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
