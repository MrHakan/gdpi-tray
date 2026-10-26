using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GdpiTray
{
    internal static class Palette
    {
        public static readonly Color Active = Color.FromArgb(0x1A, 0x7F, 0x37);
        public static readonly Color Stopped = Color.FromArgb(0x8C, 0x95, 0x9F);
        public static readonly Color Error = Color.FromArgb(0xCF, 0x22, 0x2E);
        public static readonly Color Brand = Color.FromArgb(0x24, 0x29, 0x2F);
        public static readonly Color Text = Color.FromArgb(0x1F, 0x23, 0x28);
        public static readonly Color Muted = Color.FromArgb(0x59, 0x63, 0x6E);
        public static readonly Color Line = Color.FromArgb(0xD8, 0xDE, 0xE4);
        public static readonly Color Link = Color.FromArgb(0x09, 0x69, 0xDA);
        public static readonly Color Surface = Color.FromArgb(0xF6, 0xF8, 0xFA);
    }

    internal static class Icons
    {
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        /// <summary>Rounded tile with a "G"; the tile color carries the status in the tray.</summary>
        public static void DrawTile(Graphics g, int size, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float inset = size <= 20 ? 0.5f : size * 0.04f;
            var rect = new RectangleF(inset, inset, size - 2 * inset, size - 2 * inset);
            using (GraphicsPath tile = RoundedRect(rect, size * 0.24f))
            using (var fill = new SolidBrush(color))
                g.FillPath(fill, tile);

            using (var glyph = new GraphicsPath())
            using (var family = new FontFamily("Segoe UI"))
            {
                glyph.AddString("G", family, (int)FontStyle.Bold, size * 0.78f, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF b = glyph.GetBounds();
                using (var m = new Matrix())
                {
                    m.Translate(rect.X + (rect.Width - b.Width) / 2f - b.X, rect.Y + (rect.Height - b.Height) / 2f - b.Y);
                    glyph.Transform(m);
                }
                g.FillPath(Brushes.White, glyph);
            }
        }

        public static Bitmap Tile(int size, Color color)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
                DrawTile(g, size, color);
            return bmp;
        }

        public static Icon TileIcon(int size, Color color)
        {
            using (Bitmap bmp = Tile(size, color))
            {
                IntPtr h = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(h).Clone();
                }
                finally
                {
                    DestroyIcon(h);
                }
            }
        }

        public static void FillCircle(Graphics g, Color color, RectangleF r)
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(color))
                g.FillEllipse(b, r);
            g.SmoothingMode = old;
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>Small shell icons of executables, cached by path.</summary>
    internal static class ShellIcons
    {
        const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static Bitmap generic;

        /// <summary>Icon of the file as a bitmap, or null when there is none.</summary>
        public static Bitmap Get(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            if (!cache.TryGetValue(path, out Bitmap bmp))
                cache[path] = bmp = Load(path, 0, 0);
            return bmp;
        }

        /// <summary>The shell's icon for .exe files, for apps whose file is not known yet.</summary>
        public static Bitmap GenericExe() => generic ?? (generic = Load(".exe", FILE_ATTRIBUTE_NORMAL, SHGFI_USEFILEATTRIBUTES));

        const uint SHGFI_USEFILEATTRIBUTES = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

        static Bitmap Load(string path, uint attributes, uint flags)
        {
            var info = new SHFILEINFO();
            if (SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf(info), SHGFI_ICON | SHGFI_SMALLICON | flags) == IntPtr.Zero || info.hIcon == IntPtr.Zero)
                return null;
            try
            {
                using (Icon icon = Icon.FromHandle(info.hIcon))
                    return icon.ToBitmap();
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
    }
}
