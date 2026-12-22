using System.Drawing;
using System.Drawing.Drawing2D;

namespace ZesilovacAplikaci;

/// <summary>
/// 现代化 Fluent 风格配色与字体规范，呼应应用图标的深海蓝与翠青绿配色。
/// </summary>
internal static class UiTheme
{
    public static readonly Color CanvasBg = Color.FromArgb(243, 245, 249);
    public static readonly Color HeaderBg = Color.FromArgb(255, 255, 255);
    public static readonly Color CardBg = Color.FromArgb(255, 255, 255);
    public static readonly Color CardHoverBg = Color.FromArgb(249, 251, 255);
    public static readonly Color SurfaceSubtle = Color.FromArgb(238, 242, 248);

    public static readonly Color Border = Color.FromArgb(224, 230, 240);
    public static readonly Color BorderHover = Color.FromArgb(190, 204, 224);
    public static readonly Color Divider = Color.FromArgb(232, 236, 244);

    public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);
    public static readonly Color TextSecondary = Color.FromArgb(71, 85, 105);
    public static readonly Color TextMuted = Color.FromArgb(110, 124, 145);

    public static readonly Color AccentBlue = Color.FromArgb(29, 91, 214);
    public static readonly Color AccentBlueHover = Color.FromArgb(22, 74, 184);
    public static readonly Color AccentBlueSoft = Color.FromArgb(234, 242, 255);

    public static readonly Color AccentTeal = Color.FromArgb(16, 152, 118);
    public static readonly Color AccentTealHover = Color.FromArgb(13, 130, 100);
    public static readonly Color AccentTealSoft = Color.FromArgb(230, 248, 242);

    public static readonly Color WarnAmber = Color.FromArgb(217, 119, 6);
    public static readonly Color WarnAmberSoft = Color.FromArgb(254, 243, 199);

    public static readonly Color DangerRed = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerRedHover = Color.FromArgb(185, 28, 28);
    public static readonly Color DangerRedSoft = Color.FromArgb(254, 226, 226);

    public const string FontFamilyName = "Microsoft YaHei UI";

    public static Font CreateFont(float size, FontStyle style = FontStyle.Regular) =>
        new(FontFamilyName, size, style);
}

/// <summary>通用抗锯齿圆角绘制与 Windows 11 DWM 标题栏融合工具。</summary>
internal static class UiDraw
{
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRoundedRect(Graphics g, Brush brush, RectangleF r, float radius)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = RoundedRect(r, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRect(Graphics g, Pen pen, RectangleF r, float radius)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = RoundedRect(r, radius);
        g.DrawPath(pen, path);
    }

    /// <summary>在 Windows 11 上将原生标题栏与窗口背景色融为一体；旧版 Windows 自动忽略。</summary>
    public static void ApplyDwmChrome(Form form, Color captionColor)
    {
        if (form == null || !form.IsHandleCreated) return;
        try
        {
            int colorRef = captionColor.R | (captionColor.G << 8) | (captionColor.B << 16);
            NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_CAPTION_COLOR,
                ref colorRef, sizeof(int));
            int textRef = UiTheme.TextPrimary.R | (UiTheme.TextPrimary.G << 8) | (UiTheme.TextPrimary.B << 16);
            NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_TEXT_COLOR,
                ref textRef, sizeof(int));
        }
        catch { }
    }
}

/// <summary>启用双缓冲的 FlowLayoutPanel，消除窗口唤起与滚动时的列表闪烁。</summary>
internal sealed class BufferedFlowLayoutPanel : FlowLayoutPanel
{
    public BufferedFlowLayoutPanel()
    {
        DoubleBuffered = true;
    }
}

/// <summary>圆角白色卡片容器，用于承载设置区与步骤内容。</summary>
internal sealed class RoundedCard : Panel
{
    public int Radius { get; set; } = 10;
    public Color FillColor { get; set; } = UiTheme.CardBg;
    public Color BorderColor { get; set; } = UiTheme.Border;

    public RoundedCard()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.CanvasBg;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? UiTheme.CanvasBg))
            g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var fill = new SolidBrush(FillColor);
        using var pen = new Pen(BorderColor, 1f);
        UiDraw.FillRoundedRect(g, fill, rect, Radius);
        UiDraw.DrawRoundedRect(g, pen, rect, Radius);
    }
}

