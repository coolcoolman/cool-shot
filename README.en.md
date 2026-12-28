<div align="center">
  <img src="logo.png" width="88" height="88" alt="Cool Snapshot Logo" />
  <h1>Cool Snapshot</h1>
  <p>A lightweight, ultra-fast, zero-dependency native Windows screenshot tool with a clean dark UI</p>
  <p>
    <a href="./README.md">简体中文</a> | <strong>English</strong>
  </p>
  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D4?style=flat-square" alt="Windows" />
    <img src="https://img.shields.io/badge/.NET%20Framework-4.x%20(csc.exe)-512BD4?style=flat-square" alt=".NET Framework" />
    <img src="https://img.shields.io/badge/License-MIT-green?style=flat-square" alt="MIT License" />
    <img src="https://img.shields.io/badge/Dependencies-Zero-brightgreen?style=flat-square" alt="Zero Dependencies" />
  </p>
</div>

---

## Overview

**Cool Snapshot** is a standalone native Windows desktop screenshot & screen-recording utility (~`380 KB` single `.exe`) built from scratch with a dark minimalist UI and a high-speed GDI `DIBSection` rendering pipeline. It compiles directly with the built-in `.NET Framework 4.x` `csc.exe` compiler—no NuGet packages or external runtimes required.

> Focused on ultra-responsive core screenshot workflows (**no OCR**). All source code and vector toolbar icons are original implementations with no proprietary third-party binaries.

## Key Features

- **Ultra-Fast & Low Memory**
  - Silent background warm-up after startup cuts cold first-capture time from `796 ms` down to `117 ms` (`~80 ms` warm).
  - Native `DIBSection` + `BitBlt` + smart area-aware dirty-rect merging delivers `~1.20 ms/frame` when dragging a `1400×900` selection (**92.7%** fewer repainted pixels).
  - Direct screen-to-DIB capture eliminates duplicate `16 MB` frame buffers; gentle working-set trimming keeps idle tray RAM around **`~6.4 MB`** and active managed heap around **`~1.8 MB`**.
- **Smart Selection & Per-Monitor DPI v2**
  - Crisp rendering across high-DPI displays (`150% / 200%`).
  - Automatic visible window detection (filters cloaked DWM windows and invisible frames) for one-click window capture or free drag selection.
  - Real-time magnifier (coordinates, RGB/HEX color value, press `C` to copy hex) and real-time `W * H` size badge.
- **Dark Minimalist Adaptive Toolbar**
  - Defaults to bottom-right of the selection; flips above or tucks inside when near screen edges, automatically avoiding badge/button overlap.
  - Draggable via the left grip handle (`⋮⋮`).
- **Annotations, Undo/Redo & Flicker-Free Text Editing**
  - **Rectangle, Ellipse, Arrow, Brush, Mosaic, Text** tools with color palette and thickness/font-size slider.
  - Click existing annotations to drag or resize with crisp handles; double-click text for **flicker-free truly transparent inline editing** (`PatternBrush` + pixel-snapshot custom caret matching the border color, vertically centered with zero jitter).
  - Up to `50` snapshot-based Undo (`Ctrl+Z`) / Redo (`Ctrl+Y`) steps and `Delete` removal.
- **Rounded Corners & Drop-Shadow Export**
  - Built-in corner-radius slider (`0~32`) and shadow toggle; exports dual DIB + PNG formats to the clipboard or saves to PNG/JPEG/BMP.
- **Scrolling Long Capture**
  - One-click scissors icon enters long capture with both manual scrolling and **Auto-Scroll**.
  - Compact `24bpp RGB` row buffer supports up to **`60,000 px`** height with `O(dy)` incremental thumbnail preview.
  - `WDA_EXCLUDEFROMCAPTURE` + outward border offset prevent blue borders from leaking into captured frames.
  - Dense per-row `SAD` refinement eliminates `±1px` odd/even parity drift (verified `120/120` frames, `21,954 px`, `diff = 0`).
