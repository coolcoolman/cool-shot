# Cool Shot 开发文档（简体中文）

[返回 README](../README.md) | [English Development Guide](./DEVELOPMENT.en.md)

---

## 1. 技术栈与约束

- **目标平台**：Windows 10 / 11（Per-Monitor DPI v2，通过 `app.manifest` 开启）
- **语言与编译器**：`.NET Framework 4.x` 自带 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（**C# 5 语法**）
  - 注意：请勿使用 C# 6+ 语法（如字符串插值 `$""`、空条件 `?.`、表达式体成员 `=>`、`nameof`、`using var`），以确保无需安装 Visual Studio / .NET SDK 即可直接运行 `build.bat` 编译。
- **依赖项**：零第三方依赖，仅引用系统程序集：`System.dll`、`System.Core.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`。

---

## 2. 目录结构

```text
cool-shot/
├── AssemblyInfo.cs           # 程序集元数据（产品名：Cool Shot）
├── Program.cs                # DPI 初始化、单实例 Mutex、全局异常日志 (%AppData%\SnapShot\error.log)
├── TrayApplicationContext.cs # 系统托盘、全局热键消息窗、延迟截图、预热调度与窗体生命周期
├── NativeMethods.cs          # Win32 / GDI / DWM P/Invoke、ScreenRegionCapturer、剪贴板 DIB+PNG
├── ConfigManager.cs          # %AppData%\SnapShot\config.ini 读写（热键/语言）与注册表开机自启
├── Lang.cs                   # 零开销中英双语本地化 helper（Lang.T(zh, en)）
├── IconHelper.cs             # 嵌入资源加载 app.ico / logo.png 与圆角路径绘制
├── Annotation.cs             # 标注模型、共享字体缓存、点数组复用、哨兵文本测宽、马赛克生成
├── CaptureOverlayForm.cs     # 核心全屏遮罩、GDI 双底片、智能脏区合并、工具栏与零闪烁透明文本框
├── LongCaptureForm.cs        # 24bpp 超长垂直拼接引擎、增量缩略图、反截屏浮窗与自动滚动会话
├── ScreenRecorder.cs         # 零依赖 Media Foundation H.264/MP4 与 GIF89a/LZW 录屏引擎、3 秒倒计时与控制条
├── RecordPreviewForm.cs      # 录屏预览窗（MP4 WPF MediaElement / GIF 动图循环播放 + 复制/下载）
├── PinForm.cs                # 置顶贴图窗（缩放夹紧、透明度、保存与关闭态防崩）
├── HotkeySettingsForm.cs     # 深色圆角 DPI 自适应键帽式快捷键设置窗
├── app.manifest              # Per-Monitor DPI v2 & Common Controls v6 清单
├── app.ico / logo.png        # 嵌入应用图标资源
├── build.bat                 # 一键编译脚本（生成 Cool Shot.exe）
├── README.md / README.en.md  # 中英双语主页
└── docs/                     # 中英使用文档与开发文档
```

---

## 3. 核心架构与交互流程

```mermaid
flowchart LR
    A["Program.cs\n(DPI v2 + 单实例)"] --> B["TrayApplicationContext\n(托盘 + 热键 + 预热)"]
    B -->|"180ms 静默预热"| C["CaptureOverlayForm.WarmUp()"]
    B -->|"热键 / 托盘点击"| D["CaptureOverlayForm\n(直采 _hdcLight DIB)"]
    D -->|"完成 / Ctrl+C"| E["Clipboard (DIB + PNG)"]
    D -->|"贴图 / Ctrl+T"| F["PinForm"]
    D -->|"长截图剪刀图标"| G["LongCaptureSession\n(ScreenRegionCapturer + 24bpp 拼接)"]
    G --> E
```

---

## 4. 关键技术实现与性能优化

