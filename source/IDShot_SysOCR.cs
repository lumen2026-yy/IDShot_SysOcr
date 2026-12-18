using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Media;

namespace IDShot
{
    // 路径与日志
    static class Paths
    {
        public static string BaseDir = Path.GetDirectoryName(Application.ExecutablePath);
        public static string OcrDir = Path.Combine(BaseDir, "ocr");
        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IDShot");
        public static string ConfigFile = Path.Combine(DataDir, "config.json");
        public static string LogFile = Path.Combine(DataDir, "idshot.log");
        public static string TmpDir = Path.Combine(DataDir, "tmp");
        public static string TempImage = Path.Combine(TmpDir, "capture.png");
        public static string RoiInputImage = Path.Combine(TmpDir, "ocr_roi.png");
        public static string LastResultFile = Path.Combine(DataDir, "last_result.txt");
        public const string MutexName = "Local\\IDShot_Instance_7A31";
        public const string EventCapture = "Local\\IDShot_Capture_7A31";
        public const string EventStop = "Local\\IDShot_Stop_7A31";

        private static readonly object logLock = new object();
        public static void Log(string msg)
        {
            try
            {
                lock (logLock)
                {
                    Directory.CreateDirectory(DataDir);
                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] {1}\r\n", DateTime.Now, msg);
                    File.AppendAllText(LogFile, line, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    static class AppIcon
    {
        private static Icon cached;

        public static Icon Get()
        {
            if (cached == null)
            {
                try { cached = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                if (cached == null) cached = SystemIcons.Application;
            }
            return cached;
        }
    }

    // 配置
    public class TemplateProfile
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public double TextX { get; set; }
        public double TextY { get; set; }
        public double TextW { get; set; }
        public double TextH { get; set; }
    }

    public class AppConfig
    {
        public int Version { get; set; }
        public bool SoundEnabled { get; set; }
        public string Hotkey { get; set; }
        public string SaveDir { get; set; }
        public string ActiveTemplate { get; set; }
        public List<TemplateProfile> Templates { get; set; }

        public AppConfig()
        {
            Version = 1;
            SoundEnabled = true;
            Hotkey = "F9";
            SaveDir = "";
            ActiveTemplate = "default";
            Templates = new List<TemplateProfile>();
        }

        public TemplateProfile GetActive()
        {
            if (Templates == null || Templates.Count == 0) return null;
            if (!string.IsNullOrEmpty(ActiveTemplate))
            {
                foreach (var t in Templates) if (t.Id == ActiveTemplate) return t;
            }
            return Templates[0];
        }

        public string GetSaveDir()
        {
            if (!string.IsNullOrWhiteSpace(SaveDir)) return SaveDir;
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }

    static class ConfigStore
    {
        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(Paths.ConfigFile)) return null;
                string json = File.ReadAllText(Paths.ConfigFile, Encoding.UTF8);
                var ser = new JavaScriptSerializer();
                var cfg = ser.Deserialize<AppConfig>(json);
                if (cfg == null) return null;
                if (cfg.Templates == null) cfg.Templates = new List<TemplateProfile>();
                if (string.IsNullOrEmpty(cfg.Hotkey)) cfg.Hotkey = "F9";
                if (cfg.GetActive() == null) return null;
                if (!HasValidRoi(cfg.GetActive())) return null;
                return cfg;
            }
            catch (Exception ex)
            {
                Paths.Log("config load error: " + ex.Message);
                return null;
            }
        }

        private static bool HasValidRoi(TemplateProfile t)
        {
            if (t == null) return false;
            double x = t.TextX, y = t.TextY, w = t.TextW, h = t.TextH;
            if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(w) || double.IsNaN(h)) return false;
            if (double.IsInfinity(x) || double.IsInfinity(y) || double.IsInfinity(w) || double.IsInfinity(h)) return false;
            if (w <= 0 || h <= 0 || x < 0 || y < 0) return false;
            if (x + w > 1.0001 || y + h > 1.0001) return false;
            return true;
        }

        public static void Save(AppConfig cfg)
        {
            Directory.CreateDirectory(Paths.DataDir);
            var ser = new JavaScriptSerializer();
            string json = ser.Serialize(cfg);
            File.WriteAllText(Paths.ConfigFile, json, new UTF8Encoding(false));
        }
    }

    // Win32 辅助
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }

