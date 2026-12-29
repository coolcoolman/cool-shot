using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapShot
{
    internal static class NativeMethods
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WM_DPICHANGED = 0x02E0;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_ERASEBKGND = 0x0014;
        public const int WM_CTLCOLOREDIT = 0x0133;
        public const int WM_CTLCOLORSTATIC = 0x0138;
        public const int EM_SETMARGINS = 0x00D3;
        public const int EM_SETRECTNP = 0x00B4;
        public const int EC_LEFTMARGIN = 0x0001;
        public const int EC_RIGHTMARGIN = 0x0002;
        public const int TRANSPARENT_BK = 1;
        public const int NULL_BRUSH = 5;
        public const int WS_EX_TRANSPARENT = 0x00000020;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;

        public const int SRCCOPY = 0x00CC0020;
        public const int CAPTUREBLT = 0x40000000;
        public const int COLORONCOLOR = 3;
        public const int LOGPIXELSX = 88;
        public const int BI_RGB = 0;
        public const int DIB_RGB_COLORS = 0;

        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        public const int DWMWA_CLOAKED = 14;

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_LAYERED = 0x00080000;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public Rectangle ToRectangle()
            {
                return Rectangle.FromLTRB(Left, Top, Right, Bottom);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public POINT ptScreenPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        private const int CURSOR_SHOWING = 0x00000001;
        private const int DI_NORMAL = 0x0003;

        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(out CURSORINFO pci);

        [DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

        [DllImport("user32.dll")]
        private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon,
            int cxWidth, int cyWidth, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);

        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
            IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage,
            out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll")]
        public static extern int SetStretchBltMode(IntPtr hdc, int iStretchMode);

        [DllImport("gdi32.dll")]
        public static extern bool StretchBlt(IntPtr hdcDest, int nXOriginDest, int nYOriginDest,
            int nWidthDest, int nHeightDest, IntPtr hdcSrc, int nXOriginSrc, int nYOriginSrc,
            int nWidthSrc, int nHeightSrc, int dwRop);

        [DllImport("gdi32.dll")]
        public static extern bool GdiFlush();

        [DllImport("gdi32.dll")]
        public static extern int SetBkMode(IntPtr hdc, int iBkMode);

        [DllImport("gdi32.dll")]
        public static extern uint SetTextColor(IntPtr hdc, int crColor);

        [DllImport("gdi32.dll")]
        public static extern uint SetBkColor(IntPtr hdc, int crColor);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFont(int nHeight, int nWidth, int nEscapement, int nOrientation,
            int fnWeight, uint fdwItalic, uint fdwUnderline, uint fdwStrikeOut, uint fdwCharSet,
            uint fdwOutputPrecision, uint fdwClipPrecision, uint fdwQuality, uint fdwPitchAndFamily, string lpszFace);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern int TextOut(IntPtr hdc, int nXStart, int nYStart, string lpString, int cchString);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextExtentPoint32(IntPtr hdc, string lpString, int cbString, out Size lpSize);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TEXTMETRIC
        {
            public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading;
            public int tmAveCharWidth, tmMaxCharWidth, tmWeight, tmOverhang;
            public int tmDigitizedAspectX, tmDigitizedAspectY;
            public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar;
            public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextMetrics(IntPtr hdc, out TEXTMETRIC lptm);

        [DllImport("gdi32.dll")]
        public static extern int IntersectClipRect(IntPtr hdc, int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        public const int WM_SETFONT = 0x0030;
        public const uint ANTIALIASED_QUALITY = 4;

        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;
        public const int ULW_ALPHA = 0x02;

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst,
            ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("gdi32.dll")]
        public static extern IntPtr GetStockObject(int fnObject);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreatePatternBrush(IntPtr hbm);

        [DllImport("gdi32.dll")]
        public static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr lppt);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool CreateCaret(IntPtr hWnd, IntPtr hBitmap, int nWidth, int nHeight);

        [DllImport("user32.dll")]
        public static extern bool ShowCaret(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool HideCaret(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool DestroyCaret();

        [DllImport("user32.dll")]
        public static extern bool GetCaretPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, int dx, int dy, int dwData, UIntPtr dwExtraInfo);

        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        public static extern void RtlMoveMemory(IntPtr dest, IntPtr src, UIntPtr length);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        /// <summary>
        /// 温和整理进程空闲冷页，保留 JIT 与字体热路径同时大幅降低托盘常驻内存。
        /// </summary>
        public static void TrimWorkingSet()
        {
            try
            {
                SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle,
                    new IntPtr(-1), new IntPtr(-1));
            }
            catch
            {
            }
        }

        [DllImport("user32.dll")]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        /// <summary>
        /// 可复用屏幕区域抓图器：预分配内存 DC 与 32bpp Top-Down DIBSection，
        /// 长截图每帧仅执行一次 BitBlt + Marshal.Copy，零 Bitmap 分配、零 GDI 句柄抖动。
        /// </summary>
        public sealed class ScreenRegionCapturer : IDisposable
        {
            private readonly Rectangle _rect;
            private readonly int _stride;
            private IntPtr _hdcMem = IntPtr.Zero;
            private IntPtr _hbm = IntPtr.Zero;
            private IntPtr _hOld = IntPtr.Zero;
            private IntPtr _pBits = IntPtr.Zero;
            private bool _disposed = false;

            public int Width { get { return _rect.Width; } }
            public int Height { get { return _rect.Height; } }
            public int Stride { get { return _stride; } }
            public int ByteLength { get { return _stride * _rect.Height; } }

            public ScreenRegionCapturer(Rectangle rect)
            {
                _rect = rect;
                _stride = Math.Max(0, rect.Width * 4);
                if (rect.Width < 1 || rect.Height < 1) return;

                IntPtr hdcScreen = GetDC(IntPtr.Zero);
                if (hdcScreen == IntPtr.Zero) return;
                try
                {
                    _hdcMem = CreateCompatibleDC(hdcScreen);
                    if (_hdcMem == IntPtr.Zero) return;
                    _hbm = CreateTopDownDib(hdcScreen, rect.Width, rect.Height, out _pBits);
                    if (_hbm == IntPtr.Zero || _pBits == IntPtr.Zero)
                    {
                        DeleteDC(_hdcMem);
                        _hdcMem = IntPtr.Zero;
                        return;
                    }
                    _hOld = SelectObject(_hdcMem, _hbm);
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, hdcScreen);
                }
            }

            private void DrawCursorOverlay()
            {
                try
                {
                    CURSORINFO ci = new CURSORINFO();
                    ci.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
                    if (!GetCursorInfo(out ci) || (ci.flags & CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
                        return;

                    ICONINFO ii;
                    int hx = 0, hy = 0;
                    if (GetIconInfo(ci.hCursor, out ii))
                    {
                        hx = ii.xHotspot;
                        hy = ii.yHotspot;
                        if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                        if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                    }
                    int drawX = ci.ptScreenPos.X - hx - _rect.X;
                    int drawY = ci.ptScreenPos.Y - hy - _rect.Y;
                    if (drawX > -64 && drawY > -64 && drawX < _rect.Width + 64 && drawY < _rect.Height + 64)
                    {
                        DrawIconEx(_hdcMem, drawX, drawY, ci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
                    }
                }
                catch { }
            }

            /// <summary>
            /// 抓取屏幕选区并直接返回 Top-Down 32bpp BGRX 非托管像素指针（零托管拷贝，供 MP4 直传编码器）。
            /// </summary>
            public IntPtr CaptureRawPtr(bool drawCursor)
            {
                if (_disposed || _hdcMem == IntPtr.Zero || _pBits == IntPtr.Zero) return IntPtr.Zero;
                IntPtr hdcScreen = GetDC(IntPtr.Zero);
                if (hdcScreen == IntPtr.Zero) return IntPtr.Zero;
                try
                {
                    bool ok = BitBlt(_hdcMem, 0, 0, _rect.Width, _rect.Height,
                        hdcScreen, _rect.X, _rect.Y, SRCCOPY | CAPTUREBLT);
                    if (!ok) return IntPtr.Zero;
                    if (drawCursor) DrawCursorOverlay();
                    GdiFlush();
                    return _pBits;
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, hdcScreen);
                }
            }

            public bool CaptureToBuffer(byte[] target)
            {
                return CaptureToBuffer(target, false);
            }

            public bool CaptureToBuffer(byte[] target, bool drawCursor)
            {
                if (_disposed || target == null) return false;
                int len = ByteLength;
                if (len <= 0 || target.Length < len) return false;
                IntPtr pBits = CaptureRawPtr(drawCursor);
                if (pBits == IntPtr.Zero) return false;
                Marshal.Copy(pBits, target, 0, len);
                return true;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_hdcMem != IntPtr.Zero)
                {
                    if (_hOld != IntPtr.Zero) SelectObject(_hdcMem, _hOld);
                    if (_hbm != IntPtr.Zero) DeleteObject(_hbm);
                    DeleteDC(_hdcMem);
                    _hdcMem = IntPtr.Zero;
                    _hbm = IntPtr.Zero;
                    _hOld = IntPtr.Zero;
                    _pBits = IntPtr.Zero;
                }
            }
        }

        public static Bitmap CaptureScreenRect(Rectangle rect)
        {
            if (rect.Width < 1 || rect.Height < 1) return null;
            IntPtr hdcScreen = GetDC(IntPtr.Zero);
            if (hdcScreen == IntPtr.Zero) return null;
            IntPtr hdcMem = IntPtr.Zero;
            IntPtr hbm = IntPtr.Zero;
            IntPtr hOld = IntPtr.Zero;
            try
            {
                hdcMem = CreateCompatibleDC(hdcScreen);
                if (hdcMem == IntPtr.Zero) return null;
                IntPtr pBits;
                hbm = CreateTopDownDib(hdcScreen, rect.Width, rect.Height, out pBits);
                if (hbm == IntPtr.Zero || pBits == IntPtr.Zero) return null;
                hOld = SelectObject(hdcMem, hbm);
                if (!BitBlt(hdcMem, 0, 0, rect.Width, rect.Height, hdcScreen, rect.X, rect.Y, SRCCOPY | CAPTUREBLT))
                    return null;
                GdiFlush();

                Bitmap result = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppRgb);
                BitmapData bd = result.LockBits(new Rectangle(0, 0, rect.Width, rect.Height),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try
                {
                    int srcStride = rect.Width * 4;
                    if (bd.Stride == srcStride)
                    {
                        RtlMoveMemory(bd.Scan0, pBits, new UIntPtr((uint)(srcStride * rect.Height)));
                    }
                    else
                    {
                        for (int y = 0; y < rect.Height; y++)
                        {
                            RtlMoveMemory(IntPtr.Add(bd.Scan0, y * bd.Stride), IntPtr.Add(pBits, y * srcStride), new UIntPtr((uint)srcStride));
                        }
                    }
                }
                finally
                {
                    result.UnlockBits(bd);
                }
                return result;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (hdcMem != IntPtr.Zero)
                {
                    if (hOld != IntPtr.Zero) SelectObject(hdcMem, hOld);
                    if (hbm != IntPtr.Zero) DeleteObject(hbm);
                    DeleteDC(hdcMem);
                }
                ReleaseDC(IntPtr.Zero, hdcScreen);
            }
        }

        [DllImport("gdi32.dll")]
        public static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetParent(IntPtr hWnd);

        public static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                    return;
            }
            catch
            {
            }
            try
            {
                SetProcessDPIAware();
            }
            catch
            {
            }
        }

        public static Rectangle GetVirtualScreenBounds()
        {
            int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int w = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            if (w <= 0 || h <= 0)
            {
                return Screen.PrimaryScreen.Bounds;
            }
            return new Rectangle(x, y, w, h);
        }

        public static float GetDpiScaleForWindow(IntPtr hWnd)
        {
            try
            {
                if (hWnd != IntPtr.Zero)
                {
                    uint dpi = GetDpiForWindow(hWnd);
                    if (dpi >= 96) return dpi / 96f;
                }
            }
            catch
            {
            }
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                int dpi = GetDeviceCaps(hdc, LOGPIXELSX);
                return dpi >= 96 ? (dpi / 96f) : 1f;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }

        public static float GetSystemDpiScale()
        {
            return GetDpiScaleForWindow(IntPtr.Zero);
        }

        public static IntPtr CreateTopDownDib(IntPtr hdc, int width, int height, out IntPtr ppvBits)
        {
            BITMAPINFO bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height; // 负数表示自顶向下，与 Bitmap/数组行顺序完全一致
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = BI_RGB;
            return CreateDIBSection(hdc, ref bmi, DIB_RGB_COLORS, out ppvBits, IntPtr.Zero, 0);
        }

        public static Bitmap CaptureVirtualScreen(out Rectangle virtualBounds)
        {
            virtualBounds = GetVirtualScreenBounds();
            return CaptureScreenRect(virtualBounds);
        }

        /// <summary>
        /// 按 Z-Order 从前到后枚举当前屏幕上可见的顶层窗口矩形（已转换为相对虚拟桌面的坐标）。
        /// </summary>
        public static List<Rectangle> GetVisibleWindowRects(Rectangle virtualBounds, HashSet<IntPtr> excludeHandles)
        {
            List<Rectangle> list = new List<Rectangle>();
            IntPtr shell = GetShellWindow();
            uint selfPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (hWnd == shell) return true;
                if (excludeHandles != null && excludeHandles.Contains(hWnd)) return true;
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                // 排除当前截图遮罩窗口自身（但允许吸附自己的贴图窗口？一般排除遮罩即可，这里若在 excludeHandles 中已排除）
                if (pid == selfPid && excludeHandles == null) return true;

                int cloaked = 0;
                try
                {
                    if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, Marshal.SizeOf(typeof(int))) == 0 && cloaked != 0)
                        return true;
                }
                catch
                {
                }

                int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
                // 跳过纯后台隐藏工具窗口（部分带尺寸的悬浮窗保留，空壳跳过）
                if ((exStyle & WS_EX_NOACTIVATE) != 0 && (exStyle & WS_EX_TOOLWINDOW) != 0)
                    return true;

                RECT r = new RECT();
                int hr = -1;
                try
                {
                    hr = DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT)));
                }
                catch
                {
                }
                if (hr != 0)
                {
                    if (!GetWindowRect(hWnd, out r)) return true;
                }

                Rectangle rect = r.ToRectangle();
                rect.Intersect(virtualBounds);
                if (rect.Width < 20 || rect.Height < 20) return true;

                // 跳过全屏且不可见的透明层（如某些输入法/桌面覆盖层）
                Rectangle localRect = new Rectangle(rect.X - virtualBounds.X, rect.Y - virtualBounds.Y, rect.Width, rect.Height);
                list.Add(localRect);
                return true;
            }, IntPtr.Zero);

            return list;
        }

        /// <summary>
        /// 同时写入 DIB 位图与 PNG 流到剪贴板，兼容更多应用粘贴。
        /// </summary>
        public static void CopyImageToClipboard(Bitmap bmp)
        {
            if (bmp == null) return;
            DataObject data = new DataObject();
            data.SetImage(bmp);
            using (MemoryStream pngStream = new MemoryStream())
            {
                bmp.Save(pngStream, ImageFormat.Png);
                data.SetData("PNG", false, new MemoryStream(pngStream.ToArray()));
            }
            Clipboard.SetDataObject(data, true);
        }
    }
}
