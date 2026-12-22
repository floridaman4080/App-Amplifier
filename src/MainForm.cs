using System.Drawing;
using System.Text.Json;

namespace ZesilovacAplikaci;

internal sealed class MainForm : Form
{
    private readonly PreampBackend _preamp = new();
    private readonly MixerEngine _engine;
    private readonly Dictionary<string, AppRow> _rows = new(StringComparer.OrdinalIgnoreCase);

    private readonly FlowLayoutPanel _list = new();
    private readonly Panel _columns = new();
    private readonly Label _status = new();
    private readonly Label _hint = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new();
    private readonly System.Windows.Forms.Timer _meterTimer = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new();
    private readonly System.Windows.Forms.Timer _gcTimer = new();

    private readonly CheckBox _protect = new();
    private readonly CheckBox _rememberHeadroom = new();
    private readonly CheckBox _watchdog = new();
    private readonly CheckBox _autostart = new();
    private readonly CheckBox _background = new();
    private readonly CheckBox _peakOnSlider = new();
    private readonly NumericUpDown _limitBox = new();
    private readonly NumericUpDown _reserveBox = new();
    private readonly ComboBox _language = new();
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
    private bool _loading;
    private bool _exiting;
    private bool _systemShutdown;
    private bool _refreshQueued;
    private string _rememberedSourceName;

    // Vsechno, co nese text, si drzime - pri prepnuti jazyka se prepisuje na miste.
    private Label _capSound, _capWatchdog, _capDisplay, _capApp, _capApo;
    private Label _percentSign, _reserveLabel, _reserveUnit, _rememberInfo, _languageLabel;
    private Label _colApp, _colGain, _colMute, _colGuard;
    private Button _tweakButton, _setupButton, _devicesButton, _guideButton, _downloadButton;
    private Button _resetButton, _removeButton;
    private ToolStripMenuItem _trayShow, _trayReset, _trayExit;

    public MainForm()
    {
        // Jazyk musime znat driv, nez se postavi rozhrani.
        _store.Load();
        S.Current = _store.Language;

        _engine = new MixerEngine(_preamp);

        Text = S.T("App Amplifier", "Zesilovač aplikací", "应用音量放大器");
        _windowIcon = AppIcons.CreateWindowIcon();
        Icon = _windowIcon;
        ClientSize = new Size(700, 672);
        MinimumSize = new Size(716, 552);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);

