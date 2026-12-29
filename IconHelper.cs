using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SnapShot
{
    internal static class IconHelper
    {
        private static readonly Dictionary<string, Bitmap> IconCache = new Dictionary<string, Bitmap>();
        private static readonly Dictionary<string, Bitmap> CornerBtnCache = new Dictionary<string, Bitmap>();
        private static readonly Dictionary<string, Bitmap> PanelBgCache = new Dictionary<string, Bitmap>();
        private const int MaxCacheEntries = 256;

        public static Icon CreateAppIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("app.ico"))
                {
                    if (s != null)
                    {
                        return new Icon(s);
                    }
                }
            }
            catch
            {
            }
            try
            {
                Icon assoc = Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
                if (assoc != null) return assoc;
            }
            catch
            {
            }
            return SystemIcons.Application;
        }

        public static Bitmap LoadAppLogo()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("logo.png"))
                {
                    if (s != null)
                    {
                        using (Image img = Image.FromStream(s))
                        {
                            return new Bitmap(img);
                        }
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            if (d <= 0.1f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void TrimCache(Dictionary<string, Bitmap> cache)
        {
            if (cache.Count < MaxCacheEntries) return;
            foreach (Bitmap old in cache.Values)
            {
                if (old != null) old.Dispose();
            }
            cache.Clear();
        }

        /// <summary>
        /// 全软件统一的 4× 超采样高清矢量图标绘制（带缓存），消除小尺寸锯齿、发虚与毛刺。
        /// </summary>
        public static void DrawCrispIcon(Graphics g, string id, Rectangle b, Color c, float s)
        {
            if (g == null || string.IsNullOrEmpty(id) || b.Width < 2 || b.Height < 2) return;
            if (s < 0.75f) s = 0.75f;
            int w = b.Width;
            int h = b.Height;
            int sKey = (int)Math.Round(s * 100f);
            string key = id + "|" + w + "|" + h + "|" + c.ToArgb() + "|" + sKey;

            Bitmap bmp;
            if (!IconCache.TryGetValue(key, out bmp))
            {
                TrimCache(IconCache);
                bmp = RenderIcon4x(id, w, h, c, s);
                IconCache[key] = bmp;
            }
            g.DrawImageUnscaled(bmp, b.X, b.Y);
        }

        public static void DrawCrispIcon(Graphics g, string id, float cx, float cy, int boxSize, Color c, float s)
        {
            int x = (int)Math.Round(cx - boxSize / 2f);
            int y = (int)Math.Round(cy - boxSize / 2f);
            DrawCrispIcon(g, id, new Rectangle(x, y, boxSize, boxSize), c, s);
        }

        private static Bitmap RenderIcon4x(string id, int w, int h, Color c, float s)
        {
            const int ss = 4;
            int hiW = w * ss;
            int hiH = h * ss;
            Bitmap hi = new Bitmap(hiW, hiH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(hi))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float cx = hiW * 0.5f;
                float cy = hiH * 0.5f;
                float u = 7.6f * s * ss;
                float maxU = Math.Min(hiW, hiH) * 0.36f;
                if (u > maxU) u = maxU;
                float pw = Math.Max(1.6f * ss, 1.55f * s * ss);

                using (Pen p = new Pen(c, pw))
                using (SolidBrush br = new SolidBrush(c))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;

                    switch (id)
                    {
                        case "rect":
                            using (GraphicsPath rp = RoundedRect(
                                new RectangleF(cx - u, cy - u * 0.78f, u * 2f, u * 1.56f), 2.0f * s * ss))
                            {
                                g.DrawPath(p, rp);
                            }
                            break;

                        case "ellipse":
                            g.DrawEllipse(p, cx - u, cy - u * 0.80f, u * 2f, u * 1.60f);
                            break;

                        case "arrow":
                            g.DrawLine(p, cx - u * 0.80f, cy + u * 0.80f, cx + u * 0.76f, cy - u * 0.76f);
                            g.DrawLine(p, cx + u * 0.80f, cy - u * 0.80f, cx - u * 0.04f, cy - u * 0.80f);
                            g.DrawLine(p, cx + u * 0.80f, cy - u * 0.80f, cx + u * 0.80f, cy + u * 0.04f);
                            break;

                        case "brush":
                            g.DrawLine(p, cx - u * 0.72f, cy + u * 0.82f, cx + u * 0.42f, cy + u * 0.82f);
                            PointF[] penBody = new PointF[]
                            {
                                new PointF(cx - u * 0.72f, cy + u * 0.78f),
                                new PointF(cx - u * 0.62f, cy + u * 0.25f),
                                new PointF(cx + u * 0.36f, cy - u * 0.78f),
                                new PointF(cx + u * 0.78f, cy - u * 0.36f),
                                new PointF(cx - u * 0.20f, cy + u * 0.67f)
                            };
                            g.DrawPolygon(p, penBody);
                            break;

                        case "text":
                            // 使用纯矢量绘制高清无毛刺 A 字形，避免小字号字体光栅化发虚
                            using (Pen ap = new Pen(c, Math.Max(1.8f * ss, 1.75f * s * ss)))
                            {
                                ap.StartCap = LineCap.Round;
                                ap.EndCap = LineCap.Round;
                                ap.LineJoin = LineJoin.Round;
                                g.DrawLine(ap, cx, cy - u * 0.82f, cx - u * 0.68f, cy + u * 0.80f);
                                g.DrawLine(ap, cx, cy - u * 0.82f, cx + u * 0.68f, cy + u * 0.80f);
                                g.DrawLine(ap, cx - u * 0.42f, cy + u * 0.24f, cx + u * 0.42f, cy + u * 0.24f);
                            }
                            break;

                        case "mosaic":
                            {
                                float sz = u * 0.86f;
                                float sx = cx - sz;
                                float sy = cy - sz;
                                using (GraphicsPath mp = RoundedRect(new RectangleF(sx, sy, sz * 2f, sz * 2f), 2.0f * s * ss))
                                {
                                    GraphicsState mst = g.Save();
                                    g.SetClip(mp);
                                    g.FillRectangle(br, sx, sy, sz, sz);
                                    g.FillRectangle(br, sx + sz, sy + sz, sz, sz);
                                    g.Restore(mst);
                                    g.DrawPath(p, mp);
                                }
                            }
                            break;

                        case "pin":
                            g.DrawLine(p, cx - u * 0.48f, cy - u * 0.78f, cx + u * 0.48f, cy - u * 0.78f);
                            g.DrawLine(p, cx - u * 0.35f, cy - u * 0.78f, cx - u * 0.46f, cy + u * 0.14f);
                            g.DrawLine(p, cx + u * 0.35f, cy - u * 0.78f, cx + u * 0.46f, cy + u * 0.14f);
                            g.DrawLine(p, cx - u * 0.74f, cy + u * 0.14f, cx + u * 0.74f, cy + u * 0.14f);
                            g.DrawLine(p, cx, cy + u * 0.14f, cx, cy + u * 0.90f);
                            break;

                        case "longcap":
                            {
                                float ringD = u * 0.68f;
                                g.DrawEllipse(p, cx - u * 0.80f, cy + u * 0.16f, ringD, ringD);
                                g.DrawEllipse(p, cx + u * 0.12f, cy + u * 0.16f, ringD, ringD);
                                g.DrawLine(p, cx - u * 0.22f, cy + u * 0.22f, cx + u * 0.66f, cy - u * 0.82f);
                                g.DrawLine(p, cx + u * 0.22f, cy + u * 0.22f, cx - u * 0.66f, cy - u * 0.82f);
                                float pd = Math.Max(1.8f * ss, 1.9f * s * ss);
                                g.FillEllipse(br, cx - pd / 2f, cy - u * 0.04f - pd / 2f, pd, pd);
                            }
                            break;

                        case "undo":
                            g.DrawArc(p, cx - u * 0.65f, cy - u * 0.28f, u * 1.45f, u * 1.15f, 270, 180);
                            g.DrawLine(p, cx - u * 0.65f, cy - u * 0.28f, cx + u * 0.12f, cy - u * 0.28f);
                            g.DrawLine(p, cx - u * 0.68f, cy - u * 0.28f, cx - u * 0.22f, cy - u * 0.74f);
                            g.DrawLine(p, cx - u * 0.68f, cy - u * 0.28f, cx - u * 0.22f, cy + u * 0.18f);
                            break;

                        case "redo":
                            g.DrawArc(p, cx - u * 0.80f, cy - u * 0.28f, u * 1.45f, u * 1.15f, 90, 180);
                            g.DrawLine(p, cx + u * 0.65f, cy - u * 0.28f, cx - u * 0.12f, cy - u * 0.28f);
                            g.DrawLine(p, cx + u * 0.68f, cy - u * 0.28f, cx + u * 0.22f, cy - u * 0.74f);
                            g.DrawLine(p, cx + u * 0.68f, cy - u * 0.28f, cx + u * 0.22f, cy + u * 0.18f);
                            break;

                        case "save":
                        case "download":
                            g.DrawLine(p, cx, cy - u * 0.80f, cx, cy + u * 0.34f);
                            g.DrawLine(p, cx - u * 0.46f, cy - u * 0.12f, cx, cy + u * 0.34f);
                            g.DrawLine(p, cx + u * 0.46f, cy - u * 0.12f, cx, cy + u * 0.34f);
                            g.DrawLine(p, cx - u * 0.78f, cy + u * 0.78f, cx + u * 0.78f, cy + u * 0.78f);
                            g.DrawLine(p, cx - u * 0.78f, cy + u * 0.38f, cx - u * 0.78f, cy + u * 0.78f);
                            g.DrawLine(p, cx + u * 0.78f, cy + u * 0.38f, cx + u * 0.78f, cy + u * 0.78f);
                            break;

                        case "copy":
                            using (GraphicsPath cp = RoundedRect(new RectangleF(cx - u * 0.66f, cy - u * 0.42f, u * 1.04f, u * 1.20f), 1.6f * s * ss))
                            {
                                g.DrawPath(p, cp);
                            }
                            g.DrawLine(p, cx - u * 0.26f, cy - u * 0.76f, cx + u * 0.68f, cy - u * 0.76f);
                            g.DrawLine(p, cx + u * 0.68f, cy - u * 0.76f, cx + u * 0.68f, cy + u * 0.34f);
                            break;

                        case "cancel":
                        case "close_x":
                            using (Pen cp = new Pen(c, Math.Max(1.8f * ss, 1.8f * s * ss)))
                            {
                                cp.StartCap = LineCap.Round;
                                cp.EndCap = LineCap.Round;
                                float r = u * 0.70f;
                                g.DrawLine(cp, cx - r, cy - r, cx + r, cy + r);
                                g.DrawLine(cp, cx + r, cy - r, cx - r, cy + r);
                            }
                            break;

                        case "ok":
                            using (Pen okp = new Pen(c, Math.Max(2.0f * ss, 2.0f * s * ss)))
                            {
                                okp.StartCap = LineCap.Round;
                                okp.EndCap = LineCap.Round;
                                okp.LineJoin = LineJoin.Round;
                                g.DrawLines(okp, new PointF[]
                                {
                                    new PointF(cx - u * 0.80f, cy + u * 0.06f),
                                    new PointF(cx - u * 0.20f, cy + u * 0.66f),
                                    new PointF(cx + u * 0.86f, cy - u * 0.56f)
                                });
                            }
                            break;

                        case "play":
                            using (GraphicsPath tp = new GraphicsPath())
                            {
                                tp.AddPolygon(new PointF[]
                                {
                                    new PointF(cx - u * 0.45f, cy - u * 0.72f),
                                    new PointF(cx - u * 0.45f, cy + u * 0.72f),
                                    new PointF(cx + u * 0.72f, cy)
                                });
                                g.FillPath(br, tp);
                            }
                            break;

                        case "pause":
                            {
                                float bw = u * 0.38f;
                                float bh = u * 1.38f;
                                float bg = u * 0.46f;
                                using (GraphicsPath p1 = RoundedRect(new RectangleF(cx - bg * 0.5f - bw, cy - bh * 0.5f, bw, bh), bw * 0.32f))
                                using (GraphicsPath p2 = RoundedRect(new RectangleF(cx + bg * 0.5f, cy - bh * 0.5f, bw, bh), bw * 0.32f))
                                {
                                    g.FillPath(br, p1);
                                    g.FillPath(br, p2);
                                }
                            }
                            break;

                        case "stop_sq":
                            {
                                float sq = u * 1.05f;
                                using (GraphicsPath sp = RoundedRect(new RectangleF(cx - sq * 0.5f, cy - sq * 0.5f, sq, sq), 1.4f * s * ss))
                                {
                                    g.FillPath(br, sp);
                                }
                            }
                            break;

                        case "chevron_down":
                            using (Pen cvp = new Pen(c, Math.Max(1.4f * ss, 1.4f * s * ss)))
                            {
                                cvp.StartCap = LineCap.Round;
                                cvp.EndCap = LineCap.Round;
                                cvp.LineJoin = LineJoin.Round;
                                g.DrawLines(cvp, new PointF[]
                                {
                                    new PointF(cx - u * 0.56f, cy - u * 0.24f),
                                    new PointF(cx, cy + u * 0.34f),
                                    new PointF(cx + u * 0.56f, cy - u * 0.24f)
                                });
                            }
                            break;

                        case "speaker_on":
                        case "speaker_off":
                            {
                                float su = u * 0.88f;
                                using (Pen sp = new Pen(c, Math.Max(1.45f * ss, 1.45f * s * ss)))
                                {
                                    sp.StartCap = LineCap.Round;
                                    sp.EndCap = LineCap.Round;
                                    sp.LineJoin = LineJoin.Round;
                                    g.DrawPolygon(sp, new PointF[]
                                    {
                                        new PointF(cx - su * 0.82f, cy - su * 0.38f),
                                        new PointF(cx - su * 0.42f, cy - su * 0.38f),
                                        new PointF(cx + su * 0.20f, cy - su * 0.86f),
                                        new PointF(cx + su * 0.20f, cy + su * 0.86f),
                                        new PointF(cx - su * 0.42f, cy + su * 0.38f),
                                        new PointF(cx - su * 0.82f, cy + su * 0.38f)
                                    });
                                    if (id == "speaker_on")
                                    {
                                        g.DrawArc(sp, cx + su * 0.22f, cy - su * 0.56f, su * 0.68f, su * 1.12f, -60, 120);
                                    }
                                    else
                                    {
                                        using (Pen mp = new Pen(Color.FromArgb(236, 82, 88), Math.Max(1.6f * ss, 1.6f * s * ss)))
                                        {
                                            mp.StartCap = LineCap.Round; mp.EndCap = LineCap.Round;
                                            g.DrawLine(mp, cx - su * 0.86f, cy - su * 0.86f, cx + su * 0.86f, cy + su * 0.86f);
                                        }
                                    }
                                }
                            }
                            break;

                        case "mic_on":
                        case "mic_off":
                            {
                                float mu = u * 0.88f;
                                using (Pen mp = new Pen(c, Math.Max(1.45f * ss, 1.45f * s * ss)))
                                {
                                    mp.StartCap = LineCap.Round;
                                    mp.EndCap = LineCap.Round;
                                    mp.LineJoin = LineJoin.Round;
                                    using (GraphicsPath body = RoundedRect(new RectangleF(cx - mu * 0.36f, cy - mu * 0.86f, mu * 0.72f, mu * 1.06f), mu * 0.36f))
                                    {
                                        g.DrawPath(mp, body);
                                    }
                                    g.DrawArc(mp, cx - mu * 0.70f, cy - mu * 0.40f, mu * 1.40f, mu * 1.04f, 0, 180);
                                    g.DrawLine(mp, cx, cy + mu * 0.64f, cx, cy + mu * 0.94f);
                                    if (id == "mic_off")
                                    {
                                        using (Pen xp = new Pen(Color.FromArgb(236, 82, 88), Math.Max(1.6f * ss, 1.6f * s * ss)))
                                        {
                                            xp.StartCap = LineCap.Round; xp.EndCap = LineCap.Round;
                                            g.DrawLine(xp, cx - mu * 0.86f, cy - mu * 0.86f, cx + mu * 0.86f, cy + mu * 0.86f);
                                        }
                                    }
                                }
                            }
                            break;
                    }
                }
            }

            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(hi, new Rectangle(0, 0, w, h), new Rectangle(0, 0, hiW, hiH), GraphicsUnit.Pixel);
            }
            hi.Dispose();
            return dst;
        }

        /// <summary>
        /// 统一 4× 超采样圆形角标按钮（如钉在桌面的「编辑」与「关闭」），边缘丝滑零毛刺。
        /// </summary>
        public static void DrawCrispCornerButton(Graphics g, RectangleF r, bool isClose, bool hovered)
        {
            if (g == null || r.Width < 12f) return;
            int d = Math.Max(16, (int)Math.Round(r.Width));
            string key = d + "|" + (isClose ? "C" : "E") + "|" + (hovered ? "1" : "0");
            Bitmap bmp;
            if (!CornerBtnCache.TryGetValue(key, out bmp))
            {
                TrimCache(CornerBtnCache);
                bmp = RenderCornerButton4x(d, isClose, hovered);
                CornerBtnCache[key] = bmp;
            }
            g.DrawImageUnscaled(bmp, (int)Math.Round(r.X), (int)Math.Round(r.Y));
        }

        private static Bitmap RenderCornerButton4x(int diameter, bool isClose, bool hovered)
        {
            const int ss = 4;
            int s = Math.Max(4, diameter * ss);
            Bitmap hi = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(hi))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);

                // 参考图样式：默认柔和中灰半透明纯平圆形背景（无多余白环），编辑悬停加深，关闭悬停危险红
                float pad = ss * 0.5f;
                RectangleF circle = new RectangleF(pad, pad, s - pad * 2f, s - pad * 2f);
                Color bgColor = isClose
                    ? (hovered ? Color.FromArgb(236, 224, 62, 74) : Color.FromArgb(168, 60, 62, 68))
                    : (hovered ? Color.FromArgb(228, 42, 44, 50) : Color.FromArgb(168, 60, 62, 68));
                using (SolidBrush bg = new SolidBrush(bgColor))
                {
                    g.FillEllipse(bg, circle);
                }

                float cx = s * 0.5f;
                float cy = s * 0.5f;
                float u = s * 0.21f;
                float pw = Math.Max(1.4f * ss, s * 0.056f);
                using (Pen p = new Pen(Color.White, pw))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    DrawCornerGlyph(g, p, isClose, cx, cy, u);
                }
            }

            Bitmap dst = new Bitmap(diameter, diameter, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(hi, new Rectangle(0, 0, diameter, diameter), new Rectangle(0, 0, s, s), GraphicsUnit.Pixel);
            }
            hi.Dispose();
            return dst;
        }

        private static void DrawCornerGlyph(Graphics g, Pen p, bool isClose, float cx, float cy, float u)
        {
            if (isClose)
            {
                float d = u * 0.90f;
                g.DrawLine(p, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(p, cx + d, cy - d, cx - d, cy + d);
            }
            else
            {
                PointF[] body = new PointF[]
                {
                    new PointF(cx - u * 0.80f, cy + u * 0.30f),
                    new PointF(cx + u * 0.32f, cy - u * 0.82f),
                    new PointF(cx + u * 0.82f, cy - u * 0.32f),
                    new PointF(cx - u * 0.30f, cy + u * 0.80f),
                    new PointF(cx - u * 0.90f, cy + u * 0.90f)
                };
                g.DrawPolygon(p, body);
                g.DrawLine(p, cx + u * 0.14f, cy - u * 0.64f, cx + u * 0.64f, cy - u * 0.14f);
            }
        }

        /// <summary>
        /// 生成 4× 超采样圆角胶囊 + 1:1 原生 GDI AA4 通透纯白文字位图（如「80%」「1920 × 1080」）。
        /// </summary>
        public static Bitmap CreateCrispBadge(string text, float s, Color bgBase, int bgAlpha, float radiusPx)
        {
            if (string.IsNullOrEmpty(text)) return null;
            float fpx = (float)Math.Round(12.5f * s);
            AnnotationItem.GdiTextMetrics gm = AnnotationItem.MeasureGdiText(text, "Microsoft YaHei UI", fpx);
            int padX = (int)Math.Round(9f * s);
            int bw = Math.Max((int)Math.Round(42f * s), gm.Width + padX * 2);
            int bh = Math.Max((int)Math.Round(24f * s), gm.LineHeight + (int)Math.Round(6f * s));
            float radius = radiusPx * s;

            const int ss = 4;
            int hiW = bw * ss;
            int hiH = bh * ss;
            Bitmap hi = new Bitmap(hiW, hiH, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(hi))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);

                float p = ss * 0.5f;
                RectangleF rect = new RectangleF(p, p, hiW - p * 2f, hiH - p * 2f);
                using (GraphicsPath gp = RoundedRect(rect, radius * ss))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(bgAlpha, bgBase.R, bgBase.G, bgBase.B)))
                using (Pen border = new Pen(Color.FromArgb(42, 255, 255, 255), ss * 0.75f))
                {
                    g.FillPath(bg, gp);
                    g.DrawPath(border, gp);
                }
            }

            Bitmap bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(hi, new Rectangle(0, 0, bw, bh), new Rectangle(0, 0, hiW, hiH), GraphicsUnit.Pixel);
            }
            hi.Dispose();

            int bgR = bgBase.R, bgG = bgBase.G, bgB = bgBase.B;
            using (Bitmap txtLayer = new Bitmap(bw, bh, PixelFormat.Format32bppArgb))
            {
                using (Graphics tg = Graphics.FromImage(txtLayer)) tg.Clear(Color.FromArgb(255, bgR, bgG, bgB));
                int tx = (bw - gm.Width) / 2;
                int ty = (bh - gm.LineHeight) / 2;
                AnnotationItem.DrawTextCrispToBitmap(txtLayer, text, "Microsoft YaHei UI", fpx, tx, ty, Color.White);

                BitmapData srcBd = txtLayer.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                BitmapData dstBd = bmp.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = bw * 4;
                    byte[] sRow = new byte[rowBytes];
                    byte[] dRow = new byte[rowBytes];
                    for (int y = 0; y < bh; y++)
                    {
                        Marshal.Copy(IntPtr.Add(srcBd.Scan0, y * srcBd.Stride), sRow, 0, rowBytes);
                        Marshal.Copy(IntPtr.Add(dstBd.Scan0, y * dstBd.Stride), dRow, 0, rowBytes);
                        for (int x = 0; x < bw; x++)
                        {
                            int i = x * 4;
                            int diff = Math.Max(sRow[i + 2] - bgR, Math.Max(sRow[i + 1] - bgG, sRow[i + 0] - bgB));
                            if (diff <= 0) continue;
                            int denom = Math.Max(1, 255 - bgR);
                            double fa = Math.Min(1.0, diff / (double)denom);
                            double da = dRow[i + 3] / 255.0;
                            double outA = fa + da * (1.0 - fa);
                            if (outA <= 0.0) continue;
                            dRow[i + 0] = (byte)Math.Round((255.0 * fa + dRow[i + 0] * da * (1.0 - fa)) / outA);
                            dRow[i + 1] = (byte)Math.Round((255.0 * fa + dRow[i + 1] * da * (1.0 - fa)) / outA);
                            dRow[i + 2] = (byte)Math.Round((255.0 * fa + dRow[i + 2] * da * (1.0 - fa)) / outA);
                            dRow[i + 3] = (byte)Math.Round(outA * 255.0);
                        }
                        Marshal.Copy(dRow, 0, IntPtr.Add(dstBd.Scan0, y * dstBd.Stride), rowBytes);
                    }
                }
                finally
                {
                    txtLayer.UnlockBits(srcBd);
                    bmp.UnlockBits(dstBd);
                }
            }
            return bmp;
        }

        /// <summary>
        /// 获取缓存的 4× 超采样平滑圆角面板底图（无阴影，边缘亚像素丝滑零毛刺）。
        /// </summary>
        public static Bitmap GetCrispRoundedPanel(int w, int h, float radiusPx, Color bgColor, Color borderColor)
        {
            if (w < 2 || h < 2) return null;
            int rKey = (int)Math.Round(radiusPx * 10f);
            string key = w + "|" + h + "|" + rKey + "|" + bgColor.ToArgb() + "|" + borderColor.ToArgb();
            Bitmap bmp;
            if (!PanelBgCache.TryGetValue(key, out bmp))
            {
                TrimCache(PanelBgCache);
                const int ss = 4;
                int hiW = w * ss;
                int hiH = h * ss;
                Bitmap hi = new Bitmap(hiW, hiH, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(hi))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.Transparent);

                    float pad = ss * 0.5f;
                    RectangleF rf = new RectangleF(pad, pad, hiW - pad * 2f, hiH - pad * 2f);
                    using (GraphicsPath gp = RoundedRect(rf, Math.Max(0f, radiusPx * ss - pad)))
                    using (SolidBrush bg = new SolidBrush(bgColor))
                    using (Pen bd = new Pen(borderColor, ss * 1.0f))
                    {
                        g.FillPath(bg, gp);
                        if (borderColor.A > 0) g.DrawPath(bd, gp);
                    }
                }
                bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(hi, new Rectangle(0, 0, w, h), new Rectangle(0, 0, hiW, hiH), GraphicsUnit.Pixel);
                }
                hi.Dispose();
                PanelBgCache[key] = bmp;
            }
            return bmp;
        }

        /// <summary>
        /// 在任意 Graphics（如截图主叠加画布）上绘制 4× 超采样平滑无毛刺无阴影圆角面板。
        /// </summary>
        public static void DrawCrispRoundedPanel(Graphics g, Rectangle rect, float radiusPx, Color bgColor, Color borderColor)
        {
            if (g == null || rect.Width < 2 || rect.Height < 2) return;
            Bitmap panel = GetCrispRoundedPanel(rect.Width, rect.Height, radiusPx, bgColor, borderColor);
            if (panel != null)
            {
                g.DrawImageUnscaled(panel, rect.X, rect.Y);
            }
        }

        /// <summary>
        /// 使用 Win32 WS_EX_LAYERED + UpdateLayeredWindow 将 4× 超采样平滑圆角面板推送到屏幕，
        /// 彻底取代 1-bit Control.Region，实现零锯齿、零毛刺、无阴影的真 Alpha 圆角窗口。
        /// </summary>
        public static void UpdateLayeredRoundedPanel(System.Windows.Forms.Form form, float radiusPx, Color bgColor, Color borderColor, Action<Graphics> drawContent)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated) return;
            int w = form.Width;
            int h = form.Height;
            if (w < 2 || h < 2) return;

            using (Bitmap frame = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(frame))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    Bitmap bg = GetCrispRoundedPanel(w, h, radiusPx, bgColor, borderColor);
                    if (bg != null) g.DrawImageUnscaled(bg, 0, 0);
                    if (drawContent != null) drawContent(g);
                }

                IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
                IntPtr memDc = IntPtr.Zero;
                IntPtr hBitmap = IntPtr.Zero;
                IntPtr oldBitmap = IntPtr.Zero;
                try
                {
                    memDc = NativeMethods.CreateCompatibleDC(screenDc);
                    hBitmap = frame.GetHbitmap(Color.FromArgb(0));
                    oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

                    NativeMethods.SIZE size = new NativeMethods.SIZE(w, h);
                    NativeMethods.POINT ptSrc = new NativeMethods.POINT { X = 0, Y = 0 };
                    NativeMethods.POINT ptDst = new NativeMethods.POINT { X = form.Left, Y = form.Top };
                    NativeMethods.BLENDFUNCTION blend = new NativeMethods.BLENDFUNCTION();
                    blend.BlendOp = NativeMethods.AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = 255;
                    blend.AlphaFormat = NativeMethods.AC_SRC_ALPHA;

                    NativeMethods.UpdateLayeredWindow(form.Handle, screenDc, ref ptDst, ref size,
                        memDc, ref ptSrc, 0, ref blend, NativeMethods.ULW_ALPHA);
                }
                finally
                {
                    if (memDc != IntPtr.Zero)
                    {
                        if (oldBitmap != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldBitmap);
                        NativeMethods.DeleteDC(memDc);
                    }
                    if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
                    if (screenDc != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }
    }
}
