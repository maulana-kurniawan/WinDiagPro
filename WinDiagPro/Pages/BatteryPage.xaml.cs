using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.Foundation;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class BatteryPage : Page, ILocalizablePage
{
    private readonly BatteryService _batteryService = new();
    private BatteryReportData? _reportData;
    private DispatcherTimer? _liveTimer;
    private int _lastLayoutTier = -1;
    private bool _isCompactList;

    public BatteryPage()
    {
        InitializeComponent();
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 440 ? 0 : (w < 540 ? 1 : (w < 640 ? 2 : (w < 780 ? 3 : (w < 980 ? 4 : (w < 1180 ? 5 : 6)))));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        bool stackHeader = w < 780;
        HeaderButtonsPanel.HorizontalAlignment = stackHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, HeaderButtonsPanel,
            isStacked: stackHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 14, rowSpacing: 10);

        bool stackHero = w < 980;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeroRowGrid, HealthRingCard, LiveChargeCard,
            isStacked: stackHero,
            wideFirstCol: new GridLength(1.05, GridUnitType.Star),
            wideSecondCol: new GridLength(1.2, GridUnitType.Star),
            colSpacing: 14, rowSpacing: 14);

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HealthRingInnerGrid, HealthGaugeContainer, HealthSpecsStack,
            isStacked: w < 440,
            wideFirstCol: GridLength.Auto,
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 16, rowSpacing: 12);

        bool stackLiveHeader = w < 540;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            LiveChargeHeaderGrid, BatteryIdentityStack, PowerStatePill,
            isStacked: stackLiveHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 10, rowSpacing: 8);
        PowerStatePill.HorizontalAlignment = stackLiveHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;

        // 4 live mini metrics: 4 cols when card has plenty of width, 2x2 medium, 1 col extra-narrow
        int metricCols = w < 440 ? 1 : ((stackHero ? w >= 640 : w >= 1180) ? 4 : 2);
        ResponsiveLayoutHelper.ApplyUniformGrid(
            LiveMetricsGrid,
            [MetricVoltageCard, MetricPowerCard, MetricEstActiveCard, MetricEstDesignCard],
            columns: metricCols,
            colSpacing: 10, rowSpacing: 10);

        bool stackTabs = w < 780;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            TabsHeaderGrid, TabsButtonsGrid, ReportTimestampText,
            isStacked: stackTabs,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 12, rowSpacing: 8);
        ReportTimestampText.HorizontalAlignment = stackTabs ? HorizontalAlignment.Left : HorizontalAlignment.Right;

        bool stackTabBtns = w < 540;
        TabsButtonsGrid.HorizontalAlignment = stackTabBtns ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        var tabAlign = stackTabBtns ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        TabHistoryBtn.HorizontalAlignment = tabAlign;
        TabUsageBtn.HorizontalAlignment = tabAlign;
        TabEstimatesBtn.HorizontalAlignment = tabAlign;
        ResponsiveLayoutHelper.ApplyUniformGrid(
            TabsButtonsGrid,
            [TabHistoryBtn, TabUsageBtn, TabEstimatesBtn],
            columns: stackTabBtns ? 1 : 3,
            colSpacing: 8, rowSpacing: 6,
            useAutoColumns: !stackTabBtns);

        bool stackLegend = w < 780;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            ChartLegendHeaderGrid, ChartLegendPanel, ChartInspectorText,
            isStacked: stackLegend,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 12, rowSpacing: 6);
        ChartInspectorText.HorizontalAlignment = stackLegend ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ChartLegendPanel.Orientation = w < 440 ? Orientation.Vertical : Orientation.Horizontal;

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            EstimatesSplitGrid, EstActiveCard, EstStandbyCard,
            isStacked: w < 780,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 14, rowSpacing: 12);

        bool compactList = w < 640;
        if (_isCompactList != compactList)
        {
            _isCompactList = compactList;
            if (_reportData is not null)
            {
                RenderRecentUsageList();
                RenderDailyUsageList();
            }
        }
    }

    private void ChargeBarTrackGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_reportData is not null)
        {
            UpdateChargeBarWidth(_reportData.Live.ChargePercent);
        }
    }

    private void UpdateChargeBarWidth(int chargePercent)
    {
        double trackW = ChargeBarTrackGrid.ActualWidth > 20 ? ChargeBarTrackGrid.ActualWidth : 240;
        ChargeBarFill.Width = Math.Clamp((chargePercent / 100.0) * trackW, 8, trackW);
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("Battery Health & Interactive Analytics", "Baterai Health & Statistik Interaktif");
        PageSubtitleText.Text = Loc.T(
            "Real-time battery health analysis & full history equivalent to powercfg /batteryreport.",
            "Analisis kesehatan baterai real-time & riwayat lengkap setara powercfg /batteryreport.");
        ExportHtmlBtnText.Text = Loc.T("Export HTML Report", "Ekspor HTML Report");
        RefreshBatteryBtnText.Text = Loc.T("Refresh Data", "Perbarui Data");
        BatteryHealthHeadingText.Text = Loc.T("Battery Health", "Kesehatan Baterai");

        MetricVoltageLabel.Text = Loc.T("LIVE VOLTAGE", "TEGANGAN LIVE");
        MetricPowerLabel.Text = Loc.T("REAL-TIME POWER", "DAYA REAL-TIME");
        MetricEstActiveLabel.Text = Loc.T("EST. ACTIVE", "EST. AKTIF");
        MetricEstDesignLabel.Text = Loc.T("EST. DESIGN", "EST. DESIGN");

        TabHistoryBtn.Content = Loc.T("Capacity History", "Riwayat Kapasitas");
        TabUsageBtn.Content = Loc.T("Recent Usage", "Penggunaan Terbaru");
        TabEstimatesBtn.Content = Loc.T("Estimates & Daily Activity", "Estimasi & Aktivitas Harian");

        LegendDesignCapText.Text = Loc.T("Design Capacity (Factory Spec)", "Design Capacity (Bawaan Pabrik)");
        LegendFullCapText.Text = Loc.T("Full Charge Capacity (Actual)", "Full Charge Capacity (Aktual)");
        ChartInspectorText.Text = Loc.T("Hover over a data point for date details", "Arahkan kursor ke titik grafik untuk detail tanggal");
        RecentUsageIntroText.Text = Loc.T(
            "Recent charging & battery drain activity (from Windows Battery Report):",
            "Aktivitas pengisian & pemakaian daya terbaru (dari Windows Battery Report):");
        EstComparisonTitleText.Text = Loc.T("Active Runtime Comparison", "Perbandingan Estimasi Pemakaian Aktif");
        EstCurrentFullLabel.Text = Loc.T("At Current Full Charge", "Kapasitas Penuh Saat Ini");
        EstOriginalDesignLabel.Text = Loc.T("At Original Design Capacity", "Kapasitas Design Awal");
        EstStandbyTitleText.Text = Loc.T("Connected Standby Estimates", "Estimasi Connected Standby");
        EstStandbyFullLabel.Text = Loc.T("Standby at Full Charge", "Standby pada Full Charge");
        EstStandbyDesignLabel.Text = Loc.T("Standby at Design Capacity", "Standby pada Design Capacity");
        DailyUsageHeadingText.Text = Loc.T("Daily Usage Summary (Last 7 Days)", "Ringkasan Penggunaan Harian (7 Hari Terakhir)");

        if (_reportData is not null)
        {
            ApplyLiveSnapshotUi(_reportData.Live);
            ApplyEstimatesUi(_reportData);
            RenderCapacityHistoryChart();
            RenderRecentUsageList();
            RenderDailyUsageList();
            ReportTimestampText.Text = Loc.T(
                $"Report updated: {_reportData.ReportGeneratedAt:dd MMM yyyy HH:mm:ss}",
                $"Laporan diperbarui: {_reportData.ReportGeneratedAt:dd MMM yyyy HH:mm:ss}");
        }
        else
        {
            BatteryNameText.Text = Loc.T("Detecting Battery...", "Mendeteksi Baterai...");
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyLocalization();
        await LoadFullBatteryDataAsync();

        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _liveTimer.Tick += LiveTimer_Tick;
        _liveTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _liveTimer?.Stop();
        _liveTimer = null;
    }

    private async void RefreshBatteryButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadFullBatteryDataAsync();
    }

    private async void LiveTimer_Tick(object? sender, object e)
    {
        if (_reportData is null) return;
        var snap = await Task.Run(() => _batteryService.GetLiveSnapshot());

        // Preserve static XML specs if live WMI omitted DesignCapacity / Manufacturer
        if (snap.DesignCapacityMwh <= 0) snap.DesignCapacityMwh = _reportData.Live.DesignCapacityMwh;
        if (snap.FullChargeCapacityMwh <= 0) snap.FullChargeCapacityMwh = _reportData.Live.FullChargeCapacityMwh;
        if (snap.Manufacturer == "-") snap.Manufacturer = _reportData.Live.Manufacturer;
        if (snap.SerialNumber == "-") snap.SerialNumber = _reportData.Live.SerialNumber;
        if (snap.Chemistry == "-") snap.Chemistry = _reportData.Live.Chemistry;
        if (snap.CycleCount == 0 && _reportData.Live.CycleCount > 0) snap.CycleCount = _reportData.Live.CycleCount;

        _reportData.Live = snap;
        ApplyLiveSnapshotUi(snap);
    }

    private async Task LoadFullBatteryDataAsync()
    {
        LoadingBar.Visibility = Visibility.Visible;
        RefreshBatteryButton.IsEnabled = false;
        try
        {
            _reportData = await _batteryService.LoadFullReportAsync();
            ApplyLiveSnapshotUi(_reportData.Live);
            ApplyEstimatesUi(_reportData);
            RenderCapacityHistoryChart();
            RenderRecentUsageList();
            RenderDailyUsageList();
            ReportTimestampText.Text = Loc.T(
                $"Report updated: {_reportData.ReportGeneratedAt:dd MMM yyyy HH:mm:ss}",
                $"Laporan diperbarui: {_reportData.ReportGeneratedAt:dd MMM yyyy HH:mm:ss}");

            if (_reportData.Live.HasBattery)
            {
                var st = _reportData.Live.HealthPercent >= 75 ? TestStatus.Passed : TestStatus.Warning;
                DiagnosticStateService.Instance.UpdateStatus(
                    ModuleKey.Battery,
                    st,
                    $"Health {_reportData.Live.HealthPercent:0.#}% • {_reportData.Live.ChargePercent}%",
                    Loc.T(
                        $"{_reportData.Live.FullChargeCapacityMwh:N0} / {_reportData.Live.DesignCapacityMwh:N0} mWh • {_reportData.Live.CycleCount} cycles",
                        $"{_reportData.Live.FullChargeCapacityMwh:N0} / {_reportData.Live.DesignCapacityMwh:N0} mWh • {_reportData.Live.CycleCount} siklus"),
                    _reportData.Live.HealthPercent);
            }
            else
            {
                BatteryInfoBar.Title = Loc.T("No Internal Battery Detected", "Baterai Internal Tidak Terdeteksi");
                BatteryInfoBar.Message = Loc.T(
                    "This device appears to be a Desktop PC or is operating without an internal battery.",
                    "Perangkat ini tampaknya merupakan PC Desktop atau beroperasi tanpa baterai internal.");
                BatteryInfoBar.Severity = InfoBarSeverity.Informational;
                BatteryInfoBar.IsOpen = true;
            }
        }
        finally
        {
            LoadingBar.Visibility = Visibility.Collapsed;
            RefreshBatteryButton.IsEnabled = true;
        }
    }

    private void ApplyLiveSnapshotUi(BatterySnapshot live)
    {
        double health = live.HealthPercent;
        Color healthColor = health >= 80
            ? Color.FromArgb(255, 34, 197, 94)
            : health >= 60 ? Color.FromArgb(255, 245, 158, 11) : Color.FromArgb(255, 244, 63, 94);

        HealthPercentBigText.Text = live.HasBattery ? $"{health:0.#}%" : "AC";
        HealthPercentBigText.Foreground = new SolidColorBrush(healthColor);
        HealthRatingText.Text = live.HealthRating;
        HealthRatingText.Foreground = new SolidColorBrush(healthColor);
        HealthRatingBadge.Background = new SolidColorBrush(Color.FromArgb(40, healthColor.R, healthColor.G, healthColor.B));

        DrawHealthRing(health, healthColor);

        DesignCapText.Text = live.DesignCapacityMwh > 0 ? $"{live.DesignCapacityMwh:N0} mWh" : "-";
        FullChargeCapText.Text = live.FullChargeCapacityMwh > 0 ? $"{live.FullChargeCapacityMwh:N0} mWh" : "-";
        WearLevelText.Text = live.DesignCapacityMwh > 0 ? Loc.T($"{live.WearLevelPercent:0.#}% wear", $"{live.WearLevelPercent:0.#}% aus") : "-";
        CycleCountText.Text = Loc.T($"{live.CycleCount:N0} cycles", $"{live.CycleCount:N0} siklus");

        BatteryNameText.Text = live.Name;
        BatteryIdentityText.Text = Loc.T(
            $"Manufacturer: {live.Manufacturer}  •  Serial: {live.SerialNumber}  •  Chemistry: {live.Chemistry}",
            $"Produsen: {live.Manufacturer}  •  Serial: {live.SerialNumber}  •  Tipe: {live.Chemistry}");
        PowerStateText.Text = live.PowerStateLabel;
        PowerStateIcon.Glyph = live.IsCharging ? "\uE83E" : live.IsAcOnline ? "\uE83E" : "\uE850";

        ChargeBigPercentText.Text = $"{live.ChargePercent}%";
        UpdateChargeBarWidth(live.ChargePercent);
        ChargeBarOverlayText.Text = live.RemainingCapacityMwh > 0
            ? $"{live.ChargePercent}% • {live.RemainingCapacityMwh:N0} mWh"
            : $"{live.ChargePercent}%";

        VoltageText.Text = live.VoltageVolts > 0 ? $"{live.VoltageVolts:0.00} V" : "-";
        PowerRateText.Text = live.PowerRateWatts != 0
            ? $"{(live.PowerRateWatts > 0 ? "+" : "")}{live.PowerRateWatts:0.1} W"
            : (live.IsAcOnline ? "0.0 W (AC)" : "0.0 W");
    }

    private void DrawHealthRing(double percent, Color accent)
    {
        HealthGaugeCanvas.Children.Clear();
        const double size = 118;
        const double stroke = 10;
        double radius = (size - stroke) / 2.0;
        double cx = size / 2.0;
        double cy = size / 2.0;

        // Track ring
        var track = new Ellipse
        {
            Width = size - stroke,
            Height = size - stroke,
            Stroke = new SolidColorBrush(Color.FromArgb(38, 148, 163, 184)),
            StrokeThickness = stroke
        };
        Canvas.SetLeft(track, stroke / 2.0);
        Canvas.SetTop(track, stroke / 2.0);
        HealthGaugeCanvas.Children.Add(track);

        double clamped = Math.Clamp(percent, 0.5, 99.9);
        double angleRad = (clamped / 100.0) * 2.0 * Math.PI;
        double startX = cx;
        double startY = cy - radius;
        double endX = cx + radius * Math.Sin(angleRad);
        double endY = cy - radius * Math.Cos(angleRad);

        var fig = new PathFigure { StartPoint = new Point(startX, startY), IsClosed = false };
        fig.Segments.Add(new ArcSegment
        {
            Point = new Point(endX, endY),
            Size = new Size(radius, radius),
            IsLargeArc = clamped > 50,
            SweepDirection = SweepDirection.Clockwise
        });

        var geom = new PathGeometry();
        geom.Figures.Add(fig);

        var arcPath = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geom,
            Stroke = new SolidColorBrush(accent),
            StrokeThickness = stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        HealthGaugeCanvas.Children.Add(arcPath);
    }

    private void ApplyEstimatesUi(BatteryReportData data)
    {
        var est = data.Estimates;
        EstActiveFullText.Text = FormatDuration(est.FullChargeActive);
        EstActiveDesignText.Text = FormatDuration(est.DesignActive);
        EstBarFullLabel.Text = FormatDuration(est.FullChargeActive);
        EstBarDesignLabel.Text = FormatDuration(est.DesignActive);
        EstStandbyFullText.Text = FormatDuration(est.FullChargeStandby);
        EstStandbyDesignText.Text = FormatDuration(est.DesignStandby);

        double maxMin = Math.Max(est.DesignActive.TotalMinutes, est.FullChargeActive.TotalMinutes);
        if (maxMin > 0)
        {
            EstBarFull.Value = (est.FullChargeActive.TotalMinutes / maxMin) * 100.0;
            EstBarDesign.Value = (est.DesignActive.TotalMinutes / maxMin) * 100.0;
        }
    }

    private void CapacityChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderCapacityHistoryChart();
    }

    private void RenderCapacityHistoryChart()
    {
        CapacityChartCanvas.Children.Clear();
        if (_reportData is null || _reportData.CapacityHistory.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = Loc.T("No capacity history data available yet from Windows Battery Report.", "Belum ada data riwayat kapasitas dari Windows Battery Report."),
                Opacity = 0.65,
                FontSize = 13
            };
            Canvas.SetLeft(empty, 16);
            Canvas.SetTop(empty, 95);
            CapacityChartCanvas.Children.Add(empty);
            return;
        }

        double w = CapacityChartCanvas.ActualWidth > 50 ? CapacityChartCanvas.ActualWidth : 900;
        double h = CapacityChartCanvas.ActualHeight > 50 ? CapacityChartCanvas.ActualHeight : 230;
        const double padL = 60, padR = 20, padT = 14, padB = 38;
        double plotW = Math.Max(100, w - padL - padR);
        double plotH = Math.Max(80, h - padT - padB);

        // Take up to last 30 history entries for clean visual legibility
        var items = _reportData.CapacityHistory.TakeLast(30).ToList();
        double maxCap = items.Max(x => Math.Max(x.DesignCapacityMwh, x.FullChargeCapacityMwh)) * 1.12;
        if (maxCap <= 0) maxCap = 60000;

        // Horizontal grid lines + Y axis labels
        for (int g = 0; g <= 4; g++)
        {
            double frac = g / 4.0;
            double y = padT + plotH * (1.0 - frac);
            double mwh = maxCap * frac;

            CapacityChartCanvas.Children.Add(new Line
            {
                X1 = padL,
                Y1 = y,
                X2 = padL + plotW,
                Y2 = y,
                Stroke = new SolidColorBrush(Color.FromArgb(26, 148, 163, 184)),
                StrokeThickness = 1
            });

            var lbl = new TextBlock { Text = $"{mwh / 1000.0:0.#} Wh", FontSize = 10.5, Opacity = 0.65 };
            Canvas.SetLeft(lbl, 4);
            Canvas.SetTop(lbl, y - 8);
            CapacityChartCanvas.Children.Add(lbl);
        }

        var designLine = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromArgb(220, 56, 189, 248)),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 5, 4 }
        };
        var fullLine = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
            StrokeThickness = 2.8
        };
        var areaPoly = new Polygon
        {
            Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(90, 34, 197, 94), Offset = 0 },
                    new GradientStop { Color = Color.FromArgb(5, 34, 197, 94), Offset = 1 }
                }
            }
        };

        areaPoly.Points.Add(new Point(padL, padT + plotH));

        int count = items.Count;
        for (int i = 0; i < count; i++)
        {
            var entry = items[i];
            double x = count == 1 ? padL + plotW / 2.0 : padL + (i / (double)(count - 1)) * plotW;
            double yDesign = padT + plotH * (1.0 - Math.Clamp(entry.DesignCapacityMwh / maxCap, 0, 1));
            double yFull = padT + plotH * (1.0 - Math.Clamp(entry.FullChargeCapacityMwh / maxCap, 0, 1));

            designLine.Points.Add(new Point(x, yDesign));
            fullLine.Points.Add(new Point(x, yFull));
            areaPoly.Points.Add(new Point(x, yFull));

            // X-axis sparse date labels
            int step = Math.Max(1, count / 6);
            if (i % step == 0 || i == count - 1)
            {
                var dateLbl = new TextBlock { Text = entry.Date.ToString("dd MMM"), FontSize = 10, Opacity = 0.65 };
                Canvas.SetLeft(dateLbl, x - 18);
                Canvas.SetTop(dateLbl, padT + plotH + 8);
                CapacityChartCanvas.Children.Add(dateLbl);
            }
        }

        areaPoly.Points.Add(new Point(padL + plotW, padT + plotH));

        CapacityChartCanvas.Children.Add(areaPoly);
        CapacityChartCanvas.Children.Add(designLine);
        CapacityChartCanvas.Children.Add(fullLine);

        // Interactive hover/click data dots
        for (int i = 0; i < count; i++)
        {
            var entry = items[i];
            double x = count == 1 ? padL + plotW / 2.0 : padL + (i / (double)(count - 1)) * plotW;
            double yFull = padT + plotH * (1.0 - Math.Clamp(entry.FullChargeCapacityMwh / maxCap, 0, 1));

            var dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128)),
                Stroke = new SolidColorBrush(Color.FromArgb(255, 15, 23, 42)),
                StrokeThickness = 1.5
            };
            dot.PointerEntered += (_, _) =>
            {
                ChartInspectorText.Text = $"{entry.Date:dd MMM yyyy}  •  Full: {entry.FullChargeCapacityMwh:N0} mWh  |  Design: {entry.DesignCapacityMwh:N0} mWh  |  Health: {entry.HealthPercent:0.#}%";
            };
            Canvas.SetLeft(dot, x - 4.5);
            Canvas.SetTop(dot, yFull - 4.5);
            CapacityChartCanvas.Children.Add(dot);
        }
    }

    private void RenderRecentUsageList()
    {
        RecentUsageList.Children.Clear();
        if (_reportData is null || _reportData.RecentUsage.Count == 0)
        {
            RecentUsageList.Children.Add(new TextBlock { Text = Loc.T("No recent usage logs found.", "Tidak ada log penggunaan terbaru."), Opacity = 0.65 });
            return;
        }

        foreach (var item in _reportData.RecentUsage.OrderByDescending(u => u.Timestamp).Take(25))
        {
            var srcBadge = new Border
            {
                Background = new SolidColorBrush(item.IsAc ? Color.FromArgb(38, 14, 165, 233) : Color.FromArgb(38, 245, 158, 11)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock
                {
                    Text = item.IsAc ? "AC Power" : Loc.T("Battery", "Baterai"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(item.IsAc ? Color.FromArgb(255, 56, 189, 248) : Color.FromArgb(255, 251, 191, 36))
                }
            };

            var bar = new ProgressBar
            {
                Maximum = 100,
                Value = item.Percent,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
                VerticalAlignment = VerticalAlignment.Center
            };

            UIElement rowContent;
            if (_isCompactList)
            {
                var stack = new StackPanel { Spacing = 6 };
                var topLine = new Grid { ColumnSpacing = 8 };
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                topLine.Children.Add(new TextBlock { Text = $"{item.Timestamp:dd MMM HH:mm}  •  {item.EntryType}", FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(srcBadge, 1);
                topLine.Children.Add(srcBadge);

                var botLine = new Grid { ColumnSpacing = 10 };
                botLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                botLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                botLine.Children.Add(bar);
                var val = new TextBlock { Text = $"{item.Percent:0}% ({item.ChargeCapacityMwh:N0})", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(val, 1);
                botLine.Children.Add(val);

                stack.Children.Add(topLine);
                stack.Children.Add(botLine);
                rowContent = stack;
            }
            else
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new TextBlock { Text = item.Timestamp.ToString("dd MMM HH:mm:ss"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });

                var typeText = new TextBlock { Text = item.EntryType, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(typeText, 1);
                row.Children.Add(typeText);

                Grid.SetColumn(srcBadge, 2);
                row.Children.Add(srcBadge);

                Grid.SetColumn(bar, 3);
                row.Children.Add(bar);

                var val = new TextBlock
                {
                    Text = $"{item.Percent:0}% ({item.ChargeCapacityMwh:N0})",
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(val, 4);
                row.Children.Add(val);
                rowContent = row;
            }

            RecentUsageList.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Child = rowContent
            });
        }
    }

    private void RenderDailyUsageList()
    {
        DailyUsageList.Children.Clear();
        if (_reportData is null) return;

        foreach (var h in _reportData.CapacityHistory.TakeLast(7).Reverse())
        {
            var dateTxt = new TextBlock { Text = h.Date.ToString("dd MMM yyyy"), FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
            var ac = new TextBlock { Text = Loc.T($"AC Active: {FormatDuration(h.ActiveAcTime)}", $"Aktif AC: {FormatDuration(h.ActiveAcTime)}"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248)), TextTrimming = TextTrimming.CharacterEllipsis };
            var dc = new TextBlock { Text = Loc.T($"Battery Active: {FormatDuration(h.ActiveDcTime)}", $"Aktif Baterai: {FormatDuration(h.ActiveDcTime)}"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128)), TextTrimming = TextTrimming.CharacterEllipsis };
            var stby = new TextBlock { Text = $"Standby: {FormatDuration(h.StandbyAcTime + h.StandbyDcTime)}", FontSize = 12, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis };

            var row = new Grid { ColumnSpacing = 12, RowSpacing = 4 };
            if (_isCompactList)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                Grid.SetRow(dateTxt, 0); Grid.SetColumn(dateTxt, 0);
                Grid.SetRow(stby, 0); Grid.SetColumn(stby, 1); stby.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetRow(ac, 1); Grid.SetColumn(ac, 0);
                Grid.SetRow(dc, 1); Grid.SetColumn(dc, 1); dc.HorizontalAlignment = HorizontalAlignment.Right;
            }
            else
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Grid.SetColumn(dateTxt, 0);
                Grid.SetColumn(ac, 1);
                Grid.SetColumn(dc, 2);
                Grid.SetColumn(stby, 3);
            }

            row.Children.Add(dateTxt);
            row.Children.Add(ac);
            row.Children.Add(dc);
            row.Children.Add(stby);

            DailyUsageList.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Child = row
            });
        }
    }

    private void SwitchTab(int idx)
    {
        TabHistoryBtn.IsChecked = idx == 0;
        TabUsageBtn.IsChecked = idx == 1;
        TabEstimatesBtn.IsChecked = idx == 2;

        HistoryTabPanel.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        UsageTabPanel.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        EstimatesTabPanel.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TabHistory_Click(object sender, RoutedEventArgs e) => SwitchTab(0);
    private void TabUsage_Click(object sender, RoutedEventArgs e) => SwitchTab(1);
    private void TabEstimates_Click(object sender, RoutedEventArgs e) => SwitchTab(2);

    private async void ExportHtmlButton_Click(object sender, RoutedEventArgs e)
    {
        ExportHtmlButton.IsEnabled = false;
        try
        {
            var path = await _batteryService.ExportHtmlReportAsync();
            if (!string.IsNullOrEmpty(path))
            {
                BatteryInfoBar.Title = Loc.T("HTML Report Exported Successfully", "Laporan HTML Berhasil Diekspor");
                BatteryInfoBar.Message = Loc.T($"Saved to: {path}", $"Tersimpan di: {path}");
                BatteryInfoBar.Severity = InfoBarSeverity.Success;
                BatteryInfoBar.IsOpen = true;
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
            }
        }
        finally
        {
            ExportHtmlButton.IsEnabled = true;
        }
    }

    private static string FormatDuration(TimeSpan ts)
    {
        if (ts <= TimeSpan.Zero) return Loc.T("0h 0m", "0j 0m");
        if (ts.TotalDays >= 1) return Loc.T($"{(int)ts.TotalDays}d {ts.Hours}h", $"{(int)ts.TotalDays}h {ts.Hours}j");
        return Loc.T($"{(int)ts.TotalHours}h {ts.Minutes}m", $"{(int)ts.TotalHours}j {ts.Minutes}m");
    }
}
