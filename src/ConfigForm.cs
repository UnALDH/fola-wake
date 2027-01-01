using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace FolaWake
{
    public class ConfigForm : Form
    {
        private readonly TextBox _editor;
        private readonly Button _btnSave;
        private readonly Button _btnOpenFolder;
        private readonly Button _btnCancel;
        private readonly Label _hintLabel;
        private readonly string _configPath;

        public event EventHandler ConfigSaved;

        public ConfigForm(string configPath)
        {
            _configPath = configPath;

            Text = I18n.T("FolaWake - 配置编辑器 (config.json)", "FolaWake - Config Editor (config.json)");
            Size = new Size(620, 440);
            MinimumSize = new Size(480, 320);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(230, 234, 240);
            Font = new Font(I18n.IsChinese ? "Microsoft YaHei UI" : "Segoe UI", 9.5f);

            Panel bottomBar = new Panel();
            bottomBar.Dock = DockStyle.Bottom;
            bottomBar.Height = 48;
            bottomBar.Padding = new Padding(12, 8, 12, 8);
            bottomBar.BackColor = Color.FromArgb(31, 34, 42);

            _hintLabel = new Label();
            _hintLabel.Dock = DockStyle.Fill;
            _hintLabel.TextAlign = ContentAlignment.MiddleLeft;
            _hintLabel.ForeColor = Color.FromArgb(156, 163, 175);
            _hintLabel.Text = I18n.T("编辑完成后点击“保存并生效”即可热重载。", "Edit JSON and click Save & Apply to hot-reload.");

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
            _editor.BorderStyle = BorderStyle.None;
            _editor.Font = new Font("Consolas", 10.5f);

            Panel wrapper = new Panel();
            wrapper.Dock = DockStyle.Fill;
            wrapper.Padding = new Padding(12, 12, 12, 8);
            wrapper.Controls.Add(_editor);

            Controls.Add(wrapper);
            Controls.Add(bottomBar);

            LoadContent();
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

        private void LoadContent()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    _editor.Text = File.ReadAllText(_configPath, Encoding.UTF8);
                    _editor.SelectionStart = 0;
                    _editor.SelectionLength = 0;
                }
            }
            catch (Exception ex)
            {
                _hintLabel.ForeColor = Color.FromArgb(248, 113, 113);
                _hintLabel.Text = I18n.T("读取配置失败: ", "Failed to read config: ") + ex.Message;
            }
        }

        private void SaveAndApply()
        {
            string raw = _editor.Text;
            try
            {
                // 保存前先做 JSON 语法校验，避免写坏配置文件
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                AppConfig parsed = serializer.Deserialize<AppConfig>(raw);
                if (parsed == null)
                {
                    throw new InvalidOperationException(I18n.T("JSON 内容不能为空。", "JSON content is empty."));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    I18n.T("JSON 格式有误，请检查逗号或引号：\n\n", "Invalid JSON syntax:\n\n") + ex.Message,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                File.WriteAllText(_configPath, raw, new UTF8Encoding(false));
                if (ConfigSaved != null)
                {
                    ConfigSaved(this, EventArgs.Empty);
                }
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    I18n.T("保存失败：", "Save failed: ") + ex.Message,
                    "FolaWake",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OpenContainingFolder()
        {
            try
            {
                Process.Start("explorer.exe", "/select,\"" + _configPath + "\"");
            }
            catch { }
        }
    }
}
