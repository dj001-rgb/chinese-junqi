using System.Runtime.InteropServices;
using JunqiGame.Core;

namespace JunqiGame.UI;

/// <summary>
/// 仅在棋盘区获得焦点且无菜单弹窗时生效的底层键盘钩子：
/// 拦截主键盘数字行 1~9、0、-、=（含 Shift+同键），防止争渡等读屏软件提前读出数字键或感叹号/下划线等符号回显，
/// 同时放行 CapsLock / Insert / 小键盘0 等读屏修饰键及 Ctrl / Alt / Win 系统快捷键。
/// </summary>
public sealed class BoardQuickJumpKeyHook : IDisposable
{
    public readonly record struct ModifierSnapshot(
        bool ShiftHeld,
        bool ControlHeld,
        bool AltHeld,
        bool WinHeld,
        bool CapsLockHeld,
        bool InsertHeld,
        bool NumPad0Held);

    public enum KeyHookAction
    {
        PassThrough = 0,
        SwallowOnly = 1,
        SwallowAndDispatch = 2,
        SwallowAndDemoPrev = 3,
        SwallowAndDemoNext = 4
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const uint LLKHF_INJECTED = 0x10;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_CAPITAL = 0x14;
    private const int VK_END = 0x23;
    private const int VK_HOME = 0x24;
    private const int VK_INSERT = 0x2D;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_NUMPAD0 = 0x60;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly LowLevelKeyboardProc _proc;
    private readonly Func<bool> _canIntercept;
    private readonly Action<PieceType, Side> _onQuickJump;
    private readonly Func<bool>? _isDemoModeActive;
    private readonly Action<int>? _onDemoStep;
    private readonly HashSet<int> _swallowedVks = [];
    private readonly HashSet<int> _heldShiftVks = [];
    private IntPtr _hookId;
    private IntPtr _hostFormHandle;

    public bool IsInstalled => _hookId != IntPtr.Zero;

    public BoardQuickJumpKeyHook(
        Func<bool> canIntercept,
        Action<PieceType, Side> onQuickJump,
        Func<bool>? isDemoModeActive = null,
        Action<int>? onDemoStep = null)
    {
        _canIntercept = canIntercept;
        _onQuickJump = onQuickJump;
        _isDemoModeActive = isDemoModeActive;
        _onDemoStep = onDemoStep;
        _proc = HookCallback;
    }

    public void Install(IntPtr hostFormHandle)
    {
        _hostFormHandle = hostFormHandle;
        if (_hookId != IntPtr.Zero || hostFormHandle == IntPtr.Zero)
            return;

        IntPtr hMod = GetModuleHandle(null);
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, hMod, 0);
    }

