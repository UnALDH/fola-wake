using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Speech.Recognition;
using System.Text;
using System.Windows.Forms;

namespace FolaWake
{
    public class ConfigForm : Form
    {
        private sealed class CultureOption
        {
            public readonly string Value;
            public readonly string Display;

            public CultureOption(string value, string display)
            {
                Value = value;
                Display = display;
            }

            public override string ToString()
            {
                return Display;
            }
        }

        private readonly string _configPath;
        private readonly TabControl _tabs;
        private readonly TabPage _tabGeneral;
        private readonly TabPage _tabJson;

        // Tab 1: 常用设置控件
        private readonly TextBox _txtWakeWords;
        private readonly ComboBox _cmbCulture;
        private readonly ComboBox _cmbUiLanguage;
        private readonly TrackBar _trkConfidence;
        private readonly NumericUpDown _numConfidence;
        private readonly NumericUpDown _numCooldown;
        private readonly NumericUpDown _numEndSilence;
        private readonly TextBox _txtTargetProcess;
        private readonly TextBox _txtCustomRegex;
        private readonly TextBox _txtActivationHotkey;
        private readonly CheckBox _chkPlayBeep;
        private readonly CheckBox _chkShowBalloon;
        private readonly CheckBox _chkLogBackground;

        // Tab 2: 高级 JSON 控件
        private readonly TextBox _editor;

        // 底部栏控件
        private readonly Button _btnSave;
        private readonly Button _btnOpenFolder;
        private readonly Button _btnCancel;
        private readonly Label _hintLabel;

        // 统一追踪的字体资源，在 Dispose(bool) 中全部释放
        private Font _uiFont;
        private Font _monoFont;
        private Font _smallFont;

        private string _preservedAppName = "FolaWake";
        private bool _syncingConfidence;
        private bool _suppressTabValidation;

        public string LastSavedHash { get; private set; }
        public event EventHandler ConfigSaved;

