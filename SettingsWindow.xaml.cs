using System.Windows;
using System.Windows.Input;
using WinFind.Interop;
using WinFind.Services;

namespace WinFind;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly GlobalHotkeyHook _hotkeyHook;
    private bool _isRecordingHotkey;
    private bool _isInitializing;

    public SettingsWindow(SettingsService settingsService, GlobalHotkeyHook hotkeyHook)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _hotkeyHook = hotkeyHook;

        SourceInitialized += (_, _) =>
        {
            bool isDark = NativeMethods.IsSystemDarkTheme();
            NativeMethods.ApplyWin11Backdrop(this, isDark);
        };

        Closed += (_, _) =>
        {
            _hotkeyHook.IsPaused = false;
        };

        LoadValues();
    }

    private void LoadValues()
    {
        _isInitializing = true;
        StartupCheckBox.IsChecked = StartupHelper.IsStartupEnabled();
        ShowRecentCheckBox.IsChecked = _settingsService.Current.ShowRecentApps;
        HotkeyButton.Content = _settingsService.Current.HotkeyDisplayText;
        _isInitializing = false;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void StartupCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        bool enable = StartupCheckBox.IsChecked == true;
        StartupHelper.SetStartupEnabled(enable);
        StatusText.Text = enable ? "✓ Windows başlangıcına eklendi" : "✓ Windows başlangıcından kaldırıldı";
    }

    private void ShowRecentCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settingsService.Current.ShowRecentApps = ShowRecentCheckBox.IsChecked == true;
        _settingsService.Save();
        StatusText.Text = "✓ Ayar kaydedildi";
    }

    private void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _isRecordingHotkey = true;
        _hotkeyHook.IsPaused = true;
        HotkeyButton.Content = "Tuşlara basın...";
        StatusText.Text = "Yeni kısayol kombinasyonuna basın (İptal: Esc)";
    }

    private void ResetHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _isRecordingHotkey = false;
        _hotkeyHook.IsPaused = false;

        _settingsService.Current.HotkeyModifiers = HotkeyModifiers.Win;
        _settingsService.Current.HotkeyVirtualKey = NativeMethods.VK_SPACE;
        _settingsService.Current.HotkeyDisplayText = "Win + Space";
        _settingsService.Save();

        _hotkeyHook.UpdateHotkey(HotkeyModifiers.Win, NativeMethods.VK_SPACE);
        HotkeyButton.Content = "Win + Space";
        StatusText.Text = "✓ Varsayılan kısayol (Win + Space) geri yüklendi";
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecordingHotkey)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
            return;
        }

        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            _isRecordingHotkey = false;
            _hotkeyHook.IsPaused = false;
            HotkeyButton.Content = _settingsService.Current.HotkeyDisplayText;
            StatusText.Text = "Kısayol değiştirme iptal edildi";
            return;
        }

        // Ignore pure modifier key presses until an actual key is pressed
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        HotkeyModifiers mods = HotkeyModifiers.None;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods |= HotkeyModifiers.Ctrl;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods |= HotkeyModifiers.Alt;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods |= HotkeyModifiers.Shift;
        if ((NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
            (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0)
        {
            mods |= HotkeyModifiers.Win;
        }

        if (mods == HotkeyModifiers.None)
        {
            StatusText.Text = "Lütfen en az bir yardımcı tuş (Win, Ctrl, Alt, Shift) ile birlikte basın";
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        string display = SettingsService.FormatHotkey(mods, vk);

        _settingsService.Current.HotkeyModifiers = mods;
        _settingsService.Current.HotkeyVirtualKey = vk;
        _settingsService.Current.HotkeyDisplayText = display;
        _settingsService.Save();

        _hotkeyHook.UpdateHotkey(mods, vk);
        _isRecordingHotkey = false;
        _hotkeyHook.IsPaused = false;

        HotkeyButton.Content = display;
        StatusText.Text = $"✓ Yeni kısayol kaydedildi: {display}";
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
