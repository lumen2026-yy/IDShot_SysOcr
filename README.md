# IDShot

固定区域一键截图，离线 OCR 提取画面中的姓名并命名保存的 Windows 小工具。**运行界面为全英文（English UI）**。

- 点任务栏/托盘图标或按单键热键 → 截取预设区域 → 识别姓名 → 保存为 `姓名.png`
- 重名自动递增 `_2`、`_3`；识别失败保存为 `Unconfirmed_yyyyMMdd_HHmmss.png`
- 纯离线、免安装；截图不改动画面内容（水印原样保留）

## 两个版本

| | 标准版 `IDShot/` | 系统 OCR 版 `IDShot_SysOCR/` |
|---|---|---|
| OCR 引擎 | RapidOCR（PaddleOCR 模型 ONNX）+ 便携 Python 3.13 | 系统 `Windows.Media.Ocr`（WinRT 反射调用） |
| 体积 | 约 315MB（`ocr/`） | 单个 exe，约 48KB |
| 耗时（热身后） | 约 0.5~0.9 秒 | 约 0.03~0.2 秒（水印重试约 0.3 秒） |
| 依赖 | 无 | 系统需有 `zh-Hans-CN` OCR 语言包 |
| 水印容错 | 检测模型对斜向水印较稳 | 失败后灰度二值化（阈值 135/110）重试 |
| 桌面路径拦截 | 无 | 有 |
| 环境检测脚本 | 无 | `环境检测.cmd` |

## 功能

- **首次向导**：框选区域（只有绿色细边框 + 提示条，无遮罩）→ 预览试识别 → 确认；保存配置并创建快捷方式「IDShot」。
- **托盘菜单**：Capture Now (F9) / Re-select capture area... / Sound / Hotkey Settings... / Open Screenshots Folder / Exit；配置多模板时出现 Switch Template。
- **二次启动**：程序已在后台时再次运行，仅发送截图信号后退出。
- **数据位置**：`%LocalAppData%\IDShot\config.json` 与 `idshot.log`；截图默认保存到桌面（`SaveDir` 可改）。
- **桌面路径拦截（仅系统 OCR 版）**：`IDShot.exe` 任意参数、`env_check.ps1`、`环境检测.cmd` 只要位于系统桌面目录，或路径含 `Desktop` / `桌面` 目录段，即拒绝启动。exe 弹窗 `Warning: launching from this path is not allowed.` 后退出（退出码 4），不读配置、不写日志、不落任何文件；脚本打印同句后退出（退出码 1）。快捷方式不受限。
- **环境检测（仅系统 OCR 版）**：`环境检测.cmd` 检测系统版本、架构与 OCR 语言包状态；缺失时给出应下载的 cab 文件名与 DISM 安装命令，并在同目录写入 `env_check_report.txt`。

## 目录结构

```
.
├── source/
│   ├── IDShot.cs               # 标准版主程序源码（WinForms 单文件）
│   ├── SysOcr.part.cs          # 系统 OCR 实现（WinRT 反射 + 姓名解析 + 二值化重试）
│   ├── DesktopGuard.part.cs    # 桌面路径拦截（系统 OCR 版注入）
│   ├── IDShot_SysOCR.cs        # 系统 OCR 版完整源码（由 make_sysocr.py 生成）
│   ├── make_sysocr.py          # IDShot.cs + 两个 part → IDShot_SysOCR.cs
│   ├── worker.py               # 标准版 OCR 子进程（stdin/stdout 行协议 + 姓名提取）
│   ├── build.ps1               # 编译标准版 → IDShot\IDShot.exe
│   └── build_sysocr.ps1        # 编译系统 OCR 版 → IDShot_SysOCR\IDShot.exe
├── IDShot/                     # 标准版运行目录（使用说明.md；ocr/ 不入库）
├── IDShot_SysOCR/              # 系统 OCR 版运行目录（使用说明.md、env_check.ps1、环境检测.cmd）
└── README.md
```

> 仓库只存源码与文档。`*.exe`、`*.zip`、`IDShot/ocr/`（约 315MB 运行时）由 `.gitignore` 排除。

## 构建

环境：Windows 10/11 x64、Windows PowerShell 5.1（.NET Framework 4.x 的 `csc`）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File source\build.ps1         # 标准版
powershell -NoProfile -ExecutionPolicy Bypass -File source\build_sysocr.ps1  # 系统 OCR 版
```

- 用 `Add-Type -Path xxx.cs -OutputAssembly ... -OutputType WindowsApplication` 编译（C# 5 语法）。
- 系统 OCR 版额外引用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll`，WinRT 类型经 `Type.GetType("..., Windows.Foundation, ContentType=WindowsRuntime")` 反射解析。
- 修改 `SysOcr.part.cs` 或 `DesktopGuard.part.cs` 后，先运行 `python source\make_sysocr.py`。

### 准备标准版的 `IDShot\ocr\` 运行时

1. 准备 Windows x64 便携 Python 3.13（`python.exe`、`python313.dll`、`DLLs\`、`Lib\`、`vcruntime*.dll`）。
2. `pip install rapidocr_onnxruntime==1.2.3 -i https://mirrors.aliyun.com/pypi/simple/ --trusted-host mirrors.aliyun.com`
3. 将 `site-packages` 放入 `Lib\site-packages`，删掉 `pip`、`__pycache__` 等。
4. 复制 `source\worker.py` 到 `IDShot\ocr\worker.py`。

## 系统 OCR 语言包（系统 OCR 版）

1. 双击 `IDShot_SysOCR\环境检测.cmd` 查看本机状态与所需包名。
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
    { "Id": "default", "Title": "Default", "X": 80, "Y": 40, "W": 760, "H": 912 }
  ]
}
```

- `X/Y/W/H` 为物理像素；`SaveDir` 为空保存到桌面；`Templates` 追加条目后托盘自动出现 Switch Template。

## 测试与限制

- 已验证环境：Windows 10 企业版 21H2（生产环境，稳定运行、无重大 bug）；Windows 11 build 26200（开发环境，缩放 200%）。
- 合成卡片版式样本（张伟 / 李思远 / 阿依古丽·艾力 / 带水印王芳 / 陈建国 / 周敏 / 空白图）识别与命名通过；斜向数字/字母水印在系统 OCR 版经二值化重试后全部正确。
- 水印不做图像修复；极端重水印可能识别失败 → `Unconfirmed_yyyyMMdd_HHmmss.png`。
- 框选的 Esc / 右键取消已实现，自动化未能验证，需人工确认。
- 「固定到任务栏」需手动一次（Windows 限制）。
- 两版共用同名互斥量与配置目录，同机不要同时常驻。

## 许可

暂未附带 LICENSE（默认保留所有权利）。