/// <summary>圆角状态胶囊徽章（如 APO 已就绪 / 比例模式 / 快捷键状态）。</summary>
internal sealed class BadgeLabel : Control
{
    private Color _pillBg = UiTheme.AccentTealSoft;
    private Color _pillFg = UiTheme.AccentTeal;
    private bool _showDot = true;

    public Color PillBackColor
    {
        get => _pillBg;
        set { _pillBg = value; Invalidate(); }
    }

    public Color PillForeColor
    {
        get => _pillFg;
        set { _pillFg = value; Invalidate(); }
    }

    public bool ShowDot
    {
        get => _showDot;
        set { _showDot = value; Invalidate(); }
    }

    public BadgeLabel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 24;
        Font = UiTheme.CreateFont(8.25f, FontStyle.Bold);
    }

    public override string Text
    {
        get => base.Text;
        set { base.Text = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? UiTheme.HeaderBg))
            g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var pillBrush = new SolidBrush(_pillBg);
        UiDraw.FillRoundedRect(g, pillBrush, rect, (Height - 1f) / 2f);

        int textLeft = 10;
        if (_showDot)
        {
            using var dotBrush = new SolidBrush(_pillFg);
            g.FillEllipse(dotBrush, 9, (Height - 6) / 2f, 6, 6);
            textLeft = 20;
        }

        var textRect = new Rectangle(textLeft, 0, Math.Max(1, Width - textLeft - 8), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, _pillFg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>现代 Windows 11 风格滑动开关，API 兼容 CheckBox（Checked / CheckedChanged）。</summary>
internal sealed class ToggleSwitch : Control
{
    private bool _checked;
    private bool _hovered;

    public event EventHandler CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Height = 24;
        TabStop = true;
    }

    public override string Text
    {
        get => base.Text;
        set { base.Text = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? UiTheme.CardBg))
            g.FillRectangle(bg, ClientRectangle);

        const float trackW = 34f;
        const float trackH = 18f;
        float trackY = (Height - trackH) / 2f;
        var track = new RectangleF(1f, trackY, trackW, trackH);

        Color trackColor = !Enabled ? Color.FromArgb(215, 221, 230)
            : _checked ? (_hovered ? UiTheme.AccentTealHover : UiTheme.AccentTeal)
                       : (_hovered ? Color.FromArgb(182, 193, 210) : Color.FromArgb(202, 211, 224));

        using (var tb = new SolidBrush(trackColor))
            UiDraw.FillRoundedRect(g, tb, track, trackH / 2f);

        float knobSize = 12f;
        float knobX = _checked ? track.Right - knobSize - 3f : track.X + 3f;
        float knobY = track.Y + (trackH - knobSize) / 2f;
        using (var kb = new SolidBrush(Color.White))
            g.FillEllipse(kb, knobX, knobY, knobSize, knobSize);

        if (Focused)
        {
            using var fp = new Pen(Color.FromArgb(120, UiTheme.AccentBlue), 1f);
            UiDraw.DrawRoundedRect(g, fp, RectangleF.Inflate(track, 1.5f, 1.5f), (trackH + 3f) / 2f);
        }

        var textRect = new Rectangle(42, 0, Math.Max(1, Width - 42), Height);
        var textColor = Enabled ? UiTheme.TextPrimary : UiTheme.TextMuted;
        TextRenderer.DrawText(g, Text, Font, textRect, textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
        {
            Focus();
            Checked = !Checked;
        }
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter && Enabled)
        {
            Checked = !Checked;
            e.Handled = true;
        }
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

internal enum ButtonVariant { Secondary, Primary, Success, Danger, Pill }

/// <summary>圆角扁平现代按钮，支持多种视觉语义样式与平滑悬停态。</summary>
internal sealed class ModernButton : Button
{
    private ButtonVariant _variant = ButtonVariant.Secondary;
    private bool _hovered;
    private bool _pressed;
    private int _radius = 8;

    public ButtonVariant Variant
    {
        get => _variant;
        set { _variant = value; Invalidate(); }
    }

    public int Radius
    {
        get => _radius;
        set { _radius = value; Invalidate(); }
    }

    public Color? CustomFill { get; set; }
    public Color? CustomFore { get; set; }

    public ModernButton()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Height = 30;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? UiTheme.CardBg))
            g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float r = _variant == ButtonVariant.Pill ? (Height - 1f) / 2f : _radius;

        Color fill, border, fore;
        if (!Enabled)
        {
            fill = Color.FromArgb(241, 245, 249);
            border = Color.FromArgb(226, 232, 240);
            fore = Color.FromArgb(156, 163, 175);
        }
        else if (CustomFill.HasValue)
        {
            fill = CustomFill.Value;
            if (_pressed) fill = ControlPaint.Dark(fill, 0.08f);
            else if (_hovered) fill = ControlPaint.Dark(fill, 0.04f);
            border = Color.Transparent;
            fore = CustomFore ?? UiTheme.TextPrimary;
        }
        else
        {
            switch (_variant)
            {
                case ButtonVariant.Primary:
                    fill = _pressed ? Color.FromArgb(18, 60, 152)
                         : _hovered ? UiTheme.AccentBlueHover : UiTheme.AccentBlue;
                    border = fill;
                    fore = Color.White;
                    break;
                case ButtonVariant.Success:
                    fill = _pressed ? Color.FromArgb(10, 110, 84)
                         : _hovered ? UiTheme.AccentTealHover : UiTheme.AccentTeal;
                    border = fill;
                    fore = Color.White;
                    break;
                case ButtonVariant.Danger:
                    fill = _pressed ? UiTheme.DangerRedHover
                         : _hovered ? UiTheme.DangerRed : Color.FromArgb(255, 245, 245);
                    border = _hovered || _pressed ? fill : Color.FromArgb(248, 196, 196);
                    fore = _hovered || _pressed ? Color.White : UiTheme.DangerRed;
                    break;
                case ButtonVariant.Pill:
                    fill = _pressed ? Color.FromArgb(224, 231, 241)
                         : _hovered ? Color.FromArgb(234, 240, 249) : UiTheme.SurfaceSubtle;
                    border = _hovered ? UiTheme.BorderHover : Color.Transparent;
                    fore = UiTheme.TextPrimary;
                    break;
                default:
                    fill = _pressed ? Color.FromArgb(232, 238, 247)
                         : _hovered ? Color.FromArgb(244, 247, 252) : Color.White;
                    border = _hovered ? UiTheme.BorderHover : UiTheme.Border;
                    fore = UiTheme.TextPrimary;
                    break;
            }
        }

        using (var fb = new SolidBrush(fill))
            UiDraw.FillRoundedRect(g, fb, rect, r);

        if (border != Color.Transparent)
        {
            using var bp = new Pen(border, 1f);
            UiDraw.DrawRoundedRect(g, bp, rect, r);
        }

        if (Focused && Enabled)
        {
            using var fp = new Pen(Color.FromArgb(110, UiTheme.AccentBlue), 1.2f);
            UiDraw.DrawRoundedRect(g, fp, RectangleF.Inflate(rect, -1.5f, -1.5f), Math.Max(2f, r - 1.5f));
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
}

