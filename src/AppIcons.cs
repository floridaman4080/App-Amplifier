using System.Drawing;
using System.Reflection;

namespace ZesilovacAplikaci;

/// <summary>
/// 统一从内嵌资源加载多尺寸应用图标。
/// 单文件发布下不依赖外部磁盘路径或 Shell 壳提取，且托盘图标按当前 DPI 的
/// SystemInformation.SmallIconSize 精确选取对应像素帧，避免托盘图标糊边或显示异常。
/// </summary>
internal static class AppIcons
{
    private const string ResourceName = "AppAmplifier.app.ico";

    /// <summary>加载用于窗口标题栏和任务栏的图标（由调用方释放）。</summary>
    public static Icon CreateWindowIcon()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream != null)
                return new Icon(stream, new Size(48, 48));
        }
        catch { }

        return (Icon)SystemIcons.Application.Clone();
    }

    /// <summary>按当前系统托盘小图标精确尺寸加载托盘图标（由调用方释放）。</summary>
    public static Icon CreateTrayIcon()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream != null)
                return new Icon(stream, SystemInformation.SmallIconSize);
        }
        catch { }

        return (Icon)SystemIcons.Application.Clone();
    }
}
