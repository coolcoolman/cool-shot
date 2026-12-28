# Cool Snapshot Usage Guide (English)

[Back to README](../README.en.md) | [中文使用文档](./USAGE.zh-CN.md)

---

## 1. Launch & System Tray

1. Run `截图工具.exe`. It runs quietly in the Windows **system tray** (single-instance protected).
2. **Left-click tray icon**: start capturing immediately.
3. **Right-click tray icon**: open the tray menu:
   - **Capture Now** (displays current hotkey or conflict state)
   - **Delay Capture (3s)** (great for menus and tooltips)
   - **Close All Pins** (shown only when pin windows exist)
   - **Hotkey Settings...** (includes a live **`中 | EN`** toggle pill in the top bar)
   - **Language (语言)** → `简体中文` / `English` (applies immediately and saves to `config.ini`)
   - **Launch at Startup**
   - **Exit**

---

## 2. Global Hotkey & Conflict Handling

- Default global hotkey: **`Ctrl + Alt + A`**.
- If another application (such as QQ) already occupies the shortcut, a tray balloon notifies you.
- Right-click the tray icon → **Hotkey Settings...**, press your new combination (`Ctrl / Alt / Shift` + key, or standalone `F1~F12`), and click **Save & Apply**. Settings persist in `%AppData%\SnapShot\config.ini`.
- If the new combination is also occupied, the previous shortcut is restored and you are prompted to pick another.

---

## 3. Selection & Color Picker

After entering capture mode (using the clean default arrow cursor):

- **Smart Window Detection**: hover over any visible window to highlight it; **left-click** to select the entire window.
- **Free Drag Selection**: press and drag to draw a custom region (dragging past `3px` clears the hovered candidate window cleanly to prevent conflict).
- **Magnifier & Color Picker**: displays live coordinates and pixel color; press **`C`** to copy the `#RRGGBB` hex value.
- **Adjusting Selection**:
  - Drag any of the 8 white circular handles or borders to resize;
  - When no annotations exist, drag inside the selection to move it;
  - Arrow keys nudge by `1px`; `Shift + Arrow` nudges by `10px`.
- **Size Badge & Export Controls**: when the selection is wide enough, the top-left badge displays live **`W * H`**, **Corner Radius slider (`0~32`)**, and **Shadow toggle**.
- **Adaptive Toolbar**: defaults to bottom-right of the selection; flips above or tucks inside when near screen edges, while the size badge automatically moves out of the way so buttons are never covered. Drag the **`⋮⋮` grip** on the left to reposition the toolbar anywhere.

---

## 4. Annotations & Secondary Editing

| Tool | Behavior |
|---|---|
| Rectangle / Ellipse | Drag to draw; hold **`Shift`** for a square / circle |
| Arrow | Drag to draw a tapered arrow |
| Brush | Freehand smooth rounded stroke |
| Mosaic | Drag to pixelate sensitive areas; adjust block size via slider |
| Text | Click blank space to insert a **transparent box with matching border and centered colored caret**; click outside to commit |

### Selecting, Moving, Resizing & Re-editing
- Newly drawn items do not auto-show handles, keeping the canvas clean.
- **Hover** over an annotation border or text (`SizeAll` cursor) and drag to move it.
- **Click** an annotation border or text to select it and show resize handles (8 for rect/ellipse, 2 for arrow, 4 corners for proportional text scaling).
- **Drag the text box border** while editing to reposition it live.
- **Double-click existing text** to re-enter inline transparent editing.
- **Delete**: select an item and press `Delete` / `Backspace`.
- **Color & Size Slider**: change colors or drag the thickness/font-size slider in the property bar. Text size changes automatically clamp inside the safe selection area so they never overlap the bottom toolbar.
- **Undo / Redo**: `Ctrl + Z` / `Ctrl + Y` (or `Ctrl + Shift + Z`), up to `50` snapshot steps.

---

## 5. Export, Pinning, Long Capture & Recording

### Screen Recording (MP4 / GIF)
1. After launching capture, click **`Record`** in the top floating mode bar.
2. Choose your options on the bottom recording toolbar:
   - **Format**: `MP4` (hardware-accelerated H.264 via Windows Media Foundation) or `GIF` (infinite-loop GIF89a with frame-diff bounding box optimization);
   - **Quality**: `SD` (15fps MP4 / 10fps GIF), `HD` (24fps / 15fps), or `Ultra` (30fps / 20fps).
