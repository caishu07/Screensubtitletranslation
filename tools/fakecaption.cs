using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace FakeCaption
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch
            {
            }

            int x = 200;
            int y = 600;
            int w = 1200;
            int h = 140;
            int seconds = 120;
            string text = "そんなこと、本当に言ったのか？";
            if (args.Length > 0)
            {
                string[] parts = args[0].Split(',');
                if (parts.Length == 4)
                {
                    x = int.Parse(parts[0]);
                    y = int.Parse(parts[1]);
                    w = int.Parse(parts[2]);
                    h = int.Parse(parts[3]);
                }
            }
            if (args.Length > 1)
            {
                text = File.ReadAllText(args[1], Encoding.UTF8).Trim();
            }
            if (args.Length > 2)
            {
                seconds = int.Parse(args[2]);
            }

            Form form = new Form();
            form.FormBorderStyle = FormBorderStyle.None;
            form.StartPosition = FormStartPosition.Manual;
            form.SetBounds(x, y, w, h);
            form.BackColor = Color.Black;
            form.TopMost = true;
            form.ShowInTaskbar = false;

            Label label = new Label();
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.ForeColor = Color.White;
            label.BackColor = Color.Black;
            label.Font = new Font("Microsoft YaHei UI", 22F, FontStyle.Bold, GraphicsUnit.Pixel);
            label.Text = text;
            form.Controls.Add(label);

            Timer timer = new Timer();
            timer.Interval = Math.Max(5, seconds) * 1000;
            timer.Tick += delegate { form.Close(); };
            timer.Start();

            Application.Run(form);
        }
    }
}
