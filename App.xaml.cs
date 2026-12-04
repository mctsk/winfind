using System.Threading;
using System.Windows;
using WinFind.Interop;
using WinFind.Services;

namespace WinFind;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showEventHandle;
    private EventWaitHandle? _settingsEventHandle;
    private EventWaitHandle? _exitEventHandle;
    private GlobalHotkeyHook? _hotkeyHook;
    private TrayIconService? _trayIcon;
    private SearchCoordinator? _searchCoordinator;
    private SettingsService? _settingsService;
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;

    private const string MutexName = @"Local\WinFind_SingleInstance_Mutex";
    private const string ShowEventName = @"Local\WinFind_ShowSpotlight_Event";
    private const string SettingsEventName = @"Local\WinFind_OpenSettings_Event";
    private const string ExitEventName = @"Local\WinFind_Exit_Event";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--diagnose", StringComparer.OrdinalIgnoreCase))
        {
            await RunDiagnosticsAsync(e.Args);
            return;
        }

        _singleInstanceMutex = new Mutex(true, MutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            string targetEvent = e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase)
                ? SettingsEventName
                : e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase)
                    ? ExitEventName
                    : ShowEventName;

            try
            {
                using var evt = EventWaitHandle.OpenExisting(targetEvent);
                evt.Set();
            }
            catch
            {
                // Ignore
            }
            Shutdown();
            return;
        }

        _showEventHandle = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _settingsEventHandle = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsEventName);
        _exitEventHandle = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        StartSecondInstanceListener();
        ConfigureTaskbarJumpList();

        _settingsService = new SettingsService();
        _searchCoordinator = new SearchCoordinator();
        _mainWindow = new MainWindow(_searchCoordinator, _settingsService);
        _mainWindow.OpenSettingsRequested += OpenSettings;

        // Initialize window handle invisibly so DWM glass is warm and ready on first hotkey press
        _mainWindow.WarmUpWindow();

        _hotkeyHook = new GlobalHotkeyHook(Dispatcher);
        _hotkeyHook.UpdateHotkey(_settingsService.Current.HotkeyModifiers, _settingsService.Current.HotkeyVirtualKey);
        _hotkeyHook.HotkeyPressed += ToggleSpotlight;
        _hotkeyHook.Start();

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += ShowSpotlight;
        _trayIcon.SettingsRequested += OpenSettings;
        _trayIcon.RefreshIndexRequested += () => _ = _searchCoordinator.RefreshIndexAsync();
        _trayIcon.ExitRequested += ExitApp;

        // Start indexing apps & files in background, and show Spotlight on initial launch unless --minimized passed
        _ = _searchCoordinator.InitializeAsync();

        if (!e.Args.Contains("--silent", StringComparer.OrdinalIgnoreCase))
        {
            ShowSpotlight();
        }
    }

    private void StartSecondInstanceListener()
    {
        ListenEvent(_showEventHandle, ShowSpotlight);
        ListenEvent(_settingsEventHandle, OpenSettings);
        ListenEvent(_exitEventHandle, ExitApp);
    }

    private void ListenEvent(EventWaitHandle? handle, Action action)
    {
        if (handle == null) return;
        Task.Run(() =>
        {
            while (true)
            {
                try
                {
                    if (handle.WaitOne())
                    {
                        Dispatcher.BeginInvoke(action);
                    }
                }
                catch
                {
                    break;
                }
            }
        });
    }

    private void ConfigureTaskbarJumpList()
    {
        try
        {
            string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                             ?? System.IO.Path.Combine(AppContext.BaseDirectory, "WinFind.exe");

            var jumpList = new System.Windows.Shell.JumpList();
            jumpList.JumpItems.Add(new System.Windows.Shell.JumpTask
            {
                Title = "Ayarlar",
                Description = "WinFind ayarlarını aç",
                ApplicationPath = exePath,
                Arguments = "--settings",
                IconResourcePath = exePath,
                IconResourceIndex = 0
            });
            jumpList.JumpItems.Add(new System.Windows.Shell.JumpTask
            {
                Title = "Programı Tamamen Kapat",
                Description = "WinFind uygulamasını tamamen sonlandır",
                ApplicationPath = exePath,
                Arguments = "--exit",
                IconResourcePath = exePath,
                IconResourceIndex = 0
            });
            jumpList.Apply();
        }
        catch
        {
            // Ignore JumpList registration errors
        }
    }

    private void ToggleSpotlight()
    {
        if (_mainWindow == null) return;

        if (_mainWindow.IsVisible && _mainWindow.IsActive)
        {
            _mainWindow.HideSpotlight();
        }
        else
        {
            _mainWindow.ShowSpotlight();
        }
    }

    private void ShowSpotlight()
    {
        _mainWindow?.ShowSpotlight();
    }

    private void OpenSettings()
    {
        if (_settingsService == null || _hotkeyHook == null) return;

        if (_settingsWindow != null && _settingsWindow.IsVisible)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settingsService, _hotkeyHook);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ExitApp()
    {
        _hotkeyHook?.Dispose();
        _trayIcon?.Dispose();
        _searchCoordinator?.Dispose();
        _showEventHandle?.Dispose();
        _settingsEventHandle?.Dispose();
        _exitEventHandle?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private async Task RunDiagnosticsAsync(string[] args)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var coord = new SearchCoordinator();
        await coord.InitializeAsync();
        sw.Stop();

        using var hook = new GlobalHotkeyHook(Dispatcher);
        hook.Start();

        var settingsSvc = new SettingsService();
        var win = new MainWindow(coord, settingsSvc);
        win.WarmUpWindow();
        win.ShowSpotlight();
        await Task.Delay(150);

        var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        NativeMethods.GetWindowRect(hwnd, out var rectInitial);
        int initWinH = rectInitial.Bottom - rectInitial.Top;
        int initWinW = rectInitial.Right - rectInitial.Left;
        double initActualH = win.ActualHeight;

        string[] runSamples = ["ncpa.cpl", "%temp%", "shell:startup", "mstsc /v:10.0.0.5", "winver", "> ipconfig /all"];
        var runLines = runSamples.Select(q =>
        {
            var top = coord.Search(q, 3).FirstOrDefault();
            return $"{q} => {(top != null ? $"{top.Title} [{top.CategoryLabel}] -> {top.FullPath} {top.LaunchArguments}" : "NONE")}";
        });

        string report = string.Join(Environment.NewLine, new[]
        {
            $"SearchBox_HWND_Size: {initWinW}x{initWinH}"
        }.Concat(runLines));

        string outPath = System.IO.Path.Combine(AppContext.BaseDirectory, "diagnose.txt");
        System.IO.File.WriteAllText(outPath, report);
        win.Close();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeyHook?.Dispose();
        _trayIcon?.Dispose();
        _searchCoordinator?.Dispose();
        base.OnExit(e);
    }
}
