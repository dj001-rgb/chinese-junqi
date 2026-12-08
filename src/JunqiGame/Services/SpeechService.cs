using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms.Automation;
using Microsoft.Win32;

namespace JunqiGame.Services;

/// <summary>
/// 屏幕阅读器语音播报路由：
/// 第一优先级：直连【争渡读屏】开放接口（ZDSRAPI_x64.dll / ZDSRAPI.dll）。
/// 降级兼容：NVDA Controller Client -> Windows UIA Notification / MSAA（兼容 NVDA、Windows 讲述人等）。
/// </summary>
public sealed class SpeechService : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int ZdsrInitTtsDelegate(int type, string? channelName, [MarshalAs(UnmanagedType.Bool)] bool bKeyDownInterrupt);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int ZdsrSpeakDelegate(string text, [MarshalAs(UnmanagedType.Bool)] bool bInterrupt);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ZdsrGetSpeakStateDelegate();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ZdsrStopSpeakDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvdaTestRunningDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int NvdaSpeakTextDelegate(string text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvdaCancelSpeechDelegate();

    private Control? _uiaHostControl;
    private IntPtr _zdsrLib;
    private ZdsrInitTtsDelegate? _zdsrInitTts;
    private ZdsrSpeakDelegate? _zdsrSpeak;
    private ZdsrGetSpeakStateDelegate? _zdsrGetSpeakState;
    private ZdsrStopSpeakDelegate? _zdsrStopSpeak;
    private bool _zdsrInitialized;

    private IntPtr _nvdaLib;
    private NvdaTestRunningDelegate? _nvdaTestRunning;
    private NvdaSpeakTextDelegate? _nvdaSpeakText;
    private NvdaCancelSpeechDelegate? _nvdaCancelSpeech;

    private DateTime _lastZdsrProbeUtc = DateTime.MinValue;

    public bool IsZdsrAvailable => _zdsrInitialized && _zdsrSpeak != null;

    public void AttachHostControl(Control hostControl)
    {
        _uiaHostControl = hostControl;
    }

    public void Initialize()
    {
        TryInitializeZdsr();
        if (!IsZdsrAvailable)
        {
            TryInitializeNvda();
        }
    }

    public void Speak(string text, bool interrupt = true)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        // 若初始化时争渡尚未开启，定期轻量级重探一次，确保用户中途启动争渡读屏也能立即接管
        if (!IsZdsrAvailable && (DateTime.UtcNow - _lastZdsrProbeUtc).TotalSeconds >= 5)
        {
            TryInitializeZdsr();
        }

        if (IsZdsrAvailable && _zdsrSpeak != null)
        {
            try
            {
                int rc = _zdsrSpeak(text, interrupt);
                if (rc == 0)
                    return;

                // 返回 2 表示争渡当前未运行或未就绪，此时降级给通用无障碍通道
            }
            catch
            {
                // 静默降级
            }
        }

        if (TrySpeakViaNvda(text, interrupt))
            return;

        SpeakViaUiaNotification(text, interrupt);
    }

    public void Stop()
    {
        if (IsZdsrAvailable && _zdsrStopSpeak != null)
        {
            try { _zdsrStopSpeak(); } catch { }
        }
        else if (_nvdaCancelSpeech != null)
        {
            try { _nvdaCancelSpeech(); } catch { }
        }
    }

    /// <summary>
    /// 检测争渡读屏当前是否正在朗读（返回值 3 表示正在朗读），用于避免电脑回手战报吞字。
    /// </summary>
    public bool IsZdsrSpeaking()
    {
        if (!IsZdsrAvailable || _zdsrGetSpeakState == null)
            return false;

        try
        {
            int state = _zdsrGetSpeakState();
            return state == 3;
        }
        catch
        {
            return false;
        }
    }

    private void TryInitializeZdsr()
    {
        try
        {
            _lastZdsrProbeUtc = DateTime.UtcNow;
            if (_zdsrLib == IntPtr.Zero)
            {
                string dllName = Environment.Is64BitProcess ? "ZDSRAPI_x64.dll" : "ZDSRAPI.dll";
                foreach (string candidate in EnumerateZdsrDllCandidates(dllName))
                {
                    if (!File.Exists(candidate))
                        continue;

                    if (NativeLibrary.TryLoad(candidate, out IntPtr handle))
                    {
                        if (BindZdsrExports(handle))
                        {
                            _zdsrLib = handle;
                            break;
                        }
                        NativeLibrary.Free(handle);
                    }
                }

                if (_zdsrLib == IntPtr.Zero && NativeLibrary.TryLoad(dllName, out IntPtr defaultHandle))
                {
                    if (BindZdsrExports(defaultHandle))
                    {
                        _zdsrLib = defaultHandle;
                    }
                    else
                    {
                        NativeLibrary.Free(defaultHandle);
                    }
                }
            }

            if (_zdsrLib != IntPtr.Zero && _zdsrInitTts != null)
            {
                // 0 = 读屏通道，按键打断 = true（确保方向键快速扫盘时不滞后）
                int initRc = _zdsrInitTts(0, null, true);
                _zdsrInitialized = initRc == 0 || initRc == 1;
            }
        }
        catch
        {
            _zdsrInitialized = false;
        }
    }

    private bool BindZdsrExports(IntPtr handle)
    {
        if (!NativeLibrary.TryGetExport(handle, "InitTTS", out IntPtr initPtr) ||
            !NativeLibrary.TryGetExport(handle, "Speak", out IntPtr speakPtr))
        {
            return false;
        }

        _zdsrInitTts = Marshal.GetDelegateForFunctionPointer<ZdsrInitTtsDelegate>(initPtr);
        _zdsrSpeak = Marshal.GetDelegateForFunctionPointer<ZdsrSpeakDelegate>(speakPtr);

        if (NativeLibrary.TryGetExport(handle, "GetSpeakState", out IntPtr statePtr))
            _zdsrGetSpeakState = Marshal.GetDelegateForFunctionPointer<ZdsrGetSpeakStateDelegate>(statePtr);

        if (NativeLibrary.TryGetExport(handle, "StopSpeak", out IntPtr stopPtr))
            _zdsrStopSpeak = Marshal.GetDelegateForFunctionPointer<ZdsrStopSpeakDelegate>(stopPtr);

        return true;
    }

    private static IEnumerable<string> EnumerateZdsrDllCandidates(string dllName)
    {
        var dirs = new List<string>();
        string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(exeDir))
            dirs.Add(exeDir);
        dirs.Add(AppContext.BaseDirectory);

        // 动态探测正在运行的争渡读屏进程所在目录（同时支持安装版与绿色便携版）
        try
        {
            foreach (Process proc in Process.GetProcesses())
            {
                try
                {
                    string name = proc.ProcessName;
                    if (name.Contains("zdsr", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("zhengdu", StringComparison.OrdinalIgnoreCase))
                    {
                        string? procFile = proc.MainModule?.FileName;
                        string? procDir = Path.GetDirectoryName(procFile);
                        if (!string.IsNullOrEmpty(procDir))
                        {
                            dirs.Add(procDir);
                            string? parentDir = Directory.GetParent(procDir)?.FullName;
                            if (!string.IsNullOrEmpty(parentDir))
                                dirs.Add(parentDir);
                        }
                    }
                }
                catch
                {
                    // 忽略无权限读取模块的进程
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // 忽略进程枚举异常
        }

        // 常见争渡安装路径
        dirs.Add(@"C:\Program Files (x86)\zdsr\zdsr");
        dirs.Add(@"C:\Program Files (x86)\zdsr");
        dirs.Add(@"C:\Program Files\zdsr\zdsr");
        dirs.Add(@"C:\Program Files\zdsr");
        dirs.Add(@"D:\Program Files (x86)\zdsr\zdsr");
        dirs.Add(@"D:\zdsr\zdsr");
        dirs.Add(@"D:\zdsr");

        // 尝试从注册表读取安装位置
        TryAddRegistryInstallDirs(dirs);

        var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            string fullPath = Path.Combine(dir, dllName);
            if (yielded.Add(fullPath))
                yield return fullPath;
        }
    }

    private static void TryAddRegistryInstallDirs(List<string> dirs)
    {
        string[] roots =
        [
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        ];

        foreach (string rootPath in roots)
        {
            try
            {
                using RegistryKey? root = Registry.LocalMachine.OpenSubKey(rootPath);
                if (root == null) continue;
                foreach (string subName in root.GetSubKeyNames())
                {
                    if (!subName.Contains("zdsr", StringComparison.OrdinalIgnoreCase))
                        continue;

                    using RegistryKey? sub = root.OpenSubKey(subName);
                    string? loc = sub?.GetValue("InstallLocation")?.ToString();
                    if (!string.IsNullOrEmpty(loc))
                    {
                        dirs.Add(loc);
                        dirs.Add(Path.Combine(loc, "zdsr"));
                    }
                }
            }
            catch
            {
                // 忽略注册表读取异常
            }
        }
    }

    private void TryInitializeNvda()
    {
        try
        {
            string dllName = Environment.Is64BitProcess ? "nvdaControllerClient64.dll" : "nvdaControllerClient32.dll";
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            string localPath = string.IsNullOrEmpty(exeDir) ? dllName : Path.Combine(exeDir, dllName);

            IntPtr handle = IntPtr.Zero;
            if (File.Exists(localPath))
                NativeLibrary.TryLoad(localPath, out handle);
            if (handle == IntPtr.Zero)
                NativeLibrary.TryLoad(dllName, out handle);

            if (handle == IntPtr.Zero)
                return;

            if (NativeLibrary.TryGetExport(handle, "nvdaController_testIfRunning", out IntPtr testPtr) &&
                NativeLibrary.TryGetExport(handle, "nvdaController_speakText", out IntPtr speakPtr))
            {
                _nvdaLib = handle;
                _nvdaTestRunning = Marshal.GetDelegateForFunctionPointer<NvdaTestRunningDelegate>(testPtr);
                _nvdaSpeakText = Marshal.GetDelegateForFunctionPointer<NvdaSpeakTextDelegate>(speakPtr);
                if (NativeLibrary.TryGetExport(handle, "nvdaController_cancelSpeech", out IntPtr cancelPtr))
                    _nvdaCancelSpeech = Marshal.GetDelegateForFunctionPointer<NvdaCancelSpeechDelegate>(cancelPtr);
            }
            else
            {
                NativeLibrary.Free(handle);
            }
        }
        catch
        {
            // 读屏扩展初始化失败时自动静默降级至系统 UIA 通道
        }
    }

    private bool TrySpeakViaNvda(string text, bool interrupt)
    {
        if (_nvdaTestRunning == null || _nvdaSpeakText == null)
            return false;

        try
        {
            if (_nvdaTestRunning() != 0)
                return false;

            if (interrupt)
                _nvdaCancelSpeech?.Invoke();

            return _nvdaSpeakText(text) == 0;
        }
        catch
        {
            return false;
        }
    }

    private void SpeakViaUiaNotification(string text, bool interrupt)
    {
        Control? host = _uiaHostControl;
        if (host == null || host.IsDisposed || !host.IsHandleCreated)
            return;

        void RaiseOnUiThread()
        {
            if (host.IsDisposed || !host.IsHandleCreated)
                return;

            try
            {
                var processing = interrupt
                    ? AutomationNotificationProcessing.ImportantMostRecent
                    : AutomationNotificationProcessing.ImportantAll;

                host.AccessibilityObject.RaiseAutomationNotification(
                    AutomationNotificationKind.ActionCompleted,
                    processing,
                    text);
            }
            catch
            {
                // 忽略部分老旧精简系统的 UIA 通知异常
            }
        }

        if (host.InvokeRequired)
            host.BeginInvoke(RaiseOnUiThread);
        else
            RaiseOnUiThread();
    }

    public void Dispose()
    {
        if (_zdsrLib != IntPtr.Zero)
        {
            NativeLibrary.Free(_zdsrLib);
            _zdsrLib = IntPtr.Zero;
        }
        if (_nvdaLib != IntPtr.Zero)
        {
            NativeLibrary.Free(_nvdaLib);
            _nvdaLib = IntPtr.Zero;
        }
    }
}
