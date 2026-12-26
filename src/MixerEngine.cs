using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ZesilovacAplikaci;

/// <summary>全局设备余量（Headroom）工作模式。</summary>
internal enum HeadroomMode
{
    /// <summary>固定余量模式：余量恒定不变，调单应用或关闭/静音应用绝不影响其他应用。</summary>
    Fixed = 0,

    /// <summary>动态余量模式：平时保持基础余量，仅当某应用拉高超出时才动态扩展。</summary>
    Dynamic = 1,
}

/// <summary>活动音频输出设备及其 Equalizer APO 挂载状态。</summary>
internal sealed class OutputDeviceSlot
{
    public string DeviceId;
    public string FriendlyName;
    public IAudioSessionManager2 Manager;
    public EndpointApoState ApoState;
    public bool IsDefault;
}

/// <summary>单个音频会话句柄（一个应用可同时拥有多个会话）。</summary>
internal sealed class SessionHandle
{
    public IAudioSessionControl2 Control;
    public ISimpleAudioVolume Volume;
    public IAudioMeterInformation Meter;
    public string InstanceId;
    public string DeviceId;
    public string DeviceName;
    public EndpointApoState DeviceApoState;
    public int ProcessId;
    public bool IsSystemSounds;
    public bool Seen;

    /// <summary>最近一次写入该会话的 Windows 音量，避免高频重复 COM 调用。</summary>
    public float LastSet = -1f;

    /// <summary>会话 COM 已失效，下次刷新时自动回收重建。</summary>
    public bool Broken;

    public AudioSessionState State
    {
        get
        {
            try { return Control.GetState(out var s) == 0 ? s : AudioSessionState.Expired; }
            catch { return AudioSessionState.Expired; }
        }
    }
}

/// <summary>混音器列表中的单个应用条目。</summary>
internal sealed class AppEntry
{
    public string Key;                 // .exe 小写完整路径或 "@system"
    public string DisplayName;
    public string ExePath;
    public Icon Icon;
    public bool IsSystemSounds;

    public readonly List<SessionHandle> Sessions = new();

    /// <summary>用户设定的目标增益（1.0 = 100%）。</summary>
    public double Gain = 1.0;
    public bool Muted;

    /// <summary>锁定音量：禁止拖动滑块，且「全部重置为 100%」时跳过该应用。</summary>
    public bool Locked;

    /// <summary>忽略此应用（不接管）：本程序绝不读写其 Windows 会话音量，也不参与全局余量计算。</summary>
    public bool Ignored;

    /// <summary>仅动态余量模式有效：不推高全局设备余量，滑块自动封顶在当前已有余量内。</summary>
    public bool NoPushHeadroom;

    /// <summary>经有效增益换算后的实时听感峰值（0–1），用于电平表绘制。</summary>
    public float Peak;

    /// <summary>应用原始未缩放峰值（0–1）。</summary>
    public float RawPeak;

    /// <summary>响度守护当前放行的瞬时增益。</summary>
    public double DuckGain = 1.0;

    /// <summary>响度守护当前是否正在压限。</summary>
    public bool IsDucking;

    /// <summary>该应用当前在 Windows 音量合成器中的真实会话音量（0–1）。</summary>
    public float WindowsVolume = 1f;

    /// <summary>响度守护作用于该应用的强度（0.0 = 不守护，1.0 = 完整守护）。</summary>
    public double WatchdogStrength = 1.0;

    /// <summary>该应用是否存在至少一个会话位于已生效 APO 的输出设备上。</summary>
    public bool OnApoDevice;

    /// <summary>该应用主要输出设备的友好名称（用于界面提示）。</summary>
    public string PrimaryDeviceName;

    public bool HasActiveSession => Sessions.Any(s => s.State == AudioSessionState.Active);
}

/// <summary>
/// 核心音频混音引擎：管理所有音频输出设备上的会话音量、Equalizer APO 前级余量与响度守护。
///
/// 核心关系：
/// - 在已挂载 APO 的输出设备上：最终听感 = APO 设备余量(Headroom) × 会话音量(Gain / Headroom) = Gain。
/// - 在未挂载 APO 的输出设备上：默认原生 0–100% 独立控制（互不压低）；仅在显式开启比例模式时才使用独立比例余量。
/// - 固定余量模式下 Headroom 恒定，单应用增减/关闭/静音绝不影响其他应用且零 APO 重载。
/// </summary>
internal sealed class MixerEngine : IDisposable
{
    /// <summary>增益硬上限：400% (+12 dB)。</summary>
    public const int MaxGainPercent = 400;

    // PKEY_Device_FriendlyName = {a45c254e-df1c-4efd-8020-67d146a850e0}, 14
    private static readonly PropertyKey PkeyDeviceFriendlyName =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    private readonly PreampBackend _preamp;
    private readonly List<OutputDeviceSlot> _devices = new();
    private readonly Dictionary<string, OutputDeviceSlot> _devicesById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppEntry> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Icon> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _friendlyNameCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _metadataRequested = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SessionHandle> _byInstance = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _pathCache = new();
    private readonly List<(IAudioSessionManager2 Manager, SessionWatcher Watcher)> _watchers = new();
    private Guid _eventContext = Guid.NewGuid();
    private bool _managersReady;
    private bool _handedOff;

