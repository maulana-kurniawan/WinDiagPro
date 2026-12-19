using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using WinDiagPro.Models;
using WinDiagPro.Pages;
using WinDiagPro.Services;
using Windows.UI;
using WinRT.Interop;

namespace WinDiagPro;

public sealed partial class MainWindow : Window
{
    public static IntPtr CurrentHwnd { get; private set; }
    public UIElement RootElement => RootGrid;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private bool _isDark = true;
    private bool _isSidebarExpanded = true;
    private bool? _lastWindowNarrowBand;
    private ModuleKey _activeModule = ModuleKey.Dashboard;

    private readonly Dictionary<ModuleKey, NavItemVisual> _navVisuals = new();
    private readonly List<TextBlock> _sectionHeaders = new();

    private sealed class NavItemVisual
    {
        public required Button Button { get; init; }
        public required Grid Row { get; init; }
        public required ColumnDefinition IconCol { get; init; }
        public required ColumnDefinition LabelCol { get; init; }
        public required Border Indicator { get; init; }
        public required FrameworkElement Icon { get; init; }
        public required TextBlock Label { get; init; }
    }

    private sealed record NavEntry(ModuleKey Key, string Label, string Glyph, string ColorHex, bool IsFanPath = false);

    public MainWindow()
    {
        InitializeComponent();

        CurrentHwnd = WindowNative.GetWindowHandle(this);
        ConfigureWindowChrome();
        BuildSidebarNavigation();
        ApplyLocalization();

        Loc.LanguageChanged += OnLanguageChanged;
        RootGrid.SizeChanged += RootGrid_SizeChanged;
        SizeChanged += MainWindow_SizeChanged;
        Closed += MainWindow_Closed;
        NavigateToModule(ModuleKey.Dashboard);
    }

    private void MainWindow_SizeChanged(object sender, WindowSizeChangedEventArgs args)
    {
        UpdateWindowResponsiveShell(args.Size.Width);
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateWindowResponsiveShell(e.NewSize.Width);
    }

