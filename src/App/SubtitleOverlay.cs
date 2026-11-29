using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 原位字幕覆盖层：贴合字幕区域，画一层半透明黑底 + 白色译文，
    /// 鼠标穿透、不抢焦点，并且对自己的抓屏"隐身"（WDA_EXCLUDEFROMCAPTURE），避免越译越乱。
    /// </summary>
    public sealed class SubtitleOverlay : Form
    {
        private string text = "";
        private int maskPercent = 40;
        private float fontSize = 21F;

        public SubtitleOverlay()
        {
            this.FormBorderStyle = FormBorderStyle.None;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.Manual;
            this.TopMost = true;
            this.BackColor = Color.Black;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.Selectable, false);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 让自己不被抓屏抓到（Win10 2004+ 支持）。
            // 命令行 --capturable 会关闭该保护，用于开发期截图核对。
            if (!CaptureVisible)
            {
                Native.SetWindowDisplayAffinity(this.Handle, Native.WDA_EXCLUDEFROMCAPTURE);
            }
        }

        /// <summary>调试用：让覆盖层能被截图抓到。</summary>
        public static bool CaptureVisible;

        public string DisplayedText
        {
            get { return this.text; }
        }

        /// <summary>显示译文；text 为空则隐藏。</summary>
        public void Render(string translation, Rectangle screenRegion, int maskAlphaPercent, float fontPixels)
        {
            this.maskPercent = Math.Max(0, Math.Min(95, maskAlphaPercent));
            this.fontSize = Math.Max(8F, fontPixels);
            this.text = translation == null ? "" : translation.Trim();
            if (this.text.Length == 0)
            {
                this.Hide();
                return;
            }
            Rectangle r = this.Fit(screenRegion);
            Native.SetWindowPos(this.Handle, Native.HWND_TOPMOST, r.X, r.Y, r.Width, r.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            this.Bounds = r;
            if (!this.Visible)
            {
                this.Show();
            }
            this.PaintLayer();
        }

        /// <summary>字幕区域太小或跑到屏幕外时兜底。</summary>
        private Rectangle Fit(Rectangle region)
        {
            Rectangle screen = SystemInformation.VirtualScreen;
            int w = Math.Max(64, region.Width);
            int h = Math.Max(32, region.Height);
            int x = Math.Max(screen.X, Math.Min(region.X, screen.Right - 32));
            int y = Math.Max(screen.Y, Math.Min(region.Y, screen.Bottom - 16));
            if (x + w > screen.Right)
            {
                w = Math.Max(64, screen.Right - x);
            }
            if (y + h > screen.Bottom)
            {
                h = Math.Max(32, screen.Bottom - y);
            }
            return new Rectangle(x, y, w, h);
        }

        private void PaintLayer()
        {
            int w = Math.Max(1, this.Width);
            int h = Math.Max(1, this.Height);
            using (Bitmap bmp = this.Compose(w, h))
            {
                PushToWindow(bmp);
            }
        }

        /// <summary>不显示窗口，只把覆盖层画到一张位图上；给自检和排查样式用。</summary>
        public Bitmap Preview(int width, int height, string translation, int maskAlphaPercent, float fontPixels)
        {
            this.maskPercent = Math.Max(0, Math.Min(95, maskAlphaPercent));
            this.fontSize = Math.Max(8F, fontPixels);
            this.text = translation == null ? "" : translation.Trim();
            return this.Compose(Math.Max(1, width), Math.Max(1, height));
        }

        private Bitmap Compose(int w, int h)
        {
            byte bgAlpha = (byte)(this.maskPercent * 255 / 100);

            Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(bgAlpha, 0, 0, 0));

                float pad = Math.Max(4F, this.fontSize * 0.28F);
                RectangleF area = new RectangleF(pad, pad, w - pad * 2, h - pad * 2);
                if (area.Width < 8 || area.Height < 8)
                {
                    area = new RectangleF(2, 2, Math.Max(4, w - 4), Math.Max(4, h - 4));
                }

                float size = this.fontSize;
                Font font = null;
                StringFormat format = new StringFormat();
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.FormatFlags = StringFormatFlags.LineLimit;
                try
                {
                    while (true)
                    {
                        if (font != null)
                        {
                            font.Dispose();
                        }
                        font = new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
                        SizeF measured = g.MeasureString(this.text, font, new SizeF(area.Width, area.Height), format);
                        bool fitsWidth = measured.Width <= area.Width + 1;
                        bool fitsHeight = measured.Height <= area.Height + 1;
                        if ((fitsWidth && fitsHeight) || size <= 9F)
                        {
                            break;
                        }
                        size -= 1F;
                    }

                    using (SolidBrush shadow = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                    using (SolidBrush brush = new SolidBrush(Color.White))
                    {
                        g.DrawString(this.text, font, shadow, new RectangleF(area.X + 1, area.Y + 1, area.Width, area.Height), format);
                        g.DrawString(this.text, font, brush, area, format);
                    }
                }
                finally
                {
                    if (font != null)
                    {
                        font.Dispose();
                    }
                    format.Dispose();
                }
            }
            return bmp;
        }

        private void PushToWindow(Bitmap bmp)
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0, 0, 0, 0));
                old = Native.SelectObject(memDc, hBitmap);

                Native.POINT dst = new Native.POINT();
                dst.X = this.Left;
                dst.Y = this.Top;
                Native.SIZE size = new Native.SIZE(bmp.Width, bmp.Height);
                Native.POINT src = new Native.POINT();
                src.X = 0;
                src.Y = 0;
                Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                blend.BlendOp = Native.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = Native.AC_SRC_ALPHA;

                Native.UpdateLayeredWindow(this.Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
                ControlPanel.Debug("ULW dst=(" + dst.X + "," + dst.Y + ") size=" + size.cx + "x" + size.cy + " err=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error().ToString());
            }
            finally
            {
                if (old != IntPtr.Zero)
                {
                    Native.SelectObject(memDc, old);
                }
                if (hBitmap != IntPtr.Zero)
                {
                    Native.DeleteObject(hBitmap);
                }
                Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 全部由 UpdateLayeredWindow 完成，这里留空避免闪烁
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }
    }
}
