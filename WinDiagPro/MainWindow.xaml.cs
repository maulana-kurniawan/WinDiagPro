using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using WinDiagPro.Models;
using WinDiagPro.Pages;
using WinDiagPro.Services;
using WinRT.Interop;

namespace WinDiagPro;

public sealed partial class MainWindow : Window
{
    public static IntPtr CurrentHwnd { get; private set; }
    public UIElement RootElement => RootGrid;
    private bool _isDark = true;

    public MainWindow()
    {
        InitializeComponent();

        CurrentHwnd = WindowNative.GetWindowHandle(this);
        ConfigureWindowChrome();
        UpdateAdminBadge();

        Closed += MainWindow_Closed;
        ContentFrame.Navigate(typeof(DashboardPage));
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        // Trigger OnNavigatedFrom on active page so hooks, camera, audio & fan overrides release cleanly
        try { ContentFrame.Content = null; } catch { }
    }

    private void ConfigureWindowChrome()
    {
        try
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        catch { }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        try
        {
            var windowId = Win32Interop.GetWindowIdFromWindow(CurrentHwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            appWindow.Resize(new Windows.Graphics.SizeInt32(1320, 840));
            UpdateTitleBarColors(appWindow);
        }
        catch { }
    }

    private void UpdateTitleBarColors(AppWindow appWindow)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var tb = appWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = _isDark ? Colors.White : Colors.Black;
        tb.ButtonHoverForegroundColor = _isDark ? Colors.White : Colors.Black;
        tb.ButtonHoverBackgroundColor = _isDark
            ? Windows.UI.Color.FromArgb(28, 255, 255, 255)
            : Windows.UI.Color.FromArgb(20, 0, 0, 0);
    }

    private void UpdateAdminBadge()
    {
        bool isAdmin = ElevationHelper.IsAdministrator();
        if (isAdmin)
        {
            AdminStatusText.Text = "Mode Admin Aktif";
            AdminStatusIcon.Glyph = "\uE73E";
            AdminStatusButton.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 74, 222, 128));
            AdminStatusButton.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, 34, 197, 94));
        }
        else
        {
            AdminStatusText.Text = "Jalankan Admin";
            AdminStatusIcon.Glyph = "\uE72E";
            AdminStatusButton.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 251, 191, 36));
            AdminStatusButton.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(36, 245, 158, 11));
        }
    }

    public void NavigateToModule(ModuleKey key)
    {
        string tag = key.ToString();
        foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag?.ToString() == tag)
            {
                NavView.SelectedItem = item;
                break;
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        string? tag = item.Tag?.ToString();
        Type? targetPage = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Speaker" => typeof(SpeakerPage),
            "Microphone" => typeof(MicrophonePage),
            "Camera" => typeof(CameraPage),
            "Keyboard" => typeof(KeyboardPage),
            "Touchpad" => typeof(TouchpadPage),
            "Battery" => typeof(BatteryPage),
            "Storage" => typeof(StoragePage),
            "Fan" => typeof(FanPage),
            _ => null
        };

        if (targetPage is not null && ContentFrame.CurrentSourcePageType != targetPage)
        {
            ContentFrame.Navigate(targetPage, null, new EntranceNavigationTransitionInfo());
        }
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isDark = !_isDark;
        RootGrid.RequestedTheme = _isDark ? ElementTheme.Dark : ElementTheme.Light;
        ThemeToggleIcon.Glyph = _isDark ? "\uE706" : "\uE708";

        try
        {
            var windowId = Win32Interop.GetWindowIdFromWindow(CurrentHwnd);
            UpdateTitleBarColors(AppWindow.GetFromWindowId(windowId));
        }
        catch { }
    }

    private void AdminStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationHelper.IsAdministrator()) return;
        if (ElevationHelper.RestartAsAdministrator())
        {
            Close();
        }
    }
}
