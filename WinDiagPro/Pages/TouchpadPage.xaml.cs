using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinDiagPro.Models;
using WinDiagPro.Services;
using Windows.Foundation;
using Windows.UI;

namespace WinDiagPro.Pages;

public sealed partial class TouchpadPage : Page
{
    private const int GridCols = 12;
    private const int GridRows = 8;
    private const int TotalZones = GridCols * GridRows;

    private readonly TouchpadService _touchpadService = new();
    private readonly KeyboardHookService _gestureGuardHook = new();
    private readonly Border[,] _cells = new Border[GridRows, GridCols];
    private readonly bool[,] _cellTouched = new bool[GridRows, GridCols];
    private readonly List<UIElement> _fingerVisuals = new();

    private bool _gestureSingleTouch;
    private bool _gestureMultiTouch;
    private bool _gestureTwoFingerScroll;
    private bool _gestureThreeFinger;
    private bool _gestureLeftClick;
    private bool _gestureRightClick;
    private int _touchedCount;
    private bool _usePrecisionHid = true;
    private bool _hasPrecisionHardware;
    private bool _isPointerInsidePad;
    private DateTime _lastHidFrameUtc = DateTime.MinValue;

    // Track 2-finger gesture start to detect 2-finger scroll directly from HID contacts too
    private bool _trackingTwoFingers;
    private double _twoFingerStartMidX;
    private double _twoFingerStartMidY;
    private double _twoFingerStartDist;
    private int _scrollEventCount;

    private static readonly SolidColorBrush CellIdleBg = new(Color.FromArgb(14, 255, 255, 255));
    private static readonly SolidColorBrush CellIdleBorder = new(Color.FromArgb(22, 255, 255, 255));
    private static readonly SolidColorBrush CellGreenBg = new(Color.FromArgb(165, 34, 197, 94));
    private static readonly SolidColorBrush CellGreenBorder = new(Color.FromArgb(220, 74, 222, 128));
    private static readonly SolidColorBrush ClickTestedBg = new(Color.FromArgb(180, 22, 163, 74));
    private static readonly SolidColorBrush ClickTestedBorder = new(Color.FromArgb(255, 74, 222, 128));
    private static readonly SolidColorBrush ClickIdleBg = new(Color.FromArgb(255, 30, 41, 59));
    private static readonly SolidColorBrush ClickIdleBorder = new(Color.FromArgb(56, 255, 255, 255));

