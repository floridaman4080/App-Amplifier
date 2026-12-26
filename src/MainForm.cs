using System.Drawing;
using System.Text.Json;

namespace ZesilovacAplikaci;

internal sealed class MainForm : Form
{
    private readonly PreampBackend _preamp = new();
    private readonly MixerEngine _engine;
    private readonly GlobalHotkeyManager _hotkeyManager = new();
    private readonly Dictionary<string, AppRow> _rows = new(StringComparer.OrdinalIgnoreCase);

    private readonly BufferedFlowLayoutPanel _list = new();
    private readonly Panel _header = new();
    private readonly Panel _columns = new();
    private readonly Panel _footer = new();
    private readonly RoundedCard _settingsCard = new();
    private readonly Panel _tabAudio = new();
    private readonly Panel _tabSystem = new();
    private readonly Panel _tabApo = new();
    private readonly SegmentedTabs _tabs = new();
    private readonly Panel _actionBar = new();

    private readonly PictureBox _brandIcon = new();
    private readonly Label _brandTitle = new();
    private readonly BadgeLabel _modeBadge = new();
    private readonly Label _status = new();
    private readonly Label _hint = new();
    private readonly Label _emptyState = new();

    private readonly System.Windows.Forms.Timer _refreshTimer = new();
    private readonly System.Windows.Forms.Timer _meterTimer = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new();
    private readonly System.Windows.Forms.Timer _gcTimer = new();
    private readonly System.Windows.Forms.Timer _selfTestTimer = new();

    // 音频与守护选项卡控件
    private readonly ComboBox _headroomModeBox = new();
    private readonly NumericUpDown _fixedGainBox = new();
    private readonly NumericUpDown _limitBox = new();
    private readonly NumericUpDown _dynamicBaseBox = new();
    private readonly ToggleSwitch _rememberHeadroom = new();
    private readonly ToggleSwitch _noApoRatioToggle = new();
    private readonly ToggleSwitch _watchdog = new();
    private readonly ToggleSwitch _peakOnSlider = new();
    private readonly ToggleSwitch _isolateDeviceToggle = new();

    // 快捷键与系统选项卡控件
    private readonly ToggleSwitch _autostart = new();
    private readonly ToggleSwitch _background = new();
    private readonly ComboBox _language = new();
    private readonly HotkeyRecorderBox _hotkeyBox = new();
    private readonly BadgeLabel _hotkeyStatusBadge = new();
    private readonly BadgeLabel _hotkeyPill = new();

    // Equalizer APO 选项卡状态徽章
    private readonly BadgeLabel _apoInstallBadge = new();
    private readonly BadgeLabel _apoHookBadge = new();
    private readonly BadgeLabel _apoDeviceBadge = new();

    private readonly NotifyIcon _tray = new();
    private readonly ToolTip _tips = new()
    {
        AutoPopDelay = 15000,
        InitialDelay = 300,
        ReshowDelay = 150,
        ShowAlways = true,
    };
    private readonly GainStore _store = new();
    private Icon _windowIcon;
    private Icon _trayIcon;
    private Bitmap _brandBitmap;
    private bool _loading;
    private bool _exiting;
    private bool _systemShutdown;
    private bool _refreshQueued;
    private bool _initialized;
    private readonly bool _startHidden;
    private bool _allowShow;
    private string _rememberedSourceName;
    private bool _releasedClosedHeadroom;
    private int _deviceRefreshCounter;

    // 所有承载文本的控件集中维护，切换语言时实时刷新
    private Label _modeLabel, _fixedGainLabel, _fixedGainUnit, _fixedModeHint;
    private Label _limitLabel, _percentSign, _dynamicBaseLabel, _dynamicBaseUnit, _rememberInfo;
    private Label _languageLabel, _hotkeyLabel, _hotkeyTip, _versionLabel, _apoDeviceTip;
    private Label _colApp, _colGain, _colMute, _colPolicy, _colGuard;
    private ModernButton _releaseHeadroomBtn, _tweakButton, _hotkeyClear;
    private ModernButton _setupButton, _devicesButton, _testApoButton, _guideButton, _downloadButton;
    private ModernButton _resetButton, _removeButton;
    private ToolStripMenuItem _trayShow, _trayReset, _trayExit;

    public MainForm()
    {
        _store.Load();
        S.Current = _store.Language;

        _startHidden = Environment.GetCommandLineArgs().Any(a =>
            a.Equals(Autostart.TrayArgument, StringComparison.OrdinalIgnoreCase));
        _allowShow = !_startHidden;

        _engine = new MixerEngine(_preamp);
        _engine.MetersVisible = !_startHidden;

        DoubleBuffered = true;
        Text = S.T("App Amplifier", "Zesilovač aplikací", "应用音量放大器");
        _windowIcon = AppIcons.CreateWindowIcon();
        Icon = _windowIcon;
        BackColor = UiTheme.CanvasBg;
        ClientSize = new Size(900, 712);
        MinimumSize = new Size(900, 590);
        StartPosition = FormStartPosition.CenterScreen;
        Font = UiTheme.CreateFont(9f);

        BuildHeader();
        BuildColumns();
        BuildList();
        BuildFooter();

        // WinForms 停靠顺序：后添加的靠外侧，Fill 放最前
        Controls.Add(_list);
        Controls.Add(_columns);
        Controls.Add(_footer);
        Controls.Add(_header);

        SetupTray();
        _hotkeyManager.HotkeyPressed += ToggleWindowFromHotkey;
        ApplyTexts();
        UpdateResponsiveLayout();

        _refreshTimer.Interval = 1000;
        _refreshTimer.Tick += (_, _) =>
        {
            // 每 5 秒复检一次默认设备与 APO 挂载状态，及时响应插拔耳机或在 DeviceSelector 中勾选
            if (++_deviceRefreshCounter >= 5)
            {
                _deviceRefreshCounter = 0;
                _engine.RefreshDeviceApoStates();
            }
            RefreshList();
        };

        _meterTimer.Interval = MixerEngine.TickMs;
        _meterTimer.Tick += (_, _) => UpdateMeters();

        _uiTimer.Interval = 40;
        _uiTimer.Tick += (_, _) =>
        {
            bool visible = Visible && WindowState != FormWindowState.Minimized;
            _engine.MetersVisible = visible;
            if (!visible) return;
            foreach (var row in _rows.Values) row.UpdateMeter();
        };

        _gcTimer.Interval = 30000;
        _gcTimer.Tick += (_, _) =>
            GC.Collect(1, GCCollectionMode.Forced, blocking: false, compacting: false);

        _selfTestTimer.Interval = 2500;
        _selfTestTimer.Tick += (_, _) => FinishApoSelfTest();

        if (Environment.GetCommandLineArgs().Any(a =>
                a.Equals("--diag", StringComparison.OrdinalIgnoreCase)))
        {
            var diag = new System.Windows.Forms.Timer { Interval = 1000 };
            diag.Tick += (_, _) =>
            {
                double managed = GC.GetTotalMemory(false) / 1024.0 / 1024.0;
                Text = $"GC {managed:0.00} MB | gen0 {GC.CollectionCount(0)} " +
                       $"gen2 {GC.CollectionCount(2)} | {_engine.DiagnosticCounts} " +
                       $"| rows {_rows.Count}";
            };
            diag.Start();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiDraw.ApplyDwmChrome(this, UiTheme.HeaderBg);
    }

    // ------------------------------------------------------------------
    // 界面搭建
    // ------------------------------------------------------------------

    private void BuildHeader()
    {
        _header.Dock = DockStyle.Top;
        _header.Height = 78;
        _header.BackColor = UiTheme.HeaderBg;
        _header.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border, 1f);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };

        _brandIcon.SetBounds(16, 17, 42, 42);
        _brandIcon.SizeMode = PictureBoxSizeMode.Zoom;
        _brandIcon.BackColor = UiTheme.HeaderBg;
        try
        {
            _brandBitmap = _windowIcon.ToBitmap();
            _brandIcon.Image = _brandBitmap;
        }
        catch { }

        _brandTitle.SetBounds(68, 14, 224, 26);
        _brandTitle.BackColor = UiTheme.HeaderBg;
        _brandTitle.ForeColor = UiTheme.TextPrimary;
        _brandTitle.Font = UiTheme.CreateFont(11.25f, FontStyle.Bold);

        _modeBadge.SetBounds(68, 43, 224, 24);

        _status.SetBounds(302, 16, 542, 24);
        _status.BackColor = UiTheme.HeaderBg;
        _status.ForeColor = UiTheme.TextPrimary;
        _status.Font = UiTheme.CreateFont(9.25f, FontStyle.Bold);
        _status.TextAlign = ContentAlignment.MiddleRight;
        _status.AutoEllipsis = true;

        _hint.SetBounds(302, 44, 542, 22);
        _hint.BackColor = UiTheme.HeaderBg;
        _hint.ForeColor = UiTheme.TextMuted;
        _hint.Font = UiTheme.CreateFont(8f);
        _hint.TextAlign = ContentAlignment.MiddleRight;
        _hint.AutoEllipsis = true;