/// <summary>现代分段胶囊选项卡控件（用于底部设置区分组切换）。</summary>
internal sealed class SegmentedTabs : Control
{
    private string[] _tabs = Array.Empty<string>();
    private int _selectedIndex;
    private int _hoverIndex = -1;
    private Font _boldFont;

    public event EventHandler SelectedIndexChanged;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_tabs.Length == 0) return;
            int clamped = Math.Clamp(value, 0, _tabs.Length - 1);
            if (clamped == _selectedIndex) return;
            _selectedIndex = clamped;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public SegmentedTabs()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Height = 32;
        Font = UiTheme.CreateFont(8.75f, FontStyle.Regular);
    }

    public void SetTabs(params string[] labels)
    {
        _tabs = labels ?? Array.Empty<string>();
        if (_selectedIndex >= _tabs.Length) _selectedIndex = 0;
        Invalidate();
    }

    private RectangleF TabRect(int i)
    {
        float pad = 3f;
        float w = (Width - pad * 2f) / Math.Max(1, _tabs.Length);
        return new RectangleF(pad + i * w, pad, w, Height - pad * 2f);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? UiTheme.CanvasBg))
            g.FillRectangle(bg, ClientRectangle);

        var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var track = new SolidBrush(UiTheme.SurfaceSubtle))
            UiDraw.FillRoundedRect(g, track, outer, 9f);

        if (_tabs.Length == 0) return;

        _boldFont ??= new Font(Font, FontStyle.Bold);
        for (int i = 0; i < _tabs.Length; i++)
        {
            var r = TabRect(i);
            bool sel = i == _selectedIndex;
            if (sel)
            {
                using var selBrush = new SolidBrush(Color.White);
                using var selPen = new Pen(Color.FromArgb(215, 223, 236), 1f);
                UiDraw.FillRoundedRect(g, selBrush, r, 7f);
                UiDraw.DrawRoundedRect(g, selPen, r, 7f);
            }
            else if (i == _hoverIndex)
            {
                using var hb = new SolidBrush(Color.FromArgb(140, 255, 255, 255));
                UiDraw.FillRoundedRect(g, hb, r, 7f);
            }

            TextRenderer.DrawText(g, _tabs[i], sel ? _boldFont : Font, Rectangle.Round(r),
                sel ? UiTheme.AccentBlue : UiTheme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _boldFont?.Dispose();
        _boldFont = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _boldFont?.Dispose();
            _boldFont = null;
        }
        base.Dispose(disposing);
    }

    private int HitTest(int x)
    {
        if (_tabs.Length == 0) return -1;
        for (int i = 0; i < _tabs.Length; i++)
        {
            var r = TabRect(i);
            if (x >= r.Left && x <= r.Right) return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = HitTest(e.X);
        if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex != -1) { _hoverIndex = -1; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int idx = HitTest(e.X);
        if (idx >= 0) SelectedIndex = idx;
    }
}

