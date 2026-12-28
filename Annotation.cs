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

        public static readonly System.Windows.Forms.TextFormatFlags SharedTextFlags =
            System.Windows.Forms.TextFormatFlags.NoPadding |
            System.Windows.Forms.TextFormatFlags.NoPrefix |
            System.Windows.Forms.TextFormatFlags.Left |
            System.Windows.Forms.TextFormatFlags.Top;

        /// <summary>
        /// 精确测量文本紧凑包围尺寸，消除 TextRenderer.MeasureText 在短文本/数字（如 "789"）右侧多出的隐式留白，
        /// 让框内左右留白完全对称相等。
        /// </summary>
        public static Size MeasureTightTextSize(string text, Font font)
        {
            if (string.IsNullOrEmpty(text))
            {
                return new Size(0, font.Height);
            }
            // 使用哨兵字符差分法消去 DrawText DT_CALCRECT 自带的右侧 overhang/padding
            const string sentinel = "H";
            Size baseSentinel = System.Windows.Forms.TextRenderer.MeasureText(
                sentinel, font, new Size(int.MaxValue, int.MaxValue), SharedTextFlags);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int maxW = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                Size withSent = System.Windows.Forms.TextRenderer.MeasureText(
                    line + sentinel, font, new Size(int.MaxValue, int.MaxValue), SharedTextFlags);
                int w = withSent.Width - baseSentinel.Width;
                if (w < 0) w = 0;
                if (w > maxW) maxW = w;
            }
            int lineH = Math.Max((int)Math.Ceiling(font.Size * 1.25f), baseSentinel.Height);
            int totalH = lineH * Math.Max(1, lines.Length);
            return new Size(maxW, totalH);
        }

        public RectangleF GetTextBounds(Graphics g)
        {
            string display = string.IsNullOrEmpty(Text) ? " " : Text;
            Font f = GetSharedTextFont(FontSize);
            Size sz = MeasureTightTextSize(display, f);
            float w = Math.Max(6f, sz.Width);
            float h = Math.Max(f.Size * 1.25f, sz.Height);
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
                            // 与 TransparentTextBox 使用同一套 GDI TextRenderer 引擎（NoPadding | NoPrefix），
                            // 彻底消除单击选中与双击进入编辑时的文字位移/内边距/宽高抖动！
                            g.Restore(state);
                            state = g.Save();
                            Font f = GetSharedTextFont(FontSize);
                            Point pt = new Point((int)Math.Round(Start.X + offsetX), (int)Math.Round(Start.Y + offsetY));
                            System.Windows.Forms.TextRenderer.DrawText(g, Text, f, pt, Color, SharedTextFlags);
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