3. Click the blue **`Record`** button to start a smooth **`3 → 2 → 1` circular countdown** inside the region (you can cancel anytime during the countdown).
4. Once recording begins, a `WDA_EXCLUDEFROMCAPTURE`-protected frame and draggable floating HUD appear with timer, **Pause/Resume**, **Cancel**, and **Stop**.
5. Click **`Stop`** to open the **Recording Preview** window (auto-loops MP4 and GIF; MP4 includes Play/Pause and a clickable seek bar):
   - **`Copy`**: copies the MP4/GIF file to the clipboard so you can `Ctrl + V` straight into QQ, WeChat, Discord, or Explorer (stays valid after closing preview);
   - **`Download`**: saves the file to your chosen folder.
   *(Video-only in this zero-dependency build.)*

### Copy, Save & Cancel
- **Finish & Copy**: click green `✓`, press `Enter` / `Ctrl+C`, or double-click inside the selection. Writes both **DIB and PNG** formats to the clipboard.
- **Save to File**: click the Save icon or press `Ctrl+S` (`PNG`, `JPEG`, `BMP`).
- **Cancel**: click red `×` or press `Esc` (if an annotation is selected, the first `Esc` deselects it; right-clicking an unannotated selection returns to window-picking mode).

### Always-on-Top Pin Windows
- Click the Pin icon or press `Ctrl+T` / `Ctrl+P` to float the selection on top of all windows.
- Controls:
  - Drag to move;
  - Mouse wheel to zoom (`20%~500%`, max `4096px`);
  - `Ctrl + Wheel` to adjust opacity (`20%~100%`);
  - Right-click menu: Copy, Save As, Reset 100%, Opacity presets, Always on Top toggle, Close;
  - **Double-click or press `Esc`** to close.

### Scrolling Long Capture
1. Select the scrollable area (at least `40×60` pixels).
2. Click the **Scissors icon** on the toolbar to start long capture:
   - **Manual scroll**: scroll slowly inside the highlighted region and watch the right-side preview update in real time.
   - **Auto-Scroll**: click **自动滚动** to scroll automatically; it stops cleanly at the bottom or when reaching `60,000 px`.
3. Click **Save** to export or **`✓`** to copy to the clipboard. Images taller than `18,000 px` (or if clipboard copy fails) automatically open a PNG save dialog to avoid losing data.

---

## 6. Shortcut Reference

| Shortcut | Action |
|---|---|
| `Ctrl + Alt + A` (default) | Start screenshot capture |
| `C` (before selecting) | Copy `#RRGGBB` hex color at cursor |
| `Shift` (Rect / Ellipse) | Constrain to square / circle |
| `Ctrl + Z` | Undo |
| `Ctrl + Y` / `Ctrl + Shift + Z` | Redo |
| `Ctrl + T` / `Ctrl + P` | Pin selection on top |
| `Ctrl + S` | Save capture to file |
| `Ctrl + C` / `Enter` | Finish and copy to clipboard |
| `Delete` / `Backspace` | Delete selected annotation |
| `Arrows` / `Shift + Arrows` | Nudge by `1px` / `10px` |
| `Esc` | Cancel edit / deselect / exit capture or close pin |
| `Ctrl + Enter` (editing text) | Commit text |

---

## 7. FAQ

**Q: `Ctrl + Alt + A` triggers another app (e.g., QQ) instead of Cool Snapshot.**  
A: Right-click the Cool Snapshot tray icon → **Hotkey Settings...** and assign a different shortcut (such as `Ctrl + Alt + S` or `F1`).

**Q: Why is there no OCR feature?**  
A: Cool Snapshot intentionally focuses on ultra-fast, low-memory screenshot, annotation, pinning, and long-capture workflows with zero external dependencies (~`300 KB`).

**Q: Why does a very tall long capture open a Save dialog instead of copying to the clipboard?**  
A: Windows clipboard limits can fail on ultra-tall bitmaps. Above `18,000 px`, the app safely prompts you to save as lossless `PNG`.

**Q: Where are crash logs stored?**  
A: Any unhandled exception is written to `%AppData%\SnapShot\error.log`.