### 4.1 零冗余底片与冷启动预热
- **直采屏幕进 DIB**：`CaptureOverlayForm(virtualBounds, winRects)` 直接从 `GetDC(IntPtr.Zero)` `BitBlt` 写入 `_hdcLight` Top-Down `DIBSection`，不再创建中间 `16 MB` `Bitmap` 或 `_rawPixels` 数组。
- **零 LOH 压暗与纳秒级取色**：
  - `InitGdiBuffers` 通过 `Parallel.For` + 每线程 `10 KB` 微小行缓冲从 `_pLightBits` 压暗写入 `_pDarkBits`，彻底消除 `16 MB` `darkPixels` 临时大对象分配。
  - `GetPixelFast(x, y)` 直接调用 `Marshal.ReadInt32(_pLightBits, offset)` 读取像素。
- **启动后台预热 + 温和冷页整理**：
  - 启动 `180 ms` 后在屏幕外 `(-32000, -32000)` 以 `Opacity = 0` 创建 `64×64` 隐藏预热窗提前触发 JIT、GDI+ 字体族加载与 DWM 查询（首次呼出从 `796 ms` 降至 `117 ms`）。
  - 预热与每次截图关闭后调用 `TrimWorkingSet()`（`SetProcessWorkingSetSize(-1, -1)`），将空闲冷页交回系统缓存，托盘常驻工作集稳定在 `~6.4 MB`。

### 4.2 智能面积感知脏矩形合并与 140Hz 节流
- 传统的 `MergeRects` 会把首尾相交的 4 条细边框条带合并为 1 个全屏实心大矩形（`1400×900` 选区需重绘 `1,546,276 px`）。
- 现改为面积感知合并（仅当 `UnionArea <= Area1 + Area2 + 8192` 时合并），4 条边保持独立瘦条绘制（仅 `112,704 px`，减少 **92.7%** 无用像素）。
- 配合 `RequestFlushThrottled()`（`7 ms` 间隔 + `8 ms` 尾帧定时器），避免高回报率鼠标堆积 `WM_MOUSEMOVE`；按下/松手保持 `0 ms` 同步刷新。
- 已提交标注烘焙层 `_hdcBaked` 同样为纯 GDI Top-Down `DIBSection`，重建与脏区输出全程走 `BitBlt`（实测 `0.48 ms/帧`）。

### 4.3 悬停与拖拽零冲突 & UI 自适应避让
- 构造函数完成首帧渲染后立即同步 `_prevActiveRect` / `_prevBadgeRect` / `_prevBadgeSize`，消除首次移动鼠标的重复全屏重绘。
- 拖拽超过 `3px` 立即清空 `_hoverWinRect`；切换不同候选窗口时改为刷完整旧/新矩形，防止明暗残影。
- `FlushDirty` 同时追踪 `activeRect.Size` 与扩展栏状态，确保拖动右边/底边时左上角尺寸数字帧帧实时准确更新。
- 当工具栏因靠近屏幕底边（如折叠托盘区域）翻转到选区上方时，`ComputeBadgeRect` 自动上移避让，且 `OnMouseDown` 优先命中 `TryClickToolbar` → `TryClickPropBar` → `TryClickBadge`，彻底杜绝重叠吞掉取消按钮。

### 4.4 零闪烁真透明文本框 (`TransparentTextBox`)
- 去掉易导致闪烁变透明的 `WS_EX_TRANSPARENT`，开始编辑时一次性预缓存干净背景 `_editBgHdc` 并生成 `PatternBrush`，配合 `SetBrushOrgEx` 在 `WM_CTLCOLOREDIT` 中精确对齐原图。
- 测量与绘制统一采用 `TextRenderer`（`NoPadding | NoPrefix`）+ 哨兵字符差分法（`Measure(line + "H") - Measure("H")`），消除右侧隐式留白与切换抖动。
- `HideCaret` 屏蔽原生黑/白光标，改用 `_savedCaretDc` 像素快照 `BitBlt` 无损保存/还原并自绘与边框同色的垂直居中闪烁光标（零 `Invalidate`/`Update` 抖动）。
- 字体按整数像素大小缓存在 `_fontCache` 中复用，拖动字号滑块绝不 `Dispose` 控件正在使用的 `Font`。

