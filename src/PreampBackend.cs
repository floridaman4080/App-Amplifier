using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace ZesilovacAplikaci;

/// <summary>单个音频输出端点的 Equalizer APO 真实挂载状态。</summary>
internal enum EndpointApoState
{
    NotInstalled,
    Active,
    EnhancementsDisabled,
    NotHookedToDevice,
    Unknown,
}

/// <summary>
/// 通过 Equalizer APO 为输出设备提供超过 100% 的零延迟全局前级余量（Headroom）。
///
/// 线程安全与防锁策略：
/// - 所有对 config.txt 与 ZesilovacAplikaci.txt 的读写均由专用锁串行化，避免启动期后台线程与 UI 线程并发抢写。
/// - 写入采用 FileShare.ReadWrite + 节流合并 + 退避重试，即使与 audiodg.exe / Editor.exe 重载撞车也不会抛出未捕获异常。
/// - 支持检测各个音频端点注册表 FxProperties，真实判断 Equalizer APO 是否已挂载到对应耳机/扬声器。
/// </summary>
internal sealed class PreampBackend : IDisposable
{
    private const string IncludeFileName = "ZesilovacAplikaci.txt";
    private const string Marker = "# --- App Amplifier (generated automatically; do not edit) ---";
    private const string LegacyMarker = "# --- Zesilovac aplikaci (generovano automaticky, needitovat) ---";

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    // Equalizer APO 官方 Pre-Mix / Post-Mix APO CLSID（来源于 EqualizerAPO/helpers/RegistryHelper.h）
    private static readonly string[] KnownEqualizerApoGuids =
    {
        "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}",
        "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}",
    };

