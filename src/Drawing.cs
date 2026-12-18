using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

namespace WirelessBatteryTray
{
    internal sealed class UiTheme
    {
        public bool IsDark;
        public Color WindowBg;
        public Color WindowBorder;
        public Color CardBg;
        public Color CardBorder;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color TextMuted;
        public Color Divider;
        public Color Accent;
        public Color AccentHover;
        public Color AccentSoft;
        public Color HoverBg;
        public Color Track;
        public Color ButtonDisabledBg;
        public Color ButtonDisabledText;
        public Color Success;
        public Color Warning;
        public Color Danger;
        public Color IconTileNeutral;

        private static readonly Color LightMouse = Color.FromArgb(103, 87, 243);
        private static readonly Color LightKeyboard = Color.FromArgb(39, 116, 238);
        private static readonly Color LightHeadset = Color.FromArgb(12, 150, 148);
        private static readonly Color LightGamepad = Color.FromArgb(210, 127, 22);
        private static readonly Color LightOther = Color.FromArgb(100, 113, 133);

        private static readonly Color DarkMouse = Color.FromArgb(160, 148, 255);
        private static readonly Color DarkKeyboard = Color.FromArgb(108, 164, 255);
        private static readonly Color DarkHeadset = Color.FromArgb(73, 205, 197);
        private static readonly Color DarkGamepad = Color.FromArgb(244, 176, 86);
        private static readonly Color DarkOther = Color.FromArgb(163, 177, 199);

        public static UiTheme Current
        {
            get
            {
                bool light = true;
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                    {
                        if (key != null)
                        {
                            object value = key.GetValue("AppsUseLightTheme");
                            if (value is int) light = (int)value != 0;
                        }
                    }
                }
                catch { light = true; }
                return light ? CreateLight() : CreateDark();
            }
        }

        private static UiTheme CreateLight()
        {
            UiTheme t = new UiTheme();
            t.IsDark = false;
            t.WindowBg = Color.FromArgb(246, 248, 252);
            t.WindowBorder = Color.FromArgb(217, 225, 237);
            t.CardBg = Color.White;
            t.CardBorder = Color.FromArgb(226, 233, 243);
            t.TextPrimary = Color.FromArgb(23, 32, 51);
            t.TextSecondary = Color.FromArgb(79, 95, 119);
            t.TextMuted = Color.FromArgb(137, 150, 170);
            t.Divider = Color.FromArgb(226, 233, 243);
            t.Accent = Color.FromArgb(47, 109, 246);
            t.AccentHover = Color.FromArgb(33, 91, 224);
            t.AccentSoft = Color.FromArgb(232, 240, 255);
            t.HoverBg = Color.FromArgb(236, 242, 250);
            t.Track = Color.FromArgb(231, 237, 246);
            t.ButtonDisabledBg = Color.FromArgb(225, 232, 243);
            t.ButtonDisabledText = Color.FromArgb(132, 146, 166);
            t.Success = Color.FromArgb(19, 158, 106);
            t.Warning = Color.FromArgb(224, 142, 12);
            t.Danger = Color.FromArgb(224, 62, 62);
            t.IconTileNeutral = Color.FromArgb(237, 242, 249);
            return t;
        }

        private static UiTheme CreateDark()
        {
            UiTheme t = new UiTheme();
            t.IsDark = true;
            t.WindowBg = Color.FromArgb(23, 26, 33);
            t.WindowBorder = Color.FromArgb(48, 56, 71);
            t.CardBg = Color.FromArgb(32, 36, 45);
            t.CardBorder = Color.FromArgb(47, 54, 68);
            t.TextPrimary = Color.FromArgb(242, 245, 250);
            t.TextSecondary = Color.FromArgb(159, 171, 190);
            t.TextMuted = Color.FromArgb(109, 122, 143);
            t.Divider = Color.FromArgb(45, 52, 65);
            t.Accent = Color.FromArgb(91, 140, 255);
            t.AccentHover = Color.FromArgb(120, 162, 255);
            t.AccentSoft = Color.FromArgb(36, 54, 91);
            t.HoverBg = Color.FromArgb(41, 47, 59);
            t.Track = Color.FromArgb(50, 58, 73);
            t.ButtonDisabledBg = Color.FromArgb(45, 52, 66);
            t.ButtonDisabledText = Color.FromArgb(113, 127, 148);
            t.Success = Color.FromArgb(54, 197, 144);
            t.Warning = Color.FromArgb(242, 181, 68);
            t.Danger = Color.FromArgb(255, 107, 107);
            t.IconTileNeutral = Color.FromArgb(42, 48, 60);
            return t;
        }

