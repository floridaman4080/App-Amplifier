using System.Drawing;

namespace ZesilovacAplikaci;

/// <summary>Doladeni hlidace hlasitych zvuku.</summary>
internal sealed class WatchdogSettingsForm : Form
{
    private readonly NumericUpDown _ceiling = new();
    private readonly NumericUpDown _floor = new();
    private readonly NumericUpDown _attack = new();
    private readonly NumericUpDown _release = new();
    private readonly NumericUpDown _smoothness = new();
    private readonly Label _preview = new();
    private readonly Label _scope = new();

    public int CeilingPercent => (int)_ceiling.Value;
    public int FloorPercent => (int)_floor.Value;
    public int AttackMs => (int)_attack.Value;
    public int ReleaseMs => (int)_release.Value;
    public int SmoothnessPercent => (int)_smoothness.Value;

    public WatchdogSettingsForm(int ceilingPercent, int floorPercent, int attackMs,
                                int releaseMs, int smoothnessPercent)
    {
        Text = S.T("Loud sound watchdog", "Hlídač hlasitých zvuků", "响度守护设置");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(468, 434);
        Font = new Font("Microsoft YaHei UI", 9f);

        Add(S.T("Loudness ceiling", "Strop hlasitosti", "响度上限"), _ceiling, 10, 120, ceilingPercent, "%", 14,
            S.T("Decides how soon the watchdog kicks in. Anything louder than this\n" +
                "limit gets pulled down. Lower = stricter, only quiet sounds keep full gain.",
                "Určuje, jak brzy hlídač zabere. Zvuk hlasitější než tahle mez\n" +
                "se stáhne. Níž = přísnější, plná hlasitost zůstane jen tichým zvukům.",
                "决定响度守护何时介入，超过此阈值的声音会被自动压低。\n" +
                "数值越低越严格，仅较轻的声音会保持完整增益。"));

        Add(S.T("Lowest volume", "Nejnižší hlasitost", "最低音量下限"), _floor, 10, 100, floorPercent, "%", 82,
            S.T("How far down the watchdog may pull. 100 % = never below the original\n" +
                "volume, so it only watches boosted apps. Lower = watches all of them.",
                "Kam až smí hlídač stáhnout. 100 % = nikdy pod původní hlasitost,\n" +
                "takže hlídá jen zesílené aplikace. Níž = hlídá i nezesílené.",
                "限制响度守护最多可将音量压低到多少。100% 表示绝不低于原始音量，\n" +
                "仅守护已放大的应用；调低则同时对未放大的应用生效。"));

        Add(S.T("Attack", "Nájezd útlumu", "压限响应时间"), _attack, 1, 500, attackMs, "ms", 150,
            S.T("How fast it grabs. Shorter catches sharp sounds too, but can be\n" +
                "heard as a click. Below 16 ms the sampling period decides anyway.",
                "Jak rychle hlídač zabere. Kratší chytí i ostré zvuky, ale může být\n" +
                "slyšet jako cvaknutí. Pod 16 ms už rozhoduje perioda vzorkování.",
                "音量压低的速度。数值越小越能快速压住突发爆音，但过短可能听出\n" +
                "轻微咔嗒声；低于 16 ms 时受限于采样周期。"));

        Add(S.T("Release", "Návrat hlasitosti", "音量恢复时间"), _release, 100, 3000, releaseMs, "ms", 218,
            S.T("How fast the volume comes back. A short release pumps on dense\n" +
                "material — the volume breathes up and down.",
                "Jak rychle se hlasitost vrátí. Krátký návrat u hutné zvukové\n" +
                "kulisy pumpuje - hlasitost dýchá nahoru a dolů.",
                "强音过后音量回升的速度。数值过短时，在密集音频场景下可能出现\n" +
                "明显的“抽吸”忽大忽小感。"));

        Add(S.T("Transition shape", "Plynulost přechodu", "过渡曲线平滑度"), _smoothness, 0, 100, smoothnessPercent, "%", 286,
            S.T("The shape of the transition, not its length. 0 % = even ramp, arrives\n" +
                "exactly on time. 100 % = soft exponential attack and decay.",
                "Tvar přechodu, ne jeho délka. 0 % = rovnoměrná rampa, dojede přesně\n" +
                "v zadaném čase. 100 % = měkký exponenciální náběh i doběh.",
                "控制音量变化的曲线形状（不改变时长）。0% 为匀速线性过渡，准时到达；\n" +
                "100% 为柔和的指数级平滑起落。"));

        _release.Increment = 50;

        // posledni napoveda konci na 286 + 26 + 34 = 346, takze az odtud
        var separator = new Label
        {
            BorderStyle = BorderStyle.Fixed3D,
            Bounds = new Rectangle(16, 352, 436, 2),
        };

        _scope.SetBounds(16, 362, 436, 18);
        _scope.Font = new Font("Microsoft YaHei UI", 8.25f, FontStyle.Bold);

        _preview.SetBounds(16, 382, 436, 18);
        _preview.ForeColor = Color.FromArgb(90, 90, 90);
        _preview.Font = new Font("Microsoft YaHei UI", 8.25f);

        var ok = new Button
        {
            Text = S.T("OK", "OK", "确定"),
            DialogResult = DialogResult.OK,
            Left = 292, Top = 404, Width = 80,
        };
        var cancel = new Button
        {
            Text = S.T("Cancel", "Zrušit", "取消"),
            DialogResult = DialogResult.Cancel,
            Left = 378, Top = 404, Width = 80,
        };
        var reset = new Button
        {
            Text = S.T("Defaults", "Výchozí", "恢复默认"),
            Left = 16, Top = 404, Width = 88,
        };
        reset.Click += (_, _) =>
        {
            _ceiling.Value = 100; _floor.Value = 100;
            _attack.Value = 100; _release.Value = 1000; _smoothness.Value = 100;
        };

        Controls.AddRange(new Control[] { separator, _scope, _preview, ok, cancel, reset });
        AcceptButton = ok;
        CancelButton = cancel;

        _ceiling.ValueChanged += (_, _) => UpdatePreview();
        _floor.ValueChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    private void Add(string caption, NumericUpDown box, int min, int max, int value,
                     string unit, int top, string help)
    {
        var label = new Label { Text = caption, Left = 16, Top = top + 2, Width = 120 };
        box.SetBounds(140, top, 70, 24);
        box.Minimum = min;
        box.Maximum = max;
        box.Value = Math.Clamp(value, min, max);
        box.TextAlign = HorizontalAlignment.Right;
        var unitLabel = new Label { Text = unit, Left = 216, Top = top + 2, Width = 30 };
        var helpLabel = new Label
        {
            Text = help,
            Left = 16,
            Top = top + 26,
            Width = 436,
            Height = 34,
            ForeColor = Color.FromArgb(110, 110, 110),
            Font = new Font("Microsoft YaHei UI", 8f),
        };
        Controls.AddRange(new Control[] { label, box, unitLabel, helpLabel });
    }

    private void UpdatePreview()
    {
        bool everything = _floor.Value < 100;
        _scope.Text = everything
            ? S.T("Watches every app in the mixer, boosted or not.",
                  "Hlídá všechny aplikace ve směšovači, i nezesílené.",
                  "将守护混音器中的所有应用（包括未放大的应用）。")
            : S.T("Watches boosted apps only — it takes back boost but never goes below 100 %.",
                  "Hlídá jen zesílené aplikace — ubírá boost, ale nejde pod 100 %.",
                  "仅守护已放大的应用 — 只回收额外增益，绝不低于 100%。");
        _scope.ForeColor = everything ? Color.FromArgb(180, 100, 15) : Color.FromArgb(40, 110, 60);

        // Od jake hlasitosti zvuku uz hlidac zacne ubirat. U zesilene aplikace
        // se boost pricita, u nezesilene se prah rovna primo stropu.
        double ceiling = (double)_ceiling.Value / 100.0;
        double gain = everything ? 1.0 : 1.5;
        double triggerPeak = Math.Min(1.0, ceiling / gain);
        double db = 20.0 * Math.Log10(Math.Max(triggerPeak, 1e-6));

        string subject = everything
            ? S.T("an app at 100 %", "aplikace na 100 %", "音量 100% 的应用")
            : S.T("an app at 150 %", "aplikace na 150 %", "增益 150% 的应用");

        _preview.Text = S.T(
            FormattableString.Invariant(
                $"Example: {subject} → the watchdog starts pulling from level {triggerPeak:0.00} ({db:0.0} dBFS)."),
            FormattableString.Invariant(
                $"Příklad: {subject} → hlídač zabere od hlasitosti {triggerPeak:0.00} ({db:0.0} dBFS)."),
            FormattableString.Invariant(
                $"示例：{subject} → 当电平达到 {triggerPeak:0.00} ({db:0.0} dBFS) 时开始自动压限。"));
    }
}
