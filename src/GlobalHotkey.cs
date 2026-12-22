namespace ZesilovacAplikaci;

internal enum HotkeyStatus { None, Registered, Conflict }

/// <summary>
/// 全局快捷键定义（修饰键 + 主键），可编码为单个数值存入现有 JSON 配置字典。
/// </summary>
internal readonly struct HotkeySpec : IEquatable<HotkeySpec>
{
    public uint Modifiers { get; }
    public Keys Key { get; }

    public bool IsEmpty => Key == Keys.None;

    public static readonly HotkeySpec Empty = new(0, Keys.None);

    /// <summary>默认全局唤起快捷键：Ctrl + Alt + V。</summary>
    public static readonly HotkeySpec Default = new(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, Keys.V);

    public HotkeySpec(uint modifiers, Keys key)
    {
        // 只保留标准 4 个修饰位（Alt/Ctrl/Shift/Win）
        Modifiers = modifiers & 0x000F;
        Key = key & Keys.KeyCode;
    }

    public double Encode() => IsEmpty ? 0.0 : (Modifiers * 65536.0) + (int)Key;

    public static HotkeySpec Decode(double encoded)
    {
        long raw = (long)Math.Round(encoded);
        if (raw <= 0) return Empty;
        uint mods = (uint)((raw >> 16) & 0x000F);
        var key = (Keys)(raw & 0xFFFF);
        if (key == Keys.None) return Empty;
        return new HotkeySpec(mods, key);
    }

    public string Format()
    {
        if (IsEmpty) return S.T("Not set", "Nenastaveno", "未设置");

        var parts = new List<string>(5);
        if ((Modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((Modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((Modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((Modifiers & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(FormatKeyName(Key));
        return string.Join(" + ", parts);
    }

    private static string FormatKeyName(Keys key) => key switch
    {
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => "Num" + (key - Keys.NumPad0),
        Keys.Oemtilde => "`",
        Keys.OemMinus => "-",
        Keys.Oemplus => "=",
        Keys.OemOpenBrackets => "[",
        Keys.OemCloseBrackets => "]",
        Keys.OemPipe => "\\",
        Keys.OemSemicolon => ";",
        Keys.OemQuotes => "'",
        Keys.Oemcomma => ",",
        Keys.OemPeriod => ".",
        Keys.OemQuestion => "/",
        Keys.Space => "Space",
        _ => key.ToString(),
    };

    /// <summary>判断是否为独立修饰键（不能单独作为主键）。</summary>
    public static bool IsModifierKey(Keys key) => key is
        Keys.ControlKey or Keys.LControlKey or Keys.RControlKey or
        Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey or
        Keys.Menu or Keys.LMenu or Keys.RMenu or
        Keys.LWin or Keys.RWin or Keys.None;

    /// <summary>无修饰键时仅允许 F1-F12 功能键，避免抢占常规打字按键。</summary>
    public static bool IsValid(uint modifiers, Keys key)
    {
        if (IsModifierKey(key)) return false;
        if (modifiers != 0) return true;
        return key is >= Keys.F1 and <= Keys.F12;
    }

    public bool Equals(HotkeySpec other) => Modifiers == other.Modifiers && Key == other.Key;
    public override bool Equals(object obj) => obj is HotkeySpec other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Modifiers, Key);
    public static bool operator ==(HotkeySpec a, HotkeySpec b) => a.Equals(b);
    public static bool operator !=(HotkeySpec a, HotkeySpec b) => !a.Equals(b);
}

/// <summary>
/// 使用独立隐藏消息窗口（NativeWindow）承载 Win32 RegisterHotKey。
/// 这样无论主窗体因 ShowInTaskbar / TopMost / Hide 触发多少次 HWND 重建，
/// 全局快捷键句柄都永远稳定不丢失。
/// </summary>
internal sealed class GlobalHotkeyManager : IDisposable
{
    public const int ToggleWindowId = 0x5A01;

    private sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action Pressed;

        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == ToggleWindowId)
            {
                Pressed?.Invoke();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    private HotkeyWindow _window;
    private bool _registered;

    public event Action HotkeyPressed;

    public HotkeySpec Current { get; private set; } = HotkeySpec.Empty;
    public HotkeyStatus Status { get; private set; } = HotkeyStatus.None;

    private void EnsureWindow()
    {
        if (_window != null) return;
        _window = new HotkeyWindow();
        _window.Pressed += () => HotkeyPressed?.Invoke();
    }

    public bool Apply(HotkeySpec spec)
    {
        Unregister();
        Current = spec;

        if (spec.IsEmpty)
        {
            Status = HotkeyStatus.None;
            return true;
        }

        EnsureWindow();
        if (NativeMethods.RegisterHotKey(_window.Handle, ToggleWindowId,
                spec.Modifiers | NativeMethods.MOD_NOREPEAT, (uint)spec.Key))
        {
            _registered = true;
            Status = HotkeyStatus.Registered;
            return true;
        }

        Status = HotkeyStatus.Conflict;
        return false;
    }

    public void Unregister()
    {
        if (_registered && _window != null && _window.Handle != IntPtr.Zero)
        {
            try { NativeMethods.UnregisterHotKey(_window.Handle, ToggleWindowId); } catch { }
        }
        _registered = false;
        Status = HotkeyStatus.None;
    }

    public void Dispose()
    {
        Unregister();
        _window?.Dispose();
        _window = null;
    }
}
