<p align="center">
  <img src="assets/fola-wake-icon.png" width="96" alt="FolaWake Logo" />
</p>

<h1 align="center">FolaWake</h1>

<p align="center">
  <strong>English</strong> | <a href="README_CN.md">简体中文</a>
</p>

A lightweight, **100% local & offline** Windows system tray voice wake-word utility for **Antigravity**. Say **"Fola"** (or **"Hey Fola"**) to automatically bring Antigravity to the foreground and trigger voice mode — with zero cloud calls, zero audio recording, and zero external dependencies.

## Features

- **Silent System Tray App**: Runs cleanly in the Windows system tray with no console window and no intrusive popup notifications by default. Double-click the tray icon anytime to view the live memory-only log window.
- **100% Local Offline & Zero Dependencies**: Built natively on Windows `System.Speech.Recognition` + `UIAutomation`. No Python, no Node.js, no API keys, no internet connection required.
- **Bilingual UI (English / 简体中文)**: Automatically matches your Windows display language (`"UiLanguage": "auto"`), with one-click live language switching right from the tray menu.
- **Customizable Wake Words & Hot Reload**: Edit `config.json` to change wake words, confidence threshold, cooldown, target process name, or custom button regex, then reload without restarting.
- **Cross-Environment Resilient**: Automatically selects installed Windows offline speech recognizers (`en-US`, `zh-CN`, etc.), supports Simplified/Traditional Chinese & English UI buttons, Per-Monitor DPI V2, and automatic microphone reconnection after headset unplugging or system sleep.
- **Optional Start with Windows**: Toggle startup directly from the tray menu (writes only to `HKCU\...\Run`, no admin rights needed).

## Quick Start

1. Download `FolaWake-*-win-x64.zip` from **[Releases](../../releases)** and extract it (keep `FolaWake.exe` and `config.json` in the same folder).
2. Double-click `FolaWake.exe` — the icon will appear in your Windows system tray.
3. End your current voice session and say **"Hey Fola"** or **"Fola"** to wake Antigravity voice mode hands-free.
4. Right-click the tray icon to pause/resume listening, test wake immediately, open live logs, switch UI language (`English / 简体中文`), edit & reload `config.json`, or toggle Start with Windows.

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
