<div align="center">

<img src="assets/logo.png" width="96" height="96" alt="MyZip 图标" />

# MyZip

**Windows 10/11 单文件图片 / 视频压缩工具**

拖入一个文件，查看真实格式与详细媒体信息，调整压缩方案，预估体积和耗时，确认后再执行。

[![Platform](https://img.shields.io/badge/Windows-10%2F11-0078D4)]()
[![Runtime](https://img.shields.io/badge/.NET%20Framework-4.6%2B-512BD4)]()
[![License](https://img.shields.io/badge/License-Apache--2.0-green)](LICENSE)

</div>

---

![MyZip 界面预览](docs/preview.png)

## 特性

- **一次只处理一个文件**：不做批量队列，专注当前文件的信息确认、参数调整和压缩结果。
- **优先保证质量**：图片默认使用高质量编码或 PNG 无损优化；视频默认使用 HEVC/H.265，并可限制分辨率。
- **识别真实文件格式**：结合文件头魔数与 ffprobe，识别扩展名和实际内容不一致、图片/视频大类伪装等情况。
- **支持 WebP**：图片输入、预览和输出均覆盖 WebP，同时支持 PNG、JPG、BMP、TIFF 等常见格式。
- **GPU / CPU 编码加速**：运行时探测 NVENC、Intel Quick Sync、AMD AMF、Media Foundation 和 libx265/libx264；硬件失败可回退 CPU。
- **进度与耗时可见**：窗口内显示进度条、百分比、已用时间和预计剩余时间，同步到标题栏与 Windows 任务栏。
- **不覆盖源文件**：默认在源文件目录生成 `*_compressed.*`，重名自动追加序号；也可自定义输出目录。
- **本地处理**：不上传文件，不依赖 Python、Node.js、Electron 或 .NET SDK；使用 Windows 自带 .NET Framework 和外部 ffmpeg。

## 快速开始

### 1. 准备 ffmpeg / ffprobe

MyZip 不捆绑 ffmpeg。请准备包含 `ffmpeg.exe` 和 `ffprobe.exe` 的 ffmpeg（建议较新的 full 或 essentials 构建）。

程序会按以下顺序查找：

1. 界面右上角手动指定的 `ffmpeg.exe`；
2. EXE 同目录及常见便携目录：
   ```text
   MyZip.exe
   ffmpeg\bin\ffmpeg.exe
   ffmpeg\bin\ffprobe.exe
   tools\ffmpeg\bin\...
   bin\...
   ```
3. 常见安装位置；
4. 系统 `PATH` 中的 ffmpeg。

如果右上角显示未就绪，点击状态提示并选择本机的 `ffmpeg.exe` 即可。配置保存在：

```text
%AppData%\MyZip\config.ini
```

从旧版 MediaSlim 升级时，如果存在 `%AppData%\MediaSlim\config.ini`，MyZip 会自动复制旧配置。

### 2. 启动

双击 `MyZip.exe`，然后：

1. 将**一个**图片或视频拖入窗口，或点击选择文件；也可以把文件拖到 EXE 图标上，或通过命令行参数传入。
2. 查看左侧预览、路径、修改时间、真实编码、分辨率、时长、码率、音频等信息。
3. 在右侧调整格式、质量、分辨率、视频编码器等选项，并查看预计输出大小、压缩比例和耗时。
4. 点击“开始压缩”。完成后显示实际输出体积、减小比例和实际耗时，可直接打开输出目录。

一次拖入多个文件时只载入第一个；需要处理其他文件时点击“更换文件”或直接拖入新文件。

## 默认压缩策略

所有默认值均可手动调整。

### 图片

- JPG：默认高质量 JPG；
- WebP：默认高质量 WebP；
- 带透明通道或图形类 PNG：优先 PNG 无损优化；
- 无透明通道、体积偏大的照片型 PNG：可转为高质量 JPG；
- BMP / TIFF / GIF 等：默认转为 PNG；
- 智能分辨率仅在长边超过 4096 时缩小，也可固定为原始、4096、2560 或 1920。

### 视频

- 默认 HEVC/H.265、CRF 26、medium 预设和 `hvc1` 标签；
- 智能分辨率仅把高于 1080p 的视频降到 1080p，也可选择 2160p、1080p、720p 或保持原始；
- 音频为 AAC 时直接复制，否则转为 AAC；
- MP4 输出启用 `+faststart`；
- 可选择自动硬件后端、Quick Sync、Media Foundation、CPU libx265 或 H.264 兼容模式。

如果压缩后没有明显变小（默认小于 2%），程序会删除输出并标记为跳过，避免越压越大；该行为可以关闭。

## GPU 与 CPU 加速

程序不会只根据 `ffmpeg -encoders` 判断可用性，而会实际编码少量测试帧，区分“编译支持”和“当前驱动可运行”。

- **自动模式**：优先选择实测可用的硬件 HEVC 后端；正式编码失败时删除失败产物并回退 CPU 重试。
- **Intel Quick Sync**：适用于支持 QSV 的 Intel 核显/独显。
- **Media Foundation**：通过 D3D11 硬件帧上传调用 Windows 硬件编码能力。
- **NVENC / AMF**：仅在当前 ffmpeg、显卡驱动和系统运行时均可用时出现。
- **CPU libx265 / libx264**：自动使用多线程；兼容性和压缩率更稳定。

视频较慢时可尝试：

1. 选择可用的 GPU 或 Quick Sync 后端；
2. 将预设从 `medium` 改为 `fast`；
3. 降低分辨率上限，例如 1080p 改为 720p；
4. 适当提高 CRF。

> 硬件编码结果与显卡驱动、ffmpeg 版本、视频像素格式和滤镜链有关。某台机器上的探测结果不代表所有同型号设备；不可用时程序会显示原因并使用 CPU。

## 进度、日志与诊断

- 压缩期间显示进度条、百分比、已用时间和预计剩余时间；
- 窗口标题同步显示 `[百分比 · 已用时间]`；
- Windows 任务栏按钮显示绿色进度，完成、跳过、失败和取消分别使用不同状态；
- 临时日志位于：

```text
%TEMP%\myzip_last_error.log
%TEMP%\myzip_error.log
```

运行编码器自检：

```powershell
.\MyZip.exe --check
```

结果写入：

```text
%TEMP%\myzip_check.txt
```

## 从源码构建

无需 Visual Studio 或 .NET SDK。Windows 10/11 自带的 .NET Framework 和 `csc.exe` 即可构建。

```powershell
git clone git@github.com:zhouxianglh/MyZip.git
cd MyZip
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

也可以双击 `build.bat`。

构建产物：

```text
dist\MyZip.exe
dist\MyZip.exe.config
```

### 项目结构

```text
MyZip/
├─ assets/
│  ├─ app.ico              # EXE 与窗口图标
│  └─ logo.png             # README / 品牌图
├─ docs/
│  └─ preview.png          # 界面截图
├─ src/
│  ├─ MyZipApp.cs          # 单文件 WPF 主程序
│  └─ Styles.xaml          # 界面样式
├─ app.config
├─ app.manifest
├─ build.ps1
├─ build.bat
├─ LICENSE
└─ README.md
```

## 系统要求

- Windows 10 / Windows 11 x64；
- .NET Framework 4.6 或更高版本（Windows 10/11 通常已自带）；
- ffmpeg / ffprobe。

## 已知限制

- 当前主要映射首个视频流和音频流，暂不保留字幕、章节和多音轨；
- GIF、动态 WebP 按首帧处理；
- HEVC 硬件编码取决于显卡、驱动和 ffmpeg 构建；
- 当前定位为单文件处理，不提供批量队列；
- 估算体积和剩余时间是基于源码率、分辨率、编码参数和典型吞吐的近似值，最终以实际编码结果为准。

## 许可证

代码基于 [Apache License 2.0](LICENSE) 开源。

应用图标由项目所有者提供，仅作为 MyZip 项目标识使用。
