# IDShot — 身份证截图按姓名自动命名（离线绿色工具）

一个 Windows 桌面小工具：在屏幕上框好区域后，点一下托盘/任务栏图标或按一下单键热键，立即截取该区域，
并用**离线 OCR** 识别画面里身份证上的**姓名**，直接把截图保存为 `姓名.png`。

- 目标场景：批量处理身份证正反面复印件——每次截图直接得到 `张伟.png`、`李思远.png`……
- 全程离线：不联网、不上传、不安装运行库（系统 OCR 版仅依赖 Windows 自带组件）
- 认不出姓名时不猜：保存为 `待确认_yyyyMMdd_HHmmss.png`
- 重名自动递增：`张伟_2.png`、`张伟_3.png`
- 截图**不改动画面内容**（屏幕自带的时间水印原样保留）

## 两个版本

| | 标准版 `IDShot/` | 系统 OCR 版 `IDShot_SysOCR/` |
|---|---|---|
| OCR 引擎 | [RapidOCR](https://github.com/RapidAI/RapidOCR)（PaddleOCR 模型 ONNX 版）+ 便携 Python 3.13 | Windows 自带 `Windows.Media.Ocr`（WinRT 反射调用，无需外部引擎） |
| 体积 | 约 315MB（`ocr/` 目录） | 单个 exe，约 45KB |
| 识别耗时（热身后） | 约 0.5~0.9 秒 | 约 0.03~0.2 秒（水印触发二值化重试时约 0.3 秒） |
| 依赖 | 无 | 系统需有 `zh-Hans-CN` OCR 识别语言包 |
| 水印容错 | 检测模型对斜向水印较稳；极限重水印仍可能失败 | 首次识别不到姓名时自动灰度二值化（阈值 135/110）重试，压掉浅灰数字/字母水印 |
| 桌面路径拦截 | 无 | 有（程序任何部分出现在 `Desktop`/`桌面` 目录即拒绝启动） |
| 环境自检脚本 | 无 | `环境检测.cmd`（`env_check.ps1`） |

## 功能特性

- **首次向导**：双击 exe → 拖拽框选身份证正反面区域（全屏只有绿色细边框 + 顶部提示条，**无遮罩**、屏幕不变暗）→ 预览试识别 → 确认。自动在桌面与开始菜单创建快捷方式「身份证截图」。
- **日常使用**：点任务栏/托盘图标，或按热键（默认 `F9`，单键、可在托盘右键菜单「设置热键」修改）即截图；绿框闪烁 + 提示音（可关）。
- **托盘菜单**：立即截图 / 重新框选 / 提示音开关 / 设置热键 / 打开截图文件夹 / 退出；配置了多个模板时自动出现「切换模板」。
- **轻量二次启动**：程序已在后台时常驻时，再次双击 exe 仅发送一个事件信号触发截图并立刻退出（约 0.1~0.2 秒，不加载窗体）。
- **配置与数据**：`%LocalAppData%\IDShot\config.json`（区域模板列表已预留多模板结构）、`idshot.log`；截图默认保存到桌面（可在配置 `SaveDir` 指定）。
- **桌面路径拦截（仅系统 OCR 版）**：`IDShot.exe` 任何模式/参数、`env_check.ps1`、`环境检测.cmd` 只要位于任何名为 `Desktop` / `桌面` 的目录（含子目录）或系统认定的桌面目录，即拒绝启动：exe 弹窗“警告，禁止当前路径启动。”后退出（退出码 4），不读配置、不写日志、不产生任何文件；脚本打印同一句警告后退出（退出码 1）。桌面上的快捷方式不受限。
- **环境检测脚本（仅系统 OCR 版）**：`IDShot_SysOCR\环境检测.cmd` 检测系统版本/架构/是否已装中文 OCR；缺失时给出应下载的离线 OCR 包（组件名、对应系统、架构、cab 文件名、获取途径）与 DISM 安装命令，并在脚本旁写出 `环境检测报告.txt`。

## 目录结构

```
.
├── source/                         # 两版共用的 C# 源码与构建脚本
│   ├── IDShot.cs                   # 标准版主程序源码（WinForms，单文件）
│   ├── SysOcr.part.cs              # 系统 OCR 实现（WinRT 反射 + 姓名解析 + 二值化重试）
│   ├── DesktopGuard.part.cs        # 桌面路径拦截（仅系统 OCR 版注入）
│   ├── IDShot_SysOCR.cs            # 系统 OCR 版完整源码（由 make_sysocr.py 生成，已入库便于审阅）
│   ├── make_sysocr.py              # IDShot.cs + 两个 part → IDShot_SysOCR.cs
│   ├── worker.py                   # 标准版 OCR 子进程（stdin/stdout 行协议 + 姓名提取）
│   ├── build.ps1                   # 编译标准版 → IDShot\IDShot.exe
│   └── build_sysocr.ps1            # 编译系统 OCR 版 → IDShot_SysOCR\IDShot.exe
├── IDShot/                         # 标准版运行目录
│   ├── 使用说明.md
│   └── ocr/                        # 不入库：便携 Python 3.13 + rapidocr_onnxruntime 1.2.3 + worker.py
├── IDShot_SysOCR/                  # 系统 OCR 版运行目录
│   ├── 使用说明.md
│   ├── env_check.ps1               # 环境检测脚本（UTF-8 BOM）
│   └── 环境检测.cmd                 # 双击启动器
└── README.md
```

> 仓库只保存源码与文档。`*.exe`、`*.zip`、`IDShot/ocr/`（约 315MB 运行时）被 `.gitignore` 排除，发布包请本地打包或另行分发。

## 构建

环境：Windows 10/11 x64、Windows PowerShell 5.1（自带 .NET Framework 4.x 的 `csc`）。

```powershell
# 标准版（生成 IDShot\IDShot.exe）
powershell -NoProfile -ExecutionPolicy Bypass -File source\build.ps1

# 系统 OCR 版（生成 IDShot_SysOCR\IDShot.exe）
powershell -NoProfile -ExecutionPolicy Bypass -File source\build_sysocr.ps1
```

- 两版均由 `Add-Type -Path xxx.cs -OutputAssembly ... -OutputType WindowsApplication` 直接编译（C# 5 语法）。
- 系统 OCR 版额外引用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll`；
  WinRT 类型通过 `Type.GetType("..., Windows.Foundation, ContentType=WindowsRuntime")` 运行时反射解析，
  `WindowsRuntimeSystemExtensions.AsTask` 等待异步调用。
- 修改 `source\SysOcr.part.cs` 或 `source\DesktopGuard.part.cs` 后，先运行
  `python source\make_sysocr.py` 重新生成 `source\IDShot_SysOCR.cs` 再编译。

### 准备标准版的 `IDShot\ocr\` 运行时

仓库不含 315MB 的 `ocr/` 目录。需要时：

1. 准备 Windows x64 的便携 Python 3.13（`python.exe`、`python313.dll`、`DLLs\`、`Lib\`、`vcruntime*.dll`）；
2. `pip install rapidocr_onnxruntime==1.2.3 -i https://mirrors.aliyun.com/pypi/simple/ --trusted-host mirrors.aliyun.com`
   （会拉取 onnxruntime、opencv-python、numpy、Pillow、shapely、pyclipper 等）；
3. 把 `site-packages` 装进 `Lib\site-packages`，删掉 `pip`、`__pycache__` 等无用文件；
4. 把 `source\worker.py` 复制为 `IDShot\ocr\worker.py`；
5. `IDShot\ocr\python.exe -X utf8 IDShot\ocr\worker.py` 能正常预热并等待 stdin 即可。

## 系统 OCR 语言包（仅系统 OCR 版需要）

1. 双击 `IDShot_SysOCR\环境检测.cmd`：脚本会告诉你本机是否可用；缺失时给出要下载的包与安装命令。
2. 离线安装（管理员）：
   ```bat
   DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\ocrpkg /LimitAccess
   ```
   语言包来源：Microsoft Update Catalog（搜索 “Language Features OCR zh-cn”，按系统版本与架构选
   `Microsoft-Windows-LanguageFeatures-OCR-zh-cn-Package~31bf3856ad364e35~amd64~~.cab`）或
   Features on Demand ISO 的 `Languages and Optional Features` 目录。
3. 或联网时直接 `DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0`。
4. 安装后重新运行 `环境检测.cmd`，显示「中文 OCR（zh-Hans-CN）：已可用」即可使用 `IDShot.exe`。

## 配置说明（`%LocalAppData%\IDShot\config.json`）

```json
{
  "Version": 1,
  "SoundEnabled": true,
  "Hotkey": "F9",
  "SaveDir": "",
  "ActiveTemplate": "default",
  "Templates": [
    { "Id": "default", "Title": "默认模板", "X": 80, "Y": 40, "W": 760, "H": 912 }
  ]
}
```

- `X/Y/W/H` 为物理像素（程序 Per-Monitor DPI Aware）；`SaveDir` 留空 = 保存到桌面。
- 多模板：在 `Templates` 里追加条目后托盘自动出现「切换模板」。
- 所有识别均在本地完成；截图与配置不会上传任何服务器。

## 测试与已知限制

- 开发与测试环境：Windows 11（build 26200，缩放 200%，中文 OCR 语言包已装）。**目标 Win10 实机需按 `使用说明.md` 自测一次**（Win10 自带 OCR 引擎模型与 Win11 略有差异）。
- 合成身份证正反面样本（张伟 / 李思远 / 阿依古丽·艾力 / 带水印王芳 / 陈建国 / 周敏 / 空白图）端到端识别与命名通过；斜向数字/字母水印在系统 OCR 版经二值化重试后全部识别正确。
- 水印不做图像修复（截图为原始画面）；极端重水印仍可能识别失败 → `待确认_时间戳.png`。
- 框选时 Esc / 右键取消的逻辑已实现，但自动化测试无法向 1% 透明窗体投递按键，需人工确认。
- “固定到任务栏”需用户右键快捷方式手动操作一次（Windows 限制）。
- 两个版本共用同名互斥量（`Local\IDShot_*`）与配置目录 `%LocalAppData%\IDShot`，同一台机器不要同时常驻两个版本。

各版本详细用法见 `IDShot/使用说明.md` 与 `IDShot_SysOCR/使用说明.md`。

## 许可

仓库暂未附带 LICENSE 文件（默认保留所有权利）；如需开源请补充许可协议。
