<p align="center">
  <img src="assets/fola-wake-icon.png" width="96" alt="FolaWake Logo" />
</p>

<h1 align="center">FolaWake</h1>

<p align="center">
  <strong>English</strong> | <a href="README_CN.md">简体中文</a>
</p>

A lightweight, **100% local & offline** Windows system tray voice wake-word utility for **Antigravity**. Say **"Fola"** (or **"Hey Fola"**) to automatically bring Antigravity to the foreground and trigger voice mode — with zero cloud calls, zero audio recording, and zero external dependencies.

## Features

- **Dual-Tab Visual Settings Center & Config Hot-Reload**: Built-in dark **General** + **Advanced JSON** settings window with strict validation and atomic saves, plus `FileSystemWatcher` hot-reload with content-hash deduplication when `config.json` is edited externally.
- **Live Microphone Level Meter & One-Click Diagnostics**: Real-time mic input level bar in the control panel (refreshed only while visible) and a background read-only **Diagnostics** report covering OS/DPI, elevation/UIPI comparison, installed SAPI speech packs, and target window UIA button snapshots — with quick shortcuts to Windows Speech & Microphone settings.
- **CoreAudio Hot-Plug & Exponential-Backoff Self-Healing**: Monitors Windows default capture device (`eCapture`) hot-plug events via CoreAudio (`IMMNotificationClient`, 1.5s debounce) to seamlessly rebind microphones, paired with automatic exponential-backoff reconnection (`2s -> 4s -> 8s -> 15s -> 30s`) and sleep/resume recovery.
- **Fast UIA Prefetch & Lazy On-Demand Warmup**: Uses `UIAutomation` `CacheRequest` batch prefetching to cut cross-process IPC latency during scans, performs lazy on-demand warmup once the target app appears (without holding stale element references), and extends cooldown automatically when voice mode is already active.
- **Safe-Click Gates & Optional Hotkey Fallback (`ActivationHotkey`)**: Prefers `InvokePattern`, then `TogglePattern` (off-state only — never toggles off an active voice session), and validates live foreground focus, enabled state, on-screen bounds, and window occlusion before any fallback click (restoring cursor position). If UIA finds no button and `ActivationHotkey` is configured, sends the fallback hotkey only after passing foreground, UIPI, and physical modifier-key safety gates.
- **Tunable End-of-Speech Silence (`EndSilenceTimeoutMs`)**: Configurable utterance end-silence threshold (`150`–`2000` ms, default `320` ms) to balance snappy single-word response against multi-word wake phrases.
- **100% Local Offline, Bilingual & Zero Dependencies**: Built natively on Windows `System.Speech.Recognition` + `UIAutomation` with automatic `English / 简体中文` UI, Per-Monitor DPI V2, optional Start with Windows (`--minimized`, `HKCU\...\Run` only), and a zero-dependency regression test suite (`.\test.ps1`).

## Quick Start

### Option A: Standalone Windows App (Recommended)

