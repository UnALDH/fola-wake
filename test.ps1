# ==============================================================================
# FolaWake 零依赖核心逻辑回归测试脚本（兼容 PowerShell 5.1 与 PowerShell 7+）
# 直接调用 Windows 内置 .NET 4.x csc.exe，对纯逻辑模块进行独立严格编译与测试：
#   - VoiceButtonMatcher.cs (RT-03 误匹配/误排除、RT-10 ReDoS 防护、RT-15① 进程名规范化)
#   - HotkeySender.cs       (Phase 3 快捷键解析、规范化与防误触硬规则校验)
#   - AppConfig.cs          (RT-07 JSON 转义/原子写/哈希、RT-08 精度、ActivationHotkey、Validate()、兼容性)
#   - I18n.cs               (中英双语切换)
#   - StartupManager.cs     (RT-12 自启路径精确提取与匹配)
# ==============================================================================

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'

$fwDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fwDir 'csc.exe'))) {
    $fwDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $fwDir 'csc.exe'
if (-not (Test-Path $csc)) {
    throw "未找到 Windows 内置的 csc.exe (.NET Framework 4.x)。"
}

$gacRoot = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$webExtCandidates = @(
    (Join-Path $fwDir 'System.Web.Extensions.dll'),
    (Join-Path $gacRoot 'System.Web.Extensions\v4.0_4.0.0.0__31bf3856ad364e35\System.Web.Extensions.dll')
)
$webExtDll = $null
foreach ($c in $webExtCandidates) {
    if ($c -and (Test-Path $c)) { $webExtDll = $c; break }
}
if (-not $webExtDll) {
    throw "未找到 System.Web.Extensions.dll"
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("folawake-test-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

$harnessCs = Join-Path $tempDir 'TestRunner.cs'
$testExe = Join-Path $tempDir 'FolaWakeTests.exe'
$rspFile = Join-Path $tempDir 'test.rsp'

$testCode = @'
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using FolaWake;

internal static class TestRunner
{
    private static int _passed;
    private static int _failed;

    private static void Check(string name, bool condition, string detail)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine("  [PASS] " + name);
        }
        else
        {
            _failed++;
            Console.WriteLine("  [FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : " :: " + detail));
        }
    }

    private static void RunVoiceButtonMatcherTests()
    {
        Console.WriteLine("=== VoiceButtonMatcher (RT-03 / RT-10 / RT-15) ===");

        // 1. 正常语音启动按钮应命中 Start
        string[] shouldStart = new string[]
        {
            "开启语音模式",
            "启动语音模式",
            "语音模式",
            "Start Voice Mode",
            "Voice",
            "Send Voice",
            "Speak",
            "Live"
        };
        for (int i = 0; i < shouldStart.Length; i++)
        {
            VoiceButtonEvaluation eval = VoiceButtonMatcher.Evaluate(shouldStart[i], "", "", null);
            Check("Start match: " + shouldStart[i], eval.Role == VoiceButtonRole.Start && eval.IsStartCandidate, "Role=" + eval.Role);
        }

        // 2. IDE 插件与无关干扰按钮必须被排除（RT-03 防误点）
        string[] mustNotStart = new string[]
        {
            "Go Live",
            "Live Share",
            "Live Preview",
            "Live Server",
            "Live Reload",
            "Read Aloud",
            "Speaker",
            "Audio Settings",
            "Voice Settings",
            "Voice History",
            "语音设置",
            "语音记录",
            "静音",
            "Mute",
            "Delivery"
        };
        for (int i = 0; i < mustNotStart.Length; i++)
        {
            VoiceButtonEvaluation eval = VoiceButtonMatcher.Evaluate(mustNotStart[i], "", "", null);
            Check("Must NOT match Start: " + mustNotStart[i], eval.Role != VoiceButtonRole.Start && !eval.IsStartCandidate, "Role=" + eval.Role);
        }

        // 3. 语音活跃态保护：EndVoice 与 Unmute 绝不能被识别为 Start
        string[] endButtons = new string[]
        {
            "结束语音模式",
            "关闭语音",
            "End Voice Mode",
            "Stop Voice",
            "Leave Voice"
        };
        for (int i = 0; i < endButtons.Length; i++)
        {
            VoiceButtonEvaluation eval = VoiceButtonMatcher.Evaluate(endButtons[i], "", "", null);
            Check("EndVoice match: " + endButtons[i], eval.Role == VoiceButtonRole.EndVoice && eval.IsEndVoice && !eval.IsStartCandidate, "Role=" + eval.Role);
        }

        string[] unmuteButtons = new string[]
        {
            "取消麦克风静音",
            "取消静音",
            "Unmute Microphone",
            "Unmute"
        };
        for (int i = 0; i < unmuteButtons.Length; i++)
        {
            VoiceButtonEvaluation eval = VoiceButtonMatcher.Evaluate(unmuteButtons[i], "", "", null);
            Check("Unmute match: " + unmuteButtons[i], eval.Role == VoiceButtonRole.Unmute && eval.IsUnmute && !eval.IsStartCandidate, "Role=" + eval.Role);
        }

        // 4. HelpText 与驼峰/下划线 AutomationId 综合回退匹配
        VoiceButtonEvaluation evalHelp = VoiceButtonMatcher.Evaluate("", "Start Voice Chat", "", null);
        Check("HelpText fallback match", evalHelp.Role == VoiceButtonRole.Start, "Role=" + evalHelp.Role);

        VoiceButtonEvaluation evalId = VoiceButtonMatcher.Evaluate("", "", "startVoiceButton", null);
        Check("AutomationId camelCase fallback match", evalId.Role == VoiceButtonRole.Start, "Role=" + evalId.Role);

        VoiceButtonEvaluation evalIdEnd = VoiceButtonMatcher.Evaluate("", "", "end_voice_mode_btn", null);
        Check("AutomationId snake_case EndVoice match", evalIdEnd.Role == VoiceButtonRole.EndVoice, "Role=" + evalIdEnd.Role);

        // 5. 优先级：精准启动按钮优先级高于宽泛词
        int prioExact = VoiceButtonMatcher.MatchStartPriority("开启语音模式", "", "", null);
        int prioBroad = VoiceButtonMatcher.MatchStartPriority("Live", "", "", null);
        Check("Priority exact > broad", prioExact > prioBroad, "exact=" + prioExact + ", broad=" + prioBroad);

        // 6. RT-10: 自定义正则必须受 EndVoice / ExcludeRegex 保护且具备 200ms 防 ReDoS 超时
        string customErr;
        Regex greedyCustom;
        bool okCustom = VoiceButtonMatcher.TryCreateCustomRegex(".*", out greedyCustom, out customErr);
        Check("Custom regex compiles", okCustom && greedyCustom != null, customErr);

        VoiceButtonEvaluation evalCustomEnd = VoiceButtonMatcher.Evaluate("结束语音模式", "", "", greedyCustom);
        Check("Custom regex blocked on EndVoice", evalCustomEnd.Role == VoiceButtonRole.EndVoice && !evalCustomEnd.IsStartCandidate, "Role=" + evalCustomEnd.Role);

        VoiceButtonEvaluation evalCustomExcluded = VoiceButtonMatcher.Evaluate("Go Live", "", "", greedyCustom);
        Check("Custom regex blocked on ExcludeRegex (Go Live)", evalCustomExcluded.Role == VoiceButtonRole.None && !evalCustomExcluded.IsStartCandidate, "Role=" + evalCustomExcluded.Role);

        Regex evilRegex;
        bool okEvil = VoiceButtonMatcher.TryCreateCustomRegex("^(a+)+$", out evilRegex, out customErr);
        Check("Evil ReDoS regex compiled with timeout", okEvil && evilRegex != null && evilRegex.MatchTimeout == VoiceButtonMatcher.RegexTimeout, customErr);

        Stopwatch sw = Stopwatch.StartNew();
        VoiceButtonEvaluation evilEval = VoiceButtonMatcher.Evaluate("aaaaaaaaaaaaaaaaaaaaaaaaaaaa!", "", "", evilRegex);
        sw.Stop();
        Check("ReDoS input safely aborted by timeout", !evilEval.IsStartCandidate && sw.ElapsedMilliseconds < 2500, "elapsed=" + sw.ElapsedMilliseconds + "ms");

        Regex badRegex;
        bool badOk = VoiceButtonMatcher.TryCreateCustomRegex("[unclosed", out badRegex, out customErr);
        Check("Invalid custom regex rejected", !badOk && badRegex == null && !string.IsNullOrEmpty(customErr), "");

        // 7. RT-15①: NormalizeProcessName 剥离 .exe 与引号空白（VoiceButtonMatcher 与 AppConfig 行为一致）
        Check("NormalizeProcessName trims .exe", VoiceButtonMatcher.NormalizeProcessName("  Antigravity.exe  ") == "Antigravity", "");
        Check("NormalizeProcessName trims .EXE + quotes", VoiceButtonMatcher.NormalizeProcessName("\"Antigravity.EXE\"") == "Antigravity", "");
        Check("NormalizeProcessName preserves clean name", VoiceButtonMatcher.NormalizeProcessName("Code") == "Code", "");
        Check("AppConfig.NormalizeProcessName trims .EXE + quotes", AppConfig.NormalizeProcessName(" \"Antigravity.EXE\" ") == "Antigravity", "");
    }

    private static void RunAppConfigTests()
    {
        Console.WriteLine("=== AppConfig (RT-07 / RT-08 / RT-15) ===");

        // 1. 控制字符完整转义 + 往返无损序列化
        AppConfig cfg = new AppConfig();
        cfg.AppName = "Fola\"Wake\\Test";
        cfg.UiLanguage = "zh";
        cfg.WakeWords = new string[] { "Fola", "Line1\r\nLine2\tTab\bBack\fForm\u0001Ctrl" };
        cfg.ConfidenceThreshold = 0.545;
        cfg.CooldownSeconds = 5;
        cfg.EndSilenceTimeoutMs = 350;
        cfg.TargetProcessName = "Antigravity.exe";
        cfg.CustomVoiceButtonRegex = "voice\\s+mode";
        cfg.ActivationHotkey = "shift+control+v";

        string validateOk = cfg.Validate();
        Check("Validate accepts and normalizes ActivationHotkey", validateOk == null && cfg.ActivationHotkey == "Ctrl+Shift+V", "err=" + validateOk + ", val=" + cfg.ActivationHotkey);

        string json = AppConfig.ToJson(cfg);
        Check("ConfidenceThreshold keeps 3 decimals (0.545)", json.IndexOf("0.545", StringComparison.Ordinal) >= 0, json);
        Check("ActivationHotkey written to JSON", json.IndexOf("\"ActivationHotkey\": \"Ctrl+Shift+V\"", StringComparison.Ordinal) >= 0, json);
        Check("Control chars escaped in JSON",
            json.IndexOf("\\r\\n", StringComparison.Ordinal) >= 0 &&
            json.IndexOf("\\t", StringComparison.Ordinal) >= 0 &&
            json.IndexOf("\\b", StringComparison.Ordinal) >= 0 &&
            json.IndexOf("\\f", StringComparison.Ordinal) >= 0 &&
            json.IndexOf("\\u0001", StringComparison.Ordinal) >= 0,
            json);

        AppConfig roundTrip = AppConfig.ParseStrict(json);
        Check("JSON round-trip AppName", roundTrip.AppName == cfg.AppName, roundTrip.AppName);
        Check("JSON round-trip control chars", roundTrip.WakeWords.Length == 2 && roundTrip.WakeWords[1] == cfg.WakeWords[1], "");
        Check("JSON round-trip ConfidenceThreshold", Math.Abs(roundTrip.ConfidenceThreshold - 0.545) < 0.0001, roundTrip.ConfidenceThreshold.ToString());
        Check("JSON round-trip EndSilenceTimeoutMs", roundTrip.EndSilenceTimeoutMs == 350, roundTrip.EndSilenceTimeoutMs.ToString());
        Check("JSON round-trip TargetProcessName stripped .exe", roundTrip.TargetProcessName == "Antigravity", roundTrip.TargetProcessName);
        Check("JSON round-trip ActivationHotkey", roundTrip.ActivationHotkey == "Ctrl+Shift+V", roundTrip.ActivationHotkey);

        // 2. 兼容旧版 config.json（缺失 EndSilenceTimeoutMs 默认 320，缺失 ActivationHotkey 默认 ""）
        string legacyJson = "{\"AppName\":\"FolaWake\",\"UiLanguage\":\"zh\",\"WakeWords\":[\"Fola\"],\"Culture\":\"auto\",\"ConfidenceThreshold\":0.55,\"CooldownSeconds\":4,\"TargetProcessName\":\"Antigravity\",\"CustomVoiceButtonRegex\":\"\",\"PlayBeep\":true,\"ShowTrayBalloonOnWake\":false,\"LogBackgroundSpeech\":false}";
        AppConfig legacy = AppConfig.ParseStrict(legacyJson);
        Check("Legacy JSON defaults EndSilenceTimeoutMs to 320", legacy.EndSilenceTimeoutMs == 320, legacy.EndSilenceTimeoutMs.ToString());
        Check("Legacy JSON defaults ActivationHotkey to empty", legacy.ActivationHotkey == "", legacy.ActivationHotkey);

        // 3. WakeWords == null 不抛 NRE
        AppConfig nullWords = new AppConfig();
        nullWords.WakeWords = null;
        string nullWordsJson = AppConfig.ToJson(nullWords);
        Check("ToJson handles null WakeWords without NRE", nullWordsJson.IndexOf("\"WakeWords\": [", StringComparison.Ordinal) >= 0, "");
        Check("Validate rejects null WakeWords", nullWords.Validate() != null, "");

        // 4. Validate() 语义校验覆盖全部边界
        AppConfig badConf = new AppConfig(); badConf.ConfidenceThreshold = 1.5;
        Check("Validate rejects ConfidenceThreshold > 1.0", badConf.Validate() != null, "");

        AppConfig badConfLow = new AppConfig(); badConfLow.ConfidenceThreshold = 0.0;
        Check("Validate rejects ConfidenceThreshold == 0", badConfLow.Validate() != null, "");

        AppConfig badCool = new AppConfig(); badCool.CooldownSeconds = -1;
        Check("Validate rejects negative CooldownSeconds", badCool.Validate() != null, "");

        AppConfig badSilenceLow = new AppConfig(); badSilenceLow.EndSilenceTimeoutMs = 50;
        Check("Validate rejects EndSilenceTimeoutMs < 150", badSilenceLow.Validate() != null, "");

        AppConfig badSilenceHigh = new AppConfig(); badSilenceHigh.EndSilenceTimeoutMs = 5000;
        Check("Validate rejects EndSilenceTimeoutMs > 2000", badSilenceHigh.Validate() != null, "");

        AppConfig badRegex = new AppConfig(); badRegex.CustomVoiceButtonRegex = "[unclosed";
        Check("Validate rejects invalid CustomVoiceButtonRegex", badRegex.Validate() != null, "");

        AppConfig badTarget = new AppConfig(); badTarget.TargetProcessName = "  .exe ";
        Check("Validate rejects empty TargetProcessName after .exe strip", badTarget.Validate() != null, "");

        AppConfig badHotkeyBare = new AppConfig(); badHotkeyBare.ActivationHotkey = "A";
        Check("Validate rejects bare single letter ActivationHotkey", badHotkeyBare.Validate() != null, "");

        AppConfig badHotkeyDup = new AppConfig(); badHotkeyDup.ActivationHotkey = "Ctrl+Ctrl+V";
        Check("Validate rejects duplicate modifier ActivationHotkey", badHotkeyDup.Validate() != null, "");

        AppConfig okHotkeyFn = new AppConfig(); okHotkeyFn.ActivationHotkey = " f9 ";
        Check("Validate accepts function key ActivationHotkey and normalizes", okHotkeyFn.Validate() == null && okHotkeyFn.ActivationHotkey == "F9", okHotkeyFn.ActivationHotkey);

        AppConfig okHotkeyEmpty = new AppConfig(); okHotkeyEmpty.ActivationHotkey = "   ";
        Check("Validate normalizes whitespace ActivationHotkey to empty", okHotkeyEmpty.Validate() == null && okHotkeyEmpty.ActivationHotkey == "", okHotkeyEmpty.ActivationHotkey);

        // 5. 原子保存 + 内容哈希 CRLF/LF/BOM 规范化一致
        string tmpFile = Path.Combine(Path.GetTempPath(), "folawake-cfg-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            string h1 = AppConfig.Save(cfg, tmpFile);
            string h2 = AppConfig.ComputeFileHash(tmpFile);
            Check("Atomic Save creates file and hash matches", File.Exists(tmpFile) && h1 == h2, "");

            // 二次覆盖替换测试
            cfg.CooldownSeconds = 7;
            string h3 = AppConfig.Save(cfg, tmpFile);
            Check("Atomic Save replaces existing file cleanly", h3 != h1 && h3 == AppConfig.ComputeFileHash(tmpFile), "");

            string hashLf = AppConfig.ComputeContentHash("{\"a\":1}\n");
            string hashCrlfBom = AppConfig.ComputeContentHash("\uFEFF{\"a\":1}\r\n");
            Check("ComputeContentHash normalizes BOM and CRLF/LF", hashLf == hashCrlfBom, "");
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    private static void RunHotkeySenderTests()
    {
        Console.WriteLine("=== HotkeySender (Phase 3 Parsing / Normalization / Guardrails) ===");

        HotkeySpec spec;
        string err;

        // 1. 合法组合键与规范化排序 (Ctrl+Alt+Shift+Win)
        Check("TryParse accepts ctrl+shift+v",
            HotkeySender.TryParse("ctrl+shift+v", out spec, out err) &&
            spec != null &&
            !spec.IsFunctionKey &&
            spec.ModifierVirtualKeys.Length == 2 &&
            spec.NormalizedExpression == "Ctrl+Shift+V",
            err);
        Check("Normalize canonicalizes alias and order",
            HotkeySender.Normalize(" Shift + Control + Alt + escape ") == "Ctrl+Alt+Shift+Esc" &&
            HotkeySender.Normalize("ctrl+esc") == "Ctrl+Esc",
            HotkeySender.Normalize(" Shift + Control + Alt + escape "));
        Check("Normalize win + space",
            HotkeySender.Normalize("windows+space") == "Win+Space",
            HotkeySender.Normalize("windows+space"));
        Check("Normalize PgUp / Del / Return / digits",
            HotkeySender.Normalize("alt+pgup") == "Alt+PageUp" &&
            HotkeySender.Normalize("ctrl+del") == "Ctrl+Delete" &&
            HotkeySender.Normalize("ctrl+return") == "Ctrl+Enter" &&
            HotkeySender.Normalize("ctrl+5") == "Ctrl+5",
            "");
        Check("Normalize empty/whitespace returns empty",
            HotkeySender.Normalize("") == "" && HotkeySender.Normalize("   ") == "",
            "");

        // 2. 功能键 F1-F24 无修饰允许
        string[] bareFnKeys = new string[] { "F1", "f9", "F12", "F24" };
        for (int i = 0; i < bareFnKeys.Length; i++)
        {
            bool ok = HotkeySender.TryParse(bareFnKeys[i], out spec, out err);
            Check("Function key allowed without modifier: " + bareFnKeys[i],
                ok && spec != null && spec.IsFunctionKey && spec.ModifierVirtualKeys.Length == 0 &&
                spec.NormalizedExpression == bareFnKeys[i].ToUpperInvariant(),
                err);
        }
        Check("Function key with modifier allowed: Ctrl+F8",
            HotkeySender.TryParse("Ctrl+F8", out spec, out err) && spec != null && spec.IsFunctionKey && spec.ModifierVirtualKeys.Length == 1,
            err);

        // 3. 拒绝裸单字母、裸普通键、非法键、重复修饰、超多修饰及畸形语法
        string[] mustReject = new string[]
        {
            "",
            "   ",
            "A",
            "v",
            "5",
            "Space",
            "Enter",
            "Escape",
            "Ctrl+Foo",
            "Ctrl+F0",
            "Ctrl+F25",
            "Ctrl+Ctrl+V",
            "Control+Ctrl+V",
            "Alt+alt+F4",
            "Ctrl+Alt+Shift+Win+V",
            "Ctrl+Shift",
            "Ctrl++V",
            "Ctrl+V+",
            "+Ctrl+V",
            "Ctrl+A+B"
        };
        for (int i = 0; i < mustReject.Length; i++)
        {
            bool ok = HotkeySender.TryParse(mustReject[i], out spec, out err);
            Check("Reject invalid hotkey [" + mustReject[i] + "]", !ok && spec == null && !string.IsNullOrEmpty(err), "unexpectedly accepted");
        }
    }

    private static void RunI18nAndStartupTests()
    {
        Console.WriteLine("=== I18n & StartupManager (RT-12) ===");

        I18n.Apply("zh");
        Check("I18n zh mode", I18n.IsChinese && I18n.T("中文", "EN") == "中文", "");
        I18n.Apply("en");
        Check("I18n en mode", !I18n.IsChinese && I18n.T("中文", "EN") == "EN", "");

        string quoted = "\"C:\\Program Files\\Fola Wake\\FolaWake.exe\" --minimized";
        Check("Extract quoted exe path with spaces",
            StartupManager.ExtractExecutablePathFromCommand(quoted) == "C:\\Program Files\\Fola Wake\\FolaWake.exe",
            StartupManager.ExtractExecutablePathFromCommand(quoted));

        string unquoted = "D:\\Tools\\FolaWake.exe --minimized";
        Check("Extract unquoted exe path",
            StartupManager.ExtractExecutablePathFromCommand(unquoted) == "D:\\Tools\\FolaWake.exe",
            StartupManager.ExtractExecutablePathFromCommand(unquoted));

        // 防止旧 IndexOf 子串误判
        Check("PathsEqual matches case-insensitively",
            StartupManager.PathsEqual("D:\\App\\FolaWake.exe", "d:\\app\\folawake.exe"), "");
        Check("PathsEqual rejects prefix/suffix sibling path",
            !StartupManager.PathsEqual("D:\\App\\FolaWake.exe", "D:\\App\\FolaWake.exe.bak"), "");
        Check("PathsEqual rejects similar directory path",
            !StartupManager.PathsEqual("D:\\App\\FolaWake.exe", "D:\\App2\\FolaWake.exe"), "");
    }

    private static int Main()
    {
        try
        {
            RunVoiceButtonMatcherTests();
            RunHotkeySenderTests();
            RunAppConfigTests();
            RunI18nAndStartupTests();
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("  [FATAL] Unhandled test exception: " + ex);
        }

        Console.WriteLine();
        Console.WriteLine(string.Format("Summary: {0} passed, {1} failed.", _passed, _failed));
        return _failed == 0 ? 0 : 1;
    }
}
'@

try {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($harnessCs, $testCode, $utf8NoBom)

    $cscArgs = @(
        '/nologo',
        '/target:exe',
        '/platform:anycpu',
        '/warn:4',
        '/warnaserror',
        '/codepage:65001',
        '/utf8output',
        "`"/out:$testExe`"",
        "`"/r:$(Join-Path $fwDir 'System.dll')`"",
        "`"/r:$(Join-Path $fwDir 'System.Core.dll')`"",
        "`"/r:$(Join-Path $fwDir 'System.Windows.Forms.dll')`"",
        "`"/r:$webExtDll`"",
        "`"$(Join-Path $srcDir 'I18n.cs')`"",
        "`"$(Join-Path $srcDir 'HotkeySender.cs')`"",
        "`"$(Join-Path $srcDir 'AppConfig.cs')`"",
        "`"$(Join-Path $srcDir 'VoiceButtonMatcher.cs')`"",
        "`"$(Join-Path $srcDir 'StartupManager.cs')`"",
        "`"$harnessCs`""
    )
    [System.IO.File]::WriteAllLines($rspFile, $cscArgs, (New-Object System.Text.UTF8Encoding($true)))

    Write-Host "[Test] 正在编译回归测试套件 (/warn:4 /warnaserror) ..." -ForegroundColor Cyan
    & $csc /noconfig "@$rspFile"
    if ($LASTEXITCODE -ne 0) {
        throw "测试套件编译失败，退出码: $LASTEXITCODE"
    }

    Write-Host "[Test] 正在运行 FolaWake 核心逻辑回归测试 ..." -ForegroundColor Cyan
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "回归测试存在失败用例，退出码: $LASTEXITCODE"
    }

    Write-Host "[Test] 全部回归测试通过！" -ForegroundColor Green
} finally {
    if (Test-Path $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
