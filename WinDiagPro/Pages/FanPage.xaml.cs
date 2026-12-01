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

public sealed partial class FanPage : Page
{
    private readonly FanService _fanService = new();
    private FanSnapshot? _latestSnapshot;
    private DispatcherTimer? _pollTimer;
    private DispatcherTimer? _spinAnimTimer;
    private CancellationTokenSource? _thermalTestCts;
    private CancellationTokenSource? _rampTestCts;
    private bool _isThermalTesting;
    private string? _activeTestingFanId;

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
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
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

        FanCountHeroText.Text = $"{snap.Fans.Count} Kipas";
        FanCountSubText.Text = snap.HasHardwareRpmSensors ? "Sensor RPM hardware aktif" : "Deteksi pendingin ACPI / EC";

        var maxRpm = snap.Fans.Where(f => f.Rpm.HasValue).Select(f => f.Rpm!.Value).DefaultIfEmpty(0).Max();
        MaxRpmHeroText.Text = maxRpm > 0 ? $"{maxRpm:N0} RPM" : (snap.Fans.Count > 0 ? "Auto EC" : "-- RPM");
        MaxRpmSubText.Text = maxRpm > 0 ? "Putaran tertinggi saat ini" : "RPM disembunyikan firmware EC";

        var maxTemp = snap.Temperatures.Select(t => t.TemperatureC).DefaultIfEmpty(0).Max();
        PeakTempHeroText.Text = maxTemp > 0 ? $"{maxTemp:0.#} °C" : "N/A";
        PeakTempHeroText.Foreground = new SolidColorBrush(maxTemp >= 80
            ? Color.FromArgb(255, 251, 113, 133)
            : maxTemp >= 65 ? Color.FromArgb(255, 251, 191, 36) : Color.FromArgb(255, 74, 222, 128));

        PwmSupportHeroText.Text = snap.HasControllableFans ? "PWM Langsung" : "Auto BIOS / EC";
        PwmSupportSubText.Text = snap.HasControllableFans
            ? $"{snap.Fans.Count(f => f.CanControlSpeed)} kipas dapat diatur %"
            : "Gunakan Tes Putar Termal 15 dtk";

        FanTelemetryInfoBar.Title = snap.HasControllableFans ? "Kontrol Kipas Aktif" : "Info Sensor Kipas";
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
            $"{snap.Fans.Count} Kipas Terdeteksi",
            maxRpm > 0 ? $"Tertinggi: {maxRpm:N0} RPM • Suhu {maxTemp:0.#}°C" : $"{snap.Fans.Count} perangkat pendingin aktif",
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
                    Text = "Tidak ada sensor kipas yang terekspos langsung ke Windows. Coba jalankan sebagai Administrator atau gunakan Tes Putar Termal di bawah.",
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

