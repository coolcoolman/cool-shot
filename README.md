<div align="center">
  <img src="docs/logo.png" width="88" height="88" alt="Cool Shot Logo" />
  <h1>Cool Shot（截图工具）</h1>
  <p>轻量、极速、零第三方依赖的 Windows 原生深色风格截图、长截图、录屏与钉图工具</p>
  <p>
    <strong>简体中文</strong> | <a href="./README.en.md">English</a>
  </p>
  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D4?style=flat-square" alt="Windows" />
    <img src="https://img.shields.io/badge/.NET%20Framework-4.x%20(csc.exe)-512BD4?style=flat-square" alt=".NET Framework" />
    <img src="https://img.shields.io/badge/License-MIT-green?style=flat-square" alt="MIT License" />
    <img src="https://img.shields.io/badge/Dependencies-Zero-brightgreen?style=flat-square" alt="Zero Dependencies" />
  </p>
</div>

---

## 项目简介

**Cool Shot（截图工具）** 是一个从零打造的独立 Windows 桌面截图与录屏工具（约 `530 KB` 单文件 `.exe`），采用深色极简视觉风格与原生 GDI `DIBSection` 高速渲染管线，内置 `.NET Framework 4.x` 系统编译器即可一键构建，无需任何第三方 NuGet 包或外部运行时。

> 本项目聚焦流畅跟手的核心截图体验（**不包含 OCR 功能**），所有代码与矢量图标均为原创实现，不包含任何第三方私有二进制资源。

## 核心特性

- **极速响应与超低内存**
  - 启动后静默预热 JIT 与 GDI+ 管线，首次呼出从 `796 ms` 降至 `117 ms`，后续热启动约 `80 ms`。
  - 原生 `DIBSection` + `BitBlt` + 智能面积感知脏矩形合并，拖拽 `1400×900` 选区仅约 **`1.20 ms/帧`**（重绘像素减少 **92.7%**）。
  - 直采屏幕零重复 `16 MB` 副本 + 温和冷页整理，托盘空闲工作集仅 **`~6.4 MB`**，截图态托管堆仅 **`~1.8 MB`**。
- **智能框选与高分屏适配**
  - 完整 Per-Monitor DPI v2 感知，在高分屏（如 `150% / 200%`）下锐利清晰。
  - 自动枚举可见窗口矩形（过滤 DWM 隐身/Cloaked 窗与无边框阴影），支持单击秒选窗口与自由框选。
  - 实时放大镜（坐标 / 色值 / 按 `C` 复制 Hex 色号）、实时左上角 `W * H` 尺寸徽章。
- **深色极简工具栏与自适应布局**
  - 工具栏默认右对齐选区右下角，空间不足自动翻转至上方或收进选区内部（并自动避让防止重叠遮挡取消按钮）。
  - 左侧抓手图标 `⋮⋮` 支持自由拖动工具栏。
- **丰富的标注与撤销/重做**
  - 支持 **矩形、椭圆、箭头、画笔、马赛克、文本** 六大工具，色板 + 粗细/字号滑块实时调节。
  - 单击已有标注显示控制点支持拖动位置与缩放尺寸；双击文本原地进入**零闪烁真透明二次编辑框**（`PatternBrush` + 像素快照自绘同色光标，垂直居中无抖动）。
  - 支持最多 `50` 步快照式撤销（`Ctrl+Z`）/ 重做（`Ctrl+Y`）及 `Delete` 删除。
- **圆角与透明阴影导出**
  - 选区尺寸栏集成 **圆角滑块（`0~32`）** 与 **阴影开关**，导出 PNG / 贴图 / 剪贴板（DIB + PNG 双格式）。
