---
name: fola-wake
description: Build, install, test, configure, start, stop, and troubleshoot FolaWake — a 100% local offline Windows system tray voice wake-word app for Antigravity. Use when the user wants hands-free wake-word activation on Windows, wants to customize wake words, silence timeout, fallback hotkey, or UI language, wants to run diagnostics/tests, or wants to build/update FolaWake.exe from source.
---

# FolaWake Assistant Skill

Use this skill when the user wants to set up, build, update, test, customize, run, or troubleshoot **FolaWake** on Windows 10/11.

## What FolaWake Does

- Runs a 100% local, offline Windows system tray executable (`FolaWake.exe`) powered by native `System.Speech.Recognition` + `UIAutomation` (zero Python, zero cloud calls, zero audio recording).
- Opens a dark control panel on manual launch with live logs, a **real-time microphone level meter**, and **One-Click Diagnostics**; closing or minimizing hides it cleanly to the system tray while continuing wake-word listening.
- Provides a **dual-tab Settings Center** (`General` / `Advanced JSON`) with strict validation, atomic writes, and `FileSystemWatcher` hot-reload for external edits to `config.json`.
- Auto-recovers from default microphone hot-plug changes via Windows CoreAudio (`IMMNotificationClient`, 1.5s debounce), exponential backoff reconnect (`2s -> 4s -> 8s -> 15s -> 30s`), and system sleep/resume events.
- Uses `UIAutomation` `CacheRequest` batch prefetching, lazy on-demand warmup, strict safe-click gates (`InvokePattern` -> `TogglePattern` off-state only -> occluded/foreground-verified `SendInput`), voice-active cooldown extension, and an optional gated fallback hotkey (`ActivationHotkey`).
- Supports bilingual UI (`auto` / `en` / `zh`), Per-Monitor DPI V2, and optional Start with Windows (`--minimized`).

## Common Workflows

### 1. Check Installed Windows Offline Speech Recognizers

Run this copy-pasteable PowerShell command (works in Windows PowerShell 5.1 and PowerShell 7+) to verify installed Windows SAPI offline speech packs before starting or troubleshooting FolaWake:

```powershell
Add-Type -AssemblyName System.Speech
$recs = [System.Speech.Recognition.SpeechRecognitionEngine]::InstalledRecognizers()
if ($recs.Count -eq 0) {
    Write-Host 'No offline speech recognizers installed.'
} else {
    $recs | Select-Object Name, @{Name='Culture';Expression={$_.Culture.Name}}, Description | Format-Table -AutoSize
}
```

If the output is empty or lacks the user's preferred language, install a speech pack under `Windows Settings -> Time & language -> Speech` (URI: `ms-settings:speech`) and restart `FolaWake.exe`.

### 2. Build, Hot-Update & Run Regression Tests (Zero External SDKs)

Run from the `fola-wake` plugin/repository root directory (switch to it first if your working directory is elsewhere):

