# IDShot

固定区域截图，离线 OCR 读取指定文本区域内容并按其命名的 Windows 小工具（可为姓名、日期、编号等任意文本）。程序运行界面为英文，发布包内仅附英文用户说明（各版的 `UserGuide.md`）；本 README 面向开发者与维护者。

## 两个版本

| | 标准版 `IDShot/` | 系统 OCR 版 `IDShot_SysOCR/` |
|---|---|---|
| OCR 引擎 | RapidOCR（PaddleOCR 模型 ONNX）+ 便携 Python 3.13 | 系统 `Windows.Media.Ocr`（WinRT 反射调用） |
| 体积 | 约 315MB（`ocr/`） | 单个 exe，约 160KB（含嵌入图标） |
| 依赖 | 无 | 系统需有 `zh-Hans-CN` OCR 语言包 |
| 水印容错 | 检测模型对斜向水印较稳 | 失败后灰度二值化（阈值 135/110）重试 |
| 桌面路径拦截 | 无 | 有 |
| 环境检测脚本 | 无 | `env_check.cmd`（`env_check.ps1`） |

## 目录结构

```
.
├── source/
│   ├── IDShot.cs               # 标准版主程序源码（WinForms 单文件）
│   ├── SysOcr.part.cs          # 系统 OCR 实现（WinRT 反射 + 文本清洗 + 二值化重试）
│   ├── DesktopGuard.part.cs    # 桌面路径拦截（系统 OCR 版注入）
│   ├── IDShot_SysOCR.cs        # 系统 OCR 版完整源码（由 make_sysocr.py 生成）
│   ├── make_sysocr.py          # IDShot.cs + 两个 part → IDShot_SysOCR.cs
│   ├── worker.py               # 标准版 OCR 子进程（stdin/stdout 行协议 + 文本清洗）
│   ├── build.ps1               # 编译标准版 → IDShot\IDShot.exe
│   ├── build_sysocr.ps1        # 编译系统 OCR 版 → IDShot_SysOCR\IDShot.exe
│   └── app.ico                 # 程序图标（256 多尺寸 ICO，编译时嵌入 exe）
├── IDShot/                     # 标准版运行目录（UserGuide.md；ocr/ 不入库）
├── IDShot_SysOCR/              # 系统 OCR 版运行目录（UserGuide.md、env_check.ps1、env_check.cmd）
└── README.md
```

> 仓库只存源码与文档。`*.exe`、`*.zip`、`*.7z`、`IDShot/ocr/`（约 315MB 运行时）由 `.gitignore` 排除。

## 构建

环境：Windows 10/11 x64、Windows PowerShell 5.1（.NET Framework 4.x 的 `csc`）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File source\build.ps1         # 标准版
powershell -NoProfile -ExecutionPolicy Bypass -File source\build_sysocr.ps1  # 系统 OCR 版
```

- 构建脚本调用 .NET Framework 4.x 的 `csc.exe` 编译（`/target:winexe /win32icon:source\app.ico`）。
- 系统 OCR 版额外引用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll`，WinRT 类型经 `Type.GetType("..., Windows.Foundation, ContentType=WindowsRuntime")` 反射解析。
- 修改 `SysOcr.part.cs` 或 `DesktopGuard.part.cs` 后，先运行 `python source\make_sysocr.py`，再重新编译。

### 准备标准版的 `IDShot\ocr\` 运行时

1. 准备 Windows x64 便携 Python 3.13（`python.exe`、`python313.dll`、`DLLs\`、`Lib\`、`vcruntime*.dll`）。
2. `pip install rapidocr_onnxruntime==1.2.3 -i https://mirrors.aliyun.com/pypi/simple/ --trusted-host mirrors.aliyun.com`
3. 将 `site-packages` 放入 `Lib\site-packages`，删掉 `pip`、`__pycache__` 等。
4. 复制 `source\worker.py` 到 `IDShot\ocr\worker.py`。

## 系统 OCR 语言包（系统 OCR 版）

1. 双击 `IDShot_SysOCR\env_check.cmd` 查看本机状态与所需包名。
2. 离线安装（管理员）：
   ```bat
   DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\ocrpkg /LimitAccess
   ```
   cab 来源：Microsoft Update Catalog 搜 "Language Features OCR zh-cn"，按系统版本与架构选
   `Microsoft-Windows-LanguageFeatures-OCR-zh-cn-Package~31bf3856ad364e35~amd64~~.cab`；
   或 Features on Demand ISO 的 `Languages and Optional Features` 目录。
3. 联网时可省略下载：`DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0`。

## 配置（`%LocalAppData%\IDShot\config.json`）

```json
{
  "Version": 1,
  "SoundEnabled": true,
  "Hotkey": "F9",
  "SaveDir": "",
  "ActiveTemplate": "default",
  "Templates": [
    { "Id": "default", "Title": "Default", "X": 80, "Y": 40, "W": 760, "H": 912, "TextX": 0.38, "TextY": 0.58, "TextW": 0.24, "TextH": 0.10 }
  ]
}
```

- `X/Y/W/H` 为整体截图区域（物理像素）；`TextX/TextY/TextW/TextH` 为文本识别区域相对整体区域的归一化比例（0~1），OCR 只识别该区域并直接用其文本命名；缺少文本区域字段的旧配置会被忽略并重新进入首次向导。`SaveDir` 为空保存到桌面；`Templates` 追加条目后托盘自动出现 Switch Template。

## 运行行为摘要

- 界面文案全英文；首次设置为两步：先框整体截图区域，再直接在屏幕上框文本区域；OCR 仅识别文本区域（内部补齐白边并放大），直接用识别出的文本命名，无任何标签解析逻辑；截图反馈为约 0.46 秒的红色细线动画（四角取景框 + 柔和光晕 + 顶/底流光扫过，独立线程播放，不阻塞截图与 OCR）；框选过程为绿色细线（3px）；快捷方式名 `IDShot.lnk`；未识别文件保存为 `Unconfirmed_yyyyMMdd_HHmmss.png`。
- 程序图标由 `source\app.ico` 嵌入 exe，资源管理器、托盘、窗口与快捷方式共用同一图标。
- 桌面路径拦截（仅系统 OCR 版）：`IDShot.exe` 任意参数、`env_check.ps1`、`env_check.cmd` 所在路径位于系统桌面目录，或任意一级目录名为 `Desktop` / `桌面`，即拒绝启动——exe 弹窗（Error 图标，标题 `IDShot - Illegal Path`）`ILLEGAL PATH - Launching from this path is disabled.` 后退出（退出码 4），不读配置、不写日志；脚本以红色打印同句后退出（退出码 1）。快捷方式不受限，截图输出到桌面不受影响。
- 环境检测脚本输出英文，并在同目录写出 `env_check_report.txt`。
- 配置与日志位于 `%LocalAppData%\IDShot\`（`config.json`、`idshot.log`）。

## 许可

暂未附带 LICENSE（默认保留所有权利）。
