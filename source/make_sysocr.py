# -*- coding: utf-8 -*-
"""Generate IDShot_SysOCR.cs from IDShot.cs (SysOcr + desktop guard)."""
import io
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
src = io.open(os.path.join(HERE, "IDShot.cs"), encoding="utf-8").read()
part = io.open(os.path.join(HERE, "SysOcr.part.cs"), encoding="utf-8").read()
guard = io.open(os.path.join(HERE, "DesktopGuard.part.cs"), encoding="utf-8").read()

# usings
src = src.replace("using System;\n", "using System;\nusing System.Collections;\n", 1)
src = src.replace("using System.Text;\n", "using System.Text;\nusing System.Text.RegularExpressions;\n", 1)
src = src.replace("using System.Threading;\n", "using System.Threading;\nusing System.Threading.Tasks;\n", 1)

# guard class + Main entry guard
entry_marker = "    // 程序入口\n"
if entry_marker not in src:
    raise SystemExit("entry marker not found")
src = src.replace(entry_marker, guard.rstrip() + "\n\n" + entry_marker, 1)

old_entry = (
    "            Application.EnableVisualStyles();\n"
    "            Application.SetCompatibleTextRenderingDefault(false);\n"
    "\n"
    "            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : \"\";"
)
new_entry = (
    "            Application.EnableVisualStyles();\n"
    "            Application.SetCompatibleTextRenderingDefault(false);\n"
    "\n"
    "            // 桌面路径拦截：命中即弹窗退出\n"
    "            if (DesktopGuard.IsBlocked())\n"
    "            {\n"
    "                try\n"
    "                {\n"
    "                    MessageBox.Show(\"ILLEGAL PATH - Launching from this path is disabled.\", \"IDShot - Illegal Path\", MessageBoxButtons.OK, MessageBoxIcon.Error);\n"
    "                }\n"
    "                catch { }\n"
    "                Environment.ExitCode = 4;\n"
    "                return;\n"
    "            }\n"
    "\n"
    "            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : \"\";"
)
if old_entry not in src:
    raise SystemExit("main entry block not found")
src = src.replace(old_entry, new_entry, 1)

# replace OcrWorker class
start_marker = "    // OCR 子进程\n"
end_marker = "    // 设置热键对话框\n"
a = src.index(start_marker)
b = src.index(end_marker, a)
src = src[:a] + part.rstrip() + "\n\n" + src[b:]

# renames
pairs = [
    ("public static string CaptureOnce(AppConfig cfg, TemplateProfile tpl, OcrWorker worker, bool feedback)",
     "public static string CaptureOnce(AppConfig cfg, TemplateProfile tpl, SysOcr worker, bool feedback)"),
    ("public static AppConfig Run(OcrWorker worker)", "public static AppConfig Run(SysOcr worker)"),
    ("private OcrWorker worker;", "private SysOcr worker;"),
    ("public TrayApp(AppConfig cfg, OcrWorker worker, bool initialCapture)", "public TrayApp(AppConfig cfg, SysOcr worker, bool initialCapture)"),
    ("                var worker = new OcrWorker(Paths.OcrDir);\n                string result = CaptureEngine.CaptureOnce(cfg, cfg.GetActive(), worker, feedback);",
     "                var worker = new SysOcr();\n                string result = CaptureEngine.CaptureOnce(cfg, cfg.GetActive(), worker, feedback);"),
]
for old, new in pairs:
    if old not in src:
        raise SystemExit("pattern not found: " + old[:60])
    src = src.replace(old, new)

old_main = "                var worker = new OcrWorker(Paths.OcrDir);\n                worker.Warmup();\n"
new_main = (
    "                var worker = new SysOcr();\n"
    "                worker.Warmup();\n"
    "                if (!worker.Available)\n"
    "                {\n"
    "                    try\n"
    "                    {\n"
    "                        MessageBox.Show(\n"
    "                            \"Chinese OCR is not available (Windows.Media.Ocr lacks the zh-Hans-CN OCR language pack).\\r\\n\\r\\n\"\n"
    "                            + \"The app can still capture screenshots, but names cannot be recognized; files will be saved as Unconfirmed_yyyyMMdd_HHmmss.png.\\r\\n\\r\\n\"\n"
    "                            + \"Install the language pack offline as administrator (place the OCR .cab files in D:\\\\ocrpkg first):\\r\\n\"\n"
    "                            + \"DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\\\\ocrpkg /LimitAccess\\r\\n\\r\\n\"\n"
    "                            + \"Restart IDShot after installation.\",\n"
    "                            \"IDShot - Missing OCR Language Pack\", MessageBoxButtons.OK, MessageBoxIcon.Warning);\n"
    "                    }\n"
    "                    catch { }\n"
    "                }\n"
)
if old_main not in src:
    raise SystemExit("main worker block not found")
src = src.replace(old_main, new_main, 1)

# --ocr-file dispatch + method
old_disp = "            if (mode == \"--shoot\")\n            {\n                RunShoot(args);\n                return;\n            }\n"
new_disp = old_disp + "\n            if (mode == \"--ocr-file\")\n            {\n                RunOcrFile(args);\n                return;\n            }\n"
if old_disp not in src:
    raise SystemExit("dispatch not found")
src = src.replace(old_disp, new_disp, 1)

ocr_method = '''        static void RunOcrFile(string[] args)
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

        static void RunShoot(string[] args)'''
if "        static void RunShoot(string[] args)" not in src:
    raise SystemExit("RunShoot not found")
src = src.replace("        static void RunShoot(string[] args)", ocr_method, 1)

out = os.path.join(HERE, "IDShot_SysOCR.cs")
io.open(out, "w", encoding="utf-8", newline="\n").write(src)
print("written", out, len(src))
