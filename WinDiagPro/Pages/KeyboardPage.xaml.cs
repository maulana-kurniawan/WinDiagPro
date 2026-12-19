using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class KeyboardPage : Page, ILocalizablePage
{
    private const double UnitPx = 56.0;
    private const double KeyGap = 5.0;

    private readonly KeyboardHookService _hookService = new();
    private KeyboardLayoutMode _currentMode = KeyboardLayoutMode.UsLaptop78Ultrabook;
    private List<KeyDefinition> _currentKeys = new();

    private readonly Dictionary<string, Border> _keyBorders = new();
    private readonly Dictionary<string, TextBlock> _keyLabels = new();
    private readonly HashSet<string> _testedKeyIds = new();
    private readonly HashSet<string> _heldKeyIds = new();
    private int _totalPressCount;
    private int _maxSimultaneous;
    private int _lastLayoutTier = -1;

    private static readonly SolidColorBrush IdleBg = new(Color.FromArgb(255, 30, 41, 59));
    private static readonly SolidColorBrush IdleBorder = new(Color.FromArgb(255, 71, 85, 105));
    private static readonly SolidColorBrush IdleText = new(Color.FromArgb(255, 226, 232, 240));

    private static readonly SolidColorBrush ActiveBg = new(Color.FromArgb(255, 14, 165, 233));
    private static readonly SolidColorBrush ActiveBorder = new(Color.FromArgb(255, 125, 211, 252));

    private static readonly SolidColorBrush TestedBg = new(Color.FromArgb(255, 22, 163, 74));
    private static readonly SolidColorBrush TestedBorder = new(Color.FromArgb(255, 74, 222, 128));
    private static readonly SolidColorBrush WhiteText = new(Colors.White);

    public KeyboardPage()
    {
        InitializeComponent();
        _hookService.KeyEventReceived += OnKeyEventReceived;

        LayoutComboBox.ItemsSource = KeyboardLayoutDefinitions.AvailableLayouts;
        LayoutComboBox.SelectedIndex = 0;
        ApplyLocalization();
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 440 ? 0 : (w < 480 ? 1 : (w < 640 ? 2 : (w < 720 ? 3 : (w < 920 ? 4 : (w < 1060 ? 5 : 6)))));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, ResetKeyboardBtn,
            isStacked: w < 640,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 16, rowSpacing: 10);

        // Layout dropdown bar: 3 cols wide, 2 rows medium, 3 rows compact
        LayoutBarGrid.ColumnDefinitions.Clear();
        LayoutBarGrid.RowDefinitions.Clear();
        if (w < 640)
        {
            LayoutBarGrid.ColumnSpacing = 0;
            LayoutBarGrid.RowSpacing = 8;
            LayoutBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            LayoutBarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            LayoutBarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            LayoutBarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(LayoutLabelPanel, 0); Grid.SetColumn(LayoutLabelPanel, 0); Grid.SetColumnSpan(LayoutLabelPanel, 1);
            Grid.SetRow(LayoutComboBox, 1); Grid.SetColumn(LayoutComboBox, 0); Grid.SetColumnSpan(LayoutComboBox, 1);
            Grid.SetRow(LayoutDescriptionText, 2); Grid.SetColumn(LayoutDescriptionText, 0); Grid.SetColumnSpan(LayoutDescriptionText, 1);
        }
        else if (w < 1060)
        {
            LayoutBarGrid.ColumnSpacing = 12;
            LayoutBarGrid.RowSpacing = 8;
            LayoutBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            LayoutBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            LayoutBarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            LayoutBarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(LayoutLabelPanel, 0); Grid.SetColumn(LayoutLabelPanel, 0); Grid.SetColumnSpan(LayoutLabelPanel, 1);
            Grid.SetRow(LayoutComboBox, 0); Grid.SetColumn(LayoutComboBox, 1); Grid.SetColumnSpan(LayoutComboBox, 1);
            Grid.SetRow(LayoutDescriptionText, 1); Grid.SetColumn(LayoutDescriptionText, 0); Grid.SetColumnSpan(LayoutDescriptionText, 2);
        }
        else
        {
            LayoutBarGrid.ColumnSpacing = 14;
            LayoutBarGrid.RowSpacing = 0;
            LayoutBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            LayoutBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
            LayoutBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            LayoutBarGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(LayoutLabelPanel, 0); Grid.SetColumn(LayoutLabelPanel, 0); Grid.SetColumnSpan(LayoutLabelPanel, 1);
            Grid.SetRow(LayoutComboBox, 0); Grid.SetColumn(LayoutComboBox, 1); Grid.SetColumnSpan(LayoutComboBox, 1);
            Grid.SetRow(LayoutDescriptionText, 0); Grid.SetColumn(LayoutDescriptionText, 2); Grid.SetColumnSpan(LayoutDescriptionText, 1);
        }
        LayoutBarGrid.InvalidateMeasure();
        LayoutBarGrid.InvalidateArrange();

        // 4 HUD stat cards: 4-col wide, 2x2 medium, 1-col extra narrow
        ResponsiveLayoutHelper.ApplyUniformGrid(
            HudStatsGrid,
            [HudProgressCard, HudLastKeyCard, HudActiveKeysCard, HudTotalCard],
            columns: w < 480 ? 1 : (w < 920 ? 2 : 4),
            colSpacing: 12, rowSpacing: 12);

        bool stackLegend = w < 720;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            VisualizerHeaderGrid, VisualizerHeadingText, LegendPanel,
            isStacked: stackLegend,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 12, rowSpacing: 8);
        LegendPanel.HorizontalAlignment = stackLegend ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        LegendPanel.Orientation = w < 440 ? Orientation.Vertical : Orientation.Horizontal;
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("Interactive Keyboard Diagnostics", "Diagnostik Keyboard Interaktif");
        PageSubtitleText.Text = Loc.T(
            "Press physical keys on your keyboard — working keys turn GREEN. System keys (Win, Alt, Tab, F1–F12) are automatically locked during testing.",
            "Tekan tombol fisik pada keyboard Anda — tombol berfungsi berubah HIJAU. Tombol sistem (Win, Alt, Tab, F1–F12) otomatis ditahan selama tes.");
        ResetTestBtnText.Text = Loc.T("Reset Test", "Reset Tes");
        LayoutLabelText.Text = Loc.T("Keyboard Layout:", "Layout Keyboard:");
        LayoutDescriptionText.Text = KeyboardLayoutDefinitions.GetLocalizedDescription(_currentMode);

        ProgressHeadingText.Text = Loc.T("TEST PROGRESS", "PROGRES PENGUJIAN");
        LastKeyHeadingText.Text = Loc.T("LAST KEY PRESSED", "TOMBOL TERAKHIR DITEKAN");
        ActiveKeysHeadingText.Text = Loc.T("ACTIVE KEYS (ROLLOVER)", "TOMBOL AKTIF (ROLLOVER)");
        TotalPressesHeadingText.Text = Loc.T("TOTAL KEYPRESSES", "TOTAL TEKANAN");
        TotalPressesSubText.Text = Loc.T("Physical keystrokes detected", "Input fisik terdeteksi");
        VisualizerHeadingText.Text = Loc.T("REAL-TIME KEYBOARD VISUALIZATION", "VISUALISASI KEYBOARD REAL-TIME");
        LegendIdleText.Text = Loc.T("Untested", "Belum Ditekan");
        LegendHeldText.Text = Loc.T("Held Down", "Sedang Ditahan");
        LegendNormalText.Text = Loc.T("Working (Green)", "Normal (Hijau)");

        if (_totalPressCount == 0)
        {
            LastKeyNameText.Text = Loc.T("Waiting for input...", "Menunggu input...");
        }

        UpdateStatsHud();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyLocalization();
        // Always capture & suppress system shortcut keys by default while testing keyboard
        _hookService.SuppressSystemKeys = true;
        _hookService.Start(MainWindow.CurrentHwnd, InputHookMode.KeyboardTest);
        OsTouchpadGestureGuard.SetEnabled(true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _hookService.Stop();
        OsTouchpadGestureGuard.SetEnabled(false);
        _heldKeyIds.Clear();
    }

    private void LayoutComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LayoutComboBox.SelectedItem is KeyboardLayoutOption opt)
        {
            LayoutDescriptionText.Text = KeyboardLayoutDefinitions.GetLocalizedDescription(opt.Mode);
            BuildKeyboardVisual(opt.Mode);
        }
    }

    private void BuildKeyboardVisual(KeyboardLayoutMode mode)
    {
        _currentMode = mode;
        var (keys, totalW, totalH) = KeyboardLayoutDefinitions.GetLayout(mode);
        _currentKeys = keys;

        KeyboardCanvas.Children.Clear();
        _keyBorders.Clear();
        _keyLabels.Clear();

        KeyboardCanvas.Width = totalW * UnitPx;
        KeyboardCanvas.Height = totalH * UnitPx;

        foreach (var k in keys)
        {
            double pxW = Math.Max(20, k.Width * UnitPx - KeyGap);
            double pxH = Math.Max(18, k.Height * UnitPx - (k.Height < 0.7 ? 3.0 : KeyGap));
            bool isHalfHeight = k.Height < 0.7;

            var mainLabel = new TextBlock
            {
                Text = k.Label,
                FontSize = isHalfHeight ? 10 : (k.Label.Length > 4 ? 11 : (k.Label.Length > 2 ? 12.5 : 14)),
                FontWeight = FontWeights.SemiBold,
                Foreground = IdleText,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };

            UIElement content;
            if (!string.IsNullOrEmpty(k.SubLabel))
            {
                var grid = new Grid { Padding = new Thickness(4, 2, 4, 2) };
                grid.Children.Add(new TextBlock
                {
                    Text = k.SubLabel,
                    FontSize = 9.5,
                    Opacity = 0.65,
                    Foreground = WhiteText,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top
                });
                mainLabel.VerticalAlignment = VerticalAlignment.Bottom;
                mainLabel.HorizontalAlignment = HorizontalAlignment.Left;
                grid.Children.Add(mainLabel);
                content = grid;
            }
            else
            {
                content = mainLabel;
            }

            var border = new Border
            {
                Width = pxW,
                Height = pxH,
                CornerRadius = new CornerRadius(isHalfHeight ? 5 : 7),
                BorderThickness = isHalfHeight ? new Thickness(1.2, 1.2, 1.2, 2.0) : new Thickness(1.5, 1.5, 1.5, 3.0),
                Background = IdleBg,
                BorderBrush = IdleBorder,
                Child = content
            };

            Canvas.SetLeft(border, k.X * UnitPx + KeyGap / 2.0);
            Canvas.SetTop(border, k.Y * UnitPx + (isHalfHeight ? 1.5 : KeyGap / 2.0));
            KeyboardCanvas.Children.Add(border);

            _keyBorders[k.Id] = border;
            _keyLabels[k.Id] = mainLabel;
            ApplyKeyStyle(k.Id);
        }

        UpdateStatsHud();
    }

    private void OnKeyEventReceived(KeyboardEventInfo ev)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var matched = FindMatchingKey(ev);

            if (ev.IsKeyDown)
            {
                _totalPressCount++;
                LastKeyNameText.Text = ev.KeyName;
                LastKeyCodesText.Text = $"VK: 0x{ev.VirtualKey:X2}  •  Scan: 0x{ev.ScanCode:X2}{(ev.IsExtended ? " (Ext)" : "")}";
                TotalPressesText.Text = _totalPressCount.ToString("N0");

                if (matched is not null)
                {
                    _testedKeyIds.Add(matched.Id);
                    _heldKeyIds.Add(matched.Id);
                    ApplyKeyStyle(matched.Id);
                }
            }
            else
            {
                if (matched is not null)
                {
                    _heldKeyIds.Remove(matched.Id);
                    ApplyKeyStyle(matched.Id);
                }
            }

            if (_heldKeyIds.Count > _maxSimultaneous)
            {
                _maxSimultaneous = _heldKeyIds.Count;
            }

            UpdateStatsHud();
        });
    }

    private KeyDefinition? FindMatchingKey(KeyboardEventInfo ev)
    {
        var exact = _currentKeys.FirstOrDefault(k =>
            k.VirtualKey == ev.VirtualKey &&
            k.IsExtended.HasValue &&
            k.IsExtended.Value == ev.IsExtended);

        if (exact is not null) return exact;

        int vk = ev.VirtualKey switch
        {
            0x10 => ev.IsExtended ? 0xA1 : 0xA0,
            0x11 => ev.IsExtended ? 0xA3 : 0xA2,
            0x12 => ev.IsExtended ? 0xA5 : 0xA4,
            _ => ev.VirtualKey
        };

        return _currentKeys.FirstOrDefault(k => k.VirtualKey == vk);
    }

    private void ApplyKeyStyle(string keyId)
    {
        if (!_keyBorders.TryGetValue(keyId, out var border) || !_keyLabels.TryGetValue(keyId, out var label))
            return;

        if (_heldKeyIds.Contains(keyId))
        {
            border.Background = ActiveBg;
            border.BorderBrush = ActiveBorder;
            border.BorderThickness = new Thickness(2);
            label.Foreground = WhiteText;
        }
        else if (_testedKeyIds.Contains(keyId))
        {
            border.Background = TestedBg;
            border.BorderBrush = TestedBorder;
            border.BorderThickness = new Thickness(1.5, 1.5, 1.5, 3.0);
            label.Foreground = WhiteText;
        }
        else
        {
            border.Background = IdleBg;
            border.BorderBrush = IdleBorder;
            border.BorderThickness = new Thickness(1.5, 1.5, 1.5, 3.0);
            label.Foreground = IdleText;
        }
    }

    private void UpdateStatsHud()
    {
        int totalInLayout = _currentKeys.Count;
        int testedInLayout = _currentKeys.Count(k => _testedKeyIds.Contains(k.Id));
        double pct = totalInLayout > 0 ? (testedInLayout * 100.0 / totalInLayout) : 0;

        KeyboardProgressBar.Value = pct;
        ProgressPercentText.Text = $"{pct:0.#}%";
        TestedCountText.Text = Loc.T(
            $"{testedInLayout} / {totalInLayout} keys tested in this layout",
            $"{testedInLayout} / {totalInLayout} tombol pada layout ini teruji");

        if (_heldKeyIds.Count > 0)
        {
            var heldLabels = _currentKeys.Where(k => _heldKeyIds.Contains(k.Id)).Select(k => k.Label);
            ActiveKeysText.Text = string.Join(" + ", heldLabels);
        }
        else
        {
            ActiveKeysText.Text = Loc.T("None", "Tidak ada");
        }
        MaxRolloverText.Text = Loc.T(
            $"Max simultaneous: {_maxSimultaneous} keys",
            $"Maks simultan: {_maxSimultaneous} tombol");

        if (testedInLayout > 0)
        {
            var status = pct >= 90 ? TestStatus.Passed : TestStatus.Testing;
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Keyboard,
                status,
                Loc.T($"{pct:0}% Tested", $"{pct:0}% Teruji"),
                Loc.T($"{testedInLayout}/{totalInLayout} keys working (green)", $"{testedInLayout}/{totalInLayout} tombol berfungsi (warna hijau)"),
                pct);
        }
    }

    private void ResetKeyboard_Click(object sender, RoutedEventArgs e)
    {
        _testedKeyIds.Clear();
        _heldKeyIds.Clear();
        _totalPressCount = 0;
        _maxSimultaneous = 0;
        LastKeyNameText.Text = Loc.T("Waiting for input...", "Menunggu input...");
        LastKeyCodesText.Text = "VK: - • Scan: -";
        TotalPressesText.Text = "0";
        foreach (var id in _keyBorders.Keys)
        {
            ApplyKeyStyle(id);
        }
        UpdateStatsHud();
        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Keyboard,
            TestStatus.Untested,
            Loc.T("0% Tested", "0% Teruji"),
            Loc.T("Keys turn green when pressed + system keys locked", "Tombol berubah hijau saat ditekan + tombol sistem terkunci"),
            0);
    }
}