        var header = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.FromArgb(248, 248, 248) };
        _status.SetBounds(12, 8, 668, 20);
        _status.Font = new Font(Font, FontStyle.Bold);
        _hint.SetBounds(12, 30, 668, 22);
        _hint.ForeColor = Color.FromArgb(90, 90, 90);
        header.Controls.Add(_status);
        header.Controls.Add(_hint);

        _list.Dock = DockStyle.Fill;
        _list.AutoScroll = true;
        _list.FlowDirection = FlowDirection.TopDown;
        _list.WrapContents = false;
        _list.BackColor = Color.White;

        BuildColumns();
        var footer = BuildFooter();

        // Poradi rozhoduje o zakotveni: co se prida pozdeji, sedne blize k okraji.
        Controls.Add(_list);
        Controls.Add(_columns);
        Controls.Add(footer);
        Controls.Add(header);

        SetupTray();
        ApplyTexts();

        // Uplna enumerace session je draha (COM objekty na kazdem vystupu).
        // Nove aplikace hlasi IAudioSessionNotification okamzite, takze tohle
        // uz jen uklizi zmizele - jednou za sekundu bohate staci.
        _refreshTimer.Interval = 1000;
        _refreshTimer.Tick += (_, _) => RefreshList();

        // Hlidac vzorkuje rychle, ale prekreslovat UI stejne casto nema smysl.
        _meterTimer.Interval = MixerEngine.TickMs;
        _meterTimer.Tick += (_, _) => UpdateMeters();

        _uiTimer.Interval = 40;
        _uiTimer.Tick += (_, _) =>
        {
            // schovane okno nema co prekreslovat; v tray tak nic nestoji
            bool visible = Visible && WindowState != FormWindowState.Minimized;
            _engine.MetersVisible = visible;
            if (!visible) return;
            foreach (var row in _rows.Values) row.UpdateMeter();
        };

        // Prekreslovani UI vyrabi drobny kratkodoby odpad. Neni to unik - pocty
        // objektu jsou stabilni - ale .NET s uklidem ceka, az narazi na svuj
        // limit, a do te doby pamet procesu roste. U programu, ktery ma cely den
        // sedet v oznamovaci oblasti, to vypada spatne, tak si o uklid rekneme
        // sami. Uklid gen0/gen1 par megabajtu trva zlomek milisekundy a nic
        // nezdrzi - zvuk beztak resi audio engine, ne nase vlakno.
        _gcTimer.Interval = 30000;
        _gcTimer.Tick += (_, _) =>
            GC.Collect(1, GCCollectionMode.Forced, blocking: false, compacting: false);

        // Diagnostika pameti se zapina prepinacem --diag. Ukazuje spravovanou
        // haldu a pocty objektu, aby bylo poznat, jestli neco pribyva.
        if (Environment.GetCommandLineArgs().Any(a =>
                a.Equals("--diag", StringComparison.OrdinalIgnoreCase)))
        {
            var diag = new System.Windows.Forms.Timer { Interval = 1000 };
            diag.Tick += (_, _) =>
            {
                double managed = GC.GetTotalMemory(false) / 1024.0 / 1024.0;
                Text = $"GC {managed:0.00} MB | gen0 {GC.CollectionCount(0)} " +
                       $"gen2 {GC.CollectionCount(2)} | {_engine.DiagnosticCounts} " +
                       $"| radku {_rows.Count}";
            };
            diag.Start();
        }

        // Zamerne zadny casovac na ukladani. Na disk se sahne jen pri potvrzeni
        // nastavení a pri ukonceni - zadny zapis na pozadi.
    }

    /// <summary>
    /// Zahlavi seznamu. Bez nej byla sila hlidace jen dalsi cislo v rade -
    /// popisky sedi presne nad sloupci, protoze radky maji pevne pozice.
    /// </summary>
    private void BuildColumns()
    {
        _columns.Dock = DockStyle.Top;
        _columns.Height = 22;
        _columns.BackColor = Color.FromArgb(245, 245, 245);

        var small = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);
        var color = Color.FromArgb(115, 115, 115);

        Label Column(int left, int width, ContentAlignment align) => new()
        {
            Bounds = new Rectangle(left, 3, width, 16),
            Font = small,
            ForeColor = color,
            TextAlign = align,
        };

        _colApp = Column(52, 200, ContentAlignment.MiddleLeft);
        _colGain = Column(260, 220, ContentAlignment.MiddleCenter);
        _colMute = Column(486, 86, ContentAlignment.MiddleRight);
        _colGuard = Column(AppRow.WatchdogX - 10, 68, ContentAlignment.MiddleCenter);

        _columns.Controls.AddRange(new Control[] { _colApp, _colGain, _colMute, _colGuard });
        _columns.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(222, 222, 222));
            e.Graphics.DrawLine(pen, 0, _columns.Height - 1, _columns.Width, _columns.Height - 1);
            // stejna delici cara jako v radcich, aby sloupec hlidace drzel pohromade
            e.Graphics.DrawLine(pen, AppRow.WatchdogX - 12, 2, AppRow.WatchdogX - 12, _columns.Height - 2);
        };
    }

    /// <summary>
    /// Dolni lista. Rozdelena na radky podle toho, ceho se nastaveni tyka
    /// (zvuk / hlidac / zobrazeni / chovani / Equalizer APO), akce jsou zvlast
    /// dole vpravo.
    /// </summary>
    private Panel BuildFooter()
    {
        const int CaptionX = 14;
        const int ContentX = 110;

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 252 };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(222, 222, 222));
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            int y = footer.Height - 42;
            e.Graphics.DrawLine(pen, CaptionX, y, footer.Width - CaptionX, y);
        };

        Label Caption(int top) => new()
        {
            Left = CaptionX,
            Top = top,
            Width = 90,
            ForeColor = Color.FromArgb(120, 120, 120),
            Font = new Font(Font, FontStyle.Bold),
        };

        // --- radek 1: zvuk -------------------------------------------------
        _capSound = Caption(16);
        _protect.SetBounds(ContentX, 14, 128, 20);
        _protect.Checked = true;
        _protect.CheckedChanged += (_, _) => OnProtectionToggled();

        _limitBox.SetBounds(242, 12, 56, 24);
        _limitBox.Minimum = 100;
        _limitBox.Maximum = MixerEngine.MaxGainPercent;
        _limitBox.Increment = 10;
        _limitBox.TextAlign = HorizontalAlignment.Right;
        _limitBox.ValueChanged += (_, _) => ApplyLimitToRows();

        _percentSign = new Label { Text = "%", Left = 302, Top = 16, Width = 16 };

        _reserveLabel = new Label { Left = 344, Top = 16, Width = 108 };
        _reserveBox.SetBounds(456, 12, 62, 24);
        _reserveBox.Minimum = 0;
        _reserveBox.Maximum = 12;
        _reserveBox.DecimalPlaces = 1;
        _reserveBox.Increment = 0.5m;
        _reserveBox.TextAlign = HorizontalAlignment.Right;
        _reserveBox.ValueChanged += (_, _) =>
        {
            if (_loading) return;
            _store.BaseHeadroomDb = (double)_reserveBox.Value;
            _engine.BaseHeadroomDb = _store.BaseHeadroomDb;
            _engine.Apply();
            UpdateStatus();
        };
        _reserveUnit = new Label { Text = "dB", Left = 522, Top = 16, Width = 24 };

        // --- radek 1b: 记住已关闭应用的最高增益余量 ---------------------------
        _rememberHeadroom.SetBounds(ContentX, 44, 250, 20);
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
            Bounds = new Rectangle(366, 46, 316, 18),
            ForeColor = Color.FromArgb(110, 110, 110),
            AutoEllipsis = true,
        };

        // --- radek 2: hlidac ------------------------------------------------
        _capWatchdog = Caption(78);
        _watchdog.SetBounds(ContentX, 76, 172, 20);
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

        _tweakButton = new Button { Bounds = new Rectangle(290, 73, 92, 26) };
        _tweakButton.Click += (_, _) => OpenWatchdogSettings();

        // --- radek 3: zobrazeni a jazyk -------------------------------------
        _capDisplay = Caption(110);
        _peakOnSlider.SetBounds(ContentX, 108, 214, 20);
        _peakOnSlider.Checked = true;
        _peakOnSlider.CheckedChanged += (_, _) =>
        {
            if (!_loading) _store.PeakOnSlider = _peakOnSlider.Checked;
            foreach (var row in _rows.Values) row.SetShowPeakOnSlider(_peakOnSlider.Checked);
        };

        _languageLabel = new Label { Left = 344, Top = 110, Width = 72 };
        _language.SetBounds(420, 106, 126, 24);
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Items.AddRange(new object[] { "简体中文", "English", "Čeština" });
        _language.SelectedIndex = S.Current switch
        {
            Lang.Chinese => 0,
            Lang.Czech => 2,
            _ => 1,
        };
        _language.SelectedIndexChanged += (_, _) => OnLanguageChanged();

        // --- radek 4: chovani aplikace -------------------------------------
        _capApp = Caption(142);
        _autostart.SetBounds(ContentX, 140, 152, 20);
        _autostart.CheckedChanged += (_, _) => OnAutostartToggled();

        _background.SetBounds(274, 140, 220, 20);
        _background.CheckedChanged += (_, _) =>
        {
            if (!_loading) _store.BackgroundOn = _background.Checked;
        };

        // --- radek 5: Equalizer APO -----------------------------------------
        _capApo = Caption(176);
        _setupButton = new Button { Bounds = new Rectangle(ContentX, 172, 112, 26) };
        _setupButton.Click += (_, _) => SetUpEqualizerApo();

        _devicesButton = new Button { Bounds = new Rectangle(226, 172, 122, 26) };
        _devicesButton.Click += (_, _) =>
        {
            if (!_preamp.LaunchDeviceSelector(out string problem))
                Warn(problem);
        };

        _guideButton = new Button { Bounds = new Rectangle(352, 172, 92, 26) };
        _guideButton.Click += (_, _) =>
        {
            using var guide = new GuideForm(_preamp);
            guide.ShowDialog(this);
        };

        _downloadButton = new Button { Bounds = new Rectangle(448, 172, 136, 26) };
        _downloadButton.Click += (_, _) => OpenUrl(PreampBackend.DownloadUrl);

        // --- akce ------------------------------------------------------------
        // Rucni kotveni doprava tu nefunguje: panel jeste nema konecnou sirku,
        // takze by se odstup od praveho okraje spocital ze spatne hodnoty a
        // tlacitka by pri roztazeni vyletela mimo okno. Layout si to spocita sam.
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 6, CaptionX, 0),
            WrapContents = false,
        };

        _removeButton = new Button { Width = 190, Height = 26 };
        _removeButton.Click += (_, _) => RemoveConfig();

        _resetButton = new Button { Width = 132, Height = 26, Margin = new Padding(0, 0, 8, 0) };
        _resetButton.Click += (_, _) => ResetAll();

        actions.Controls.Add(_removeButton);
        actions.Controls.Add(_resetButton);

        footer.Controls.AddRange(new Control[]
        {
            _capSound, _protect, _limitBox, _percentSign, _reserveLabel, _reserveBox, _reserveUnit,
            _rememberHeadroom, _rememberInfo,
            _capWatchdog, _watchdog, _tweakButton,
            _capDisplay, _peakOnSlider, _languageLabel, _language,
            _capApp, _autostart, _background,
            _capApo, _setupButton, _devicesButton, _guideButton, _downloadButton,
            actions,
        });

        return footer;
    }

    /// <summary>
    /// Prepise vsechny texty podle zvoleneho jazyka. Radky seznamu nesou jen
    /// cisla, takze staci prekreslit bubliny - o ty se postara samotny AppRow.
    /// </summary>
    private void ApplyTexts()
    {
        Text = S.T("App Amplifier", "Zesilovač aplikací", "应用音量放大器");

        _capSound.Text = S.T("Sound", "Zvuk", "音频");
        _capWatchdog.Text = S.T("Watchdog", "Hlídač", "响度守护");
        _capDisplay.Text = S.T("Display", "Zobrazení", "显示");
        _capApp.Text = S.T("App", "Aplikace", "应用");
        _capApo.Text = "Equalizer APO";

        _protect.Text = S.T("Volume protection", "Ochrana hlasitosti", "音量上限保护");
        _reserveLabel.Text = S.T("Base headroom", "Základní rezerva", "基础余量");
        _rememberHeadroom.Text = S.T("Keep headroom when apps close", "Držet rezervu i po zavření aplikace", "关闭应用后保持余量（记住音量）");
        _watchdog.Text = S.T("Loud sound watchdog", "Hlídač hlasitých zvuků", "响度守护（防爆音）");
        _tweakButton.Text = S.T("Tweaks…", "Tweaky…", "详细调节…");
        _peakOnSlider.Text = S.T("Level meter on the slider", "Ukazatel hlasitosti na slideru", "在滑块上显示电平表");
        _languageLabel.Text = S.T("Language", "Jazyk", "语言");
        _autostart.Text = S.T("Start with Windows", "Spouštět s Windows", "开机自动启动");
        _background.Text = S.T("Closing keeps it running", "Zavřením běžet na pozadí", "关闭窗口时最小化到托盘");

        _setupButton.Text = S.T("Set up", "Nastavit", "一键配置");
        _devicesButton.Text = S.T("Devices…", "Zařízení…", "音频设备…");
        _guideButton.Text = S.T("Guide", "Návod", "使用向导");
        _downloadButton.Text = S.T("Download APO", "Stáhnout APO", "下载 APO");
        _resetButton.Text = S.T("All to 100 %", "Vše na 100 %", "全部重置为 100%");
        _removeButton.Text = S.T("Remove from Equalizer APO", "Odebrat z Equalizer APO", "从 Equalizer APO 移除");

        _colApp.Text = S.T("Application", "Aplikace", "应用程序");
        _colGain.Text = S.T("Gain", "Zesílení", "增益");
        _colMute.Text = S.T("Volume · mute", "Hlasitost · ztlumení", "音量 · 静音");
        _colGuard.Text = S.T("Watchdog", "Hlídač", "响度守护");

        _tray.Text = Text;
        _trayShow.Text = S.T("Show", "Zobrazit", "显示主窗口");
        _trayReset.Text = _resetButton.Text;
        _trayExit.Text = S.T("Exit", "Ukončit", "退出");

        foreach (var row in _rows.Values) row.RefreshLanguage();
        ApplyTooltips();
        UpdateStatus();
    }

    /// <summary>为主窗口全部参数与控件设置悬浮提示，并在切换语言时即时更新。</summary>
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
            _status, _hint);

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
            "Target gain percentage and mute button. Green bold = boosted above 100 %, orange = loudness watchdog is ducking.",
            "Cílové zesílení v procentech a tlačítko ztlumení. Zeleně tučně = nad 100 %, oranžově = hlídač právě ubírá.",
            "显示目标增益百分比与快捷静音按钮。\n绿色加粗表示高于 100% 放大状态；橙色表示响度守护正在压限。"),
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
            "For example, if App A was set to 200 %, closing App A keeps headroom at 200 % so other apps stay at 50 % instead of jumping back to 100 %.\n" +
            "Click 'All to 100 %' to clear all remembered boosts.",
            "Při výpočtu rezervy započítává i uložená zesílení zavřených aplikací (výchozí zapnuto).\n" +
            "Např. pokud byla aplikace A na 200 %, po jejím zavření ostatní zůstanou na 50 % a neskočí zpět na 100 %.\n" +
            "Tlačítko 'Vše na 100 %' vymaže všechna zapamatovaná zesílení.",
            "计算设备余量时一并纳入已保存的历史最高增益（包含已关闭的应用，默认开启）。\n" +
            "例如：将应用 A 设为 200% 后，即使关闭应用 A，设备余量仍保持 200%，其他应用的系统音量会稳定保持在 50% 而不会突然跳回 100%。\n" +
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

        // Jedno kliknuti staci. Pravym tlacitkem otevrit nabidku a teprve v ni
        // dat Zobrazit je o dva kroky vic, nez by clovek cekal.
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

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        ShowInTaskbar = true;
        BringToFront();
        Activate();
    }

    private void HideToTray(string reason)
    {
        Hide();
        ShowInTaskbar = false;
        if (!_store.TrayHintShown)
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

    /// <summary>Otevre odkaz ve vychozim prohlizeci.</summary>
    public static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true,
            });
        }
        catch { /* bez prohlizece uz nemame co nabidnout */ }
    }

    private void Warn(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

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
        SyncRememberedHeadroom();
        ApplyWatchdogSettings();
        _loading = false;

        _devicesButton.Enabled = _preamp.IsAvailable;
        _setupButton.Enabled = _preamp.IsAvailable;

        // Callback chodi z audio enginu a musi se vratit okamzite, takze obnovu
        // jen posleme na UI vlakno. Zaroven ji slucujeme: kdyz aplikace jako
        // prohlizec otevre deset streamu za sebou, nema smysl desetkrat projit
        // celou enumeraci - stejne by videla stejny vysledek.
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

        if (!_preamp.IsAvailable)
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
        else if (!_preamp.EnsureIncluded(out string problem))
        {
            Warn(S.T("Could not write to the Equalizer APO configuration:\n",
                     "Nepodařilo se zapsat do konfigurace Equalizer APO:\n",
                     "无法写入 Equalizer APO 配置文件：\n") + problem);
        }

        Autostart.RefreshPathIfEnabled();

        RefreshList();
        _refreshTimer.Start();
        _meterTimer.Start();
        _uiTimer.Start();
        _gcTimer.Start();

        // spusteno autostartem -> rovnou na pozadi, at neskace okno pri prihlaseni
        if (Environment.GetCommandLineArgs().Any(a =>
                a.Equals(Autostart.TrayArgument, StringComparison.OrdinalIgnoreCase)))
        {
            BeginInvoke(() => { Hide(); ShowInTaskbar = false; });
        }
    }

    /// <summary>
    /// Zapoji zesilovac do Equalizer APO a zapne v jeho editoru okamzity rezim.
    /// Vyber zarizeni zamerne nedelame za uzivatele - bezi v samostatnem
    /// nastroji s pravy spravce a nikdo jiny nevi, ktery vystup chce zesilovat.
    /// </summary>
    private void SetUpEqualizerApo()
    {
        if (!_preamp.IsAvailable)
        {
            Warn(S.T("Equalizer APO is not installed. Use the Download button first.",
                     "Equalizer APO není nainstalované. Použij nejdřív tlačítko Stáhnout.",
                     "尚未安装 Equalizer APO，请先点击“下载 APO”按钮安装。"));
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
                              "(Devices… button) — Equalizer APO does nothing on devices that are " +
                              "not ticked.",
                              "Zbývá udělat ručně: zaškrtnout výstup, který chceš zesilovat " +
                              "(tlačítko Zařízení…) — na nezaškrtnutých zařízeních Equalizer APO " +
                              "nedělá nic.",
                              "还需手动完成一步：点击“音频设备…”按钮并勾选您要放大的输出设备 —— Equalizer APO 对未勾选的设备不会生效。"));

        _engine.Apply();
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
        _store.Save();   // po potvrzeni dialogu zapisujeme rovnou
    }

    private void ApplyWatchdogSettings()
    {
        _engine.Ceiling = _store.WatchdogCeiling / 100.0;
        _engine.Floor = _store.WatchdogFloor / 100.0;
        _engine.AttackMs = _store.WatchdogAttackMs;
        _engine.ReleaseMs = _store.WatchdogReleaseMs;
        _engine.Smoothness = _store.WatchdogSmoothness / 100.0;

        int mark = CeilingMark;
        foreach (var row in _rows.Values) row.SetCeilingMark(mark);

        _engine.Apply();
    }

    /// <summary>Znacka stropu se ukazuje jen kdyz hlidac opravdu bezi.</summary>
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

    // ------------------------------------------------------------------

    private void RefreshList()
    {
        _engine.Refresh();

        // Uzivatel muze menit preamp v editoru Equalizer APO za behu. Kdybychom
        // ho cetli jen pri zmene seznamu aplikaci, pocitali bychom se starou
        // hodnotou a vysledna hlasitost by nesedela.
        double externalBefore = _preamp.ExternalDb;
        _preamp.RefreshExternalDb();
        bool changed = Math.Abs(externalBefore - _preamp.ExternalDb) > 0.01;
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in _engine.Apps.OrderByDescending(a => a.HasActiveSession)
                                        .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            live.Add(app.Key);
            if (_rows.ContainsKey(app.Key)) continue;

            // obnoveni drive nastavene hlasitosti pro tuto aplikaci
            if (_store.TryGet(app.Key, out double saved)) app.Gain = saved;
            if (_store.TryGetStrength(app.Key, out double strength)) app.WatchdogStrength = strength;

            var row = new AppRow(app) { Width = _list.ClientSize.Width - 24 };
            row.SetLimit(EffectiveLimit);
            row.SetShowPeakOnSlider(_peakOnSlider.Checked);
            row.SetCeilingMark(CeilingMark);
            row.SetWatchdogAvailable(_watchdog.Checked);
            row.GainChanged += OnGainChanged;
            row.MuteChanged += OnMuteChanged;
            row.WatchdogStrengthChanged += OnWatchdogStrengthChanged;
            _rows[app.Key] = row;
            _list.Controls.Add(row);
            changed = true;
        }

        foreach (var key in _rows.Keys.ToList())
        {
            if (live.Contains(key)) continue;
            var row = _rows[key];
            _list.Controls.Remove(row);
            row.Dispose();
            _rows.Remove(key);
            changed = true;
        }

        if (changed) _engine.Apply();
        UpdateStatus();
    }

    /// <summary>Kam az smi dojet slider. Pri zapnute ochrane je to nastaveny strop.</summary>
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
                _protect.Checked = true;   // vrati se zpet, ApplyLimitToRows dobehne odtud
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
        _store.Set(app.Key, gain);   // 先更新内存记忆，再重算余量（落盘在退出/保存时进行）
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
        _store.SetStrength(app.Key, strength);   // na disk az pri ukonceni
        UpdateStatus();
    }

    /// <summary>Jen vypocet hlidace, zadne kresleni - to obstara _uiTimer.</summary>
    private void UpdateMeters()
    {
        _engine.UpdateMeters();

        // Kdyz neni co hlidat, nema smysl vzorkovat sedesatkrat za sekundu.
        int wanted = _engine.NeedsFastTick ? MixerEngine.TickMs : MixerEngine.IdleTickMs;
        if (_meterTimer.Interval != wanted) _meterTimer.Interval = wanted;
    }

    private void UpdateRememberInfo()
    {
        if (!_rememberHeadroom.Checked)
        {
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
            _rememberInfo.Text = string.IsNullOrEmpty(src)
                ? S.T($"Remembered peak: {pct} %", $"Zapamatované maximum: {pct} %", $"已记忆最高增益：{pct}%")
                : S.T($"Remembered peak: {pct} % ({src})", $"Zapamatované maximum: {pct} % ({src})", $"已记忆最高增益：{pct}%（{src}）");
        }
        else
        {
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
            _status.Text = S.T($"Ratio mode — headroom needed {headroomPct} % ({totalDb:0.0} dB)",
                               $"Poměrový režim — potřebná rezerva {headroomPct} % ({totalDb:0.0} dB)",
                               $"比例模式 — 所需余量 {headroomPct}% ({totalDb:0.0} dB)");
            _hint.Text = S.T("Equalizer APO is missing. Raise your master or headphone volume by that much.",
                             "Equalizer APO chybí. Zvyš si o tolik hlavní hlasitost nebo hlasitost na sluchátkách.",
                             "未检测到 Equalizer APO。请手动相应调高系统主音量或耳机音量。");
            return;
        }

        _status.Text = S.T(
            $"Device headroom {headroomPct} %  ({totalDb:0.0} dB)  •  " +
            $"your preamp {_preamp.ExternalDb:0.0} dB + app {_preamp.OwnDb:0.0} dB",
            $"Rezerva zařízení {headroomPct} %  ({totalDb:0.0} dB)  •  " +
            $"tvůj preamp {_preamp.ExternalDb:0.0} dB + aplikace {_preamp.OwnDb:0.0} dB",
            $"设备余量 {headroomPct}% ({totalDb:0.0} dB)  •  " +
            $"用户前置放大 {_preamp.ExternalDb:0.0} dB + 本程序 {_preamp.OwnDb:0.0} dB");

        int reservePct = (int)Math.Round(PreampBackend.DbToGain(_store.BaseHeadroomDb) * 100);
        _hint.Text = _preamp.OwnDb > 0.1
            ? S.T($"The app holds {reservePct} % headroom itself and writes the difference above it. Latency stays zero.",
                  $"Rezerva {reservePct} % drží aplikace sama; nad ni si dopisuje rozdíl. Latence zůstává nulová.",
                  $"本程序自动保持 {reservePct}% 基础余量，超出部分实时写入差值，保持零额外延迟。")
            : S.T($"Your own preamp already covers the {reservePct} % headroom, the app adds nothing yet.",
                  $"Rezervu {reservePct} % pokrývá tvůj vlastní preamp, aplikace zatím nic nepřidává.",
                  $"您原有的前置放大已覆盖 {reservePct}% 基础余量，本程序暂无需额外增益。");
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

    // Vypinani a odhlaseni Windows. Na obe zpravy musime odpovedet hned;
    // dokud neodpovime, Windows ceka a uzivateli sviti obrazovka s tim, ze
    // aplikace brani vypnuti.
    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is WM_QUERYENDSESSION or WM_ENDSESSION) PrepareForShutdown();
        base.WndProc(ref m);
    }

    /// <summary>
    /// Sklidit vsechno, co by pri vypinani mohlo blokovat: casovace prestanou
    /// sahat do audio enginu, nastaveni se ulozi a preamp se srovna zapisem do
    /// souboru. Zadne dalsi COM volani uz nenasleduje.
    /// </summary>
    private void PrepareForShutdown()
    {
        if (_systemShutdown) return;
        _systemShutdown = true;
        _exiting = true;

        _refreshTimer.Stop();
        _meterTimer.Stop();
        _uiTimer.Stop();
        _gcTimer.Stop();

        _engine.ShutdownFast();
        _store.Save();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
            PrepareForShutdown();

        // Krizek pri zapnutem behu na pozadi jen schova okno. Ukoncuje se
        // z tray menu - jinak by se hlasitosti necekane vratily do puvodniho stavu.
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
        _store.Save();
        _tray.Visible = false;
        _tray.Icon = null;
        _tray.Dispose();
        _trayIcon?.Dispose();
        _windowIcon?.Dispose();
        _tips.Dispose();
        _engine.Dispose();
        base.OnFormClosing(e);
    }

    /// <summary>
    /// Predani rizeni pri ukonceni i pri padu - nas preamp jde pryc a hlasitosti
    /// se prepocitaji tak, aby zvuk znel dal stejne i bez bezici aplikace.
    /// </summary>
    public void RestoreEverything() => _engine.HandOff();

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);

        if (WindowState == FormWindowState.Minimized && _background.Checked)
        {
            HideToTray(S.T("The amplifier keeps running.", "Zesilovač běží dál.", "应用音量放大器继续在后台运行。"));
            return;
        }

        foreach (var row in _rows.Values) row.Width = _list.ClientSize.Width - 24;
    }
}

