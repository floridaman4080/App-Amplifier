# 更新日志（Release Notes）

## v1.0.0-zh

- 基于上游 `FajkPes/App-Amplifier` `v1.0.0` 完成全界面简体中文汉化，默认语言设为简体中文（保留 English 与 Čeština 切换支持）。
- 完整汉化主窗口、列头、状态栏、系统托盘菜单与气泡提示、响度守护设置对话框、Equalizer APO 设置向导、全部弹窗提示及错误消息。
- 修复切换语言时应用行内静音按钮、提示气泡、系统声音名称与滑块 Windows 音量标签未即时刷新的问题。
- 优化中文字体（`Microsoft YaHei UI`）与控件宽度，避免中文及状态文字截断。
- 汉化 `START App Amplifier.bat` 启动器（支持 UTF-8 编码无乱码）以及 `README.md` / `README-DETAILS.md` 说明文档。
- 编译打包为 Windows x64 自包含单文件发行版（内置 .NET 8 运行时，开箱即用）。

## v1.0.0

- 上游首个公开发行版 App Amplifier。
- 默认英文界面，设置内支持捷克语。
- 自包含 Windows x64 发布包（内置 .NET 8 运行时）。
- 保留旧版 Equalizer APO Include 文件名以兼容升级。
- 新增安全 `--check` 启动检查模式。