        _header.Controls.AddRange(new Control[] { _brandIcon, _brandTitle, _modeBadge, _status, _hint });
    }

    private void BuildColumns()
    {
        _columns.Dock = DockStyle.Top;
        _columns.Height = 28;
        _columns.BackColor = UiTheme.CanvasBg;

        var small = UiTheme.CreateFont(8f, FontStyle.Bold);

        Label Column(int left, int width, ContentAlignment align) => new()
        {
            Bounds = new Rectangle(left, 6, width, 18),
            Font = small,
            BackColor = UiTheme.CanvasBg,
            ForeColor = UiTheme.TextMuted,
            TextAlign = align,
        };

        const int pad = 16;
        _colApp = Column(pad + AppRow.NameX, AppRow.NameWidth, ContentAlignment.MiddleLeft);
        _colGain = Column(pad + AppRow.SliderX, AppRow.SliderWidth, ContentAlignment.MiddleCenter);
        _colMute = Column(pad + AppRow.PercentX, 102, ContentAlignment.MiddleRight);
        _colPolicy = Column(pad + AppRow.PolicyX, AppRow.PolicyWidth, ContentAlignment.MiddleCenter);
        _colGuard = Column(pad + AppRow.WatchdogX - 10, 96, ContentAlignment.MiddleCenter);

        _columns.Controls.AddRange(new Control[] { _colApp, _colGain, _colMute, _colPolicy, _colGuard });
    }

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.AutoScroll = true;
        _list.FlowDirection = FlowDirection.TopDown;
        _list.WrapContents = false;
        _list.BackColor = UiTheme.CanvasBg;
        _list.Padding = new Padding(16, 4, 16, 8);

        _emptyState.Bounds = new Rectangle(16, 40, 740, 84);
        _emptyState.BackColor = UiTheme.CanvasBg;
        _emptyState.ForeColor = UiTheme.TextMuted;
        _emptyState.Font = UiTheme.CreateFont(9.5f);
        _emptyState.TextAlign = ContentAlignment.MiddleCenter;
        _emptyState.Visible = false;
        _list.Controls.Add(_emptyState);
    }

    private void BuildFooter()
    {
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = 216;
        _footer.BackColor = UiTheme.CanvasBg;
        _footer.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Divider, 1f);
            e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };

        _tabs.SetBounds(16, 8, 456, 32);
        _tabs.SelectedIndexChanged += (_, _) => SwitchSettingsTab(_tabs.SelectedIndex);

        _hotkeyPill.SetBounds(528, 12, 356, 24);
        _hotkeyPill.Cursor = Cursors.Hand;
        _hotkeyPill.ShowDot = false;
        _hotkeyPill.Click += (_, _) =>
        {
            _tabs.SelectedIndex = 1;
            _hotkeyBox.Focus();
        };

        _settingsCard.SetBounds(16, 46, 868, 118);
        _settingsCard.Radius = 11;
        _settingsCard.FillColor = UiTheme.CardBg;
        _settingsCard.BorderColor = UiTheme.Border;

        BuildAudioTab();
        BuildSystemTab();
        BuildApoTab();

        _settingsCard.Controls.AddRange(new Control[] { _tabAudio, _tabSystem, _tabApo });
        SwitchSettingsTab(0);

        _actionBar.SetBounds(16, 172, 868, 36);
        _actionBar.BackColor = UiTheme.CanvasBg;

        _versionLabel = new Label
        {
            Bounds = new Rectangle(2, 8, 280, 22),
            BackColor = UiTheme.CanvasBg,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.CreateFont(8f),
        };

        _resetButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Size = new Size(236, 32),
        };
        _resetButton.Click += (_, _) => ResetAll();

        _removeButton = new ModernButton
        {
            Variant = ButtonVariant.Danger,
            Size = new Size(236, 32),
        };
        _removeButton.Click += (_, _) => RemoveConfig();

        _actionBar.Controls.AddRange(new Control[] { _versionLabel, _resetButton, _removeButton });

        _footer.Controls.AddRange(new Control[] { _tabs, _hotkeyPill, _settingsCard, _actionBar });
    }

    private void BuildAudioTab()
    {
        _tabAudio.Dock = DockStyle.Fill;
        _tabAudio.BackColor = UiTheme.CardBg;

        // 第 1 行：余量模式选择 + 对应参数（统一用 %，附注 dB）
        _modeLabel = new Label
        {
            Bounds = new Rectangle(16, 13, 84, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(8.75f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _headroomModeBox.SetBounds(102, 10, 194, 26);
        _headroomModeBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _headroomModeBox.FlatStyle = FlatStyle.Flat;
        _headroomModeBox.SelectedIndexChanged += (_, _) => OnHeadroomModeChanged();

        // 固定余量参数组
        _fixedGainLabel = new Label
        {
            Bounds = new Rectangle(308, 13, 88, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            TextAlign = ContentAlignment.MiddleRight,
        };
        _fixedGainBox.SetBounds(400, 10, 72, 26);
        _fixedGainBox.Minimum = 100;
        _fixedGainBox.Maximum = MixerEngine.MaxGainPercent;
        _fixedGainBox.Increment = 10;
        _fixedGainBox.TextAlign = HorizontalAlignment.Right;
        _fixedGainBox.BorderStyle = BorderStyle.FixedSingle;
        _fixedGainBox.ValueChanged += (_, _) => OnFixedGainChanged();

        _fixedGainUnit = new Label
        {
            Bounds = new Rectangle(476, 13, 152, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        // 动态余量参数组
        _limitLabel = new Label
        {
            Bounds = new Rectangle(308, 13, 88, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            TextAlign = ContentAlignment.MiddleRight,
        };
        _limitBox.SetBounds(400, 10, 68, 26);
        _limitBox.Minimum = 100;
        _limitBox.Maximum = MixerEngine.MaxGainPercent;
        _limitBox.Increment = 10;
        _limitBox.TextAlign = HorizontalAlignment.Right;
        _limitBox.BorderStyle = BorderStyle.FixedSingle;
        _limitBox.ValueChanged += (_, _) => OnDynamicLimitChanged();

        _percentSign = new Label
        {
            Text = "%",
            Bounds = new Rectangle(471, 13, 20, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _dynamicBaseLabel = new Label
        {
            Bounds = new Rectangle(498, 13, 88, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            TextAlign = ContentAlignment.MiddleRight,
        };
        _dynamicBaseBox.SetBounds(590, 10, 68, 26);
        _dynamicBaseBox.Minimum = 100;
        _dynamicBaseBox.Maximum = MixerEngine.MaxGainPercent;
        _dynamicBaseBox.Increment = 10;
        _dynamicBaseBox.TextAlign = HorizontalAlignment.Right;
        _dynamicBaseBox.BorderStyle = BorderStyle.FixedSingle;
        _dynamicBaseBox.ValueChanged += (_, _) => OnDynamicBaseChanged();

        _dynamicBaseUnit = new Label
        {
            Bounds = new Rectangle(662, 13, 146, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        // 第 2 行：固定模式说明 / 动态模式记住余量与释放 + 无 APO 策略
        _fixedModeHint = new Label
        {
            Bounds = new Rectangle(16, 48, 588, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.AccentTeal,
            Font = UiTheme.CreateFont(8.25f),
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _rememberHeadroom.SetBounds(16, 46, 232, 24);
        _rememberHeadroom.Checked = true;
        _rememberHeadroom.CheckedChanged += (_, _) =>
        {
            if (!_loading)
            {
                _store.RememberHeadroom = _rememberHeadroom.Checked;
                _releasedClosedHeadroom = false;
                _store.Save();
            }
            SyncRememberedHeadroom();
            _engine.Apply();
            SyncRowsModeAndLimits(clampGain: false);
            UpdateStatus();
        };

        _rememberInfo = new Label
        {
            Bounds = new Rectangle(252, 48, 248, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.AccentTeal,
            Font = UiTheme.CreateFont(8.25f),
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _releaseHeadroomBtn = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(506, 44, 96, 26),
            Font = UiTheme.CreateFont(8f, FontStyle.Bold),
        };
        _releaseHeadroomBtn.Click += (_, _) => ReleaseClosedHeadroom();

        _noApoRatioToggle.SetBounds(616, 46, 240, 24);
        _noApoRatioToggle.CheckedChanged += (_, _) =>
        {
            if (!_loading)
            {
                _store.NoApoRatioMode = _noApoRatioToggle.Checked;
                _store.Save();
            }
            _engine.NoApoRatioMode = _noApoRatioToggle.Checked;
            _engine.Apply();
            SyncRowsModeAndLimits(clampGain: false);
            UpdateStatus();
        };

        // 第 3 行：响度守护 + 详细调节 + 滑块电平表 + 按设备隔离 APO
        _watchdog.SetBounds(16, 82, 232, 24);
        _watchdog.CheckedChanged += (_, _) =>
        {
            _engine.WatchdogEnabled = _watchdog.Checked;
            if (!_loading) _store.WatchdogOn = _watchdog.Checked;
            int mark = CeilingMark;
            foreach (var row in _rows.Values)
            {
                row.SetCeilingMark(mark);
                row.SetWatchdogAvailable(_watchdog.Checked);
            }
            _engine.Apply();
            UpdateStatus();
        };

        _tweakButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(254, 79, 108, 28),
        };
        _tweakButton.Click += (_, _) => OpenWatchdogSettings();

        _peakOnSlider.SetBounds(376, 82, 228, 24);
        _peakOnSlider.Checked = true;
        _peakOnSlider.CheckedChanged += (_, _) =>
        {
            if (!_loading) _store.PeakOnSlider = _peakOnSlider.Checked;
            foreach (var row in _rows.Values) row.SetShowPeakOnSlider(_peakOnSlider.Checked);
        };

        _isolateDeviceToggle.SetBounds(616, 82, 240, 24);
        _isolateDeviceToggle.Checked = true;
        _isolateDeviceToggle.CheckedChanged += (_, _) =>
        {
            if (!_loading)
            {
                _store.IsolateByDevice = _isolateDeviceToggle.Checked;
                _store.Save();
            }
            _engine.IsolateByDevice = _isolateDeviceToggle.Checked;
            _engine.Apply();
            SyncRowsModeAndLimits(clampGain: false);
            UpdateStatus();
        };

        _tabAudio.Controls.AddRange(new Control[]
        {
            _modeLabel, _headroomModeBox,
            _fixedGainLabel, _fixedGainBox, _fixedGainUnit,
            _limitLabel, _limitBox, _percentSign, _dynamicBaseLabel, _dynamicBaseBox, _dynamicBaseUnit,
            _fixedModeHint, _rememberHeadroom, _rememberInfo, _releaseHeadroomBtn, _noApoRatioToggle,
            _watchdog, _tweakButton, _peakOnSlider, _isolateDeviceToggle,
        });
    }

    private void BuildSystemTab()
    {
        _tabSystem.Dock = DockStyle.Fill;
        _tabSystem.BackColor = UiTheme.CardBg;

        _hotkeyLabel = new Label
        {
            Bounds = new Rectangle(16, 17, 150, 24),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(9f, FontStyle.Bold),
        };

        _hotkeyBox.SetBounds(170, 12, 214, 30);
        _hotkeyBox.HotkeyChanged += (_, _) => OnHotkeyChanged();

        _hotkeyClear = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(392, 12, 76, 30),
        };
        _hotkeyClear.Click += (_, _) =>
        {
            _hotkeyBox.Hotkey = HotkeySpec.Empty;
            OnHotkeyChanged();
        };

        _hotkeyStatusBadge.SetBounds(478, 15, 374, 24);

        _hotkeyTip = new Label
        {
            Bounds = new Rectangle(170, 48, 682, 20),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.CreateFont(8f),
            AutoEllipsis = true,
        };

        _autostart.SetBounds(16, 80, 184, 24);
        _autostart.CheckedChanged += (_, _) => OnAutostartToggled();

        _background.SetBounds(212, 80, 276, 24);
        _background.CheckedChanged += (_, _) =>
        {
            if (!_loading) _store.BackgroundOn = _background.Checked;
        };

        _languageLabel = new Label
        {
            Bounds = new Rectangle(560, 82, 76, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            TextAlign = ContentAlignment.MiddleRight,
        };
        _language.SetBounds(642, 79, 210, 26);
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.FlatStyle = FlatStyle.Flat;
        _language.Items.AddRange(new object[] { "简体中文", "English", "Čeština" });
        _language.SelectedIndex = S.Current switch
        {
            Lang.Chinese => 0,
            Lang.Czech => 2,
            _ => 1,
        };
        _language.SelectedIndexChanged += (_, _) => OnLanguageChanged();

        _tabSystem.Controls.AddRange(new Control[]
        {
            _hotkeyLabel, _hotkeyBox, _hotkeyClear, _hotkeyStatusBadge, _hotkeyTip,
            _autostart, _background, _languageLabel, _language,
        });
    }

    private void BuildApoTab()
    {
        _tabApo.Dock = DockStyle.Fill;
        _tabApo.BackColor = UiTheme.CardBg;

        _apoInstallBadge.SetBounds(16, 12, 248, 24);
        _apoHookBadge.SetBounds(272, 12, 212, 24);
        _apoDeviceBadge.SetBounds(492, 12, 360, 24);

        _setupButton = new ModernButton
        {
            Variant = ButtonVariant.Primary,
            Bounds = new Rectangle(16, 46, 158, 32),
        };
        _setupButton.Click += (_, _) => SetUpEqualizerApo();

        _devicesButton = new ModernButton
        {
            Variant = ButtonVariant.Success,
            Bounds = new Rectangle(182, 46, 166, 32),
        };
        _devicesButton.Click += (_, _) =>
        {
            if (!_preamp.LaunchDeviceSelector(out string problem))
                Warn(problem);
        };

        _testApoButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(356, 46, 166, 32),
        };
        _testApoButton.Click += (_, _) => StartApoSelfTest();

        _guideButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(530, 46, 146, 32),
        };
        _guideButton.Click += (_, _) =>
        {
            using var guide = new GuideForm(_preamp);
            guide.ShowDialog(this);
            _engine.RefreshDeviceApoStates();
            _engine.Apply();
            SyncRowsModeAndLimits(clampGain: false);
            UpdateApoBadges();
            UpdateStatus();
        };

        _downloadButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(684, 46, 168, 32),
        };
        _downloadButton.Click += (_, _) => OpenUrl(PreampBackend.DownloadUrl);

        _apoDeviceTip = new Label
        {
            Bounds = new Rectangle(16, 86, 836, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.CreateFont(8f),
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _tabApo.Controls.AddRange(new Control[]
        {
            _apoInstallBadge, _apoHookBadge, _apoDeviceBadge,
            _setupButton, _devicesButton, _testApoButton, _guideButton, _downloadButton,
            _apoDeviceTip,
        });
    }

    private void SwitchSettingsTab(int index)
    {
        _tabAudio.Visible = index == 0;
        _tabSystem.Visible = index == 1;
        _tabApo.Visible = index == 2;
        if (index == 2)
        {
            _engine.RefreshDeviceApoStates();
            UpdateApoBadges();
            UpdateStatus();
        }
    }

    private void UpdateAudioModeVisibility()
    {
        bool isFixed = _engine.Mode == HeadroomMode.Fixed;

        _fixedGainLabel.Visible = isFixed;
        _fixedGainBox.Visible = isFixed;
        _fixedGainUnit.Visible = isFixed;
        _fixedModeHint.Visible = isFixed;

        _limitLabel.Visible = !isFixed;
        _limitBox.Visible = !isFixed;
        _percentSign.Visible = !isFixed;
        _dynamicBaseLabel.Visible = !isFixed;
        _dynamicBaseBox.Visible = !isFixed;
        _dynamicBaseUnit.Visible = !isFixed;
        _rememberHeadroom.Visible = !isFixed;
        _rememberInfo.Visible = !isFixed;
        _releaseHeadroomBtn.Visible = !isFixed;
    }

    private void UpdateResponsiveLayout()
    {
        if (_removeButton == null || _resetButton == null) return;

        int w = ClientSize.Width;
        int innerW = Math.Max(840, w - 32);

        _status.SetBounds(302, 16, Math.Max(220, w - 318), 24);
        _hint.SetBounds(302, 44, Math.Max(220, w - 318), 22);

        _hotkeyPill.SetBounds(Math.Max(500, w - 372), 12, 356, 24);
        _settingsCard.SetBounds(16, 46, innerW, 118);
        _actionBar.SetBounds(16, 172, innerW, 36);

        _removeButton.Location = new Point(innerW - _removeButton.Width, 2);
        _resetButton.Location = new Point(_removeButton.Left - _resetButton.Width - 10, 2);

        int rowWidth = Math.Max(828, _list.ClientSize.Width - 36);
        _emptyState.Width = rowWidth;
        foreach (var row in _rows.Values) row.Width = rowWidth;
    }

    // ------------------------------------------------------------------
    // 多语言文本与悬浮提示
    // ------------------------------------------------------------------

    private void ApplyTexts()
    {
        Text = S.T("App Amplifier", "Zesilovač aplikací", "应用音量放大器");
        _brandTitle.Text = Text;

        _tabs.SetTabs(
            S.T("Audio & Guard", "Zvuk a hlídač", "音频与守护"),
            S.T("Shortcut & App", "Zkratka a aplikace", "快捷键与系统"),
            "Equalizer APO");

        _modeLabel.Text = S.T("Mode", "Režim", "余量模式");
        bool prevLoading = _loading;
        _loading = true;
        int savedModeIdx = _engine.Mode == HeadroomMode.Dynamic ? 1 : 0;
        _headroomModeBox.Items.Clear();
        _headroomModeBox.Items.AddRange(new object[]
        {
            S.T("Fixed headroom (Rec.)", "Pevná rezerva (dop.)", "固定余量（推荐）"),
            S.T("Dynamic headroom", "Dynamická rezerva", "动态余量"),
        });
        _headroomModeBox.SelectedIndex = savedModeIdx;
        _loading = prevLoading;

        _fixedGainLabel.Text = S.T("Ceiling", "Strop", "固定上限");
        _limitLabel.Text = S.T("Max limit", "Max. limit", "最大上限");
        _dynamicBaseLabel.Text = S.T("Base", "Základ", "基础余量");

        _rememberHeadroom.Text = S.T("Keep headroom on close", "Držet rezervu po zavření", "关闭应用后保持余量");
        _releaseHeadroomBtn.Text = S.T("Release", "Uvolnit", "释放余量");
        _noApoRatioToggle.Text = S.T("Ratio mode without APO", "Poměrový režim bez APO", "无 APO 时用比例模式");
        _watchdog.Text = S.T("Loud sound watchdog", "Hlídač hlasitých zvuků", "响度守护（防爆音）");
        _tweakButton.Text = S.T("Tweaks…", "Tweaky…", "详细调节…");
        _peakOnSlider.Text = S.T("Level meter on slider", "Metr na slideru", "在滑块上显示电平表");
        _isolateDeviceToggle.Text = S.T("Isolate APO per device", "Izolovat APO dle zařízení", "按输出设备隔离 APO");

        _hotkeyLabel.Text = S.T("Global shortcut", "Globální zkratka", "全局唤起快捷键");
        _hotkeyClear.Text = S.T("Clear", "Vymazat", "清除");
        _hotkeyTip.Text = S.T(
            "Click the box and press a key combo (Ctrl/Alt/Shift + key, or F1–F12) to toggle the window.",
            "Klikni do pole a stiskni kombinaci kláves (Ctrl/Alt/Shift + klávesa nebo F1–F12).",
            "点击输入框按下组合键（Ctrl/Alt/Shift + 键，或 F1–F12）即可随时呼出/隐藏。");
        _hotkeyBox.Invalidate();

        _languageLabel.Text = S.T("Language", "Jazyk", "语言");
        _autostart.Text = S.T("Start with Windows", "Spouštět s Windows", "开机自动启动");
        _background.Text = S.T("Closing keeps it running", "Zavřením běžet na pozadí", "关闭窗口时最小化到托盘");

        _setupButton.Text = S.T("Set up APO", "Nastavit APO", "一键配置 APO");
        _devicesButton.Text = S.T("Audio devices…", "Zvuková zařízení…", "选择音频设备…");
        UpdateTestButtonText();
        _guideButton.Text = S.T("Setup guide", "Návod", "使用向导");
        _downloadButton.Text = S.T("Download APO", "Stáhnout APO", "下载 APO");
        _resetButton.Text = S.T("Reset unlocked to 100 %", "Reset nezamčených", "重置未锁定应用为 100%");
        _removeButton.Text = S.T("Remove from Equalizer APO", "Odebrat z Equalizer APO", "从 Equalizer APO 移除");

        _colApp.Text = S.T("APPLICATION", "APLIKACE", "应用程序");
        _colGain.Text = S.T("GAIN SLIDER", "ZESÍLENÍ", "增益滑块");
        _colMute.Text = S.T("VOL · MUTE", "HLAS. · ZTL.", "音量 · 静音");
        _colPolicy.Text = S.T("POLICY", "REŽIM", "策略");
        _colGuard.Text = S.T("WATCHDOG", "HLÍDAČ", "响度守护");

        _emptyState.Text = S.T(
            "No active audio applications detected yet.\nPlay audio in any app, browser, or game and it will appear here automatically.",
            "Zatím nebyla nalezena žádná aplikace se zvukem.\nSpusť zvuk v libovolném programu nebo hře a objeví se tady automaticky.",
            "当前没有检测到正在输出音频的应用程序。\n播放音乐、视频或启动游戏后，应用卡片将自动显示在此处。");

        _versionLabel.Text = S.T("App Amplifier v1.2.0-zh", "Zesilovač aplikací v1.2.0-zh", "应用音量放大器 v1.2.0-zh");

        _tray.Text = Text;
        _trayShow.Text = S.T("Show", "Zobrazit", "显示主窗口");
        _trayReset.Text = _resetButton.Text;
        _trayExit.Text = S.T("Exit", "Ukončit", "退出");

        foreach (var row in _rows.Values) row.RefreshLanguage();
        ApplyTooltips();
        UpdateGainUnitLabels();
        UpdateHotkeyUi();
        UpdateAudioModeVisibility();
        if (_tabApo.Visible) UpdateApoBadges();
        UpdateStatus();
    }

    private void UpdateTestButtonText()
    {
        if (_preamp.IsSelfTesting)
        {
            _testApoButton.Text = S.T("Testing (-12 dB)…", "Test (-12 dB)…", "测试中 (-12 dB)…");
            _testApoButton.CustomFill = UiTheme.WarnAmberSoft;
            _testApoButton.CustomFore = UiTheme.WarnAmber;
        }
        else
        {
            _testApoButton.Text = S.T("3s APO test", "3s test APO", "3秒测试 APO");
            _testApoButton.CustomFill = null;
            _testApoButton.CustomFore = null;
        }
        _testApoButton.Invalidate();
    }

    private void ApplyTooltips()
    {
        void Tip(string text, params Control[] controls)
        {
            foreach (var c in controls) _tips.SetToolTip(c, text);
        }

        Tip(S.T(
            "Live device headroom and real Equalizer APO status on the active output device.\nFinal perceived volume = APO headroom × Windows session volume.",
            "Aktuální rezerva a reálný stav Equalizer APO na aktivním výstupu.\nVýsledná hlasitost = rezerva APO × hlasitost session Windows.",
            "显示当前播放设备的真实 Equalizer APO 生效状态与设备余量。\n单应用最终听感 = APO 设备余量 × 该应用的 Windows 会话音量。"),
            _status, _hint, _modeBadge);

        Tip(S.T("Active audio applications, sorted with playing apps on top.",
                "Aktivní aplikace se zvukem, hrající jsou nahoře.",
                "正在输出或近期活动过的应用程序列表，正在发声的应用优先排在上方。"), _colApp);

        Tip(S.T("Per-app target gain slider. Double-click or press Home to reset to 100 %.",
                "Slider cílového zesílení. Dvojklik nebo Home vrátí 100 %.",
                "单应用目标增益滑块。双击滑块或按 Home 键恢复 100%，滚轮与左右方向键步进 5%。"), _colGain);

        Tip(S.T("Target gain percentage and quick mute button.",
                "Cílové zesílení v procentech a tlačítko ztlumení.",
                "显示目标增益百分比与静音按钮。"), _colMute);

        Tip(S.T("Per-app policy: Lock volume (skip drag & reset), Ignore app (do not touch Windows volume), or Don't push headroom (Dynamic mode).",
                "Režim aplikace: Zamknout hlasitost, Ignorovat (nesahat na Windows) nebo Nezvedat rezervu.",
                "单应用控制策略：锁定音量（防误拖、不被全部重置影响）、忽略此应用（完全不接管系统音量）、或在动态模式下禁止推高全局余量。"), _colPolicy);

        Tip(S.T("Per-app loudness watchdog strength (0–100 %).",
                "Síla hlídače u konkrétní aplikace (0–100 %).",
                "单个应用的响度守护强度（0%–100%），点击数字可快速切换挡位。"), _colGuard);

        Tip(S.T(
            "Fixed headroom (Recommended): Keeps device headroom constant (e.g. 200 %). Changing, muting, or closing any app NEVER affects other apps or reloads APO.\n" +
            "Dynamic headroom: Expands headroom only when an app goes above the base headroom.",
            "Pevná rezerva (doporučeno): Rezerva se nikdy nemění — úprava, ztlumení ani zavření aplikace neovlivní ostatní a nepřepisuje APO.\n" +
            "Dynamická rezerva: Rezerva roste jen podle potřeby nad základní hodnotu.",
            "固定余量（推荐）：设备余量恒定不变（例如 200%）。调节、静音或关闭任何应用，均绝不影响其他应用、绝不重载 APO 文件。\n" +
            "动态余量：平时维持基础余量，仅在有应用拉得更高时才动态扩展。"),
            _modeLabel, _headroomModeBox);

        Tip(S.T("Constant device headroom and maximum gain for all apps in Fixed mode (100–400 %, default 200 % = +6.0 dB).",
                "Pevná rezerva zařízení a maximální zesílení v pevném režimu (100–400 %, výchozí 200 % = +6,0 dB).",
                "固定余量模式下的常驻设备余量与最大可放大倍率（100%–400%，默认 200% = +6.0 dB）。\n超过 200% 首次调高时会弹出听力保护确认。"),
            _fixedGainLabel, _fixedGainBox, _fixedGainUnit);

        Tip(S.T("Maximum slider limit in Dynamic mode (100–400 %).",
                "Maximální horní doraz sliderů v dynamickém režimu (100–400 %).",
                "动态余量模式下所有应用滑块允许拖动到的最大上限（100%–400%）。"),
            _limitLabel, _limitBox, _percentSign);

        Tip(S.T("Minimum baseline headroom kept in Dynamic mode (100–400 %, default 150 % ≈ +3.5 dB).",
                "Minimální základní rezerva v dynamickém režimu (100–400 %, výchozí 150 % ≈ +3,5 dB).",
                "动态余量模式下常驻维持的最低基础余量（100%–400%，默认 150% ≈ +3.5 dB）。"),
            _dynamicBaseLabel, _dynamicBaseBox, _dynamicBaseUnit);

        Tip(S.T("In Dynamic mode, keeps the highest saved gain (including closed apps) so other apps don't jump when a boosted app closes.",
                "V dynamickém režimu drží nejvyšší uložené zesílení i po zavření aplikace, aby ostatní neskočily.",
                "仅在动态余量模式下生效：把已关闭应用的历史最高增益纳入余量，避免关闭高增益应用后其他应用突然跳动。"),
            _rememberHeadroom, _rememberInfo);

        Tip(S.T("Releases extra headroom held by closed apps right now WITHOUT erasing their saved volumes.",
                "Okamžitě uvolní rezervu drženou zavřenými aplikacemi, aniž by smazal jejich uložené hlasitosti.",
                "立即释放当前由已关闭应用撑起的余量水位，但**保留**所有应用记住的音量（下次重开仍会自动恢复）。"),
            _releaseHeadroomBtn);

        Tip(S.T(
            "Controls how devices WITHOUT Equalizer APO behave:\n" +
            "• Off (default): Native 0–100 % independent mixer, never lowers other apps.\n" +
            "• On: Ratio mode — boosting one app lowers other non-ignored apps so you can raise speaker/headphone volume.",
            "Určuje chování na zařízeních BEZ Equalizer APO:\n" +
            "• Vypnuto (výchozí): Nativní 0–100 % bez ovlivnění ostatních aplikací.\n" +
            "• Zapnuto: Poměrový režim — zesílení jedné aplikace ztlumí ostatní neignorované.",
            "决定未安装/未勾选 Equalizer APO 的播放设备如何工作：\n" +
            "• 关闭（默认）：原生 0%–100% 独立控制，绝不互相压低其他应用。\n" +
            "• 开启：比例放大模式，通过压低未忽略的其他应用实现相对突出。"),
            _noApoRatioToggle);

        Tip(S.T(
            "When enabled (default), each output device is checked independently so apps on a non-APO speaker/virtual device are never lowered by your APO headset.\n" +
            "Turn off only if you use an unusual virtual driver whose APO cannot be detected in Windows registry.",
            "Při zapnutí (výchozí) se každé výstupní zařízení řeší zvlášť, takže aplikace na druhém výstupu bez APO nebudou ztlumené.\n" +
            "Vypni jen u netypických virtuálních ovladačů, kde registr APO nezobrazuje.",
            "默认开启：分别检测每个输出设备的 Equalizer APO 挂载状态，防止主耳机的放大余量连坐压低副音箱/虚拟设备上的应用。\n" +
            "仅当您使用无法在注册表识别的特殊虚拟驱动时才需要关闭此项。"),
            _isolateDeviceToggle);

        Tip(S.T("Automatically ducks sudden loud spikes so boosted apps stay below the ceiling.",
                "Automaticky stahuje náhlé špičky pod nastavený strop.",
                "响度守护（防爆音）：实时监测峰值，遇到突发强音时瞬时压低会话音量防止刺耳削波，结束后自动恢复。"), _watchdog);

        Tip(S.T("Configure watchdog ceiling, lowest floor, attack/release speed, and curve smoothness.",
                "Nastavení stropu, podlahy, nájezdu, návratu a plynulosti hlídače.",
                "打开响度守护详细参数设置窗口。"), _tweakButton);

        Tip(S.T("Draws the live perceived audio level right inside each gain slider track.",
                "Kreslí živou úroveň zvuku přímo v dráze slideru.",
                "在每个应用的增益滑块轨道内直接绘制实时听感电平条。"), _peakOnSlider);

        Tip(S.T("Global shortcut to bring App Amplifier to the front or hide it to the tray.",
                "Globální klávesová zkratka pro zobrazení nebo skrytí okna.",
                "系统级全局快捷键：随时呼出主窗口并置顶，前台时再按一次隐藏回托盘。"),
            _hotkeyLabel, _hotkeyBox, _hotkeyStatusBadge, _hotkeyTip, _hotkeyPill);

        Tip(S.T("Disable and clear the global shortcut.", "Vypne a vymaže globální zkratku.", "清除并禁用全局快捷键。"), _hotkeyClear);
        Tip(S.T("Switch UI language immediately.", "Okamžité přepnutí jazyka rozhraní.", "切换界面语言（即时生效并保存）。"), _languageLabel, _language);
        Tip(S.T("Start automatically in the tray when Windows signs in.", "Spustí aplikaci automaticky v oznamovací oblasti po přihlášení.", "登录 Windows 时自动静默启动到系统托盘。"), _autostart);
        Tip(S.T("Closing or minimizing hides to the system tray instead of exiting.", "Zavření nebo minimalizace schová okno do oznamovací oblasti.", "点击关闭或最小化时隐藏到托盘后台运行；彻底退出请右键托盘选“退出”。"), _background);

        Tip(S.T("Hooks App Amplifier into Equalizer APO config.txt (with backup) and turns on editor Instant mode.",
                "Zapojí aplikaci do config.txt (se zálohou) a zapne okamžitý režim editoru.",
                "自动接入 Equalizer APO 的 config.txt（自动备份、保留原 EQ）并开启编辑器即时生效模式。"), _setupButton);

        Tip(S.T("Opens Equalizer APO Device Selector as administrator so you can tick your headphones/speakers.",
                "Spustí výběr zařízení Equalizer APO jako správce pro zaškrtnutí sluchátek či reproduktorů.",
                "以管理员权限启动 Equalizer APO 设备选择器（DeviceSelector），勾选要启用放大的耳机或扬声器。"), _devicesButton);

        Tip(S.T(
            "Safely lowers Equalizer APO preamp by -12 dB for 2.5 seconds without touching Windows volumes, then restores it.\n" +
            "Play audio and click: if the sound clearly drops and comes back, Equalizer APO is genuinely active on your headset!",
            "Na 2,5 sekundy bezpečně sníží preamp Equalizer APO o -12 dB bez změny hlasitostí Windows a pak ho vrátí.\n" +
            "Pusť zvuk a klikni: pokud hlasitost znatelně klesne a vrátí se, Equalizer APO na sluchátkách opravdu funguje!",
            "安全听感自测：在不改动任何 Windows 应用音量的前提下，临时将 Equalizer APO 前级降低 -12 dB 持续 2.5 秒后自动恢复（绝不炸耳朵）。\n" +
            "播放任意音乐/视频时点击：若声音明显轻一大截再恢复，说明 APO 在当前耳机真实生效；若毫无变化，说明未勾选或系统禁用了音频增强！"),
            _testApoButton);

        Tip(S.T("Open the step-by-step Equalizer APO setup guide.", "Otevře průvodce nastavením Equalizer APO.", "打开 Equalizer APO 分步配置向导。"), _guideButton);
        Tip(S.T("Open official Equalizer APO download page.", "Otevře oficiální stránku ke stažení Equalizer APO.", "打开 Equalizer APO 官方下载页面。"), _downloadButton);

        Tip(S.T("Resets all UNLOCKED and non-ignored applications (including remembered closed apps) back to 100 % and unmutes them.\nLocked apps keep their saved volume.",
                "Vrátí všechny NEZAMČENÉ a neignorované aplikace zpět na 100 % a zruší ztlumení.\nZamčené aplikace si nastavení podrží.",
                "将所有未锁定且未忽略的应用（含已关闭应用的历史记忆）恢复为 100% 并取消静音。\n已锁定 🔒 或已忽略的应用将被安全跳过。"),
            _resetButton);

        Tip(S.T("Restores managed app volumes to 100 %, removes App Amplifier from Equalizer APO config, then exits.",
                "Vrátí hlasitosti spravovaných aplikací na 100 %, odebere zásah z Equalizer APO a ukončí aplikaci.",
                "还原全部托管应用为 100%，从 Equalizer APO 删除本程序的 Include 行与文件（保留您的原 EQ），然后退出。"),
            _removeButton);
    }

    // ------------------------------------------------------------------
    // 余量模式与参数交互
    // ------------------------------------------------------------------

    private void UpdateGainUnitLabels()
    {
        double fixedDb = PreampBackend.GainToDb((double)_fixedGainBox.Value / 100.0);
        _fixedGainUnit.Text = FormattableString.Invariant($"%  (+{fixedDb:0.0} dB)");

        double baseDb = PreampBackend.GainToDb((double)_dynamicBaseBox.Value / 100.0);
        _dynamicBaseUnit.Text = FormattableString.Invariant($"%  (+{baseDb:0.0} dB)");
    }

    private bool ConfirmHighGainIfNeeded(int targetPercent)
    {
        if (targetPercent <= 200 || _store.HighGainConfirmed) return true;

        double db = PreampBackend.GainToDb(targetPercent / 100.0);
        var answer = MessageBox.Show(this,
            S.T($"Allow amplification above 200 % (currently {targetPercent} %, +{db:0.0} dB)?\n\n" +
                "Very high boosts in headphones can be unpleasantly loud and may clip loud audio.\n" +
                "Loud sound watchdog helps protect your ears.",
                $"Povolit zesílení nad 200 % (teď {targetPercent} %, +{db:0.0} dB)?\n\n" +
                "Vysoké zesílení ve sluchátkách může být velmi hlasité a ořezávat špičky.\n" +
                "Hlídač hlasitých zvuků pomáhá chránit sluch.",
                $"确定允许将放大倍率提高至 200% 以上（当前 {targetPercent}%，+{db:0.0} dB）吗？\n\n" +
                "在耳机上设置过高增益可能导致刺耳过响或高电平削波失真，建议保持开启「响度守护（防爆音）」。"),
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.Yes) return false;

        _store.HighGainConfirmed = true;
        _store.Save();
        return true;
    }

    private void OnHeadroomModeChanged()
    {
        if (_loading) return;
        var mode = _headroomModeBox.SelectedIndex == 1 ? HeadroomMode.Dynamic : HeadroomMode.Fixed;
        _engine.Mode = mode;
        _store.Mode = mode;
        _releasedClosedHeadroom = false;
        _store.Save();

        UpdateAudioModeVisibility();
        SyncRememberedHeadroom();
        _engine.Apply();
        SyncRowsModeAndLimits(clampGain: false);
        UpdateStatus();
    }

    private void OnFixedGainChanged()
    {
        if (_loading) return;
        int val = (int)_fixedGainBox.Value;
        if (!ConfirmHighGainIfNeeded(val))
        {
            _loading = true;
            _fixedGainBox.Value = Math.Min(200, _store.FixedHeadroomPercent);
            _loading = false;
            UpdateGainUnitLabels();
            return;
        }

        _store.FixedHeadroomPercent = val;
        _engine.FixedHeadroomGain = val / 100.0;
        _store.Save();
        UpdateGainUnitLabels();

        SyncRowsModeAndLimits(clampGain: true);
        _engine.Apply();
        UpdateStatus();
    }

    private void OnDynamicLimitChanged()
    {
        if (_loading) return;
        int val = (int)_limitBox.Value;
        if (!ConfirmHighGainIfNeeded(val))
        {
            _loading = true;
            _limitBox.Value = Math.Min(200, _store.Limit);
            _loading = false;
            return;
        }

        _store.Limit = val;
        if (_dynamicBaseBox.Value > val)
        {
            _loading = true;
            _dynamicBaseBox.Value = val;
            _loading = false;
            _store.DynamicBasePercent = val;
            _engine.DynamicBaseGain = val / 100.0;
            UpdateGainUnitLabels();
        }
        _store.Save();

        SyncRememberedHeadroom();
        SyncRowsModeAndLimits(clampGain: true);
        _engine.Apply();
        UpdateStatus();
    }

    private void OnDynamicBaseChanged()
    {
        if (_loading) return;
        int val = (int)_dynamicBaseBox.Value;
        if (val > (int)_limitBox.Value)
        {
            if (!ConfirmHighGainIfNeeded(val))
            {
                _loading = true;
                _dynamicBaseBox.Value = (int)_limitBox.Value;
                _loading = false;
                UpdateGainUnitLabels();
                return;
            }
            _loading = true;
            _limitBox.Value = val;
            _loading = false;
            _store.Limit = val;
        }

        _store.DynamicBasePercent = val;
        _engine.DynamicBaseGain = val / 100.0;
        _store.Save();
        UpdateGainUnitLabels();

        SyncRememberedHeadroom();
        _engine.Apply();
        SyncRowsModeAndLimits(clampGain: false);
        UpdateStatus();
    }

    private void ReleaseClosedHeadroom()
    {
        _releasedClosedHeadroom = true;
        SyncRememberedHeadroom();
        _engine.Apply();
        SyncRowsModeAndLimits(clampGain: false);
        UpdateStatus();
    }

    /// <summary>将各应用行的滑块上限与模式提示同步到最新引擎状态。</summary>
    private void SyncRowsModeAndLimits(bool clampGain)
    {
        bool dynamic = _engine.Mode == HeadroomMode.Dynamic;
        int globalLimit = EffectiveLimit;
        foreach (var row in _rows.Values)
        {
            bool apo = _engine.UsesApoPipeline(row.Entry);
            bool nativeOnly = !apo && !_engine.NoApoRatioMode;
            row.SetModeContext(dynamic, nativeOnly);
            int appMax = _engine.GetAppMaxGainPercent(row.Entry, globalLimit);
            row.SetLimit(appMax, clampGain: clampGain && apo);
        }
    }

    // ------------------------------------------------------------------
    // 3 秒安全听感自测 APO
    // ------------------------------------------------------------------

    private void StartApoSelfTest()
    {
        if (_preamp.IsSelfTesting)
        {
            FinishApoSelfTest();
            return;
        }

        if (!_preamp.IsAvailable)
        {
            Warn(S.T("Equalizer APO is not installed yet.", "Equalizer APO není nainstalované.", "尚未检测到 Equalizer APO，请先下载安装。"));
            return;
        }

        if (!_preamp.IsIncluded)
        {
            Warn(S.T("App Amplifier is not hooked into config.txt yet. Click 'Set up APO' first.",
                     "Aplikace ještě není zapojená v config.txt. Nejdřív klikni na 'Nastavit APO'.",
                     "本程序尚未接入 config.txt，请先点击“一键配置 APO”。"));
            return;
        }

        if (!_preamp.BeginSelfTest(-12.0, out string err))
        {
            Warn(S.T("Could not write test value to Equalizer APO:\n", "Nepodařilo se zapsat testovací hodnotu do Equalizer APO:\n", "无法写入测试配置到 Equalizer APO：\n") + err);
            return;
        }

        UpdateTestButtonText();
        UpdateApoBadges();
        UpdateStatus();
        _selfTestTimer.Stop();
        _selfTestTimer.Start();
    }

    private void FinishApoSelfTest()
    {
        _selfTestTimer.Stop();
        _preamp.EndSelfTest();
        UpdateTestButtonText();
        UpdateApoBadges();
        UpdateStatus();
    }

    // ------------------------------------------------------------------
    // 全局快捷键与 APO 徽章
    // ------------------------------------------------------------------

    private void OnHotkeyChanged()
    {
        var spec = _hotkeyBox.Hotkey;
        _hotkeyManager.Apply(spec);
        if (!_loading)
        {
            _store.ToggleHotkey = spec;
            _store.Save();
        }
        UpdateHotkeyUi();
    }

    private void UpdateHotkeyUi()
    {
        string keyText = _hotkeyManager.Current.Format();
        switch (_hotkeyManager.Status)
        {
            case HotkeyStatus.Registered:
                _hotkeyStatusBadge.Text = S.T("Active (press anytime to toggle)", "Aktivní (rychlé přepnutí okna)", "已生效（随时按此键呼出/隐藏）");
                _hotkeyStatusBadge.PillBackColor = UiTheme.AccentTealSoft;
                _hotkeyStatusBadge.PillForeColor = UiTheme.AccentTeal;

                _hotkeyPill.Text = S.T($"Shortcut: {keyText}  (click to edit)", $"Zkratka: {keyText}  (upravit)", $"呼出快捷键：{keyText}（点击修改）");
                _hotkeyPill.PillBackColor = UiTheme.AccentBlueSoft;
                _hotkeyPill.PillForeColor = UiTheme.AccentBlue;
                break;

            case HotkeyStatus.Conflict:
                _hotkeyStatusBadge.Text = S.T("Already in use by another app", "Obsazeno jinou aplikací", "已被其他软件占用，请换一组");
                _hotkeyStatusBadge.PillBackColor = UiTheme.DangerRedSoft;
                _hotkeyStatusBadge.PillForeColor = UiTheme.DangerRed;

                _hotkeyPill.Text = S.T($"Shortcut conflict: {keyText}", $"Konflikt zkratky: {keyText}", $"快捷键冲突：{keyText}（点击重设）");
                _hotkeyPill.PillBackColor = UiTheme.DangerRedSoft;
                _hotkeyPill.PillForeColor = UiTheme.DangerRed;
                break;

            default:
                _hotkeyStatusBadge.Text = S.T("Disabled", "Vypnuto", "未启用快捷键");
                _hotkeyStatusBadge.PillBackColor = UiTheme.SurfaceSubtle;
                _hotkeyStatusBadge.PillForeColor = UiTheme.TextMuted;

                _hotkeyPill.Text = S.T("Shortcut: Not set  (click to set)", "Zkratka: Nenastaveno  (nastavit)", "呼出快捷键：未设置（点击配置）");
                _hotkeyPill.PillBackColor = UiTheme.SurfaceSubtle;
                _hotkeyPill.PillForeColor = UiTheme.TextSecondary;
                break;
        }
    }

    private void ToggleWindowFromHotkey()
    {
        bool visibleOnFront = Visible && WindowState != FormWindowState.Minimized &&
                              NativeMethods.GetForegroundWindow() == Handle;
        if (visibleOnFront)
        {
            if (_background.Checked)
                HideToTray(string.Empty, showBalloon: false);
            else
                WindowState = FormWindowState.Minimized;
            return;
        }

        ShowFromTray();
    }

    private void UpdateApoBadges()
    {
        bool installed = _preamp.IsAvailable;
        bool hooked = _preamp.IsIncluded;
        var devState = _engine.DefaultDeviceApoState;
        string devName = string.IsNullOrEmpty(_engine.DefaultDeviceName)
            ? S.T("Default output", "Výchozí výstup", "默认播放设备")
            : _engine.DefaultDeviceName;

        _apoInstallBadge.Text = installed
            ? S.T("Equalizer APO: Installed", "Equalizer APO: Nainstalováno", "Equalizer APO：已安装")
            : S.T("Equalizer APO: Missing", "Equalizer APO: Chybí", "Equalizer APO：未安装");
        _apoInstallBadge.PillBackColor = installed ? UiTheme.AccentTealSoft : UiTheme.WarnAmberSoft;
        _apoInstallBadge.PillForeColor = installed ? UiTheme.AccentTeal : UiTheme.WarnAmber;

        _apoHookBadge.Text = hooked
            ? S.T("config.txt: Hooked up", "config.txt: Zapojeno", "config.txt：已接入")
            : S.T("config.txt: Not hooked up", "config.txt: Nezapojeno", "config.txt：尚未接入");
        _apoHookBadge.PillBackColor = hooked ? UiTheme.AccentTealSoft : UiTheme.WarnAmberSoft;
        _apoHookBadge.PillForeColor = hooked ? UiTheme.AccentTeal : UiTheme.WarnAmber;

        switch (devState)
        {
            case EndpointApoState.Active:
                _apoDeviceBadge.Text = S.T("Current device: APO Active", "Aktuální výstup: APO aktivní", "当前设备：APO 已真实挂载生效");
                _apoDeviceBadge.PillBackColor = UiTheme.AccentTealSoft;
                _apoDeviceBadge.PillForeColor = UiTheme.AccentTeal;
                break;

            case EndpointApoState.EnhancementsDisabled:
                _apoDeviceBadge.Text = S.T("Current device: Enhancements OFF!", "Výstup: Vylepšení zvuku VYPNUTO!", "当前设备：系统“音频增强”已关闭！");
                _apoDeviceBadge.PillBackColor = UiTheme.DangerRedSoft;
                _apoDeviceBadge.PillForeColor = UiTheme.DangerRed;
                break;

            case EndpointApoState.NotHookedToDevice:
                _apoDeviceBadge.Text = S.T("Current device: Not ticked in DeviceSelector!", "Výstup: Nezaškrtnuto v DeviceSelectoru!", "当前设备：尚未在设备选择器中勾选！");
                _apoDeviceBadge.PillBackColor = UiTheme.WarnAmberSoft;
                _apoDeviceBadge.PillForeColor = UiTheme.WarnAmber;
                break;

            case EndpointApoState.Unknown:
                _apoDeviceBadge.Text = S.T("Current device: APO status unreadable (assumed on)", "Výstup: Stav APO nečitelný (předpokládá se zapnuto)", "当前设备：无法读取注册表（保守按已启用处理）");
                _apoDeviceBadge.PillBackColor = UiTheme.AccentBlueSoft;
                _apoDeviceBadge.PillForeColor = UiTheme.AccentBlue;
                break;

            default:
                _apoDeviceBadge.Text = S.T("Equalizer APO not installed", "Equalizer APO není nainstalováno", "未安装 Equalizer APO");
                _apoDeviceBadge.PillBackColor = UiTheme.SurfaceSubtle;
                _apoDeviceBadge.PillForeColor = UiTheme.TextMuted;
                break;
        }

        if (_preamp.IsSelfTesting)
        {
            _apoDeviceTip.ForeColor = UiTheme.WarnAmber;
            _apoDeviceTip.Text = S.T(
                $"Testing ({devName}): Preamp lowered by -12 dB for 2.5 s — if playing audio clearly gets quieter then returns, APO works!",
                $"Test ({devName}): Preamp snížen o -12 dB na 2,5 s — pokud hrající zvuk znatelně ztichne a vrátí se, APO funguje!",
                $"听感自测中（{devName}）：已临时压低 -12 dB 持续 2.5 秒 —— 若正在播放的声音明显轻一大截后恢复，说明 APO 真实生效！");
        }
        else if (!string.IsNullOrEmpty(_preamp.LastWriteError))
        {
            _apoDeviceTip.ForeColor = UiTheme.DangerRed;
            _apoDeviceTip.Text = S.T(
                $"Config write busy/failed ({_preamp.LastWriteError}) — will retry automatically.",
                $"Zápis konfigurace zaneprázdněn ({_preamp.LastWriteError}) — automaticky se zopakuje.",
                $"APO 配置文件短暂占用或写入失败（{_preamp.LastWriteError}），将在下次更新自动重试，不会中断音频。");
        }
        else if (devState == EndpointApoState.NotHookedToDevice)
        {
            _apoDeviceTip.ForeColor = UiTheme.WarnAmber;
            _apoDeviceTip.Text = S.T(
                $"Default output: {devName} — Click 'Audio devices…' to tick it, replug/restart audio, then click '3s APO test'.",
                $"Výchozí výstup: {devName} — Klikni na 'Zvuková zařízení…', zaškrtni jej a ověř tlačítkem '3s test APO'.",
                $"默认设备：{devName} —— 请点击“选择音频设备…”勾选该设备，重插或重启后点“3秒测试 APO”验证。");
        }
        else if (devState == EndpointApoState.EnhancementsDisabled)
        {
            _apoDeviceTip.ForeColor = UiTheme.DangerRed;
            _apoDeviceTip.Text = S.T(
                $"Default output: {devName} — Enable 'Audio Enhancements' in Windows Sound settings, otherwise Equalizer APO is bypassed.",
                $"Výchozí výstup: {devName} — Zapni 'Vylepšení zvuku' v nastavení Windows, jinak se Equalizer APO obchází.",
                $"默认设备：{devName} —— 请在 Windows 声音属性中开启“音频增强”，否则系统会跳过 Equalizer APO！");
        }
        else
        {
            _apoDeviceTip.ForeColor = UiTheme.TextMuted;
            _apoDeviceTip.Text = S.T(
                $"Default output: {devName} · Click '3s APO test' while playing audio to verify.",
                $"Výchozí výstup: {devName} · Při přehrávání klikni na '3s test APO' pro ověření.",
                $"默认设备：{devName} · 播放声音时点“3秒测试 APO”即可验证当前耳机是否生效。");
        }

        _testApoButton.Enabled = installed && hooked;
    }

    // ------------------------------------------------------------------
    // 语言与托盘
    // ------------------------------------------------------------------

    private void OnLanguageChanged()
    {
        S.Current = _language.SelectedIndex switch
        {
            0 => Lang.Chinese,
            2 => Lang.Czech,
            _ => Lang.English,
        };
        if (!_loading)
        {
            _store.Language = S.Current;
            _store.Save();
        }
        ApplyTexts();
    }

    private void SetupTray()
    {
        _trayIcon = AppIcons.CreateTrayIcon();
        _tray.Icon = _trayIcon;
        _tray.Visible = true;

        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowFromTray();
        };

        _trayShow = new ToolStripMenuItem(string.Empty, null, (_, _) => ShowFromTray());
        _trayReset = new ToolStripMenuItem(string.Empty, null, (_, _) => ResetAll());
        _trayExit = new ToolStripMenuItem(string.Empty, null, (_, _) => ExitApplication());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_trayShow);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_trayReset);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_trayExit);
        _tray.ContextMenuStrip = menu;
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowShow && value)
        {
            if (!IsHandleCreated) CreateHandle();
            EnsureInitialized();
            base.SetVisibleCore(false);
            return;
        }
        base.SetVisibleCore(value);
    }

    private void ShowFromTray()
    {
        _allowShow = true;
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;

        if (!Visible)
            Show();

        _engine.MetersVisible = true;
        if (_initialized && !_uiTimer.Enabled) _uiTimer.Start();
        if (_refreshTimer.Interval != 1000) _refreshTimer.Interval = 1000;

        NativeMethods.BringWindowToForeground(Handle);
        Activate();
    }

    private void HideToTray(string reason, bool showBalloon = true)
    {
        _engine.MetersVisible = false;
        _uiTimer.Stop();
        if (_refreshTimer.Interval != 2000) _refreshTimer.Interval = 2000;

        if (Visible) Hide();

        if (showBalloon && !_store.TrayHintShown)
        {
            _tray.ShowBalloonTip(4000, Text,
                reason + " " + S.T("It keeps running in the background and volumes stay watched.",
                                   "Běží dál na pozadí, hlasitosti se hlídají.",
                                   "程序将在后台继续运行并持续守护各应用音量。"),
                ToolTipIcon.Info);
            _store.TrayHintShown = true;
        }
    }

    private void ExitApplication()
    {
        _exiting = true;
        Close();
    }

    public static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true,
            });
        }
        catch { }
    }

    private void Warn(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    // ------------------------------------------------------------------
    // 生命周期与业务逻辑
    // ------------------------------------------------------------------

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        EnsureInitialized();
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;

        _loading = true;
        _engine.Mode = _store.Mode;
        _engine.FixedHeadroomGain = _store.FixedHeadroomPercent / 100.0;
        _engine.DynamicBaseGain = _store.DynamicBasePercent / 100.0;
        _engine.IsolateByDevice = _store.IsolateByDevice;
        _engine.NoApoRatioMode = _store.NoApoRatioMode;

        _headroomModeBox.SelectedIndex = _store.Mode == HeadroomMode.Dynamic ? 1 : 0;
        _fixedGainBox.Value = _store.FixedHeadroomPercent;
        _limitBox.Value = _store.Limit;
        _dynamicBaseBox.Value = Math.Min(_store.DynamicBasePercent, _store.Limit);
        _rememberHeadroom.Checked = _store.RememberHeadroom;
        _noApoRatioToggle.Checked = _store.NoApoRatioMode;
        _isolateDeviceToggle.Checked = _store.IsolateByDevice;
        _watchdog.Checked = _store.WatchdogOn;
        _background.Checked = _store.BackgroundOn;
        _peakOnSlider.Checked = _store.PeakOnSlider;
        _autostart.Checked = Autostart.IsEnabled;
        _engine.WatchdogEnabled = _watchdog.Checked;
        _hotkeyBox.Hotkey = _store.ToggleHotkey;
        _hotkeyManager.Apply(_store.ToggleHotkey);
        SyncRememberedHeadroom();
        ApplyWatchdogSettings(applyToEngine: false);
        _loading = false;

        UpdateGainUnitLabels();
        UpdateAudioModeVisibility();
        _devicesButton.Enabled = _preamp.IsAvailable;
        _setupButton.Enabled = _preamp.IsAvailable;
        UpdateHotkeyUi();
        UpdateStatus();

        _engine.SessionsChanged += () =>
        {
            if (_refreshQueued || _systemShutdown) return;
            _refreshQueued = true;
            try
            {
                BeginInvoke(() =>
                {
                    _refreshQueued = false;
                    if (!_systemShutdown) RefreshList();
                });
            }
            catch { _refreshQueued = false; }
        };

        _engine.AppMetadataLoaded += (exePath, friendlyName, icon) =>
        {
            if (_systemShutdown || IsDisposed)
            {
                icon?.Dispose();
                return;
            }
            try
            {
                BeginInvoke(() =>
                {
                    if (_systemShutdown || IsDisposed)
                    {
                        icon?.Dispose();
                        return;
                    }
                    var updated = _engine.ApplyLoadedMetadata(exePath, friendlyName, icon);
                    if (updated != null && _rows.TryGetValue(updated.Key, out var row))
                        row.RefreshMetadata();
                });
            }
            catch { icon?.Dispose(); }
        };

        // 先让首帧 UI 立即呈现，再扫描音频会话并启动定时器
        BeginInvoke(() =>
        {
            if (_systemShutdown || IsDisposed) return;
            RefreshList();
            _refreshTimer.Interval = Visible ? 1000 : 2000;
            _refreshTimer.Start();
            _meterTimer.Start();
            if (Visible) _uiTimer.Start();
            _gcTimer.Start();
        });

        // 后台线程完成开机自启路径刷新与 config.txt 接入（EnsureIncluded 已加锁且不再覆盖有效 Preamp）
        Task.Run(() =>
        {
            Autostart.RefreshPathIfEnabled();

            bool apoAvailable = _preamp.IsAvailable;
            string includeProblem = null;
            bool includeOk = !apoAvailable || _preamp.EnsureIncluded(out includeProblem);

            if (_systemShutdown || IsDisposed) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (_systemShutdown || IsDisposed) return;
                    _engine.RefreshDeviceApoStates();
                    if (_tabApo.Visible) UpdateApoBadges();

                    if (apoAvailable && includeOk)
                    {
                        _engine.Apply();
                        SyncRowsModeAndLimits(clampGain: false);
                        UpdateStatus();
                    }
                    else if (!apoAvailable)
                    {
                        var answer = MessageBox.Show(this,
                            S.T("Equalizer APO was not found.\n\n" +
                                "Without it, App Amplifier runs in safe Native 0–100 % mode by default (never lowering other apps), " +
                                "or you can enable Ratio mode in settings. To genuinely amplify individual apps above 100 % with zero latency, install Equalizer APO.\n\n" +
                                "Open the download page?",
                                "Equalizer APO nebylo nalezeno.\n\n" +
                                "Bez něj běží aplikace ve výchozím nativním režimu 0–100 % (neztlumuje ostatní), " +
                                "nebo lze v nastavení zapnout poměrový režim. Pro skutečné zesílení nad 100 % bez latence nainstaluj Equalizer APO.\n\n" +
                                "Otevřít stránku ke stažení?",
                                "未检测到 Equalizer APO。\n\n" +
                                "未安装时，本程序默认运行在安全的「原生 0%–100% 模式」（互不压低其他应用），您也可在设置中开启比例模式。" +
                                "如需零延迟将单个应用真正放大到 100% 以上，请安装 Equalizer APO。\n\n是否立即打开 Equalizer APO 官方下载页面？"),
                            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                        if (answer == DialogResult.Yes) OpenUrl(PreampBackend.DownloadUrl);
                    }
                    else
                    {
                        Warn(S.T("Could not write to the Equalizer APO configuration:\n",
                                 "Nepodařilo se zapsat do konfigurace Equalizer APO:\n",
                                 "无法写入 Equalizer APO 配置文件：\n") + includeProblem);
                    }
                });
            }
            catch { }
        });
    }

    private void SetUpEqualizerApo()
    {
        if (!_preamp.IsAvailable)
        {
            Warn(S.T("Equalizer APO is not installed. Use the Download button first.",
                     "Equalizer APO není nainstalované. Použij nejdřív tlačítko Stáhnout.",
                     "尚未安装 Equalizer APO，请先点击“下载 Equalizer APO”按钮安装。"));
            return;
        }

        var report = new System.Text.StringBuilder();

        if (_preamp.EnsureIncluded(out string problem))
        {
            report.AppendLine(S.T("• Amplifier hooked into config.txt (your own EQ and preamp kept).",
                                  "• Zesilovač zapojen do config.txt (tvůj EQ i preamp zůstávají).",
                                  "• 已将本程序接入 config.txt（您原有的 EQ 与前置放大配置已保留）。"));
        }
        else
        {
            report.AppendLine(S.T("• Could not write to config.txt: ",
                                  "• Nepodařilo se zapsat do config.txt: ",
                                  "• 写入 config.txt 失败：") + problem);
        }

        if (PreampBackend.SetEditorInstantMode(out string regProblem))
        {
            report.AppendLine(S.T("• Instant mode turned on — the editor now applies and saves changes as you type.",
                                  "• Okamžitý režim zapnut — editor teď ukládá změny ihned při psaní.",
                                  "• 已开启编辑器即时生效模式（Instant mode）—— 编辑修改时将实时保存并生效。"));
        }
        else
        {
            report.AppendLine(S.T("• Could not turn on instant mode: ",
                                  "• Nepodařilo se zapnout okamžitý režim: ",
                                  "• 开启即时生效模式失败：") + regProblem);
        }

        if (!_preamp.CanWrite())
        {
            report.AppendLine(S.T("• Warning: the config folder is not writable. Run as administrator or reinstall APO to a writable folder.",
                                  "• Pozor: do složky s konfigurací nejde zapisovat. Spusť jako správce nebo přeinstaluj APO.",
                                  "• 警告：配置目录没有写入权限。请以管理员身份运行本程序，或将 Equalizer APO 安装到可写目录。"));
        }

        _engine.RefreshDeviceApoStates();
        if (_engine.DefaultDeviceApoState == EndpointApoState.Active)
        {
            report.AppendLine();
            report.AppendLine(S.T("• Detected Equalizer APO is already active on your default output device! Click '3s APO test' anytime to verify by ear.",
                                  "• Equalizer APO je již aktivní na tvém výchozím výstupu! Kdykoli ověř tlačítkem '3s test APO'.",
                                  "• 已检测到当前默认播放设备已真实挂载 Equalizer APO！您可以随时播放声音并点击“3秒测试 APO”验证听感。"));
        }
        else
        {
            report.AppendLine();
            report.AppendLine(S.T("Still to do by hand: tick your output device in 'Audio devices…' (DeviceSelector), replug/restart audio, then verify with '3s APO test'.",
                                  "Zbývá udělat ručně: zaškrtnout výstup v 'Zvuková zařízení…', znovu připojit/restartovat zvuk a ověřit přes '3s test APO'.",
                                  "还需手动一步：点击“选择音频设备…”勾选当前使用的耳机/扬声器，重插设备或重启音频后，点“3秒测试 APO”确认生效。"));
        }

        _engine.Apply();
        SyncRowsModeAndLimits(clampGain: false);
        UpdateApoBadges();
        UpdateStatus();

        MessageBox.Show(this, report.ToString(), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenWatchdogSettings()
    {
        using var dialog = new WatchdogSettingsForm(
            _store.WatchdogCeiling, _store.WatchdogFloor,
            _store.WatchdogAttackMs, _store.WatchdogReleaseMs, _store.WatchdogSmoothness);

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _store.WatchdogCeiling = dialog.CeilingPercent;
        _store.WatchdogFloor = dialog.FloorPercent;
        _store.WatchdogAttackMs = dialog.AttackMs;
        _store.WatchdogReleaseMs = dialog.ReleaseMs;
        _store.WatchdogSmoothness = dialog.SmoothnessPercent;
        ApplyWatchdogSettings();
        _store.Save();
    }

    private void ApplyWatchdogSettings(bool applyToEngine = true)
    {
        _engine.Ceiling = _store.WatchdogCeiling / 100.0;
        _engine.Floor = _store.WatchdogFloor / 100.0;
        _engine.AttackMs = _store.WatchdogAttackMs;
        _engine.ReleaseMs = _store.WatchdogReleaseMs;
        _engine.Smoothness = _store.WatchdogSmoothness / 100.0;

        int mark = CeilingMark;
        foreach (var row in _rows.Values) row.SetCeilingMark(mark);

        if (applyToEngine) _engine.Apply();
    }

    private int CeilingMark => _watchdog.Checked ? _store.WatchdogCeiling : 0;

    private void OnAutostartToggled()
    {
        if (_loading) return;

        if (!Autostart.Set(_autostart.Checked, out string problem))
        {
            Warn(S.T("Could not change the Windows startup entry:\n",
                     "Nepodařilo se změnit spouštění s Windows:\n",
                     "无法修改 Windows 开机自启设置：\n") + problem);
            _loading = true;
            _autostart.Checked = Autostart.IsEnabled;
            _loading = false;
        }
    }

    private void RefreshList()
    {
        _engine.Refresh();

        double externalBefore = _preamp.ExternalDb;
        _preamp.RefreshExternalDb();
        bool changed = Math.Abs(externalBefore - _preamp.ExternalDb) > 0.01;
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int rowWidth = Math.Max(828, _list.ClientSize.Width - 36);
        var toAdd = new List<AppRow>();
        var toRemove = new List<string>();
        bool dynamic = _engine.Mode == HeadroomMode.Dynamic;
        int globalLimit = EffectiveLimit;

        foreach (var app in _engine.Apps.OrderByDescending(a => a.HasActiveSession)
                                        .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            live.Add(app.Key);
            if (_rows.TryGetValue(app.Key, out var existingRow))
            {
                bool apo = _engine.UsesApoPipeline(app);
                existingRow.SetModeContext(dynamic, !apo && !_engine.NoApoRatioMode);
                existingRow.SetLimit(_engine.GetAppMaxGainPercent(app, globalLimit), clampGain: false);
                continue;
            }

            if (_store.TryGet(app.Key, out double saved)) app.Gain = saved;
            if (_store.TryGetStrength(app.Key, out double strength)) app.WatchdogStrength = strength;
            app.Locked = _store.GetLocked(app.Key);
            app.Ignored = _store.GetIgnored(app.Key);
            app.NoPushHeadroom = _store.GetNoPush(app.Key);

            // 若有之前已关闭的高增益应用重新启动，则自动恢复动态记忆追踪
            if (app.Gain > 1.0 && !app.Ignored && !app.NoPushHeadroom)
                _releasedClosedHeadroom = false;

            var row = new AppRow(app) { Width = rowWidth };
            bool appUsesApo = _engine.UsesApoPipeline(app);
            row.SetModeContext(dynamic, !appUsesApo && !_engine.NoApoRatioMode);
            row.SetLimit(_engine.GetAppMaxGainPercent(app, globalLimit), clampGain: false);
            row.SetShowPeakOnSlider(_peakOnSlider.Checked);
            row.SetCeilingMark(CeilingMark);
            row.SetWatchdogAvailable(_watchdog.Checked);
            row.GainChanged += OnGainChanged;
            row.MuteChanged += OnMuteChanged;
            row.WatchdogStrengthChanged += OnWatchdogStrengthChanged;
            row.LockedChanged += OnLockedChanged;
            row.IgnoredChanged += OnIgnoredChanged;
            row.NoPushChanged += OnNoPushChanged;
            _rows[app.Key] = row;
            toAdd.Add(row);
            changed = true;
        }

        foreach (var key in _rows.Keys)
        {
            if (!live.Contains(key)) toRemove.Add(key);
        }

        if (toAdd.Count > 0 || toRemove.Count > 0)
        {
            _list.SuspendLayout();
            try
            {
                foreach (var row in toAdd)
                    _list.Controls.Add(row);

                foreach (var key in toRemove)
                {
                    var row = _rows[key];
                    _list.Controls.Remove(row);
                    row.Dispose();
                    _rows.Remove(key);
                    changed = true;
                }

                _emptyState.Visible = _rows.Count == 0;
            }
            finally
            {
                _list.ResumeLayout(true);
            }
        }
        else
        {
            _emptyState.Visible = _rows.Count == 0;
        }

        if (changed)
        {
            SyncRememberedHeadroom();
            _engine.Apply();
            SyncRowsModeAndLimits(clampGain: false);
        }
        if (_tabApo.Visible) UpdateApoBadges();
        UpdateStatus();
    }

    private int EffectiveLimit => _engine.Mode == HeadroomMode.Fixed
        ? (int)_fixedGainBox.Value
        : (int)_limitBox.Value;

    /// <summary>动态余量模式下同步已保存的历史最高增益；若用户点击了「释放余量」，则暂仅按运行中的应用计算。</summary>
    private void SyncRememberedHeadroom()
    {
        bool active = _engine.Mode == HeadroomMode.Dynamic && _rememberHeadroom.Checked && !_releasedClosedHeadroom;
        _engine.RememberHeadroom = active;
        if (active)
        {
            var (maxGain, sourceName) = _store.GetMaxSavedGain(EffectiveLimit / 100.0);
            _engine.RememberedMaxGain = maxGain;
            _rememberedSourceName = sourceName;
        }
        else
        {
            _engine.RememberedMaxGain = 1.0;
            _rememberedSourceName = null;
        }
    }

    private void OnGainChanged(AppEntry app, double gain)
    {
        _store.Set(app.Key, gain);
        if (gain > 1.0 && !app.Ignored && !app.NoPushHeadroom)
            _releasedClosedHeadroom = false;
        SyncRememberedHeadroom();
        _engine.SetGain(app, gain);
        if (_engine.Mode == HeadroomMode.Dynamic)
            SyncRowsModeAndLimits(clampGain: false);
        UpdateStatus();
    }

    private void OnMuteChanged(AppEntry app, bool muted)
    {
        _engine.SetMuted(app, muted);
        UpdateStatus();
    }

    private void OnWatchdogStrengthChanged(AppEntry app, double strength)
    {
        _engine.SetWatchdogStrength(app, strength);
        _store.SetStrength(app.Key, strength);
        UpdateStatus();
    }

    private void OnLockedChanged(AppEntry app, bool locked)
    {
        _engine.SetLocked(app, locked);
        _store.SetLocked(app.Key, locked);
        _store.Save();
    }

    private void OnIgnoredChanged(AppEntry app, bool ignored)
    {
        _engine.SetIgnored(app, ignored);
        _store.SetIgnored(app.Key, ignored);
        _store.Save();
        SyncRememberedHeadroom();
        SyncRowsModeAndLimits(clampGain: false);
        UpdateStatus();
    }

    private void OnNoPushChanged(AppEntry app, bool noPush)
    {
        _engine.SetNoPushHeadroom(app, noPush);
        _store.SetNoPush(app.Key, noPush);
        _store.Save();
        SyncRememberedHeadroom();
        SyncRowsModeAndLimits(clampGain: false);
        UpdateStatus();
    }

    private void UpdateMeters()
    {
        _engine.UpdateMeters();
        int wanted = _engine.NeedsFastTick ? MixerEngine.TickMs : MixerEngine.IdleTickMs;
        if (_meterTimer.Interval != wanted) _meterTimer.Interval = wanted;
    }

    private void UpdateRememberInfo()
    {
        if (_engine.Mode == HeadroomMode.Fixed)
        {
            int fixedPct = (int)Math.Round(_engine.FixedHeadroomGain * 100);
            double fixedDb = PreampBackend.GainToDb(_engine.FixedHeadroomGain);
            _fixedModeHint.ForeColor = UiTheme.AccentTeal;
            _fixedModeHint.Text = S.T(
                FormattableString.Invariant($"Fixed {fixedPct}% (+{fixedDb:0.0} dB) · Adjusting, muting, or closing any app never affects others"),
                FormattableString.Invariant($"Pevná {fixedPct} % (+{fixedDb:0.0} dB) · Změna, ztlumení ani zavření neovlivní ostatní"),
                FormattableString.Invariant($"固定 {fixedPct}% (+{fixedDb:0.0} dB) · 调单应用/静音/关闭均不影响其他软件，记住音量"));
            return;
        }

        if (!_rememberHeadroom.Checked)
        {
            _rememberInfo.ForeColor = UiTheme.TextMuted;
            _rememberInfo.Text = S.T("Only running apps count", "Jen běžící aplikace", "当前仅按运行中的应用计算余量");
            _releaseHeadroomBtn.Enabled = false;
            return;
        }

        if (_releasedClosedHeadroom)
        {
            _rememberInfo.ForeColor = UiTheme.AccentBlue;
            _rememberInfo.Text = S.T("Closed-app headroom released", "Rezerva zavřených uvolněna", "已释放关闭应用水位（记忆音量仍保留）");
            _releaseHeadroomBtn.Enabled = false;
            return;
        }

        int pct = (int)Math.Round(_engine.RememberedMaxGain * 100);
        if (pct > 100)
        {
            string src = _rememberedSourceName == "@system"
                ? S.T("System sounds", "Systémové zvuky", "系统声音")
                : _rememberedSourceName;
            _rememberInfo.ForeColor = UiTheme.AccentTeal;
            _rememberInfo.Text = string.IsNullOrEmpty(src)
                ? S.T($"Peak: {pct} %", $"Max.: {pct} %", $"已记忆最高：{pct}%")
                : S.T($"Peak: {pct} % ({src})", $"Max.: {pct} % ({src})", $"已记忆最高：{pct}%（{src}）");
            _releaseHeadroomBtn.Enabled = true;
        }
        else
        {
            _rememberInfo.ForeColor = UiTheme.TextMuted;
            _rememberInfo.Text = S.T("No remembered boost >100 %", "Žádné zapamatované >100 %", "暂无 >100% 历史高水位");
            _releaseHeadroomBtn.Enabled = false;
        }
    }

    private void UpdateStatus()
    {
        UpdateRememberInfo();

        if (_preamp.IsSelfTesting)
        {
            _modeBadge.Text = S.T("APO Self-test (-12 dB)", "Test APO (-12 dB)", "正在验证 APO (-12 dB)");
            _modeBadge.PillBackColor = UiTheme.WarnAmberSoft;
            _modeBadge.PillForeColor = UiTheme.WarnAmber;
            _status.Text = S.T("Testing Equalizer APO response for 2.5 s…", "Testování odezvy Equalizer APO na 2,5 s…", "正在向 Equalizer APO 发送 -12 dB 安全自测脉冲…");
            _hint.Text = S.T("If playing audio clearly drops and returns, APO is genuinely working on your headset.",
                             "Pokud hrající zvuk znatelně klesne a vrátí se, APO na sluchátkách opravdu funguje.",
                             "若正在播放的声音明显变轻并在 2.5 秒后恢复，即证明当前耳机 APO 真实生效。");
            return;
        }

        if (!_preamp.IsAvailable)
        {
            if (_engine.NoApoRatioMode)
            {
                int ratioPct = (int)Math.Round(_engine.RatioHeadroom * 100);
                double ratioDb = PreampBackend.GainToDb(_engine.RatioHeadroom);
                _modeBadge.Text = S.T("No APO · Ratio mode", "Bez APO · Poměrový režim", "未装 APO · 比例模式");
                _modeBadge.PillBackColor = UiTheme.WarnAmberSoft;
                _modeBadge.PillForeColor = UiTheme.WarnAmber;
                _status.Text = S.T($"Ratio headroom {ratioPct}% (+{ratioDb:0.0} dB)", $"Poměrová rezerva {ratioPct}% (+{ratioDb:0.0} dB)", $"比例余量 {ratioPct}% (+{ratioDb:0.0} dB)");
                _hint.Text = S.T("Boosting lowers other non-ignored apps — raise master/headset volume to compensate.",
                                 "Zesílení ztlumí ostatní neignorované aplikace — rozdíl dožeň hlavní hlasitostí.",
                                 "比例模式通过压低未忽略的其他应用实现相对放大，建议安装 Equalizer APO 获得真正零延迟放大。");
            }
            else
            {
                _modeBadge.Text = S.T("No APO · Native 0–100%", "Bez APO · Nativní 0–100 %", "未装 APO · 原生 0–100%");
                _modeBadge.PillBackColor = UiTheme.SurfaceSubtle;
                _modeBadge.PillForeColor = UiTheme.TextSecondary;
                _status.Text = S.T("Independent per-app mixer (0–100 %) · Never lowers other apps",
                                   "Nezávislý směšovač aplikací (0–100 %) · Neovlivňuje ostatní",
                                   "原生独立混音（0%–100%）· 互不压低任何其他应用");
                _hint.Text = S.T("Install Equalizer APO to boost apps above 100 %, or enable Ratio mode in settings.",
                                 "Pro zesílení nad 100 % nainstaluj Equalizer APO, nebo zapni poměrový režim.",
                                 "如需突破 100% 放大单个应用，请安装 Equalizer APO，或在下方开启“无 APO 时用比例模式”。");
            }
            return;
        }

        // 已安装 Equalizer APO，按当前默认播放设备的真实挂载状态展示
        var devState = _engine.DefaultDeviceApoState;
        if (_engine.IsolateByDevice && devState == EndpointApoState.NotHookedToDevice)
        {
            _modeBadge.Text = S.T("APO not ticked on device", "APO nezaškrtnuto na výstupu", "当前设备未勾选 APO");
            _modeBadge.PillBackColor = UiTheme.WarnAmberSoft;
            _modeBadge.PillForeColor = UiTheme.WarnAmber;
            _status.Text = S.T($"Default output ({_engine.DefaultDeviceName}) has no APO hooked",
                               $"Výchozí výstup ({_engine.DefaultDeviceName}) nemá zapojené APO",
                               $"当前设备（{_engine.DefaultDeviceName}）尚未在 Equalizer APO 中勾选");
            _hint.Text = S.T("Open Equalizer APO tab → 'Audio devices…' to tick this device; currently safe 0–100 % without lowering others.",
                             "V záložce Equalizer APO klikni na 'Zvuková zařízení…' a zaškrtni výstup; zatím běží bezpečně 0–100 %.",
                             "请切到「Equalizer APO」页签点“选择音频设备…”勾选此耳机；当前自动保护为 0–100% 避免误压低其他应用。");
            return;
        }

        if (_engine.IsolateByDevice && devState == EndpointApoState.EnhancementsDisabled)
        {
            _modeBadge.Text = S.T("Audio Enhancements OFF", "Vylepšení zvuku vypnuto", "系统音频增强已关闭");
            _modeBadge.PillBackColor = UiTheme.DangerRedSoft;
            _modeBadge.PillForeColor = UiTheme.DangerRed;
            _status.Text = S.T($"Windows Audio Enhancements disabled on {_engine.DefaultDeviceName}",
                               $"Vylepšení zvuku Windows je na {_engine.DefaultDeviceName} vypnuto",
                               $"设备（{_engine.DefaultDeviceName}）的 Windows“音频增强”被关闭，APO 无法生效");
            _hint.Text = S.T("Enable Audio Enhancements in Windows Sound settings for this device so Equalizer APO takes effect.",
                             "Zapni Vylepšení zvuku v nastavení zvuku Windows pro toto zařízení.",
                             "请在 Windows 系统声音设置 → 该输出设备属性中重新开启「音频增强」，然后点击“3秒测试 APO”验证。");
            return;
        }

        double totalDb = _preamp.TotalDb;
        int headroomPct = (int)Math.Round(_engine.Headroom * 100);
        bool isFixed = _engine.Mode == HeadroomMode.Fixed;

        _modeBadge.Text = isFixed
            ? S.T("APO Active · Fixed Mode", "APO aktivní · Pevná rezerva", "APO 已生效 · 固定余量")
            : S.T("APO Active · Dynamic", "APO aktivní · Dynamická", "APO 已生效 · 动态余量");
        _modeBadge.PillBackColor = UiTheme.AccentTealSoft;
        _modeBadge.PillForeColor = UiTheme.AccentTeal;

        _status.Text = S.T(
            $"Headroom {headroomPct}% (+{totalDb:0.0} dB)  •  User {_preamp.ExternalDb:0.0} dB + App {_preamp.OwnDb:0.0} dB",
            $"Rezerva {headroomPct}% (+{totalDb:0.0} dB)  •  Tvůj {_preamp.ExternalDb:0.0} dB + App {_preamp.OwnDb:0.0} dB",
            $"设备余量 {headroomPct}% (+{totalDb:0.0} dB)  •  用户 {_preamp.ExternalDb:0.0} dB + 本程序 {_preamp.OwnDb:0.0} dB");

        if (!string.IsNullOrEmpty(_preamp.LastWriteError))
        {
            _hint.ForeColor = UiTheme.DangerRed;
            _hint.Text = S.T($"APO config temporarily busy ({_preamp.LastWriteError}) — will auto-retry without stopping audio.",
                             $"Konfigurace APO dočasně obsazena ({_preamp.LastWriteError}) — automaticky se zopakuje.",
                             $"APO 配置文件短暂被占用，将自动重试写入，不影响混音器正常运行。");
        }
        else
        {
            _hint.ForeColor = UiTheme.TextMuted;
            _hint.Text = isFixed
                ? S.T($"Constant {headroomPct}% headroom · Adjusting any app never affects others · Zero latency",
                      $"Stálá rezerva {headroomPct} % · Změna jedné aplikace neovlivní ostatní · Nulová latence",
                      $"恒定余量 {headroomPct}% · 调节/关闭单应用零重载且互不压低 · 零延迟")
                : S.T($"Dynamic headroom · Expands only above {(int)_dynamicBaseBox.Value}% · Zero latency",
                      $"Dynamická rezerva · Roste jen nad {(int)_dynamicBaseBox.Value} % · Nulová latence",
                      $"动态余量 · 仅超过 {(int)_dynamicBaseBox.Value}% 时扩展 · 零延迟");
        }
    }

    private void ResetAll()
    {
        foreach (var row in _rows.Values)
        {
            if (row.Entry.Locked || row.Entry.Ignored) continue;
            row.SetGain(1.0, notify: false);
        }
        foreach (var app in _engine.Apps)
        {
            if (app.Locked || app.Ignored) continue;
            app.Gain = 1.0;
            app.Muted = false;
        }
        _store.ResetUnlockedGains();
        _releasedClosedHeadroom = false;
        SyncRememberedHeadroom();
        _engine.Apply();
        SyncRowsModeAndLimits(clampGain: false);
        _store.Save();
        UpdateStatus();
    }

    private void RemoveConfig()
    {
        var answer = MessageBox.Show(this,
            S.T("Remove the changes made to Equalizer APO?\n\n" +
                "The Include line will be deleted from config.txt and ZesilovacAplikaci.txt removed. " +
                "Your own preamp and EQ stay. The app will then close.",
                "Odebrat zásah do Equalizer APO?\n\n" +
                "Z config.txt se smaže řádek Include a smaže se soubor ZesilovacAplikaci.txt. " +
                "Tvůj vlastní preamp a EQ zůstanou. Aplikace se poté ukončí.",
                "确定移除对 Equalizer APO 所做的配置吗？\n\n" +
                "将从 config.txt 中删除对应的 Include 行并移除 ZesilovacAplikaci.txt 文件。" +
                "您原有的前置放大与 EQ 设置不受影响，随后本程序将退出。"),
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        _selfTestTimer.Stop();
        _engine.RevertToDefaults();
        _preamp.RemoveFromConfig();
        _exiting = true;
        Close();
    }

    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is WM_QUERYENDSESSION or WM_ENDSESSION)
        {
            PrepareForShutdown();
        }
        else if (m.Msg == NativeMethods.WM_SYSCOMMAND &&
                 (m.WParam.ToInt32() & 0xFFF0) == NativeMethods.SC_MINIMIZE &&
                 _background.Checked)
        {
            HideToTray(S.T("The amplifier keeps running.", "Zesilovač běží dál.", "应用音量放大器继续在后台运行。"));
            return;
        }
        base.WndProc(ref m);
    }

    private void PrepareForShutdown()
    {
        if (_systemShutdown) return;
        _systemShutdown = true;
        _exiting = true;

        _refreshTimer.Stop();
        _meterTimer.Stop();
        _uiTimer.Stop();
        _gcTimer.Stop();
        _selfTestTimer.Stop();
        _hotkeyManager.Unregister();

        _engine.ShutdownFast();
        _store.Save();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
            PrepareForShutdown();

        if (!_exiting && _background.Checked && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray(S.T("The amplifier stayed running.", "Zesilovač zůstal spuštěný.", "应用音量放大器已最小化至系统托盘。"));
            _store.Save();
            return;
        }

        _refreshTimer.Stop();
        _meterTimer.Stop();
        _uiTimer.Stop();
        _gcTimer.Stop();
        _selfTestTimer.Stop();
        _hotkeyManager.Dispose();
        _store.Save();
        _tray.Visible = false;
        _tray.Icon = null;
        _tray.Dispose();
        _trayIcon?.Dispose();
        _brandIcon.Image = null;
        _brandBitmap?.Dispose();
        _windowIcon?.Dispose();
        _tips.Dispose();
        _engine.Dispose();
        base.OnFormClosing(e);
    }

    public void RestoreEverything() => _engine.HandOff();

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);

        if (WindowState == FormWindowState.Minimized && _background.Checked)
        {
            HideToTray(S.T("The amplifier keeps running.", "Zesilovač běží dál.", "应用音量放大器继续在后台运行。"));
            return;
        }

        UpdateResponsiveLayout();
    }
}

