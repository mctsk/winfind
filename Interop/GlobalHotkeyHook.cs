using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using WinFind.Services;

namespace WinFind.Interop;

public sealed class GlobalHotkeyHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly Dispatcher _dispatcher;
    private IntPtr _hookId = IntPtr.Zero;
    private bool _keySwallowed;
    private bool _disposed;

    private HotkeyModifiers _modifiers = HotkeyModifiers.Win;
    private uint _virtualKey = NativeMethods.VK_SPACE;

    public event Action? HotkeyPressed;
    public bool IsPaused { get; set; }

    public GlobalHotkeyHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = HookCallback;
    }

    public void UpdateHotkey(HotkeyModifiers modifiers, uint virtualKey)
    {
        _modifiers = modifiers;
        _virtualKey = virtualKey;
        _keySwallowed = false;
    }

    public void Start()
    {
        if (_hookId != IntPtr.Zero) return;

        using Process curProcess = Process.GetCurrentProcess();
        using ProcessModule? curModule = curProcess.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, moduleHandle, 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !IsPaused)
        {
            var kbd = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            bool isInjected = (kbd.flags & NativeMethods.LLKHF_INJECTED) != 0;

            if (!isInjected && kbd.vkCode == _virtualKey)
            {
                int msg = wParam.ToInt32();
                bool isKeyDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                bool isKeyUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

                if (isKeyDown)
                {
                    bool winDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0
                                || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
                    bool ctrlDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
                    bool altDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
                    bool shiftDown = (NativeMethods.GetAsyncKeyState(0x10) & 0x8000) != 0; // VK_SHIFT

                    bool match = winDown == _modifiers.HasFlag(HotkeyModifiers.Win)
                              && ctrlDown == _modifiers.HasFlag(HotkeyModifiers.Ctrl)
                              && altDown == _modifiers.HasFlag(HotkeyModifiers.Alt)
                              && shiftDown == _modifiers.HasFlag(HotkeyModifiers.Shift);

                    if (match)
                    {
                        if (!_keySwallowed)
                        {
                            _keySwallowed = true;

                            if (_modifiers.HasFlag(HotkeyModifiers.Win))
                            {
                                // Inject a silent unassigned key so releasing Win won't open the Start Menu
                                NativeMethods.keybd_event(NativeMethods.VK_DUMMY, 0, 0, UIntPtr.Zero);
                                NativeMethods.keybd_event(NativeMethods.VK_DUMMY, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
                            }

                            _dispatcher.BeginInvoke(() => HotkeyPressed?.Invoke(), DispatcherPriority.Send);
                        }

                        return (IntPtr)1;
                    }
                }
                else if (isKeyUp && _keySwallowed)
                {
                    _keySwallowed = false;
                    return (IntPtr)1;
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