- **Screen Recording (MP4 / GIF, Zero Dependencies, Pure Software Pipeline)**
  - Top floating mode bar switches between **Shot / Record / Long / Hide window**; recording bar offers **MP4 (native Windows Media Foundation H.264 software encoding, avoiding GPU MFT crashes)** and **GIF (adaptive 256-color weighted Median Cut + isolated Global/Local palettes + box/area downsampling + Redmean perceptual distance + LZW idle merging)** with custom dark-themed **SD / HD / Ultra** quality presets.
  - **QQ-style minimal 3-second countdown** (`UpdateLayeredWindow` true per-pixel alpha circle `3 → 2 → 1`), floating recording HUD with pulsing timer, **Pause/Resume**, **Cancel**, and **Stop & Save**, protected by `WDA_EXCLUDEFROMCAPTURE`.
  - **Zero-copy high-precision capture**: direct unmanaged pointer transfer for MP4 (eliminating duplicate 16 MB/frame copies), `1ms` timer resolution, adaptive bitrate, wall-clock timestamps, and live cursor overlay (`1080p` throughput up to **`58.7 fps`**).
  - **Recording Preview Window** (pure WinForms + `IMFSourceReader` software decoding, zero WPF): playback/pause, seek bar, **Copy** (centered true-alpha toast *"Copied to clipboard"*), and **Download**. *(Video-only in this zero-dependency build.)*
- **Always-on-Top Pin Windows**
  - Pin screenshots on screen (`Ctrl+T` / `Ctrl+P`) with drag, wheel zoom (clamped to `4096px`), `Ctrl+Wheel` opacity, context menu copy/save, double-click or `Esc` close.
- **System Tray & Global Hotkey**
  - Default `Ctrl + Alt + A`, customizable hotkey with conflict detection, 3-second delayed capture, and launch-at-startup toggle.
- **Built-in Bilingual UI (Chinese / English)**
  - Instant switching via the tray menu **Language (语言)** submenu or the **`中 | EN`** pill toggle in the Settings dialog, persisted automatically.

## Download & Quick Start

### Prebuilt Binary (Recommended)
Download `CoolSnapshot.exe` (~`380 KB`, portable single executable, no installer needed) from [GitHub Releases](https://github.com/coolcoolman/cool-snapshot/releases/latest).

### Requirements
- Windows 10 / 11
- Built-in `.NET Framework 4.x` (preinstalled on Windows 10/11)

### Build from Source

```bat
git clone https://github.com/coolcoolman/cool-snapshot.git
cd cool-snapshot
build.bat
```

This produces `截图工具.exe` (~`380 KB`). Double-click it to launch into the system tray.

## Documentation

| Document | Description |
|---|---|
| [Usage Guide (English)](./docs/USAGE.en.md) | Shortcuts, annotations, long capture, pinning & FAQ |
| [使用文档（中文）](./docs/USAGE.zh-CN.md) | 快捷键、标注交互、长截图、贴图与常见问题 |
| [Development Guide (English)](./docs/DEVELOPMENT.en.md) | Architecture, GDI perf, stitching algorithm, build & contributing |
| [开发文档（中文）](./docs/DEVELOPMENT.zh-CN.md) | 架构设计、GDI 性能优化、拼接算法、构建与贡献 |

## Benchmarks (`2560×1600 @ 150% DPI`)

| Metric | Measured |
|---|---|
| Idle Tray Working Set | `~6.4 MB` |
| Active Overlay Managed Heap | `~1.8 MB` |
| First Capture (after warm-up) | `~117 ms` |
| Subsequent Warm Capture | `~80.5 ms` |
| Rapid Selection Drag (`1400×900`) | `1.20 ms/frame` |
| Baked Layer Dirty Flush | `0.48 ms/frame` |
| Long Stitcher Zero-Alloc (120 frames) | `1.19 ms/frame` (`diff = 0`) |

## License

Released under the [MIT License](./LICENSE).
