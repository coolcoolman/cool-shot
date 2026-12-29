# Cool Shot Development Guide (English)

[Back to README](../README.en.md) | [中文开发文档](./DEVELOPMENT.zh-CN.md)

---

## 1. Tech Stack & Constraints

- **Target Platform**: Windows 10 / 11 (Per-Monitor DPI v2 enabled via `app.manifest`)
- **Language & Compiler**: Built-in `.NET Framework 4.x` `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (**C# 5 syntax**)
  - Important: avoid C# 6+ syntax (`$""`, `?.`, `=>` expression-bodied members, `nameof`, `using var`) so anyone on Windows can build via `build.bat` with zero extra SDKs.
- **Dependencies**: Zero third-party packages. References only `System.dll`, `System.Core.dll`, `System.Drawing.dll`, and `System.Windows.Forms.dll`.

---

## 2. Project Layout

```text
cool-shot/
├── AssemblyInfo.cs           # Assembly metadata
├── Program.cs                # DPI setup, single-instance Mutex, crash logger (%AppData%\SnapShot\error.log)
├── TrayApplicationContext.cs # System tray, global hotkey window, delayed capture, warm-up & lifecycle
├── NativeMethods.cs          # Win32 / GDI / DWM P/Invoke, ScreenRegionCapturer, DIB+PNG clipboard
├── ConfigManager.cs          # %AppData%\SnapShot\config.ini persistence (hotkey/language) & startup toggle
├── Lang.cs                   # Zero-overhead bilingual helper (Lang.T(zh, en))
├── IconHelper.cs             # Embedded app.ico / logo.png loader & rounded-rect path helper
├── Annotation.cs             # Annotation items, font cache, PointF[] reuse, sentinel text measure, mosaic
├── CaptureOverlayForm.cs     # Main overlay, GDI DIB buffers, smart dirty merging, toolbar & transparent textbox
├── LongCaptureForm.cs        # 24bpp scrolling stitcher, incremental thumbnail, WDA-protected HUD & auto-scroll
├── ScreenRecorder.cs         # Zero-dep Media Foundation H.264/MP4 & GIF89a/LZW recorder, 3s countdown & HUD
├── RecordPreviewForm.cs      # Post-recording preview (MP4 WPF MediaElement / GIF loop + Copy/Download)
├── PinForm.cs                # Always-on-top pin window (clamped zoom, opacity, safe closing)
├── HotkeySettingsForm.cs     # Dark DPI-aware keycap hotkey settings dialog
├── app.manifest              # Per-Monitor DPI v2 & Common Controls v6 manifest
├── app.ico / logo.png        # Embedded icon resources
├── build.bat                 # One-click build script (outputs Cool Shot.exe)
├── README.md / README.en.md  # Bilingual homepages
└── docs/                     # Bilingual usage & development docs
```

---

## 3. Architecture Overview

```mermaid
flowchart LR
    A["Program.cs\n(DPI v2 + Single Instance)"] --> B["TrayApplicationContext\n(Tray + Hotkey + WarmUp)"]
    B -->|"180ms silent warm-up"| C["CaptureOverlayForm.WarmUp()"]
    B -->|"Hotkey / Tray Click"| D["CaptureOverlayForm\n(Direct _hdcLight DIB)"]
    D -->|"Finish / Ctrl+C"| E["Clipboard (DIB + PNG)"]
    D -->|"Pin / Ctrl+T"| F["PinForm"]
    D -->|"Scissors Icon"| G["LongCaptureSession\n(ScreenRegionCapturer + 24bpp Stitcher)"]
    G --> E