        public ConfigForm(string configPath)
        {
            _configPath = configPath;

            Text = I18n.T("FolaWake - 配置中心 (config.json)", "FolaWake - Settings (config.json)");
            Size = new Size(720, 645);
            MinimumSize = new Size(600, 480);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(230, 234, 240);

            string uiFontName = I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI";
            _uiFont = new Font(uiFontName, 9.5f);
            _monoFont = new Font("Consolas", 10.2f);
            _smallFont = new Font(uiFontName, 8.5f);
            Font = _uiFont;

            // 底部操作栏
            Panel bottomBar = new Panel();
            bottomBar.Dock = DockStyle.Bottom;
            bottomBar.Height = 50;
            bottomBar.Padding = new Padding(12, 9, 12, 9);
            bottomBar.BackColor = Color.FromArgb(31, 34, 42);

            _hintLabel = new Label();
            _hintLabel.Dock = DockStyle.Fill;
            _hintLabel.TextAlign = ContentAlignment.MiddleLeft;
            _hintLabel.ForeColor = Color.FromArgb(156, 163, 175);
            _hintLabel.Font = _smallFont;
            _hintLabel.Text = I18n.T("修改后点击“保存并生效”即可原子写入并热重载。", "Click Save & Apply to save atomically and hot-reload.");

            FlowLayoutPanel btnPanel = new FlowLayoutPanel();
            btnPanel.Dock = DockStyle.Right;
            btnPanel.AutoSize = true;
            btnPanel.FlowDirection = FlowDirection.RightToLeft;
            btnPanel.WrapContents = false;

            _btnCancel = CreateButton(I18n.T("关闭", "Close"), Color.FromArgb(55, 60, 74));
            _btnCancel.Click += delegate { Close(); };

            _btnOpenFolder = CreateButton(I18n.T("打开目录", "Open Folder"), Color.FromArgb(55, 60, 74));
            _btnOpenFolder.Click += delegate { OpenContainingFolder(); };

            _btnSave = CreateButton(I18n.T("保存并生效", "Save & Apply"), Color.FromArgb(38, 125, 86));
            _btnSave.Click += delegate { SaveAndApply(); };

            btnPanel.Controls.Add(_btnCancel);
            btnPanel.Controls.Add(_btnOpenFolder);
            btnPanel.Controls.Add(_btnSave);

            bottomBar.Controls.Add(_hintLabel);
            bottomBar.Controls.Add(btnPanel);

            // 双 Tab 面板
            _tabs = new TabControl();
            _tabs.Dock = DockStyle.Fill;
            _tabs.Padding = new Point(12, 5);

            _tabGeneral = new TabPage(I18n.T("常用设置", "General"));
            _tabGeneral.BackColor = Color.FromArgb(24, 26, 32);
            _tabGeneral.ForeColor = Color.FromArgb(230, 234, 240);
            _tabGeneral.Padding = new Padding(8);

            _tabJson = new TabPage(I18n.T("高级 JSON", "Advanced JSON"));
            _tabJson.BackColor = Color.FromArgb(24, 26, 32);
            _tabJson.ForeColor = Color.FromArgb(230, 234, 240);
            _tabJson.Padding = new Padding(10);

            // 构建 Tab 1: 常用设置
            Panel scrollHost = new Panel();
            scrollHost.Dock = DockStyle.Fill;
            scrollHost.AutoScroll = true;
            scrollHost.BackColor = Color.FromArgb(24, 26, 32);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Top;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnCount = 2;
            grid.Padding = new Padding(8, 6, 12, 12);
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            // 1. 唤醒词
            _txtWakeWords = CreateDarkTextBox(true);
            _txtWakeWords.Height = 112;
            _txtWakeWords.ScrollBars = ScrollBars.Vertical;
            _txtWakeWords.AcceptsReturn = true;
            AddFieldRow(grid, 0,
                I18n.T("唤醒词（每行一个）", "Wake Words (one per line)"),
                _txtWakeWords);

            // 2. 识别语言
            _cmbCulture = new ComboBox();
            _cmbCulture.Dock = DockStyle.Fill;
            _cmbCulture.DropDownStyle = ComboBoxStyle.DropDown;
            _cmbCulture.BackColor = Color.FromArgb(18, 20, 25);
            _cmbCulture.ForeColor = Color.FromArgb(226, 232, 240);
            _cmbCulture.FlatStyle = FlatStyle.Flat;
            PopulateCultureChoices();
            AddFieldRow(grid, 1,
                I18n.T("语音识别语言 (Culture)", "Speech Culture"),
                _cmbCulture);

            // 3. 界面语言
            _cmbUiLanguage = new ComboBox();
            _cmbUiLanguage.Dock = DockStyle.Left;
            _cmbUiLanguage.Width = 220;
            _cmbUiLanguage.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbUiLanguage.BackColor = Color.FromArgb(18, 20, 25);
            _cmbUiLanguage.ForeColor = Color.FromArgb(226, 232, 240);
            _cmbUiLanguage.FlatStyle = FlatStyle.Flat;
            _cmbUiLanguage.Items.Add(new CultureOption("auto", I18n.T("auto - 跟随系统", "auto - Follow System")));
            _cmbUiLanguage.Items.Add(new CultureOption("zh", "zh - 简体中文"));
            _cmbUiLanguage.Items.Add(new CultureOption("en", "en - English"));
            AddFieldRow(grid, 2,
                I18n.T("界面语言 (UiLanguage)", "UI Language"),
                _cmbUiLanguage);

            // 4. 置信度滑块 + 数值框
            Panel confPanel = new Panel();
            confPanel.Dock = DockStyle.Fill;
            confPanel.Height = 36;

            _numConfidence = CreateDarkNumeric(0.05m, 1.00m, 0.01m, 3, 92);
            _numConfidence.Dock = DockStyle.Right;
            _numConfidence.Value = 0.55m;

            _trkConfidence = new TrackBar();
            _trkConfidence.Dock = DockStyle.Fill;
            _trkConfidence.Minimum = 5;
            _trkConfidence.Maximum = 100;
            _trkConfidence.TickFrequency = 5;
            _trkConfidence.SmallChange = 1;
            _trkConfidence.LargeChange = 5;
            _trkConfidence.Value = 55;
            _trkConfidence.BackColor = Color.FromArgb(24, 26, 32);

            _trkConfidence.Scroll += delegate
            {
                if (_syncingConfidence) return;
                _syncingConfidence = true;
                try
                {
                    decimal v = (decimal)_trkConfidence.Value / 100m;
                    if (v < _numConfidence.Minimum) v = _numConfidence.Minimum;
                    if (v > _numConfidence.Maximum) v = _numConfidence.Maximum;
                    _numConfidence.Value = v;
                }
                finally
                {
                    _syncingConfidence = false;
                }
            };

            _numConfidence.ValueChanged += delegate
            {
                if (_syncingConfidence) return;
                _syncingConfidence = true;
                try
                {
                    int tick = (int)Math.Round((double)_numConfidence.Value * 100.0);
                    if (tick < _trkConfidence.Minimum) tick = _trkConfidence.Minimum;
                    if (tick > _trkConfidence.Maximum) tick = _trkConfidence.Maximum;
                    _trkConfidence.Value = tick;
                }
                finally
                {
                    _syncingConfidence = false;
                }
            };

            confPanel.Controls.Add(_trkConfidence);
            confPanel.Controls.Add(_numConfidence);
            AddFieldRow(grid, 3,
                I18n.T("置信度阈值 (0.05 - 1.00)", "Confidence Threshold"),
                confPanel);

            // 5. 冷却时间
            Panel cooldownPanel = CreateNumericWithHint(
                0, 300, 1, 0, 110,
                I18n.T("秒（两次成功唤醒的最小间隔）", "seconds (minimum interval between wakes)"),
                out _numCooldown);
            AddFieldRow(grid, 4,
                I18n.T("唤醒冷却时间 (Cooldown)", "Cooldown (seconds)"),
                cooldownPanel);

            // 6. 静音结束超时
            Panel silencePanel = CreateNumericWithHint(
                AppConfig.MinEndSilenceTimeoutMs, AppConfig.MaxEndSilenceTimeoutMs, 10, 0, 110,
                I18n.T("毫秒（推荐 300 - 350ms，过低可能截断长唤醒词）", "ms (300 - 350ms recommended)"),
                out _numEndSilence);
            AddFieldRow(grid, 5,
                I18n.T("静音结束超时 (ms)", "End Silence Timeout (ms)"),
                silencePanel);

            // 7. 目标进程名
            _txtTargetProcess = CreateDarkTextBox(false);
            AddFieldRow(grid, 6,
                I18n.T("目标进程名（自动去 .exe）", "Target Process Name"),
                _txtTargetProcess);

            // 8. 自定义按钮正则
            _txtCustomRegex = CreateDarkTextBox(false);
            AddFieldRow(grid, 7,
                I18n.T("自定义按钮正则（可选）", "Custom Button Regex"),
                _txtCustomRegex);

            // 9. 兜底快捷键（可选）：上下两行自适应布局，防止在 720px / 600px / 高 DPI 下提示文本截断
            TableLayoutPanel hotkeyPanel = new TableLayoutPanel();
            hotkeyPanel.Dock = DockStyle.Fill;
            hotkeyPanel.AutoSize = true;
            hotkeyPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            hotkeyPanel.ColumnCount = 1;
            hotkeyPanel.RowCount = 2;
            hotkeyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            hotkeyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            hotkeyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            hotkeyPanel.Margin = new Padding(0);
            hotkeyPanel.Padding = new Padding(0);

            _txtActivationHotkey = CreateDarkTextBox(false);
            _txtActivationHotkey.Margin = new Padding(0, 0, 0, 3);

            Label lblHotkeyHint = new Label();
            lblHotkeyHint.AutoSize = true;
            lblHotkeyHint.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            lblHotkeyHint.Margin = new Padding(0, 0, 0, 2);
            lblHotkeyHint.ForeColor = Color.FromArgb(156, 163, 175);
            lblHotkeyHint.Font = _smallFont;
            lblHotkeyHint.Text = I18n.T("例：Ctrl+Shift+V 或 F9（留空关闭，仅 UIA 失败时兜底）", "e.g. Ctrl+Shift+V or F9 (blank = off, UIA fallback only)");

            hotkeyPanel.SizeChanged += delegate
            {
                int avail = hotkeyPanel.ClientSize.Width - 6;
                if (avail > 80)
                {
                    lblHotkeyHint.MaximumSize = new Size(avail, 0);
                }
            };

            hotkeyPanel.Controls.Add(_txtActivationHotkey, 0, 0);
            hotkeyPanel.Controls.Add(lblHotkeyHint, 0, 1);
            AddFieldRow(grid, 8,
                I18n.T("兜底快捷键（可选）", "Fallback Hotkey (Optional)"),
                hotkeyPanel);

            // 10. 复选框选项组
            FlowLayoutPanel checkGroup = new FlowLayoutPanel();
            checkGroup.Dock = DockStyle.Fill;
            checkGroup.FlowDirection = FlowDirection.TopDown;
            checkGroup.WrapContents = false;
            checkGroup.AutoSize = true;
            checkGroup.Margin = new Padding(0, 4, 0, 4);

            _chkPlayBeep = CreateDarkCheckBox(I18n.T("唤醒成功时播放提示音 (PlayBeep)", "Play beep sound on wake (PlayBeep)"));
            _chkShowBalloon = CreateDarkCheckBox(I18n.T("唤醒或启动时显示托盘气泡通知 (ShowTrayBalloonOnWake)", "Show tray balloon notifications (ShowTrayBalloonOnWake)"));
            _chkLogBackground = CreateDarkCheckBox(I18n.T("记录背景语音识别调试日志 (LogBackgroundSpeech)", "Log background speech recognition (LogBackgroundSpeech)"));

            checkGroup.Controls.Add(_chkPlayBeep);
            checkGroup.Controls.Add(_chkShowBalloon);
            checkGroup.Controls.Add(_chkLogBackground);

            AddFieldRow(grid, 9,
                I18n.T("行为与通知选项", "Options"),
                checkGroup);

            scrollHost.Controls.Add(grid);
            _tabGeneral.Controls.Add(scrollHost);

            // 构建 Tab 2: 高级 JSON
            _editor = new TextBox();
            _editor.Dock = DockStyle.Fill;
            _editor.Multiline = true;
            _editor.AcceptsTab = true;
            _editor.AcceptsReturn = true;
            _editor.WordWrap = false;
            _editor.MaxLength = 0;
            _editor.ScrollBars = ScrollBars.Both;
            _editor.BackColor = Color.FromArgb(18, 20, 25);
            _editor.ForeColor = Color.FromArgb(226, 232, 240);
            _editor.BorderStyle = BorderStyle.FixedSingle;
            _editor.Font = _monoFont;
            _tabJson.Controls.Add(_editor);

            _tabs.TabPages.Add(_tabGeneral);
            _tabs.TabPages.Add(_tabJson);
            _tabs.Deselecting += OnTabDeselecting;

            Panel tabWrapper = new Panel();
            tabWrapper.Dock = DockStyle.Fill;
            tabWrapper.Padding = new Padding(10, 10, 10, 6);
            tabWrapper.Controls.Add(_tabs);

            Controls.Add(tabWrapper);
            Controls.Add(bottomBar);

            LoadInitialConfig();
        }

