using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ScreenSubtitlePaddle
{
    /// <summary>把位图编码成 OpenAI 兼容接口能吃的 data URL。</summary>
    public static class ImageInput
    {
        /// <summary>过大就等比缩小，控制 token 与上传体积。</summary>
        public static string Encode(Bitmap bitmap, int maxWidth)
        {
            if (maxWidth <= 0)
            {
                maxWidth = 1280;
            }
            Bitmap work = bitmap;
            Bitmap resized = null;
            try
            {
                if (bitmap.Width > maxWidth)
                {
                    int h = Math.Max(1, (int)Math.Round(bitmap.Height * (double)maxWidth / bitmap.Width));
                    resized = new Bitmap(maxWidth, h, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(resized))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(bitmap, new Rectangle(0, 0, maxWidth, h));
                    }
                    work = resized;
                }
                using (MemoryStream ms = new MemoryStream())
                {
                    work.Save(ms, ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
                }
            }
            finally
            {
                if (resized != null)
                {
                    resized.Dispose();
                }
            }
        }

        /// <summary>给"测试翻译"用的一张测试卡：把目标语言写在图上。</summary>
        public static string TestCard(string text)
        {
            using (Bitmap bmp = new Bitmap(720, 140))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(255, 24, 30, 44));
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (Font font = new Font("Microsoft YaHei UI", 26F, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (SolidBrush brush = new SolidBrush(Color.White))
                    {
                        g.DrawString(text, font, brush, new PointF(18, 40));
                    }
                }
                return Encode(bmp, 720);
            }
        }
    }
}