- **超长截图（滚动拼接）**
  - 剪刀图标一键进入长截图，支持手动滚动与 **自动滚动**（可随时停止）。
  - 内部 `24bpp RGB` 行缓冲最大支持 **`60,000 px`**，增量缩略图 `O(dy)` 实时预览。
  - 启用 `WDA_EXCLUDEFROMCAPTURE` 反截屏保护与边框外推双保险，彻底杜绝蓝色边框误抓进长截图。
  - 逐行精搜 `SAD` 匹配算法（消除隔行采样 `±1px` 奇偶盲区），实测 120 帧 `21,954 px` 零像素误差。
- **屏幕录制（MP4 / GIF，零外部依赖）**
  - 呼出时顶部模式栏支持 **截图 / 录屏 / 长截图** 自由切换，选中区域后自动隐藏顶部栏；支持导出 **MP4** 与 **GIF**，统一提供 **`24 / 30 / 60 fps`** 三档帧率与清晰度。
  - **支持音频录制（MP4）**：可独立开启或静音 **系统声音** 与 **麦克风**（自动混音封装 AAC 音轨），录制中支持暂停/继续、取消、停止及实时鼠标光标。
  - 录制完成后自动弹出预览窗，支持画面与声音同步播放/暂停、进度跳转、**复制** 与 **下载**。
- **钉在桌面（支持标注编辑）**
  - 一键将截图钉在桌面最上层（`Ctrl+T` / `Ctrl+P`），支持拖动、滚轮锚定左上角缩放（左上角显示实时比例）、`Ctrl+滚轮` 调透明度。
  - 悬停右上角提供编辑与关闭按钮，进入编辑态复用截图工具栏（矩形/椭圆/箭头/画笔/文字/马赛克、撤销/重做、二级属性栏与同款 Tooltip），并内置深色圆角右键菜单。
- **系统托盘常驻与全局热键**
  - 默认 `Ctrl + Alt + A`，支持自定义热键（冲突检测并弹窗引导改键）、延迟 3 秒截图、开机自启。
- **内置中英双语界面**
  - 托盘右键菜单 **语言 (Language)** 及设置窗右上角 **`中 | EN`** 胶囊按钮支持即时切换简体中文 / English，并自动持久化保存。

## 下载与快速开始

### 直接下载成品（推荐）
前往 [GitHub Releases](https://github.com/coolcoolman/cool-shot/releases/latest) 下载 `Cool Shot.exe`（约 `530 KB`，免安装绿色单文件，双击即用）。

### 环境要求
- Windows 10 / 11（64 位推荐）
- 系统自带 `.NET Framework 4.x`（Windows 10/11 默认已预装）

### 一键编译

```bat
git clone https://github.com/coolcoolman/cool-shot.git
cd cool-shot
build.bat
```

编译成功后将生成 `Cool Shot.exe`（约 `530 KB`），双击即可驻留系统托盘。

## 文档导航

| 文档 | 说明 |
|---|---|
| [使用文档（中文）](./docs/USAGE.zh-CN.md) | 快捷键、标注交互、长截图、贴图与常见问题 |
| [Usage Guide (English)](./docs/USAGE.en.md) | Shortcuts, annotations, long capture, pinning & FAQ |
| [开发文档（中文）](./docs/DEVELOPMENT.zh-CN.md) | 架构设计、GDI 性能优化、拼接算法、构建与贡献 |
| [Development Guide (English)](./docs/DEVELOPMENT.en.md) | Architecture, GDI perf, stitching algorithm, build & contributing |

## 实测性能概览（`2560×1600 @ 150% DPI`）

| 指标 | 实测值 |
|---|---|
| 托盘空闲工作集 | `~6.4 MB` |
| 截图态托管堆 | `~1.8 MB` |
| 预热后首次截图呼出 | `~117 ms` |
| 后续热启动截图呼出 | `~80.5 ms` |
| 拖拽选区帧耗时（`1400×900`） | `1.20 ms/帧` |
| 烘焙层脏区刷新 | `0.48 ms/帧` |
| 长截图零分配拼接（120 帧） | `1.19 ms/帧`（`diff = 0`） |

## 开源协议

本项目基于 [MIT License](./LICENSE) 开源。