            var cardGrid = new Grid { ColumnSpacing = 18 };
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });

            // Left: Animated spinning fan icon preview
            var iconHolder = new Border
            {
                Width = 78,
                Height = 78,
                CornerRadius = new CornerRadius(39),
                Background = new SolidColorBrush(Color.FromArgb(30, 6, 182, 212)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(85, 34, 211, 238)),
                BorderThickness = new Thickness(1.5),
                Child = fanCanvas
            };
            cardGrid.Children.Add(iconHolder);

            // Middle: Fan identity + RPM + progress bar
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            titleRow.Children.Add(new TextBlock { Text = fan.Name, FontSize = 16, FontWeight = FontWeights.SemiBold });
            titleRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(36, 14, 165, 233)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = fan.Category, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248)) }
            });
            mid.Children.Add(titleRow);
            mid.Children.Add(new TextBlock { Text = fan.HardwareSource, FontSize = 11.5, Opacity = 0.68 });
            mid.Children.Add(speedBar);
            mid.Children.Add(statusText);
            Grid.SetColumn(mid, 1);
            cardGrid.Children.Add(mid);

            // Right: Live RPM & Individual Spin Test Controls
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

                var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                btnRow.Children.Add(MakePresetButton("Auto", () =>
                {
                    _manualOverridePercent.Remove(fan.Id);
                    _fanService.TryResetFanToAuto(fan.Id);
                }));
                btnRow.Children.Add(MakePresetButton("50%", () => slider.Value = 50));
                btnRow.Children.Add(MakePresetButton("100%", () => slider.Value = 100));

                var rampBtn = new Button
                {
                    Content = "Tes Putaran",
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 5, 10, 5),
                    FontSize = 11.5,
                    Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(120, 74, 222, 128))
                };
                rampBtn.Click += async (_, _) => await RunIndividualRampTestAsync(fan, slider, rampBtn);
                btnRow.Children.Add(rampBtn);
                right.Children.Add(btnRow);
            }
            else
            {
                var ecControls = new StackPanel { Spacing = 6 };
                var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };

                var stopBtn = MakePresetButton("Idle / Auto", () =>
                {
                    _thermalTestCts?.Cancel();
                });
                var medBtn = MakePresetButton("Sedang (50%)", () => StartThermalSpinLevel(15, 0.50, "Sedang (~50% Beban)"));
                var maxBtn = MakePresetButton("Kencang (100%)", () => StartThermalSpinLevel(18, 1.0, "Kencang (100% Spin-Up)"));
                maxBtn.Background = new SolidColorBrush(Color.FromArgb(45, 245, 158, 11));
                maxBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 251, 191, 36));

                var rampBtn = MakePresetButton("Ramp", () => StartThermalRampSequence());
                rampBtn.Background = new SolidColorBrush(Color.FromArgb(45, 34, 197, 94));
                rampBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 74, 222, 128));

                modeRow.Children.Add(stopBtn);
                modeRow.Children.Add(medBtn);
                modeRow.Children.Add(maxBtn);
                modeRow.Children.Add(rampBtn);
                ecControls.Children.Add(modeRow);

                ecControls.Children.Add(new TextBlock
                {
                    Text = "EC laptop mengunci PWM langsung — pilih level uji beban di atas untuk memicu kipas naik.",
                    FontSize = 10.5,
                    Opacity = 0.68,
                    TextWrapping = TextWrapping.Wrap
                });
                right.Children.Add(ecControls);
            }

            Grid.SetColumn(right, 2);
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
                : (_isThermalTesting ? "Spin-Up Aktif" : (fan.SpeedPercent.HasValue ? $"{fan.SpeedPercent.Value:0}%" : "EC Auto"));
            if (_activeTestingFanId != fan.Id)
            {
                r.StatusText.Text = _isThermalTesting ? "Menguji respons putaran kipas..." : fan.StatusText;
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
                    vr.StatusText.Text = $"Tes Putaran Otomatis: {pct}% — dengarkan & pantau RPM...";
                await Task.Delay(2500, ct);
            }

            _fanService.TryResetFanToAuto(fan.Id);
            _manualOverridePercent.Remove(fan.Id);
            if (_cardRefs.TryGetValue(fan.Id, out var doneVr))
                doneVr.StatusText.Text = "Tes Putaran Selesai ✓ (Kembali ke Auto)";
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

        StartThermalSpinLevel(15, 1.0, "Kencang (100% Spin-Up)");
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
        ThermalSpinBtnText.Text = "Hentikan Tes";
        ThermalSpinIcon.Glyph = "\uE71A";
        ThermalSpinProgress.Maximum = durationSec;
        ThermalSpinProgress.Value = 0;
        ThermalSpinStatusText.Text = $"Mode {levelLabel} — memicu putaran kipas (proteksi maks 86°C)...";

        // Ensure Windows Cooling Policy is Active so the EC spins up the fan aggressively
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
                        ? $"[{levelLabel}] {sec}/{durationSec} dtk  •  Suhu: {maxTemp:0.#} °C"
                        : $"[{levelLabel}] {sec}/{durationSec} dtk  •  Memicu kurva kipas EC...";
                });
            }, _thermalTestCts.Token);

            ThermalSpinStatusText.Text = $"Tes {levelLabel} selesai ✓ Kipas akan kembali pelan secara bertahap.";
        }
        catch (OperationCanceledException)
        {
            ThermalSpinStatusText.Text = "Tes dihentikan — kipas kembali ke mode Idle/Auto.";
        }
        finally
        {
            _isThermalTesting = false;
            ThermalSpinBtnText.Text = "Mulai Tes Putar Termal";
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
        ThermalSpinBtnText.Text = "Hentikan Ramp";
        ThermalSpinIcon.Glyph = "\uE71A";
        ThermalSpinProgress.Maximum = 18;
        ThermalSpinProgress.Value = 0;

        _ = _fanService.SetWindowsCoolingPolicyAsync(true);

        try
        {
            // Phase 1: 6s Medium (~50%)
            foreach (var r in _cardRefs.Values) { r.AngularVelocityDegPerTick = 12.0; r.SpeedBar.Value = 50; }
            await _fanService.RunSafeThermalSpinUpAsync(6, 0.50, (sec, maxTemp) =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ThermalSpinProgress.Value = sec;
                    ThermalSpinStatusText.Text = $"[Ramp 1/2: Sedang] {sec}/18 dtk  •  Suhu: {maxTemp:0.#} °C";
                });
            }, ct);

            // Phase 2: 12s Full (100%)
            foreach (var r in _cardRefs.Values) { r.AngularVelocityDegPerTick = 24.0; r.SpeedBar.Value = 96; }
            await _fanService.RunSafeThermalSpinUpAsync(12, 1.0, (sec, maxTemp) =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ThermalSpinProgress.Value = 6 + sec;
                    ThermalSpinStatusText.Text = $"[Ramp 2/2: Kencang] {6 + sec}/18 dtk  •  Suhu: {maxTemp:0.#} °C";
                });
            }, ct);

            ThermalSpinStatusText.Text = "Tes Ramp Bertahap selesai ✓ Dengarkan kipas melambat kembali ke Auto.";
        }
        catch (OperationCanceledException)
        {
            ThermalSpinStatusText.Text = "Tes Ramp dihentikan oleh pengguna.";
        }
        finally
        {
            _isThermalTesting = false;
            ThermalSpinBtnText.Text = "Mulai Tes Putar Termal";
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
                Text = "Sensor suhu hardware belum terbaca (aktifkan Mode Admin untuk membaca suhu CPU/GPU secara langsung).",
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
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 5, 9, 5),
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
