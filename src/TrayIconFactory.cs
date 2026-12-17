using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace WirelessBatteryTray
{
    internal static class TrayIconFactory
    {
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>
        /// One compact ring icon per device: the outer progress ring is the battery level
        /// (starting at 12 o'clock, clockwise), and the centre is a simplified device glyph.
        /// The ring fills almost the whole tray slot, and is drawn at 4x then downsampled so
        /// the round ends and thin arcs stay smooth at 28px and 16px.
        /// </summary>
        public static Icon Create(DeviceKind kind, int? percent, bool live, bool charging, bool dark)
        {
            return CreateCore(delegate(Graphics g)
            {
                // Nearly the full 16-unit canvas: a slightly thicker, larger, rounder ring.
                RectangleF ring = new RectangleF(1.05f, 1.05f, 13.9f, 13.9f);
                const float stroke = 2.08f;
                Color track = dark ? Color.FromArgb(220, 91, 104, 126) : Color.FromArgb(215, 173, 187, 207);
                Color glyph = dark ? Color.FromArgb(233, 239, 249) : Color.FromArgb(44, 56, 78);

                using (Pen trackPen = new Pen(track, stroke))
                {
                    trackPen.StartCap = LineCap.Round;
                    trackPen.EndCap = LineCap.Round;
                    g.DrawEllipse(trackPen, ring);
                }
                if (percent.HasValue && percent.Value > 0)
                {
                    using (Pen levelPen = new Pen(ColorFor(percent, live, charging), stroke))
                    {
                        levelPen.StartCap = LineCap.Round;
                        levelPen.EndCap = LineCap.Round;
                        if (percent.Value >= 100) g.DrawEllipse(levelPen, ring);
                        else g.DrawArc(levelPen, ring, -90f, 360f * percent.Value / 100f);
                    }
                }

                // The ring is the percentage display; the centre stays a pure device glyph.
                const float glyphSize = 9.5f;
                DrawSimpleDevice(g, new RectangleF(
                    (16f - glyphSize) / 2f, (16f - glyphSize) / 2f, glyphSize, glyphSize), kind, glyph);
            });
        }

        /// <summary>Shown when no supported devices are present so the panel is still reachable.</summary>
        public static Icon CreateFallback()
        {
            return CreateCore(delegate(Graphics g)
            {
                VectorIcons.DrawAppGlyph(g, new RectangleF(0.35f, 0.35f, 15.3f, 15.3f), false);
            });
        }

        /// <summary>
        /// Tray-sized glyphs are deliberately simpler and bolder than the detailed panel icons:
        /// a mouse is a capsule plus one wheel, a keyboard has two rows of larger symbols,
        /// a headset is an arch plus solid earcups, and a gamepad is a body plus d-pad and button.
        /// Coordinates use the same 24-unit grid as VectorIcons so sizes stay comparable.
        /// </summary>
        private static void DrawSimpleDevice(Graphics g, RectangleF rect, DeviceKind kind, Color color)
        {
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(rect.X, rect.Y);
                g.ScaleTransform(rect.Width / 24f, rect.Height / 24f);
                using (Pen pen = new Pen(color, 1.95f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    switch (kind)
                    {
                        case DeviceKind.Mouse:
                            using (GraphicsPath body = GraphicsUtil.RoundedRect(new RectangleF(7.1f, 2.2f, 9.8f, 19.5f), 4.9f))
                                g.DrawPath(pen, body);
                            using (SolidBrush wheel = new SolidBrush(color))
                                GraphicsUtil.FillRounded(g, color, new RectangleF(11.15f, 5.45f, 1.7f, 4.6f), 0.85f);
                            break;
                        case DeviceKind.Keyboard:
                            GraphicsUtil.DrawRounded(g, color, 1.95f, new RectangleF(1.8f, 5.4f, 20.4f, 13.2f), 2.8f);
                            for (int i = 0; i < 4; i++)
                                GraphicsUtil.FillRounded(g, color, new RectangleF(5.0f + i * 4.0f, 8.1f, 2.0f, 2.0f), 0.55f);
                            GraphicsUtil.FillRounded(g, color, new RectangleF(5.0f, 12.0f, 2.0f, 2.0f), 0.55f);
                            GraphicsUtil.FillRounded(g, color, new RectangleF(8.0f, 12.0f, 8.0f, 2.0f), 0.8f);
                            GraphicsUtil.FillRounded(g, color, new RectangleF(17.0f, 12.0f, 2.0f, 2.0f), 0.55f);
                            break;
                        case DeviceKind.Headset:
                            g.DrawArc(pen, 4.2f, 3.2f, 15.6f, 16.4f, 180f, 180f);
                            GraphicsUtil.FillRounded(g, color, new RectangleF(3.0f, 10.7f, 4.2f, 8.8f), 2.0f);
                            GraphicsUtil.FillRounded(g, color, new RectangleF(16.8f, 10.7f, 4.2f, 8.8f), 2.0f);
                            break;
                        case DeviceKind.Gamepad:
                            GraphicsUtil.DrawRounded(g, color, 1.95f, new RectangleF(1.6f, 7.1f, 20.8f, 10.4f), 5.0f);
                            using (SolidBrush pad = new SolidBrush(color))
                            {
                                GraphicsUtil.FillRounded(g, color, new RectangleF(5.2f, 11.2f, 4.4f, 1.6f), 0.7f);
                                GraphicsUtil.FillRounded(g, color, new RectangleF(6.6f, 9.8f, 1.6f, 4.4f), 0.7f);
                                g.FillEllipse(pad, 15.0f, 10.6f, 2.2f, 2.2f);
                            }
                            break;
                        default:
                            GraphicsUtil.DrawRounded(g, color, 1.95f, new RectangleF(4.5f, 7.0f, 14.0f, 10.0f), 2.2f);
                            using (SolidBrush plug = new SolidBrush(color))
                                GraphicsUtil.FillRounded(g, color, new RectangleF(19.0f, 10.1f, 2.6f, 3.8f), 0.9f);
                            break;
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static Icon CreateCore(Action<Graphics> paint)
        {
            int size = Math.Max(16, GetSystemMetrics(49)); // SM_CXSMICON
            const int factor = 4;
            int large = size * factor;
            using (Bitmap bitmap = new Bitmap(large, large, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.ScaleTransform(large / 16f, large / 16f);
                    paint(g);
                }

                using (Bitmap small = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.Clear(Color.Transparent);
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.DrawImage(bitmap, new Rectangle(0, 0, size, size), 0, 0, large, large, GraphicsUnit.Pixel);
                    }
                    IntPtr hIcon = small.GetHicon();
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
        }

        private static Color ColorFor(int? percent, bool live, bool charging)
        {
            if (!percent.HasValue || !live) return Color.FromArgb(123, 136, 156);
            if (charging) return Color.FromArgb(47, 109, 246);
            if (percent.Value < 20) return Color.FromArgb(223, 60, 60);
            if (percent.Value < 50) return Color.FromArgb(222, 144, 16);
            return Color.FromArgb(18, 160, 108);
        }
    }
}
