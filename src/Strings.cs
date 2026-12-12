namespace ZesilovacAplikaci;

internal enum Lang { Chinese, English, Czech }

/// <summary>
/// 界面多语言翻译。各语言文本直接写在调用处，便于对照且不易遗漏。
/// 默认使用简体中文，可在设置中切换为英文或捷克语。
/// </summary>
internal static class S
{
    /// <summary>默认使用简体中文，可在设置中切换为英文或捷克语。</summary>
    public static Lang Current { get; set; } = Lang.Chinese;

    public static string T(string en, string cs, string zh) => Current switch
    {
        Lang.Czech => cs,
        Lang.English => en,
        _ => zh,
    };
}