- **First-time build** (compiles `dist\FolaWake.exe` using Windows built-in .NET Framework 4.x `csc.exe` with `/warn:4 /warnaserror` and version consistency check; preserves any existing `dist\config.json`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

- **Rebuild / hot-update while FolaWake is running** (automatically stops existing `FolaWake.exe` processes locking `dist\FolaWake.exe` before compiling, without overwriting user settings in `dist\config.json`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -StopExisting
```

- **Run zero-dependency automated regression tests** (verifies `VoiceButtonMatcher`, `AppConfig`, `HotkeySender`, `I18n`, and `StartupManager` under `/warn:4 /warnaserror`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
```

- **Launch FolaWake** (interactive control panel, or `--minimized` for silent tray start):

```powershell
Start-Process -FilePath .\dist\FolaWake.exe -WorkingDirectory .\dist
# Silent tray start:
Start-Process -FilePath .\dist\FolaWake.exe -WorkingDirectory .\dist -ArgumentList '--minimized'
```

### 3. Download Prebuilt Release

Direct users who prefer not to build locally to:
`https://github.com/UnALDH/fola-wake/releases`

Extract `FolaWake-*-win-x64.zip` and keep `FolaWake.exe` and `config.json` in the same folder.

### 4. Customize Configuration (`config.json` & Dual-Tab Settings Center)

Edit `config.json` next to `FolaWake.exe` directly (external edits hot-reload automatically via file watcher with content-hash deduplication) or open the built-in dual-tab Settings Center (`General` / `Advanced JSON`) from the tray menu or control panel:

- `UiLanguage`: `"auto"`, `"en"`, or `"zh"` (default `"auto"`).
- `WakeWords`: array of phrases (e.g. `["Fola", "Hey Fola", "Hello Fola"]`; two-word phrases improve accuracy on `en-US` Windows).
- `Culture`: recognizer locale (e.g. `"zh-CN"`, `"en-US"`) or `"auto"` (default `"auto"`).
- `ConfidenceThreshold`: `0.05`–`1.0` (default `0.55`; lower to `0.45` for higher sensitivity).
- `CooldownSeconds`: minimum seconds between consecutive triggers (`0`–`300`, default `4`). Automatically extended when voice mode is detected as already active to avoid re-triggering mid-conversation.
- `EndSilenceTimeoutMs`: end-of-utterance silence timeout in milliseconds (`150`–`2000`, default `320`). Lower values respond faster on short words; higher values help avoid cutting off longer multi-word phrases.
- `TargetProcessName`: target process name (default `"Antigravity"`; `.exe` suffix and quotes are normalized automatically).
- `CustomVoiceButtonRegex`: optional regex override if UI button labels change (default `""`; protected by a 200ms ReDoS timeout and active/exclude button guards).
- `ActivationHotkey`: optional fallback hotkey sent only if all UIA button scans fail to find a voice button (default `""` disabled; e.g. `"Ctrl+Shift+V"`). Supports `Ctrl`/`Alt`/`Shift`/`Win` + main key; non-function keys (anything other than `F1`–`F24`) require at least one modifier key to prevent accidental typing, and sending is strictly gated on target foreground focus, UIPI privilege safety, and physical modifier-key release.
- `PlayBeep` (`true`), `ShowTrayBalloonOnWake` (`false`), `LogBackgroundSpeech` (`false`).

### 5. Diagnostics, Live Microphone Meter & Auto-Recovery

- **Live Microphone Level Meter**: Visible in the control panel header while the window is open, giving immediate visual feedback on microphone signal levels without polling while hidden.
- **One-Click Diagnostics (`Diagnostics` / `一键诊断`)**: Runs safely in the background (skipping UIA probing if an activation is in progress, without stealing focus or clicking any button) and generates a copyable report covering:
  1. OS, architecture, DPI scale, app version, executable/config paths, and Auto-Start status;
  2. FolaWake vs. target process elevation and UIPI privilege check;
  3. Offline SAPI recognizer status, active culture/wake words, and all installed speech packs;
  4. Read-only UIA snapshot of target candidate windows and detected voice buttons.
  The dialog also includes one-click buttons to open `ms-settings:speech` and `ms-settings:privacy-microphone`.
- **Hot-Plug & Self-Healing**: Plugging in or switching the Windows default capture device (`eCapture`) triggers a 1.5s-debounced CoreAudio reload. On microphone loss or wake from sleep, the engine retries automatically with exponential backoff (`2s -> 4s -> 8s -> 15s -> 30s`) while displaying a clear `Reconnecting...` state.

### 6. Troubleshooting & UIPI / Cross-Privilege Limits

- **No offline speech recognizer installed**: Run the PowerShell check in Section 1, or click **Diagnostics -> Speech Settings** (`ms-settings:speech`), install an English or Chinese speech pack, and restart `FolaWake.exe`.
- **Microphone permissions or silent meter**: Open `Settings -> Privacy & security -> Microphone` (`ms-settings:privacy-microphone`) and ensure **Let desktop apps access your microphone** is enabled. Confirm the live microphone meter moves when speaking.
- **Windows UIPI (User Interface Privilege Isolation) when running elevated**:
  - **Why standard FolaWake cannot control an elevated Antigravity**: Windows UIPI blocks lower-integrity (standard user) processes from bringing higher-integrity (Administrator) windows to the foreground or injecting `SendInput` mouse/keyboard events into them. **Fix**: Run both apps at the same privilege level (prefer running both as a standard user; if Antigravity must run as Administrator, also run `FolaWake.exe` as Administrator).
  - **Why double-clicking `FolaWake.exe` as a standard user cannot wake an elevated FolaWake instance**: Single-instance window reactivation signals the running process via the named kernel event `Local\FolaWake_ShowWindow_Event`. When the running instance is elevated, Windows UIPI/object security rejects standard-user access (`UnauthorizedAccessException`), so FolaWake shows a clear warning instead of silently failing. **Fix**: Click the existing FolaWake icon directly in the system tray, or launch `FolaWake.exe` as Administrator.
- **Voice button not found after an app update**: Click **Diagnostics** or **Test Wake** in the control panel to inspect detected button names, then either configure `CustomVoiceButtonRegex` or set an optional fallback `ActivationHotkey` in Settings.