    public TouchpadPage()
    {
        InitializeComponent();
        BuildZoneGrid();
        RenderGestureChecklist();

        _touchpadService.FrameReceived += OnRawTouchpadFrame;
        _touchpadService.WheelScrollDetected += OnWheelScrollDetected;
        _touchpadService.MouseClickCaptured += OnMouseClickCaptured;
        _touchpadService.GlobalGestureCaptured += OnTouchpadGestureBlocked;
        _touchpadService.WindowDeactivated += OnWindowDeactivated;

        _gestureGuardHook.TouchpadGestureBlocked += OnTouchpadGestureBlocked;
        _gestureGuardHook.EscapePressed += OnEscapePressed;

        // Also catch handled wheel events inside WinUI ScrollViewer so 2-finger scroll is ALWAYS detected
        AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnPagePointerWheelChanged), handledEventsToo: true);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var info = await _touchpadService.DetectTouchpadAsync();
        _hasPrecisionHardware = info.HasPrecisionTouchpad;

        if (info.HasPrecisionTouchpad)
        {
            TouchpadDeviceLabel.Text = $"{info.DeviceName} (Precision Touchpad 1:1)";
            HidStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
            SelectMode(useHid: true);
        }
        else
        {
            TouchpadDeviceLabel.Text = "Standard Touchpad / Pointer Mode";
            HidStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248));
            SelectMode(useHid: false);
        }

        _touchpadService.SuppressPageWheelScroll = true;
        _touchpadService.StartListening(MainWindow.CurrentHwnd);
        _touchpadService.SetOsGlobalGestureInterception(GestureGuardToggle.IsOn);

        if (_touchpadService.IsOsGestureControllerActive)
        {
            GestureStatusText.Text = "OS Gesture Intercept Aktif (Win11 3/4/5 Jari)";
        }

        _gestureGuardHook.SuppressSystemKeys = GestureGuardToggle.IsOn;
        _gestureGuardHook.Start(MainWindow.CurrentHwnd, InputHookMode.TouchpadGestureGuard);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        SetCursorLock(false);
        CursorHelper.SetElementCursor(TouchSurfaceContainer, null);
        CursorHelper.SetElementCursor(this, null);
        CursorHelper.SetElementCursor(App.MainWindowInstance?.RootElement, null);
        _touchpadService.StopListening();
        _gestureGuardHook.Stop();
    }

    private void BuildZoneGrid()
    {
        ZoneOverlayGrid.Children.Clear();
        ZoneOverlayGrid.ColumnDefinitions.Clear();
        ZoneOverlayGrid.RowDefinitions.Clear();

        for (int c = 0; c < GridCols; c++)
            ZoneOverlayGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < GridRows; r++)
            ZoneOverlayGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        for (int r = 0; r < GridRows; r++)
        {
            for (int c = 0; c < GridCols; c++)
            {
                var cell = new Border
                {
                    Margin = new Thickness(1.5),
                    CornerRadius = new CornerRadius(5),
                    Background = CellIdleBg,
                    BorderBrush = CellIdleBorder,
                    BorderThickness = new Thickness(1)
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                ZoneOverlayGrid.Children.Add(cell);
                _cells[r, c] = cell;
            }
        }
    }

    private void OnEscapePressed()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_touchpadService.LockCursorDuringTest || _touchpadService.HideCursorActive)
            {
                SetCursorLock(false);
                ShowLiveActivity("Kursor kembali muncul & dilepas (ESC)");
            }
        });
    }

    private void OnWindowDeactivated()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            SetCursorLock(false);
        });
    }

    private void OnTouchpadGestureBlocked(string gestureName)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _gestureThreeFinger = true;
            GestureStatusText.Text = $"✓ {gestureName}";
            ShowLiveActivity(gestureName);
            UpdateCoverageStats();
        });
    }

    private void OnWheelScrollDetected(int dx, int dy)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _gestureTwoFingerScroll = true;
            _scrollEventCount++;
            string dir = Math.Abs(dy) >= Math.Abs(dx)
                ? (dy > 0 ? "↑ Scroll 2 Jari Atas" : "↓ Scroll 2 Jari Bawah")
                : (dx > 0 ? "→ Scroll 2 Jari Kanan" : "← Scroll 2 Jari Kiri");
            ShowLiveActivity($"{dir} ✓ ({_scrollEventCount})");
            UpdateCoverageStats();
        });
    }

    private void OnPagePointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0) return;

        _gestureTwoFingerScroll = true;
        _scrollEventCount++;
        string dir = props.IsHorizontalMouseWheel
            ? (delta > 0 ? "→ Scroll Horizontal Kanan" : "← Scroll Horizontal Kiri")
            : (delta > 0 ? "↑ Scroll 2 Jari Atas" : "↓ Scroll 2 Jari Bawah");
        ShowLiveActivity($"{dir} ✓ ({_scrollEventCount})");
        UpdateCoverageStats();
    }

    private void OnMouseClickCaptured(bool isRightClick)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (isRightClick) MarkRightClick();
            else MarkLeftClick();
        });
    }

    private void OnRawTouchpadFrame(TouchpadFrame frame)
    {
        _lastHidFrameUtc = DateTime.UtcNow;
        if (!_usePrecisionHid) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            ClearFingerDots();

            if (frame.Contacts.Count == 0)
            {
                _trackingTwoFingers = false;
                if (!_touchpadService.LockCursorDuringTest)
                {
                    _touchpadService.SetCursorHidden(false);
                }
                LiveCoordText.Text = "Touchpad Fisik 1:1 • 0 Jari";
                return;
            }

            // Hide distracting Windows arrow cursor automatically while fingers touch the pad (or while Cursor Lock is active)
            if (_isPointerInsidePad || _touchpadService.LockCursorDuringTest)
            {
                _touchpadService.SetCursorHidden(true);
            }

            _gestureSingleTouch = true;
            if (frame.Contacts.Count >= 2) _gestureMultiTouch = true;
            if (frame.Contacts.Count >= 3)
            {
                _gestureThreeFinger = true;
                ShowLiveActivity($"{frame.Contacts.Count} Jari Terdeteksi (Terproteksi) ✓");
            }

            // Direct HID 2-finger parallel drag detection -> detects 2-finger scroll even if Windows DirectManipulation consumes wheel messages!
            if (frame.Contacts.Count == 2)
            {
                var c0 = frame.Contacts[0];
                var c1 = frame.Contacts[1];
                double midX = (c0.NormalizedX + c1.NormalizedX) * 0.5;
                double midY = (c0.NormalizedY + c1.NormalizedY) * 0.5;
                double ddx = c1.NormalizedX - c0.NormalizedX;
                double ddy = c1.NormalizedY - c0.NormalizedY;
                double dist = Math.Sqrt(ddx * ddx + ddy * ddy);

                if (!_trackingTwoFingers)
                {
                    _trackingTwoFingers = true;
                    _twoFingerStartMidX = midX;
                    _twoFingerStartMidY = midY;
                    _twoFingerStartDist = dist;
                }
                else
                {
                    double moveX = midX - _twoFingerStartMidX;
                    double moveY = midY - _twoFingerStartMidY;
                    double distDelta = Math.Abs(dist - _twoFingerStartDist);

                    if (Math.Sqrt(moveX * moveX + moveY * moveY) > 0.035 && distDelta < 0.06)
                    {
                        _gestureTwoFingerScroll = true;
                        _scrollEventCount++;
                        string dir = Math.Abs(moveY) >= Math.Abs(moveX)
                            ? (moveY > 0 ? "↓ Scroll 2 Jari Bawah" : "↑ Scroll 2 Jari Atas")
                            : (moveX > 0 ? "→ Scroll 2 Jari Kanan" : "← Scroll 2 Jari Kiri");
                        ShowLiveActivity($"{dir} (HID 2-Jari) ✓");
                        _twoFingerStartMidX = midX;
                        _twoFingerStartMidY = midY;
                    }
                    else if (distDelta > 0.07)
                    {
                        ShowLiveActivity(dist > _twoFingerStartDist ? "Zoom In (Pinch Out) 2 Jari ✓" : "Zoom Out (Pinch In) 2 Jari ✓");
                        _twoFingerStartDist = dist;
                    }
                }
            }
            else
            {
                _trackingTwoFingers = false;
            }

            double w = TouchSurfaceContainer.ActualWidth;
            double h = TouchSurfaceContainer.ActualHeight;
            if (w <= 10 || h <= 10) return;

            var first = frame.Contacts[0];
            LiveCoordText.Text = $"Fisik 1:1  X:{first.NormalizedX:0.00} Y:{first.NormalizedY:0.00} • {frame.Contacts.Count} Jari";

            for (int i = 0; i < frame.Contacts.Count; i++)
            {
                var c = frame.Contacts[i];
                MarkNormalizedPoint(c.NormalizedX, c.NormalizedY, addToTrail: i == 0);
                DrawFingerDot(c.NormalizedX * w, c.NormalizedY * h, i + 1);
            }

            if (frame.PhysicalButtonDown)
            {
                if (first.NormalizedX >= 0.55 && first.NormalizedY >= 0.65)
                    MarkRightClick();
                else
                    MarkLeftClick();
            }

            UpdateCoverageStats();
        });
    }

    private void TouchSurface_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isPointerInsidePad = true;
        var pt = e.GetCurrentPoint(TouchSurfaceContainer);
        if (pt.Properties.IsRightButtonPressed)
        {
            MarkRightClick();
            return;
        }
        if (pt.Properties.IsLeftButtonPressed)
        {
            MarkLeftClick();
            // In 1:1 HID mode, clicking inside the pad automatically locks & hides the distracting cursor! (Press ESC to unlock)
            if (_usePrecisionHid && _hasPrecisionHardware && !_touchpadService.LockCursorDuringTest)
            {
                SetCursorLock(true);
                return;
            }
        }

        // Only draw cursor dot when in Cursor Mode (never fight with HID Precision 1:1!)
        if (!_usePrecisionHid)
        {
            HandlePointerOnSurface(pt.Position);
        }
    }

    private void TouchSurface_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        _isPointerInsidePad = true;
        // STRICT SEPARATION: When HID Precision 1:1 mode is selected (and hardware is present or recently sent HID),
        // NEVER let Windows mouse cursor overwrite finger dot #1!
        if (_usePrecisionHid && (_hasPrecisionHardware || (DateTime.UtcNow - _lastHidFrameUtc).TotalSeconds < 3))
        {
            return;
        }

        var pt = e.GetCurrentPoint(TouchSurfaceContainer);
        HandlePointerOnSurface(pt.Position);
    }

    private void TouchSurface_PointerReleased(object sender, PointerRoutedEventArgs e) { }

    private void TouchSurface_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerInsidePad = false;
        if (!_touchpadService.LockCursorDuringTest)
        {
            _touchpadService.SetCursorHidden(false);
        }
        if (!_usePrecisionHid)
        {
            ClearFingerDots();
        }
    }

    private void HandlePointerOnSurface(Point pos)
    {
        double w = TouchSurfaceContainer.ActualWidth;
        double h = TouchSurfaceContainer.ActualHeight;
        if (w <= 10 || h <= 10) return;

        double nx = Math.Clamp(pos.X / w, 0.0, 1.0);
        double ny = Math.Clamp(pos.Y / h, 0.0, 1.0);

        _gestureSingleTouch = true;
        LiveCoordText.Text = $"Kursor  X:{nx:0.00} Y:{ny:0.00}";

        MarkNormalizedPoint(nx, ny, addToTrail: true);
        ClearFingerDots();
        DrawFingerDot(pos.X, pos.Y, 1);
        UpdateCoverageStats();
    }

    private void MarkNormalizedPoint(double nx, double ny, bool addToTrail)
    {
        int col = Math.Clamp((int)(nx * GridCols), 0, GridCols - 1);
        int row = Math.Clamp((int)(ny * GridRows), 0, GridRows - 1);

        if (!_cellTouched[row, col])
        {
            _cellTouched[row, col] = true;
            _touchedCount++;
            _cells[row, col].Background = CellGreenBg;
            _cells[row, col].BorderBrush = CellGreenBorder;
        }

        if (SurfaceHintOverlay.Opacity > 0.14 && _touchedCount > 5)
        {
            SurfaceHintOverlay.Opacity = 0.10;
        }

        if (addToTrail)
        {
            double w = TouchSurfaceContainer.ActualWidth;
            double h = TouchSurfaceContainer.ActualHeight;
            if (w > 10 && h > 10)
            {
                GreenTrailPolyline.Points.Add(new Point(nx * w, ny * h));
                if (GreenTrailPolyline.Points.Count > 140)
                {
                    GreenTrailPolyline.Points.RemoveAt(0);
                }
            }
        }
    }

    private void DrawFingerDot(double x, double y, int fingerIndex)
    {
        const double size = 30;
        var badge = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2.0),
            Background = new SolidColorBrush(Color.FromArgb(230, 34, 197, 94)),
            BorderBrush = new SolidColorBrush(Colors.White),
            BorderThickness = new Thickness(2),
            Child = new TextBlock
            {
                Text = fingerIndex.ToString(),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Canvas.SetLeft(badge, x - size / 2.0);
        Canvas.SetTop(badge, y - size / 2.0);
        TouchOverlayCanvas.Children.Add(badge);
        _fingerVisuals.Add(badge);
    }

    private void ClearFingerDots()
    {
        foreach (var v in _fingerVisuals)
        {
            TouchOverlayCanvas.Children.Remove(v);
        }
        _fingerVisuals.Clear();
    }

    private void ShowLiveActivity(string text)
    {
        LiveActivityText.Text = text;
        LiveActivityPill.Visibility = Visibility.Visible;
    }

    private void LeftClickZone_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(LeftClickZone);
        if (pt.Properties.IsRightButtonPressed) MarkRightClick();
        else MarkLeftClick();
    }

    private void RightClickZone_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(RightClickZone);
        if (pt.Properties.IsLeftButtonPressed) MarkLeftClick();
        else MarkRightClick();
    }

    private void MarkLeftClick()
    {
        _gestureLeftClick = true;
        LeftClickZone.Background = ClickTestedBg;
        LeftClickZone.BorderBrush = ClickTestedBorder;
        LeftClickIcon.Foreground = new SolidColorBrush(Colors.White);
        LeftClickLabel.Text = "KLIK KIRI (L) ✓ NORMAL";
        UpdateCoverageStats();
    }

    private void MarkRightClick()
    {
        _gestureRightClick = true;
        RightClickZone.Background = ClickTestedBg;
        RightClickZone.BorderBrush = ClickTestedBorder;
        RightClickIcon.Foreground = new SolidColorBrush(Colors.White);
        RightClickLabel.Text = "KLIK KANAN (R) ✓ NORMAL";
        UpdateCoverageStats();
    }

    private void UpdateCoverageStats()
    {
        double pct = (_touchedCount * 100.0) / TotalZones;
        CoveragePercentText.Text = $"{pct:0.#}%";
        CoverageProgressBar.Value = pct;
        ZoneCountText.Text = $"{_touchedCount} / {TotalZones} zona sentuh berwarna hijau";
        RenderGestureChecklist();

        if (_touchedCount > 0 || _gestureLeftClick || _gestureRightClick || _gestureTwoFingerScroll)
        {
            var st = (pct >= 75 && _gestureLeftClick && _gestureRightClick && _gestureTwoFingerScroll)
                ? TestStatus.Passed
                : TestStatus.Testing;
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Touchpad,
                st,
                $"{pct:0}% Area Hijau",
                $"Zona: {_touchedCount}/{TotalZones} • Scroll 2J: {(_gestureTwoFingerScroll ? "OK" : "-")} • Klik L/R: {(_gestureLeftClick ? "L" : "-")}/{(_gestureRightClick ? "R" : "-")}",
                pct);
        }
    }

    private void RenderGestureChecklist()
    {
        GestureChecklistPanel.Children.Clear();
        double pct = (_touchedCount * 100.0) / TotalZones;

        (string Name, bool Done)[] checks =
        [
            ("Sentuhan 1 Jari & Pelacakan", _gestureSingleTouch),
            ("Multi-Touch (2+ Jari Bersamaan)", _gestureMultiTouch),
            ("Scroll 2 Jari (Atas/Bawah/Samping)", _gestureTwoFingerScroll),
            ("Gestur 3+ Jari (Tanpa Minimize)", _gestureThreeFinger),
            ("Klik Kiri (Left Click)", _gestureLeftClick),
            ("Klik Kanan (Right Click)", _gestureRightClick),
            ("Cakupan Permukaan ≥ 80%", pct >= 80.0)
        ];

        foreach (var (name, done) in checks)
        {
            Color c = done ? Color.FromArgb(255, 74, 222, 128) : Color.FromArgb(255, 148, 163, 184);
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new FontIcon
            {
                Glyph = done ? "\uE73E" : "\uEA3A",
                FontSize = 13.5,
                Foreground = new SolidColorBrush(c),
                VerticalAlignment = VerticalAlignment.Center
            });

            var lbl = new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(lbl, 1);
            row.Children.Add(lbl);

            var status = new TextBlock
            {
                Text = done ? "Normal ✓" : "Menunggu",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(c),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(status, 2);
            row.Children.Add(status);

            GestureChecklistPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(done ? Color.FromArgb(32, 34, 197, 94) : Color.FromArgb(18, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(done ? Color.FromArgb(95, 74, 222, 128) : Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6),
                Child = row
            });
        }
    }

    private void SelectMode(bool useHid)
    {
        _usePrecisionHid = useHid;
        ModeHidBtn.IsChecked = useHid;
        ModeCursorBtn.IsChecked = !useHid;
        ClearFingerDots();
        GreenTrailPolyline.Points.Clear();

        if (useHid)
        {
            HintTitleText.Text = "Sentuh & usap touchpad fisik Anda dari sudut ke sudut";
            HintSubText.Text = "Kursor disembunyikan di area pad — klik area pad atau 'Kunci Kursor' untuk mengunci penuh (tekan ESC untuk lepas).";
            LockCursorBtn.IsEnabled = true;
            // Native WinUI 3 transparent ProtectedCursor hides the white arrow reliably over the touchpad pad!
            CursorHelper.SetElementCursor(TouchSurfaceContainer, CursorHelper.GetTransparentCursor());
        }
        else
        {
            SetCursorLock(false);
            LockCursorBtn.IsEnabled = false;
            CursorHelper.SetElementCursor(TouchSurfaceContainer, null);
            HintTitleText.Text = "Gerakkan kursor langsung di atas kotak touchpad ini";
            HintSubText.Text = "Mode Kursor memetakan posisi kursor pada layar secara langsung 1:1 dengan titik angka 1.";
        }
    }

    private void ModeHidBtn_Click(object sender, RoutedEventArgs e) => SelectMode(true);
    private void ModeCursorBtn_Click(object sender, RoutedEventArgs e) => SelectMode(false);

    private void LockCursorBtn_Click(object sender, RoutedEventArgs e)
    {
        SetCursorLock(LockCursorBtn.IsChecked == true);
    }

    private void SetCursorLock(bool locked)
    {
        _touchpadService.LockCursorDuringTest = locked;
        _touchpadService.SetCursorHidden(locked);

        // Apply native WinUI 3 transparent ProtectedCursor across the entire window while locked so NO white arrow can appear!
        var cursor = locked ? CursorHelper.GetTransparentCursor() : null;
        CursorHelper.SetElementCursor(this, cursor);
        CursorHelper.SetElementCursor(App.MainWindowInstance?.RootElement, cursor);
        CursorHelper.SetElementCursor(TouchSurfaceContainer, (_usePrecisionHid || locked) ? CursorHelper.GetTransparentCursor() : null);

        LockCursorBtn.IsChecked = locked;
        if (locked)
        {
            LockCursorText.Text = "Kursor Terkunci (Tekan ESC)";
            LockCursorIcon.Glyph = "\uE72E";
            LockCursorBtn.Background = new SolidColorBrush(Color.FromArgb(75, 34, 197, 94));
            LockCursorBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(200, 74, 222, 128));
            ShowLiveActivity("Kursor disembunyikan & dikunci — usap touchpad bebas, tekan ESC untuk lepas");
        }
        else
        {
            LockCursorText.Text = "Kunci Kursor (ESC lepas)";
            LockCursorIcon.Glyph = "\uE785";
            LockCursorBtn.Background = new SolidColorBrush(Color.FromArgb(36, 14, 165, 233));
            LockCursorBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(102, 14, 165, 233));
        }
    }

    private void GestureGuardToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (GestureStatusText is null) return;
        _gestureGuardHook.SuppressSystemKeys = GestureGuardToggle.IsOn;
        _touchpadService.SetOsGlobalGestureInterception(GestureGuardToggle.IsOn);
        GestureStatusText.Text = GestureGuardToggle.IsOn
            ? (_touchpadService.IsOsGestureControllerActive ? "OS Gesture Intercept Aktif (Win11 3/4/5 Jari)" : "Proteksi Gestur 3/4 Jari Aktif")
            : "Proteksi gestur dimatikan";
    }

    private void TouchSurfaceContainer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        GreenTrailPolyline.Points.Clear();
    }

    private void ResetTouchpad_Click(object sender, RoutedEventArgs e)
    {
        _touchedCount = 0;
        _scrollEventCount = 0;
        _trackingTwoFingers = false;
        _gestureSingleTouch = false;
        _gestureMultiTouch = false;
        _gestureTwoFingerScroll = false;
        _gestureThreeFinger = false;
        _gestureLeftClick = false;
        _gestureRightClick = false;

        for (int r = 0; r < GridRows; r++)
        {
            for (int c = 0; c < GridCols; c++)
            {
                _cellTouched[r, c] = false;
                _cells[r, c].Background = CellIdleBg;
                _cells[r, c].BorderBrush = CellIdleBorder;
            }
        }

        GreenTrailPolyline.Points.Clear();
        ClearFingerDots();
        LiveActivityPill.Visibility = Visibility.Collapsed;
        SurfaceHintOverlay.Opacity = 0.5;
        LiveCoordText.Text = "X: 0.00  Y: 0.00  •  0 Jari";

        LeftClickZone.Background = ClickIdleBg;
        LeftClickZone.BorderBrush = ClickIdleBorder;
        LeftClickIcon.Foreground = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        LeftClickLabel.Text = "KLIK KIRI (L)";

        RightClickZone.Background = ClickIdleBg;
        RightClickZone.BorderBrush = ClickIdleBorder;
        RightClickIcon.Foreground = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        RightClickLabel.Text = "KLIK KANAN (R)";

        CoveragePercentText.Text = "0%";
        CoverageProgressBar.Value = 0;
        ZoneCountText.Text = $"0 / {TotalZones} zona sentuh berwarna hijau";
        RenderGestureChecklist();
        DiagnosticStateService.Instance.UpdateStatus(ModuleKey.Touchpad, TestStatus.Untested, "0% Area", "Area sentuhan hijau, multi-jari, klik kiri/kanan", 0);
    }
}
