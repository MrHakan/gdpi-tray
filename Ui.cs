using System;
using System.Drawing;
using System.Windows.Forms;

namespace GdpiTray
{
    internal static class Ui
    {
        public static readonly float Scale;
        public static readonly Font Base = SystemFonts.MessageBoxFont;
        public static readonly Font Semibold = new Font("Segoe UI Semibold", 9f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 12.5f);
        public static readonly Font Mono = new Font("Consolas", 9f);

        static Ui()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                Scale = g.DpiX / 96f;
        }

        /// <summary>Scales a 96-DPI pixel value to the current DPI.</summary>
        public static int S(int px) => (int)Math.Round(px * Scale);

        public static Label Caption(string text, Font font = null, Color? color = null, Padding? margin = null) => new Label
        {
            Text = text,
            AutoSize = true,
            Font = font ?? Base,
            ForeColor = color ?? Palette.Text,
            Margin = margin ?? Padding.Empty,
        };

        public static Button MakeButton(string text, int width = 96) => new Button
        {
            Text = text,
            FlatStyle = FlatStyle.System,
            MinimumSize = new Size(S(width), S(28)),
            AutoSize = true,
            Margin = new Padding(0, 0, S(8), 0),
        };

        public static void SetCue(TextBox box, string cue)
        {
            if (box.IsHandleCreated)
                User32.SendMessage(box.Handle, User32.EM_SETCUEBANNER, (IntPtr)1, cue);
            else
                box.HandleCreated += (s, e) => User32.SendMessage(box.Handle, User32.EM_SETCUEBANNER, (IntPtr)1, cue);
        }

        /// <summary>Draws a 1px line along the given edge of a panel.</summary>
        public static void Rule(Control c, bool top)
        {
            c.Paint += (s, e) =>
            {
                int y = top ? 0 : c.Height - 1;
                using (var pen = new Pen(Palette.Line))
                    e.Graphics.DrawLine(pen, 0, y, c.Width, y);
            };
            c.Resize += (s, e) => c.Invalidate();
        }
    }

    internal sealed class StatusDot : Control
    {
        Color color = Palette.Stopped;

        public StatusDot()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public Color Color
        {
            get => color;
            set { color = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Icons.FillCircle(e.Graphics, color, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f));
        }
    }

    /// <summary>Flat white context menu instead of the default blue-gradient one.</summary>
    internal sealed class MenuColors : ProfessionalColorTable
    {
        static readonly Color Hover = Color.FromArgb(0xEA, 0xEE, 0xF2);

        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color MenuBorder => Palette.Line;
        public override Color ToolStripDropDownBackground => Color.White;
        public override Color ImageMarginGradientBegin => Color.White;
        public override Color ImageMarginGradientMiddle => Color.White;
        public override Color ImageMarginGradientEnd => Color.White;
        public override Color SeparatorDark => Palette.Line;
        public override Color SeparatorLight => Color.White;
        public override Color CheckBackground => Color.White;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Hover;
        public override Color ButtonSelectedBorder => Hover;

        public static ToolStripRenderer Renderer() => new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false };
    }
}
