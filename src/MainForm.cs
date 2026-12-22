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

    private readonly ToggleSwitch _protect = new();
    private readonly ToggleSwitch _rememberHeadroom = new();
    private readonly ToggleSwitch _watchdog = new();
    private readonly ToggleSwitch _autostart = new();
    private readonly ToggleSwitch _background = new();
    private readonly ToggleSwitch _peakOnSlider = new();
    private readonly NumericUpDown _limitBox = new();
    private readonly NumericUpDown _reserveBox = new();
    private readonly ComboBox _language = new();
    private readonly HotkeyRecorderBox _hotkeyBox = new();
    private readonly BadgeLabel _hotkeyStatusBadge = new();
    private readonly BadgeLabel _hotkeyPill = new();
    private readonly BadgeLabel _apoInstallBadge = new();
    private readonly BadgeLabel _apoHookBadge = new();
    private readonly BadgeLabel _apoInstantBadge = new();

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

    // 所有承载文本的控件集中维护，切换语言时实时刷新
    private Label _percentSign, _reserveLabel, _reserveUnit, _rememberInfo, _languageLabel;
    private Label _hotkeyLabel, _hotkeyTip, _versionLabel;
    private Label _colApp, _colGain, _colMute, _colGuard;
    private ModernButton _tweakButton, _hotkeyClear;
    private ModernButton _setupButton, _devicesButton, _guideButton, _downloadButton;
    private ModernButton _resetButton, _removeButton;
    private ToolStripMenuItem _trayShow, _trayReset, _trayExit;

    public MainForm()
    {
        // 构建界面前先恢复用户语言配置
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
        ClientSize = new Size(840, 700);
        MinimumSize = new Size(840, 580);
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
        _refreshTimer.Tick += (_, _) => RefreshList();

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

        _brandTitle.SetBounds(68, 14, 220, 26);
        _brandTitle.BackColor = UiTheme.HeaderBg;
        _brandTitle.ForeColor = UiTheme.TextPrimary;
        _brandTitle.Font = UiTheme.CreateFont(11.25f, FontStyle.Bold);

        _modeBadge.SetBounds(68, 43, 212, 24);

        _status.SetBounds(290, 16, 534, 24);
        _status.BackColor = UiTheme.HeaderBg;
        _status.ForeColor = UiTheme.TextPrimary;
        _status.Font = UiTheme.CreateFont(9.25f, FontStyle.Bold);
        _status.TextAlign = ContentAlignment.MiddleRight;
        _status.AutoEllipsis = true;

        _hint.SetBounds(290, 44, 534, 22);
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
        _colApp = Column(pad + AppRow.NameX, 210, ContentAlignment.MiddleLeft);
        _colGain = Column(pad + AppRow.SliderX, AppRow.SliderWidth, ContentAlignment.MiddleCenter);
        _colMute = Column(pad + AppRow.PercentX, 112, ContentAlignment.MiddleRight);
        _colGuard = Column(pad + AppRow.WatchdogX - 10, 86, ContentAlignment.MiddleCenter);

        _columns.Controls.AddRange(new Control[] { _colApp, _colGain, _colMute, _colGuard });
    }

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.AutoScroll = true;
        _list.FlowDirection = FlowDirection.TopDown;
        _list.WrapContents = false;
        _list.BackColor = UiTheme.CanvasBg;
        _list.Padding = new Padding(16, 4, 16, 8);

        _emptyState.Bounds = new Rectangle(16, 40, 712, 84);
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
        _footer.Height = 204;
        _footer.BackColor = UiTheme.CanvasBg;
        _footer.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Divider, 1f);
            e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };

        // 顶部一行：分段选项卡 + 当前全局快捷键胶囊
        _tabs.SetBounds(16, 8, 456, 32);
        _tabs.SelectedIndexChanged += (_, _) => SwitchSettingsTab(_tabs.SelectedIndex);

        _hotkeyPill.SetBounds(484, 12, 340, 24);
        _hotkeyPill.Cursor = Cursors.Hand;
        _hotkeyPill.ShowDot = false;
        _hotkeyPill.Click += (_, _) =>
        {
            _tabs.SelectedIndex = 1;
            _hotkeyBox.Focus();
        };

        // 中部圆角卡片：按选项卡承载三组整洁设置
        _settingsCard.SetBounds(16, 46, 808, 114);
        _settingsCard.Radius = 11;
        _settingsCard.FillColor = UiTheme.CardBg;
        _settingsCard.BorderColor = UiTheme.Border;

        BuildAudioTab();
        BuildSystemTab();
        BuildApoTab();

        _settingsCard.Controls.AddRange(new Control[] { _tabAudio, _tabSystem, _tabApo });
        SwitchSettingsTab(0);

        // 底部操作栏：版本号 + 两个全局操作按钮
        _actionBar.SetBounds(16, 168, 808, 36);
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
            Size = new Size(182, 32),
        };
        _resetButton.Click += (_, _) => ResetAll();

        _removeButton = new ModernButton
        {
            Variant = ButtonVariant.Danger,
            Size = new Size(224, 32),
        };
        _removeButton.Click += (_, _) => RemoveConfig();

        _actionBar.Controls.AddRange(new Control[] { _versionLabel, _resetButton, _removeButton });

        _footer.Height = 212;
        _footer.Controls.AddRange(new Control[] { _tabs, _hotkeyPill, _settingsCard, _actionBar });
    }

    private void BuildAudioTab()
    {
        _tabAudio.Dock = DockStyle.Fill;
        _tabAudio.BackColor = UiTheme.CardBg;

        // 第 1 行：音量上限保护 + 基础余量
        _protect.SetBounds(16, 12, 186, 24);
        _protect.Checked = true;
        _protect.CheckedChanged += (_, _) => OnProtectionToggled();

        _limitBox.SetBounds(208, 11, 68, 26);
        _limitBox.Minimum = 100;
        _limitBox.Maximum = MixerEngine.MaxGainPercent;
        _limitBox.Increment = 10;
        _limitBox.TextAlign = HorizontalAlignment.Right;
        _limitBox.BorderStyle = BorderStyle.FixedSingle;
        _limitBox.ValueChanged += (_, _) => ApplyLimitToRows();

        _percentSign = new Label
        {
            Text = "%",
            Bounds = new Rectangle(280, 14, 24, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
        };

        _reserveLabel = new Label
        {
            Bounds = new Rectangle(420, 14, 112, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            TextAlign = ContentAlignment.MiddleRight,
        };
        _reserveBox.SetBounds(538, 11, 70, 26);
        _reserveBox.Minimum = 0;
        _reserveBox.Maximum = 12;
        _reserveBox.DecimalPlaces = 1;
        _reserveBox.Increment = 0.5m;
        _reserveBox.TextAlign = HorizontalAlignment.Right;
        _reserveBox.BorderStyle = BorderStyle.FixedSingle;
        _reserveBox.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _store.BaseHeadroomDb = (double)_reserveBox.Value;
            _engine.BaseHeadroomDb = _store.BaseHeadroomDb;
            _engine.Apply();
            UpdateStatus();
        };
        _reserveUnit = new Label
        {
            Text = "dB",
            Bounds = new Rectangle(612, 14, 38, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
        };

        // 第 2 行：关闭应用后保持余量（方案 A）+ 记忆来源
        _rememberHeadroom.SetBounds(16, 45, 324, 24);
        _rememberHeadroom.Checked = true;
        _rememberHeadroom.CheckedChanged += (_, _) =>
        {
            if (!_loading)
            {
                _store.RememberHeadroom = _rememberHeadroom.Checked;
                _store.Save();
            }
            SyncRememberedHeadroom();
            _engine.Apply();
            UpdateStatus();
        };

        _rememberInfo = new Label
        {
            Bounds = new Rectangle(350, 47, 442, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.AccentTeal,
            Font = UiTheme.CreateFont(8.25f),
            AutoEllipsis = true,
        };

        // 第 3 行：响度守护 + 详细调节 + 滑块电平表
        _watchdog.SetBounds(16, 78, 226, 24);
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
            Bounds = new Rectangle(248, 75, 118, 28),
        };
        _tweakButton.Click += (_, _) => OpenWatchdogSettings();

        _peakOnSlider.SetBounds(420, 78, 300, 24);
        _peakOnSlider.Checked = true;
        _peakOnSlider.CheckedChanged += (_, _) =>
        {
            if (!_loading) _store.PeakOnSlider = _peakOnSlider.Checked;
            foreach (var row in _rows.Values) row.SetShowPeakOnSlider(_peakOnSlider.Checked);
        };

        _tabAudio.Controls.AddRange(new Control[]
        {
            _protect, _limitBox, _percentSign, _reserveLabel, _reserveBox, _reserveUnit,
            _rememberHeadroom, _rememberInfo,
            _watchdog, _tweakButton, _peakOnSlider,
        });
    }

    private void BuildSystemTab()
    {
        _tabSystem.Dock = DockStyle.Fill;
        _tabSystem.BackColor = UiTheme.CardBg;

        // 第 1 行：全局唤起快捷键录制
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

        _hotkeyStatusBadge.SetBounds(478, 15, 314, 24);

        // 第 2 行：快捷键简短操作提示
        _hotkeyTip = new Label
        {
            Bounds = new Rectangle(170, 47, 622, 20),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.CreateFont(8f),
            AutoEllipsis = true,
        };

        // 第 3 行：开机自启 + 关闭最小化到托盘 + 语言切换
        _autostart.SetBounds(16, 77, 184, 24);
        _autostart.CheckedChanged += (_, _) => OnAutostartToggled();

        _background.SetBounds(212, 77, 276, 24);
        _background.CheckedChanged += (_, _) =>
        {
            if (!_loading) _store.BackgroundOn = _background.Checked;
        };

        _languageLabel = new Label
        {
            Bounds = new Rectangle(514, 79, 76, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            TextAlign = ContentAlignment.MiddleRight,
        };
        _language.SetBounds(596, 76, 196, 26);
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

        _apoInstallBadge.SetBounds(16, 17, 250, 26);
        _apoHookBadge.SetBounds(276, 17, 252, 26);
        _apoInstantBadge.SetBounds(538, 17, 254, 26);

        _setupButton = new ModernButton
        {
            Variant = ButtonVariant.Primary,
            Bounds = new Rectangle(16, 58, 186, 34),
        };
        _setupButton.Click += (_, _) => SetUpEqualizerApo();

        _devicesButton = new ModernButton
        {
            Variant = ButtonVariant.Success,
            Bounds = new Rectangle(212, 58, 186, 34),
        };
        _devicesButton.Click += (_, _) =>
        {
            if (!_preamp.LaunchDeviceSelector(out string problem))
                Warn(problem);
        };

        _guideButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(408, 58, 186, 34),
        };
        _guideButton.Click += (_, _) =>
        {
            using var guide = new GuideForm(_preamp);
            guide.ShowDialog(this);
            UpdateApoBadges();
        };

        _downloadButton = new ModernButton
        {
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(604, 58, 188, 34),
        };
        _downloadButton.Click += (_, _) => OpenUrl(PreampBackend.DownloadUrl);

        _tabApo.Controls.AddRange(new Control[]
        {
            _apoInstallBadge, _apoHookBadge, _apoInstantBadge,
            _setupButton, _devicesButton, _guideButton, _downloadButton,
        });
    }

    private void SwitchSettingsTab(int index)
    {
        _tabAudio.Visible = index == 0;
        _tabSystem.Visible = index == 1;
        _tabApo.Visible = index == 2;
        if (index == 2) UpdateApoBadges();
    }

    private void UpdateResponsiveLayout()
    {
        if (_removeButton == null || _resetButton == null) return;

        int w = ClientSize.Width;
        int innerW = Math.Max(780, w - 32);

        _status.SetBounds(290, 16, Math.Max(220, w - 306), 24);
        _hint.SetBounds(290, 44, Math.Max(220, w - 306), 22);

        _hotkeyPill.SetBounds(Math.Max(484, w - 356), 12, 340, 24);
        _settingsCard.SetBounds(16, 46, innerW, 114);
        _actionBar.SetBounds(16, 168, innerW, 36);

        _removeButton.Location = new Point(innerW - _removeButton.Width, 2);
        _resetButton.Location = new Point(_removeButton.Left - _resetButton.Width - 10, 2);

        int rowWidth = Math.Max(768, _list.ClientSize.Width - 36);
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

        _protect.Text = S.T("Volume protection", "Ochrana hlasitosti", "音量上限保护");
        _reserveLabel.Text = S.T("Base headroom", "Základní rezerva", "基础余量");
        _rememberHeadroom.Text = S.T("Keep headroom when apps close", "Držet rezervu i po zavření aplikace", "关闭应用后保持余量（记住音量）");
        _watchdog.Text = S.T("Loud sound watchdog", "Hlídač hlasitých zvuků", "响度守护（防爆音）");
        _tweakButton.Text = S.T("Tweaks…", "Tweaky…", "详细调节…");
        _peakOnSlider.Text = S.T("Level meter on the slider", "Ukazatel hlasitosti na slideru", "在滑块上显示电平表");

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
        _guideButton.Text = S.T("Setup guide", "Návod k nastavení", "使用向导");
        _downloadButton.Text = S.T("Download APO", "Stáhnout APO", "下载 Equalizer APO");
        _resetButton.Text = S.T("All to 100 %", "Vše na 100 %", "全部重置为 100%");
        _removeButton.Text = S.T("Remove from Equalizer APO", "Odebrat z Equalizer APO", "从 Equalizer APO 移除");

        _colApp.Text = S.T("APPLICATION", "APLIKACE", "应用程序");
        _colGain.Text = S.T("GAIN SLIDER", "ZESÍLENÍ", "增益滑块");
        _colMute.Text = S.T("VOL · MUTE", "HLAS. · ZTL.", "音量 · 静音");
        _colGuard.Text = S.T("WATCHDOG", "HLÍDAČ", "响度守护");

        _emptyState.Text = S.T(
            "No active audio applications detected yet.\nPlay audio in any app, browser, or game and it will appear here automatically.",
            "Zatím nebyla nalezena žádná aplikace se zvukem.\nSpusť zvuk v libovolném programu nebo hře a objeví se tady automaticky.",
            "当前没有检测到正在输出音频的应用程序。\n播放音乐、视频或启动游戏后，应用卡片将自动显示在此处。");

        _versionLabel.Text = S.T("App Amplifier v1.1.2-zh", "Zesilovač aplikací v1.1.2-zh", "应用音量放大器 v1.1.2-zh");

        _tray.Text = Text;
        _trayShow.Text = S.T("Show", "Zobrazit", "显示主窗口");
        _trayReset.Text = _resetButton.Text;
        _trayExit.Text = S.T("Exit", "Ukončit", "退出");

        foreach (var row in _rows.Values) row.RefreshLanguage();
        ApplyTooltips();
        UpdateHotkeyUi();
        if (_tabApo.Visible) UpdateApoBadges();
        UpdateStatus();
    }

    /// <summary>为主窗口全部参数与控件设置三语悬浮提示，并在切换语言时即时更新。</summary>
    private void ApplyTooltips()
    {
        void Tip(string text, params Control[] controls)
        {
            foreach (var c in controls) _tips.SetToolTip(c, text);
        }

        Tip(S.T(
            "Total device headroom = your manual Equalizer APO preamp + the extra gain added by this app.",
            "Celková rezerva zařízení = tvůj ruční preamp v Equalizer APO + příspěvek této aplikace.",
            "当前设备总余量 = 您在 Equalizer APO 中手动设置的前置放大 + 本程序动态补充的前置放大。\n单应用最终音量 = 设备总余量 × 该应用的 Windows 会话音量。"),
            _status, _hint, _modeBadge);

        Tip(S.T(
            "Active and recently active audio applications, sorted with playing apps on top.",
            "Aktivní a nedávné aplikace se zvukem, hrající aplikace jsou nahoře.",
            "当前正在输出或近期活动过的应用程序列表，正在发声的应用优先排在上方。"),
            _colApp);

        Tip(S.T(
            "Per-app gain slider (0–400 %). Double-click or press Home to reset to 100 %; use mouse wheel or arrow keys for 5 % steps.",
            "Slider zesílení pro aplikaci (0–400 %). Dvojklik nebo Home vrátí 100 %; kolečko a šipky posouvají po 5 %.",
            "单应用增益滑块（0%–400%）。双击滑块或按 Home 键可快速复位为 100%，\n支持鼠标滚轮和左右方向键以 5% 步进微调。"),
            _colGain);

        Tip(S.T(
            "Target gain percentage and mute button. Teal bold = boosted above 100 %, amber = loudness watchdog is ducking.",
            "Cílové zesílení v procentech a tlačítko ztlumení. Zeleně tučně = nad 100 %, oranžově = hlídač právě ubírá.",
            "显示目标增益百分比与快捷静音按钮。\n翠绿加粗表示高于 100% 放大状态；琥珀色表示响度守护正在压限。"),
            _colMute);

        Tip(S.T(
            "Per-app loudness watchdog strength (0–100 %). 0 % ignores the app; 100 % applies full protection.",
            "Síla hlídače u konkrétní aplikace (0–100 %). 0 % aplikaci ignoruje; 100 % je plná ochrana.",
            "单个应用的响度守护强度（0%–100%）。\n0% 表示忽略此应用不压限；100% 表示完整压限保护；点击数字可快速切换挡位。"),
            _colGuard);

        Tip(S.T(
            "Limits how far every gain slider can go to prevent accidental blasts. Turn off to unlock up to 400 % (+12 dB).",
            "Omezuje horní doraz všech sliderů proti nechtěné ráně do uší. Vypnutím se odemkne až 400 % (+12 dB).",
            "音量上限保护（默认开启）：限制所有应用滑块可拖动的最大上限，防止误拉过高损伤听力或爆音。\n取消勾选后可解锁至最高 400% (+12 dB)。"),
            _protect);

        Tip(S.T(
            "Maximum allowed gain percentage while Volume protection is enabled (100–400 %, default 150 %).",
            "Maximální povolené zesílení při zapnuté ochraně hlasitosti (100–400 %, výchozí 150 %).",
            "音量上限保护开启时，滑块允许拖动到的最大增益百分比（范围 100%–400%，默认 150%，步进 10%）。\n调低上限时，超出上限的滑块会自动回落。"),
            _limitBox, _percentSign);

        Tip(S.T(
            "Headroom kept permanently while the app is running (0–12 dB, default 3.5 dB ≈ 150 %).\n" +
            "Boosts within this headroom work immediately without rewriting Equalizer APO config.",
            "Rezerva držená trvale za běhu aplikace (0–12 dB, výchozí 3,5 dB ≈ 150 %).\n" +
            "Zesílení v tomto rozsahu funguje okamžitě bez přepisování konfigurace Equalizer APO.",
            "程序运行时常驻预留的基础设备余量（范围 0–12 dB，默认 3.5 dB ≈ 150%）。\n" +
            "在此范围内的音量放大可直接通过系统混音器瞬时完成，无需反复改写 Equalizer APO 配置文件。"),
            _reserveLabel, _reserveBox, _reserveUnit);

        Tip(S.T(
            "Includes saved gains of closed apps when calculating device headroom (enabled by default).\n" +
            "If App A was set to 200 %, closing App A keeps headroom at 200 % so other apps stay at 50 % instead of jumping back to 100 %.\n" +
            "Click 'All to 100 %' to clear all remembered boosts.",
            "Při výpočtu rezervy započítává i uložená zesílení zavřených aplikací (výchozí zapnuto).\n" +
            "Pokud byla aplikace A na 200 %, po jejím zavření ostatní zůstanou na 50 % a neskočí zpět na 100 %.\n" +
            "Tlačítko 'Vše na 100 %' vymaže všechna zapamatovaná zesílení.",
            "计算设备余量时一并纳入已保存的历史最高增益（包含已关闭的应用，默认开启）。\n" +
            "例如：将应用 A 设为 200% 后，即使关闭应用 A，设备余量仍保持 200%，其他应用的系统音量稳定保持在 50% 而不会突然跳回 100%。\n" +
            "如需清除所有历史记忆，点击底部“全部重置为 100%”即可。"),
            _rememberHeadroom, _rememberInfo);

        Tip(S.T(
            "Automatically ducks sudden loud sounds (explosions, gunshots, screams) so boosted apps stay under the loudness ceiling.",
            "Automaticky stahuje náhlé hlasité zvuky (výstřely, rány), aby zesílené aplikace nepřelezly nastavený strop.",
            "响度守护（防爆音，默认开启）：实时监测音频峰值，遇到突发强音（枪声、爆炸、尖叫等）时\n" +
            "瞬时压低会话音量防止刺耳或削波，声音恢复平稳后再自动回升。"),
            _watchdog);

        Tip(S.T(
            "Configure watchdog ceiling, lowest volume floor, attack/release speed, and transition curve shape.",
            "Nastavení stropu hlídače, nejnižší hlasitosti, nájezdu, návratu a tvaru přechodu.",
            "打开响度守护详细参数窗口，自定义响度上限、最低音量下限、压限响应时间、恢复时间及过渡曲线平滑度。"),
            _tweakButton);

        Tip(S.T(
            "Draws the live perceived audio level right inside each gain slider track so you can see how close it gets to 100 % and the ceiling.",
            "Kreslí živou úroveň zvuku přímo v dráze slideru, takže vidíš, jak blízko je ke 100 % a ke stropu hlídače.",
            "勾选后在每个应用的增益滑块轨道内直接绘制实时听感电平条，\n方便直观对照 100% 原始刻度线与响度上限标记。"),
            _peakOnSlider);

        Tip(S.T(
            "Global system-wide shortcut to bring App Amplifier to the front from the tray (or hide it again when active).\n" +
            "Click the recorder box and press your desired combo; press Esc to cancel or Backspace to clear.",
            "Globální systémová zkratka pro okamžité otevření okna z oznamovací oblasti (nebo jeho skrytí).\n" +
            "Klikni do pole a stiskni kombinaci kláves; Esc zruší, Backspace vymaže.",
            "系统级全局快捷键：在任意窗口或托盘后台状态下按下即可快速唤出主界面并置顶；\n" +
            "主窗口已在最前台时再按一次则自动隐藏回托盘。点击输入框直接按键录制，Esc 取消，Backspace 清除。"),
            _hotkeyLabel, _hotkeyBox, _hotkeyStatusBadge, _hotkeyTip, _hotkeyPill);

        Tip(S.T("Disable and clear the global shortcut.", "Vypne a vymaže globální zkratku.", "清除并禁用全局唤起快捷键。"), _hotkeyClear);

        Tip(S.T(
            "Switch UI language immediately (Simplified Chinese, English, Czech). Saved automatically.",
            "Okamžité přepnutí jazyka rozhraní (čínština, angličtina, čeština). Ukládá se automaticky.",
            "切换软件界面语言（简体中文 / English / Čeština），选择后立即生效并自动保存。"),
            _languageLabel, _language);

        Tip(S.T(
            "Starts App Amplifier automatically in the background tray when you sign in to Windows (HKCU Run, no admin needed).",
            "Spustí aplikaci automaticky na pozadí v oznamovací oblasti po přihlášení do Windows (HKCU Run, bez práv správce).",
            "登录 Windows 时自动启动本程序并直接隐藏到右下角托盘（使用当前用户注册表 Run 项，无需管理员权限）。"),
            _autostart);

        Tip(S.T(
            "Closing or minimizing the window hides it to the system tray instead of exiting, keeping volumes boosted and watched.\n" +
            "Right-click the tray icon and choose Exit to quit completely.",
            "Zavření nebo minimalizace schová okno do oznamovací oblasti, zesílení i hlídač běží dál.\n" +
            "Úplné ukončení najdeš v nabídce ikony v oznamovací oblasti.",
            "勾选后，点击窗口关闭（×）或最小化按钮时将隐藏到右下角系统托盘并在后台持续生效；\n" +
            "如需彻底退出并还原会话音量，请右键托盘图标选择“退出”。"),
            _background);

        Tip(S.T(
            "Adds a single Include line to Equalizer APO config.txt (backing it up first and keeping your EQ) and enables editor Instant mode.",
            "Přidá řádek Include do config.txt (nejdřív udělá zálohu a tvůj EQ nechá být) a zapne okamžitý režim editoru.",
            "自动将本程序接入 Equalizer APO 的 config.txt（修改前自动备份且不覆盖您原有的 EQ/前置放大），\n" +
            "并自动开启 Equalizer APO 编辑器的即时生效模式（Instant mode）。"),
            _setupButton);

        Tip(S.T(
            "Launches Equalizer APO Device Selector as administrator so you can tick the playback devices to amplify.",
            "Spustí výběr zařízení Equalizer APO jako správce, kde zaškrtneš výstupy k zesílení.",
            "以管理员权限启动 Equalizer APO 设备选择器（DeviceSelector），用于勾选要启用放大的耳机或扬声器。"),
            _devicesButton);

        Tip(S.T(
            "Opens the step-by-step setup guide and checks Equalizer APO installation, config hook, and instant mode status.",
            "Otevře průvodce krok za krokem a zkontroluje instalaci Equalizer APO, zapojení konfigurace a okamžitý režim.",
            "打开分步设置向导，查看 Equalizer APO 安装、配置接入及即时生效模式的实时检查状态。"),
            _guideButton);

        Tip(S.T(
            "Opens the official Equalizer APO download page on SourceForge in your browser.",
            "Otevře v prohlížeči oficiální stránku ke stažení Equalizer APO na SourceForge.",
            "在默认浏览器中打开 Equalizer APO 的官方 SourceForge 下载页面。"),
            _downloadButton);

        Tip(S.T(
            "Resets every application's gain slider (including remembered gains of closed apps) back to 100 % and unmutes all apps.",
            "Vrátí zesílení všech aplikací (včetně zapamatovaných hodnot zavřených aplikací) zpět na 100 % a zruší ztlumení.",
            "一键将所有应用程序（含已关闭应用的历史记忆）的增益恢复为 100%，并取消全部静音状态。"),
            _resetButton);

        Tip(S.T(
            "Restores all app session volumes to 100 %, removes the Include line and ZesilovacAplikaci.txt from Equalizer APO, then exits.",
            "Vrátí hlasitosti na 100 %, odebere řádek Include i soubor ZesilovacAplikaci.txt z Equalizer APO a ukončí aplikaci.",
            "恢复所有应用会话音量为 100%，从 Equalizer APO 删除本程序添加的 Include 行与 ZesilovacAplikaci.txt，\n" +
            "保留您自己的 EQ 配置并退出程序。"),
            _removeButton);
    }

    // ------------------------------------------------------------------
    // 全局快捷键管理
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
        bool instant = PreampBackend.EditorInstantMode;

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

        _apoInstantBadge.Text = instant
            ? S.T("Instant mode: On", "Okamžitý režim: Zapnuto", "编辑器即时生效：已开启")
            : S.T("Instant mode: Off", "Okamžitý režim: Vypnuto", "编辑器即时生效：未开启");
        _apoInstantBadge.PillBackColor = instant ? UiTheme.AccentTealSoft : UiTheme.SurfaceSubtle;
        _apoInstantBadge.PillForeColor = instant ? UiTheme.AccentTeal : UiTheme.TextMuted;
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
            // --tray 静默启动时直接拦截首次可见，避免窗口闪现；同时确保句柄与后台服务立即就绪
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

        // 绝不切换 ShowInTaskbar，避免 WinForms 销毁并重建整棵 HWND 控件树导致闪烁和漫长重绘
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

        // Windows 隐藏窗口（SW_HIDE）本身即自动从任务栏隐藏，无需修改 ShowInTaskbar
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
        _limitBox.Value = _store.Limit;
        _protect.Checked = _store.ProtectionOn;
        _limitBox.Enabled = _protect.Checked;
        _rememberHeadroom.Checked = _store.RememberHeadroom;
        _watchdog.Checked = _store.WatchdogOn;
        _background.Checked = _store.BackgroundOn;
        _peakOnSlider.Checked = _store.PeakOnSlider;
        _reserveBox.Value = (decimal)_store.BaseHeadroomDb;
        _engine.BaseHeadroomDb = _store.BaseHeadroomDb;
        _autostart.Checked = Autostart.IsEnabled;
        _engine.WatchdogEnabled = _watchdog.Checked;
        _hotkeyBox.Hotkey = _store.ToggleHotkey;
        _hotkeyManager.Apply(_store.ToggleHotkey);
        SyncRememberedHeadroom();
        ApplyWatchdogSettings(applyToEngine: false);
        _loading = false;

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

        // 先让首帧 UI 立即呈现，再在消息循环首拍扫描音频会话并启动定时器，消除启动白屏等待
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

        // 将磁盘配置接入检查与开机自启路径校验放入后台线程，不阻塞界面启动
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
                    if (_tabApo.Visible) UpdateApoBadges();
                    if (apoAvailable && includeOk)
                    {
                        _engine.Apply();
                        UpdateStatus();
                    }
                    else if (!apoAvailable)
                    {
                        var answer = MessageBox.Show(this,
                            S.T("Equalizer APO was not found.\n\n" +
                                "Without it the app cannot go above 100 % without adding latency — it will run " +
                                "in ratio mode: other apps get quieter and you have to raise the master volume " +
                                "yourself by the difference.\n\nOpen the download page?",
                                "Equalizer APO nebylo nalezeno.\n\n" +
                                "Bez něj nelze jít nad 100 % bez přidané latence — aplikace poběží " +
                                "v poměrovém režimu: ostatní aplikace se ztlumí a o rozdíl si musíš " +
                                "sám zvýšit hlavní hlasitost.\n\nOtevřít stránku ke stažení?",
                                "未检测到 Equalizer APO。\n\n" +
                                "缺少它时，本程序无法在不引入额外延迟的情况下将单应用音量放大到 100% 以上 —— " +
                                "程序将以“比例模式”运行：其他应用的音量会被压低，您需要自行调高系统主音量以补足差值。\n\n" +
                                "是否立即打开 Equalizer APO 官方下载页面？"),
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
            report.AppendLine(S.T("• Instant mode turned on — the editor now applies and saves changes " +
                                  "as you type. If the editor is open, restart it.",
                                  "• Okamžitý režim zapnut — editor teď ukládá a promítá změny hned " +
                                  "při psaní. Pokud je editor otevřený, spusť ho znovu.",
                                  "• 已开启编辑器即时生效模式（Instant mode）—— 编辑修改时将实时保存并生效。如编辑器正处于打开状态，请重启编辑器。"));
        }
        else
        {
            report.AppendLine(S.T("• Could not turn on instant mode: ",
                                  "• Nepodařilo se zapnout okamžitý režim: ",
                                  "• 开启即时生效模式失败：") + regProblem);
        }

        if (!_preamp.CanWrite())
        {
            report.AppendLine(S.T("• Warning: the config folder is not writable. Run the app as " +
                                  "administrator, or reinstall Equalizer APO into a writable folder.",
                                  "• Pozor: do složky s konfigurací nejde zapisovat. Spusť aplikaci " +
                                  "jako správce, nebo Equalizer APO přeinstaluj do zapisovatelné složky.",
                                  "• 警告：配置目录没有写入权限。请以管理员身份运行本程序，或将 Equalizer APO 重新安装到可写目录。"));
        }

        report.AppendLine();
        report.AppendLine(S.T("Still to do by hand: tick the output device you want amplified " +
                              "(Audio devices… button) — Equalizer APO does nothing on devices that are " +
                              "not ticked.",
                              "Zbývá udělat ručně: zaškrtnout výstup, který chceš zesilovat " +
                              "(tlačítko Zvuková zařízení…) — na nezaškrtnutých zařízeních Equalizer APO " +
                              "nedělá nic.",
                              "还需手动完成一步：点击“选择音频设备…”按钮并勾选您要放大的输出设备 —— Equalizer APO 对未勾选的设备不会生效。"));

        _engine.Apply();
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
        int rowWidth = Math.Max(768, _list.ClientSize.Width - 36);
        var toAdd = new List<AppRow>();
        var toRemove = new List<string>();

        foreach (var app in _engine.Apps.OrderByDescending(a => a.HasActiveSession)
                                        .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            live.Add(app.Key);
            if (_rows.ContainsKey(app.Key)) continue;

            if (_store.TryGet(app.Key, out double saved)) app.Gain = saved;
            if (_store.TryGetStrength(app.Key, out double strength)) app.WatchdogStrength = strength;

            var row = new AppRow(app) { Width = rowWidth };
            row.SetLimit(EffectiveLimit);
            row.SetShowPeakOnSlider(_peakOnSlider.Checked);
            row.SetCeilingMark(CeilingMark);
            row.SetWatchdogAvailable(_watchdog.Checked);
            row.GainChanged += OnGainChanged;
            row.MuteChanged += OnMuteChanged;
            row.WatchdogStrengthChanged += OnWatchdogStrengthChanged;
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

        if (changed) _engine.Apply();
        UpdateStatus();
    }

    private int EffectiveLimit => _protect.Checked ? (int)_limitBox.Value : MixerEngine.MaxGainPercent;

    private void OnProtectionToggled()
    {
        if (!_loading && !_protect.Checked)
        {
            double db = PreampBackend.GainToDb(MixerEngine.MaxGainPercent / 100.0);
            var answer = MessageBox.Show(this,
                S.T($"Turn volume protection off?\n\n" +
                    $"Sliders will then go up to {MixerEngine.MaxGainPercent} % (+{db:0.0} dB). " +
                    "In headphones that can be unpleasantly loud and loud material starts to clip.",
                    $"Vypnout ochranu hlasitosti?\n\n" +
                    $"Slidery pak půjdou až na {MixerEngine.MaxGainPercent} % (+{db:0.0} dB). " +
                    "Ve sluchátkách to může být nepříjemně hlasité a hlasitý materiál začne ořezávat.",
                    $"确定关闭音量上限保护吗？\n\n" +
                    $"关闭后，滑块上限将放开至 {MixerEngine.MaxGainPercent}% (+{db:0.0} dB)。" +
                    "佩戴耳机时可能造成刺耳过响，高电平音频也可能发生削波失真。"),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.Yes)
            {
                _protect.Checked = true;
                return;
            }
        }

        _limitBox.Enabled = _protect.Checked;
        _store.ProtectionOn = _protect.Checked;
        _store.Save();
        ApplyLimitToRows();
    }

    /// <summary>同步已保存的历史最高增益给音频引擎，用于关闭应用后稳定保持余量。</summary>
    private void SyncRememberedHeadroom()
    {
        _engine.RememberHeadroom = _rememberHeadroom.Checked;
        if (_rememberHeadroom.Checked)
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

    private void ApplyLimitToRows()
    {
        if (_loading) return;
        _store.Limit = (int)_limitBox.Value;
        int limit = EffectiveLimit;
        foreach (var row in _rows.Values) row.SetLimit(limit);
        SyncRememberedHeadroom();
        _engine.Apply();
        UpdateStatus();
    }

    private void OnGainChanged(AppEntry app, double gain)
    {
        _store.Set(app.Key, gain);
        SyncRememberedHeadroom();
        _engine.SetGain(app, gain);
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

    private void UpdateMeters()
    {
        _engine.UpdateMeters();
        int wanted = _engine.NeedsFastTick ? MixerEngine.TickMs : MixerEngine.IdleTickMs;
        if (_meterTimer.Interval != wanted) _meterTimer.Interval = wanted;
    }

    private void UpdateRememberInfo()
    {
        if (!_rememberHeadroom.Checked)
        {
            _rememberInfo.ForeColor = UiTheme.TextMuted;
            _rememberInfo.Text = S.T(
                "Only running apps count toward headroom",
                "Rezerva se počítá jen z běžících aplikací",
                "当前仅按运行中的应用计算余量");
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
                ? S.T($"Remembered peak: {pct} %", $"Zapamatované maximum: {pct} %", $"已记忆最高增益：{pct}%")
                : S.T($"Remembered peak: {pct} % ({src})", $"Zapamatované maximum: {pct} % ({src})", $"已记忆最高增益：{pct}%（{src}）");
        }
        else
        {
            _rememberInfo.ForeColor = UiTheme.TextMuted;
            _rememberInfo.Text = S.T(
                "No remembered boost above 100 % yet",
                "Zatím žádné zapamatované zesílení nad 100 %",
                "暂无高于 100% 的历史增益记忆");
        }
    }

    private void UpdateStatus()
    {
        UpdateRememberInfo();

        double totalDb = _preamp.IsAvailable ? _preamp.TotalDb : _engine.HeadroomDb;
        int headroomPct = (int)Math.Round(_engine.Headroom * 100);

        if (!_preamp.IsAvailable)
        {
            _modeBadge.Text = S.T("Ratio mode · No APO", "Poměrový režim · Bez APO", "比例模式 · 未装 APO");
            _modeBadge.PillBackColor = UiTheme.WarnAmberSoft;
            _modeBadge.PillForeColor = UiTheme.WarnAmber;

            _status.Text = S.T($"Headroom needed {headroomPct}% (+{totalDb:0.0} dB)",
                               $"Potřebná rezerva {headroomPct}% (+{totalDb:0.0} dB)",
                               $"所需余量 {headroomPct}% (+{totalDb:0.0} dB)");
            _hint.Text = S.T("Equalizer APO is missing — raise master or headphone volume by that much.",
                             "Equalizer APO chybí — zvyš si o tolik hlavní hlasitost nebo sluchátka.",
                             "未检测到 Equalizer APO，请手动相应调高系统主音量或耳机音量。");
            return;
        }

        _modeBadge.Text = S.T("Equalizer APO Ready", "Equalizer APO připraveno", "Equalizer APO 已就绪");
        _modeBadge.PillBackColor = UiTheme.AccentTealSoft;
        _modeBadge.PillForeColor = UiTheme.AccentTeal;

        _status.Text = S.T(
            $"Headroom {headroomPct}% (+{totalDb:0.0} dB)  •  User {_preamp.ExternalDb:0.0} dB + App {_preamp.OwnDb:0.0} dB",
            $"Rezerva {headroomPct}% (+{totalDb:0.0} dB)  •  Tvůj {_preamp.ExternalDb:0.0} dB + App {_preamp.OwnDb:0.0} dB",
            $"设备余量 {headroomPct}% (+{totalDb:0.0} dB)  •  用户 {_preamp.ExternalDb:0.0} dB + 本程序 {_preamp.OwnDb:0.0} dB");

        int reservePct = (int)Math.Round(PreampBackend.DbToGain(_store.BaseHeadroomDb) * 100);
        _hint.Text = _preamp.OwnDb > 0.1
            ? S.T($"Holding {reservePct}% base headroom and dynamically adding the difference · Zero added latency",
                  $"Drží {reservePct}% základní rezervu a dopisuje rozdíl · Nulová přidaná latence",
                  $"常驻保持 {reservePct}% 基础余量，超出部分实时写入差值 · 零额外延迟")
            : S.T($"Your own preamp already covers the {reservePct}% headroom · App adds 0 dB",
                  $"Rezervu {reservePct}% pokrývá tvůj vlastní preamp · Aplikace nepřidává nic",
                  $"您原有的前置放大已覆盖 {reservePct}% 基础余量 · 本程序暂无需额外增益");
    }

    private void ResetAll()
    {
        foreach (var row in _rows.Values) row.SetGain(1.0, notify: false);
        foreach (var app in _engine.Apps) { app.Gain = 1.0; app.Muted = false; }
        _store.ResetAllGains();
        SyncRememberedHeadroom();
        _engine.Apply();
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
            // 直接隐藏到托盘，避免进入 Minimized 状态引发最小化/还原动画与闪烁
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

/// <summary>持久化保存各应用增益、守护强度与软件设置（按 .exe 路径索引）。</summary>
internal sealed class GainStore
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZesilovacAplikaci", "hlasitosti.json");

    // 保留键前缀均为 @@，不会与文件路径冲突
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

    private Dictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);
    private bool _dirty;

    public int Limit
    {
        get => _values.TryGetValue(LimitKey, out double v)
            ? (int)Math.Clamp(v, 100, MixerEngine.MaxGainPercent)
            : 150;
        set { _values[LimitKey] = Math.Clamp(value, 100, MixerEngine.MaxGainPercent); _dirty = true; }
    }

    /// <summary>界面语言。默认使用简体中文，兼容保留已有的英文/捷克语配置。</summary>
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

    /// <summary>全局唤起/隐藏主窗口快捷键。首次使用默认为 Ctrl + Alt + V；清空后持久保持禁用。</summary>
    public HotkeySpec ToggleHotkey
    {
        get => _values.TryGetValue(HotkeyKey, out double v) ? HotkeySpec.Decode(v) : HotkeySpec.Default;
        set { _values[HotkeyKey] = value.Encode(); _dirty = true; }
    }

    /// <summary>是否在关闭应用后仍保留其历史最高增益对应的设备余量。默认开启。</summary>
    public bool RememberHeadroom
    {
        get => !_values.TryGetValue(RememberHeadroomKey, out double v) || v != 0;
        set { _values[RememberHeadroomKey] = value ? 1 : 0; _dirty = true; }
    }

    public bool ProtectionOn
    {
        get => !_values.TryGetValue(ProtectKey, out double v) || v != 0;
        set { _values[ProtectKey] = value ? 1 : 0; _dirty = true; }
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

    public double BaseHeadroomDb
    {
        get => _values.TryGetValue(ReserveKey, out double v) ? Math.Clamp(v, 0, 12) : 3.5;
        set { _values[ReserveKey] = Math.Clamp(value, 0, 12); _dirty = true; }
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
        if (key.StartsWith("@@", StringComparison.Ordinal)) return false;
        return _values.TryGetValue(key, out gain);
    }

    private const string StrengthPrefix = "@sila|";

    public bool TryGetStrength(string key, out double strength)
    {
        strength = 1.0;
        if (key.StartsWith("@@", StringComparison.Ordinal)) return false;
        if (!_values.TryGetValue(StrengthPrefix + key, out strength)) return false;
        strength = Math.Clamp(strength, 0.0, 1.0);
        return true;
    }

    public void SetStrength(string key, double strength)
    {
        _values[StrengthPrefix + key] = Math.Clamp(strength, 0.0, 1.0);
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
    /// 计算所有已保存应用（含当前已关闭的应用）中的最高增益及对应应用名，
    /// 并受当前允许的上限钳位（maxAllowedGain）。
    /// </summary>
    public (double MaxGain, string SourceName) GetMaxSavedGain(double maxAllowedGain)
    {
        double best = 1.0;
        string bestKey = null;
        double cap = Math.Clamp(maxAllowedGain, 1.0, MixerEngine.MaxGainPercent / 100.0);

        foreach (var kv in _values)
        {
            if (IsMetaKey(kv.Key)) continue;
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

    /// <summary>将所有已保存的应用增益（含已关闭应用）重置为 100%，保留软件自身配置项。</summary>
    public void ResetAllGains()
    {
        bool changed = false;
        foreach (var key in _values.Keys.ToList())
        {
            if (IsMetaKey(key)) continue;
            if (Math.Abs(_values[key] - 1.0) > 1e-6)
            {
                _values[key] = 1.0;
                changed = true;
            }
        }
        if (changed) _dirty = true;
    }

    private static bool IsMetaKey(string key) =>
        key.StartsWith("@@", StringComparison.Ordinal) ||
        key.StartsWith(StrengthPrefix, StringComparison.Ordinal) ||
        key.StartsWith("@pid:", StringComparison.OrdinalIgnoreCase);
}
