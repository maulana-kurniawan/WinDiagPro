using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class DashboardPage : Page, ILocalizablePage
{
    private static bool _initialQuickScanDone;
    private static bool _hasQuickStats;
    private static bool _lastHasBattery;
    private static int _lastBatCharge;
    private static double _lastBatHealth;
    private static int _lastDriveCount;
    private static int _lastUnhealthyDrives;
    private bool _headerLoaded;
    private int _currentCardColumns = 2;
    private bool? _heroStacked;
    private int _lastStatsTier = -1;

    public DashboardPage()
    {
        InitializeComponent();
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        bool stackHero = w < 820;
        if (_heroStacked != stackHero)
        {
            _heroStacked = stackHero;
            HeroActionPanel.Width = stackHero ? double.NaN : 164;
            HeroActionPanel.HorizontalAlignment = stackHero ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            ResponsiveLayoutHelper.ApplyTwoPartSplit(
                HeroOuterGrid, HeroIdentityGrid, HeroActionPanel,
                isStacked: stackHero,
                wideFirstCol: new GridLength(1, GridUnitType.Star),
                wideSecondCol: new GridLength(164),
                colSpacing: 18, rowSpacing: 14);
            HeroLogoBox.Width = HeroLogoBox.Height = stackHero ? 52 : 64;
        }

        int statsTier = w < 560 ? 0 : (w < 680 ? 1 : (w < 900 ? 2 : 3));
        if (_lastStatsTier != statsTier)
        {
            _lastStatsTier = statsTier;
            ResponsiveLayoutHelper.ApplyTwoPartSplit(
                DeviceTitleGrid, DeviceTitleText, OsBadgeBorder,
                isStacked: w < 680,
                wideFirstCol: new GridLength(1, GridUnitType.Star),
                wideSecondCol: GridLength.Auto,
                colSpacing: 10, rowSpacing: 4);

            ResponsiveLayoutHelper.ApplyUniformGrid(
                HeroStatsGrid,
                [StatCompletedItem, StatBatteryItem, StatStorageItem],
                columns: w < 560 ? 1 : (w < 900 ? 2 : 3),
                colSpacing: 14, rowSpacing: 6);
        }

        int desiredCols = w < 680 ? 1 : (w >= 1480 ? 4 : 2);
        if (_currentCardColumns != desiredCols)
        {
            _currentCardColumns = desiredCols;
            RenderModuleCards();
        }
    }

    public void ApplyLocalization()
    {
        QuickScanText.Text = Loc.T("Quick Scan", "Scan Cepat");
        SuiteTitleText.Text = Loc.T("Hardware Diagnostic Suite", "Suite Diagnostik Hardware");
        SuiteSubtitleText.Text = Loc.T(
            "Select a module below to run interactive hardware tests or view in-depth health reports.",
            "Pilih modul di bawah ini untuk menjalankan tes interaktif atau melihat laporan kesehatan mendalam.");

        if (!_headerLoaded)
        {
            DeviceTitleText.Text = Loc.T("Scanning Device...", "Memindai Perangkat...");
        }

        UpdateQuickStatsText();
        RenderModuleCards();
    }

    private void UpdateQuickStatsText()
    {
        if (!_hasQuickStats)
        {
            QuickBatteryText.Text = Loc.T("Battery: Loading...", "Baterai: Memuat...");
            QuickStorageText.Text = Loc.T("Storage: Loading...", "Storage: Memuat...");
            return;
        }

        QuickBatteryText.Text = _lastHasBattery
            ? Loc.T(
                $"Battery: {_lastBatCharge}% (Health {_lastBatHealth:0.#}%)",
                $"Baterai: {_lastBatCharge}% (Health {_lastBatHealth:0.#}%)")
            : Loc.T("Battery: Desktop / AC Only", "Baterai: Desktop / AC Only");

        QuickStorageText.Text = Loc.T(
            $"Storage: {_lastDriveCount} Drive(s) ({(_lastUnhealthyDrives == 0 ? "All Healthy" : $"{_lastUnhealthyDrives} Attention")})",
            $"Storage: {_lastDriveCount} Drive ({(_lastUnhealthyDrives == 0 ? "Semua Sehat" : $"{_lastUnhealthyDrives} Perhatian")})");
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        DiagnosticStateService.Instance.StateChanged += OnDiagnosticStateChanged;
        ApplyLocalization();
        await LoadSystemHeaderAsync();

        if (!_initialQuickScanDone)
        {
            _initialQuickScanDone = true;
            await RunQuickHealthScanAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        DiagnosticStateService.Instance.StateChanged -= OnDiagnosticStateChanged;
    }

    private void OnDiagnosticStateChanged()
    {
        DispatcherQueue.TryEnqueue(RenderModuleCards);
    }

    private async Task LoadSystemHeaderAsync()
    {
        var info = await SystemInfoService.GetOverviewAsync();
        _headerLoaded = true;
        DeviceTitleText.Text = $"{info.Manufacturer} {info.Model}".Trim();
        OsBadgeText.Text = info.OsVersion;
        HardwareSummaryText.Text = $"{info.CpuName}  •  {info.GpuName}  •  {info.RamSummary}";
    }

    private async void QuickScanButton_Click(object sender, RoutedEventArgs e)
    {
        await RunQuickHealthScanAsync();
    }

    private async Task RunQuickHealthScanAsync()
    {
        QuickScanButton.IsEnabled = false;
        QuickScanProgress.IsIndeterminate = true;

        try
        {
            var batTask = new BatteryService().LoadFullReportAsync();
            var diskTask = new StorageService().ScanDrivesAsync();
            var fanService = new FanService();
            var fanTask = fanService.ReadSnapshotAsync();

            await Task.WhenAll(batTask, diskTask, fanTask);

            var bat = batTask.Result;
            _lastHasBattery = bat.Live.HasBattery;
            if (bat.Live.HasBattery)
            {
                _lastBatCharge = bat.Live.ChargePercent;
                _lastBatHealth = bat.Live.HealthPercent;
                var status = bat.Live.HealthPercent >= 75 ? TestStatus.Passed : TestStatus.Warning;
                DiagnosticStateService.Instance.UpdateStatus(
                    ModuleKey.Battery,
                    status,
                    $"Health {bat.Live.HealthPercent:0.#}% • {bat.Live.ChargePercent}%",
                    Loc.T(
                        $"{bat.Live.FullChargeCapacityMwh:N0} / {bat.Live.DesignCapacityMwh:N0} mWh • {bat.Live.CycleCount} cycles",
                        $"{bat.Live.FullChargeCapacityMwh:N0} / {bat.Live.DesignCapacityMwh:N0} mWh • {bat.Live.CycleCount} siklus"),
                    bat.Live.HealthPercent);
            }
            else
            {
                DiagnosticStateService.Instance.UpdateStatus(
                    ModuleKey.Battery,
                    TestStatus.Passed,
                    "AC Power",
                    Loc.T("Device without internal battery", "Perangkat tanpa baterai internal"));
            }

            var drives = diskTask.Result;
            var physicalDrives = drives.Where(d => d.MediaKind != StorageMediaKind.Virtual).ToList();
            int unhealthy = physicalDrives.Count(d => d.HealthStatus != "Healthy" || d.PredictFailure);
            _lastDriveCount = physicalDrives.Count;
            _lastUnhealthyDrives = unhealthy;
            _hasQuickStats = true;
            UpdateQuickStatsText();

            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Storage,
                unhealthy == 0 ? TestStatus.Passed : TestStatus.Warning,
                unhealthy == 0
                    ? Loc.T($"{physicalDrives.Count} Drive(s) Healthy", $"{physicalDrives.Count} Drive Sehat")
                    : Loc.T($"{unhealthy} Need Attention", $"{unhealthy} Perlu Perhatian"),
                string.Join(" • ", physicalDrives.Take(2).Select(d => $"{d.MediaKindLabel}: {d.FriendlyName}")),
                unhealthy == 0 ? 100 : 60);

            var fanSnap = fanTask.Result;
            int fanCount = fanSnap.Fans.Count;
            string fanDetail = fanSnap.HasHardwareRpmSensors
                ? string.Join(" • ", fanSnap.Fans.Take(2).Select(f => $"{f.Name}: {f.Rpm:0} RPM"))
                : Loc.T($"{fanCount} cooling fan(s) detected", $"{fanCount} perangkat pendingin terdeteksi");
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Fan,
                fanCount > 0 ? TestStatus.Passed : TestStatus.Warning,
                Loc.T($"{fanCount} Fan(s) Detected", $"{fanCount} Kipas Terdeteksi"),
                fanDetail,
                fanCount > 0 ? 100 : 40);

            fanService.Dispose();
        }
        catch { }
        finally
        {
            QuickScanProgress.IsIndeterminate = false;
            QuickScanProgress.Value = 100;
            QuickScanButton.IsEnabled = true;
            RenderModuleCards();
        }
    }

    private void RenderModuleCards()
    {
        ModulesGrid.Children.Clear();
        ModulesGrid.RowDefinitions.Clear();
        ModulesGrid.ColumnDefinitions.Clear();

        var modules = DiagnosticStateService.Instance.GetAllModules();
        int checkedCount = modules.Count(m => m.Status != TestStatus.Untested);
        CompletedCountText.Text = Loc.T(
            $"{checkedCount} / {modules.Count} Modules Checked",
            $"{checkedCount} / {modules.Count} Modul Diperiksa");

        int cols = Math.Max(1, _currentCardColumns);
        for (int c = 0; c < cols; c++)
        {
            ModulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        int rowCount = (modules.Count + cols - 1) / cols;
        for (int r = 0; r < rowCount; r++)
        {
            ModulesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (int i = 0; i < modules.Count; i++)
        {
            var cardBtn = BuildModuleCard(modules[i]);
            Grid.SetRow(cardBtn, i / cols);
            Grid.SetColumn(cardBtn, i % cols);
            ModulesGrid.Children.Add(cardBtn);
        }
    }

    private Button BuildModuleCard(ModuleSummary mod)
    {
        Color accent = ParseHex(mod.AccentHex);
        (Color badgeBg, Color badgeFg) = mod.Status switch
        {
            TestStatus.Passed => (Color.FromArgb(42, 34, 197, 94), Color.FromArgb(255, 74, 222, 128)),
            TestStatus.Warning => (Color.FromArgb(42, 245, 158, 11), Color.FromArgb(255, 251, 191, 36)),
            TestStatus.Failed => (Color.FromArgb(42, 244, 63, 94), Color.FromArgb(255, 251, 113, 133)),
            TestStatus.Testing => (Color.FromArgb(42, 14, 165, 233), Color.FromArgb(255, 56, 189, 248)),
            _ => (Color.FromArgb(30, 148, 163, 184), Color.FromArgb(255, 148, 163, 184))
        };

        var root = new Grid
        {
            RowSpacing = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top row: Icon preview + Title/Subtitle + Status badge
        var topRow = new Grid { ColumnSpacing = 12 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        UIElement iconEl = mod.Key == ModuleKey.Fan
            ? new Viewbox
            {
                Width = 22,
                Height = 22,
                Child = new PathIcon
                {
                    Foreground = new SolidColorBrush(accent),
                    Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(
                        typeof(Geometry),
                        "M12,10.5 A1.5,1.5 0 1,1 12,13.5 A1.5,1.5 0 1,1 12,10.5 M12,2 C15.2,2 16.5,5.5 14,8.8 C13.3,9.7 12.6,10 12,10 C10.4,10 9.6,8.2 9.6,5.5 C9.6,3.5 10.6,2 12,2 M22,12 C22,15.2 18.5,16.5 15.2,14 C14.3,13.3 14,12.6 14,12 C14,10.4 15.8,9.6 18.5,9.6 C20.5,9.6 22,10.6 22,12 M12,22 C8.8,22 7.5,18.5 10,15.2 C10.7,14.3 11.4,14 12,14 C13.6,14 14.4,15.8 14.4,18.5 C14.4,20.5 13.4,22 12,22 M2,12 C2,8.8 5.5,7.5 8.8,10 C9.7,10.7 10,11.4 10,12 C10,13.6 8.2,14.4 5.5,14.4 C3.5,14.4 2,13.4 2,12 Z")
                }
            }
            : new FontIcon
            {
                Glyph = mod.Glyph,
                FontSize = 21,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

        var iconBox = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(42, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            Child = iconEl
        };
        Grid.SetColumn(iconBox, 0);
        topRow.Children.Add(iconBox);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        titles.Children.Add(new TextBlock { Text = mod.Title, FontSize = 15.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        titles.Children.Add(new TextBlock { Text = mod.Subtitle, FontSize = 11.5, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(titles, 1);
        topRow.Children.Add(titles);

        var badge = new Border
        {
            Background = new SolidColorBrush(badgeBg),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = mod.StatusText,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(badgeFg)
            }
        };
        Grid.SetColumn(badge, 2);
        topRow.Children.Add(badge);

        Grid.SetRow(topRow, 0);
        root.Children.Add(topRow);

        // Middle detail text
        var detail = new TextBlock
        {
            Text = mod.DetailText,
            FontSize = 12,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetRow(detail, 1);
        root.Children.Add(detail);

        // Footer action row
        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bar = new ProgressBar
        {
            Value = mod.Progress,
            Maximum = 100,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Foreground = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(bar, 0);
        footer.Children.Add(bar);

        var openRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        openRow.Children.Add(new TextBlock { Text = Loc.T("Open Test", "Buka Tes"), FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(accent) });
        openRow.Children.Add(new FontIcon { Glyph = "\uE76C", FontSize = 10, Foreground = new SolidColorBrush(accent) });
        Grid.SetColumn(openRow, 1);
        footer.Children.Add(openRow);

        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        var button = new Button
        {
            Content = root,
            MinHeight = 148,
            Padding = new Thickness(18, 16, 18, 16),
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        button.Click += (_, _) => App.MainWindowInstance?.NavigateToModule(mod.Key);
        return button;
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
