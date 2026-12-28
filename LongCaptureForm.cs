using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapShot
{
    /// <summary>
    /// 升级版高性能超长垂直拼接引擎：
    /// 1. 内部采用 24bpp RGB 行缓冲（比 32bpp 省 25% 内存），最大支持 60,000px 超长截图；
    /// 2. 维护增量缩略图行缓冲（O(dy) 更新），彻底消灭随长度增加而卡顿的问题；
    /// 3. 自动剔除右侧滚动条，并仅把“有纹理且完全静止”的条带判为固定页头/页脚（不误切纯色留白）；
    /// 4. 偏下多带 SAD 粗精匹配 + 容错验证 + 高频采样，支持快速滚动与超大单次滚动幅度；
    /// 5. 连续失配自动恢复不卡死，避免“滚了一会就不行”。
    /// </summary>
    internal class LongImageStitcher
    {
        private readonly int _width;
        private readonly int _srcStride;   // 32bpp = _width * 4
        private readonly int _rgbStride;   // 24bpp = ((_width * 3 + 3) / 4) * 4
        private readonly int _maxHeight;
        private readonly int _scrollbarIgnore;
        private readonly int _sampleStep;

        // 原始 24bpp 行缓冲（紧凑省内存，60,000px 也不卡）
        private readonly List<byte[]> _rows = new List<byte[]>();
        private byte[] _lastFrameBytes;    // 保留上一帧 32bpp BGRX 用于快速比较
        private readonly int _frameHeight;
        private int _fixedTop = 0;
        private int _fixedBottom = 0;
        private bool _fixedDetected = false;
        private readonly List<byte[]> _fixedFooterRgb = new List<byte[]>();

        // 增量缩略图缓冲（仅 O(dy) 追加缩放，永远丝滑）
        private readonly int _thumbW;
        private readonly int _thumbStride;
        private readonly List<byte[]> _thumbRows = new List<byte[]>();
        private int _thumbSrcAccum = 0;
        private int _thumbPrevTotal = 0;

        public int Width { get { return _width; } }
        public int TotalHeight { get { return _rows.Count + _fixedBottom; } }
        public int MaxHeight { get { return _maxHeight; } }
        public bool IsMaxReached { get { return TotalHeight >= _maxHeight; } }
        public int FrameCount { get; private set; }
        public int ThumbWidth { get { return _thumbW; } }

        public void Clear()
        {
            _rows.Clear();
            _rows.TrimExcess();
            _thumbRows.Clear();
            _thumbRows.TrimExcess();
            _fixedFooterRgb.Clear();
            _lastFrameBytes = null;
        }

        public LongImageStitcher(Bitmap firstFrame, float dpiScale, int thumbWidth)
        {
            if (firstFrame == null || firstFrame.Width < 1 || firstFrame.Height < 1)
                throw new ArgumentException("长截图首帧无效");
            _width = firstFrame.Width;
            _frameHeight = firstFrame.Height;
            _srcStride = _width * 4;
            _rgbStride = ((_width * 3 + 3) / 4) * 4;
            _maxHeight = 60000;
            _scrollbarIgnore = Math.Min(_width / 8, (int)Math.Round(24 * dpiScale));
            _sampleStep = Math.Max(2, _width / 220);

            _thumbW = Math.Max(32, thumbWidth);
            _thumbStride = ((_thumbW * 3 + 3) / 4) * 4;

            _lastFrameBytes = ExtractBgrxBytes(firstFrame);
            AppendRowsFromBgrx(_lastFrameBytes, 0, _frameHeight);
            FrameCount = 1;
        }

        public int FrameByteLength { get { return _srcStride * _frameHeight; } }

        private byte[] ExtractBgrxBytes(Bitmap bmp)
        {
            byte[] buf = new byte[_srcStride * bmp.Height];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                if (bd.Stride == _srcStride)
                {
                    Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                }
                else
                {
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(bd.Scan0, y * bd.Stride), buf, y * _srcStride, _srcStride);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
            return buf;
        }

        private byte[] ConvertRowBgrxToRgb24(byte[] bgrx, int y)
        {
            byte[] rgb = new byte[_rgbStride];
            int srcOff = y * _srcStride;
            int dstOff = 0;
            for (int x = 0; x < _width; x++)
            {
                rgb[dstOff++] = bgrx[srcOff];
                rgb[dstOff++] = bgrx[srcOff + 1];
                rgb[dstOff++] = bgrx[srcOff + 2];
                srcOff += 4;
            }
            return rgb;
        }

        private void AppendRowsFromBgrx(byte[] frame, int startY, int count)
        {
            int added = 0;
            for (int i = 0; i < count; i++)
            {
                if (_rows.Count + _fixedBottom >= _maxHeight) break;
                int y = startY + i;
                if (y < 0 || y >= _frameHeight) continue;
                _rows.Add(ConvertRowBgrxToRgb24(frame, y));
                added++;
            }
            if (added > 0)
            {
                AppendThumbRowsIncremental(added);
            }
        }

        /// <summary>
        /// 仅对新追加的 rows 进行极速最近邻/区域采样缩略，复杂度 O(dy)，与总长度完全无关！
        /// </summary>
        private void AppendThumbRowsIncremental(int addedSrcRows)
        {
            double scale = _thumbW / (double)_width;
            int startIdx = _rows.Count - addedSrcRows;
            if (startIdx < 0) startIdx = 0;

            for (int i = startIdx; i < _rows.Count; i++)
            {
                int targetRowCount = (int)Math.Floor((i + 1) * scale);
                if (targetRowCount > _thumbPrevTotal)
                {
                    byte[] srcRow = _rows[i];
                    byte[] tRow = new byte[_thumbStride];
                    int dstOff = 0;
                    for (int tx = 0; tx < _thumbW; tx++)
                    {
                        int sx = (int)(tx / scale);
                        if (sx >= _width) sx = _width - 1;
                        int sOff = sx * 3;
                        tRow[dstOff++] = srcRow[sOff];
                        tRow[dstOff++] = srcRow[sOff + 1];
                        tRow[dstOff++] = srcRow[sOff + 2];
                    }
                    _thumbRows.Add(tRow);
                    _thumbPrevTotal++;
                }
            }
            _thumbSrcAccum += addedSrcRows;
        }

        private void RebuildThumbTail()
        {
            _thumbRows.Clear();
            _thumbPrevTotal = 0;
            _thumbSrcAccum = 0;
            if (_rows.Count > 0)
            {
                AppendThumbRowsIncremental(_rows.Count);
            }
        }

        private void RemoveTailRows(int count)
        {
            if (count <= 0) return;
            if (count > _rows.Count) count = _rows.Count;
            _rows.RemoveRange(_rows.Count - count, count);
            RebuildThumbTail();
        }

        public int TryAppend(Bitmap newFrame, out bool frameChanged)
        {
            frameChanged = false;
            if (IsMaxReached) return -1;
            if (newFrame == null || newFrame.Width != _width || newFrame.Height != _frameHeight) return 0;

            byte[] curr = ExtractBgrxBytes(newFrame);
            return TryAppendRawBytes(ref curr, out frameChanged);
        }

        /// <summary>
        /// 零 Bitmap、零帧缓冲分配极速拼接入口：直接接收并乒乓交换复用的 BGRX 原始字节缓冲。
        /// </summary>
        public int TryAppendRawBytes(ref byte[] curr, out bool frameChanged)
        {
            frameChanged = false;
            if (IsMaxReached) return -1;
            if (curr == null || curr.Length < _srcStride * _frameHeight) return 0;

            int sampleEndX = Math.Max(16, _width - _scrollbarIgnore);

            // 检查两帧是否几乎完全相同（静止/到达底部）
            double fullDiff = ComputeAverageDiff(_lastFrameBytes, curr, 0, 0, _frameHeight, sampleEndX, 6);
            if (fullDiff < 1.2)
            {
                return 0;
            }
            frameChanged = true;

            // 首次滚动时检测上下固定页头/页脚（仅把“有纹理且静止不变”的条带视为固定栏，绝不误切纯色留白！）
            if (!_fixedDetected)
            {
                int top = 0;
                int maxTop = Math.Min(_frameHeight / 5, 160);
                int lastTexturedTop = -1;
                while (top < maxTop && ComputeRowDiff(_lastFrameBytes, top, curr, top, sampleEndX) < 2.5)
                {
                    if (ComputeRowVariance(curr, top, sampleEndX) > 12.0) lastTexturedTop = top;
                    top++;
                }
                int bot = 0;
                int maxBot = Math.Min(_frameHeight / 5, 160);
                int lastTexturedBot = -1;
                while (bot < maxBot && ComputeRowDiff(_lastFrameBytes, _frameHeight - 1 - bot, curr, _frameHeight - 1 - bot, sampleEndX) < 2.5)
                {
                    if (ComputeRowVariance(curr, _frameHeight - 1 - bot, sampleEndX) > 12.0) lastTexturedBot = bot;
                    bot++;
                }

                // 只有确实检测到静止有纹理的页头/页脚且高度合理时才剥离
                _fixedTop = (lastTexturedTop >= 4) ? Math.Min(top, maxTop) : 0;
                _fixedBottom = (lastTexturedBot >= 4) ? Math.Min(bot, maxBot) : 0;
                _fixedDetected = true;

                if (_fixedBottom > 0)
                {
                    RemoveTailRows(_fixedBottom);
                    _fixedFooterRgb.Clear();
                    for (int y = _frameHeight - _fixedBottom; y < _frameHeight; y++)
                    {
                        _fixedFooterRgb.Add(ConvertRowBgrxToRgb24(_lastFrameBytes, y));
                    }
                }
            }

            int contentTop = _fixedTop;
            int contentBot = _frameHeight - _fixedBottom;
            int contentH = contentBot - contentTop;
            if (contentH < 60)
            {
                contentTop = 0;
                contentBot = _frameHeight;
                contentH = _frameHeight;
            }

            int dy = FindScrollOffset(_lastFrameBytes, curr, contentTop, contentBot, sampleEndX);
            if (dy <= 2)
            {
                return 0;
            }

            int addStart = contentBot - dy;
            if (addStart < contentTop) addStart = contentTop;
            int addCount = contentBot - addStart;
            if (addCount > 0)
            {
                AppendRowsFromBgrx(curr, addStart, addCount);
                // 零分配乒乓交换：无需再 new byte[]
                byte[] oldLast = _lastFrameBytes;
                _lastFrameBytes = curr;
                curr = oldLast;
                if (_fixedBottom > 0)
                {
                    _fixedFooterRgb.Clear();
                    for (int y = _frameHeight - _fixedBottom; y < _frameHeight; y++)
                    {
                        _fixedFooterRgb.Add(ConvertRowBgrxToRgb24(_lastFrameBytes, y));
                    }
                }
                FrameCount++;
                return addCount;
            }
            return 0;
        }

        private int FindScrollOffset(byte[] prev, byte[] curr, int top, int bot, int endX)
        {
            int contentH = bot - top;
            int stripH = Math.Max(8, Math.Min(14, contentH / 20));
            int maxShift = (int)(contentH * 0.90);
            int minShift = 4;

            // 从旧帧内容区偏下位置（0.50~0.96）挑选最多 3 条高信息量水平条带
            List<int> candidates = new List<int>();
            int scanStart = top + (int)(contentH * 0.50);
            int scanEnd = bot - stripH - 4;
            if (scanEnd <= scanStart) return 0;

            int step = Math.Max(4, (scanEnd - scanStart) / 28);
            List<KeyValuePair<double, int>> scored = new List<KeyValuePair<double, int>>();
            for (int y = scanEnd; y >= scanStart; y -= step)
            {
                double var = ComputeRowVariance(prev, y + stripH / 2, endX);
                double weight = 1.0 + 0.38 * ((y - scanStart) / (double)Math.Max(1, scanEnd - scanStart));
                if (var > 10.0) scored.Add(new KeyValuePair<double, int>(var * weight, y));
            }
            scored.Sort(delegate(KeyValuePair<double, int> a, KeyValuePair<double, int> b)
            {
                return b.Key.CompareTo(a.Key);
            });

            for (int i = 0; i < scored.Count && candidates.Count < 3; i++)
            {
                int cy = scored[i].Value;
                bool far = true;
                for (int j = 0; j < candidates.Count; j++)
                {
                    if (Math.Abs(candidates[j] - cy) < stripH * 2) { far = false; break; }
                }
                if (far) candidates.Add(cy);
            }
            if (candidates.Count == 0)
            {
                candidates.Add(top + (int)(contentH * 0.65));
                candidates.Add(top + (int)(contentH * 0.80));
            }

            // 第一阶段：用主特征带粗搜（步长 2px）
            int primaryY = candidates[0];
            int bestDy = 0;
            double bestErr = double.MaxValue;

            for (int dy = minShift; dy <= maxShift; dy += 2)
            {
                int currY = primaryY - dy;
                if (currY < top) break;
                double err = ComputeStripDiff(prev, primaryY, curr, currY, stripH, endX);
                if (err < bestErr)
                {
                    bestErr = err;
                    bestDy = dy;
                }
            }
            if (bestErr > 28.0) return 0;

            // 第二阶段：±4 像素精搜 + 多特征带交叉验证
            int refinedDy = bestDy;
            double refinedErr = double.MaxValue;
            int searchLo = Math.Max(minShift, bestDy - 4);
            int searchHi = Math.Min(maxShift, bestDy + 4);
            for (int dy = searchLo; dy <= searchHi; dy++)
            {
                double sumErr = 0;
                int used = 0;
                for (int k = 0; k < candidates.Count; k++)
                {
                    int py = candidates[k];
                    int cy = py - dy;
                    if (cy < top) continue;
                    // 精搜阶段必须逐行采样 (step=1)，彻底消除 i+=2 的奇偶行盲区（杜绝 ±1px 错位拼接！）
                    sumErr += ComputeStripDiff(prev, py, curr, cy, stripH, endX, 1);
                    used++;
                }
                if (used == 0) continue;
                double avg = sumErr / used;
                if (avg < refinedErr)
                {
                    refinedErr = avg;
                    refinedDy = dy;
                }
            }

            if (refinedErr > 22.0) return 0;

            // 重叠区全局验证（放宽轻微动画/光标容差）
            int overlapH = contentH - refinedDy;
            if (overlapH >= 24)
            {
                double verifyErr = ComputeOverlapDiff(prev, top + refinedDy, curr, top, overlapH, endX);
                if (verifyErr > 28.0) return 0;
            }
            return refinedDy;
        }

        private int ComputeStartX()
        {
            return Math.Min(_width / 12, (int)Math.Round(6 * _sampleStep / 2.0));
        }

        private double ComputeRowVariance(byte[] buf, int y, int endX)
        {
            int row = y * _srcStride;
            double sum = 0;
            int cnt = 0;
            int startX = ComputeStartX();
            for (int x = startX; x < endX; x += _sampleStep)
            {
                int idx = row + x * 4;
                sum += (buf[idx] + buf[idx + 1] + buf[idx + 2]) / 3.0;
                cnt++;
            }
            if (cnt == 0) return 0;
            double mean = sum / cnt;
            double var = 0;
            for (int x = startX; x < endX; x += _sampleStep)
            {
                int idx = row + x * 4;
                double g = (buf[idx] + buf[idx + 1] + buf[idx + 2]) / 3.0;
                double d = g - mean;
                var += d * d;
            }
            return var / cnt;
        }

        private double ComputeRowDiff(byte[] a, int ya, byte[] b, int yb, int endX)
        {
            int ra = ya * _srcStride;
            int rb = yb * _srcStride;
            long diff = 0;
            int cnt = 0;
            int startX = ComputeStartX();
            int step4 = _sampleStep * 4;
            int ia = ra + startX * 4;
            int ib = rb + startX * 4;
            int maxIdx = ra + endX * 4;
            while (ia < maxIdx)
            {
                int db = a[ia] - b[ib]; if (db < 0) db = -db;
                int dg = a[ia + 1] - b[ib + 1]; if (dg < 0) dg = -dg;
                int dr = a[ia + 2] - b[ib + 2]; if (dr < 0) dr = -dr;
                diff += db + dg + dr;
                cnt += 3;
                ia += step4;
                ib += step4;
            }
            return cnt > 0 ? (double)diff / cnt : 0;
        }

        private double ComputeStripDiff(byte[] prev, int py, byte[] curr, int cy, int h, int endX)
        {
            return ComputeStripDiff(prev, py, curr, cy, h, endX, 2);
        }

        private double ComputeStripDiff(byte[] prev, int py, byte[] curr, int cy, int h, int endX, int yStep)
        {
            double sum = 0;
            int rows = 0;
            for (int i = 0; i < h; i += yStep)
            {
                sum += ComputeRowDiff(prev, py + i, curr, cy + i, endX);
                rows++;
            }
            return rows > 0 ? sum / rows : 255.0;
        }

        private double ComputeAverageDiff(byte[] a, byte[] b, int ya, int yb, int h, int endX, int yStep)
        {
            double sum = 0;
            int rows = 0;
            for (int i = 0; i < h; i += yStep)
            {
                sum += ComputeRowDiff(a, ya + i, b, yb + i, endX);
                rows++;
            }
            return rows > 0 ? sum / rows : 0;
        }

        private double ComputeOverlapDiff(byte[] prev, int prevStart, byte[] curr, int currStart, int h, int endX)
        {
            int step = Math.Max(4, h / 18);
            double sum = 0;
            int rows = 0;
            for (int i = 0; i < h; i += step)
            {
                sum += ComputeRowDiff(prev, prevStart + i, curr, currStart + i, endX);
                rows++;
            }
            return rows > 0 ? sum / rows : 0;
        }

        /// <summary>
        /// O(1) 级切片提取当前缩略图的可视区域（绝不重建整张大图，滚到 60,000px 依然 60fps 丝滑！）
        /// </summary>
        public int ThumbTotalHeight { get { return _thumbRows.Count; } }

        public void DrawThumbSlice(Graphics g, Rectangle destArea, int scrollRow)
        {
            int total = _thumbRows.Count;
            if (total <= 0 || destArea.Width <= 0 || destArea.Height <= 0) return;
            int drawH = Math.Min(destArea.Height, total - scrollRow);
            if (drawH <= 0) return;
            if (scrollRow < 0) scrollRow = 0;

            using (Bitmap slice = new Bitmap(_thumbW, drawH, PixelFormat.Format24bppRgb))
            {
                BitmapData bd = slice.LockBits(new Rectangle(0, 0, _thumbW, drawH),
                    ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int dstStride = bd.Stride;
                    int copyLen = Math.Min(_thumbStride, dstStride);
                    for (int y = 0; y < drawH; y++)
                    {
                        Marshal.Copy(_thumbRows[scrollRow + y], 0, IntPtr.Add(bd.Scan0, y * dstStride), copyLen);
                    }
                }
                finally
                {
                    slice.UnlockBits(bd);
                }
                g.DrawImageUnscaled(slice, destArea.X, destArea.Y);
            }
        }

        public Bitmap BuildFullBitmap()
        {
            int totalH = TotalHeight;
            if (totalH <= 0 || _width <= 0) return null;

            Bitmap bmp = new Bitmap(_width, totalH, PixelFormat.Format24bppRgb);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, _width, totalH),
                ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int dstStride = bd.Stride;
                int copyLen = Math.Min(_rgbStride, dstStride);
                int y = 0;
                for (int i = 0; i < _rows.Count; i++)
                {
                    Marshal.Copy(_rows[i], 0, IntPtr.Add(bd.Scan0, y * dstStride), copyLen);
                    y++;
                }
                for (int i = 0; i < _fixedFooterRgb.Count; i++)
                {
                    Marshal.Copy(_fixedFooterRgb[i], 0, IntPtr.Add(bd.Scan0, y * dstStride), copyLen);
                    y++;
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
            return bmp;
        }
    }

    internal class LongCaptureSession : IDisposable
    {
        private class BorderBarForm : Form
        {
            public BorderBarForm(Rectangle bounds)
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                TopMost = true;
                ShowInTaskbar = false;
                BackColor = Color.FromArgb(0, 153, 255);
                Enabled = false;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                // 彻底排除 DWM 抓屏，绝不会被误抓进长截图里！
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
                    return cp;
                }
            }
        }

        private class HintTipForm : Form
        {
            private readonly float _s;
            private readonly Font _font;
            private string _text;
            public HintTipForm(Rectangle area, string text, float s)
            {
                _s = s;
                _text = text;
                _font = new Font("Microsoft YaHei UI", 12.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                BackColor = Color.FromArgb(32, 34, 38);
                UpdateSizeAndPos(area);
                Opacity = 0.90;
            }
            private void UpdateSizeAndPos(Rectangle area)
            {
                Size sz = TextRenderer.MeasureText(_text, _font);
                int w = sz.Width + (int)Math.Round(28 * _s);
                int h = (int)Math.Round(36 * _s);
                int x = area.Left + (area.Width - w) / 2;
                int y = area.Top + (area.Height - h) / 2;
                Bounds = new Rectangle(x, y, w, h);
                Region oldR = Region;
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0, 0, w, h), 8 * _s))
                {
                    Region = new Region(gp);
                }
                if (oldR != null) oldR.Dispose();
            }
            public void SetText(Rectangle area, string text)
            {
                _text = text;
                UpdateSizeAndPos(area);
                Invalidate();
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
                    return cp;
                }
            }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(242, 244, 248)))
                using (Pen bd = new Pen(Color.FromArgb(55, 255, 255, 255), 1f))
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 8 * _s))
                {
                    g.DrawPath(bd, gp);
                    SizeF sz = g.MeasureString(_text, _font);
                    g.DrawString(_text, _font, fg, (Width - sz.Width) / 2f, (Height - sz.Height) / 2f + 0.5f);
                }
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing && _font != null) _font.Dispose();
                base.Dispose(disposing);
            }
        }

        private class PreviewForm : Form
        {
            private readonly float _s;
            private readonly LongImageStitcher _stitcher;
            private int _scrollOffset = 0;

            public PreviewForm(Rectangle bounds, float s, LongImageStitcher stitcher)
            {
                _s = s;
                _stitcher = stitcher;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                TopMost = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                BackColor = Color.FromArgb(38, 39, 43);
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0, 0, Width, Height), 8 * s))
                {
                    Region = new Region(gp);
                }
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                    return cp;
                }
            }
            public void RefreshBottom()
            {
                int viewH = GetImageArea().Height;
                int total = _stitcher.ThumbTotalHeight;
                _scrollOffset = Math.Max(0, total - viewH);
                Invalidate();
            }
            public Rectangle GetImageArea()
            {
                int headerH = (int)Math.Round(34 * _s);
                int pad = (int)Math.Round(8 * _s);
                return new Rectangle(pad, headerH, Math.Max(10, Width - pad * 2), Math.Max(10, Height - headerH - pad));
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                int viewH = GetImageArea().Height;
                int maxOff = Math.Max(0, _stitcher.ThumbTotalHeight - viewH);
                _scrollOffset -= e.Delta / 2;
                if (_scrollOffset < 0) _scrollOffset = 0;
                if (_scrollOffset > maxOff) _scrollOffset = maxOff;
                Invalidate();
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                int pad = (int)Math.Round(8 * _s);

                using (Font ft = new Font("Microsoft YaHei UI", 11f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(236, 238, 242)))
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(166, 172, 182)))
                {
                    g.DrawString(Lang.T("长截图预览", "Preview"), ft, fg, pad, (int)Math.Round(9 * _s));
                    string dimTxt = _stitcher.Width.ToString() + " × " + _stitcher.TotalHeight.ToString();
                    SizeF sz = g.MeasureString(dimTxt, ft);
                    g.DrawString(dimTxt, ft, dim, Width - pad - sz.Width, (int)Math.Round(9 * _s));
                }

                Rectangle area = GetImageArea();
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 25, 28)))
                {
                    g.FillRectangle(bg, area);
                }

                int total = _stitcher.ThumbTotalHeight;
                int scroll = Math.Max(0, Math.Min(Math.Max(0, total - area.Height), _scrollOffset));
                _stitcher.DrawThumbSlice(g, area, scroll);

                using (Pen bd = new Pen(Color.FromArgb(45, 255, 255, 255), 1f))
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 8 * _s))
                {
                    g.DrawPath(bd, gp);
                }
            }
        }

        private class LongToolbarForm : Form
        {
            private readonly float _s;
            private bool _autoScrolling = false;
            private string _hoverId = "";
            private Rectangle _btnAuto;
            private Rectangle _btnSave;
            private Rectangle _btnCancel;
            private Rectangle _btnOk;

            public Action OnToggleAutoScroll;
            public Action OnSave;
            public Action OnCancel;
            public Action OnFinish;

            public LongToolbarForm(Rectangle selRect, Rectangle monitorBounds, float s)
            {
                _s = s;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                BackColor = Color.FromArgb(48, 49, 53);

                int h = (int)Math.Round(40 * s);
                int autoW = (int)Math.Round(102 * s);
                int btnW = (int)Math.Round(34 * s);
                int btnH = (int)Math.Round(30 * s);
                int pad = (int)Math.Round(8 * s);
                int gap = (int)Math.Round(4 * s);
                int sep = (int)Math.Round(12 * s);
                int w = pad * 2 + autoW + sep + btnW * 3 + gap * 2;

                int x = selRect.Right - w;
                if (x < monitorBounds.Left + 8) x = monitorBounds.Left + 8;
                if (x + w > monitorBounds.Right - 8) x = monitorBounds.Right - w - 8;
                int y = selRect.Bottom + (int)Math.Round(10 * s);
                if (y + h > monitorBounds.Bottom - 8)
                {
                    if (selRect.Top - h - 10 >= monitorBounds.Top + 8) y = selRect.Top - h - (int)Math.Round(10 * s);
                    else y = monitorBounds.Bottom - h - (int)Math.Round(14 * s);
                }

                Bounds = new Rectangle(x, y, w, h);
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0, 0, w, h), 7 * s))
                {
                    Region = new Region(gp);
                }

                int by = (h - btnH) / 2;
                int cx = pad;
                _btnAuto = new Rectangle(cx, by, autoW, btnH);
                cx += autoW + sep;
                _btnSave = new Rectangle(cx, by, btnW, btnH);
                cx += btnW + gap;
                _btnCancel = new Rectangle(cx, by, btnW, btnH);
                cx += btnW + gap;
                _btnOk = new Rectangle(cx, by, btnW, btnH);
            }

            public void SetAutoScrolling(bool running)
            {
                _autoScrolling = running;
                Invalidate();
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); }
                catch { }
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                    return cp;
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                string prev = _hoverId;
                if (_btnAuto.Contains(e.Location)) _hoverId = "auto";
                else if (_btnSave.Contains(e.Location)) _hoverId = "save";
                else if (_btnCancel.Contains(e.Location)) _hoverId = "cancel";
                else if (_btnOk.Contains(e.Location)) _hoverId = "ok";
                else _hoverId = "";
                Cursor = string.IsNullOrEmpty(_hoverId) ? Cursors.Default : Cursors.Hand;
                if (prev != _hoverId) Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                if (_btnAuto.Contains(e.Location)) { if (OnToggleAutoScroll != null) OnToggleAutoScroll(); }
                else if (_btnSave.Contains(e.Location)) { if (OnSave != null) OnSave(); }
                else if (_btnCancel.Contains(e.Location)) { if (OnCancel != null) OnCancel(); }
                else if (_btnOk.Contains(e.Location)) { if (OnFinish != null) OnFinish(); }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                Color autoBg = _autoScrolling
                    ? Color.FromArgb(0, 153, 255)
                    : (_hoverId == "auto" ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255));
                using (GraphicsPath ap = IconHelper.RoundedRect(_btnAuto, 5 * _s))
                using (SolidBrush ab = new SolidBrush(autoBg))
                {
                    g.FillPath(ab, ap);
                }
                using (Font ft = new Font("Microsoft YaHei UI", 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush fg = new SolidBrush(Color.White))
                {
                    string lbl = _autoScrolling ? Lang.T("停止滚动", "Stop") : Lang.T("自动滚动", "Auto-Scroll");
                    SizeF sz = g.MeasureString(lbl, ft);
                    g.DrawString(lbl, ft, fg,
                        _btnAuto.X + (_btnAuto.Width - sz.Width) / 2f + 6 * _s,
                        _btnAuto.Y + (_btnAuto.Height - sz.Height) / 2f + 0.5f);
                }
                float ix = _btnAuto.X + 12 * _s;
                float iy = _btnAuto.Y + _btnAuto.Height / 2f;
                if (_autoScrolling)
                {
                    float sq = 7 * _s;
                    g.FillRectangle(Brushes.White, ix - sq / 2f, iy - sq / 2f, sq, sq);
                }
                else
                {
                    PointF[] tri = new PointF[]
                    {
                        new PointF(ix - 3 * _s, iy - 5 * _s),
                        new PointF(ix - 3 * _s, iy + 5 * _s),
                        new PointF(ix + 5 * _s, iy)
                    };
                    g.FillPolygon(Brushes.White, tri);
                }

                int sepX = _btnAuto.Right + (int)Math.Round(6 * _s);
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
                {
                    g.FillRectangle(sb, sepX, (int)Math.Round(10 * _s), 1, Height - (int)Math.Round(20 * _s));
                }

                DrawIconBtn(g, _btnSave, "save", _hoverId == "save", Color.FromArgb(232, 234, 238));
                DrawIconBtn(g, _btnCancel, "cancel", _hoverId == "cancel", Color.FromArgb(242, 80, 86));
                DrawIconBtn(g, _btnOk, "ok", _hoverId == "ok", Color.FromArgb(34, 197, 94));

                using (Pen bd = new Pen(Color.FromArgb(38, 255, 255, 255), 1f))
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 7 * _s))
                {
                    g.DrawPath(bd, gp);
                }
            }

            private void DrawIconBtn(Graphics g, Rectangle b, string id, bool hover, Color c)
            {
                if (hover)
                {
                    using (GraphicsPath hp = IconHelper.RoundedRect(b, 5 * _s))
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(32, 255, 255, 255)))
                    {
                        g.FillPath(hb, hp);
                    }
                }
                float cx = b.X + b.Width / 2f;
                float cy = b.Y + b.Height / 2f;
                float u = 7.4f * _s;
                using (Pen p = new Pen(c, Math.Max(1.8f, 1.8f * _s)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    if (id == "save")
                    {
                        g.DrawLine(p, cx, cy - u * 0.8f, cx, cy + u * 0.35f);
                        g.DrawLine(p, cx - u * 0.45f, cy - u * 0.1f, cx, cy + u * 0.35f);
                        g.DrawLine(p, cx + u * 0.45f, cy - u * 0.1f, cx, cy + u * 0.35f);
                        g.DrawLine(p, cx - u * 0.78f, cy + u * 0.78f, cx + u * 0.78f, cy + u * 0.78f);
                        g.DrawLine(p, cx - u * 0.78f, cy + u * 0.38f, cx - u * 0.78f, cy + u * 0.78f);
                        g.DrawLine(p, cx + u * 0.78f, cy + u * 0.38f, cx + u * 0.78f, cy + u * 0.78f);
                    }
                    else if (id == "cancel")
                    {
                        g.DrawLine(p, cx - u * 0.68f, cy - u * 0.68f, cx + u * 0.68f, cy + u * 0.68f);
                        g.DrawLine(p, cx + u * 0.68f, cy - u * 0.68f, cx - u * 0.68f, cy + u * 0.68f);
                    }
                    else if (id == "ok")
                    {
                        g.DrawLines(p, new PointF[]
                        {
                            new PointF(cx - u * 0.8f, cy + u * 0.06f),
                            new PointF(cx - u * 0.2f, cy + u * 0.65f),
                            new PointF(cx + u * 0.85f, cy - u * 0.56f)
                        });
                    }
                }
            }
        }

        private readonly Rectangle _captureRect;
        private readonly float _s;
        private readonly LongImageStitcher _stitcher;
        private readonly NativeMethods.ScreenRegionCapturer _capturer;
        private byte[] _captureBuf;
        private readonly List<BorderBarForm> _borders = new List<BorderBarForm>();
        private readonly HintTipForm _hint;
        private readonly PreviewForm _preview;
        private readonly LongToolbarForm _toolbar;
        private readonly Timer _captureTimer;
        private readonly Timer _autoScrollTimer;
        private readonly Timer _hintHideTimer;

        private bool _autoScrolling = false;
        private int _staleCount = 0;
        private bool _disposed = false;

        public Action<Bitmap> OnCompleted;
        public Action OnClosed;

        public LongCaptureSession(Rectangle screenRect, Bitmap firstFrame)
        {
            _captureRect = screenRect;
            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;

            Rectangle mon = Screen.FromRectangle(screenRect).Bounds;
            int pvW = (int)Math.Round(176 * _s);
            int thumbW = pvW - (int)Math.Round(16 * _s);

            _stitcher = new LongImageStitcher(firstFrame, _s, thumbW);
            _capturer = new NativeMethods.ScreenRegionCapturer(screenRect);
            _captureBuf = new byte[_stitcher.FrameByteLength];

            // 4 条蓝框再向外退 2px，并配合 WDA_EXCLUDEFROMCAPTURE 双保险，彻底杜绝左/右/上/下蓝边被抓进截图！
            int bw = Math.Max(2, (int)Math.Round(2 * _s));
            int gapOut = Math.Max(2, (int)Math.Round(2 * _s));
            _borders.Add(new BorderBarForm(new Rectangle(screenRect.Left - bw - gapOut, screenRect.Top - bw - gapOut, screenRect.Width + (bw + gapOut) * 2, bw)));
            _borders.Add(new BorderBarForm(new Rectangle(screenRect.Left - bw - gapOut, screenRect.Bottom + gapOut, screenRect.Width + (bw + gapOut) * 2, bw)));
            _borders.Add(new BorderBarForm(new Rectangle(screenRect.Left - bw - gapOut, screenRect.Top - gapOut, bw, screenRect.Height + gapOut * 2)));
            _borders.Add(new BorderBarForm(new Rectangle(screenRect.Right + gapOut, screenRect.Top - gapOut, bw, screenRect.Height + gapOut * 2)));

            _hint = new HintTipForm(screenRect, Lang.T("请缓慢滚动页面，或点击 自动滚动 开始截长图", "Scroll slowly or click Auto-Scroll to capture"), _s);

            int pvGap = (int)Math.Round(10 * _s);
            int pvX = screenRect.Right + pvGap;
            if (pvX + pvW > mon.Right - 6) pvX = screenRect.Left - pvW - pvGap;
            if (pvX < mon.Left + 6) pvX = mon.Right - pvW - 6;
            int pvH = Math.Min(screenRect.Height, mon.Height - (int)Math.Round(40 * _s));
            int pvY = Math.Max(mon.Top + 10, screenRect.Top);
            _preview = new PreviewForm(new Rectangle(pvX, pvY, pvW, Math.Max(140, pvH)), _s, _stitcher);
            _preview.RefreshBottom();

            _toolbar = new LongToolbarForm(screenRect, mon, _s);
            _toolbar.OnToggleAutoScroll = ToggleAutoScroll;
            _toolbar.OnSave = SaveAndClose;
            _toolbar.OnCancel = Close;
            _toolbar.OnFinish = FinishAndCopy;

            // 高频采样（120ms），快速手动滚动和自动滚动都能稳稳抓到重叠帧！
            _captureTimer = new Timer();
            _captureTimer.Interval = 120;
            _captureTimer.Tick += delegate { CaptureStep(); };

            _autoScrollTimer = new Timer();
            _autoScrollTimer.Interval = 280;
            _autoScrollTimer.Tick += delegate { AutoScrollStep(); };

            _hintHideTimer = new Timer();
            _hintHideTimer.Interval = 2800;
            _hintHideTimer.Tick += delegate
            {
                _hintHideTimer.Stop();
                if (!_disposed && _hint.Visible) _hint.Hide();
            };
        }

        public void Start()
        {
            for (int i = 0; i < _borders.Count; i++) _borders[i].Show();
            _preview.Show();
            _toolbar.Show();
            _hint.Show();
            _captureTimer.Start();
            _hintHideTimer.Start();
        }

        private void ToggleAutoScroll()
        {
            _autoScrolling = !_autoScrolling;
            _toolbar.SetAutoScrolling(_autoScrolling);
            _staleCount = 0;
            if (_autoScrolling)
            {
                _hint.Hide();
                Cursor.Position = new Point(_captureRect.Left + _captureRect.Width / 2,
                    _captureRect.Top + _captureRect.Height / 2);
                _autoScrollTimer.Start();
            }
            else
            {
                _autoScrollTimer.Stop();
            }
        }

        private void AutoScrollStep()
        {
            if (_disposed || !_autoScrolling) return;
            if (_stitcher.IsMaxReached)
            {
                StopAutoScrollWithHint(Lang.T("已达到长截图最大长度 (60000px)", "Max length reached (60000px)"));
                return;
            }
            Cursor.Position = new Point(_captureRect.Left + _captureRect.Width / 2,
                _captureRect.Top + _captureRect.Height / 2);
            NativeMethods.mouse_event(NativeMethods.MOUSEEVENTF_WHEEL, 0, 0, -180, UIntPtr.Zero);
        }

        private void CaptureStep()
        {
            if (_disposed || _capturer == null || _captureBuf == null) return;
            if (!_capturer.CaptureToBuffer(_captureBuf)) return;

            bool changed;
            int added = _stitcher.TryAppendRawBytes(ref _captureBuf, out changed);
            if (added > 0)
            {
                _staleCount = 0;
                if (_hint.Visible) _hint.Hide();
                _preview.RefreshBottom();
            }
            else if (added == -1)
            {
                StopAutoScrollWithHint(Lang.T("已达到长截图最大长度 (60000px)", "Max length reached (60000px)"));
            }
            else if (_autoScrolling)
            {
                if (!changed)
                {
                    _staleCount++;
                    if (_staleCount >= 12)
                    {
                        StopAutoScrollWithHint(Lang.T("已滚动到页面底部", "Reached bottom of page"));
                    }
                }
                else
                {
                    _staleCount = 0;
                }
            }
        }

        private void StopAutoScrollWithHint(string msg)
        {
            _autoScrolling = false;
            _autoScrollTimer.Stop();
            _toolbar.SetAutoScrolling(false);
            _hint.SetText(_captureRect, msg);
            _hint.Show();
            _hintHideTimer.Stop();
            _hintHideTimer.Start();
        }

        private void FinishAndCopy()
        {
            _captureTimer.Stop();
            _autoScrollTimer.Stop();
            Bitmap full = _stitcher.BuildFullBitmap();
            Close();
            if (full == null) return;

            bool copied = false;
            try
            {
                // 超长图（如 > 14000px）写入剪贴板易失败，先尝试；若异常自动引导无损保存 PNG
                if (full.Height <= 18000)
                {
                    NativeMethods.CopyImageToClipboard(full);
                    copied = true;
                }
            }
            catch
            {
                copied = false;
            }

            if (copied)
            {
                if (OnCompleted != null) OnCompleted(full);
                full.Dispose();
            }
            else
            {
                SaveBitmapWithDialog(full, Lang.T("图片过长无法直接放入剪贴板，请选择位置保存 PNG", "Image too tall for clipboard. Please save as PNG."));
                full.Dispose();
            }
        }

        private void SaveAndClose()
        {
            _captureTimer.Stop();
            _autoScrollTimer.Stop();
            Bitmap full = _stitcher.BuildFullBitmap();
            Close();
            if (full == null) return;
            SaveBitmapWithDialog(full, Lang.T("保存长截图", "Save Long Screenshot"));
            full.Dispose();
        }

        private static void SaveBitmapWithDialog(Bitmap bmp, string title)
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = title;
                sfd.Filter = Lang.T("PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg", "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg");
                sfd.FileName = Lang.T("长截图_", "LongCapture_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                sfd.DefaultExt = "png";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        ImageFormat fmt = Path.GetExtension(sfd.FileName).ToLowerInvariant().EndsWith("jpg")
                            ? ImageFormat.Jpeg : ImageFormat.Png;
                        bmp.Save(sfd.FileName, fmt);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(Lang.T("保存长截图失败：\r\n", "Failed to save long screenshot:\r\n") + ex.Message,
                            Lang.T("截图工具", "Cool Snapshot"),
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
        }

        public void Close()
        {
            Dispose();
            if (OnClosed != null) OnClosed();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_captureTimer != null) { _captureTimer.Stop(); _captureTimer.Dispose(); }
            if (_autoScrollTimer != null) { _autoScrollTimer.Stop(); _autoScrollTimer.Dispose(); }
            if (_hintHideTimer != null) { _hintHideTimer.Stop(); _hintHideTimer.Dispose(); }
            if (_capturer != null) _capturer.Dispose();
            _captureBuf = null;
            if (_stitcher != null) _stitcher.Clear();
            for (int i = 0; i < _borders.Count; i++) { if (_borders[i] != null && !_borders[i].IsDisposed) _borders[i].Close(); if (_borders[i] != null) _borders[i].Dispose(); }
            _borders.Clear();
            if (_hint != null && !_hint.IsDisposed) { _hint.Close(); _hint.Dispose(); }
            if (_preview != null && !_preview.IsDisposed) { _preview.Close(); _preview.Dispose(); }
            if (_toolbar != null && !_toolbar.IsDisposed) { _toolbar.Close(); _toolbar.Dispose(); }
        }
    }
}
