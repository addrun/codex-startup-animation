# 开发与素材制作

本项目针对 Windows 10/11 64 位桌面。运行程序使用 WPF 与 .NET Framework；测试使用隔离的模拟应用，不能用真实 Codex 做超时、挂起或强制终止测试。

## 构建

从项目根目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

使用系统 .NET Framework 4.x 的 `csc.exe`，无需 .NET SDK 或在线恢复包。生成根目录的两个 EXE。若正在运行此目录的监视器，先用 `Exit-Animation-Watcher.ps1` 请求退出，构建后再启用；也可复制源码到独立目录验证编译。

## 测试

共享动画单实例锁的套件需要顺序执行。普通自动检查使用全零 PCM 或静音参数；有声音的测试明确单列。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-integration.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-page-integration.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-page-probe-lifetime.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-watcher-integration.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-watcher-lifecycle.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-sound-integration.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-sound-overlay.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-intro-fade.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-lifetime-regression.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-dismiss-button.ps1
```

测试生成文件写入 `tests/output/`，仅本机保存，不放入 Git 或发布包。生命周期回归使用自己的模拟宿主和进程，不结束真实 Codex。

`run-watcher-lifecycle.ps1` 用不含媒体的假观察器检查托盘隐藏/恢复、原生窗口销毁/重建、已有隐藏进程基线、子进程、临时激活与完全退出后快速重开。可用 `-WatcherPath <待测EXE>` 指向隔离构建；它不播放声音或读取真实 Codex。完整媒体和淡出仍由 `run-watcher-integration.ps1` 分别验证。

测试脚本中的 `--observe --media-fixture` 仅用于没有目标窗口的隔离媒体检查，不验证窗口同步。使用 `run-intro-fade.ps1 -Cases late` 验证延迟窗口出现前没有可见开屏，使用 `run-watcher-integration.ps1` 验证正常监视流程和无窗口超时。

**以下补充测试会播放正式音效一次：**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-watcher-audio-output.ps1
```

只检查该测试动画进程的音频会话电平，不录制麦克风、不修改系统音量。

## 人物动作与镜头

当前单眼近景使用六张 1254×1254 的透明素材。配置中的 `characterImage` 和 `closedEyeImage` 指定睁眼和闭眼图。其余四张与睁眼图放在同一目录。

| 文件 | 使用方式 |
| --- | --- |
| `dragon-starfall-half.png` | 半睁眼关键帧，与睁眼、闭眼原图一起控制眼睑 |
| `dragon-starfall-horn-source.png` | 保留原始龙角的边界、比例和透明度 |
| `dragon-pearl-dress.png` | 仅取服装、领口与鼻唇区域，避开眼睑和外层发束 |
| `dragon-pearl-horn.png` | 仅取珍珠白的龙角颜色，保留原始轮廓，图中其他区域不参与合成 |

`src/StarfallArt.cs` 在载入时合成底图，再从同一底图生成轮廓、睁眼与闭眼画面。龙角宽高以原始角为基准各乘一次 0.85，轮廓高光共用变换。切勿再次预缩放。生成记录见 [近景基础素材](../assets/dragon-starfall-prompts.json) 和 [衣装、鼻唇及龙角](../assets/dragon-pearl-prompts.json)。

`src/EyeRig.cs` 用三张眼睑关键帧计算睫毛曲线，露出下方虹膜。`src/PortraitRig.cs` 从原始像素采样，分别驱动发束、耳尖、耳坠、眼神、呼吸和嘴角。欢迎动作是一次闭口浅笑。音频文件独立播放。

`src/StarfallSky.cs` 的流星在人物后方绘制。左下角读数按片头时钟推进，在默认交接点 7.75 秒达到 100%，随后降低亮度。页面检测和 8.30 秒的片头下限独立计算。右上关闭按钮由 `FilmSplash.DismissButton` 绘制，默认不显示底色，鼠标悬停、键盘聚焦或系统高对比度下显示圆形底色。原生按钮保留 35×35 的设计点击区。按钮测试用离屏窗口树检查命中区域、透明边角和关闭行为。

`src/CinematicScene.cs` 负责轮廓、镜头、光点和排版。约 3.43 秒开始睁眼，约 5 秒对焦，5.71 秒起随欢迎语微笑和点头，7.46 秒前后镜头收稳。片头用离屏渲染的静音影片，片尾用相同的动作公式和纹理实时绘制。

`FilmSplash` 预先准备片尾，把当前解码位置相对交接点的偏移传给 `WaitingTail`。默认在 7.75 秒前约 80 毫秒开始透明叠加，实时层连续两次合成确认完全覆盖后释放影片。窗口已挂载时跟随 WPF 的 `CompositionTarget.Rendering` 更新，未挂载的离屏自检使用计时器。退出时释放事件订阅和画面资源。

主画面与文字改动后要重新运行 `build.ps1` 和 `render-preview.ps1`，成对使用同一构建的影片和启动器。播放器的 Esc 提示和关闭按钮独立于影片。预览成片可运行 `Preview-Dragon.cmd`，观察更长的眨眼与发丝动作可运行 `Preview-Waiting-Dragon.cmd`。

