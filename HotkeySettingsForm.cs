using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnapShot
{
    internal class HotkeySettingsForm : Form
    {
        private Bitmap _logoBmp;
        private readonly float _s;
        private uint _mods;
        private Keys _key;
        private string _statusText;
        private Color _statusColor;
        private bool _keyBoxFocused = true;
        private bool _dragging = false;
        private Point _dragStartMouse;
        private Point _dragStartWin;

        // 交互区域
        private Rectangle _closeBtnRect;
        private Rectangle _langZhRect;
        private Rectangle _langEnRect;
        private Rectangle _hotkeyBoxRect;
        private Rectangle _btnResetRect;
        private Rectangle _btnSaveRect;
        private Rectangle _btnCancelRect;
        private string _hoverId = "";
        private bool _hasCustomHint = false;

        public Action<string> OnLanguageChanged;

        // 配色（与 QQNT 深色截图工具统一）
        private static readonly Color BgColor = Color.FromArgb(38, 39, 43);
        private static readonly Color BorderColor = Color.FromArgb(52, 255, 255, 255);
        private static readonly Color BoxBgColor = Color.FromArgb(26, 27, 30);
        private static readonly Color KeycapBgColor = Color.FromArgb(58, 60, 66);
        private static readonly Color KeycapBorderColor = Color.FromArgb(72, 255, 255, 255);
        private static readonly Color QqBlue = Color.FromArgb(0, 153, 255);
        private static readonly Color QqBlueHover = Color.FromArgb(24, 166, 255);
        private static readonly Color DangerColor = Color.FromArgb(242, 95, 99);
        private static readonly Color TextMain = Color.FromArgb(240, 242, 245);
        private static readonly Color TextSub = Color.FromArgb(166, 172, 182);
        private static readonly Color BtnGhostBg = Color.FromArgb(54, 56, 62);
        private static readonly Color BtnGhostHover = Color.FromArgb(68, 71, 78);

        public uint SelectedModifiers { get { return _mods; } }
        public Keys SelectedKey { get { return _key; } }

        public HotkeySettingsForm(uint currentMods, Keys currentKey, string statusHint)
        {
            _mods = currentMods;
            _key = currentKey;
            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;

            if (string.IsNullOrEmpty(statusHint))
            {
                _hasCustomHint = false;
                _statusText = Lang.T("支持 Ctrl / Alt / Shift + 字母/数字，或单独 F1~F12。",
                                     "Supports Ctrl / Alt / Shift + key, or standalone F1~F12.");
                _statusColor = TextSub;
            }
            else
            {
                _hasCustomHint = true;
                _statusText = statusHint;
                _statusColor = DangerColor;
            }

            SuspendLayout();
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Sc(420), Sc(242));
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = BgColor;
            Text = Lang.T("快捷键设置 - 截图工具", "Settings - Cool Snapshot");
            Icon = IconHelper.CreateAppIcon();
            _logoBmp = IconHelper.LoadAppLogo();
            ResumeLayout(false);

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);

            // 使用圆角窗体区域
            using (GraphicsPath rp = IconHelper.RoundedRect(new RectangleF(0, 0, Width, Height), Sc(10)))
            {
                Region = new Region(rp);
            }

            LayoutRects();
        }

        private int Sc(float val)
        {
            return (int)Math.Round(val * _s);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_DPICHANGED) return;
            base.WndProc(ref m);
        }

        private void LayoutRects()
        {
            int pad = Sc(22);
            _closeBtnRect = new Rectangle(Width - Sc(38), Sc(10), Sc(28), Sc(28));
            int pillW = Sc(34);
            int pillH = Sc(22);
            int pillY = Sc(13);
            _langEnRect = new Rectangle(_closeBtnRect.Left - Sc(10) - pillW, pillY, pillW, pillH);
            _langZhRect = new Rectangle(_langEnRect.Left - Sc(2) - pillW, pillY, pillW, pillH);
            _hotkeyBoxRect = new Rectangle(pad, Sc(82), Width - pad * 2, Sc(56));

            int btnH = Sc(34);
            int btnY = Height - pad - btnH;
            _btnResetRect = new Rectangle(pad, btnY, Sc(94), btnH);
            _btnCancelRect = new Rectangle(Width - pad - Sc(80), btnY, Sc(80), btnH);
            _btnSaveRect = new Rectangle(_btnCancelRect.Left - Sc(10) - Sc(112), btnY, Sc(112), btnH);
        }

        private List<string> GetKeyTokens()
        {
            List<string> list = new List<string>();
            if ((_mods & NativeMethods.MOD_CONTROL) != 0) list.Add("Ctrl");
            if ((_mods & NativeMethods.MOD_ALT) != 0) list.Add("Alt");
            if ((_mods & NativeMethods.MOD_SHIFT) != 0) list.Add("Shift");
            if ((_mods & NativeMethods.MOD_WIN) != 0) list.Add("Win");
            if (_key >= Keys.D0 && _key <= Keys.D9) list.Add(((int)(_key - Keys.D0)).ToString());
            else if (_key >= Keys.NumPad0 && _key <= Keys.NumPad9) list.Add("Num" + ((int)(_key - Keys.NumPad0)).ToString());
            else list.Add(_key.ToString());
            return list;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            Keys k = e.KeyCode;

            if (k == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (!_keyBoxFocused) return;
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu ||
                k == Keys.LWin || k == Keys.RWin ||
                k == Keys.CapsLock || k == Keys.NumLock || k == Keys.Scroll ||
                k == Keys.ProcessKey || k == Keys.Packet || k == Keys.None ||
                k == Keys.IMEConvert || k == Keys.IMENonconvert)
            {
                return;
            }

            uint mods = 0;
            if (e.Control) mods |= NativeMethods.MOD_CONTROL;
            if (e.Alt) mods |= NativeMethods.MOD_ALT;
            if (e.Shift) mods |= NativeMethods.MOD_SHIFT;

            bool isFnKey = (k >= Keys.F1 && k <= Keys.F12);
            if (mods == 0 && !isFnKey)
            {
                _hasCustomHint = true;
                _statusText = Lang.T("请搭配 Ctrl / Alt / Shift 使用，或直接按 F1~F12。",
                                     "Combine with Ctrl / Alt / Shift, or press F1~F12.");
                _statusColor = DangerColor;
                Invalidate();
                return;
            }

            _mods = mods;
            _key = k;
            _hasCustomHint = true;
            _statusText = Lang.T("已捕获新快捷键，点击“保存并应用”立即生效。",
                                 "Captured. Click \"Save & Apply\" to activate.");
            _statusColor = Color.FromArgb(64, 180, 255);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            if (_closeBtnRect.Contains(e.Location) || _btnCancelRect.Contains(e.Location))
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (_btnSaveRect.Contains(e.Location))
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            if (_langZhRect.Contains(e.Location))
            {
                SwitchLanguage("zh");
                return;
            }
            if (_langEnRect.Contains(e.Location))
            {
                SwitchLanguage("en");
                return;
            }
            if (_btnResetRect.Contains(e.Location))
            {
                _mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                _key = Keys.A;
                _hasCustomHint = true;
                _statusText = Lang.T("已恢复默认快捷键 Ctrl + Alt + A，点击保存生效。",
                                     "Reset to Ctrl + Alt + A. Click Save to apply.");
                _statusColor = Color.FromArgb(64, 180, 255);
                _keyBoxFocused = true;
                Invalidate();
                return;
            }
            if (_hotkeyBoxRect.Contains(e.Location))
            {
                _keyBoxFocused = true;
                Invalidate();
                return;
            }

            // 顶部标题区域或空白处可拖动窗体
            _dragging = true;
            _dragStartMouse = Cursor.Position;
            _dragStartWin = Location;
        }

        private void SwitchLanguage(string code)
        {
            if (Lang.Current == code) return;
            Lang.Set(code);
            Text = Lang.T("快捷键设置 - 截图工具", "Settings - Cool Snapshot");
            if (!_hasCustomHint)
            {
                _statusText = Lang.T("支持 Ctrl / Alt / Shift + 字母/数字，或单独 F1~F12。",
                                     "Supports Ctrl / Alt / Shift + key, or standalone F1~F12.");
            }
            if (OnLanguageChanged != null) OnLanguageChanged(code);
            Invalidate();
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
                return;
            }

            string prev = _hoverId;
            if (_closeBtnRect.Contains(e.Location)) _hoverId = "close";
            else if (_langZhRect.Contains(e.Location)) _hoverId = "lang_zh";
            else if (_langEnRect.Contains(e.Location)) _hoverId = "lang_en";
            else if (_btnResetRect.Contains(e.Location)) _hoverId = "reset";
            else if (_btnSaveRect.Contains(e.Location)) _hoverId = "save";
            else if (_btnCancelRect.Contains(e.Location)) _hoverId = "cancel";
            else if (_hotkeyBoxRect.Contains(e.Location)) _hoverId = "box";
            else _hoverId = "";

            Cursor = string.IsNullOrEmpty(_hoverId) ? Cursors.Default : Cursors.Hand;
            if (prev != _hoverId) Invalidate();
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // 窗口底色与外描边
            using (SolidBrush bg = new SolidBrush(BgColor))
            {
                g.FillRectangle(bg, 0, 0, Width, Height);
            }
            using (GraphicsPath bp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Sc(10)))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                g.DrawPath(pen, bp);
            }

            int pad = Sc(22);

            // 标题栏：小图标 + 标题 + 关闭按钮
            DrawMiniLogo(g, new RectangleF(pad, Sc(15), Sc(20), Sc(20)));
            using (Font fTitle = new Font("Microsoft YaHei UI", 13.5f * _s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush bTitle = new SolidBrush(TextMain))
            {
                g.DrawString(Lang.T("快捷键设置", "Settings"), fTitle, bTitle, pad + Sc(28), Sc(14));
            }
            // 语言切换胶囊（中文 / EN）
            DrawLangPill(g, _langZhRect, "中", !Lang.IsEn, _hoverId == "lang_zh");
            DrawLangPill(g, _langEnRect, "EN", Lang.IsEn, _hoverId == "lang_en");
            if (_hoverId == "close")
            {
                using (GraphicsPath cp = IconHelper.RoundedRect(_closeBtnRect, Sc(5)))
                using (SolidBrush cb = new SolidBrush(Color.FromArgb(220, 72, 78)))
                {
                    g.FillPath(cb, cp);
                }
            }
            using (Pen xp = new Pen(_hoverId == "close" ? Color.White : TextSub, Math.Max(1.6f, 1.6f * _s)))
            {
                xp.StartCap = LineCap.Round;
                xp.EndCap = LineCap.Round;
                float cx = _closeBtnRect.X + _closeBtnRect.Width / 2f;
                float cy = _closeBtnRect.Y + _closeBtnRect.Height / 2f;
                float r = Sc(5);
                g.DrawLine(xp, cx - r, cy - r, cx + r, cy + r);
                g.DrawLine(xp, cx + r, cy - r, cx - r, cy + r);
            }

            // 标题分隔线
            using (SolidBrush sep = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
            {
                g.FillRectangle(sep, pad, Sc(46), Width - pad * 2, 1);
            }

            // 引导文字
            using (Font fLabel = new Font("Microsoft YaHei UI", 12.2f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush bLabel = new SolidBrush(TextSub))
            {
                g.DrawString(Lang.T("请直接按下新的全局截图快捷键：", "Press a new global capture shortcut:"), fLabel, bLabel, pad, Sc(56));
            }

            // 键帽式快捷键显示框
            using (GraphicsPath boxPath = IconHelper.RoundedRect(_hotkeyBoxRect, Sc(8)))
            using (SolidBrush boxBg = new SolidBrush(BoxBgColor))
            using (Pen boxPen = new Pen(_keyBoxFocused ? QqBlue : BorderColor, _keyBoxFocused ? Math.Max(1.6f, 1.6f * _s) : 1f))
            {
                g.FillPath(boxBg, boxPath);
                g.DrawPath(boxPen, boxPath);
            }
            DrawKeycaps(g, _hotkeyBoxRect, GetKeyTokens());

            // 状态提示（自动换行，绝不截断）
            RectangleF statusRect = new RectangleF(pad, Sc(146), Width - pad * 2, Sc(36));
            using (Font fStatus = new Font("Microsoft YaHei UI", 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush bStatus = new SolidBrush(_statusColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisWord;
                g.DrawString(_statusText, fStatus, bStatus, statusRect, sf);
            }

            // 底部按钮
            DrawButton(g, _btnResetRect, Lang.T("恢复默认", "Reset"), false, _hoverId == "reset");
            DrawButton(g, _btnSaveRect, Lang.T("保存并应用", "Save & Apply"), true, _hoverId == "save");
            DrawButton(g, _btnCancelRect, Lang.T("取消", "Cancel"), false, _hoverId == "cancel");
        }

        private void DrawLangPill(Graphics g, Rectangle rect, string text, bool active, bool hover)
        {
            Color bg = active ? QqBlue : (hover ? BtnGhostHover : BoxBgColor);
            using (GraphicsPath gp = IconHelper.RoundedRect(rect, Sc(5)))
            using (SolidBrush b = new SolidBrush(bg))
            {
                g.FillPath(b, gp);
                if (!active)
                {
                    using (Pen p = new Pen(BorderColor, 1f)) g.DrawPath(p, gp);
                }
            }
            using (Font f = new Font("Microsoft YaHei UI", 10.5f * _s, active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush tb = new SolidBrush(active ? Color.White : TextSub))
            {
                SizeF sz = g.MeasureString(text, f);
                g.DrawString(text, f, tb,
                    rect.X + (rect.Width - sz.Width) / 2f,
                    rect.Y + (rect.Height - sz.Height) / 2f + 0.5f);
            }
        }

        private void DrawMiniLogo(Graphics g, RectangleF r)
        {
            if (_logoBmp != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_logoBmp, r);
                return;
            }
            using (GraphicsPath bg = IconHelper.RoundedRect(r, r.Width * 0.24f))
            using (SolidBrush b = new SolidBrush(QqBlue))
            {
                g.FillPath(b, bg);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _logoBmp != null)
            {
                _logoBmp.Dispose();
                _logoBmp = null;
            }
            base.Dispose(disposing);
        }

        private void DrawKeycaps(Graphics g, Rectangle container, List<string> tokens)
        {
            using (Font fk = new Font("Segoe UI", 13.5f * _s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font fp = new Font("Segoe UI", 14f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush bText = new SolidBrush(Color.White))
            using (SolidBrush bPlus = new SolidBrush(TextSub))
            using (SolidBrush bCap = new SolidBrush(KeycapBgColor))
            using (Pen pCap = new Pen(KeycapBorderColor, 1f))
            {
                int capH = Sc(32);
                int gap = Sc(8);
                int plusW = Sc(16);
                List<int> widths = new List<int>();
                int totalW = 0;

                for (int i = 0; i < tokens.Count; i++)
                {
                    SizeF sz = g.MeasureString(tokens[i], fk);
                    int cw = Math.Max(Sc(36), (int)Math.Ceiling(sz.Width) + Sc(20));
                    widths.Add(cw);
                    totalW += cw;
                    if (i < tokens.Count - 1) totalW += gap + plusW + gap;
                }

                float cx = container.X + (container.Width - totalW) / 2f;
                float cy = container.Y + (container.Height - capH) / 2f;

                for (int i = 0; i < tokens.Count; i++)
                {
                    RectangleF cr = new RectangleF(cx, cy, widths[i], capH);
                    using (GraphicsPath gp = IconHelper.RoundedRect(cr, Sc(6)))
                    {
                        g.FillPath(bCap, gp);
                        g.DrawPath(pCap, gp);
                    }
                    // 键帽底部微妙厚度线
                    using (Pen bottomLine = new Pen(Color.FromArgb(65, 0, 0, 0), Math.Max(1.5f, 1.5f * _s)))
                    {
                        g.DrawLine(bottomLine, cr.X + Sc(4), cr.Bottom - 1.5f, cr.Right - Sc(4), cr.Bottom - 1.5f);
                    }
                    SizeF sz = g.MeasureString(tokens[i], fk);
                    g.DrawString(tokens[i], fk, bText,
                        cr.X + (cr.Width - sz.Width) / 2f,
                        cr.Y + (cr.Height - sz.Height) / 2f - 0.5f);
                    cx += widths[i];

                    if (i < tokens.Count - 1)
                    {
                        cx += gap;
                        SizeF psz = g.MeasureString("+", fp);
                        g.DrawString("+", fp, bPlus,
                            cx + (plusW - psz.Width) / 2f,
                            cy + (capH - psz.Height) / 2f - 1f);
                        cx += plusW + gap;
                    }
                }
            }
        }

        private void DrawButton(Graphics g, Rectangle rect, string text, bool primary, bool hover)
        {
            Color bg = primary ? (hover ? QqBlueHover : QqBlue) : (hover ? BtnGhostHover : BtnGhostBg);
            using (GraphicsPath gp = IconHelper.RoundedRect(rect, Sc(6)))
            using (SolidBrush b = new SolidBrush(bg))
            {
                g.FillPath(b, gp);
                if (!primary)
                {
                    using (Pen p = new Pen(BorderColor, 1f))
                    {
                        g.DrawPath(p, gp);
                    }
                }
            }
            using (Font f = new Font("Microsoft YaHei UI", 12f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush tb = new SolidBrush(primary ? Color.White : TextMain))
            {
                SizeF sz = g.MeasureString(text, f);
                g.DrawString(text, f, tb,
                    rect.X + (rect.Width - sz.Width) / 2f,
                    rect.Y + (rect.Height - sz.Height) / 2f + 0.5f);
            }
        }
    }
}
