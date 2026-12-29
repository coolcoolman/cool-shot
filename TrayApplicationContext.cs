using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SnapShot
{
    internal class TrayApplicationContext : ApplicationContext
    {
        private const int HOTKEY_ID = 9001;

        private class HotkeyWindow : NativeWindow, IDisposable
        {
            public Action OnHotkeyPressed;

            public HotkeyWindow()
            {
                CreateHandle(new CreateParams());
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
                {
                    if (OnHotkeyPressed != null) OnHotkeyPressed();
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero)
                {
                    DestroyHandle();
                }
            }
        }

        private readonly Icon _appIcon;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _trayMenu;
        private readonly ToolStripMenuItem _miCapture;
        private readonly ToolStripMenuItem _miDelay;
        private readonly ToolStripMenuItem _miClosePins;
        private readonly ToolStripMenuItem _miHotkey;
        private readonly ToolStripMenuItem _miLang;
        private readonly ToolStripMenuItem _miLangZh;
        private readonly ToolStripMenuItem _miLangEn;
        private readonly ToolStripMenuItem _miAutoStart;
        private readonly ToolStripMenuItem _miExit;
        private readonly HotkeyWindow _hotkeyWindow;
        private readonly AppConfig _config;
        private readonly Timer _delayTimer;
        private readonly Timer _warmUpTimer;

        private CaptureOverlayForm _activeOverlay = null;
        private LongCaptureSession _activeLongSession = null;
        private ScreenRecordSession _activeRecordSession = null;
        private readonly List<PinForm> _pinForms = new List<PinForm>();
        private Font _boldMenuFont;
        private bool _hotkeyRegistered = false;
        private bool _inSettingsDialog = false;

        public TrayApplicationContext()
        {
            _config = ConfigManager.Load();
            Lang.Set(_config.Language);
            _appIcon = IconHelper.CreateAppIcon();
            _hotkeyWindow = new HotkeyWindow();
            _hotkeyWindow.OnHotkeyPressed = delegate { StartCapture(); };

            _delayTimer = new Timer();
            _delayTimer.Interval = 3000;
            _delayTimer.Tick += delegate
            {
                _delayTimer.Stop();
                StartCapture();
            };

            // 启动后 180ms 静默预热 JIT 与 GDI+ 管线，彻底消除首次快捷键截图卡顿
            _warmUpTimer = new Timer();
            _warmUpTimer.Interval = 180;
            _warmUpTimer.Tick += delegate
            {
                _warmUpTimer.Stop();
                if (_activeOverlay == null && _activeLongSession == null)
                {
                    CaptureOverlayForm.WarmUp();
                    NativeMethods.TrimWorkingSet();
                }
            };
            _warmUpTimer.Start();

            _trayMenu = new ContextMenuStrip();
            _miCapture = new ToolStripMenuItem();
            _boldMenuFont = new Font(_trayMenu.Font, FontStyle.Bold);
            _miCapture.Font = _boldMenuFont;
            _miCapture.Click += delegate { StartCapture(); };
            _trayMenu.Items.Add(_miCapture);

            _miDelay = new ToolStripMenuItem();
            _miDelay.Click += delegate
            {
                SafeShowBalloon(1500, Lang.T("截图工具", "Cool Snapshot"),
                    Lang.T("将在 3 秒后开始截图...", "Capturing in 3 seconds..."), ToolTipIcon.Info);
                _delayTimer.Stop();
                _delayTimer.Start();
            };
            _trayMenu.Items.Add(_miDelay);

            _miClosePins = new ToolStripMenuItem();
            _miClosePins.Visible = false;
            _miClosePins.Click += delegate { CloseAllPins(); };
            _trayMenu.Items.Add(_miClosePins);

            _trayMenu.Items.Add(new ToolStripSeparator());

            _miHotkey = new ToolStripMenuItem();
            _miHotkey.Click += delegate { OpenHotkeySettings(""); };
            _trayMenu.Items.Add(_miHotkey);

            _miLang = new ToolStripMenuItem("语言 / Language");
            _miLangZh = new ToolStripMenuItem("简体中文");
            _miLangZh.Click += delegate { ApplyLanguage("zh", true); };
            _miLangEn = new ToolStripMenuItem("English");
            _miLangEn.Click += delegate { ApplyLanguage("en", true); };
            _miLang.DropDownItems.Add(_miLangZh);
            _miLang.DropDownItems.Add(_miLangEn);
            _trayMenu.Items.Add(_miLang);

            _miAutoStart = new ToolStripMenuItem();
            _miAutoStart.Checked = _config.AutoStart;
            _miAutoStart.CheckOnClick = true;
            _miAutoStart.CheckedChanged += delegate
            {
                _config.AutoStart = _miAutoStart.Checked;
                ConfigManager.SetAutoStart(_config.AutoStart);
            };
            _trayMenu.Items.Add(_miAutoStart);

            _trayMenu.Items.Add(new ToolStripSeparator());

            _miExit = new ToolStripMenuItem();
            _miExit.Click += delegate { ExitApp(); };
            _trayMenu.Items.Add(_miExit);

            _trayMenu.Opening += delegate
            {
                _miClosePins.Visible = (_pinForms.Count > 0);
                _miClosePins.Text = Lang.T("关闭所有贴图 (", "Close All Pins (") + _pinForms.Count.ToString() + ")";
                _miLangZh.Checked = !Lang.IsEn;
                _miLangEn.Checked = Lang.IsEn;
            };

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _appIcon;
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) StartCapture();
            };

            bool ok = RegisterCurrentHotkey();
            UpdateLabels();

            if (ok)
            {
                SafeShowBalloon(2500, Lang.T("截图工具已就绪", "Cool Snapshot Ready"),
                    Lang.T("按 " + _config.GetHotkeyDisplayText() + " 或点击托盘图标开始截图。",
                           "Press " + _config.GetHotkeyDisplayText() + " or click the tray icon to capture."),
                    ToolTipIcon.Info);
            }
            else
            {
                SafeShowBalloon(4000, Lang.T("热键被占用", "Hotkey Conflict"),
                    Lang.T("快捷键 " + _config.GetHotkeyDisplayText() + " 已被其他程序（如 QQ）占用。点击右键“快捷键设置”可更换，或先关闭冲突软件。",
                           "Hotkey " + _config.GetHotkeyDisplayText() + " is already in use. Right-click Settings to change it."),
                    ToolTipIcon.Warning);
            }
        }

        private void ApplyLanguage(string code, bool notify)
        {
            string norm = (!string.IsNullOrEmpty(code) && code.ToLowerInvariant().StartsWith("en")) ? "en" : "zh";
            _config.Language = norm;
            Lang.Set(norm);
            ConfigManager.Save(_config);
            UpdateLabels();
            if (notify)
            {
                SafeShowBalloon(1500, Lang.T("语言已切换", "Language Updated"),
                    Lang.T("已切换为简体中文。", "Switched to English."), ToolTipIcon.Info);
            }
        }

        private bool RegisterCurrentHotkey()
        {
            NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID);
            _hotkeyRegistered = NativeMethods.RegisterHotKey(
                _hotkeyWindow.Handle,
                HOTKEY_ID,
                _config.Modifiers | NativeMethods.MOD_NOREPEAT,
                (uint)_config.Key);
            return _hotkeyRegistered;
        }

        private void UpdateLabels()
        {
            string hk = _config.GetHotkeyDisplayText();
            _miCapture.Text = _hotkeyRegistered
                ? Lang.T("立即截图 (" + hk + ")", "Capture Now (" + hk + ")")
                : Lang.T("立即截图 (热键冲突)", "Capture Now (Hotkey Conflict)");
            _miDelay.Text = Lang.T("延迟 3 秒截图", "Delay Capture (3s)");
            _miHotkey.Text = Lang.T("快捷键设置...", "Hotkey Settings...");
            _miLang.Text = Lang.T("语言 (Language)", "Language (语言)");
            _miLangZh.Checked = !Lang.IsEn;
            _miLangEn.Checked = Lang.IsEn;
            _miAutoStart.Text = Lang.T("开机自动启动", "Launch at Startup");
            _miExit.Text = Lang.T("退出", "Exit");
            _trayIcon.Text = _hotkeyRegistered
                ? (Lang.T("截图工具 - ", "Cool Snapshot - ") + hk)
                : Lang.T("截图工具 (热键被占用)", "Cool Snapshot (Hotkey Conflict)");
        }

        private void SafeShowBalloon(int timeout, string title, string text, ToolTipIcon icon)
        {
            try
            {
                if (_trayIcon != null && _trayIcon.Visible)
                {
                    _trayIcon.ShowBalloonTip(timeout, title, text, icon);
                }
            }
            catch
            {
            }
        }

        private void OpenHotkeySettings(string initialHint)
        {
            if (_inSettingsDialog) return;
            _inSettingsDialog = true;
            try
            {
                string hint = initialHint;
                while (true)
                {
                    if (string.IsNullOrEmpty(hint) && !_hotkeyRegistered)
                    {
                        hint = Lang.T("当前热键 " + _config.GetHotkeyDisplayText() + " 已被其他软件（如 QQ）占用，请更换或关闭冲突软件。",
                                      "Hotkey " + _config.GetHotkeyDisplayText() + " is occupied by another app. Please choose a different one.");
                    }

                    using (HotkeySettingsForm dlg = new HotkeySettingsForm(_config.Modifiers, _config.Key, hint))
                    {
                        dlg.OnLanguageChanged = delegate(string langCode)
                        {
                            ApplyLanguage(langCode, false);
                        };
                        if (dlg.ShowDialog() != DialogResult.OK) break;

                        uint oldMods = _config.Modifiers;
                        Keys oldKey = _config.Key;
                        _config.Modifiers = dlg.SelectedModifiers;
                        _config.Key = dlg.SelectedKey;

                        if (RegisterCurrentHotkey())
                        {
                            ConfigManager.Save(_config);
                            UpdateLabels();
                            SafeShowBalloon(2000, Lang.T("快捷键已更新", "Hotkey Updated"),
                                Lang.T("新截图快捷键：", "New capture hotkey: ") + _config.GetHotkeyDisplayText(), ToolTipIcon.Info);
                            break;
                        }
                        else
                        {
                            string failedText = _config.GetHotkeyDisplayText();
                            _config.Modifiers = oldMods;
                            _config.Key = oldKey;
                            RegisterCurrentHotkey();
                            UpdateLabels();
                            hint = Lang.T("热键 " + failedText + " 也被占用，请尝试其他组合。",
                                          "Hotkey " + failedText + " is also in use. Try another combination.");
                        }
                    }
                }
            }
            finally
            {
                _inSettingsDialog = false;
            }
        }

        private void StartCapture()
        {
            if (_inSettingsDialog) return;
            if (_activeLongSession != null)
            {
                _activeLongSession.Close();
                _activeLongSession = null;
            }
            if (_activeRecordSession != null)
            {
                _activeRecordSession.Close();
                _activeRecordSession = null;
            }
            if (_activeOverlay != null && !_activeOverlay.IsDisposed)
            {
                _activeOverlay.Activate();
                return;
            }

            // 抓取屏幕前先枚举窗口矩形（排除本软件隐藏消息窗）
            HashSet<IntPtr> excludes = new HashSet<IntPtr>();
            excludes.Add(_hotkeyWindow.Handle);

            Rectangle virtualBounds = NativeMethods.GetVirtualScreenBounds();
            if (virtualBounds.Width < 1 || virtualBounds.Height < 1)
            {
                SafeShowBalloon(2500, Lang.T("截图失败", "Capture Failed"),
                    Lang.T("无法读取当前屏幕尺寸，请稍后重试。", "Unable to read screen bounds. Please try again."), ToolTipIcon.Warning);
                return;
            }
            List<Rectangle> winRects = NativeMethods.GetVisibleWindowRects(virtualBounds, excludes);

            _activeOverlay = new CaptureOverlayForm(virtualBounds, winRects);
            _activeOverlay.SetInitialRecordAudio(_config.RecordSystemAudio, _config.RecordMicAudio);
            _activeOverlay.OnRecordAudioChanged = delegate(bool sys, bool mic)
            {
                _config.RecordSystemAudio = sys;
                _config.RecordMicAudio = mic;
                ConfigManager.Save(_config);
            };
            _activeOverlay.OnPinRequested = delegate(Bitmap pinBmp, Point screenLoc)
            {
                ShowPin(pinBmp, screenLoc);
            };
            _activeOverlay.OnCopied = delegate
            {
                SafeShowBalloon(1200, Lang.T("已复制到剪贴板", "Copied to Clipboard"),
                    Lang.T("截图已复制，可直接 Ctrl+V 粘贴。", "Screenshot copied. Press Ctrl+V to paste."), ToolTipIcon.Info);
            };
            _activeOverlay.OnLongCaptureRequested = delegate(Rectangle screenRect, Bitmap firstFrame)
            {
                StartLongSession(screenRect, firstFrame);
            };
            _activeOverlay.OnRecordRequested = delegate(Rectangle screenRect, RecordFormat fmt, RecordQuality qual)
            {
                StartRecordSession(screenRect, fmt, qual);
            };
            _activeOverlay.FormClosed += delegate
            {
                _activeOverlay = null;
                // 截图结束温和释放大尺寸临时页回系统缓存（保持热路径不丢）
                if (_activeLongSession == null && _activeRecordSession == null)
                {
                    GC.Collect(1, GCCollectionMode.Optimized);
                    NativeMethods.TrimWorkingSet();
                }
            };
            _activeOverlay.Show();
        }

        private void StartRecordSession(Rectangle screenRect, RecordFormat fmt, RecordQuality qual)
        {
            if (_activeRecordSession != null)
            {
                _activeRecordSession.Close();
                _activeRecordSession = null;
            }
            ScreenRecordSession session = new ScreenRecordSession(screenRect, fmt, qual);
            session.SetAudioOptions(_config.RecordSystemAudio, _config.RecordMicAudio);
            session.OnCompleted = delegate(string savedPath, RecordFormat rFmt)
            {
                string ext = (rFmt == RecordFormat.Mp4) ? "MP4" : "GIF";
                SafeShowBalloon(2500, Lang.T("录屏已保存", "Recording Saved"),
                    ext + ": " + System.IO.Path.GetFileName(savedPath), ToolTipIcon.Info);
            };
            session.OnClosed = delegate
            {
                _activeRecordSession = null;
            };
            _activeRecordSession = session;
            session.Start();
        }

        private void StartLongSession(Rectangle screenRect, Bitmap firstFrame)
        {
            if (_activeLongSession != null)
            {
                _activeLongSession.Close();
                _activeLongSession = null;
            }
            if (_activeRecordSession != null)
            {
                _activeRecordSession.Close();
                _activeRecordSession = null;
            }
            if (firstFrame == null || firstFrame.Width < 20 || firstFrame.Height < 40)
            {
                if (firstFrame != null) firstFrame.Dispose();
                SafeShowBalloon(2000, Lang.T("长截图未启动", "Long Capture Skipped"),
                    Lang.T("选区尺寸过小或首帧无效。", "Selected region is too small or invalid."), ToolTipIcon.Warning);
                return;
            }
            LongCaptureSession session = new LongCaptureSession(screenRect, firstFrame);
            firstFrame.Dispose();
            session.OnCompleted = delegate(Bitmap fullBmp)
            {
                SafeShowBalloon(1800, Lang.T("长截图已复制", "Long Capture Copied"),
                    Lang.T("已拼接完成（" + fullBmp.Width.ToString() + " × " + fullBmp.Height.ToString() + "），可直接 Ctrl+V 粘贴。",
                           "Stitched (" + fullBmp.Width.ToString() + " × " + fullBmp.Height.ToString() + "). Press Ctrl+V to paste."),
                    ToolTipIcon.Info);
            };
            session.OnClosed = delegate
            {
                _activeLongSession = null;
            };
            _activeLongSession = session;
            session.Start();
        }

        private void ShowPin(Bitmap bmp, Point screenLoc)
        {
            if (bmp == null || bmp.Width < 1 || bmp.Height < 1)
            {
                if (bmp != null) bmp.Dispose();
                return;
            }
            PinForm pin = new PinForm(bmp, screenLoc);
            pin.FormClosed += delegate
            {
                _pinForms.Remove(pin);
            };
            _pinForms.Add(pin);
            pin.Show();
        }

        private void CloseAllPins()
        {
            PinForm[] arr = _pinForms.ToArray();
            for (int i = 0; i < arr.Length; i++)
            {
                if (!arr[i].IsDisposed) arr[i].Close();
            }
            _pinForms.Clear();
        }

        private void ExitApp()
        {
            _delayTimer.Stop();
            if (_activeOverlay != null && !_activeOverlay.IsDisposed)
            {
                _activeOverlay.Close();
                _activeOverlay = null;
            }
            if (_activeLongSession != null)
            {
                _activeLongSession.Close();
                _activeLongSession = null;
            }
            if (_activeRecordSession != null)
            {
                _activeRecordSession.Close();
                _activeRecordSession = null;
            }
            CloseAllPins();
            NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID);
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _hotkeyWindow.Dispose();
            _appIcon.Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_delayTimer != null) _delayTimer.Dispose();
                if (_warmUpTimer != null) _warmUpTimer.Dispose();
                if (_boldMenuFont != null) { _boldMenuFont.Dispose(); _boldMenuFont = null; }
                if (_trayMenu != null) _trayMenu.Dispose();
                if (_trayIcon != null) _trayIcon.Dispose();
                if (_hotkeyWindow != null) _hotkeyWindow.Dispose();
                if (_appIcon != null) _appIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