        private TableLayoutPanel CreateNumericWithHint(int min, int max, int inc, int decimals, int width, string hint, out NumericUpDown num)
        {
            TableLayoutPanel p = new TableLayoutPanel();
            p.Dock = DockStyle.Fill;
            p.AutoSize = true;
            p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.ColumnCount = 2;
            p.RowCount = 1;
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width + 10));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.Margin = new Padding(0);
            p.Padding = new Padding(0);

            num = CreateDarkNumeric(min, max, inc, decimals, width);
            num.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            num.Margin = new Padding(0, 0, 10, 0);

            Label lbl = new Label();
            lbl.AutoSize = true;
            lbl.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            lbl.Margin = new Padding(0, 3, 0, 2);
            lbl.ForeColor = Color.FromArgb(156, 163, 175);
            lbl.Font = _smallFont;
            lbl.Text = hint;

            int numColWidth = width + 10;
            p.SizeChanged += delegate
            {
                int avail = p.ClientSize.Width - numColWidth - 6;
                if (avail > 80)
                {
                    lbl.MaximumSize = new Size(avail, 0);
                }
            };

            p.Controls.Add(num, 0, 0);
            p.Controls.Add(lbl, 1, 0);
            return p;
        }

        private TextBox CreateDarkTextBox(bool multiline)
        {
            TextBox tb = new TextBox();
            tb.Dock = DockStyle.Fill;
            tb.Multiline = multiline;
            tb.BackColor = Color.FromArgb(18, 20, 25);
            tb.ForeColor = Color.FromArgb(226, 232, 240);
            tb.BorderStyle = BorderStyle.FixedSingle;
            return tb;
        }

        private NumericUpDown CreateDarkNumeric(decimal min, decimal max, decimal inc, int decimals, int width)
        {
            NumericUpDown num = new NumericUpDown();
            num.Minimum = min;
            num.Maximum = max;
            num.Increment = inc;
            num.DecimalPlaces = decimals;
            num.Width = width;
            num.BackColor = Color.FromArgb(18, 20, 25);
            num.ForeColor = Color.FromArgb(226, 232, 240);
            num.BorderStyle = BorderStyle.FixedSingle;
            return num;
        }

        private CheckBox CreateDarkCheckBox(string text)
        {
            CheckBox chk = new CheckBox();
            chk.AutoSize = true;
            chk.Text = text;
            chk.ForeColor = Color.FromArgb(226, 232, 240);
            chk.Margin = new Padding(0, 3, 0, 3);
            return chk;
        }

        private void AddFieldRow(TableLayoutPanel grid, int rowIndex, string labelText, Control control)
        {
            grid.RowCount = Math.Max(grid.RowCount, rowIndex + 1);
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lbl = new Label();
            lbl.Text = labelText;
            lbl.AutoSize = true;
            lbl.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            lbl.ForeColor = Color.FromArgb(203, 213, 225);
            lbl.Margin = new Padding(0, 8, 10, 6);

            control.Margin = new Padding(0, 4, 0, 8);

            grid.Controls.Add(lbl, 0, rowIndex);
            grid.Controls.Add(control, 1, rowIndex);
        }

        private Button CreateButton(string text, Color bg)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btn.Padding = new Padding(10, 4, 10, 4);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.BackColor = bg;
            btn.ForeColor = Color.White;
            btn.Cursor = Cursors.Hand;
            btn.Margin = new Padding(6, 1, 0, 0);
            return btn;
        }

        private void PopulateCultureChoices()
        {
            _cmbCulture.Items.Clear();
            _cmbCulture.Items.Add(new CultureOption("auto", I18n.T("auto - 自动匹配系统离线语音包", "auto - Auto-detect installed recognizer")));

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            seen.Add("auto");
            try
            {
                System.Collections.ObjectModel.ReadOnlyCollection<RecognizerInfo> recognizers = SpeechRecognitionEngine.InstalledRecognizers();
                if (recognizers != null)
                {
                    for (int i = 0; i < recognizers.Count; i++)
                    {
                        RecognizerInfo info = recognizers[i];
                        if (info == null || info.Culture == null) continue;
                        string name = info.Culture.Name;
                        if (string.IsNullOrWhiteSpace(name) || seen.Contains(name)) continue;
                        seen.Add(name);
                        string desc = string.IsNullOrWhiteSpace(info.Description) ? info.Culture.DisplayName : info.Description;
                        _cmbCulture.Items.Add(new CultureOption(name, name + " - " + desc));
                    }
                }
            }
            catch { }
        }

        private void LoadInitialConfig()
        {
            try
            {
                string raw = null;
                AppConfig cfg = null;

                if (File.Exists(_configPath))
                {
                    raw = File.ReadAllText(_configPath, Encoding.UTF8);
                    try
                    {
                        cfg = AppConfig.ParseStrict(raw);
                    }
                    catch (Exception parseEx)
                    {
                        // 如果磁盘 JSON 有格式或值域问题，直接切到高级 JSON Tab 让用户修复
                        _editor.Text = raw;
                        _editor.SelectionStart = 0;
                        _editor.SelectionLength = 0;
                        _hintLabel.ForeColor = Color.FromArgb(248, 113, 113);
                        _hintLabel.Text = I18n.T("当前配置文件存在语法或参数错误，请修正后保存: ", "Current config has an error, please fix and save: ") + parseEx.Message;
                        _suppressTabValidation = true;
                        try
                        {
                            _tabs.SelectedTab = _tabJson;
                        }
                        finally
                        {
                            _suppressTabValidation = false;
                        }
                        return;
                    }
                }
                else
                {
                    cfg = new AppConfig();
                    raw = AppConfig.ToJson(cfg);
                }

                ApplyConfigToGeneralControls(cfg);
                _editor.Text = raw.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
                _editor.SelectionStart = 0;
                _editor.SelectionLength = 0;
            }
            catch (Exception ex)
            {
                _hintLabel.ForeColor = Color.FromArgb(248, 113, 113);
                _hintLabel.Text = I18n.T("读取配置失败: ", "Failed to read config: ") + ex.Message;
            }
        }

        private void ApplyConfigToGeneralControls(AppConfig cfg)
        {
            _preservedAppName = string.IsNullOrWhiteSpace(cfg.AppName) ? "FolaWake" : cfg.AppName;

            string[] words = cfg.WakeWords ?? new string[0];
            _txtWakeWords.Text = string.Join(Environment.NewLine, words);

            SelectCultureValue(cfg.Culture);
            SelectUiLanguageValue(cfg.UiLanguage);

            _syncingConfidence = true;
            try
            {
                decimal conf = (decimal)cfg.ConfidenceThreshold;
                if (conf < _numConfidence.Minimum) conf = _numConfidence.Minimum;
                if (conf > _numConfidence.Maximum) conf = _numConfidence.Maximum;
                _numConfidence.Value = conf;

                int tick = (int)Math.Round((double)conf * 100.0);
                if (tick < _trkConfidence.Minimum) tick = _trkConfidence.Minimum;
                if (tick > _trkConfidence.Maximum) tick = _trkConfidence.Maximum;
                _trkConfidence.Value = tick;
            }
            finally
            {
                _syncingConfidence = false;
            }

            int cooldown = cfg.CooldownSeconds;
            if (cooldown < (int)_numCooldown.Minimum) cooldown = (int)_numCooldown.Minimum;
            if (cooldown > (int)_numCooldown.Maximum) cooldown = (int)_numCooldown.Maximum;
            _numCooldown.Value = cooldown;

            int silence = cfg.EndSilenceTimeoutMs;
            if (silence < (int)_numEndSilence.Minimum) silence = AppConfig.DefaultEndSilenceTimeoutMs;
            if (silence > (int)_numEndSilence.Maximum) silence = AppConfig.DefaultEndSilenceTimeoutMs;
            _numEndSilence.Value = silence;

            _txtTargetProcess.Text = AppConfig.NormalizeProcessName(cfg.TargetProcessName);
            _txtCustomRegex.Text = cfg.CustomVoiceButtonRegex ?? "";
            _txtActivationHotkey.Text = cfg.ActivationHotkey ?? "";
            _chkPlayBeep.Checked = cfg.PlayBeep;
            _chkShowBalloon.Checked = cfg.ShowTrayBalloonOnWake;
            _chkLogBackground.Checked = cfg.LogBackgroundSpeech;
        }

        private void SelectCultureValue(string culture)
        {
            string target = string.IsNullOrWhiteSpace(culture) ? "auto" : culture.Trim();
            for (int i = 0; i < _cmbCulture.Items.Count; i++)
            {
                CultureOption opt = _cmbCulture.Items[i] as CultureOption;
                if (opt != null && string.Equals(opt.Value, target, StringComparison.OrdinalIgnoreCase))
                {
                    _cmbCulture.SelectedIndex = i;
                    return;
                }
            }
            _cmbCulture.SelectedIndex = -1;
            _cmbCulture.Text = target;
        }

        private void SelectUiLanguageValue(string uiLanguage)
        {
            string target = string.IsNullOrWhiteSpace(uiLanguage) ? "auto" : uiLanguage.Trim().ToLowerInvariant();
            for (int i = 0; i < _cmbUiLanguage.Items.Count; i++)
            {
                CultureOption opt = _cmbUiLanguage.Items[i] as CultureOption;
                if (opt != null && string.Equals(opt.Value, target, StringComparison.OrdinalIgnoreCase))
                {
                    _cmbUiLanguage.SelectedIndex = i;
                    return;
                }
            }
            _cmbUiLanguage.SelectedIndex = 0;
        }

        private string ReadSelectedCultureValue()
        {
            CultureOption selected = _cmbCulture.SelectedItem as CultureOption;
            if (selected != null)
            {
                return selected.Value;
            }
            string text = (_cmbCulture.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return "auto";
            int sep = text.IndexOf(" - ", StringComparison.Ordinal);
            if (sep > 0)
            {
                return text.Substring(0, sep).Trim();
            }
            return text;
        }

        private string ReadSelectedUiLanguageValue()
        {
            CultureOption selected = _cmbUiLanguage.SelectedItem as CultureOption;
            return selected != null ? selected.Value : "auto";
        }

        private AppConfig BuildConfigFromGeneralControls()
        {
            string rawWords = _txtWakeWords.Text ?? "";
            string[] lines = rawWords.Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
            List<string> words = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length > 0)
                {
                    words.Add(trimmed);
                }
            }

            AppConfig cfg = new AppConfig();
            cfg.AppName = string.IsNullOrWhiteSpace(_preservedAppName) ? "FolaWake" : _preservedAppName;
            cfg.UiLanguage = ReadSelectedUiLanguageValue();
            cfg.WakeWords = words.ToArray();
            cfg.Culture = ReadSelectedCultureValue();
            cfg.ConfidenceThreshold = (double)_numConfidence.Value;
            cfg.CooldownSeconds = (int)_numCooldown.Value;
            cfg.EndSilenceTimeoutMs = (int)_numEndSilence.Value;
            cfg.TargetProcessName = AppConfig.NormalizeProcessName(_txtTargetProcess.Text);
            cfg.CustomVoiceButtonRegex = (_txtCustomRegex.Text ?? "").Trim();
            cfg.ActivationHotkey = (_txtActivationHotkey.Text ?? "").Trim();
            cfg.PlayBeep = _chkPlayBeep.Checked;
            cfg.ShowTrayBalloonOnWake = _chkShowBalloon.Checked;
            cfg.LogBackgroundSpeech = _chkLogBackground.Checked;
            return cfg;
        }

        private void OnTabDeselecting(object sender, TabControlCancelEventArgs e)
        {
            if (_suppressTabValidation) return;

            if (e.TabPage == _tabGeneral)
            {
                AppConfig cfg = BuildConfigFromGeneralControls();
                string err = cfg.Validate();
                if (err != null)
                {
                    MessageBox.Show(err, "FolaWake", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    e.Cancel = true;
                    return;
                }
                _txtActivationHotkey.Text = cfg.ActivationHotkey ?? "";
                string json = AppConfig.ToJson(cfg).Replace("\n", Environment.NewLine);
                _editor.Text = json;
                _editor.SelectionStart = 0;
                _editor.SelectionLength = 0;
            }
            else if (e.TabPage == _tabJson)
            {
                try
                {
                    AppConfig parsed = AppConfig.ParseStrict(_editor.Text);
                    ApplyConfigToGeneralControls(parsed);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        I18n.T("高级 JSON 存在语法或参数校验错误，无法切换回常用设置：\n\n", "Invalid JSON or setting value. Fix before switching tabs:\n\n") + ex.Message,
                        "FolaWake",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    e.Cancel = true;
                }
            }
        }

        private void SaveAndApply()
        {
            try
            {
                string savedHash;
                if (_tabs.SelectedTab == _tabGeneral)
                {
                    AppConfig cfg = BuildConfigFromGeneralControls();
                    string err = cfg.Validate();
                    if (err != null)
                    {
                        MessageBox.Show(err, "FolaWake", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    savedHash = AppConfig.Save(cfg, _configPath);
                }
                else
                {
                    string raw = _editor.Text;
                    AppConfig.ParseStrict(raw);
                    savedHash = AppConfig.SaveRawAtomic(raw, _configPath);
                }

                LastSavedHash = savedHash;
                if (ConfigSaved != null)
                {
                    ConfigSaved(this, EventArgs.Empty);
                }
                Close();
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(
                    I18n.T("配置校验未通过：\n\n", "Configuration validation failed:\n\n") + ex.Message,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(
                    I18n.T("JSON 格式有误，请检查逗号或引号：\n\n", "Invalid JSON syntax:\n\n") + ex.Message,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    I18n.T("保存失败：\n\n", "Save failed:\n\n") + ex.Message,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OpenContainingFolder()
        {
            try
            {
                string dir = Path.GetDirectoryName(_configPath);
                // 若路径包含逗号，explorer.exe /select, 会按逗号错误拆分参数，改用直接打开目录
                if (!string.IsNullOrEmpty(_configPath) && File.Exists(_configPath) && _configPath.IndexOf(',') < 0)
                {
                    ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "/select,\"" + _configPath + "\"");
                    psi.UseShellExecute = true;
                    using (Process proc = Process.Start(psi))
                    {
                    }
                }
                else if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    ProcessStartInfo psi = new ProcessStartInfo(dir);
                    psi.UseShellExecute = true;
                    using (Process proc = Process.Start(psi))
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    I18n.T("无法打开配置目录：", "Failed to open folder: ") + ex.Message,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        protected override void Dispose(bool disposing)
        {
            // 先销毁窗体与所有子控件句柄，再释放自定义 Font，避免可见态销毁期间访问已释放字体
            base.Dispose(disposing);
            if (disposing)
            {
                if (_uiFont != null)
                {
                    _uiFont.Dispose();
                    _uiFont = null;
                }
                if (_monoFont != null)
                {
                    _monoFont.Dispose();
                    _monoFont = null;
                }
                if (_smallFont != null)
                {
                    _smallFont.Dispose();
                    _smallFont = null;
                }
            }
        }
    }
}
