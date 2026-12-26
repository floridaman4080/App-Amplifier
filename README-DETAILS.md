# 应用音量放大器（App Amplifier）详细说明

本工具基于 [FajkPes/App-Amplifier](https://github.com/FajkPes/App-Amplifier) 进行完整简体中文汉化，结合 Windows 核心音频（Core Audio）会话混音器与 Equalizer APO，实现低延迟单应用音量突破 100%。

## 源码编译与自检

需要安装 .NET 8 SDK 或更高版本（Windows x64）：

```powershell
dotnet restore AppAmplifier.csproj
dotnet build AppAmplifier.csproj -c Release --no-restore
dotnet run --project AppAmplifier.csproj -- --check
```

`--check` 参数会在初始化音频混音器与 Equalizer APO 后端前直接退出，用于安全验证可执行文件能够正常启动且不改动系统音频状态。

### 构建自包含发布包（单文件 x64）

```powershell
dotnet publish AppAmplifier.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## 参数说明

### 1. 余量模式与音频设置
- **固定余量（推荐默认）**：常驻维持固定设备余量（默认 `200% / +6.0 dB`，范围 `100%–400%`）。在范围内调节、静音或关闭任意应用，**绝不影响其他应用的音量，也不触发 Equalizer APO 文件重载**，且自动持久化记住每个应用的增益设定。
- **动态余量（可选高级）**：平时保持基础余量（默认 `150% / +3.5 dB`），仅在某应用拉高超出时才动态扩展；支持开启「关闭应用后保持余量」并可随时点击「释放余量」立即回落水位（不清空已记住的各应用音量）。
- **无 APO 时用比例模式**：默认关闭（未装或未勾选 Equalizer APO 的设备按原生 `0%–100%` 独立混音，绝不互相压低）；按需开启后恢复比例模式。
- **按输出设备隔离 APO（默认开启）**：按音频端点分别检测 Equalizer APO 是否真实挂载及 Windows「音频增强」是否开启，防止主耳机的余量连坐压低副音箱/虚拟设备上的应用。

### 2. 单应用控制策略（每张卡片右侧“策略”按钮）
- **锁定音量**：禁止误拖动该应用滑块，且「重置未锁定应用为 100%」会跳过已锁定应用。
- **忽略此应用（不接管）**：本程序完全不读写该应用的 Windows 会话音量，也不纳入全局余量计算。
- **不推高全局余量（动态模式）**：仅使用当前已有余量，调大该应用绝不拉高全局余量去压低其他软件。

### 3. Equalizer APO 真实检测与 3 秒安全自测
- 实时读取 Windows 端点注册表 `FxProperties`，区分「APO 已真实生效」「当前设备未在 DeviceSelector 勾选」「系统音频增强被关闭」等状态。
- 「3秒测试 APO」按钮会在不改动任何应用 Windows 音量的前提下，临时将 APO 前级降低 `-12 dB` 持续 2.5 秒后自动恢复（绝不炸耳朵），一键听感验证 APO 是否真实生效。

### 4. 响度守护（防爆音）
- **响度上限（%）**：触发自动压限的输出阈值，越低越严格。
- **最低音量下限（%）**：默认 100% 表示仅回收额外增益、不低于原始音量；低于 100% 时也会对未放大的应用进行动态压限。
- **压限响应时间（ms）**：检测到高电平后压低音量的速度。
- **音量恢复时间（ms）**：强音结束后音量回升的速度。
- **过渡曲线平滑度（%）**：0% 为线性匀速变化，100% 为柔和的指数曲线过渡。
- **单应用守护强度**：主列表最右侧列可按应用单独设置为 0% / 25% / 50% / 75% / 100%。

## 免责声明

高增益可能导致削波失真及过响输出，请从小音量开始调节并注意保护听力。Equalizer APO 为独立第三方开源项目，本程序与 Equalizer APO 及 Microsoft 无任何隶属关系。