## 屏幕与离屏检查

屏幕采集检查需要未被遮挡的交互式桌面，只采样明确归属本项目的模拟窗口区域。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-intro-fade.ps1 -Cases early -CaptureScreen
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-transition-screen.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tail-screen.ps1 -Mode both
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\render-waiting-preview.ps1
```

前两项分析需要已有 Python 环境中的 Pillow 9.1+、NumPy，可加 `-PythonPath <解释器完整路径>`。自动查找只使用 PATH 中的真实解释器，排除 Microsoft Store 占位程序；脚本不会安装包。片尾采集结果可用 `tests/verify_tail_visuals.py` 与离屏导出目录进一步核对。运行 `Start-Codex-Dragon.exe --tail-test` 可检查片尾的眼睛、光点、头发、减少动画与资源释放，不启动 Codex。

完成 `--tail-test`、片尾屏幕采集和离屏导出后，下面的检查会测量发束相对脸部的位移、文字位置和历史黑线区域。要同时检查影片与实时场景的对齐程度，传入未压缩的同一时刻 PNG。默认参数下，7.75 × 60 对应从 0 开始的第 465 帧。没有逐帧目录时可省略 `--film-frame`。

```powershell
$capture = (Get-Content -Raw .\output\tail-screen-latest.txt).Trim()
$stills = (Get-Content -Raw .\output\waiting-art-latest.txt).Trim()
$render = Get-ChildItem .\output -Directory -Filter 'render-2k-60fps-*' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
& '<Python解释器完整路径>' -B .\tests\verify_tail_visuals.py $capture --art-folder $stills --film-frame (Join-Path $render.FullName 'frame-0465.png')
& '<Python解释器完整路径>' -B .\tests\verify_starfall.py $render.FullName
```

如果保留了 `1912e4a` 的无损渲染目录，可运行 `tests/verify_pearl.py <旧帧目录> <新帧目录>`。它比较两版的 480 对 PNG，并在第 465 帧检查衣领、袖口、鼻影、唇色和角的亮度。加上 `--before-tail <旧等待目录> --after-tail <新等待目录>` 可再核对 375 对以 `waiting-0000.png` 起始的 60 Hz 等待画面。描边路径随服装轮廓变化，前 3.5 秒只比较左侧背景、文字和进度条。完整显色后还会比较眼睛、耳坠和三处发束。结果写入新帧目录的 `pearl-checks.json`。

## 可选 Python 工具

正常运行动画和编译 C# 无需 Python。仅素材制作或图像分析需要 Python 3.9+ 与第三方库，使用 Pillow 的工具要求版本 9.1 或更新：

| 工具 | 已安装环境中需要的包 | 结果 |
| --- | --- | --- |
| `build-eye-motion.ps1` / `tools/build_eye_motion.py` | NumPy、OpenCV | 重建旧版双眼图集 |
| `tools/build_portrait_detail.py` | Pillow、NumPy | 增强旧版双眼立绘与眼睑纹理 |
| `tools/pack_waiting_preview.py` | Pillow | 将导出帧制作成预览 GIF |
| 图像分析脚本 | Pillow、NumPy | 分析自有模拟窗口的采样结果 |

依赖名称列在 `tools/requirements-art.txt`，安装应由使用者在自己的工具环境中管理。不要向运行工程混入另一解释器的 `site-packages`。

```powershell
# 先在选定解释器中核对依赖
& '<Python解释器完整路径>' -B -c 'import PIL, numpy, cv2'

# 以下两条仅用于旧版双眼素材，请在制作副本中运行
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-eye-motion.ps1 -PythonPath '<Python解释器完整路径>'
& '<Python解释器完整路径>' -B .\tools\build_portrait_detail.py
```

旧版双眼图集的关键帧和生成提示保留在源码包。当前单眼近景由 C# 载入时处理，无需运行上述两个旧版制作脚本。

## 重新编码片头视频

已有 MP4 可以直接运行。只有修改视频内容并重新导出时才需要 PATH 中已有的 FFmpeg 与 FFprobe：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\render-preview.ps1
```

此脚本会生成逐帧 PNG，以 H.264、CRF 14、BT.709 色彩矩阵写入正式视频位置。请在制作副本中操作。视频没有内置音轨，正式欢迎语由独立 WAV 播放。历史音频合成工具和未选用音轨已归档，不用于重建当前混音。

## 发布打包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\package-release.ps1 -Version local
# 仅源码：无需 EXE
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\package-release.ps1 -Version local -Kind Source
# 仅 Windows 包：必须已有构建的 EXE
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\package-release.ps1 -Version local -Kind Windows
```

可用 `-OutputDirectory <输出目录>` 指定包的位置，输出必须在项目目录之外。脚本不编译、不操作监视器、不触发 Codex，也不上传 GitHub。每次生成独立目录和 `SHA256SUMS.txt`；每个 ZIP 内有逐文件清单，排除运行日志、窗口几何、登录项、测试输出、历史试听和本机备份。

源码包应作为仓库内容；Windows ZIP 可用于 Release 附件。公开发布之前，按 `THIRD_PARTY_NOTICES.md` 处理尚未明确的原项目和素材授权。
