using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 圆形球体的绘制，扁平风格，两种球面（Theme.BallStyle）：
    /// - 强调色：强调色填充（自上而下轻微变深），白字；
    /// - 中性：浅色模式白底、深色模式深灰底，细边框，天数用强调色，其余文字灰色。
    ///
    /// 内容先画成一整张方形图案（圆外也铺满底色），再乘上抗锯齿的圆形蒙版得到平滑圆边：
    /// GDI+ 的 SetClip / Form.Region 都是二值裁剪，边缘只会是硬阶梯。
    /// 得到的是未预乘的 32 位 ARGB 位图；GetHbitmap 会自行预乘，交给 UpdateLayeredWindow 正好。
    /// 所有字体与排版以 AppSettings.DefaultDiameter(60px) 为设计基准等比缩放。
    /// 自定义日期生效时，顶部显示具体目标日（MM-dd）；节日模式显示节日简称（前 3 个字）。
    /// </summary>
    public static class BallRenderer
    {
        public static readonly Color FillColor = Color.FromArgb(0, 122, 255);

        private const float DesignDiameter = AppSettings.DefaultDiameter;

        /// <summary>画好并裁成圆形的球面图（未预乘 ARGB），调用方负责释放。</summary>
        public static Bitmap CreateImage(int diameter, CountdownResult result, Theme theme)
        {
            Bitmap content = new Bitmap(diameter, diameter, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(content))
            {
                Render(g, diameter, result ?? CountdownResult.Empty(), theme);
            }
            ApplyCircleMask(content);
            return content;
        }

        public static void Render(Graphics g, int diameter, CountdownResult result, Theme theme)
        {
            float d = diameter;
            float s = d / DesignDiameter;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // 圆边一圈是半透明的，ClearType 的子像素渲染在透明背景上会出色边，用灰度抗锯齿。
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            bool accent = theme.BallStyle == BallStyle.Accent;
            Color top;
            Color bottom;
            Color title;
            Color number;
            Color sub;
            if (accent)
            {
                top = Theme.Blend(theme.Accent, Color.White, 0.10);
                bottom = Theme.Blend(theme.Accent, Color.Black, 0.20);
                title = Color.FromArgb(230, 255, 255, 255);
                number = Color.White;
                sub = Color.FromArgb(205, 255, 255, 255);
            }
            else if (theme.Dark)
            {
                top = Color.FromArgb(60, 60, 63);
                bottom = Color.FromArgb(42, 42, 45);
                title = theme.SecondaryLabel;
                number = theme.Accent;
                sub = theme.SecondaryLabel;
            }
            else
            {
                top = Color.White;
                bottom = Color.FromArgb(240, 240, 244);
                title = theme.SecondaryLabel;
                number = theme.Accent;
                sub = theme.SecondaryLabel;
            }

            using (LinearGradientBrush body = new LinearGradientBrush(
                new RectangleF(0f, 0f, d, d + 1f), top, bottom, LinearGradientMode.Vertical))
            {
                g.FillRectangle(body, 0f, 0f, d, d);
            }
            if (!accent)
            {
                // 中性球放在浅色桌面上也要看得出边界。
                Color ring = theme.Dark ? Color.FromArgb(84, 84, 88) : Color.FromArgb(206, 206, 212);
                using (Pen pen = new Pen(ring, Math.Max(1f, 1.1f * s)))
                {
                    float inset = 1.3f;
                    g.DrawEllipse(pen, inset, inset, d - inset * 2f, d - inset * 2f);
                }
            }

            string titleText = result.HasTarget ? TitleOf(result) : "--";
            string numberText = result.HasTarget ? result.NaturalDays.ToString(CultureInfo.InvariantCulture) : "--";
            string subText = result.HasTarget ? "工 " + result.Workdays.ToString(CultureInfo.InvariantCulture) : "--";

            using (StringFormat center = new StringFormat())
            using (Font titleFont = new Font(ThemeFonts.UiFamily, 7.6f * s, FontStyle.Regular))
            using (Font numberFont = new Font(ThemeFonts.NumberFamily, (numberText.Length >= 4 ? 15.5f : 19f) * s, FontStyle.Regular))
            using (Font subFont = new Font(ThemeFonts.UiFamily, 7.6f * s, FontStyle.Regular))
            {
                center.Alignment = StringAlignment.Center;
                center.LineAlignment = StringAlignment.Center;
                center.FormatFlags = StringFormatFlags.NoWrap;
                center.Trimming = StringTrimming.None;

                RectangleF titleRect = new RectangleF(3f * s, 6.5f * s, d - 6f * s, 13f * s);
                RectangleF numberRect = new RectangleF(0f, 17.5f * s, d, 26f * s);
                RectangleF subRect = new RectangleF(0f, 42.5f * s, d, 12f * s);

                DrawText(g, titleText, titleFont, title, titleRect, center, accent, s);
                DrawText(g, numberText, numberFont, number, numberRect, center, accent, s);
                DrawText(g, subText, subFont, sub, subRect, center, accent, s);
            }
        }

        /// <summary>强调色球面上加一层极淡的投影，浅色强调色（橙、绿）上的白字也清楚。</summary>
        private static void DrawText(Graphics g, string text, Font font, Color color,
                                     RectangleF rect, StringFormat format, bool shadow, float scale)
        {
            if (shadow)
            {
                using (SolidBrush back = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                {
                    g.DrawString(text, font, back, new RectangleF(rect.X, rect.Y + 0.6f * scale, rect.Width, rect.Height), format);
                }
            }
            using (SolidBrush face = new SolidBrush(color))
            {
                g.DrawString(text, font, face, rect, format);
            }
        }

        /// <summary>乘上抗锯齿圆形蒙版：alpha = 内容 alpha × 蒙版 alpha，RGB 不动（不预乘）。</summary>
        private static void ApplyCircleMask(Bitmap content)
        {
            int w = content.Width;
            int h = content.Height;
            using (Bitmap mask = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(mask))
                using (SolidBrush white = new SolidBrush(Color.White))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    // 四周各留 0.75px，给抗锯齿边缘留出落脚点，避免被位图边界切平。
                    g.FillEllipse(white, 0.75f, 0.75f, w - 1.5f, h - 1.5f);
                }

                Rectangle rect = new Rectangle(0, 0, w, h);
                BitmapData cd = content.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                BitmapData md = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int cStride = Math.Abs(cd.Stride);
                    int mStride = Math.Abs(md.Stride);
                    byte[] c = new byte[cStride * h];
                    byte[] m = new byte[mStride * h];
                    Marshal.Copy(cd.Scan0, c, 0, c.Length);
                    Marshal.Copy(md.Scan0, m, 0, m.Length);
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            int ci = y * cStride + x * 4 + 3;
                            c[ci] = (byte)(c[ci] * m[y * mStride + x * 4 + 3] / 255);
                        }
                    }
                    Marshal.Copy(c, 0, cd.Scan0, c.Length);
                }
                finally
                {
                    content.UnlockBits(cd);
                    mask.UnlockBits(md);
                }
            }
        }

        /// <summary>
        /// 自定义模式显示具体目标日：把完整的 yyyy-MM-dd 压成 MM-dd 放进小球顶部，
        /// 不走 ShortName 的三字截断（否则 11-22 会变成 11-）。
        /// 解析异常时退回节日简称，保证任何情况下都有可读标题。
        /// </summary>
        private static string TitleOf(CountdownResult result)
        {
            if (!result.IsCustom)
            {
                return ShortName(result.HolidayName);
            }
            DateTime date;
            if (DateTime.TryParseExact(result.TargetLabel, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                return date.ToString("MM-dd", CultureInfo.InvariantCulture);
            }
            return ShortName(result.HolidayName);
        }

        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "--";
            }
            if (name.Length <= 3)
            {
                return name;
            }
            return name.Substring(0, 3);
        }
    }
}