/// <summary>Pamatuje si nastavene hlasitosti podle cesty k .exe.</summary>
internal sealed class GainStore
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZesilovacAplikaci", "hlasitosti.json");

    // Klice jsou cesty k .exe, tyhle jsou rezervovane a nemohou s nimi kolidovat.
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

    private Dictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);
    private bool _dirty;

    /// <summary>Strop hlasitosti v procentech. Slider za nej nepusti.</summary>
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

    /// <summary>是否在关闭应用后仍保留其历史最高增益对应的设备余量。默认开启。</summary>
    public bool RememberHeadroom
    {
        get => !_values.TryGetValue(RememberHeadroomKey, out double v) || v != 0;
        set { _values[RememberHeadroomKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>Ochrana hlasitosti. Vychozi je zapnuta.</summary>
    public bool ProtectionOn
    {
        get => !_values.TryGetValue(ProtectKey, out double v) || v != 0;
        set { _values[ProtectKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>Hlidac hlasitych zvuku. Vychozi je zapnuty.</summary>
    public bool WatchdogOn
    {
        get => !_values.TryGetValue(WatchdogKey, out double v) || v != 0;
        set { _values[WatchdogKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>Zavreni okna nechava aplikaci bezet v oznamovaci oblasti.</summary>
    public bool BackgroundOn
    {
        get => !_values.TryGetValue(BackgroundKey, out double v) || v != 0;
        set { _values[BackgroundKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>Rezerva, kterou si aplikace drzi trvale (dB). Vychozi 3,5 = 150 %.</summary>
    public double BaseHeadroomDb
    {
        get => _values.TryGetValue(ReserveKey, out double v) ? Math.Clamp(v, 0, 12) : 3.5;
        set { _values[ReserveKey] = Math.Clamp(value, 0, 12); _dirty = true; }
    }

    /// <summary>Strop hlidace v procentech.</summary>
    public int WatchdogCeiling
    {
        get => _values.TryGetValue(CeilingKey, out double v) ? (int)Math.Clamp(v, 10, 120) : 100;
        set { _values[CeilingKey] = Math.Clamp(value, 10, 120); _dirty = true; }
    }

    /// <summary>Nejnizsi hlasitost, na kterou smi hlidac stahnout (%).</summary>
    public int WatchdogFloor
    {
        get => _values.TryGetValue(FloorKey, out double v) ? (int)Math.Clamp(v, 10, 100) : 100;
        set { _values[FloorKey] = Math.Clamp(value, 10, 100); _dirty = true; }
    }

    /// <summary>Nabeh utlumu v ms.</summary>
    public int WatchdogAttackMs
    {
        get => _values.TryGetValue(AttackKey, out double v) ? (int)Math.Clamp(v, 1, 500) : 100;
        set { _values[AttackKey] = Math.Clamp(value, 1, 500); _dirty = true; }
    }

    /// <summary>Navrat zesileni v ms.</summary>
    public int WatchdogReleaseMs
    {
        get => _values.TryGetValue(ReleaseKey, out double v) ? (int)Math.Clamp(v, 100, 3000) : 1000;
        set { _values[ReleaseKey] = Math.Clamp(value, 100, 3000); _dirty = true; }
    }

    /// <summary>Tvar prechodu hlidace v procentech (0 rampa, 100 exponencialni).</summary>
    public int WatchdogSmoothness
    {
        get => _values.TryGetValue(SmoothKey, out double v) ? (int)Math.Clamp(v, 0, 100) : 100;
        set { _values[SmoothKey] = Math.Clamp(value, 0, 100); _dirty = true; }
    }

    /// <summary>Ukazatel hlasitosti primo v draze slideru. Vychozi zapnuty.</summary>
    public bool PeakOnSlider
    {
        get => !_values.TryGetValue(PeakSliderKey, out double v) || v != 0;
        set { _values[PeakSliderKey] = value ? 1 : 0; _dirty = true; }
    }

    /// <summary>Bublinu o behu na pozadi ukazujeme jen jednou.</summary>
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
        catch { /* poskozeny soubor proste ignorujeme */ }
    }

    public bool TryGet(string key, out double gain)
    {
        gain = 1.0;
        if (key.StartsWith("@@", StringComparison.Ordinal)) return false;
        return _values.TryGetValue(key, out gain);
    }

    /// <summary>
    /// Sila hlidace se uklada pod vlastni predponou, aby nekolidovala s hlasitosti
    /// tehoz .exe. Cesty k souborum takovy prefix mit nemuzou.
    /// </summary>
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

            // Zapis pres docasny soubor, aby vypadek proudu uprostred zapisu
            // nenechal na disku useknuty JSON a nastaveni se neztratilo.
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
