using System;
using System.Drawing;
using System.Windows.Forms;

namespace ClassShout
{
    // 大字显示层：收到喊话时置顶显示，播完后自动隐藏，平时不挡老师的课件。
    public sealed class OverlayForm : Form
    {
        private readonly Label _text;
        private readonly Label _meta;
        private readonly Label _hint;
        private readonly Panel _top;

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(16, 24, 40);
            ForeColor = Color.White;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            Width = 1100;
            Height = 420;
            DoubleBuffered = true;

            _top = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Color.FromArgb(11, 17, 32) };
            _hint = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Microsoft YaHei UI", 12f),
                Text = "  班级喊话　（双击或按 Esc 关闭大字）",
                Padding = new Padding(12, 0, 0, 0)
            };
            _top.Controls.Add(_hint);

            _text = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Padding = new Padding(40, 10, 40, 10),
                AutoEllipsis = false
            };
            _meta = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Microsoft YaHei UI", 13f)
            };

            Controls.Add(_text);
            Controls.Add(_meta);
            Controls.Add(_top);
            _top.Dock = DockStyle.Top;
            _text.BringToFront();

            _text.DoubleClick += (s, e) => HideOverlay();
            _top.DoubleClick += (s, e) => ToggleFull();
            DoubleClick += (s, e) => HideOverlay();
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) HideOverlay();
                if (e.KeyCode == Keys.F11) ToggleFull();
            };
            Resize += (s, e) => FitFont();
        }

        public bool FullMode { get; private set; }

        public void ToggleFull()
        {
            FullMode = !FullMode;
            if (FullMode)
            {
                WindowState = FormWindowState.Maximized;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.PrimaryScreen.Bounds;
            }
            else
            {
                WindowState = FormWindowState.Normal;
                Width = 1100;
                Height = 420;
                CenterToScreen();
            }
            FitFont();
        }

        public void ShowMessage(string text, string meta, int volume)
        {
            _text.Text = text ?? "";
            _meta.Text = meta ?? "";
            if (volume <= 0) _hint.Text = "  班级喊话　（当前音量 0，静音）　双击或按 Esc 关闭";
            FitFont();
            if (!Visible)
            {
                if (!FullMode) CenterToScreen();
                Show();
            }
            TopMost = true;
            Activate();
            Refresh();
        }

        public void HideOverlay()
        {
            try { Hide(); } catch { }
        }

        private void FitFont()
        {
            string content = _text.Text ?? "";
            int len = content.Length;
            float size = len <= 10 ? 84f : len <= 20 ? 68f : len <= 40 ? 52f : len <= 80 ? 40f : len <= 140 ? 32f : 26f;
            float scale = Math.Max(0.6f, Math.Min(1.6f, Height / 420f));
            try
            {
                _text.Font = new Font("Microsoft YaHei UI", size * scale, FontStyle.Bold, GraphicsUnit.Point);
            }
            catch
            {
                _text.Font = new Font(FontFamily.GenericSansSerif, size * scale, FontStyle.Bold);
            }
        }
    }
}
