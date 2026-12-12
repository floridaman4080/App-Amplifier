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

### 1. 音频设置
- **音量上限保护**：开启后可限制所有应用滑块的最大拖动上限（默认 150%），防止误拖动至 400% 损伤听力或导致爆音。
- **基础余量（dB）**：程序常驻保持的基础设备余量（默认 3.5 dB，约合 150%），确保在常用放大范围内切换平滑且即时生效。

### 2. 响度守护（防爆音）
- **响度上限（%）**：触发自动压限的输出阈值，越低越严格。
- **最低音量下限（%）**：默认 100% 表示仅回收额外增益、不低于原始音量；低于 100% 时也会对未放大的应用进行动态压限。
- **压限响应时间（ms）**：检测到高电平后压低音量的速度。
- **音量恢复时间（ms）**：强音结束后音量回升的速度。
- **过渡曲线平滑度（%）**：0% 为线性匀速变化，100% 为柔和的指数曲线过渡。
- **单应用守护强度**：主列表最右侧列可按应用单独设置为 0% / 25% / 50% / 75% / 100%。

## 免责声明

高增益可能导致削波失真及过响输出，请从小音量开始调节并注意保护听力。Equalizer APO 为独立第三方开源项目，本程序与 Equalizer APO 及 Microsoft 无任何隶属关系。
