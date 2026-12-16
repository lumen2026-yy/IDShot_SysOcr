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
