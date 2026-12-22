using System.Drawing;
using System.Drawing.Drawing2D;

namespace ZesilovacAplikaci;

/// <summary>现代化圆角应用音量卡片：图标、应用名称、实时电平表、增益滑块、静音与响度守护强度。</summary>
internal sealed class AppRow : UserControl
{
    private readonly PictureBox _icon = new();
    private readonly Label _name = new();
    private readonly Label _percent = new();
    private readonly GainSlider _slider = new();
    private readonly ModernButton _mute = new();
    private readonly ModernButton _watchdog = new();
    private readonly ContextMenuStrip _watchdogMenu = new();
    private readonly PeakMeter _meter = new();

    /// <summary>预设的响度守护强度挡位。</summary>
    private static readonly int[] StrengthPresets = { 0, 25, 50, 75, 100 };

    /// <summary>与主窗口列头共享的坐标基准，确保对齐精准。</summary>
    public const int NameX = 64;
    public const int SliderX = 286;
    public const int SliderWidth = 278;
    public const int PercentX = 570;
    public const int MuteX = 646;
    public const int WatchdogX = 696;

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

    // 缓存字体实例避免反复创建引发 GDI 句柄泄漏
    private Font _boldFont;
    private Font _regularFont;

    public AppEntry Entry { get; }
    public event Action<AppEntry, double> GainChanged;
    public event Action<AppEntry, bool> MuteChanged;
    public event Action<AppEntry, double> WatchdogStrengthChanged;

    public AppRow(AppEntry entry)
    {
        Entry = entry;
        Height = 72;
        Width = 788;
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

        _name.SetBounds(NameX, 12, 210, 24);
        _name.Text = entry.DisplayName;
        _name.AutoEllipsis = true;
        _name.BackColor = UiTheme.CardBg;
        _name.ForeColor = UiTheme.TextPrimary;
        _boldFont = UiTheme.CreateFont(9f, FontStyle.Bold);
        _regularFont = UiTheme.CreateFont(9f, FontStyle.Regular);
        _name.Font = _boldFont;

        _meter.SetBounds(NameX, 44, 210, 7);

        _slider.SetBounds(SliderX, 12, SliderWidth, 48);
        _slider.BackColor = UiTheme.CardBg;
        _slider.Maximum = MixerEngine.MaxGainPercent;
        _slider.Value = (int)Math.Round(entry.Gain * 100);
        _slider.CurrentPercent = _slider.Value;
        _slider.ValueChanged += (_, _) =>
        {
            if (_suppress) return;
            _slider.CurrentPercent = _slider.Value;
            UpdatePercentLabel();
            GainChanged?.Invoke(Entry, _slider.Value / 100.0);
        };
        _slider.DoubleClick += (_, _) => SetGain(1.0, notify: true);

        _percent.SetBounds(PercentX, 24, 68, 24);
        _percent.BackColor = UiTheme.CardBg;
        _percent.TextAlign = ContentAlignment.MiddleRight;

        _mute.SetBounds(MuteX, 22, 36, 28);
        _mute.Variant = ButtonVariant.Pill;
        _mute.Font = UiTheme.CreateFont(8.5f, FontStyle.Bold);
        _mute.Click += (_, _) =>
        {
            Entry.Muted = !Entry.Muted;
            UpdateMuteVisual();
            MuteChanged?.Invoke(Entry, Entry.Muted);
        };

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

        Controls.AddRange(new Control[] { _icon, _name, _meter, _slider, _percent, _mute, _watchdog });

        // 让子控件的悬停也能平滑点亮整张卡片
        foreach (Control c in Controls)
        {
            c.MouseEnter += (_, _) => SetCardHover(true);
            c.MouseLeave += (_, _) => UpdateHoverFromCursor();
        }

        UpdatePercentLabel();
        UpdateMuteVisual();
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

    /// <summary>后台异步读取完进程 PE 名称与图标后平滑更新行显示。</summary>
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

        string appTip = string.IsNullOrEmpty(Entry.ExePath)
            ? Entry.DisplayName
            : $"{Entry.DisplayName}\n{Entry.ExePath}";
        Tips.SetToolTip(_name, appTip);
        Tips.SetToolTip(_icon, appTip);
    }

