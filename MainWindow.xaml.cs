using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using WinFind.Interop;
using WinFind.Models;
using WinFind.Services;

namespace WinFind;

public partial class MainWindow : Window
{
    private readonly SearchCoordinator _searchCoordinator;
    private readonly SettingsService _settingsService;
    private readonly RecentAppsWindow _recentAppsWindow;
    private CancellationTokenSource? _searchCts;
    private ResultFilter _activeFilter = ResultFilter.All;
    private bool _isClosingOrLaunching;
    private bool _backdropInitialized;

    public event Action? OpenSettingsRequested;

    public MainWindow(SearchCoordinator searchCoordinator, SettingsService settingsService)
    {
        InitializeComponent();
        _searchCoordinator = searchCoordinator;
        _settingsService = settingsService;
        _recentAppsWindow = new RecentAppsWindow();
        _recentAppsWindow.AppClicked += item => ExecuteSelectedItem(item, runAsAdmin: false);
        _recentAppsWindow.PinClicked += item =>
        {
            _searchCoordinator.TogglePinRecentApp(item);
            ShowRecentAppsBox(animate: false);
        };
        _recentAppsWindow.RemoveClicked += item =>
        {
            _searchCoordinator.RemoveRecentApp(item);
            ShowRecentAppsBox(animate: false);
        };

        _searchCoordinator.AppsReady += () => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && string.IsNullOrWhiteSpace(SearchInput.Text))
            {
                ShowRecentAppsBox(animate: true);
            }
        });

        SourceInitialized += OnSourceInitialized;
        LocationChanged += (_, _) =>
        {
            if (_recentAppsWindow.IsVisible)
            {
                _recentAppsWindow.SyncPosition(this);
            }
        };
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _recentAppsWindow.Close();
        };
    }

    public void WarmUpWindow()
    {
        var helper = new WindowInteropHelper(this);
        if (helper.Handle == IntPtr.Zero)
        {
            helper.EnsureHandle();
        }
        _recentAppsWindow.WarmUpWindow();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        RefreshSystemTheme();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            Dispatcher.BeginInvoke(RefreshSystemTheme);
        }
    }

    public void RefreshSystemTheme()
    {
        bool isDark = NativeMethods.IsSystemDarkTheme();
        Color accent = NativeMethods.GetWindowsAccentColor(isDark);
        var res = Application.Current.Resources;

        res["Win11Accent"] = new SolidColorBrush(accent);
        res["Win11AccentText"] = new SolidColorBrush(isDark ? Color.FromRgb(12, 16, 22) : Colors.White);

        if (isDark)
        {
            // 217 / 255 = 85% opacity -> exact 15% transparency over live DWM blur
            res["Win11WindowBg"] = new SolidColorBrush(Color.FromArgb(217, 32, 32, 36));
            res["Win11TextPrimary"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            res["Win11TextSecondary"] = new SolidColorBrush(Color.FromRgb(200, 204, 210));
            res["Win11TextTertiary"] = new SolidColorBrush(Color.FromRgb(152, 158, 166));
            res["Win11Divider"] = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            res["Win11CardBg"] = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255));
            res["Win11CardBorder"] = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            res["Win11ItemHover"] = new SolidColorBrush(Color.FromArgb(15, 255, 255, 255));
            res["Win11ItemSelected"] = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            res["Win11SubtleBadgeBg"] = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            res["Win11SubtleBadgeBorder"] = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            res["Win11FooterBg"] = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0));
            res["Win11ButtonBg"] = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            res["Win11ButtonHover"] = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
            res["Win11ButtonBorder"] = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
        }
        else
        {
            // 217 / 255 = 85% opacity -> exact 15% transparency over live DWM blur
            res["Win11WindowBg"] = new SolidColorBrush(Color.FromArgb(217, 243, 243, 243));
            res["Win11TextPrimary"] = new SolidColorBrush(Color.FromRgb(26, 26, 26));
            res["Win11TextSecondary"] = new SolidColorBrush(Color.FromRgb(92, 96, 102));
            res["Win11TextTertiary"] = new SolidColorBrush(Color.FromRgb(128, 132, 140));
            res["Win11Divider"] = new SolidColorBrush(Color.FromArgb(22, 0, 0, 0));
            res["Win11CardBg"] = new SolidColorBrush(Color.FromArgb(12, 255, 255, 255));
            res["Win11CardBorder"] = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            res["Win11ItemHover"] = new SolidColorBrush(Color.FromArgb(12, 0, 0, 0));
            res["Win11ItemSelected"] = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            res["Win11SubtleBadgeBg"] = new SolidColorBrush(Color.FromArgb(14, 0, 0, 0));
            res["Win11SubtleBadgeBorder"] = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
            res["Win11FooterBg"] = new SolidColorBrush(Color.FromArgb(14, 0, 0, 0));
            res["Win11ButtonBg"] = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255));
            res["Win11ButtonHover"] = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            res["Win11ButtonBorder"] = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
        }

        NativeMethods.ApplyWin11Backdrop(this, isDark);
        _recentAppsWindow.RefreshBackdrop();
        _backdropInitialized = true;
    }

    public void ShowSpotlight()
    {
        _isClosingOrLaunching = false;

        // Always open as a clean, compact single-bar Search Box (56px height)
        SetActiveFilter(ResultFilter.All, triggerSearch: false);
        if (!string.IsNullOrEmpty(SearchInput.Text))
        {
            SearchInput.Clear();
        }
        ResultsContainer.Visibility = Visibility.Collapsed;
        UpdateLayout();

        PositionOnActiveMonitor();

        RootSurfaceGrid.Opacity = 0.0;
        if (!IsVisible)
        {
            Show();
        }

        if (!_backdropInitialized)
        {
            RefreshSystemTheme();
        }

        Activate();
        NativeMethods.ForceForegroundWindow(this);

        SearchInput.Focus();
        Keyboard.Focus(SearchInput);

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(95))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        RootSurfaceGrid.BeginAnimation(OpacityProperty, fadeIn);

        ShowRecentAppsBox(animate: true);
    }

    private void ShowRecentAppsBox(bool animate)
    {
        if (!_settingsService.Current.ShowRecentApps)
        {
            _recentAppsWindow.HideBox();
            return;
        }

        if (_searchCoordinator.IndexedAppCount == 0)
            return;

        UpdateLayout();
        var recent = _searchCoordinator.GetRecentApps(maxPinned: 10, maxRecent: 10);
        _recentAppsWindow.ShowBelow(this, recent, animate);
    }

    public void HideSpotlight()
    {
        if (!IsVisible) return;
        _isClosingOrLaunching = true;
        RootSurfaceGrid.BeginAnimation(OpacityProperty, null);
        _recentAppsWindow.HideBox();
        Hide();
    }

    private void PositionOnActiveMonitor()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var (workLeft, workTop, workWidth, workHeight) =
            TrayIconService.GetActiveScreenWorkAreaDip(dpi.DpiScaleX, dpi.DpiScaleY);

        Left = workLeft + (workWidth - Width) / 2.0;
        Top = workTop + Math.Max(60, workHeight * 0.20);
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_isClosingOrLaunching || !IsVisible)
            return;

        // If user clicked inside the Recent Apps box (e.g. Pin or Remove button), keep Spotlight open
        if (_recentAppsWindow.IsVisible && (_recentAppsWindow.IsActive || _recentAppsWindow.IsMouseOver))
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isClosingOrLaunching && IsVisible)
                {
                    Activate();
                    NativeMethods.ForceForegroundWindow(this);
                    SearchInput.Focus();
                }
            });
            return;
        }

        HideSpotlight();
    }

    private void SearchBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void FilterAppButton_Click(object sender, RoutedEventArgs e)
    {
        SetActiveFilter(_activeFilter == ResultFilter.Application ? ResultFilter.All : ResultFilter.Application, triggerSearch: true);
        SearchInput.Focus();
    }

    private void FilterFileButton_Click(object sender, RoutedEventArgs e)
    {
        SetActiveFilter(_activeFilter == ResultFilter.File ? ResultFilter.All : ResultFilter.File, triggerSearch: true);
        SearchInput.Focus();
    }

    private void FilterFolderButton_Click(object sender, RoutedEventArgs e)
    {
        SetActiveFilter(_activeFilter == ResultFilter.Folder ? ResultFilter.All : ResultFilter.Folder, triggerSearch: true);
        SearchInput.Focus();
    }

    private void SetActiveFilter(ResultFilter filter, bool triggerSearch)
    {
        _activeFilter = filter;
        FilterAppButton.IsChecked = filter == ResultFilter.Application;
        FilterFileButton.IsChecked = filter == ResultFilter.File;
        FilterFolderButton.IsChecked = filter == ResultFilter.Folder;

        ActiveFilterHintText.Text = filter switch
        {
            ResultFilter.Application => "Filtre: Uygulama (kaldırmak için tekrar tıkla)",
            ResultFilter.File => "Filtre: Dosya (kaldırmak için tekrar tıkla)",
            ResultFilter.Folder => "Filtre: Klasör (kaldırmak için tekrar tıkla)",
            _ => "Tab ile filtre değiştir"
        };

        if (triggerSearch && !string.IsNullOrWhiteSpace(SearchInput.Text))
        {
            _ = RunSearchAsync(SearchInput.Text, immediate: true);
        }
    }

    private void SearchInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchInput.Text;
        PlaceholderText.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = string.IsNullOrEmpty(query) ? Visibility.Collapsed : Visibility.Visible;

        _ = RunSearchAsync(query, immediate: false);
    }

    private async Task RunSearchAsync(string query, bool immediate)
    {
        bool hasText = !string.IsNullOrWhiteSpace(query);

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;

        if (!hasText)
        {
            ResultsList.ItemsSource = null;
            ResultsContainer.Visibility = Visibility.Collapsed;
            FilterAppLabel.Text = "Uygulama";
            FilterFileLabel.Text = "Dosya";
            FilterFolderLabel.Text = "Klasör";
            UpdateLayout();
            ShowRecentAppsBox(animate: false);
            return;
        }

        _recentAppsWindow.HideBox();

        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var token = cts.Token;
        var filter = _activeFilter;

        try
        {
            if (!immediate)
            {
                await Task.Delay(12, token);
            }
            int limit = TextNormalizer.ContainsWildcard(query) ? 250 : 50;
            var resultSet = await Task.Run(() => _searchCoordinator.SearchWithCounts(query, limit, filter), token);
            if (token.IsCancellationRequested) return;

            ApplySearchResults(resultSet);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke
        }
    }

    private void ApplySearchResults(SearchResultSet resultSet)
    {
        ResultsContainer.Visibility = Visibility.Visible;

        FilterAppLabel.Text = $"Uygulama ({resultSet.AppCount})";
        FilterFileLabel.Text = $"Dosya ({resultSet.FileCount})";
        FilterFolderLabel.Text = $"Klasör ({resultSet.FolderCount})";

        var results = resultSet.Items;
        if (results.Count == 0)
        {
            SplitResultsGrid.Visibility = Visibility.Collapsed;
            EmptyStatePanel.Visibility = Visibility.Visible;
            EmptyStateSubtext.Text = _searchCoordinator.IsIndexing
                ? $"Dosyalar indeksleniyor ({_searchCoordinator.IndexedFileCount:N0} öğe tarandı)..."
                : _activeFilter != ResultFilter.All
                    ? "Seçili filtrede sonuç yok — tüm sonuçlar için aktif filtreye tekrar tıklayın veya Tab'a basın"
                    : "Farklı bir anahtar kelime veya *.uzantı deneyin";
            FooterStatusText.Text = $"0 sonuç • {_searchCoordinator.IndexedAppCount + _searchCoordinator.IndexedFileCount:N0} öğe";
            ResultsList.ItemsSource = null;
            return;
        }

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        SplitResultsGrid.Visibility = Visibility.Visible;

        ResultsList.ItemsSource = results;
        ResultsList.SelectedIndex = 0;
        ResultsList.ScrollIntoView(results[0]);

        int totalIndexed = _searchCoordinator.IndexedAppCount + _searchCoordinator.IndexedFileCount;
        FooterStatusText.Text = $"{results.Count} sonuç • {totalIndexed:N0} öğe";
    }

    private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultsList.SelectedItem is not SearchItem item)
            return;

        UpdatePreviewPane(item);
    }

    private void UpdatePreviewPane(SearchItem item)
    {
        PreviewTitle.Text = item.Title;
        PreviewCategory.Text = item.CategoryLabel;
        PreviewSize.Text = item.FormattedSize;
        PreviewModified.Text = item.FormattedModified;
        PreviewPath.Text = item.IsShellApp
            ? item.FullPath
            : string.IsNullOrEmpty(item.LaunchArguments)
                ? item.FullPath
                : $"\"{item.FullPath}\" {item.LaunchArguments}";

        OpenActionButton.Content = item.ActionHint;
        RevealActionButton.Visibility = (item.Category == SearchCategory.Calculation ||
                                         item.IsShellApp ||
                                         item.FullPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
                                         item.FullPath.StartsWith("ms-", StringComparison.OrdinalIgnoreCase))
            ? Visibility.Collapsed
            : Visibility.Visible;

        PreviewFallbackGlyph.Text = item.FallbackGlyph;

        if (item.Category == SearchCategory.Calculation)
        {
            PreviewImage.Source = null;
            PreviewFallbackGlyph.Visibility = Visibility.Visible;
        }
        else
        {
            var img = item.GetPreviewImage();
            PreviewImage.Source = img;
            PreviewFallbackGlyph.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;

            if (img == null)
            {
                item.PropertyChanged -= OnSelectedItemPropertyChanged;
                item.PropertyChanged += OnSelectedItemPropertyChanged;
            }
        }
    }

    private void OnSelectedItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchItem.Icon) &&
            sender is SearchItem item &&
            ReferenceEquals(ResultsList.SelectedItem, item))
        {
            item.PropertyChanged -= OnSelectedItemPropertyChanged;
            var img = item.GetPreviewImage();
            PreviewImage.Source = img;
            PreviewFallbackGlyph.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HideSpotlight();
            return;
        }

        // Keyboard navigation for the separate 10 Recent Apps box when SearchInput is empty
        if (string.IsNullOrEmpty(SearchInput.Text) && _recentAppsWindow.IsVisible && _recentAppsWindow.ItemCount > 0)
        {
            int rCount = _recentAppsWindow.ItemCount;
            int rIdx = _recentAppsWindow.SelectedIndex;

            if (e.Key == Key.Down)
            {
                e.Handled = true;
                if (rIdx < 0)
                    _recentAppsWindow.SelectedIndex = 0;
                else if (rIdx + 5 < rCount)
                    _recentAppsWindow.SelectedIndex = rIdx + 5;
                return;
            }

            if (e.Key == Key.Up && rIdx >= 0)
            {
                e.Handled = true;
                _recentAppsWindow.SelectedIndex = rIdx >= 5 ? rIdx - 5 : -1;
                return;
            }

            if (e.Key == Key.Right)
            {
                e.Handled = true;
                _recentAppsWindow.SelectedIndex = rIdx < 0 ? 0 : (rIdx + 1) % rCount;
                return;
            }

            if (e.Key == Key.Left && rIdx >= 0)
            {
                e.Handled = true;
                _recentAppsWindow.SelectedIndex = rIdx == 0 ? rCount - 1 : rIdx - 1;
                return;
            }

            if (e.Key == Key.Enter && _recentAppsWindow.SelectedApp is SearchItem recentSelected)
            {
                e.Handled = true;
                bool runAdmin = (Keyboard.Modifiers & ModifierKeys.Control) != 0 &&
                                (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                ExecuteSelectedItem(recentSelected, runAsAdmin: runAdmin);
                return;
            }
        }

        // Tab / Shift+Tab cycles through filters (All -> Uygulama -> Dosya -> Klasör -> All) when results panel is visible
        if (e.Key == Key.Tab && ResultsContainer.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            bool reverse = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            int nextVal = reverse
                ? (((int)_activeFilter + 3) % 4)
                : (((int)_activeFilter + 1) % 4);
            SetActiveFilter((ResultFilter)nextVal, triggerSearch: true);
            return;
        }

        int count = ResultsList.Items.Count;

        if (e.Key == Key.Down && count > 0)
        {
            e.Handled = true;
            int next = (ResultsList.SelectedIndex + 1) % count;
            ResultsList.SelectedIndex = next;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            return;
        }

        if (e.Key == Key.Up && count > 0)
        {
            e.Handled = true;
            int prev = ResultsList.SelectedIndex <= 0 ? count - 1 : ResultsList.SelectedIndex - 1;
            ResultsList.SelectedIndex = prev;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            return;
        }

        if (e.Key == Key.PageDown && count > 0)
        {
            e.Handled = true;
            int next = Math.Min(count - 1, ResultsList.SelectedIndex + 6);
            ResultsList.SelectedIndex = next;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            return;
        }

        if (e.Key == Key.PageUp && count > 0)
        {
            e.Handled = true;
            int prev = Math.Max(0, ResultsList.SelectedIndex - 6);
            ResultsList.SelectedIndex = prev;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            return;
        }

        if (e.Key == Key.Enter && ResultsList.SelectedItem is SearchItem selected)
        {
            e.Handled = true;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            if (ctrl && !shift)
            {
                RevealSelectedItem(selected);
            }
            else
            {
                ExecuteSelectedItem(selected, runAsAdmin: ctrl && shift);
            }
            return;
        }

        if (e.Key == Key.C &&
            (Keyboard.Modifiers & ModifierKeys.Control) != 0 &&
            SearchInput.SelectionLength == 0 &&
            ResultsList.SelectedItem is SearchItem copyItem)
        {
            e.Handled = true;
            try
            {
                Clipboard.SetText(copyItem.FullPath);
                FooterStatusText.Text = "✓ Yol panoya kopyalandı!";
            }
            catch
            {
                // Ignore clipboard lock
            }
        }
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultsList.SelectedItem is SearchItem selected)
        {
            ExecuteSelectedItem(selected, runAsAdmin: false);
        }
    }

    private void ResultIcon_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is SearchItem item)
        {
            e.Handled = true;
            ExecuteSelectedItem(item, runAsAdmin: false);
        }
    }

    private void OpenActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is SearchItem selected)
        {
            ExecuteSelectedItem(selected, runAsAdmin: false);
        }
    }

    private void RevealActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is SearchItem selected)
        {
            RevealSelectedItem(selected);
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        SearchInput.Focus();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        HideSpotlight();
        OpenSettingsRequested?.Invoke();
    }

    private void ExecuteSelectedItem(SearchItem item, bool runAsAdmin)
    {
        _isClosingOrLaunching = true;
        _searchCoordinator.RecordAppLaunch(item);
        HideSpotlight();
        LaunchService.Execute(item, runAsAdmin);
    }

    private void RevealSelectedItem(SearchItem item)
    {
        _isClosingOrLaunching = true;
        HideSpotlight();
        LaunchService.RevealInExplorer(item);
    }
}
