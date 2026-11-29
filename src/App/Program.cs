using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSubtitlePaddle
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // 先声明 DPI 感知，再创建任何窗口，否则在高分屏上坐标会被系统缩放，
            // 导致框选出来的区域和实际像素对不上。
            try
            {
                Native.SetProcessDpiAwarenessContext(Native.DPI_AWARENESS_CONTEXT_SYSTEM_AWARE);
            }
            catch
            {
            }

            // .NET Framework 默认不放行 TLS 1.2/1.3，下载模型和调用 https 服务都会失败。
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            }

            bool once = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--once", StringComparison.OrdinalIgnoreCase))
                {
                    once = true;
                }
                if (string.Equals(args[i], "--auto", StringComparison.OrdinalIgnoreCase))
                {
                    ControlPanel.AutoStart = true;
                }
                if (string.Equals(args[i], "--capturable", StringComparison.OrdinalIgnoreCase))
                {
                    SubtitleOverlay.CaptureVisible = true;
                }
                if (string.Equals(args[i], "--debug", StringComparison.OrdinalIgnoreCase))
                {
                    ControlPanel.Verbose = true;
                }
            }

            if (once)
            {
                // 自检模式：抓一帧 → OCR → 翻译 → 渲染预览，结果写 once.log，不进界面。
                Environment.ExitCode = SelfTest.Run(args);
                return;
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "ScreenSubtitlePaddle.SingleInstance", out created))
            {
                if (!created)
                {
                    try
                    {
                        // 单实例提示出现在主窗口之前，先把界面语言读出来，英文用户也能看懂
                        UiText.Lang = Settings.Load().UiLang;
                    }
                    catch
                    {
                    }
                    MessageBox.Show(UiText.T("屏幕字幕翻译已经在运行了（看任务栏托盘）。"), UiText.T("屏幕字幕翻译"),
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    MessageBox.Show(e.Exception.Message, UiText.T("出错了"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                };
                Application.Run(new ControlPanel());
            }
        }
    }
}
