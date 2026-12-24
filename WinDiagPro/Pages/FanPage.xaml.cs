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

public sealed partial class FanPage : Page, ILocalizablePage
{
    private readonly FanService _fanService = new();
    private FanSnapshot? _latestSnapshot;
    private DispatcherTimer? _pollTimer;
    private DispatcherTimer? _spinAnimTimer;
    private CancellationTokenSource? _thermalTestCts;
    private CancellationTokenSource? _rampTestCts;
    private long _thermalRunId;
    private bool _isThermalTesting;
    private bool _isThermalRamping;
    private bool _isIdleAutoActive;
    private double _currentThermalTargetPercent;
    private string? _activeTestingFanId;
    private int _lastLayoutTier = -1;
    private bool _isCompactFanCard;
    private bool _isNarrowFanButtons;

    private static readonly Color BtnIdleColor = Color.FromArgb(255, 14, 165, 233);    // Sky Blue
    private static readonly Color BtnMediumColor = Color.FromArgb(255, 34, 197, 94);   // Emerald Green
    private static readonly Color BtnHighColor = Color.FromArgb(255, 244, 63, 94);     // Rose Red
    private static readonly Color BtnRampColor = Color.FromArgb(255, 139, 92, 246);    // Violet Purple

    private readonly Dictionary<string, FanCardVisualRefs> _cardRefs = new();
    private readonly Dictionary<string, double> _manualOverridePercent = new();

    private sealed class FanCardVisualRefs
    {
        public required RotateTransform BladeRotate { get; init; }
        public required TextBlock RpmText { get; init; }
        public required TextBlock StatusText { get; init; }
        public required ProgressBar SpeedBar { get; init; }
        public double CurrentAngle { get; set; }
        public double AngularVelocityDegPerTick { get; set; } = 3.0;
    }

    public FanPage()
    {
        InitializeComponent();
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 480 ? 0 : (w < 560 ? 1 : (w < 780 ? 2 : (w < 880 ? 3 : 4)));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        bool stackHeader = w < 780;
        HeaderFanButtons.HorizontalAlignment = stackHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, HeaderFanButtons,
            isStacked: stackHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 14, rowSpacing: 10);

