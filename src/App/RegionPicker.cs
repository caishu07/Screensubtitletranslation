using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenSubtitlePaddle
{
    /// <summary>全屏框选：拖动鼠标画一个矩形，松开即确定；Esc 取消。</summary>
    public sealed class RegionPicker : Form
    {
        private Point start;
        private Point current;
        private bool dragging;
        private Rectangle virtualScreen;

        public Rectangle Selection;

        public RegionPicker(Rectangle preselect)
        {
            this.virtualScreen = SystemInformation.VirtualScreen;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.Bounds = this.virtualScreen;
            this.TopMost = true;
            this.ShowInTaskbar = false;
            this.DoubleBuffered = true;
            this.BackColor = Color.Black;
            this.Opacity = 0.35;
            this.Cursor = Cursors.Cross;
            this.KeyPreview = true;
            if (preselect.Width > 0 && preselect.Height > 0)
            {
                this.start = new Point(preselect.X - this.virtualScreen.X, preselect.Y - this.virtualScreen.Y);
                this.current = new Point(this.start.X + preselect.Width, this.start.Y + preselect.Height);
                this.dragging = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!this.dragging)
            {
                using (Font font = new Font("Microsoft YaHei UI", 16F, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush brush = new SolidBrush(Color.White))
                {
                    string tip = UiText.T("拖动鼠标框选字幕区域，回车确认，Esc 取消");
                    SizeF size = e.Graphics.MeasureString(tip, font);
                    e.Graphics.DrawString(tip, font, brush, (this.ClientSize.Width - size.Width) / 2, this.ClientSize.Height / 2 - size.Height / 2 - 40);
                }
            }
            Rectangle r = this.CurrentRect();
            if (r.Width > 0 && r.Height > 0)
            {
                using (Pen pen = new Pen(Color.FromArgb(255, 90, 220, 200), 2F))
                {
                    e.Graphics.DrawRectangle(pen, r);
                }
                using (Font font = new Font("Consolas", 15F, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush brush = new SolidBrush(Color.White))
                {
                    string label = r.Width + " × " + r.Height;
                    e.Graphics.DrawString(label, font, brush, r.X + 6, Math.Max(0, r.Y - 20));
                }
            }
        }

        private Rectangle CurrentRect()
        {
            int x1 = Math.Min(this.start.X, this.current.X);
            int y1 = Math.Min(this.start.Y, this.current.Y);
            int x2 = Math.Max(this.start.X, this.current.X);
            int y2 = Math.Max(this.start.Y, this.current.Y);
            return new Rectangle(x1, y1, x2 - x1, y2 - y1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                this.start = e.Location;
                this.current = e.Location;
                this.dragging = true;
                this.Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (this.dragging && e.Button == MouseButtons.Left)
            {
                this.current = e.Location;
                this.Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !this.dragging)
            {
                return;
            }
            this.current = e.Location;
            Rectangle r = this.CurrentRect();
            if (r.Width >= 8 && r.Height >= 8)
            {
                this.Selection = new Rectangle(r.X + this.virtualScreen.X, r.Y + this.virtualScreen.Y, r.Width, r.Height);
                this.DialogResult = DialogResult.OK;
                this.Close();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                this.DialogResult = DialogResult.Cancel;
                this.Close();
            }
            else if (e.KeyCode == Keys.Enter && this.Selection.Width >= 8)
            {
                this.DialogResult = DialogResult.OK;
                this.Close();
            }
        }
    }
}