1. Download `FolaWake-*-win-x64.zip` from **[Releases](https://github.com/UnALDH/fola-wake/releases)** and extract it (keep `FolaWake.exe` and `config.json` in the same folder).
2. Double-click `FolaWake.exe` — the control panel opens immediately showing live listening status and the real-time microphone meter. Click **Hide to Tray** or close the window to keep it running quietly in the system tray.
3. End your current voice session and say **"Hey Fola"** or **"Fola"** to wake Antigravity voice mode hands-free.
4. Right-click the tray icon to pause/resume listening, test wake immediately, open live logs & diagnostics, switch UI language (`English / 简体中文`), open the dual-tab Settings Center, reload config, or toggle Start with Windows.

### Option B: Install as an Antigravity Plugin

This repository ships with standard Antigravity plugin metadata (`plugin.json` + `skills/fola-wake/SKILL.md`):

1. Open **Antigravity -> Plugins Manager** and install from GitHub repository URL: `https://github.com/UnALDH/fola-wake`.
2. Once installed, ask Antigravity to build, update, test, customize, or troubleshoot FolaWake for you (e.g., *"Build and start FolaWake local offline voice wake-word app on my Windows PC"*).

> **Windows SmartScreen Note**: Because this open-source binary is not signed with a commercial code-signing certificate, Windows SmartScreen may warn you on first launch. Click **"More info" -> "Run anyway"**, or build it locally in seconds from source below.

## Build & Test from Source (No Visual Studio / .NET SDK Required)

Works out of the box on Windows 10/11 in both Windows PowerShell 5.1 and PowerShell 7+ using Windows built-in .NET Framework 4.x `csc.exe` (`/warn:4 /warnaserror`):

```powershell
# Build dist\FolaWake.exe (preserves existing dist\config.json)
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Hot-update while FolaWake.exe is running (stops existing process first)
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -StopExisting

# Run zero-dependency core logic regression tests
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
```

Output binary: `dist\FolaWake.exe`.

## Configuration (`config.json`)

Default `config.json` template:

```json
{
  "AppName": "FolaWake",
  "UiLanguage": "auto",
  "WakeWords": [
    "Fola",
    "Hey Fola",
    "Hello Fola",
    "Hi Fola",
    "佛拉",
    "福拉",
    "弗拉",
    "扶拉",
    "嗨佛拉",
    "你好佛拉",
    "唤醒语音"
  ],
  "Culture": "auto",
  "ConfidenceThreshold": 0.55,
  "CooldownSeconds": 4,
  "EndSilenceTimeoutMs": 320,
  "TargetProcessName": "Antigravity",
  "CustomVoiceButtonRegex": "",
  "ActivationHotkey": "",
  "PlayBeep": true,
  "ShowTrayBalloonOnWake": false,
  "LogBackgroundSpeech": false
}
```

| Key | Description | Default |
| --- | --- | --- |
| `UiLanguage` | UI language: `"auto"`, `"en"`, or `"zh"` | `"auto"` |
| `WakeWords` | Wake phrases (for English Windows, two-word phrases like `"Hey Fola"` work best) | `["Fola", "Hey Fola", "Hello Fola", ...]` |
| `Culture` | Speech recognizer locale (e.g. `"en-US"`, `"zh-CN"`), or `"auto"` | `"auto"` |
| `ConfidenceThreshold` | Minimum recognition confidence (`0.05` – `1.0`) | `0.55` |
| `CooldownSeconds` | Cooldown between consecutive triggers (`0` – `300` seconds) | `4` |
| `EndSilenceTimeoutMs` | End-of-speech silence timeout (`150` – `2000` ms) | `320` |
| `TargetProcessName` | Target application process name (`.exe` suffix normalized automatically) | `"Antigravity"` |
| `CustomVoiceButtonRegex` | Optional regex override for matching the voice button (200ms ReDoS timeout + active-button guard) | `""` |
| `ActivationHotkey` | Optional UIA fallback hotkey (e.g. `"Ctrl+Shift+V"`; leave empty to disable; non-F1..F24 keys require a modifier) | `""` |
| `PlayBeep` | Play a subtle tone on wake | `true` |
| `ShowTrayBalloonOnWake` | Show Windows tray balloon notifications | `false` |
| `LogBackgroundSpeech` | Log non-wake background speech in the in-memory log window | `false` |

## Privacy & Security

- **Zero Network Access**: The source code contains no networking APIs and runs completely offline.
- **No Audio or Log Files Written**: Microphone input is processed purely in memory by Windows SAPI; logs stay in RAM (ring-buffered) and clear on exit.
- **Safe Window Activation**: Uses Windows UI Automation `CacheRequest` scans with `InvokePattern` / safe `TogglePattern` first, live foreground/occlusion checks before fallback clicks, and strict foreground/UIPI/modifier gates before any optional `ActivationHotkey`.

## Troubleshooting

- **Check installed offline speech recognizers**: Run in PowerShell:
  ```powershell
  Add-Type -AssemblyName System.Speech
  [System.Speech.Recognition.SpeechRecognitionEngine]::InstalledRecognizers() | Select-Object Name, @{Name='Culture';Expression={$_.Culture.Name}}, Description | Format-Table -AutoSize
  ```
  If empty, open `Windows Settings -> Time & language -> Speech` (or click **Diagnostics -> Speech Settings** inside FolaWake) to install an English or Chinese speech pack, then restart `FolaWake.exe`.
- **Microphone permissions**: Ensure `Settings -> Privacy & security -> Microphone -> Let desktop apps access your microphone` is enabled, and verify the live microphone meter moves when speaking.
- **Target app running as Administrator (UIPI)**: Windows UIPI prevents a standard-user `FolaWake.exe` from controlling an elevated target window, and also prevents a standard-user double-click from waking an already-elevated tray instance. Keep both apps at the same privilege level; when `FolaWake.exe` runs elevated, click its tray icon directly (or launch as Administrator) to reopen the panel.
- **Voice button not found after an app update**: Open the control panel -> click **Diagnostics** or **Test Wake** to inspect detected button names, then set `CustomVoiceButtonRegex` or configure an optional `ActivationHotkey` fallback in Settings.
