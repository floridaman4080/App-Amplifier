using System.Drawing;

namespace ZesilovacAplikaci;

/// <summary>现代化响度守护参数调节对话框。</summary>
internal sealed class WatchdogSettingsForm : Form
{
    private readonly NumericUpDown _ceiling = new();
    private readonly NumericUpDown _floor = new();
    private readonly NumericUpDown _attack = new();
    private readonly NumericUpDown _release = new();
    private readonly NumericUpDown _smoothness = new();
    private readonly Label _preview = new();
    private readonly Label _scope = new();
    private readonly ToolTip _tips = new()
    {
        AutoPopDelay = 15000,
        InitialDelay = 300,
        ReshowDelay = 150,
        ShowAlways = true,
    };
    private readonly Icon _windowIcon;

    public int CeilingPercent => (int)_ceiling.Value;
    public int FloorPercent => (int)_floor.Value;
    public int AttackMs => (int)_attack.Value;
    public int ReleaseMs => (int)_release.Value;
    public int SmoothnessPercent => (int)_smoothness.Value;

    public WatchdogSettingsForm(int ceilingPercent, int floorPercent, int attackMs,
                                int releaseMs, int smoothnessPercent)
    {
        Text = S.T("Loud sound watchdog", "Hlídač hlasitých zvuků", "响度守护设置");
        _windowIcon = AppIcons.CreateWindowIcon();
        Icon = _windowIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiTheme.CanvasBg;
        ClientSize = new Size(572, 576);
        Font = UiTheme.CreateFont(9f);

        int y = 14;
        y = AddCard(S.T("Loudness ceiling", "Strop hlasitosti", "响度上限"), _ceiling, 10, 120, ceilingPercent, "%", y,
            S.T("Decides how soon the watchdog kicks in. Anything louder than this limit gets pulled down.",
                "Určuje, jak brzy hlídač zabere. Zvuk hlasitější než tahle mez se stáhne.",
                "决定响度守护何时介入，超过此阈值的声音会被自动压低；数值越低越严格。"),
            S.T("Output loudness ceiling (10–120 %, default 100 %).\n" +
                "100 % means a boosted app never plays louder than an unboosted app at full level.\n" +
                "Lower values trigger earlier and keep only quiet sounds boosted.",
                "Strop výsledné hlasitosti (10–120 %, výchozí 100 %).\n" +
                "100 % znamená, že zesílená aplikace nikdy nepřekročí plnou původní hlasitost.\n" +
                "Nižší hodnoty zabírají dříve a plný boost nechají jen tichým zvukům.",
                "输出响度上限（范围 10%–120%，默认 100%）。\n" +
                "100% 表示即使应用被放大，最终输出也不会超过原满音量（防枪声/爆音）；\n" +
                "数值越低介入越早，仅轻声细节享受完整放大增益。"));

        y = AddCard(S.T("Lowest volume", "Nejnižší hlasitost", "最低音量下限"), _floor, 10, 100, floorPercent, "%", y,
            S.T("How far down the watchdog may pull. 100 % = boosted apps only; lower = watches all apps.",
                "Kam až smí hlídač stáhnout. 100 % = jen zesílené aplikace; níž = hlídá všechny.",
                "限制最多可压低到的音量。100% 仅回收额外增益；调低则同时守护未放大应用。"),
            S.T("Minimum gain floor the watchdog is allowed to duck down to (10–100 %, default 100 %).\n" +
                "At 100 % it only pulls back added boost and never lowers unboosted apps.\n" +
                "Below 100 % it also protects unboosted apps from sudden loud spikes.",
                "Nejnižší hlasitost, kam smí hlídač stáhnout (10–100 %, výchozí 100 %).\n" +
                "Při 100 % ubírá jen přidaný boost a nezesílené aplikace nechává být.\n" +
                "Pod 100 % hlídá i nezesílené aplikace proti náhlým špičkám.",
                "响度守护允许压低到的最低音量下限（范围 10%–100%，默认 100%）。\n" +
                "设为 100% 时仅回收超出的放大增益，绝不压低原始音量；\n" +
                "低于 100% 时会对所有应用（包括未放大应用）进行动态防爆音压限。"));

        y = AddCard(S.T("Attack", "Nájezd útlumu", "压限响应时间"), _attack, 1, 500, attackMs, "ms", y,
            S.T("How fast it grabs sharp sounds. Shorter catches peaks faster; below 16 ms is timer-bound.",
                "Jak rychle hlídač zabere. Kratší chytí ostré zvuky rychleji; pod 16 ms rozhoduje časovač.",
                "检测到强音后的压低速度。数值越小反应越快，低于 16 ms 受限于系统采样周期。"),
            S.T("How fast ducking reaches full attenuation when a loud sound hits (1–500 ms, default 100 ms).\n" +
                "Shorter catches sharp transients faster but may sound clicky; below 16 ms is limited by the WinForms timer (~15.6 ms).",
                "Jak rychle útlum plně nastoupí při hlasitém zvuku (1–500 ms, výchozí 100 ms).\n" +
                "Kratší chytí ostré špičky rychleji, ale může cvakat; pod 16 ms omezuje perioda časovače (~15,6 ms).",
                "检测到强音后音量完全压低到目标值所需的时间（范围 1–500 ms，默认 100 ms）。\n" +
                "数值越小越能瞬间压住突发尖锐爆音，但过短可能产生轻微咔嗒声；低于 16 ms 时受限于系统采样周期（约 15.6 ms）。"));

        y = AddCard(S.T("Release", "Návrat hlasitosti", "音量恢复时间"), _release, 100, 3000, releaseMs, "ms", y,
            S.T("How fast volume recovers after loud audio ends. Too short can sound pumpy.",
                "Jak rychle se hlasitost vrátí po odeznění hluku. Krátký čas může pumpovat.",
                "强音过后音量回升的速度。数值过短在密集音频下可能产生“抽吸”忽大忽小感。"),
            S.T("How fast gain returns to your slider setting after the loud sound ends (100–3000 ms, default 1000 ms).\n" +
                "Too short causes audible pumping/breathing; longer values sound smoother.",
                "Jak rychle se zesílení vrátí na nastavenou hodnotu po odeznění hluku (100–3000 ms, výchozí 1000 ms).\n" +
                "Příliš krátký čas způsobuje pumpování hlasitosti; delší zní přirozeněji.",
                "强音结束后音量回升至设定增益所需的时间（范围 100–3000 ms，默认 1000 ms，步进 50 ms）。\n" +
                "时间过短容易在连续音效中产生明显的忽大忽小“抽吸感”；时间较长则过渡更自然平滑。"));

        y = AddCard(S.T("Transition shape", "Plynulost přechodu", "过渡曲线平滑度"), _smoothness, 0, 100, smoothnessPercent, "%", y,
            S.T("Curve shape without changing duration: 0 % linear ramp, 100 % soft exponential.",
                "Tvar přechodu bez změny délky: 0 % rovnoměrná rampa, 100 % měkká exponenciála.",
                "控制音量变化曲线形状（不改总时长）：0% 为匀速线性，100% 为柔和指数平滑。"),
            S.T("Blends between linear ramp and exponential curve without changing Attack/Release times (0–100 %, default 100 %).\n" +
                "0 % = constant-speed linear ramp (hits target exactly on time, sharper corners).\n" +
                "100 % = smooth exponential curve (fast initial response, soft landing).",
                "Míchá lineární rampu a exponenciální křivku bez změny časů nájezdu a návratu (0–100 %, výchozí 100 %).\n" +
                "0 % = rovnoměrná lineární rampa (dojede přesně v čase, ostřejší zlomy).\n" +
                "100 % = měkká exponenciální křivka (rychlý rozjezd, plynulý dojezd).",
                "在匀速线性斜坡与指数平滑曲线之间混合，不改变响应/恢复总时长（范围 0%–100%，默认 100%）。\n" +
                "0% = 纯线性匀速过渡，准时到达但起止拐点较硬；\n" +
                "100% = 柔和的指数曲线，起速灵敏、收尾平滑自然。"));

        _release.Increment = 50;

        // 实时预览卡片
        var previewCard = new RoundedCard
        {
            Bounds = new Rectangle(16, y + 4, 540, 62),
            FillColor = UiTheme.AccentBlueSoft,
            BorderColor = Color.FromArgb(204, 222, 250),
        };
        _scope.SetBounds(14, 10, 512, 22);
        _scope.BackColor = UiTheme.AccentBlueSoft;
        _scope.Font = UiTheme.CreateFont(8.5f, FontStyle.Bold);

        _preview.SetBounds(14, 33, 512, 22);
        _preview.BackColor = UiTheme.AccentBlueSoft;
        _preview.ForeColor = UiTheme.TextSecondary;
        _preview.Font = UiTheme.CreateFont(8f);

        previewCard.Controls.AddRange(new Control[] { _scope, _preview });

        int btnY = y + 78;
        var reset = new ModernButton
        {
            Text = S.T("Defaults", "Výchozí", "恢复默认"),
            Variant = ButtonVariant.Secondary,
            Bounds = new Rectangle(16, btnY, 114, 34),
        };
        reset.Click += (_, _) =>
        {
            _ceiling.Value = 100; _floor.Value = 100;
            _attack.Value = 100; _release.Value = 1000; _smoothness.Value = 100;
        };

        var ok = new ModernButton
        {
            Text = S.T("OK", "OK", "确定"),
            Variant = ButtonVariant.Primary,
            DialogResult = DialogResult.OK,
            Bounds = new Rectangle(356, btnY, 96, 34),
        };
        var cancel = new ModernButton
        {
            Text = S.T("Cancel", "Zrušit", "取消"),
            Variant = ButtonVariant.Secondary,
            DialogResult = DialogResult.Cancel,
            Bounds = new Rectangle(460, btnY, 96, 34),
        };

        _tips.SetToolTip(_scope, S.T(
            "Live summary of whether the watchdog applies only to boosted apps or to every app in the mixer.",
            "Živý přehled, zda hlídač působí jen na zesílené aplikace, nebo na všechny.",
            "根据当前“最低音量下限”实时显示响度守护的作用范围。"));
        _tips.SetToolTip(_preview, S.T(
            "Calculated raw input level at which the watchdog starts pulling gain down for the example app.",
            "Vypočítaná úroveň vstupu, od které hlídač u ukázkové aplikace začne ubírat zesílení.",
            "根据当前“响度上限”实时计算的压限触发电平示例。"));
        _tips.SetToolTip(reset, S.T(
            "Restore all 5 watchdog parameters to recommended defaults (Ceiling 100 %, Floor 100 %, Attack 100 ms, Release 1000 ms, Smoothness 100 %).",
            "Vrátí všech 5 parametrů hlídače na doporučené výchozí hodnoty (100 %, 100 %, 100 ms, 1000 ms, 100 %).",
            "将以上 5 项参数一键恢复为推荐默认值（上限 100%、下限 100%、响应 100 ms、恢复 1000 ms、平滑度 100%）。"));
        _tips.SetToolTip(ok, S.T("Save and apply watchdog settings immediately.", "Uloží a ihned použije nastavení hlídače.", "保存并立即应用响度守护参数。"));
        _tips.SetToolTip(cancel, S.T("Close without saving changes.", "Zavře okno bez uložení změn.", "放弃本次修改并关闭窗口。"));

        Controls.AddRange(new Control[] { previewCard, ok, cancel, reset });
        AcceptButton = ok;
        CancelButton = cancel;

        _ceiling.ValueChanged += (_, _) => UpdatePreview();
        _floor.ValueChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiDraw.ApplyDwmChrome(this, UiTheme.CanvasBg);
    }

