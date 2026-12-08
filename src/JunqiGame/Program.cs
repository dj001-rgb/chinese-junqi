using JunqiGame.UI;

namespace JunqiGame;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 为支持原生 UIA 通知（NVDA / 讲述人）开启现代 WinForms 无障碍特性
        AppContext.SetSwitch("Switch.System.Windows.Forms.UseLegacyAccessibilityFeatures", false);
        AppContext.SetSwitch("Switch.System.Windows.Forms.UseLegacyAccessibilityFeatures.2", false);
        AppContext.SetSwitch("Switch.System.Windows.Forms.UseLegacyAccessibilityFeatures.3", false);

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => HandleFatalException(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => HandleFatalException(e.ExceptionObject as Exception);

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
        }
        catch (Exception ex)
        {
            HandleFatalException(ex);
        }
    }

    private static void HandleFatalException(Exception? ex)
    {
        string logPath = WriteCrashLog(ex);
        try
        {
            string message = ex?.Message ?? "未知异常";
            string logHint = string.IsNullOrEmpty(logPath)
                ? string.Empty
                : $"\n\n详细日志已保存至：\n{logPath}";
            MessageBox.Show(
                $"程序运行遇到异常：{message}{logHint}",
                "中国军旗 - 启动或运行异常",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch
        {
            // 忽略提示框显示异常
        }
    }

    private static string WriteCrashLog(Exception? ex)
    {
        string report =
            $"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n" +
            $"系统：{Environment.OSVersion}\r\n" +
            $"64位进程：{Environment.Is64BitProcess}\r\n" +
            $"程序路径：{Environment.ProcessPath ?? AppContext.BaseDirectory}\r\n" +
            $"异常详情：\r\n{ex?.ToString() ?? "(null)"}\r\n" +
            "----------------------------------------\r\n";

        string?[] candidateDirs =
        [
            Path.GetDirectoryName(Environment.ProcessPath),
            AppContext.BaseDirectory,
            Path.GetTempPath()
        ];

        foreach (string? dir in candidateDirs)
        {
            if (string.IsNullOrWhiteSpace(dir))
                continue;

            try
            {
                string logPath = Path.Combine(dir, "junqi_crash.log");
                File.AppendAllText(logPath, report);
                return logPath;
            }
            catch
            {
                // 若目录只读则继续尝试备用目录
            }
        }

        return string.Empty;
    }
}
