using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace SnapShot
{
    internal class PinForm : Form
    {
        private readonly Bitmap _image;
        private readonly Size _originalSize;
        private readonly float _s;
        private float _scale = 1.0f;
        private bool _dragging = false;
        private Point _dragStartMouse;
        private Point _dragStartWin;
        private bool _hovering = false;
        private bool _closing = false;
        private string _badgeText = "";
        private Timer _badgeTimer;
        private Font _badgeFont;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _miTopMost;

        public PinForm(Bitmap image, Point screenLocation)
        {
            if (image == null || image.Width < 1 || image.Height < 1)
                throw new ArgumentException("贴图图像无效");
            _image = image;
            _originalSize = image.Size;
            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;
            _badgeFont = new Font("Microsoft YaHei UI", 12f * _s, FontStyle.Regular, GraphicsUnit.Pixel);

            SuspendLayout();
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = screenLocation;
            Size = image.Size;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Default;
            BackColor = Color.White;
            Text = Lang.T("截图工具 - 贴图", "Cool Snapshot - Pin");
            ResumeLayout(false);

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            _badgeTimer = new Timer();
            _badgeTimer.Interval = 900;
            _badgeTimer.Tick += delegate
            {
                _badgeTimer.Stop();
                _badgeText = "";
                Invalidate();
            };

            BuildContextMenu();
            ContextMenuStrip = _menu;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_DPICHANGED)
            {
                return;
            }
            base.WndProc(ref m);
        }

        private void BuildContextMenu()
        {
            _menu = new ContextMenuStrip();

            ToolStripMenuItem miCopy = new ToolStripMenuItem(Lang.T("复制图片 (Ctrl+C)", "Copy Image (Ctrl+C)"));
            miCopy.Click += delegate { CopyPin(); };
            _menu.Items.Add(miCopy);

            ToolStripMenuItem miSave = new ToolStripMenuItem(Lang.T("另存为... (Ctrl+S)", "Save As... (Ctrl+S)"));
            miSave.Click += delegate { SavePin(); };
            _menu.Items.Add(miSave);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miReset = new ToolStripMenuItem(Lang.T("还原原始大小 (100%)", "Reset Size (100%)"));
            miReset.Click += delegate { ApplyScale(1.0f); };
            _menu.Items.Add(miReset);

            ToolStripMenuItem miOpacity = new ToolStripMenuItem(Lang.T("不透明度", "Opacity"));
            int[] levels = new int[] { 100, 85, 70, 50, 30 };
            for (int i = 0; i < levels.Length; i++)
            {
                int lv = levels[i];
                ToolStripMenuItem item = new ToolStripMenuItem(lv.ToString() + "%");
                item.Click += delegate
                {
                    Opacity = lv / 100.0;
                    ShowBadge(Lang.T("透明度 ", "Opacity ") + lv.ToString() + "%");
                };
                miOpacity.DropDownItems.Add(item);
            }
            _menu.Items.Add(miOpacity);

            _miTopMost = new ToolStripMenuItem(Lang.T("始终置顶", "Always on Top"));
            _miTopMost.Checked = true;
            _miTopMost.CheckOnClick = true;
            _miTopMost.CheckedChanged += delegate { TopMost = _miTopMost.Checked; };
            _menu.Items.Add(_miTopMost);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miClose = new ToolStripMenuItem(Lang.T("关闭贴图 (Esc / 双击)", "Close Pin (Esc / Double-Click)"));
            miClose.Click += delegate { Close(); };
            _menu.Items.Add(miClose);
        }

        private void ShowBadge(string text)
        {
            _badgeText = text;
            _badgeTimer.Stop();
            _badgeTimer.Start();
            Invalidate();
        }

        private void ApplyScale(float newScale)
        {
            if (newScale < 0.2f) newScale = 0.2f;
            if (newScale > 5.0f) newScale = 5.0f;

            int maxDim = 4096;
            int nw = Math.Max(20, (int)Math.Round(_originalSize.Width * newScale));
            int nh = Math.Max(20, (int)Math.Round(_originalSize.Height * newScale));
            if (nw > maxDim || nh > maxDim)
            {
                float clampFactor = Math.Min(maxDim / (float)Math.Max(1, _originalSize.Width),
                                             maxDim / (float)Math.Max(1, _originalSize.Height));
                newScale = Math.Max(0.2f, Math.Min(newScale, clampFactor));
                nw = Math.Max(20, (int)Math.Round(_originalSize.Width * newScale));
                nh = Math.Max(20, (int)Math.Round(_originalSize.Height * newScale));
            }

            Point center = new Point(Left + Width / 2, Top + Height / 2);
            _scale = newScale;
            _badgeText = ((int)Math.Round(_scale * 100)).ToString() + "%";
            _badgeTimer.Stop();
            _badgeTimer.Start();
            SetBounds(center.X - nw / 2, center.Y - nh / 2, nw, nh);
            Invalidate();
        }

        private void CopyPin()
        {
            if (_closing || _image == null || IsDisposed) return;
            try
            {
                NativeMethods.CopyImageToClipboard(_image);
                ShowBadge(Lang.T("已复制", "Copied"));
            }
            catch
            {
            }
        }

        private void SavePin()
        {
            if (_closing || _image == null || IsDisposed) return;
            bool prevTop = TopMost;
            TopMost = false;
            try
            {
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = Lang.T("保存贴图", "Save Pin");
                    sfd.Filter = Lang.T("PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg|位图 (*.bmp)|*.bmp",
                                        "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|Bitmap (*.bmp)|*.bmp");
                    sfd.FileName = Lang.T("截图贴图_", "Pin_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                    sfd.DefaultExt = "png";
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        ImageFormat fmt = ImageFormat.Png;
                        string ext = Path.GetExtension(sfd.FileName).ToLowerInvariant();
                        if (ext == ".jpg" || ext == ".jpeg") fmt = ImageFormat.Jpeg;
                        else if (ext == ".bmp") fmt = ImageFormat.Bmp;
                        try
                        {
                            _image.Save(sfd.FileName, fmt);
                            ShowBadge(Lang.T("已保存", "Saved"));
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(Lang.T("保存贴图失败：\r\n", "Failed to save pin:\r\n") + ex.Message,
                                Lang.T("截图工具", "Cool Snapshot"),
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
            }
            finally
            {
                if (!IsDisposed) TopMost = prevTop;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragStartMouse = Cursor.Position;
                _dragStartWin = Location;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(
                    _dragStartWin.X + (cur.X - _dragStartMouse.X),
                    _dragStartWin.Y + (cur.Y - _dragStartMouse.Y));
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            _dragging = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) _dragging = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left) Close();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovering = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovering = false;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta == 0) return;
            if ((Control.ModifierKeys & Keys.Control) != 0)
            {
                double delta = e.Delta > 0 ? 0.1 : -0.1;
                double op = Math.Max(0.2, Math.Min(1.0, Opacity + delta));
                Opacity = op;
                ShowBadge(Lang.T("透明度 ", "Opacity ") + ((int)Math.Round(op * 100)).ToString() + "%");
            }
            else
            {
                float factor = e.Delta > 0 ? 1.1f : (1f / 1.1f);
                ApplyScale(_scale * factor);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C) CopyPin();
            else if (e.Control && e.KeyCode == Keys.S) SavePin();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_closing || _image == null || IsDisposed) return;
            Graphics g = e.Graphics;
            g.InterpolationMode = _scale < 1.0f
                ? ((Width * Height > 1500000) ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic)
                : InterpolationMode.NearestNeighbor;
            try
            {
                if (Math.Abs(_scale - 1.0f) < 0.01f)
                {
                    g.DrawImageUnscaled(_image, 0, 0);
                }
                else
                {
                    g.DrawImage(_image, new Rectangle(0, 0, Width, Height));
                }
            }
            catch (ArgumentException)
            {
                return;
            }

            // QQ 蓝细边框，避免浅色贴图融入浅色背景
            Color bc = _hovering ? Color.FromArgb(0, 153, 255) : Color.FromArgb(165, 18, 183, 245);
            using (Pen p = new Pen(bc, _hovering ? Math.Max(2f, 2f * _s) : Math.Max(1.5f, 1.5f * _s)))
            {
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }

            if (!string.IsNullOrEmpty(_badgeText) && _badgeFont != null)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int pad = (int)Math.Round(6 * _s);
                int bh = (int)Math.Round(25 * _s);
                SizeF sz = g.MeasureString(_badgeText, _badgeFont);
                RectangleF r = new RectangleF(pad, pad, sz.Width + 14 * _s, bh);
                using (GraphicsPath gp = IconHelper.RoundedRect(r, 4 * _s))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(205, 22, 24, 28)))
                using (SolidBrush fg = new SolidBrush(Color.White))
                {
                    g.FillPath(bg, gp);
                    g.DrawString(_badgeText, _badgeFont, fg, r.X + 7 * _s, r.Y + (bh - sz.Height) / 2f + 0.5f);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            _closing = true;
            if (disposing)
            {
                if (_badgeTimer != null) _badgeTimer.Dispose();
                if (_badgeFont != null) { _badgeFont.Dispose(); _badgeFont = null; }
                if (_menu != null) _menu.Dispose();
                if (_image != null) _image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
