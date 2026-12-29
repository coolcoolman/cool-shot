using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapShot
{
    internal class CaptureOverlayForm : Form
    {
        private const int WS_CLIPCHILDREN = 0x02000000;

        private enum InteractionMode
        {
            Selecting,
            Selected
        }

        private enum DragHandle
        {
            None = 0,
            NewSelection,
            MoveSelection,
            TopLeft, TopCenter, TopRight,
            MiddleLeft, MiddleRight,
            BottomLeft, BottomCenter, BottomRight,
            Drawing,
            RadiusSlider,
            WidthSlider,
            MoveToolbar,
            MoveAnnotation,
            ResizeAnnotation,
            MoveEditingText,
            MoveTopBar
        }

        private class TransparentTextBox : TextBox
        {
            public Action<IntPtr, Rectangle> PaintBackgroundCallback;
            private Color _caretColor = Color.FromArgb(245, 78, 92);
            private int _caretWidth = 2;
            private int _caretHeight = 20;
            private bool _caretVisible = true;
            private bool _inPaint = false;
            private Timer _caretTimer;
            private Rectangle _lastCaretRect = Rectangle.Empty;

            // 光标底层像素快照（BitBlt 无损保存/还原，绝不调用 Invalidate/Update，彻底消除光标插入与移出抖动！）
            private IntPtr _savedCaretDc = IntPtr.Zero;
            private IntPtr _savedCaretHbm = IntPtr.Zero;
            private IntPtr _savedCaretOld = IntPtr.Zero;
            private Size _savedCaretSize = Size.Empty;
            private bool _hasSavedCaret = false;

            public TransparentTextBox()
            {
                BorderStyle = BorderStyle.None;
                Multiline = true;
                AcceptsReturn = true;
                WordWrap = false;
                SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
                SetStyle(ControlStyles.AllPaintingInWmPaint, false);

                _caretTimer = new Timer();
                _caretTimer.Interval = 530;
                _caretTimer.Tick += delegate
                {
                    if (!Visible || !Focused) return;
                    _caretVisible = !_caretVisible;
                    RedrawCaretOverlay();
                };
            }

            public void UpdateCaretAppearance(Color color, int width, int height)
            {
                _caretColor = color;
                _caretWidth = Math.Max(2, width);
                _caretHeight = Math.Max(10, height);
                ResetCaretBlink();
            }

            public void ResetCaretBlink()
            {
                _caretVisible = true;
                _caretTimer.Stop();
                if (Visible && IsHandleCreated)
                {
                    _caretTimer.Start();
                    RedrawCaretOverlay();
                }
            }

            public void StopCaretBlink()
            {
                _caretTimer.Stop();
                if (IsHandleCreated && _hasSavedCaret)
                {
                    IntPtr hdc = NativeMethods.GetDC(Handle);
                    try { RestoreSavedCaret(hdc); }
                    finally { NativeMethods.ReleaseDC(Handle, hdc); }
                }
                _hasSavedCaret = false;
                _lastCaretRect = Rectangle.Empty;
                if (IsHandleCreated)
                {
                    NativeMethods.HideCaret(Handle);
                }
            }

            private void EnsureSavedCaretBuffer(IntPtr srcHdc, int w, int h)
            {
                if (_savedCaretDc != IntPtr.Zero && _savedCaretSize.Width >= w && _savedCaretSize.Height >= h)
                    return;
                ReleaseSavedCaretBuffer();
                int bw = Math.Max(8, w);
                int bh = Math.Max(16, h);
                _savedCaretDc = NativeMethods.CreateCompatibleDC(srcHdc);
                _savedCaretHbm = NativeMethods.CreateCompatibleBitmap(srcHdc, bw, bh);
                _savedCaretOld = NativeMethods.SelectObject(_savedCaretDc, _savedCaretHbm);
                _savedCaretSize = new Size(bw, bh);
            }

            private void ReleaseSavedCaretBuffer()
            {
                if (_savedCaretDc != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(_savedCaretDc, _savedCaretOld);
                    NativeMethods.DeleteObject(_savedCaretHbm);
                    NativeMethods.DeleteDC(_savedCaretDc);
                    _savedCaretDc = IntPtr.Zero;
                    _savedCaretHbm = IntPtr.Zero;
                    _savedCaretOld = IntPtr.Zero;
                    _savedCaretSize = Size.Empty;
                }
                _hasSavedCaret = false;
            }

            private void RestoreSavedCaret(IntPtr hdc)
            {
                if (!_hasSavedCaret || _savedCaretDc == IntPtr.Zero || _lastCaretRect.IsEmpty) return;
                NativeMethods.BitBlt(hdc, _lastCaretRect.X, _lastCaretRect.Y,
                    _lastCaretRect.Width, _lastCaretRect.Height,
                    _savedCaretDc, 0, 0, NativeMethods.SRCCOPY);
                _hasSavedCaret = false;
            }

            private void SuppressNativeCaret()
            {
                if (IsHandleCreated)
                {
                    NativeMethods.HideCaret(Handle);
                }
            }

            private Rectangle ComputeCaretRect()
            {
                int ch = Math.Max(10, Math.Min(Height - 2, (int)Math.Round(Font.Size * 1.02f)));
                int cx = Math.Max(0, (Width - _caretWidth) / 2);
                int cy = Math.Max(0, (Height - ch) / 2);

                if (string.IsNullOrEmpty(Text))
                {
                    return new Rectangle(cx, cy, _caretWidth, ch);
                }

                int lineH = Math.Max(10, Font.Height);
                NativeMethods.POINT pt;
                if (Focused && NativeMethods.GetCaretPos(out pt) && pt.X >= 0 && pt.Y >= 0)
                {
                    cx = Math.Max(0, Math.Min(Width - _caretWidth, pt.X));
                    int lineIdxByPt = pt.Y / lineH;
                    cy = Math.Max(0, Math.Min(Height - ch, lineIdxByPt * lineH + (lineH - ch) / 2));
                    return new Rectangle(cx, cy, _caretWidth, ch);
                }

                int sel = Math.Max(0, Math.Min(Text.Length, SelectionStart));
                string before = Text.Substring(0, sel);
                int lineStart = before.LastIndexOf('\n') + 1;
                string currLine = before.Substring(lineStart);
                int lineIdx = 0;
                for (int i = 0; i < lineStart; i++)
                {
                    if (before[i] == '\n') lineIdx++;
                }
                if (!string.IsNullOrEmpty(currLine))
                {
                    Size sz = AnnotationItem.MeasureTightTextSize(currLine, Font);
                    cx = Math.Max(0, Math.Min(Width - _caretWidth, sz.Width));
                }
                else
                {
                    cx = 1;
                }
                // 单行直接相对整个框垂直居中，多行按行内垂直居中
                if (!Text.Contains("\n"))
                {
                    cy = Math.Max(0, (Height - ch) / 2);
                }
                else
                {
                    cy = Math.Max(0, Math.Min(Height - ch, lineIdx * lineH + (lineH - ch) / 2));
                }
                return new Rectangle(cx, cy, _caretWidth, ch);
            }

            private void DrawCustomCaretNow(IntPtr hdc)
            {
                if (IsDisposed || !IsHandleCreated || Width <= 0 || Height <= 0 || Font == null) return;
                Rectangle cr = ComputeCaretRect();
                cr.Width = Math.Min(cr.Width, Width);
                cr.Height = Math.Min(cr.Height, Height);
                if (cr.Width <= 0 || cr.Height <= 0) return;

                // 若光标已经在同一位置且已画好，直接跳过，避免任何多余绘制
                if (_hasSavedCaret && cr == _lastCaretRect) return;
                if (_hasSavedCaret) RestoreSavedCaret(hdc);

                // 先无损保存该位置原始像素（含文字抗锯齿边缘），再绘同色实色光标
                EnsureSavedCaretBuffer(hdc, cr.Width, cr.Height);
                NativeMethods.BitBlt(_savedCaretDc, 0, 0, cr.Width, cr.Height, hdc, cr.X, cr.Y, NativeMethods.SRCCOPY);
                using (Graphics g = Graphics.FromHdc(hdc))
                using (SolidBrush b = new SolidBrush(_caretColor))
                {
                    g.FillRectangle(b, cr);
                }
                _lastCaretRect = cr;
                _hasSavedCaret = true;
            }

            public void LockFormattingRect()
            {
                if (IsDisposed || !IsHandleCreated || Width <= 0 || Height <= 0) return;
                // 清零 EDIT 左右默认边距，并锁定格式化矩形为 (0,0,Width,Height)，防止聚焦/失焦/换字号时文字跳动
                NativeMethods.SendMessage(Handle, NativeMethods.EM_SETMARGINS,
                    new IntPtr(NativeMethods.EC_LEFTMARGIN | NativeMethods.EC_RIGHTMARGIN), IntPtr.Zero);
                NativeMethods.RECT rc;
                rc.Left = 0;
                rc.Top = 0;
                rc.Right = Width;
                rc.Bottom = Height;
                IntPtr pRect = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeMethods.RECT)));
                try
                {
                    Marshal.StructureToPtr(rc, pRect, false);
                    NativeMethods.SendMessage(Handle, NativeMethods.EM_SETRECTNP, IntPtr.Zero, pRect);
                }
                finally
                {
                    Marshal.FreeHGlobal(pRect);
                }
            }

            private void RedrawCaretOverlay()
            {
                if (IsDisposed || !IsHandleCreated || !Visible) return;
                IntPtr hdc = NativeMethods.GetDC(Handle);
                try
                {
                    if (!_caretVisible)
                    {
                        RestoreSavedCaret(hdc);
                    }
                    else
                    {
                        DrawCustomCaretNow(hdc);
                    }
                }
                finally
                {
                    NativeMethods.ReleaseDC(Handle, hdc);
                }
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                LockFormattingRect();
            }

            protected override void OnGotFocus(EventArgs e)
            {
                base.OnGotFocus(e);
                SuppressNativeCaret();
                ResetCaretBlink();
            }

            protected override void OnLostFocus(EventArgs e)
            {
                base.OnLostFocus(e);
                StopCaretBlink();
                NativeMethods.DestroyCaret();
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                SuppressNativeCaret();
            }

            protected override void OnKeyUp(KeyEventArgs e)
            {
                base.OnKeyUp(e);
                SuppressNativeCaret();
                ResetCaretBlink();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                SuppressNativeCaret();
                ResetCaretBlink();
            }

            protected override void OnVisibleChanged(EventArgs e)
            {
                base.OnVisibleChanged(e);
                if (!Visible) StopCaretBlink();
                else ResetCaretBlink();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WM_ERASEBKGND)
                {
                    // 擦除背景后旧光标像素已失效
                    _hasSavedCaret = false;
                    if (PaintBackgroundCallback != null)
                    {
                        PaintBackgroundCallback(m.WParam, Bounds);
                    }
                    m.Result = new IntPtr(1);
                    return;
                }
                if (m.Msg == 0x000F)
                {
                    // 即将重绘干净文字，先作废旧快照，绘完后再无损保存新快照并画光标
                    _hasSavedCaret = false;
                }
                base.WndProc(ref m);
                // 仅在 WM_SETFONT/WM_SIZE 时重新锁定边距，不在聚焦/失焦时触发重排版抖动
                if (m.Msg == 0x0007)
                {
                    SuppressNativeCaret();
                    ResetCaretBlink();
                }
                else if (m.Msg == 0x0008)
                {
                    SuppressNativeCaret();
                }
                else if (m.Msg == 0x0030 || m.Msg == 0x0005 || m.Msg == 0x0200 || m.Msg == 0x0201 || m.Msg == 0x0202)
                {
                    if (m.Msg == 0x0030 || m.Msg == 0x0005)
                    {
                        _hasSavedCaret = false;
                        LockFormattingRect();
                    }
                    SuppressNativeCaret();
                }
                else if (m.Msg == 0x000F && Visible && _caretVisible && !_inPaint)
                {
                    _inPaint = true;
                    try
                    {
                        SuppressNativeCaret();
                        IntPtr hdc = NativeMethods.GetDC(Handle);
                        try
                        {
                            DrawCustomCaretNow(hdc);
                        }
                        finally
                        {
                            NativeMethods.ReleaseDC(Handle, hdc);
                        }
                    }
                    finally
                    {
                        _inPaint = false;
                    }
                }
            }

            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                _hasSavedCaret = false;
                _caretVisible = true;
                Invalidate(false);
            }

            public void ApplyCustomCaret()
            {
                SuppressNativeCaret();
                ResetCaretBlink();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _caretTimer != null)
                {
                    _caretTimer.Stop();
                    _caretTimer.Dispose();
                    _caretTimer = null;
                }
                ReleaseSavedCaretBuffer();
                base.Dispose(disposing);
            }
        }

        private class ToolbarBtn
        {
            public string Id;
            public string Tooltip;
            public Rectangle Bounds;
            public bool IsSeparator;
            public bool IsToggle;
            public DrawTool Tool;
        }

        // 原图与 GDI 加速双缓冲资源（直接从 _pLightBits 读取，零重复 Bitmap / _rawPixels 副本！）
        private Bitmap _mosaicBmp;
        private readonly Rectangle _virtualBounds;
        private readonly int _vw;
        private readonly int _vh;
        private readonly List<Rectangle> _windowRects;

        private IntPtr _pLightBits = IntPtr.Zero;
        private int _rawStride;

        private IntPtr _hdcLight = IntPtr.Zero;
        private IntPtr _hbmLight = IntPtr.Zero;
        private IntPtr _oldLight = IntPtr.Zero;

        private IntPtr _hdcDark = IntPtr.Zero;
        private IntPtr _hbmDark = IntPtr.Zero;
        private IntPtr _oldDark = IntPtr.Zero;

        private IntPtr _hdcBack = IntPtr.Zero;
        private IntPtr _hbmBack = IntPtr.Zero;
        private IntPtr _oldBack = IntPtr.Zero;
        private Graphics _gBack;

        // 已提交标注缓存层（纯 GDI Top-Down DIBSection，Rebuild 与 RenderRegionToBack 均走 BitBlt 零 GDI+ 拷贝开销！）
        private IntPtr _hdcBaked = IntPtr.Zero;
        private IntPtr _hbmBaked = IntPtr.Zero;
        private IntPtr _oldBaked = IntPtr.Zero;
        private Size _bakedSize = Size.Empty;
        private bool _bakedDirty = true;

        // 文本编辑专用预缓存干净背景 DC 与精确对齐 PatternBrush（官方零闪烁真透明方案）
        private IntPtr _editBgHdc = IntPtr.Zero;
        private IntPtr _editBgHbm = IntPtr.Zero;
        private IntPtr _editBgOld = IntPtr.Zero;
        private IntPtr _editBgBrush = IntPtr.Zero;
        private Size _editBgSize = Size.Empty;

        // DPI 缩放因子（高分屏锐利清晰）
        private float _s = 1.0f;
        private int _toolbarHeight;
        private int _propBarHeight;
        private int _btnW;
        private int _btnH;

        // 交互状态
        private InteractionMode _mode = InteractionMode.Selecting;
        private DragHandle _dragHandle = DragHandle.None;
        private Rectangle _selRect = Rectangle.Empty;
        private Rectangle _hoverWinRect = Rectangle.Empty;
        private Point _mousePos;
        private Point _dragStart;
        private Rectangle _dragStartRect;
        private bool _isMouseDown = false;
        private bool _hasMovedEnough = false;

        // 圆角与阴影选项（对齐 QQNT 左上角胶囊栏）
        private int _cornerRadius = 0; // 0 ~ 32 逻辑像素
        private bool _enableShadow = false;
        private Rectangle _radiusTrackRect = Rectangle.Empty;
        private Rectangle _shadowToggleRect = Rectangle.Empty;

        // 脏矩形跟踪
        private Rectangle _prevActiveRect = Rectangle.Empty;
        private Rectangle _prevMagRect = Rectangle.Empty;
        private Rectangle _prevBadgeRect = Rectangle.Empty;
        private Size _prevBadgeSize = Size.Empty;
        private bool _prevBadgeExtended = false;
        private Rectangle _prevToolbarRect = Rectangle.Empty;
        private Rectangle _prevPropBarRect = Rectangle.Empty;
        private Rectangle _prevTipRect = Rectangle.Empty;
        private Rectangle _prevToastRect = Rectangle.Empty;
        private Rectangle _prevItemDirty = Rectangle.Empty;

        // 标注与快照式撤销/重做（支持回撤添加、移动、调尺寸、改文字、改颜色粗细、删除）
        private DrawTool _activeTool = DrawTool.None;
        private readonly List<AnnotationItem> _annotations = new List<AnnotationItem>();
        private readonly List<List<AnnotationItem>> _undoHistory = new List<List<AnnotationItem>>();
        private readonly List<List<AnnotationItem>> _redoHistory = new List<List<AnnotationItem>>();
        private const int MaxUndoSteps = 50;
        private AnnotationItem _currentItem = null;

        // 标注选中/拖动/缩放状态
        private int _selectedAnnIndex = -1;
        private int _annHandleIdx = -1;
        private AnnotationItem _dragStartAnn = null;
        private RectangleF _dragStartAnnBounds = RectangleF.Empty;
        private bool _annModifiedDuringDrag = false;
        private Rectangle _prevSelAnnDirty = Rectangle.Empty;
        private Rectangle _prevTextFrameRect = Rectangle.Empty;

        private Color _drawColor = Color.FromArgb(245, 78, 92); // QQNT 珊瑚红
        private float _strokeWidthVal = 5f;   // 1 ~ 16 逻辑像素
        private float _fontSizeVal = 20f;     // 12 ~ 48 逻辑像素
        private float _mosaicSizeVal = 12f;   // 4 ~ 24 逻辑像素

        private static readonly Color[] Palette = new Color[]
        {
            Color.FromArgb(245, 78, 92),   // 珊瑚红
            Color.FromArgb(255, 169, 44),  // 暖橙
            Color.FromArgb(255, 224, 66),  // 明黄
            Color.FromArgb(46, 204, 113),  // 翠绿
            Color.FromArgb(0, 153, 255),   // QQ 蓝
            Color.FromArgb(155, 89, 255),  // 紫
            Color.White,                   // 白
            Color.FromArgb(32, 33, 36)     // 黑
        };

        // QQNT 深色极简视觉规范配色
        private static readonly Color QqBlue = Color.FromArgb(0, 153, 255);              // #0099FF
        private static readonly Color QqGreen = Color.FromArgb(34, 197, 94);             // #22C55E 完成 ✓
        private static readonly Color QqRed = Color.FromArgb(242, 80, 86);               // #F25056 取消 ×
        private static readonly Color PanelBgColor = Color.FromArgb(242, 48, 49, 53);    // #303135
        private static readonly Color PanelBorderColor = Color.FromArgb(34, 255, 255, 255);
        private static readonly Color IconColor = Color.FromArgb(232, 234, 238);
        private static readonly Color IconDisabledColor = Color.FromArgb(110, 113, 120);
        private static readonly Color HoverBtnBgColor = Color.FromArgb(32, 255, 255, 255);
        private static readonly Color ActiveBtnBgColor = Color.FromArgb(52, 255, 255, 255);
        private static readonly Color SepColor = Color.FromArgb(38, 255, 255, 255);
        private static readonly Color MagBgColor = Color.FromArgb(244, 34, 36, 40);
        private static readonly Color TrackBgColor = Color.FromArgb(92, 255, 255, 255);

        // 工具栏布局
        private readonly List<ToolbarBtn> _toolbarButtons = new List<ToolbarBtn>();
        private Rectangle _toolbarRect = Rectangle.Empty;
        private Rectangle _propBarRect = Rectangle.Empty;
        private Rectangle _selectedBadgeRect = Rectangle.Empty;
        private Rectangle _gripRect = Rectangle.Empty;
        private bool _hoverGrip = false;
        private bool _toolbarDragged = false;
        private Point _toolbarManualPos;
        private Point _dragStartToolbarPos;
        private Rectangle _widthTrackRect = Rectangle.Empty;
        private readonly List<Rectangle> _colorBtnRects = new List<Rectangle>();
        private string _hoverBtnId = null;
        private int _hoverColorIdx = -1;
        private bool _hoverShadowToggle = false;
        private bool _propPlacedAbove = false;

        // 除顶部模式栏外，其余操作栏统一的外边距与间距标准
        private int BarGap { get { return Sc(8); } }
        private int SubBarGap { get { return Sc(8); } }
        private int ScreenMargin { get { return Sc(8); } }
        private int InnerEdgePad { get { return Sc(8); } }

        // 缓存 GDI+ 字体与画笔
        private Font _fontBadge;
        private Font _fontMagText;
        private Font _fontTip;
        private Font _fontPropLabel;
        private Font _fontToast;
        private Pen _penBorder;
        private Pen _penPanelBorder;
        private Pen _penMagBorder;
        private Pen _penMagCross;
        private SolidBrush _brushWhite = new SolidBrush(Color.White);
        private SolidBrush _brushText = new SolidBrush(Color.FromArgb(236, 238, 242));
        private SolidBrush _brushDimText = new SolidBrush(Color.FromArgb(182, 186, 194));
        private SolidBrush _brushPanelBg = new SolidBrush(PanelBgColor);
        private SolidBrush _brushShadow = new SolidBrush(Color.FromArgb(85, 0, 0, 0));
        private SolidBrush _brushHoverBg = new SolidBrush(HoverBtnBgColor);
        private SolidBrush _brushActiveBg = new SolidBrush(ActiveBtnBgColor);
        private SolidBrush _brushSep = new SolidBrush(SepColor);
        private SolidBrush _brushMagBg = new SolidBrush(MagBgColor);
        private SolidBrush _brushTrackBg = new SolidBrush(TrackBgColor);
        private SolidBrush _brushHandleFill = new SolidBrush(Color.White);
        private Pen _penHandleStroke = new Pen(Color.FromArgb(150, 0, 110, 210), 1f);
        private SolidBrush _brushTipBg = new SolidBrush(Color.FromArgb(245, 58, 60, 64));

        // 真透明文本输入控件与字号字体缓存（永不在拖动期间 Dispose 控件正在使用的 Font，根治异常崩溃！）
        private TransparentTextBox _textBox;
        private Point _textLocation;
        private bool _isEditingText = false;
        private int _editingTextIndex = -1; // -1=新建，>=0=重新编辑已有文字
        private Rectangle _editingTextFrame = Rectangle.Empty;
        private Point _dragStartTextLoc;
        private bool _hoverEditingBorder = false;
        private float _currentEditFontSizePx = 30f;
        private string _origEditText = "";
        private Color _origEditColor = Color.Empty;
        private float _origEditFontSizePx = 0f;
        private Point _origEditLoc = Point.Empty;
        private readonly Dictionary<int, Font> _fontCache = new Dictionary<int, Font>();

        private Font GetCachedFont(float sizePx)
        {
            if (float.IsNaN(sizePx) || float.IsInfinity(sizePx)) sizePx = 20f * _s;
            int key = (int)Math.Round(Math.Max(8f, Math.Min(144f, sizePx)));
            Font f;
            if (!_fontCache.TryGetValue(key, out f))
            {
                f = new Font("Microsoft YaHei UI", (float)key, FontStyle.Regular, GraphicsUnit.Pixel);
                _fontCache[key] = f;
            }
            return f;
        }

        // 高频鼠标移动帧率节流（避免 1000Hz 鼠标堆积 WM_MOUSEMOVE 导致拖拽卡顿）
        private readonly System.Diagnostics.Stopwatch _frameClock = System.Diagnostics.Stopwatch.StartNew();
        private long _lastFlushMs = -100;
        private Timer _flushCoalesceTimer;
        private bool _pendingFlush = false;
        private string _lastBadgeTxt = "";
        private int _lastBadgeTxtW = 0;

        // 轻提示
        private string _toastMessage = "";
        private Timer _toastTimer;

        // 顶部模式栏（截图 / 录屏 / 长截图）与录屏底部栏
        private CaptureTabMode _captureTab = CaptureTabMode.Screenshot;
        private Rectangle _topBarRect = Rectangle.Empty;
        private Rectangle _topGripRect = Rectangle.Empty;
        private Rectangle _tabShotRect = Rectangle.Empty;
        private Rectangle _tabRecRect = Rectangle.Empty;
        private Rectangle _tabLongRect = Rectangle.Empty;
        private bool _topBarDragged = false;
        private Point _topBarManualPos;
        private Point _dragStartTopBarPos;
        private string _hoverTopId = "";
        private Rectangle _prevTopBarRect = Rectangle.Empty;

        // 录屏工具栏状态
        private RecordFormat _recordFormat = RecordFormat.Mp4;
        private RecordQuality _recordQuality = RecordQuality.SD;
        private bool _recordSystemAudio = true;
        private bool _recordMicAudio = false;
        private Rectangle _recBarRect = Rectangle.Empty;
        private Rectangle _recMp4Rect = Rectangle.Empty;
        private Rectangle _recGifRect = Rectangle.Empty;
        private Rectangle _recQualityRect = Rectangle.Empty;
        private Rectangle _recSpeakerRect = Rectangle.Empty;
        private Rectangle _recMicRect = Rectangle.Empty;
        private Rectangle _recStartRect = Rectangle.Empty;
        private Rectangle _recExitRect = Rectangle.Empty;
        private string _hoverRecId = "";
        private Rectangle _prevRecBarRect = Rectangle.Empty;
        private DarkQualityPopup _qualityMenu;

        // 回调
        public Action<Bitmap, Point> OnPinRequested;
        public Action<Bitmap> OnCopied;
        public Action<Rectangle, Bitmap> OnLongCaptureRequested;
        public Action<Rectangle, RecordFormat, RecordQuality> OnRecordRequested;
        public Action<bool, bool> OnRecordAudioChanged;

        public void SetInitialRecordAudio(bool systemAudio, bool micAudio)
        {
            _recordSystemAudio = systemAudio;
            _recordMicAudio = micAudio;
        }

        public CaptureOverlayForm(Rectangle virtualBounds, List<Rectangle> windowRects)
            : this(null, virtualBounds, windowRects)
        {
        }

        public CaptureOverlayForm(Bitmap screenBmp, Rectangle virtualBounds, List<Rectangle> windowRects)
        {
            _virtualBounds = virtualBounds;
            _vw = virtualBounds.Width;
            _vh = virtualBounds.Height;
            _windowRects = windowRects ?? new List<Rectangle>();

            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;

            SuspendLayout();
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = virtualBounds;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = false;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Default;
            BackColor = Color.Black;
            Text = Lang.T("截图工具", "Cool Snapshot");
            ResumeLayout(false);

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.Opaque, true);

            InitDpiMetrics();
            InitGdiBuffers(screenBmp);
            if (screenBmp != null) screenBmp.Dispose();

            _toastTimer = new Timer();
            _toastTimer.Interval = 1100;
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                _toastMessage = "";
                FlushDirty(new Rectangle[0]);
            };

            _flushCoalesceTimer = new Timer();
            _flushCoalesceTimer.Interval = 8;
            _flushCoalesceTimer.Tick += delegate
            {
                _flushCoalesceTimer.Stop();
                if (_pendingFlush && !IsDisposed)
                {
                    _pendingFlush = false;
                    FlushDirty(new Rectangle[0]);
                }
            };

            BuildToolbarButtons();
            InitTextBox();

            NativeMethods.POINT pt;
            if (NativeMethods.GetCursorPos(out pt))
            {
                _mousePos = new Point(pt.X - _virtualBounds.X, pt.Y - _virtualBounds.Y);
                UpdateHoverWindow(_mousePos);
            }

            LayoutTopModeBar();
            if (!_topBarRect.IsEmpty && _topBarRect.Contains(_mousePos))
            {
                _hoverWinRect = Rectangle.Empty;
            }

            // 首帧完整渲染并同步 _prev* 状态，彻底消除呼出后首次鼠标移动重复全屏重绘！
            RenderRegionToBack(new Rectangle(0, 0, _vw, _vh));
            Rectangle initActive = GetCurrentActiveRect();
            _prevActiveRect = initActive;
            _prevMagRect = ShouldShowMagnifier() ? ComputeMagnifierRect(_mousePos) : Rectangle.Empty;
            _prevBadgeRect = ComputeBadgeRect(initActive);
            _prevBadgeSize = initActive.Size;
            _prevBadgeExtended = false;
            _prevTopBarRect = _topBarRect;
            _prevRecBarRect = _recBarRect;
            _lastFlushMs = _frameClock.ElapsedMilliseconds;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= WS_CLIPCHILDREN;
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
            if ((m.Msg == NativeMethods.WM_CTLCOLOREDIT || m.Msg == NativeMethods.WM_CTLCOLORSTATIC) &&
                _textBox != null && _textBox.IsHandleCreated && m.LParam == _textBox.Handle)
            {
                NativeMethods.SetBkMode(m.WParam, NativeMethods.TRANSPARENT_BK);
                NativeMethods.SetTextColor(m.WParam, ColorTranslator.ToWin32(_textBox.ForeColor));
                if (_editBgBrush != IntPtr.Zero)
                {
                    int ox = _textBox.Left - _selRect.Left;
                    int oy = _textBox.Top - _selRect.Top;
                    NativeMethods.SetBrushOrgEx(m.WParam, -ox, -oy, IntPtr.Zero);
                    m.Result = _editBgBrush;
                    return;
                }
                m.Result = NativeMethods.GetStockObject(NativeMethods.NULL_BRUSH);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = _virtualBounds;
            NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST,
                _virtualBounds.X, _virtualBounds.Y, _vw, _vh,
                NativeMethods.SWP_SHOWWINDOW);
            NativeMethods.SetForegroundWindow(Handle);
            Activate();
            Focus();
        }

        private int Sc(float val)
        {
            return (int)Math.Round(val * _s);
        }

        private void InitDpiMetrics()
        {
            // 比 QQNT 原生略微更舒展饱满，高分屏清晰易点
            _toolbarHeight = Sc(40);
            _propBarHeight = Sc(36);
            _btnW = Sc(34);
            _btnH = Sc(30);

            DisposeCachedFonts();
            _fontBadge = new Font("Microsoft YaHei UI", 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontMagText = new Font("Microsoft YaHei UI", 10.8f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontTip = new Font("Microsoft YaHei UI", 11f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontPropLabel = new Font("Microsoft YaHei UI", 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontToast = new Font("Microsoft YaHei UI", 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);

            _penBorder = new Pen(QqBlue, Math.Max(2f, 1.5f * _s));
            _penPanelBorder = new Pen(PanelBorderColor, 1f);
            _penMagBorder = new Pen(Color.FromArgb(46, 255, 255, 255), 1f);
            _penMagCross = new Pen(Color.FromArgb(215, 0, 153, 255), Math.Max(1.5f, 1.2f * _s));
        }

        private void DisposeCachedFonts()
        {
            if (_fontBadge != null) { _fontBadge.Dispose(); _fontBadge = null; }
            if (_fontMagText != null) { _fontMagText.Dispose(); _fontMagText = null; }
            if (_fontTip != null) { _fontTip.Dispose(); _fontTip = null; }
            if (_fontPropLabel != null) { _fontPropLabel.Dispose(); _fontPropLabel = null; }
            if (_fontToast != null) { _fontToast.Dispose(); _fontToast = null; }
            if (_penBorder != null) { _penBorder.Dispose(); _penBorder = null; }
            if (_penPanelBorder != null) { _penPanelBorder.Dispose(); _penPanelBorder = null; }
            if (_penMagBorder != null) { _penMagBorder.Dispose(); _penMagBorder = null; }
            if (_penMagCross != null) { _penMagCross.Dispose(); _penMagCross = null; }
        }

        private void InitGdiBuffers(Bitmap sourceBmp)
        {
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                IntPtr pLightBits, pDarkBits, pBackBits;
                _hdcLight = NativeMethods.CreateCompatibleDC(screenDc);
                _hbmLight = NativeMethods.CreateTopDownDib(screenDc, _vw, _vh, out pLightBits);
                _oldLight = NativeMethods.SelectObject(_hdcLight, _hbmLight);
                _pLightBits = pLightBits;
                _rawStride = _vw * 4;

                _hdcDark = NativeMethods.CreateCompatibleDC(screenDc);
                _hbmDark = NativeMethods.CreateTopDownDib(screenDc, _vw, _vh, out pDarkBits);
                _oldDark = NativeMethods.SelectObject(_hdcDark, _hbmDark);

                _hdcBack = NativeMethods.CreateCompatibleDC(screenDc);
                _hbmBack = NativeMethods.CreateTopDownDib(screenDc, _vw, _vh, out pBackBits);
                _oldBack = NativeMethods.SelectObject(_hdcBack, _hbmBack);

                if (sourceBmp == null)
                {
                    // 直接从屏幕抓取进 _hdcLight DIB，全程零中间 16MB Bitmap 分配！
                    NativeMethods.BitBlt(_hdcLight, 0, 0, _vw, _vh,
                        screenDc, _virtualBounds.X, _virtualBounds.Y,
                        NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);
                    NativeMethods.GdiFlush();
                }
                else
                {
                    BitmapData bd = sourceBmp.LockBits(new Rectangle(0, 0, _vw, _vh), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        if (bd.Stride == _rawStride)
                        {
                            NativeMethods.RtlMoveMemory(pLightBits, bd.Scan0, new UIntPtr((uint)(_rawStride * _vh)));
                        }
                        else
                        {
                            for (int y = 0; y < _vh; y++)
                            {
                                NativeMethods.RtlMoveMemory(
                                    IntPtr.Add(pLightBits, y * _rawStride),
                                    IntPtr.Add(bd.Scan0, y * bd.Stride),
                                    new UIntPtr((uint)_rawStride));
                            }
                        }
                    }
                    finally
                    {
                        sourceBmp.UnlockBits(bd);
                    }
                }

                // 零 16MB LOH 分配！按行使用每线程仅 10KB 的微小行缓冲直接从 _pLightBits 并行压暗写进 _pDarkBits
                int stride = _rawStride;
                int vh = _vh;
                int totalBytes = stride * vh;
                IntPtr srcBase = pLightBits;
                IntPtr dstBase = pDarkBits;
                if (totalBytes >= 262144)
                {
                    System.Threading.Tasks.Parallel.For(0, vh,
                        delegate { return new byte[stride]; },
                        delegate(int y, System.Threading.Tasks.ParallelLoopState state, byte[] rowBuf)
                        {
                            int off = y * stride;
                            Marshal.Copy(IntPtr.Add(srcBase, off), rowBuf, 0, stride);
                            for (int i = 0; i < stride; i += 4)
                            {
                                rowBuf[i] = (byte)((rowBuf[i] * 168) >> 8);
                                rowBuf[i + 1] = (byte)((rowBuf[i + 1] * 168) >> 8);
                                rowBuf[i + 2] = (byte)((rowBuf[i + 2] * 168) >> 8);
                                rowBuf[i + 3] = 255;
                            }
                            Marshal.Copy(rowBuf, 0, IntPtr.Add(dstBase, off), stride);
                            return rowBuf;
                        },
                        delegate(byte[] rowBuf) { });
                }
                else
                {
                    byte[] rowBuf = new byte[stride];
                    for (int y = 0; y < vh; y++)
                    {
                        int off = y * stride;
                        Marshal.Copy(IntPtr.Add(srcBase, off), rowBuf, 0, stride);
                        for (int i = 0; i < stride; i += 4)
                        {
                            rowBuf[i] = (byte)((rowBuf[i] * 168) >> 8);
                            rowBuf[i + 1] = (byte)((rowBuf[i + 1] * 168) >> 8);
                            rowBuf[i + 2] = (byte)((rowBuf[i + 2] * 168) >> 8);
                            rowBuf[i + 3] = 255;
                        }
                        Marshal.Copy(rowBuf, 0, IntPtr.Add(dstBase, off), stride);
                    }
                }

                _gBack = Graphics.FromHdc(_hdcBack);
                _gBack.SmoothingMode = SmoothingMode.AntiAlias;
                _gBack.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>
        /// 后台启动后静默预热（零可见闪烁）：提前完成 JIT 编译、GDI+ 字体族加载、
        /// WinForms 窗体句柄创建与首帧绘制管线，彻底消灭首次快捷键截图卡顿。
        /// </summary>
        public static void WarmUp()
        {
            try
            {
                Rectangle tiny = new Rectangle(-32000, -32000, 64, 64);
                Bitmap bmp = new Bitmap(64, 64, PixelFormat.Format32bppRgb);
                using (CaptureOverlayForm dummy = new CaptureOverlayForm(bmp, tiny, new List<Rectangle>()))
                {
                    dummy.Opacity = 0;
                    dummy.Show();
                    dummy.RenderRegionToBack(new Rectangle(0, 0, 64, 64));
                    dummy.FlushDirty(new Rectangle[] { new Rectangle(0, 0, 64, 64) });
                    using (Font f = new Font("Microsoft YaHei UI", 16f, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        TextRenderer.MeasureText("预热", f, new Size(int.MaxValue, int.MaxValue), AnnotationItem.SharedTextFlags);
                    }
                    using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0, 0, 32, 32), 6f))
                    {
                        dummy._gBack.DrawPath(Pens.Transparent, gp);
                    }
                    dummy.Hide();
                }
                // 顺便预热窗口枚举与 DWM 属性查询
                Rectangle vb = NativeMethods.GetVirtualScreenBounds();
                NativeMethods.GetVisibleWindowRects(vb, new HashSet<IntPtr>());
            }
            catch
            {
            }
        }

        private void InitTextBox()
        {
            _textBox = new TransparentTextBox();
            _textBox.Visible = false;
            _textBox.ForeColor = _drawColor;
            _currentEditFontSizePx = (float)Math.Round(_fontSizeVal * _s);
            _textBox.Font = GetCachedFont(_currentEditFontSizePx);
            _textBox.KeyDown += TextBox_KeyDown;
            _textBox.TextChanged += delegate { ResizeTextBoxToFit(); };
            _textBox.PaintBackgroundCallback = PaintTextBoxBackground;
            Controls.Add(_textBox);
        }

        /// <summary>
        /// 仅在开始编辑文字时构建一次选区干净底图（不含当前正在编辑的文字），
        /// 之后每次 WM_ERASEBKGND 纯 BitBlt 瞬时填充，彻底消除闪烁与文字变透明。
        /// </summary>
        private void RebuildEditBgCache()
        {
            ReleaseEditBgCache();
            if (_selRect.Width <= 0 || _selRect.Height <= 0) return;

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                IntPtr pBits;
                _editBgHdc = NativeMethods.CreateCompatibleDC(screenDc);
                _editBgHbm = NativeMethods.CreateTopDownDib(screenDc, _selRect.Width, _selRect.Height, out pBits);
                _editBgOld = NativeMethods.SelectObject(_editBgHdc, _editBgHbm);
                _editBgSize = new Size(_selRect.Width, _selRect.Height);

                // 先快速拷贝原始亮图
                NativeMethods.BitBlt(_editBgHdc, 0, 0, _selRect.Width, _selRect.Height,
                    _hdcLight, _selRect.X, _selRect.Y, NativeMethods.SRCCOPY);

                // 再画上除当前编辑文字外的所有标注
                if (_annotations.Count > 0)
                {
                    using (Graphics g = Graphics.FromHdc(_editBgHdc))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        for (int i = 0; i < _annotations.Count; i++)
                        {
                            if (i == _editingTextIndex) continue;
                            _annotations[i].Render(g, -_selRect.X, -_selRect.Y, _mosaicBmp);
                        }
                    }
                }
                NativeMethods.GdiFlush();
                // 关键：从干净背景位图构建 PatternBrush，配合 SetBrushOrgEx 实现移动光标/打字/删字零闪烁真透明
                _editBgBrush = NativeMethods.CreatePatternBrush(_editBgHbm);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ReleaseEditBgCache()
        {
            if (_editBgBrush != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_editBgBrush);
                _editBgBrush = IntPtr.Zero;
            }
            if (_editBgHdc != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_editBgHdc, _editBgOld);
                NativeMethods.DeleteObject(_editBgHbm);
                NativeMethods.DeleteDC(_editBgHdc);
                _editBgHdc = IntPtr.Zero;
                _editBgHbm = IntPtr.Zero;
                _editBgOld = IntPtr.Zero;
                _editBgSize = Size.Empty;
            }
        }

        private void PaintTextBoxBackground(IntPtr targetHdc, Rectangle boxBounds)
        {
            if (boxBounds.Width <= 0 || boxBounds.Height <= 0) return;

            if (_editBgHdc != IntPtr.Zero && _editBgSize.Width == _selRect.Width && _editBgSize.Height == _selRect.Height)
            {
                NativeMethods.BitBlt(targetHdc, 0, 0, boxBounds.Width, boxBounds.Height,
                    _editBgHdc, boxBounds.X - _selRect.X, boxBounds.Y - _selRect.Y, NativeMethods.SRCCOPY);
            }
            else if (_hdcLight != IntPtr.Zero)
            {
                NativeMethods.BitBlt(targetHdc, 0, 0, boxBounds.Width, boxBounds.Height,
                    _hdcLight, boxBounds.X, boxBounds.Y, NativeMethods.SRCCOPY);
            }
        }

        private void BuildToolbarButtons()
        {
            _toolbarButtons.Clear();
            AddToolBtn("rect", Lang.T("矩形", "Rectangle"), DrawTool.Rect);
            AddToolBtn("ellipse", Lang.T("椭圆", "Ellipse"), DrawTool.Ellipse);
            AddToolBtn("arrow", Lang.T("箭头", "Arrow"), DrawTool.Arrow);
            AddToolBtn("brush", Lang.T("画笔", "Brush"), DrawTool.Brush);
            AddToolBtn("text", Lang.T("文字", "Text"), DrawTool.Text);
            AddToolBtn("mosaic", Lang.T("马赛克", "Mosaic"), DrawTool.Mosaic);
            AddSep();
            AddActionBtn("pin", Lang.T("贴图 (Ctrl+T)", "Pin (Ctrl+T)"));
            AddActionBtn("longcap", Lang.T("长截图", "Long Capture"));
            AddSep();
            AddActionBtn("undo", Lang.T("撤销 (Ctrl+Z)", "Undo (Ctrl+Z)"));
            AddActionBtn("redo", Lang.T("重做 (Ctrl+Y)", "Redo (Ctrl+Y)"));
            AddActionBtn("save", Lang.T("保存 (Ctrl+S)", "Save (Ctrl+S)"));
            AddActionBtn("cancel", Lang.T("取消 (Esc)", "Cancel (Esc)"));
            AddActionBtn("ok", Lang.T("完成 (Enter)", "Done (Enter)"));
        }

        private void AddToolBtn(string id, string tip, DrawTool tool)
        {
            ToolbarBtn b = new ToolbarBtn();
            b.Id = id;
            b.Tooltip = tip;
            b.IsToggle = true;
            b.Tool = tool;
            _toolbarButtons.Add(b);
        }

        private void AddActionBtn(string id, string tip)
        {
            ToolbarBtn b = new ToolbarBtn();
            b.Id = id;
            b.Tooltip = tip;
            b.IsToggle = false;
            b.Tool = DrawTool.None;
            _toolbarButtons.Add(b);
        }

        private void AddSep()
        {
            ToolbarBtn b = new ToolbarBtn();
            b.Id = "sep";
            b.IsSeparator = true;
            _toolbarButtons.Add(b);
        }

        private float GetCurrentToolValue()
        {
            if (_activeTool == DrawTool.Text) return _fontSizeVal;
            if (_activeTool == DrawTool.Mosaic) return _mosaicSizeVal;
            return _strokeWidthVal;
        }

        private void GetCurrentToolRange(out float minV, out float maxV, out string label)
        {
            if (_activeTool == DrawTool.Text) { minV = 12f; maxV = 48f; label = Lang.T("字号", "Font"); }
            else if (_activeTool == DrawTool.Mosaic) { minV = 4f; maxV = 24f; label = Lang.T("大小", "Size"); }
            else { minV = 1f; maxV = 16f; label = Lang.T("粗细", "Width"); }
        }

        /// <summary>
        /// 计算文本在选区内的安全边界（自动避开收进全屏选区内部的二级属性栏/工具栏，绝不遮挡）。
        /// </summary>
        private Rectangle GetSafeTextArea()
        {
            int left = _selRect.Left + Sc(5);
            int top = _selRect.Top + Sc(4);
            int right = _selRect.Right - Sc(5);
            int bottom = _selRect.Bottom - Sc(3);

            // 若工具栏/属性栏收进选区内部底边（如截全屏），留出顶部安全界避免文本子控件遮挡操作栏
            if (!_toolbarRect.IsEmpty && _toolbarRect.IntersectsWith(_selRect))
            {
                int barTop = (!_propBarRect.IsEmpty && _propBarRect.IntersectsWith(_selRect)
                    ? Math.Min(_propBarRect.Top, _toolbarRect.Top)
                    : _toolbarRect.Top);
                if (barTop > _selRect.Top + Sc(60) && barTop < bottom)
                {
                    bottom = barTop - SubBarGap;
                }
            }
            if (right < left + Sc(20)) right = left + Sc(20);
            if (bottom < top + Sc(20)) bottom = top + Sc(20);
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        private Size ClampTextSizeAndLocation(string text, ref float fontSizePx, ref Point loc)
        {
            Rectangle safe = GetSafeTextArea();
            float minPx = Math.Max(8f, 10f * _s);
            string sample = string.IsNullOrEmpty(text) ? "" : text;
            Size measured;

            while (true)
            {
                if (string.IsNullOrEmpty(sample))
                {
                    int caretW = Math.Max(2, Sc(1.5f));
                    measured = new Size(caretW + Sc(4), (int)Math.Ceiling(fontSizePx * 1.25f));
                }
                else
                {
                    Font f = GetCachedFont(fontSizePx);
                    Size raw = AnnotationItem.MeasureTightTextSize(sample, f);
                    measured = new Size(Math.Max(6, raw.Width), Math.Max((int)Math.Ceiling(fontSizePx * 1.25f), raw.Height));
                }
                if ((measured.Width <= safe.Width && measured.Height <= safe.Height) || fontSizePx <= minPx)
                    break;
                fontSizePx = Math.Max(minPx, fontSizePx - 1f);
            }

            // 夹紧位置在安全区域内（字号变大靠近右/底边缘时自动向左/上推进，不超出不遮挡）
            int nx = loc.X;
            int ny = loc.Y;
            if (nx + measured.Width > safe.Right) nx = safe.Right - measured.Width;
            if (ny + measured.Height > safe.Bottom) ny = safe.Bottom - measured.Height;
            if (nx < safe.Left) nx = safe.Left;
            if (ny < safe.Top) ny = safe.Top;
            loc = new Point(nx, ny);
            return measured;
        }

        private void SetCurrentToolValue(float v)
        {
            float minV, maxV; string lbl;
            GetCurrentToolRange(out minV, out maxV, out lbl);
            v = Math.Max(minV, Math.Min(maxV, (float)Math.Round(v)));
            if (_activeTool == DrawTool.Text)
            {
                _fontSizeVal = v;
                if (_isEditingText)
                {
                    Rectangle oldFrame = _editingTextFrame;
                    float fpx = (float)Math.Round(_fontSizeVal * _s);
                    Point newLoc = _textLocation;
                    Size sz = ClampTextSizeAndLocation(_textBox.Text, ref fpx, ref newLoc);
                    fpx = (float)Math.Round(fpx);
                    _fontSizeVal = Math.Max(minV, Math.Min(maxV, (float)Math.Round(fpx / _s)));
                    _textLocation = newLoc;

                    bool fontChanged = (Math.Abs(fpx - _currentEditFontSizePx) >= 0.5f);
                    _currentEditFontSizePx = fpx;

                    int savedSel = _textBox.SelectionStart;
                    if (fontChanged)
                    {
                        _textBox.Font = GetCachedFont(fpx);
                    }
                    if (_textBox.Location != _textLocation) _textBox.Location = _textLocation;
                    if (_textBox.Size != sz) _textBox.Size = sz;
                    _textBox.LockFormattingRect();
                    _textBox.SelectionStart = Math.Min(savedSel, _textBox.Text.Length);
                    _textBox.UpdateCaretAppearance(_drawColor, Math.Max(2, Sc(1.5f)), (int)Math.Ceiling(fpx * 1.18f));
                    _editingTextFrame = Rectangle.FromLTRB(
                        _textBox.Left - Sc(4), _textBox.Top - Sc(3),
                        _textBox.Right + Sc(4), _textBox.Bottom + Sc(1));
                    FlushDirty(new Rectangle[] { ExpandRect(oldFrame, 10), ExpandRect(_editingTextFrame, 10), ExpandRect(_propBarRect, Sc(10)) });
                    _textBox.Invalidate();
                    _textBox.Update();
                }
            }
            else if (_activeTool == DrawTool.Mosaic)
            {
                _mosaicSizeVal = v;
            }
            else
            {
                _strokeWidthVal = v;
            }

            // 同步修改当前选中标注的粗细/字号（同样夹紧在安全区域内，绝不越界遮挡！）
            if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && !_isEditingText)
            {
                Rectangle oldD = ComputeSelectedAnnDirty();
                AnnotationItem sel = _annotations[_selectedAnnIndex];
                if (sel.Tool == DrawTool.Text)
                {
                    float fpx = v * _s;
                    Point loc = Point.Round(sel.Start);
                    ClampTextSizeAndLocation(sel.Text, ref fpx, ref loc);
                    sel.FontSize = fpx;
                    sel.Start = loc;
                    _fontSizeVal = Math.Max(12f, Math.Min(48f, (float)Math.Round(fpx / _s)));
                }
                else if (sel.Tool != DrawTool.Mosaic)
                {
                    sel.Width = Math.Max(1.5f, v * _s * 0.65f);
                }
                _bakedDirty = true;
                FlushDirty(new Rectangle[] { oldD, ComputeSelectedAnnDirty(), ExpandRect(_propBarRect, Sc(10)) });
            }
        }

        private void EnsureMosaicBitmap()
        {
            if (_mosaicBmp == null && _pLightBits != IntPtr.Zero)
            {
                _mosaicBmp = AnnotationItem.BuildMosaicFromBits(_pLightBits, _vw, _vh, _rawStride, Math.Max(10, Sc(10)));
            }
        }

        private Color GetPixelFast(int x, int y)
        {
            if (_pLightBits == IntPtr.Zero) return Color.Black;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x >= _vw) x = _vw - 1;
            if (y >= _vh) y = _vh - 1;
            int bgra = Marshal.ReadInt32(_pLightBits, y * _rawStride + x * 4);
            return Color.FromArgb((bgra >> 16) & 0xFF, (bgra >> 8) & 0xFF, bgra & 0xFF);
        }

        private void ShowToast(string msg)
        {
            _toastMessage = msg;
            _toastTimer.Stop();
            _toastTimer.Start();
            FlushDirty(new Rectangle[0]);
        }

        private List<AnnotationItem> CloneAnnotations(List<AnnotationItem> src)
        {
            List<AnnotationItem> copy = new List<AnnotationItem>(src.Count);
            for (int i = 0; i < src.Count; i++) copy.Add(src[i].Clone());
            return copy;
        }

        private void PushUndoSnapshot()
        {
            _undoHistory.Add(CloneAnnotations(_annotations));
            if (_undoHistory.Count > MaxUndoSteps)
            {
                _undoHistory.RemoveAt(0);
            }
            _redoHistory.Clear();
        }

        private void ReleaseBakedLayer()
        {
            if (_hdcBaked != IntPtr.Zero)
            {
                if (_oldBaked != IntPtr.Zero) NativeMethods.SelectObject(_hdcBaked, _oldBaked);
                if (_hbmBaked != IntPtr.Zero) NativeMethods.DeleteObject(_hbmBaked);
                NativeMethods.DeleteDC(_hdcBaked);
                _hdcBaked = IntPtr.Zero;
                _hbmBaked = IntPtr.Zero;
                _oldBaked = IntPtr.Zero;
                _bakedSize = Size.Empty;
            }
        }

        private void RebuildBakedLayer()
        {
            if (!_bakedDirty) return;
            _bakedDirty = false;
            if (_annotations.Count == 0 || _selRect.Width < 1 || _selRect.Height < 1)
            {
                ReleaseBakedLayer();
                return;
            }
            if (_hdcBaked != IntPtr.Zero && (_bakedSize.Width != _selRect.Width || _bakedSize.Height != _selRect.Height))
            {
                ReleaseBakedLayer();
            }
            if (_hdcBaked == IntPtr.Zero)
            {
                IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
                try
                {
                    IntPtr pBits;
                    _hdcBaked = NativeMethods.CreateCompatibleDC(screenDc);
                    _hbmBaked = NativeMethods.CreateTopDownDib(screenDc, _selRect.Width, _selRect.Height, out pBits);
                    if (_hdcBaked == IntPtr.Zero || _hbmBaked == IntPtr.Zero)
                    {
                        ReleaseBakedLayer();
                        return;
                    }
                    _oldBaked = NativeMethods.SelectObject(_hdcBaked, _hbmBaked);
                    _bakedSize = new Size(_selRect.Width, _selRect.Height);
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
            NativeMethods.BitBlt(_hdcBaked, 0, 0, _selRect.Width, _selRect.Height,
                _hdcLight, _selRect.X, _selRect.Y, NativeMethods.SRCCOPY);
            using (Graphics g = Graphics.FromHdc(_hdcBaked))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < _annotations.Count; i++)
                {
                    if (i == _editingTextIndex) continue;
                    _annotations[i].Render(g, -_selRect.X, -_selRect.Y, _mosaicBmp);
                }
            }
            NativeMethods.GdiFlush();
        }

        private bool UpdateHoverWindow(Point pt)
        {
            Rectangle found = new Rectangle(0, 0, _vw, _vh);
            for (int i = 0; i < _windowRects.Count; i++)
            {
                if (_windowRects[i].Contains(pt))
                {
                    found = _windowRects[i];
                    break;
                }
            }
            bool changed = (found != _hoverWinRect);
            _hoverWinRect = found;
            return changed;
        }

        private void LayoutTopModeBar()
        {
            // 仅在呼出选择候选区域阶段显示顶部操作栏；选区完成后自动隐藏
            if (_mode != InteractionMode.Selecting)
            {
                _topBarRect = Rectangle.Empty;
                _topGripRect = Rectangle.Empty;
                _tabShotRect = Rectangle.Empty;
                _tabRecRect = Rectangle.Empty;
                _tabLongRect = Rectangle.Empty;
                return;
            }

            Rectangle mon = GetMonitorLocalRect(_selRect.IsEmpty ? new Rectangle(_mousePos.X, _mousePos.Y, 1, 1) : _selRect);
            int h = Sc(40);
            int gripW = Sc(18);
            int padX = Sc(8);
            int tabH = Sc(28);
            int tabGap = Sc(4);

            int wShot = (int)Math.Ceiling(_gBack.MeasureString(Lang.T("截图", "Shot"), _fontBadge).Width) + Sc(22);
            int wRec = (int)Math.Ceiling(_gBack.MeasureString(Lang.T("录屏", "Record"), _fontBadge).Width) + Sc(22);
            int wLong = (int)Math.Ceiling(_gBack.MeasureString(Lang.T("长截图", "Long"), _fontBadge).Width) + Sc(22);

            int totalW = padX + gripW + Sc(4) + wShot + tabGap + wRec + tabGap + wLong + padX;
            int x, y;
            if (_topBarDragged)
            {
                x = _topBarManualPos.X;
                y = _topBarManualPos.Y;
                if (x < mon.Left + Sc(8)) x = mon.Left + Sc(8);
                if (x + totalW > mon.Right - Sc(8)) x = mon.Right - totalW - Sc(8);
                if (y < mon.Top) y = mon.Top;
                if (y + h > mon.Bottom - Sc(8)) y = mon.Bottom - h - Sc(8);
            }
            else
            {
                // 紧贴屏幕顶部居中显示
                x = mon.Left + (mon.Width - totalW) / 2;
                y = mon.Top;
            }

            _topBarRect = new Rectangle(x, y, totalW, h);
            _topGripRect = new Rectangle(x + Sc(4), y + Sc(5), gripW, h - Sc(10));
            int cx = x + padX + gripW + Sc(4);
            int ty = y + (h - tabH) / 2;
            _tabShotRect = new Rectangle(cx, ty, wShot, tabH); cx += wShot + tabGap;
            _tabRecRect = new Rectangle(cx, ty, wRec, tabH); cx += wRec + tabGap;
            _tabLongRect = new Rectangle(cx, ty, wLong, tabH);
        }

        private void MeasureBadgeSize(Rectangle activeRect, out int bw, out int bh)
        {
            bool extended = (_mode == InteractionMode.Selected && activeRect.Width >= Sc(220));
            string txt = activeRect.Width.ToString() + " * " + activeRect.Height.ToString();
            int tw;
            if (txt == _lastBadgeTxt && _lastBadgeTxtW > 0)
            {
                tw = _lastBadgeTxtW;
            }
            else
            {
                SizeF sz = _gBack.MeasureString(txt, _fontBadge);
                tw = (int)Math.Ceiling(sz.Width);
                _lastBadgeTxt = txt;
                _lastBadgeTxtW = tw;
            }
            bw = extended ? (tw + Sc(216)) : (tw + Sc(18));
            bh = Sc(26);
        }

        private Rectangle PlaceBadgePreferred(Rectangle activeRect, int bw, int bh, Rectangle mon,
            Rectangle obs1, Rectangle obs2, Rectangle obs3)
        {
            int margin = ScreenMargin;
            int gap = BarGap;
            int subGap = SubBarGap;
            int innerPad = InnerEdgePad;
            int padV = Math.Max(0, subGap - 1);

            Func<Rectangle, bool> hitsAny = delegate(Rectangle cand)
            {
                if (!obs1.IsEmpty && cand.IntersectsWith(Rectangle.Inflate(obs1, padV, padV))) return true;
                if (!obs2.IsEmpty && cand.IntersectsWith(Rectangle.Inflate(obs2, padV, padV))) return true;
                if (!obs3.IsEmpty && cand.IntersectsWith(Rectangle.Inflate(obs3, padV, padV))) return true;
                return false;
            };
            Func<Rectangle, bool> inScreen = delegate(Rectangle cand)
            {
                return cand.Left >= mon.Left + margin && cand.Right <= mon.Right - margin &&
                       cand.Top >= mon.Top + margin && cand.Bottom <= mon.Bottom - margin;
            };

            // 1. 首选：上外侧（左对齐选区）
            int bxTop = Math.Max(mon.Left + margin, Math.Min(mon.Right - margin - bw, activeRect.Left));
            Rectangle rAbove = new Rectangle(bxTop, activeRect.Top - gap - bh, bw, bh);
            if (inScreen(rAbove) && !hitsAny(rAbove)) return rAbove;

            // 2. 次选：右外侧（顶边与选区对齐，左/上占满而右侧有空时使用）
            int bySide = Math.Max(mon.Top + margin, Math.Min(mon.Bottom - margin - bh, activeRect.Top));
            Rectangle rRight = new Rectangle(activeRect.Right + gap, bySide, bw, bh);
            if (inScreen(rRight) && !hitsAny(rRight)) return rRight;

            // 3. 第三选：左外侧（顶边与选区对齐，右/上占满而左侧有空时使用）
            Rectangle rLeft = new Rectangle(activeRect.Left - gap - bw, bySide, bw, bh);
            if (inScreen(rLeft) && !hitsAny(rLeft)) return rLeft;

            // 4. 兜底：上、右、左外侧均空间不足，才收进候选框内（先左上，若遮挡则左下）
            int bxIn = Math.Max(mon.Left + margin, Math.Min(mon.Right - margin - bw, activeRect.Left + innerPad));
            int byInTop = Math.Max(activeRect.Top + innerPad, mon.Top + margin);
            Rectangle rInTop = new Rectangle(bxIn, byInTop, bw, bh);
            if (inScreen(rInTop) && !hitsAny(rInTop)) return rInTop;

            int byInBot = Math.Min(activeRect.Bottom - innerPad, mon.Bottom - margin) - bh;
            Rectangle rInBot = new Rectangle(bxIn, byInBot, bw, bh);
            if (inScreen(rInBot) && !hitsAny(rInBot)) return rInBot;

            int clampedY = Math.Max(mon.Top + margin, Math.Min(mon.Bottom - margin - bh, byInTop));
            return new Rectangle(bxIn, clampedY, bw, bh);
        }

        private bool IsAdjustingSelectionRect
        {
            get
            {
                return _isMouseDown &&
                       (_dragHandle == DragHandle.MoveSelection ||
                        (_dragHandle >= DragHandle.TopLeft && _dragHandle <= DragHandle.BottomRight));
            }
        }

        private void LayoutRecordBar()
        {
            if (_captureTab != CaptureTabMode.Record || _mode != InteractionMode.Selected || _selRect.Width < 4 || _selRect.Height < 4)
            {
                _recBarRect = Rectangle.Empty;
                return;
            }
            Rectangle screenLocal = GetMonitorLocalRect(_selRect);
            if (IsAdjustingSelectionRect)
            {
                _recBarRect = Rectangle.Empty;
                int bwA, bhA;
                MeasureBadgeSize(_selRect, out bwA, out bhA);
                _selectedBadgeRect = PlaceBadgePreferred(_selRect, bwA, bhA, screenLocal, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty);
                return;
            }
            int margin = ScreenMargin;
            int gapY = BarGap;
            int subGap = SubBarGap;
            int innerPad = InnerEdgePad;
            int h = Sc(42);
            int padX = Sc(12);

            string fmtLabel = Lang.T("选择格式", "Format");
            int wFmtLbl = (int)Math.Ceiling(_gBack.MeasureString(fmtLabel, _fontBadge).Width) + Sc(8);
            int wMp4 = Sc(22) + (int)Math.Ceiling(_gBack.MeasureString("MP4", _fontBadge).Width) + Sc(8);
            int wGif = Sc(22) + (int)Math.Ceiling(_gBack.MeasureString("GIF", _fontBadge).Width) + Sc(6);
            int sepW = Sc(16);
            string qTxt = GetRecordQualityLabel(_recordQuality);
            int wQual = (int)Math.Ceiling(_gBack.MeasureString(qTxt, _fontBadge).Width) + Sc(24);
            int wIconDrop = Sc(34);
            int btnH = Sc(28);
            string startTxt = Lang.T("开始录制", "Record");
            string exitTxt = Lang.T("退出录制", "Exit");
            int wStart = (int)Math.Ceiling(_gBack.MeasureString(startTxt, _fontBadge).Width) + Sc(26);
            int wExit = (int)Math.Ceiling(_gBack.MeasureString(exitTxt, _fontBadge).Width) + Sc(24);

            int totalW = padX + wFmtLbl + wMp4 + wGif + sepW + wQual + Sc(8) + wIconDrop + Sc(4) + wIconDrop + Sc(10) + wStart + Sc(8) + wExit + padX;
            int x = _selRect.Right - totalW;
            if (x < screenLocal.Left + margin) x = screenLocal.Left + margin;
            if (x + totalW > screenLocal.Right - margin) x = screenLocal.Right - totalW - margin;

            int bw, bh;
            MeasureBadgeSize(_selRect, out bw, out bh);
            int bxTop = Math.Max(screenLocal.Left + margin, Math.Min(screenLocal.Right - margin - bw, _selRect.Left));
            bool canBadgeAbove = (_selRect.Top - gapY - bh >= screenLocal.Top + margin);
            bool canBadgeRight = (_selRect.Right + gapY + bw <= screenLocal.Right - margin);
            bool canBadgeLeft = (_selRect.Left - gapY - bw >= screenLocal.Left + margin);

            int belowSpace = screenLocal.Bottom - margin - (_selRect.Bottom + gapY);
            int aboveSpace = (_selRect.Top - gapY) - (screenLocal.Top + margin);
            int y;
            Rectangle badgeRect = Rectangle.Empty;

            if (belowSpace >= h)
            {
                // 1. 下边距够：录屏栏放下方框外，圆角框按 上→右→左→内 摆放
                y = _selRect.Bottom + gapY;
                _recBarRect = new Rectangle(x, y, totalW, h);
                badgeRect = PlaceBadgePreferred(_selRect, bw, bh, screenLocal, _recBarRect, Rectangle.Empty, Rectangle.Empty);
            }
            else if (canBadgeAbove && aboveSpace >= bh + subGap + h)
            {
                // 2. 下边距不够且上方够叠放：圆角框贴上外侧，录屏栏始终在圆角框上面
                badgeRect = new Rectangle(bxTop, _selRect.Top - gapY - bh, bw, bh);
                y = badgeRect.Top - subGap - h;
                _recBarRect = new Rectangle(x, y, totalW, h);
            }
            else
            {
                // 3. 上方高度不够同时放圆角框和录屏栏：优先保圆角框在外部（上→右→左→内），录屏栏放下（收进框内右下角）
                int innerBottom = Math.Min(_selRect.Bottom - innerPad, screenLocal.Bottom - margin);
                int innerRight = Math.Min(_selRect.Right - innerPad, screenLocal.Right - margin);
                y = innerBottom - h;
                if (x + totalW > innerRight) x = innerRight - totalW;
                if (x < screenLocal.Left + margin) x = screenLocal.Left + margin;
                if (y < screenLocal.Top + margin) y = screenLocal.Top + margin;
                _recBarRect = new Rectangle(x, y, totalW, h);
                badgeRect = PlaceBadgePreferred(_selRect, bw, bh, screenLocal, _recBarRect, Rectangle.Empty, Rectangle.Empty);
            }

            _selectedBadgeRect = badgeRect;
            int cy = y + (h - btnH) / 2;
            int cx = x + padX + wFmtLbl;
            _recMp4Rect = new Rectangle(cx, cy, wMp4, btnH); cx += wMp4;
            _recGifRect = new Rectangle(cx, cy, wGif, btnH); cx += wGif + sepW;
            _recQualityRect = new Rectangle(cx, cy, wQual, btnH); cx += wQual + Sc(8);
            _recSpeakerRect = new Rectangle(cx, cy, wIconDrop, btnH); cx += wIconDrop + Sc(4);
            _recMicRect = new Rectangle(cx, cy, wIconDrop, btnH); cx += wIconDrop + Sc(10);
            _recStartRect = new Rectangle(cx, cy, wStart, btnH); cx += wStart + Sc(8);
            _recExitRect = new Rectangle(cx, cy, wExit, btnH);
        }

        private string GetRecordQualityLabel(RecordQuality q)
        {
            if (q == RecordQuality.HD) return Lang.T("高清", "HD");
            if (q == RecordQuality.Ultra) return Lang.T("原画", "Ultra");
            return Lang.T("标清", "SD");
        }

        private void LayoutToolbars()
        {
            LayoutTopModeBar();
            if (_captureTab == CaptureTabMode.Record)
            {
                _toolbarRect = Rectangle.Empty;
                _propBarRect = Rectangle.Empty;
                _gripRect = Rectangle.Empty;
                LayoutRecordBar();
                return;
            }
            _recBarRect = Rectangle.Empty;

            if (_mode != InteractionMode.Selected || _selRect.Width < 4 || _selRect.Height < 4)
            {
                _toolbarRect = Rectangle.Empty;
                _propBarRect = Rectangle.Empty;
                _gripRect = Rectangle.Empty;
                _selectedBadgeRect = Rectangle.Empty;
                _radiusTrackRect = Rectangle.Empty;
                _shadowToggleRect = Rectangle.Empty;
                return;
            }

            if (IsAdjustingSelectionRect)
            {
                _toolbarRect = Rectangle.Empty;
                _propBarRect = Rectangle.Empty;
                _gripRect = Rectangle.Empty;
                _colorBtnRects.Clear();
                _widthTrackRect = Rectangle.Empty;
                int bwA, bhA;
                MeasureBadgeSize(_selRect, out bwA, out bhA);
                _selectedBadgeRect = PlaceBadgePreferred(_selRect, bwA, bhA, GetMonitorLocalRect(_selRect),
                    Rectangle.Empty, Rectangle.Empty, Rectangle.Empty);
                return;
            }

            int gripW = Sc(18);
            int padX = Sc(6);
            int gap = Sc(3);
            int sepW = Sc(13);
            int totalW = padX + gripW + Sc(4) + padX;
            for (int i = 0; i < _toolbarButtons.Count; i++)
            {
                totalW += _toolbarButtons[i].IsSeparator ? sepW : (_btnW + gap);
            }

            Rectangle screenLocal = GetMonitorLocalRect(_selRect);
            int margin = ScreenMargin;
            int gapY = BarGap;
            int subGap = SubBarGap;
            int innerPad = InnerEdgePad;
            bool showProp = (_activeTool != DrawTool.None);
            int extraPropSpace = showProp ? (_propBarHeight + subGap) : 0;

            int bw, bh;
            MeasureBadgeSize(_selRect, out bw, out bh);
            int bxTop = Math.Max(screenLocal.Left + margin, Math.Min(screenLocal.Right - margin - bw, _selRect.Left));
            bool canBadgeAbove = (_selRect.Top - gapY - bh >= screenLocal.Top + margin);
            bool canBadgeRight = (_selRect.Right + gapY + bw <= screenLocal.Right - margin);
            bool canBadgeLeft = (_selRect.Left - gapY - bw >= screenLocal.Left + margin);

            int x, y;
            int toolbarZone = 0; // 0=下方框外, 1=上方框外, 2=框内/手动
            Rectangle preBadge = Rectangle.Empty;
            if (_toolbarDragged)
            {
                x = _toolbarManualPos.X;
                y = _toolbarManualPos.Y;
                if (x < screenLocal.Left + margin) x = screenLocal.Left + margin;
                if (x + totalW > screenLocal.Right - margin) x = screenLocal.Right - totalW - margin;
                if (y < screenLocal.Top + margin) y = screenLocal.Top + margin;
                if (y + _toolbarHeight > screenLocal.Bottom - margin) y = screenLocal.Bottom - _toolbarHeight - margin;
                toolbarZone = 2;
            }
            else
            {
                // 默认右对齐选区右下角
                x = _selRect.Right - totalW;
                if (x < screenLocal.Left + margin) x = screenLocal.Left + margin;
                if (x + totalW > screenLocal.Right - margin) x = screenLocal.Right - totalW - margin;

                int belowSpace = screenLocal.Bottom - margin - (_selRect.Bottom + gapY);
                int aboveSpace = (_selRect.Top - gapY) - (screenLocal.Top + margin);

                if (belowSpace >= _toolbarHeight + extraPropSpace)
                {
                    // 1. 下边距够放 主栏+属性栏：放下方框外
                    y = _selRect.Bottom + gapY;
                    toolbarZone = 0;
                }
                else if (canBadgeAbove && aboveSpace >= bh + subGap + _toolbarHeight + extraPropSpace)
                {
                    // 2. 下边距不够，上方够叠放：[属性栏?] → [主栏] → [圆角框] → [选区框]
                    preBadge = new Rectangle(bxTop, _selRect.Top - gapY - bh, bw, bh);
                    y = preBadge.Top - subGap - _toolbarHeight;
                    toolbarZone = 1;
                }
                else if (belowSpace >= _toolbarHeight)
                {
                    // 3. 下方至少能放主工具栏：主栏放下方框外，圆角框优先上外侧
                    y = _selRect.Bottom + gapY;
                    toolbarZone = 0;
                }
                else if (canBadgeAbove && aboveSpace >= bh + subGap + _toolbarHeight)
                {
                    // 4. 上方够放 主栏 + 圆角框：工具栏严格位于圆角框上面
                    preBadge = new Rectangle(bxTop, _selRect.Top - gapY - bh, bw, bh);
                    y = preBadge.Top - subGap - _toolbarHeight;
                    toolbarZone = 1;
                }
                else
                {
                    // 5. 上方高度不够同时放圆角框与操作栏：优先保留圆角框在外部（上→右→左→内），操作栏放下（收进框内右下角）
                    int innerBottom = Math.Min(_selRect.Bottom - innerPad, screenLocal.Bottom - margin);
                    int innerRight = Math.Min(_selRect.Right - innerPad, screenLocal.Right - margin);
                    y = innerBottom - _toolbarHeight;
                    if (x + totalW > innerRight) x = innerRight - totalW;
                    if (x < screenLocal.Left + margin) x = screenLocal.Left + margin;
                    if (y < screenLocal.Top + margin) y = screenLocal.Top + margin;
                    toolbarZone = 2;
                }
            }

            _toolbarRect = new Rectangle(x, y, totalW, _toolbarHeight);
            _gripRect = new Rectangle(x + Sc(4), y + Sc(5), gripW, _toolbarHeight - Sc(10));

            int cx = x + padX + gripW + Sc(2);
            int cy = y + (_toolbarHeight - _btnH) / 2;
            for (int i = 0; i < _toolbarButtons.Count; i++)
            {
                ToolbarBtn b = _toolbarButtons[i];
                if (b.IsSeparator)
                {
                    b.Bounds = new Rectangle(cx + sepW / 2, y + Sc(11), Math.Max(1, Sc(1)), _toolbarHeight - Sc(22));
                    cx += sepW;
                }
                else
                {
                    b.Bounds = new Rectangle(cx, cy, _btnW, _btnH);
                    cx += _btnW + gap;
                }
            }

            // 二级属性栏自适应：优先向选区外侧展开
            _colorBtnRects.Clear();
            if (showProp)
            {
                int trackW = Sc(86);
                int colSz = Sc(16);
                int colGap = Sc(6);
                int propW = Sc(46) + trackW + Sc(40) + Palette.Length * colSz + (Palette.Length - 1) * colGap + Sc(12);

                int px = _toolbarRect.Right - propW;
                if (px < screenLocal.Left + margin) px = _toolbarRect.Left;
                if (px + propW > screenLocal.Right - margin) px = screenLocal.Right - propW - margin;
                if (px < screenLocal.Left + margin) px = screenLocal.Left + margin;

                bool canPlaceBelow = (_toolbarRect.Bottom + subGap + _propBarHeight <= screenLocal.Bottom - margin);
                bool canPlaceAbove = (_toolbarRect.Top - subGap - _propBarHeight >= screenLocal.Top + margin);

                if (toolbarZone == 1)
                {
                    // 主栏在选区上方框外：优先继续往上方框外展开（始终在圆角框上方）
                    _propPlacedAbove = canPlaceAbove || !canPlaceBelow;
                }
                else if (toolbarZone == 0)
                {
                    _propPlacedAbove = !canPlaceBelow && canPlaceAbove;
                }
                else if (!_toolbarDragged)
                {
                    _propPlacedAbove = canPlaceAbove || !canPlaceBelow;
                }
                else
                {
                    _propPlacedAbove = !canPlaceBelow && canPlaceAbove;
                }

                int py = _propPlacedAbove ? (_toolbarRect.Top - _propBarHeight - subGap) : (_toolbarRect.Bottom + subGap);
                if (py < screenLocal.Top + margin) py = screenLocal.Top + margin;
                if (py + _propBarHeight > screenLocal.Bottom - margin) py = screenLocal.Bottom - _propBarHeight - margin;

                _propBarRect = new Rectangle(px, py, propW, _propBarHeight);
                _widthTrackRect = new Rectangle(px + Sc(46), py + (_propBarHeight - Sc(16)) / 2, trackW, Sc(16));

                int cbx = _widthTrackRect.Right + Sc(40);
                int cby = py + (_propBarHeight - colSz) / 2;
                for (int i = 0; i < Palette.Length; i++)
                {
                    _colorBtnRects.Add(new Rectangle(cbx, cby, colSz, colSz));
                    cbx += colSz + colGap;
                }
            }
            else
            {
                _propBarRect = Rectangle.Empty;
                _widthTrackRect = Rectangle.Empty;
            }

            // 最终确定圆角框位置：已按规则预设的直接使用，否则按 上→右→左→内 计算并避让主栏/属性栏
            if (!preBadge.IsEmpty && !preBadge.IntersectsWith(_toolbarRect) &&
                (_propBarRect.IsEmpty || !preBadge.IntersectsWith(_propBarRect)))
            {
                _selectedBadgeRect = preBadge;
            }
            else
            {
                _selectedBadgeRect = PlaceBadgePreferred(_selRect, bw, bh, screenLocal, _toolbarRect, _propBarRect, Rectangle.Empty);
            }
        }

        private Rectangle GetMonitorLocalRect(Rectangle selLocal)
        {
            Rectangle selScreen = new Rectangle(
                selLocal.X + _virtualBounds.X,
                selLocal.Y + _virtualBounds.Y,
                Math.Max(1, selLocal.Width),
                Math.Max(1, selLocal.Height));
            Screen scr = Screen.FromRectangle(selScreen);
            Rectangle sb = scr.Bounds;
            return new Rectangle(sb.X - _virtualBounds.X, sb.Y - _virtualBounds.Y, sb.Width, sb.Height);
        }

        private Rectangle[] GetHandleRects()
        {
            int x1 = _selRect.Left;
            int xm = _selRect.Left + _selRect.Width / 2;
            int x2 = _selRect.Right;
            int y1 = _selRect.Top;
            int ym = _selRect.Top + _selRect.Height / 2;
            int y2 = _selRect.Bottom;
            int d = Math.Max(7, Sc(6));
            int h = d / 2;

            return new Rectangle[]
            {
                new Rectangle(x1 - h, y1 - h, d, d),
                new Rectangle(xm - h, y1 - h, d, d),
                new Rectangle(x2 - h, y1 - h, d, d),
                new Rectangle(x1 - h, ym - h, d, d),
                new Rectangle(x2 - h, ym - h, d, d),
                new Rectangle(x1 - h, y2 - h, d, d),
                new Rectangle(xm - h, y2 - h, d, d),
                new Rectangle(x2 - h, y2 - h, d, d)
            };
        }

        private bool ShouldShowHandles()
        {
            // 完全对齐 QQNT：激活标注工具或已有标注时隐藏 8 个白圆点（录屏模式保留 8 点方便微调录制区）
            if (_captureTab == CaptureTabMode.Record) return _mode == InteractionMode.Selected;
            return _mode == InteractionMode.Selected && _activeTool == DrawTool.None && _annotations.Count == 0;
        }

        private DragHandle HitTestHandle(Point pt)
        {
            if (_mode != InteractionMode.Selected || _annotations.Count > 0 || _activeTool != DrawTool.None)
                return DragHandle.None;

            Rectangle[] handles = GetHandleRects();
            DragHandle[] map = new DragHandle[]
            {
                DragHandle.TopLeft, DragHandle.TopCenter, DragHandle.TopRight,
                DragHandle.MiddleLeft, DragHandle.MiddleRight,
                DragHandle.BottomLeft, DragHandle.BottomCenter, DragHandle.BottomRight
            };
            int inflate = Sc(5);
            for (int i = 0; i < handles.Length; i++)
            {
                if (Rectangle.Inflate(handles[i], inflate, inflate).Contains(pt)) return map[i];
            }
            int tol = Sc(5);
            bool onL = Math.Abs(pt.X - _selRect.Left) <= tol && pt.Y >= _selRect.Top && pt.Y <= _selRect.Bottom;
            bool onR = Math.Abs(pt.X - _selRect.Right) <= tol && pt.Y >= _selRect.Top && pt.Y <= _selRect.Bottom;
            bool onT = Math.Abs(pt.Y - _selRect.Top) <= tol && pt.X >= _selRect.Left && pt.X <= _selRect.Right;
            bool onB = Math.Abs(pt.Y - _selRect.Bottom) <= tol && pt.X >= _selRect.Left && pt.X <= _selRect.Right;
            if (onL && onT) return DragHandle.TopLeft;
            if (onR && onT) return DragHandle.TopRight;
            if (onL && onB) return DragHandle.BottomLeft;
            if (onR && onB) return DragHandle.BottomRight;
            if (onL) return DragHandle.MiddleLeft;
            if (onR) return DragHandle.MiddleRight;
            if (onT) return DragHandle.TopCenter;
            if (onB) return DragHandle.BottomCenter;
            return DragHandle.None;
        }

        private Cursor GetCursorForHandle(DragHandle h)
        {
            switch (h)
            {
                case DragHandle.TopLeft:
                case DragHandle.BottomRight: return Cursors.SizeNWSE;
                case DragHandle.TopRight:
                case DragHandle.BottomLeft: return Cursors.SizeNESW;
                case DragHandle.TopCenter:
                case DragHandle.BottomCenter: return Cursors.SizeNS;
                case DragHandle.MiddleLeft:
                case DragHandle.MiddleRight: return Cursors.SizeWE;
                case DragHandle.MoveSelection: return Cursors.Default;
                default: return Cursors.Default;
            }
        }

        private bool IsInUiBar(Point pt)
        {
            if (!_topBarRect.IsEmpty && _topBarRect.Contains(pt)) return true;
            if (!_recBarRect.IsEmpty && _recBarRect.Contains(pt)) return true;
            if (!_toolbarRect.IsEmpty && _toolbarRect.Contains(pt)) return true;
            if (!_propBarRect.IsEmpty && _propBarRect.Contains(pt)) return true;
            if (_mode == InteractionMode.Selected && ComputeBadgeRect(_selRect).Contains(pt)) return true;
            return false;
        }

        private Rectangle GetCurrentActiveRect()
        {
            if (_mode == InteractionMode.Selected) return _selRect;
            if (_isMouseDown && _hasMovedEnough) return _selRect;
            return _hoverWinRect;
        }

        private bool ShouldShowMagnifier()
        {
            if (!_topBarRect.IsEmpty && _topBarRect.Contains(_mousePos)) return false;
            return (_mode == InteractionMode.Selecting) ||
                   (_dragHandle >= DragHandle.TopLeft && _dragHandle <= DragHandle.BottomRight);
        }

        private Rectangle ComputeMagnifierRect(Point pt)
        {
            // 对齐 QQNT 紧凑精致放大镜尺寸
            int sampleW = 24;
            int sampleH = 20;
            int zoom = Math.Max(4, (int)Math.Round(4f * _s));
            int boxW = sampleW * zoom;
            int boxH = sampleH * zoom;
            int infoH = Sc(60);
            int totalH = boxH + infoH;

            Rectangle scrLocal = GetMonitorLocalRect(new Rectangle(pt.X, pt.Y, 1, 1));
            int ox = pt.X + Sc(18);
            int oy = pt.Y + Sc(22);
            if (ox + boxW + Sc(8) > scrLocal.Right) ox = pt.X - boxW - Sc(18);
            if (oy + totalH + Sc(8) > scrLocal.Bottom) oy = pt.Y - totalH - Sc(18);
            if (ox < scrLocal.Left + 4) ox = scrLocal.Left + 4;
            if (oy < scrLocal.Top + 4) oy = scrLocal.Top + 4;

            return new Rectangle(ox, oy, boxW, totalH);
        }

        private Rectangle ComputeBadgeRect(Rectangle activeRect)
        {
            if (activeRect.IsEmpty || activeRect.Width <= 0 || activeRect.Height <= 0) return Rectangle.Empty;

            if (_mode == InteractionMode.Selected && activeRect == _selRect && !_selectedBadgeRect.IsEmpty)
            {
                return _selectedBadgeRect;
            }

            int bw, bh;
            MeasureBadgeSize(activeRect, out bw, out bh);
            Rectangle mon = GetMonitorLocalRect(activeRect);
            Rectangle obsBar = (_mode == InteractionMode.Selected)
                ? (!_toolbarRect.IsEmpty ? _toolbarRect : _recBarRect)
                : Rectangle.Empty;
            Rectangle obsProp = (_mode == InteractionMode.Selected) ? _propBarRect : Rectangle.Empty;
            Rectangle obsTop = (_mode == InteractionMode.Selecting) ? _topBarRect : Rectangle.Empty;
            return PlaceBadgePreferred(activeRect, bw, bh, mon, obsBar, obsProp, obsTop);
        }

        private Rectangle ComputeTooltipRect()
        {
            if (_mode != InteractionMode.Selected) return Rectangle.Empty;
            if (_dragHandle == DragHandle.MoveToolbar) return Rectangle.Empty;

            string tipText = null;
            Rectangle anchorRect = Rectangle.Empty;

            if (_hoverGrip)
            {
                tipText = Lang.T("拖动工具栏", "Drag toolbar");
                anchorRect = _gripRect;
            }
            else if (!string.IsNullOrEmpty(_hoverBtnId))
            {
                for (int i = 0; i < _toolbarButtons.Count; i++)
                {
                    if (_toolbarButtons[i].Id == _hoverBtnId)
                    {
                        tipText = _toolbarButtons[i].Tooltip;
                        anchorRect = _toolbarButtons[i].Bounds;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(tipText) || anchorRect.IsEmpty) return Rectangle.Empty;

            SizeF sz = _gBack.MeasureString(tipText, _fontTip);
            int tw = (int)Math.Ceiling(sz.Width) + Sc(14);
            int th = Sc(24);
            int tx = anchorRect.Left + (anchorRect.Width - tw) / 2;
            int tipGap = SubBarGap;
            int margin = ScreenMargin;
            int ty = _toolbarRect.Top - th - tipGap;
            if (_propPlacedAbove && !_propBarRect.IsEmpty)
            {
                ty = _propBarRect.Top - th - tipGap;
            }
            if (ty < margin)
            {
                ty = (!_propPlacedAbove && !_propBarRect.IsEmpty ? _propBarRect.Bottom : _toolbarRect.Bottom) + tipGap;
            }
            if (tx < margin) tx = margin;
            if (tx + tw > _vw - margin) tx = _vw - tw - margin;
            return new Rectangle(tx, ty, tw, th);
        }

        private Rectangle ComputeToastRect()
        {
            if (string.IsNullOrEmpty(_toastMessage)) return Rectangle.Empty;
            SizeF sz = _gBack.MeasureString(_toastMessage, _fontToast);
            int bw = (int)Math.Ceiling(sz.Width) + Sc(18);
            int bh = Sc(28);
            int bx = _mousePos.X + Sc(18);
            int by = _mousePos.Y - bh - Sc(10);
            if (bx + bw > _vw - 8) bx = _vw - bw - 8;
            if (by < 8) by = _mousePos.Y + Sc(18);
            return new Rectangle(bx, by, bw, bh);
        }

        private float GetTextBorderWidth()
        {
            // 统一文本选中态与编辑态（含二次编辑）边框粗细：比上一版小 1px，切换零突兀
            return Math.Max(2f, 2f * _s);
        }

        private RectangleF GetTextFrameForItem(AnnotationItem item)
        {
            // 左右对称 + 上下视觉居中内边距（抵消微软雅黑字形略偏上的视觉重心）
            int padX = Sc(4);
            int padTop = Sc(3);
            int padBottom = Sc(1);
            RectangleF b = item.GetTextBounds(_gBack);
            return RectangleF.FromLTRB(b.Left - padX, b.Top - padTop, b.Right + padX, b.Bottom + padBottom);
        }

        private RectangleF[] GetSelectedAnnHandles()
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return new RectangleF[0];
            AnnotationItem item = _annotations[_selectedAnnIndex];
            float d = Math.Max(8f, 7f * _s);
            float h = d / 2f;

            if (item.Tool == DrawTool.Arrow)
            {
                return new RectangleF[]
                {
                    new RectangleF(item.Start.X - h, item.Start.Y - h, d, d),
                    new RectangleF(item.End.X - h, item.End.Y - h, d, d)
                };
            }
            if (item.Tool == DrawTool.Text)
            {
                RectangleF tb = GetTextFrameForItem(item);
                return new RectangleF[]
                {
                    new RectangleF(tb.Left - h, tb.Top - h, d, d),
                    new RectangleF(tb.Right - h, tb.Top - h, d, d),
                    new RectangleF(tb.Left - h, tb.Bottom - h, d, d),
                    new RectangleF(tb.Right - h, tb.Bottom - h, d, d)
                };
            }
            // 对齐 QQNT：矩形/椭圆/画笔显示 8 个白色实心圆点（四角 + 四边中点）
            RectangleF b = item.GetBounds(_gBack);
            float mx = b.Left + b.Width / 2f;
            float my = b.Top + b.Height / 2f;
            return new RectangleF[]
            {
                new RectangleF(b.Left - h, b.Top - h, d, d),     // 0: TL
                new RectangleF(mx - h, b.Top - h, d, d),         // 1: TC
                new RectangleF(b.Right - h, b.Top - h, d, d),    // 2: TR
                new RectangleF(b.Left - h, my - h, d, d),        // 3: ML
                new RectangleF(b.Right - h, my - h, d, d),       // 4: MR
                new RectangleF(b.Left - h, b.Bottom - h, d, d),  // 5: BL
                new RectangleF(mx - h, b.Bottom - h, d, d),      // 6: BC
                new RectangleF(b.Right - h, b.Bottom - h, d, d)  // 7: BR
            };
        }

        private Cursor GetCursorForAnnHandle(int handleIdx)
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return Cursors.Default;
            AnnotationItem item = _annotations[_selectedAnnIndex];
            if (item.Tool == DrawTool.Arrow) return Cursors.SizeAll;
            if (item.Tool == DrawTool.Text)
            {
                return (handleIdx == 0 || handleIdx == 3) ? Cursors.SizeNWSE : Cursors.SizeNESW;
            }
            // 8 个手柄对应方向
            switch (handleIdx)
            {
                case 0:
                case 7: return Cursors.SizeNWSE;
                case 2:
                case 5: return Cursors.SizeNESW;
                case 1:
                case 6: return Cursors.SizeNS;
                case 3:
                case 4: return Cursors.SizeWE;
                default: return Cursors.Default;
            }
        }

        private int HitTestSelectedAnnHandle(Point pt)
        {
            RectangleF[] hs = GetSelectedAnnHandles();
            float inflate = Sc(5);
            for (int i = 0; i < hs.Length; i++)
            {
                if (RectangleF.Inflate(hs[i], inflate, inflate).Contains(pt)) return i;
            }
            return -1;
        }

        private int HitTestAnnotation(Point pt)
        {
            float tol = Math.Max(6f, 6f * _s);
            for (int i = _annotations.Count - 1; i >= 0; i--)
            {
                if (i == _editingTextIndex) continue;
                if (_annotations[i].Tool == DrawTool.Mosaic) continue;
                if (_annotations[i].HitTest(pt, _gBack, tol)) return i;
            }
            return -1;
        }

        private bool IsOnEditingTextBorder(Point pt)
        {
            if (!_isEditingText || _editingTextFrame.IsEmpty) return false;
            Rectangle outer = Rectangle.Inflate(_editingTextFrame, Sc(7), Sc(7));
            Rectangle inner = Rectangle.Inflate(_editingTextFrame, -Sc(2), -Sc(2));
            return outer.Contains(pt) && !inner.Contains(pt);
        }

        private Rectangle ComputeSelectedAnnDirty()
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return Rectangle.Empty;
            RectangleF b = _annotations[_selectedAnnIndex].GetBounds(_gBack);
            int pad = Sc(14);
            return Rectangle.FromLTRB((int)Math.Floor(b.Left) - pad, (int)Math.Floor(b.Top) - pad,
                (int)Math.Ceiling(b.Right) + pad, (int)Math.Ceiling(b.Bottom) + pad);
        }

        private void ResizeSelectedAnnotation(int handleIdx, Point pt)
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count || _dragStartAnn == null) return;
            AnnotationItem item = _annotations[_selectedAnnIndex];
            Point clamped = ClampPointToRect(pt, _selRect);

            if (item.Tool == DrawTool.Arrow)
            {
                if (handleIdx == 0) item.Start = clamped;
                else if (handleIdx == 1) item.End = clamped;
                return;
            }

            if (item.Tool == DrawTool.Text)
            {
                // 按对角角点拖动等比缩放字号，并严格夹紧在安全选区内绝不越界
                RectangleF ob = _dragStartAnnBounds;
                float anchorX = (handleIdx == 0 || handleIdx == 2) ? ob.Right : ob.Left;
                float anchorY = (handleIdx == 0 || handleIdx == 1) ? ob.Bottom : ob.Top;
                float nw = Math.Abs(clamped.X - anchorX);
                float nh = Math.Abs(clamped.Y - anchorY);
                float scale = Math.Max(nw / Math.Max(10f, ob.Width), nh / Math.Max(10f, ob.Height));
                float newFont = Math.Max(10f * _s, Math.Min(96f * _s, _dragStartAnn.FontSize * scale));
                item.FontSize = newFont;
                Point loc = Point.Round(ob.Location);
                if (handleIdx == 0 || handleIdx == 2)
                {
                    RectangleF nb = item.GetTextBounds(_gBack);
                    loc = new Point((int)Math.Round(anchorX - nb.Width), (int)Math.Round((handleIdx == 0) ? (anchorY - nb.Height) : ob.Top));
                }
                else if (handleIdx == 1)
                {
                    RectangleF nb = item.GetTextBounds(_gBack);
                    loc = new Point((int)Math.Round(ob.Left), (int)Math.Round(anchorY - nb.Height));
                }
                ClampTextSizeAndLocation(item.Text, ref newFont, ref loc);
                item.FontSize = newFont;
                item.Start = loc;
                _fontSizeVal = Math.Max(12f, Math.Min(48f, (float)Math.Round(newFont / _s)));
                return;
            }

            // 矩形 / 椭圆 / 画笔：8 个手柄自由调整尺寸（0:TL 1:TC 2:TR 3:ML 4:MR 5:BL 6:BC 7:BR）
            float left = _dragStartAnnBounds.Left;
            float top = _dragStartAnnBounds.Top;
            float right = _dragStartAnnBounds.Right;
            float bottom = _dragStartAnnBounds.Bottom;
            if (handleIdx == 0 || handleIdx == 3 || handleIdx == 5) left = clamped.X;
            if (handleIdx == 2 || handleIdx == 4 || handleIdx == 7) right = clamped.X;
            if (handleIdx == 0 || handleIdx == 1 || handleIdx == 2) top = clamped.Y;
            if (handleIdx == 5 || handleIdx == 6 || handleIdx == 7) bottom = clamped.Y;

            RectangleF newR = RectangleF.FromLTRB(Math.Min(left, right), Math.Min(top, bottom),
                Math.Max(left, right), Math.Max(top, bottom));
            if (newR.Width < 4f) newR.Width = 4f;
            if (newR.Height < 4f) newR.Height = 4f;
            item.ScaleFromRect(_dragStartAnnBounds, newR);
        }

        private void SyncPropsFromSelectedAnn()
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return;
            AnnotationItem item = _annotations[_selectedAnnIndex];
            _drawColor = item.Color;
            if (item.Tool == DrawTool.Text) _fontSizeVal = Math.Max(12f, Math.Min(48f, (float)Math.Round(item.FontSize / _s)));
            else if (item.Tool == DrawTool.Mosaic) _mosaicSizeVal = Math.Max(4f, Math.Min(24f, (float)Math.Round(item.Width / (_s * 0.65f))));
            else _strokeWidthVal = Math.Max(1f, Math.Min(16f, (float)Math.Round(item.Width / (_s * 0.65f))));
        }

        private void DeleteSelectedAnnotation()
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return;
            Rectangle oldDirty = ComputeSelectedAnnDirty();
            PushUndoSnapshot();
            _annotations.RemoveAt(_selectedAnnIndex);
            _selectedAnnIndex = -1;
            _bakedDirty = true;
            FlushDirty(new Rectangle[] { oldDirty, ExpandRect(_toolbarRect, Sc(10)) });
        }

        private Rectangle ComputeItemDirtyRect(AnnotationItem item)
        {
            if (item == null) return Rectangle.Empty;
            int pad = (int)Math.Ceiling(Math.Max(item.Width * 5f, 32f * _s));
            if (item.Tool == DrawTool.Brush || item.Tool == DrawTool.Mosaic)
            {
                if (item.Points.Count == 0) return Rectangle.Empty;
                float minX = item.Points[0].X, maxX = item.Points[0].X;
                float minY = item.Points[0].Y, maxY = item.Points[0].Y;
                for (int i = 1; i < item.Points.Count; i++)
                {
                    PointF p = item.Points[i];
                    if (p.X < minX) minX = p.X;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.Y > maxY) maxY = p.Y;
                }
                return Rectangle.FromLTRB((int)minX - pad, (int)minY - pad, (int)maxX + pad, (int)maxY + pad);
            }
            return Rectangle.FromLTRB(
                (int)Math.Min(item.Start.X, item.End.X) - pad,
                (int)Math.Min(item.Start.Y, item.End.Y) - pad,
                (int)Math.Max(item.Start.X, item.End.X) + pad,
                (int)Math.Max(item.Start.Y, item.End.Y) + pad);
        }

        private static Rectangle ExpandRect(Rectangle r, int m)
        {
            if (r.IsEmpty) return Rectangle.Empty;
            return new Rectangle(r.X - m, r.Y - m, r.Width + m * 2, r.Height + m * 2);
        }

        private void RequestFlushThrottled()
        {
            long now = _frameClock.ElapsedMilliseconds;
            // 约 140Hz 上限：鼠标高频移动不堆积 UI 线程，松手/按下仍即时同步刷新
            if (now - _lastFlushMs >= 7)
            {
                _pendingFlush = false;
                if (_flushCoalesceTimer != null) _flushCoalesceTimer.Stop();
                FlushDirty(new Rectangle[0]);
            }
            else
            {
                _pendingFlush = true;
                if (_flushCoalesceTimer != null && !_flushCoalesceTimer.Enabled)
                {
                    _flushCoalesceTimer.Start();
                }
            }
        }

        private void FlushDirty(Rectangle[] extraRects)
        {
            if (IsDisposed || !IsHandleCreated) return;
            _lastFlushMs = _frameClock.ElapsedMilliseconds;
            _pendingFlush = false;
            if (_flushCoalesceTimer != null) _flushCoalesceTimer.Stop();

            Rectangle activeRect = GetCurrentActiveRect();
            Rectangle currMagRect = ShouldShowMagnifier() ? ComputeMagnifierRect(_mousePos) : Rectangle.Empty;
            Rectangle currBadgeRect = ComputeBadgeRect(activeRect);
            Rectangle currTipRect = ComputeTooltipRect();
            Rectangle currToastRect = ComputeToastRect();
            Rectangle currItemRect = ComputeItemDirtyRect(_currentItem);
            Rectangle currSelAnnRect = ComputeSelectedAnnDirty();
            Rectangle currTextFrame = _isEditingText ? ExpandRect(_editingTextFrame, 8) : Rectangle.Empty;

            List<Rectangle> dirtyList = new List<Rectangle>();
            int borderPad = Sc(12);
            int shadowPad = Sc(10);

            if (activeRect != _prevActiveRect)
            {
                AddDirty(dirtyList, _prevActiveRect, activeRect, borderPad);
            }
            if (currMagRect != _prevMagRect || ShouldShowMagnifier())
            {
                AddRect(dirtyList, ExpandRect(_prevMagRect, shadowPad));
                AddRect(dirtyList, ExpandRect(currMagRect, shadowPad));
            }
            bool currBadgeExtended = (_mode == InteractionMode.Selected && activeRect.Width >= Sc(220));
            if (currBadgeRect != _prevBadgeRect ||
                activeRect.Size != _prevBadgeSize ||
                currBadgeExtended != _prevBadgeExtended)
            {
                AddRect(dirtyList, ExpandRect(_prevBadgeRect, 4));
                AddRect(dirtyList, ExpandRect(currBadgeRect, 4));
            }
            if (_toolbarRect != _prevToolbarRect)
            {
                AddRect(dirtyList, ExpandRect(_prevToolbarRect, shadowPad));
                AddRect(dirtyList, ExpandRect(_toolbarRect, shadowPad));
            }
            if (_topBarRect != _prevTopBarRect)
            {
                AddRect(dirtyList, ExpandRect(_prevTopBarRect, shadowPad));
                AddRect(dirtyList, ExpandRect(_topBarRect, shadowPad));
            }
            if (_recBarRect != _prevRecBarRect)
            {
                AddRect(dirtyList, ExpandRect(_prevRecBarRect, shadowPad));
                AddRect(dirtyList, ExpandRect(_recBarRect, shadowPad));
            }
            if (_propBarRect != _prevPropBarRect)
            {
                AddRect(dirtyList, ExpandRect(_prevPropBarRect, shadowPad));
                AddRect(dirtyList, ExpandRect(_propBarRect, shadowPad));
            }
            if (currTipRect != _prevTipRect)
            {
                AddRect(dirtyList, ExpandRect(_prevTipRect, 4));
                AddRect(dirtyList, ExpandRect(currTipRect, 4));
            }
            if (currToastRect != _prevToastRect)
            {
                AddRect(dirtyList, ExpandRect(_prevToastRect, 6));
                AddRect(dirtyList, ExpandRect(currToastRect, 6));
            }
            if (!_prevItemDirty.IsEmpty || !currItemRect.IsEmpty)
            {
                AddRect(dirtyList, _prevItemDirty);
                AddRect(dirtyList, currItemRect);
            }
            if (currSelAnnRect != _prevSelAnnDirty)
            {
                AddRect(dirtyList, _prevSelAnnDirty);
                AddRect(dirtyList, currSelAnnRect);
            }
            if (currTextFrame != _prevTextFrameRect)
            {
                AddRect(dirtyList, _prevTextFrameRect);
                AddRect(dirtyList, currTextFrame);
            }
            if (extraRects != null)
            {
                for (int i = 0; i < extraRects.Length; i++) AddRect(dirtyList, extraRects[i]);
            }

            _prevActiveRect = activeRect;
            _prevMagRect = currMagRect;
            _prevBadgeRect = currBadgeRect;
            _prevBadgeSize = activeRect.Size;
            _prevBadgeExtended = currBadgeExtended;
            _prevToolbarRect = _toolbarRect;
            _prevTopBarRect = _topBarRect;
            _prevRecBarRect = _recBarRect;
            _prevPropBarRect = _propBarRect;
            _prevTipRect = currTipRect;
            _prevToastRect = currToastRect;
            _prevItemDirty = currItemRect;
            _prevSelAnnDirty = currSelAnnRect;
            _prevTextFrameRect = currTextFrame;

            if (dirtyList.Count == 0) return;

            Rectangle screenBounds = new Rectangle(0, 0, _vw, _vh);
            List<Rectangle> merged = MergeRects(dirtyList, screenBounds);

            IntPtr hwndDc = NativeMethods.GetDC(Handle);
            try
            {
                for (int i = 0; i < merged.Count; i++)
                {
                    Rectangle dr = merged[i];
                    if (dr.Width <= 0 || dr.Height <= 0) continue;
                    RenderRegionToBack(dr);
                    NativeMethods.BitBlt(hwndDc, dr.X, dr.Y, dr.Width, dr.Height, _hdcBack, dr.X, dr.Y, NativeMethods.SRCCOPY);
                }
            }
            finally
            {
                NativeMethods.ReleaseDC(Handle, hwndDc);
            }
        }

        private void AddDirty(List<Rectangle> list, Rectangle oldR, Rectangle newR, int pad)
        {
            if (oldR.IsEmpty || newR.IsEmpty)
            {
                AddRect(list, ExpandRect(oldR, pad));
                AddRect(list, ExpandRect(newR, pad));
                return;
            }
            if (_mode == InteractionMode.Selecting && !_isMouseDown)
            {
                // 同一候选窗口仅刷边框，切换不同窗口时补刷完整旧/新矩形避免明暗残影冲突
                if (oldR == newR)
                {
                    AddBorderBands(list, newR, pad);
                }
                else
                {
                    AddRect(list, ExpandRect(oldR, pad));
                    AddRect(list, ExpandRect(newR, pad));
                }
                return;
            }
            int minX = Math.Min(oldR.Left, newR.Left) - pad;
            int maxX = Math.Max(oldR.Right, newR.Right) + pad;
            int minY = Math.Min(oldR.Top, newR.Top) - pad;
            int maxY = Math.Max(oldR.Bottom, newR.Bottom) + pad;
            if (oldR.Top != newR.Top) AddRect(list, Rectangle.FromLTRB(minX, Math.Min(oldR.Top, newR.Top) - pad, maxX, Math.Max(oldR.Top, newR.Top) + pad));
            if (oldR.Bottom != newR.Bottom) AddRect(list, Rectangle.FromLTRB(minX, Math.Min(oldR.Bottom, newR.Bottom) - pad, maxX, Math.Max(oldR.Bottom, newR.Bottom) + pad));
            if (oldR.Left != newR.Left) AddRect(list, Rectangle.FromLTRB(Math.Min(oldR.Left, newR.Left) - pad, minY, Math.Max(oldR.Left, newR.Left) + pad, maxY));
            if (oldR.Right != newR.Right) AddRect(list, Rectangle.FromLTRB(Math.Min(oldR.Right, newR.Right) - pad, minY, Math.Max(oldR.Right, newR.Right) + pad, maxY));

            int oldXm = oldR.Left + oldR.Width / 2;
            int newXm = newR.Left + newR.Width / 2;
            int oldYm = oldR.Top + oldR.Height / 2;
            int newYm = newR.Top + newR.Height / 2;
            if (oldXm != newXm)
            {
                AddRect(list, new Rectangle(oldXm - pad, oldR.Top - pad, pad * 2, pad * 2));
                AddRect(list, new Rectangle(oldXm - pad, oldR.Bottom - pad, pad * 2, pad * 2));
                AddRect(list, new Rectangle(newXm - pad, newR.Top - pad, pad * 2, pad * 2));
                AddRect(list, new Rectangle(newXm - pad, newR.Bottom - pad, pad * 2, pad * 2));
            }
            if (oldYm != newYm)
            {
                AddRect(list, new Rectangle(oldR.Left - pad, oldYm - pad, pad * 2, pad * 2));
                AddRect(list, new Rectangle(oldR.Right - pad, oldYm - pad, pad * 2, pad * 2));
                AddRect(list, new Rectangle(newR.Left - pad, newYm - pad, pad * 2, pad * 2));
                AddRect(list, new Rectangle(newR.Right - pad, newYm - pad, pad * 2, pad * 2));
            }
        }

        private static void AddBorderBands(List<Rectangle> list, Rectangle r, int pad)
        {
            if (r.IsEmpty) return;
            AddRect(list, new Rectangle(r.Left - pad, r.Top - pad, r.Width + pad * 2, pad * 2));
            AddRect(list, new Rectangle(r.Left - pad, r.Bottom - pad, r.Width + pad * 2, pad * 2));
            AddRect(list, new Rectangle(r.Left - pad, r.Top - pad, pad * 2, r.Height + pad * 2));
            AddRect(list, new Rectangle(r.Right - pad, r.Top - pad, pad * 2, r.Height + pad * 2));
        }

        private static void AddRect(List<Rectangle> list, Rectangle r)
        {
            if (r.Width > 0 && r.Height > 0) list.Add(r);
        }

        private static List<Rectangle> MergeRects(List<Rectangle> input, Rectangle bounds)
        {
            List<Rectangle> res = new List<Rectangle>(input.Count);
            for (int i = 0; i < input.Count; i++)
            {
                Rectangle r = Rectangle.Intersect(input[i], bounds);
                if (!r.IsEmpty) res.Add(r);
            }
            bool anyMerged = true;
            while (anyMerged && res.Count > 1)
            {
                anyMerged = false;
                for (int i = 0; i < res.Count; i++)
                {
                    for (int j = i + 1; j < res.Count; j++)
                    {
                        if (res[i].IntersectsWith(res[j]))
                        {
                            // 智能面积感知合并：仅合并几乎不增加空白面积的重叠块，
                            // 绝不把 4 条细边框条带合并成一个巨大的全屏实心矩形（拖拽提速 10 倍+！）
                            Rectangle u = Rectangle.Union(res[i], res[j]);
                            long a1 = (long)res[i].Width * res[i].Height;
                            long a2 = (long)res[j].Width * res[j].Height;
                            long au = (long)u.Width * u.Height;
                            if (au <= a1 + a2 + 8192)
                            {
                                res[i] = u;
                                res.RemoveAt(j);
                                anyMerged = true;
                                j--;
                            }
                        }
                    }
                }
            }
            return res;
        }

        private void RenderRegionToBack(Rectangle clip)
        {
            clip = Rectangle.Intersect(clip, new Rectangle(0, 0, _vw, _vh));
            if (clip.IsEmpty) return;

            // 1. 纯 GDI BitBlt 铺暗图
            NativeMethods.BitBlt(_hdcBack, clip.X, clip.Y, clip.Width, clip.Height,
                _hdcDark, clip.X, clip.Y, NativeMethods.SRCCOPY);

            Rectangle activeRect = GetCurrentActiveRect();

            // 2. 纯 GDI BitBlt 挖亮选区原图
            if (!activeRect.IsEmpty && activeRect.Width > 0 && activeRect.Height > 0)
            {
                Rectangle lit = Rectangle.Intersect(clip, activeRect);
                if (!lit.IsEmpty)
                {
                    NativeMethods.BitBlt(_hdcBack, lit.X, lit.Y, lit.Width, lit.Height,
                        _hdcLight, lit.X, lit.Y, NativeMethods.SRCCOPY);
                }
            }

            GraphicsState st = _gBack.Save();
            _gBack.SetClip(clip);

            // 3. 已提交标注缓存层 + 当前拖动标注
            if (_mode == InteractionMode.Selected && (_annotations.Count > 0 || _currentItem != null))
            {
                RebuildBakedLayer();
                Rectangle selClip = Rectangle.Intersect(clip, _selRect);
                if (!selClip.IsEmpty)
                {
                    if (_hdcBaked != IntPtr.Zero && _bakedSize.Width == _selRect.Width && _bakedSize.Height == _selRect.Height)
                    {
                        NativeMethods.BitBlt(_hdcBack, selClip.X, selClip.Y, selClip.Width, selClip.Height,
                            _hdcBaked, selClip.X - _selRect.X, selClip.Y - _selRect.Y, NativeMethods.SRCCOPY);
                    }
                    GraphicsState s2 = _gBack.Save();
                    _gBack.SetClip(selClip);
                    if (_currentItem != null)
                    {
                        _currentItem.Render(_gBack, 0, 0, _mosaicBmp);
                    }
                    // 对齐 QQNT：选中标记框时无多余蓝虚线外框，直接在图形上显示 8 个白色实心圆点（文字显示同色细实线框 + 4 角圆点）
                    if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && !_isEditingText)
                    {
                        AnnotationItem sel = _annotations[_selectedAnnIndex];
                        if (sel.Tool == DrawTool.Text)
                        {
                            RectangleF sb = GetTextFrameForItem(sel);
                            using (Pen tp = new Pen(sel.Color, GetTextBorderWidth()))
                            {
                                tp.Alignment = PenAlignment.Center;
                                _gBack.DrawRectangle(tp, sb.X, sb.Y, sb.Width, sb.Height);
                            }
                        }
                        else if (sel.Tool == DrawTool.Brush)
                        {
                            RectangleF sb = sel.GetBounds(_gBack);
                            using (Pen dp = new Pen(QqBlue, 1f))
                            {
                                dp.DashStyle = DashStyle.Dash;
                                _gBack.DrawRectangle(dp, sb.X, sb.Y, sb.Width, sb.Height);
                            }
                        }
                        RectangleF[] hs = GetSelectedAnnHandles();
                        using (Pen hsPen = new Pen(Color.FromArgb(110, 0, 0, 0), 1f))
                        {
                            for (int hi = 0; hi < hs.Length; hi++)
                            {
                                _gBack.FillEllipse(_brushHandleFill, hs[hi]);
                                _gBack.DrawEllipse(hsPen, hs[hi]);
                            }
                        }
                    }
                    _gBack.Restore(s2);
                }
            }

            // 透明文本输入框外围绘制同色实线边框（与选中态完全同宽同尺寸，切换零突兀）
            if (_isEditingText && !_editingTextFrame.IsEmpty && clip.IntersectsWith(ExpandRect(_editingTextFrame, 8)))
            {
                using (Pen tp = new Pen(_drawColor, GetTextBorderWidth()))
                {
                    tp.Alignment = PenAlignment.Center;
                    _gBack.DrawRectangle(tp, _editingTextFrame.X, _editingTextFrame.Y,
                        _editingTextFrame.Width, _editingTextFrame.Height);
                }
            }

            // 4. 选区蓝框与 8 个纯白圆点控制手柄（对齐 QQNT）
            if (!activeRect.IsEmpty && activeRect.Width > 0 && activeRect.Height > 0)
            {
                _gBack.DrawRectangle(_penBorder, activeRect.X, activeRect.Y, activeRect.Width, activeRect.Height);

                if (ShouldShowHandles())
                {
                    Rectangle[] handles = GetHandleRects();
                    for (int i = 0; i < handles.Length; i++)
                    {
                        if (!clip.IntersectsWith(Rectangle.Inflate(handles[i], 3, 3))) continue;
                        _gBack.FillEllipse(_brushHandleFill, handles[i]);
                        _gBack.DrawEllipse(_penHandleStroke, handles[i]);
                    }
                }

                // 5. 左上角深色信息栏（尺寸 + 圆角滑块 + 阴影开关）
                Rectangle badgeR = ComputeBadgeRect(activeRect);
                if (clip.IntersectsWith(badgeR))
                {
                    DrawSizeBadge(_gBack, activeRect, badgeR);
                }
            }

            // 6. QQNT 放大镜卡片
            bool showMag = ShouldShowMagnifier();
            Rectangle magR = showMag ? ComputeMagnifierRect(_mousePos) : Rectangle.Empty;
            if (showMag && clip.IntersectsWith(ExpandRect(magR, Sc(8))))
            {
                DrawMagnifier(_gBack, _mousePos, magR);
            }

            // 7. 深色主悬浮工具栏与二级属性栏 / 录屏底部栏
            if (_mode == InteractionMode.Selected && !_toolbarRect.IsEmpty)
            {
                if (clip.IntersectsWith(ExpandRect(_toolbarRect, Sc(10))))
                {
                    DrawToolbar(_gBack);
                }
                if (!_propBarRect.IsEmpty && clip.IntersectsWith(ExpandRect(_propBarRect, Sc(10))))
                {
                    DrawPropBar(_gBack);
                }
                Rectangle tipR = ComputeTooltipRect();
                if (!tipR.IsEmpty && clip.IntersectsWith(ExpandRect(tipR, 4)))
                {
                    DrawCustomTooltip(_gBack, tipR);
                }
            }
            if (!_recBarRect.IsEmpty && clip.IntersectsWith(ExpandRect(_recBarRect, Sc(10))))
            {
                DrawRecordBar(_gBack);
            }
            if (!_topBarRect.IsEmpty && clip.IntersectsWith(ExpandRect(_topBarRect, Sc(10))))
            {
                DrawTopModeBar(_gBack);
            }

            // 8. 轻提示
            if (!string.IsNullOrEmpty(_toastMessage))
            {
                Rectangle tr = ComputeToastRect();
                if (clip.IntersectsWith(tr))
                {
                    using (GraphicsPath gp = IconHelper.RoundedRect(tr, Sc(5)))
                    {
                        _gBack.FillPath(_brushPanelBg, gp);
                    }
                    _gBack.DrawString(_toastMessage, _fontToast, _brushWhite, tr.X + Sc(9), tr.Y + Sc(5));
                }
            }

            _gBack.Restore(st);
        }

        private void DrawSizeBadge(Graphics g, Rectangle rect, Rectangle badgeR)
        {
            using (GraphicsPath gp = IconHelper.RoundedRect(badgeR, Sc(6)))
            {
                g.FillPath(_brushPanelBg, gp);
                g.DrawPath(_penPanelBorder, gp);
            }

            string txt = rect.Width.ToString() + " * " + rect.Height.ToString();
            SizeF sz = g.MeasureString(txt, _fontBadge);
            float ty = badgeR.Y + (badgeR.Height - sz.Height) / 2f + 0.5f;
            g.DrawString(txt, _fontBadge, _brushText, badgeR.X + Sc(8), ty);

            bool extended = (_mode == InteractionMode.Selected && rect.Width >= Sc(220));
            if (!extended)
            {
                _radiusTrackRect = Rectangle.Empty;
                _shadowToggleRect = Rectangle.Empty;
                return;
            }

            int x = badgeR.X + (int)Math.Ceiling(sz.Width) + Sc(18);
            g.DrawString(Lang.T("圆角", "Rad"), _fontBadge, _brushDimText, x, ty);
            x += Sc(34);

            int trackW = Sc(66);
            _radiusTrackRect = new Rectangle(x, badgeR.Y + (badgeR.Height - Sc(14)) / 2, trackW, Sc(14));
            DrawSlider(g, _radiusTrackRect, _cornerRadius / 32f);
            x += trackW + Sc(8);

            string rv = _cornerRadius.ToString();
            g.DrawString(rv, _fontBadge, _brushText, x, ty);
            x += Sc(26);

            g.DrawString(Lang.T("阴影", "Shd"), _fontBadge, _brushDimText, x, ty);
            x += Sc(34);

            int swSz = Sc(14);
            _shadowToggleRect = new Rectangle(x, badgeR.Y + (badgeR.Height - swSz) / 2, swSz, swSz);
            using (GraphicsPath sp = IconHelper.RoundedRect(_shadowToggleRect, Sc(3)))
            {
                if (_enableShadow)
                {
                    g.FillPath(_brushWhite, sp);
                    using (Pen bp = new Pen(QqBlue, Math.Max(1.5f, 1.5f * _s)))
                    {
                        g.DrawPath(bp, sp);
                    }
                }
                else
                {
                    using (SolidBrush off = new SolidBrush(Color.FromArgb(45, 255, 255, 255)))
                    {
                        g.FillPath(off, sp);
                    }
                    using (Pen bp = new Pen(_hoverShadowToggle ? Color.White : Color.FromArgb(140, 255, 255, 255), 1f))
                    {
                        g.DrawPath(bp, sp);
                    }
                }
            }
        }

        private void DrawSlider(Graphics g, Rectangle trackArea, float ratio)
        {
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            float cy = trackArea.Y + trackArea.Height / 2f;
            float th = Math.Max(2f, 2f * _s);
            RectangleF bg = new RectangleF(trackArea.X, cy - th / 2f, trackArea.Width, th);
            using (GraphicsPath gp = IconHelper.RoundedRect(bg, th / 2f))
            {
                g.FillPath(_brushTrackBg, gp);
            }
            float fillW = trackArea.Width * ratio;
            if (fillW > 1f)
            {
                RectangleF fg = new RectangleF(trackArea.X, cy - th / 2f, fillW, th);
                using (GraphicsPath gp = IconHelper.RoundedRect(fg, th / 2f))
                {
                    g.FillPath(_brushWhite, gp);
                }
            }
            float kd = Math.Max(10f, 10f * _s);
            float kx = trackArea.X + fillW - kd / 2f;
            float ky = cy - kd / 2f;
            g.FillEllipse(_brushWhite, kx, ky, kd, kd);
        }

        private void DrawMagnifier(Graphics g, Point pt, Rectangle magR)
        {
            const int sampleW = 24;
            const int sampleH = 20;
            int zoom = Math.Max(4, (int)Math.Round(4f * _s));
            int boxW = sampleW * zoom;
            int boxH = sampleH * zoom;
            int ox = magR.X;
            int oy = magR.Y;

            // 外层柔和阴影
            using (GraphicsPath sp = IconHelper.RoundedRect(new RectangleF(ox, oy + Sc(3), boxW, magR.Height), Sc(7)))
            {
                g.FillPath(_brushShadow, sp);
            }

            // 整体深色圆角卡片
            GraphicsPath cardPath = IconHelper.RoundedRect(new RectangleF(ox, oy, boxW, magR.Height), Sc(7));
            try
            {
                g.FillPath(_brushMagBg, cardPath);

                GraphicsState clipSt = g.Save();
                g.SetClip(cardPath);

                // 上部像素放大画面
                g.FillRectangle(Brushes.Black, ox, oy, boxW, boxH);
                int srcX = pt.X - sampleW / 2;
                int srcY = pt.Y - sampleH / 2;
                Rectangle validSrc = Rectangle.Intersect(new Rectangle(srcX, srcY, sampleW, sampleH), new Rectangle(0, 0, _vw, _vh));
                if (!validSrc.IsEmpty)
                {
                    int dstX = ox + (validSrc.X - srcX) * zoom;
                    int dstY = oy + (validSrc.Y - srcY) * zoom;
                    g.Flush();
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        NativeMethods.SetStretchBltMode(hdc, NativeMethods.COLORONCOLOR);
                        NativeMethods.StretchBlt(hdc, dstX, dstY, validSrc.Width * zoom, validSrc.Height * zoom,
                            _hdcLight, validSrc.X, validSrc.Y, validSrc.Width, validSrc.Height,
                            NativeMethods.SRCCOPY);
                    }
                    finally
                    {
                        g.ReleaseHdc(hdc);
                    }
                }

                // 精致细蓝十字准星（对齐 QQNT）
                int cx = ox + (sampleW / 2) * zoom + zoom / 2;
                int cy = oy + (sampleH / 2) * zoom + zoom / 2;
                g.DrawLine(_penMagCross, ox, cy, ox + boxW, cy);
                g.DrawLine(_penMagCross, cx, oy, cx, oy + boxH);

                // 底部三行清爽信息文字（对齐 QQNT：坐标 / 色值 / 按C复制色号）
                Color c = GetPixelFast(pt.X, pt.Y);
                string posTxt = string.Format(Lang.T("坐标: ({0}, {1})", "Pos: ({0}, {1})"), pt.X, pt.Y);
                string hexTxt = string.Format(Lang.T("色值: #{0:X2}{1:X2}{2:X2}", "Hex: #{0:X2}{1:X2}{2:X2}"), c.R, c.G, c.B);
                int tx = ox + Sc(8);
                int ty = oy + boxH + Sc(6);
                g.DrawString(posTxt, _fontMagText, _brushText, tx, ty);
                g.DrawString(hexTxt, _fontMagText, _brushText, tx, ty + Sc(17));
                g.DrawString(Lang.T("按C复制色号", "Press C to copy"), _fontMagText, _brushDimText, tx, ty + Sc(34));

                g.Restore(clipSt);
                g.DrawPath(_penMagBorder, cardPath);
            }
            finally
            {
                cardPath.Dispose();
            }
        }

        private void DrawToolbar(Graphics g)
        {
            using (GraphicsPath sp = IconHelper.RoundedRect(
                new RectangleF(_toolbarRect.X, _toolbarRect.Y + Sc(3), _toolbarRect.Width, _toolbarRect.Height), Sc(7)))
            {
                g.FillPath(_brushShadow, sp);
            }
            using (GraphicsPath bp = IconHelper.RoundedRect(_toolbarRect, Sc(7)))
            {
                g.FillPath(_brushPanelBg, bp);
                g.DrawPath(_penPanelBorder, bp);
            }

            // 左侧可拖动抓手图标（悬停/拖动时高亮提示）
            if (_hoverGrip || _dragHandle == DragHandle.MoveToolbar)
            {
                using (GraphicsPath gp = IconHelper.RoundedRect(_gripRect, Sc(4)))
                {
                    g.FillPath(_dragHandle == DragHandle.MoveToolbar ? _brushActiveBg : _brushHoverBg, gp);
                }
            }
            float gx = _gripRect.X + (_gripRect.Width - Sc(6)) / 2f;
            float gy = _gripRect.Y + _gripRect.Height / 2f;
            float gd = Math.Max(2f, 2f * _s);
            int dotAlpha = (_hoverGrip || _dragHandle == DragHandle.MoveToolbar) ? 230 : 115;
            using (SolidBrush gb = new SolidBrush(Color.FromArgb(dotAlpha, 255, 255, 255)))
            {
                for (int r = -1; r <= 1; r++)
                {
                    g.FillEllipse(gb, gx, gy + r * Sc(4.5f) - gd / 2f, gd, gd);
                    g.FillEllipse(gb, gx + Sc(4.5f), gy + r * Sc(4.5f) - gd / 2f, gd, gd);
                }
            }

            for (int i = 0; i < _toolbarButtons.Count; i++)
            {
                ToolbarBtn b = _toolbarButtons[i];
                if (b.IsSeparator)
                {
                    g.FillRectangle(_brushSep, b.Bounds);
                    continue;
                }

                bool isActive = b.IsToggle && _activeTool == b.Tool;
                bool isHover = (_hoverBtnId == b.Id);
                bool disabled = (b.Id == "undo" && _undoHistory.Count == 0) ||
                                (b.Id == "redo" && _redoHistory.Count == 0);

                if (isActive)
                {
                    using (GraphicsPath hp = IconHelper.RoundedRect(b.Bounds, Sc(5)))
                    {
                        g.FillPath(_brushActiveBg, hp);
                    }
                }
                else if (isHover && !disabled)
                {
                    using (GraphicsPath hp = IconHelper.RoundedRect(b.Bounds, Sc(5)))
                    {
                        g.FillPath(_brushHoverBg, hp);
                    }
                }

                Color ic = disabled ? IconDisabledColor : (isActive ? Color.White : IconColor);
                if (b.Id == "ok") ic = QqGreen;
                else if (b.Id == "cancel") ic = QqRed;

                DrawToolbarIcon(g, b.Id, b.Bounds, ic);
            }
        }

        private void DrawPropBar(Graphics g)
        {
            using (GraphicsPath sp = IconHelper.RoundedRect(
                new RectangleF(_propBarRect.X, _propBarRect.Y + Sc(3), _propBarRect.Width, _propBarRect.Height), Sc(7)))
            {
                g.FillPath(_brushShadow, sp);
            }
            using (GraphicsPath bp = IconHelper.RoundedRect(_propBarRect, Sc(7)))
            {
                g.FillPath(_brushPanelBg, bp);
                g.DrawPath(_penPanelBorder, bp);
            }

            float minV, maxV; string lbl;
            GetCurrentToolRange(out minV, out maxV, out lbl);
            float curVal = GetCurrentToolValue();

            SizeF lsz = g.MeasureString(lbl, _fontPropLabel);
            float ty = _propBarRect.Y + (_propBarHeight - lsz.Height) / 2f + 0.5f;
            g.DrawString(lbl, _fontPropLabel, _brushText, _propBarRect.X + Sc(12), ty);

            DrawSlider(g, _widthTrackRect, (curVal - minV) / (maxV - minV));

            string valStr = ((int)Math.Round(curVal)).ToString();
            g.DrawString(valStr, _fontPropLabel, _brushDimText, _widthTrackRect.Right + Sc(10), ty);

            // 分隔线
            int sepX = _widthTrackRect.Right + Sc(32);
            g.FillRectangle(_brushSep, sepX, _propBarRect.Y + Sc(10), Math.Max(1, Sc(1)), _propBarHeight - Sc(20));

            // 8 色圆角小色块
            for (int i = 0; i < _colorBtnRects.Count; i++)
            {
                Rectangle r = _colorBtnRects[i];
                bool selected = (Palette[i].ToArgb() == _drawColor.ToArgb());
                using (SolidBrush cb = new SolidBrush(Palette[i]))
                using (GraphicsPath cp = IconHelper.RoundedRect(r, Sc(3)))
                {
                    g.FillPath(cb, cp);
                }
                if (selected)
                {
                    using (Pen p = new Pen(Color.White, Math.Max(1.8f, 1.8f * _s)))
                    using (GraphicsPath sp = IconHelper.RoundedRect(Rectangle.Inflate(r, Sc(2), Sc(2)), Sc(4)))
                    {
                        g.DrawPath(p, sp);
                    }
                }
                else if (_hoverColorIdx == i)
                {
                    using (Pen p = new Pen(Color.FromArgb(180, 255, 255, 255), 1f))
                    using (GraphicsPath sp = IconHelper.RoundedRect(Rectangle.Inflate(r, Sc(1), Sc(1)), Sc(4)))
                    {
                        g.DrawPath(p, sp);
                    }
                }
            }
        }

        private void DrawCustomTooltip(Graphics g, Rectangle tipR)
        {
            string tipText = null;
            if (_hoverGrip)
            {
                tipText = Lang.T("拖动工具栏", "Drag toolbar");
            }
            else if (!string.IsNullOrEmpty(_hoverBtnId))
            {
                for (int i = 0; i < _toolbarButtons.Count; i++)
                {
                    if (_toolbarButtons[i].Id == _hoverBtnId) { tipText = _toolbarButtons[i].Tooltip; break; }
                }
            }
            if (string.IsNullOrEmpty(tipText)) return;

            using (GraphicsPath gp = IconHelper.RoundedRect(tipR, Sc(4)))
            {
                g.FillPath(_brushTipBg, gp);
                g.DrawPath(_penPanelBorder, gp);
            }
            SizeF sz = g.MeasureString(tipText, _fontTip);
            g.DrawString(tipText, _fontTip, _brushWhite,
                tipR.X + (tipR.Width - sz.Width) / 2f,
                tipR.Y + (tipR.Height - sz.Height) / 2f + 0.5f);
        }

        private void DrawToolbarIcon(Graphics g, string id, Rectangle b, Color c)
        {
            float cx = b.X + b.Width / 2f;
            float cy = b.Y + b.Height / 2f;
            float u = 7.6f * _s;
            float pw = Math.Max(1.6f, 1.5f * _s);

            using (Pen p = new Pen(c, pw))
            using (SolidBrush br = new SolidBrush(c))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;

                switch (id)
                {
                    case "rect":
                        using (GraphicsPath rp = IconHelper.RoundedRect(
                            new RectangleF(cx - u, cy - u * 0.78f, u * 2f, u * 1.56f), Sc(2)))
                        {
                            g.DrawPath(p, rp);
                        }
                        break;

                    case "ellipse":
                        g.DrawEllipse(p, cx - u, cy - u * 0.80f, u * 2f, u * 1.60f);
                        break;

                    case "arrow":
                        // 对齐 QQNT 简洁 45° 斜线箭头 ↗
                        g.DrawLine(p, cx - u * 0.82f, cy + u * 0.82f, cx + u * 0.78f, cy - u * 0.78f);
                        g.DrawLine(p, cx + u * 0.82f, cy - u * 0.82f, cx - u * 0.05f, cy - u * 0.82f);
                        g.DrawLine(p, cx + u * 0.82f, cy - u * 0.82f, cx + u * 0.82f, cy + u * 0.05f);
                        break;

                    case "brush":
                        // 对齐 QQNT 斜向画笔/铅笔轮廓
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
                        using (Font tf = new Font("Microsoft YaHei UI", 17.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel))
                        {
                            SizeF sz = g.MeasureString("A", tf);
                            g.DrawString("A", tf, br, cx - sz.Width / 2f, cy - sz.Height / 2f + 0.5f);
                        }
                        break;

                    case "mosaic":
                        {
                            float sz = u * 0.86f;
                            float sx = cx - sz;
                            float sy = cy - sz;
                            using (GraphicsPath mp = IconHelper.RoundedRect(new RectangleF(sx, sy, sz * 2f, sz * 2f), Sc(2)))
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
                        // QQNT 精致竖向图钉
                        g.DrawLine(p, cx - u * 0.48f, cy - u * 0.78f, cx + u * 0.48f, cy - u * 0.78f);
                        g.DrawLine(p, cx - u * 0.35f, cy - u * 0.78f, cx - u * 0.46f, cy + u * 0.14f);
                        g.DrawLine(p, cx + u * 0.35f, cy - u * 0.78f, cx + u * 0.46f, cy + u * 0.14f);
                        g.DrawLine(p, cx - u * 0.74f, cy + u * 0.14f, cx + u * 0.74f, cy + u * 0.14f);
                        g.DrawLine(p, cx, cy + u * 0.14f, cx, cy + u * 0.90f);
                        break;

                    case "longcap":
                        // 参考 QQNT 精致长截图剪刀图标 ✂（双圆环手柄 + 交叉锐利刀刃）
                        {
                            float ringD = u * 0.68f;
                            // 左下与右下两个对称小圆环手柄
                            g.DrawEllipse(p, cx - u * 0.80f, cy + u * 0.16f, ringD, ringD);
                            g.DrawEllipse(p, cx + u * 0.12f, cy + u * 0.16f, ringD, ringD);
                            // 交叉向上延伸的两片剪刀刃
                            g.DrawLine(p, cx - u * 0.22f, cy + u * 0.22f, cx + u * 0.66f, cy - u * 0.82f);
                            g.DrawLine(p, cx + u * 0.22f, cy + u * 0.22f, cx - u * 0.66f, cy - u * 0.82f);
                            // 中心铰链小点（精确位于两片刀刃交叉点 cy - u * 0.04f）
                            float pd = Math.Max(1.8f, 1.8f * _s);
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
                        g.DrawLine(p, cx, cy - u * 0.82f, cx, cy + u * 0.36f);
                        g.DrawLine(p, cx - u * 0.48f, cy - u * 0.12f, cx, cy + u * 0.36f);
                        g.DrawLine(p, cx + u * 0.48f, cy - u * 0.12f, cx, cy + u * 0.36f);
                        g.DrawLine(p, cx - u * 0.80f, cy + u * 0.80f, cx + u * 0.80f, cy + u * 0.80f);
                        g.DrawLine(p, cx - u * 0.80f, cy + u * 0.38f, cx - u * 0.80f, cy + u * 0.80f);
                        g.DrawLine(p, cx + u * 0.80f, cy + u * 0.38f, cx + u * 0.80f, cy + u * 0.80f);
                        break;

                    case "cancel":
                        using (Pen cp = new Pen(c, Math.Max(1.8f, 1.8f * _s)))
                        {
                            cp.StartCap = LineCap.Round;
                            cp.EndCap = LineCap.Round;
                            g.DrawLine(cp, cx - u * 0.70f, cy - u * 0.70f, cx + u * 0.70f, cy + u * 0.70f);
                            g.DrawLine(cp, cx + u * 0.70f, cy - u * 0.70f, cx - u * 0.70f, cy + u * 0.70f);
                        }
                        break;

                    case "ok":
                        using (Pen okp = new Pen(c, Math.Max(2.0f, 2.0f * _s)))
                        {
                            okp.StartCap = LineCap.Round;
                            okp.EndCap = LineCap.Round;
                            okp.LineJoin = LineJoin.Round;
                            g.DrawLines(okp, new PointF[]
                            {
                                new PointF(cx - u * 0.82f, cy + u * 0.06f),
                                new PointF(cx - u * 0.22f, cy + u * 0.66f),
                                new PointF(cx + u * 0.88f, cy - u * 0.58f)
                            });
                        }
                        break;
                }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle cr = e.ClipRectangle;
            if (cr.IsEmpty) cr = new Rectangle(0, 0, _vw, _vh);
            IntPtr dstDc = e.Graphics.GetHdc();
            try
            {
                NativeMethods.BitBlt(dstDc, cr.X, cr.Y, cr.Width, cr.Height,
                    _hdcBack, cr.X, cr.Y, NativeMethods.SRCCOPY);
            }
            finally
            {
                e.Graphics.ReleaseHdc(dstDc);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _mousePos = e.Location;

            if (e.Button == MouseButtons.Right) { HandleRightClick(); return; }
            if (e.Button != MouseButtons.Left) return;

            if (TryClickTopModeBar(e.Location)) return;
            if (_mode == InteractionMode.Selected)
            {
                // 操作栏与属性栏优先级永远高于尺寸徽章，杜绝极端位置重叠时吞掉取消/完成点击
                if (TryClickRecordBar(e.Location)) return;
                if (TryClickToolbar(e.Location)) return;
                if (TryClickPropBar(e.Location)) return;
                if (TryClickBadge(e.Location)) return;
            }

            if (_isEditingText)
            {
                // 1. 按住当前透明文本框的边框带 → 直接拖动移动当前文本框位置（不提交、不新建）！
                if (IsOnEditingTextBorder(e.Location))
                {
                    _isMouseDown = true;
                    _dragStart = e.Location;
                    _dragStartTextLoc = _textLocation;
                    _dragHandle = DragHandle.MoveEditingText;
                    Cursor = Cursors.SizeAll;
                    return;
                }
                // 2. 点击框外任意位置 → 完全对齐 QQNT：只提交关闭当前文本框，绝不立刻在点击处新建下一个！
                CommitTextBox();
                return;
            }

            _isMouseDown = true;
            _hasMovedEnough = false;
            _dragStart = e.Location;
            _dragStartRect = _selRect;

            if (_mode == InteractionMode.Selecting)
            {
                // 按下左键准备拖拽时立即允许秒级响应，不滞后
                _lastFlushMs = -100;
                _dragHandle = DragHandle.NewSelection;
                return;
            }

            // 1. 优先检测已选中标注的缩放/端点控制点
            if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
            {
                int ah = HitTestSelectedAnnHandle(e.Location);
                if (ah >= 0)
                {
                    _dragHandle = DragHandle.ResizeAnnotation;
                    _annHandleIdx = ah;
                    _dragStartAnn = _annotations[_selectedAnnIndex].Clone();
                    _dragStartAnnBounds = _annotations[_selectedAnnIndex].GetBounds(_gBack);
                    _annModifiedDuringDrag = false;
                    Cursor = GetCursorForAnnHandle(ah);
                    return;
                }
            }

            // 2. 检测是否点击了已有标注（对齐 QQNT：点击边框或文本即选中并出现调整尺寸的白圆点，悬停拖动移动，绝不新增！）
            int hitAnn = HitTestAnnotation(e.Location);
            if (hitAnn >= 0)
            {
                Rectangle oldDirty = ComputeSelectedAnnDirty();
                _selectedAnnIndex = hitAnn;
                SyncPropsFromSelectedAnn();
                _dragHandle = DragHandle.MoveAnnotation;
                _dragStartAnn = _annotations[hitAnn].Clone();
                _dragStartAnnBounds = _annotations[hitAnn].GetBounds(_gBack);
                _annModifiedDuringDrag = false;
                Cursor = Cursors.SizeAll;
                FlushDirty(new Rectangle[] { oldDirty, ComputeSelectedAnnDirty(), ExpandRect(_propBarRect, Sc(10)) });
                return;
            }

            // 3. 点在空白处，若此前选中了某个标注 → 先只取消选中（防止误新增文本框）
            if (_selectedAnnIndex >= 0)
            {
                Rectangle oldDirty = ComputeSelectedAnnDirty();
                _selectedAnnIndex = -1;
                _isMouseDown = false;
                _dragHandle = DragHandle.None;
                FlushDirty(new Rectangle[] { oldDirty });
                return;
            }

            if (_activeTool != DrawTool.None)
            {
                if (_selRect.Contains(e.Location))
                {
                    if (_activeTool == DrawTool.Text)
                    {
                        _isMouseDown = false;
                        BeginTextInput(e.Location, -1);
                        return;
                    }
                    if (_activeTool == DrawTool.Mosaic) EnsureMosaicBitmap();
                    _dragHandle = DragHandle.Drawing;
                    _currentItem = new AnnotationItem();
                    _currentItem.Tool = _activeTool;
                    _currentItem.Color = _drawColor;
                    _currentItem.Width = (_activeTool == DrawTool.Mosaic ? _mosaicSizeVal : _strokeWidthVal) * _s * 0.65f;
                    if (_currentItem.Width < 1.5f) _currentItem.Width = 1.5f;
                    _currentItem.FontSize = _fontSizeVal * _s;
                    _currentItem.Start = e.Location;
                    _currentItem.End = e.Location;
                    _currentItem.Points.Add(e.Location);
                    FlushDirty(new Rectangle[0]);
                }
                else
                {
                    _dragHandle = DragHandle.None;
                }
                return;
            }

            DragHandle hh = HitTestHandle(e.Location);
            if (hh != DragHandle.None)
            {
                Rectangle oldTb = ExpandRect(_toolbarRect, Sc(10));
                Rectangle oldPb = ExpandRect(_propBarRect, Sc(10));
                Rectangle oldRb = ExpandRect(_recBarRect, Sc(10));
                _dragHandle = hh;
                LayoutToolbars();
                FlushDirty(new Rectangle[] { oldTb, oldPb, oldRb, ExpandRect(_selRect, Sc(14)) });
                return;
            }

            if (_selRect.Contains(e.Location) && _annotations.Count == 0)
            {
                Rectangle oldTb = ExpandRect(_toolbarRect, Sc(10));
                Rectangle oldPb = ExpandRect(_propBarRect, Sc(10));
                Rectangle oldRb = ExpandRect(_recBarRect, Sc(10));
                _dragHandle = DragHandle.MoveSelection;
                LayoutToolbars();
                FlushDirty(new Rectangle[] { oldTb, oldPb, oldRb, ExpandRect(_selRect, Sc(14)) });
            }
            else if (_annotations.Count == 0)
            {
                _dragHandle = DragHandle.NewSelection;
                _selRect = Rectangle.Empty;
                FlushDirty(new Rectangle[0]);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mousePos = e.Location;

            if (!_isMouseDown)
            {
                bool topChanged = UpdateTopAndRecHover(e.Location);
                if (_mode == InteractionMode.Selecting)
                {
                    if (!_topBarRect.IsEmpty && _topBarRect.Contains(e.Location))
                    {
                        bool clearedHover = !_hoverWinRect.IsEmpty;
                        if (clearedHover) _hoverWinRect = Rectangle.Empty;
                        Cursor = _topGripRect.Contains(e.Location) ? Cursors.Default : Cursors.Hand;
                        // 仅在刚进入/离开按钮或刚清除预览框时刷新一次，彻底消除悬停卡顿！
                        if (topChanged || clearedHover)
                        {
                            FlushDirty(new Rectangle[] { ExpandRect(_topBarRect, Sc(10)) });
                        }
                        return;
                    }
                    UpdateHoverWindow(e.Location);
                    Cursor = Cursors.Default;
                    if (topChanged) FlushDirty(new Rectangle[] { ExpandRect(_topBarRect, Sc(10)) });
                    else RequestFlushThrottled();
                    return;
                }

                bool hoverChanged = UpdateHoverState(e.Location) || topChanged;
                _hoverEditingBorder = IsOnEditingTextBorder(e.Location);
                int hoverAnnHandle = (_selectedAnnIndex >= 0) ? HitTestSelectedAnnHandle(e.Location) : -1;
                if (_hoverGrip) Cursor = Cursors.Default;
                else if (IsInUiBar(e.Location)) Cursor = Cursors.Hand;
                else if (_hoverEditingBorder) Cursor = Cursors.SizeAll;
                else if (_isEditingText && _editingTextFrame.Contains(e.Location)) Cursor = Cursors.IBeam;
                else if (hoverAnnHandle >= 0) Cursor = GetCursorForAnnHandle(hoverAnnHandle);
                else if (HitTestAnnotation(e.Location) >= 0) Cursor = Cursors.SizeAll;
                else if (_activeTool == DrawTool.Text && _selRect.Contains(e.Location)) Cursor = Cursors.IBeam;
                else if (_activeTool != DrawTool.None && _selRect.Contains(e.Location)) Cursor = Cursors.Cross;
                else
                {
                    DragHandle hh = HitTestHandle(e.Location);
                    if (hh != DragHandle.None) Cursor = GetCursorForHandle(hh);
                    else if (_selRect.Contains(e.Location) && _annotations.Count == 0) Cursor = Cursors.Default;
                    else Cursor = Cursors.Default;
                }

                if (hoverChanged)
                {
                    FlushDirty(new Rectangle[] {
                        ExpandRect(_topBarRect, Sc(10)),
                        ExpandRect(_recBarRect, Sc(10)),
                        ExpandRect(_toolbarRect, Sc(10)),
                        ExpandRect(_propBarRect, Sc(10)),
                        ExpandRect(ComputeBadgeRect(_selRect), Sc(6))
                    });
                }
                return;
            }

            int dx = e.Location.X - _dragStart.X;
            int dy = e.Location.Y - _dragStart.Y;
            if (Math.Abs(dx) > 3 || Math.Abs(dy) > 3) _hasMovedEnough = true;

            switch (_dragHandle)
            {
                case DragHandle.RadiusSlider:
                    UpdateRadiusFromX(e.Location.X);
                    return;

                case DragHandle.WidthSlider:
                    UpdateWidthFromX(e.Location.X);
                    return;

                case DragHandle.MoveTopBar:
                    _topBarDragged = true;
                    _topBarManualPos = new Point(_dragStartTopBarPos.X + dx, _dragStartTopBarPos.Y + dy);
                    LayoutTopModeBar();
                    FlushDirty(new Rectangle[0]);
                    return;

                case DragHandle.MoveToolbar:
                    _toolbarDragged = true;
                    _toolbarManualPos = new Point(_dragStartToolbarPos.X + dx, _dragStartToolbarPos.Y + dy);
                    LayoutToolbars();
                    FlushDirty(new Rectangle[0]);
                    return;

                case DragHandle.MoveEditingText:
                    if (_isEditingText)
                    {
                        Rectangle oldFrame = _editingTextFrame;
                        int nx = Math.Max(_selRect.Left + 2, Math.Min(_selRect.Right - _textBox.Width - 2, _dragStartTextLoc.X + dx));
                        int ny = Math.Max(_selRect.Top + 2, Math.Min(_selRect.Bottom - _textBox.Height - 2, _dragStartTextLoc.Y + dy));
                        _textLocation = new Point(nx, ny);
                        _textBox.Location = _textLocation;
                        _editingTextFrame = Rectangle.FromLTRB(
                            _textBox.Left - Sc(4), _textBox.Top - Sc(3),
                            _textBox.Right + Sc(4), _textBox.Bottom + Sc(1));
                        Cursor = Cursors.SizeAll;
                        FlushDirty(new Rectangle[] { ExpandRect(oldFrame, 8), ExpandRect(_editingTextFrame, 8) });
                        _textBox.Invalidate();
                        _textBox.Update();
                    }
                    return;

                case DragHandle.MoveAnnotation:
                    if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && _dragStartAnn != null)
                    {
                        if (!_annModifiedDuringDrag && (Math.Abs(dx) > 1 || Math.Abs(dy) > 1))
                        {
                            PushUndoSnapshot();
                            _annModifiedDuringDrag = true;
                        }
                        if (_annModifiedDuringDrag)
                        {
                            Rectangle oldD = ComputeSelectedAnnDirty();
                            _annotations[_selectedAnnIndex].CopyGeometryFrom(_dragStartAnn, dx, dy);
                            _bakedDirty = true;
                            Cursor = Cursors.SizeAll;
                            FlushDirty(new Rectangle[] { oldD, ComputeSelectedAnnDirty() });
                        }
                    }
                    return;

                case DragHandle.ResizeAnnotation:
                    if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && _dragStartAnn != null)
                    {
                        if (!_annModifiedDuringDrag && (Math.Abs(dx) > 1 || Math.Abs(dy) > 1))
                        {
                            PushUndoSnapshot();
                            _annModifiedDuringDrag = true;
                        }
                        if (_annModifiedDuringDrag)
                        {
                            Rectangle oldD = ComputeSelectedAnnDirty();
                            ResizeSelectedAnnotation(_annHandleIdx, e.Location);
                            _bakedDirty = true;
                            Cursor = GetCursorForAnnHandle(_annHandleIdx);
                            FlushDirty(new Rectangle[] { oldD, ComputeSelectedAnnDirty(), ExpandRect(_propBarRect, Sc(10)) });
                        }
                    }
                    return;

                case DragHandle.NewSelection:
                    if (_hasMovedEnough)
                    {
                        Cursor = Cursors.Default;
                        // 一旦确认进入拖拽框选，立即清空候选窗口状态，彻底消除与悬停候选框的交互冲突
                        if (!_hoverWinRect.IsEmpty) _hoverWinRect = Rectangle.Empty;
                        _selRect = NormalizeRect(_dragStart, e.Location);
                        ClampRectToVirtual(ref _selRect);
                        RequestFlushThrottled();
                    }
                    break;

                case DragHandle.MoveSelection:
                    {
                        Rectangle r = new Rectangle(_dragStartRect.X + dx, _dragStartRect.Y + dy,
                            _dragStartRect.Width, _dragStartRect.Height);
                        if (r.Left < 0) r.X = 0;
                        if (r.Top < 0) r.Y = 0;
                        if (r.Right > _vw) r.X = _vw - r.Width;
                        if (r.Bottom > _vh) r.Y = _vh - r.Height;
                        _selRect = r;
                        LayoutToolbars();
                        RequestFlushThrottled();
                    }
                    break;

                case DragHandle.TopLeft:
                case DragHandle.TopCenter:
                case DragHandle.TopRight:
                case DragHandle.MiddleLeft:
                case DragHandle.MiddleRight:
                case DragHandle.BottomLeft:
                case DragHandle.BottomCenter:
                case DragHandle.BottomRight:
                    ResizeSelection(_dragHandle, e.Location);
                    LayoutToolbars();
                    RequestFlushThrottled();
                    break;

                case DragHandle.Drawing:
                    if (_currentItem != null)
                    {
                        Point clamped = ClampPointToRect(e.Location, _selRect);
                        if (_currentItem.Tool == DrawTool.Brush || _currentItem.Tool == DrawTool.Mosaic)
                        {
                            PointF last = _currentItem.Points[_currentItem.Points.Count - 1];
                            if (Math.Abs(clamped.X - last.X) >= 1.5f || Math.Abs(clamped.Y - last.Y) >= 1.5f)
                            {
                                _currentItem.Points.Add(clamped);
                            }
                        }
                        else if ((_currentItem.Tool == DrawTool.Rect || _currentItem.Tool == DrawTool.Ellipse) &&
                                 (Control.ModifierKeys & Keys.Shift) != 0)
                        {
                            int sdx = clamped.X - (int)_currentItem.Start.X;
                            int sdy = clamped.Y - (int)_currentItem.Start.Y;
                            int side = Math.Max(Math.Abs(sdx), Math.Abs(sdy));
                            _currentItem.End = new PointF(
                                _currentItem.Start.X + (sdx < 0 ? -side : side),
                                _currentItem.Start.Y + (sdy < 0 ? -side : side));
                        }
                        else
                        {
                            _currentItem.End = clamped;
                        }
                        FlushDirty(new Rectangle[0]);
                    }
                    break;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_isMouseDown) return;
            bool wasAdjusting = (_dragHandle == DragHandle.MoveSelection ||
                                 (_dragHandle >= DragHandle.TopLeft && _dragHandle <= DragHandle.BottomRight));
            Rectangle oldBadge = ExpandRect(_selectedBadgeRect, Sc(6));
            _isMouseDown = false;

            if (_dragHandle == DragHandle.NewSelection)
            {
                if (_hasMovedEnough && _selRect.Width >= 4 && _selRect.Height >= 4)
                {
                    _mode = InteractionMode.Selected;
                }
                else if (!_hoverWinRect.IsEmpty && _hoverWinRect.Width >= 4 && _hoverWinRect.Height >= 4)
                {
                    _selRect = _hoverWinRect;
                    _mode = InteractionMode.Selected;
                }
                _toolbarDragged = false;
                LayoutToolbars();
                if (_captureTab == CaptureTabMode.LongCapture && _mode == InteractionMode.Selected && _selRect.Width >= 40 && _selRect.Height >= 60)
                {
                    StartLongCapture();
                    return;
                }
            }
            else if (_dragHandle == DragHandle.MoveTopBar)
            {
                _topBarManualPos = _topBarRect.Location;
            }
            else if (_dragHandle == DragHandle.MoveToolbar)
            {
                _toolbarManualPos = _toolbarRect.Location;
            }
            else if (_dragHandle == DragHandle.MoveEditingText)
            {
                if (_isEditingText)
                {
                    _textBox.Focus();
                    _textBox.ApplyCustomCaret();
                }
            }
            else if (_dragHandle == DragHandle.WidthSlider)
            {
                if (_isEditingText)
                {
                    _textBox.Focus();
                    _textBox.ApplyCustomCaret();
                }
            }
            else if (_dragHandle == DragHandle.MoveAnnotation || _dragHandle == DragHandle.ResizeAnnotation)
            {
                _dragStartAnn = null;
                _annHandleIdx = -1;
                _annModifiedDuringDrag = false;
                FlushDirty(new Rectangle[] { ExpandRect(_selRect, Sc(14)), ExpandRect(_toolbarRect, Sc(10)) });
            }
            else if (_dragHandle == DragHandle.Drawing && _currentItem != null)
            {
                bool valid = (_currentItem.Tool == DrawTool.Brush || _currentItem.Tool == DrawTool.Mosaic)
                    ? (_currentItem.Points.Count >= 1)
                    : (Math.Abs(_currentItem.End.X - _currentItem.Start.X) > 2f ||
                       Math.Abs(_currentItem.End.Y - _currentItem.Start.Y) > 2f);

                if (valid)
                {
                    PushUndoSnapshot();
                    _annotations.Add(_currentItem);
                    // 对齐 QQNT：绘制完成后不自动显示调整点，悬停出现拖动样式，点击边框才出现 8 个白圆点！
                    _selectedAnnIndex = -1;
                    _bakedDirty = true;
                }
                _currentItem = null;
            }

            _dragHandle = DragHandle.None;
            if (wasAdjusting)
            {
                LayoutToolbars();
                FlushDirty(new Rectangle[]
                {
                    ExpandRect(_selRect, Sc(14)),
                    oldBadge,
                    ExpandRect(_selectedBadgeRect, Sc(6)),
                    ExpandRect(_toolbarRect, Sc(10)),
                    ExpandRect(_propBarRect, Sc(10)),
                    ExpandRect(_recBarRect, Sc(10))
                });
                return;
            }
            FlushDirty(new Rectangle[] { ExpandRect(_selRect, Sc(14)) });
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && _isMouseDown)
            {
                bool wasAdjusting = (_dragHandle == DragHandle.MoveSelection ||
                                     (_dragHandle >= DragHandle.TopLeft && _dragHandle <= DragHandle.BottomRight));
                _isMouseDown = false;
                _dragHandle = DragHandle.None;
                _dragStartAnn = null;
                _annHandleIdx = -1;
                _annModifiedDuringDrag = false;
                if (wasAdjusting && _mode == InteractionMode.Selected)
                {
                    LayoutToolbars();
                    FlushDirty(new Rectangle[]
                    {
                        ExpandRect(_selRect, Sc(14)),
                        ExpandRect(_toolbarRect, Sc(10)),
                        ExpandRect(_propBarRect, Sc(10)),
                        ExpandRect(_recBarRect, Sc(10))
                    });
                }
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (_mode == InteractionMode.Selected && !IsInUiBar(e.Location))
            {
                // 双击已有文字标注原地进入透明编辑框二次编辑（先清理拖动状态，避免紧随其后的 MouseUp 干扰焦点）
                int hit = HitTestAnnotation(e.Location);
                if (hit >= 0 && _annotations[hit].Tool == DrawTool.Text)
                {
                    _isMouseDown = false;
                    _dragHandle = DragHandle.None;
                    _dragStartAnn = null;
                    _annModifiedDuringDrag = false;
                    BeginTextInput(Point.Round(_annotations[hit].Start), hit);
                    return;
                }
                if (_selRect.Contains(e.Location) && !_isEditingText)
                {
                    FinishAndCopy();
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_isEditingText) return;

            if (e.KeyCode == Keys.Escape)
            {
                if (_selectedAnnIndex >= 0)
                {
                    Rectangle oldD = ComputeSelectedAnnDirty();
                    _selectedAnnIndex = -1;
                    FlushDirty(new Rectangle[] { oldD });
                    return;
                }
                Close();
                return;
            }

            if (e.KeyCode == Keys.C && !e.Control && _mode == InteractionMode.Selecting)
            {
                Color c = GetPixelFast(_mousePos.X, _mousePos.Y);
                string hex = string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
                try { Clipboard.SetText(hex); ShowToast(Lang.T("已复制色号 ", "Copied ") + hex); }
                catch { }
                return;
            }

            if (_mode != InteractionMode.Selected) return;

            if (e.KeyCode == Keys.Enter) { FinishAndCopy(); return; }
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                if (_selectedAnnIndex >= 0) { DeleteSelectedAnnotation(); return; }
            }
            if (e.Control && e.KeyCode == Keys.Z) { if (e.Shift) Redo(); else Undo(); return; }
            if (e.Control && e.KeyCode == Keys.Y) { Redo(); return; }
            if (e.Control && e.KeyCode == Keys.S) { SaveToFile(); return; }
            if (e.Control && (e.KeyCode == Keys.T || e.KeyCode == Keys.P)) { PinSelection(); return; }
            if (e.Control && e.KeyCode == Keys.C) { FinishAndCopy(); return; }

            if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
            {
                int step = e.Shift ? 10 : 1;
                int mdx = 0, mdy = 0;
                if (e.KeyCode == Keys.Left) mdx = -step;
                else if (e.KeyCode == Keys.Right) mdx = step;
                else if (e.KeyCode == Keys.Up) mdy = -step;
                else if (e.KeyCode == Keys.Down) mdy = step;
                if (mdx != 0 || mdy != 0)
                {
                    AnnotationItem sel = _annotations[_selectedAnnIndex];
                    RectangleF b = sel.GetBounds(_gBack);
                    float effDx = mdx;
                    float effDy = mdy;
                    if (b.Left + effDx < _selRect.Left) effDx = _selRect.Left - b.Left;
                    if (b.Right + effDx > _selRect.Right) effDx = _selRect.Right - b.Right;
                    if (b.Top + effDy < _selRect.Top) effDy = _selRect.Top - b.Top;
                    if (b.Bottom + effDy > _selRect.Bottom) effDy = _selRect.Bottom - b.Bottom;
                    if (Math.Abs(effDx) > 0.1f || Math.Abs(effDy) > 0.1f)
                    {
                        Rectangle oldD = ComputeSelectedAnnDirty();
                        PushUndoSnapshot();
                        sel.Offset(effDx, effDy);
                        _bakedDirty = true;
                        FlushDirty(new Rectangle[] { oldD, ComputeSelectedAnnDirty() });
                    }
                    return;
                }
            }
            else if (_annotations.Count == 0)
            {
                int step = e.Shift ? 10 : 1;
                if (e.KeyCode == Keys.Left) MoveSel(-step, 0);
                else if (e.KeyCode == Keys.Right) MoveSel(step, 0);
                else if (e.KeyCode == Keys.Up) MoveSel(0, -step);
                else if (e.KeyCode == Keys.Down) MoveSel(0, step);
            }
        }

        private void MoveSel(int dx, int dy)
        {
            Rectangle r = new Rectangle(_selRect.X + dx, _selRect.Y + dy, _selRect.Width, _selRect.Height);
            if (r.Left < 0) r.X = 0;
            if (r.Top < 0) r.Y = 0;
            if (r.Right > _vw) r.X = _vw - r.Width;
            if (r.Bottom > _vh) r.Y = _vh - r.Height;
            _selRect = r;
            LayoutToolbars();
            FlushDirty(new Rectangle[0]);
        }

        private void HandleRightClick()
        {
            if (_isEditingText) { CancelTextBox(); return; }
            if (_mode == InteractionMode.Selected)
            {
                if (_annotations.Count == 0 && _activeTool == DrawTool.None)
                {
                    Rectangle oldSel = _selRect;
                    _mode = InteractionMode.Selecting;
                    _selRect = Rectangle.Empty;
                    _toolbarRect = Rectangle.Empty;
                    _propBarRect = Rectangle.Empty;
                    _gripRect = Rectangle.Empty;
                    _toolbarDragged = false;
                    _hoverGrip = false;
                    _hoverBtnId = null;
                    UpdateHoverWindow(_mousePos);
                    FlushDirty(new Rectangle[] { ExpandRect(oldSel, Sc(16)) });
                    return;
                }
                Close();
                return;
            }
            Close();
        }

        private bool UpdateHoverState(Point pt)
        {
            string prevBtn = _hoverBtnId;
            int prevCol = _hoverColorIdx;
            bool prevSh = _hoverShadowToggle;
            bool prevGrip = _hoverGrip;
            _hoverBtnId = null;
            _hoverColorIdx = -1;
            _hoverGrip = !_gripRect.IsEmpty && _gripRect.Contains(pt);
            _hoverShadowToggle = !_shadowToggleRect.IsEmpty && _shadowToggleRect.Contains(pt);

            if (!_hoverGrip && !_toolbarRect.IsEmpty && _toolbarRect.Contains(pt))
            {
                for (int i = 0; i < _toolbarButtons.Count; i++)
                {
                    ToolbarBtn b = _toolbarButtons[i];
                    if (!b.IsSeparator && b.Bounds.Contains(pt))
                    {
                        _hoverBtnId = b.Id;
                        break;
                    }
                }
            }
            else if (!_propBarRect.IsEmpty && _propBarRect.Contains(pt))
            {
                for (int i = 0; i < _colorBtnRects.Count; i++)
                {
                    if (_colorBtnRects[i].Contains(pt)) { _hoverColorIdx = i; break; }
                }
            }
            return (prevBtn != _hoverBtnId) || (prevCol != _hoverColorIdx) || (prevSh != _hoverShadowToggle) || (prevGrip != _hoverGrip);
        }

        private bool TryClickBadge(Point pt)
        {
            if (!_radiusTrackRect.IsEmpty && Rectangle.Inflate(_radiusTrackRect, Sc(4), Sc(4)).Contains(pt))
            {
                _isMouseDown = true;
                _dragHandle = DragHandle.RadiusSlider;
                UpdateRadiusFromX(pt.X);
                return true;
            }
            if (!_shadowToggleRect.IsEmpty && Rectangle.Inflate(_shadowToggleRect, Sc(4), Sc(4)).Contains(pt))
            {
                _enableShadow = !_enableShadow;
                ShowToast(_enableShadow
                    ? Lang.T("已开启导出阴影", "Shadow enabled")
                    : Lang.T("已关闭导出阴影", "Shadow disabled"));
                FlushDirty(new Rectangle[] { ExpandRect(ComputeBadgeRect(_selRect), Sc(6)) });
                return true;
            }
            return false;
        }

        private void UpdateRadiusFromX(int x)
        {
            if (_radiusTrackRect.IsEmpty) return;
            float ratio = (x - _radiusTrackRect.X) / (float)_radiusTrackRect.Width;
            ratio = Math.Max(0f, Math.Min(1f, ratio));
            int nr = (int)Math.Round(ratio * 32f);
            if (nr != _cornerRadius)
            {
                _cornerRadius = nr;
                FlushDirty(new Rectangle[] { ExpandRect(ComputeBadgeRect(_selRect), Sc(6)) });
            }
        }

        private void UpdateWidthFromX(int x)
        {
            if (_widthTrackRect.IsEmpty) return;
            float minV, maxV; string lbl;
            GetCurrentToolRange(out minV, out maxV, out lbl);
            float ratio = (x - _widthTrackRect.X) / (float)_widthTrackRect.Width;
            ratio = Math.Max(0f, Math.Min(1f, ratio));
            SetCurrentToolValue(minV + ratio * (maxV - minV));
            FlushDirty(new Rectangle[] { ExpandRect(_propBarRect, Sc(8)) });
        }

        private bool TryClickToolbar(Point pt)
        {
            if (_toolbarRect.IsEmpty || !_toolbarRect.Contains(pt)) return false;

            // 点中左侧抓手图标即可拖动工具栏
            if (!_gripRect.IsEmpty && _gripRect.Contains(pt))
            {
                if (_isEditingText) CommitTextBox();
                _isMouseDown = true;
                _dragHandle = DragHandle.MoveToolbar;
                _dragStart = pt;
                _dragStartToolbarPos = _toolbarRect.Location;
                Cursor = Cursors.Default;
                FlushDirty(new Rectangle[] { ExpandRect(_toolbarRect, Sc(10)) });
                return true;
            }

            if (_isEditingText) CommitTextBox();

            for (int i = 0; i < _toolbarButtons.Count; i++)
            {
                ToolbarBtn b = _toolbarButtons[i];
                if (b.IsSeparator || !b.Bounds.Contains(pt)) continue;

                if (b.IsToggle)
                {
                    _activeTool = (_activeTool == b.Tool) ? DrawTool.None : b.Tool;
                    if (_activeTool == DrawTool.Mosaic) EnsureMosaicBitmap();
                    LayoutToolbars();
                    FlushDirty(new Rectangle[] {
                        ExpandRect(_selRect, Sc(12)),
                        ExpandRect(_toolbarRect, Sc(10)),
                        ExpandRect(_propBarRect, Sc(10))
                    });
                    return true;
                }

                switch (b.Id)
                {
                    case "undo": Undo(); break;
                    case "redo": Redo(); break;
                    case "pin": PinSelection(); break;
                    case "longcap": StartLongCapture(); break;
                    case "save": SaveToFile(); break;
                    case "cancel": Close(); break;
                    case "ok": FinishAndCopy(); break;
                }
                return true;
            }
            return true;
        }

        private bool TryClickPropBar(Point pt)
        {
            if (_propBarRect.IsEmpty || !_propBarRect.Contains(pt)) return false;

            if (!_widthTrackRect.IsEmpty && Rectangle.Inflate(_widthTrackRect, Sc(6), Sc(6)).Contains(pt))
            {
                if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && !_isEditingText)
                {
                    PushUndoSnapshot();
                }
                _isMouseDown = true;
                _dragHandle = DragHandle.WidthSlider;
                UpdateWidthFromX(pt.X);
                return true;
            }
            for (int i = 0; i < _colorBtnRects.Count; i++)
            {
                if (_colorBtnRects[i].Contains(pt))
                {
                    _drawColor = Palette[i];
                    if (_isEditingText)
                    {
                        _textBox.ForeColor = _drawColor;
                        _textBox.UpdateCaretAppearance(_drawColor, Math.Max(2, Sc(1.5f)), (int)Math.Ceiling(_fontSizeVal * _s * 1.18f));
                        _textBox.Invalidate();
                        _textBox.Update();
                    }
                    else if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
                    {
                        PushUndoSnapshot();
                        _annotations[_selectedAnnIndex].Color = _drawColor;
                        _bakedDirty = true;
                    }
                    FlushDirty(new Rectangle[] { ExpandRect(_propBarRect, Sc(8)), ComputeSelectedAnnDirty(), ExpandRect(_editingTextFrame, 6) });
                    return true;
                }
            }
            return true;
        }

        private void BeginTextInput(Point loc, int existingIndex)
        {
            _editingTextIndex = existingIndex;
            _selectedAnnIndex = -1;
            _textLocation = ClampPointToRect(loc, _selRect);

            if (existingIndex >= 0 && existingIndex < _annotations.Count)
            {
                AnnotationItem old = _annotations[existingIndex];
                _drawColor = old.Color;
                _currentEditFontSizePx = (float)Math.Round(old.FontSize);
                _fontSizeVal = Math.Max(12f, Math.Min(48f, (float)Math.Round(_currentEditFontSizePx / _s)));
                _textBox.Font = GetCachedFont(_currentEditFontSizePx);
                _textBox.Text = old.Text;
                _origEditText = old.Text;
                _origEditColor = old.Color;
                _origEditFontSizePx = _currentEditFontSizePx;
                _origEditLoc = Point.Round(old.Start);
                _bakedDirty = true;
            }
            else
            {
                _currentEditFontSizePx = (float)Math.Round(_fontSizeVal * _s);
                _textBox.Font = GetCachedFont(_currentEditFontSizePx);
                _textBox.Text = "";
                _origEditText = "";
                _origEditColor = _drawColor;
                _origEditFontSizePx = _currentEditFontSizePx;
                _origEditLoc = _textLocation;
            }

            // 一次性构建干净底图缓存（不含正在编辑的文字）
            RebuildEditBgCache();

            _textBox.ForeColor = _drawColor;
            _textBox.Location = _textLocation;
            _textBox.UpdateCaretAppearance(_drawColor, Math.Max(2, Sc(1.5f)), (int)Math.Ceiling(_currentEditFontSizePx * 1.18f));
            ResizeTextBoxToFit();
            _textBox.Visible = true;
            _textBox.BringToFront();
            _textBox.LockFormattingRect();
            _textBox.SelectionStart = _textBox.Text.Length;
            _isEditingText = true;
            _editingTextFrame = Rectangle.FromLTRB(
                _textBox.Left - Sc(4), _textBox.Top - Sc(3),
                _textBox.Right + Sc(4), _textBox.Bottom + Sc(1));
            FlushDirty(new Rectangle[] { ExpandRect(_editingTextFrame, 10), ExpandRect(_propBarRect, Sc(10)) });
            _textBox.Focus();
            _textBox.ApplyCustomCaret();
            _textBox.Invalidate();
            _textBox.Update();
        }

        private void ResizeTextBoxToFit()
        {
            if (_textBox == null) return;
            float fpx = _currentEditFontSizePx;
            Point loc = _textLocation;
            Size sz = ClampTextSizeAndLocation(_textBox.Text, ref fpx, ref loc);
            _currentEditFontSizePx = (float)Math.Round(fpx);
            _textLocation = loc;

            Rectangle oldFrame = _editingTextFrame;
            if (_textBox.Location != _textLocation) _textBox.Location = _textLocation;
            if (_textBox.Size != sz) _textBox.Size = sz;
            _textBox.LockFormattingRect();
            if (_isEditingText)
            {
                _editingTextFrame = Rectangle.FromLTRB(
                    _textBox.Left - Sc(4), _textBox.Top - Sc(3),
                    _textBox.Right + Sc(4), _textBox.Bottom + Sc(1));
                FlushDirty(new Rectangle[] { ExpandRect(oldFrame, 10), ExpandRect(_editingTextFrame, 10) });
            }
        }

        private void TextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelTextBox(); }
            else if (e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; CommitTextBox(); }
            else if (e.Control && e.KeyCode == Keys.Z) { e.SuppressKeyPress = true; CancelTextBox(); }
        }

        private void CommitTextBox()
        {
            if (!_isEditingText) return;
            string txt = _textBox.Text;
            int editIdx = _editingTextIndex;
            Rectangle oldFrame = _editingTextFrame;
            _textBox.Visible = false;
            _isEditingText = false;
            _editingTextIndex = -1;
            _editingTextFrame = Rectangle.Empty;
            ReleaseEditBgCache();
            Focus();

            bool hasContent = (!string.IsNullOrEmpty(txt) && txt.Trim().Length > 0);
            if (editIdx >= 0 && editIdx < _annotations.Count)
            {
                bool changed = (txt != _origEditText) ||
                               (_drawColor.ToArgb() != _origEditColor.ToArgb()) ||
                               (Math.Abs(_currentEditFontSizePx - _origEditFontSizePx) >= 0.5f) ||
                               (_textLocation != _origEditLoc);
                if (changed) PushUndoSnapshot();
                if (hasContent)
                {
                    AnnotationItem item = _annotations[editIdx];
                    item.Text = txt;
                    item.Color = _drawColor;
                    item.FontSize = _currentEditFontSizePx;
                    item.Start = _textLocation;
                    _selectedAnnIndex = editIdx;
                }
                else
                {
                    _annotations.RemoveAt(editIdx);
                    _selectedAnnIndex = -1;
                }
                _bakedDirty = true;
            }
            else if (hasContent)
            {
                PushUndoSnapshot();
                AnnotationItem item = new AnnotationItem();
                item.Tool = DrawTool.Text;
                item.Color = _drawColor;
                item.FontSize = _currentEditFontSizePx;
                item.Start = _textLocation;
                item.Text = txt;
                _annotations.Add(item);
                // 对齐 QQNT：提交文字后不显示编辑框，悬停文字出现拖动样式，点击选中调整尺寸，双击重新编辑！
                _selectedAnnIndex = -1;
                _bakedDirty = true;
            }
            FlushDirty(new Rectangle[] { ExpandRect(oldFrame, 8), ExpandRect(_selRect, Sc(12)), ExpandRect(_toolbarRect, Sc(10)) });
        }

        private void CancelTextBox()
        {
            Rectangle oldFrame = _editingTextFrame;
            _textBox.Visible = false;
            _textBox.Text = "";
            _isEditingText = false;
            _editingTextIndex = -1;
            _editingTextFrame = Rectangle.Empty;
            ReleaseEditBgCache();
            _bakedDirty = true;
            Focus();
            FlushDirty(new Rectangle[] { ExpandRect(oldFrame, 8), ExpandRect(_selRect, Sc(12)) });
        }

        private void Undo()
        {
            if (_isEditingText) { CancelTextBox(); return; }
            if (_undoHistory.Count == 0) return;
            _redoHistory.Add(CloneAnnotations(_annotations));
            List<AnnotationItem> prev = _undoHistory[_undoHistory.Count - 1];
            _undoHistory.RemoveAt(_undoHistory.Count - 1);
            _annotations.Clear();
            _annotations.AddRange(prev);
            _selectedAnnIndex = -1;
            _bakedDirty = true;
            FlushDirty(new Rectangle[] { ExpandRect(_selRect, Sc(14)), ExpandRect(_toolbarRect, Sc(10)) });
        }

        private void Redo()
        {
            if (_redoHistory.Count == 0) return;
            _undoHistory.Add(CloneAnnotations(_annotations));
            List<AnnotationItem> next = _redoHistory[_redoHistory.Count - 1];
            _redoHistory.RemoveAt(_redoHistory.Count - 1);
            _annotations.Clear();
            _annotations.AddRange(next);
            _selectedAnnIndex = -1;
            _bakedDirty = true;
            FlushDirty(new Rectangle[] { ExpandRect(_selRect, Sc(14)), ExpandRect(_toolbarRect, Sc(10)) });
        }

        private void CopyLightRectToBitmap(Bitmap dst, Rectangle srcRect, PixelFormat fmt)
        {
            BitmapData bd = dst.LockBits(new Rectangle(0, 0, srcRect.Width, srcRect.Height),
                ImageLockMode.WriteOnly, fmt);
            try
            {
                int copyBytes = srcRect.Width * 4;
                for (int y = 0; y < srcRect.Height; y++)
                {
                    IntPtr srcRow = IntPtr.Add(_pLightBits, (srcRect.Y + y) * _rawStride + srcRect.X * 4);
                    IntPtr dstRow = IntPtr.Add(bd.Scan0, y * bd.Stride);
                    NativeMethods.RtlMoveMemory(dstRow, srcRow, new UIntPtr((uint)copyBytes));
                }
            }
            finally
            {
                dst.UnlockBits(bd);
            }
        }

        private Bitmap RenderResultBitmap()
        {
            CommitTextBox();
            if (_selRect.Width < 1 || _selRect.Height < 1 || _pLightBits == IntPtr.Zero) return null;

            Bitmap core = new Bitmap(_selRect.Width, _selRect.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(core))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (Bitmap rawCrop = new Bitmap(_selRect.Width, _selRect.Height, PixelFormat.Format32bppRgb))
                {
                    CopyLightRectToBitmap(rawCrop, _selRect, PixelFormat.Format32bppRgb);
                    if (_cornerRadius > 0)
                    {
                        using (GraphicsPath cp = IconHelper.RoundedRect(
                            new RectangleF(0, 0, _selRect.Width, _selRect.Height), _cornerRadius * _s))
                        {
                            g.SetClip(cp);
                            g.DrawImageUnscaled(rawCrop, 0, 0);
                            for (int i = 0; i < _annotations.Count; i++)
                                _annotations[i].Render(g, -_selRect.X, -_selRect.Y, _mosaicBmp);
                        }
                    }
                    else
                    {
                        g.DrawImageUnscaled(rawCrop, 0, 0);
                        for (int i = 0; i < _annotations.Count; i++)
                            _annotations[i].Render(g, -_selRect.X, -_selRect.Y, _mosaicBmp);
                    }
                }
            }

            if (!_enableShadow) return core;

            // 叠加柔和透明阴影边距
            int pad = Sc(16);
            int offsetY = Sc(4);
            Bitmap withShadow = new Bitmap(core.Width + pad * 2, core.Height + pad * 2, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(withShadow))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float rad = _cornerRadius > 0 ? _cornerRadius * _s : 0f;
                for (int layer = 6; layer >= 1; layer--)
                {
                    float spread = layer * (pad * 0.14f);
                    RectangleF sr = new RectangleF(pad - spread, pad - spread + offsetY,
                        core.Width + spread * 2, core.Height + spread * 2);
                    int alpha = Math.Max(6, 28 - layer * 3);
                    using (GraphicsPath gp = IconHelper.RoundedRect(sr, rad + spread))
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                    {
                        g.FillPath(sb, gp);
                    }
                }
                g.DrawImageUnscaled(core, pad, pad);
            }
            core.Dispose();
            return withShadow;
        }

        private void FinishAndCopy()
        {
            Bitmap bmp = RenderResultBitmap();
            if (bmp == null) { Close(); return; }
            try
            {
                NativeMethods.CopyImageToClipboard(bmp);
                if (OnCopied != null) OnCopied(bmp);
            }
            finally { bmp.Dispose(); }
            Close();
        }

        private void PinSelection()
        {
            Bitmap bmp = RenderResultBitmap();
            if (bmp == null) { Close(); return; }
            int pad = _enableShadow ? Sc(16) : 0;
            Point screenLoc = new Point(_virtualBounds.X + _selRect.X - pad, _virtualBounds.Y + _selRect.Y - pad);
            Close();
            if (OnPinRequested != null) OnPinRequested(bmp, screenLoc);
            else bmp.Dispose();
        }

        private bool UpdateTopAndRecHover(Point pt)
        {
            string prevTop = _hoverTopId;
            if (!_topBarRect.IsEmpty && _topBarRect.Contains(pt))
            {
                if (_topGripRect.Contains(pt)) _hoverTopId = "grip";
                else if (_tabShotRect.Contains(pt)) _hoverTopId = "shot";
                else if (_tabRecRect.Contains(pt)) _hoverTopId = "rec";
                else if (_tabLongRect.Contains(pt)) _hoverTopId = "long";
                else _hoverTopId = "";
            }
            else
            {
                _hoverTopId = "";
            }

            string prevRec = _hoverRecId;
            if (!_recBarRect.IsEmpty && _recBarRect.Contains(pt))
            {
                if (_recMp4Rect.Contains(pt)) _hoverRecId = "mp4";
                else if (_recGifRect.Contains(pt)) _hoverRecId = "gif";
                else if (_recQualityRect.Contains(pt)) _hoverRecId = "quality";
                else if (_recSpeakerRect.Contains(pt)) _hoverRecId = "speaker";
                else if (_recMicRect.Contains(pt)) _hoverRecId = "mic";
                else if (_recStartRect.Contains(pt)) _hoverRecId = "start";
                else if (_recExitRect.Contains(pt)) _hoverRecId = "exit";
                else _hoverRecId = "";
            }
            else
            {
                _hoverRecId = "";
            }
            return (prevTop != _hoverTopId) || (prevRec != _hoverRecId);
        }

        private bool TryClickTopModeBar(Point pt)
        {
            if (_topBarRect.IsEmpty || !_topBarRect.Contains(pt)) return false;

            if (_topGripRect.Contains(pt))
            {
                _isMouseDown = true;
                _dragHandle = DragHandle.MoveTopBar;
                _dragStart = pt;
                _dragStartTopBarPos = _topBarRect.Location;
                Cursor = Cursors.Default;
                return true;
            }
            if (_tabShotRect.Contains(pt))
            {
                _captureTab = CaptureTabMode.Screenshot;
                LayoutToolbars();
                FlushDirty(new Rectangle[] { ExpandRect(_topBarRect, Sc(10)), ExpandRect(_recBarRect, Sc(10)), ExpandRect(_toolbarRect, Sc(10)), ExpandRect(_selRect, Sc(12)) });
                return true;
            }
            if (_tabRecRect.Contains(pt))
            {
                CommitTextBox();
                _activeTool = DrawTool.None;
                _selectedAnnIndex = -1;
                _captureTab = CaptureTabMode.Record;
                LayoutToolbars();
                FlushDirty(new Rectangle[] { ExpandRect(_topBarRect, Sc(10)), ExpandRect(_recBarRect, Sc(10)), ExpandRect(_toolbarRect, Sc(10)), ExpandRect(_selRect, Sc(12)) });
                return true;
            }
            if (_tabLongRect.Contains(pt))
            {
                CommitTextBox();
                _activeTool = DrawTool.None;
                _selectedAnnIndex = -1;
                if (_mode == InteractionMode.Selected && _selRect.Width >= 40 && _selRect.Height >= 60)
                {
                    StartLongCapture();
                    return true;
                }
                _captureTab = CaptureTabMode.LongCapture;
                LayoutToolbars();
                ShowToast(Lang.T("请框选或点击需要滚动截长图的区域", "Select a scrollable area for long capture"));
                FlushDirty(new Rectangle[] { ExpandRect(_topBarRect, Sc(10)), ExpandRect(_recBarRect, Sc(10)), ExpandRect(_toolbarRect, Sc(10)) });
                return true;
            }
            return true;
        }

        private bool TryClickRecordBar(Point pt)
        {
            if (_recBarRect.IsEmpty || !_recBarRect.Contains(pt)) return false;

            if (_recMp4Rect.Contains(pt))
            {
                _recordFormat = RecordFormat.Mp4;
                LayoutRecordBar();
                FlushDirty(new Rectangle[] { ExpandRect(_recBarRect, Sc(10)) });
                return true;
            }
            if (_recGifRect.Contains(pt))
            {
                _recordFormat = RecordFormat.Gif;
                LayoutRecordBar();
                FlushDirty(new Rectangle[] { ExpandRect(_recBarRect, Sc(10)) });
                return true;
            }
            if (_recQualityRect.Contains(pt))
            {
                ShowQualityMenu();
                return true;
            }
            if (_recSpeakerRect.Contains(pt))
            {
                if (_recordFormat == RecordFormat.Gif)
                {
                    ShowToast(Lang.T("仅 MP4 格式支持录制音频", "Audio is only supported in MP4 mode"));
                    return true;
                }
                _recordSystemAudio = !_recordSystemAudio;
                if (OnRecordAudioChanged != null) OnRecordAudioChanged(_recordSystemAudio, _recordMicAudio);
                ShowToast(_recordSystemAudio
                    ? Lang.T("已开启系统声音", "System audio enabled")
                    : Lang.T("已静音系统声音", "System audio muted"));
                FlushDirty(new Rectangle[] { ExpandRect(_recBarRect, Sc(10)) });
                return true;
            }
            if (_recMicRect.Contains(pt))
            {
                if (_recordFormat == RecordFormat.Gif)
                {
                    ShowToast(Lang.T("仅 MP4 格式支持录制音频", "Audio is only supported in MP4 mode"));
                    return true;
                }
                _recordMicAudio = !_recordMicAudio;
                if (OnRecordAudioChanged != null) OnRecordAudioChanged(_recordSystemAudio, _recordMicAudio);
                ShowToast(_recordMicAudio
                    ? Lang.T("已开启麦克风", "Microphone enabled")
                    : Lang.T("已静音麦克风", "Microphone muted"));
                FlushDirty(new Rectangle[] { ExpandRect(_recBarRect, Sc(10)) });
                return true;
            }
            if (_recStartRect.Contains(pt))
            {
                StartRecordingFromOverlay();
                return true;
            }
            if (_recExitRect.Contains(pt))
            {
                if (_qualityMenu != null && !_qualityMenu.IsDisposed) _qualityMenu.Close();
                Close();
                return true;
            }
            return true;
        }

        private sealed class DarkQualityPopup : Form
        {
            private readonly float _s;
            private readonly string[] _labels;
            private readonly int _selectedIndex;
            private readonly Font _font;
            private readonly Action<int> _onSelect;
            private readonly int _itemH;
            private readonly int _padY;
            private int _hoverIdx = -1;

            public DarkQualityPopup(Point anchorBottomLeft, Point anchorTopLeft, Rectangle monitorBounds, float s,
                string[] labels, int selectedIndex, Action<int> onSelect)
            {
                _s = s;
                _labels = labels;
                _selectedIndex = selectedIndex;
                _onSelect = onSelect;
                _font = new Font("Microsoft YaHei UI", 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
                _itemH = (int)Math.Round(30 * _s);
                _padY = (int)Math.Round(5 * _s);

                int maxW = (int)Math.Round(104 * _s);
                for (int i = 0; i < labels.Length; i++)
                {
                    Size sz = TextRenderer.MeasureText(labels[i], _font);
                    int iw = sz.Width + (int)Math.Round(42 * _s);
                    if (iw > maxW) maxW = iw;
                }
                int w = maxW;
                int h = _padY * 2 + _itemH * labels.Length;

                int x = anchorBottomLeft.X;
                int y = anchorBottomLeft.Y + (int)Math.Round(4 * _s);
                if (x + w > monitorBounds.Right - 8) x = monitorBounds.Right - w - 8;
                if (x < monitorBounds.Left + 8) x = monitorBounds.Left + 8;
                if (y + h > monitorBounds.Bottom - 8) y = anchorTopLeft.Y - h - (int)Math.Round(4 * _s);
                if (y < monitorBounds.Top + 8) y = monitorBounds.Top + 8;

                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(x, y, w, h);
                TopMost = true;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                KeyPreview = true;
                BackColor = Color.FromArgb(34, 35, 40);
                using (GraphicsPath gp = IconHelper.RoundedRect(new RectangleF(0, 0, w, h), 8 * _s))
                {
                    Region = new Region(gp);
                }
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

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int idx = (e.Y - _padY) / _itemH;
                if (idx < 0 || idx >= _labels.Length) idx = -1;
                if (idx != _hoverIdx)
                {
                    _hoverIdx = idx;
                    Invalidate();
                }
                Cursor = (idx >= 0) ? Cursors.Hand : Cursors.Default;
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) { Close(); return; }
                int idx = (e.Y - _padY) / _itemH;
                if (idx >= 0 && idx < _labels.Length)
                {
                    Close();
                    if (_onSelect != null) _onSelect(idx);
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Escape) Close();
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                if (!IsDisposed) Close();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(34, 35, 40)))
                {
                    g.FillRectangle(bg, 0, 0, Width, Height);
                }

                int padX = (int)Math.Round(6 * _s);
                for (int i = 0; i < _labels.Length; i++)
                {
                    Rectangle r = new Rectangle(padX, _padY + i * _itemH, Width - padX * 2, _itemH);
                    if (i == _hoverIdx)
                    {
                        using (GraphicsPath hp = IconHelper.RoundedRect(r, 5 * _s))
                        using (SolidBrush hb = new SolidBrush(Color.FromArgb(52, 54, 62)))
                        {
                            g.FillPath(hb, hp);
                        }
                    }

                    bool sel = (i == _selectedIndex);
                    if (sel)
                    {
                        using (Pen cp = new Pen(Color.FromArgb(0, 153, 255), Math.Max(1.8f, 1.8f * _s)))
                        {
                            cp.StartCap = LineCap.Round;
                            cp.EndCap = LineCap.Round;
                            cp.LineJoin = LineJoin.Round;
                            float cx = r.X + 10 * _s;
                            float cy = r.Y + r.Height / 2f;
                            g.DrawLines(cp, new PointF[]
                            {
                                new PointF(cx - 4 * _s, cy + 0.5f * _s),
                                new PointF(cx - 1 * _s, cy + 3.5f * _s),
                                new PointF(cx + 4.5f * _s, cy - 3.5f * _s)
                            });
                        }
                    }

                    using (SolidBrush tb = new SolidBrush(sel ? Color.White : Color.FromArgb(220, 224, 232)))
                    {
                        SizeF sz = g.MeasureString(_labels[i], _font);
                        g.DrawString(_labels[i], _font, tb, r.X + 22 * _s, r.Y + (r.Height - sz.Height) / 2f + 0.5f);
                    }
                }

                using (Pen bd = new Pen(Color.FromArgb(58, 255, 255, 255), 1f))
                using (GraphicsPath bp = IconHelper.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 8 * _s))
                {
                    g.DrawPath(bd, bp);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _font != null) _font.Dispose();
                base.Dispose(disposing);
            }
        }

        private void ShowQualityMenu()
        {
            if (_qualityMenu != null) { if (!_qualityMenu.IsDisposed) _qualityMenu.Close(); _qualityMenu.Dispose(); _qualityMenu = null; }
            RecordQuality[] qs = new RecordQuality[] { RecordQuality.SD, RecordQuality.HD, RecordQuality.Ultra };
            string[] labels = new string[qs.Length];
            int selIdx = 0;
            for (int i = 0; i < qs.Length; i++)
            {
                RecordQuality q = qs[i];
                if (_recordQuality == q) selIdx = i;
                string extra = (q == RecordQuality.SD ? " (24fps)" : (q == RecordQuality.HD ? " (30fps)" : " (60fps)"));
                labels[i] = GetRecordQualityLabel(q) + extra;
            }
            Rectangle mon = Screen.FromRectangle(new Rectangle(
                _virtualBounds.X + _recQualityRect.X, _virtualBounds.Y + _recQualityRect.Y,
                Math.Max(1, _recQualityRect.Width), Math.Max(1, _recQualityRect.Height))).Bounds;
            Point botLeft = new Point(_virtualBounds.X + _recQualityRect.Left, _virtualBounds.Y + _recQualityRect.Bottom);
            Point topLeft = new Point(_virtualBounds.X + _recQualityRect.Left, _virtualBounds.Y + _recQualityRect.Top);
            _qualityMenu = new DarkQualityPopup(botLeft, topLeft, mon, _s, labels, selIdx, delegate(int idx)
            {
                _recordQuality = qs[idx];
                LayoutRecordBar();
                FlushDirty(new Rectangle[] { ExpandRect(_recBarRect, Sc(10)) });
            });
            _qualityMenu.Show(this);
        }

        private void StartRecordingFromOverlay()
        {
            CommitTextBox();
            if (_selRect.Width < 32 || _selRect.Height < 32)
            {
                ShowToast(Lang.T("录制区域太小，请框选更大范围", "Recording area too small"));
                return;
            }
            Rectangle screenRect = new Rectangle(
                _virtualBounds.X + _selRect.X,
                _virtualBounds.Y + _selRect.Y,
                _selRect.Width,
                _selRect.Height);
            RecordFormat fmt = _recordFormat;
            RecordQuality qual = _recordQuality;
            Close();
            if (OnRecordRequested != null) OnRecordRequested(screenRect, fmt, qual);
        }

        private void DrawTopModeBar(Graphics g)
        {
            Rectangle mon = GetMonitorLocalRect(_topBarRect);
            bool dockedTop = (!_topBarDragged || _topBarRect.Top <= mon.Top + 1);
            GraphicsPath gp = null;
            try
            {
                if (dockedTop)
                {
                    // 贴顶样式：上边平直紧贴屏幕顶边，下边圆角
                    float r = Sc(10);
                    float d = r * 2f;
                    gp = new GraphicsPath();
                    gp.AddLine(_topBarRect.Left, _topBarRect.Top, _topBarRect.Right, _topBarRect.Top);
                    gp.AddLine(_topBarRect.Right, _topBarRect.Top, _topBarRect.Right, _topBarRect.Bottom - r);
                    gp.AddArc(_topBarRect.Right - d, _topBarRect.Bottom - d, d, d, 0, 90);
                    gp.AddLine(_topBarRect.Right - r, _topBarRect.Bottom, _topBarRect.Left + r, _topBarRect.Bottom);
                    gp.AddArc(_topBarRect.Left, _topBarRect.Bottom - d, d, d, 90, 90);
                    gp.CloseFigure();
                }
                else
                {
                    gp = IconHelper.RoundedRect(_topBarRect, Sc(10));
                }
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(242, 26, 27, 30)))
                {
                    g.FillPath(bg, gp);
                    g.DrawPath(_penPanelBorder, gp);
                }
            }
            finally
            {
                if (gp != null) gp.Dispose();
            }

            // 左侧可拖动 6 点抓手 ⋮⋮
            float gx1 = _topGripRect.X + Sc(5);
            float gx2 = _topGripRect.X + Sc(10);
            float gy = _topGripRect.Y + (_topGripRect.Height - Sc(13)) / 2f;
            float dotD = Math.Max(2.2f, 2.2f * _s);
            using (SolidBrush gb = new SolidBrush(_hoverTopId == "grip" ? Color.White : Color.FromArgb(140, 144, 152)))
            {
                for (int r = 0; r < 3; r++)
                {
                    float dy = gy + r * Sc(5.5f);
                    g.FillEllipse(gb, gx1, dy, dotD, dotD);
                    g.FillEllipse(gb, gx2, dy, dotD, dotD);
                }
            }

            DrawTopTab(g, _tabShotRect, Lang.T("截图", "Shot"), _captureTab == CaptureTabMode.Screenshot, _hoverTopId == "shot");
            DrawTopTab(g, _tabRecRect, Lang.T("录屏", "Record"), _captureTab == CaptureTabMode.Record, _hoverTopId == "rec");
            DrawTopTab(g, _tabLongRect, Lang.T("长截图", "Long"), _captureTab == CaptureTabMode.LongCapture, _hoverTopId == "long");
        }

        private void DrawTopTab(Graphics g, Rectangle r, string text, bool active, bool hover)
        {
            if (active || hover)
            {
                Color bg = active ? Color.FromArgb(58, 60, 66) : HoverBtnBgColor;
                using (GraphicsPath tp = IconHelper.RoundedRect(r, Sc(7)))
                using (SolidBrush tb = new SolidBrush(bg))
                {
                    g.FillPath(tb, tp);
                }
            }
            using (Font f = new Font("Microsoft YaHei UI", 11.5f * _s, active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            {
                SizeF sz = g.MeasureString(text, f);
                g.DrawString(text, f, active ? _brushWhite : _brushText,
                    r.X + (r.Width - sz.Width) / 2f,
                    r.Y + (r.Height - sz.Height) / 2f + 0.5f);
            }
        }

        private void DrawRecordBar(Graphics g)
        {
            using (GraphicsPath gp = IconHelper.RoundedRect(_recBarRect, Sc(10)))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(245, 30, 31, 35)))
            {
                g.FillPath(bg, gp);
                g.DrawPath(_penPanelBorder, gp);
            }

            string fmtLabel = Lang.T("选择格式", "Format");
            SizeF flsz = g.MeasureString(fmtLabel, _fontBadge);
            g.DrawString(fmtLabel, _fontBadge, _brushText,
                _recBarRect.X + Sc(12),
                _recBarRect.Y + (_recBarRect.Height - flsz.Height) / 2f + 0.5f);

            DrawRecordRadio(g, _recMp4Rect, "MP4", _recordFormat == RecordFormat.Mp4, _hoverRecId == "mp4");
            DrawRecordRadio(g, _recGifRect, "GIF", _recordFormat == RecordFormat.Gif, _hoverRecId == "gif");

            // 分隔线
            int sepX = _recGifRect.Right + Sc(7);
            g.FillRectangle(_brushSep, sepX, _recBarRect.Y + Sc(12), Math.Max(1, Sc(1)), _recBarRect.Height - Sc(24));

            // 清晰度下拉按钮
            if (_hoverRecId == "quality")
            {
                using (GraphicsPath qp = IconHelper.RoundedRect(_recQualityRect, Sc(6)))
                {
                    g.FillPath(_brushHoverBg, qp);
                }
            }
            string qTxt = GetRecordQualityLabel(_recordQuality);
            SizeF qsz = g.MeasureString(qTxt, _fontBadge);
            g.DrawString(qTxt, _fontBadge, _brushText, _recQualityRect.X + Sc(6), _recQualityRect.Y + (_recQualityRect.Height - qsz.Height) / 2f + 0.5f);
            DrawChevronDown(g, _recQualityRect.Right - Sc(10), _recQualityRect.Y + _recQualityRect.Height / 2f);

            // 扬声器 & 麦克风真实开关（仅 MP4 录制音轨）
            bool spkOn = (_recordFormat == RecordFormat.Mp4) && _recordSystemAudio;
            bool micOn = (_recordFormat == RecordFormat.Mp4) && _recordMicAudio;
            DrawAudioDropdownIcon(g, _recSpeakerRect, true, spkOn, _hoverRecId == "speaker");
            DrawAudioDropdownIcon(g, _recMicRect, false, micOn, _hoverRecId == "mic");

            // 开始录制蓝底胶囊
            Color startBg = (_hoverRecId == "start") ? Color.FromArgb(24, 138, 255) : Color.FromArgb(0, 120, 255);
            using (GraphicsPath sp = IconHelper.RoundedRect(_recStartRect, Sc(14)))
            using (SolidBrush sb = new SolidBrush(startBg))
            {
                g.FillPath(sb, sp);
            }
            string startTxt = Lang.T("开始录制", "Record");
            SizeF ssz = g.MeasureString(startTxt, _fontBadge);
            g.DrawString(startTxt, _fontBadge, _brushWhite,
                _recStartRect.X + (_recStartRect.Width - ssz.Width) / 2f,
                _recStartRect.Y + (_recStartRect.Height - ssz.Height) / 2f + 0.5f);

            // 退出录制描边胶囊
            using (GraphicsPath ep = IconHelper.RoundedRect(_recExitRect, Sc(14)))
            using (SolidBrush eb = new SolidBrush(_hoverRecId == "exit" ? Color.FromArgb(52, 54, 60) : Color.FromArgb(34, 35, 40)))
            using (Pen epen = new Pen(Color.FromArgb(95, 255, 255, 255), 1f))
            {
                g.FillPath(eb, ep);
                g.DrawPath(epen, ep);
            }
            string exitTxt = Lang.T("退出录制", "Exit");
            SizeF esz = g.MeasureString(exitTxt, _fontBadge);
            g.DrawString(exitTxt, _fontBadge, _brushText,
                _recExitRect.X + (_recExitRect.Width - esz.Width) / 2f,
                _recExitRect.Y + (_recExitRect.Height - esz.Height) / 2f + 0.5f);
        }

        private void DrawRecordRadio(Graphics g, Rectangle r, string label, bool selected, bool hover)
        {
            float d = Sc(15);
            float rx = r.X + Sc(2);
            float ry = r.Y + (r.Height - d) / 2f;
            if (selected)
            {
                using (SolidBrush outer = new SolidBrush(Color.FromArgb(0, 120, 255)))
                {
                    g.FillEllipse(outer, rx, ry, d, d);
                }
                float inner = d * 0.44f;
                g.FillEllipse(_brushWhite, rx + (d - inner) / 2f, ry + (d - inner) / 2f, inner, inner);
            }
            else
            {
                using (SolidBrush fill = new SolidBrush(hover ? Color.White : Color.FromArgb(232, 234, 238)))
                {
                    g.FillEllipse(fill, rx, ry, d, d);
                }
            }
            SizeF sz = g.MeasureString(label, _fontBadge);
            g.DrawString(label, _fontBadge, _brushText, rx + d + Sc(5), r.Y + (r.Height - sz.Height) / 2f + 0.5f);
        }

        private void DrawChevronDown(Graphics g, float cx, float cy)
        {
            float u = Sc(3.5f);
            using (Pen p = new Pen(Color.FromArgb(180, 184, 192), Math.Max(1.3f, 1.3f * _s)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[]
                {
                    new PointF(cx - u, cy - u * 0.45f),
                    new PointF(cx, cy + u * 0.55f),
                    new PointF(cx + u, cy - u * 0.45f)
                });
            }
        }

        private void DrawAudioDropdownIcon(Graphics g, Rectangle r, bool isSpeaker, bool enabled, bool hover)
        {
            if (hover)
            {
                using (GraphicsPath hp = IconHelper.RoundedRect(r, Sc(6)))
                {
                    g.FillPath(_brushHoverBg, hp);
                }
            }
            float cx = r.X + Sc(12);
            float cy = r.Y + r.Height / 2f;
            Color ic = enabled ? Color.FromArgb(242, 245, 250) : Color.FromArgb(132, 138, 148);
            using (Pen p = new Pen(ic, Math.Max(1.4f, 1.4f * _s)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                if (isSpeaker)
                {
                    g.DrawPolygon(p, new PointF[]
                    {
                        new PointF(cx - Sc(5), cy - Sc(2.5f)),
                        new PointF(cx - Sc(2.5f), cy - Sc(2.5f)),
                        new PointF(cx + Sc(1.5f), cy - Sc(5.5f)),
                        new PointF(cx + Sc(1.5f), cy + Sc(5.5f)),
                        new PointF(cx - Sc(2.5f), cy + Sc(2.5f)),
                        new PointF(cx - Sc(5), cy + Sc(2.5f))
                    });
                    if (enabled)
                    {
                        g.DrawArc(p, cx + Sc(1.5f), cy - Sc(3.5f), Sc(4.5f), Sc(7f), -60, 120);
                    }
                }
                else
                {
                    g.DrawRectangle(p, cx - Sc(2.5f), cy - Sc(5.5f), Sc(5), Sc(7));
                    g.DrawArc(p, cx - Sc(4.8f), cy - Sc(2.5f), Sc(9.6f), Sc(7), 0, 180);
                    g.DrawLine(p, cx, cy + Sc(4.5f), cx, cy + Sc(6.5f));
                }
                if (!enabled)
                {
                    using (Pen mp = new Pen(Color.FromArgb(236, 82, 88), Math.Max(1.5f, 1.5f * _s)))
                    {
                        mp.StartCap = LineCap.Round; mp.EndCap = LineCap.Round;
                        g.DrawLine(mp, cx - Sc(5.5f), cy - Sc(5.5f), cx + Sc(5.5f), cy + Sc(5.5f));
                    }
                }
            }
            DrawChevronDown(g, r.Right - Sc(8), cy);
        }

        private void StartLongCapture()
        {
            CommitTextBox();
            if (_selRect.Width < 40 || _selRect.Height < 60)
            {
                ShowToast(Lang.T("选区太小，请框选更大区域再使用长截图", "Selection too small for long capture"));
                return;
            }
            Rectangle screenRect = new Rectangle(
                _virtualBounds.X + _selRect.X,
                _virtualBounds.Y + _selRect.Y,
                _selRect.Width,
                _selRect.Height);
            // 抓取纯原图作为长截图首帧（不含标注和遮罩）
            Bitmap firstFrame = new Bitmap(_selRect.Width, _selRect.Height, PixelFormat.Format32bppRgb);
            CopyLightRectToBitmap(firstFrame, _selRect, PixelFormat.Format32bppRgb);
            Close();
            if (OnLongCaptureRequested != null) OnLongCaptureRequested(screenRect, firstFrame);
            else firstFrame.Dispose();
        }

        private void SaveToFile()
        {
            Bitmap bmp = RenderResultBitmap();
            if (bmp == null) return;

            bool prevTop = TopMost;
            TopMost = false;
            try
            {
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = Lang.T("保存截图", "Save Screenshot");
                    sfd.Filter = Lang.T("PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg|位图 (*.bmp)|*.bmp",
                                        "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|Bitmap (*.bmp)|*.bmp");
                    sfd.FileName = Lang.T("截图_", "Screenshot_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                    sfd.DefaultExt = "png";
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        ImageFormat fmt = ImageFormat.Png;
                        string ext = System.IO.Path.GetExtension(sfd.FileName).ToLowerInvariant();
                        if (ext == ".jpg" || ext == ".jpeg") fmt = ImageFormat.Jpeg;
                        else if (ext == ".bmp") fmt = ImageFormat.Bmp;
                        try
                        {
                            bmp.Save(sfd.FileName, fmt);
                            bmp.Dispose();
                            Close();
                            return;
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(Lang.T("保存截图失败：\r\n", "Failed to save screenshot:\r\n") + ex.Message,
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
            bmp.Dispose();
        }

        private void ResizeSelection(DragHandle handle, Point pt)
        {
            int left = _dragStartRect.Left;
            int top = _dragStartRect.Top;
            int right = _dragStartRect.Right;
            int bottom = _dragStartRect.Bottom;

            if (handle == DragHandle.TopLeft || handle == DragHandle.MiddleLeft || handle == DragHandle.BottomLeft) left = pt.X;
            if (handle == DragHandle.TopRight || handle == DragHandle.MiddleRight || handle == DragHandle.BottomRight) right = pt.X;
            if (handle == DragHandle.TopLeft || handle == DragHandle.TopCenter || handle == DragHandle.TopRight) top = pt.Y;
            if (handle == DragHandle.BottomLeft || handle == DragHandle.BottomCenter || handle == DragHandle.BottomRight) bottom = pt.Y;

            Rectangle r = Rectangle.FromLTRB(Math.Min(left, right), Math.Min(top, bottom),
                Math.Max(left, right), Math.Max(top, bottom));
            ClampRectToVirtual(ref r);
            if (r.Width < 4) r.Width = 4;
            if (r.Height < 4) r.Height = 4;
            _selRect = r;
        }

        private static Rectangle NormalizeRect(Point a, Point b)
        {
            return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        private void ClampRectToVirtual(ref Rectangle r)
        {
            if (r.Left < 0) { r.Width += r.Left; r.X = 0; }
            if (r.Top < 0) { r.Height += r.Top; r.Y = 0; }
            if (r.Right > _vw) r.Width = _vw - r.X;
            if (r.Bottom > _vh) r.Height = _vh - r.Y;
            if (r.Width < 0) r.Width = 0;
            if (r.Height < 0) r.Height = 0;
        }

        private static Point ClampPointToRect(Point p, Rectangle r)
        {
            return new Point(
                Math.Max(r.Left, Math.Min(r.Right - 1, p.X)),
                Math.Max(r.Top, Math.Min(r.Bottom - 1, p.Y)));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_toastTimer != null) _toastTimer.Dispose();
                if (_qualityMenu != null) { _qualityMenu.Dispose(); _qualityMenu = null; }
                if (_flushCoalesceTimer != null) { _flushCoalesceTimer.Stop(); _flushCoalesceTimer.Dispose(); _flushCoalesceTimer = null; }
                if (_gBack != null) { _gBack.Dispose(); _gBack = null; }
                DisposeCachedFonts();

                if (_brushWhite != null) _brushWhite.Dispose();
                if (_brushText != null) _brushText.Dispose();
                if (_brushDimText != null) _brushDimText.Dispose();
                if (_brushPanelBg != null) _brushPanelBg.Dispose();
                if (_brushShadow != null) _brushShadow.Dispose();
                if (_brushHoverBg != null) _brushHoverBg.Dispose();
                if (_brushActiveBg != null) _brushActiveBg.Dispose();
                if (_brushSep != null) _brushSep.Dispose();
                if (_brushMagBg != null) _brushMagBg.Dispose();
                if (_brushTrackBg != null) _brushTrackBg.Dispose();
                if (_brushHandleFill != null) _brushHandleFill.Dispose();
                if (_penHandleStroke != null) _penHandleStroke.Dispose();
                if (_brushTipBg != null) _brushTipBg.Dispose();

                if (_mosaicBmp != null) { _mosaicBmp.Dispose(); _mosaicBmp = null; }
                _annotations.Clear();
                _undoHistory.Clear();
                _redoHistory.Clear();
                _windowRects.Clear();
                foreach (Font cf in _fontCache.Values) { if (cf != null) cf.Dispose(); }
                _fontCache.Clear();
            }

            _pLightBits = IntPtr.Zero;
            ReleaseBakedLayer();
            ReleaseEditBgCache();
            if (_hdcBack != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_hdcBack, _oldBack);
                NativeMethods.DeleteObject(_hbmBack);
                NativeMethods.DeleteDC(_hdcBack);
                _hdcBack = IntPtr.Zero;
            }
            if (_hdcDark != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_hdcDark, _oldDark);
                NativeMethods.DeleteObject(_hbmDark);
                NativeMethods.DeleteDC(_hdcDark);
                _hdcDark = IntPtr.Zero;
            }
            if (_hdcLight != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_hdcLight, _oldLight);
                NativeMethods.DeleteObject(_hbmLight);
                NativeMethods.DeleteDC(_hdcLight);
                _hdcLight = IntPtr.Zero;
            }

            base.Dispose(disposing);
        }
    }
}
