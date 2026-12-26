using System.Drawing;
using System.Drawing.Drawing2D;

namespace ZesilovacAplikaci;

/// <summary>现代化圆角应用音量卡片：图标、应用名称、实时电平表、增益滑块、静音、单应用策略与响度守护强度。</summary>
internal sealed class AppRow : UserControl
{
    private readonly PictureBox _icon = new();
    private readonly Label _name = new();
    private readonly Label _percent = new();
    private readonly GainSlider _slider = new();
    private readonly ModernButton _mute = new();
    private readonly ModernButton _policy = new();
    private readonly ModernButton _watchdog = new();
    private readonly ContextMenuStrip _policyMenu = new();
    private readonly ContextMenuStrip _watchdogMenu = new();
    private readonly PeakMeter _meter = new();

    private readonly ToolStripMenuItem _miLock = new() { CheckOnClick = false };
    private readonly ToolStripMenuItem _miIgnore = new() { CheckOnClick = false };
    private readonly ToolStripMenuItem _miNoPush = new() { CheckOnClick = false };
    private readonly ToolStripSeparator _miSep = new();
    private readonly ToolStripMenuItem _miResetOne = new();

    /// <summary>预设的响度守护强度挡位。</summary>
    private static readonly int[] StrengthPresets = { 0, 25, 50, 75, 100 };

    /// <summary>与主窗口列头共享的坐标基准，确保在 900px 及高 DPI 下对齐精准、零截断。</summary>
    public const int NameX = 64;
    public const int NameWidth = 204;
    public const int SliderX = 278;
    public const int SliderWidth = 258;
    public const int PercentX = 542;
    public const int MuteX = 610;
    public const int PolicyX = 650;
    public const int PolicyWidth = 66;
    public const int WatchdogX = 732;

    /// <summary>全局复用一个 ToolTip 实例，减少系统窗口句柄开销。</summary>
    private static readonly ToolTip Tips = new()
    {
        AutoPopDelay = 15000,
        InitialDelay = 300,
        ReshowDelay = 150,
        ShowAlways = true,
    };

    private bool _suppress;
    private bool _wasDucking;
    private int _ceilingMark;
    private bool _hovered;
    private bool _dynamicMode;
    private bool _watchdogAvailable = true;
    private bool _nativeOnlyDevice;

    private Font _boldFont;
    private Font _regularFont;

    public AppEntry Entry { get; }
    public event Action<AppEntry, double> GainChanged;
    public event Action<AppEntry, bool> MuteChanged;
    public event Action<AppEntry, double> WatchdogStrengthChanged;
    public event Action<AppEntry, bool> LockedChanged;
    public event Action<AppEntry, bool> IgnoredChanged;
    public event Action<AppEntry, bool> NoPushChanged;

