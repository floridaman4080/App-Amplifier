using System.Drawing;
using System.Drawing.Drawing2D;

namespace ZesilovacAplikaci;

/// <summary>现代化分步设置向导对话框。</summary>
internal sealed class GuideForm : Form
{
    private readonly PreampBackend _preamp;
    private readonly ToolTip _tips = new()
    {
        AutoPopDelay = 15000,
        InitialDelay = 300,
        ReshowDelay = 150,
        ShowAlways = true,
    };
    private readonly Icon _windowIcon;

    public GuideForm(PreampBackend preamp)
    {
        _preamp = preamp;

        Text = S.T("Setup guide", "Návod k nastavení", "设置向导");
        _windowIcon = AppIcons.CreateWindowIcon();
        Icon = _windowIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiTheme.CanvasBg;
        ClientSize = new Size(668, 620);
        Font = UiTheme.CreateFont(9f);

        int y = 14;

        y = AddStep(1, y,
            S.T("Install Equalizer APO", "Nainstaluj Equalizer APO", "安装 Equalizer APO"),
            S.T("The amplifier gets above 100 % through Equalizer APO, which sits directly in the " +
                "Windows audio engine — so the boost costs no extra latency. Without it the app only " +
                "turns other apps down and you have to raise the master volume yourself.",
                "Nad 100 % se aplikace dostane přes Equalizer APO, které sedí přímo v audio enginu " +
                "Windows — zesílení tak nestojí žádnou latenci navíc. Bez něj umí aplikace jen " +
                "ztlumit ostatní a rozdíl si musíš přidat hlavní hlasitostí sám.",
                "本程序通过 Equalizer APO 实现超 100% 的零延迟音量放大。" +
                "若未安装，则以比例模式运行，需自行调高主音量补足差值。"),
            _preamp.IsAvailable
                ? S.T("Installed", "Nainstalováno", "已安装")
                : S.T("Not installed", "Nenalezeno", "未安装"),
            _preamp.IsAvailable);

        y = AddStep(2, y,
            S.T("Tick your output device", "Zaškrtni svůj výstup", "勾选需要放大的输出设备"),
            S.T("In the Device selector tick only the headphones or speakers you want amplified. " +
                "Equalizer APO does nothing on unticked devices. Requires administrator approval; " +
                "afterwards replug the device or restart Windows.",
                "Ve vybírači zařízení zaškrtni jen sluchátka nebo reproduktory k zesílení. " +
                "Na nezaškrtnutých zařízeních APO nic nedělá. Vyžaduje práva správce; poté zařízení " +
                "znovu připoj nebo restartuj Windows.",
                "在“选择音频设备”中仅勾选需要放大的耳机或扬声器，未勾选的设备不受影响。" +
                "该工具需要管理员权限；勾选完成后请重新插拔设备或重启电脑以使配置生效。"),
            null, false);

        y = AddStep(3, y,
            S.T("Hook the amplifier into config.txt", "Zapoj zesilovač do config.txt", "将本程序接入 Equalizer APO 配置"),
            S.T("Adds one Include line to config.txt and keeps its preamp in a separate file. " +
                "Your own EQ stays untouched and config.txt is backed up first.",
                "Přidá do config.txt jediný řádek Include a svůj preamp drží ve vlastním souboru. " +
                "Tvůj EQ zůstává netknutý a config.txt se předem zálohuje.",
                "在 config.txt 中追加一行 Include 指令并在独立文件保存本程序的前置放大。" +
                "您原有的 EQ 与前置放大均保留不变，修改前会自动备份 config.txt。"),
            _preamp.IsIncluded
                ? S.T("Hooked up", "Zapojeno", "已接入")
                : S.T("Not hooked up", "Nezapojeno", "尚未接入"),
            _preamp.IsIncluded);

        y = AddStep(4, y,
            S.T("Instant apply in the editor", "Okamžité uložení v editoru", "在编辑器中启用即时生效模式"),
            S.T("Instant mode applies and saves changes in the Equalizer APO editor as you type. " +
                "The Set up button turns it on automatically — close the editor first so it does not overwrite it.",
                "Okamžitý režim promítá změny v editoru Equalizer APO hned při psaní. " +
                "Tlačítko Nastavit ho zapne za tebe — zavři editor předem, aby nastavení nepřepsal.",
                "启用即时生效模式（Instant mode）后，编辑器修改将实时保存生效。" +
                "主界面的“一键配置”会自动开启此项；操作前请先关闭正在运行的编辑器。"),
            PreampBackend.EditorInstantMode
                ? S.T("Enabled", "Zapnuto", "已开启")
                : S.T("Off", "Vypnuto", "未开启"),
            PreampBackend.EditorInstantMode);

        y = AddStep(5, y,
            S.T("Adjust sliders & stay protected", "Používej slidery s ochranou", "拖动滑块自由调节音量"),
            S.T("Drag any app above 100 % to boost it while other apps keep their level. " +
                "The loudness watchdog tames sudden spikes, and per-app strength lets you customize protection.",
                "Táhni libovolnou aplikaci nad 100 %; ostatní udrží hlasitost. " +
                "Hlídač zkrotí náhlé rány a sloupec síly umožní upravit zásah u každé aplikace.",
                "拖动任意应用滑块超过 100% 即可独立放大；响度守护会自动压制突发强音，" +
                "您还可在每张应用卡片右侧单独调整该应用的守护强度。"),
            null, false);

        int btnY = ClientSize.Height - 50;
        var docs = new ModernButton
        {
            Text = S.T("Online documentation", "Dokumentace online", "在线文档"),
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(16, btnY, 162, 34),
        };
        docs.Click += (_, _) => MainForm.OpenUrl(PreampBackend.DocsUrl);

        var devices = new ModernButton
        {
            Text = S.T("Device selector…", "Vybrat zařízení…", "选择音频设备…"),
            Variant = ButtonVariant.Success,
            Bounds = new Rectangle(188, btnY, 174, 34),
            Enabled = _preamp.IsAvailable,
        };
        devices.Click += (_, _) =>
        {
            if (!_preamp.LaunchDeviceSelector(out string problem))
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        var close = new ModernButton
        {
            Text = S.T("Close", "Zavřít", "关闭"),
            Variant = ButtonVariant.Primary,
            DialogResult = DialogResult.OK,
            Bounds = new Rectangle(ClientSize.Width - 112, btnY, 96, 34),
        };

        _tips.SetToolTip(docs, S.T(
            "Open Equalizer APO official online documentation in your browser.",
            "Otevře oficiální online dokumentaci Equalizer APO v prohlížeči.",
            "在默认浏览器中打开 Equalizer APO 官方在线配置文档。"));
        _tips.SetToolTip(devices, S.T(
            "Launch Equalizer APO Device Selector as administrator to tick your speakers or headphones.",
            "Spustí výběr zařízení Equalizer APO jako správce pro zaškrtnutí sluchátek či reproduktorů.",
            "以管理员身份打开 Equalizer APO 设备选择器，勾选需要放大的耳机或扬声器。"));
        _tips.SetToolTip(close, S.T("Close the setup guide.", "Zavře návod k nastavení.", "关闭设置向导窗口。"));

        Controls.AddRange(new Control[] { docs, devices, close });
        AcceptButton = close;
        CancelButton = close;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiDraw.ApplyDwmChrome(this, UiTheme.CanvasBg);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _windowIcon?.Dispose();
        }
        base.Dispose(disposing);
    }

