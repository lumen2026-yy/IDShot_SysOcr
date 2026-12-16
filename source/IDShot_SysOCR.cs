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
    // ------------------------------------------------------------------
    // 基础路径与日志
    // ------------------------------------------------------------------
    static class Paths
    {
        public static string BaseDir = Path.GetDirectoryName(Application.ExecutablePath);
        public static string OcrDir = Path.Combine(BaseDir, "ocr");
        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IDShot");
        public static string ConfigFile = Path.Combine(DataDir, "config.json");
        public static string LogFile = Path.Combine(DataDir, "idshot.log");
        public static string TmpDir = Path.Combine(DataDir, "tmp");
        public static string TempImage = Path.Combine(TmpDir, "capture.png");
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

    // ------------------------------------------------------------------
    // 配置（模板列表已预留，以后可增加多个区域）
    // ------------------------------------------------------------------
    public class TemplateProfile
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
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
                return cfg;
            }
            catch (Exception ex)
            {
                Paths.Log("config load error: " + ex.Message);
                return null;
            }
        }

        public static void Save(AppConfig cfg)
        {
            Directory.CreateDirectory(Paths.DataDir);
            var ser = new JavaScriptSerializer();
            string json = ser.Serialize(cfg);
            File.WriteAllText(Paths.ConfigFile, json, new UTF8Encoding(false));
        }
    }

    // ------------------------------------------------------------------
    // Win32 辅助
    // ------------------------------------------------------------------
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }

    // 不抢焦点、鼠标可穿透的顶层窗体（用于边框 / 提示，不遮罩屏幕）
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

    // 只画一圈细边框 + 提示条，不铺任何遮罩
    class FrameOverlay : IDisposable
    {
        private Form[] sides = new Form[4];
        private Form hintForm;
        private Label hintLabel;
        private const int Thickness = 3;

        public FrameOverlay(Color color)
        {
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
            hintForm = new NoActivateForm();
            hintForm.FormBorderStyle = FormBorderStyle.None;
            hintForm.StartPosition = FormStartPosition.Manual;
            hintForm.ShowInTaskbar = false;
            hintForm.TopMost = true;
            hintForm.BackColor = Color.FromArgb(32, 32, 32);
            hintForm.Padding = new Padding(14, 7, 14, 7);
            hintForm.AutoSize = true;
            hintLabel = new Label();
            hintLabel.AutoSize = true;
            hintLabel.ForeColor = Color.White;
            hintLabel.BackColor = Color.FromArgb(32, 32, 32);
            hintLabel.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Regular);
            hintForm.Controls.Add(hintLabel);
        }

        public void ShowHint(string text)
        {
            hintLabel.Text = text;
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
            int t = Thickness;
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
                hintLabel.Text = hintText;
                ShowHint(hintText);
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < 4; i++) { try { sides[i].Close(); sides[i].Dispose(); } catch { } }
            try { hintForm.Close(); hintForm.Dispose(); } catch { }
        }
    }

    // ------------------------------------------------------------------
    // 无遮罩框选：全屏窗体只有 1% 不透明度（肉眼几乎不可见），只负责接收鼠标；
    // 边框和提示由独立穿透小窗显示，屏幕本身不变暗。
    // ------------------------------------------------------------------
    class SelectForm : Form
    {
        public FrameOverlay Overlay;
        public bool Cancelled = false;
        public Rectangle Result = Rectangle.Empty;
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
            Text = "选择截图区域";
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
                if (Overlay != null) Overlay.ShowHint("按住鼠标左键拖动框选截图区域    ·    右键 / Esc 取消");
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
                    Overlay.UpdateFrame(r, string.Format("松开鼠标确认：{0} × {1}    ·    右键 / Esc 取消", r.Width, r.Height));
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
        public static Rectangle? SelectRegion()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            using (var overlay = new FrameOverlay(Color.FromArgb(0, 220, 90)))
            using (var f = new SelectForm(vs))
            {
                f.Overlay = overlay;
                f.ShowDialog();
                overlay.HideAll();
                if (f.Cancelled) return null;
                Rectangle r = f.Result;
                if (r.Width < 8 || r.Height < 8) return null;
                return r;
            }
        }
    }

    // ------------------------------------------------------------------
    // 截图 + 边框闪烁反馈 + 保存
    // ------------------------------------------------------------------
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
            try
            {
                using (var overlay = new FrameOverlay(Color.FromArgb(0, 200, 90)))
                {
                    overlay.ShowFrame(r, null);
                    Application.DoEvents();
                    Thread.Sleep(260);
                    overlay.HideAll();
                    Application.DoEvents();
                }
            }
            catch { }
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
            if (worker != null) rawName = worker.Recognize(tmp, 15000);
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
                string stamp = "待确认_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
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

    // ------------------------------------------------------------------
    // 系统 OCR（Windows.Media.Ocr，经 WinRT 投影反射调用）
    // 不依赖任何外部 OCR 引擎 / Python / 模型文件；需要系统已装 zh-Hans-CN 识别语言包
    // ------------------------------------------------------------------
    class SysOcr : IDisposable
    {
        private object engine;
        private bool initTried;
        private string status = "未初始化";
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

        // ---------------- WinRT 基础 ----------------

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
                    status = "当前系统不支持 Windows.Media.Ocr";
                    return;
                }

                object eng = null;
                string tag = null;

                // 1) 首选简体中文
                try
                {
                    object lang = Activator.CreateInstance(tLanguage, new object[] { "zh-Hans-CN" });
                    if (lang != null) eng = InvokeStatic(tOcrEngine, "TryCreateFromLanguage", 1, lang);
                    if (eng != null) tag = "zh-Hans-CN";
                }
                catch { }

                // 2) 用户语言列表里如果有中文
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

                // 3) 任意可用的中文识别语言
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
                    status = "未安装中文 OCR 语言包（需要 zh-Hans-CN）";
                    return;
                }
                engine = eng;
                status = "Windows.Media.Ocr / " + tag;
            }
            catch (Exception ex)
            {
                engine = null;
                status = "系统 OCR 初始化失败: " + ex.Message;
            }
        }

        // ---------------- 识别 ----------------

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
                    string nm = ExtractName(rows);
                    if (nm != null) return nm;
                    LogRows("sysocr no-name rows", rows);

                    // 失败重试：二值化压低浅灰半透明水印（数字/字母水印常见），只保留深色印刷文字
                    int[] thresholds = { 135, 110 };
                    foreach (int th in thresholds)
                    {
                        string bin = null;
                        try
                        {
                            bin = TryBinarize(full, th);
                            List<Row> rows2 = RecognizeRaw(bin, timeoutMs);
                            nm = ExtractName(rows2);
                            if (nm != null)
                            {
                                Paths.Log("sysocr: binarize retry ok (th=" + th + ")");
                                return nm;
                            }
                            LogRows("sysocr no-name rows (bin th=" + th + ")", rows2);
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
            StringBuilder dbg = new StringBuilder();
            foreach (Row rr in rows)
                dbg.AppendFormat("[{0}@{1:0},{2:0}-{3:0},h{4:0}] ", rr.Text, rr.X1, rr.Cy, rr.X2, rr.H);
            Paths.Log(tag + ": " + dbg.ToString());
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

        // 灰度二值化：亮度低于阈值的像素置黑，其余置白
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

        // ---------------- 姓名提取（与 worker.py 同规则） ----------------

        private const string CJK = "\u3400-\u4dbf\u4e00-\u9fff";
        private static readonly Regex NameRegex = new Regex("^[" + CJK + "]{1,12}(?:·[" + CJK + "]{1,12})*$");
        private static readonly string[] LABEL_WORDS = { "姓名", "性别", "民族", "出生", "住址", "公民身份号码", "签发机关", "有效期限" };
        private static readonly string[] CUT_WORDS = { "性别", "民族", "出生", "住址", "公民身份号码", "签发机关", "有效期限" };
        private const string PUNCT = "：:，,。.、;；-—_()（）[]【】|｜ .";

        private static string CleanCandidate(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string raw = s.Trim();
            foreach (string kw in CUT_WORDS)
            {
                int idx = raw.IndexOf(kw, StringComparison.Ordinal);
                if (idx > 0) raw = raw.Substring(0, idx);
            }
            raw = raw.Trim();
            raw = Regex.Replace(raw, @"^姓\s*名\s*[:：]?\s*", "");
            raw = raw.Trim(PUNCT.ToCharArray());
            string[] parts = raw.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "";
            string outp = parts[0];
            int i = 1;
            while (i < parts.Length)
            {
                string p = parts[i].Trim(PUNCT.ToCharArray());
                if ((p == "·" || p == "•" || p == "・" || p == "." || p == "．" || p == "-") && i + 1 < parts.Length)
                {
                    outp += "·" + parts[i + 1].Trim(PUNCT.ToCharArray());
                    i += 2;
                }
                else break;
            }
            outp = outp.Trim(PUNCT.ToCharArray());
            outp = outp.Replace('•', '·').Replace('・', '·').Replace('．', '·').Replace('.', '·');
            outp = Regex.Replace(outp, "·+", "·");
            Match m = Regex.Match(outp, "[" + CJK + "·]");
            if (m.Success) outp = outp.Substring(m.Index);
            m = Regex.Match(outp, "[^" + CJK + "·]");
            if (m.Success) outp = outp.Substring(0, m.Index);
            outp = outp.Trim('·');
            return outp;
        }

        private static bool ValidName(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.Length < 2 || s.Length > 20) return false;
            foreach (string kw in LABEL_WORDS)
                if (s.IndexOf(kw, StringComparison.Ordinal) >= 0) return false;
            if (s == "男" || s == "女") return false;
            return NameRegex.IsMatch(s);
        }

        private static string ExtractName(List<Row> items)
        {
            // 第一轮：含“姓名”标签的行
            foreach (Row it in items)
            {
                int idx = it.Text.IndexOf("姓名", StringComparison.Ordinal);
                if (idx < 0) continue;
                string rem = it.Text.Substring(idx + 2);
                string cand = CleanCandidate(rem);
                if (ValidName(cand)) return cand;
                var row = new List<Row>();
                foreach (Row o in items)
                {
                    if (ReferenceEquals(o, it)) continue;
                    if (o.X1 >= it.X2 - 12 && Math.Abs(o.Cy - it.Cy) <= Math.Max(Math.Max(it.H, o.H), 12.0) * 0.8)
                        row.Add(o);
                }
                row.Sort(delegate(Row a, Row b) { return a.X1.CompareTo(b.X1); });
                foreach (Row o in row)
                {
                    cand = CleanCandidate(o.Text);
                    if (ValidName(cand)) return cand;
                    bool hit = false;
                    foreach (string kw in CUT_WORDS)
                        if (o.Text.IndexOf(kw, StringComparison.Ordinal) >= 0) { hit = true; break; }
                    if (hit) break;
                }
            }
            // 第二轮：标签被拆成“姓”“名”两个相邻行时，按坐标拼接
            foreach (Row it in items)
            {
                if (it.Text != "姓" && it.Text != "姓:") continue;
                Row ming = null;
                foreach (Row o in items)
                {
                    if (ReferenceEquals(o, it)) continue;
                    if (o.X1 >= it.X2 - 4 && o.X1 <= it.X2 + Math.Max(it.H * 2.0, 40) && Math.Abs(o.Cy - it.Cy) <= Math.Max(it.H, o.H) * 0.8)
                    {
                        ming = o;
                        break;
                    }
                }
                if (ming == null) continue;
                double labelRight = Math.Max(it.X2, ming.X2);
                double cy = (it.Cy + ming.Cy) / 2.0;
                var row = new List<Row>();
                foreach (Row o in items)
                {
                    if (ReferenceEquals(o, it) || ReferenceEquals(o, ming)) continue;
                    if (o.X1 >= labelRight - 12 && Math.Abs(o.Cy - cy) <= Math.Max(Math.Max(it.H, o.H), 12.0) * 0.9)
                        row.Add(o);
                }
                row.Sort(delegate(Row a, Row b) { return a.X1.CompareTo(b.X1); });
                foreach (Row o in row)
                {
                    string cand = CleanCandidate(o.Text);
                    if (ValidName(cand)) return cand;
                }
            }
            return null;
        }
    }

    // ------------------------------------------------------------------
    // 设置热键对话框
    // ------------------------------------------------------------------
    class SettingsForm : Form
    {
        private ComboBox cb;
        private Button ok, cancel;
        public string SelectedKey { get { return cb.SelectedItem.ToString(); } }

        public static readonly string[] KeysList = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Pause", "ScrollLock", "Insert" };

        public SettingsForm(string current)
        {
            Text = "身份证截图 - 设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            ClientSize = new Size(320, 150);
            Font = new Font("Microsoft YaHei UI", 9.5F);
            var lbl = new Label();
            lbl.Text = "截图热键（单键，不使用组合键）：";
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
            ok.Text = "确定";
            ok.Location = new Point(130, 100);
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);
            cancel = new Button();
            cancel.Text = "取消";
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

    // ------------------------------------------------------------------
    // 首次设置向导
    // ------------------------------------------------------------------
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
                    MessageBox.Show("没有框选到有效区域，请重新框选。", "身份证截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    continue;
                }
                Rectangle r = sel.Value;
                string previewName = null;
                string previewPath = null;
                try
                {
                    Directory.CreateDirectory(Paths.TmpDir);
                    string tmp = Path.Combine(Paths.TmpDir, "preview.png");
                    using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.CopyFromScreen(r.X, r.Y, 0, 0, new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                        }
                        bmp.Save(tmp, ImageFormat.Png);
                    }
                    previewPath = tmp;
                    if (worker != null) previewName = worker.Recognize(tmp, 15000);
                }
                catch (Exception ex)
                {
                    Paths.Log("preview failed: " + ex.Message);
                }
                string info = string.Format(
                    "已选定区域：X={0}, Y={1}, 宽={2}, 高={3}\n试识别姓名：{4}\n\n点击【确定】保存设置；点击【取消】重新框选。",
                    r.X, r.Y, r.Width, r.Height,
                    string.IsNullOrEmpty(previewName) ? "未识别（以后将保存为 待确认_时间戳.png）" : previewName);
                var dr = MessageBox.Show(info, "确认截图区域", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                try { if (previewPath != null && File.Exists(previewPath)) File.Delete(previewPath); } catch { }
                if (dr != DialogResult.OK) continue;

                var cfg = new AppConfig();
                var tpl = new TemplateProfile();
                tpl.Id = "default";
                tpl.Title = "默认模板";
                tpl.X = r.X; tpl.Y = r.Y; tpl.W = r.Width; tpl.H = r.Height;
                cfg.Templates.Add(tpl);
                cfg.ActiveTemplate = "default";
                return cfg;
            }
        }

        class SetupForm : Form
        {
            public SetupForm()
            {
                Text = "身份证截图 - 首次设置";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MaximizeBox = false;
                MinimizeBox = false;
                TopMost = true;
                ClientSize = new Size(520, 250);
                Font = new Font("Microsoft YaHei UI", 10F);
                var title = new Label();
                title.Text = "欢迎使用身份证截图";
                title.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
                title.Location = new Point(24, 20);
                title.AutoSize = true;
                Controls.Add(title);
                var body = new Label();
                body.Text = "第 1 步：点击【开始框选】，然后在屏幕上按住鼠标左键，\r\n拖出身份证正反面复印件所在的区域，松开鼠标即可。\r\n\r\n"
                    + "· 框选时屏幕不会变暗，只有一圈细边框。\r\n"
                    + "· 以后可以随时在托盘图标右键菜单里【重新框选截图区域】。";
                body.Location = new Point(24, 66);
                body.Size = new Size(470, 120);
                Controls.Add(body);
                var btnStart = new Button();
                btnStart.Text = "开始框选";
                btnStart.Location = new Point(330, 195);
                btnStart.Size = new Size(80, 32);
                btnStart.DialogResult = DialogResult.OK;
                Controls.Add(btnStart);
                var btnExit = new Button();
                btnExit.Text = "退出";
                btnExit.Location = new Point(420, 195);
                btnExit.Size = new Size(76, 32);
                btnExit.DialogResult = DialogResult.Cancel;
                Controls.Add(btnExit);
                AcceptButton = btnStart;
                CancelButton = btnExit;
            }
        }
    }

    // ------------------------------------------------------------------
    // 快捷方式（WScript.Shell 晚绑定，不引入额外依赖）
    // ------------------------------------------------------------------
    static class Shortcuts
    {
        public static void CreateAll()
        {
            string exe = Application.ExecutablePath;
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CreateOne(Path.Combine(desktop, "身份证截图.lnk"), exe);
            try { CreateOne(Path.Combine(programs, "身份证截图.lnk"), exe); } catch { }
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
            sct.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "身份证截图：一键截取固定区域并按姓名命名" });
            sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
    }

    // ------------------------------------------------------------------
    // 驻留窗体（接收热键与跨进程信号）
    // ------------------------------------------------------------------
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

    // ------------------------------------------------------------------
    // 托盘应用上下文
    // ------------------------------------------------------------------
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
            notify.Icon = SystemIcons.Application;
            notify.Text = "身份证截图";
            menu = new ContextMenuStrip();

            itemCapture = new ToolStripMenuItem("立即截图  (" + cfg.Hotkey + ")");
            itemCapture.Click += delegate { DoCapture(); };
            menu.Items.Add(itemCapture);

            var itemReselect = new ToolStripMenuItem("重新框选截图区域…");
            itemReselect.Click += delegate { DoReselect(); };
            menu.Items.Add(itemReselect);

            itemSound = new ToolStripMenuItem("提示音");
            itemSound.CheckOnClick = false;
            itemSound.Checked = cfg.SoundEnabled;
            itemSound.Click += delegate
            {
                cfg.SoundEnabled = !cfg.SoundEnabled;
                itemSound.Checked = cfg.SoundEnabled;
                try { ConfigStore.Save(cfg); } catch { }
            };
            menu.Items.Add(itemSound);

            var itemSettings = new ToolStripMenuItem("设置热键…");
            itemSettings.Click += delegate { DoSettings(); };
            menu.Items.Add(itemSettings);

            menu.Items.Add(new ToolStripSeparator());

            var itemOpen = new ToolStripMenuItem("打开截图文件夹");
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

            var itemExit = new ToolStripMenuItem("退出");
            itemExit.Click += delegate { Shutdown(); };
            menu.Items.Add(itemExit);

            // 未来多模板入口：当配置里出现多个模板时自动显示模板子菜单
            if (cfg.Templates != null && cfg.Templates.Count > 1)
            {
                var itemTpl = new ToolStripMenuItem("切换模板");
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
                try { notify.ShowBalloonTip(3000, "身份证截图", "热键 " + cfg.Hotkey + " 被其他程序占用，仍可点击图标截图；可在右键菜单【设置热键】里更换。", ToolTipIcon.Warning); } catch { }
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
                    MessageBox.Show("热键 " + newKey + " 注册失败（可能被其他程序占用），已恢复原来的热键。", "身份证截图", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    hotkeyOk = Native.RegisterHotKey(form.Handle, 1, 0, hotkeyVk);
                }
                else
                {
                    cfg.Hotkey = newKey;
                    hotkeyVk = newVk;
                    hotkeyOk = true;
                    itemCapture.Text = "立即截图  (" + newKey + ")";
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
                tpl.X = r.X; tpl.Y = r.Y; tpl.W = r.Width; tpl.H = r.Height;
                try { ConfigStore.Save(cfg); } catch { }
                CaptureEngine.FlashFrame(r);
                try { notify.ShowBalloonTip(2000, "身份证截图", string.Format("截图区域已更新：{0} × {1}", r.Width, r.Height), ToolTipIcon.Info); } catch { }
                Paths.Log(string.Format("region updated ({0},{1},{2},{3})", r.X, r.Y, r.Width, r.Height));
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
                    try { notify.ShowBalloonTip(2500, "身份证截图", "截图失败：区域可能超出屏幕，请右键托盘图标重新框选。", ToolTipIcon.Error); } catch { }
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

    // ------------------------------------------------------------------
    // 桌面路径拦截：程序任何部分都禁止在桌面目录（含其子目录）启动
    //   规则一：程序所在目录等于或位于系统认定的桌面目录（当前用户桌面 / 公共桌面）之下
    //   规则二：严格按目录名，路径任意一级为 Desktop 或 桌面 即禁止
    // ------------------------------------------------------------------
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

    // ------------------------------------------------------------------
    // 程序入口
    // ------------------------------------------------------------------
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

            // 桌面路径拦截：程序任何部分禁止在桌面目录（含其子目录）启动；命中即弹窗退出，不读配置、不写日志
            if (DesktopGuard.IsBlocked())
            {
                try
                {
                    MessageBox.Show("警告，禁止当前路径启动。", "身份证截图", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                            "未检测到系统中文 OCR 组件（Windows.Media.Ocr 缺少 zh-Hans-CN 中文识别语言包）。\r\n\r\n"
                            + "程序仍可正常截图，但无法识别姓名，文件会保存为“待确认_时间戳.png”。\r\n\r\n"
                            + "请以管理员身份执行以下命令离线安装语言包（先把 OCR 语言包解压/放到 D:\\ocrpkg）：\r\n"
                            + "DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\\ocrpkg /LimitAccess\r\n\r\n"
                            + "安装完成后重启本程序。",
                            "身份证截图 - 缺少系统 OCR 语言包", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    catch { }
                }

                if (needSetup)
                {
                    cfg = SetupWizard.Run(worker);
                    if (cfg == null) return;
                    ConfigStore.Save(cfg);
                    try { Shortcuts.CreateAll(); } catch (Exception ex) { Paths.Log("shortcut error: " + ex.Message); }
                    string msg = "设置完成！\r\n\r\n"
                        + "桌面和开始菜单已创建快捷方式「身份证截图」。\r\n"
                        + "请右键桌面快捷方式 →【固定到任务栏】，之后点一下图标或按 " + cfg.Hotkey + " 即可截图。\r\n\r\n"
                        + "· 文件名自动使用身份证上的姓名\r\n"
                        + "· 重名自动加 _2、_3\r\n"
                        + "· 认不出姓名时保存为 待确认_时间戳.png\r\n"
                        + "· 提示音可在托盘图标右键菜单里开关";
                    MessageBox.Show(msg, "身份证截图 - 设置完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                try { MessageBox.Show("身份证截图启动失败：\r\n" + ex.Message, "身份证截图", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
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
