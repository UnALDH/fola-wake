<p align="center">
  <img src="assets/fola-wake-icon.png" width="96" alt="FolaWake Logo" />
</p>

<h1 align="center">FolaWake</h1>

<p align="center">
  <a href="README.md">English</a> | <strong>简体中文</strong>
</p>

轻量级 Windows 本地离线语音唤醒系统托盘工具 —— 100% 本地离线监听唤醒词（默认 **Fola / Hey Fola / 佛拉**），识别后自动将 **Antigravity** 切至前台并拉起语音模式；零网络请求、零录音存盘、零外部运行库依赖。

## 特性

- **双 Tab 可视化配置中心 & 配置热重载**：内置暗色「常用设置」+「高级 JSON」双 Tab 配置窗口，带严格字段校验与原子写盘；同时通过 `FileSystemWatcher` + 内容哈希去重支持外部修改 `config.json` 自动热重载。
- **实时麦克风电平条 & 一键诊断**：主控制面板内置实时麦克风电平条（仅面板可见时刷新，零后台开销）和后台只读「一键诊断」报告，一次检出系统/DPI、权限与 UIPI 隔离、已装离线语音包及目标窗口 UIA 按钮快照，并附带一键打开 Windows 语音/麦克风隐私设置入口。
- **CoreAudio 默认麦热插拔 & 指数退避自愈**：基于 Windows CoreAudio（`IMMNotificationClient`，1.5s 防抖）监听默认录音设备（`eCapture`）热插拔并自动重连；断麦或系统休眠恢复时自动执行指数退避重连（`2s -> 4s -> 8s -> 15s -> 30s`）。
- **UIA `CacheRequest` 批量预取 & 按需延迟预热**：扫描窗口按钮时通过 `CacheRequest` 单次批量预取大幅降低跨进程 IPC 延迟；启动后按需延迟预热（若目标应用尚未启动则低频静默等待，首次出现即完成只读预热，绝不缓存失效控件）；检测到语音模式已在运行中时自动延长冷却防止对话中重复扫描。
- **安全点击门禁 & 可选快捷键兜底（`ActivationHotkey`）**：优先 `InvokePattern` -> `TogglePattern`（仅在关闭态触发，绝不误关正在运行的语音模式）；物理点击前强制实时校验前台焦点、可用性、非屏外与窗口遮挡并在点击后还原光标；若 UIA 扫描均未命中且配置了 `ActivationHotkey`，在通过前台/UIPI/物理修饰键释放门禁后自动发送兜底快捷键。
- **可调静音超时（`EndSilenceTimeoutMs`）**：支持调节说话尾静音判定时长（`150`–`2000` ms，默认 `320` ms），在短词响应速度与长短语完整识别间自由平衡。
- **100% 本地离线、中英双语 & 零依赖回归测试**：基于 Windows 原生 `System.Speech.Recognition` + `UIAutomation`，支持中英自动切换与托盘一键切语言、Per-Monitor DPI V2、无管理员权限开机自启（`--minimized`，仅写 `HKCU\...\Run`），并内置零依赖核心逻辑回归测试（`.\test.ps1`）。

## 快速使用

### 方式一：独立 Windows 小程序（推荐）