        ResponsiveLayoutHelper.ApplyUniformGrid(
            FanKpiGrid,
            [KpiFansCard, KpiRpmCard, KpiTempCard, KpiPwmCard],
            columns: w < 480 ? 1 : (w < 880 ? 2 : 4),
            colSpacing: 12, rowSpacing: 12);

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            ThermalBottomGrid, ThermalSpinCard, ThermalSensorsCard,
            isStacked: w < 880,
            wideFirstCol: new GridLength(1.2, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 16, rowSpacing: 14);

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            ThermalSpinActionGrid, ThermalSpinBtn, ThermalSpinProgressStack,
            isStacked: w < 560,
            wideFirstCol: GridLength.Auto,
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 10, rowSpacing: 10);

        bool compactCard = w < 780;
        bool narrowBtns = w < 390;
        if (_isCompactFanCard != compactCard || _isNarrowFanButtons != narrowBtns)
        {
            _isCompactFanCard = compactCard;
            _isNarrowFanButtons = narrowBtns;
            if (_latestSnapshot is not null)
            {
                BuildFanCards(_latestSnapshot.Fans);
            }
        }
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("Cooling & Fan Diagnostics", "Diagnostik Kipas & Pendingin");
        PageSubtitleText.Text = Loc.T(
            "Detect physical cooling fans, monitor real-time temperatures & RPM, and run spin-up tests.",
            "Deteksi jumlah kipas, pantau kecepatan RPM real-time, dan uji putaran masing-masing kipas.");
        ToolTipService.SetToolTip(ResetAutoAllBtn, Loc.T("Restore all fans to BIOS/EC auto control", "Kembalikan semua kipas ke kontrol otomatis BIOS/EC"));
        ResetAutoAllBtnText.Text = Loc.T("Reset All Auto", "Reset Semua Auto");
        RefreshFansBtnText.Text = Loc.T("Refresh Sensors", "Refresh Sensor");
        FanElevateBtn.Content = Loc.T("Enable Admin Mode", "Aktifkan Mode Admin");

        KpiDetectedFansLabel.Text = Loc.T("DETECTED FANS", "JUMLAH KIPAS TERDETEKSI");
        KpiHighestSpeedLabel.Text = Loc.T("HIGHEST SPEED", "KECEPATAN TERTINGGI");
        KpiPeakTempLabel.Text = Loc.T("PEAK SYSTEM TEMP", "SUHU PUNCAK SISTEM");
        KpiPwmControlLabel.Text = Loc.T("FAN PWM CONTROL", "KONTROL PWM KIPAS");
        PeakTempSubText.Text = Loc.T("CPU / GPU / ACPI Sensors", "Sensor CPU / GPU / ACPI");
        FanListHeadingText.Text = Loc.T("Detected Fans & Individual Spin Tests", "Daftar Kipas & Tes Putaran Masing-Masing");
        ThermalSpinHeadingText.Text = Loc.T("Safe Thermal Fan Spin-Up Test (15 Seconds)", "Tes Putaran Kipas via Beban Termal Aman (15 Detik)");
        ThermalSpinDescText.Text = Loc.T(
            "On many modern laptops, BIOS/EC firmware locks manual PWM speed control. Use this test to apply a controlled 15-second CPU load (auto thermal cutoff at 86°C) so you can safely hear and verify fan ramp-up response.",
            "Pada banyak laptop modern, BIOS/EC mengunci kontrol PWM manual. Gunakan tes ini untuk memberi beban CPU terkendali selama 15 detik (proteksi otomatis berhenti di 86°C) agar kipas berputar kencang dan dapat Anda dengar/pantau responsnya.");
        ThermalSensorsHeadingText.Text = Loc.T("Real-Time Temperature Sensors", "Sensor Suhu Real-Time");

        if (!_isThermalTesting)
        {
            ThermalSpinBtnText.Text = Loc.T("Start Thermal Spin Test", "Mulai Tes Putar Termal");
            ThermalSpinStatusText.Text = _isIdleAutoActive
                ? GetIdleAutoStatusMessage()
                : Loc.T("Ready — thermal safety guard active (max 86°C)", "Siap — proteksi suhu aktif (maks 86°C)");
            if (_isIdleAutoActive)
            {
                ThermalSpinStatusText.Foreground = GetIdleStatusBrush();
            }
        }

        if (_latestSnapshot is not null)
        {
            _ = RefreshSnapshotAsync(rebuildCards: true);
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyLocalization();
        await RefreshSnapshotAsync(rebuildCards: true);

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _pollTimer.Tick += async (_, _) => await RefreshSnapshotAsync(rebuildCards: false);
        _pollTimer.Start();

        _spinAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _spinAnimTimer.Tick += SpinAnimTimer_Tick;
        _spinAnimTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _pollTimer?.Stop();
        _spinAnimTimer?.Stop();
        _thermalTestCts?.Cancel();
        _rampTestCts?.Cancel();
        _fanService.ResetAllFansToAuto();
    }

    private void SpinAnimTimer_Tick(object? sender, object e)
    {
        foreach (var kv in _cardRefs)
        {
            var r = kv.Value;
            r.CurrentAngle = (r.CurrentAngle + r.AngularVelocityDegPerTick) % 360.0;
            r.BladeRotate.Angle = r.CurrentAngle;
        }
    }

    private async void RefreshFans_Click(object sender, RoutedEventArgs e)
    {
        await RefreshSnapshotAsync(rebuildCards: true);
    }

    private void ResetAutoAll_Click(object sender, RoutedEventArgs e)
    {
        _rampTestCts?.Cancel();
        _activeTestingFanId = null;
        _manualOverridePercent.Clear();
        _fanService.ResetAllFansToAuto();
        ReturnToIdleAuto();
        _ = RefreshSnapshotAsync(rebuildCards: true);
    }

    private void ReturnToIdleAuto()
    {
        Interlocked.Increment(ref _thermalRunId);
        _thermalTestCts?.Cancel();
        _rampTestCts?.Cancel();
        _activeTestingFanId = null;
        _isThermalTesting = false;
        _isThermalRamping = false;
        _isIdleAutoActive = true;
        _currentThermalTargetPercent = 0;

        ThermalSpinProgress.Value = 0;
        ThermalSpinBtnText.Text = Loc.T("Start Thermal Spin Test", "Mulai Tes Putar Termal");
        ThermalSpinIcon.Glyph = "\uE768";
        ThermalSpinStatusText.Text = GetIdleAutoStatusMessage();
        ThermalSpinStatusText.Foreground = GetIdleStatusBrush();

        foreach (var kv in _cardRefs)
        {
            var fan = _latestSnapshot?.Fans.FirstOrDefault(f => f.Id == kv.Key);
            var r = kv.Value;
            r.SpeedBar.Value = fan?.SpeedPercent ?? (fan?.IsActive == true ? 35 : 0);
            r.AngularVelocityDegPerTick = fan is not null ? ComputeAngularVelocity(fan) : 5.5;
            r.RpmText.Text = fan?.Rpm.HasValue == true
                ? $"{fan.Rpm.Value:N0} RPM"
                : (fan?.SpeedPercent.HasValue == true ? $"{fan.SpeedPercent.Value:0}%" : "EC Auto");
            r.StatusText.Text = Loc.T(
                "Idle / Auto active — returning to default BIOS/EC control",
                "Idle / Auto sedang dijalankan — kembali ke setelan bawaan BIOS/EC");
        }
    }

    private static string GetIdleAutoStatusMessage() => Loc.T(
        "Idle / Auto is active — returning to default settings.",
        "Idle / Auto sedang dijalankan — kembali ke setelan bawaan.");

    private SolidColorBrush GetIdleStatusBrush() => new(
        ActualTheme == ElementTheme.Light
            ? Color.FromArgb(255, 2, 132, 199)
            : Color.FromArgb(255, 56, 189, 248));

    private SolidColorBrush GetSubtleStatusBrush() => new(
        ActualTheme == ElementTheme.Light
            ? Color.FromArgb(255, 71, 85, 105)
            : Color.FromArgb(255, 148, 163, 184));

    private void FanElevateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ElevationHelper.RestartAsAdministrator())
        {
            App.MainWindowInstance?.Close();
        }
    }

    private async Task RefreshSnapshotAsync(bool rebuildCards)
    {
        var snap = await _fanService.ReadSnapshotAsync();
        bool countChanged = _latestSnapshot is null || _latestSnapshot.Fans.Count != snap.Fans.Count;
        _latestSnapshot = snap;

        FanCountHeroText.Text = Loc.T($"{snap.Fans.Count} Fan(s)", $"{snap.Fans.Count} Kipas");
        FanCountSubText.Text = snap.HasHardwareRpmSensors
            ? Loc.T("Hardware RPM sensors active", "Sensor RPM hardware aktif")
            : Loc.T("ACPI / EC fan detection", "Deteksi pendingin ACPI / EC");

        var maxRpm = snap.Fans.Where(f => f.Rpm.HasValue).Select(f => f.Rpm!.Value).DefaultIfEmpty(0).Max();
        MaxRpmHeroText.Text = maxRpm > 0 ? $"{maxRpm:N0} RPM" : (snap.Fans.Count > 0 ? "Auto EC" : "-- RPM");
        MaxRpmSubText.Text = maxRpm > 0
            ? Loc.T("Highest speed right now", "Putaran tertinggi saat ini")
            : Loc.T("RPM hidden by EC firmware", "RPM disembunyikan firmware EC");

        var maxTemp = snap.Temperatures.Select(t => t.TemperatureC).DefaultIfEmpty(0).Max();
        PeakTempHeroText.Text = maxTemp > 0 ? $"{maxTemp:0.#} °C" : "N/A";
        PeakTempHeroText.Foreground = new SolidColorBrush(maxTemp >= 80
            ? Color.FromArgb(255, 251, 113, 133)
            : maxTemp >= 65 ? Color.FromArgb(255, 251, 191, 36) : Color.FromArgb(255, 74, 222, 128));

        PwmSupportHeroText.Text = snap.HasControllableFans ? Loc.T("Direct PWM", "PWM Langsung") : "Auto BIOS / EC";
        PwmSupportSubText.Text = snap.HasControllableFans
            ? Loc.T($"{snap.Fans.Count(f => f.CanControlSpeed)} fan(s) support % control", $"{snap.Fans.Count(f => f.CanControlSpeed)} kipas dapat diatur %")
            : Loc.T("Use 15s Thermal Spin Test", "Gunakan Tes Putar Termal 15 dtk");

        FanTelemetryInfoBar.Title = snap.HasControllableFans
            ? Loc.T("Fan Speed Control Active", "Kontrol Kipas Aktif")
            : Loc.T("Fan Telemetry Info", "Info Sensor Kipas");
        FanTelemetryInfoBar.Message = snap.TelemetryNote;
        FanTelemetryInfoBar.Severity = snap.HasControllableFans ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
        FanTelemetryInfoBar.IsOpen = !string.IsNullOrEmpty(snap.TelemetryNote);
        FanElevateBtn.Visibility = !snap.IsAdministrator && !snap.HasControllableFans ? Visibility.Visible : Visibility.Collapsed;

        RenderTemperatures(snap.Temperatures);

        if (rebuildCards || countChanged)
        {
            BuildFanCards(snap.Fans);
        }
        else
        {
            UpdateFanCardsLive(snap.Fans);
        }

        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Fan,
            snap.Fans.Count > 0 ? TestStatus.Passed : TestStatus.Warning,
            Loc.T($"{snap.Fans.Count} Fan(s) Detected", $"{snap.Fans.Count} Kipas Terdeteksi"),
            maxRpm > 0
                ? Loc.T($"Peak: {maxRpm:N0} RPM • Temp {maxTemp:0.#}°C", $"Tertinggi: {maxRpm:N0} RPM • Suhu {maxTemp:0.#}°C")
                : Loc.T($"{snap.Fans.Count} active cooling fan(s)", $"{snap.Fans.Count} perangkat pendingin aktif"),
            snap.Fans.Count > 0 ? 100 : 40);
    }

    private void BuildFanCards(List<FanInfo> fans)
    {
        FanCardsContainer.Children.Clear();
        _cardRefs.Clear();

        if (fans.Count == 0)
        {
            FanCardsContainer.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["DiagCardStyle"],
                Child = new TextBlock
                {
                    Text = Loc.T(
                        "No fan sensors exposed directly to Windows. Try running as Administrator or use the Thermal Spin-Up Test below.",
                        "Tidak ada sensor kipas yang terekspos langsung ke Windows. Coba jalankan sebagai Administrator atau gunakan Tes Putar Termal di bawah."),
                    Opacity = 0.78,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            return;
        }

        foreach (var fan in fans)
        {
            var (fanCanvas, rotate) = CreateAnimatedFanIcon();
            double velocity = ComputeAngularVelocity(fan);

            var rpmText = new TextBlock
            {
                Text = fan.Rpm.HasValue ? $"{fan.Rpm.Value:N0} RPM" : (fan.SpeedPercent.HasValue ? $"{fan.SpeedPercent.Value:0}%" : "EC Auto"),
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 211, 238))
            };
            var statusText = new TextBlock
            {
                Text = fan.StatusText,
                FontSize = 12,
                Opacity = 0.78
            };
            var speedBar = new ProgressBar
            {
                Maximum = 100,
                Value = fan.SpeedPercent ?? (fan.IsActive ? 35 : 0),
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 6, 182, 212))
            };

            _cardRefs[fan.Id] = new FanCardVisualRefs
            {
                BladeRotate = rotate,
                RpmText = rpmText,
                StatusText = statusText,
                SpeedBar = speedBar,
                AngularVelocityDegPerTick = velocity
            };

            var cardGrid = new Grid { ColumnSpacing = 16, RowSpacing = 12 };
            if (_isCompactFanCard)
            {
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            else
            {
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
                cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            // Left: Animated spinning fan icon preview
            var iconHolder = new Border
            {
                Width = _isCompactFanCard ? 64 : 76,
                Height = _isCompactFanCard ? 64 : 76,
                CornerRadius = new CornerRadius(_isCompactFanCard ? 32 : 38),
                Background = new SolidColorBrush(Color.FromArgb(30, 6, 182, 212)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(85, 34, 211, 238)),
                BorderThickness = new Thickness(1.5),
                Child = new Viewbox { Width = _isCompactFanCard ? 52 : 62, Height = _isCompactFanCard ? 52 : 62, Child = fanCanvas }
            };
            cardGrid.Children.Add(iconHolder);

            // Middle: Fan identity + RPM + progress bar
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            titleRow.Children.Add(new TextBlock { Text = fan.Name, FontSize = 15.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            titleRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(36, 14, 165, 233)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = fan.Category, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248)) }
            });
            mid.Children.Add(titleRow);
            mid.Children.Add(new TextBlock { Text = fan.HardwareSource, FontSize = 11.5, Opacity = 0.68, TextWrapping = TextWrapping.Wrap });
            mid.Children.Add(speedBar);
            mid.Children.Add(statusText);
            Grid.SetColumn(mid, 1);
            cardGrid.Children.Add(mid);

            // Right (or Row 1 on compact): Live RPM & Individual Spin Test Controls
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 8 };
            var rpmHeader = new Grid();
            rpmHeader.Children.Add(rpmText);
            right.Children.Add(rpmHeader);

            if (fan.CanControlSpeed)
            {
                var slider = new Slider
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = _manualOverridePercent.TryGetValue(fan.Id, out var ov) ? ov : (fan.SpeedPercent ?? 50),
                    StepFrequency = 5
                };
                slider.ValueChanged += (_, args) =>
                {
                    _manualOverridePercent[fan.Id] = args.NewValue;
                    _fanService.TrySetFanSpeed(fan.Id, (float)args.NewValue);
                    if (_cardRefs.TryGetValue(fan.Id, out var vr))
                    {
                        vr.SpeedBar.Value = args.NewValue;
                        vr.AngularVelocityDegPerTick = Math.Max(1.0, args.NewValue * 0.25);
                        vr.StatusText.Text = $"Manual PWM: {args.NewValue:0}%";
                    }
                };
                right.Children.Add(slider);

                var autoBtn = MakeColoredPresetButton("Auto", BtnIdleColor, () =>
                {
                    _rampTestCts?.Cancel();
                    _activeTestingFanId = null;
                    _manualOverridePercent.Remove(fan.Id);
                    _fanService.TryResetFanToAuto(fan.Id);
                    _isIdleAutoActive = true;
                    ThermalSpinStatusText.Text = GetIdleAutoStatusMessage();
                    ThermalSpinStatusText.Foreground = GetIdleStatusBrush();
                    if (_cardRefs.TryGetValue(fan.Id, out var vr))
                    {
                        vr.StatusText.Text = Loc.T(
                            "Idle / Auto active — returning to default settings",
                            "Idle / Auto sedang dijalankan — kembali ke setelan bawaan");
                    }
                });
                var halfBtn = MakeColoredPresetButton("50%", BtnMediumColor, () => slider.Value = 50);
                var fullBtn = MakeColoredPresetButton("100%", BtnHighColor, () => slider.Value = 100);
                var rampBtn = MakeColoredPresetButton(Loc.T("Spin Test", "Tes Putaran"), BtnRampColor, () => { });
                rampBtn.Click += async (_, _) => await RunIndividualRampTestAsync(fan, slider, rampBtn);

                var btnGrid = new Grid();
                btnGrid.Children.Add(autoBtn);
                btnGrid.Children.Add(halfBtn);
                btnGrid.Children.Add(fullBtn);
                btnGrid.Children.Add(rampBtn);
                ResponsiveLayoutHelper.ApplyUniformGrid(btnGrid, [autoBtn, halfBtn, fullBtn, rampBtn], _isNarrowFanButtons ? 1 : 2, colSpacing: 8, rowSpacing: 8);
                right.Children.Add(btnGrid);
            }
            else
            {
                var ecControls = new StackPanel { Spacing = 6 };
                var stopBtn = MakeColoredPresetButton("Idle / Auto", BtnIdleColor, ReturnToIdleAuto);
                var medBtn = MakeColoredPresetButton(Loc.T("Medium (50%)", "Sedang (50%)"), BtnMediumColor, () => StartThermalSpinLevel(15, 0.50, Loc.T("Medium (~50% Load)", "Sedang (~50% Beban)")));
                var maxBtn = MakeColoredPresetButton(Loc.T("High (100%)", "Kencang (100%)"), BtnHighColor, () => StartThermalSpinLevel(18, 1.0, Loc.T("High (100% Spin-Up)", "Kencang (100% Spin-Up)")));
                var rampBtn = MakeColoredPresetButton("Ramp", BtnRampColor, StartThermalRampSequence);

                var modeGrid = new Grid();
                modeGrid.Children.Add(stopBtn);
                modeGrid.Children.Add(medBtn);
                modeGrid.Children.Add(maxBtn);
                modeGrid.Children.Add(rampBtn);
                ResponsiveLayoutHelper.ApplyUniformGrid(modeGrid, [stopBtn, medBtn, maxBtn, rampBtn], _isNarrowFanButtons ? 1 : 2, colSpacing: 8, rowSpacing: 8);
                ecControls.Children.Add(modeGrid);

                ecControls.Children.Add(new TextBlock
                {
                    Text = Loc.T(
                        "Laptop EC locks direct PWM — choose a load test level above to trigger fan ramp-up.",
                        "EC laptop mengunci PWM langsung — pilih level uji beban di atas untuk memicu kipas naik."),
                    FontSize = 10.5,
                    Opacity = 0.68,
                    TextWrapping = TextWrapping.Wrap
                });
                right.Children.Add(ecControls);
            }

            if (_isCompactFanCard)
            {
                Grid.SetRow(right, 1);
                Grid.SetColumn(right, 0);
                Grid.SetColumnSpan(right, 2);
            }
            else
            {
                Grid.SetRow(right, 0);
                Grid.SetColumn(right, 2);
            }
            cardGrid.Children.Add(right);

            FanCardsContainer.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["DiagCardStyle"],
                Padding = new Thickness(16),
                Child = cardGrid
            });
        }
    }

    private void UpdateFanCardsLive(List<FanInfo> fans)
    {
        foreach (var fan in fans)
        {
            if (!_cardRefs.TryGetValue(fan.Id, out var r)) continue;
            if (fan.Rpm.HasValue)
            {
                r.RpmText.Text = $"{fan.Rpm.Value:N0} RPM";
            }
            else if (_isThermalTesting)
            {
                r.RpmText.Text = _isThermalRamping
                    ? $"Ramp ↑ {_currentThermalTargetPercent:0}%"
                    : Loc.T($"Load {_currentThermalTargetPercent:0}%", $"Beban {_currentThermalTargetPercent:0}%");
            }
            else
            {
                r.RpmText.Text = fan.SpeedPercent.HasValue ? $"{fan.SpeedPercent.Value:0}%" : "EC Auto";
            }

            if (_activeTestingFanId != fan.Id)
            {
                if (_isThermalTesting)
                {
                    r.StatusText.Text = _isThermalRamping
                        ? Loc.T(
                            $"Ramping up gradually ({_currentThermalTargetPercent:0}%)...",
                            $"Menaikkan beban bertahap ({_currentThermalTargetPercent:0}%)...")
                        : Loc.T("Testing fan spin response...", "Menguji respons putaran kipas...");
                }
                else if (_isIdleAutoActive)
                {
                    r.StatusText.Text = Loc.T(
                        "Idle / Auto active — returning to default BIOS/EC control",
                        "Idle / Auto sedang dijalankan — kembali ke setelan bawaan BIOS/EC");
                }
                else
                {
                    r.StatusText.Text = fan.StatusText;
                }
            }

            if (fan.SpeedPercent.HasValue)
            {
                r.SpeedBar.Value = fan.SpeedPercent.Value;
            }
            else if (_isThermalTesting)
            {
                r.SpeedBar.Value = _currentThermalTargetPercent;
            }
            else
            {
                r.SpeedBar.Value = fan.IsActive ? 35 : 0;
            }
            r.AngularVelocityDegPerTick = ComputeAngularVelocity(fan);
        }
    }

    private double ComputeAngularVelocity(FanInfo fan)
    {
        if (_isThermalTesting)
        {
            return Math.Clamp(4.0 + (_currentThermalTargetPercent * 0.20), 4.0, 24.0);
        }
        if (fan.Rpm.HasValue)
        {
            if (fan.Rpm.Value <= 10) return 0.0;
            return Math.Clamp(fan.Rpm.Value / 180.0, 3.0, 26.0);
        }
        if (fan.SpeedPercent.HasValue)
        {
            return Math.Clamp(fan.SpeedPercent.Value * 0.24, 0.5, 24.0);
        }
        return fan.IsActive ? 5.5 : 0.0;
    }

    private async Task RunIndividualRampTestAsync(FanInfo fan, Slider slider, Button btn)
    {
        _rampTestCts?.Cancel();
        _rampTestCts = new CancellationTokenSource();
        var ct = _rampTestCts.Token;

        _activeTestingFanId = fan.Id;
        _isIdleAutoActive = false;
        btn.IsEnabled = false;

        try
        {
            int[] steps = [20, 30, 40, 50, 60, 70, 80, 90, 100];
            foreach (int pct in steps)
            {
                ct.ThrowIfCancellationRequested();
                slider.Value = pct;
                if (_cardRefs.TryGetValue(fan.Id, out var vr))
                    vr.StatusText.Text = Loc.T($"Gradual Ramp Up: {pct}% — listen & watch RPM...", $"Ramp Naik Bertahap: {pct}% — dengarkan & pantau RPM...");
                await Task.Delay(1200, ct);
            }

            _fanService.TryResetFanToAuto(fan.Id);
            _manualOverridePercent.Remove(fan.Id);
            if (_cardRefs.TryGetValue(fan.Id, out var doneVr))
                doneVr.StatusText.Text = Loc.T("Gradual Ramp Complete ✓ (Returned to Auto)", "Ramp Bertahap Selesai ✓ (Kembali ke Auto)");
        }
        catch (OperationCanceledException) { }
        finally
        {
            _activeTestingFanId = null;
            btn.IsEnabled = true;
        }
    }

    private void ThermalSpinBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isThermalTesting)
        {
            ReturnToIdleAuto();
            return;
        }

        StartThermalSpinLevel(15, 1.0, Loc.T("High (100% Spin-Up)", "Kencang (100% Spin-Up)"));
    }

    private async void StartThermalSpinLevel(int durationSec, double intensity, string levelLabel)
    {
        long runId = Interlocked.Increment(ref _thermalRunId);
        _thermalTestCts?.Cancel();
        var cts = new CancellationTokenSource();
        _thermalTestCts = cts;
        var ct = cts.Token;

        _isThermalTesting = true;
        _isThermalRamping = false;
        _isIdleAutoActive = false;
        _currentThermalTargetPercent = Math.Round(intensity * 100.0);

        ThermalSpinBtnText.Text = Loc.T("Stop Test", "Hentikan Tes");
        ThermalSpinIcon.Glyph = "\uE71A";
        ThermalSpinProgress.Maximum = durationSec;
        ThermalSpinProgress.Value = 0;
        ThermalSpinStatusText.Foreground = GetSubtleStatusBrush();
        ThermalSpinStatusText.Text = Loc.T(
            $"Mode {levelLabel} — triggering fan spin-up (max 86°C guard)...",
            $"Mode {levelLabel} — memicu putaran kipas (proteksi maks 86°C)...");

        _ = _fanService.SetWindowsCoolingPolicyAsync(true);

        double animSpeed = Math.Clamp(4.0 + (_currentThermalTargetPercent * 0.20), 4.0, 24.0);
        foreach (var r in _cardRefs.Values)
        {
            r.AngularVelocityDegPerTick = animSpeed;
            r.SpeedBar.Value = _currentThermalTargetPercent;
            r.RpmText.Text = Loc.T($"Load {_currentThermalTargetPercent:0}%", $"Beban {_currentThermalTargetPercent:0}%");
            r.StatusText.Text = Loc.T($"Mode {levelLabel} active...", $"Mode {levelLabel} aktif...");
        }

        try
        {
            await _fanService.RunSafeThermalSpinUpAsync(durationSec, intensity, (sec, maxTemp) =>
            {
                if (Volatile.Read(ref _thermalRunId) != runId) return;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (Volatile.Read(ref _thermalRunId) != runId) return;
                    ThermalSpinProgress.Value = sec;
                    ThermalSpinStatusText.Text = maxTemp > 0
                        ? Loc.T($"[{levelLabel}] {sec}/{durationSec}s  •  Temp: {maxTemp:0.#} °C", $"[{levelLabel}] {sec}/{durationSec} dtk  •  Suhu: {maxTemp:0.#} °C")
                        : Loc.T($"[{levelLabel}] {sec}/{durationSec}s  •  Triggering EC fan curve...", $"[{levelLabel}] {sec}/{durationSec} dtk  •  Memicu kurva kipas EC...");
                });
            }, ct);

            if (Volatile.Read(ref _thermalRunId) != runId) return;
            ThermalSpinStatusText.Text = Loc.T(
                $"{levelLabel} test complete ✓ Fan will gradually slow down.",
                $"Tes {levelLabel} selesai ✓ Kipas akan kembali pelan secara bertahap.");
        }
        catch (OperationCanceledException)
        {
            // ReturnToIdleAuto() or a newly started test already updated the status text.
        }
        finally
        {
            if (Volatile.Read(ref _thermalRunId) == runId)
            {
                _isThermalTesting = false;
                _isThermalRamping = false;
                _currentThermalTargetPercent = 0;
                ThermalSpinBtnText.Text = Loc.T("Start Thermal Spin Test", "Mulai Tes Putar Termal");
                ThermalSpinIcon.Glyph = "\uE768";
                await RefreshSnapshotAsync(rebuildCards: false);
            }
        }
    }

    private async void StartThermalRampSequence()
    {
        const int totalSeconds = 20;
        long runId = Interlocked.Increment(ref _thermalRunId);
        _thermalTestCts?.Cancel();
        var cts = new CancellationTokenSource();
        _thermalTestCts = cts;
        var ct = cts.Token;

        _isThermalTesting = true;
        _isThermalRamping = true;
        _isIdleAutoActive = false;
        _currentThermalTargetPercent = 20;

        ThermalSpinBtnText.Text = Loc.T("Stop Ramp", "Hentikan Ramp");
        ThermalSpinIcon.Glyph = "\uE71A";
        ThermalSpinProgress.Maximum = totalSeconds;
        ThermalSpinProgress.Value = 0;
        ThermalSpinStatusText.Foreground = GetSubtleStatusBrush();

        _ = _fanService.SetWindowsCoolingPolicyAsync(true);

        try
        {
            bool thermalCutoff = await _fanService.RunSafeThermalRampAsync(totalSeconds, 0.20, 1.00, (sec, intensity, maxTemp) =>
            {
                if (Volatile.Read(ref _thermalRunId) != runId) return;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (Volatile.Read(ref _thermalRunId) != runId) return;
                    double pct = Math.Round(intensity * 100.0);
                    _currentThermalTargetPercent = pct;
                    ThermalSpinProgress.Value = sec;
                    ThermalSpinStatusText.Text = maxTemp > 0
                        ? Loc.T(
                            $"[Ramp ↑ {pct:0}%] {sec}/{totalSeconds}s  •  Temp: {maxTemp:0.#} °C",
                            $"[Ramp ↑ {pct:0}%] {sec}/{totalSeconds} dtk  •  Suhu: {maxTemp:0.#} °C")
                        : Loc.T(
                            $"[Ramp ↑ {pct:0}%] {sec}/{totalSeconds}s  •  Increasing load gradually...",
                            $"[Ramp ↑ {pct:0}%] {sec}/{totalSeconds} dtk  •  Menaikkan beban bertahap...");

                    double animSpeed = Math.Clamp(4.0 + (pct * 0.20), 4.0, 24.0);
                    foreach (var r in _cardRefs.Values)
                    {
                        r.AngularVelocityDegPerTick = animSpeed;
                        r.SpeedBar.Value = pct;
                        r.RpmText.Text = $"Ramp ↑ {pct:0}%";
                        r.StatusText.Text = Loc.T(
                            $"Ramping up gradually ({pct:0}%)...",
                            $"Menaikkan beban bertahap ({pct:0}%)...");
                    }
                });
            }, ct);

            if (Volatile.Read(ref _thermalRunId) != runId) return;
            ThermalSpinStatusText.Text = thermalCutoff
                ? Loc.T(
                    "Ramp stopped early by 86°C thermal guard — fan returning to Auto.",
                    "Ramp dihentikan otomatis oleh proteksi suhu 86°C — kipas kembali ke Auto.")
                : Loc.T(
                    "Gradual Ramp-Up (20% → 100%) complete ✓ Listen for fan slowing back to Auto.",
                    "Tes Ramp Bertahap (20% → 100%) selesai ✓ Dengarkan kipas melambat kembali ke Auto.");
        }
        catch (OperationCanceledException)
        {
            // ReturnToIdleAuto() or a newly started test already updated the status text.
        }
        finally
        {
            if (Volatile.Read(ref _thermalRunId) == runId)
            {
                _isThermalTesting = false;
                _isThermalRamping = false;
                _currentThermalTargetPercent = 0;
                ThermalSpinBtnText.Text = Loc.T("Start Thermal Spin Test", "Mulai Tes Putar Termal");
                ThermalSpinIcon.Glyph = "\uE768";
                await RefreshSnapshotAsync(rebuildCards: false);
            }
        }
    }

    private void RenderTemperatures(List<ThermalReading> temps)
    {
        ThermalSensorsList.Children.Clear();
        if (temps.Count == 0)
        {
            ThermalSensorsList.Children.Add(new TextBlock
            {
                Text = Loc.T(
                    "Hardware thermal sensors unavailable (enable Admin Mode to read CPU/GPU temperatures directly).",
                    "Sensor suhu hardware belum terbaca (aktifkan Mode Admin untuk membaca suhu CPU/GPU secara langsung)."),
                FontSize = 12,
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var t in temps.Take(6))
        {
            Color c = t.TemperatureC >= 80
                ? Color.FromArgb(255, 251, 113, 133)
                : t.TemperatureC >= 65 ? Color.FromArgb(255, 251, 191, 36) : Color.FromArgb(255, 74, 222, 128);

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = t.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            left.Children.Add(new TextBlock { Text = t.Source, FontSize = 10.5, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(left);

            var val = new TextBlock
            {
                Text = $"{t.TemperatureC:0.#} °C",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(c),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(val, 1);
            row.Children.Add(val);

            ThermalSensorsList.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6),
                Child = row
            });
        }
    }

    private static Button MakeColoredPresetButton(string text, Color accent, Action onClick)
    {
        var bg = Color.FromArgb(52, accent.R, accent.G, accent.B);
        var hoverBg = Color.FromArgb(84, accent.R, accent.G, accent.B);
        var pressedBg = Color.FromArgb(112, accent.R, accent.G, accent.B);
        var border = Color.FromArgb(165, accent.R, accent.G, accent.B);
        var hoverBorder = Color.FromArgb(220, accent.R, accent.G, accent.B);

        var b = new Button
        {
            Content = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.WrapWholeWords
            },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(1.2)
        };
        b.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(hoverBg);
        b.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(pressedBg);
        b.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(hoverBorder);
        b.Resources["ButtonBorderBrushPressed"] = new SolidColorBrush(hoverBorder);
        b.Click += (_, _) => onClick();
        return b;
    }

    private static (Canvas Canvas, RotateTransform Rotate) CreateAnimatedFanIcon()
    {
        var canvas = new Canvas { Width = 62, Height = 62 };
        var rotate = new RotateTransform { CenterX = 31, CenterY = 31, Angle = 0 };
        var bladeGroup = new Canvas { Width = 62, Height = 62, RenderTransform = rotate };

        var bladeBrush = new SolidColorBrush(Color.FromArgb(230, 34, 211, 238));
        for (int i = 0; i < 5; i++)
        {
            var blade = new Ellipse
            {
                Width = 13,
                Height = 26,
                Fill = bladeBrush,
                RenderTransformOrigin = new Point(0.5, 1.0),
                RenderTransform = new RotateTransform { Angle = i * 72 }
            };
            Canvas.SetLeft(blade, 31 - 6.5);
            Canvas.SetTop(blade, 5);
            bladeGroup.Children.Add(blade);
        }

        var hub = new Ellipse
        {
            Width = 16,
            Height = 16,
            Fill = new SolidColorBrush(Color.FromArgb(255, 15, 23, 42)),
            Stroke = new SolidColorBrush(Color.FromArgb(255, 125, 211, 252)),
            StrokeThickness = 2
        };
        Canvas.SetLeft(hub, 23);
        Canvas.SetTop(hub, 23);

        canvas.Children.Add(bladeGroup);
        canvas.Children.Add(hub);
        return (canvas, rotate);
    }
}