    // Windows 音频端点 FxProperties 中全部 APO 槽位（LFX/GFX/SFX/MFX/EFX/Offload/Composite）
    private static readonly string[] FxApoSlotNames =
    {
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},1",  // LFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},2",  // GFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5",  // SFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6",  // MFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},7",  // EFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},11", // Offload SFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},12", // Offload MFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13", // Multi SFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},14", // Multi MFX
        "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},15", // Multi EFX
    };

    private const string DisableEnhancementsValueName = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    private const int MinWriteIntervalMs = 45;

    /// <summary>Equalizer APO 官方下载地址。</summary>
    public const string DownloadUrl = "https://sourceforge.net/projects/equalizerapo/";

    /// <summary>Equalizer APO 官方配置文档。</summary>
    public const string DocsUrl = "https://sourceforge.net/projects/equalizerapo/files/Documentation/";

    private readonly object _fileLock = new();
    private readonly string _configDir;
    private readonly string _installDir;
    private readonly System.Threading.Timer _flushTimer;

    private double _lastWrittenDb = double.NaN;
    private double _pendingDb = double.NaN;
    private long _lastWriteTickMs;
    private DateTime _configStamp = DateTime.MinValue;
    private bool _disposed;

    // 3 秒安全听感自测覆盖值（仅测试期间非 null）
    private double? _selfTestDb;

    public bool IsAvailable => _configDir != null;
    public string ConfigDirectory => _configDir;
    public string InstallDirectory => _installDir;

    /// <summary>用户在 config.txt 中手动设置的前置放大（dB）。</summary>
    public double ExternalDb { get; private set; }

    /// <summary>本程序目标写入的前置放大（dB）。</summary>
    public double OwnDb { get; private set; }

    /// <summary>设备总前置放大 = 用户手动 + 本程序补充（dB）。</summary>
    public double TotalDb => ExternalDb + OwnDb;

    /// <summary>最近一次写入配置文件时的错误消息；写入正常时为 null。</summary>
    public string LastWriteError { get; private set; }

    /// <summary>是否正在执行 APO 听感自测。</summary>
    public bool IsSelfTesting
    {
        get { lock (_fileLock) return _selfTestDb.HasValue; }
    }

    public PreampBackend()
    {
        _installDir = LocateInstallDirectory();
        _configDir = LocateConfigDirectory(_installDir);
        _flushTimer = new System.Threading.Timer(_ => FlushPendingWrite(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>供单元测试或指定目录构造使用。</summary>
    internal PreampBackend(string configDir, string installDir = null)
    {
        _installDir = installDir;
        _configDir = string.IsNullOrWhiteSpace(configDir) ? null : configDir;
        _flushTimer = new System.Threading.Timer(_ => FlushPendingWrite(), null, Timeout.Infinite, Timeout.Infinite);
    }

    private static string ReadRegistry(string valueName)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\EqualizerAPO");
                if (key?.GetValue(valueName) is string s && !string.IsNullOrWhiteSpace(s)) return s;
            }
            catch { /* 注册表不可读时回退至默认路径猜测 */ }
        }
        return null;
    }

    private static string LocateInstallDirectory()
    {
        var install = ReadRegistry("InstallPath");
        if (install != null && Directory.Exists(install)) return install;

        foreach (var guess in new[]
                 {
                     @"C:\Program Files\EqualizerAPO",
                     @"C:\Program Files (x86)\EqualizerAPO",
                 })
        {
            if (Directory.Exists(guess)) return guess;
        }
        return null;
    }

    private static string LocateConfigDirectory(string installDir)
    {
        var path = ReadRegistry("ConfigPath");
        if (path != null && Directory.Exists(path)) return path;

        if (installDir != null)
        {
            var cfg = Path.Combine(installDir, "config");
            if (Directory.Exists(cfg)) return cfg;
        }
        return null;
    }

    /// <summary>
    /// 检测指定音频输出端点（MMDevice Endpoint ID）是否真正挂载了 Equalizer APO 且未被系统禁用音频增强。
    /// </summary>
    public EndpointApoState InspectDeviceApo(string endpointId)
    {
        if (!IsAvailable) return EndpointApoState.NotInstalled;
        if (string.IsNullOrWhiteSpace(endpointId)) return EndpointApoState.Unknown;

        string guidPart = ExtractEndpointGuid(endpointId);
        if (string.IsNullOrEmpty(guidPart)) return EndpointApoState.Unknown;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            string deviceSubPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{guidPart}";
            using var devKey = baseKey.OpenSubKey(deviceSubPath);
            if (devKey == null) return EndpointApoState.Unknown;

            using var fxKey = devKey.OpenSubKey("FxProperties");
            if (fxKey == null) return EndpointApoState.NotHookedToDevice;

            bool apoMatched = false;
            foreach (var slot in FxApoSlotNames)
            {
                object raw = fxKey.GetValue(slot);
                if (raw == null) continue;

                if (raw is string single)
                {
                    if (IsEqualizerApoGuid(baseKey, single)) { apoMatched = true; break; }
                }
                else if (raw is string[] multi)
                {
                    foreach (var s in multi)
                    {
                        if (IsEqualizerApoGuid(baseKey, s)) { apoMatched = true; break; }
                    }
                    if (apoMatched) break;
                }
            }

            if (!apoMatched) return EndpointApoState.NotHookedToDevice;

            // 检查 Windows 声音设置是否关闭了「启用音频增强」
            object disableRaw = fxKey.GetValue(DisableEnhancementsValueName);
            if (disableRaw is int disableInt && disableInt != 0)
                return EndpointApoState.EnhancementsDisabled;

            return EndpointApoState.Active;
        }
        catch
        {
            return EndpointApoState.Unknown;
        }
    }

    private static string ExtractEndpointGuid(string endpointId)
    {
        int dot = endpointId.LastIndexOf('.');
        string tail = dot >= 0 && dot + 1 < endpointId.Length ? endpointId[(dot + 1)..] : endpointId;
        tail = tail.Trim();
        return tail.StartsWith("{") && tail.EndsWith("}") ? tail : null;
    }

    private static bool IsEqualizerApoGuid(RegistryKey hklm, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string trimmed = value.Trim();

        foreach (var known in KnownEqualizerApoGuids)
        {
            if (trimmed.Equals(known, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // 兜底识别 Offload / 自定义分支 Equalizer APO CLSID：检查 CLSID 默认描述是否包含 EqualizerAPO
        if (trimmed.StartsWith("{") && trimmed.EndsWith("}"))
        {
            try
            {
                using var clsKey = hklm.OpenSubKey($@"SOFTWARE\Classes\CLSID\{trimmed}");
                if (clsKey?.GetValue(null) is string desc &&
                    desc.Contains("EqualizerAPO", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch { }
        }

        return false;
    }

    /// <summary>启动 Equalizer APO 设备选择器（需管理员权限）。</summary>
    public bool LaunchDeviceSelector(out string problem)
        => LaunchTool("DeviceSelector.exe", elevated: true, out problem);

    /// <summary>启动 Equalizer APO 配置编辑器。</summary>
    public bool LaunchEditor(out string problem)
        => LaunchTool("Editor.exe", elevated: false, out problem);

    private bool LaunchTool(string exeName, bool elevated, out string problem)
    {
        problem = null;
        if (_installDir == null)
        {
            problem = S.T("Equalizer APO not found.",
                          "Equalizer APO nebylo nalezeno.",
                          "未找到 Equalizer APO。");
            return false;
        }

        var exe = Path.Combine(_installDir, exeName);
        if (!File.Exists(exe))
        {
            problem = S.T(exe + " not found.",
                          exe + " nebylo nalezeno.",
                          "未找到文件：" + exe);
            return false;
        }

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = _installDir,
            };
            if (elevated) psi.Verb = "runas";
            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch (Exception ex) { problem = ex.Message; return false; }
    }

    /// <summary>开启 Equalizer APO 编辑器的即时生效模式（Instant mode）。</summary>
    public static bool SetEditorInstantMode(out string problem)
    {
        problem = null;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\EqualizerAPO\Configuration Editor");
            key.SetValue("instantMode", "true", RegistryValueKind.String);
            return true;
        }
        catch (Exception ex) { problem = ex.Message; return false; }
    }

    /// <summary>Equalizer APO 编辑器是否已开启即时生效模式。</summary>
    public static bool EditorInstantMode
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\EqualizerAPO\Configuration Editor");
                return string.Equals(key?.GetValue("instantMode") as string, "true",
                    StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    /// <summary>config.txt 中是否已包含本程序的 Include 行。</summary>
    public bool IsIncluded
    {
        get
        {
            if (!IsAvailable) return false;
            lock (_fileLock)
            {
                try
                {
                    var configTxt = Path.Combine(_configDir, "config.txt");
                    if (!File.Exists(configTxt)) return false;
                    foreach (var raw in ReadLinesShared(configTxt))
                    {
                        var t = raw.Trim();
                        if (t.StartsWith("#")) continue;
                        if (t.StartsWith("Include:", StringComparison.OrdinalIgnoreCase)
                            && t.Contains(IncludeFileName, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch { }
                return false;
            }
        }
    }

    /// <summary>验证配置目录当前可写。</summary>
    public bool CanWrite()
    {
        if (_configDir == null) return false;
        lock (_fileLock)
        {
            try
            {
                var probe = Path.Combine(_configDir, ".zesilovac_probe");
                File.WriteAllText(probe, "x", Utf8NoBom);
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>读取用户在 config.txt 中自行设置的前置放大（跳过 Device: 块）。</summary>
    public void RefreshExternalDb()
    {
        if (!IsAvailable) { ExternalDb = 0; return; }

        lock (_fileLock)
        {
            var configTxt = Path.Combine(_configDir, "config.txt");
            try
            {
                var stamp = File.GetLastWriteTimeUtc(configTxt);
                if (stamp == _configStamp) return;
                _configStamp = stamp;
            }
            catch { /* 文件不存在时下面回退为 0 */ }

            double sum = 0;
            try
            {
                bool inDeviceBlock = false;
                foreach (var raw in ReadLinesShared(configTxt))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    if (line.StartsWith("Device:", StringComparison.OrdinalIgnoreCase))
                    {
                        inDeviceBlock = line[7..].Trim().Length > 0;
                        continue;
                    }
                    if (inDeviceBlock) continue;

                    if (!line.StartsWith("Preamp:", StringComparison.OrdinalIgnoreCase)) continue;

                    var value = line[7..].Trim();
                    if (value.EndsWith("dB", StringComparison.OrdinalIgnoreCase))
                        value = value[..^2].Trim();
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double db))
                        sum += db;
                }
            }
            catch { sum = 0; }

            ExternalDb = Math.Clamp(sum, -40.0, 40.0);
        }
    }

    /// <summary>确保设备总前置放大至少达到 neededDb，并仅补充与用户手动 Preamp 的差值。</summary>
    public double EnsureHeadroomDb(double neededDb)
    {
        RefreshExternalDb();
        SetOwnDb(Math.Max(0.0, neededDb - ExternalDb));
        return TotalDb;
    }

    /// <summary>
    /// 设置本程序输出到 ZesilovacAplikaci.txt 的前置放大（dB）。
    /// 带线程锁、最小写入间隔节流合并与共享读重试，绝不抛出未捕获 I/O 异常导致引擎停摆。
    /// </summary>
    public void SetOwnDb(double db, bool immediate = false)
    {
        if (!IsAvailable) { OwnDb = db; return; }

        db = Math.Round(Math.Clamp(db, 0.0, 40.0), 2);
        lock (_fileLock)
        {
            OwnDb = db;
            // 若正在执行听感自测脉冲，只记下正常目标值，待测试结束时恢复
            if (_selfTestDb.HasValue) return;

            if (!double.IsNaN(_lastWrittenDb) && Math.Abs(db - _lastWrittenDb) < 0.01 &&
                double.IsNaN(_pendingDb) && LastWriteError == null)
                return;

            long now = Environment.TickCount64;
            if (!immediate && _lastWriteTickMs > 0 && now - _lastWriteTickMs < MinWriteIntervalMs)
            {
                _pendingDb = db;
                if (!_disposed)
                    _flushTimer.Change(MinWriteIntervalMs, Timeout.Infinite);
                return;
            }

            _pendingDb = double.NaN;
            if (!_disposed) _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);
            WriteIncludeLocked(db);
        }
    }

    /// <summary>
    /// 开启安全听感自测：在保持所有应用 Windows 音量不变的前提下，临时写入测试偏移（默认 -12 dB 降低音量），
    /// 若 Equalizer APO 在当前耳机真实生效，用户会立刻听到声音明显轻一大截；若无任何变化则说明 APO 未生效。
    /// </summary>
    public bool BeginSelfTest(double deltaDb, out string error)
    {
        error = null;
        if (!IsAvailable)
        {
            error = S.T("Equalizer APO not found.", "Equalizer APO nebylo nalezeno.", "未找到 Equalizer APO。");
            return false;
        }

        lock (_fileLock)
        {
            double testDb = Math.Round(Math.Clamp(OwnDb + deltaDb, -24.0, 40.0), 2);
            _selfTestDb = testDb;
            _pendingDb = double.NaN;
            if (!_disposed) _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);

            bool ok = WriteIncludeLocked(testDb);
            if (!ok)
            {
                _selfTestDb = null;
                error = LastWriteError;
            }
            return ok;
        }
    }

    /// <summary>结束安全听感自测并立即恢复正常 Preamp。</summary>
    public void EndSelfTest()
    {
        if (!IsAvailable) return;
        lock (_fileLock)
        {
            if (!_selfTestDb.HasValue) return;
            _selfTestDb = null;
            _lastWrittenDb = double.NaN;
            WriteIncludeLocked(OwnDb);
        }
    }

    private void FlushPendingWrite()
    {
        lock (_fileLock)
        {
            if (_disposed || _selfTestDb.HasValue || double.IsNaN(_pendingDb)) return;
            double db = _pendingDb;
            _pendingDb = double.NaN;
            WriteIncludeLocked(db);
        }
    }

    private bool WriteIncludeLocked(double db)
    {
        var body = new StringBuilder(256);
        body.AppendLine(Marker);
        body.AppendLine("# This file is managed by App Amplifier while it is running.");
        body.AppendLine("# Manual changes will be lost. Keep your own EQ in config.txt.");
        body.AppendLine(FormattableString.Invariant($"Preamp: {db:0.##} dB"));

        byte[] bytes = Utf8NoBom.GetBytes(body.ToString());
        string path = Path.Combine(_configDir, IncludeFileName);

        // 遇 audiodg.exe 或 Editor.exe 短暂占用时进行退避重试
        int[] delaysMs = { 15, 25, 40, 60, 80, 100 };
        Exception lastEx = null;

        for (int attempt = 0; attempt <= delaysMs.Length; attempt++)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
                {
                    fs.Position = 0;
                    fs.Write(bytes, 0, bytes.Length);
                    fs.SetLength(bytes.Length);
                    fs.Flush();
                }

                _lastWrittenDb = db;
                _lastWriteTickMs = Environment.TickCount64;
                LastWriteError = null;
                return true;
            }
            catch (IOException ex)
            {
                lastEx = ex;
                if (attempt < delaysMs.Length) Thread.Sleep(delaysMs[attempt]);
            }
            catch (UnauthorizedAccessException ex)
            {
                lastEx = ex;
                break;
            }
            catch (Exception ex)
            {
                lastEx = ex;
                break;
            }
        }

        _lastWrittenDb = double.NaN;
        LastWriteError = lastEx?.Message;
        return false;
    }

    private static List<string> ReadLinesShared(string path)
    {
        var result = new List<string>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (reader.ReadLine() is string line)
            result.Add(line);
        return result;
    }

    /// <summary>
    /// 确保 config.txt 末尾包含本程序的 Include 行（修改前自动备份）。
    /// 注意：若 ZesilovacAplikaci.txt 已存在，绝不再覆盖为 0 dB，消除启动期与 UI 线程的双写竞态。
    /// </summary>
    public bool EnsureIncluded(out string problem)
    {
        problem = null;
        if (!IsAvailable)
        {
            problem = S.T("Equalizer APO was not found.",
                          "Equalizer APO nebylo nalezeno.",
                          "未找到 Equalizer APO。");
            return false;
        }

        lock (_fileLock)
        {
            try
            {
                var configTxt = Path.Combine(_configDir, "config.txt");
                var lines = File.Exists(configTxt)
                    ? ReadLinesShared(configTxt)
                    : new List<string>();

                bool present = lines.Any(l =>
                {
                    var t = l.Trim();
                    if (t.StartsWith("#")) return false;
                    return t.StartsWith("Include:", StringComparison.OrdinalIgnoreCase)
                           && t.Contains(IncludeFileName, StringComparison.OrdinalIgnoreCase);
                });

                if (!present)
                {
                    var backup = Path.Combine(_configDir, "config.txt.zesilovac-backup");
                    if (File.Exists(configTxt) && !File.Exists(backup))
                        File.Copy(configTxt, backup);

                    if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                        lines.Add("");
                    lines.Add(Marker);
                    lines.Add("Include: " + IncludeFileName);

                    string text = string.Join(Environment.NewLine, lines) + Environment.NewLine;
                    byte[] bytes = Utf8NoBom.GetBytes(text);
                    using var fs = new FileStream(configTxt, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
                    fs.Position = 0;
                    fs.Write(bytes, 0, bytes.Length);
                    fs.SetLength(bytes.Length);
                    fs.Flush();
                }

                // 仅在 Include 目标文件尚不存在时初始化为 0 dB，避免覆盖 UI 线程已写入的有效余量
                var incPath = Path.Combine(_configDir, IncludeFileName);
                if (!File.Exists(incPath))
                    WriteIncludeLocked(0);

                _configStamp = DateTime.MinValue;
            }
            catch (Exception ex)
            {
                problem = ex.Message;
                return false;
            }
        }

        RefreshExternalDb();
        return true;
    }

    /// <summary>同步将本程序的前置放大归零（退出或移交控制时调用）。</summary>
    public void Reset()
    {
        if (!IsAvailable) { OwnDb = 0; return; }
        lock (_fileLock)
        {
            _selfTestDb = null;
            _pendingDb = double.NaN;
            if (!_disposed) _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);
            OwnDb = 0;
            WriteIncludeLocked(0);
        }
    }

    /// <summary>从 Equalizer APO 配置中彻底移除本程序的 Include 行与独立文件。</summary>
    public void RemoveFromConfig()
    {
        if (!IsAvailable) return;
        lock (_fileLock)
        {
            try
            {
                _selfTestDb = null;
                _pendingDb = double.NaN;
                if (!_disposed) _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);

                var configTxt = Path.Combine(_configDir, "config.txt");
                if (File.Exists(configTxt))
                {
                    var kept = ReadLinesShared(configTxt)
                        .Where(l => !l.Trim().Equals(Marker, StringComparison.Ordinal))
                        .Where(l => !l.Trim().Equals(LegacyMarker, StringComparison.Ordinal))
                        .Where(l => !(l.Trim().StartsWith("Include:", StringComparison.OrdinalIgnoreCase)
                                      && l.Contains(IncludeFileName, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                    string text = kept.Count > 0 ? string.Join(Environment.NewLine, kept) + Environment.NewLine : string.Empty;
                    byte[] bytes = Utf8NoBom.GetBytes(text);
                    using var fs = new FileStream(configTxt, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
                    fs.Position = 0;
                    fs.Write(bytes, 0, bytes.Length);
                    fs.SetLength(bytes.Length);
                    fs.Flush();
                }

                var inc = Path.Combine(_configDir, IncludeFileName);
                if (File.Exists(inc)) File.Delete(inc);
                _lastWrittenDb = double.NaN;
                OwnDb = 0;
                LastWriteError = null;
            }
            catch { /* best effort */ }
        }
    }

    public void Dispose()
    {
        lock (_fileLock)
        {
            if (_disposed) return;
            _disposed = true;
            _flushTimer.Dispose();
        }
    }

    public static double GainToDb(double gain) => 20.0 * Math.Log10(Math.Max(gain, 1e-6));

    public static double DbToGain(double db) => Math.Pow(10.0, db / 20.0);
}
