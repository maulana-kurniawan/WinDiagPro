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

public sealed partial class KeyboardPage : Page
{
    private const double UnitPx = 56.0;
    private const double KeyGap = 5.0;

    private readonly KeyboardHookService _hookService = new();
    private KeyboardLayoutMode _currentMode = KeyboardLayoutMode.LaptopFullNumpad;
    private List<KeyDefinition> _currentKeys = new();

    private readonly Dictionary<string, Border> _keyBorders = new();
    private readonly Dictionary<string, TextBlock> _keyLabels = new();
    private readonly HashSet<string> _testedKeyIds = new();
    private readonly HashSet<string> _heldKeyIds = new();
    private int _totalPressCount;
    private int _maxSimultaneous;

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
        BuildKeyboardVisual(_currentMode);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _hookService.SuppressSystemKeys = LockSystemKeysToggle.IsOn;
        _hookService.Start(MainWindow.CurrentHwnd, InputHookMode.KeyboardTest);
        OsTouchpadGestureGuard.SetEnabled(LockSystemKeysToggle.IsOn);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _hookService.Stop();
        OsTouchpadGestureGuard.SetEnabled(false);
        _heldKeyIds.Clear();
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
            double pxH = Math.Max(20, k.Height * UnitPx - KeyGap);

            var mainLabel = new TextBlock
            {
                Text = k.Label,
                FontSize = k.Label.Length > 4 ? 11 : (k.Label.Length > 2 ? 12.5 : 14),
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
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1.5, 1.5, 1.5, 3.0),
                Background = IdleBg,
                BorderBrush = IdleBorder,
                Child = content
            };

            Canvas.SetLeft(border, k.X * UnitPx + KeyGap / 2.0);
            Canvas.SetTop(border, k.Y * UnitPx + KeyGap / 2.0);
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
        // First try exact match respecting Extended flag (e.g. Numpad Enter vs Main Enter)
        var exact = _currentKeys.FirstOrDefault(k =>
            k.VirtualKey == ev.VirtualKey &&
            k.IsExtended.HasValue &&
            k.IsExtended.Value == ev.IsExtended);

        if (exact is not null) return exact;

        // Handle generic Shift/Ctrl/Alt fallback if OS reports 0x10/0x11/0x12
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
        TestedCountText.Text = $"{testedInLayout} / {totalInLayout} tombol pada layout ini teruji";

        if (_heldKeyIds.Count > 0)
        {
            var heldLabels = _currentKeys.Where(k => _heldKeyIds.Contains(k.Id)).Select(k => k.Label);
            ActiveKeysText.Text = string.Join(" + ", heldLabels);
        }
        else
        {
            ActiveKeysText.Text = "Tidak ada";
        }
        MaxRolloverText.Text = $"Maks simultan: {_maxSimultaneous} tombol";

        if (testedInLayout > 0)
        {
            var status = pct >= 90 ? TestStatus.Passed : TestStatus.Testing;
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Keyboard,
                status,
                $"{pct:0}% Teruji",
                $"{testedInLayout}/{totalInLayout} tombol berfungsi (warna hijau)",
                pct);
        }
    }

    private void SelectLayoutToggle(KeyboardLayoutMode mode)
    {
        LayoutLaptopFullBtn.IsChecked = mode == KeyboardLayoutMode.LaptopFullNumpad;
        LayoutPcFullBtn.IsChecked = mode == KeyboardLayoutMode.PcFullNumpad;
        LayoutLaptopCompactBtn.IsChecked = mode == KeyboardLayoutMode.LaptopCompact;
        BuildKeyboardVisual(mode);
    }

    private void LayoutLaptopFull_Click(object sender, RoutedEventArgs e) => SelectLayoutToggle(KeyboardLayoutMode.LaptopFullNumpad);
    private void LayoutPcFull_Click(object sender, RoutedEventArgs e) => SelectLayoutToggle(KeyboardLayoutMode.PcFullNumpad);
    private void LayoutLaptopCompact_Click(object sender, RoutedEventArgs e) => SelectLayoutToggle(KeyboardLayoutMode.LaptopCompact);

    private void LockSystemKeysToggle_Toggled(object sender, RoutedEventArgs e)
    {
        _hookService.SuppressSystemKeys = LockSystemKeysToggle.IsOn;
        OsTouchpadGestureGuard.SetEnabled(LockSystemKeysToggle.IsOn);
    }

    private void ResetKeyboard_Click(object sender, RoutedEventArgs e)
    {
        _testedKeyIds.Clear();
        _heldKeyIds.Clear();
        _totalPressCount = 0;
        _maxSimultaneous = 0;
        LastKeyNameText.Text = "Menunggu input...";
        LastKeyCodesText.Text = "VK: - • Scan: -";
        TotalPressesText.Text = "0";
        foreach (var id in _keyBorders.Keys)
        {
            ApplyKeyStyle(id);
        }
        UpdateStatsHud();
        DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Keyboard, TestStatus.Untested, "0% Teruji", "Tombol berubah hijau saat ditekan + 3 layout", 0);
    }
}
