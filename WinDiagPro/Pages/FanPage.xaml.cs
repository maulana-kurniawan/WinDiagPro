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
    private bool _isThermalTesting;
    private string? _activeTestingFanId;
    private int _lastLayoutTier = -1;
    private bool _isCompactFanCard;
    private bool _isNarrowFanButtons;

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
        bool narrowBtns = w < 560;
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
            ThermalSpinStatusText.Text = Loc.T("Ready — thermal safety guard active (max 86°C)", "Siap — proteksi suhu aktif (maks 86°C)");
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
        _ = RefreshSnapshotAsync(rebuildCards: true);
    }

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

                var autoBtn = MakePresetButton("Auto", () =>
                {
                    _manualOverridePercent.Remove(fan.Id);
                    _fanService.TryResetFanToAuto(fan.Id);
                });
                var halfBtn = MakePresetButton("50%", () => slider.Value = 50);
                var fullBtn = MakePresetButton("100%", () => slider.Value = 100);
                var rampBtn = new Button
                {
                    Content = Loc.T("Spin Test", "Tes Putaran"),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 5, 8, 5),
                    FontSize = 11.5,
                    Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(120, 74, 222, 128))
                };
                rampBtn.Click += async (_, _) => await RunIndividualRampTestAsync(fan, slider, rampBtn);

                var btnGrid = new Grid();
                btnGrid.Children.Add(autoBtn);
                btnGrid.Children.Add(halfBtn);
                btnGrid.Children.Add(fullBtn);
                btnGrid.Children.Add(rampBtn);
                ResponsiveLayoutHelper.ApplyUniformGrid(btnGrid, [autoBtn, halfBtn, fullBtn, rampBtn], _isNarrowFanButtons ? 2 : 4, colSpacing: 6, rowSpacing: 6);
                right.Children.Add(btnGrid);
            }
            else
            {
                var ecControls = new StackPanel { Spacing = 6 };
                var stopBtn = MakePresetButton("Idle / Auto", () =>
                {
                    _thermalTestCts?.Cancel();
                });
                var medBtn = MakePresetButton(Loc.T("Medium (50%)", "Sedang (50%)"), () => StartThermalSpinLevel(15, 0.50, Loc.T("Medium (~50% Load)", "Sedang (~50% Beban)")));
                var maxBtn = MakePresetButton(Loc.T("High (100%)", "Kencang (100%)"), () => StartThermalSpinLevel(18, 1.0, Loc.T("High (100% Spin-Up)", "Kencang (100% Spin-Up)")));
                maxBtn.Background = new SolidColorBrush(Color.FromArgb(45, 245, 158, 11));
                maxBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 251, 191, 36));

                var rampBtn = MakePresetButton("Ramp", () => StartThermalRampSequence());
                rampBtn.Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94));
                rampBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 74, 222, 128));

                var modeGrid = new Grid();
                modeGrid.Children.Add(stopBtn);
                modeGrid.Children.Add(medBtn);
                modeGrid.Children.Add(maxBtn);
                modeGrid.Children.Add(rampBtn);
                ResponsiveLayoutHelper.ApplyUniformGrid(modeGrid, [stopBtn, medBtn, maxBtn, rampBtn], _isNarrowFanButtons ? 2 : 4, colSpacing: 6, rowSpacing: 6);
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
            r.RpmText.Text = fan.Rpm.HasValue
                ? $"{fan.Rpm.Value:N0} RPM"
                : (_isThermalTesting ? Loc.T("Spin-Up Active", "Spin-Up Aktif") : (fan.SpeedPercent.HasValue ? $"{fan.SpeedPercent.Value:0}%" : "EC Auto"));
            if (_activeTestingFanId != fan.Id)
            {
                r.StatusText.Text = _isThermalTesting ? Loc.T("Testing fan spin response...", "Menguji respons putaran kipas...") : fan.StatusText;
            }
            if (fan.SpeedPercent.HasValue)
            {
                r.SpeedBar.Value = fan.SpeedPercent.Value;
            }
            else if (_isThermalTesting)
            {
                r.SpeedBar.Value = 88;
            }
            r.AngularVelocityDegPerTick = ComputeAngularVelocity(fan);
        }
    }

    private double ComputeAngularVelocity(FanInfo fan)
    {
        if (_isThermalTesting) return 22.0;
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
        btn.IsEnabled = false;

        try
        {
            int[] steps = [40, 70, 100];
            foreach (int pct in steps)
            {
                ct.ThrowIfCancellationRequested();
                slider.Value = pct;
                if (_cardRefs.TryGetValue(fan.Id, out var vr))
                    vr.StatusText.Text = Loc.T($"Auto Spin Test: {pct}% — listen & watch RPM...", $"Tes Putaran Otomatis: {pct}% — dengarkan & pantau RPM...");
                await Task.Delay(2500, ct);
            }

            _fanService.TryResetFanToAuto(fan.Id);
            _manualOverridePercent.Remove(fan.Id);
            if (_cardRefs.TryGetValue(fan.Id, out var doneVr))
                doneVr.StatusText.Text = Loc.T("Spin Test Complete ✓ (Returned to Auto)", "Tes Putaran Selesai ✓ (Kembali ke Auto)");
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
            _thermalTestCts?.Cancel();
            return;
        }

        StartThermalSpinLevel(15, 1.0, Loc.T("High (100% Spin-Up)", "Kencang (100% Spin-Up)"));
    }

    private async void StartThermalSpinLevel(int durationSec, double intensity, string levelLabel)
    {
        if (_isThermalTesting)
        {
            _thermalTestCts?.Cancel();
            await Task.Delay(150);
        }

        _isThermalTesting = true;
        _thermalTestCts = new CancellationTokenSource();
        ThermalSpinBtnText.Text = Loc.T("Stop Test", "Hentikan Tes");
        ThermalSpinIcon.Glyph = "\uE71A";
        ThermalSpinProgress.Maximum = durationSec;
        ThermalSpinProgress.Value = 0;
        ThermalSpinStatusText.Text = Loc.T(
            $"Mode {levelLabel} — triggering fan spin-up (max 86°C guard)...",
            $"Mode {levelLabel} — memicu putaran kipas (proteksi maks 86°C)...");

        _ = _fanService.SetWindowsCoolingPolicyAsync(true);

        double animSpeed = intensity >= 0.9 ? 23.0 : 12.5;
        foreach (var r in _cardRefs.Values)
        {
            r.AngularVelocityDegPerTick = animSpeed;
            r.SpeedBar.Value = intensity >= 0.9 ? 92 : 55;
        }

        try
        {
            await _fanService.RunSafeThermalSpinUpAsync(durationSec, intensity, (sec, maxTemp) =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ThermalSpinProgress.Value = sec;
                    ThermalSpinStatusText.Text = maxTemp > 0
                        ? Loc.T($"[{levelLabel}] {sec}/{durationSec}s  •  Temp: {maxTemp:0.#} °C", $"[{levelLabel}] {sec}/{durationSec} dtk  •  Suhu: {maxTemp:0.#} °C")
                        : Loc.T($"[{levelLabel}] {sec}/{durationSec}s  •  Triggering EC fan curve...", $"[{levelLabel}] {sec}/{durationSec} dtk  •  Memicu kurva kipas EC...");
                });
            }, _thermalTestCts.Token);

            ThermalSpinStatusText.Text = Loc.T(
                $"{levelLabel} test complete ✓ Fan will gradually slow down.",
                $"Tes {levelLabel} selesai ✓ Kipas akan kembali pelan secara bertahap.");
        }
        catch (OperationCanceledException)
        {
            ThermalSpinStatusText.Text = Loc.T("Test stopped — fan returning to Idle/Auto.", "Tes dihentikan — kipas kembali ke mode Idle/Auto.");
        }
        finally
        {
            _isThermalTesting = false;
            ThermalSpinBtnText.Text = Loc.T("Start Thermal Spin Test", "Mulai Tes Putar Termal");
            ThermalSpinIcon.Glyph = "\uE768";
            await RefreshSnapshotAsync(rebuildCards: false);
        }
    }

    private async void StartThermalRampSequence()
    {
        if (_isThermalTesting)
        {
            _thermalTestCts?.Cancel();
            await Task.Delay(150);
        }

        _isThermalTesting = true;
        _thermalTestCts = new CancellationTokenSource();
        var ct = _thermalTestCts.Token;
        ThermalSpinBtnText.Text = Loc.T("Stop Ramp", "Hentikan Ramp");
        ThermalSpinIcon.Glyph = "\uE71A";
        ThermalSpinProgress.Maximum = 18;
        ThermalSpinProgress.Value = 0;

        _ = _fanService.SetWindowsCoolingPolicyAsync(true);

        try
        {
            foreach (var r in _cardRefs.Values) { r.AngularVelocityDegPerTick = 12.0; r.SpeedBar.Value = 50; }
            await _fanService.RunSafeThermalSpinUpAsync(6, 0.50, (sec, maxTemp) =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ThermalSpinProgress.Value = sec;
                    ThermalSpinStatusText.Text = Loc.T(
                        $"[Ramp 1/2: Medium] {sec}/18s  •  Temp: {maxTemp:0.#} °C",
                        $"[Ramp 1/2: Sedang] {sec}/18 dtk  •  Suhu: {maxTemp:0.#} °C");
                });
            }, ct);

            foreach (var r in _cardRefs.Values) { r.AngularVelocityDegPerTick = 24.0; r.SpeedBar.Value = 96; }
            await _fanService.RunSafeThermalSpinUpAsync(12, 1.0, (sec, maxTemp) =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ThermalSpinProgress.Value = 6 + sec;
                    ThermalSpinStatusText.Text = Loc.T(
                        $"[Ramp 2/2: High] {6 + sec}/18s  •  Temp: {maxTemp:0.#} °C",
                        $"[Ramp 2/2: Kencang] {6 + sec}/18 dtk  •  Suhu: {maxTemp:0.#} °C");
                });
            }, ct);

            ThermalSpinStatusText.Text = Loc.T("Stepped Ramp test complete ✓ Listen for fan slowing back to Auto.", "Tes Ramp Bertahap selesai ✓ Dengarkan kipas melambat kembali ke Auto.");
        }
        catch (OperationCanceledException)
        {
            ThermalSpinStatusText.Text = Loc.T("Ramp test stopped by user.", "Tes Ramp dihentikan oleh pengguna.");
        }
        finally
        {
            _isThermalTesting = false;
            ThermalSpinBtnText.Text = Loc.T("Start Thermal Spin Test", "Mulai Tes Putar Termal");
            ThermalSpinIcon.Glyph = "\uE768";
            await RefreshSnapshotAsync(rebuildCards: false);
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

    private static Button MakePresetButton(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 5, 7, 5),
            FontSize = 11.5
        };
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
