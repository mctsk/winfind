using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace WinFind.Interop;

public sealed class GlobalHotkeyHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly Dispatcher _dispatcher;
    private IntPtr _hookId = IntPtr.Zero;
    private bool _spaceSwallowed;
    private bool _disposed;

    public event Action? HotkeyPressed;

    public GlobalHotkeyHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = HookCallback;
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
        if (nCode >= 0)
        {
            var kbd = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            bool isInjected = (kbd.flags & NativeMethods.LLKHF_INJECTED) != 0;

            if (!isInjected && kbd.vkCode == NativeMethods.VK_SPACE)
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

                    if (winDown && !ctrlDown && !altDown)
                    {
                        if (!_spaceSwallowed)
                        {
                            _spaceSwallowed = true;

                            // Inject a silent unassigned key so releasing Win won't open the Start Menu
                            NativeMethods.keybd_event(NativeMethods.VK_DUMMY, 0, 0, UIntPtr.Zero);
                            NativeMethods.keybd_event(NativeMethods.VK_DUMMY, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);

                            _dispatcher.BeginInvoke(() => HotkeyPressed?.Invoke(), DispatcherPriority.Send);
                        }

                        // Swallow Space so Windows does not switch keyboard layout
                        return (IntPtr)1;
                    }
                }
                else if (isKeyUp && _spaceSwallowed)
                {
                    _spaceSwallowed = false;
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