        public Color KindColor(DeviceKind kind)
        {
            switch (kind)
            {
                case DeviceKind.Mouse: return IsDark ? DarkMouse : LightMouse;
                case DeviceKind.Keyboard: return IsDark ? DarkKeyboard : LightKeyboard;
                case DeviceKind.Headset: return IsDark ? DarkHeadset : LightHeadset;
                case DeviceKind.Gamepad: return IsDark ? DarkGamepad : LightGamepad;
                default: return IsDark ? DarkOther : LightOther;
            }
        }

        public Color KindTile(DeviceKind kind, bool active)
        {
            if (!active) return IconTileNeutral;
            Color baseColor = IsDark ? CardBg : Color.White;
            return GraphicsUtil.Blend(baseColor, KindColor(kind), IsDark ? 0.22 : 0.12);
        }

        public Color LevelColor(int? percent, bool live)
        {
            if (!live || !percent.HasValue) return TextMuted;
            if (percent.Value < 20) return Danger;
            if (percent.Value < 50) return Warning;
            return Success;
        }
    }

    internal static class GraphicsUtil
    {
        public static Color Blend(Color a, Color b, double amount)
        {
            amount = Math.Max(0.0, Math.Min(1.0, amount));
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * amount),
                (int)Math.Round(a.R + (b.R - a.R) * amount),
                (int)Math.Round(a.G + (b.G - a.G) * amount),
                (int)Math.Round(a.B + (b.B - a.B) * amount));
        }

        public static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), color.R, color.G, color.B);
        }

        public static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }
            float diameter = Math.Min(Math.Min(rect.Width, rect.Height), radius * 2f);
            if (diameter <= 0.01f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float arc = diameter / 2f;
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRounded(Graphics g, Color color, RectangleF rect, float radius)
        {
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRounded(Graphics g, Color color, float width, RectangleF rect, float radius)
        {
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (Pen pen = new Pen(color, width))
            {
                g.DrawPath(pen, path);
            }
        }

        /// <summary>
        /// A soft glass edge: brighter at the top, fading almost completely around the sides
        /// and bottom. Avoids the hard 1px outline that makes the rounded corners look drawn.
        /// </summary>
        public static void DrawGlassEdge(Graphics g, RectangleF rect, float radius, bool dark)
        {
            Color top = dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255);
            Color bottom = dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255);
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (LinearGradientBrush brush = new LinearGradientBrush(
                new PointF(rect.Left, rect.Top), new PointF(rect.Left, rect.Bottom), top, bottom))
            using (Pen pen = new Pen(brush, 1f))
            {
                g.DrawPath(pen, path);
            }
        }

        public static void DrawPill(Graphics g, Color color, RectangleF rect)
        {
            FillRounded(g, color, rect, rect.Height / 2f);
        }
    }

    /// <summary>All icons are drawn as vectors so they stay crisp at every DPI and need no image assets.</summary>
    internal static class VectorIcons
    {
        public static void DrawAppGlyph(Graphics g, RectangleF rect, bool muted)
        {
            Color c1 = muted ? Color.FromArgb(123, 137, 159) : Color.FromArgb(48, 116, 255);
            Color c2 = muted ? Color.FromArgb(151, 164, 185) : Color.FromArgb(17, 164, 170);
            using (GraphicsPath tile = GraphicsUtil.RoundedRect(rect, rect.Width * 0.225f))
            using (LinearGradientBrush gradient = new LinearGradientBrush(rect, c1, c2, 55f))
            {
                g.FillPath(gradient, tile);
            }

            // Miniature version of the application icon: battery + bolt.
            float x = rect.X;
            float y = rect.Y;
            float w = rect.Width;
            float h = rect.Height;
            RectangleF battery = new RectangleF(x + w * 0.165f, y + h * 0.30f, w * 0.565f, h * 0.40f);
            float stroke = Math.Max(1.35f, w * 0.055f);
            GraphicsUtil.DrawRounded(g, Color.White, stroke, battery, w * 0.075f);
            RectangleF nub = new RectangleF(battery.Right + w * 0.035f, battery.Top + battery.Height * 0.27f,
                w * 0.075f, battery.Height * 0.46f);
            GraphicsUtil.FillRounded(g, Color.White, nub, w * 0.03f);
            RectangleF fill = new RectangleF(battery.X + stroke * 1.2f, battery.Y + stroke * 1.2f,
                (battery.Width - stroke * 2.4f) * 0.72f, battery.Height - stroke * 2.4f);
            GraphicsUtil.FillRounded(g, Color.White, fill, w * 0.028f);
            PointF[] bolt =
            {
                new PointF(x + w * 0.50f, y + h * 0.345f),
                new PointF(x + w * 0.405f, y + h * 0.525f),
                new PointF(x + w * 0.495f, y + h * 0.525f),
                new PointF(x + w * 0.45f, y + h * 0.665f),
                new PointF(x + w * 0.595f, y + h * 0.475f),
                new PointF(x + w * 0.505f, y + h * 0.475f)
            };
            using (SolidBrush boltBrush = new SolidBrush(muted ? Color.FromArgb(130, 143, 163) : Color.FromArgb(34, 107, 222)))
            {
                g.FillPolygon(boltBrush, bolt);
            }
        }

        public static void DrawDeviceIcon(Graphics g, RectangleF rect, DeviceKind kind, Color color)
        {
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(rect.X, rect.Y);
                g.ScaleTransform(rect.Width / 24f, rect.Height / 24f);
                using (Pen pen = new Pen(color, 1.75f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    switch (kind)
                    {
                        case DeviceKind.Mouse:
                            DrawMouse(g, pen, color);
                            break;
                        case DeviceKind.Keyboard:
                            DrawKeyboard(g, pen, color);
                            break;
                        case DeviceKind.Headset:
                            DrawHeadset(g, pen, color);
                            break;
                        case DeviceKind.Gamepad:
                            DrawGamepad(g, pen, color);
                            break;
                        default:
                            DrawGeneric(g, pen, color);
                            break;
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static void DrawMouse(Graphics g, Pen pen, Color color)
        {
            using (GraphicsPath body = GraphicsUtil.RoundedRect(new RectangleF(7f, 2.7f, 10f, 18.6f), 5f))
            {
                g.DrawPath(pen, body);
            }
            g.DrawLine(pen, 12f, 3.2f, 12f, 9.6f);
            using (SolidBrush brush = new SolidBrush(color))
            {
                GraphicsUtil.FillRounded(g, Color.White, new RectangleF(10.8f, 6.5f, 2.4f, 3.8f), 1.2f);
                using (GraphicsPath wheel = GraphicsUtil.RoundedRect(new RectangleF(11.15f, 6.8f, 1.7f, 3.1f), 0.85f))
                {
                    g.FillPath(brush, wheel);
                }
            }
        }

        private static void DrawKeyboard(Graphics g, Pen pen, Color color)
        {
            GraphicsUtil.DrawRounded(g, color, 1.75f, new RectangleF(2.2f, 5.8f, 19.6f, 12.4f), 2.5f);
            using (SolidBrush brush = new SolidBrush(color))
            {
                for (int row = 0; row < 2; row++)
                {
                    for (int col = 0; col < 4; col++)
                    {
                        float kx = 5.1f + col * 2.45f + (row == 1 ? 1.2f : 0f);
                        float ky = 8.2f + row * 2.6f;
                        GraphicsUtil.FillRounded(g, color, new RectangleF(kx, ky, 1.55f, 1.55f), 0.4f);
                    }
                }
                GraphicsUtil.FillRounded(g, color, new RectangleF(16.0f, 10.8f, 2.4f, 1.55f), 0.45f);
                GraphicsUtil.FillRounded(g, color, new RectangleF(7.2f, 13.3f, 7.7f, 1.55f), 0.5f);
                GraphicsUtil.FillRounded(g, color, new RectangleF(16.0f, 13.3f, 2.4f, 1.55f), 0.45f);
            }
        }

        private static void DrawHeadset(Graphics g, Pen pen, Color color)
        {
            g.DrawArc(pen, 3.6f, 3.0f, 16.8f, 17.5f, 180, 180);
            GraphicsUtil.DrawRounded(g, color, 1.75f, new RectangleF(2.4f, 10.7f, 4.4f, 9.1f), 2.0f);
            GraphicsUtil.DrawRounded(g, color, 1.75f, new RectangleF(17.2f, 10.7f, 4.4f, 9.1f), 2.0f);
        }

        private static void DrawGamepad(Graphics g, Pen pen, Color color)
        {
            GraphicsUtil.DrawRounded(g, color, 1.75f, new RectangleF(2.0f, 7.0f, 20.0f, 10.6f), 5.2f);
            using (SolidBrush brush = new SolidBrush(color))
            {
                GraphicsUtil.FillRounded(g, color, new RectangleF(5.4f, 11.25f, 4.2f, 1.5f), 0.6f);
                GraphicsUtil.FillRounded(g, color, new RectangleF(6.75f, 9.9f, 1.5f, 4.2f), 0.6f);
                g.FillEllipse(brush, 15.2f, 10.5f, 1.8f, 1.8f);
                g.FillEllipse(brush, 17.8f, 12.1f, 1.8f, 1.8f);
            }
        }

        private static void DrawGeneric(Graphics g, Pen pen, Color color)
        {
            GraphicsUtil.DrawRounded(g, color, 1.75f, new RectangleF(5.0f, 7.0f, 13.5f, 10.0f), 2.0f);
            using (SolidBrush brush = new SolidBrush(color))
            {
                GraphicsUtil.FillRounded(g, color, new RectangleF(19.1f, 10.0f, 2.4f, 4.0f), 0.8f);
                PointF[] bolt =
                {
                    new PointF(12.9f, 7.7f), new PointF(9.6f, 12.5f), new PointF(12.0f, 12.5f),
                    new PointF(11.0f, 16.3f), new PointF(14.6f, 11.3f), new PointF(12.1f, 11.3f)
                };
                g.FillPolygon(brush, bolt);
            }
        }

        public static void DrawRefresh(Graphics g, float centerX, float centerY, float radius,
            float angleDegrees, Color color, float thickness)
        {
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(centerX, centerY);
                g.RotateTransform(angleDegrees);
                using (Pen pen = new Pen(color, thickness))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, -radius, -radius, radius * 2f, radius * 2f, -52f, 280f);
                }
                // Arrow head at the clockwise end of the arc (~228 degrees).
                double rad = 228.0 * Math.PI / 180.0;
                float px = (float)(Math.Cos(rad) * radius);
                float py = (float)(Math.Sin(rad) * radius);
                float tx = (float)(-Math.Sin(rad));
                float ty = (float)(Math.Cos(rad));
                float nx = (float)Math.Cos(rad);
                float ny = (float)Math.Sin(rad);
                float head = Math.Max(2.6f, radius * 0.80f);
                float half = Math.Max(1.7f, radius * 0.52f);
                PointF tip = new PointF(px + tx * head, py + ty * head);
                PointF left = new PointF(px + nx * half, py + ny * half);
                PointF right = new PointF(px - nx * half, py - ny * half);
                using (SolidBrush brush = new SolidBrush(color))
                {
                    g.FillPolygon(brush, new PointF[] { tip, left, right });
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        public static void DrawClose(Graphics g, RectangleF rect, Color color, float thickness)
        {
            float inset = rect.Width * 0.32f;
            using (Pen pen = new Pen(color, thickness))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, rect.Left + inset, rect.Top + inset, rect.Right - inset, rect.Bottom - inset);
                g.DrawLine(pen, rect.Right - inset, rect.Top + inset, rect.Left + inset, rect.Bottom - inset);
            }
        }

        public static void DrawGear(Graphics g, RectangleF rect, Color color, float thickness)
        {
            GraphicsState state = g.Save();
            try
            {
                float unit = rect.Width / 26f;
                g.TranslateTransform(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
                g.ScaleTransform(unit, unit);
                using (Pen pen = new Pen(color, thickness / unit))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    for (int i = 0; i < 8; i++)
                    {
                        GraphicsState tooth = g.Save();
                        try
                        {
                            g.RotateTransform(i * 45f);
                            g.DrawLine(pen, 0f, -7.7f, 0f, -10.4f);
                        }
                        finally { g.Restore(tooth); }
                    }
                    g.DrawEllipse(pen, -6.2f, -6.2f, 12.4f, 12.4f);
                }
                using (SolidBrush hole = new SolidBrush(color))
                    g.FillEllipse(hole, -1.8f, -1.8f, 3.6f, 3.6f);
            }
            finally
            {
                g.Restore(state);
            }
        }
    }
}