    // 不抢焦点、鼠标穿透的窗体
    public class NoActivateForm : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
                return cp;
            }
        }
    }

    // 提示卡片：白底圆角 + 细描边 + 深色文字（替代原先的深色方框）
    class HintForm : NoActivateForm
    {
        private string hintText = "";
        private Font hintFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Regular);

        public HintForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.White;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void SetHint(string text)
        {
            hintText = text ?? "";
            Size sz = TextRenderer.MeasureText(hintText, hintFont);
            Size = new Size(sz.Width + 36, sz.Height + 18);
            using (var path = RoundedPath(new Rectangle(0, 0, Width, Height), 12))
                Region = new Region(path);
            Invalidate();
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.White);
            using (var pen = new Pen(Color.FromArgb(186, 196, 206), 1f))
            using (var path = RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 12))
                g.DrawPath(pen, path);
            TextRenderer.DrawText(g, hintText, hintFont, new Rectangle(0, 0, Width, Height), Color.FromArgb(32, 36, 42),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { try { hintFont.Dispose(); } catch { } }
            base.Dispose(disposing);
        }
    }

    // 边框与提示条
    class FrameOverlay : IDisposable
    {
        private Form[] sides = new Form[4];
        private HintForm hintForm;
        private readonly int thickness;

        public FrameOverlay(Color color, int thickness)
        {
            this.thickness = thickness;
            for (int i = 0; i < 4; i++)
            {
                var f = new NoActivateForm();
                f.FormBorderStyle = FormBorderStyle.None;
                f.StartPosition = FormStartPosition.Manual;
                f.ShowInTaskbar = false;
                f.TopMost = true;
                f.BackColor = color;
                f.Visible = false;
                sides[i] = f;
            }
            hintForm = new HintForm();
        }

        public void ShowHint(string text)
        {
            hintForm.SetHint(text);
            if (!hintForm.Visible) hintForm.Show();
            Rectangle vs = SystemInformation.VirtualScreen;
            int hx = vs.Left + Math.Max(0, (vs.Width - hintForm.Width) / 2);
            hintForm.Location = new Point(hx, vs.Top + 46);
            hintForm.BringToFront();
        }

        public void ShowFrame(Rectangle r, string hintText)
        {
            SetBounds(r);
            for (int i = 0; i < 4; i++)
            {
                if (!sides[i].Visible) sides[i].Show();
                sides[i].BringToFront();
            }
            if (hintText != null)
            {
                ShowHint(hintText);
            }
            else if (hintForm.Visible)
            {
                hintForm.Hide();
            }
        }

        public void HideAll()
        {
            for (int i = 0; i < 4; i++) sides[i].Hide();
            hintForm.Hide();
        }

        private void SetBounds(Rectangle r)
        {
            int t = thickness;
            int w = Math.Max(r.Width, t);
            int h = Math.Max(r.Height, t);
            sides[0].Bounds = new Rectangle(r.X, r.Y, w, t);
            sides[1].Bounds = new Rectangle(r.X, r.Y + h - t, w, t);
            sides[2].Bounds = new Rectangle(r.X, r.Y, t, h);
            sides[3].Bounds = new Rectangle(r.X + w - t, r.Y, t, h);
        }

        public void UpdateFrame(Rectangle r, string hintText)
        {
            SetBounds(r);
            for (int i = 0; i < 4; i++) if (!sides[i].Visible) sides[i].Show();
            if (hintText != null)
            {
                ShowHint(hintText);
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < 4; i++) { try { sides[i].Close(); sides[i].Dispose(); } catch { } }
            try { hintForm.Close(); hintForm.Dispose(); } catch { }
        }
    }

    // 无遮罩框选：1% 透明度全屏窗体接收鼠标，边框/提示由独立窗体绘制
    class SelectForm : Form
    {
        public FrameOverlay Overlay;
        public bool Cancelled = false;
        public Rectangle Result = Rectangle.Empty;
        public string HintText = null;
        private Rectangle vs;
        private bool dragging = false;
        private Point startScreen;

        public SelectForm(Rectangle screen)
        {
            vs = screen;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = screen;
            BackColor = Color.Black;
            Opacity = 0.01;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Text = "Select capture area";
            Shown += delegate
            {
                try
                {
                    Native.BringWindowToTop(this.Handle);
                    Native.SetForegroundWindow(this.Handle);
                    this.Activate();
                    this.Focus();
                }
                catch { }
                if (Overlay != null) Overlay.ShowHint(string.IsNullOrEmpty(HintText) ? RegionSelector.CaptureHint : HintText);
            };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Cancelled = true;
                    if (Overlay != null) Overlay.HideAll();
                    this.Close();
                }
            };
            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    dragging = true;
                    startScreen = new Point(vs.Left + e.X, vs.Top + e.Y);
                }
                else if (e.Button == MouseButtons.Right)
                {
                    Cancelled = true;
                    if (Overlay != null) Overlay.HideAll();
                    this.Close();
                }
            };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!dragging) return;
                Point cur = new Point(vs.Left + e.X, vs.Top + e.Y);
                Rectangle r = RectFromPoints(startScreen, cur);
                if (Overlay != null)
                {
                    Overlay.UpdateFrame(r, string.Format("Release to confirm: {0} x {1}    ·    Right-click / Esc to cancel", r.Width, r.Height));
                }
            };
            MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && dragging)
                {
                    dragging = false;
                    Point cur = new Point(vs.Left + e.X, vs.Top + e.Y);
                    Rectangle r = RectFromPoints(startScreen, cur);
                    Result = r;
                    if (Overlay != null) Overlay.HideAll();
                    this.Close();
                }
            };
        }

        public static Rectangle RectFromPoints(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            int w = Math.Abs(a.X - b.X);
            int h = Math.Abs(a.Y - b.Y);
            return new Rectangle(x, y, w, h);
        }
    }

    static class RegionSelector
    {
        public const string CaptureHint = "Drag to select a capture area    ·    Right-click / Esc to cancel";
        public const string TextHint = "Drag to select the text area to read (it becomes the file name)    ·    Right-click / Esc to cancel";

        public static Rectangle? SelectRegion()
        {
            return SelectRegion(CaptureHint);
        }

        public static Rectangle? SelectRegion(string hint)
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            using (var overlay = new FrameOverlay(Color.FromArgb(0, 220, 90), 3))
            using (var f = new SelectForm(vs))
            {
                f.Overlay = overlay;
                f.HintText = hint;
                f.ShowDialog();
                overlay.HideAll();
                if (f.Cancelled) return null;
                Rectangle r = f.Result;
                if (r.Width < 8 || r.Height < 8) return null;
                return r;
            }
        }

        // 第二次框选：与第一次相同，直接在屏幕上框出要读取的文本区域（必须位于整体截图区域内）
        public static Rectangle? SelectTextArea(Rectangle captureArea)
        {
            while (true)
            {
                Rectangle? sel = SelectRegion(TextHint);
                if (!sel.HasValue) return null;
                Rectangle a = sel.Value;
                if (a.Left < captureArea.Left || a.Top < captureArea.Top || a.Right > captureArea.Right || a.Bottom > captureArea.Bottom)
                {
                    MessageBox.Show("The text area must be completely inside the capture area. Please select again.", "IDShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    continue;
                }
                return a;
            }
        }
    }

    // 截图反馈动画：细线 + 呼吸光晕 + 四角取景框 + 顶部/底部流光扫过，约 0.46 秒缓动（独立线程，不阻塞截图/OCR）
    static class CaptureFx
    {
        private static int playing = 0;

        private class FxStrip
        {
            public Form Form;
            public Rectangle BaseRect;
            public double MaxOpacity;
            public double GlowFactor;
            public int Dx, Dy;
            public int SweepDir; // 0=静止, 1=沿顶边向右, 2=沿底边向右
        }

        public static void Play(Rectangle r, Color color)
        {
            if (r.Width < 4 || r.Height < 4) return;
            if (Interlocked.CompareExchange(ref playing, 1, 0) != 0) return;
            try
            {
                var th = new Thread(delegate() { Run(r, color); });
                th.IsBackground = true;
                th.SetApartmentState(ApartmentState.STA);
                th.Start();
            }
            catch { Interlocked.Exchange(ref playing, 0); }
        }

        private static void Run(Rectangle r, Color color)
        {
            var forms = new List<NoActivateForm>();
            var strips = new List<FxStrip>();
            try
            {
                int L = r.Left, T = r.Top, R = r.Right, B = r.Bottom;
                int halo = 12, glowOff = 6;
                int borderT = 2;
                // 外圈呼吸光晕
                Add(strips, forms, color, new Rectangle(L - glowOff, T - glowOff, r.Width + glowOff * 2, halo), 0.30, 1.0, 0, 0, 0);
                Add(strips, forms, color, new Rectangle(L - glowOff, B + glowOff - halo, r.Width + glowOff * 2, halo), 0.30, 1.0, 0, 0, 0);
                Add(strips, forms, color, new Rectangle(L - glowOff, T - glowOff, halo, r.Height + glowOff * 2), 0.30, 1.0, 0, 0, 0);
                Add(strips, forms, color, new Rectangle(R + glowOff - halo, T - glowOff, halo, r.Height + glowOff * 2), 0.30, 1.0, 0, 0, 0);
                // 细描边
                Add(strips, forms, color, new Rectangle(L - 1, T - 1, r.Width + 2, borderT), 0.55, 0.0, 0, 0, 0);
                Add(strips, forms, color, new Rectangle(L - 1, B - borderT + 1, r.Width + 2, borderT), 0.55, 0.0, 0, 0, 0);
                Add(strips, forms, color, new Rectangle(L - 1, T - 1, borderT, r.Height + 2), 0.55, 0.0, 0, 0, 0);
                Add(strips, forms, color, new Rectangle(R - borderT + 1, T - 1, borderT, r.Height + 2), 0.55, 0.0, 0, 0, 0);
                // 四角取景框（位于区域外侧 8px，向内滑入归位）
                int arm = Math.Min(38, Math.Max(16, Math.Min(r.Width, r.Height) / 5));
                int armT = 4, off = 8;
                Add(strips, forms, color, new Rectangle(L - off, T - off, arm, armT), 1.0, 0.0, 1, 1, 0);
                Add(strips, forms, color, new Rectangle(L - off, T - off, armT, arm), 1.0, 0.0, 1, 1, 0);
                Add(strips, forms, color, new Rectangle(R + off - arm, T - off, arm, armT), 1.0, 0.0, -1, 1, 0);
                Add(strips, forms, color, new Rectangle(R + off - armT, T - off, armT, arm), 1.0, 0.0, -1, 1, 0);
                Add(strips, forms, color, new Rectangle(L - off, B + off - armT, arm, armT), 1.0, 0.0, 1, -1, 0);
                Add(strips, forms, color, new Rectangle(L - off, B + off - arm, armT, arm), 1.0, 0.0, 1, -1, 0);
                Add(strips, forms, color, new Rectangle(R + off - arm, B + off - armT, arm, armT), 1.0, 0.0, -1, -1, 0);
                Add(strips, forms, color, new Rectangle(R + off - armT, B + off - arm, armT, arm), 1.0, 0.0, -1, -1, 0);
                // 顶部 / 底部流光
                int sweepLen = Math.Max(56, Math.Min(r.Width / 3, 140));
                Color sweepColor = Color.FromArgb(255, 235, 225);
                Add(strips, forms, sweepColor, new Rectangle(L, T - 1, sweepLen, 2), 0.95, 0.0, 0, 0, 1);
                Add(strips, forms, sweepColor, new Rectangle(L, B - 1, sweepLen, 2), 0.95, 0.0, 0, 0, 2);

                foreach (var f in forms) { f.ShowInTaskbar = false; f.Opacity = 0; f.Show(); }
                Application.DoEvents();
                var sw = Stopwatch.StartNew();
                const double duration = 460.0;
                while (true)
                {
                    double ms = sw.Elapsed.TotalMilliseconds;
                    double t = Math.Min(1.0, ms / duration);
                    double intro = Math.Min(1.0, t / 0.26);
                    double introE = 1.0 - Math.Pow(1.0 - intro, 3);
                    double outro = t <= 0.62 ? 0.0 : (t - 0.62) / 0.38;
                    double outroE = outro < 0.5 ? 2 * outro * outro : 1.0 - Math.Pow(-2 * outro + 2, 2) / 2.0;
                    double vis = introE * (1.0 - outroE);
                    double slide = 14.0 * (1.0 - introE) + 4.0 * outroE;
                    double breath = (t > 0.24 && t < 0.72) ? Math.Sin((t - 0.24) / 0.48 * Math.PI) : 0.0;
                    double sweepP = Math.Max(0.0, Math.Min(1.0, (t - 0.04) / 0.58));
                    double sweepE = sweepP < 0.5 ? 2 * sweepP * sweepP : 1.0 - Math.Pow(-2 * sweepP + 2, 2) / 2.0;
                    double sweepA = (t > 0.04 && t < 0.66) ? Math.Sin(sweepP * Math.PI) : 0.0;
                    foreach (var it in strips)
                    {
                        double op;
                        if (it.SweepDir > 0)
                        {
                            op = it.MaxOpacity * sweepA * (1.0 - outroE);
                            int sx = L + (int)Math.Round((r.Width - it.BaseRect.Width) * sweepE);
                            int sy = it.SweepDir == 1 ? (T - 1) : (B - 1);
                            it.Form.Bounds = new Rectangle(sx, sy, it.BaseRect.Width, it.BaseRect.Height);
                        }
                        else
                        {
                            op = it.MaxOpacity * vis;
                            if (it.GlowFactor > 0) op *= (1.0 + 0.45 * breath);
                            if (it.Dx != 0 || it.Dy != 0)
                            {
                                int sx = (int)Math.Round(it.Dx * slide);
                                int sy = (int)Math.Round(it.Dy * slide);
                                it.Form.Bounds = new Rectangle(it.BaseRect.X + sx, it.BaseRect.Y + sy, it.BaseRect.Width, it.BaseRect.Height);
                            }
                        }
                        if (op < 0) op = 0; if (op > 1) op = 1;
                        try { it.Form.Opacity = op; } catch { }
                    }
                    if (t >= 1.0) break;
                    Thread.Sleep(12);
                }
            }
            catch { }
            finally
            {
                foreach (var f in forms) { try { f.Close(); f.Dispose(); } catch { } }
                Interlocked.Exchange(ref playing, 0);
            }
        }

        private static void Add(List<FxStrip> strips, List<NoActivateForm> forms, Color color, Rectangle rect, double maxOpacity, double glowFactor, int dx, int dy, int sweepDir)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            var f = new NoActivateForm();
            f.FormBorderStyle = FormBorderStyle.None;
            f.StartPosition = FormStartPosition.Manual;
            f.ShowInTaskbar = false;
            f.TopMost = true;
            f.BackColor = color;
            f.Bounds = rect;
            var it = new FxStrip();
            it.Form = f;
            it.BaseRect = rect;
            it.MaxOpacity = maxOpacity;
            it.GlowFactor = glowFactor;
            it.Dx = dx;
            it.Dy = dy;
            it.SweepDir = sweepDir;
            forms.Add(f);
            strips.Add(it);
        }
    }

    // 截图、反馈与保存
    static class CaptureEngine
    {
        public static string SanitizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string s = name.Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            s = s.Trim(' ', '.');
            if (s.Length == 0 || s.Length > 40) return null;
            string upper = s.ToUpperInvariant();
            string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
            foreach (string r in reserved) if (upper == r) return null;
            return s;
        }

        public static void FlashFrame(Rectangle r)
        {
            try { CaptureFx.Play(r, Color.FromArgb(230, 30, 30)); } catch { }
        }

        public static Rectangle GetRoiPixelRect(TemplateProfile tpl, int w, int h)
        {
            if (tpl == null) return new Rectangle(0, 0, w, h);
            return GetRoiPixelRect(new RectangleF((float)tpl.TextX, (float)tpl.TextY, (float)tpl.TextW, (float)tpl.TextH), w, h);
        }

        public static Rectangle GetRoiPixelRect(RectangleF norm, int w, int h)
        {
            int rx = (int)Math.Round(norm.X * w);
            int ry = (int)Math.Round(norm.Y * h);
            int rw = (int)Math.Round(norm.Width * w);
            int rh = (int)Math.Round(norm.Height * h);
            if (rx < 0) rx = 0;
            if (ry < 0) ry = 0;
            if (rx > w - 1) rx = w - 1;
            if (ry > h - 1) ry = h - 1;
            if (rw < 1) rw = 1;
            if (rh < 1) rh = 1;
            if (rx + rw > w) rw = w - rx;
            if (ry + rh > h) rh = h - ry;
            return new Rectangle(rx, ry, rw, rh);
        }

        // 生成文本区域 OCR 输入图：裁出 ROI 内容并收紧到文字外接框，左侧拼上中性的“>>”OCR 锚点文字
        // （仅用于稳定 Windows OCR 对孤立小字的识别，不参与语义解析），整体放大 2 倍后居中放到至少 600x200 白底画布上
        public static void PrepareRoiForOcr(Bitmap src, Rectangle roi, string outPath)
        {
            int sw = src.Width, sh = src.Height;
            Rectangle r = roi;
            r.Intersect(new Rectangle(0, 0, sw, sh));
            if (r.Width < 1 || r.Height < 1) r = new Rectangle(0, 0, Math.Max(1, sw), Math.Max(1, sh));
            int bx0 = int.MaxValue, by0 = int.MaxValue, bx1 = -1, by1 = -1;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color c = src.GetPixel(x, y);
                    if (c.R < 235 || c.G < 235 || c.B < 235)
                    {
                        if (x < bx0) bx0 = x;
                        if (x > bx1) bx1 = x;
                        if (y < by0) by0 = y;
                        if (y > by1) by1 = y;
                    }
                }
            }
            bool hasInk = bx1 >= bx0 && by1 >= by0;
            if (hasInk)
            {
                int m = 6;
                bx0 = Math.Max(r.Left, bx0 - m);
                by0 = Math.Max(r.Top, by0 - m);
                bx1 = Math.Min(r.Right - 1, bx1 + m);
                by1 = Math.Min(r.Bottom - 1, by1 + m);
            }
            int valW = hasInk ? bx1 - bx0 + 1 : 0;
            int valH = hasInk ? by1 - by0 + 1 : 0;
            int pad = 20, gap = 20;
            using (var font = new Font("Microsoft YaHei", 46F, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var probe = new Bitmap(1, 1))
            using (var pg = Graphics.FromImage(probe))
            {
                pg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                SizeF anchorSize = pg.MeasureString(">>", font);
                int anchorW = (int)Math.Ceiling(anchorSize.Width) + 4;
                int anchorH = (int)Math.Ceiling(anchorSize.Height) + 4;
                int stripH = Math.Max(Math.Max(anchorH, valH), 64) + pad * 2;
                int stripW = pad + anchorW + (hasInk ? gap + valW : 0) + pad;
                using (var strip = new Bitmap(stripW, stripH, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(strip))
                {
                    g.Clear(Color.White);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var brush = new SolidBrush(Color.FromArgb(20, 20, 20)))
                    {
                        float ay = (stripH - anchorSize.Height) / 2f;
                        g.DrawString(">>", font, brush, pad, ay);
                    }
                    if (hasInk)
                    {
                        int vx = pad + anchorW + gap;
                        int vy = (stripH - valH) / 2;
                        g.DrawImage(src, new Rectangle(vx, vy, valW, valH), new Rectangle(bx0, by0, valW, valH), GraphicsUnit.Pixel);
                    }
                    int scale = 2, cpad = 40;
                    int bigW = stripW * scale, bigH = stripH * scale;
                    int cw = Math.Max(600, bigW + cpad * 2);
                    int ch = Math.Max(200, bigH + cpad * 2);
                    using (var canvas = new Bitmap(cw, ch, PixelFormat.Format24bppRgb))
                    using (var cg = Graphics.FromImage(canvas))
                    {
                        cg.Clear(Color.White);
                        cg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        cg.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        cg.DrawImage(strip, new Rectangle((cw - bigW) / 2, (ch - bigH) / 2, bigW, bigH));
                        canvas.Save(outPath, ImageFormat.Png);
                    }
                }
            }
        }

        public static string CaptureOnce(AppConfig cfg, TemplateProfile tpl, SysOcr worker, bool feedback)
        {
            if (tpl == null) { Paths.Log("capture: no template"); return null; }
            Rectangle r = new Rectangle(tpl.X, tpl.Y, tpl.W, tpl.H);
            Rectangle vs = SystemInformation.VirtualScreen;
            if (r.Width <= 0 || r.Height <= 0)
            {
                Paths.Log("capture: invalid region size");
                return null;
            }
            if (r.Left < vs.Left || r.Top < vs.Top || r.Right > vs.Right || r.Bottom > vs.Bottom)
            {
                Paths.Log(string.Format("capture: region out of screen {0}", r.ToString()));
                return null;
            }

            Directory.CreateDirectory(Paths.TmpDir);
            string tmp = Paths.TempImage;
            string roiInput = Paths.RoiInputImage;
            try
            {
                using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(r.X, r.Y, 0, 0, new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                    }
                    if (File.Exists(tmp)) File.Delete(tmp);
                    bmp.Save(tmp, ImageFormat.Png);
                    Rectangle roi = GetRoiPixelRect(tpl, r.Width, r.Height);
                    PrepareRoiForOcr(bmp, roi, roiInput);
                }
            }
            catch (Exception ex)
            {
                Paths.Log("capture failed: " + ex.Message);
                return null;
            }

            if (feedback)
            {
                FlashFrame(r);
                if (cfg.SoundEnabled)
                {
                    try { SystemSounds.Asterisk.Play(); } catch { }
                }
            }

            var sw = Stopwatch.StartNew();
            string rawName = null;
            if (worker != null) rawName = worker.Recognize(roiInput, 15000);
            long ocrMs = sw.ElapsedMilliseconds;
            string baseName = SanitizeName(rawName);

            string saveDir = cfg.GetSaveDir();
            Directory.CreateDirectory(saveDir);

            string finalPath;
            if (!string.IsNullOrEmpty(baseName))
            {
                int n = 1;
                string fileName = baseName + ".png";
                while (File.Exists(Path.Combine(saveDir, fileName)))
                {
                    n++;
                    fileName = baseName + "_" + n + ".png";
                }
                finalPath = Path.Combine(saveDir, fileName);
            }
            else
            {
                string stamp = "Unconfirmed_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                int n = 1;
                string fileName = stamp + ".png";
                while (File.Exists(Path.Combine(saveDir, fileName)))
                {
                    n++;
                    fileName = stamp + "_" + n + ".png";
                }
                finalPath = Path.Combine(saveDir, fileName);
            }

            try
            {
                if (File.Exists(finalPath))
                {
                    File.Delete(finalPath);
                }
                File.Copy(tmp, finalPath, false);
                try { File.Delete(tmp); } catch { }
                try { if (File.Exists(roiInput)) File.Delete(roiInput); } catch { }
                Paths.Log(string.Format("saved {0} | ocr={1} | {2}ms", Path.GetFileName(finalPath), string.IsNullOrEmpty(baseName) ? "NO" : "OK", ocrMs));
                return finalPath;
            }
            catch (Exception ex)
            {
                Paths.Log("save failed: " + ex.Message);
                return null;
            }
        }
    }

    // 系统 OCR（Windows.Media.Ocr，WinRT 反射调用；需 zh-Hans-CN 语言包）
    class SysOcr : IDisposable
    {
        private object engine;
        private bool initTried;
        private string status = "not initialized";
        private readonly object gate = new object();

        private static Type tOcrEngine, tOcrLine, tOcrWord, tLanguage, tStorageFile, tBitmapDecoder, tSoftwareBitmap, tOcrResult, tFileAccessMode, tStream;

        public SysOcr() { }

        public bool Available
        {
            get { lock (gate) { EnsureEngine(); return engine != null; } }
        }

        public string Status
        {
            get { lock (gate) { EnsureEngine(); return status; } }
        }

        public void Warmup()
        {
            lock (gate)
            {
                EnsureEngine();
                Paths.Log("sysocr: " + status);
            }
        }

        public void Dispose() { }

        // WinRT 基础

        private static Type WinType(string fullName)
        {
            try { return Type.GetType(fullName + ", Windows.Foundation, ContentType=WindowsRuntime", false); }
            catch { return null; }
        }

        private static bool IsChineseTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return false;
            string t = tag.ToLowerInvariant();
            return t.StartsWith("zh");
        }

        private static object InvokeMember(object target, Type type, bool isStatic, string name, int argc, params object[] args)
        {
            if (type == null) throw new Exception("winrt type missing for " + name);
            BindingFlags bf = BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo picked = null;
            foreach (MethodInfo m in type.GetMethods(bf))
            {
                if (m.Name != name) continue;
                if (m.GetParameters().Length != argc) continue;
                picked = m;
                break;
            }
            if (picked == null) throw new MissingMethodException(type.Name + "." + name + "/" + argc);
            try { return picked.Invoke(isStatic ? null : target, args); }
            catch (TargetInvocationException tie)
            {
                if (tie.InnerException != null) throw tie.InnerException;
                throw;
            }
        }

        private static object InvokeStatic(Type type, string name, int argc, params object[] args)
        {
            return InvokeMember(null, type, true, name, argc, args);
        }

        private static object InvokeInst(object target, string name, int argc, params object[] args)
        {
            return InvokeMember(target, target.GetType(), false, name, argc, args);
        }

        private static object GetProp(object target, Type type, bool isStatic, string name)
        {
            if (type == null) throw new Exception("winrt type missing for property " + name);
            BindingFlags bf = BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            PropertyInfo pi = type.GetProperty(name, bf);
            if (pi == null) throw new MissingMemberException(type.Name + "." + name);
            return pi.GetValue(isStatic ? null : target, null);
        }

        private static readonly MethodInfo asTaskGeneric = FindAsTask();

        private static MethodInfo FindAsTask()
        {
            try
            {
                foreach (MethodInfo m in typeof(WindowsRuntimeSystemExtensions).GetMethods())
                {
                    if (m.Name != "AsTask" || !m.IsGenericMethodDefinition) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (m.GetGenericArguments().Length == 1 && ps.Length == 1 && ps[0].ParameterType.Name == "IAsyncOperation`1")
                        return m;
                }
            }
            catch { }
            return null;
        }

        private static object Await(object asyncOp, Type resultType, int timeoutMs)
        {
            if (asyncOp == null) return null;
            if (asTaskGeneric == null) throw new Exception("WindowsRuntimeSystemExtensions.AsTask not available");
            Task task = (Task)asTaskGeneric.MakeGenericMethod(resultType).Invoke(null, new object[] { asyncOp });
            if (!task.Wait(timeoutMs > 0 ? timeoutMs : 15000)) throw new TimeoutException("winrt async timeout");
            PropertyInfo pi = task.GetType().GetProperty("Result");
            return pi != null ? pi.GetValue(task, null) : null;
        }

        private void EnsureEngine()
        {
            if (initTried) return;
            initTried = true;
            try
            {
                tOcrEngine = WinType("Windows.Media.Ocr.OcrEngine");
                tOcrLine = WinType("Windows.Media.Ocr.OcrLine");
                tOcrWord = WinType("Windows.Media.Ocr.OcrWord");
                tLanguage = WinType("Windows.Globalization.Language");
                tStorageFile = WinType("Windows.Storage.StorageFile");
                tFileAccessMode = WinType("Windows.Storage.FileAccessMode");
                tStream = WinType("Windows.Storage.Streams.IRandomAccessStream");
                tBitmapDecoder = WinType("Windows.Graphics.Imaging.BitmapDecoder");
                tSoftwareBitmap = WinType("Windows.Graphics.Imaging.SoftwareBitmap");
                tOcrResult = WinType("Windows.Media.Ocr.OcrResult");
                if (tOcrEngine == null || tLanguage == null || tOcrResult == null)
                {
                    status = "Windows.Media.Ocr is not available on this system";
                    return;
                }

                object eng = null;
                string tag = null;

                // 1) zh-Hans-CN
                try
                {
                    object lang = Activator.CreateInstance(tLanguage, new object[] { "zh-Hans-CN" });
                    if (lang != null) eng = InvokeStatic(tOcrEngine, "TryCreateFromLanguage", 1, lang);
                    if (eng != null) tag = "zh-Hans-CN";
                }
                catch { }

                // 2) 用户语言列表中的中文
                if (eng == null)
                {
                    try
                    {
                        object e2 = InvokeStatic(tOcrEngine, "TryCreateFromUserProfileLanguages", 0);
                        if (e2 != null)
                        {
                            object lg = GetProp(e2, tOcrEngine, false, "RecognizerLanguage");
                            string t2 = lg == null ? null : Convert.ToString(GetProp(lg, tLanguage, false, "LanguageTag"));
                            if (IsChineseTag(t2)) { eng = e2; tag = t2; }
                        }
                    }
                    catch { }
                }

                // 3) 可用的中文识别语言
                if (eng == null)
                {
                    try
                    {
                        IEnumerable avail = GetProp(null, tOcrEngine, true, "AvailableRecognizerLanguages") as IEnumerable;
                        if (avail != null)
                        {
                            foreach (object lg in avail)
                            {
                                string t3 = Convert.ToString(GetProp(lg, tLanguage, false, "LanguageTag"));
                                if (!IsChineseTag(t3)) continue;
                                object e3 = InvokeStatic(tOcrEngine, "TryCreateFromLanguage", 1, lg);
                                if (e3 != null) { eng = e3; tag = t3; break; }
                            }
                        }
                    }
                    catch { }
                }

                if (eng == null)
                {
                    status = "Chinese OCR language pack not installed (zh-Hans-CN required)";
                    return;
                }
                engine = eng;
                status = "Windows.Media.Ocr / " + tag;
            }
            catch (Exception ex)
            {
                engine = null;
                status = "System OCR init failed: " + ex.Message;
            }
        }

        // 识别

        public string Recognize(string imagePath, int timeoutMs)
        {
            lock (gate)
            {
                EnsureEngine();
                if (engine == null) return null;
                try
                {
                    string full = Path.GetFullPath(imagePath);
                    List<Row> rows = RecognizeRaw(full, timeoutMs);
                    string nm = ExtractTextFromRoi(rows);
                    if (nm != null) return nm;
                    LogRows("sysocr no-name", rows);

                    // 二值化后重试，压低浅灰水印
                    int[] thresholds = { 135, 110 };
                    foreach (int th in thresholds)
                    {
                        string bin = null;
                        try
                        {
                            bin = TryBinarize(full, th);
                            List<Row> rows2 = RecognizeRaw(bin, timeoutMs);
                            nm = ExtractTextFromRoi(rows2);
                            if (nm != null)
                            {
                                Paths.Log("sysocr: binarize retry ok (th=" + th + ")");
                                return nm;
                            }
                            LogRows("sysocr no-name (bin th=" + th + ")", rows2);
                        }
                        catch (Exception ex2)
                        {
                            Paths.Log("sysocr binarize retry error: " + ex2.Message);
                        }
                        finally
                        {
                            try { if (bin != null && File.Exists(bin)) File.Delete(bin); } catch { }
                        }
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    Paths.Log("sysocr error: " + ex.Message);
                    return null;
                }
            }
        }

        private static void LogRows(string tag, List<Row> rows)
        {
            int n = (rows == null) ? 0 : rows.Count;
            Paths.Log(tag + ": " + n + " rows");
        }

        private List<Row> RecognizeRaw(string fullPath, int timeoutMs)
        {
            object file = Await(InvokeStatic(tStorageFile, "GetFileFromPathAsync", 1, fullPath), tStorageFile, timeoutMs);
            object readMode = Enum.Parse(tFileAccessMode, "Read");
            object stream = Await(InvokeInst(file, "OpenAsync", 1, readMode), tStream, timeoutMs);
            object bmp = null;
            object result = null;
            try
            {
                object decoder = Await(InvokeStatic(tBitmapDecoder, "CreateAsync", 1, stream), tBitmapDecoder, timeoutMs);
                bmp = Await(InvokeInst(decoder, "GetSoftwareBitmapAsync", 0), tSoftwareBitmap, timeoutMs);
                result = Await(InvokeInst(engine, "RecognizeAsync", 1, bmp), tOcrResult, timeoutMs);
            }
            finally
            {
                try { IDisposable d1 = bmp as IDisposable; if (d1 != null) d1.Dispose(); } catch { }
                try { IDisposable d2 = stream as IDisposable; if (d2 != null) d2.Dispose(); } catch { }
            }
            return ReadRows(result);
        }

        // 灰度二值化
        private static string TryBinarize(string srcPath, int threshold)
        {
            Directory.CreateDirectory(Paths.TmpDir);
            string dst = Path.Combine(Paths.TmpDir, "ocr_bin_" + threshold + ".png");
            using (var src = new Bitmap(srcPath))
            using (var dstBmp = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(dstBmp))
                {
                    g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
                }
                Rectangle rect = new Rectangle(0, 0, dstBmp.Width, dstBmp.Height);
                BitmapData bd = dstBmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
                try
                {
                    int stride = bd.Stride;
                    byte[] buf = new byte[stride * bd.Height];
                    Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                    for (int y = 0; y < bd.Height; y++)
                    {
                        int off = y * stride;
                        for (int x = 0; x < bd.Width; x++)
                        {
                            int bi = off + x * 3;
                            int b = buf[bi], gg = buf[bi + 1], r = buf[bi + 2];
                            int gray = (r * 299 + gg * 587 + b * 114) / 1000;
                            byte v = gray < threshold ? (byte)0 : (byte)255;
                            buf[bi] = v; buf[bi + 1] = v; buf[bi + 2] = v;
                        }
                    }
                    Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
                }
                finally
                {
                    dstBmp.UnlockBits(bd);
                }
                dstBmp.Save(dst, ImageFormat.Png);
            }
            return dst;
        }

        class Row
        {
            public string Text;
            public double X1, Y1, X2, Y2, Cy, H;
        }

        private static List<Row> ReadRows(object ocrResult)
        {
            var rows = new List<Row>();
            IEnumerable lines = GetProp(ocrResult, tOcrResult, false, "Lines") as IEnumerable;
            if (lines == null) return rows;
            foreach (object line in lines)
            {
                string text = Convert.ToString(GetProp(line, tOcrLine, false, "Text"));
                if (text == null) continue;
                string compact = Regex.Replace(text, @"\s+", "");
                if (compact.Length == 0) continue;
                double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
                IEnumerable words = GetProp(line, tOcrLine, false, "Words") as IEnumerable;
                if (words != null)
                {
                    foreach (object w in words)
                    {
                        object rect = GetProp(w, tOcrWord, false, "BoundingRect");
                        if (rect == null) continue;
                        Type rt = rect.GetType();
                        double wx = Convert.ToDouble(GetProp(rect, rt, false, "X"));
                        double wy = Convert.ToDouble(GetProp(rect, rt, false, "Y"));
                        double ww = Convert.ToDouble(GetProp(rect, rt, false, "Width"));
                        double wh = Convert.ToDouble(GetProp(rect, rt, false, "Height"));
                        if (wx < x1) x1 = wx;
                        if (wy < y1) y1 = wy;
                        if (wx + ww > x2) x2 = wx + ww;
                        if (wy + wh > y2) y2 = wy + wh;
                    }
                }
                if (x2 < x1) continue;
                var r = new Row();
                r.Text = compact;
                r.X1 = x1; r.Y1 = y1; r.X2 = x2; r.Y2 = y2;
                r.Cy = (y1 + y2) / 2.0;
                r.H = y2 - y1;
                rows.Add(r);
            }
            return rows;
        }
        // 输入已是文本区域预处理图：直接取 OCR 文本做通用清洗，不再按姓名格式限制
        private static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c)) continue;
                if (c == '|' || c == '｜') continue;
                sb.Append(c);
            }
            string t = sb.ToString();
            t = Regex.Replace(t, @"^[>》]{2,}", "");
            t = t.Trim(':', '：', ';', '；', ',', '，', '。', '·');
            return t;
        }

        private static string ExtractTextFromRoi(List<Row> rows)
        {
            if (rows == null || rows.Count == 0) return null;
            StringBuilder all = new StringBuilder();
            foreach (Row r in rows)
            {
                if (r.Text != null) all.Append(r.Text);
            }
            string t = CleanText(all.ToString());
            return t.Length == 0 ? null : t;
        }
    }

    // 设置热键对话框
    class SettingsForm : Form
    {
        private ComboBox cb;
        private Button ok, cancel;
        public string SelectedKey { get { return cb.SelectedItem.ToString(); } }

        public static readonly string[] KeysList = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Pause", "ScrollLock", "Insert" };

        public SettingsForm(string current)
        {
            Icon = AppIcon.Get();
            Text = "IDShot - Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            ClientSize = new Size(320, 150);
            Font = new Font("Microsoft YaHei UI", 9.5F);
            var lbl = new Label();
            lbl.Text = "Capture hotkey (single key, no modifiers):";
            lbl.Location = new Point(20, 20);
            lbl.AutoSize = true;
            Controls.Add(lbl);
            cb = new ComboBox();
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.Location = new Point(20, 50);
            cb.Width = 280;
            foreach (string k in KeysList) cb.Items.Add(k);
            if (!cb.Items.Contains(current)) cb.Items.Add(current);
            cb.SelectedItem = current;
            Controls.Add(cb);
            ok = new Button();
            ok.Text = "OK";
            ok.Location = new Point(130, 100);
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);
            cancel = new Button();
            cancel.Text = "Cancel";
            cancel.Location = new Point(220, 100);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }

    static class HotkeyUtil
    {
        public static uint ToVk(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            string u = name.Trim().ToUpperInvariant();
            if (u.Length >= 2 && u[0] == 'F')
            {
                int n;
                if (int.TryParse(u.Substring(1), out n) && n >= 1 && n <= 12)
                    return (uint)(0x70 + n - 1);
            }
            switch (u)
            {
                case "PAUSE": return 0x13;
                case "SCROLLLOCK": return 0x91;
                case "INSERT": return 0x2D;
                case "HOME": return 0x24;
                case "END": return 0x23;
                case "DELETE": return 0x2E;
            }
            return 0;
        }
    }

    // 首次设置向导
    static class SetupWizard
    {
        public static AppConfig Run(SysOcr worker)
        {
            while (true)
            {
                using (var f = new SetupForm())
                {
                    if (f.ShowDialog() != DialogResult.OK) return null;
                }
                Rectangle? sel = RegionSelector.SelectRegion();
                if (!sel.HasValue)
                {
                    MessageBox.Show("No valid area was selected. Please select again.", "IDShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    continue;
                }
                Rectangle r = sel.Value;
                Rectangle? selText = RegionSelector.SelectTextArea(r);
                if (!selText.HasValue)
                {
                    MessageBox.Show("The text area must be completely inside the capture area. Please select again.", "IDShot", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    continue;
                }
                Rectangle rt = selText.Value;
                RectangleF roi = new RectangleF((float)(rt.X - r.X) / r.Width, (float)(rt.Y - r.Y) / r.Height, (float)rt.Width / r.Width, (float)rt.Height / r.Height);
                string previewText = null;
                string roiInput = Path.Combine(Paths.TmpDir, "preview_roi.png");
                try
                {
                    Directory.CreateDirectory(Paths.TmpDir);
                    using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.CopyFromScreen(r.X, r.Y, 0, 0, new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                        }
                        CaptureEngine.PrepareRoiForOcr(bmp, CaptureEngine.GetRoiPixelRect(roi, r.Width, r.Height), roiInput);
                        if (worker != null) previewText = worker.Recognize(roiInput, 15000);
                    }
                }
                catch (Exception ex)
                {
                    Paths.Log("preview failed: " + ex.Message);
                }
                finally
                {
                    try { if (File.Exists(roiInput)) File.Delete(roiInput); } catch { }
                }
                string info = string.Format(
                    "Capture area: X={0}, Y={1}, W={2}, H={3}\nText area: left {4:0.#}%, top {5:0.#}%, width {6:0.#}%, height {7:0.#}%\nFile name preview: {8}\n\nClick OK to save; click Cancel to select again.",
                    r.X, r.Y, r.Width, r.Height,
                    roi.X * 100, roi.Y * 100, roi.Width * 100, roi.Height * 100,
                    string.IsNullOrEmpty(previewText) ? "Not recognized (files will be saved as Unconfirmed_yyyyMMdd_HHmmss.png)" : previewText);
                var dr = MessageBox.Show(info, "Confirm capture area", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                if (dr != DialogResult.OK) continue;

                var cfg = new AppConfig();
                var tpl = new TemplateProfile();
                tpl.Id = "default";
                tpl.Title = "Default";
                tpl.X = r.X; tpl.Y = r.Y; tpl.W = r.Width; tpl.H = r.Height;
                tpl.TextX = Math.Round(roi.X, 4);
                tpl.TextY = Math.Round(roi.Y, 4);
                tpl.TextW = Math.Round(roi.Width, 4);
                tpl.TextH = Math.Round(roi.Height, 4);
                cfg.Templates.Add(tpl);
                cfg.ActiveTemplate = "default";
                return cfg;
            }
        }

        class SetupForm : Form
        {
            public SetupForm()
            {
                Icon = AppIcon.Get();
                Text = "IDShot - First-time Setup";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MaximizeBox = false;
                MinimizeBox = false;
                TopMost = true;
                ClientSize = new Size(520, 440);
                Font = new Font("Microsoft YaHei UI", 10F);
                var title = new Label();
                title.Text = "Welcome to IDShot";
                title.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
                title.Location = new Point(24, 20);
                title.AutoSize = true;
                Controls.Add(title);
                var body = new Label();
                body.Text = "Step 1: Click [Start Selection], then drag over the area to capture.\r\n"
                    + "Step 2: When prompted, drag directly on the screen over the text to read (for example a name or a date); that text becomes the file name.\r\n\r\n"
                    + "· The screen does not dim; only a thin green border is shown.\r\n"
                    + "· You can re-select both areas later from the tray menu.";
                body.Location = new Point(24, 66);
                body.Size = new Size(470, 310);
                Controls.Add(body);
                var btnStart = new Button();
                btnStart.Text = "Start Selection";
                btnStart.Location = new Point(250, 382);
                btnStart.Size = new Size(180, 32);
                btnStart.DialogResult = DialogResult.OK;
                Controls.Add(btnStart);
                var btnExit = new Button();
                btnExit.Text = "Exit";
                btnExit.Location = new Point(440, 382);
                btnExit.Size = new Size(72, 32);
                btnExit.DialogResult = DialogResult.Cancel;
                Controls.Add(btnExit);
                AcceptButton = btnStart;
                CancelButton = btnExit;
            }
        }
    }

    // 快捷方式
    static class Shortcuts
    {
        public static void CreateAll()
        {
            string exe = Application.ExecutablePath;
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CreateOne(Path.Combine(desktop, "IDShot.lnk"), exe);
            try { CreateOne(Path.Combine(programs, "IDShot.lnk"), exe); } catch { }
        }

        public static void CreateOne(string lnkPath, string exe)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            object shell = Activator.CreateInstance(t);
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type sct = sc.GetType();
            sct.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
            sct.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(exe) });
            sct.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { exe + ",0" });
            sct.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "IDShot: one-click fixed-region capture, named by recognized text" });
            sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
    }

    // 驻留窗体
    class ResidentForm : Form
    {
        public event Action CaptureRequested;
        public event Action StopRequested;

        public ResidentForm()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(-32000, -32000, 1, 1);
            IntPtr h = Handle;
        }

        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312)
            {
                if (m.WParam.ToInt32() == 1)
                {
                    Action h = CaptureRequested;
                    if (h != null) h();
                }
                return;
            }
            base.WndProc(ref m);
        }

        public void NotifyStop()
        {
            Action h = StopRequested;
            if (h != null) h();
        }
    }

    // 托盘
    class TrayApp : ApplicationContext
    {
        private AppConfig cfg;
        private SysOcr worker;
        private ResidentForm form;
        private NotifyIcon notify;
        private ContextMenuStrip menu;
        private ToolStripMenuItem itemCapture;
        private ToolStripMenuItem itemSound;
        private EventWaitHandle evCapture;
        private EventWaitHandle evStop;
        private Thread watcher;
        private bool busy = false;
        private uint hotkeyVk = 0;
        private bool hotkeyOk = false;

        public TrayApp(AppConfig cfg, SysOcr worker, bool initialCapture)
        {
            this.cfg = cfg;
            this.worker = worker;
            form = new ResidentForm();
            form.CaptureRequested += delegate { DoCapture(); };
            form.StopRequested += delegate { Shutdown(); };

            evCapture = new EventWaitHandle(false, EventResetMode.AutoReset, Paths.EventCapture);
            evStop = new EventWaitHandle(false, EventResetMode.AutoReset, Paths.EventStop);

            BuildTray();
            RegisterCurrentHotkey();

            watcher = new Thread(WatchEvents);
            watcher.IsBackground = true;
            watcher.Start();

            if (initialCapture)
            {
                form.BeginInvoke((Action)delegate { DoCapture(); });
            }
        }

        private void WatchEvents()
        {
            WaitHandle[] handles = new WaitHandle[] { evCapture, evStop };
            while (true)
            {
                int idx;
                try { idx = WaitHandle.WaitAny(handles); }
                catch { break; }
                if (idx == 0)
                {
                    try { form.BeginInvoke((Action)delegate { DoCapture(); }); } catch { }
                }
                else if (idx == 1)
                {
                    try { form.BeginInvoke((Action)delegate { Shutdown(); }); } catch { }
                    break;
                }
            }
        }

        private void BuildTray()
        {
            notify = new NotifyIcon();
            notify.Icon = AppIcon.Get();
            notify.Text = "IDShot";
            menu = new ContextMenuStrip();

            itemCapture = new ToolStripMenuItem("Capture Now  (" + cfg.Hotkey + ")");
            itemCapture.Click += delegate { DoCapture(); };
            menu.Items.Add(itemCapture);

            var itemReselect = new ToolStripMenuItem("Re-select capture and text area...");
            itemReselect.Click += delegate { DoReselect(); };
            menu.Items.Add(itemReselect);

            itemSound = new ToolStripMenuItem("Sound");
            itemSound.CheckOnClick = false;
            itemSound.Checked = cfg.SoundEnabled;
            itemSound.Click += delegate
            {
                cfg.SoundEnabled = !cfg.SoundEnabled;
                itemSound.Checked = cfg.SoundEnabled;
                try { ConfigStore.Save(cfg); } catch { }
            };
            menu.Items.Add(itemSound);

            var itemSettings = new ToolStripMenuItem("Hotkey Settings...");
            itemSettings.Click += delegate { DoSettings(); };
            menu.Items.Add(itemSettings);

            menu.Items.Add(new ToolStripSeparator());

            var itemOpen = new ToolStripMenuItem("Open Screenshots Folder");
            itemOpen.Click += delegate
            {
                try
                {
                    string dir = cfg.GetSaveDir();
                    Directory.CreateDirectory(dir);
                    Process.Start("explorer.exe", "\"" + dir + "\"");
                }
                catch { }
            };
            menu.Items.Add(itemOpen);

            var itemExit = new ToolStripMenuItem("Exit");
            itemExit.Click += delegate { Shutdown(); };
            menu.Items.Add(itemExit);

            // 多模板菜单
            if (cfg.Templates != null && cfg.Templates.Count > 1)
            {
                var itemTpl = new ToolStripMenuItem("Switch Template");
                foreach (var t in cfg.Templates)
                {
                    var ti = new ToolStripMenuItem(t.Title);
                    string id = t.Id;
                    ti.Checked = (cfg.GetActive() != null && cfg.GetActive().Id == id);
                    ti.Click += delegate
                    {
                        cfg.ActiveTemplate = id;
                        try { ConfigStore.Save(cfg); } catch { }
                    };
                    itemTpl.DropDownItems.Add(ti);
                }
                menu.Items.Insert(1, itemTpl);
            }

            notify.ContextMenuStrip = menu;
            notify.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) DoCapture();
            };
            notify.Visible = true;
        }

        private void RegisterCurrentHotkey()
        {
            uint vk = HotkeyUtil.ToVk(cfg.Hotkey);
            if (vk == 0) { cfg.Hotkey = "F9"; vk = HotkeyUtil.ToVk("F9"); }
            hotkeyVk = vk;
            hotkeyOk = Native.RegisterHotKey(form.Handle, 1, 0, vk);
            if (!hotkeyOk)
            {
                Paths.Log("hotkey register failed: " + cfg.Hotkey);
                try { notify.ShowBalloonTip(3000, "IDShot", "Hotkey " + cfg.Hotkey + " is already used by another program. You can still capture by clicking the icon, or choose another key in Hotkey Settings.", ToolTipIcon.Warning); } catch { }
            }
        }

        private void DoSettings()
        {
            using (var f = new SettingsForm(cfg.Hotkey))
            {
                if (f.ShowDialog() != DialogResult.OK) return;
                string newKey = f.SelectedKey;
                if (newKey == cfg.Hotkey) return;
                uint newVk = HotkeyUtil.ToVk(newKey);
                if (newVk == 0) return;
                if (hotkeyOk) Native.UnregisterHotKey(form.Handle, 1);
                bool ok = Native.RegisterHotKey(form.Handle, 1, 0, newVk);
                if (!ok)
                {
                    MessageBox.Show("Failed to register hotkey " + newKey + " (it may be in use). The previous hotkey was restored.", "IDShot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    hotkeyOk = Native.RegisterHotKey(form.Handle, 1, 0, hotkeyVk);
                }
                else
                {
                    cfg.Hotkey = newKey;
                    hotkeyVk = newVk;
                    hotkeyOk = true;
                    itemCapture.Text = "Capture Now  (" + newKey + ")";
                    try { ConfigStore.Save(cfg); } catch { }
                }
            }
        }

        private void DoReselect()
        {
            if (busy) return;
            busy = true;
            try
            {
                Rectangle? sel = RegionSelector.SelectRegion();
                if (!sel.HasValue) return;
                Rectangle r = sel.Value;
                var tpl = cfg.GetActive();
                if (tpl == null) return;
                Rectangle? selText = RegionSelector.SelectTextArea(r);
                if (!selText.HasValue) return;
                Rectangle rt = selText.Value;
                tpl.X = r.X; tpl.Y = r.Y; tpl.W = r.Width; tpl.H = r.Height;
                tpl.TextX = Math.Round((double)(rt.X - r.X) / r.Width, 4);
                tpl.TextY = Math.Round((double)(rt.Y - r.Y) / r.Height, 4);
                tpl.TextW = Math.Round((double)rt.Width / r.Width, 4);
                tpl.TextH = Math.Round((double)rt.Height / r.Height, 4);
                try { ConfigStore.Save(cfg); } catch { }
                CaptureEngine.FlashFrame(r);
                try { notify.ShowBalloonTip(2000, "IDShot", string.Format("Capture area and text area updated: {0} x {1}", r.Width, r.Height), ToolTipIcon.Info); } catch { }
                Paths.Log(string.Format("region updated ({0},{1},{2},{3}) text={4:0.###},{5:0.###},{6:0.###},{7:0.###}", r.X, r.Y, r.Width, r.Height, tpl.TextX, tpl.TextY, tpl.TextW, tpl.TextH));
            }
            finally { busy = false; }
        }

        private void DoCapture()
        {
            if (busy) return;
            busy = true;
            try
            {
                var tpl = cfg.GetActive();
                string path = CaptureEngine.CaptureOnce(cfg, tpl, worker, true);
                if (path == null)
                {
                    try { notify.ShowBalloonTip(2500, "IDShot", "Capture failed: the area may be outside the screen. Right-click the tray icon to re-select.", ToolTipIcon.Error); } catch { }
                }
            }
            catch (Exception ex)
            {
                Paths.Log("capture exception: " + ex.Message);
            }
            finally { busy = false; }
        }

        private void Shutdown()
        {
            try { Native.UnregisterHotKey(form.Handle, 1); } catch { }
            try { if (notify != null) { notify.Visible = false; notify.Dispose(); } } catch { }
            try { if (worker != null) worker.Dispose(); } catch { }
            try { evCapture.Close(); } catch { }
            try { evStop.Close(); } catch { }
            Paths.Log("exit");
            this.ExitThread();
        }
    }

    // 桌面路径拦截：位于系统桌面目录或路径含 Desktop/桌面 目录段即禁止启动
    static class DesktopGuard
    {
        private static readonly string[] DesktopSegments = { "desktop", "桌面" };

        public static bool IsBlockedPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                string full = Path.GetFullPath(path);
                string[] parts = full.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string seg in parts)
                {
                    string s = seg.Trim().TrimEnd('.', ' ');
                    foreach (string bad in DesktopSegments)
                    {
                        if (string.Equals(s, bad, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                return false;
            }
            catch { return false; }
        }

        public static bool IsBlocked()
        {
            try
            {
                string baseDir = Paths.BaseDir;
                if (IsBlockedPath(baseDir)) return true;
                string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (IsUnder(baseDir, userDesktop)) return true;
                string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (IsUnder(baseDir, publicDesktop)) return true;
                return false;
            }
            catch { return false; }
        }

        private static bool IsUnder(string path, string root)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root)) return false;
                string p = Path.GetFullPath(path).TrimEnd('\\', '/');
                string r = Path.GetFullPath(root).TrimEnd('\\', '/');
                if (p.Length == 0 || r.Length == 0) return false;
                if (string.Equals(p, r, StringComparison.OrdinalIgnoreCase)) return true;
                return p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    // 程序入口
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool dpiOk = false;
            try { dpiOk = Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            if (!dpiOk) { try { Native.SetProcessDPIAware(); } catch { } }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 桌面路径拦截：命中即弹窗退出
            if (DesktopGuard.IsBlocked())
            {
                try
                {
                    MessageBox.Show("ILLEGAL PATH - Launching from this path is disabled.", "IDShot - Illegal Path", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
                Environment.ExitCode = 4;
                return;
            }

            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";

            if (mode == "--stop")
            {
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting(Paths.EventStop)) ev.Set();
                }
                catch { }
                return;
            }

            if (mode == "--shoot")
            {
                RunShoot(args);
                return;
            }

            if (mode == "--ocr-file")
            {
                RunOcrFile(args);
                return;
            }

            if (mode == "--make-shortcuts")
            {
                try { Shortcuts.CreateAll(); } catch (Exception ex) { Paths.Log("shortcut error: " + ex.Message); }
                return;
            }

            if (mode == "--select-test")
            {
                Rectangle? r = RegionSelector.SelectRegion();
                Directory.CreateDirectory(Paths.DataDir);
                string txt = r.HasValue ? string.Format("{0},{1},{2},{3}", r.Value.X, r.Value.Y, r.Value.Width, r.Value.Height) : "CANCEL";
                File.WriteAllText(Paths.LastResultFile, txt, new UTF8Encoding(false));
                return;
            }

            Mutex mutex = null;
            bool createdNew = false;
            try
            {
                mutex = new Mutex(true, Paths.MutexName, out createdNew);
                if (!createdNew)
                {
                    try { using (var ev = EventWaitHandle.OpenExisting(Paths.EventCapture)) ev.Set(); } catch { }
                    return;
                }

                AppConfig cfg = ConfigStore.Load();
                bool needSetup = (cfg == null) || (mode == "--setup");

                var worker = new SysOcr();
                worker.Warmup();
                if (!worker.Available)
                {
                    try
                    {
                        MessageBox.Show(
                            "Chinese OCR is not available (Windows.Media.Ocr lacks the zh-Hans-CN OCR language pack).\r\n\r\n"
                            + "The app can still capture screenshots, but names cannot be recognized; files will be saved as Unconfirmed_yyyyMMdd_HHmmss.png.\r\n\r\n"
                            + "Install the language pack offline as administrator (place the OCR .cab files in D:\\ocrpkg first):\r\n"
                            + "DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\\ocrpkg /LimitAccess\r\n\r\n"
                            + "Restart IDShot after installation.",
                            "IDShot - Missing OCR Language Pack", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    catch { }
                }

                if (needSetup)
                {
                    cfg = SetupWizard.Run(worker);
                    if (cfg == null) return;
                    ConfigStore.Save(cfg);
                    try { Shortcuts.CreateAll(); } catch (Exception ex) { Paths.Log("shortcut error: " + ex.Message); }
                    string msg = "Setup complete!\r\n\r\n"
                        + "A shortcut \"IDShot\" has been created on the Desktop and in the Start Menu.\r\n"
                        + "Right-click the desktop shortcut and choose Pin to taskbar. Then click the icon or press " + cfg.Hotkey + " to capture.\r\n\r\n"
                        + "· Files are named after the recognized name\r\n"
                        + "· Duplicate names get _2, _3 ...\r\n"
                        + "· Unrecognized results are saved as Unconfirmed_yyyyMMdd_HHmmss.png\r\n"
                        + "· Sound can be toggled from the tray icon menu";
                    MessageBox.Show(msg, "IDShot - Setup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    var ctx0 = new TrayApp(cfg, worker, false);
                    Application.Run(ctx0);
                }
                else
                {
                    bool initialCapture = (mode != "--no-capture");
                    var ctx = new TrayApp(cfg, worker, initialCapture);
                    Application.Run(ctx);
                }
            }
            catch (Exception ex)
            {
                Paths.Log("fatal: " + ex.ToString());
                try { MessageBox.Show("IDShot failed to start:\r\n" + ex.Message, "IDShot", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
            }
            finally
            {
                try { if (mutex != null) { try { mutex.ReleaseMutex(); } catch { } mutex.Dispose(); } } catch { }
            }
        }

        static void RunOcrFile(string[] args)
        {
            string outPath = Paths.LastResultFile;
            try
            {
                Directory.CreateDirectory(Paths.DataDir);
                if (args.Length < 2 || !File.Exists(args[1]))
                {
                    File.WriteAllText(outPath, "NO|file_not_found", new UTF8Encoding(false));
                    Environment.ExitCode = 2;
                    return;
                }
                var worker = new SysOcr();
                var sw = Stopwatch.StartNew();
                string name = worker.Recognize(args[1], 15000);
                sw.Stop();
                if (string.IsNullOrEmpty(name))
                    File.WriteAllText(outPath, "NO|" + worker.Status + "|" + sw.ElapsedMilliseconds, new UTF8Encoding(false));
                else
                    File.WriteAllText(outPath, "OK|" + name + "|" + sw.ElapsedMilliseconds, new UTF8Encoding(false));
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(outPath, "NO|error|" + ex.Message, new UTF8Encoding(false)); } catch { }
                Environment.ExitCode = 3;
            }
        }

        static void RunShoot(string[] args)
        {
            try
            {
                var cfg = ConfigStore.Load();
                if (cfg == null || cfg.GetActive() == null)
                {
                    Directory.CreateDirectory(Paths.DataDir);
                    File.WriteAllText(Paths.LastResultFile, "FAIL|no_config", new UTF8Encoding(false));
                    Environment.ExitCode = 2;
                    return;
                }
                bool feedback = true;
                if (args.Length > 1 && args[1] == "--quiet") feedback = false;
                var worker = new SysOcr();
                string result = CaptureEngine.CaptureOnce(cfg, cfg.GetActive(), worker, feedback);
                worker.Dispose();
                Directory.CreateDirectory(Paths.DataDir);
                File.WriteAllText(Paths.LastResultFile, result == null ? "FAIL" : result, new UTF8Encoding(false));
                Environment.ExitCode = result == null ? 1 : 0;
            }
            catch (Exception ex)
            {
                Paths.Log("--shoot error: " + ex.ToString());
                try { File.WriteAllText(Paths.LastResultFile, "FAIL|" + ex.Message, new UTF8Encoding(false)); } catch { }
                Environment.ExitCode = 3;
            }
        }
    }
}
