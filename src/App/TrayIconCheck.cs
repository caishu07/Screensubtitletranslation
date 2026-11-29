using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 托盘图标可用性自检 + 应用图标绘制。
    ///
    /// 背景：WinForms 的 NotifyIcon 把 Shell_NotifyIcon 的返回值吞掉了，
    /// 某些系统状态（外壳拒绝登记、会话不匹配等）下图标加不进去但界面毫无提示，
    /// 用户点关闭后窗口消失、托盘里又没有图标，等于程序“失联”。
    /// 这里先用 Shell_NotifyIcon 真加一次假图标来判定是否可用，
    /// 不可用时由界面降级成“最小化到任务栏”。
    /// </summary>
    public static class TrayIconCheck
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

        private const uint NIM_ADD = 0;
        private const uint NIM_DELETE = 2;
        private const uint NIF_MESSAGE = 0x1;
        private const uint NIF_ICON = 0x2;
        private const uint NIF_TIP = 0x4;

        /// <summary>用一个临时编号试着登记一次托盘图标，能加上就说明托盘可用。</summary>
        public static bool Available(IntPtr owner)
        {
            if (owner == IntPtr.Zero)
            {
                return false;
            }
            NOTIFYICONDATA data = new NOTIFYICONDATA();
            data.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
            data.hWnd = owner;
            data.uID = 0x7FFFu;
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            data.uCallbackMessage = 0x0400 + 0x2A;
            data.hIcon = SystemIcons.Application.Handle;
            data.szTip = "屏幕字幕翻译自检";
            data.szInfo = "";
            data.szInfoTitle = "";
            bool ok;
            try
            {
                ok = Shell_NotifyIcon(NIM_ADD, ref data);
            }
            catch
            {
                return false;
            }
            if (ok)
            {
                try
                {
                    Shell_NotifyIcon(NIM_DELETE, ref data);
                }
                catch
                {
                }
            }
            return ok;
        }
    }

    /// <summary>应用图标：深绿圆角底 + 白色“译”，托盘和窗口标题都用它，便于在托盘里认出来。</summary>
    public static class AppIcon
    {
        private static Icon cached;

        public static Icon Get()
        {
            if (cached != null)
            {
                return cached;
            }
            try
            {
                cached = Build(32);
            }
            catch
            {
                cached = SystemIcons.Application;
            }
            return cached;
        }

        private static Icon Build(int size)
        {
            using (Bitmap bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    int radius = Math.Max(4, size / 5);
                    using (System.Drawing.Drawing2D.GraphicsPath path = RoundedRect(0, 0, size - 1, size - 1, radius))
                    using (SolidBrush back = new SolidBrush(Color.FromArgb(14, 87, 68)))
                    {
                        g.FillPath(back, path);
                    }
                    using (Font font = new Font("Microsoft YaHei UI", size * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (SolidBrush fore = new SolidBrush(Color.White))
                    using (StringFormat format = new StringFormat())
                    {
                        format.Alignment = StringAlignment.Center;
                        format.LineAlignment = StringAlignment.Center;
                        RectangleF box = new RectangleF(0, 0, size, size);
                        g.DrawString("译", font, fore, box, format);
                    }
                }
                IntPtr handle = bmp.GetHicon();
                using (Icon temp = Icon.FromHandle(handle))
                {
                    return (Icon)temp.Clone();
                }
            }
        }

        private static System.Drawing.Drawing2D.GraphicsPath RoundedRect(int x, int y, int w, int h, int r)
        {
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = r * 2;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
