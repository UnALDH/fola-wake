<p align="center">
  <img src="assets/fola-wake-icon.png" width="96" alt="FolaWake Logo" />
</p>

<h1 align="center">FolaWake</h1>

<p align="center">
  <strong>English</strong> | <a href="README_CN.md">简体中文</a>
</p>

A lightweight, **100% local & offline** Windows system tray voice wake-word utility for **Antigravity**. Say **"Fola"** (or **"Hey Fola"**) to automatically bring Antigravity to the foreground and trigger voice mode — with zero cloud calls, zero audio recording, and zero external dependencies.

## Features

- **Clear Launch UX + Silent Tray Mode**: Manual launch opens a sleek dark control panel so you always know FolaWake is active; closing or minimizing hides it cleanly to the system tray while continuing wake-word listening. Launching again while minimized brings the control panel right back to the front.
- **Built-in Dark Config Editor**: Edit `config.json` directly inside FolaWake with JSON validation and one-click Save & Apply — zero dependency on Windows Notepad.
- **100% Local Offline & Zero Dependencies**: Built natively on Windows `System.Speech.Recognition` + `UIAutomation`. No Python, no Node.js, no API keys, no internet connection required.
- **Bilingual UI (English / 简体中文)**: Automatically matches your Windows display language (`"UiLanguage": "auto"`), with one-click live language switching right from the tray menu.
- **Antigravity Plugin Compatible**: Works both as a standalone Windows `.exe` app and as a standard Antigravity plugin repository (`plugin.json` + `skills/fola-wake/SKILL.md`).
- **Optional Start with Windows**: Toggle startup directly from the tray menu (launches silently with `--minimized`, writes only to `HKCU\...\Run`, no admin rights needed).

## Quick Start

### Option A: Standalone Windows App (Recommended for most users)

1. Download `FolaWake-*-win-x64.zip` from **[Releases](https://github.com/UnALDH/fola-wake/releases)** and extract it (keep `FolaWake.exe` and `config.json` in the same folder).
2. Double-click `FolaWake.exe` — the control panel opens immediately showing live listening status. Click **Hide to Tray** or close the window to keep it running quietly in the system tray.
3. End your current voice session and say **"Hey Fola"** or **"Fola"** to wake Antigravity voice mode hands-free.
4. Right-click the tray icon to pause/resume listening, test wake immediately, open live logs, switch UI language (`English / 简体中文`), open the built-in Config Editor, or toggle Start with Windows.

### Option B: Install as an Antigravity Plugin

This repository ships with standard Antigravity plugin metadata (`plugin.json` + `skills/fola-wake/SKILL.md`):

1. Open **Antigravity -> Plugins Manager** and install from GitHub repository URL: `https://github.com/UnALDH/fola-wake`.
2. Once installed, simply ask Antigravity to build, launch, customize wake words, or troubleshoot FolaWake for you (e.g., *"Build and start FolaWake local offline voice wake-word app on my Windows PC"*).

> **Windows SmartScreen Note**: Because this open-source binary is not signed with a commercial code-signing certificate, Windows SmartScreen may warn you on first launch. Click **"More info" -> "Run anyway"**, or build it yourself locally in 2 seconds from source below.

## Build from Source (No Visual Studio / .NET SDK Required)

Works out of the box on Windows 10/11 in both Windows PowerShell 5.1 and PowerShell 7+:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Output binary: `dist\FolaWake.exe`.

## Configuration (`config.json`)

| Key | Description | Default |
| --- | --- | --- |
| `UiLanguage` | UI language: `"auto"`, `"en"`, or `"zh"` | `"auto"` |
| `WakeWords` | Wake phrases (for English Windows, two-word phrases like `"Hey Fola"` work best) | `["Fola", "Hey Fola", "Hello Fola", ...]` |
| `Culture` | Speech recognizer locale, `"auto"` selects automatically | `"auto"` |
| `ConfidenceThreshold` | Minimum recognition confidence (`0.0` – `1.0`) | `0.55` |
| `CooldownSeconds` | Cooldown between consecutive triggers (seconds) | `4` |
| `TargetProcessName` | Target application process name | `"Antigravity"` |
| `CustomVoiceButtonRegex` | Optional custom regex for matching the voice button | `""` |
| `PlayBeep` | Play a subtle tone on wake | `true` |
| `ShowTrayBalloonOnWake` | Show Windows tray balloon notifications | `false` |
| `LogBackgroundSpeech` | Log non-wake background speech in the memory log window | `false` |

## Privacy & Security

- **Zero Network Access**: The source code contains no networking APIs and runs completely offline.
- **No Audio or Log Files Written**: Microphone input is processed purely in memory by Windows SAPI; logs live only in RAM and clear on exit.
- **Window Activation**: Uses Windows UI Automation to locate the voice button in the target window and invokes `InvokePattern` first.

## Troubleshooting

- **No offline speech recognizer found**: Go to `Windows Settings -> Time & language -> Speech` (or `Language & region -> Language options -> Speech`) and install an English or Chinese speech pack, then restart `FolaWake.exe`.
- **Single word "Fola" less accurate on English Windows**: Use `"Hey Fola"` or `"Hello Fola"`, or lower `ConfidenceThreshold` (e.g. `0.45`).
- **Voice button not found after an app update**: Double-click the tray icon -> click **Test Wake** -> check the listed bottom button names and put a matching keyword into `CustomVoiceButtonRegex`, then click **Reload**.
