using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 一帧字幕的"墨迹掩码"：把区域按 48×N 的网格切成小格，每格计算亮度动态范围，
    /// 有文字的格子标记为 1。用来做两件事：
    ///   1) 判断字幕有没有变化（没变化就不重复调用翻译，省钱省时）；
    ///   2) 判断这一帧是不是空的（画面里没有字幕 → 清空字幕层）。
    /// </summary>
    public sealed class FrameMask
    {
        public int Cols;
        public int Rows;
        public byte[] Bits;
        public int Ink;

        public ulong Hash()
        {
            ulong h = 1469598103934665603UL;
            for (int i = 0; i < this.Bits.Length; i++)
            {
                h ^= this.Bits[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        /// <summary>与另一帧比较：墨迹格完全一致返回 0 距离，否则返回差异比例（0~1）。</summary>
        public double Distance(FrameMask other)
        {
            if (other == null || other.Bits.Length != this.Bits.Length)
            {
                return 1.0;
            }
            int diff = 0;
            int union = 0;
            for (int i = 0; i < this.Bits.Length; i++)
            {
                bool a = this.Bits[i] != 0;
                bool b = other.Bits[i] != 0;
                if (a != b)
                {
                    diff++;
                }
                if (a || b)
                {
                    union++;
                }
            }
            if (union == 0)
            {
                return 0.0;
            }
            return (double)diff / union;
        }

        public static FrameMask Empty(int cols, int rows)
        {
            FrameMask m = new FrameMask();
            m.Cols = cols;
            m.Rows = rows;
            m.Bits = new byte[cols * rows];
            return m;
        }

        /// <summary>从位图计算掩码。cell 为目标格宽（像素），越小越敏感。</summary>
        public static FrameMask FromBitmap(Bitmap bitmap, int cols)
        {
            if (cols < 4)
            {
                cols = 4;
            }
            int cw = Math.Max(1, bitmap.Width / cols);
            int realCols = Math.Max(1, bitmap.Width / cw);
            int ch = Math.Max(1, cw);
            int realRows = Math.Max(1, bitmap.Height / ch);
            if (realRows * ch < bitmap.Height)
            {
                realRows++;
            }

            FrameMask mask = new FrameMask();
            mask.Cols = realCols;
            mask.Rows = realRows;
            mask.Bits = new byte[realCols * realRows];

            Rectangle rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                unsafe
                {
                    byte* basePtr = (byte*)data.Scan0.ToPointer();
                    int stride = data.Stride;
                    for (int gy = 0; gy < realRows; gy++)
                    {
                        int y0 = gy * ch;
                        int y1 = Math.Min(bitmap.Height, y0 + ch);
                        for (int gx = 0; gx < realCols; gx++)
                        {
                            int x0 = gx * cw;
                            int x1 = Math.Min(bitmap.Width, x0 + cw);
                            int min = 255;
                            int max = 0;
                            for (int y = y0; y < y1; y++)
                            {
                                byte* row = basePtr + y * stride;
                                for (int x = x0; x < x1; x++)
                                {
                                    int b = row[x * 4];
                                    int g = row[x * 4 + 1];
                                    int r = row[x * 4 + 2];
                                    int lum = (r * 77 + g * 150 + b * 29) >> 8;
                                    if (lum < min)
                                    {
                                        min = lum;
                                    }
                                    if (lum > max)
                                    {
                                        max = lum;
                                    }
                                }
                            }
                            // 有明显明暗差 → 这一格很可能有文字笔画
                            bool ink = (max - min) >= 46 && max >= 70;
                            if (ink)
                            {
                                mask.Bits[gy * realCols + gx] = 1;
                                mask.Ink++;
                            }
                        }
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            // 稀疏噪声当作空白（例如只有一两个格子的滚动条/边框）
            if (mask.Ink < Math.Max(2, (realCols * realRows) / 40))
            {
                Array.Clear(mask.Bits, 0, mask.Bits.Length);
                mask.Ink = 0;
            }
            return mask;
        }
    }

    /// <summary>字幕变化历史：决定这一帧要不要重新翻译，以及能否直接复用上一次译文。</summary>
    public sealed class SubtitleHistory
    {
        private FrameMask lastMask;
        private string lastText = "";
        private DateTime lastAt = DateTime.MinValue;
        private string lastSource = "";

        public const double SameThreshold = 0.06;      // 差异 < 6% 视为同一帧
        public const double NearThreshold = 0.22;      // 差异 < 22% 视为"同一句话在动"（例如动画字效）

        /// <summary>
        /// 返回 true 表示需要重新调用翻译；
        /// cached 为可复用的旧译文（不需要翻译时用它直接显示）。
        /// </summary>
        public bool Observe(FrameMask sample, out string cached)
        {
            cached = this.lastText;
            if (sample == null || sample.Ink == 0)
            {
                bool changed = this.lastText.Length > 0;
                this.lastMask = sample;
                this.lastText = "";
                this.lastSource = "";
                return false; // 空画面不调用翻译，交给调用方清屏
            }
            if (this.lastMask == null)
            {
                this.lastMask = sample;
                return true;
            }
            double distance = this.lastMask.Distance(sample);
            if (distance <= SameThreshold && this.lastText.Length > 0)
            {
                return false;
            }
            if (distance <= NearThreshold && this.lastText.Length > 0 && (DateTime.UtcNow - this.lastAt).TotalMilliseconds < 1200)
            {
                return false;
            }
            this.lastMask = sample;
            return true;
        }

        public void Remember(FrameMask sample, string source, string translation)
        {
            this.lastMask = sample;
            this.lastSource = source == null ? "" : source;
            this.lastText = translation == null ? "" : translation;
            this.lastAt = DateTime.UtcNow;
        }

        public void Invalidate()
        {
            this.lastMask = null;
            this.lastText = "";
            this.lastSource = "";
        }

        public string LastText
        {
            get { return this.lastText; }
        }

        public string LastSource
        {
            get { return this.lastSource; }
        }
    }
}