/// <summary>持久化保存各应用增益、单应用策略（锁定/忽略/不推高）、守护强度与软件配置（向后兼容旧版配置）。</summary>
internal sealed class GainStore
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZesilovacAplikaci", "hlasitosti.json");

    // 保留键前缀均为 @@，不会与文件路径冲突
    private const string ModeKey = "@@mode";
    private const string FixedGainKey = "@@fixed_gain";
    private const string DynamicBaseKey = "@@dyn_base";
    private const string HighGainOkKey = "@@high_ok";
    private const string NoApoRatioKey = "@@noapo_ratio";
    private const string DevIsolateKey = "@@dev_isolate";

    private const string LimitKey = "@@limit";
    private const string ProtectKey = "@@ochrana";
    private const string WatchdogKey = "@@hlidac";
    private const string BackgroundKey = "@@pozadi";
    private const string TrayHintKey = "@@trayhint";
    private const string CeilingKey = "@@strop";
    private const string FloorKey = "@@podlaha";
    private const string PeakSliderKey = "@@metrslider";
    private const string SmoothKey = "@@plynulost";
    private const string ReserveKey = "@@rezerva";
    private const string AttackKey = "@@najezd";
    private const string ReleaseKey = "@@navrat";
    private const string LanguageKey = "@@jazyk";
    private const string RememberHeadroomKey = "@@pamet_rezervy";
    private const string HotkeyKey = "@@hotkey";

    private const string StrengthPrefix = "@sila|";
    private const string LockPrefix = "@lock|";
    private const string IgnorePrefix = "@ignore|";
    private const string NoPushPrefix = "@nopush|";

    private Dictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);
    private bool _dirty;

    /// <summary>全局余量模式：默认固定余量（互不压低、零重载）。</summary>
    public HeadroomMode Mode
    {
        get => _values.TryGetValue(ModeKey, out double v) && (int)v == 1
            ? HeadroomMode.Dynamic
            : HeadroomMode.Fixed;
        set { _values[ModeKey] = value == HeadroomMode.Dynamic ? 1 : 0; _dirty = true; }
    }

    /// <summary>固定余量上限百分比（100–400%，默认 200% = +6.0 dB）。</summary>
    public int FixedHeadroomPercent
    {
        get => _values.TryGetValue(FixedGainKey, out double v)
            ? (int)Math.Clamp(v, 100, MixerEngine.MaxGainPercent)
            : 200;
        set { _values[FixedGainKey] = Math.Clamp(value, 100, MixerEngine.MaxGainPercent); _dirty = true; }
    }

    /// <summary>动态余量基础百分比（100–400%，默认 150%；兼容从旧版 @@rezerva dB 迁移）。</summary>
    public int DynamicBasePercent
    {
        get
        {
            if (_values.TryGetValue(DynamicBaseKey, out double v))
                return (int)Math.Clamp(v, 100, MixerEngine.MaxGainPercent);
            if (_values.TryGetValue(ReserveKey, out double oldDb))
            {
                int pct = (int)Math.Round(PreampBackend.DbToGain(Math.Clamp(oldDb, 0, 12)) * 100.0);
                return Math.Clamp(pct, 100, MixerEngine.MaxGainPercent);
            }
            return 150;
        }
        set { _values[DynamicBaseKey] = Math.Clamp(value, 100, MixerEngine.MaxGainPercent); _dirty = true; }
    }

    /// <summary>动态模式下的最大增益上限百分比（默认 200%）。</summary>
    public int Limit
    {
        get => _values.TryGetValue(LimitKey, out double v)
            ? (int)Math.Clamp(v, 100, MixerEngine.MaxGainPercent)
            : 200;
        set { _values[LimitKey] = Math.Clamp(value, 100, MixerEngine.MaxGainPercent); _dirty = true; }
    }

    /// <summary>用户是否已确认允许设置超过 200% 的高倍率放大。</summary>
    public bool HighGainConfirmed
    {
        get
        {
            if (_values.TryGetValue(HighGainOkKey, out double v)) return v != 0;
            // 兼容旧版：如果用户此前已关闭保护或把上限设超过 200%，视作已确认
            if (_values.TryGetValue(ProtectKey, out double p) && p == 0) return true;
            if (_values.TryGetValue(LimitKey, out double lim) && lim > 200) return true;
            return false;
        }
        set { _values[HighGainOkKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>未挂载 APO 设备是否启用比例放大模式（默认 false = 原生 0–100% 互不压低）。</summary>
    public bool NoApoRatioMode
    {
        get => _values.TryGetValue(NoApoRatioKey, out double v) && v != 0;
        set { _values[NoApoRatioKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>是否按输出设备独立隔离 APO 作用域（默认 true）。</summary>
    public bool IsolateByDevice
    {
        get => !_values.TryGetValue(DevIsolateKey, out double v) || v != 0;
        set { _values[DevIsolateKey] = value ? 1 : 0; _dirty = true; }
    }

    public Lang Language
    {
        get
        {
            if (!_values.TryGetValue(LanguageKey, out double v)) return Lang.Chinese;
            return (int)v switch
            {
                0 => Lang.English,
                1 => Lang.Czech,
                _ => Lang.Chinese,
            };
        }
        set
        {
            _values[LanguageKey] = value switch
            {
                Lang.English => 0,
                Lang.Czech => 1,
                _ => 2,
            };
            _dirty = true;
        }
    }

    public HotkeySpec ToggleHotkey
    {
        get => _values.TryGetValue(HotkeyKey, out double v) ? HotkeySpec.Decode(v) : HotkeySpec.Default;
        set { _values[HotkeyKey] = value.Encode(); _dirty = true; }
    }

    public bool RememberHeadroom
    {
        get => !_values.TryGetValue(RememberHeadroomKey, out double v) || v != 0;
        set { _values[RememberHeadroomKey] = value ? 1 : 0; _dirty = true; }
    }

    public bool WatchdogOn
    {
        get => !_values.TryGetValue(WatchdogKey, out double v) || v != 0;
        set { _values[WatchdogKey] = value ? 1 : 0; _dirty = true; }
    }

    public bool BackgroundOn
    {
        get => !_values.TryGetValue(BackgroundKey, out double v) || v != 0;
        set { _values[BackgroundKey] = value ? 1 : 0; _dirty = true; }
    }

    public int WatchdogCeiling
    {
        get => _values.TryGetValue(CeilingKey, out double v) ? (int)Math.Clamp(v, 10, 120) : 100;
        set { _values[CeilingKey] = Math.Clamp(value, 10, 120); _dirty = true; }
    }

    public int WatchdogFloor
    {
        get => _values.TryGetValue(FloorKey, out double v) ? (int)Math.Clamp(v, 10, 100) : 100;
        set { _values[FloorKey] = Math.Clamp(value, 10, 100); _dirty = true; }
    }

    public int WatchdogAttackMs
    {
        get => _values.TryGetValue(AttackKey, out double v) ? (int)Math.Clamp(v, 1, 500) : 100;
        set { _values[AttackKey] = Math.Clamp(value, 1, 500); _dirty = true; }
    }

    public int WatchdogReleaseMs
    {
        get => _values.TryGetValue(ReleaseKey, out double v) ? (int)Math.Clamp(v, 100, 3000) : 1000;
        set { _values[ReleaseKey] = Math.Clamp(value, 100, 3000); _dirty = true; }
    }

    public int WatchdogSmoothness
    {
        get => _values.TryGetValue(SmoothKey, out double v) ? (int)Math.Clamp(v, 0, 100) : 100;
        set { _values[SmoothKey] = Math.Clamp(value, 0, 100); _dirty = true; }
    }

    public bool PeakOnSlider
    {
        get => !_values.TryGetValue(PeakSliderKey, out double v) || v != 0;
        set { _values[PeakSliderKey] = value ? 1 : 0; _dirty = true; }
    }

    public bool TrayHintShown
    {
        get => _values.TryGetValue(TrayHintKey, out double v) && v != 0;
        set { _values[TrayHintKey] = value ? 1 : 0; _dirty = true; }
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(_path));
            if (loaded != null) _values = new Dictionary<string, double>(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
    }

    public bool TryGet(string key, out double gain)
    {
        gain = 1.0;
        if (IsMetaKey(key)) return false;
        return _values.TryGetValue(key, out gain);
    }

    public bool TryGetStrength(string key, out double strength)
    {
        strength = 1.0;
        if (IsMetaKey(key)) return false;
        if (!_values.TryGetValue(StrengthPrefix + key, out strength)) return false;
        strength = Math.Clamp(strength, 0.0, 1.0);
        return true;
    }

    public void SetStrength(string key, double strength)
    {
        _values[StrengthPrefix + key] = Math.Clamp(strength, 0.0, 1.0);
        _dirty = true;
    }

    public bool GetLocked(string key) =>
        !IsMetaKey(key) && _values.TryGetValue(LockPrefix + key, out double v) && v != 0;

    public void SetLocked(string key, bool locked)
    {
        if (locked) _values[LockPrefix + key] = 1;
        else _values.Remove(LockPrefix + key);
        _dirty = true;
    }

    public bool GetIgnored(string key) =>
        !IsMetaKey(key) && _values.TryGetValue(IgnorePrefix + key, out double v) && v != 0;

    public void SetIgnored(string key, bool ignored)
    {
        if (ignored) _values[IgnorePrefix + key] = 1;
        else _values.Remove(IgnorePrefix + key);
        _dirty = true;
    }

    public bool GetNoPush(string key) =>
        !IsMetaKey(key) && _values.TryGetValue(NoPushPrefix + key, out double v) && v != 0;

    public void SetNoPush(string key, bool noPush)
    {
        if (noPush) _values[NoPushPrefix + key] = 1;
        else _values.Remove(NoPushPrefix + key);
        _dirty = true;
    }

    public void Save()
    {
        if (!_dirty) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_values,
                new JsonSerializerOptions { WriteIndented = true }));

            if (File.Exists(_path)) File.Replace(temp, _path, null);
            else File.Move(temp, _path);

            _dirty = false;
        }
        catch { }
    }

    public void Set(string key, double gain)
    {
        _values[key] = gain;
        _dirty = true;
    }

    /// <summary>
    /// 计算动态模式下所有已保存且参与余量计算的应用（排除已忽略与勾选“不推高”的应用）中的最高增益。
    /// </summary>
    public (double MaxGain, string SourceName) GetMaxSavedGain(double maxAllowedGain)
    {
        double best = 1.0;
        string bestKey = null;
        double cap = Math.Clamp(maxAllowedGain, 1.0, MixerEngine.MaxGainPercent / 100.0);

        foreach (var kv in _values)
        {
            if (IsMetaKey(kv.Key)) continue;
            if (GetIgnored(kv.Key) || GetNoPush(kv.Key)) continue;
            double g = Math.Clamp(kv.Value, 0.0, cap);
            if (g > best)
            {
                best = g;
                bestKey = kv.Key;
            }
        }

        if (bestKey == null) return (1.0, null);
        if (bestKey.Equals("@system", StringComparison.OrdinalIgnoreCase)) return (best, "@system");

        try
        {
            string name = Path.GetFileNameWithoutExtension(bestKey);
            if (!string.IsNullOrWhiteSpace(name)) return (best, name);
        }
        catch { }

        return (best, bestKey);
    }

    /// <summary>将所有未锁定且未忽略的应用增益重置为 100%，保留已锁定/已忽略应用的配置。</summary>
    public void ResetUnlockedGains()
    {
        bool changed = false;
        foreach (var key in _values.Keys.ToList())
        {
            if (IsMetaKey(key)) continue;
            if (GetLocked(key) || GetIgnored(key)) continue;
            if (Math.Abs(_values[key] - 1.0) > 1e-6)
            {
                _values[key] = 1.0;
                changed = true;
            }
        }
        if (changed) _dirty = true;
    }

    private static bool IsMetaKey(string key) =>
        string.IsNullOrEmpty(key) ||
        key.StartsWith("@@", StringComparison.Ordinal) ||
        key.StartsWith(StrengthPrefix, StringComparison.Ordinal) ||
        key.StartsWith(LockPrefix, StringComparison.Ordinal) ||
        key.StartsWith(IgnorePrefix, StringComparison.Ordinal) ||
        key.StartsWith(NoPushPrefix, StringComparison.Ordinal) ||
        key.StartsWith("@pid:", StringComparison.OrdinalIgnoreCase);
}
