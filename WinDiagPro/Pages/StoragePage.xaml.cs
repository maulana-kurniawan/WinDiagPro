using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class StoragePage : Page
{
    private readonly StorageService _storageService = new();
    private List<StorageDriveInfo> _drives = new();
    private StorageDriveInfo? _selectedDrive;
    private CancellationTokenSource? _benchCts;

    public StoragePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ScanDrivesAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _benchCts?.Cancel();
    }

    private async void ScanDrivesButton_Click(object sender, RoutedEventArgs e)
    {
        await ScanDrivesAsync();
    }

    private void ElevateAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationHelper.RestartAsAdministrator())
        {
            App.MainWindowInstance?.Close();
        }
    }

    private async Task ScanDrivesAsync()
    {
        StorageLoadingBar.Visibility = Visibility.Visible;
        ScanDrivesButton.IsEnabled = false;
        try
        {
            _drives = await _storageService.ScanDrivesAsync();
            DriveListHeader.Text = $"Drive Terdeteksi ({_drives.Count})";

            bool anyDeepSmart = _drives.Any(d => d.HasDeepSmartData);
            AdminSmartBanner.IsOpen = !ElevationHelper.IsAdministrator() && !anyDeepSmart;

            RenderDriveCards();
            if (_drives.Count > 0)
            {
                SelectDrive(_drives[0]);
            }

            var physical = _drives.Where(d => d.MediaKind != StorageMediaKind.Virtual).ToList();
            int issues = physical.Count(d => d.HealthStatus != "Healthy" || d.PredictFailure);
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Storage,
                issues == 0 ? TestStatus.Passed : TestStatus.Warning,
                issues == 0 ? $"{physical.Count} Drive Sehat" : $"{issues} Perlu Perhatian",
                string.Join(" • ", physical.Take(2).Select(d => $"{d.MediaKindLabel}: {d.FriendlyName}")),
                issues == 0 ? 100 : 60);
        }
        finally
        {
            StorageLoadingBar.Visibility = Visibility.Collapsed;
            ScanDrivesButton.IsEnabled = true;
        }
    }

    private void RenderDriveCards()
    {
        DrivesListPanel.Children.Clear();
        foreach (var d in _drives)
        {
            bool isSelected = _selectedDrive == d;
            Color kindColor = GetMediaColor(d.MediaKind);
            Color healthColor = d.HealthStatus == "Healthy" && !d.PredictFailure
                ? Color.FromArgb(255, 74, 222, 128)
                : Color.FromArgb(255, 251, 191, 36);

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBox = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(40, kindColor.R, kindColor.G, kindColor.B)),
                Child = new FontIcon
                {
                    Glyph = GetMediaGlyph(d.MediaKind),
                    FontSize = 19,
                    Foreground = new SolidColorBrush(kindColor)
                }
            };
            grid.Children.Add(iconBox);

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            infoStack.Children.Add(new TextBlock { Text = d.FriendlyName, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });

            string letters = d.Partitions.Count > 0 ? $" ({string.Join(", ", d.Partitions.Select(p => p.DriveLetter))})" : "";
            infoStack.Children.Add(new TextBlock
            {
                Text = $"{d.MediaKindLabel} • {d.SizeFormatted}{letters}",
                FontSize = 11.5,
                Opacity = 0.72,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(infoStack, 1);
            grid.Children.Add(infoStack);

            var rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 2 };
            rightStack.Children.Add(new TextBlock
            {
                Text = d.HealthPercent.HasValue ? $"{d.HealthPercent}%" : d.HealthStatus,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(healthColor),
                HorizontalAlignment = HorizontalAlignment.Right
            });
            if (d.TemperatureC.HasValue)
            {
                rightStack.Children.Add(new TextBlock
                {
                    Text = $"{d.TemperatureC} °C",
                    FontSize = 11,
                    Opacity = 0.8,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
            }
            Grid.SetColumn(rightStack, 2);
            grid.Children.Add(rightStack);

            var btn = new Button
            {
                Content = grid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                BorderBrush = new SolidColorBrush(isSelected
                    ? kindColor
                    : Color.FromArgb(35, 255, 255, 255))
            };
            btn.Click += (_, _) => SelectDrive(d);
            DrivesListPanel.Children.Add(btn);
        }
    }

    private void SelectDrive(StorageDriveInfo d)
    {
        _selectedDrive = d;
        RenderDriveCards();

        Color kindColor = GetMediaColor(d.MediaKind);
        SelectedDriveIconBox.Background = new SolidColorBrush(Color.FromArgb(42, kindColor.R, kindColor.G, kindColor.B));
        SelectedDriveIcon.Glyph = GetMediaGlyph(d.MediaKind);
        SelectedDriveIcon.Foreground = new SolidColorBrush(kindColor);

        DetailModelText.Text = d.Model;
        DetailMediaText.Text = $"{d.MediaKindLabel} • {d.BusTypeName}";
        DetailMetaText.Text = $"Disk #{d.DiskNumber}  •  Firmware: {d.FirmwareVersion}  •  Serial: {d.SerialNumber}  •  Status: {d.OperationalStatus}";
        DetailTelemetrySource.Text = $"Sumber Telemetri: {d.TelemetrySource}";

        bool ok = d.HealthStatus == "Healthy" && !d.PredictFailure;
        Color healthColor = ok ? Color.FromArgb(255, 74, 222, 128) : Color.FromArgb(255, 251, 191, 36);
        DetailHealthPill.Background = new SolidColorBrush(Color.FromArgb(38, healthColor.R, healthColor.G, healthColor.B));
        DetailHealthPercentText.Text = d.HealthPercent.HasValue ? $"{d.HealthPercent}%" : "-";
        DetailHealthPercentText.Foreground = new SolidColorBrush(healthColor);
        DetailHealthStatusText.Text = d.PredictFailure ? "SMART Warning" : d.HealthStatus;
        DetailHealthStatusText.Foreground = new SolidColorBrush(healthColor);

        KpiSizeText.Text = d.SizeFormatted;
        KpiTempText.Text = d.TemperatureC.HasValue ? $"{d.TemperatureC} °C" : "N/A";
        KpiWearText.Text = d.WearPercent.HasValue ? $"{d.WearPercent}% terpakai" : "N/A";
        KpiPohText.Text = d.PowerOnHours.HasValue ? $"{d.PowerOnHours:N0} jam" : "N/A";
        KpiTbwText.Text = d.TotalWrittenTb.HasValue ? $"{d.TotalWrittenTb:0.00} TB" : "N/A";

        BenchResultText.Text = "";
        RenderPartitions(d);
        RenderSmartTable(d);
    }

    private void RenderPartitions(StorageDriveInfo d)
    {
        PartitionsPanel.Children.Clear();
        if (d.Partitions.Count == 0)
        {
            PartitionsPanel.Children.Add(new TextBlock { Text = "Tidak ada partisi dengan huruf drive terpasang pada disk ini.", Opacity = 0.65, FontSize = 12.5 });
            return;
        }

        foreach (var p in d.Partitions)
        {
            var box = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12)
            };

            var stack = new StackPanel { Spacing = 8 };
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new StackPanel { Spacing = 2 };
            title.Children.Add(new TextBlock { Text = p.SummaryText, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            title.Children.Add(new TextBlock { Text = $"File System: {p.FileSystem}  •  Tersisa: {StoragePartitionInfo.FormatSize(p.FreeBytes)} ({100 - p.UsedPercent:0.#}% bebas)", FontSize = 11.5, Opacity = 0.72 });
            top.Children.Add(title);

            var benchBtn = new Button
            {
                Content = "Tes Baca Cepat",
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12
            };
            benchBtn.Click += async (_, _) => await RunQuickReadBenchAsync(p.DriveLetter, benchBtn);
            Grid.SetColumn(benchBtn, 1);
            top.Children.Add(benchBtn);

            stack.Children.Add(top);
            stack.Children.Add(new ProgressBar
            {
                Maximum = 100,
                Value = p.UsedPercent,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Foreground = new SolidColorBrush(p.UsedPercent > 88
                    ? Color.FromArgb(255, 244, 63, 94)
                    : Color.FromArgb(255, 14, 165, 233))
            });

            box.Child = stack;
            PartitionsPanel.Children.Add(box);
        }
    }

    private async Task RunQuickReadBenchAsync(string driveLetter, Button btn)
    {
        _benchCts?.Cancel();
        _benchCts = new CancellationTokenSource();
        btn.IsEnabled = false;
        BenchResultText.Text = $"Mengukur kecepatan baca {driveLetter}...";
        try
        {
            double mbps = await _storageService.MeasureQuickReadSpeedMbpsAsync(driveLetter, _benchCts.Token);
            BenchResultText.Text = mbps > 0
                ? $"Kecepatan Baca {driveLetter}: {mbps:0.0} MB/s"
                : $"Tidak dapat mengukur {driveLetter}";
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    private void RenderSmartTable(StorageDriveInfo d)
    {
        SmartAttributesPanel.Children.Clear();
        if (d.SmartAttributes.Count == 0)
        {
            string msg = d.MediaKind == StorageMediaKind.Virtual
                ? "Virtual disk tidak memiliki register S.M.A.R.T. fisik."
                : (ElevationHelper.IsAdministrator()
                    ? "Controller disk (mis. jembatan USB) tidak mengekspos tabel S.M.A.R.T. mentah. Status kesehatan Windows: " + d.HealthStatus
                    : "Aktifkan Mode Admin di kanan atas untuk membaca tabel atribut S.M.A.R.T. lengkap (suhu, TBW, wear level, jam pakai, dan sektor).");

            SmartAttributesPanel.Children.Add(new TextBlock
            {
                Text = msg,
                FontSize = 12.5,
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var attr in d.SmartAttributes)
        {
            Color stColor = attr.IsCritical
                ? Color.FromArgb(255, 251, 113, 133)
                : attr.IsWarning ? Color.FromArgb(255, 251, 191, 36) : Color.FromArgb(255, 74, 222, 128);

            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });

            row.Children.Add(new TextBlock { Text = attr.Id, FontFamily = new FontFamily("Consolas"), FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });

            var nameTxt = new TextBlock { Text = attr.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(nameTxt, 1);
            row.Children.Add(nameTxt);

            var valTxt = new TextBlock { Text = attr.ValueDisplay, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(valTxt, 2);
            row.Children.Add(valTxt);

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(35, stColor.R, stColor.G, stColor.B)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = attr.Status, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(stColor) }
            };
            Grid.SetColumn(badge, 3);
            row.Children.Add(badge);

            SmartAttributesPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 7, 10, 7),
                Child = row
            });
        }
    }

    private static Color GetMediaColor(StorageMediaKind kind) => kind switch
    {
        StorageMediaKind.NvmeSsd => Color.FromArgb(255, 14, 165, 233),
        StorageMediaKind.SataSsd => Color.FromArgb(255, 34, 197, 94),
        StorageMediaKind.Hdd => Color.FromArgb(255, 245, 158, 11),
        StorageMediaKind.UsbExternal => Color.FromArgb(255, 168, 85, 247),
        _ => Color.FromArgb(255, 148, 163, 184)
    };

    private static string GetMediaGlyph(StorageMediaKind kind) => kind switch
    {
        StorageMediaKind.NvmeSsd => "\uE950", // Solid/chip SSD icon
        StorageMediaKind.SataSsd => "\uEDA2",
        StorageMediaKind.Hdd => "\uEDA2",
        StorageMediaKind.UsbExternal => "\uE88E",
        _ => "\uE964"
    };
}