### 4.5 超长截图拼接引擎 (`LongImageStitcher`)
- **零分配抓取**：`NativeMethods.ScreenRegionCapturer` 复用 `hdcMem` 与 Top-Down `DIBSection`，每帧仅一次 `BitBlt + Marshal.Copy`；`TryAppendRawBytes(ref byte[])` 与 `_lastFrameBytes` 乒乓交换，全程零 `Bitmap` 与帧数组分配。
- **紧凑内存与增量预览**：内部存储 `24bpp RGB` 行缓冲（最大 `60,000 px`），增量维护缩略图切片 `DrawThumbSlice`（复杂度 `O(dy)`，与总长度无关）。
- **抗干扰与逐行精搜**：
  - 仅把“有纹理且静止不变”的上下条带识别为固定页头/页脚，不误切纯色留白；
  - 采样自动跳过右侧滚动条与最左侧边缘；
  - 第一阶段粗搜（`yStep=2`）定位偏下 3 条高信息量特征带，第二阶段精搜（`±4px`）强制 **`yStep=1` 逐行密集采样**，彻底消除隔行采样导致的 `±1px` 奇偶盲区错位。
- **反截屏双保险**：`BorderBarForm`、`HintTipForm`、`PreviewForm`、`LongToolbarForm` 全部启用 `WDA_EXCLUDEFROMCAPTURE`，同时 4 条蓝框向外退 `gapOut = 2 * dpiScale`。

---

## 5. 实测性能基准（`2560×1600 @ 150% DPI`）

| 测试项 | 优化前 | 优化后 |
|---|---:|---:|
| 托盘空闲工作集 | `83.9 MB` | **`~6.4 MB`** |
| 截图态峰值工作集 | `196.5 MB` | **`85.1 MB`** |
| 截图态托管堆 | `32.4 MB` | **`1.8 MB`** |
| 冷启动首次截图呼出 | `796.6 ms` | **`117.0 ms`** |
| 后续热启动截图呼出 | `136.2 ms` | **`80.5 ms`** |
| `1400×900` 快速对角拖拽 | `1,546,276 px` | **`112,704 px`（`1.20 ms/帧`）** |
| 烘焙层脏区刷新 | — | **`0.48 ms/帧`** |
| 2000 点画笔拖动渲染 | `6.52 ms/帧` | **`2.36 ms/帧`** |
| 长截图零分配拼接（120 帧） | — | **`1.19 ms/帧`（`diff = 0`）** |

---

## 6. 编译与调试

### 直接编译
```bat
build.bat
```
或使用 PowerShell 调用 `csc.exe`：
```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu /utf8output `
  /win32manifest:app.manifest /win32icon:app.ico /resource:app.ico,app.ico /resource:logo.png,logo.png `
  /out:Cool Shot.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  AssemblyInfo.cs Program.cs NativeMethods.cs ConfigManager.cs IconHelper.cs Annotation.cs CaptureOverlayForm.cs LongCaptureForm.cs PinForm.cs HotkeySettingsForm.cs TrayApplicationContext.cs
```

### 异常排查
- 运行时未捕获异常会自动追加写入 `%AppData%\SnapShot\error.log`。
- 编写自动化测试窗体时，请务必将 `Application.ThreadException` 重定向至文件，避免 WinForms 默认异常弹窗阻塞。

---

## 7. 贡献指南

1. Fork 本仓库并创建功能分支（`git checkout -b feat/your-feature`）。
2. 遵循 **C# 5 语法**、零第三方依赖原则，注意正确释放 GDI 对象（`DC` / `HBITMAP` / `HBRUSH` / `Region` / `Font`）。
3. 改动性能敏感路径（如 `FlushDirty`、`LongImageStitcher`）时建议附带前后基准数据。
4. 提交 Pull Request 并简要说明改动与验证范围。
