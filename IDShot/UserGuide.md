# IDShot User Guide (Standard Edition)

IDShot takes a one-click screenshot of a fixed screen area, extracts the name shown in the picture with offline OCR, and saves the screenshot under that name. No installation, no internet connection required. Runs on Windows 10 x64.

## Files

| File | Description |
|---|---|
| `IDShot.exe` | Main program |
| `UserGuide.md` | This guide |
| `ocr\` | Offline OCR runtime and models (keep this folder next to the program) |

Keep the whole folder together when copying it to another computer (for example `D:\IDShot`).

## First-time setup

1. Double-click `IDShot.exe`. The `IDShot - First-time Setup` window opens.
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
- Screenshots are named directly from the text read in the selected text area (a name, a date, a number, etc.). If you re-select, choose both the capture area and the text area again (two drags on screen).
- Configuration files created by older versions without a text area are ignored; run the first-time setup again.
- The program stays in the notification area; use **Exit** in the tray menu to quit.
- Only one instance runs at a time. Running `IDShot.exe` again while it is resident simply triggers a capture.
