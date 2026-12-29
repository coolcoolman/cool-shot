using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace SnapShot
{
    internal class PinForm : Form
    {
        private enum EditDragMode
        {
            None = 0,
            MoveWindow,
            DrawNew,
            MoveAnnotation,
            ResizeAnnotation,
            MoveEditingText
        }

        private Bitmap _image;
        private readonly Size _originalSize;
        private readonly float _s;
        private float _scale = 1.0f;

        private Point _dragStartMouse;
        private Point _dragStartWin;
        private bool _hovering = false;
        private string _hoverCornerBtn = ""; // "edit" | "close" | ""
        private bool _closing = false;

        private string _badgeText = "";
        private Timer _badgeTimer;
        private Timer _hoverTimer;
        private Font _badgeFont;
        private Graphics _measureG;
        private PinContextMenuForm _darkMenu;
        private bool _alwaysTop = true;

        // 编辑模式状态（完全复用截图工具栏的配色、图标、透明文本框、控制柄、撤销/重做）
        private bool _isEditing = false;
        private DrawTool _activeTool = DrawTool.None;
        private readonly List<AnnotationItem> _annotations = new List<AnnotationItem>();
        private readonly List<List<AnnotationItem>> _undoHistory = new List<List<AnnotationItem>>();
        private readonly List<List<AnnotationItem>> _redoHistory = new List<List<AnnotationItem>>();
        private const int MaxHistory = 50;

        private AnnotationItem _currentItem = null;
        private EditDragMode _editDrag = EditDragMode.None;
        private int _selectedAnnIndex = -1;
        private int _annHandleIdx = -1;
        private AnnotationItem _dragStartAnn = null;
        private RectangleF _dragStartAnnBounds;
        private PointF _dragStartImgPt;
        private bool _annModifiedDuringDrag = false;
        private int _hoverAnnIndex = -1;

        private Color _drawColor = CaptureOverlayForm.Palette[0];
        private float _strokeWidth = 3f;
        private float _fontSizeVal = 20f;
        private float _mosaicSizeVal = 12f;

        private Bitmap _mosaicCache = null;
        private int _mosaicCacheBlock = -1;

        // 复用截图模式的零闪烁真透明文本框
        private CaptureOverlayForm.TransparentTextBox _textBox = null;
        private bool _isEditingText = false;
        private int _editingTextIndex = -1;
        private PointF _editingTextImgPos;
        private Rectangle _editingTextFrame = Rectangle.Empty;
        private Point _dragStartTextFrameLoc;
        private PointF _dragStartTextImgPos;

        // 零闪烁真透明文本框干净底图与 PatternBrush（与 CaptureOverlayForm 完全一致）
        private IntPtr _editBgHdc = IntPtr.Zero;
        private IntPtr _editBgHbm = IntPtr.Zero;
        private IntPtr _editBgOld = IntPtr.Zero;
        private IntPtr _editBgBrush = IntPtr.Zero;

        private PinToolbarForm _toolbar = null;
        private PinPropBarForm _propBar = null;

        private RectangleF _btnEditRect = RectangleF.Empty;
        private RectangleF _btnCloseRect = RectangleF.Empty;

        // 4× 超采样高清缓存：左上角比例胶囊（右上角按钮统一走 IconHelper 全局缓存）
        private string _badgeCacheText = null;
        private Bitmap _badgeCacheBmp = null;

        public PinForm(Bitmap image, Point screenLocation)
        {
            if (image == null || image.Width < 1 || image.Height < 1)
                throw new ArgumentException("钉在桌面图像无效");

            if (image.PixelFormat != PixelFormat.Format32bppArgb && image.PixelFormat != PixelFormat.Format24bppRgb)
            {
                Bitmap conv = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(conv))
                {
                    g.DrawImageUnscaled(image, 0, 0);
                }
                image.Dispose();
                _image = conv;
            }
            else
            {
                _image = image;
            }

            _originalSize = _image.Size;
            _s = NativeMethods.GetSystemDpiScale();
            if (_s < 1.0f) _s = 1.0f;
            _badgeFont = new Font("Microsoft YaHei UI", 12f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _measureG = Graphics.FromHwnd(IntPtr.Zero);

            SuspendLayout();
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = screenLocation;
            Size = _image.Size;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Cursor = Cursors.Default;
            BackColor = Color.White;
            Text = Lang.T("截图工具 - 钉在桌面", "Cool Shot - Pin to desktop");
            ResumeLayout(false);

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            _badgeTimer = new Timer();
            _badgeTimer.Interval = 1100;
            _badgeTimer.Tick += delegate
            {
                _badgeTimer.Stop();
                _badgeText = "";
                Invalidate();
            };

            _hoverTimer = new Timer();
            _hoverTimer.Interval = 120;
            _hoverTimer.Tick += delegate
            {
                if (_closing || IsDisposed) return;
                bool inside = Bounds.Contains(Cursor.Position);
                if (!inside && (_hovering || !string.IsNullOrEmpty(_hoverCornerBtn)))
                {
                    _hovering = false;
                    _hoverCornerBtn = "";
                    _hoverTimer.Stop();
                    Invalidate();
                }
            };

            UpdateCornerButtons();
        }

        private int Sc(float v) { return (int)Math.Round(v * _s); }
        private float ImgScaleX { get { return Width / (float)Math.Max(1, _originalSize.Width); } }
        private float ImgScaleY { get { return Height / (float)Math.Max(1, _originalSize.Height); } }

        private float GetTextBorderWidth()
        {
            // 与截图模式 CaptureOverlayForm 保持完全一致
            return Math.Max(2f, 2f * _s);
        }

        private float GetTextPixelSize(float logicalFontSize)
        {
            return (float)Math.Round(Math.Max(10f, logicalFontSize * _s));
        }

        private float GetTextEditDisplayPx()
        {
            return (float)Math.Round(Math.Max(10f, _fontSizeVal * _s * ImgScaleY));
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
            if ((m.Msg == NativeMethods.WM_CTLCOLOREDIT || m.Msg == NativeMethods.WM_CTLCOLORSTATIC) &&
                _textBox != null && _textBox.IsHandleCreated && m.LParam == _textBox.Handle)
            {
                NativeMethods.SetBkMode(m.WParam, NativeMethods.TRANSPARENT_BK);
                NativeMethods.SetTextColor(m.WParam, ColorTranslator.ToWin32(_textBox.ForeColor));
                if (_editBgBrush != IntPtr.Zero)
                {
                    NativeMethods.SetBrushOrgEx(m.WParam, -_textBox.Left, -_textBox.Top, IntPtr.Zero);
                    m.Result = _editBgBrush;
                    return;
                }
                m.Result = NativeMethods.GetStockObject(NativeMethods.NULL_BRUSH);
                return;
            }
            base.WndProc(ref m);
        }

        private void CloseDarkMenu()
        {
            if (_darkMenu != null)
            {
                PinContextMenuForm m = _darkMenu;
                _darkMenu = null;
                if (!m.IsDisposed) m.CloseAll();
                m.Dispose();
            }
        }

        private void ShowDarkContextMenu(Point screenPt)
        {
            if (_closing || IsDisposed) return;
            CloseDarkMenu();

            List<PinMenuItemDef> items = new List<PinMenuItemDef>();
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("编辑标注", "Edit Annotations"),
                IconId = "brush",
                Enabled = !_isEditing,
                OnClick = delegate { if (!_isEditing) EnterEditMode(); }
            });
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("复制图片", "Copy Image"),
                Shortcut = "Ctrl+C",
                IconId = "copy",
                OnClick = CopyPin
            });
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("另存为...", "Save As..."),
                Shortcut = "Ctrl+S",
                IconId = "save",
                OnClick = SavePin
            });
            items.Add(new PinMenuItemDef { IsSeparator = true });
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("还原原始大小", "Reset Size"),
                Shortcut = "100%",
                IconId = "undo",
                OnClick = delegate { ApplyScale(1.0f); }
            });

            List<PinMenuItemDef> opSub = new List<PinMenuItemDef>();
            int curOp = (int)Math.Round(Opacity * 100);
            int[] levels = new int[] { 100, 85, 70, 50, 30 };
            for (int i = 0; i < levels.Length; i++)
            {
                int lv = levels[i];
                opSub.Add(new PinMenuItemDef
                {
                    Text = lv.ToString() + "%",
                    Checked = (Math.Abs(curOp - lv) <= 4),
                    OnClick = delegate
                    {
                        Opacity = lv / 100.0;
                        ShowBadge(Lang.T("透明度 ", "Opacity ") + lv.ToString() + "%");
                    }
                });
            }
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("不透明度", "Opacity"),
                SubItems = opSub
            });
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("始终置顶", "Always on Top"),
                Checked = _alwaysTop,
                OnClick = delegate
                {
                    _alwaysTop = !_alwaysTop;
                    TopMost = _alwaysTop;
                    if (_toolbar != null && !_toolbar.IsDisposed) _toolbar.TopMost = TopMost;
                    if (_propBar != null && !_propBar.IsDisposed) _propBar.TopMost = TopMost;
                }
            });
            items.Add(new PinMenuItemDef { IsSeparator = true });
            items.Add(new PinMenuItemDef
            {
                Text = Lang.T("关闭", "Close"),
                Shortcut = "Esc",
                IconId = "cancel",
                IsDanger = true,
                OnClick = delegate { Close(); }
            });

            _darkMenu = new PinContextMenuForm(items, _s, TopMost, delegate
            {
                if (_darkMenu != null && _darkMenu.IsDisposed) _darkMenu = null;
            });
            _darkMenu.ShowAt(screenPt);
        }

        private void UpdateCornerButtons()
        {
            int d = (int)Math.Round(28f * _s);
            int gap = (int)Math.Round(8f * _s);
            int margin = (int)Math.Round(8f * _s);
            if (Width < d * 2 + gap + margin * 2 || Height < d + margin * 2)
            {
                d = Math.Max(18, Math.Min(d, Math.Min((Width - gap - 8) / 2, Height - 8)));
                gap = Math.Max(3, Math.Min(gap, (int)Math.Round(4f * _s)));
                margin = Math.Max(3, Math.Min(margin, (int)Math.Round(4f * _s)));
            }
            int y = margin;
            int cx = Width - margin - d;
            _btnCloseRect = new RectangleF(cx, y, d, d);
            _btnEditRect = new RectangleF(cx - gap - d, y, d, d);
        }

        private void ShowBadge(string text)
        {
            _badgeText = text;
            if (_badgeTimer != null) { _badgeTimer.Stop(); _badgeTimer.Start(); }
            Invalidate();
        }

        private void ApplyScale(float newScale)
        {
            if (_isEditingText) CommitTextInput();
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

            // 以左上角为起点缩放，绝对不影响左上角坐标 (Left, Top)
            int anchorX = Left;
            int anchorY = Top;
            _scale = newScale;
            _badgeText = ((int)Math.Round(_scale * 100)).ToString() + "%";
            if (_badgeTimer != null) { _badgeTimer.Stop(); _badgeTimer.Start(); }
            SetBounds(anchorX, anchorY, nw, nh);
            UpdateCornerButtons();
            RepositionEditBars();
            Invalidate();
        }

        private void RepositionEditBars()
        {
            if (_toolbar == null || _toolbar.IsDisposed) return;
            bool showProp = (_propBar != null && !_propBar.IsDisposed && _propBar.Visible);
            _toolbar.Reposition(Bounds, showProp ? _propBar.Height : 0, _propBar);
        }

        // === 撤销 / 重做（50 步快照栈，与截图完全一致）===
        private List<AnnotationItem> SnapshotAnnotations()
        {
            List<AnnotationItem> snap = new List<AnnotationItem>(_annotations.Count);
            for (int i = 0; i < _annotations.Count; i++) snap.Add(_annotations[i].Clone());
            return snap;
        }

        private void PushUndoSnapshot()
        {
            _undoHistory.Add(SnapshotAnnotations());
            if (_undoHistory.Count > MaxHistory) _undoHistory.RemoveAt(0);
            _redoHistory.Clear();
            SyncHistoryButtons();
        }

        private void SyncHistoryButtons()
        {
            if (_toolbar != null && !_toolbar.IsDisposed)
            {
                _toolbar.SetHistoryState(_undoHistory.Count > 0, _redoHistory.Count > 0);
            }
        }

        private void Undo()
        {
            if (!_isEditing) return;
            if (_isEditingText) CancelTextInput();
            if (_undoHistory.Count == 0) return;
            _redoHistory.Add(SnapshotAnnotations());
            List<AnnotationItem> prev = _undoHistory[_undoHistory.Count - 1];
            _undoHistory.RemoveAt(_undoHistory.Count - 1);
            _annotations.Clear();
            _annotations.AddRange(prev);
            _selectedAnnIndex = -1;
            _hoverAnnIndex = -1;
            SyncHistoryButtons();
            SyncPropBar();
            Invalidate();
        }

        private void Redo()
        {
            if (!_isEditing) return;
            if (_isEditingText) CancelTextInput();
            if (_redoHistory.Count == 0) return;
            _undoHistory.Add(SnapshotAnnotations());
            List<AnnotationItem> next = _redoHistory[_redoHistory.Count - 1];
            _redoHistory.RemoveAt(_redoHistory.Count - 1);
            _annotations.Clear();
            _annotations.AddRange(next);
            _selectedAnnIndex = -1;
            _hoverAnnIndex = -1;
            SyncHistoryButtons();
            SyncPropBar();
            Invalidate();
        }

        private void DeleteSelectedAnnotation()
        {
            if (!_isEditing || _isEditingText) return;
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return;
            PushUndoSnapshot();
            _annotations.RemoveAt(_selectedAnnIndex);
            _selectedAnnIndex = -1;
            _hoverAnnIndex = -1;
            SyncPropBar();
            Invalidate();
        }

        // === 马赛克缓存 ===
        private void EnsureMosaicCache(int blockSize)
        {
            if (blockSize < 4) blockSize = 4;
            if (_mosaicCache != null && _mosaicCacheBlock == blockSize) return;
            ClearMosaicCache();
            if (_image != null)
            {
                try
                {
                    _mosaicCache = AnnotationItem.BuildMosaicBitmap(_image, blockSize);
                    _mosaicCacheBlock = blockSize;
                }
                catch
                {
                }
            }
        }

        private void ClearMosaicCache()
        {
            if (_mosaicCache != null)
            {
                _mosaicCache.Dispose();
                _mosaicCache = null;
            }
            _mosaicCacheBlock = -1;
        }

        // === 进入 / 确认 / 取消编辑模式 ===
        private void EnterEditMode()
        {
            if (_isEditing || _closing || IsDisposed) return;
            _isEditing = true;
            _activeTool = DrawTool.None; // 不默认选中矩形，交由用户手动选择
            _annotations.Clear();
            _undoHistory.Clear();
            _redoHistory.Clear();
            _selectedAnnIndex = -1;
            _hoverAnnIndex = -1;
            _currentItem = null;
            _editDrag = EditDragMode.None;
            _hoverCornerBtn = _btnCloseRect.Contains(PointToClient(Cursor.Position)) ? "close" : "";
            _badgeText = "";
            if (_badgeTimer != null) _badgeTimer.Stop();
            Cursor = string.IsNullOrEmpty(_hoverCornerBtn) ? Cursors.Default : Cursors.Hand;

            _toolbar = new PinToolbarForm(this, _s);
            _toolbar.TopMost = TopMost;
            _toolbar.SetActiveTool(_activeTool);
            _toolbar.SetHistoryState(false, false);
            _toolbar.OnToolChanged = delegate(DrawTool tool)
            {
                if (_isEditingText) CommitTextInput();
                _selectedAnnIndex = -1;
                _activeTool = tool;
                if (_activeTool == DrawTool.Mosaic) EnsureMosaicCache((int)Math.Round(_mosaicSizeVal));
                UpdateCursorForPoint(PointToClient(Cursor.Position));
                SyncPropBar();
                RepositionEditBars();
                Invalidate();
            };
            _toolbar.OnUndo = Undo;
            _toolbar.OnRedo = Redo;
            _toolbar.OnCancel = CancelEditMode;
            _toolbar.OnConfirm = ConfirmEditMode;

            _propBar = new PinPropBarForm(this, _s);
            _propBar.TopMost = TopMost;
            _propBar.OnValueChanged = OnPropValueChanged;
            _propBar.OnColorChanged = OnPropColorChanged;

            SyncPropBar();
            _toolbar.Show();
            if (_activeTool != DrawTool.None) _propBar.Show();
            RepositionEditBars();
            Invalidate();
        }

        private DrawTool GetEffectivePropTool()
        {
            if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
                return _annotations[_selectedAnnIndex].Tool;
            return _activeTool;
        }

        private void OnPropValueChanged(float val)
        {
            DrawTool eff = GetEffectivePropTool();
            if (eff == DrawTool.Text)
            {
                _fontSizeVal = val;
                if (_isEditingText && _textBox != null)
                {
                    float fpx = GetTextEditDisplayPx();
                    ResizeEditingTextBox();
                    if (_textBox.IsHandleCreated)
                    {
                        _textBox.ApplyCrispFont(fpx, true);
                        _textBox.UpdateCaretAppearance(_drawColor, Math.Max(2, Sc(1.5f)), (int)Math.Ceiling(fpx * 1.18f));
                    }
                    Invalidate();
                }
                else if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && _annotations[_selectedAnnIndex].Tool == DrawTool.Text)
                {
                    _annotations[_selectedAnnIndex].FontSize = GetTextPixelSize(val);
                    Invalidate();
                }
            }
            else if (eff == DrawTool.Mosaic)
            {
                _mosaicSizeVal = val;
                EnsureMosaicCache((int)Math.Round(_mosaicSizeVal));
                if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && _annotations[_selectedAnnIndex].Tool == DrawTool.Mosaic)
                {
                    _annotations[_selectedAnnIndex].MosaicBlockSize = (int)Math.Round(val);
                    Invalidate();
                }
            }
            else
            {
                _strokeWidth = val;
                if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
                {
                    _annotations[_selectedAnnIndex].Width = val;
                    Invalidate();
                }
            }
        }

        private void OnPropColorChanged(Color col)
        {
            _drawColor = col;
            if (_isEditingText && _textBox != null)
            {
                _textBox.ForeColor = _drawColor;
                _textBox.UpdateCaretAppearance(_drawColor, Math.Max(2, Sc(1.5f)), Math.Max(10, (int)Math.Round(_textBox.Font.Size)));
                Invalidate();
            }
            else if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
            {
                PushUndoSnapshot();
                _annotations[_selectedAnnIndex].Color = col;
                Invalidate();
            }
        }

        private void SyncPropBar()
        {
            if (_propBar == null || _propBar.IsDisposed) return;
            DrawTool eff = GetEffectivePropTool();
            if (eff == DrawTool.None)
            {
                _propBar.Hide();
                RepositionEditBars();
                return;
            }
            Color col = _drawColor;
            if (_selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
            {
                AnnotationItem sel = _annotations[_selectedAnnIndex];
                col = sel.Color;
                if (sel.Tool == DrawTool.Text)
                {
                    float logicalFs = Math.Max(12f, Math.Min(48f, (float)Math.Round(sel.FontSize / _s)));
                    _propBar.Configure(Lang.T("字号", "Font"), 12f, 48f, logicalFs, col);
                }
                else if (sel.Tool == DrawTool.Mosaic)
                    _propBar.Configure(Lang.T("大小", "Size"), 4f, 24f, sel.MosaicBlockSize, col);
                else
                    _propBar.Configure(Lang.T("粗细", "Width"), 1f, 16f, sel.Width, col);
            }
            else if (eff == DrawTool.Text)
            {
                _propBar.Configure(Lang.T("字号", "Font"), 12f, 48f, _fontSizeVal, col);
            }
            else if (eff == DrawTool.Mosaic)
            {
                _propBar.Configure(Lang.T("大小", "Size"), 4f, 24f, _mosaicSizeVal, col);
            }
            else
            {
                _propBar.Configure(Lang.T("粗细", "Width"), 1f, 16f, _strokeWidth, col);
            }
            if (!_propBar.Visible)
            {
                _propBar.Show();
                RepositionEditBars();
            }
        }

        // === 坐标系转换与标注控制柄几何（屏幕空间恒定大小，缩放不畸变）===
        private PointF ClientToImagePoint(Point pt)
        {
            float ix = Math.Max(0f, Math.Min(_originalSize.Width, pt.X / ImgScaleX));
            float iy = Math.Max(0f, Math.Min(_originalSize.Height, pt.Y / ImgScaleY));
            return new PointF(ix, iy);
        }

        private PointF ImageToClientPoint(PointF ipt)
        {
            return new PointF(ipt.X * ImgScaleX, ipt.Y * ImgScaleY);
        }

        private RectangleF ImageToClientRect(RectangleF ir)
        {
            float sx = ImgScaleX;
            float sy = ImgScaleY;
            return new RectangleF(ir.X * sx, ir.Y * sy, ir.Width * sx, ir.Height * sy);
        }

        private RectangleF GetTextFrameForItemClient(AnnotationItem item)
        {
            float fpx = Math.Max(8f, (float)Math.Round(item.FontSize * ImgScaleY));
            PointF cp = ImageToClientPoint(item.Start);
            int padLeft = Sc(4);
            int caretW = Math.Max(2, Sc(1.5f));
            int padRight = Math.Max(Sc(4), caretW + Sc(2));
            int padTop = Sc(2);
            int padBot = Sc(2);
            AnnotationItem.GdiTextMetrics gm = AnnotationItem.MeasureGdiText(item.Text, "Microsoft YaHei UI", fpx);
            float tw = Math.Max(6f, gm.Width);
            float th = Math.Max(gm.LineHeight, gm.Height);
            return new RectangleF(cp.X - padLeft, cp.Y - padTop, tw + padLeft + padRight, th + padTop + padBot);
        }

        private RectangleF[] GetSelectedAnnHandlesClient()
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count) return new RectangleF[0];
            AnnotationItem item = _annotations[_selectedAnnIndex];
            float d = Math.Max(8f, 7f * _s);
            float h = d / 2f;

            if (item.Tool == DrawTool.Arrow)
            {
                PointF p1 = ImageToClientPoint(item.Start);
                PointF p2 = ImageToClientPoint(item.End);
                return new RectangleF[]
                {
                    new RectangleF(p1.X - h, p1.Y - h, d, d),
                    new RectangleF(p2.X - h, p2.Y - h, d, d)
                };
            }
            if (item.Tool == DrawTool.Text)
            {
                RectangleF tb = GetTextFrameForItemClient(item);
                return new RectangleF[]
                {
                    new RectangleF(tb.Left - h, tb.Top - h, d, d),
                    new RectangleF(tb.Right - h, tb.Top - h, d, d),
                    new RectangleF(tb.Left - h, tb.Bottom - h, d, d),
                    new RectangleF(tb.Right - h, tb.Bottom - h, d, d)
                };
            }
            RectangleF b = ImageToClientRect(item.GetBounds(_measureG));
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
                return (handleIdx == 0 || handleIdx == 3) ? Cursors.SizeNWSE : Cursors.SizeNESW;
            switch (handleIdx)
            {
                case 0: case 7: return Cursors.SizeNWSE;
                case 2: case 5: return Cursors.SizeNESW;
                case 1: case 6: return Cursors.SizeNS;
                case 3: case 4: return Cursors.SizeWE;
                default: return Cursors.Default;
            }
        }

        private int HitTestSelectedAnnHandleClient(Point pt)
        {
            RectangleF[] hs = GetSelectedAnnHandlesClient();
            float inflate = Sc(5);
            for (int i = 0; i < hs.Length; i++)
            {
                if (RectangleF.Inflate(hs[i], inflate, inflate).Contains(pt)) return i;
            }
            return -1;
        }

        private int HitTestAnnotationClient(Point pt)
        {
            PointF ip = ClientToImagePoint(pt);
            float tol = Math.Max(6f, 6f * _s) / Math.Max(0.2f, ImgScaleX);
            for (int i = _annotations.Count - 1; i >= 0; i--)
            {
                if (i == _editingTextIndex) continue;
                AnnotationItem it = _annotations[i];
                if (it.Tool == DrawTool.Mosaic) continue;
                if (it.Tool == DrawTool.Text)
                {
                    if (RectangleF.Inflate(GetTextFrameForItemClient(it), Sc(4), Sc(4)).Contains(pt)) return i;
                    continue;
                }
                if (it.HitTest(ip, _measureG, tol)) return i;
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

        private void ResizeSelectedAnnotation(PointF curImgPt)
        {
            if (_selectedAnnIndex < 0 || _selectedAnnIndex >= _annotations.Count || _dragStartAnn == null) return;
            AnnotationItem item = _annotations[_selectedAnnIndex];
            if (item.Tool == DrawTool.Arrow)
            {
                if (_annHandleIdx == 0) item.Start = curImgPt;
                else item.End = curImgPt;
                return;
            }
            if (item.Tool == DrawTool.Text)
            {
                float dy = curImgPt.Y - _dragStartImgPt.Y;
                float scaleDelta = (_annHandleIdx == 0 || _annHandleIdx == 1) ? -dy : dy;
                float minPx = (float)Math.Round(12f * _s);
                float maxPx = (float)Math.Round(48f * _s);
                float newPx = Math.Max(minPx, Math.Min(maxPx, _dragStartAnn.FontSize + scaleDelta * 0.25f * _s));
                item.FontSize = (float)Math.Round(newPx);
                _fontSizeVal = Math.Max(12f, Math.Min(48f, (float)Math.Round(item.FontSize / _s)));
                SyncPropBar();
                return;
            }

            RectangleF oldB = _dragStartAnnBounds;
            float l = oldB.Left, t = oldB.Top, r = oldB.Right, b = oldB.Bottom;
            switch (_annHandleIdx)
            {
                case 0: l = curImgPt.X; t = curImgPt.Y; break;
                case 1: t = curImgPt.Y; break;
                case 2: r = curImgPt.X; t = curImgPt.Y; break;
                case 3: l = curImgPt.X; break;
                case 4: r = curImgPt.X; break;
                case 5: l = curImgPt.X; b = curImgPt.Y; break;
                case 6: b = curImgPt.Y; break;
                case 7: r = curImgPt.X; b = curImgPt.Y; break;
            }
            float minSz = 6f;
            if (r - l < minSz) { if (_annHandleIdx == 0 || _annHandleIdx == 3 || _annHandleIdx == 5) l = r - minSz; else r = l + minSz; }
            if (b - t < minSz) { if (_annHandleIdx == 0 || _annHandleIdx == 1 || _annHandleIdx == 2) t = b - minSz; else b = t + minSz; }
            RectangleF newB = RectangleF.FromLTRB(
                Math.Max(0f, l), Math.Max(0f, t),
                Math.Min(_originalSize.Width, r), Math.Min(_originalSize.Height, b));
            item.CopyGeometryFrom(_dragStartAnn, 0f, 0f);
            item.ScaleFromRect(oldB, newB);
        }

        // === 零闪烁真透明文本框（复用 CaptureOverlayForm.TransparentTextBox）===
        private void EnsureTextBox()
        {
            if (_textBox != null) return;
            _textBox = new CaptureOverlayForm.TransparentTextBox();
            _textBox.Visible = false;
            _textBox.ImeMode = ImeMode.On;
            _textBox.PaintBackgroundCallback = PaintTextBoxBackground;
            _textBox.TextChanged += delegate
            {
                if (!_isEditingText) return;
                ResizeEditingTextBox();
                _textBox.ResetCaretBlink();
                Invalidate();
            };
            _textBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    CancelTextInput();
                }
                else if (e.KeyCode == Keys.Enter && !e.Shift)
                {
                    e.SuppressKeyPress = true;
                    CommitTextInput();
                }
                else if (e.Control && e.KeyCode == Keys.Z)
                {
                    e.SuppressKeyPress = true;
                    Undo();
                }
                else if (e.Control && e.KeyCode == Keys.Y)
                {
                    e.SuppressKeyPress = true;
                    Redo();
                }
            };
            // 不在 LostFocus 盲目提交，避免弹出工具栏/属性栏/输入法候选框时误关闭文本框；
            // 由点击画布空白、切换工具、按 Enter/Esc、确认/取消等明确操作统一控制提交。
            Controls.Add(_textBox);
        }

        private void RebuildEditBgCache()
        {
            ReleaseEditBgCache();
            if (_image == null || Width <= 0 || Height <= 0) return;

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                IntPtr pBits;
                _editBgHdc = NativeMethods.CreateCompatibleDC(screenDc);
                _editBgHbm = NativeMethods.CreateTopDownDib(screenDc, Width, Height, out pBits);
                _editBgOld = NativeMethods.SelectObject(_editBgHdc, _editBgHbm);

                using (Graphics g = Graphics.FromHdc(_editBgHdc))
                {
                    DrawCompositeScene(g, true);
                }
                NativeMethods.GdiFlush();
                // 关键：从干净背景位图构建 PatternBrush，配合 SetBrushOrgEx 彻底消除泛白背景与闪烁！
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
            }
        }

        private void PaintTextBoxBackground(IntPtr hdc, Rectangle boxScreenLocal)
        {
            if (_editBgHdc != IntPtr.Zero)
            {
                NativeMethods.BitBlt(hdc, 0, 0, boxScreenLocal.Width, boxScreenLocal.Height,
                    _editBgHdc, boxScreenLocal.X, boxScreenLocal.Y, NativeMethods.SRCCOPY);
                return;
            }
            if (_image == null || IsDisposed) return;
            using (Graphics g = Graphics.FromHdc(hdc))
            {
                g.SetClip(new Rectangle(0, 0, boxScreenLocal.Width, boxScreenLocal.Height));
                g.TranslateTransform(-boxScreenLocal.X, -boxScreenLocal.Y);
                DrawCompositeScene(g, true);
            }
        }

        private void BeginTextInput(Point clientPt, int editIndex)
        {
            if (_isEditingText) CommitTextInput();
            EnsureTextBox();

            _editingTextIndex = editIndex;
            if (editIndex >= 0 && editIndex < _annotations.Count)
            {
                AnnotationItem existing = _annotations[editIndex];
                _drawColor = existing.Color;
                _fontSizeVal = Math.Max(12f, Math.Min(48f, (float)Math.Round(existing.FontSize / _s)));
                _editingTextImgPos = existing.Start;
                _textBox.Text = AnnotationItem.NormalizeToEditText(existing.Text);
                _textBox.SelectionStart = _textBox.Text.Length;
            }
            else
            {
                _editingTextImgPos = ClientToImagePoint(clientPt);
                _textBox.Text = "";
            }

            _selectedAnnIndex = -1;
            _isEditingText = true;
            SyncPropBar();
            RebuildEditBgCache();
            float fpx = GetTextEditDisplayPx();
            _textBox.ForeColor = _drawColor;
            _textBox.Visible = true;
            _textBox.ApplyCrispFont(fpx, true);
            ResizeEditingTextBox();
            _textBox.Focus();
            _textBox.LockFormattingRect();
            _textBox.UpdateCaretAppearance(_drawColor, Math.Max(2, Sc(1.5f)), (int)Math.Ceiling(fpx * 1.18f));
            Invalidate();
        }

        private void ResizeEditingTextBox()
        {
            if (_textBox == null) return;
            float fpx = GetTextEditDisplayPx();
            if (_textBox.Font == null || Math.Abs(_textBox.Font.Size - fpx) > 0.4f)
            {
                Font old = _textBox.Font;
                _textBox.Font = new Font("Microsoft YaHei UI", fpx, FontStyle.Regular, GraphicsUnit.Pixel);
                if (old != null && old.Name == "Microsoft YaHei UI") { try { old.Dispose(); } catch { } }
                if (_textBox.IsHandleCreated) _textBox.ApplyCrispFont(fpx, true);
            }
            int padLeft = Sc(4);
            int padTop = Sc(2);
            int padBot = Sc(2);
            int caretW = Math.Max(2, Sc(1.5f));
            int padRight = Math.Max(Sc(4), caretW + Sc(2));
            string sample = AnnotationItem.NormalizeToModelText(_textBox.Text);
            AnnotationItem.GdiTextMetrics gm = AnnotationItem.MeasureGdiText(sample, "Microsoft YaHei UI", fpx);
            int tw;
            int th;
            bool isEmpty = string.IsNullOrEmpty(sample);
            if (isEmpty)
            {
                tw = caretW + Sc(4);
                th = gm.LineHeight;
            }
            else
            {
                tw = Math.Max(6, gm.Width + padRight);
                th = gm.Height;
            }

            PointF cp = ImageToClientPoint(_editingTextImgPos);
            int extraLeft = isEmpty ? Sc(2) : padLeft;
            int extraRight = isEmpty ? Sc(2) : 0;
            int maxLeft = Math.Max(extraLeft + 2, Width - tw - extraRight - 2);
            int maxTop = Math.Max(padTop + 2, Height - th - padBot - 2);
            int tx = Math.Max(extraLeft + 2, Math.Min(maxLeft, (int)Math.Round(cp.X)));
            int ty = Math.Max(padTop + 2, Math.Min(maxTop, (int)Math.Round(cp.Y)));
            // 仅在真正拖动文本框边框或新建文字时更新 _editingTextImgPos；
            // 禁止在 ResizeEditingTextBox 中反写回浮点坐标，彻底消除反复取整与打字/二次编辑时的坐标漂移！

            Rectangle oldFrame = _editingTextFrame;
            Point newLoc = new Point(tx, ty);
            Size newSz = new Size(Math.Max(6, tw), Math.Max(gm.LineHeight, th));
            if (_textBox.Location != newLoc) _textBox.Location = newLoc;
            if (_textBox.Size != newSz) _textBox.Size = newSz;
            _textBox.LockFormattingRect();
            _editingTextFrame = Rectangle.FromLTRB(
                _textBox.Left - extraLeft, _textBox.Top - padTop,
                _textBox.Right + extraRight, _textBox.Bottom + padBot);

            if (!oldFrame.IsEmpty) Invalidate(Rectangle.Inflate(oldFrame, 8, 8));
            Invalidate(Rectangle.Inflate(_editingTextFrame, 8, 8));
        }

        private void CommitTextInput()
        {
            if (!_isEditingText || _textBox == null) return;
            _textBox.StopCaretBlink();
            string txt = AnnotationItem.NormalizeToModelText(_textBox.Text);
            int idx = _editingTextIndex;
            _isEditingText = false;
            _editingTextIndex = -1;
            _textBox.Visible = false;
            Rectangle oldFrame = _editingTextFrame;
            _editingTextFrame = Rectangle.Empty;
            ReleaseEditBgCache();

            if (idx >= 0 && idx < _annotations.Count)
            {
                if (string.IsNullOrEmpty(txt) || txt.Trim().Length == 0)
                {
                    PushUndoSnapshot();
                    _annotations.RemoveAt(idx);
                }
                else
                {
                    AnnotationItem orig = _annotations[idx];
                    float modelPx = GetTextPixelSize(_fontSizeVal);
                    bool changed = orig.Text != txt || orig.Color.ToArgb() != _drawColor.ToArgb() ||
                                   Math.Abs(orig.FontSize - modelPx) > 0.1f ||
                                   Math.Abs(orig.Start.X - _editingTextImgPos.X) > 0.5f ||
                                   Math.Abs(orig.Start.Y - _editingTextImgPos.Y) > 0.5f;
                    if (changed)
                    {
                        PushUndoSnapshot();
                        orig.Text = txt;
                        orig.Color = _drawColor;
                        orig.FontSize = modelPx;
                        orig.Start = _editingTextImgPos;
                        orig.End = _editingTextImgPos;
                    }
                }
            }
            else if (!string.IsNullOrEmpty(txt) && txt.Trim().Length > 0)
            {
                PushUndoSnapshot();
                AnnotationItem item = new AnnotationItem();
                item.Tool = DrawTool.Text;
                item.Color = _drawColor;
                item.FontSize = GetTextPixelSize(_fontSizeVal);
                item.Start = _editingTextImgPos;
                item.End = _editingTextImgPos;
                item.Text = txt;
                _annotations.Add(item);
            }

            if (!oldFrame.IsEmpty) Invalidate(Rectangle.Inflate(oldFrame, 8, 8));
            SyncPropBar();
            Invalidate();
        }

        private void CancelTextInput()
        {
            if (_textBox != null)
            {
                _textBox.StopCaretBlink();
                _textBox.Text = "";
                _textBox.Visible = false;
            }
            _isEditingText = false;
            _editingTextIndex = -1;
            _editingTextFrame = Rectangle.Empty;
            ReleaseEditBgCache();
            SyncPropBar();
            Invalidate();
        }

        private void ConfirmEditMode()
        {
            if (!_isEditing) return;
            if (_isEditingText) CommitTextInput();
            if (_annotations.Count > 0 && _image != null)
            {
                try
                {
                    if (_image.PixelFormat != PixelFormat.Format32bppArgb)
                    {
                        Bitmap conv = new Bitmap(_image.Width, _image.Height, PixelFormat.Format32bppArgb);
                        using (Graphics cg = Graphics.FromImage(conv))
                        {
                            cg.DrawImageUnscaled(_image, 0, 0);
                        }
                        _image.Dispose();
                        _image = conv;
                    }
                    using (Graphics g = Graphics.FromImage(_image))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        for (int i = 0; i < _annotations.Count; i++)
                        {
                            AnnotationItem it = _annotations[i];
                            if (it.Tool == DrawTool.Text) continue;
                            Bitmap mos = null;
                            if (it.Tool == DrawTool.Mosaic)
                            {
                                EnsureMosaicCache(it.MosaicBlockSize > 0 ? it.MosaicBlockSize : (int)Math.Round(_mosaicSizeVal));
                                mos = _mosaicCache;
                            }
                            it.Render(g, 0f, 0f, mos);
                        }
                    }
                    // 文字直接走 LockBits + GDI AA4 真实背景混色，彻底规避 GDI+ GetHdc 返回全黑临时 DC 产生的暗红黑边
                    for (int i = 0; i < _annotations.Count; i++)
                    {
                        AnnotationItem it = _annotations[i];
                        if (it.Tool == DrawTool.Text && !string.IsNullOrEmpty(it.Text))
                        {
                            AnnotationItem.DrawTextCrispToBitmap(_image, it.Text, "Microsoft YaHei UI",
                                it.FontSize, (int)Math.Round(it.Start.X), (int)Math.Round(it.Start.Y), it.Color);
                        }
                    }
                }
                catch
                {
                }
            }
            CloseEditModeInternal();
        }

        private void CancelEditMode()
        {
            if (!_isEditing) return;
            CancelTextInput();
            CloseEditModeInternal();
        }

        private void CloseEditModeInternal()
        {
            _isEditing = false;
            _editDrag = EditDragMode.None;
            _activeTool = DrawTool.None;
            _selectedAnnIndex = -1;
            _hoverAnnIndex = -1;
            _currentItem = null;
            _annotations.Clear();
            _undoHistory.Clear();
            _redoHistory.Clear();
            ClearMosaicCache();
            CancelTextInput();
            Cursor = Cursors.Default;
            if (_propBar != null)
            {
                if (!_propBar.IsDisposed) { _propBar.Close(); _propBar.Dispose(); }
                _propBar = null;
            }
            if (_toolbar != null)
            {
                if (!_toolbar.IsDisposed) { _toolbar.Close(); _toolbar.Dispose(); }
                _toolbar = null;
            }
            _hovering = Bounds.Contains(Cursor.Position);
            if (_hovering && _hoverTimer != null) _hoverTimer.Start();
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
            if (_toolbar != null && !_toolbar.IsDisposed) _toolbar.TopMost = false;
            if (_propBar != null && !_propBar.IsDisposed) _propBar.TopMost = false;
            try
            {
                using (SaveFileDialog sfd = new SaveFileDialog())
                {
                    sfd.Title = Lang.T("保存图片", "Save Image");
                    sfd.Filter = Lang.T("PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg|位图 (*.bmp)|*.bmp",
                                        "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|Bitmap (*.bmp)|*.bmp");
                    sfd.FileName = Lang.T("钉在桌面_", "Pinned_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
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
                            MessageBox.Show(Lang.T("保存图片失败：\r\n", "Failed to save image:\r\n") + ex.Message,
                                Lang.T("截图工具", "Cool Shot"),
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
            }
            finally
            {
                if (!IsDisposed) TopMost = prevTop;
                if (_toolbar != null && !_toolbar.IsDisposed) _toolbar.TopMost = prevTop;
                if (_propBar != null && !_propBar.IsDisposed) _propBar.TopMost = prevTop;
            }
        }

        private void UpdateCursorForPoint(Point pt)
        {
            if (_hovering && !_btnCloseRect.IsEmpty && _btnCloseRect.Contains(pt))
            {
                Cursor = Cursors.Hand;
                return;
            }
            if (!_isEditing)
            {
                Cursor = string.IsNullOrEmpty(_hoverCornerBtn) ? Cursors.Default : Cursors.Hand;
                return;
            }
            if (_isEditingText && IsOnEditingTextBorder(pt))
            {
                Cursor = Cursors.SizeAll;
                return;
            }
            int hIdx = HitTestSelectedAnnHandleClient(pt);
            if (hIdx >= 0)
            {
                Cursor = GetCursorForAnnHandle(hIdx);
                return;
            }
            int aIdx = HitTestAnnotationClient(pt);
            if (aIdx >= 0)
            {
                Cursor = Cursors.SizeAll;
                return;
            }
            if (_activeTool == DrawTool.Text) Cursor = Cursors.IBeam;
            else if (_activeTool != DrawTool.None) Cursor = Cursors.Cross;
            else Cursor = Cursors.Default;
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            RepositionEditBars();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateCornerButtons();
            RepositionEditBars();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                ShowDarkContextMenu(PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            CloseDarkMenu();

            // 悬停面板时右上角关闭按钮始终显示并优先响应（包括编辑态）
            if (_hovering && !_btnCloseRect.IsEmpty && _btnCloseRect.Contains(e.Location))
            {
                Close();
                return;
            }

            if (!_isEditing && _hovering && !_btnEditRect.IsEmpty && _btnEditRect.Contains(e.Location))
            {
                EnterEditMode();
                return;
            }

            if (_isEditing)
            {
                // 1. 拖动编辑中文字框边框
                if (_isEditingText && IsOnEditingTextBorder(e.Location))
                {
                    _editDrag = EditDragMode.MoveEditingText;
                    _dragStartMouse = e.Location;
                    _dragStartTextFrameLoc = _editingTextFrame.Location;
                    _dragStartTextImgPos = _editingTextImgPos;
                    return;
                }

                // 2. 正在输入文字时点击外部 -> 提交当前文字
                if (_isEditingText)
                {
                    CommitTextInput();
                    // 如果点在已有文字/标注上继续走选中，否则按当前工具处理
                }

                // 3. 命中已选标注控制点 -> 调整尺寸
                int hIdx = HitTestSelectedAnnHandleClient(e.Location);
                if (hIdx >= 0 && _selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
                {
                    _editDrag = EditDragMode.ResizeAnnotation;
                    _annHandleIdx = hIdx;
                    _dragStartAnn = _annotations[_selectedAnnIndex].Clone();
                    _dragStartAnnBounds = _dragStartAnn.GetBounds(_measureG);
                    _dragStartImgPt = ClientToImagePoint(e.Location);
                    _annModifiedDuringDrag = false;
                    return;
                }

                // 4. 命中已有标注本体 -> 选中并准备拖动
                int aIdx = HitTestAnnotationClient(e.Location);
                if (aIdx >= 0)
                {
                    _selectedAnnIndex = aIdx;
                    _editDrag = EditDragMode.MoveAnnotation;
                    _dragStartAnn = _annotations[aIdx].Clone();
                    _dragStartImgPt = ClientToImagePoint(e.Location);
                    _annModifiedDuringDrag = false;
                    SyncPropBar();
                    Invalidate();
                    return;
                }

                // 5. 点击空白处：取消选中并执行当前工具
                if (_selectedAnnIndex >= 0)
                {
                    _selectedAnnIndex = -1;
                    SyncPropBar();
                    Invalidate();
                }

                if (_activeTool == DrawTool.Text)
                {
                    BeginTextInput(e.Location, -1);
                    return;
                }

                if (_activeTool != DrawTool.None)
                {
                    PointF ip = ClientToImagePoint(e.Location);
                    AnnotationItem item = new AnnotationItem();
                    item.Tool = _activeTool;
                    item.Color = _drawColor;
                    item.Width = _strokeWidth;
                    item.MosaicBlockSize = (int)Math.Round(_mosaicSizeVal);
                    item.Start = ip;
                    item.End = ip;
                    if (_activeTool == DrawTool.Brush || _activeTool == DrawTool.Mosaic)
                    {
                        item.Points.Add(ip);
                        if (_activeTool == DrawTool.Mosaic) EnsureMosaicCache(item.MosaicBlockSize);
                    }
                    _currentItem = item;
                    _editDrag = EditDragMode.DrawNew;
                    return;
                }
            }

            _editDrag = EditDragMode.MoveWindow;
            _dragStartMouse = Cursor.Position;
            _dragStartWin = Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_hovering)
            {
                _hovering = true;
                if (_hoverTimer != null) _hoverTimer.Start();
                Invalidate();
            }

            if (_editDrag == EditDragMode.MoveEditingText && _isEditingText && _textBox != null)
            {
                int dx = e.X - _dragStartMouse.X;
                int dy = e.Y - _dragStartMouse.Y;
                float newImgX = _dragStartTextImgPos.X + dx / ImgScaleX;
                float newImgY = _dragStartTextImgPos.Y + dy / ImgScaleY;
                newImgX = Math.Max(0f, Math.Min(_originalSize.Width - 8f, newImgX));
                newImgY = Math.Max(0f, Math.Min(_originalSize.Height - 8f, newImgY));
                _editingTextImgPos = new PointF(newImgX, newImgY);
                ResizeEditingTextBox();
                return;
            }

            if (_editDrag == EditDragMode.ResizeAnnotation && _selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count)
            {
                if (!_annModifiedDuringDrag)
                {
                    PushUndoSnapshot();
                    _annModifiedDuringDrag = true;
                }
                ResizeSelectedAnnotation(ClientToImagePoint(e.Location));
                Invalidate();
                return;
            }

            if (_editDrag == EditDragMode.MoveAnnotation && _selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && _dragStartAnn != null)
            {
                PointF curIp = ClientToImagePoint(e.Location);
                float dx = curIp.X - _dragStartImgPt.X;
                float dy = curIp.Y - _dragStartImgPt.Y;
                if (!_annModifiedDuringDrag && (Math.Abs(dx) > 1.2f || Math.Abs(dy) > 1.2f))
                {
                    PushUndoSnapshot();
                    _annModifiedDuringDrag = true;
                }
                if (_annModifiedDuringDrag)
                {
                    _annotations[_selectedAnnIndex].CopyGeometryFrom(_dragStartAnn, dx, dy);
                    Invalidate();
                }
                return;
            }

            if (_editDrag == EditDragMode.DrawNew && _currentItem != null)
            {
                PointF ip = ClientToImagePoint(e.Location);
                if (_currentItem.Tool == DrawTool.Brush || _currentItem.Tool == DrawTool.Mosaic)
                {
                    if (_currentItem.Points.Count == 0)
                    {
                        _currentItem.Points.Add(ip);
                    }
                    else
                    {
                        PointF last = _currentItem.Points[_currentItem.Points.Count - 1];
                        if (Math.Abs(ip.X - last.X) >= 1.5f || Math.Abs(ip.Y - last.Y) >= 1.5f)
                        {
                            _currentItem.Points.Add(ip);
                            _currentItem.InvalidatePointCache();
                        }
                    }
                }
                else
                {
                    _currentItem.End = ip;
                }
                Invalidate();
                return;
            }

            if (_editDrag == EditDragMode.MoveWindow)
            {
                Point cur = Cursor.Position;
                Location = new Point(
                    _dragStartWin.X + (cur.X - _dragStartMouse.X),
                    _dragStartWin.Y + (cur.Y - _dragStartMouse.Y));
                return;
            }

            if (!_isEditing)
            {
                string nextHover = "";
                if (!_btnCloseRect.IsEmpty && _btnCloseRect.Contains(e.Location)) nextHover = "close";
                else if (!_btnEditRect.IsEmpty && _btnEditRect.Contains(e.Location)) nextHover = "edit";
                if (nextHover != _hoverCornerBtn)
                {
                    _hoverCornerBtn = nextHover;
                    Cursor = string.IsNullOrEmpty(_hoverCornerBtn) ? Cursors.Default : Cursors.Hand;
                    Invalidate();
                }
            }
            else
            {
                string nextHover = (!_btnCloseRect.IsEmpty && _btnCloseRect.Contains(e.Location)) ? "close" : "";
                if (nextHover != _hoverCornerBtn)
                {
                    _hoverCornerBtn = nextHover;
                    Invalidate(Rectangle.Inflate(Rectangle.Ceiling(_btnCloseRect), 2, 2));
                }
                _hoverAnnIndex = string.IsNullOrEmpty(nextHover) ? HitTestAnnotationClient(e.Location) : -1;
                UpdateCursorForPoint(e.Location);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_editDrag == EditDragMode.MoveEditingText)
            {
                _editDrag = EditDragMode.None;
                if (_isEditingText && _textBox != null)
                {
                    _textBox.Focus();
                    _textBox.ResetCaretBlink();
                }
                return;
            }
            if (_editDrag == EditDragMode.DrawNew && _currentItem != null)
            {
                bool valid = (_currentItem.Tool == DrawTool.Brush || _currentItem.Tool == DrawTool.Mosaic)
                    ? (_currentItem.Points.Count > 1)
                    : (Math.Abs(_currentItem.End.X - _currentItem.Start.X) > 2f ||
                       Math.Abs(_currentItem.End.Y - _currentItem.Start.Y) > 2f);
                if (valid)
                {
                    PushUndoSnapshot();
                    _annotations.Add(_currentItem);
                    _selectedAnnIndex = -1; // 与截图一致：画完不强显控制点，悬停移动，点击选中调尺寸
                }
                _currentItem = null;
                _editDrag = EditDragMode.None;
                Invalidate();
                return;
            }
            _editDrag = EditDragMode.None;
            _dragStartAnn = null;
            _annHandleIdx = -1;
            _annModifiedDuringDrag = false;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_editDrag == EditDragMode.MoveWindow) _editDrag = EditDragMode.None;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                _editDrag = EditDragMode.None;
                _dragStartAnn = null;
                _annHandleIdx = -1;
                _annModifiedDuringDrag = false;
                if (_currentItem != null)
                {
                    _currentItem = null;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (_isEditing)
            {
                // 双击已有文字标注原地进入透明文本框二次编辑
                int hit = HitTestAnnotationClient(e.Location);
                if (hit >= 0 && _annotations[hit].Tool == DrawTool.Text)
                {
                    _editDrag = EditDragMode.None;
                    _dragStartAnn = null;
                    _annModifiedDuringDrag = false;
                    BeginTextInput(e.Location, hit);
                }
                return;
            }
            if (_btnEditRect.Contains(e.Location) || _btnCloseRect.Contains(e.Location)) return;
            Close();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovering = true;
            if (_hoverTimer != null) _hoverTimer.Start();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!Bounds.Contains(Cursor.Position))
            {
                _hovering = false;
                _hoverCornerBtn = "";
                if (_hoverTimer != null) _hoverTimer.Stop();
                Invalidate();
            }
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
            if (_isEditing)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    if (_isEditingText) CancelTextInput();
                    else CancelEditMode();
                }
                else if (e.KeyCode == Keys.Enter && !_isEditingText) ConfirmEditMode();
                else if (e.Control && e.KeyCode == Keys.Z) { if (e.Shift) Redo(); else Undo(); }
                else if (e.Control && e.KeyCode == Keys.Y) Redo();
                else if ((e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) && !_isEditingText) DeleteSelectedAnnotation();
                return;
            }
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.C) CopyPin();
            else if (e.Control && e.KeyCode == Keys.S) SavePin();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            if (_propBar != null && !_propBar.IsDisposed) { _propBar.Close(); _propBar.Dispose(); _propBar = null; }
            if (_toolbar != null && !_toolbar.IsDisposed) { _toolbar.Close(); _toolbar.Dispose(); _toolbar = null; }
            base.OnFormClosing(e);
        }

        private void DrawCompositeScene(Graphics g, bool skipEditingText)
        {
            g.InterpolationMode = _scale < 1.0f
                ? ((Width * Height > 1500000) ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic)
                : InterpolationMode.NearestNeighbor;
            try
            {
                if (Math.Abs(_scale - 1.0f) < 0.01f) g.DrawImageUnscaled(_image, 0, 0);
                else g.DrawImage(_image, new Rectangle(0, 0, Width, Height));
            }
            catch (ArgumentException)
            {
                return;
            }

            if (_isEditing && (_annotations.Count > 0 || _currentItem != null))
            {
                // 1) 非文字标注走 GDI+ ScaleTransform 等比缩放渲染
                GraphicsState st = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(ImgScaleX, ImgScaleY);
                for (int i = 0; i < _annotations.Count; i++)
                {
                    if (skipEditingText && i == _editingTextIndex) continue;
                    AnnotationItem it = _annotations[i];
                    if (it.Tool == DrawTool.Text) continue;
                    Bitmap mos = null;
                    if (it.Tool == DrawTool.Mosaic)
                    {
                        EnsureMosaicCache(it.MosaicBlockSize > 0 ? it.MosaicBlockSize : (int)Math.Round(_mosaicSizeVal));
                        mos = _mosaicCache;
                    }
                    it.Render(g, 0f, 0f, mos);
                }
                if (_currentItem != null && _currentItem.Tool != DrawTool.Text)
                {
                    Bitmap mos = null;
                    if (_currentItem.Tool == DrawTool.Mosaic)
                    {
                        EnsureMosaicCache(_currentItem.MosaicBlockSize > 0 ? _currentItem.MosaicBlockSize : (int)Math.Round(_mosaicSizeVal));
                        mos = _mosaicCache;
                    }
                    _currentItem.Render(g, 0f, 0f, mos);
                }
                g.Restore(st);

                // 2) 文字标注统一使用同源 GDI ANTIALIASED_QUALITY(4) 灰阶 Alpha 遮罩，
                //    与聚焦编辑态(EDIT)和保存烘焙态字形、字距、基线、粗细完全一致，彻底消除三态抖动与彩边！
                for (int i = 0; i < _annotations.Count; i++)
                {
                    if (skipEditingText && i == _editingTextIndex) continue;
                    AnnotationItem it = _annotations[i];
                    if (it.Tool != DrawTool.Text || string.IsNullOrEmpty(it.Text)) continue;
                    float fpx = (float)Math.Round(Math.Max(8f, it.FontSize * ImgScaleY));
                    PointF cp = ImageToClientPoint(it.Start);
                    AnnotationItem.DrawTextCrisp(g, it.Text, "Microsoft YaHei UI", fpx, cp.X, cp.Y, it.Color);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_closing || _image == null || IsDisposed) return;
            Graphics g = e.Graphics;
            DrawCompositeScene(g, true);

            // 选中标注控制柄（与 CaptureOverlayForm 样式 100% 一致）
            if (_isEditing && _selectedAnnIndex >= 0 && _selectedAnnIndex < _annotations.Count && !_isEditingText)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                AnnotationItem sel = _annotations[_selectedAnnIndex];
                if (sel.Tool == DrawTool.Text)
                {
                    RectangleF sb = GetTextFrameForItemClient(sel);
                    using (Pen tp = new Pen(sel.Color, GetTextBorderWidth()))
                    {
                        tp.Alignment = PenAlignment.Center;
                        g.DrawRectangle(tp, sb.X, sb.Y, sb.Width, sb.Height);
                    }
                }
                else if (sel.Tool == DrawTool.Brush)
                {
                    RectangleF sb = ImageToClientRect(sel.GetBounds(_measureG));
                    using (Pen dp = new Pen(CaptureOverlayForm.QqBlue, 1f))
                    {
                        dp.DashStyle = DashStyle.Dash;
                        g.DrawRectangle(dp, sb.X, sb.Y, sb.Width, sb.Height);
                    }
                }
                RectangleF[] hs = GetSelectedAnnHandlesClient();
                using (Pen hsPen = new Pen(Color.FromArgb(110, 0, 0, 0), 1f))
                {
                    for (int hi = 0; hi < hs.Length; hi++)
                    {
                        g.FillEllipse(Brushes.White, hs[hi]);
                        g.DrawEllipse(hsPen, hs[hi]);
                    }
                }
            }

            // 正在编辑的透明文本框外围同色实线边框（与选中态同宽同尺寸，切换零突兀）
            if (_isEditingText && !_editingTextFrame.IsEmpty)
            {
                using (Pen tp = new Pen(_drawColor, GetTextBorderWidth()))
                {
                    tp.Alignment = PenAlignment.Center;
                    g.DrawRectangle(tp, _editingTextFrame.X, _editingTextFrame.Y,
                        _editingTextFrame.Width, _editingTextFrame.Height);
                }
            }

            // 窗口细边框
            Color bc = _isEditing
                ? CaptureOverlayForm.QqBlue
                : (_hovering ? CaptureOverlayForm.QqBlue : Color.FromArgb(140, 18, 183, 245));
            using (Pen p = new Pen(bc, (_hovering || _isEditing) ? Math.Max(1.5f, 1.5f * _s) : Math.Max(1f, 1f * _s)))
            {
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // 左上角缩放比例 / 轻提示胶囊（4× 超采样圆角 + 1:1 GDI AA4 高清白字）
            if (!string.IsNullOrEmpty(_badgeText))
            {
                EnsureBadgeBitmap(_badgeText);
                if (_badgeCacheBmp != null)
                {
                    int pad = (int)Math.Round(8f * _s);
                    g.DrawImageUnscaled(_badgeCacheBmp, pad, pad);
                }
            }

            // 仅在鼠标悬停面板时显示右上角操作按钮（非编辑态显示编辑+关闭，编辑态显示关闭）
            if (_hovering && !_btnCloseRect.IsEmpty)
            {
                if (!_isEditing && !_btnEditRect.IsEmpty)
                {
                    DrawCornerButton(g, _btnEditRect, false, _hoverCornerBtn == "edit");
                }
                DrawCornerButton(g, _btnCloseRect, true, _hoverCornerBtn == "close");
            }
        }

        private void EnsureBadgeBitmap(string text)
        {
            if (_badgeCacheBmp != null && _badgeCacheText == text) return;
            if (_badgeCacheBmp != null) { _badgeCacheBmp.Dispose(); _badgeCacheBmp = null; }
            _badgeCacheText = text;
            if (string.IsNullOrEmpty(text)) return;
            _badgeCacheBmp = IconHelper.CreateCrispBadge(text, _s, Color.FromArgb(66, 70, 76), 198, 5.5f);
        }

        private void DrawCornerButton(Graphics g, RectangleF r, bool isClose, bool hovered)
        {
            IconHelper.DrawCrispCornerButton(g, r, isClose, hovered);
        }

        protected override void Dispose(bool disposing)
        {
            _closing = true;
            if (disposing)
            {
                if (_propBar != null) { if (!_propBar.IsDisposed) _propBar.Close(); _propBar.Dispose(); _propBar = null; }
                if (_toolbar != null) { if (!_toolbar.IsDisposed) _toolbar.Close(); _toolbar.Dispose(); _toolbar = null; }
                ClearMosaicCache();
                ReleaseEditBgCache();
                if (_badgeCacheBmp != null) { _badgeCacheBmp.Dispose(); _badgeCacheBmp = null; }
                if (_textBox != null) { _textBox.StopCaretBlink(); _textBox.Dispose(); _textBox = null; }
                if (_badgeTimer != null) { Timer t = _badgeTimer; _badgeTimer = null; t.Stop(); t.Dispose(); }
                if (_hoverTimer != null) { Timer t = _hoverTimer; _hoverTimer = null; t.Stop(); t.Dispose(); }
                if (_badgeFont != null) { _badgeFont.Dispose(); _badgeFont = null; }
                if (_measureG != null) { _measureG.Dispose(); _measureG = null; }
                CloseDarkMenu();
                if (_image != null) _image.Dispose();
            }
            base.Dispose(disposing);
        }

        private class PinMenuItemDef
        {
            public string Text;
            public string Shortcut;
            public string IconId;
            public bool Checked;
            public bool Enabled = true;
            public bool IsSeparator;
            public bool IsDanger;
            public List<PinMenuItemDef> SubItems;
            public Action OnClick;
            public Rectangle Bounds;
        }

        /// <summary>
        /// 与整体深色风格 100% 统一的自定义真 Alpha 平滑圆角右键菜单（无阴影、4× 高清图标、支持子菜单）。
        /// </summary>
        private class PinContextMenuForm : Form
        {
            private readonly List<PinMenuItemDef> _items;
            private readonly float _s;
            private readonly Font _fontText;
            private readonly Font _fontSub;
            private readonly Action _onClosed;
            private readonly PinContextMenuForm _parent;
            private PinContextMenuForm _subMenu;
            private int _hoverIdx = -1;
            private int _openSubIdx = -1;
            private bool _closingTree = false;
            private bool _openingSub = false;
            private readonly bool _isSub;
            private readonly int _padX;
            private readonly int _padY;
            private readonly int _itemH;
            private readonly int _sepH;

            public PinContextMenuForm(List<PinMenuItemDef> items, float s, bool topMost, Action onClosed, PinContextMenuForm parent = null)
            {
                _items = items ?? new List<PinMenuItemDef>();
                _s = s;
                _onClosed = onClosed;
                _parent = parent;
                _isSub = (parent != null);
                _fontText = new Font("Microsoft YaHei UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
                _fontSub = new Font("Microsoft YaHei UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel);
                _padX = Sc(5);
                _padY = Sc(5);
                _itemH = Sc(30);
                _sepH = Sc(9);

                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = topMost;
                KeyPreview = true;

                int maxW = _isSub ? Sc(86) : Sc(176);
                int totalH = _padY * 2;
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    for (int i = 0; i < _items.Count; i++)
                    {
                        PinMenuItemDef it = _items[i];
                        if (it.IsSeparator) { totalH += _sepH; continue; }
                        float tw = g.MeasureString(it.Text ?? "", _fontText).Width;
                        float sw = string.IsNullOrEmpty(it.Shortcut) ? 0f : (g.MeasureString(it.Shortcut, _fontSub).Width + Sc(18));
                        float lead = _isSub ? Sc(26) : Sc(32);
                        float trail = (it.SubItems != null && it.SubItems.Count > 0) ? Sc(22) : Sc(12);
                        int needW = (int)Math.Ceiling(lead + tw + sw + trail) + _padX * 2;
                        if (needW > maxW) maxW = needW;
                        totalH += _itemH;
                    }
                }

                Size = new Size(maxW, totalH);
                int cy = _padY;
                for (int i = 0; i < _items.Count; i++)
                {
                    PinMenuItemDef it = _items[i];
                    int h = it.IsSeparator ? _sepH : _itemH;
                    it.Bounds = new Rectangle(_padX, cy, maxW - _padX * 2, h);
                    cy += h;
                }
            }

            private int Sc(float v) { return (int)Math.Round(v * _s); }
            protected override bool ShowWithoutActivation { get { return _isSub; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED;
                    if (_isSub) cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE;
                    return cp;
                }
            }

            public void ShowAt(Point screenPt)
            {
                Rectangle mon = Screen.FromPoint(screenPt).Bounds;
                int margin = Sc(6);
                int x = screenPt.X;
                int y = screenPt.Y;
                if (x + Width > mon.Right - margin) x = screenPt.X - Width;
                if (y + Height > mon.Bottom - margin) y = screenPt.Y - Height;
                if (x < mon.Left + margin) x = mon.Left + margin;
                if (y < mon.Top + margin) y = mon.Top + margin;
                Location = new Point(x, y);
                Show();
                NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, x, y, Width, Height,
                    _isSub ? (NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE) : NativeMethods.SWP_SHOWWINDOW);
                if (!_isSub) Activate();
                RenderLayered();
            }

            public void ShowSubAt(Rectangle anchorItemScreen)
            {
                Rectangle mon = Screen.FromRectangle(anchorItemScreen).Bounds;
                int margin = Sc(6);
                int gap = Sc(3);
                int x = anchorItemScreen.Right + gap;
                if (x + Width > mon.Right - margin) x = anchorItemScreen.Left - Width - gap;
                int y = anchorItemScreen.Top - _padY;
                if (y + Height > mon.Bottom - margin) y = mon.Bottom - margin - Height;
                if (y < mon.Top + margin) y = mon.Top + margin;
                Location = new Point(x, y);
                Show();
                NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, x, y, Width, Height,
                    NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE);
                RenderLayered();
            }

            private void RenderLayered()
            {
                IconHelper.UpdateLayeredRoundedPanel(this, Sc(8),
                    Color.FromArgb(255, 34, 35, 40),
                    CaptureOverlayForm.PanelBorderColor,
                    DrawMenuContent);
            }

            private void CloseSubMenu()
            {
                if (_subMenu != null)
                {
                    PinContextMenuForm sm = _subMenu;
                    _subMenu = null;
                    _openSubIdx = -1;
                    if (!sm.IsDisposed) { sm.Close(); sm.Dispose(); }
                }
            }

            public void CloseAll()
            {
                if (_closingTree) return;
                _closingTree = true;
                CloseSubMenu();
                if (_parent != null && !_parent._closingTree)
                {
                    _parent.CloseAll();
                    return;
                }
                if (!IsDisposed) Close();
                if (_onClosed != null) _onClosed();
            }

            private int HitTestItem(Point pt)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (!_items[i].IsSeparator && _items[i].Bounds.Contains(pt)) return i;
                }
                return -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int idx = HitTestItem(e.Location);
                if (idx != _hoverIdx)
                {
                    _hoverIdx = idx;
                    if (idx >= 0 && _items[idx].Enabled && _items[idx].SubItems != null && _items[idx].SubItems.Count > 0)
                    {
                        if (_openSubIdx != idx)
                        {
                            CloseSubMenu();
                            _openSubIdx = idx;
                            _openingSub = true;
                            try
                            {
                                _subMenu = new PinContextMenuForm(_items[idx].SubItems, _s, TopMost, _onClosed, this);
                                _subMenu.ShowSubAt(RectangleToScreen(_items[idx].Bounds));
                            }
                            finally
                            {
                                _openingSub = false;
                            }
                        }
                    }
                    else
                    {
                        CloseSubMenu();
                    }
                    Cursor = (idx >= 0 && _items[idx].Enabled) ? Cursors.Hand : Cursors.Default;
                    RenderLayered();
                }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (_subMenu != null && !_subMenu.IsDisposed && _subMenu.Bounds.Contains(Cursor.Position)) return;
                if (_hoverIdx != -1 && _openSubIdx < 0)
                {
                    _hoverIdx = -1;
                    RenderLayered();
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) { CloseAll(); return; }
                int idx = HitTestItem(e.Location);
                if (idx < 0) return;
                PinMenuItemDef it = _items[idx];
                if (!it.Enabled) return;
                if (it.SubItems != null && it.SubItems.Count > 0) return;
                Action act = it.OnClick;
                CloseAll();
                if (act != null) act();
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Escape) CloseAll();
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                if (_closingTree || _openingSub || _isSub) return;
                if (_subMenu != null && !_subMenu.IsDisposed && _subMenu.Bounds.Contains(Cursor.Position)) return;
                CloseAll();
            }

            private void DrawMenuContent(Graphics g)
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                for (int i = 0; i < _items.Count; i++)
                {
                    PinMenuItemDef it = _items[i];
                    Rectangle r = it.Bounds;
                    if (it.IsSeparator)
                    {
                        int ly = r.Y + r.Height / 2;
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                        {
                            g.FillRectangle(sb, r.X + Sc(8), ly, r.Width - Sc(16), Math.Max(1, Sc(1) > 1 ? 1 : 1));
                        }
                        continue;
                    }

                    bool isHover = (i == _hoverIdx || i == _openSubIdx) && it.Enabled;
                    if (isHover)
                    {
                        Color hBg = it.IsDanger
                            ? Color.FromArgb(228, 224, 62, 74)
                            : Color.FromArgb(56, 58, 66);
                        using (GraphicsPath hp = IconHelper.RoundedRect(r, Sc(5)))
                        using (SolidBrush hb = new SolidBrush(hBg))
                        {
                            g.FillPath(hb, hp);
                        }
                    }

                    Color fgColor = !it.Enabled
                        ? Color.FromArgb(110, 114, 122)
                        : (it.IsDanger
                            ? (isHover ? Color.White : Color.FromArgb(245, 98, 106))
                            : (isHover ? Color.White : Color.FromArgb(232, 236, 242)));

                    // 左侧统一 4× 超采样图标或勾选对号
                    float iconCx = r.X + Sc(14);
                    float iconCy = r.Y + r.Height / 2f;
                    if (it.Checked)
                    {
                        Color ckColor = isHover ? Color.White : CaptureOverlayForm.QqBlue;
                        IconHelper.DrawCrispIcon(g, "ok", iconCx, iconCy, Math.Max(14, Sc(14)), ckColor, _s * 0.85f);
                    }
                    else if (!string.IsNullOrEmpty(it.IconId))
                    {
                        IconHelper.DrawCrispIcon(g, it.IconId, iconCx, iconCy, Math.Max(18, Sc(18)), fgColor, _s * 0.82f);
                    }

                    // 菜单文案
                    float textX = r.X + (_isSub ? Sc(26) : Sc(30));
                    SizeF tsz = g.MeasureString(it.Text ?? "", _fontText);
                    using (SolidBrush tb = new SolidBrush(fgColor))
                    {
                        g.DrawString(it.Text ?? "", _fontText, tb, textX, r.Y + (r.Height - tsz.Height) / 2f + 0.5f);
                    }

                    // 右侧快捷键提示或子菜单箭头
                    if (it.SubItems != null && it.SubItems.Count > 0)
                    {
                        float ax = r.Right - Sc(10);
                        float ay = r.Y + r.Height / 2f;
                        float u = Sc(3.2f);
                        using (Pen ap = new Pen(isHover ? Color.White : Color.FromArgb(156, 162, 174), Math.Max(1.3f, 1.3f * _s)))
                        {
                            ap.StartCap = LineCap.Round;
                            ap.EndCap = LineCap.Round;
                            ap.LineJoin = LineJoin.Round;
                            g.DrawLines(ap, new PointF[]
                            {
                                new PointF(ax - u * 0.5f, ay - u),
                                new PointF(ax + u * 0.5f, ay),
                                new PointF(ax - u * 0.5f, ay + u)
                            });
                        }
                    }
                    else if (!string.IsNullOrEmpty(it.Shortcut))
                    {
                        SizeF ssz = g.MeasureString(it.Shortcut, _fontSub);
                        Color scCol = (isHover && it.IsDanger)
                            ? Color.FromArgb(230, 255, 255, 255)
                            : Color.FromArgb(136, 142, 154);
                        using (SolidBrush sb = new SolidBrush(scCol))
                        {
                            g.DrawString(it.Shortcut, _fontSub, sb,
                                r.Right - Sc(10) - ssz.Width,
                                r.Y + (r.Height - ssz.Height) / 2f + 0.5f);
                        }
                    }
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    CloseSubMenu();
                    if (_fontText != null) _fontText.Dispose();
                    if (_fontSub != null) _fontSub.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        private class BtnSlot
        {
            public string Id;
            public string Tooltip;
            public DrawTool Tool;
            public bool IsSep;
            public Rectangle Bounds;
        }

        /// <summary>
        /// 复用截图工具栏配色与共享图标：矩形 / 椭圆 / 箭头 / 画笔 / 文字 / 马赛克 | 回撤 / 前撤 | 取消 / 确认
        /// </summary>
        private class PinTooltipForm : Form
        {
            private readonly float _s;
            private readonly Font _font;
            private string _text = "";

            public PinTooltipForm(float s)
            {
                _s = s;
                _font = new Font("Microsoft YaHei UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel);
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                Visible = false;
            }

            private int Sc(float v) { return (int)Math.Round(v * _s); }
            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW |
                                  NativeMethods.WS_EX_NOACTIVATE |
                                  NativeMethods.WS_EX_LAYERED |
                                  NativeMethods.WS_EX_TRANSPARENT;
                    return cp;
                }
            }

            public void ShowTip(string text, Rectangle anchorScreen, Rectangle toolbarScreen, Rectangle propScreen, bool topMost)
            {
                if (string.IsNullOrEmpty(text) || IsDisposed)
                {
                    HideTip();
                    return;
                }
                _text = text;
                TopMost = topMost;

                SizeF sz;
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    sz = g.MeasureString(text, _font);
                }
                int tw = (int)Math.Ceiling(sz.Width) + Sc(14);
                int th = Sc(24);
                int gap = Sc(8);
                int margin = Sc(8);

                Rectangle mon = Screen.FromRectangle(toolbarScreen).Bounds;
                bool propAbove = !propScreen.IsEmpty && propScreen.Bottom <= toolbarScreen.Top + 2;
                int ty = propAbove ? (propScreen.Top - th - gap) : (toolbarScreen.Top - th - gap);
                if (ty < mon.Top + margin)
                {
                    bool propBelow = !propScreen.IsEmpty && propScreen.Top >= toolbarScreen.Bottom - 2;
                    ty = (propBelow ? propScreen.Bottom : toolbarScreen.Bottom) + gap;
                }
                int tx = anchorScreen.Left + (anchorScreen.Width - tw) / 2;
                if (tx < mon.Left + margin) tx = mon.Left + margin;
                if (tx + tw > mon.Right - margin) tx = mon.Right - margin - tw;

                Bounds = new Rectangle(tx, ty, tw, th);
                if (!Visible) Show();
                IconHelper.UpdateLayeredRoundedPanel(this, Sc(4),
                    Color.FromArgb(245, 24, 25, 29),
                    CaptureOverlayForm.PanelBorderColor,
                    DrawContent);
            }

            public void HideTip()
            {
                if (!IsDisposed && Visible) Hide();
            }

            private void DrawContent(Graphics g)
            {
                SizeF sz = g.MeasureString(_text, _font);
                using (SolidBrush wb = new SolidBrush(Color.White))
                {
                    g.DrawString(_text, _font, wb,
                        (Width - sz.Width) / 2f,
                        (Height - sz.Height) / 2f + 0.5f);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _font != null) _font.Dispose();
                base.Dispose(disposing);
            }
        }

        private class PinToolbarForm : Form
        {
            private readonly PinForm _owner;
            private readonly float _s;
            private readonly List<BtnSlot> _slots = new List<BtnSlot>();
            private readonly PinTooltipForm _tip;
            private DrawTool _activeTool = DrawTool.None;
            private bool _canUndo = false;
            private bool _canRedo = false;
            private string _hoverId = "";

            public Action<DrawTool> OnToolChanged;
            public Action OnUndo;
            public Action OnRedo;
            public Action OnCancel;
            public Action OnConfirm;

            public PinToolbarForm(PinForm owner, float s)
            {
                _owner = owner;
                _s = s;
                _tip = new PinTooltipForm(s);
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = owner.TopMost;
                DoubleBuffered = true;
                BackColor = Color.FromArgb(CaptureOverlayForm.PanelBgColor.R, CaptureOverlayForm.PanelBgColor.G, CaptureOverlayForm.PanelBgColor.B);

                int h = Sc(40);
                int btnW = Sc(34);
                int btnH = Sc(30);
                int padX = Sc(6);
                int gap = Sc(3);
                int sepW = Sc(13);

                _slots.Add(new BtnSlot { Id = "rect", Tooltip = Lang.T("矩形", "Rectangle"), Tool = DrawTool.Rect });
                _slots.Add(new BtnSlot { Id = "ellipse", Tooltip = Lang.T("椭圆", "Ellipse"), Tool = DrawTool.Ellipse });
                _slots.Add(new BtnSlot { Id = "arrow", Tooltip = Lang.T("箭头", "Arrow"), Tool = DrawTool.Arrow });
                _slots.Add(new BtnSlot { Id = "brush", Tooltip = Lang.T("画笔", "Brush"), Tool = DrawTool.Brush });
                _slots.Add(new BtnSlot { Id = "text", Tooltip = Lang.T("文字", "Text"), Tool = DrawTool.Text });
                _slots.Add(new BtnSlot { Id = "mosaic", Tooltip = Lang.T("马赛克", "Mosaic"), Tool = DrawTool.Mosaic });
                _slots.Add(new BtnSlot { IsSep = true });
                _slots.Add(new BtnSlot { Id = "undo", Tooltip = Lang.T("撤销 (Ctrl+Z)", "Undo (Ctrl+Z)"), Tool = DrawTool.None });
                _slots.Add(new BtnSlot { Id = "redo", Tooltip = Lang.T("重做 (Ctrl+Y)", "Redo (Ctrl+Y)"), Tool = DrawTool.None });
                _slots.Add(new BtnSlot { IsSep = true });
                _slots.Add(new BtnSlot { Id = "cancel", Tooltip = Lang.T("取消 (Esc)", "Cancel (Esc)"), Tool = DrawTool.None });
                _slots.Add(new BtnSlot { Id = "ok", Tooltip = Lang.T("确认 (Enter)", "Done (Enter)"), Tool = DrawTool.None });

                int totalW = padX * 2;
                for (int i = 0; i < _slots.Count; i++)
                {
                    totalW += _slots[i].IsSep ? sepW : (btnW + gap);
                }
                totalW -= gap;

                Size = new Size(totalW, h);

                int cx = padX;
                int cy = (h - btnH) / 2;
                for (int i = 0; i < _slots.Count; i++)
                {
                    BtnSlot sl = _slots[i];
                    if (sl.IsSep)
                    {
                        sl.Bounds = new Rectangle(cx + sepW / 2, Sc(11), Math.Max(1, Sc(1)), h - Sc(22));
                        cx += sepW;
                    }
                    else
                    {
                        sl.Bounds = new Rectangle(cx, cy, btnW, btnH);
                        cx += btnW + gap;
                    }
                }
            }

            private int Sc(float v) { return (int)Math.Round(v * _s); }
            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_LAYERED;
                    return cp;
                }
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                RenderLayered();
            }

            private void RenderLayered()
            {
                IconHelper.UpdateLayeredRoundedPanel(this, Sc(7),
                    CaptureOverlayForm.PanelBgColor,
                    CaptureOverlayForm.PanelBorderColor,
                    DrawToolbarContent);
            }

            public void SetActiveTool(DrawTool t)
            {
                _activeTool = t;
                RenderLayered();
            }

            public void SetHistoryState(bool canUndo, bool canRedo)
            {
                _canUndo = canUndo;
                _canRedo = canRedo;
                RenderLayered();
            }

            public void Reposition(Rectangle ownerBounds, int propBarHeight, PinPropBarForm propBar)
            {
                Rectangle mon = Screen.FromRectangle(ownerBounds).Bounds;
                int gap = Sc(8);
                int margin = Sc(8);
                int extraProp = propBarHeight > 0 ? (propBarHeight + gap) : 0;

                int x = ownerBounds.Left;
                if (x + Width > mon.Right - margin) x = mon.Right - Width - margin;
                if (x < mon.Left + margin) x = mon.Left + margin;

                int y;
                bool placedBelow = true;
                if (ownerBounds.Bottom + gap + Height + extraProp <= mon.Bottom - margin) y = ownerBounds.Bottom + gap;
                else if (ownerBounds.Top - gap - Height - extraProp >= mon.Top + margin) { y = ownerBounds.Top - gap - Height; placedBelow = false; }
                else if (ownerBounds.Bottom + gap + Height <= mon.Bottom - margin) y = ownerBounds.Bottom + gap;
                else if (ownerBounds.Top - gap - Height >= mon.Top + margin) { y = ownerBounds.Top - gap - Height; placedBelow = false; }
                else { y = Math.Min(ownerBounds.Bottom - gap, mon.Bottom - margin) - Height; placedBelow = false; }
                Location = new Point(x, y);

                if (propBar != null && !propBar.IsDisposed && propBarHeight > 0)
                {
                    int px = x;
                    if (px + propBar.Width > mon.Right - margin) px = mon.Right - propBar.Width - margin;
                    if (px < mon.Left + margin) px = mon.Left + margin;

                    bool canBelow = (Bottom + gap + propBar.Height <= mon.Bottom - margin);
                    bool canAbove = (Top - gap - propBar.Height >= mon.Top + margin);
                    int py = placedBelow
                        ? (canBelow ? (Bottom + gap) : (Top - gap - propBar.Height))
                        : (canAbove ? (Top - gap - propBar.Height) : (Bottom + gap));
                    py = Math.Max(mon.Top + margin, Math.Min(mon.Bottom - margin - propBar.Height, py));
                    propBar.Location = new Point(px, py);
                }
            }

            private BtnSlot HitTest(Point pt)
            {
                for (int i = 0; i < _slots.Count; i++)
                {
                    if (!_slots[i].IsSep && _slots[i].Bounds.Contains(pt)) return _slots[i];
                }
                return null;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                BtnSlot hit = HitTest(e.Location);
                string next = hit != null ? hit.Id : "";
                bool disabled = (next == "undo" && !_canUndo) || (next == "redo" && !_canRedo);
                if (next != _hoverId)
                {
                    _hoverId = next;
                    Cursor = (string.IsNullOrEmpty(_hoverId) || disabled) ? Cursors.Default : Cursors.Hand;
                    if (hit != null && !string.IsNullOrEmpty(hit.Tooltip))
                    {
                        Rectangle anchorScreen = RectangleToScreen(hit.Bounds);
                        Rectangle propScreen = (_owner._propBar != null && !_owner._propBar.IsDisposed && _owner._propBar.Visible)
                            ? _owner._propBar.Bounds : Rectangle.Empty;
                        _tip.ShowTip(hit.Tooltip, anchorScreen, Bounds, propScreen, TopMost);
                    }
                    else
                    {
                        _tip.HideTip();
                    }
                    RenderLayered();
                }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _tip.HideTip();
                if (!string.IsNullOrEmpty(_hoverId))
                {
                    _hoverId = "";
                    Cursor = Cursors.Default;
                    RenderLayered();
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                BtnSlot hit = HitTest(e.Location);
                if (hit == null) return;
                _tip.HideTip();
                if (hit.Id == "undo") { if (_canUndo && OnUndo != null) OnUndo(); }
                else if (hit.Id == "redo") { if (_canRedo && OnRedo != null) OnRedo(); }
                else if (hit.Id == "cancel") { if (OnCancel != null) OnCancel(); }
                else if (hit.Id == "ok") { if (OnConfirm != null) OnConfirm(); }
                else
                {
                    _activeTool = (_activeTool == hit.Tool) ? DrawTool.None : hit.Tool;
                    if (OnToolChanged != null) OnToolChanged(_activeTool);
                    RenderLayered();
                }
            }

            private void DrawToolbarContent(Graphics g)
            {
                using (SolidBrush sepB = new SolidBrush(CaptureOverlayForm.SepColor))
                using (SolidBrush hoverB = new SolidBrush(CaptureOverlayForm.HoverBtnBgColor))
                using (SolidBrush activeB = new SolidBrush(CaptureOverlayForm.ActiveBtnBgColor))
                {
                    for (int i = 0; i < _slots.Count; i++)
                    {
                        BtnSlot sl = _slots[i];
                        if (sl.IsSep) { g.FillRectangle(sepB, sl.Bounds); continue; }
                        bool isActive = (sl.Tool != DrawTool.None && _activeTool == sl.Tool);
                        bool isHover = (_hoverId == sl.Id);
                        bool disabled = (sl.Id == "undo" && !_canUndo) || (sl.Id == "redo" && !_canRedo);
                        if (isActive)
                        {
                            using (GraphicsPath hp = IconHelper.RoundedRect(sl.Bounds, Sc(5)))
                                g.FillPath(activeB, hp);
                        }
                        else if (isHover && !disabled)
                        {
                            using (GraphicsPath hp = IconHelper.RoundedRect(sl.Bounds, Sc(5)))
                                g.FillPath(hoverB, hp);
                        }

                        Color ic = disabled ? CaptureOverlayForm.IconDisabledColor : (isActive ? Color.White : CaptureOverlayForm.IconColor);
                        if (sl.Id == "ok") ic = CaptureOverlayForm.QqGreen;
                        else if (sl.Id == "cancel") ic = CaptureOverlayForm.QqRed;
                        CaptureOverlayForm.DrawToolbarIconShared(g, sl.Id, sl.Bounds, ic, _s);
                    }
                }
            }

            protected override void OnVisibleChanged(EventArgs e)
            {
                base.OnVisibleChanged(e);
                if (!Visible && _tip != null) _tip.HideTip();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _tip != null) { _tip.HideTip(); _tip.Dispose(); }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// 复用截图工具栏风格的二级属性栏（粗细 / 字号 / 大小 滑块 + 8 色调色板）
        /// </summary>
        private class PinPropBarForm : Form
        {
            private readonly PinForm _owner;
            private readonly float _s;
            private readonly Font _fontLbl;
            private string _label = "粗细";
            private float _minV = 1f, _maxV = 16f, _curV = 3f;
            private Color _color = CaptureOverlayForm.Palette[0];
            private Rectangle _trackRect;
            private readonly List<Rectangle> _colorRects = new List<Rectangle>();
            private int _hoverColorIdx = -1;
            private bool _draggingSlider = false;
            private bool _sliderPushedUndo = false;

            public Action<float> OnValueChanged;
            public Action<Color> OnColorChanged;

            public PinPropBarForm(PinForm owner, float s)
            {
                _owner = owner;
                _s = s;
                _fontLbl = new Font("Microsoft YaHei UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = owner.TopMost;
                DoubleBuffered = true;
                BackColor = Color.FromArgb(CaptureOverlayForm.PanelBgColor.R, CaptureOverlayForm.PanelBgColor.G, CaptureOverlayForm.PanelBgColor.B);

                int h = Sc(36);
                int trackW = Sc(86);
                int colSz = Sc(16);
                int colGap = Sc(6);
                int count = CaptureOverlayForm.Palette.Length;
                int w = Sc(46) + trackW + Sc(40) + count * colSz + (count - 1) * colGap + Sc(12);

                Size = new Size(w, h);

                _trackRect = new Rectangle(Sc(46), (h - Sc(16)) / 2, trackW, Sc(16));
                int cbx = _trackRect.Right + Sc(40);
                int cby = (h - colSz) / 2;
                for (int i = 0; i < count; i++)
                {
                    _colorRects.Add(new Rectangle(cbx, cby, colSz, colSz));
                    cbx += colSz + colGap;
                }
            }

            private int Sc(float v) { return (int)Math.Round(v * _s); }
            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_LAYERED;
                    return cp;
                }
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                RenderLayered();
            }

            private void RenderLayered()
            {
                IconHelper.UpdateLayeredRoundedPanel(this, Sc(7),
                    CaptureOverlayForm.PanelBgColor,
                    CaptureOverlayForm.PanelBorderColor,
                    DrawPropContent);
            }

            public void Configure(string label, float minV, float maxV, float curV, Color col)
            {
                _label = label;
                _minV = minV;
                _maxV = maxV;
                _curV = Math.Max(minV, Math.Min(maxV, curV));
                _color = col;
                RenderLayered();
            }

            private void UpdateSliderFromX(int x)
            {
                if (!_sliderPushedUndo && _owner._selectedAnnIndex >= 0 && !_owner._isEditingText)
                {
                    _owner.PushUndoSnapshot();
                    _sliderPushedUndo = true;
                }
                float ratio = (x - _trackRect.X) / (float)_trackRect.Width;
                ratio = Math.Max(0f, Math.Min(1f, ratio));
                _curV = (float)Math.Round(_minV + ratio * (_maxV - _minV));
                if (OnValueChanged != null) OnValueChanged(_curV);
                RenderLayered();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                if (Rectangle.Inflate(_trackRect, Sc(4), Sc(4)).Contains(e.Location))
                {
                    _draggingSlider = true;
                    _sliderPushedUndo = false;
                    UpdateSliderFromX(e.X);
                    return;
                }
                for (int i = 0; i < _colorRects.Count; i++)
                {
                    if (Rectangle.Inflate(_colorRects[i], Sc(3), Sc(3)).Contains(e.Location))
                    {
                        _color = CaptureOverlayForm.Palette[i];
                        if (OnColorChanged != null) OnColorChanged(_color);
                        RenderLayered();
                        return;
                    }
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_draggingSlider)
                {
                    UpdateSliderFromX(e.X);
                    return;
                }
                int nh = -1;
                for (int i = 0; i < _colorRects.Count; i++)
                {
                    if (Rectangle.Inflate(_colorRects[i], Sc(3), Sc(3)).Contains(e.Location)) { nh = i; break; }
                }
                if (nh != _hoverColorIdx)
                {
                    _hoverColorIdx = nh;
                    Cursor = (_hoverColorIdx >= 0 || _trackRect.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
                    RenderLayered();
                }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                _draggingSlider = false;
                _sliderPushedUndo = false;
            }

            private void DrawPropContent(Graphics g)
            {
                SizeF lsz = g.MeasureString(_label, _fontLbl);
                float ty = (Height - lsz.Height) / 2f + 0.5f;
                using (SolidBrush txtB = new SolidBrush(Color.FromArgb(236, 238, 242)))
                using (SolidBrush dimB = new SolidBrush(Color.FromArgb(182, 186, 194)))
                {
                    g.DrawString(_label, _fontLbl, txtB, Sc(12), ty);
                    g.DrawString(((int)Math.Round(_curV)).ToString(), _fontLbl, dimB, _trackRect.Right + Sc(10), ty);
                }

                float ratio = (_maxV > _minV) ? (_curV - _minV) / (_maxV - _minV) : 0f;
                ratio = Math.Max(0f, Math.Min(1f, ratio));
                float th = Math.Max(3f, 3f * _s);
                float cy = _trackRect.Y + _trackRect.Height / 2f;
                RectangleF bg = new RectangleF(_trackRect.X, cy - th / 2f, _trackRect.Width, th);
                using (GraphicsPath gp = IconHelper.RoundedRect(bg, th / 2f))
                using (SolidBrush tb = new SolidBrush(CaptureOverlayForm.TrackBgColor))
                {
                    g.FillPath(tb, gp);
                }
                float fillW = Math.Max(0f, _trackRect.Width * ratio);
                if (fillW > 1f)
                {
                    RectangleF fg = new RectangleF(_trackRect.X, cy - th / 2f, fillW, th);
                    using (GraphicsPath fgp = IconHelper.RoundedRect(fg, th / 2f))
                    using (SolidBrush fb = new SolidBrush(CaptureOverlayForm.QqBlue))
                    {
                        g.FillPath(fb, fgp);
                    }
                }
                float kd = 11f * _s;
                float kx = _trackRect.X + fillW - kd / 2f;
                g.FillEllipse(Brushes.White, kx, cy - kd / 2f, kd, kd);

                using (SolidBrush sepB = new SolidBrush(CaptureOverlayForm.SepColor))
                {
                    g.FillRectangle(sepB, _trackRect.Right + Sc(32), Sc(10), Math.Max(1, Sc(1)), Height - Sc(20));
                }

                for (int i = 0; i < _colorRects.Count; i++)
                {
                    Rectangle r = _colorRects[i];
                    bool selected = (CaptureOverlayForm.Palette[i].ToArgb() == _color.ToArgb());
                    using (SolidBrush cb = new SolidBrush(CaptureOverlayForm.Palette[i]))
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

            protected override void Dispose(bool disposing)
            {
                if (disposing && _fontLbl != null) _fontLbl.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
