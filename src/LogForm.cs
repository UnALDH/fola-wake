using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace FolaWake
{
    public class LogForm : Form
    {
        private sealed class AudioLevelBar : Control
        {
            private int _level;

            public AudioLevelBar()
            {
                SetStyle(
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.UserPaint |
                    ControlStyles.ResizeRedraw,
                    true);
                Size = new Size(132, 18);
                BackColor = Color.FromArgb(18, 20, 25);
            }

            public void SetLevel(int value)
            {
                int clamped = value;
                if (clamped < 0) clamped = 0;
                if (clamped > 100) clamped = 100;
                if (_level == clamped) return;
                _level = clamped;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(18, 20, 25)))
                using (Pen border = new Pen(Color.FromArgb(58, 65, 82)))
                {
                    g.FillRectangle(bg, rect);
                    g.DrawRectangle(border, rect);
                }

                int innerWidth = Math.Max(0, Width - 4);
                int fillWidth = (int)Math.Round(innerWidth * (_level / 100.0));
                if (fillWidth > 0 && Height > 4)
                {
                    Color fillColor;
                    if (_level >= 80)
                    {
                        fillColor = Color.FromArgb(239, 68, 68);
                    }
                    else if (_level >= 50)
                    {
                        fillColor = Color.FromArgb(245, 158, 11);
                    }
                    else
                    {
                        fillColor = Color.FromArgb(34, 197, 94);
                    }

                    using (SolidBrush fill = new SolidBrush(fillColor))
                    {
                        g.FillRectangle(fill, 2, 2, fillWidth, Height - 4);
                    }
                }
            }
        }

        private sealed class DiagnosticDialog : Form
        {
            private Font _dlgFont;
            private Font _dlgMonoFont;

            public DiagnosticDialog(string report, Icon icon)
            {
                Text = I18n.T("FolaWake - 一键诊断报告", "FolaWake - Diagnostic Report");
                Size = new Size(720, 520);
                MinimumSize = new Size(560, 380);
                StartPosition = FormStartPosition.CenterParent;
                BackColor = Color.FromArgb(24, 26, 32);
                ForeColor = Color.FromArgb(230, 234, 240);
                if (icon != null) Icon = icon;

                string fontName = I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI";
                _dlgFont = new Font(fontName, 9.5f);
                _dlgMonoFont = new Font("Consolas", 9.8f);
                Font = _dlgFont;

                Panel bottom = new Panel();
                bottom.Dock = DockStyle.Bottom;
                bottom.Height = 48;
                bottom.Padding = new Padding(12, 8, 12, 8);
                bottom.BackColor = Color.FromArgb(31, 34, 42);

                FlowLayoutPanel leftActions = new FlowLayoutPanel();
                leftActions.Dock = DockStyle.Left;
                leftActions.AutoSize = true;
                leftActions.FlowDirection = FlowDirection.LeftToRight;
                leftActions.WrapContents = false;

                Button btnSpeechSettings = CreateActionBtn(I18n.T("打开系统语音设置", "Speech Settings"), Color.FromArgb(55, 60, 74));
                btnSpeechSettings.Click += delegate { LaunchSettingsUri("ms-settings:speech"); };

                Button btnMicSettings = CreateActionBtn(I18n.T("打开麦克风隐私", "Mic Privacy"), Color.FromArgb(55, 60, 74));
                btnMicSettings.Click += delegate { LaunchSettingsUri("ms-settings:privacy-microphone"); };

                leftActions.Controls.Add(btnSpeechSettings);
                leftActions.Controls.Add(btnMicSettings);

                FlowLayoutPanel rightActions = new FlowLayoutPanel();
                rightActions.Dock = DockStyle.Right;
                rightActions.AutoSize = true;
                rightActions.FlowDirection = FlowDirection.RightToLeft;
                rightActions.WrapContents = false;

                Button btnClose = CreateActionBtn(I18n.T("关闭", "Close"), Color.FromArgb(55, 60, 74));
                btnClose.Click += delegate { Close(); };

                Button btnCopy = CreateActionBtn(I18n.T("复制报告", "Copy Report"), Color.FromArgb(38, 125, 86));
                btnCopy.Click += delegate
                {
                    try
                    {
                        Clipboard.SetText(report ?? "");
                        btnCopy.Text = I18n.T("已复制", "Copied");
                    }
                    catch { }
                };

                rightActions.Controls.Add(btnClose);
                rightActions.Controls.Add(btnCopy);

                bottom.Controls.Add(leftActions);
                bottom.Controls.Add(rightActions);

                TextBox box = new TextBox();
                box.Dock = DockStyle.Fill;
                box.Multiline = true;
                box.ReadOnly = true;
                box.WordWrap = false;
                box.ScrollBars = ScrollBars.Both;
                box.BackColor = Color.FromArgb(18, 20, 25);
                box.ForeColor = Color.FromArgb(220, 228, 238);
                box.BorderStyle = BorderStyle.None;
                box.Font = _dlgMonoFont;
                box.Text = (report ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
                box.SelectionStart = 0;
                box.SelectionLength = 0;

                Panel wrapper = new Panel();
                wrapper.Dock = DockStyle.Fill;
                wrapper.Padding = new Padding(12, 12, 12, 8);
                wrapper.Controls.Add(box);

                Controls.Add(wrapper);
                Controls.Add(bottom);
            }

            private static Button CreateActionBtn(string text, Color bg)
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
                btn.Margin = new Padding(0, 1, 8, 0);
                return btn;
            }

            private static void LaunchSettingsUri(string uri)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(uri);
                    psi.UseShellExecute = true;
                    using (Process proc = Process.Start(psi))
                    {
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        I18n.T("无法打开系统设置页: ", "Unable to open Windows Settings page: ") + ex.Message,
                        "FolaWake",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing)
                {
                    if (_dlgFont != null)
                    {
                        _dlgFont.Dispose();
                        _dlgFont = null;
                    }
                    if (_dlgMonoFont != null)
                    {
                        _dlgMonoFont.Dispose();
                        _dlgMonoFont = null;
                    }
                }
            }
        }

        private const int MaxLogEntries = 1500;
        private const int TrimBatchSize = 300;

        private readonly List<string> _logEntries = new List<string>();
        private readonly TextBox _logBox;
        private readonly TextBox _filterBox;
        private readonly Label _filterLabel;
        private readonly Button _btnToggle;
        private readonly Button _btnTestWake;
        private readonly Button _btnOpenConfig;
        private readonly Button _btnReload;
        private readonly Button _btnDiagnose;
        private readonly Button _btnExport;
        private readonly Button _btnHideTray;
        private readonly Button _btnClear;
        private readonly Label _statusLabel;
        private readonly Label _footerHint;
        private readonly Label _micLabel;
        private readonly Label _micValueLabel;
        private readonly AudioLevelBar _levelBar;
        private readonly Timer _levelTimer;

        private Font _uiFont;
        private Font _footerFont;
        private Font _monoFont;
        private bool _isListening;
        private bool _isReconnecting;
        private volatile DiagnosticDialog _activeDiagnosticDialog;

        public Func<int> AudioLevelProvider { get; set; }

        public event EventHandler ToggleListenRequested;
        public event EventHandler TestWakeRequested;
        public event EventHandler OpenConfigRequested;
        public event EventHandler ReloadConfigRequested;
        public event EventHandler DiagnosticsRequested;

        public LogForm()
        {
            Size = new Size(840, 490);
            MinimumSize = new Size(680, 380);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(230, 234, 240);

            string uiFontName = I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI";
            _uiFont = new Font(uiFontName, 9.5f);
            _footerFont = new Font(uiFontName, 8.5f);
            _monoFont = new Font("Consolas", 10f);
            Font = _uiFont;

            // 顶部主操作栏
            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 50;
            topBar.Padding = new Padding(12, 9, 12, 9);
            topBar.BackColor = Color.FromArgb(31, 34, 42);

            _statusLabel = new Label();
            _statusLabel.AutoSize = false;
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.ForeColor = Color.FromArgb(120, 230, 160);

            FlowLayoutPanel btnPanel = new FlowLayoutPanel();
            btnPanel.Dock = DockStyle.Right;
            btnPanel.AutoSize = true;
            btnPanel.FlowDirection = FlowDirection.RightToLeft;
            btnPanel.WrapContents = false;

            _btnHideTray = CreateFlatButton("");
            _btnHideTray.BackColor = Color.FromArgb(56, 63, 80);
            _btnHideTray.Click += delegate { Hide(); };

            _btnClear = CreateFlatButton("");
            _btnClear.Click += delegate { ClearLogs(); };

            _btnDiagnose = CreateFlatButton("");
            _btnDiagnose.BackColor = Color.FromArgb(58, 92, 148);
            _btnDiagnose.Click += delegate
            {
                if (DiagnosticsRequested != null) DiagnosticsRequested(this, EventArgs.Empty);
            };

            _btnReload = CreateFlatButton("");
            _btnReload.Click += delegate
            {
                if (ReloadConfigRequested != null) ReloadConfigRequested(this, EventArgs.Empty);
            };

            _btnOpenConfig = CreateFlatButton("");
            _btnOpenConfig.Click += delegate
            {
                if (OpenConfigRequested != null) OpenConfigRequested(this, EventArgs.Empty);
            };

            _btnToggle = CreateFlatButton("");
            _btnToggle.Click += delegate
            {
                if (ToggleListenRequested != null) ToggleListenRequested(this, EventArgs.Empty);
            };

            _btnTestWake = CreateFlatButton("");
            _btnTestWake.BackColor = Color.FromArgb(38, 125, 86);
            _btnTestWake.Click += delegate
            {
                if (TestWakeRequested != null) TestWakeRequested(this, EventArgs.Empty);
            };

            btnPanel.Controls.Add(_btnHideTray);
            btnPanel.Controls.Add(_btnClear);
            btnPanel.Controls.Add(_btnDiagnose);
            btnPanel.Controls.Add(_btnReload);
            btnPanel.Controls.Add(_btnOpenConfig);
            btnPanel.Controls.Add(_btnToggle);
            btnPanel.Controls.Add(_btnTestWake);

            topBar.Controls.Add(_statusLabel);
            topBar.Controls.Add(btnPanel);

            // 第二行工具栏：关键字筛选 + 导出日志 + 实时麦克风音量电平条
            Panel toolBar = new Panel();
            toolBar.Dock = DockStyle.Top;
            toolBar.Height = 38;
            toolBar.Padding = new Padding(12, 6, 12, 6);
            toolBar.BackColor = Color.FromArgb(27, 30, 38);

            FlowLayoutPanel leftTool = new FlowLayoutPanel();
            leftTool.Dock = DockStyle.Left;
            leftTool.AutoSize = true;
            leftTool.FlowDirection = FlowDirection.LeftToRight;
            leftTool.WrapContents = false;

            _filterLabel = new Label();
            _filterLabel.AutoSize = true;
            _filterLabel.ForeColor = Color.FromArgb(165, 177, 194);
            _filterLabel.Margin = new Padding(0, 4, 6, 0);

            _filterBox = new TextBox();
            _filterBox.Width = 210;
            _filterBox.BackColor = Color.FromArgb(18, 20, 25);
            _filterBox.ForeColor = Color.FromArgb(226, 232, 240);
            _filterBox.BorderStyle = BorderStyle.FixedSingle;
            _filterBox.Margin = new Padding(0, 1, 8, 0);
            _filterBox.TextChanged += delegate { RefreshFilteredLogView(); };

            _btnExport = CreateFlatButton("");
            _btnExport.Margin = new Padding(0, 0, 0, 0);
            _btnExport.Click += delegate { ExportLogs(); };

            leftTool.Controls.Add(_filterLabel);
            leftTool.Controls.Add(_filterBox);
            leftTool.Controls.Add(_btnExport);

            FlowLayoutPanel rightMeter = new FlowLayoutPanel();
            rightMeter.Dock = DockStyle.Right;
            rightMeter.AutoSize = true;
            rightMeter.FlowDirection = FlowDirection.LeftToRight;
            rightMeter.WrapContents = false;

            _micLabel = new Label();
            _micLabel.AutoSize = true;
            _micLabel.ForeColor = Color.FromArgb(165, 177, 194);
            _micLabel.Margin = new Padding(0, 4, 6, 0);

            _levelBar = new AudioLevelBar();
            _levelBar.Margin = new Padding(0, 4, 6, 0);

            _micValueLabel = new Label();
            _micValueLabel.AutoSize = false;
            _micValueLabel.Width = 36;
            _micValueLabel.Height = 20;
            _micValueLabel.TextAlign = ContentAlignment.MiddleRight;
            _micValueLabel.ForeColor = Color.FromArgb(156, 163, 175);
            _micValueLabel.Font = _footerFont;
            _micValueLabel.Text = "0%";
            _micValueLabel.Margin = new Padding(0, 3, 0, 0);

            rightMeter.Controls.Add(_micLabel);
            rightMeter.Controls.Add(_levelBar);
            rightMeter.Controls.Add(_micValueLabel);

            toolBar.Controls.Add(leftTool);
            toolBar.Controls.Add(rightMeter);

            // 底部提示栏
            Panel footerBar = new Panel();
            footerBar.Dock = DockStyle.Bottom;
            footerBar.Height = 30;
            footerBar.Padding = new Padding(12, 4, 12, 4);
            footerBar.BackColor = Color.FromArgb(28, 31, 39);

            _footerHint = new Label();
            _footerHint.Dock = DockStyle.Fill;
            _footerHint.TextAlign = ContentAlignment.MiddleLeft;
            _footerHint.ForeColor = Color.FromArgb(148, 163, 184);
            _footerHint.Font = _footerFont;
            footerBar.Controls.Add(_footerHint);

            // 日志主区域
            _logBox = new TextBox();
            _logBox.Dock = DockStyle.Fill;
            _logBox.Multiline = true;
            _logBox.ReadOnly = true;
            _logBox.MaxLength = 0;
            _logBox.ScrollBars = ScrollBars.Vertical;
            _logBox.BackColor = Color.FromArgb(18, 20, 25);
            _logBox.ForeColor = Color.FromArgb(215, 222, 232);
            _logBox.BorderStyle = BorderStyle.None;
            _logBox.Font = _monoFont;

            Panel contentWrapper = new Panel();
            contentWrapper.Dock = DockStyle.Fill;
            contentWrapper.Padding = new Padding(12, 8, 12, 10);
            contentWrapper.Controls.Add(_logBox);

            // 注意 Dock 顺序：Fill 放最前，然后 Bottom，再由内向外添加 Top
            Controls.Add(contentWrapper);
            Controls.Add(footerBar);
            Controls.Add(toolBar);
            Controls.Add(topBar);

            // 仅窗口可见时以 80ms 单向拉取实时电平，窗口隐藏立刻停止（零后台开销）
            _levelTimer = new Timer();
            _levelTimer.Interval = 80;
            _levelTimer.Tick += OnLevelTimerTick;

            VisibleChanged += delegate { SyncLevelTimerState(); };

            // 点击右上角关闭按钮时最小化隐藏到系统托盘，保持后台监听
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            // 点击窗口最小化按钮时同样收起到托盘
            Resize += delegate
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    Hide();
                    WindowState = FormWindowState.Normal;
                }
                else
                {
                    SyncLevelTimerState();
                }
            };

            ApplyLanguage();

            if (!IsHandleCreated)
            {
                CreateHandle();
            }
        }

        private Button CreateFlatButton(string text)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btn.Padding = new Padding(8, 3, 8, 3);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.BackColor = Color.FromArgb(48, 53, 66);
            btn.ForeColor = Color.White;
            btn.Cursor = Cursors.Hand;
            btn.Margin = new Padding(6, 1, 0, 0);
            return btn;
        }

        private void SyncLevelTimerState()
        {
            if (IsDisposed || _levelTimer == null) return;
            bool shouldRun = Visible && WindowState != FormWindowState.Minimized;
            if (shouldRun)
            {
                if (!_levelTimer.Enabled)
                {
                    _levelTimer.Start();
                }
            }
            else
            {
                if (_levelTimer.Enabled)
                {
                    _levelTimer.Stop();
                }
                _levelBar.SetLevel(0);
                _micValueLabel.Text = "0%";
            }
        }

        private void OnLevelTimerTick(object sender, EventArgs e)
        {
            if (IsDisposed || !Visible || WindowState == FormWindowState.Minimized)
            {
                SyncLevelTimerState();
                return;
            }

            int level = 0;
            Func<int> provider = AudioLevelProvider;
            if (provider != null)
            {
                try
                {
                    level = provider();
                }
                catch
                {
                    level = 0;
                }
            }

            if (level < 0) level = 0;
            if (level > 100) level = 100;
            _levelBar.SetLevel(level);
            _micValueLabel.Text = level.ToString(CultureInfo.InvariantCulture) + "%";
        }

        public void ApplyLanguage()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(ApplyLanguage)); } catch { }
                return;
            }

            string targetFontName = I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI";
            if (_uiFont == null || !string.Equals(_uiFont.Name, targetFontName, StringComparison.OrdinalIgnoreCase))
            {
                Font oldUiFont = _uiFont;
                _uiFont = new Font(targetFontName, 9.5f);
                Font = _uiFont;
                if (oldUiFont != null) oldUiFont.Dispose();
            }
            if (_footerFont == null || !string.Equals(_footerFont.Name, targetFontName, StringComparison.OrdinalIgnoreCase))
            {
                Font oldFooterFont = _footerFont;
                _footerFont = new Font(targetFontName, 8.5f);
                _footerHint.Font = _footerFont;
                _micValueLabel.Font = _footerFont;
                if (oldFooterFont != null) oldFooterFont.Dispose();
            }

            Text = I18n.T("FolaWake - 本地离线语音唤醒", "FolaWake - Local Offline Voice Wake");
            _btnTestWake.Text = I18n.T("测试唤醒", "Test Wake");
            UpdateToggleButtonText();
            _btnOpenConfig.Text = I18n.T("配置", "Config");
            _btnReload.Text = I18n.T("重载", "Reload");
            _btnDiagnose.Text = I18n.T("一键诊断", "Diagnose");
            _btnClear.Text = I18n.T("清空", "Clear");
            _btnHideTray.Text = I18n.T("收至托盘", "Hide to Tray");
            _filterLabel.Text = I18n.T("筛选:", "Filter:");
            _btnExport.Text = I18n.T("导出日志", "Export");
            _micLabel.Text = I18n.T("麦克风:", "Mic:");
            _footerHint.Text = I18n.T(
                "提示：日志仅保存在内存中（默认不落盘）；关闭或最小化将收至右下角托盘继续监听。",
                "Tip: Logs stay in memory only (not written to disk by default); closing hides to tray while keeping listening active.");
        }

        private void UpdateToggleButtonText()
        {
            if (_isListening)
            {
                _btnToggle.Text = I18n.T("暂停", "Pause");
            }
            else if (_isReconnecting)
            {
                _btnToggle.Text = I18n.T("停止重连", "Stop Reconnect");
            }
            else
            {
                _btnToggle.Text = I18n.T("恢复", "Resume");
            }
        }

        public void SetStatus(string status, bool listening)
        {
            SetStatus(status, listening, false);
        }

        public void SetStatus(string status, bool listening, bool reconnecting)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { SetStatus(status, listening, reconnecting); })); } catch { }
                return;
            }
            _isListening = listening;
            _isReconnecting = !listening && reconnecting;
            _statusLabel.Text = status;
            if (listening)
            {
                _statusLabel.ForeColor = Color.FromArgb(110, 230, 155);
            }
            else if (_isReconnecting)
            {
                _statusLabel.ForeColor = Color.FromArgb(96, 165, 250);
            }
            else
            {
                _statusLabel.ForeColor = Color.FromArgb(235, 190, 95);
            }
            UpdateToggleButtonText();
        }

        public void AppendLog(string line)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { AppendLog(line); })); } catch { }
                return;
            }

            string entry = string.Format(
                CultureInfo.InvariantCulture,
                "[{0}] {1}",
                DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                line ?? "");

            _logEntries.Add(entry);
            bool trimmed = false;
            if (_logEntries.Count > MaxLogEntries)
            {
                int removeCount = Math.Min(TrimBatchSize, _logEntries.Count - (MaxLogEntries - TrimBatchSize));
                if (removeCount > 0)
                {
                    _logEntries.RemoveRange(0, removeCount);
                    trimmed = true;
                }
            }

            if (trimmed)
            {
                RefreshFilteredLogView();
                return;
            }

            string filter = (_filterBox.Text ?? "").Trim();
            if (filter.Length == 0 || entry.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _logBox.AppendText(entry + Environment.NewLine);
            }
        }

        public void CloseOwnedDialogs()
        {
            DiagnosticDialog dlg = _activeDiagnosticDialog;
            if (dlg != null && !dlg.IsDisposed)
            {
                try { dlg.Close(); } catch { }
            }
        }

        public void ShowDiagnosticReport(string report)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { ShowDiagnosticReport(report); })); } catch { }
                return;
            }

            CloseOwnedDialogs();
            using (DiagnosticDialog dlg = new DiagnosticDialog(report, Icon))
            {
                _activeDiagnosticDialog = dlg;
                try
                {
                    if (Visible)
                    {
                        dlg.ShowDialog(this);
                    }
                    else
                    {
                        dlg.ShowDialog();
                    }
                }
                finally
                {
                    if (_activeDiagnosticDialog == dlg)
                    {
                        _activeDiagnosticDialog = null;
                    }
                }
            }
        }

        private void ClearLogs()
        {
            _logEntries.Clear();
            _logBox.Clear();
        }

        private void RefreshFilteredLogView()
        {
            string filter = (_filterBox.Text ?? "").Trim();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _logEntries.Count; i++)
            {
                string entry = _logEntries[i];
                if (filter.Length == 0 || entry.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sb.Append(entry).Append(Environment.NewLine);
                }
            }

            _logBox.Text = sb.ToString();
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
        }

        private void ExportLogs()
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = I18n.T("导出 FolaWake 运行日志", "Export FolaWake Logs");
                dlg.Filter = I18n.T("文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*", "Text Files (*.txt)|*.txt|All Files (*.*)|*.*");
                dlg.FileName = "FolaWake-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt";
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    string filter = (_filterBox.Text ?? "").Trim();
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < _logEntries.Count; i++)
                    {
                        string entry = _logEntries[i];
                        if (filter.Length == 0 || entry.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            sb.AppendLine(entry);
                        }
                    }
                    File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false));
                    MessageBox.Show(
                        I18n.T("日志已导出至：\n", "Logs exported to:\n") + dlg.FileName,
                        "FolaWake",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        I18n.T("导出日志失败：", "Failed to export logs: ") + ex.Message,
                        "FolaWake",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _levelTimer != null)
            {
                _levelTimer.Stop();
                _levelTimer.Dispose();
            }

            // 先销毁窗体和全部子控件句柄，再释放自定义 Font
            base.Dispose(disposing);

            if (disposing)
            {
                if (_uiFont != null)
                {
                    _uiFont.Dispose();
                    _uiFont = null;
                }
                if (_footerFont != null)
                {
                    _footerFont.Dispose();
                    _footerFont = null;
                }
                if (_monoFont != null)
                {
                    _monoFont.Dispose();
                    _monoFont = null;
                }
            }
        }
    }
}
