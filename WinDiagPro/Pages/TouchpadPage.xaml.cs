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

public sealed partial class TouchpadPage : Page, ILocalizablePage
{
    private const int GridCols = 12;
    private const int GridRows = 8;
    private const int TotalZones = GridCols * GridRows;

    private readonly TouchpadService _touchpadService = new();
    private readonly KeyboardHookService _gestureGuardHook = new();
    private readonly Border[,] _cells = new Border[GridRows, GridCols];
    private readonly bool[,] _cellTouched = new bool[GridRows, GridCols];
    private readonly List<UIElement> _fingerVisuals = new();
    private bool _deviceDetected;
    private string _detectedDeviceName = "";
    private bool _hasPrecisionTouchpad;
    private int _lastLayoutTier = -1;

    private bool _gestureSingleTouch;
    private bool _gestureMultiTouch;
    private bool _gestureTwoFingerScroll;
    private bool _gestureThreeFinger;
    private bool _gestureLeftClick;
    private bool _gestureRightClick;
    private int _touchedCount;

    // Cursor capture lifecycle:
    // - Automatically locks & hides cursor on first physical touchpad touch (after brief 350ms settle from opening page).
    // - Pressing ESC immediately unlocks & restores cursor so user can click Reset/Sidebar freely without re-locking!
    // - Clicking inside the touchpad surface (or Reset Tes) re-arms/engages cursor lock immediately.
    private bool _cursorReleasedByEsc;
    private DateTime _autoLockReadyUtc = DateTime.MinValue;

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
        ApplyLocalization();

        _touchpadService.FrameReceived += OnRawTouchpadFrame;
        _touchpadService.WheelScrollDetected += OnWheelScrollDetected;
        _touchpadService.MouseClickCaptured += OnMouseClickCaptured;
        _touchpadService.GlobalGestureCaptured += OnTouchpadGestureBlocked;
        _touchpadService.WindowDeactivated += OnWindowDeactivated;

        _gestureGuardHook.TouchpadGestureBlocked += OnTouchpadGestureBlocked;
        _gestureGuardHook.EscapePressed += OnEscapePressed;

        AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnPagePointerWheelChanged), handledEventsToo: true);
        ResponsiveLayoutHelper.AttachResponsiveHandler(this, RootStack, ApplyResponsiveLayout);
    }

    private void ApplyResponsiveLayout(double w)
    {
        int tier = w < 560 ? 0 : (w < 640 ? 1 : (w < 780 ? 2 : (w < 880 ? 3 : 4)));
        if (_lastLayoutTier == tier) return;
        _lastLayoutTier = tier;

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            HeaderGrid, HeaderTitleArea, ResetTouchpadBtn,
            isStacked: w < 640,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 14, rowSpacing: 10);

        bool stackBanner = w < 780;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            CaptureBannerGrid, CaptureLeftRow, GestureGuardBadgeBorder,
            isStacked: stackBanner,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 12, rowSpacing: 8);
        GestureGuardBadgeBorder.HorizontalAlignment = stackBanner ? HorizontalAlignment.Left : HorizontalAlignment.Right;

        bool stackPadHeader = w < 560;
        LiveCoordText.HorizontalAlignment = stackPadHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            PadHeaderGrid, PadDeviceRow, LiveCoordText,
            isStacked: stackPadHeader,
            wideFirstCol: new GridLength(1, GridUnitType.Star),
            wideSecondCol: GridLength.Auto,
            colSpacing: 12, rowSpacing: 4);

        ResponsiveLayoutHelper.ApplyTwoPartSplit(
            TouchpadMainGrid, TouchpadSurfaceCard, TouchpadSidePanel,
            isStacked: w < 880,
            wideFirstCol: new GridLength(1.6, GridUnitType.Star),
            wideSecondCol: new GridLength(1, GridUnitType.Star),
            colSpacing: 18, rowSpacing: 14);
    }

    public void ApplyLocalization()
    {
        PageTitleText.Text = Loc.T("1:1 Touchpad Diagnostics (Green Overlay)", "Diagnostik Touchpad 1:1 (Green Overlay)");
        PageSubtitleText.Text = Loc.T(
            "Swipe across your entire physical touchpad — working areas light up GREEN. Cursor hides automatically during testing (press ESC to show cursor).",
            "Usap seluruh permukaan touchpad fisik Anda — area normal menyala HIJAU. Kursor otomatis disembunyikan saat tes (tekan ESC untuk memunculkan kursor).");
        ResetTestBtnText.Text = Loc.T("Reset Test", "Reset Tes");

        WatermarkTitleText.Text = Loc.T(
            "Swipe across the entire physical touchpad from corner to corner",
            "Usap seluruh permukaan touchpad fisik dari sudut ke sudut");
        WatermarkSubText.Text = Loc.T(
            "Cursor hides automatically during 1:1 testing — press ESC anytime to restore cursor",
            "Kursor otomatis hilang selama pengujian 1:1 — tekan ESC kapan saja untuk memunculkan kursor");

        CoverageHeadingText.Text = Loc.T("Normal Area Coverage", "Cakupan Area Normal");
        ChecklistHeadingText.Text = Loc.T("Automatic Gesture & Button Detection", "Deteksi Gestur & Tombol Otomatis");
        HowToHeadingText.Text = Loc.T("How to Run 1:1 Test", "Cara Pengujian 1:1");
        HowToLine1Text.Text = Loc.T(
            "• Touch the pad directly to hide the cursor and track 1–5 fingers with true 1:1 precision.",
            "• Sentuh touchpad langsung untuk menyembunyikan kursor dan melacak 1–5 jari secara akurat 1:1.");
        HowToLine2Text.Text = Loc.T(
            "• Try 2-finger scroll, 3–4 finger swipes/taps, and left/right clicks. Press ESC anytime to restore cursor.",
            "• Coba scroll 2 jari, swipe/tap 3–4 jari, serta klik kiri & kanan. Tekan ESC untuk memunculkan kursor kembali.");

        if (!_deviceDetected)
        {
            TouchpadDeviceLabel.Text = Loc.T("Detecting Touchpad...", "Mendeteksi Touchpad...");
        }
        else
        {
            TouchpadDeviceLabel.Text = _hasPrecisionTouchpad
                ? $"{_detectedDeviceName} (Precision Touchpad 1:1)"
                : "HID Touchpad 1:1";
        }

        GestureGuardStatusBadge.Text = _touchpadService.IsOsGestureControllerActive
            ? Loc.T("OS Gesture Guard Active (Win11 3/4/5-Finger)", "OS Gesture Guard Aktif (Win11 3/4/5 Jari)")
            : Loc.T("3/4-Finger Gesture Guard Active", "Proteksi Gestur 3/4 Jari Aktif");

        LeftClickLabel.Text = _gestureLeftClick
            ? Loc.T("LEFT CLICK (L) ✓ OK", "KLIK KIRI (L) ✓ NORMAL")
            : Loc.T("LEFT CLICK (L)", "KLIK KIRI (L)");
        RightClickLabel.Text = _gestureRightClick
            ? Loc.T("RIGHT CLICK (R) ✓ OK", "KLIK KANAN (R) ✓ NORMAL")
            : Loc.T("RIGHT CLICK (R)", "KLIK KANAN (R)");

        ZoneCountText.Text = Loc.T(
            $"{_touchedCount} / {TotalZones} touch zones lit green",
            $"{_touchedCount} / {TotalZones} zona sentuh berwarna hijau");

        if (_touchedCount == 0)
        {
            LiveCoordText.Text = Loc.T("X: 0.00  Y: 0.00  •  0 Fingers", "X: 0.00  Y: 0.00  •  0 Jari");
        }

        UpdateCaptureBanner(_touchpadService.LockCursorDuringTest);
        RenderGestureChecklist();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _cursorReleasedByEsc = false;
        _autoLockReadyUtc = DateTime.UtcNow.AddMilliseconds(350);

        var info = await _touchpadService.DetectTouchpadAsync();
        _deviceDetected = true;
        _hasPrecisionTouchpad = info.HasPrecisionTouchpad;
        _detectedDeviceName = info.DeviceName;
        if (info.HasPrecisionTouchpad)
        {
            HidStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
        }
        else
        {
            HidStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248));
        }

        // Always keep transparent ProtectedCursor over the touchpad pad
        CursorHelper.SetElementCursor(TouchSurfaceContainer, CursorHelper.GetTransparentCursor());

        // Always enable 1:1 HID listener + OS-level 3/4/5-finger gesture protection by default
        _touchpadService.SuppressPageWheelScroll = true;
        _touchpadService.StartListening(MainWindow.CurrentHwnd);
        _touchpadService.SetOsGlobalGestureInterception(true);

        _gestureGuardHook.SuppressSystemKeys = true;
        _gestureGuardHook.Start(MainWindow.CurrentHwnd, InputHookMode.TouchpadGestureGuard);
        ApplyLocalization();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ReleaseCursorLock(markEsc: false);
        CursorHelper.SetElementCursor(TouchSurfaceContainer, null);
        _touchpadService.StopListening();
        _gestureGuardHook.Stop();
    }

    private void EngageCursorLock()
    {
        _cursorReleasedByEsc = false;
        if (_touchpadService.LockCursorDuringTest) return;

        // Apply transparent WinUI 3 ProtectedCursor across entire window + teleport to center + ClipCursor + WH_MOUSE_LL freeze
        var blank = CursorHelper.GetTransparentCursor();
        CursorHelper.SetElementCursor(App.MainWindowInstance?.RootElement, blank);
        CursorHelper.SetElementCursor(this, blank);
        CursorHelper.SetElementCursor(TouchSurfaceContainer, blank);

        _touchpadService.LockAndHideCursorToWindow();
        UpdateCaptureBanner(locked: true);
    }

    private void ReleaseCursorLock(bool markEsc)
    {
        if (markEsc) _cursorReleasedByEsc = true;
        _touchpadService.UnlockAndRestoreCursor();

        CursorHelper.SetElementCursor(App.MainWindowInstance?.RootElement, null);
        CursorHelper.SetElementCursor(this, null);
        CursorHelper.SetElementCursor(TouchSurfaceContainer, markEsc ? null : CursorHelper.GetTransparentCursor());

        UpdateCaptureBanner(locked: false);
    }

    private void UpdateCaptureBanner(bool locked)
    {
        if (locked)
        {
            CaptureStatusBanner.Background = new SolidColorBrush(Color.FromArgb(46, 34, 197, 94));
            CaptureStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(145, 74, 222, 128));
            CaptureStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
            CaptureStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
            CaptureStatusText.Text = Loc.T(
                "1:1 Test Active — Cursor is hidden & fully locked • Press ESC to restore cursor.",
                "Mode Tes 1:1 Aktif — Kursor disembunyikan & dikunci total • Tekan ESC untuk memunculkan kursor kembali.");
        }
        else if (_cursorReleasedByEsc)
        {
            CaptureStatusBanner.Background = new SolidColorBrush(Color.FromArgb(36, 14, 165, 233));
            CaptureStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(110, 56, 189, 248));
            CaptureStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248));
            CaptureStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 125, 211, 252));
            CaptureStatusText.Text = Loc.T(
                "Cursor Visible (ESC pressed) — You can click Reset or other menus. Click inside the touchpad box to hide cursor & test again.",
                "Kursor Aktif (ESC ditekan) — Anda bebas klik Reset atau menu lain. Klik kotak touchpad untuk mulai tes & menyembunyikan kursor lagi.");
        }
        else
        {
            CaptureStatusBanner.Background = new SolidColorBrush(Color.FromArgb(34, 34, 197, 94));
            CaptureStatusBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 74, 222, 128));
            CaptureStatusDot.Background = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
            CaptureStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 74, 222, 128));
            CaptureStatusText.Text = Loc.T(
                "Ready for 1:1 Test — Swipe your physical touchpad directly (cursor hides automatically) • Press ESC to restore cursor.",
                "Siap Tes 1:1 — Langsung usap touchpad fisik Anda (kursor akan otomatis hilang) • Tekan ESC untuk memunculkan kursor.");
        }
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
            ReleaseCursorLock(markEsc: true);
            ShowLiveActivity(Loc.T("Cursor restored (ESC)", "Kursor dimunculkan kembali (ESC)"));
        });
    }

    private void OnWindowDeactivated()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ReleaseCursorLock(markEsc: true);
        });
    }

    private void OnTouchpadGestureBlocked(string gestureName)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _gestureThreeFinger = true;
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
                ? (dy > 0 ? Loc.T("↑ 2-Finger Scroll Up", "↑ Scroll 2 Jari Atas") : Loc.T("↓ 2-Finger Scroll Down", "↓ Scroll 2 Jari Bawah"))
                : (dx > 0 ? Loc.T("→ 2-Finger Scroll Right", "→ Scroll 2 Jari Kanan") : Loc.T("← 2-Finger Scroll Left", "← Scroll 2 Jari Kiri"));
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
            ? (delta > 0 ? Loc.T("→ Horizontal Scroll Right", "→ Scroll Horizontal Kanan") : Loc.T("← Horizontal Scroll Left", "← Scroll Horizontal Kiri"))
            : (delta > 0 ? Loc.T("↑ 2-Finger Scroll Up", "↑ Scroll 2 Jari Atas") : Loc.T("↓ 2-Finger Scroll Down", "↓ Scroll 2 Jari Bawah"));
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
        DispatcherQueue.TryEnqueue(() =>
        {
            ClearFingerDots();

            if (frame.Contacts.Count == 0)
            {
                _trackingTwoFingers = false;
                LiveCoordText.Text = Loc.T("Physical Pad 1:1 • 0 Fingers", "Touchpad Fisik 1:1 • 0 Jari");
                return;
            }

            // Auto-engage full cursor hide & lock on first real touch (unless user pressed ESC to navigate UI)
            if (!_cursorReleasedByEsc && !_touchpadService.LockCursorDuringTest && DateTime.UtcNow >= _autoLockReadyUtc)
            {
                EngageCursorLock();
            }

            _gestureSingleTouch = true;
            if (frame.Contacts.Count >= 2) _gestureMultiTouch = true;
            if (frame.Contacts.Count >= 3)
            {
                _gestureThreeFinger = true;
                ShowLiveActivity(Loc.T(
                    $"{frame.Contacts.Count} Fingers Detected (Protected) ✓",
                    $"{frame.Contacts.Count} Jari Terdeteksi (Terproteksi) ✓"));
            }

            // Direct HID 2-finger parallel drag detection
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
                            ? (moveY > 0 ? Loc.T("↓ 2-Finger Scroll Down", "↓ Scroll 2 Jari Bawah") : Loc.T("↑ 2-Finger Scroll Up", "↑ Scroll 2 Jari Atas"))
                            : (moveX > 0 ? Loc.T("→ 2-Finger Scroll Right", "→ Scroll 2 Jari Kanan") : Loc.T("← 2-Finger Scroll Left", "← Scroll 2 Jari Kiri"));
                        ShowLiveActivity(Loc.T($"{dir} (HID 2-Finger) ✓", $"{dir} (HID 2-Jari) ✓"));
                        _twoFingerStartMidX = midX;
                        _twoFingerStartMidY = midY;
                    }
                    else if (distDelta > 0.07)
                    {
                        ShowLiveActivity(dist > _twoFingerStartDist
                            ? Loc.T("2-Finger Zoom In (Pinch Out) ✓", "Zoom In (Pinch Out) 2 Jari ✓")
                            : Loc.T("2-Finger Zoom Out (Pinch In) ✓", "Zoom Out (Pinch In) 2 Jari ✓"));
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
            LiveCoordText.Text = Loc.T(
                $"1:1 Pad  X:{first.NormalizedX:0.00} Y:{first.NormalizedY:0.00} • {frame.Contacts.Count} Finger(s)",
                $"Fisik 1:1  X:{first.NormalizedX:0.00} Y:{first.NormalizedY:0.00} • {frame.Contacts.Count} Jari");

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
        var pt = e.GetCurrentPoint(TouchSurfaceContainer);
        if (pt.Properties.IsRightButtonPressed)
        {
            MarkRightClick();
        }
        else if (pt.Properties.IsLeftButtonPressed)
        {
            MarkLeftClick();
        }

        // Clicking inside the touchpad pad re-engages full cursor lock & hide cleanly (e.g., after pressing ESC)
        EngageCursorLock();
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
        LeftClickLabel.Text = Loc.T("LEFT CLICK (L) ✓ OK", "KLIK KIRI (L) ✓ NORMAL");
        UpdateCoverageStats();
    }

    private void MarkRightClick()
    {
        _gestureRightClick = true;
        RightClickZone.Background = ClickTestedBg;
        RightClickZone.BorderBrush = ClickTestedBorder;
        RightClickIcon.Foreground = new SolidColorBrush(Colors.White);
        RightClickLabel.Text = Loc.T("RIGHT CLICK (R) ✓ OK", "KLIK KANAN (R) ✓ NORMAL");
        UpdateCoverageStats();
    }

    private void UpdateCoverageStats()
    {
        double pct = (_touchedCount * 100.0) / TotalZones;
        CoveragePercentText.Text = $"{pct:0.#}%";
        CoverageProgressBar.Value = pct;
        ZoneCountText.Text = Loc.T(
            $"{_touchedCount} / {TotalZones} touch zones lit green",
            $"{_touchedCount} / {TotalZones} zona sentuh berwarna hijau");
        RenderGestureChecklist();

        if (_touchedCount > 0 || _gestureLeftClick || _gestureRightClick || _gestureTwoFingerScroll)
        {
            var st = (pct >= 75 && _gestureLeftClick && _gestureRightClick && _gestureTwoFingerScroll)
                ? TestStatus.Passed
                : TestStatus.Testing;
            DiagnosticStateService.Instance.UpdateStatus(
                ModuleKey.Touchpad,
                st,
                Loc.T($"{pct:0}% Green Area", $"{pct:0}% Area Hijau"),
                Loc.T(
                    $"Zones: {_touchedCount}/{TotalZones} • 2F Scroll: {(_gestureTwoFingerScroll ? "OK" : "-")} • Click L/R: {(_gestureLeftClick ? "L" : "-")}/{(_gestureRightClick ? "R" : "-")}",
                    $"Zona: {_touchedCount}/{TotalZones} • Scroll 2J: {(_gestureTwoFingerScroll ? "OK" : "-")} • Klik L/R: {(_gestureLeftClick ? "L" : "-")}/{(_gestureRightClick ? "R" : "-")}"),
                pct);
        }
    }

    private void RenderGestureChecklist()
    {
        GestureChecklistPanel.Children.Clear();
        double pct = (_touchedCount * 100.0) / TotalZones;

        (string Name, bool Done)[] checks =
        [
            (Loc.T("1-Finger Touch & Tracking", "Sentuhan 1 Jari & Pelacakan"), _gestureSingleTouch),
            (Loc.T("Multi-Touch (2+ Fingers)", "Multi-Touch (2+ Jari Bersamaan)"), _gestureMultiTouch),
            (Loc.T("2-Finger Scroll (Up/Down/Side)", "Scroll 2 Jari (Atas/Bawah/Samping)"), _gestureTwoFingerScroll),
            (Loc.T("3+ Finger Gestures (No Minimize)", "Gestur 3+ Jari (Tanpa Minimize)"), _gestureThreeFinger),
            (Loc.T("Left Click", "Klik Kiri (Left Click)"), _gestureLeftClick),
            (Loc.T("Right Click", "Klik Kanan (Right Click)"), _gestureRightClick),
            (Loc.T("Surface Coverage ≥ 80%", "Cakupan Permukaan ≥ 80%"), pct >= 80.0)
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
                Text = done ? Loc.T("OK ✓", "Normal ✓") : Loc.T("Waiting", "Menunggu"),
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
        _cursorReleasedByEsc = false;
        _autoLockReadyUtc = DateTime.UtcNow.AddMilliseconds(350);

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
        LiveCoordText.Text = Loc.T("X: 0.00  Y: 0.00  •  0 Fingers", "X: 0.00  Y: 0.00  •  0 Jari");

        LeftClickZone.Background = ClickIdleBg;
        LeftClickZone.BorderBrush = ClickIdleBorder;
        LeftClickIcon.Foreground = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        LeftClickLabel.Text = Loc.T("LEFT CLICK (L)", "KLIK KIRI (L)");

        RightClickZone.Background = ClickIdleBg;
        RightClickZone.BorderBrush = ClickIdleBorder;
        RightClickIcon.Foreground = new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        RightClickLabel.Text = Loc.T("RIGHT CLICK (R)", "KLIK KANAN (R)");

        CoveragePercentText.Text = "0%";
        CoverageProgressBar.Value = 0;
        ZoneCountText.Text = Loc.T($"0 / {TotalZones} touch zones lit green", $"0 / {TotalZones} zona sentuh berwarna hijau");
        RenderGestureChecklist();
        UpdateCaptureBanner(locked: false);
        DiagnosticStateService.Instance.UpdateStatus(
            ModuleKey.Touchpad,
            TestStatus.Untested,
            "0% Area",
            Loc.T("1:1 touch coverage overlay, scroll & gesture guard", "Area sentuhan hijau 1:1, scroll & proteksi gestur"),
            0);
    }
}
