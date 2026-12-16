# -*- coding: utf-8 -*-
"""Generate IDShot_SysOCR.cs from IDShot.cs: swap OcrWorker for SysOcr (Windows.Media.Ocr)."""
import io
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
src = io.open(os.path.join(HERE, "IDShot.cs"), encoding="utf-8").read()
part = io.open(os.path.join(HERE, "SysOcr.part.cs"), encoding="utf-8").read()
guard = io.open(os.path.join(HERE, "DesktopGuard.part.cs"), encoding="utf-8").read()

# 1) usings
src = src.replace("using System;\n", "using System;\nusing System.Collections;\n", 1)
src = src.replace("using System.Text;\n", "using System.Text;\nusing System.Text.RegularExpressions;\n", 1)
src = src.replace("using System.Threading;\n", "using System.Threading;\nusing System.Threading.Tasks;\n", 1)

# 1.5) desktop guard class + Main entry guard
entry_marker = "    // ------------------------------------------------------------------\n    // 程序入口\n"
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
    "            // 桌面路径拦截：程序任何部分禁止在桌面目录（含其子目录）启动；命中即弹窗退出，不读配置、不写日志\n"
    "            if (DesktopGuard.IsBlocked())\n"
    "            {\n"
    "                try\n"
    "                {\n"
    "                    MessageBox.Show(\"警告，禁止当前路径启动。\", \"身份证截图\", MessageBoxButtons.OK, MessageBoxIcon.Warning);\n"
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

# 2) replace OcrWorker class block
start_marker = "    // ------------------------------------------------------------------\n    // 离线 OCR worker（常驻子进程，模型只加载一次）\n"
end_marker = "    // ------------------------------------------------------------------\n    // 设置热键对话框\n"
a = src.index(start_marker)
b = src.index(end_marker, a)
src = src[:a] + part.rstrip() + "\n\n" + src[b:]

# 3) renames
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
    "                            \"未检测到系统中文 OCR 组件（Windows.Media.Ocr 缺少 zh-Hans-CN 中文识别语言包）。\\r\\n\\r\\n\"\n"
    "                            + \"程序仍可正常截图，但无法识别姓名，文件会保存为“待确认_时间戳.png”。\\r\\n\\r\\n\"\n"
    "                            + \"请以管理员身份执行以下命令离线安装语言包（先把 OCR 语言包解压/放到 D:\\\\ocrpkg）：\\r\\n\"\n"
    "                            + \"DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\\\\ocrpkg /LimitAccess\\r\\n\\r\\n\"\n"
    "                            + \"安装完成后重启本程序。\",\n"
    "                            \"身份证截图 - 缺少系统 OCR 语言包\", MessageBoxButtons.OK, MessageBoxIcon.Warning);\n"
    "                    }\n"
    "                    catch { }\n"
    "                }\n"
)
if old_main not in src:
    raise SystemExit("main worker block not found")
src = src.replace(old_main, new_main, 1)

# 4) --ocr-file dispatch + method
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
