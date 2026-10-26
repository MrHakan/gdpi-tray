using System;
using System.Drawing;
using System.Windows.Forms;
using static GdpiTray.Ui;

namespace GdpiTray
{
    internal sealed class LogForm : Form
    {
        readonly TextBox box;

        public LogForm(Icon icon)
        {
            base.Text = "Kayıtlar";
            Font = Base;
            Icon = icon;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            ClientSize = new Size(S(680), S(380));
            MinimumSize = SizeFromClientSize(new Size(S(360), S(200)));
            StartPosition = FormStartPosition.CenterScreen;

            box = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                Font = Mono,
                Dock = DockStyle.Fill,
            };
            var boxHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(12), S(10), S(4), 0) };
            boxHost.Controls.Add(box);

            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = S(48),
                Padding = new Padding(S(12), S(10), S(12), 0),
                BackColor = Palette.Surface,
            };
            Rule(bar, top: true);
            var close = MakeButton("Kapat");
            close.Margin = Padding.Empty;
            close.Click += (s, e) => Close();
            var copy = MakeButton("Kopyala");
            copy.Click += (s, e) =>
            {
                if (box.TextLength > 0)
                    Clipboard.SetText(box.Text);
            };
            bar.Controls.Add(close);
            bar.Controls.Add(copy);

            Controls.Add(boxHost);
            Controls.Add(bar);
            CancelButton = close;

            box.Lines = AppLog.Snapshot();
            AppLog.LineAdded += OnLine;
            FormClosed += (s, e) => AppLog.LineAdded -= OnLine;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ScrollToEnd();
        }

        void OnLine(string line)
        {
            if (!IsHandleCreated || IsDisposed)
                return;
            BeginInvoke((Action)(() =>
            {
                if (IsDisposed)
                    return;
                box.AppendText((box.TextLength > 0 ? Environment.NewLine : "") + line);
            }));
        }

        void ScrollToEnd()
        {
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        }
    }
}