    public MixerEngine(PreampBackend preamp) { _preamp = preamp; }

    /// <summary>当系统新增音频会话时触发，通知 UI 刷新列表。</summary>
    public event Action SessionsChanged;

    /// <summary>后台线程完成 exe 图标与版本名称提取后触发（需封送回 UI 线程应用）。</summary>
    public event Action<string, string, Icon> AppMetadataLoaded;

    private sealed class SessionWatcher : IAudioSessionNotification
    {
        private readonly Action<IAudioSessionControl> _onCreated;
        public SessionWatcher(Action<IAudioSessionControl> onCreated) { _onCreated = onCreated; }

        public int OnSessionCreated(IAudioSessionControl newSession)
        {
            try { _onCreated(newSession); } catch { }
            return 0;
        }
    }

    private void OnSessionCreated(IAudioSessionControl session)
    {
        // 严禁在 WASAPI 回调线程内反调 COM 会话 API，防止与音频引擎锁死；仅发异步刷新通知
        SessionsChanged?.Invoke();
    }

    public IEnumerable<AppEntry> Apps => _apps.Values;
    public IReadOnlyList<OutputDeviceSlot> Devices => _devices;
    public PreampBackend Preamp => _preamp;

    public string DiagnosticCounts
    {
        get
        {
            int sessions = 0;
            foreach (var a in _apps.Values) sessions += a.Sessions.Count;
            return $"dev {_devices.Count} | app {_apps.Count} | sess {sessions} | idx {_byInstance.Count} " +
                   $"| path {_pathCache.Count} | ikon {_iconCache.Count}";
        }
    }

    // ------------------------------------------------------------------
    // 余量策略与设备 APO 配置
    // ------------------------------------------------------------------

    /// <summary>余量工作模式：默认固定余量（互不压低、零重载）。</summary>
    public HeadroomMode Mode { get; set; } = HeadroomMode.Fixed;

    /// <summary>固定余量模式下的设备总余量倍率（默认 2.0 = 200% / +6.0 dB）。</summary>
    public double FixedHeadroomGain { get; set; } = 2.0;

    /// <summary>动态余量模式下的基础余量倍率（默认 1.5 = 150% / +3.5 dB）。</summary>
    public double DynamicBaseGain { get; set; } = 1.5;

    /// <summary>动态余量模式下是否保留历史最高增益以防关闭应用后余量回弹。</summary>
    public bool RememberHeadroom { get; set; } = true;

    /// <summary>动态余量模式下历史保存的最高应用增益（1.0 = 100%）。</summary>
    public double RememberedMaxGain { get; set; } = 1.0;

    /// <summary>是否按输出设备隔离 APO 作用域（默认开启：未挂载 APO 的副设备不受主耳机余量连坐压小）。</summary>
    public bool IsolateByDevice { get; set; } = true;

    /// <summary>
    /// 未挂载 APO 设备上的超 100% 策略：
    /// false（默认）= 原生 0–100% 独立控制，绝不压低其他应用；
    /// true = 显式启用比例放大模式（通过压低未忽略的其他应用实现相对放大）。
    /// </summary>
    public bool NoApoRatioMode { get; set; }

    /// <summary>当前 APO 设备的实时余量倍率（>= 1.0）。</summary>
    public double Headroom { get; private set; } = 1.0;

    /// <summary>当前未挂载 APO 设备的独立比例余量倍率（原生模式下恒为 1.0）。</summary>
    public double RatioHeadroom { get; private set; } = 1.0;

    public double HeadroomDb => PreampBackend.GainToDb(Headroom);

    /// <summary>默认播放设备的 ID、名称与真实 APO 挂载状态。</summary>
    public string DefaultDeviceId { get; private set; }
    public string DefaultDeviceName { get; private set; }
    public EndpointApoState DefaultDeviceApoState { get; private set; } = EndpointApoState.NotInstalled;

    /// <summary>当前是否存在至少一个真实启用了 Equalizer APO 的活动播放设备。</summary>
    public bool AnyDeviceHasEffectiveApo =>
        _preamp.IsAvailable && (!IsolateByDevice || _devices.Any(d => IsEffectiveApo(d.ApoState)));

    /// <summary>默认播放设备是否正在走有效的 APO 放大链路。</summary>
    public bool DefaultDeviceUsesApo =>
        _preamp.IsAvailable && (!IsolateByDevice || IsEffectiveApo(DefaultDeviceApoState));

    public static bool IsEffectiveApo(EndpointApoState state) =>
        state is EndpointApoState.Active or EndpointApoState.Unknown;

    /// <summary>判断某应用当前是否处于 APO 放大链路下。</summary>
    public bool UsesApoPipeline(AppEntry app)
    {
        if (!_preamp.IsAvailable) return false;
        if (!IsolateByDevice) return true;
        return app != null && app.OnApoDevice;
    }

