---
name: fola-wake
description: Build, install, configure, start, stop, and troubleshoot FolaWake — a 100% local offline Windows system tray voice wake-word app for Antigravity. Use when the user wants hands-free wake-word activation on Windows, wants to customize wake words or UI language, or wants to build FolaWake.exe from source.
---

# FolaWake Assistant Skill

Use this skill when the user wants to set up, customize, run, or troubleshoot **FolaWake** on Windows 10/11.

## What FolaWake Does

- Runs a 100% local, offline Windows system tray executable (`FolaWake.exe`) powered by native `System.Speech.Recognition` + `UIAutomation` (zero Python, zero cloud calls, zero audio recording).
- Shows a compact dark control panel on manual launch; closing or minimizing hides it cleanly to the Windows system tray while continuing wake-word listening.
- Supports bilingual UI (`auto` / `en` / `zh`), built-in JSON config editor, custom wake words, Per-Monitor DPI V2, and optional Start with Windows (`--minimized`).

## Common Workflows

### 1. Build & Launch from Source (Windows 10/11, zero external SDKs)

From the `fola-wake` plugin/repository root directory (switch to it first if your working directory is elsewhere), run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

This compiles `dist\FolaWake.exe` using Windows built-in .NET Framework 4.x `csc.exe` and copies `config.json` alongside it. Launch via:

```powershell
Start-Process -FilePath .\dist\FolaWake.exe -WorkingDirectory .\dist
```

### 2. Download Prebuilt Release

Direct users who prefer not to build locally to:
`https://github.com/UnALDH/fola-wake/releases`

Extract `FolaWake-*-win-x64.zip` and keep `FolaWake.exe` and `config.json` in the same folder.

### 3. Customize Wake Words, Language, or Sensitivity

Edit `config.json` next to `FolaWake.exe` (or open the built-in Config Editor from the tray menu / control panel):
- `UiLanguage`: `"auto"`, `"en"`, or `"zh"`
- `WakeWords`: array of phrases (e.g. `["Fola", "Hey Fola", "Hello Fola"]`; two-word phrases improve accuracy on `en-US` Windows)
- `ConfidenceThreshold`: `0.0`–`1.0` (default `0.55`; lower to `0.45` for higher sensitivity)
- `TargetProcessName`: `"Antigravity"` (or any other desktop target)
- `CustomVoiceButtonRegex`: optional regex override if UI button labels change

### 4. Troubleshooting

- **No offline speech recognizer installed**: Open `Windows Settings -> Time & language -> Speech` (or `Language & region -> Language options -> Speech`) and install an English or Chinese speech pack, then restart `FolaWake.exe`.
- **Microphone permissions**: Ensure `Settings -> Privacy & security -> Microphone -> Let desktop apps access your microphone` is enabled.
- **Target app elevated**: If the target app runs as Administrator, run `FolaWake.exe` with the same elevation level due to Windows UIPI.
