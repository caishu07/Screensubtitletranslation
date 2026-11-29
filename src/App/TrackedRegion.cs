using System;
using System.Drawing;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 跟随窗口的选区：记住"选区相对某个窗口的偏移"，窗口移动时选区跟着走；
    /// 窗口切到后台 / 最小化 / 关闭时返回 null，表示应当暂停。
    /// </summary>
    public sealed class TrackedRegion
    {
        public IntPtr Window = IntPtr.Zero;
        public Rectangle Offset;
        public Rectangle Base;
        public bool Follow = true;

        public static TrackedRegion FromAbsolute(Rectangle absolute, bool follow)
        {
            TrackedRegion region = new TrackedRegion();
            region.Follow = follow;
            region.Base = absolute;
            region.Offset = absolute;
            if (!follow)
            {
                // 不跟随窗口：只记住绝对位置，永远按绝对坐标解析。
                region.Window = IntPtr.Zero;
                return region;
            }
            IntPtr hwnd = Native.RootAt(new Point(absolute.X + absolute.Width / 2, absolute.Y + absolute.Height / 2));
            Rectangle? bounds = Native.WindowBounds(hwnd);
            if (bounds.HasValue && absolute.X >= bounds.Value.X - 2 && absolute.Y >= bounds.Value.Y - 2)
            {
                region.Window = hwnd;
                region.Offset = new Rectangle(absolute.X - bounds.Value.X, absolute.Y - bounds.Value.Y, absolute.Width, absolute.Height);
            }
            else
            {
                region.Window = IntPtr.Zero;
                region.Offset = absolute;
            }
            return region;
        }

        /// <summary>当前位置；返回 false 表示窗口已不可用（应暂停）。</summary>
        public bool TryResolve(out Rectangle rect)
        {
            if (!this.Follow || this.Window == IntPtr.Zero)
            {
                rect = this.Base;
                return true;
            }
            rect = this.Base;
            if (!Native.IsWindow(this.Window) || !Native.IsWindowVisible(this.Window) || Native.IsIconic(this.Window))
            {
                return false;
            }
            Rectangle? bounds = Native.WindowBounds(this.Window);
            if (!bounds.HasValue)
            {
                return false;
            }
            rect = new Rectangle(bounds.Value.X + this.Offset.X, bounds.Value.Y + this.Offset.Y, this.Offset.Width, this.Offset.Height);
            return true;
        }

        public bool WindowActive
        {
            get
            {
                if (!this.Follow || this.Window == IntPtr.Zero)
                {
                    return true;
                }
                return Native.GetForegroundWindow() == this.Window;
            }
        }

        /// <summary>把相对选区转成屏幕绝对坐标（用于覆盖层定位）。</summary>
        public Rectangle Absolute()
        {
            Rectangle r;
            if (!this.TryResolve(out r))
            {
                return this.Base;
            }
            return r;
        }
    }
}
