using System;
using System.Drawing;
using System.Windows.Forms;

namespace FolaWake
{
    public class LogForm : Form
    {
        private readonly TextBox _logBox;
        private readonly Button _btnTestWake;
        private readonly Button _btnOpenConfig;
        private readonly Button _btnReload;
        private readonly Button _btnClear;
        private readonly Label _statusLabel;

        public event EventHandler TestWakeRequested;
        public event EventHandler OpenConfigRequested;
        public event EventHandler ReloadConfigRequested;

        public LogForm()
        {
            Text = "FolaWake - 本地离线语音唤醒日志";
            Size = new Size(680, 420);
            MinimumSize = new Size(520, 320);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(230, 234, 240);
            Font = new Font("Microsoft YaHei UI", 9.5f);

            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = 46;
            topBar.Padding = new Padding(12, 8, 12, 8);
            topBar.BackColor = Color.FromArgb(31, 34, 42);

            _statusLabel = new Label();
            _statusLabel.AutoSize = false;
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.ForeColor = Color.FromArgb(120, 230, 160);
            _statusLabel.Text = "状态: 准备就绪";

            FlowLayoutPanel btnPanel = new FlowLayoutPanel();
            btnPanel.Dock = DockStyle.Right;
            btnPanel.AutoSize = true;
            btnPanel.FlowDirection = FlowDirection.RightToLeft;
            btnPanel.WrapContents = false;

            _btnClear = CreateFlatButton("清空日志");
            _btnClear.Click += delegate { _logBox.Clear(); };

            _btnReload = CreateFlatButton("重载配置");
            _btnReload.Click += delegate
            {
                if (ReloadConfigRequested != null) ReloadConfigRequested(this, EventArgs.Empty);
            };

            _btnOpenConfig = CreateFlatButton("配置文件");
            _btnOpenConfig.Click += delegate
            {
                if (OpenConfigRequested != null) OpenConfigRequested(this, EventArgs.Empty);
            };

            _btnTestWake = CreateFlatButton("测试唤醒");
            _btnTestWake.BackColor = Color.FromArgb(38, 125, 86);
            _btnTestWake.Click += delegate
            {
                if (TestWakeRequested != null) TestWakeRequested(this, EventArgs.Empty);
            };

            btnPanel.Controls.Add(_btnClear);
            btnPanel.Controls.Add(_btnReload);
            btnPanel.Controls.Add(_btnOpenConfig);
            btnPanel.Controls.Add(_btnTestWake);

            topBar.Controls.Add(_statusLabel);
            topBar.Controls.Add(btnPanel);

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
            contentWrapper.Padding = new Padding(12, 10, 12, 12);
            contentWrapper.Controls.Add(_logBox);

            Controls.Add(contentWrapper);
            Controls.Add(topBar);

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            // 在主 UI 线程提前创建隐藏句柄，确保后台线程 InvokeRequired 始终准确无误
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
            Text = I18n.T("FolaWake - 本地离线语音唤醒日志", "FolaWake - Local Offline Wake Log");
            _btnTestWake.Text = I18n.T("测试唤醒", "Test Wake");
            _btnOpenConfig.Text = I18n.T("配置文件", "Config");
            _btnReload.Text = I18n.T("重载配置", "Reload");
            _btnClear.Text = I18n.T("清空日志", "Clear");
        }

        public void SetStatus(string status, bool listening)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { SetStatus(status, listening); })); } catch { }
                return;
            }
            _statusLabel.Text = status;
            _statusLabel.ForeColor = listening ? Color.FromArgb(110, 230, 155) : Color.FromArgb(235, 190, 95);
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
    }
}
