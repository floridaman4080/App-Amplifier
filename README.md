# 应用音量放大器（App Amplifier 简体中文版）

> 本仓库为 [FajkPes/App-Amplifier](https://github.com/FajkPes/App-Amplifier) 的简体中文汉化版 Fork，默认使用简体中文界面（仍可在界面设置中随时切换为 English / Čeština）。

**应用音量放大器（App Amplifier）** 可以单独放大 Windows 中某个声音偏小的应用程序，同时让其他应用的响度保持稳定可控。它结合了 Windows 音频混音器的单应用音量控制与 Equalizer APO 的设备余量（Headroom），使目标应用突破常规 100% 会话音量上限，且不会增加额外的音频缓冲延迟。

它非常适合解决某些程序、游戏、语音通话或媒体播放时即使拉满 100% 依然声音太小的问题：无需调高整个系统的主音量，本程序会按比例下调其他会话音量并通过 Equalizer APO 补充对应设备余量，让选定应用获得独立的放大空间。

## 主要特性

- **全新现代化 Fluent 卡片界面**：云灰画布、圆角悬浮应用卡片、滑动开关、分段设置页签与定制多尺寸图标。
- **自定义全局快捷键快速呼出/隐藏**：默认 `Ctrl + Alt + V`，支持在“快捷键与系统”页签一键录制任意组合键，托盘后台随时瞬时唤醒。
- **关闭应用后保持余量（记住音量）**：默认开启，关闭高增益应用后其他应用的系统音量保持稳定不突然回弹。
- 单应用独立增益滑块（支持超过 100%，最高可达 400% / +12 dB），全参数带详细中文悬浮提示（ToolTip）。
- 借助 Equalizer APO 自动计算并动态写入设备余量，零额外音频延迟。
- 内置**响度守护（防爆音）**：支持调节响度上限、最低音量下限、压限响应时间、音量恢复时间与过渡曲线平滑度，并可按应用单独设置守护强度（0% ~ 100%）。
- 实时圆角胶囊电平表与单应用快速静音按钮。
- 支持开机自动启动与关闭窗口最小化到系统托盘后台运行。
- 默认简体中文界面，可在程序内“语言”下拉框中即时切换简体中文 / English / Čeština。
- 正常退出或异常退出时自动恢复会话音量并归零自身写入的前置放大（Preamp）。

## 下载与启动

1. 前往 [Releases 页面](https://github.com/floridaman4080/App-Amplifier/releases) 下载最新汉化版 ZIP 压缩包并完整解压。
2. 双击运行 **`START App Amplifier.bat`**（也可直接运行 `AppAmplifier.exe`）。
3. 发布包为自包含版本（已内置 .NET 8 桌面运行时），无需单独安装 .NET。
4. 若未安装 Equalizer APO，启动器会提示限制并提供官方下载链接，您也可选择在受限“比例模式”下继续运行。

## Equalizer APO 配置步骤

1. 下载并安装 [Equalizer APO](https://sourceforge.net/projects/equalizerapo/)。
2. 在应用音量放大器中点击 **使用向导** 或 **音频设备…**。
3. 在 Equalizer APO 设备选择器（Configurator）中，仅勾选您希望放大的播放设备（耳机/扬声器）。
4. 按提示重新插拔该音频设备或重启 Windows。
5. 点击主界面的 **一键配置**。程序会在 `config.txt` 末尾添加一行 `Include:` 指令，并在独立的 `ZesilovacAplikaci.txt` 中管理自身的前置放大值。

为保持与旧版本及上游安装的兼容性，内部配置文件名沿用 `ZesilovacAplikaci.txt`。程序修改 `config.txt` 前会自动备份为 `config.txt.zesilovac-backup`，不会改动您原有的 EQ 滤波器或前置放大配置。

如需彻底卸载集成，点击主窗口底部的 **从 Equalizer APO 移除** 即可清理 `Include` 行和托管文件，您原有的 Equalizer APO 配置会完整保留。

## 安全与恢复建议

- 建议从较低监听音量开始，逐步调高单个应用的增益滑块。
- 建议保持开启 **音量上限保护** 和 **响度守护（防爆音）**。
- 正常退出时程序会自动还原受控会话音量，同时注册了进程退出应急恢复机制。
- 若音频表现异常，可点击 **全部重置为 100%** 并退出程序，必要时点击 **从 Equalizer APO 移除**。

## 运行环境要求

- Windows 10 或 Windows 11（64 位 / x64）
- 常规 Windows 播放设备
- 若需零延迟突破 100% 音量上限，需安装 Equalizer APO
- 目标应用需走标准 Windows 共享音频通道（ASIO 与 WASAPI 独占模式会绕过 Equalizer APO 所在的系统音效管线）

发布包已内置 .NET 8 桌面运行时；若自行从源码编译，需安装 .NET 8 SDK 或更高版本。

[详细说明文档](README-DETAILS.md) · [全部发布版本](https://github.com/floridaman4080/App-Amplifier/releases)

## 放大原理简介

Windows 混音器只允许单个应用会话在 0% ~ 100% 之间调节。例如当某个应用需要 200% 音量时，应用音量放大器会通过 Equalizer APO 为设备增加约 +6 dB 余量，并同时将其他应用的会话音量按比例下调，这样目标应用就能使用新增余量实现放大，而其他应用的实际听感音量基本保持不变。

该方式不会凭空恢复音频源中本不存在的细节。过高的增益可能导致原本响度较高的内容削波失真或刺耳，请循序渐进调节并保持响度守护开启。

## 致谢

- **原项目创意、设计与开发：** [FajkPes](https://github.com/FajkPes/App-Amplifier)（借助 ChatGPT Codex、Claude 与 Google Antigravity 开发）
- **简体中文汉化与打包发布：** floridaman4080