    public void Uninstall()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        _swallowedVks.Clear();
        _heldShiftVks.Clear();
    }

    public void Dispose()
    {
        Uninstall();
    }

    public static KeyHookAction EvaluateKeyEvent(
        int msg,
        int vkCode,
        bool isInjected,
        bool isBoardActive,
        ModifierSnapshot modifiers,
        HashSet<int> swallowedVks,
        HashSet<int> heldShiftVks,
        out PieceType pieceType,
        out Side targetSide,
        bool isDemoModeActive = false)
    {
        pieceType = default;
        targetSide = Side.Player;

        if (isInjected)
            return KeyHookAction.PassThrough;

        // 玩家按住 Shift 准备按数字行定位敌方时，Windows 会连续发送 Shift 自动重复按键消息，
        // 仅拦截重复的 Shift 按下以避免触发读屏按键打断，首次按下与松开全部放行。
        if (vkCode is VK_LSHIFT or VK_RSHIFT)
        {
            if (msg == WM_KEYUP)
            {
                heldShiftVks.Remove(vkCode);
                return KeyHookAction.PassThrough;
            }

            if (msg == WM_KEYDOWN && isBoardActive)
            {
                return heldShiftVks.Add(vkCode)
                    ? KeyHookAction.PassThrough
                    : KeyHookAction.SwallowOnly;
            }

            return KeyHookAction.PassThrough;
        }

        // 演示模式下拦截行首 Home（上一步）与行尾 End（下一步），屏蔽读屏原生“行首/行尾”播报
        if (vkCode is VK_HOME or VK_END)
        {
            if (msg == WM_KEYUP)
            {
                return swallowedVks.Remove(vkCode)
                    ? KeyHookAction.SwallowOnly
                    : KeyHookAction.PassThrough;
            }

            if (msg != WM_KEYDOWN || !isBoardActive || !isDemoModeActive)
                return KeyHookAction.PassThrough;

            if (modifiers.ShiftHeld ||
                modifiers.ControlHeld ||
                modifiers.AltHeld ||
                modifiers.WinHeld ||
                modifiers.CapsLockHeld ||
                modifiers.InsertHeld ||
                modifiers.NumPad0Held)
            {
                return KeyHookAction.PassThrough;
            }

            if (!swallowedVks.Add(vkCode))
                return KeyHookAction.SwallowOnly;

            return vkCode == VK_HOME
                ? KeyHookAction.SwallowAndDemoPrev
                : KeyHookAction.SwallowAndDemoNext;
        }

        if (!BoardControl.TryMapQuickJumpKey((Keys)vkCode, out pieceType))
            return KeyHookAction.PassThrough;

        if (msg == WM_KEYUP)
        {
            return swallowedVks.Remove(vkCode)
                ? KeyHookAction.SwallowOnly
                : KeyHookAction.PassThrough;
        }

        if (msg != WM_KEYDOWN || !isBoardActive)
            return KeyHookAction.PassThrough;

        if (modifiers.ControlHeld ||
            modifiers.AltHeld ||
            modifiers.WinHeld ||
            modifiers.CapsLockHeld ||
            modifiers.InsertHeld ||
            modifiers.NumPad0Held)
        {
            return KeyHookAction.PassThrough;
        }

        if (!swallowedVks.Add(vkCode))
            return KeyHookAction.SwallowOnly;

        targetSide = modifiers.ShiftHeld ? Side.Computer : Side.Player;
        return KeyHookAction.SwallowAndDispatch;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg is WM_KEYDOWN or WM_KEYUP)
            {
                KbdLlHookStruct info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                bool isInjected = (info.Flags & LLKHF_INJECTED) != 0;
                bool isBoardActive = _hostFormHandle != IntPtr.Zero &&
                                     GetForegroundWindow() == _hostFormHandle &&
                                     _canIntercept();
                bool isDemoActive = isBoardActive && (_isDemoModeActive?.Invoke() ?? false);

                ModifierSnapshot modifiers = CaptureModifiers();
                KeyHookAction action = EvaluateKeyEvent(
                    msg,
                    (int)info.VkCode,
                    isInjected,
                    isBoardActive,
                    modifiers,
                    _swallowedVks,
                    _heldShiftVks,
                    out PieceType pieceType,
                    out Side targetSide,
                    isDemoActive);

                if (action == KeyHookAction.SwallowAndDispatch)
                {
                    _onQuickJump(pieceType, targetSide);
                    return (IntPtr)1;
                }

                if (action == KeyHookAction.SwallowAndDemoPrev)
                {
                    _onDemoStep?.Invoke(-1);
                    return (IntPtr)1;
                }

                if (action == KeyHookAction.SwallowAndDemoNext)
                {
                    _onDemoStep?.Invoke(1);
                    return (IntPtr)1;
                }

                if (action == KeyHookAction.SwallowOnly)
                {
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static ModifierSnapshot CaptureModifiers()
    {
        static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        return new ModifierSnapshot(
            ShiftHeld: IsDown(VK_SHIFT) || IsDown(VK_LSHIFT) || IsDown(VK_RSHIFT),
            ControlHeld: IsDown(VK_CONTROL) || IsDown(VK_LCONTROL) || IsDown(VK_RCONTROL),
            AltHeld: IsDown(VK_MENU) || IsDown(VK_LMENU) || IsDown(VK_RMENU),
            WinHeld: IsDown(VK_LWIN) || IsDown(VK_RWIN),
            CapsLockHeld: IsDown(VK_CAPITAL),
            InsertHeld: IsDown(VK_INSERT),
            NumPad0Held: IsDown(VK_NUMPAD0));
    }
}
