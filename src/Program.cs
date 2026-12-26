namespace ZesilovacAplikaci;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        if (Environment.GetCommandLineArgs().Any(a =>
                a.Equals("--check", StringComparison.OrdinalIgnoreCase)))
            return;

        // Dve instance by si prepisovaly preamp a prala se o hlasitosti.
        using var single = new Mutex(true, @"Local\ZesilovacAplikaci", out bool first);
        if (!first)
        {
            var store = new GainStore();
            store.Load();
            S.Current = store.Language;
            MessageBox.Show(
                S.T("App Amplifier is already running.",
                    "Zesilovač aplikací již běží.",
                    "应用音量放大器已在运行中。"),
                S.T("App Amplifier", "Zesilovač aplikací", "应用音量放大器"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var form = new MainForm();

        // 进程真正退出或非托管致命异常时兜底交还音量控制，确保 APO Preamp 归零
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SafeRestore(form);
        AppDomain.CurrentDomain.UnhandledException += (_, _) => SafeRestore(form);

        // UI 线程可恢复异常（例如临时文件 I/O 或 COM 瞬断）严禁误调 HandOff() 永久锁死音频引擎
        Application.ThreadException += (_, e) =>
        {
            MessageBox.Show(
                S.T("Unexpected error (audio engine kept running):\n\n",
                    "Neočekávaná chyba (audio engine běží dál):\n\n",
                    "发生意外错误（音频引擎仍在运行，可继续使用）：\n\n") + e.Exception.Message,
                S.T("App Amplifier", "Zesilovač aplikací", "应用音量放大器"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };

        Application.Run(form);
    }

    private static void SafeRestore(MainForm form)
    {
        try { form.RestoreEverything(); } catch { }
    }
}