```

---

## 4. Key Engineering & Performance Highlights

### 4.1 Zero-Duplicate Buffers & Silent Cold-Start Warm-Up
- **Direct screen-to-DIB capture**: `CaptureOverlayForm(virtualBounds, winRects)` calls `BitBlt` straight from `GetDC(IntPtr.Zero)` into `_hdcLight`, avoiding any intermediate `16 MB` `Bitmap` or `_rawPixels` copy.
- **Zero-LOH dimming & nanosecond color picking**:
  - `InitGdiBuffers` darkens rows in parallel (`Parallel.For`) using a `10 KB` per-thread row buffer directly from `_pLightBits` into `_pDarkBits`.
  - `GetPixelFast(x, y)` reads pixels directly with `Marshal.ReadInt32(_pLightBits, offset)`.
- **Silent startup warm-up + gentle working-set trim**:
  - `180 ms` after launch, a hidden `64×64` window (`Opacity = 0` at `-32000, -32000`) pre-warms JIT, GDI+ font tables, and DWM window enumeration (cutting first capture from `796 ms` to `117 ms`).
  - `TrimWorkingSet()` (`SetProcessWorkingSetSize(-1, -1)`) runs after warm-up and after capture exit, keeping idle tray RAM at `~6.4 MB` while preserving hot paths.

### 4.2 Smart Area-Aware Dirty-Rect Merging & 140Hz Pacing
- Naive `MergeRects` collapses 4 corner-touching thin border strips into one giant screen-sized box (`1,546,276 px` for a `1400×900` selection).
- Our area-aware check merges only when `UnionArea <= Area1 + Area2 + 8192`, keeping hollow frames as 4 fast thin strips (`112,704 px`, **92.7%** less work).
- `RequestFlushThrottled()` paces mouse-move flushes at `7 ms` with an `8 ms` trailing timer so 1000Hz mice never flood the UI thread, while `MouseDown` / `MouseUp` flush synchronously at `0 ms`.
- The committed annotation layer (`_hdcBaked`) is a pure GDI Top-Down `DIBSection` blitted with `BitBlt` (`0.48 ms/frame`).

### 4.3 Conflict-Free Hover/Drag & Edge-Safe UI Layout
- Initial `_prevActiveRect` / `_prevBadgeRect` / `_prevBadgeSize` are synced immediately after the constructor's first render to prevent a duplicate full-screen redraw on first mouse move.
- Dragging past `3px` clears `_hoverWinRect` immediately; switching hovered candidate windows repaints both full rectangles to avoid stale interiors.
- `FlushDirty` tracks `activeRect.Size` and extended-badge state so the top-left `W * H` text updates on every single pixel move even when the badge's outer width is unchanged.
- When the toolbar flips above a bottom-edge selection (e.g., taskbar overflow flyout), `ComputeBadgeRect` automatically shifts above the toolbar and `OnMouseDown` prioritizes `TryClickToolbar` → `TryClickPropBar` → `TryClickBadge` so Cancel is never swallowed.

### 4.4 Flicker-Free Transparent TextBox (`TransparentTextBox`)
- Removes `WS_EX_TRANSPARENT` and caches a clean background DIB (`_editBgHdc`) with an aligned `PatternBrush` (`SetBrushOrgEx` in `WM_CTLCOLOREDIT`).
- Shares `TextRenderer` (`NoPadding | NoPrefix`) and sentinel-difference width measurement (`Measure(line + "H") - Measure("H")`) between editing and committed states for zero shift or right-side padding bias.
- Suppresses the native caret (`HideCaret`) and renders a color-matched, vertically centered caret using a `BitBlt` pixel snapshot buffer (`_savedCaretDc`)—zero `Invalidate`/`Update` jitter.
- Caches fonts by integer pixel size in `_fontCache` so dragging the font-size slider never disposes a font in use.

### 4.5 Long-Capture Stitching Engine (`LongImageStitcher`)
- **Zero-allocation capture**: `NativeMethods.ScreenRegionCapturer` reuses a single `hdcMem` + Top-Down `DIBSection`, paired with ping-pong buffer swapping in `TryAppendRawBytes(ref byte[])` (zero `Bitmap` or frame-buffer allocation per tick).
- **Compact memory & incremental preview**: stores `24bpp RGB` rows (up to `60,000 px`) and renders only the visible thumbnail slice via `DrawThumbSlice` (`O(dy)` per frame).
- **Noise rejection & dense refinement**:
  - Treats only *textured and static* top/bottom bands as fixed headers/footers;
  - Ignores right-side scrollbars and the far-left edge during matching;
  - Coarse search (`yStep = 2`) over 3 lower-half high-variance bands followed by fine search (`±4px`) with **`yStep = 1` dense row sampling**, eliminating odd/even parity `±1px` seam drift.
- **Anti-capture protection**: all long-capture HUD forms enable `WDA_EXCLUDEFROMCAPTURE` and blue borders are pushed outward by `gapOut = 2 * dpiScale`.

---

## 5. Measured Benchmarks (`2560×1600 @ 150% DPI`)

| Metric | Before | After |
|---|---:|---:|
| Idle Tray Working Set | `83.9 MB` | **`~6.4 MB`** |
| Peak Capture Working Set | `196.5 MB` | **`85.1 MB`** |
| Active Overlay Managed Heap | `32.4 MB` | **`1.8 MB`** |
| First Capture (after warm-up) | `796.6 ms` | **`117.0 ms`** |
| Warm Capture | `136.2 ms` | **`80.5 ms`** |
| Rapid Drag (`1400×900`) | `1,546,276 px` | **`112,704 px` (`1.20 ms/frame`)** |
| Baked Layer Dirty Flush | — | **`0.48 ms/frame`** |
| 2000-pt Brush Drag Render | `6.52 ms/frame` | **`2.36 ms/frame`** |
| Long Stitcher Zero-Alloc (120 frames) | — | **`1.19 ms/frame` (`diff = 0`)** |

---

## 6. Build & Debugging

### Build
```bat
build.bat
```
Or directly via `csc.exe`:
```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu /utf8output `
  /win32manifest:app.manifest /win32icon:app.ico /resource:app.ico,app.ico /resource:logo.png,logo.png `
  /out:Cool Shot.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  AssemblyInfo.cs Program.cs NativeMethods.cs ConfigManager.cs IconHelper.cs Annotation.cs CaptureOverlayForm.cs LongCaptureForm.cs PinForm.cs HotkeySettingsForm.cs TrayApplicationContext.cs
```

### Troubleshooting
- Unhandled runtime exceptions append to `%AppData%\SnapShot\error.log`.
- In automated UI harnesses, redirect `Application.ThreadException` to a file so WinForms does not show a blocking modal dialog.

---

## 7. Contributing

1. Fork this repository and create a branch (`git checkout -b feat/your-feature`).
2. Keep code **C# 5 compatible** with zero third-party dependencies, and always dispose GDI handles (`DC`, `HBITMAP`, `HBRUSH`, `Region`, `Font`).
3. Include before/after benchmarks when changing hot rendering or stitching paths.
4. Open a Pull Request describing your changes and verification scope.