    /// <summary>获取某应用在当前模式下的实时缩放分母。</summary>
    public double GetAppHeadroom(AppEntry app)
    {
        if (UsesApoPipeline(app)) return Headroom;
        return NoApoRatioMode ? RatioHeadroom : 1.0;
    }

    /// <summary>计算某应用当前允许拖动的最大增益百分比（受设备 APO 状态与「不推高全局余量」约束）。</summary>
    public int GetAppMaxGainPercent(AppEntry app, int globalLimitPercent)
    {
        int limit = Math.Clamp(globalLimitPercent, 100, MaxGainPercent);
        if (app == null) return limit;

        bool apo = UsesApoPipeline(app);
        if (!apo && !NoApoRatioMode)
            return 100; // 未挂载 APO 且为原生模式：上限严格 100%，不压低其他应用

        if (Mode == HeadroomMode.Fixed)
            return (int)Math.Clamp(Math.Round(FixedHeadroomGain * 100.0), 100, MaxGainPercent);

        // 动态模式下，勾选「不推高全局余量」时封顶在当前已有余量
        if (app.NoPushHeadroom)
        {
            double cur = apo ? Headroom : RatioHeadroom;
            return (int)Math.Clamp(Math.Floor(cur * 100.0 + 0.001), 100, limit);
        }

        return limit;
    }

    // ------------------------------------------------------------------
    // 设备枚举与会话刷新
    // ------------------------------------------------------------------

    private void EnsureManagers()
    {
        if (_managersReady) return;
        ScanDevices(initial: true);
        _managersReady = _devices.Count > 0;
    }

    /// <summary>重新探测活动输出设备、默认播放设备及各端点的 Equalizer APO 挂载状态。</summary>
    public void RefreshDeviceApoStates()
    {
        if (_handedOff) return;
        ScanDevices(initial: false);
        foreach (var app in _apps.Values)
            UpdateAppDeviceFlags(app);
    }

