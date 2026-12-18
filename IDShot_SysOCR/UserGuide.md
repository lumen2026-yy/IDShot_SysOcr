# IDShot User Guide (System OCR Edition)

IDShot takes a one-click screenshot of a fixed screen area, extracts the name shown in the picture with the OCR built into Windows, and saves the screenshot under that name. Single portable executable, no installation, no internet connection required.

## Files

| File | Description |
|---|---|
| `IDShot.exe` | Main program |
| `env_check.ps1` | Environment check script |
| `env_check.cmd` | Launcher for the environment check |
| `UserGuide.md` | This guide |

## Requirements

- Windows 10 x64 (or later).
- The Windows OCR language pack for Simplified Chinese (`zh-Hans-CN`) must be installed. Run the environment check (below) to see whether it is present and how to install it.

## Prepare the Chinese OCR language pack (once, administrator)

1. Double-click `env_check.cmd`. The English output shows the system version, architecture and OCR status. If the language pack is missing, it lists the package to download and the command to install it. A copy is saved as `env_check_report.txt` next to the script.
2. Offline installation: download the matching `Language Features (OCR)` package for your Windows version and architecture (file name pattern `Microsoft-Windows-LanguageFeatures-OCR-zh-cn-Package~31bf3856ad364e35~<arch>~~.cab`) from Microsoft Update Catalog, put the `.cab` files (not extracted) into one folder such as `D:\ocrpkg`, then run as administrator:
   ```
   DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0 /Source:D:\ocrpkg /LimitAccess
   ```
3. If the computer can be online temporarily, install without downloading:
   ```
   DISM /Online /Add-Capability /CapabilityName:Language.OCR~~~zh-CN~0.0.1.0
   ```
4. Run `env_check.cmd` again. When it shows `Chinese OCR (zh-Hans-CN): available`, the program is ready.

## Start restriction (do not run from the Desktop)

`IDShot.exe`, `env_check.ps1` and `env_check.cmd` must not be placed on the Desktop or in any path containing a folder named `Desktop` or `桌面`. If started from such a path, the program shows `ILLEGAL PATH - Launching from this path is disabled.` and exits without making any change; the check script prints the same warning and exits without writing a report. Use a normal folder such as `D:\IDShot`. Desktop shortcuts are allowed, and screenshots are still saved to the Desktop.

## First-time setup

1. Put the program files in a folder such as `D:\IDShot` and double-click `IDShot.exe`. The `IDShot - First-time Setup` window opens.
2. Click **Start Selection**, then hold the left mouse button and drag over the area you want to capture. The screen does not dim; only a thin green border is shown. Release the mouse button.
3. When prompted again, drag directly on the screen over the text to read (for example a name, a date or a number). This text becomes the file name. The text area must be completely inside the capture area. Release the mouse button.
4. A confirmation window shows the selected areas and the preview of the file name. Click **OK** to save, or **Cancel** to select both areas again.
5. Shortcuts named **IDShot** are created on the Desktop and in the Start Menu.
6. Optional: right-click the desktop shortcut and choose **Pin to taskbar**.

## Daily use

- Click the taskbar / tray icon, or press the hotkey (default `F9`), to capture the selected area immediately.
- During a capture a short red frame animation plays (corner brackets, soft glow and a light sweep, about 0.5 s) and a sound plays (the sound can be switched off in the tray menu).
- Saved files: `Name.png`. If a file with that name already exists, `_2`, `_3`, ... is appended.
- If no name is recognized, the file is saved as `Unconfirmed_yyyyMMdd_HHmmss.png`.
- Screenshots are saved to the Desktop by default. The picture is saved as captured, including any watermark.

### Tray menu (right-click the tray icon)

| Item | Function |
|---|---|
| Capture Now (F9) | Capture the selected area immediately |
| Re-select capture and text area... | Select the capture area and then the text area again (two drags on screen) |
| Sound | Turn the capture sound on or off |
| Hotkey Settings... | Choose another single-key hotkey (F1-F12, Pause, ScrollLock, Insert) |
| Open Screenshots Folder | Open the folder where screenshots are saved |
| Switch Template | Available when more than one template is configured |
| Exit | Quit the program |

## Configuration and logs

- Configuration: `%LocalAppData%\IDShot\config.json`
  - `SoundEnabled` - capture sound on/off
  - `Hotkey` - single-key hotkey, default `F9`
  - `SaveDir` - folder for saved screenshots; empty means the Desktop
  - `ActiveTemplate` / `Templates` - capture area templates (`X`, `Y`, `W`, `H` in physical pixels) and the text area inside each template (`TextX`, `TextY`, `TextW`, `TextH` as fractions 0-1 of the template width/height). Only the text area is read by OCR to name the file.
- Log: `%LocalAppData%\IDShot\idshot.log`

## Notes

- Works best with clear, horizontal printed text. Blurred, reflective, tilted or very small text, or a different layout, may not be recognized; the screenshot is still saved as `Unconfirmed_yyyyMMdd_HHmmss.png`.
- When the first recognition attempt finds no name, the picture is retried with a grayscale threshold to reduce light watermark interference; the saved screenshot itself is unchanged.
- Screenshots are named directly from the text read in the selected text area (a name, a date, a number, etc.). If you re-select, choose both the capture area and the text area again (two drags on screen).
- Configuration files created by older versions without a text area are ignored; run the first-time setup again.
- The program stays in the notification area; use **Exit** in the tray menu to quit.
- Only one instance runs at a time. Running `IDShot.exe` again while it is resident simply triggers a capture.
