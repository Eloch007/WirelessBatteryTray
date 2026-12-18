using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace WirelessBatteryTray
{
    /// <summary>Shared glass-surface work for the battery panel and settings view.</summary>
    internal static class BackdropEffects
    {
        public static Bitmap Blur(Bitmap source, int radius)
        {
            int w = source.Width, h = source.Height, count = w * h;
            Rectangle all = new Rectangle(0, 0, w, h);
            int[] pixels = new int[count];
            BitmapData data = source.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, pixels, 0, count); }
            finally { source.UnlockBits(data); }

            int[] temp = new int[count];
            for (int pass = 0; pass < 5; pass++)
            {
                BlurHorizontal(pixels, temp, w, h, radius);
                BlurVertical(temp, pixels, w, h, radius);
            }

            Bitmap blurred = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            BitmapData outData = blurred.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels, 0, outData.Scan0, count); }
            finally { blurred.UnlockBits(outData); }
            return blurred;
        }

        // Separable box-blur passes are a fast, smooth approximation of a Gaussian blur.
        private static void BlurHorizontal(int[] src, int[] dst, int w, int h, int r)
        {
            int window = r * 2 + 1;
            Parallel.For(0, h, y =>
            {
                int row = y * w, sa = 0, sr = 0, sg = 0, sb = 0;
                for (int k = -r; k <= r; k++)
                {
                    int p = src[row + Math.Max(0, Math.Min(w - 1, k))];
                    sa += (p >> 24) & 255; sr += (p >> 16) & 255;
                    sg += (p >> 8) & 255; sb += p & 255;
                }
                for (int x = 0; x < w; x++)
                {
                    dst[row + x] = ((sa / window) << 24) | ((sr / window) << 16) |
                        ((sg / window) << 8) | (sb / window);
                    int outgoing = src[row + Math.Max(0, x - r)];
                    int incoming = src[row + Math.Min(w - 1, x + r + 1)];
                    sa += ((incoming >> 24) & 255) - ((outgoing >> 24) & 255);
                    sr += ((incoming >> 16) & 255) - ((outgoing >> 16) & 255);
                    sg += ((incoming >> 8) & 255) - ((outgoing >> 8) & 255);
                    sb += (incoming & 255) - (outgoing & 255);
                }
            });
        }

        private static void BlurVertical(int[] src, int[] dst, int w, int h, int r)
        {
            int window = r * 2 + 1;
            Parallel.For(0, w, x =>
            {
                int sa = 0, sr = 0, sg = 0, sb = 0;
                for (int k = -r; k <= r; k++)
                {
                    int p = src[Math.Max(0, Math.Min(h - 1, k)) * w + x];
                    sa += (p >> 24) & 255; sr += (p >> 16) & 255;
                    sg += (p >> 8) & 255; sb += p & 255;
                }
                for (int y = 0; y < h; y++)
                {
                    int index = y * w + x;
                    dst[index] = ((sa / window) << 24) | ((sr / window) << 16) |
                        ((sg / window) << 8) | (sb / window);
                    int outgoing = src[Math.Max(0, y - r) * w + x];
                    int incoming = src[Math.Min(h - 1, y + r + 1) * w + x];
                    sa += ((incoming >> 24) & 255) - ((outgoing >> 24) & 255);
                    sr += ((incoming >> 16) & 255) - ((outgoing >> 16) & 255);
                    sg += ((incoming >> 8) & 255) - ((outgoing >> 8) & 255);
                    sb += (incoming & 255) - (outgoing & 255);
                }
            });
        }

        public static Bitmap BuildRoundedMask(int width, int height, float radius)
        {
            Bitmap mask = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(mask))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (GraphicsPath shape = GraphicsUtil.RoundedRect(new RectangleF(0f, 0f, width, height), radius))
                using (SolidBrush white = new SolidBrush(Color.White))
                    g.FillPath(white, shape);
            }
            return mask;
        }

        /// <summary>Multiply the surface alpha by an antialiased rounded-rectangle mask.</summary>
        public static void ApplyRoundedMask(Bitmap surface, Bitmap roundedMask)
        {
            Rectangle all = new Rectangle(0, 0, surface.Width, surface.Height);
            BitmapData pixels = surface.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            BitmapData mask = roundedMask.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < all.Height; y++)
                {
                    IntPtr pRow = IntPtr.Add(pixels.Scan0, y * pixels.Stride);
                    IntPtr mRow = IntPtr.Add(mask.Scan0, y * mask.Stride);
                    for (int x = 0; x < all.Width; x++)
                    {
                        int a = (Marshal.ReadInt32(mRow, x * 4) >> 24) & 255;
                        if (a == 255) continue;
                        if (a == 0) { Marshal.WriteInt32(pRow, x * 4, 0); continue; }
                        int p = Marshal.ReadInt32(pRow, x * 4);
                        int b = ((p & 255) * a) / 255;
                        int g = (((p >> 8) & 255) * a) / 255;
                        int r = (((p >> 16) & 255) * a) / 255;
                        Marshal.WriteInt32(pRow, x * 4, (a << 24) | (r << 16) | (g << 8) | b);
                    }
                }
            }
            finally
            {
                surface.UnlockBits(pixels);
                roundedMask.UnlockBits(mask);
            }
        }
    }

    internal static class UiText
    {
        public static StringFormat MakeFormat(StringAlignment alignment)
        {
            StringFormat f = new StringFormat(StringFormatFlags.NoWrap);
            f.Alignment = alignment;
            f.LineAlignment = StringAlignment.Center;
            f.Trimming = StringTrimming.EllipsisCharacter;
            return f;
        }

        public static string PickFontFamily()
        {
            string[] candidates = { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" };
            foreach (string candidate in candidates)
            {
                try
                {
                    using (Font f = new Font(candidate, 12f, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        if (string.Equals(f.Name, candidate, StringComparison.OrdinalIgnoreCase)) return candidate;
                    }
                }
                catch { }
            }
            return "Segoe UI";
        }

        public static void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat format)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush brush = new SolidBrush(color)) g.DrawString(text, font, brush, rect, format);
        }
    }
}