1. 前往 **[Releases](https://github.com/UnALDH/fola-wake/releases)** 下载 `FolaWake-*-win-x64.zip` 并解压，确保 `FolaWake.exe` 与 `config.json` 位于同一目录。
2. 双击运行 `FolaWake.exe`，立即弹出主控制面板显示实时监听状态与麦克风电平条；点击 **收至托盘** 或关闭窗口即可退到右下角安静挂机。
3. 结束当前语音通话后，直接喊一声 **"Fola"**、**"Hey Fola"** 或 **"佛拉"** 即可自动唤醒。
4. 右键托盘图标可：暂停/恢复监听、立即测试唤醒、打开实时日志与一键诊断、一键切换中英文界面、打开双 Tab 配置中心、重载配置、开关开机自启。

### 方式二：作为 Antigravity 插件仓库安装

本仓库内置标准 Antigravity 插件结构（`plugin.json` + `skills/fola-wake/SKILL.md`）：

1. 打开 **Antigravity -> 插件管理器（Plugins Manager）**，通过 GitHub 仓库地址 `https://github.com/UnALDH/fola-wake` 安装。
2. 安装后即可直接对话让 Antigravity 协助一键编译、热更新、跑测试、修改配置或排错（例如直接说：“帮我在 Windows 上编译并启动 FolaWake 离线语音唤醒”）。

> **关于 Windows SmartScreen 提示**：由于个人开源编译的 `.exe` 未购买商业代码签名证书，首次双击运行下载的预编译版本时，Windows 可能会弹出“Windows 已保护你的电脑”。您可以点击 **“更多信息” -> “仍要运行”**，或者直接下载源码在本机数秒内自编译。

## 从源码一键构建与回归测试（无需 Visual Studio / .NET SDK）

任意 Windows 10 / 11 电脑在 Windows PowerShell 5.1 或 PowerShell 7+ 中均可直接调用系统内置 .NET Framework 4.x `csc.exe` 严格编译（`/warn:4 /warnaserror`）：

```powershell
# 编译 dist\FolaWake.exe（保留用户已有的 dist\config.json）
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 运行中热更新编译（自动先停止占用文件的旧 FolaWake.exe）
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -StopExisting

# 运行零依赖核心逻辑回归测试
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
```

编译产物位于 `dist\FolaWake.exe`。

## 配置说明（`config.json`）

默认 `config.json` 模板：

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

| 字段 | 说明 | 默认值 |
| --- | --- | --- |
| `UiLanguage` | 界面语言：`"auto"`（跟随系统）、`"zh"` 或 `"en"` | `"auto"` |
| `WakeWords` | 唤醒词数组（中文系统建议中英搭配，英文系统推荐多音节如 `Hey Fola`） | `["Fola", "Hey Fola", "佛拉", ...]` |
| `Culture` | 语音识别语言（如 `"zh-CN"`、`"en-US"`），`"auto"` 为自动检测 | `"auto"` |
| `ConfidenceThreshold` | 置信度阈值（`0.05` ~ `1.0`），越低越灵敏 | `0.55` |
| `CooldownSeconds` | 连续触发冷却时间（`0` ~ `300` 秒） | `4` |
| `EndSilenceTimeoutMs` | 说话尾静音判定时长（`150` ~ `2000` 毫秒） | `320` |
| `TargetProcessName` | 目标窗口进程名（自动规范化去除 `.exe` 后缀） | `"Antigravity"` |
| `CustomVoiceButtonRegex` | 可选，自定义语音按钮匹配正则（内置 200ms 防 ReDoS 超时与活跃按钮防误关保护） | `""` |
| `ActivationHotkey` | 可选，UIA 未找到按钮时的兜底快捷键（如 `"Ctrl+Shift+V"`，留空关闭；非 `F1`–`F24` 键需含修饰键） | `""` |
| `PlayBeep` | 唤醒成功时播放轻提示音 | `true` |
| `ShowTrayBalloonOnWake` | 是否在启动和唤醒时弹出 Windows 系统通知气泡 | `false` |
| `LogBackgroundSpeech` | 是否在内存日志里显示日常背景识别词（用于调试） | `false` |

## 隐私与工作原理

- **零网络请求**：源码不包含任何网络模块，完全离线运行。
- **不保存录音和日志**：语音流仅在内存中交由 Windows SAPI 实时匹配唤醒词；日志采用内存环形缓冲保存，关闭程序即清空。
- **安全窗口交互**：命中唤醒词后通过 Windows UI Automation `CacheRequest` 扫描目标窗口，优先调用 `InvokePattern` / 仅关闭态 `TogglePattern`，物理点击前执行实时前台与窗口遮挡校验，使用可选 `ActivationHotkey` 前同样执行前台、UIPI 与修饰键释放门禁。

## 常见问题（Troubleshooting）

- **检查已安装的 Windows 离线语音识别包**：在 PowerShell 中直接运行：
  ```powershell
  Add-Type -AssemblyName System.Speech
  [System.Speech.Recognition.SpeechRecognitionEngine]::InstalledRecognizers() | Select-Object Name, @{Name='Culture';Expression={$_.Culture.Name}}, Description | Format-Table -AutoSize
  ```
  若输出为空，前往 `Windows 设置 -> 时间和语言 -> 语音`（或在 FolaWake 中点击 **一键诊断 -> 打开系统语音设置**）安装中文或英文语音包后重启 `FolaWake.exe`。
- **麦克风权限或电平条无反应**：确认 `Windows 设置 -> 隐私和安全性 -> 麦克风 -> 允许桌面应用访问你的麦克风` 已开启，说话时观察主面板实时电平条是否跳动。
- **目标应用以管理员运行时的 UIPI 与跨权限限制**：受 Windows UIPI（用户界面特权隔离）限制，普通权限的 `FolaWake.exe` 无法操控提权运行的 Antigravity；同样，当 `FolaWake.exe` 已以管理员身份运行时，普通权限双击桌面图标也无法自动拉起其主窗口。请保持两者权限级别一致；管理员实例在托盘运行时，直接点击右下角系统托盘图标（或以管理员身份启动）即可唤出主面板。
- **软件更新后按钮名称变化导致无法唤醒**：打开主面板点击 **一键诊断** 或 **测试唤醒** 查看识别到的按钮名称，然后在配置中心填入 `CustomVoiceButtonRegex`，或配置可选的 `ActivationHotkey` 作为 UIA 兜底。