    /// <summary>切换语言时即时刷新行内的文本与悬浮提示。</summary>
    public void RefreshLanguage()
    {
        if (Entry.IsSystemSounds)
        {
            Entry.DisplayName = S.T("System sounds", "Systémové zvuky", "系统声音");
            _name.Text = Entry.DisplayName;
        }
        _mute.Text = S.T("M", "M", "静");

        string appTip = string.IsNullOrEmpty(Entry.ExePath)
            ? Entry.DisplayName
            : $"{Entry.DisplayName}\n{Entry.ExePath}";
        Tips.SetToolTip(_name, appTip);
        Tips.SetToolTip(_icon, appTip);

        Tips.SetToolTip(_meter, S.T(
            "Live perceived peak meter (green: normal, orange: > -2 dBFS, red: near clipping).",
            "Živý špičkový metr slyšené hlasitosti (zelená: v pořádku, oranžová: silné, červená: blízko ořezu).",
            "实时听感峰值电平表（翠绿：正常，琥珀：较响 >80%，珊瑚红：接近削波 >97%）。"));

        Tips.SetToolTip(_slider, S.T(
            "Drag to set gain (0–400 %). Double-click or press Home to reset to 100 %; wheel or Left/Right adjusts by 5 %.\n" +
            "Tick marks show 100 % original volume, watchdog ceiling, and current Windows mixer level.",
            "Táhni pro nastavení zesílení (0–400 %). Dvojklik nebo Home vrátí 100 %; kolečko a šipky po 5 %.\n" +
            "Rysky ukazují původních 100 %, strop hlídače a aktuální hlasitost ve směšovači Windows.",
            "拖动调整此应用增益（0%–400%）。双击滑块或按 Home 键恢复 100%，滚轮与左右方向键步进 5%。\n" +
            "轨道刻度依次表示：100% 原始音量、琥珀色响度上限线、以及当前 Windows 混音器实际音量。"));

        Tips.SetToolTip(_percent, S.T(
            "Target gain for this app. Green bold = boosted above 100 %; orange = currently ducked by watchdog.",
            "Nastavené zesílení této aplikace. Zeleně tučně = nad 100 %; oranžově = hlídač právě ubírá.",
            "此应用的目标增益。翠绿加粗表示高于 100% 放大；琥珀色表示响度守护正在动态压限。"));

        Tips.SetToolTip(_mute, S.T("Mute or unmute this app", "Ztlumit nebo zrušit ztlumení aplikace", "静音或取消静音此应用"));
        UpdateWatchdogVisual();
        _slider.RefreshLanguage();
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

    public void SetWatchdogStrength(double strength, bool notify)
    {
        Entry.WatchdogStrength = Math.Clamp(strength, 0.0, 1.0);
        UpdateWatchdogVisual();
        ApplyCeilingMark();
        if (notify) WatchdogStrengthChanged?.Invoke(Entry, Entry.WatchdogStrength);
    }

    public void SetLimit(int limitPercent)
    {
        if (_slider.Maximum == limitPercent) return;
        if (limitPercent < _slider.Value)
        {
            _slider.Value = limitPercent;
            UpdatePercentLabel();
            GainChanged?.Invoke(Entry, limitPercent / 100.0);
        }
        _slider.Maximum = limitPercent;
    }

    public void SetGain(double gain, bool notify)
    {
        _suppress = true;
        _slider.Value = (int)Math.Clamp(Math.Round(gain * 100), _slider.Minimum, _slider.Maximum);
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
        => _slider.CeilingMark = Entry.WatchdogStrength > 0.001 ? _ceilingMark : 0;

    public void UpdateMeter()
    {
        _meter.SetPeak(Entry.Peak);
        _slider.PeakLevel = Entry.Peak;
        _slider.WindowsPercent = Entry.WindowsVolume * 100f;
        _slider.DuckPercent = Entry.IsDucking
            ? (int)Math.Round(Entry.DuckGain * 100)
            : int.MaxValue;
        _slider.CurrentPercent = (int)Math.Round(
            (Entry.IsDucking ? Entry.DuckGain : Entry.Gain) * 100);

        if (Entry.IsDucking != _wasDucking)
        {
            _wasDucking = Entry.IsDucking;
            UpdatePercentLabel();
        }
    }

    private void UpdatePercentLabel()
    {
        int pct = _slider.Value;
        _percent.Text = pct + "%";
        _percent.ForeColor = _wasDucking ? UiTheme.WarnAmber
                           : pct > 100 ? UiTheme.AccentTeal
                           : UiTheme.TextPrimary;

        var wanted = pct > 100 || _wasDucking ? _boldFont : _regularFont;
        if (!ReferenceEquals(_percent.Font, wanted)) _percent.Font = wanted;
    }

    private void UpdateWatchdogVisual()
    {
        int pct = (int)Math.Round(Entry.WatchdogStrength * 100);
        _watchdog.Text = pct + "%";

        if (pct >= 100)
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

    public void SetWatchdogAvailable(bool available) => _watchdog.Enabled = available;

    private void UpdateMuteVisual()
    {
        if (Entry.Muted)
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

        // 图标圆角底托
        var iconHolder = new RectangleF(12, 16, 40, 40);
        UiDraw.FillRoundedRect(g, IconBgBrush, iconHolder, 9f);

        // 系统声音或无图标进程绘制简洁小喇叭矢量图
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
        g.DrawLine(ColumnPen, WatchdogX - 10, 14, WatchdogX - 10, Height - 14);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.Image?.Dispose();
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