    private int AddCard(string caption, NumericUpDown box, int min, int max, int value,
                        string unit, int top, string help, string tooltip)
    {
        var card = new RoundedCard
        {
            Bounds = new Rectangle(16, top, 540, 82),
            FillColor = UiTheme.CardBg,
            BorderColor = UiTheme.Border,
        };

        var label = new Label
        {
            Text = caption,
            Bounds = new Rectangle(14, 10, 360, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(9.25f, FontStyle.Bold),
        };

        var helpLabel = new Label
        {
            Text = help,
            Bounds = new Rectangle(14, 34, 384, 42),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.CreateFont(7.8f),
        };

        box.SetBounds(408, 27, 80, 26);
        box.Minimum = min;
        box.Maximum = max;
        box.Value = Math.Clamp(value, min, max);
        box.TextAlign = HorizontalAlignment.Right;
        box.BorderStyle = BorderStyle.FixedSingle;

        var unitLabel = new Label
        {
            Text = unit,
            Bounds = new Rectangle(494, 30, 40, 22),
            BackColor = UiTheme.CardBg,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.CreateFont(8.5f, FontStyle.Bold),
        };

        _tips.SetToolTip(card, tooltip);
        _tips.SetToolTip(label, tooltip);
        _tips.SetToolTip(box, tooltip);
        _tips.SetToolTip(unitLabel, tooltip);
        _tips.SetToolTip(helpLabel, tooltip);

        card.Controls.AddRange(new Control[] { label, helpLabel, box, unitLabel });
        Controls.Add(card);
        return top + 90;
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

    private void UpdatePreview()
    {
        bool everything = _floor.Value < 100;
        _scope.Text = everything
            ? S.T("Watches every app in the mixer, boosted or not.",
                  "Hlídá všechny aplikace ve směšovači, i nezesílené.",
                  "将守护混音器中的所有应用（包括未放大的应用）。")
            : S.T("Watches boosted apps only — takes back boost, never goes below 100 %.",
                  "Hlídá jen zesílené aplikace — ubírá boost, ale nejde pod 100 %.",
                  "仅守护已放大的应用 — 只回收额外增益，绝不低于 100%。");
        _scope.ForeColor = everything ? UiTheme.WarnAmber : UiTheme.AccentTeal;

        double ceiling = (double)_ceiling.Value / 100.0;
        double gain = everything ? 1.0 : 1.5;
        double triggerPeak = Math.Min(1.0, ceiling / gain);
        double db = 20.0 * Math.Log10(Math.Max(triggerPeak, 1e-6));

        string subject = everything
            ? S.T("app at 100 %", "aplikace na 100 %", "100% 音量应用")
            : S.T("app at 150 %", "aplikace na 150 %", "150% 增益应用");

        _preview.Text = S.T(
            FormattableString.Invariant(
                $"Example: {subject} → ducks above level {triggerPeak:0.00} ({db:0.0} dBFS)."),
            FormattableString.Invariant(
                $"Příklad: {subject} → zabere od úrovně {triggerPeak:0.00} ({db:0.0} dBFS)."),
            FormattableString.Invariant(
                $"示例：{subject} → 电平达到 {triggerPeak:0.00} ({db:0.0} dBFS) 时触发压限。"));
    }
}
