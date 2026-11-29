using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PaddleOcr
{
    /// <summary>紧凑排列的 BGR 三通道位图（每像素 3 字节，行间无 padding）。</summary>
    public sealed class BgrImage
    {
        public readonly int Width;
        public readonly int Height;
        public readonly byte[] Data;

        public BgrImage(int width, int height)
        {
            this.Width = width;
            this.Height = height;
            this.Data = new byte[width * height * 3];
        }

        public BgrImage(int width, int height, byte[] data)
        {
            this.Width = width;
            this.Height = height;
            this.Data = data;
        }

        public int Stride
        {
            get { return this.Width * 3; }
        }

        public BgrImage Clone()
        {
            byte[] copy = new byte[this.Data.Length];
            Buffer.BlockCopy(this.Data, 0, copy, 0, this.Data.Length);
            return new BgrImage(this.Width, this.Height, copy);
        }
    }

    public static class ImageOps
    {
        /// <summary>System.Drawing.Bitmap -> BGR 紧凑位图。任意像素格式都会被规整成 24bppRgb。</summary>
        public static BgrImage FromBitmap(Bitmap source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            Bitmap work = source;
            bool disposeWork = false;
            if (source.PixelFormat != PixelFormat.Format24bppRgb)
            {
                work = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
                using (Graphics g = Graphics.FromImage(work))
                {
                    g.Clear(Color.Black);
                    g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height));
                }
                disposeWork = true;
            }
            try
            {
                int width = work.Width;
                int height = work.Height;
                BgrImage result = new BgrImage(width, height);
                Rectangle rect = new Rectangle(0, 0, width, height);
                BitmapData bits = work.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int stride = bits.Stride;
                    byte[] row = new byte[Math.Abs(stride)];
                    for (int y = 0; y < height; y++)
                    {
                        IntPtr line = new IntPtr(bits.Scan0.ToInt64() + (long)y * stride);
                        Marshal.Copy(line, row, 0, row.Length);
                        Buffer.BlockCopy(row, 0, result.Data, y * width * 3, width * 3);
                    }
                }
                finally
                {
                    work.UnlockBits(bits);
                }
                return result;
            }
            finally
            {
                if (disposeWork)
                {
                    work.Dispose();
                }
            }
        }

        /// <summary>BGR 紧凑位图 -> 24bppRgb Bitmap（用于调试输出）。</summary>
        public static Bitmap ToBitmap(BgrImage image)
        {
            Bitmap bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb);
            Rectangle rect = new Rectangle(0, 0, image.Width, image.Height);
            BitmapData bits = bitmap.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = bits.Stride;
                byte[] row = new byte[Math.Abs(stride)];
                for (int y = 0; y < image.Height; y++)
                {
                    Buffer.BlockCopy(image.Data, y * image.Width * 3, row, 0, image.Width * 3);
                    Marshal.Copy(row, 0, new IntPtr(bits.Scan0.ToInt64() + (long)y * stride), row.Length);
                }
            }
            finally
            {
                bitmap.UnlockBits(bits);
            }
            return bitmap;
        }

        /// <summary>双线性缩放（对齐 OpenCV INTER_LINEAR 的像素中心约定）。</summary>
        public static BgrImage Resize(BgrImage source, int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException("width");
            }
            BgrImage result = new BgrImage(width, height);
            double scaleX = (double)source.Width / width;
            double scaleY = (double)source.Height / height;
            byte[] src = source.Data;
            byte[] dst = result.Data;
            int srcW = source.Width;
            int srcH = source.Height;
            for (int y = 0; y < height; y++)
            {
                double fy = (y + 0.5) * scaleY - 0.5;
                if (fy < 0) { fy = 0; }
                if (fy > srcH - 1) { fy = srcH - 1; }
                int y0 = (int)Math.Floor(fy);
                int y1 = y0 + 1 < srcH ? y0 + 1 : y0;
                double wy = fy - y0;
                int rowBase = y * width * 3;
                for (int x = 0; x < width; x++)
                {
                    double fx = (x + 0.5) * scaleX - 0.5;
                    if (fx < 0) { fx = 0; }
                    if (fx > srcW - 1) { fx = srcW - 1; }
                    int x0 = (int)Math.Floor(fx);
                    int x1 = x0 + 1 < srcW ? x0 + 1 : x0;
                    double wx = fx - x0;
                    int i00 = (y0 * srcW + x0) * 3;
                    int i01 = (y0 * srcW + x1) * 3;
                    int i10 = (y1 * srcW + x0) * 3;
                    int i11 = (y1 * srcW + x1) * 3;
                    int o = rowBase + x * 3;
                    for (int c = 0; c < 3; c++)
                    {
                        double top = src[i00 + c] * (1 - wx) + src[i01 + c] * wx;
                        double bottom = src[i10 + c] * (1 - wx) + src[i11 + c] * wx;
                        double value = top * (1 - wy) + bottom * wy;
                        int rounded = (int)(value + 0.5);
                        if (rounded < 0) { rounded = 0; }
                        if (rounded > 255) { rounded = 255; }
                        dst[o + c] = (byte)rounded;
                    }
                }
            }
            return result;
        }

        /// <summary>BGR -> 归一化 CHW float（PaddleOCR NormalizeImage：先乘 scale，再 (x-mean)/std，通道顺序 B,G,R）。</summary>
        public static float[] ToChw(BgrImage image, float[] mean, float[] std, float scale)
        {
            int width = image.Width;
            int height = image.Height;
            int hw = width * height;
            float[] result = new float[3 * hw];
            byte[] src = image.Data;
            float m0 = mean[0], m1 = mean[1], m2 = mean[2];
            float s0 = std[0], s1 = std[1], s2 = std[2];
            for (int i = 0; i < hw; i++)
            {
                int p = i * 3;
                result[i] = (src[p] * scale - m0) / s0;
                result[hw + i] = (src[p + 1] * scale - m1) / s1;
                result[2 * hw + i] = (src[p + 2] * scale - m2) / s2;
            }
            return result;
        }
    }
}
