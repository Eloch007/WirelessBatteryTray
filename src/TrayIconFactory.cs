using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace WirelessBatteryTray
{
    internal static class TrayIconFactory
    {
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon Create(int? percent, bool live, bool charging, bool showNumber)
        {
            int size = Math.Max(16, GetSystemMetrics(49)); // SM_CXSMICON
            using (Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.ScaleTransform(size / 16f, size / 16f);
                    if (showNumber) DrawNumberIcon(g, percent, live);
                    else DrawBatteryIcon(g, percent, live);
                }
                IntPtr hIcon = bitmap.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static Color ColorFor(int? percent, bool live)
        {
            if (!percent.HasValue || !live) return Color.FromArgb(123, 136, 156);
            if (percent.Value < 20) return Color.FromArgb(223, 60, 60);
            if (percent.Value < 50) return Color.FromArgb(222, 144, 16);
            return Color.FromArgb(18, 160, 108);
        }

        private static void DrawNumberIcon(Graphics g, int? percent, bool live)
        {
            Color bg = ColorFor(percent, live);
            using (GraphicsPath body = GraphicsUtil.RoundedRect(new RectangleF(0.4f, 1.7f, 12.9f, 12.6f), 3.2f))
            using (SolidBrush brush = new SolidBrush(bg))
            {
                g.FillPath(brush, body);
            }
            GraphicsUtil.FillRounded(g, bg, new RectangleF(13.1f, 5.25f, 2.45f, 5.5f), 1.15f);

            if (!percent.HasValue)
            {
                using (Pen dash = new Pen(Color.White, 1.55f))
                {
                    dash.StartCap = LineCap.Round;
                    dash.EndCap = LineCap.Round;
                    g.DrawLine(dash, 4.6f, 8.0f, 9.1f, 8.0f);
                }
                return;
            }

            string text = percent.Value.ToString(CultureInfo.InvariantCulture);
            float fontSize = text.Length == 1 ? 11.0f : (text.Length == 2 ? 9.35f : 7.65f);
            using (StringFormat format = new StringFormat(StringFormatFlags.NoWrap))
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                SizeF measured;
                using (Font measureFont = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    measured = g.MeasureString(text, measureFont, new PointF(0, 0), format);
                }
                float drawSize = fontSize;
                if (measured.Width > 11.5f || measured.Height > 12.5f)
                {
                    float scale = Math.Min(11.5f / Math.Max(1f, measured.Width),
                        12.5f / Math.Max(1f, measured.Height));
                    drawSize = Math.Max(5.8f, fontSize * scale);
                }
                using (Font font = new Font("Segoe UI", drawSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush white = new SolidBrush(Color.White))
                {
                    g.DrawString(text, font, white, new RectangleF(0.4f, 1.55f, 12.9f, 12.6f), format);
                }
            }
        }

        private static void DrawBatteryIcon(Graphics g, int? percent, bool live)
        {
            Color color = ColorFor(percent, live);
            RectangleF outline = new RectangleF(0.8f, 2.2f, 12.0f, 11.6f);
            GraphicsUtil.DrawRounded(g, color, 1.55f, outline, 2.7f);
            GraphicsUtil.FillRounded(g, color, new RectangleF(13.05f, 5.55f, 2.25f, 4.9f), 1.0f);
            if (!percent.HasValue) return;
            RectangleF interior = new RectangleF(2.55f, 3.95f, 8.5f, 8.1f);
            if (!live)
            {
                // A dim outline alone: the cached value is intentionally not drawn as if live.
                using (GraphicsPath path = GraphicsUtil.RoundedRect(interior, 2.0f))
                using (Pen pen = new Pen(Color.FromArgb(100, color.R, color.G, color.B), 0.9f))
                {
                    g.DrawPath(pen, path);
                }
                return;
            }
            float fraction = Math.Max(0f, Math.Min(1f, percent.Value / 100f));
            if (fraction <= 0f) return;
            float width = Math.Max(2.0f, interior.Width * fraction);
            GraphicsUtil.FillRounded(g, color, new RectangleF(interior.X, interior.Y, width, interior.Height), 1.65f);
        }
    }
}