    private void UpdateWindowResponsiveShell(double w)
    {
        if (w <= 0) return;

        // Keep titlebar clean and collision-free on narrow windows
        TitleBarSubtitleBadge.Visibility = w < 720 ? Visibility.Collapsed : Visibility.Visible;
        AdminStatusText.Visibility = w < 580 ? Visibility.Collapsed : Visibility.Visible;

        // Auto-switch sidebar cleanly whenever window crosses the narrow/wide band (920 DIPs)
        // while still letting user toggle manually anytime within the current band.
        bool isNarrow = w < 920;
        if (_lastWindowNarrowBand != isNarrow)
        {
            _lastWindowNarrowBand = isNarrow;
            SetSidebarExpanded(!isNarrow);
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        Loc.LanguageChanged -= OnLanguageChanged;
        try { ContentFrame.Content = null; } catch { }
    }

    private void OnLanguageChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalization();
            if (ContentFrame.Content is ILocalizablePage localizable)
            {
                localizable.ApplyLocalization();
            }
        });
    }

    private void ApplyLocalization()
    {
        LanguageToggleText.Text = Loc.IsIndonesian ? "ID" : "EN";
        ToolTipService.SetToolTip(LanguageToggleButton, Loc.T("Switch to Bahasa Indonesia", "Ganti ke Bahasa Inggris (EN)"));
        ToolTipService.SetToolTip(ThemeToggleButton, Loc.T("Toggle Dark / Light Theme", "Ganti Tema Gelap / Terang"));
        ToolTipService.SetToolTip(SidebarToggleBtn, Loc.T("Expand / Collapse Sidebar", "Tampilkan / Ciutkan Sidebar"));
        UpdateAdminBadge();

        if (_sectionHeaders.Count >= 2)
        {
            _sectionHeaders[0].Text = Loc.T("INTERACTIVE TESTS", "TES INTERAKTIF");
            _sectionHeaders[1].Text = Loc.T("HARDWARE HEALTH", "KESEHATAN HARDWARE");
        }

        UpdateNavLabel(ModuleKey.Dashboard, Loc.T("Dashboard", "Dashboard"));
        UpdateNavLabel(ModuleKey.Speaker, Loc.T("Speaker & Audio", "Speaker & Audio"));
        UpdateNavLabel(ModuleKey.Microphone, Loc.T("Microphone", "Mikrofon"));
        UpdateNavLabel(ModuleKey.Camera, Loc.T("Camera", "Kamera"));
        UpdateNavLabel(ModuleKey.Keyboard, Loc.T("Keyboard", "Keyboard"));
        UpdateNavLabel(ModuleKey.Touchpad, Loc.T("Touchpad", "Touchpad"));
        UpdateNavLabel(ModuleKey.Battery, Loc.T("Battery & Health", "Baterai & Health"));
        UpdateNavLabel(ModuleKey.Storage, Loc.T("SSD & HDD Health", "SSD & HDD Health"));
        UpdateNavLabel(ModuleKey.Fan, Loc.T("Cooling & Fans", "Kipas & Pendingin"));
    }

    private void UpdateNavLabel(ModuleKey key, string text)
    {
        if (_navVisuals.TryGetValue(key, out var vis))
        {
            vis.Label.Text = text;
            ToolTipService.SetToolTip(vis.Button, text);
        }
    }

    private void LanguageToggleButton_Click(object sender, RoutedEventArgs e)
    {
        Loc.ToggleLanguage();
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

            double dpiScale = Math.Max(1.0, GetDpiForWindow(CurrentHwnd) / 96.0);
            int targetW = (int)Math.Round(1240 * dpiScale);
            int targetH = (int)Math.Round(800 * dpiScale);

            var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
            if (displayArea is not null)
            {
                int maxW = (int)(displayArea.WorkArea.Width * 0.92);
                int maxH = (int)(displayArea.WorkArea.Height * 0.92);
                targetW = Math.Min(targetW, maxW);
                targetH = Math.Min(targetH, maxH);
            }

            appWindow.Resize(new Windows.Graphics.SizeInt32(targetW, targetH));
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
            ? Color.FromArgb(28, 255, 255, 255)
            : Color.FromArgb(20, 0, 0, 0);
    }

    private void UpdateAdminBadge()
    {
        bool isAdmin = ElevationHelper.IsAdministrator();
        if (isAdmin)
        {
            AdminStatusText.Text = Loc.T("Admin Mode Active", "Mode Admin Aktif");
            AdminStatusIcon.Glyph = "\uE73E";
            AdminStatusButton.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
            AdminStatusButton.Background = new SolidColorBrush(Color.FromArgb(40, 34, 197, 94));
        }
        else
        {
            AdminStatusText.Text = Loc.T("Run as Admin", "Jalankan Admin");
            AdminStatusIcon.Glyph = "\uE72E";
            AdminStatusButton.Foreground = new SolidColorBrush(Color.FromArgb(255, 251, 191, 36));
            AdminStatusButton.Background = new SolidColorBrush(Color.FromArgb(36, 245, 158, 11));
        }
    }

    private void BuildSidebarNavigation()
    {
        NavItemsPanel.Children.Clear();
        _navVisuals.Clear();
        _sectionHeaders.Clear();

        AddNavItem(new NavEntry(ModuleKey.Dashboard, "Dashboard", "\uE80F", "#E2E8F0"));

        AddSectionHeader("TES INTERAKTIF");
        AddNavItem(new NavEntry(ModuleKey.Speaker, "Speaker & Audio", "\uE767", "#38BDF8"));
        AddNavItem(new NavEntry(ModuleKey.Microphone, "Mikrofon", "\uE720", "#2DD4BF"));
        AddNavItem(new NavEntry(ModuleKey.Camera, "Kamera", "\uE714", "#A78BFA"));
        AddNavItem(new NavEntry(ModuleKey.Keyboard, "Keyboard", "\uE765", "#34D399"));
        AddNavItem(new NavEntry(ModuleKey.Touchpad, "Touchpad", "\uEFA5", "#F472B6"));

        AddSectionHeader("KESEHATAN HARDWARE");
        AddNavItem(new NavEntry(ModuleKey.Battery, "Baterai & Health", "\uE83F", "#4ADE80"));
        AddNavItem(new NavEntry(ModuleKey.Storage, "SSD & HDD Health", "\uEDA2", "#FBBF24"));
        AddNavItem(new NavEntry(ModuleKey.Fan, "Kipas & Pendingin", "", "#22D3EE", IsFanPath: true));
    }

    private void AddSectionHeader(string title)
    {
        var header = new TextBlock
        {
            Text = title,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Opacity = 0.55,
            Margin = new Thickness(12, 12, 8, 4)
        };
        _sectionHeaders.Add(header);
        NavItemsPanel.Children.Add(header);
    }

    private void AddNavItem(NavEntry entry)
    {
        Color iconColor = ParseHex(entry.ColorHex);

        var row = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        var indicatorCol = new ColumnDefinition { Width = GridLength.Auto };
        var iconCol = new ColumnDefinition { Width = GridLength.Auto };
        var labelCol = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        row.ColumnDefinitions.Add(indicatorCol);
        row.ColumnDefinitions.Add(iconCol);
        row.ColumnDefinitions.Add(labelCol);

        var indicator = new Border
        {
            Width = 3.5,
            Height = 18,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Opacity = 0
        };
        Grid.SetColumn(indicator, 0);
        row.Children.Add(indicator);

        FrameworkElement iconEl = entry.IsFanPath
            ? new Viewbox
            {
                Width = 17,
                Height = 17,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new PathIcon
                {
                    Foreground = new SolidColorBrush(iconColor),
                    Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(
                        typeof(Geometry),
                        "M12,10.5 A1.5,1.5 0 1,1 12,13.5 A1.5,1.5 0 1,1 12,10.5 M12,2 C15.2,2 16.5,5.5 14,8.8 C13.3,9.7 12.6,10 12,10 C10.4,10 9.6,8.2 9.6,5.5 C9.6,3.5 10.6,2 12,2 M22,12 C22,15.2 18.5,16.5 15.2,14 C14.3,13.3 14,12.6 14,12 C14,10.4 15.8,9.6 18.5,9.6 C20.5,9.6 22,10.6 22,12 M12,22 C8.8,22 7.5,18.5 10,15.2 C10.7,14.3 11.4,14 12,14 C13.6,14 14.4,15.8 14.4,18.5 C14.4,20.5 13.4,22 12,22 M2,12 C2,8.8 5.5,7.5 8.8,10 C9.7,10.7 10,11.4 10,12 C10,13.6 8.2,14.4 5.5,14.4 C3.5,14.4 2,13.4 2,12 Z")
                }
            }
            : new FontIcon
            {
                Glyph = entry.Glyph,
                FontSize = 16,
                Foreground = new SolidColorBrush(iconColor),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        Grid.SetColumn(iconEl, 1);
        row.Children.Add(iconEl);

        var label = new TextBlock
        {
            Text = entry.Label,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(label, 2);
        row.Children.Add(label);

        var btn = new Button
        {
            Content = row,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 9, 10, 9)
        };
        ToolTipService.SetToolTip(btn, entry.Label);
        btn.Click += (_, _) => NavigateToModule(entry.Key);

        _navVisuals[entry.Key] = new NavItemVisual
        {
            Button = btn,
            Row = row,
            IconCol = iconCol,
            LabelCol = labelCol,
            Indicator = indicator,
            Icon = iconEl,
            Label = label
        };
        NavItemsPanel.Children.Add(btn);
    }

    public void NavigateToModule(ModuleKey key)
    {
        _activeModule = key;
        UpdateActiveNavVisual();

        Type targetPage = key switch
        {
            ModuleKey.Speaker => typeof(SpeakerPage),
            ModuleKey.Microphone => typeof(MicrophonePage),
            ModuleKey.Camera => typeof(CameraPage),
            ModuleKey.Keyboard => typeof(KeyboardPage),
            ModuleKey.Touchpad => typeof(TouchpadPage),
            ModuleKey.Battery => typeof(BatteryPage),
            ModuleKey.Storage => typeof(StoragePage),
            ModuleKey.Fan => typeof(FanPage),
            _ => typeof(DashboardPage)
        };

        if (ContentFrame.CurrentSourcePageType != targetPage)
        {
            ContentFrame.Navigate(targetPage, null, new EntranceNavigationTransitionInfo());
        }
    }

    private void UpdateActiveNavVisual()
    {
        var activeBg = new SolidColorBrush(_isDark
            ? Color.FromArgb(26, 255, 255, 255)
            : Color.FromArgb(20, 15, 23, 42));
        var idleBg = new SolidColorBrush(Colors.Transparent);

        foreach (var (key, vis) in _navVisuals)
        {
            bool selected = key == _activeModule;
            vis.Button.Background = selected ? activeBg : idleBg;
            vis.Indicator.Opacity = selected ? 1.0 : 0.0;
            vis.Label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void SidebarToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        SetSidebarExpanded(!_isSidebarExpanded);
    }

    private void SetSidebarExpanded(bool expanded)
    {
        _isSidebarExpanded = expanded;
        SidebarColumn.Width = new GridLength(expanded ? 228 : 64);
        SidebarBorder.Padding = expanded ? new Thickness(8, 10, 8, 12) : new Thickness(6, 10, 6, 12);

        SidebarToggleBtn.HorizontalAlignment = expanded ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        SidebarToggleBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        SidebarToggleBtn.Padding = expanded ? new Thickness(10, 8, 10, 8) : new Thickness(0, 8, 0, 8);

        foreach (var h in _sectionHeaders)
            h.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        foreach (var vis in _navVisuals.Values)
        {
            vis.Label.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            vis.Row.ColumnSpacing = expanded ? 12 : 0;
            vis.IconCol.Width = expanded ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            vis.LabelCol.Width = expanded ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            vis.Button.Padding = expanded ? new Thickness(6, 9, 10, 9) : new Thickness(4, 9, 4, 9);
            vis.Icon.Margin = expanded ? new Thickness(0) : new Thickness(0, 0, 3, 0);
        }

        // Ensure ContentFrame & active page re-measure cleanly after sidebar width changes
        DispatcherQueue.TryEnqueue(() =>
        {
            ContentFrame.InvalidateMeasure();
            ContentFrame.InvalidateArrange();
        });
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isDark = !_isDark;
        RootGrid.RequestedTheme = _isDark ? ElementTheme.Dark : ElementTheme.Light;
        ThemeToggleIcon.Glyph = _isDark ? "\uE706" : "\uE708";
        UpdateActiveNavVisual();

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

    private static Color ParseHex(string hex)
    {
        hex = hex.TrimStart('#');
        byte r = Convert.ToByte(hex[0..2], 16);
        byte g = Convert.ToByte(hex[2..4], 16);
        byte b = Convert.ToByte(hex[4..6], 16);
        return Color.FromArgb(255, r, g, b);
    }
}
