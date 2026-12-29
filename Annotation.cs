using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SnapShot
{
    internal enum DrawTool
    {
        None = 0,
        Rect,
        Ellipse,
        Arrow,
        Brush,
        Mosaic,
        Text
    }

    internal class AnnotationItem
    {
        public DrawTool Tool;
        public Color Color;
        public float Width;
        public PointF Start;
        public PointF End;
        public List<PointF> Points;
        public string Text;
        public float FontSize;
        public int MosaicBlockSize;

        // 复用点数组缓存，消除高频画笔/马赛克拖动时的逐帧数组分配 GC 抖动
        private PointF[] _pointsArrayCache;
        private int _pointsArrayCount = -1;

        private static readonly Dictionary<int, Font> SharedTextFontCache = new Dictionary<int, Font>();
        private static readonly Dictionary<int, IntPtr> SharedGdiFontCache = new Dictionary<int, IntPtr>();
        private static IntPtr _sharedMeasureDc = IntPtr.Zero;

        public struct GdiTextMetrics
        {
            public int Width;
            public int Height;
            public int LineHeight;
            public int LineCount;
            public int Ascent;
            public int Descent;
            public int InternalLeading;
        }

        public static string NormalizeToEditText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        }

        public static string NormalizeToModelText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static IntPtr GetSharedGdiFont(int pixelH)
        {
            int key = Math.Max(8, Math.Min(144, pixelH));
            IntPtr hFont;
            if (!SharedGdiFontCache.TryGetValue(key, out hFont))
            {
                if (SharedGdiFontCache.Count >= 64)
                {
                    foreach (IntPtr old in SharedGdiFontCache.Values)
                    {
                        if (old != IntPtr.Zero) NativeMethods.DeleteObject(old);
                    }
                    SharedGdiFontCache.Clear();
                }
                hFont = NativeMethods.CreateFont(-key, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0,
                    NativeMethods.ANTIALIASED_QUALITY, 0, "Microsoft YaHei UI");
                SharedGdiFontCache[key] = hFont;
            }
            return hFont;
        }

        private static IntPtr EnsureMeasureDc()
        {
            if (_sharedMeasureDc == IntPtr.Zero)
            {
                IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
                if (screenDc != IntPtr.Zero)
                {
                    _sharedMeasureDc = NativeMethods.CreateCompatibleDC(screenDc);
                    NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
            return _sharedMeasureDc;
        }

        /// <summary>
        /// 统一单一真相源：使用与 EDIT 及 DrawTextCrisp 100% 同源的 GDI ANTIALIASED_QUALITY(4) 字体度量文字尺寸与行高。
        /// 彻底消除聚焦态、失焦态、保存态的换行裁切、框宽不足、光标偏移问题。
        /// </summary>
        public static GdiTextMetrics MeasureGdiText(string text, string fontName, float fontSizePx)
        {
            GdiTextMetrics m = new GdiTextMetrics();
            if (float.IsNaN(fontSizePx) || float.IsInfinity(fontSizePx)) fontSizePx = 20f;
            int pixelH = Math.Max(8, Math.Min(144, (int)Math.Round(fontSizePx)));
            string norm = NormalizeToModelText(text);
            string[] lines = norm.Split('\n');
            m.LineCount = Math.Max(1, lines.Length);

            IntPtr dc = EnsureMeasureDc();
            if (dc == IntPtr.Zero)
            {
                m.LineHeight = (int)Math.Ceiling(pixelH * 1.35f);
                m.Height = m.LineHeight * m.LineCount;
                m.Ascent = pixelH;
                m.Descent = m.LineHeight - pixelH;
                m.InternalLeading = Math.Max(0, pixelH / 3);
                return m;
            }

            IntPtr hFont = (string.IsNullOrEmpty(fontName) || fontName == "Microsoft YaHei UI")
                ? GetSharedGdiFont(pixelH)
                : NativeMethods.CreateFont(-pixelH, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0,
                    NativeMethods.ANTIALIASED_QUALITY, 0, fontName);
            bool ownFont = !(string.IsNullOrEmpty(fontName) || fontName == "Microsoft YaHei UI");
            IntPtr oldFont = NativeMethods.SelectObject(dc, hFont);
            try
            {
                NativeMethods.TEXTMETRIC tm;
                if (NativeMethods.GetTextMetrics(dc, out tm))
                {
                    m.LineHeight = Math.Max(pixelH, tm.tmHeight);
                    m.Ascent = tm.tmAscent;
                    m.Descent = tm.tmDescent;
                    m.InternalLeading = tm.tmInternalLeading;
                }
                else
                {
                    m.LineHeight = (int)Math.Ceiling(pixelH * 1.35f);
                    m.Ascent = pixelH;
                    m.Descent = m.LineHeight - pixelH;
                    m.InternalLeading = Math.Max(0, pixelH / 3);
                }

                int maxW = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    string ln = lines[i];
                    if (ln.Length == 0) continue;
                    Size sz;
                    if (NativeMethods.GetTextExtentPoint32(dc, ln, ln.Length, out sz) && sz.Width > maxW)
                    {
                        maxW = sz.Width;
                    }
                }
                m.Width = maxW;
                m.Height = m.LineHeight * m.LineCount;
            }
            finally
            {
                NativeMethods.SelectObject(dc, oldFont);
                if (ownFont && hFont != IntPtr.Zero) NativeMethods.DeleteObject(hFont);
            }
            return m;
        }

        public static int MeasureGdiLinePrefixWidth(string linePrefix, float fontSizePx)
        {
            if (string.IsNullOrEmpty(linePrefix)) return 0;
            return MeasureGdiText(linePrefix, "Microsoft YaHei UI", fontSizePx).Width;
        }

        private static Font GetSharedTextFont(float fontSize)
        {
            if (float.IsNaN(fontSize) || float.IsInfinity(fontSize)) fontSize = 20f;
            int key = (int)Math.Round(Math.Max(8f, Math.Min(144f, fontSize)));
            Font f;
            if (!SharedTextFontCache.TryGetValue(key, out f))
            {
                if (SharedTextFontCache.Count >= 64)
                {
                    foreach (Font old in SharedTextFontCache.Values) { if (old != null) old.Dispose(); }
                    SharedTextFontCache.Clear();
                }
                f = new Font("Microsoft YaHei UI", (float)key, FontStyle.Regular, GraphicsUnit.Pixel);
                SharedTextFontCache[key] = f;
            }
            return f;
        }

        private PointF[] GetPointsArrayFast()
        {
            int cnt = Points.Count;
            if (_pointsArrayCache == null || _pointsArrayCache.Length < cnt)
            {
                _pointsArrayCache = new PointF[Math.Max(cnt, 64)];
                _pointsArrayCount = -1;
            }
            if (_pointsArrayCount != cnt)
            {
                Points.CopyTo(_pointsArrayCache, 0);
                _pointsArrayCount = cnt;
            }
            return _pointsArrayCache;
        }

        public void InvalidatePointCache()
        {
            _pointsArrayCount = -1;
        }

        public AnnotationItem()
        {
            Points = new List<PointF>();
            Text = "";
            FontSize = 20f;
            MosaicBlockSize = 12;
        }

        public AnnotationItem Clone()
        {
            AnnotationItem copy = new AnnotationItem();
            copy.Tool = Tool;
            copy.Color = Color;
            copy.Width = Width;
            copy.Start = Start;
            copy.End = End;
            copy.Points = new List<PointF>(Points);
            copy.Text = Text;
            copy.FontSize = FontSize;
            copy.MosaicBlockSize = MosaicBlockSize;
            return copy;
        }

        public RectangleF GetRect()
        {
            float x = Math.Min(Start.X, End.X);
            float y = Math.Min(Start.Y, End.Y);
            float w = Math.Abs(End.X - Start.X);
            float h = Math.Abs(End.Y - Start.Y);
            return new RectangleF(x, y, w, h);
        }

        /// <summary>
        /// 直接在托管 Bitmap 的真实背景像素上执行原生 GDI ANTIALIASED_QUALITY(4) TextOut 混色，
        /// 彻底规避 Graphics.FromImage(Format32bppArgb).GetHdc() 返回全黑临时 DC 导致白底文字出现暗红/黑边的问题。
        /// </summary>
        public static void DrawTextCrispToBitmap(Bitmap dst, string text, string fontName, float fontSizePx, int x, int y, Color color)
        {
            if (dst == null || string.IsNullOrEmpty(text)) return;
            if (float.IsNaN(fontSizePx) || float.IsInfinity(fontSizePx)) fontSizePx = 20f;
            int pixelH = Math.Max(8, Math.Min(144, (int)Math.Round(fontSizePx)));
            string face = string.IsNullOrEmpty(fontName) ? "Microsoft YaHei UI" : fontName;
            string[] lines = NormalizeToModelText(text).Split('\n');

            GdiTextMetrics gm = MeasureGdiText(text, face, pixelH);
            int lineH = gm.LineHeight;
            int boxW = Math.Max(8, gm.Width + 6);
            int boxH = Math.Max(4, lineH * Math.Max(1, lines.Length) + 2);

            Rectangle clipRect = Rectangle.Intersect(new Rectangle(x, y, boxW, boxH), new Rectangle(0, 0, dst.Width, dst.Height));
            if (clipRect.Width <= 0 || clipRect.Height <= 0) return;

            int dw = clipRect.Width;
            int dh = clipRect.Height;
            int drawOffX = x - clipRect.X;
            int drawOffY = y - clipRect.Y;

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return;
            IntPtr memDc = IntPtr.Zero, hbm = IntPtr.Zero, oldBm = IntPtr.Zero, hFont = IntPtr.Zero, oldFont = IntPtr.Zero;
            bool ownFont = !(face == "Microsoft YaHei UI");
            try
            {
                IntPtr pBits;
                memDc = NativeMethods.CreateCompatibleDC(screenDc);
                hbm = NativeMethods.CreateTopDownDib(screenDc, dw, dh, out pBits);
                if (memDc == IntPtr.Zero || hbm == IntPtr.Zero || pBits == IntPtr.Zero) return;
                oldBm = NativeMethods.SelectObject(memDc, hbm);

                int len = dw * dh * 4;
                byte[] beforeBuf = new byte[len];
                BitmapData bd = dst.LockBits(clipRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = dw * 4;
                    for (int row = 0; row < dh; row++)
                    {
                        Marshal.Copy(IntPtr.Add(bd.Scan0, row * bd.Stride), beforeBuf, row * rowBytes, rowBytes);
                    }
                    Marshal.Copy(beforeBuf, 0, pBits, len);

                    hFont = ownFont
                        ? NativeMethods.CreateFont(-pixelH, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0,
                            NativeMethods.ANTIALIASED_QUALITY, 0, face)
                        : GetSharedGdiFont(pixelH);
                    oldFont = NativeMethods.SelectObject(memDc, hFont);
                    NativeMethods.SetBkMode(memDc, NativeMethods.TRANSPARENT_BK);
                    NativeMethods.SetTextColor(memDc, ColorTranslator.ToWin32(color));

                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Length > 0)
                        {
                            NativeMethods.TextOut(memDc, drawOffX, drawOffY + i * lineH, lines[i], lines[i].Length);
                        }
                    }
                    NativeMethods.GdiFlush();

                    byte[] afterBuf = new byte[len];
                    Marshal.Copy(pBits, afterBuf, 0, len);
                    // GDI TextOut 会把 32bpp DIB 被绘制像素的 Alpha 字节清零，逐像素还原原 Alpha 字节
                    for (int i = 3; i < len; i += 4)
                    {
                        afterBuf[i] = beforeBuf[i];
                    }
                    for (int row = 0; row < dh; row++)
                    {
                        Marshal.Copy(afterBuf, row * rowBytes, IntPtr.Add(bd.Scan0, row * bd.Stride), rowBytes);
                    }
                }
                finally
                {
                    dst.UnlockBits(bd);
                }
            }
            finally
            {
                if (memDc != IntPtr.Zero)
                {
                    if (oldFont != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldFont);
                    if (oldBm != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldBm);
                    NativeMethods.DeleteDC(memDc);
                }
                if (ownFont && hFont != IntPtr.Zero) NativeMethods.DeleteObject(hFont);
                if (hbm != IntPtr.Zero) NativeMethods.DeleteObject(hbm);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>
        /// 使用与 Win32 EDIT 控件 100% 同源的 GDI ANTIALIASED_QUALITY(4) 在真实背景像素上直接混色绘制：
        /// 字形、字距、行高、基线、Gamma 与粗细在聚焦编辑态 / 失焦态 / 保存态下逐字节一致，零彩边零抖动！
        /// </summary>
        public static void DrawTextCrisp(Graphics g, string text, string fontName, float fontSizePx, float x, float y, Color color)
        {
            if (g == null || string.IsNullOrEmpty(text)) return;
            if (float.IsNaN(fontSizePx) || float.IsInfinity(fontSizePx)) fontSizePx = 20f;
            int pixelH = Math.Max(8, Math.Min(144, (int)Math.Round(fontSizePx)));
            string face = string.IsNullOrEmpty(fontName) ? "Microsoft YaHei UI" : fontName;
            string[] lines = NormalizeToModelText(text).Split('\n');

            GdiTextMetrics gm = MeasureGdiText(text, face, pixelH);
            int lineH = gm.LineHeight;
            int boxW = Math.Max(8, gm.Width + 6);
            int boxH = Math.Max(4, lineH * Math.Max(1, lines.Length) + 2);

            // 获取当前 GDI+ Transform 偏移和裁剪区（g.GetHdc 会忽略 GDI+ Transform）
            float tx = 0f, ty = 0f;
            using (Matrix mx = g.Transform)
            {
                tx = mx.OffsetX;
                ty = mx.OffsetY;
            }
            int devX = (int)Math.Round(x + tx);
            int devY = (int)Math.Round(y + ty);

            Rectangle clipRect = new Rectangle(devX, devY, boxW, boxH);
            if (!g.IsClipEmpty)
            {
                RectangleF cb = g.ClipBounds;
                float cl = Math.Max(-100000f, Math.Min(100000f, cb.Left + tx));
                float ct = Math.Max(-100000f, Math.Min(100000f, cb.Top + ty));
                float cr = Math.Max(-100000f, Math.Min(100000f, cb.Right + tx));
                float cbB = Math.Max(-100000f, Math.Min(100000f, cb.Bottom + ty));
                Rectangle crInt = Rectangle.FromLTRB((int)Math.Floor(cl), (int)Math.Floor(ct), (int)Math.Ceiling(cr), (int)Math.Ceiling(cbB));
                clipRect = Rectangle.Intersect(clipRect, crInt);
            }
            if (clipRect.Width <= 0 || clipRect.Height <= 0) return;

            int dw = clipRect.Width;
            int dh = clipRect.Height;
            int drawOffX = devX - clipRect.X;
            int drawOffY = devY - clipRect.Y;

            // 先尝试直接拷贝目标背景像素，用原生 GDI TextOut(TRANSPARENT, AA4) 混色后还原 Alpha 再写回
            bool directOk = false;
            IntPtr targetHdc = IntPtr.Zero;
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc != IntPtr.Zero)
            {
                IntPtr memDc = IntPtr.Zero;
                IntPtr hbm = IntPtr.Zero;
                IntPtr oldBm = IntPtr.Zero;
                IntPtr hFont = IntPtr.Zero;
                IntPtr oldFont = IntPtr.Zero;
                bool ownFont = !(face == "Microsoft YaHei UI");
                try
                {
                    IntPtr pBits;
                    memDc = NativeMethods.CreateCompatibleDC(screenDc);
                    hbm = NativeMethods.CreateTopDownDib(screenDc, dw, dh, out pBits);
                    if (memDc != IntPtr.Zero && hbm != IntPtr.Zero && pBits != IntPtr.Zero)
                    {
                        oldBm = NativeMethods.SelectObject(memDc, hbm);
                        targetHdc = g.GetHdc();
                        bool bltOk = NativeMethods.BitBlt(memDc, 0, 0, dw, dh, targetHdc, clipRect.X, clipRect.Y, NativeMethods.SRCCOPY);
                        if (bltOk)
                        {
                            int len = dw * dh * 4;
                            byte[] beforeBuf = new byte[len];
                            Marshal.Copy(pBits, beforeBuf, 0, len);
                            bool hasAnyAlpha255 = false;
                            for (int i = 3; i < len; i += 4)
                            {
                                if (beforeBuf[i] != 0) { hasAnyAlpha255 = true; break; }
                            }

                            hFont = ownFont
                                ? NativeMethods.CreateFont(-pixelH, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0,
                                    NativeMethods.ANTIALIASED_QUALITY, 0, face)
                                : GetSharedGdiFont(pixelH);
                            oldFont = NativeMethods.SelectObject(memDc, hFont);
                            NativeMethods.SetBkMode(memDc, NativeMethods.TRANSPARENT_BK);
                            NativeMethods.SetTextColor(memDc, ColorTranslator.ToWin32(color));

                            for (int i = 0; i < lines.Length; i++)
                            {
                                if (lines[i].Length > 0)
                                {
                                    NativeMethods.TextOut(memDc, drawOffX, drawOffY + i * lineH, lines[i], lines[i].Length);
                                }
                            }
                            NativeMethods.GdiFlush();

                            // GDI TextOut 会将 32bpp DIB 被改动像素的 Alpha 字节清零，必须还原为原 Alpha（消除 ARGB 透明洞）
                            if (hasAnyAlpha255)
                            {
                                byte[] afterBuf = new byte[len];
                                Marshal.Copy(pBits, afterBuf, 0, len);
                                for (int i = 3; i < len; i += 4)
                                {
                                    if (afterBuf[i] != beforeBuf[i]) afterBuf[i] = beforeBuf[i];
                                }
                                Marshal.Copy(afterBuf, 0, pBits, len);
                            }

                            NativeMethods.BitBlt(targetHdc, clipRect.X, clipRect.Y, dw, dh, memDc, 0, 0, NativeMethods.SRCCOPY);
                            directOk = true;
                        }
                    }
                }
                catch
                {
                    directOk = false;
                }
                finally
                {
                    if (targetHdc != IntPtr.Zero)
                    {
                        try { g.ReleaseHdc(targetHdc); } catch { }
                    }
                    if (memDc != IntPtr.Zero)
                    {
                        if (oldFont != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldFont);
                        if (oldBm != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldBm);
                        NativeMethods.DeleteDC(memDc);
                    }
                    if (ownFont && hFont != IntPtr.Zero) NativeMethods.DeleteObject(hFont);
                    if (hbm != IntPtr.Zero) NativeMethods.DeleteObject(hbm);
                    NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }

            if (directOk) return;

            // 兜底：若目标 HDC 不可拷贝，回退到纯灰阶 Alpha 遮罩（无彩边）
            screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return;
            IntPtr fMemDc = IntPtr.Zero, fHbm = IntPtr.Zero, fOldBm = IntPtr.Zero, fFont = IntPtr.Zero, fOldFont = IntPtr.Zero;
            bool fOwnFont = !(face == "Microsoft YaHei UI");
            byte[] fBuf;
            try
            {
                IntPtr pBits;
                fMemDc = NativeMethods.CreateCompatibleDC(screenDc);
                fFont = fOwnFont
                    ? NativeMethods.CreateFont(-pixelH, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0,
                        NativeMethods.ANTIALIASED_QUALITY, 0, face)
                    : GetSharedGdiFont(pixelH);
                fOldFont = NativeMethods.SelectObject(fMemDc, fFont);
                fHbm = NativeMethods.CreateTopDownDib(screenDc, boxW, boxH, out pBits);
                fOldBm = NativeMethods.SelectObject(fMemDc, fHbm);
                NativeMethods.SetBkMode(fMemDc, 2);
                NativeMethods.SetBkColor(fMemDc, 0x000000);
                NativeMethods.SetTextColor(fMemDc, 0xFFFFFF);
                fBuf = new byte[boxW * boxH * 4];
                Marshal.Copy(fBuf, 0, pBits, fBuf.Length);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Length > 0) NativeMethods.TextOut(fMemDc, 0, i * lineH, lines[i], lines[i].Length);
                }
                NativeMethods.GdiFlush();
                Marshal.Copy(pBits, fBuf, 0, fBuf.Length);
            }
            finally
            {
                if (fMemDc != IntPtr.Zero)
                {
                    if (fOldFont != IntPtr.Zero) NativeMethods.SelectObject(fMemDc, fOldFont);
                    if (fOldBm != IntPtr.Zero) NativeMethods.SelectObject(fMemDc, fOldBm);
                    NativeMethods.DeleteDC(fMemDc);
                }
                if (fOwnFont && fFont != IntPtr.Zero) NativeMethods.DeleteObject(fFont);
                if (fHbm != IntPtr.Zero) NativeMethods.DeleteObject(fHbm);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }

            using (Bitmap txtBmp = new Bitmap(boxW, boxH, PixelFormat.Format32bppArgb))
            {
                BitmapData bd = txtBmp.LockBits(new Rectangle(0, 0, boxW, boxH), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                int stride = Math.Abs(bd.Stride);
                byte[] dst = new byte[stride * boxH];
                double ca = color.A / 255.0;
                for (int yy = 0; yy < boxH; yy++)
                {
                    int dr = yy * stride;
                    int sr = yy * boxW * 4;
                    for (int xx = 0; xx < boxW; xx++)
                    {
                        int aVal = fBuf[sr + xx * 4 + 1];
                        if (aVal == 0) continue;
                        dst[dr + xx * 4 + 0] = color.B;
                        dst[dr + xx * 4 + 1] = color.G;
                        dst[dr + xx * 4 + 2] = color.R;
                        dst[dr + xx * 4 + 3] = (byte)Math.Round(aVal * ca);
                    }
                }
                Marshal.Copy(dst, 0, bd.Scan0, dst.Length);
                txtBmp.UnlockBits(bd);

                GraphicsState gst = g.Save();
                g.CompositingMode = CompositingMode.SourceOver;
                g.DrawImageUnscaled(txtBmp, (int)Math.Round(x), (int)Math.Round(y));
                g.Restore(gst);
            }
        }

        public static readonly System.Windows.Forms.TextFormatFlags SharedTextFlags =
            System.Windows.Forms.TextFormatFlags.NoPadding |
            System.Windows.Forms.TextFormatFlags.NoPrefix |
            System.Windows.Forms.TextFormatFlags.Left |
            System.Windows.Forms.TextFormatFlags.Top;

        /// <summary>
        /// 精确测量文本紧凑包围尺寸：直接委托给与 EDIT / DrawTextCrisp 同源的 MeasureGdiText，
        /// 消除行高与宽度偏差。
        /// </summary>
        public static Size MeasureTightTextSize(string text, Font font)
        {
            float px = (font != null) ? font.Size : 20f;
            string face = (font != null) ? font.Name : "Microsoft YaHei UI";
            GdiTextMetrics gm = MeasureGdiText(text, face, px);
            return new Size(gm.Width, gm.Height);
        }

        public RectangleF GetTextBounds(Graphics g)
        {
            GdiTextMetrics gm = MeasureGdiText(Text, "Microsoft YaHei UI", FontSize);
            float w = Math.Max(6f, gm.Width);
            float h = Math.Max(gm.LineHeight, gm.Height);
            return new RectangleF(Start.X, Start.Y, w, h);
        }

        public RectangleF GetBounds(Graphics g)
        {
            if (Tool == DrawTool.Text)
            {
                return GetTextBounds(g);
            }
            if (Tool == DrawTool.Brush || Tool == DrawTool.Mosaic)
            {
                if (Points.Count == 0) return RectangleF.Empty;
                float minX = Points[0].X, maxX = Points[0].X;
                float minY = Points[0].Y, maxY = Points[0].Y;
                for (int i = 1; i < Points.Count; i++)
                {
                    PointF p = Points[i];
                    if (p.X < minX) minX = p.X;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.Y > maxY) maxY = p.Y;
                }
                float pad = Math.Max(Width, Tool == DrawTool.Mosaic ? Width * 2.5f : Width);
                return RectangleF.FromLTRB(minX - pad, minY - pad, maxX + pad, maxY + pad);
            }
            return GetRect();
        }

        public void Offset(float dx, float dy)
        {
            Start = new PointF(Start.X + dx, Start.Y + dy);
            End = new PointF(End.X + dx, End.Y + dy);
            for (int i = 0; i < Points.Count; i++)
            {
                Points[i] = new PointF(Points[i].X + dx, Points[i].Y + dy);
            }
            _pointsArrayCount = -1;
        }

        public void CopyGeometryFrom(AnnotationItem src, float dx, float dy)
        {
            Start = new PointF(src.Start.X + dx, src.Start.Y + dy);
            End = new PointF(src.End.X + dx, src.End.Y + dy);
            int cnt = src.Points.Count;
            if (Points.Count != cnt)
            {
                Points.Clear();
                for (int i = 0; i < cnt; i++) Points.Add(new PointF(src.Points[i].X + dx, src.Points[i].Y + dy));
            }
            else
            {
                for (int i = 0; i < cnt; i++) Points[i] = new PointF(src.Points[i].X + dx, src.Points[i].Y + dy);
            }
            _pointsArrayCount = -1;
        }

        public void ScaleFromRect(RectangleF oldBounds, RectangleF newBounds)
        {
            if (oldBounds.Width < 1f || oldBounds.Height < 1f) return;
            if (Tool == DrawTool.Rect || Tool == DrawTool.Ellipse)
            {
                Start = new PointF(newBounds.Left, newBounds.Top);
                End = new PointF(newBounds.Right, newBounds.Bottom);
            }
            else if (Tool == DrawTool.Brush)
            {
                for (int i = 0; i < Points.Count; i++)
                {
                    float rx = (Points[i].X - oldBounds.Left) / oldBounds.Width;
                    float ry = (Points[i].Y - oldBounds.Top) / oldBounds.Height;
                    Points[i] = new PointF(newBounds.Left + rx * newBounds.Width, newBounds.Top + ry * newBounds.Height);
                }
                _pointsArrayCount = -1;
            }
        }

        public bool HitTest(PointF pt, Graphics g, float tol)
        {
            if (Tool == DrawTool.Text)
            {
                RectangleF tb = GetTextBounds(g);
                return RectangleF.Inflate(tb, tol * 0.5f, tol * 0.5f).Contains(pt);
            }
            if (Tool == DrawTool.Rect)
            {
                RectangleF r = GetRect();
                float t = Math.Max(tol, Width * 0.7f);
                if (r.Width < t * 2 || r.Height < t * 2)
                {
                    return RectangleF.Inflate(r, t, t).Contains(pt);
                }
                bool inOuter = RectangleF.Inflate(r, t, t).Contains(pt);
                bool inInner = RectangleF.Inflate(r, -t, -t).Contains(pt);
                return inOuter && !inInner;
            }
            if (Tool == DrawTool.Ellipse)
            {
                RectangleF r = GetRect();
                float a = r.Width / 2f;
                float b = r.Height / 2f;
                if (a < 2f || b < 2f) return RectangleF.Inflate(r, tol, tol).Contains(pt);
                float cx = r.Left + a;
                float cy = r.Top + b;
                float dx = pt.X - cx;
                float dy = pt.Y - cy;
                float t = Math.Max(tol, Width * 0.8f);
                float normOuter = (dx * dx) / ((a + t) * (a + t)) + (dy * dy) / ((b + t) * (b + t));
                float aIn = Math.Max(1f, a - t);
                float bIn = Math.Max(1f, b - t);
                float normInner = (dx * dx) / (aIn * aIn) + (dy * dy) / (bIn * bIn);
                if (a <= t || b <= t) return normOuter <= 1.0f;
                return normOuter <= 1.0f && normInner >= 1.0f;
            }
            if (Tool == DrawTool.Arrow)
            {
                float t = Math.Max(tol + 2f, Width * 1.4f);
                return DistanceToSegment(pt, Start, End) <= t;
            }
            if (Tool == DrawTool.Brush)
            {
                float t = Math.Max(tol, Width);
                if (Points.Count == 1) return Distance(pt, Points[0]) <= t;
                for (int i = 0; i < Points.Count - 1; i++)
                {
                    if (DistanceToSegment(pt, Points[i], Points[i + 1]) <= t) return true;
                }
                return false;
            }
            return false;
        }

        private static float Distance(PointF a, PointF b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float DistanceToSegment(PointF p, PointF a, PointF b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float lenSq = dx * dx + dy * dy;
            if (lenSq < 0.001f) return Distance(p, a);
            float t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            PointF proj = new PointF(a.X + t * dx, a.Y + t * dy);
            return Distance(p, proj);
        }

        public void Render(Graphics g, float offsetX, float offsetY, Bitmap mosaicSource)
        {
            if (Tool == DrawTool.None) return;

            GraphicsState state = g.Save();
            g.TranslateTransform(offsetX, offsetY);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            try
            {
                switch (Tool)
                {
                    case DrawTool.Rect:
                        {
                            RectangleF r = GetRect();
                            if (r.Width > 0.5f || r.Height > 0.5f)
                            {
                                using (Pen p = new Pen(Color, Width))
                                {
                                    p.LineJoin = LineJoin.Round;
                                    g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                                }
                            }
                        }
                        break;

                    case DrawTool.Ellipse:
                        {
                            RectangleF r = GetRect();
                            if (r.Width > 0.5f || r.Height > 0.5f)
                            {
                                using (Pen p = new Pen(Color, Width))
                                {
                                    g.DrawEllipse(p, r);
                                }
                            }
                        }
                        break;

                    case DrawTool.Arrow:
                        DrawArrow(g, Start, End, Color, Width);
                        break;

                    case DrawTool.Brush:
                        if (Points.Count == 1)
                        {
                            using (SolidBrush b = new SolidBrush(Color))
                            {
                                float rad = Width / 2f;
                                g.FillEllipse(b, Points[0].X - rad, Points[0].Y - rad, Width, Width);
                            }
                        }
                        else if (Points.Count >= 2)
                        {
                            using (Pen p = new Pen(Color, Width))
                            {
                                p.StartCap = LineCap.Round;
                                p.EndCap = LineCap.Round;
                                p.LineJoin = LineJoin.Round;
                                PointF[] arr = GetPointsArrayFast();
                                if (arr.Length == Points.Count) g.DrawLines(p, arr);
                                else
                                {
                                    PointF[] sub = new PointF[Points.Count];
                                    Array.Copy(arr, sub, Points.Count);
                                    g.DrawLines(p, sub);
                                }
                            }
                        }
                        break;

                    case DrawTool.Mosaic:
                        if (mosaicSource != null && Points.Count > 0)
                        {
                            using (TextureBrush tb = new TextureBrush(mosaicSource, WrapMode.Clamp))
                            {
                                float mw = Math.Max(12f, Width * 4.5f);
                                if (Points.Count == 1)
                                {
                                    float r = mw / 2f;
                                    g.FillEllipse(tb, Points[0].X - r, Points[0].Y - r, mw, mw);
                                }
                                else
                                {
                                    using (Pen mp = new Pen(tb, mw))
                                    {
                                        mp.StartCap = LineCap.Round;
                                        mp.EndCap = LineCap.Round;
                                        mp.LineJoin = LineJoin.Round;
                                        PointF[] arr = GetPointsArrayFast();
                                        if (arr.Length == Points.Count) g.DrawLines(mp, arr);
                                        else
                                        {
                                            PointF[] sub = new PointF[Points.Count];
                                            Array.Copy(arr, sub, Points.Count);
                                            g.DrawLines(mp, sub);
                                        }
                                    }
                                }
                            }
                        }
                        break;

                    case DrawTool.Text:
                        if (!string.IsNullOrEmpty(Text))
                        {
                            // g.TranslateTransform(offsetX, offsetY) 已在顶部生效，此处直接传 Start 避免双重偏移！
                            DrawTextCrisp(g, Text, "Microsoft YaHei UI", FontSize, Start.X, Start.Y, Color);
                        }
                        break;
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        private static void DrawArrow(Graphics g, PointF start, PointF end, Color color, float width)
        {
            float dx = end.X - start.X;
            float dy = end.Y - start.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 2f) return;

            float ux = dx / len;
            float uy = dy / len;
            float px = -uy;
            float py = ux;

            float headLen = Math.Min(len * 0.7f, 12f + width * 3.2f);
            float headHalfW = headLen * 0.50f;
            float shaftHalfStart = Math.Max(0.8f, width * 0.35f);
            float shaftHalfEnd = Math.Max(1.6f, width * 0.95f);

            PointF baseCenter = new PointF(end.X - ux * headLen, end.Y - uy * headLen);
            PointF[] poly = new PointF[]
            {
                new PointF(start.X + px * shaftHalfStart, start.Y + py * shaftHalfStart),
                new PointF(baseCenter.X + px * shaftHalfEnd, baseCenter.Y + py * shaftHalfEnd),
                new PointF(baseCenter.X + px * headHalfW, baseCenter.Y + py * headHalfW),
                end,
                new PointF(baseCenter.X - px * headHalfW, baseCenter.Y - py * headHalfW),
                new PointF(baseCenter.X - px * shaftHalfEnd, baseCenter.Y - py * shaftHalfEnd),
                new PointF(start.X - px * shaftHalfStart, start.Y - py * shaftHalfStart)
            };

            using (SolidBrush b = new SolidBrush(color))
            {
                g.FillPolygon(b, poly);
            }
        }

        public static Bitmap BuildMosaicFromBits(IntPtr srcScan0, int w, int h, int stride, int blockSize)
        {
            if (srcScan0 == IntPtr.Zero || w < 1 || h < 1) return null;
            if (blockSize < 4) blockSize = 10;

            Bitmap result = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            BitmapData dstData = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                int bytes = Math.Abs(stride) * h;
                int dstStride = dstData.Stride;
                int dstBytes = Math.Abs(dstStride) * h;
                byte[] srcBuf = new byte[bytes];
                byte[] dstBuf = new byte[dstBytes];
                Marshal.Copy(srcScan0, srcBuf, 0, bytes);

                for (int by = 0; by < h; by += blockSize)
                {
                    int maxY = Math.Min(h, by + blockSize);
                    for (int bx = 0; bx < w; bx += blockSize)
                    {
                        int maxX = Math.Min(w, bx + blockSize);
                        long sumR = 0, sumG = 0, sumB = 0;
                        int count = 0;
                        for (int y = by; y < maxY; y += 2)
                        {
                            int row = y * stride;
                            for (int x = bx; x < maxX; x += 2)
                            {
                                int idx = row + x * 4;
                                sumB += srcBuf[idx];
                                sumG += srcBuf[idx + 1];
                                sumR += srcBuf[idx + 2];
                                count++;
                            }
                        }
                        if (count == 0) continue;
                        byte avgB = (byte)(sumB / count);
                        byte avgG = (byte)(sumG / count);
                        byte avgR = (byte)(sumR / count);

                        for (int y = by; y < maxY; y++)
                        {
                            int row = y * dstStride;
                            for (int x = bx; x < maxX; x++)
                            {
                                int idx = row + x * 4;
                                dstBuf[idx] = avgB;
                                dstBuf[idx + 1] = avgG;
                                dstBuf[idx + 2] = avgR;
                                dstBuf[idx + 3] = 255;
                            }
                        }
                    }
                }
                Marshal.Copy(dstBuf, 0, dstData.Scan0, dstBytes);
            }
            finally
            {
                result.UnlockBits(dstData);
            }
            return result;
        }

        public static Bitmap BuildMosaicBitmap(Bitmap source, int blockSize)
        {
            if (source == null || source.Width < 1 || source.Height < 1) return null;
            BitmapData srcData = source.LockBits(new Rectangle(0, 0, source.Width, source.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                return BuildMosaicFromBits(srcData.Scan0, source.Width, source.Height, srcData.Stride, blockSize);
            }
            finally
            {
                source.UnlockBits(srcData);
            }
        }
    }
}
