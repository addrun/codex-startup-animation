# Codex 龙娘开屏动画

照常点击 Windows 上的 Codex 官方图标。主窗口出现时，银龙从星光中睁眼，随欢迎语轻轻点头。页面就绪后，动画淡出，露出同一位置的 Codex 窗口。

[![银龙开屏预览，珍珠白龙角、银发和深蓝泡袖](docs/images/preview.png)](output/gpt-dragon-cinematic-2k-60fps.mp4)

[观看 2K 60 fps 片头](output/gpt-dragon-cinematic-2k-60fps.mp4) · [试听欢迎语](assets/dragon-startup.wav) · [下载当前源码](https://github.com/addrun/codex-startup-animation/archive/refs/heads/main.zip)

- **只播一次**　片头与欢迎语完整播放约 8.3 秒。页面还在加载时，发丝、眨眼和星光继续动，片头不会循环。
- **随时跳过**　按 Esc 或点右上角的 × 即可进入 Codex。启动等待上限为 40 秒。
- **保留官方入口**　无需更换快捷方式。从系统托盘恢复已有窗口时不会重播。

## 快速开始

需要 Windows 10/11 64 位、.NET Framework 4.x 和官方 Codex 桌面应用。

> **上图是 `main` 分支的新版。** [v2026.12.27 运行包](https://github.com/addrun/codex-startup-animation/releases/tag/v2026.12.27) 仍是旧画面。要使用新版，请按下面的步骤构建。

**1. 下载并预览**

[下载源码 ZIP](https://github.com/addrun/codex-startup-animation/archive/refs/heads/main.zip)，完整解压。在 `build.ps1` 所在目录打开 PowerShell，运行以下命令。预览会同步播放视频和欢迎语，不会启动 Codex。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\Preview-Dragon.cmd
```

**2. 启用官方图标触发**

在同一目录运行一次。监视器会立即启动，之后随当前用户登录。它不会主动打开 Codex。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Enable-Official-Codex-Animation.ps1
```

如果 Codex 已经打开，等下次从托盘完全退出后再打开即可。只想单次使用时，跳过这一步，双击 `Start-Codex-Dragon.cmd`。

## 常用操作

| 想做什么 | 怎么做 |
| --- | --- |
| 单独看动态片尾 | 双击 `Preview-Waiting-Dragon.cmd` |
| 调音量或静音 | 编辑 [launcher.config.xml](launcher.config.xml)，将 `soundVolume` 设为 0～1，或将 `soundEnabled` 设为 `false` |
| 暂停监视 | 从系统托盘退出监视器，保留登录项 |
| 完全停用 | 在项目目录运行下方命令，停止监视并撤销登录项 |

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Disable-Official-Codex-Animation.ps1
```

## 常见问题

**进度到了 100%，为什么还在等？** 左下角显示片头进度。欢迎语播完且主要界面稳定显示 0.5 秒后，动画会在约 0.45 秒内淡出。

**为什么窗口大小变了？** 启动时会将动画与 Codex 对齐到普通 16:9 窗口。交接后可以自由缩放和最大化。

**页面检测会上传截图吗？** 检测只在本机内存中分析窗口布局，不保存或上传画面，也不做文字识别。

[升级与排障](docs/USAGE.md) · [完整配置](docs/USAGE.md#配置) · [开发说明](docs/DEVELOPMENT.md) · [验证记录](VALIDATION.md) · [来源与许可](THIRD_PARTY_NOTICES.md)

## 许可证

addrun 原创的代码和文档采用 [MIT 许可证](LICENSE)，允许修改、再分发和商用。分发副本或实质性部分时须保留版权与许可声明。

该授权不涵盖[上游项目](https://github.com/mytjxs/codex-startup-animation)的原有内容、第三方贡献、角色图、图标、视频或音频。详见[第三方声明](THIRD_PARTY_NOTICES.md)。本项目未由 OpenAI 发布或背书。