    public AppRow(AppEntry entry)
    {
        Entry = entry;
        Height = 72;
        Width = 828;
        Margin = new Padding(0, 0, 0, 8);
        BackColor = UiTheme.CanvasBg;
        Font = UiTheme.CreateFont(9f);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        _icon.SetBounds(16, 20, 32, 32);
        _icon.SizeMode = PictureBoxSizeMode.Zoom;
        _icon.BackColor = Color.Transparent;
        if (entry.Icon != null)
        {
            try { _icon.Image = entry.Icon.ToBitmap(); } catch { }
        }

        _name.SetBounds(NameX, 12, NameWidth, 24);
        _name.Text = entry.DisplayName;
        _name.AutoEllipsis = true;
        _name.BackColor = UiTheme.CardBg;
        _name.ForeColor = UiTheme.TextPrimary;
        _boldFont = UiTheme.CreateFont(9f, FontStyle.Bold);
        _regularFont = UiTheme.CreateFont(9f, FontStyle.Regular);
        _name.Font = _boldFont;

        _meter.SetBounds(NameX, 44, NameWidth, 7);

        _slider.SetBounds(SliderX, 12, SliderWidth, 48);
        _slider.BackColor = UiTheme.CardBg;
        _slider.Maximum = MixerEngine.MaxGainPercent;
        _slider.Value = (int)Math.Round(entry.Gain * 100);
        _slider.CurrentPercent = _slider.Value;
        _slider.ValueChanged += (_, _) =>
        {
            if (_suppress || Entry.Locked || Entry.Ignored) return;
            _slider.CurrentPercent = _slider.Value;
            UpdatePercentLabel();
            GainChanged?.Invoke(Entry, _slider.Value / 100.0);
        };
        _slider.DoubleClick += (_, _) =>
        {
            if (Entry.Locked || Entry.Ignored) return;
            SetGain(1.0, notify: true);
        };

        _percent.SetBounds(PercentX, 24, 62, 24);
        _percent.BackColor = UiTheme.CardBg;
        _percent.TextAlign = ContentAlignment.MiddleRight;

        _mute.SetBounds(MuteX, 22, 34, 28);
        _mute.Variant = ButtonVariant.Pill;
        _mute.Font = UiTheme.CreateFont(8.5f, FontStyle.Bold);
        _mute.Click += (_, _) =>
        {
            if (Entry.Ignored) return;
            Entry.Muted = !Entry.Muted;
            UpdateMuteVisual();
            MuteChanged?.Invoke(Entry, Entry.Muted);
        };

        _policy.SetBounds(PolicyX, 22, PolicyWidth, 28);
        _policy.Variant = ButtonVariant.Pill;
        _policy.Font = UiTheme.CreateFont(8.25f, FontStyle.Bold);
        _policy.Click += (_, _) => ShowPolicyMenu();

        _miLock.Click += (_, _) =>
        {
            Entry.Locked = !Entry.Locked;
            UpdatePolicyVisual();
            LockedChanged?.Invoke(Entry, Entry.Locked);
        };
        _miIgnore.Click += (_, _) =>
        {
            Entry.Ignored = !Entry.Ignored;
            UpdatePolicyVisual();
            IgnoredChanged?.Invoke(Entry, Entry.Ignored);
        };
        _miNoPush.Click += (_, _) =>
        {
            Entry.NoPushHeadroom = !Entry.NoPushHeadroom;
            UpdatePolicyVisual();
            NoPushChanged?.Invoke(Entry, Entry.NoPushHeadroom);
        };
        _miResetOne.Click += (_, _) =>
        {
            if (Entry.Locked || Entry.Ignored) return;
            Entry.Muted = false;
            UpdateMuteVisual();
            MuteChanged?.Invoke(Entry, false);
            SetGain(1.0, notify: true);
        };
        _policyMenu.Items.AddRange(new ToolStripItem[] { _miLock, _miIgnore, _miNoPush, _miSep, _miResetOne });

        _watchdog.SetBounds(WatchdogX, 22, 64, 28);
        _watchdog.Variant = ButtonVariant.Pill;
        _watchdog.Font = UiTheme.CreateFont(8.5f, FontStyle.Bold);
        _watchdog.Click += (_, _) => ShowStrengthMenu();

        foreach (int preset in StrengthPresets)
        {
            int value = preset;
            var item = new ToolStripMenuItem(preset + " %");
            item.Click += (_, _) => SetWatchdogStrength(value / 100.0, notify: true);
            _watchdogMenu.Items.Add(item);
        }

        Controls.AddRange(new Control[] { _icon, _name, _meter, _slider, _percent, _mute, _policy, _watchdog });

        foreach (Control c in Controls)
        {
            c.MouseEnter += (_, _) => SetCardHover(true);
            c.MouseLeave += (_, _) => UpdateHoverFromCursor();
        }

        UpdatePercentLabel();
        UpdateMuteVisual();
        UpdatePolicyVisual();
        RefreshLanguage();
    }

    private void SetCardHover(bool hover)
    {
        if (_hovered == hover) return;
        _hovered = hover;
        Color card = _hovered ? UiTheme.CardHoverBg : UiTheme.CardBg;
        _name.BackColor = card;
        _slider.BackColor = card;
        _percent.BackColor = card;
        Invalidate();
    }

