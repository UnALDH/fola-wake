<p align="center">
  <img src="assets/fola-wake-icon.png" width="96" alt="FolaWake Logo" />
</p>

<h1 align="center">FolaWake</h1>

<p align="center">
  <a href="README.md">English</a> | <strong>简体中文</strong>
</p>

轻量级 Windows 本地离线语音唤醒系统托盘工具 —— 100% 本地离线监听唤醒词（默认 **Fola / Hey Fola / 佛拉**），识别后自动将 **Antigravity** 切至前台并拉起语音模式。

## 特性

- **清晰显窗 + 无打扰托盘常驻**：手动双击启动时立即弹出简洁暗色控制面板，一眼确认已开启监听；点击关闭或最小化即安静收进右下角系统托盘后台挂机。已在托盘运行时再次双击桌面图标，直接把主面板唤回前台。
- **内置暗色配置编辑器**：自带 JSON 语法校验与“保存并生效”一键热重载，彻底不依赖系统记事本。
- **100% 本地离线 & 零外部依赖**：基于 Windows 原生 `System.Speech.Recognition` + `UIAutomation`，不联网、不录音存盘、日志仅驻留内存不落盘，无需安装 Python 或任何运行库。
- **原生中英双语界面**：自动跟随 Windows 系统语言（中文系统显示中文，英文系统显示英文），并支持托盘右键一键实时切换 **简体中文 / English**。
- **独立 EXE 与 Antigravity 插件双兼容**：既可直接下载独立 `.exe` 双击运行，也可作为标准 Antigravity 插件仓库（含 `plugin.json` 与 `skills/fola-wake/SKILL.md`）安装管理。
- **一键开机自启**：右键托盘图标即可开关开机自启（自启自动带 `--minimized` 静默进托盘，仅写当前用户 `HKCU` 注册表，无需管理员权限）。

## 快速使用

### 方式一：独立 Windows 小程序（推荐）

1. 前往 **[Releases](https://github.com/UnALDH/fola-wake/releases)** 下载 `FolaWake-*-win-x64.zip` 并解压，确保 `FolaWake.exe` 与 `config.json` 位于同一目录。
2. 双击运行 `FolaWake.exe`，立即弹出主控制面板显示实时监听状态；点击 **收至托盘** 或关闭窗口即可退到右下角安静挂机。
3. 结束当前语音通话后，直接喊一声 **"Fola"**、**"Hey Fola"** 或 **"佛拉"** 即可自动唤醒。
4. 右键托盘图标可：暂停/恢复监听、立即测试唤醒、查看实时日志、一键切换中英文界面、打开内置配置编辑器、开关开机自启。

### 方式二：作为 Antigravity 插件仓库安装

本仓库同时内置了标准 Antigravity 插件结构（`plugin.json` + `skills/fola-wake/SKILL.md`）：

1. 打开 **Antigravity -> 插件管理器（Plugins Manager）**，通过 GitHub 仓库地址 `https://github.com/UnALDH/fola-wake` 安装。
2. 安装后即可直接对话让 Antigravity 协助一键编译启动、修改唤醒词或排错（例如直接说：“帮我在 Windows 上编译并启动 FolaWake 离线语音唤醒”）。

> **关于 Windows SmartScreen 提示**：由于个人开源编译的 `.exe` 未购买商业代码签名证书，首次双击运行下载的预编译版本时，Windows 可能会弹出“Windows 已保护你的电脑”。您可以点击 **“更多信息” -> “仍要运行”**，或者直接下载源码在本机 2 秒自编译。

## 从源码一键构建（无需 Visual Studio / .NET SDK）

任意 Windows 10 / 11 电脑在 PowerShell 5.1 或 PowerShell 7 中均可 2 秒编译出可执行文件：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

编译产物位于 `dist\FolaWake.exe`。

## 配置说明（`config.json`）

| 字段 | 说明 | 默认值 |
| --- | --- | --- |
| `UiLanguage` | 界面语言：`"auto"`（跟随系统）、`"zh"` 或 `"en"` | `"auto"` |
| `WakeWords` | 唤醒词数组（中文系统建议中英搭配，英文系统推荐多音节如 `Hey Fola`） | `["Fola", "Hey Fola", "佛拉", ...]` |
| `Culture` | 语音识别语言，`auto` 为自动检测 | `"auto"` |
| `ConfidenceThreshold` | 置信度阈值（`0.0` ~ `1.0`），越低越灵敏 | `0.55` |
| `CooldownSeconds` | 触发冷却时间（秒） | `4` |
| `TargetProcessName` | 要唤醒的目标窗口进程名 | `"Antigravity"` |
| `CustomVoiceButtonRegex` | 可选，自定义目标按钮匹配正则（留空则使用内置多语言规则） | `""` |
| `PlayBeep` | 唤醒成功时播放轻提示音 | `true` |
| `ShowTrayBalloonOnWake` | 是否在启动和唤醒时弹出 Windows 系统通知气泡 | `false` |
| `LogBackgroundSpeech` | 是否在内存日志里显示日常背景识别词（用于调试） | `false` |

## 隐私与工作原理

- **零网络请求**：源码不包含任何网络模块，完全离线运行。
- **不保存录音和日志**：语音流仅在内存中交由 Windows SAPI 实时匹配唤醒词；日志仅显示在内存窗口中，关闭程序即清空。
- **窗口交互方式**：命中唤醒词后通过 Windows UI Automation 扫描目标进程窗口中的语音按钮并优先调用 `InvokePattern` 触发。

## 常见问题（Troubleshooting）

- **提示未找到离线语音识别引擎**：前往 `Windows 设置 -> 时间和语言 -> 语音`，安装中文或英文语音包后重启 `FolaWake.exe`。
- **英文系统识别单字“Fola”不够准**：建议喊 `"Hey Fola"` 或 `"Hello Fola"`，或在 `config.json` 中调低 `ConfidenceThreshold`（如 `0.45`）。
- **按钮名称变化导致无法唤醒**：双击托盘打开实时日志，点击“测试唤醒”，日志会列出窗口底部按钮名称，将其关键字填入 `CustomVoiceButtonRegex` 后点击“重载配置”即可。
