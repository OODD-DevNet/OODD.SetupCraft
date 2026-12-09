using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace SetupCraft.Bootstrap
{
    /// <summary>
    /// 自解压阶段的可见进度窗：BackgroundWorker 在后台线程执行真实释放逻辑，
    /// 每阶段/每文件把进度封送回 UI 线程。彻底消除"双击 setup.exe 半天没反应"的黑盒感。
    /// C#5 语法、仅 WinForms，保持 bootstrap 自包含。
    /// </summary>
    internal sealed class ExtractProgressForm : Form
    {
        private readonly BootstrapOptions _options;
        private readonly Label _message;
        private readonly ProgressBar _bar;
        private readonly BackgroundWorker _worker;

        public ExtractProgressForm(BootstrapOptions options)
        {
            _options = options;
            Text = "SetupCraft";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ControlBox = false; // 释放过程中不允许中途关闭，避免半解压目录被后续安装读取
            ClientSize = new Size(420, 148);

            _message = new Label
            {
                Left = 20, Top = 20, Width = 380, Height = 24,
                AutoSize = false, // 长进度文案不撑破窗口（超出宽度由 Label 内部裁剪，不再外扩）
                Font = new Font("Microsoft YaHei", 10f),
                Text = "正在准备安装文件… / Preparing setup files…"
            };
            _bar = new ProgressBar
            {
                Left = 20, Top = 56, Width = 380, Height = 18,
                Minimum = 0, Maximum = 100, Value = 0, Style = ProgressBarStyle.Continuous
            };
            Label hint = new Label
            {
                Left = 20, Top = 88, Width = 380, Height = 44,
                AutoSize = false, // 固定宽度让两行文本完整换行，不再单行外扩被窗口裁掉
                Font = new Font("Microsoft YaHei", 8f),
                ForeColor = Color.Gray,
                Text = "首次运行需解压约 230 MB 应用文件，请稍候。\nFirst run extracts ~230 MB, please wait."
            };
            Controls.Add(_message);
            Controls.Add(_bar);
            Controls.Add(hint);

            _worker = new BackgroundWorker();
            _worker.WorkerReportsProgress = true;
            _worker.DoWork += OnDoWork;
            _worker.ProgressChanged += OnProgressChanged;
            _worker.RunWorkerCompleted += OnCompleted;
            Shown += delegate(object s, EventArgs e) { _worker.RunWorkerAsync(); };
        }

        private void OnDoWork(object sender, DoWorkEventArgs e)
        {
            BackgroundWorker worker = (BackgroundWorker)sender;
            Program.RunExtract(_options, delegate(int pct, string msg)
            {
                int p = pct < 0 ? 0 : (pct > 100 ? 100 : pct);
                worker.ReportProgress(p, msg ?? string.Empty);
            });
        }

        private void OnProgressChanged(object sender, ProgressChangedEventArgs e)
        {
            if (e.ProgressPercentage > _bar.Value) _bar.Value = e.ProgressPercentage;
            string msg = e.UserState as string;
            if (!string.IsNullOrEmpty(msg)) _message.Text = msg;
        }

        private void OnCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            if (e.Error != null)
            {
                MessageBox.Show(this, e.Error.Message, "SetupCraft 启动失败 / Setup failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            DialogResult = e.Error == null ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }
    }
}
