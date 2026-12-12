using System.Drawing;

namespace ZesilovacAplikaci;

/// <summary>
/// Navod, co je potreba nastavit, aby zesilovani nad 100 % vubec fungovalo.
/// Krok se zarizenim se neda udelat za uzivatele: vyber vystupu bezi v
/// samostatnem nastroji s pravy spravce a nikdo jiny nez uzivatel nevi, ktera
/// sluchatka nebo reproduktory chce zesilovat.
/// </summary>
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
        ClientSize = new Size(560, 492);
        Font = new Font("Microsoft YaHei UI", 9f);

        int y = 14;

        y = AddStep(1, y,
            S.T("Install Equalizer APO", "Nainstaluj Equalizer APO", "安装 Equalizer APO"),
            S.T("The amplifier gets above 100 % through Equalizer APO, which sits directly in the " +
                "Windows audio engine — so the boost costs no extra latency. Without it the app only " +
                "turns other apps down and you have to raise the master volume yourself.",
                "Nad 100 % se aplikace dostane přes Equalizer APO, které sedí přímo v audio enginu " +
                "Windows — zesílení tak nestojí žádnou latenci navíc. Bez něj umí aplikace jen " +
                "ztlumit ostatní a rozdíl si musíš přidat hlavní hlasitostí sám.",
                "本程序通过直接嵌入 Windows 音频引擎的 Equalizer APO 实现超过 100% 的音量放大，不会引入额外延迟。" +
                "如果未安装 Equalizer APO，本程序只能压低其他应用的音量，您需要手动调高系统主音量来补足差值。"),
            _preamp.IsAvailable
                ? S.T("Installed.", "Nainstalováno.", "已安装")
                : S.T("Not found — download first.",
                      "Nenalezeno — nejprve stáhni.",
                      "未找到（请先点击下载）"),
            _preamp.IsAvailable);

        y = AddStep(2, y,
            S.T("Tick your output device", "Zaškrtni svůj výstup", "勾选需要放大的输出设备"),
            S.T("In the Device selector tick exactly the headphones or speakers you want amplified — " +
                "and only those. Equalizer APO does nothing on devices that are not ticked. " +
                "The tool needs administrator rights and Windows will ask for confirmation; " +
                "after ticking a device you have to unplug and replug it or restart Windows.",
                "Ve vybírači zařízení zaškrtni přesně ta sluchátka nebo reproduktory, které chceš " +
                "zesilovat — a jen ty. Na nezaškrtnutých zařízeních Equalizer APO nedělá nic. " +
                "Nástroj potřebuje práva správce a Windows se zeptají na potvrzení; po zaškrtnutí " +
                "zařízení ho odpoj a znovu připoj, nebo restartuj Windows.",
                "在“选择音频设备”中，仅勾选您希望放大的耳机或扬声器。未勾选的设备不会受 Equalizer APO 影响。" +
                "该工具需要管理员权限，Windows 会弹出确认提示；勾选完成后，请重新插拔该设备或重启电脑以使配置生效。"),
            null, false);

        y = AddStep(3, y,
            S.T("Hook the amplifier into the config", "Zapoj zesilovač do konfigurace", "将本程序接入 Equalizer APO 配置"),
            S.T("The app adds a single Include line to config.txt and keeps its own preamp in a " +
                "separate file. Your own EQ and preamp stay untouched, and config.txt is backed up " +
                "first. The Remove button at the bottom of the main window undoes it.",
                "Aplikace přidá do config.txt jediný řádek Include a svůj preamp si drží ve vlastním " +
                "souboru. Tvůj vlastní EQ i preamp zůstávají netknuté a config.txt se předtím zálohuje. " +
                "Tlačítko Odebrat v hlavním okně to zase vrátí.",
                "程序会在 config.txt 中添加一行 Include 指令，并将自身的前置放大参数保存在独立文件中。" +
                "您原有的均衡器与前置放大配置均不会被覆盖，且修改前会自动备份 config.txt。随时可通过主窗口底部的“移除”按钮撤销。"),
            _preamp.IsIncluded
                ? S.T("Hooked up.", "Zapojeno.", "已接入")
                : S.T("Not hooked up — click Set up.",
                      "Nezapojeno — klikni na Nastavit.",
                      "尚未接入（请点击一键配置）"),
            _preamp.IsIncluded);

        y = AddStep(4, y,
            S.T("Instant apply in the editor", "Okamžité uložení v editoru", "在编辑器中启用即时生效模式"),
            S.T("Instant mode makes the Equalizer APO editor apply and save every change as you type, " +
                "instead of waiting for a manual save. The Set up button turns it on for you. " +
                "If the editor is open while you do that, close it first — it rewrites the setting " +
                "on exit.",
                "Okamžitý režim způsobí, že editor Equalizer APO ukládá a promítá každou změnu hned " +
                "při psaní, místo čekání na ruční uložení. Tlačítko Nastavit ho zapne za tebe. " +
                "Pokud je přitom editor otevřený, nejdřív ho zavři — při ukončení si nastavení " +
                "přepíše podle sebe.",
                "启用即时生效模式（Instant mode）后，Equalizer APO 编辑器会在修改时自动保存并立即生效，无需手动保存。" +
                "点击主界面的“一键配置”会自动为您开启该选项；操作前请先关闭正在运行的编辑器，以免退出时覆盖该设置。"),
            PreampBackend.EditorInstantMode
                ? S.T("On.", "Zapnuto.", "已开启")
                : S.T("Off.", "Vypnuto.", "未开启"),
            PreampBackend.EditorInstantMode);

        AddStep(5, y,
            S.T("Then just use the sliders", "Pak už jen táhni za slidery", "拖动滑块即可自由调节音量"),
            S.T("Each app has its own gain. Above 100 % the app writes the difference as device " +
                "headroom and pulls every session down by the same amount, so only the boosted app " +
                "gets louder. The loudness watchdog then keeps sudden loud sounds from using that " +
                "boost — and its per-app strength column lets you turn it down where it gets in the way.",
                "Každá aplikace má vlastní zesílení. Nad 100 % si aplikace dopíše rozdíl jako rezervu " +
                "zařízení a o stejně tolik stáhne všechny session, takže hlasitěji je jen ta zesílená. " +
                "Hlídač hlasitých zvuků pak nepustí náhlé rány přes strop — a sloupec síly u každé " +
                "aplikace dovolí ubrat mu tam, kde překáží.",
                "每个应用程序都拥有独立的增益滑块。超过 100% 时，程序会将差值写入设备余量，并等比例下调其他会话音量，从而只放大目标应用。" +
                "响度守护会自动压制突发的尖锐大音量；您还可以在每行右侧单独调整该应用的响度守护强度。"),
            null, false);

        var close = new Button
        {
            Text = S.T("Close", "Zavřít", "关闭"),
            DialogResult = DialogResult.OK,
            Bounds = new Rectangle(464, ClientSize.Height - 38, 80, 26),
        };

        var docs = new Button
        {
            Text = S.T("Online documentation", "Dokumentace online", "在线文档"),
            Bounds = new Rectangle(14, ClientSize.Height - 38, 160, 26),
        };
        docs.Click += (_, _) => MainForm.OpenUrl(PreampBackend.DocsUrl);

        var devices = new Button
        {
            Text = S.T("Device selector…", "Vybrat zařízení…", "选择音频设备…"),
            Bounds = new Rectangle(182, ClientSize.Height - 38, 140, 26),
            Enabled = _preamp.IsAvailable,
        };
        devices.Click += (_, _) =>
        {
            if (!_preamp.LaunchDeviceSelector(out string problem))
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _windowIcon?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>绘制单个步骤并返回下一步的垂直起始坐标。</summary>
    private int AddStep(int number, int top, string title, string body, string state, bool ok)
    {
        var head = new Label
        {
            Text = number + ". " + title,
            Bounds = new Rectangle(14, top, 340, 20),
            Font = new Font(Font, FontStyle.Bold),
        };

        var text = new Label
        {
            Text = body,
            Bounds = new Rectangle(28, top + 22, 516, 62),
            ForeColor = Color.FromArgb(90, 90, 90),
            Font = new Font("Microsoft YaHei UI", 8.25f),
        };

        Controls.Add(head);
        Controls.Add(text);

        if (state != null)
        {
            Controls.Add(new Label
            {
                Text = state,
                Bounds = new Rectangle(356, top, 190, 20),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = ok ? Color.FromArgb(40, 130, 70) : Color.FromArgb(190, 110, 20),
                Font = new Font("Microsoft YaHei UI", 8.25f, FontStyle.Bold),
            });
        }

        return top + 88;
    }
}
