using System.Threading;
using System.Windows;
using WinFind.Interop;
using WinFind.Services;

namespace WinFind;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showEventHandle;
    private GlobalHotkeyHook? _hotkeyHook;
    private TrayIconService? _trayIcon;
    private SearchCoordinator? _searchCoordinator;
    private MainWindow? _mainWindow;

    private const string MutexName = @"Local\WinFind_SingleInstance_Mutex";
    private const string ShowEventName = @"Local\WinFind_ShowSpotlight_Event";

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
            // Signal already running instance to toggle/open Spotlight
            try
            {
                using var evt = EventWaitHandle.OpenExisting(ShowEventName);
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
        StartSecondInstanceListener();

        _searchCoordinator = new SearchCoordinator();
        _mainWindow = new MainWindow(_searchCoordinator);

        // Initialize window handle invisibly so DWM glass is warm and ready on first Win+Space press
        _mainWindow.WarmUpWindow();

        _hotkeyHook = new GlobalHotkeyHook(Dispatcher);
        _hotkeyHook.HotkeyPressed += ToggleSpotlight;
        _hotkeyHook.Start();

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += ShowSpotlight;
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
        if (_showEventHandle == null) return;
        var handle = _showEventHandle;

        Task.Run(() =>
        {
            while (true)
            {
                try
                {
                    if (handle.WaitOne())
                    {
                        Dispatcher.BeginInvoke(ShowSpotlight);
                    }
                }
                catch
                {
                    break;
                }
            }
        });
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

    private void ExitApp()
    {
        _hotkeyHook?.Dispose();
        _trayIcon?.Dispose();
        _searchCoordinator?.Dispose();
        _showEventHandle?.Dispose();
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

        var win = new MainWindow(coord);
        win.WarmUpWindow();
        win.ShowSpotlight();
        await Task.Delay(150);

        var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        NativeMethods.GetWindowRect(hwnd, out var rectInitial);
        int initWinH = rectInitial.Bottom - rectInitial.Top;
        int initWinW = rectInitial.Right - rectInitial.Left;
        double initActualH = win.ActualHeight;

        var allApps = coord.SearchWithCounts("*", 300, ResultFilter.Application).Items;
        int realIconCount = 0;
        var fallbackApps = new List<string>();
        foreach (var app in allApps)
        {
            var img = IconHelper.GetIconSync(
                app.FullPath,
                isDirectory: false,
                isApp: true,
                fallbackShellPath: app.FallbackShellPath,
                size: 64);
            if (img != null)
                realIconCount++;
            else
                fallbackApps.Add($"{app.Title} ({app.FullPath})");
        }

        string report = string.Join(Environment.NewLine, new[]
        {
            $"Initial_HWND_Size: {initWinW}x{initWinH}",
            $"TotalAppsTested: {allApps.Count}, RealIconsLoaded: {realIconCount}, CleanAppGlyphFallback: {fallbackApps.Count}",
            $"FallbackExamples: {string.Join(" | ", fallbackApps.Take(8))}"
        });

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
