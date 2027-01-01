using System;
using System.Drawing;
using System.Windows.Forms;

namespace FolaWake
{
    public class LogForm : Form
    {
        private readonly TextBox _logBox;
        private readonly Button _btnToggle;
        private readonly Button _btnTestWake;
        private readonly Button _btnOpenConfig;
        private readonly Button _btnReload;
        private readonly Button _btnHideTray;
        private readonly Button _btnClear;
        private readonly Label _statusLabel;
        private readonly Label _footerHint;
        private Font _uiFont;
        private Font _footerFont;
        private bool _isListening;

        public event EventHandler ToggleListenRequested;
        public event EventHandler TestWakeRequested;
        public event EventHandler OpenConfigRequested;
        public event EventHandler ReloadConfigRequested;

        public LogForm()
        {
            Size = new Size(760, 440);
            MinimumSize = new Size(600, 340);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(230, 234, 240);
            _uiFont = new Font(I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI", 9.5f);
            Font = _uiFont;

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
            _btnClear.Click += delegate { _logBox.Clear(); };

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
            btnPanel.Controls.Add(_btnReload);
            btnPanel.Controls.Add(_btnOpenConfig);
            btnPanel.Controls.Add(_btnToggle);
            btnPanel.Controls.Add(_btnTestWake);

            topBar.Controls.Add(_statusLabel);
            topBar.Controls.Add(btnPanel);

            Panel footerBar = new Panel();
            footerBar.Dock = DockStyle.Bottom;
            footerBar.Height = 30;
            footerBar.Padding = new Padding(12, 4, 12, 4);
            footerBar.BackColor = Color.FromArgb(28, 31, 39);

            _footerHint = new Label();
            _footerHint.Dock = DockStyle.Fill;
            _footerHint.TextAlign = ContentAlignment.MiddleLeft;
            _footerHint.ForeColor = Color.FromArgb(148, 163, 184);
            _footerFont = new Font(I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI", 8.5f);
            _footerHint.Font = _footerFont;
            footerBar.Controls.Add(_footerHint);

            _logBox = new TextBox();
            _logBox.Dock = DockStyle.Fill;
            _logBox.Multiline = true;
            _logBox.ReadOnly = true;
            _logBox.MaxLength = 0;
            _logBox.ScrollBars = ScrollBars.Vertical;
            _logBox.BackColor = Color.FromArgb(18, 20, 25);
            _logBox.ForeColor = Color.FromArgb(215, 222, 232);
            _logBox.BorderStyle = BorderStyle.None;
            _logBox.Font = new Font("Consolas", 10f);

            Panel contentWrapper = new Panel();
            contentWrapper.Dock = DockStyle.Fill;
            contentWrapper.Padding = new Padding(12, 10, 12, 10);
            contentWrapper.Controls.Add(_logBox);

            Controls.Add(contentWrapper);
            Controls.Add(footerBar);
            Controls.Add(topBar);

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
                if (oldFooterFont != null) oldFooterFont.Dispose();
            }

            Text = I18n.T("FolaWake - 本地离线语音唤醒", "FolaWake - Local Offline Voice Wake");
            _btnTestWake.Text = I18n.T("测试唤醒", "Test Wake");
            _btnToggle.Text = _isListening ? I18n.T("暂停", "Pause") : I18n.T("恢复", "Resume");
            _btnOpenConfig.Text = I18n.T("配置", "Config");
            _btnReload.Text = I18n.T("重载", "Reload");
            _btnClear.Text = I18n.T("清空", "Clear");
            _btnHideTray.Text = I18n.T("收至托盘", "Hide to Tray");
            _footerHint.Text = I18n.T(
                "提示：点击右上角关闭或“收至托盘”可退回右下角后台继续监听；再次双击程序图标可随时重新打开此界面。",
                "Tip: Closing or minimizing hides FolaWake to the system tray while keeping wake-word listening active.");
        }

        public void SetStatus(string status, bool listening)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { SetStatus(status, listening); })); } catch { }
                return;
            }
            _isListening = listening;
            _statusLabel.Text = status;
            _statusLabel.ForeColor = listening ? Color.FromArgb(110, 230, 155) : Color.FromArgb(235, 190, 95);
            _btnToggle.Text = listening ? I18n.T("暂停", "Pause") : I18n.T("恢复", "Resume");
        }

        public void AppendLog(string line)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { AppendLog(line); })); } catch { }
                return;
            }
            string formatted = string.Format("[{0}] {1}{2}", DateTime.Now.ToString("HH:mm:ss"), line, Environment.NewLine);
            _logBox.AppendText(formatted);
            if (_logBox.TextLength > 30000)
            {
                _logBox.Text = _logBox.Text.Substring(_logBox.TextLength - 20000);
                _logBox.SelectionStart = _logBox.TextLength;
                _logBox.ScrollToCaret();
            }
        }

        protected override void Dispose(bool disposing)
        {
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
            }
            base.Dispose(disposing);
        }
    }
}