    private int AddStep(int number, int top, string title, string body, string state, bool ok)
    {
        var card = new RoundedCard
        {
            Bounds = new Rectangle(16, top, ClientSize.Width - 32, 102),
            FillColor = UiTheme.CardBg,
            BorderColor = UiTheme.Border,
        };

        var numBadge = new StepCircle(number, ok || state == null)
        {
            Bounds = new Rectangle(14, 14, 24, 24),
        };

        var head = new Label
        {
            Text = title,
            Bounds = new Rectangle(48, 15, 420, 24),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(9.5f, FontStyle.Bold),
        };

        var text = new Label
        {
            Text = body,
            Bounds = new Rectangle(48, 41, card.Width - 64, 54),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.CreateFont(8f),
        };

        card.Controls.AddRange(new Control[] { numBadge, head, text });

        if (state != null)
        {
            var badge = new BadgeLabel
            {
                Text = state,
                Bounds = new Rectangle(card.Width - 144, 14, 130, 24),
                PillBackColor = ok ? UiTheme.AccentTealSoft : UiTheme.WarnAmberSoft,
                PillForeColor = ok ? UiTheme.AccentTeal : UiTheme.WarnAmber,
            };
            card.Controls.Add(badge);
        }

        Controls.Add(card);
        return top + 110;
    }

    private sealed class StepCircle : Control
    {
        private readonly int _num;
        private readonly bool _accent;

        public StepCircle(int num, bool accent)
        {
            _num = num;
            _accent = accent;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint, true);
            Font = UiTheme.CreateFont(8.5f, FontStyle.Bold);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(UiTheme.CardBg);
            using var bg = new SolidBrush(_accent ? UiTheme.AccentBlueSoft : UiTheme.WarnAmberSoft);
            g.FillEllipse(bg, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            TextRenderer.DrawText(g, _num.ToString(), Font, ClientRectangle,
                _accent ? UiTheme.AccentBlue : UiTheme.WarnAmber,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