/// <summary>
/// 现代化快捷键录制输入框：点击后按下任意组合键即可录制，按 Esc 取消，按 Backspace/Delete 清除。
/// </summary>
internal sealed class HotkeyRecorderBox : Control
{
    private HotkeySpec _hotkey = HotkeySpec.Empty;
    private bool _recording;
    private bool _hovered;

    public event EventHandler HotkeyChanged;

    public HotkeySpec Hotkey
    {
        get => _hotkey;
        set
        {
            if (_hotkey == value) return;
            _hotkey = value;
            Invalidate();
        }
    }

    public HotkeyRecorderBox()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Height = 30;
        TabStop = true;
        Font = UiTheme.CreateFont(9f, FontStyle.Bold);
    }

    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? UiTheme.CardBg))
            g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill = _recording ? UiTheme.AccentBlueSoft
                   : _hovered ? UiTheme.CardHoverBg : Color.White;
        Color border = _recording ? UiTheme.AccentBlue
                     : _hovered ? UiTheme.BorderHover : UiTheme.Border;

        using (var fb = new SolidBrush(fill))
            UiDraw.FillRoundedRect(g, fb, rect, 8f);
        using (var bp = new Pen(border, _recording ? 1.6f : 1f))
            UiDraw.DrawRoundedRect(g, bp, rect, 8f);

        string display = _recording
            ? S.T("Press shortcut… (Esc to cancel)", "Stiskni zkratku… (Esc zrušit)", "请按下组合键…（Esc 取消）")
            : _hotkey.Format();

        Color fg = _recording ? UiTheme.AccentBlue
                 : _hotkey.IsEmpty ? UiTheme.TextMuted : UiTheme.TextPrimary;

        TextRenderer.DrawText(g, display, Font, Rectangle.Inflate(ClientRectangle, -8, 0), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _recording = true;
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        if (_recording) { _recording = false; Invalidate(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!_recording)
        {
            if (e.KeyCode is Keys.Enter or Keys.Space)
            {
                _recording = true;
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            return;
        }

        e.Handled = true;
        e.SuppressKeyPress = true;

        var keyCode = e.KeyCode;
        if (keyCode == Keys.Escape)
        {
            _recording = false;
            Invalidate();
            return;
        }

        if (keyCode is Keys.Back or Keys.Delete && e.Modifiers == Keys.None)
        {
            _recording = false;
            _hotkey = HotkeySpec.Empty;
            Invalidate();
            HotkeyChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (HotkeySpec.IsModifierKey(keyCode)) return;

        uint mods = 0;
        if (e.Control) mods |= NativeMethods.MOD_CONTROL;
        if (e.Alt) mods |= NativeMethods.MOD_ALT;
        if (e.Shift) mods |= NativeMethods.MOD_SHIFT;

        if (!HotkeySpec.IsValid(mods, keyCode)) return;

        _recording = false;
        _hotkey = new HotkeySpec(mods, keyCode);
        Invalidate();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }
}
