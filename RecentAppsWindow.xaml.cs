using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinFind.Interop;
using WinFind.Models;

namespace WinFind;

public partial class RecentAppsWindow : Window
{
    private bool _backdropInitialized;

    public event Action<SearchItem>? AppClicked;

    public RecentAppsWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    public void WarmUpWindow()
    {
        var helper = new WindowInteropHelper(this);
        if (helper.Handle == IntPtr.Zero)
        {
            helper.EnsureHandle();
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        NativeMethods.MakeNoActivateToolWindow(this);
        RefreshBackdrop();
    }

    public void RefreshBackdrop()
    {
        bool isDark = NativeMethods.IsSystemDarkTheme();
        NativeMethods.ApplyWin11Backdrop(this, isDark);
        _backdropInitialized = true;
    }

    public void ShowBelow(Window searchWindow, List<SearchItem> recentApps, bool animate = true)
    {
        if (recentApps.Count == 0)
        {
            HideBox();
            return;
        }

        RecentList.ItemsSource = recentApps;
        RecentList.SelectedIndex = -1;

        SyncPosition(searchWindow);

        if (animate)
        {
            RootRecentGrid.Opacity = 0.0;
        }
        else
        {
            RootRecentGrid.BeginAnimation(OpacityProperty, null);
            RootRecentGrid.Opacity = 1.0;
        }

        if (!IsVisible)
        {
            Show();
        }

        if (!_backdropInitialized)
        {
            RefreshBackdrop();
        }

        if (animate)
        {
            var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            RootRecentGrid.BeginAnimation(OpacityProperty, fadeIn);
        }
    }

    public void SyncPosition(Window searchWindow)
    {
        const double gapDip = 10.0;
        Left = searchWindow.Left;
        double searchHeight = searchWindow.ActualHeight > 0 ? searchWindow.ActualHeight : 56.0;
        Top = searchWindow.Top + searchHeight + gapDip;
    }

    public void HideBox()
    {
        if (!IsVisible) return;
        RootRecentGrid.BeginAnimation(OpacityProperty, null);
        Hide();
    }

    public SearchItem? SelectedApp => RecentList.SelectedItem as SearchItem;
    public int SelectedIndex
    {
        get => RecentList.SelectedIndex;
        set => RecentList.SelectedIndex = value;
    }
    public int ItemCount => RecentList.Items.Count;

    private void RecentList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            var container = ItemsControl.ContainerFromElement(RecentList, dep) as ListBoxItem;
            if (container?.DataContext is SearchItem item)
            {
                e.Handled = true;
                AppClicked?.Invoke(item);
            }
        }
    }
}