    private void ScanDevices(bool initial)
    {
        IMMDeviceEnumerator enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(
                Type.GetTypeFromCLSID(ComGuids.MMDeviceEnumerator));
            if (enumerator == null) return;

            // 先获取默认多媒体播放设备 ID
            string defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var defDev) == 0 && defDev != null)
            {
                try { defDev.GetId(out defaultId); }
                finally { SafeRelease(defDev); }
            }
            DefaultDeviceId = defaultId;

            if (enumerator.EnumAudioEndpoints(EDataFlow.Render, NativeMethods.DEVICE_STATE_ACTIVE,
                    out var devices) != 0 || devices == null)
                return;

            try
            {
                devices.GetCount(out int count);
                var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) != 0 || device == null) continue;
                    try
                    {
                        if (device.GetId(out string id) != 0 || string.IsNullOrEmpty(id)) continue;
                        activeIds.Add(id);

                        string friendly = ReadDeviceFriendlyName(device) ?? id;
                        var apoState = _preamp.InspectDeviceApo(id);
                        bool isDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);

                        if (_devicesById.TryGetValue(id, out var existing))
                        {
                            existing.FriendlyName = friendly;
                            existing.ApoState = apoState;
                            existing.IsDefault = isDefault;
                        }
                        else
                        {
                            var iid = ComGuids.IAudioSessionManager2;
                            if (device.Activate(ref iid, NativeMethods.CLSCTX_ALL, IntPtr.Zero, out object mgrObj) != 0 || mgrObj == null)
                                continue;

                            var slot = new OutputDeviceSlot
                            {
                                DeviceId = id,
                                FriendlyName = friendly,
                                Manager = (IAudioSessionManager2)mgrObj,
                                ApoState = apoState,
                                IsDefault = isDefault,
                            };
                            _devices.Add(slot);
                            _devicesById[id] = slot;
                        }
                    }
                    finally
                    {
                        SafeRelease(device);
                    }
                }

                // 同步默认设备状态信息
                if (defaultId != null && _devicesById.TryGetValue(defaultId, out var defSlot))
                {
                    DefaultDeviceName = defSlot.FriendlyName;
                    DefaultDeviceApoState = defSlot.ApoState;
                }
                else if (_devices.Count > 0)
                {
                    DefaultDeviceName = _devices[0].FriendlyName;
                    DefaultDeviceApoState = _devices[0].ApoState;
                }
                else
                {
                    DefaultDeviceName = null;
                    DefaultDeviceApoState = _preamp.IsAvailable
                        ? EndpointApoState.NotHookedToDevice
                        : EndpointApoState.NotInstalled;
                }

                // 更新已存在会话上缓存的设备 APO 状态
                foreach (var s in _byInstance.Values)
                {
                    if (s.DeviceId != null && _devicesById.TryGetValue(s.DeviceId, out var dev))
                    {
                        s.DeviceApoState = dev.ApoState;
                        s.DeviceName = dev.FriendlyName;
                    }
                }
            }
            finally
            {
                SafeRelease(devices);
            }
        }
        catch { /* 枚举失败时保持现有设备缓存 */ }
        finally
        {
            SafeRelease(enumerator);
        }
    }

    private static string ReadDeviceFriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(NativeMethods.STGM_READ, out var store) != 0 || store == null)
            return null;
        try
        {
            var key = PkeyDeviceFriendlyName;
            if (store.GetValue(ref key, out var val) != 0) return null;
            try { return val.AsString(); }
            finally { val.Clear(); }
        }
        catch { return null; }
        finally { SafeRelease(store); }
    }

    /// <summary>重新扫描所有活动播放设备上的音频会话。</summary>
    public void Refresh()
    {
        if (_handedOff) return;
        EnsureManagers();

        foreach (var app in _apps.Values)
            foreach (var s in app.Sessions)
                s.Seen = false;

        foreach (var slot in _devices)
        {
            if (slot.Manager.GetSessionEnumerator(out var sessions) != 0 || sessions == null) continue;
            if (sessions.GetCount(out int n) != 0) { SafeRelease(sessions); continue; }

            for (int i = 0; i < n; i++)
            {
                if (sessions.GetSession(i, out var control) != 0 || control == null) continue;

                bool kept = false;
                try
                {
                    if (control is IAudioSessionControl2 ctl2) kept = AddOrUpdate(ctl2, slot);
                }
                catch (COMException) { /* 枚举期间会话消失 */ }

                if (!kept) SafeRelease(control);
            }

            SafeRelease(sessions);
        }

        RegisterWatchers();

        // 清理已退出或失效的会话与空应用
        foreach (var app in _apps.Values.ToList())
        {
            app.Sessions.RemoveAll(s =>
            {
                if (s.Seen && !s.Broken && s.State != AudioSessionState.Expired) return false;
                _byInstance.Remove(s.InstanceId);
                SafeRelease(s.Control);
                return true;
            });

            if (app.Sessions.Count == 0)
            {
                _apps.Remove(app.Key);
            }
            else
            {
                UpdateAppDeviceFlags(app);
            }
        }
    }

    private void UpdateAppDeviceFlags(AppEntry app)
    {
        bool anyApo = false;
        string devName = null;
        for (int i = 0; i < app.Sessions.Count; i++)
        {
            var s = app.Sessions[i];
            if (devName == null && !string.IsNullOrEmpty(s.DeviceName))
                devName = s.DeviceName;
            if (IsEffectiveApo(s.DeviceApoState))
            {
                anyApo = true;
                devName = s.DeviceName;
            }
        }
        app.OnApoDevice = anyApo;
        app.PrimaryDeviceName = devName;
    }

    private void RegisterWatchers()
    {
        if (_devices.Count == 0) return;
        foreach (var slot in _devices)
        {
            if (_watchers.Any(w => ReferenceEquals(w.Manager, slot.Manager))) continue;
            var watcher = new SessionWatcher(OnSessionCreated);
            try
            {
                if (slot.Manager.RegisterSessionNotification(watcher) == 0)
                    _watchers.Add((slot.Manager, watcher));
            }
            catch { }
        }
    }

    private static void SafeRelease(object comObject)
    {
        try { if (comObject != null && Marshal.IsComObject(comObject)) Marshal.ReleaseComObject(comObject); }
        catch { }
    }

    private bool AddOrUpdate(IAudioSessionControl2 ctl2, OutputDeviceSlot slot)
    {
        if (ctl2.GetSessionInstanceIdentifier(out string instanceId) != 0 || instanceId == null) return false;

        if (_byInstance.TryGetValue(instanceId, out var known))
        {
            known.Seen = true;
            known.DeviceId = slot.DeviceId;
            known.DeviceName = slot.FriendlyName;
            known.DeviceApoState = slot.ApoState;
            return false;
        }

        bool isSystem = ctl2.IsSystemSoundsSession() == 0;
        ctl2.GetProcessId(out int pid);

        if (!isSystem && pid == Environment.ProcessId) return false;

        string exePath = isSystem ? null : GetCachedProcessPath(pid);
        string key = isSystem ? "@system" : (exePath ?? "@pid:" + pid);

        if (!_apps.TryGetValue(key, out var app))
        {
            string displayName;
            Icon icon = null;

            if (isSystem)
            {
                displayName = S.T("System sounds", "Systémové zvuky", "系统声音");
            }
            else
            {
                displayName = GetFastDisplayName(ctl2, exePath, pid, out bool hasExplicitDisplayName);
                if (exePath != null)
                {
                    if (_iconCache.TryGetValue(exePath, out var cachedIcon))
                        icon = cachedIcon;

                    if (!hasExplicitDisplayName && _friendlyNameCache.TryGetValue(exePath, out var cachedName) && !string.IsNullOrWhiteSpace(cachedName))
                        displayName = cachedName;

                    if (!_iconCache.ContainsKey(exePath) || (!hasExplicitDisplayName && !_friendlyNameCache.ContainsKey(exePath)))
                        QueueMetadataLoad(exePath, needFriendlyName: !hasExplicitDisplayName);
                }
            }

            app = new AppEntry
            {
                Key = key,
                ExePath = exePath,
                IsSystemSounds = isSystem,
                DisplayName = displayName,
                Icon = icon,
            };
            _apps[key] = app;
        }

        var handle = new SessionHandle
        {
            Control = ctl2,
            InstanceId = instanceId,
            DeviceId = slot.DeviceId,
            DeviceName = slot.FriendlyName,
            DeviceApoState = slot.ApoState,
            ProcessId = pid,
            IsSystemSounds = isSystem,
            Seen = true,
        };

        if (ctl2 is ISimpleAudioVolume vol)
        {
            handle.Volume = vol;
            try
            {
                if (vol.GetMasterVolume(out float cur) == 0)
                    app.WindowsVolume = cur;
            }
            catch { }
        }
        if (ctl2 is IAudioMeterInformation meter) handle.Meter = meter;

        app.Sessions.Add(handle);
        UpdateAppDeviceFlags(app);
        _byInstance[instanceId] = handle;
        return true;
    }

    private static string GetFastDisplayName(IAudioSessionControl2 ctl, string exePath, int pid, out bool hasExplicitDisplayName)
    {
        hasExplicitDisplayName = false;
        try
        {
            if (ctl.GetDisplayName(out string dn) == 0 && !string.IsNullOrWhiteSpace(dn) && !dn.StartsWith("@"))
            {
                hasExplicitDisplayName = true;
                return dn;
            }
        }
        catch { }

        if (exePath != null)
        {
            try
            {
                string fileName = Path.GetFileNameWithoutExtension(exePath);
                if (!string.IsNullOrWhiteSpace(fileName)) return Tidy(fileName);
            }
            catch { }
        }

        try { return Process.GetProcessById(pid).ProcessName; }
        catch { return "PID " + pid; }
    }

    private void QueueMetadataLoad(string exePath, bool needFriendlyName)
    {
        if (string.IsNullOrEmpty(exePath) || !_metadataRequested.Add(exePath)) return;

        Task.Run(() =>
        {
            string friendlyName = null;
            if (needFriendlyName)
            {
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription))
                        friendlyName = Tidy(info.FileDescription);
                }
                catch { }
            }

            Icon icon = null;
            try { icon = Icon.ExtractAssociatedIcon(exePath); } catch { }

            if (_handedOff)
            {
                icon?.Dispose();
                return;
            }

            try { AppMetadataLoaded?.Invoke(exePath, friendlyName, icon); }
            catch { icon?.Dispose(); }
        });
    }

    public AppEntry ApplyLoadedMetadata(string exePath, string friendlyName, Icon icon)
    {
        if (_handedOff)
        {
            icon?.Dispose();
            return null;
        }

        if (_iconCache.TryGetValue(exePath, out var existingIcon))
        {
            if (!ReferenceEquals(existingIcon, icon)) icon?.Dispose();
            icon = existingIcon;
        }
        else
        {
            _iconCache[exePath] = icon;
        }

        if (!_friendlyNameCache.ContainsKey(exePath))
            _friendlyNameCache[exePath] = friendlyName;

        if (!_apps.TryGetValue(exePath, out var app)) return null;

        bool changed = false;
        if (app.Icon == null && icon != null)
        {
            app.Icon = icon;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(friendlyName) &&
            !string.Equals(app.DisplayName, friendlyName, StringComparison.Ordinal))
        {
            app.DisplayName = friendlyName;
            changed = true;
        }

        return changed ? app : null;
    }

    private static string Tidy(string name)
    {
        foreach (var suffix in new[] { "-Win64-Shipping", "-Win32-Shipping", "-WinGDK-Shipping" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                name = name[..^suffix.Length];
        }
        if (name.EndsWith("Client", StringComparison.Ordinal) && name.Length > 6)
            name = name[..^6];
        return name;
    }

    private string GetCachedProcessPath(int pid)
    {
        if (_pathCache.TryGetValue(pid, out string cached)) return cached;
        string path = NativeMethods.GetProcessPath(pid);
        if (_pathCache.Count > 256) _pathCache.Clear();
        _pathCache[pid] = path;
        return path;
    }

    // ------------------------------------------------------------------
    // 单应用控制与核心余量重算
    // ------------------------------------------------------------------

    public void SetGain(AppEntry app, double gain)
    {
        if (app.Locked || app.Ignored) return;
        app.Gain = Math.Clamp(gain, 0.0, MaxGainPercent / 100.0);
        app.DuckGain = app.Gain;
        Apply();
    }

    public void SetMuted(AppEntry app, bool muted)
    {
        if (app.Ignored) return;
        app.Muted = muted;
        Apply();
    }

    public void SetLocked(AppEntry app, bool locked)
    {
        app.Locked = locked;
    }

    public void SetIgnored(AppEntry app, bool ignored)
    {
        if (app.Ignored == ignored) return;
        app.Ignored = ignored;
        if (ignored)
        {
            app.IsDucking = false;
            app.DuckGain = app.Gain;
        }
        Apply();
    }

    public void SetNoPushHeadroom(AppEntry app, bool noPush)
    {
        if (app.NoPushHeadroom == noPush) return;
        app.NoPushHeadroom = noPush;
        Apply();
    }

    public void SetWatchdogStrength(AppEntry app, double strength)
    {
        app.WatchdogStrength = Math.Clamp(strength, 0.0, 1.0);
        if (!IsWatched(app))
        {
            app.DuckGain = app.Gain;
            app.IsDucking = false;
        }
        Apply();
    }

    /// <summary>纯计算辅助：按模式与参与应用增益计算目标余量倍率（便于单测与精准核验）。</summary>
    internal static double ComputeTargetHeadroomGain(
        HeadroomMode mode,
        double fixedGain,
        double dynamicBaseGain,
        bool rememberHeadroom,
        double rememberedMaxGain,
        IEnumerable<double> activeParticipatingGains)
    {
        double cap = MaxGainPercent / 100.0;
        if (mode == HeadroomMode.Fixed)
            return Math.Clamp(fixedGain, 1.0, cap);

        double best = Math.Clamp(dynamicBaseGain, 1.0, cap);
        if (activeParticipatingGains != null)
        {
            foreach (double g in activeParticipatingGains)
            {
                double clamped = Math.Clamp(g, 0.0, cap);
                if (clamped > best) best = clamped;
            }
        }
        if (rememberHeadroom)
        {
            double rem = Math.Clamp(rememberedMaxGain, 1.0, cap);
            if (rem > best) best = rem;
        }
        return best;
    }

    /// <summary>纯计算辅助：计算单个会话应写入 Windows 音量合成器的目标值（0–1）。</summary>
    internal static float ComputeSessionVolume(
        double effectiveGain,
        bool muted,
        bool noPushHeadroom,
        HeadroomMode mode,
        double headroom)
    {
        if (muted) return 0f;
        double h = Math.Max(1.0, headroom);
        double gain = (mode == HeadroomMode.Dynamic && noPushHeadroom)
            ? Math.Min(effectiveGain, h)
            : effectiveGain;
        return (float)Math.Clamp(gain / h, 0.0, 1.0);
    }

    /// <summary>
    /// 重新计算 APO 设备余量与非 APO 设备比例余量，并按防爆音安全顺序应用到 APO 与各应用会话。
    /// </summary>
    public void Apply()
    {
        if (_handedOff) return;
        _preamp.RefreshExternalDb();

        bool anyApo = AnyDeviceHasEffectiveApo;

        // 1. 计算 APO 主余量（仅纳入参与 APO 链路、未忽略、未勾选不推高的应用；静音不再触发余量收缩抖动）
        double apoNeededGain = 1.0;
        double newApoHeadroom = 1.0;
        double apoNeededDb = 0.0;

        if (anyApo)
        {
            var apoGains = new List<double>();
            foreach (var app in _apps.Values)
            {
                if (app.Ignored || app.NoPushHeadroom) continue;
                if (!UsesApoPipeline(app)) continue;
                apoGains.Add(app.Gain);
            }

            apoNeededGain = ComputeTargetHeadroomGain(
                Mode,
                FixedHeadroomGain,
                DynamicBaseGain,
                RememberHeadroom,
                RememberedMaxGain,
                apoGains);

            apoNeededDb = PreampBackend.GainToDb(apoNeededGain);
            double achievedDb = Math.Max(apoNeededDb, _preamp.ExternalDb);
            newApoHeadroom = Math.Max(1.0, PreampBackend.DbToGain(achievedDb));
        }
        else if (_preamp.IsAvailable)
        {
            // 已装 APO 但当前无设备生效时，不向 APO 叠加额外 dB，只保持 0 dB
            apoNeededDb = 0.0;
            newApoHeadroom = 1.0;
        }

        // 2. 计算非 APO 设备的独立比例余量（默认原生模式恒为 1.0，绝不压低其他应用）
        double newRatioHeadroom = 1.0;
        if (NoApoRatioMode)
        {
            var nonApoGains = new List<double>();
            foreach (var app in _apps.Values)
            {
                if (app.Ignored || app.NoPushHeadroom) continue;
                if (UsesApoPipeline(app)) continue;
                nonApoGains.Add(app.Gain);
            }

            newRatioHeadroom = ComputeTargetHeadroomGain(
                Mode,
                FixedHeadroomGain,
                DynamicBaseGain,
                RememberHeadroom,
                RememberedMaxGain,
                nonApoGains);
        }

        RatioHeadroom = newRatioHeadroom;

        // 3. 安全顺序：余量升高先降会话再抬 APO；余量降低先降 APO 再抬会话，杜绝瞬态爆音
        bool rising = newApoHeadroom > Headroom + 1e-6;

        if (rising)
        {
            Headroom = newApoHeadroom;
            ApplySessionVolumes();
            if (_preamp.IsAvailable)
            {
                if (anyApo) _preamp.EnsureHeadroomDb(apoNeededDb);
                else _preamp.SetOwnDb(0);
            }
        }
        else
        {
            if (_preamp.IsAvailable)
            {
                if (anyApo) _preamp.EnsureHeadroomDb(apoNeededDb);
                else _preamp.SetOwnDb(0);
            }
            Headroom = newApoHeadroom;
            ApplySessionVolumes();
        }
    }

    private void ApplySessionVolumes()
    {
        foreach (var app in _apps.Values)
        {
            // 被忽略的应用彻底放手，绝不读写其 Windows 会话音量
            if (app.Ignored) continue;

            double effGain = EffectiveGain(app);
            foreach (var s in app.Sessions)
            {
                if (s.Volume == null) continue;
                bool sessionUsesApo = _preamp.IsAvailable && (!IsolateByDevice || IsEffectiveApo(s.DeviceApoState));
                double denom = sessionUsesApo ? Headroom : (NoApoRatioMode ? RatioHeadroom : 1.0);
                float target = ComputeSessionVolume(effGain, app.Muted, app.NoPushHeadroom, Mode, denom);

                try
                {
                    if (s.Volume.GetMasterVolume(out float cur) == 0 && Math.Abs(cur - target) < 0.0005f)
                    {
                        s.LastSet = target;
                        continue;
                    }
                    s.Volume.SetMasterVolume(target, ref _eventContext);
                    s.LastSet = target;
                }
                catch (COMException) { }
            }
        }
    }

    // ------------------------------------------------------------------
    // 响度守护（防爆音）
    // ------------------------------------------------------------------

    public bool WatchdogEnabled { get; set; }
    public double Ceiling { get; set; } = 1.0;
    public double Floor { get; set; } = 1.0;
    private bool WatchesEverything => Floor < 0.999;
    public int AttackMs { get; set; } = 100;
    public int ReleaseMs { get; set; } = 1000;
    public double Smoothness { get; set; } = 1.0;

    public const int TickMs = 16;
    public const int IdleTickMs = 40;

    public bool NeedsFastTick
    {
        get
        {
            if (!WatchdogEnabled) return false;
            foreach (var app in _apps.Values)
            {
                if (app.Ignored || app.Muted || app.WatchdogStrength <= 0.001) continue;
                if (WatchesEverything || app.Gain > 1.0) return true;
            }
            return false;
        }
    }

    private readonly Stopwatch _tickClock = Stopwatch.StartNew();
    private double _lastTickMs;

    private static double CoefFromMs(int ms, double dt)
        => Math.Min(1.0, 1.0 - Math.Exp(-dt / Math.Max(0.5, ms / 3.0)));

    private double StepToward(double current, double target, int ms, double range, double dt)
    {
        double distance = target - current;
        if (Math.Abs(distance) < 1e-6) return 0;

        double exponential = distance * CoefFromMs(ms, dt);
        double perTick = Math.Max(range, 0.05) * dt / Math.Max(1.0, ms);
        double linear = Math.Sign(distance) * Math.Min(perTick, Math.Abs(distance));

        double s = Math.Clamp(Smoothness, 0.0, 1.0);
        return linear * (1.0 - s) + exponential * s;
    }

    private bool IsWatched(AppEntry app)
        => WatchdogEnabled && !app.Ignored && app.WatchdogStrength > 0.001 && (app.Gain > 1.0 || WatchesEverything);

    private double EffectiveGain(AppEntry app)
    {
        double baseGain = IsWatched(app) ? app.DuckGain : app.Gain;
        if (!UsesApoPipeline(app) && !NoApoRatioMode)
            return Math.Min(baseGain, 1.0);
        if (Mode == HeadroomMode.Dynamic && app.NoPushHeadroom)
            return Math.Min(baseGain, GetAppHeadroom(app));
        return baseGain;
    }

    public bool MetersVisible { get; set; } = true;

    private double _volumeReadAge;
    private const double VolumeReadPeriodMs = 250;

    public void UpdateMeters()
    {
        if (_handedOff) return;

        double now = _tickClock.Elapsed.TotalMilliseconds;
        double dt = Math.Clamp(now - _lastTickMs, 1.0, 200.0);
        _lastTickMs = now;

        _volumeReadAge += dt;
        bool readVolumes = MetersVisible && _volumeReadAge >= VolumeReadPeriodMs;
        if (readVolumes) _volumeReadAge = 0;

        foreach (var app in _apps.Values)
        {
            bool watched = IsWatched(app);

            float peak = 0f;
            if (watched || MetersVisible)
            {
                for (int i = 0; i < app.Sessions.Count; i++)
                {
                    var s = app.Sessions[i];
                    if (s.Meter == null) continue;
                    try { if (s.Meter.GetPeakValue(out float p) == 0 && p > peak) peak = p; }
                    catch (COMException) { s.Broken = true; }
                }
            }
            app.RawPeak = peak;

            if (readVolumes)
            {
                for (int i = 0; i < app.Sessions.Count; i++)
                {
                    var s = app.Sessions[i];
                    if (s.Volume == null) continue;
                    try { if (s.Volume.GetMasterVolume(out float v) == 0) app.WindowsVolume = v; }
                    catch (COMException) { s.Broken = true; }
                    break;
                }
            }

            if (watched)
            {
                double maxGain = EffectiveMaxGainForWatchdog(app);
                double lo = Math.Min(Floor, maxGain);
                double allowed = peak > 0.0005f
                    ? Math.Clamp(Ceiling / peak, lo, maxGain)
                    : maxGain;

                double strength = Math.Clamp(app.WatchdogStrength, 0.0, 1.0);
                if (strength < 1.0)
                {
                    allowed = maxGain + (allowed - maxGain) * strength;
                    lo = maxGain + (lo - maxGain) * strength;
                }

                int ms = allowed < app.DuckGain ? AttackMs : ReleaseMs;
                app.DuckGain += StepToward(app.DuckGain, allowed, ms, maxGain - lo, dt);
                app.DuckGain = Math.Clamp(app.DuckGain, lo, maxGain);
                app.IsDucking = app.DuckGain < maxGain - 0.02;
            }
            else
            {
                app.DuckGain = app.Gain;
                app.IsDucking = false;
            }

            double displayScale = app.Ignored
                ? app.WindowsVolume * (UsesApoPipeline(app) ? Headroom : 1.0)
                : EffectiveGain(app);
            app.Peak = (float)Math.Min(1.0, peak * displayScale);
        }

        if (WatchdogEnabled) PushDuckedVolumes();
    }

    private double EffectiveMaxGainForWatchdog(AppEntry app)
    {
        if (!UsesApoPipeline(app) && !NoApoRatioMode) return Math.Min(app.Gain, 1.0);
        if (Mode == HeadroomMode.Dynamic && app.NoPushHeadroom) return Math.Min(app.Gain, GetAppHeadroom(app));
        return app.Gain;
    }

    private void PushDuckedVolumes()
    {
        foreach (var app in _apps.Values)
        {
            if (app.Ignored || app.Muted || !IsWatched(app)) continue;

            double effGain = EffectiveGain(app);
            foreach (var s in app.Sessions)
            {
                if (s.Volume == null) continue;
                bool sessionUsesApo = _preamp.IsAvailable && (!IsolateByDevice || IsEffectiveApo(s.DeviceApoState));
                double denom = sessionUsesApo ? Headroom : (NoApoRatioMode ? RatioHeadroom : 1.0);
                float target = ComputeSessionVolume(effGain, false, app.NoPushHeadroom, Mode, denom);

                if (Math.Abs(s.LastSet - target) < 0.002f) continue;
                try
                {
                    s.Volume.SetMasterVolume(target, ref _eventContext);
                    s.LastSet = target;
                }
                catch (COMException) { }
            }
        }
    }

    // ------------------------------------------------------------------
    // 退出交接与还原
    // ------------------------------------------------------------------

    /// <summary>退出程序时平滑交还音量控制权：先撤除本程序 APO 前置放大，再按用户原有 Preamp 还原各托管应用音量。</summary>
    public void HandOff()
    {
        if (_handedOff) return;
        _handedOff = true;

        _preamp.RefreshExternalDb();
        double external = Math.Max(1.0, PreampBackend.DbToGain(_preamp.ExternalDb));

        _preamp.Reset();
        Headroom = external;
        RatioHeadroom = 1.0;

        foreach (var app in _apps.Values)
        {
            if (app.Ignored) continue;
            foreach (var s in app.Sessions)
            {
                if (s.Volume == null) continue;
                bool sessionUsesApo = _preamp.IsAvailable && (!IsolateByDevice || IsEffectiveApo(s.DeviceApoState));
                double denom = sessionUsesApo ? external : 1.0;
                float target = app.Muted ? 0f : (float)Math.Clamp(app.Gain / denom, 0.0, 1.0);
                try { s.Volume.SetMasterVolume(target, ref _eventContext); }
                catch { }
            }
        }
    }

    public void ShutdownFast()
    {
        _handedOff = true;
        try { _preamp.Reset(); } catch { }
    }

    public void RevertToDefaults()
    {
        _preamp.Reset();
        Headroom = 1.0;
        RatioHeadroom = 1.0;

        foreach (var app in _apps.Values)
        {
            if (app.Ignored) continue;
            foreach (var s in app.Sessions)
            {
                if (s.Volume == null) continue;
                try { s.Volume.SetMasterVolume(1f, ref _eventContext); }
                catch { }
            }
        }
    }

    public void Dispose()
    {
        if (_handedOff)
        {
            _watchers.Clear();
            _apps.Clear();
            _devices.Clear();
            _devicesById.Clear();
            foreach (var icon in _iconCache.Values) icon?.Dispose();
            _iconCache.Clear();
            _preamp.Dispose();
            return;
        }

        foreach (var (mgr, watcher) in _watchers)
        {
            try { mgr.UnregisterSessionNotification(watcher); } catch { }
        }
        _watchers.Clear();

        HandOff();
        foreach (var icon in _iconCache.Values) icon?.Dispose();
        _iconCache.Clear();
        _apps.Clear();
        _devices.Clear();
        _devicesById.Clear();
        _preamp.Dispose();
    }
}