    private void UpdateHoverFromCursor()
    {
        var pt = PointToClient(Cursor.Position);
        SetCardHover(ClientRectangle.Contains(pt));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetCardHover(true); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); UpdateHoverFromCursor(); }

    public void RefreshMetadata()
    {
        if (!string.Equals(_name.Text, Entry.DisplayName, StringComparison.Ordinal))
            _name.Text = Entry.DisplayName;

        if (_icon.Image == null && Entry.Icon != null)
        {
            try
            {
                _icon.Image = Entry.Icon.ToBitmap();
                Invalidate(new Rectangle(12, 16, 40, 40));
            }
            catch { }
        }

        UpdateAppTooltip();
    }

    private void UpdateAppTooltip()
    {
        var lines = new List<string> { Entry.DisplayName };
        if (!string.IsNullOrEmpty(Entry.PrimaryDeviceName))
        {
            string devTag = _nativeOnlyDevice
                ? S.T($"Output: {Entry.PrimaryDeviceName} (No APO · Native 0–100%)",
                      $"Výstup: {Entry.PrimaryDeviceName} (Bez APO · 0–100 %)",
                      $"输出设备：{Entry.PrimaryDeviceName}（未挂 APO · 原生 0–100%）")
                : S.T($"Output: {Entry.PrimaryDeviceName}",
                      $"Výstup: {Entry.PrimaryDeviceName}",
                      $"输出设备：{Entry.PrimaryDeviceName}");
            lines.Add(devTag);
        }
        if (!string.IsNullOrEmpty(Entry.ExePath))
            lines.Add(Entry.ExePath);

        string tip = string.Join("\n", lines);
        Tips.SetToolTip(_name, tip);
        Tips.SetToolTip(_icon, tip);
    }

    public void RefreshLanguage()
    {
        if (Entry.IsSystemSounds)
        {
            Entry.DisplayName = S.T("System sounds", "Systémové zvuky", "系统声音");
            _name.Text = Entry.DisplayName;
        }
        _mute.Text = S.T("M", "M", "静");

        _miLock.Text = S.T("Lock volume (prevent accidental drag & reset)",
                           "Zamknout hlasitost (chrání před změnou a resetem)",
                           "锁定音量（防误拖、不被“全部重置”影响）");
        _miIgnore.Text = S.T("Ignore app (do not touch Windows volume)",
                             "Ignorovat aplikaci (nesahat na hlasitost Windows)",
                             "忽略此应用（完全不接管 Windows 系统音量）");
        _miNoPush.Text = S.T("Don't push headroom (cap to current headroom)",
                             "Nezvedat rezervu (max. po aktuální rezervu)",
                             "不推高全局余量（仅在现有余量内调节）");
        _miResetOne.Text = S.T("Reset this app to 100 %",
                               "Vrátit tuto aplikaci na 100 %",
                               "仅重置此应用为 100%");

        UpdateAppTooltip();

        Tips.SetToolTip(_meter, S.T(
            "Live perceived peak meter (green: normal, orange: > -2 dBFS, red: near clipping).",
            "Živý špičkový metr slyšené hlasitosti (zelená: v pořádku, oranžová: silné, červená: blízko ořezu).",
            "实时听感峰值电平表（翠绿：正常，琥珀：较响 >80%，珊瑚红：接近削波 >97%）。"));

        Tips.SetToolTip(_slider, S.T(
            "Drag to set target gain. Double-click or press Home to reset to 100 %; wheel or Left/Right adjusts by 5 %.\n" +
            "Tick marks show 100 % original volume, watchdog ceiling, and current Windows mixer level.",
            "Táhni pro nastavení zesílení. Dvojklik nebo Home vrátí 100 %; kolečko a šipky po 5 %.\n" +
            "Rysky ukazují původních 100 %, strop hlídače a aktuální hlasitost ve směšovači Windows.",
            "拖动调整此应用目标增益。双击滑块或按 Home 键恢复 100%，滚轮与左右方向键步进 5%。\n" +
            "轨道刻度依次表示：100% 原始音量、琥珀色响度上限线、以及当前 Windows 混音器实际音量。"));

        Tips.SetToolTip(_percent, S.T(
            "Target gain for this app. Teal bold = boosted above 100 %; amber = ducked by watchdog; muted gray = ignored.",
            "Nastavené zesílení této aplikace. Zeleně tučně = nad 100 %; oranžově = hlídač ubírá; šedě = ignorováno.",
            "此应用的目标增益。翠绿加粗 = 高于 100% 放大；琥珀色 = 响度守护正在压限；灰色“忽略” = 未接管。"));

        Tips.SetToolTip(_mute, S.T("Mute or unmute this app", "Ztlumit nebo zrušit ztlumení aplikace", "静音或取消静音此应用"));
        UpdatePolicyVisual();
        UpdateWatchdogVisual();
        _slider.RefreshLanguage();
    }

    private void ShowPolicyMenu()
    {
        _miLock.Checked = Entry.Locked;
        _miIgnore.Checked = Entry.Ignored;
        _miNoPush.Checked = Entry.NoPushHeadroom;
        _miNoPush.Visible = _dynamicMode;
        _miNoPush.Enabled = !Entry.Ignored;
        _miLock.Enabled = !Entry.Ignored;
        _miResetOne.Enabled = !Entry.Locked && !Entry.Ignored;

        _policyMenu.Show(_policy, new Point(0, _policy.Height + 2));
    }

    private void ShowStrengthMenu()
    {
        int current = (int)Math.Round(Entry.WatchdogStrength * 100);
        for (int i = 0; i < _watchdogMenu.Items.Count; i++)
        {
            if (_watchdogMenu.Items[i] is ToolStripMenuItem item)
                item.Checked = StrengthPresets[i] == current;
        }
        _watchdogMenu.Show(_watchdog, new Point(0, _watchdog.Height + 2));
    }

    public void SetModeContext(bool dynamicMode, bool nativeOnlyDevice)
    {
        bool changed = _dynamicMode != dynamicMode || _nativeOnlyDevice != nativeOnlyDevice;
        _dynamicMode = dynamicMode;
        _nativeOnlyDevice = nativeOnlyDevice;
        if (changed)
        {
            UpdatePolicyVisual();
            UpdateAppTooltip();
        }
    }

    public void SetWatchdogStrength(double strength, bool notify)
    {
        Entry.WatchdogStrength = Math.Clamp(strength, 0.0, 1.0);
        UpdateWatchdogVisual();
        ApplyCeilingMark();
        if (notify) WatchdogStrengthChanged?.Invoke(Entry, Entry.WatchdogStrength);
    }

    /// <summary>
    /// 更新滑块最大刻度。clampGain=true 表示用户主动调低全局上限，需把超出值一并回写保存；
    /// clampGain=false 时仅作视觉上限对齐，不破坏已保存的历史目标增益。
    /// </summary>
    public void SetLimit(int limitPercent, bool clampGain = false)
    {
        int limit = Math.Clamp(limitPercent, 100, MixerEngine.MaxGainPercent);
        if (_slider.Maximum == limit) return;

        int desiredVal = (int)Math.Round(Entry.Gain * 100);
        if (limit < _slider.Value)
        {
            _suppress = true;
            _slider.Maximum = limit;
            _slider.Value = limit;
            _slider.CurrentPercent = limit;
            _suppress = false;
            UpdatePercentLabel();

            if (clampGain && !Entry.Locked && !Entry.Ignored)
                GainChanged?.Invoke(Entry, limit / 100.0);
        }
        else
        {
            _suppress = true;
            _slider.Maximum = limit;
            int restored = Math.Clamp(desiredVal, _slider.Minimum, limit);
            _slider.Value = restored;
            _slider.CurrentPercent = restored;
            _suppress = false;
            UpdatePercentLabel();
        }
    }

    public void SetGain(double gain, bool notify)
    {
        _suppress = true;
        _slider.Value = (int)Math.Clamp(Math.Round(gain * 100), _slider.Minimum, _slider.Maximum);
        _slider.CurrentPercent = _slider.Value;
        _suppress = false;
        UpdatePercentLabel();
        if (notify) GainChanged?.Invoke(Entry, _slider.Value / 100.0);
    }

    public void SetShowPeakOnSlider(bool show) => _slider.ShowPeak = show;

    public void SetCeilingMark(int percent)
    {
        _ceilingMark = percent;
        ApplyCeilingMark();
    }

    private void ApplyCeilingMark()
        => _slider.CeilingMark = !Entry.Ignored && Entry.WatchdogStrength > 0.001 ? _ceilingMark : 0;

    public void UpdateMeter()
    {
        _meter.SetPeak(Entry.Peak);
        _slider.PeakLevel = Entry.Peak;
        _slider.WindowsPercent = Entry.WindowsVolume * 100f;
        _slider.DuckPercent = !Entry.Ignored && Entry.IsDucking
            ? (int)Math.Round(Entry.DuckGain * 100)
            : int.MaxValue;
        _slider.CurrentPercent = Entry.Ignored
            ? (int)Math.Round(Entry.WindowsVolume * 100f)
            : (int)Math.Round((Entry.IsDucking ? Entry.DuckGain : Math.Min(Entry.Gain, _slider.Maximum / 100.0)) * 100);

        if (Entry.IsDucking != _wasDucking)
        {
            _wasDucking = Entry.IsDucking;
            UpdatePercentLabel();
        }
    }

    public void UpdatePolicyVisual()
    {
        _slider.Dimmed = Entry.Ignored;
        _slider.ReadOnly = Entry.Ignored || Entry.Locked;
        _mute.Enabled = !Entry.Ignored;
        _watchdog.Enabled = _watchdogAvailable && !Entry.Ignored;
        _name.ForeColor = Entry.Ignored ? UiTheme.TextMuted : UiTheme.TextPrimary;

        if (Entry.Ignored)
        {
            _policy.Text = S.T("Skip", "Mimo", "忽略");
            _policy.CustomFill = UiTheme.SurfaceSubtle;
            _policy.CustomFore = UiTheme.TextMuted;
            Tips.SetToolTip(_policy, S.T(
                "Ignored: App Amplifier does not read or change this app's Windows volume.\nNote: If on the same APO device, it still receives the global APO preamp.",
                "Ignorováno: Aplikace nesahá na hlasitost tohoto programu ve Windows.\nPozn.: Na stejném APO zařízení na něj dál působí celkový preamp.",
                "已忽略（不接管）：本程序绝不修改此应用的 Windows 混音器音量。\n提示：若与放大应用处于同一 APO 设备，它仍会经过全局 APO 前级；最适合副设备或无 APO 比例模式下的保护。"));
        }
        else if (Entry.Locked && (_dynamicMode && Entry.NoPushHeadroom))
        {
            _policy.Text = S.T("Lock·C", "Zám·O", "锁·限");
            _policy.CustomFill = UiTheme.AccentBlueSoft;
            _policy.CustomFore = UiTheme.AccentBlue;
            Tips.SetToolTip(_policy, S.T(
                "Locked & capped to current headroom. Click to edit policy.",
                "Zamčeno a omezeno aktuální rezervou. Klikni pro změnu.",
                "已锁定音量且不推高全局余量。点击可调整策略。"));
        }
        else if (Entry.Locked)
        {
            _policy.Text = S.T("Lock", "Zámek", "锁定");
            _policy.CustomFill = UiTheme.AccentBlueSoft;
            _policy.CustomFore = UiTheme.AccentBlue;
            Tips.SetToolTip(_policy, S.T(
                "Volume locked: slider cannot be dragged and 'All to 100 %' skips this app. Click to change.",
                "Hlasitost zamčena: slider nejde posunout a 'Vše na 100 %' tuto aplikaci přeskočí. Klikni pro změnu.",
                "已锁定音量：禁止拖动滑块，且点击“全部重置为 100%”会跳过此应用。点击可解锁或切换策略。"));
        }
        else if (_dynamicMode && Entry.NoPushHeadroom)
        {
            _policy.Text = S.T("Cap", "Limit", "不推高");
            _policy.CustomFill = UiTheme.WarnAmberSoft;
            _policy.CustomFore = UiTheme.WarnAmber;
            Tips.SetToolTip(_policy, S.T(
                "Does not push global headroom in Dynamic mode (capped to current headroom so other apps stay untouched).",
                "V dynamickém režimu nezvedá celkovou rezervu (ostatní aplikace se neztlumí).",
                "动态余量模式下不推高全局余量（最高仅用到当前已有余量，绝不因调大它而压低别的应用）。"));
        }
        else
        {
            _policy.Text = S.T("Auto", "Norm.", "托管");
            _policy.CustomFill = UiTheme.SurfaceSubtle;
            _policy.CustomFore = UiTheme.TextSecondary;
            Tips.SetToolTip(_policy, S.T(
                "Managed normally. Click to lock volume, ignore this app, or cap headroom impact.",
                "Běžná správa. Klikni pro zamknutí hlasitosti, ignorování nebo omezení vlivu na rezervu.",
                "标准托管模式。点击可设置：锁定音量（防误拖/防重置）、忽略此应用（不接管系统音量）等策略。"));
        }

        _policy.Invalidate();
        ApplyCeilingMark();
        UpdatePercentLabel();
        UpdateMuteVisual();
    }

    private void UpdatePercentLabel()
    {
        if (Entry.Ignored)
        {
            _percent.Text = S.T("Skip", "Mimo", "忽略");
            _percent.ForeColor = UiTheme.TextMuted;
            if (!ReferenceEquals(_percent.Font, _regularFont)) _percent.Font = _regularFont;
            return;
        }

        int pct = _slider.Value;
        _percent.Text = pct + "%";
        _percent.ForeColor = _wasDucking ? UiTheme.WarnAmber
                           : Entry.Locked ? UiTheme.AccentBlue
                           : pct > 100 ? UiTheme.AccentTeal
                           : UiTheme.TextPrimary;

        var wanted = pct > 100 || _wasDucking || Entry.Locked ? _boldFont : _regularFont;
        if (!ReferenceEquals(_percent.Font, wanted)) _percent.Font = wanted;
    }

    private void UpdateWatchdogVisual()
    {
        int pct = (int)Math.Round(Entry.WatchdogStrength * 100);
        _watchdog.Text = pct + "%";

        if (Entry.Ignored)
        {
            _watchdog.CustomFill = UiTheme.SurfaceSubtle;
            _watchdog.CustomFore = UiTheme.TextMuted;
        }
        else if (pct >= 100)
        {
            _watchdog.CustomFill = UiTheme.AccentBlueSoft;
            _watchdog.CustomFore = UiTheme.AccentBlue;
        }
        else if (pct == 0)
        {
            _watchdog.CustomFill = UiTheme.SurfaceSubtle;
            _watchdog.CustomFore = UiTheme.TextMuted;
        }
        else
        {
            _watchdog.CustomFill = UiTheme.WarnAmberSoft;
            _watchdog.CustomFore = UiTheme.WarnAmber;
        }
        _watchdog.Invalidate();

        Tips.SetToolTip(_watchdog, pct == 0
            ? S.T("Loudness watchdog ignores this app. Click to change.",
                  "Hlídač hlasitých zvuků tuhle aplikaci neřeší. Klikni pro změnu.",
                  "响度守护已忽略此应用，点击可更改。")
            : S.T($"Watchdog strength for this app: {pct} %. Click to change.",
                  $"Síla hlídače u této aplikace: {pct} %. Klikni pro změnu.",
                  $"此应用的响度守护强度：{pct}%，点击可更改。"));
    }

    public void SetWatchdogAvailable(bool available)
    {
        _watchdogAvailable = available;
        _watchdog.Enabled = available && !Entry.Ignored;
    }

    private void UpdateMuteVisual()
    {
        if (Entry.Ignored)
        {
            _mute.CustomFill = UiTheme.SurfaceSubtle;
            _mute.CustomFore = UiTheme.TextMuted;
        }
        else if (Entry.Muted)
        {
            _mute.CustomFill = UiTheme.DangerRed;
            _mute.CustomFore = Color.White;
        }
        else
        {
            _mute.CustomFill = UiTheme.SurfaceSubtle;
            _mute.CustomFore = UiTheme.TextSecondary;
        }
        _mute.Invalidate();
    }

    private static readonly SolidBrush CardBrush = new(UiTheme.CardBg);
    private static readonly SolidBrush CardHoverBrush = new(UiTheme.CardHoverBg);
    private static readonly SolidBrush IconBgBrush = new(Color.FromArgb(241, 245, 249));
    private static readonly SolidBrush SystemIconGlyph = new(UiTheme.AccentBlue);
    private static readonly Pen CardBorderPen = new(UiTheme.Border, 1f);
    private static readonly Pen CardBorderHoverPen = new(UiTheme.BorderHover, 1f);
    private static readonly Pen ColumnPen = new(UiTheme.Divider, 1f);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiTheme.CanvasBg);

        var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        UiDraw.FillRoundedRect(g, _hovered ? CardHoverBrush : CardBrush, card, 10f);
        UiDraw.DrawRoundedRect(g, _hovered ? CardBorderHoverPen : CardBorderPen, card, 10f);

        var iconHolder = new RectangleF(12, 16, 40, 40);
        UiDraw.FillRoundedRect(g, IconBgBrush, iconHolder, 9f);

        if (_icon.Image == null)
        {
            var pts = new[]
            {
                new PointF(23, 32), new PointF(28, 32),
                new PointF(34, 26), new PointF(34, 46),
                new PointF(28, 40), new PointF(23, 40),
            };
            g.FillPolygon(SystemIconGlyph, pts);
            using var arcPen = new Pen(UiTheme.AccentTeal, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(arcPen, 31, 29, 10, 14, -45, 90);
        }

        // 响度守护列淡色分隔线
        g.DrawLine(ColumnPen, WatchdogX - 8, 14, WatchdogX - 8, Height - 14);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.Image?.Dispose();
            _policyMenu.Dispose();
            _watchdogMenu.Dispose();
            _percent.Font = null;
            _name.Font = null;
            _boldFont?.Dispose();
            _regularFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>圆角胶囊型实时峰值电平表。</summary>
internal sealed class PeakMeter : Control
{
    private float _peak;
    private float _hold;

    public PeakMeter()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public void SetPeak(float peak)
    {
        _peak = peak;
        float hold = peak > _hold ? peak : Math.Max(0f, _hold - 0.02f);
        if ((int)(hold * Width) == (int)(_hold * Width) && Math.Abs(hold - _hold) < 0.001f) return;
        _hold = hold;
        Invalidate();
    }

    private static readonly SolidBrush MeterBg = new(Color.FromArgb(232, 238, 246));
    private static readonly SolidBrush MeterOk = new(Color.FromArgb(16, 152, 118));
    private static readonly SolidBrush MeterWarn = new(Color.FromArgb(245, 158, 11));
    private static readonly SolidBrush MeterLoud = new(Color.FromArgb(239, 68, 68));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor == UiTheme.CanvasBg ? UiTheme.CardBg : (Parent?.BackColor ?? UiTheme.CardBg)))
            g.FillRectangle(bg, ClientRectangle);

        float r = Height / 2f;
        UiDraw.FillRoundedRect(g, MeterBg, new RectangleF(0, 0, Width, Height), r);

        float w = _hold * Width;
        if (w > 1.5f)
        {
            var brush = _hold > 0.97f ? MeterLoud : _hold > 0.80f ? MeterWarn : MeterOk;
            UiDraw.FillRoundedRect(g, brush, new RectangleF(0, 0, w, Height), r);
        }
    }
}
