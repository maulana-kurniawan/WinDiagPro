using System.Runtime.InteropServices;
using Windows.UI.Core;

namespace WinDiagPro.Services;

/// <summary>
/// Direct WinRT COM ABI wrapper around Windows 11's official Windows.UI.Input.TouchpadGesturesController.
/// Routes all 3-finger, 4-finger, and 5-finger touchpad swipes &amp; taps directly to WinDiag Pro while focused,
/// stopping Windows Shell from minimizing, opening Task View, Alt+Tabbing, or switching Virtual Desktops.
/// </summary>
public static class OsTouchpadGestureGuard
{
    private const uint AllGlobalGestures =
        1u |  // ThreeFingerManipulations
        2u |  // FourFingerManipulations
        4u |  // FiveFingerManipulations
        8u |  // ThreeFingerActions
        16u | // FourFingerActions
        32u;  // FiveFingerActions

    [ComImport]
    [Guid("207ef171-1a73-51cd-a694-8840e09dbafa")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITouchpadGesturesControllerStatics
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig]
        int IsSupported([MarshalAs(UnmanagedType.U1)] out bool result);

        [PreserveSig]
        int CreateForProcess(out ITouchpadGesturesController controller);
    }

    [ComImport]
    [Guid("28c13cdd-e068-549f-89c6-1a440c6fc327")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITouchpadGesturesController
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig] int get_Enabled([MarshalAs(UnmanagedType.U1)] out bool value);
        [PreserveSig] int put_Enabled([MarshalAs(UnmanagedType.U1)] bool value);
        [PreserveSig] int get_SupportedGestures(out uint value);
        [PreserveSig] int put_SupportedGestures(uint value);
        [PreserveSig] int add_PointerPressed(ITypedEventHandlerPointer handler, out long token);
        [PreserveSig] int remove_PointerPressed(long token);
        [PreserveSig] int add_PointerMoved(ITypedEventHandlerPointer handler, out long token);
        [PreserveSig] int remove_PointerMoved(long token);
        [PreserveSig] int add_PointerReleased(ITypedEventHandlerPointer handler, out long token);
        [PreserveSig] int remove_PointerReleased(long token);
        [PreserveSig] int add_GlobalActionPerformed(ITypedEventHandlerGlobalAction handler, out long token);
        [PreserveSig] int remove_GlobalActionPerformed(long token);
    }

    [ComImport]
    [Guid("6edad206-e4e3-5f39-9d13-8575e8e2a12b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITouchpadGlobalActionEventArgs
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig] int get_Action(out int action);
        [PreserveSig] int get_PointerDevice(out IntPtr device);
    }

    [ComImport]
    [Guid("3fdb14d0-c3b2-576e-b900-aaa14e0ff77c")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITypedEventHandlerGlobalAction
    {
        [PreserveSig]
        int Invoke(IntPtr sender, IntPtr args);
    }

    [ComImport]
    [Guid("0b05a28c-2064-5b06-94f3-324fb004ece0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITypedEventHandlerPointer
    {
        [PreserveSig]
        int Invoke(IntPtr sender, IntPtr args);
    }

    [DllImport("api-ms-win-core-winrt-l1-1-0.dll", CharSet = CharSet.Unicode)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out ITouchpadGesturesControllerStatics factory);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string sourceString, int length, out IntPtr stringHeader);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
    private static extern int WindowsDeleteString(IntPtr stringHeader);

    private static ITouchpadGesturesController? _controller;
    private static GlobalActionSink? _actionSink;
    private static PointerSink? _pressedSink;
    private static PointerSink? _movedSink;
    private static PointerSink? _releasedSink;
    private static bool _isEnabled;

    private static bool _trackingManip;
    private static double _startX;
    private static double _startY;

    public static bool IsActive => _controller is not null && _isEnabled;

    public static event Action<string>? GestureIntercepted;

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            if (enabled)
            {
                if (_controller is null)
                {
                    const string className = "Windows.UI.Input.TouchpadGesturesController";
                    if (WindowsCreateString(className, className.Length, out IntPtr hStr) != 0)
                        return false;
                    try
                    {
                        var staticsGuid = typeof(ITouchpadGesturesControllerStatics).GUID;
                        if (RoGetActivationFactory(hStr, staticsGuid, out var statics) != 0 || statics is null)
                            return false;

                        if (statics.IsSupported(out bool supported) != 0 || !supported)
                            return false;

                        if (statics.CreateForProcess(out var ctrl) != 0 || ctrl is null)
                            return false;

                        _controller = ctrl;
                        _controller.put_SupportedGestures(AllGlobalGestures);

                        _actionSink = new GlobalActionSink();
                        _pressedSink = new PointerSink(0);
                        _movedSink = new PointerSink(1);
                        _releasedSink = new PointerSink(2);

                        _controller.add_GlobalActionPerformed(_actionSink, out _);
                        _controller.add_PointerPressed(_pressedSink, out _);
                        _controller.add_PointerMoved(_movedSink, out _);
                        _controller.add_PointerReleased(_releasedSink, out _);
                    }
                    finally
                    {
                        WindowsDeleteString(hStr);
                    }
                }

                if (_controller.put_Enabled(true) == 0)
                {
                    _isEnabled = true;
                    return true;
                }
                return false;
            }
            else
            {
                _isEnabled = false;
                _controller?.put_Enabled(false);
                return false;
            }
        }
        catch
        {
            _isEnabled = false;
            return false;
        }
    }

    private sealed class GlobalActionSink : ITypedEventHandlerGlobalAction
    {
        public int Invoke(IntPtr sender, IntPtr args)
        {
            try
            {
                int action = -1;
                if (args != IntPtr.Zero && Marshal.GetObjectForIUnknown(args) is ITouchpadGlobalActionEventArgs ga)
                {
                    ga.get_Action(out action);
                }

                string label = action switch
                {
                    0 => Loc.T("3-Finger Tap Detected (OS Blocked) ✓", "Tap 3 Jari Terdeteksi (OS Dicegah) ✓"),
                    1 => Loc.T("4-Finger Tap Detected (OS Blocked) ✓", "Tap 4 Jari Terdeteksi (OS Dicegah) ✓"),
                    2 => Loc.T("5-Finger Tap Detected ✓", "Tap 5 Jari Terdeteksi ✓"),
                    3 => Loc.T("3-Finger Press Detected ✓", "Tekan 3 Jari Terdeteksi ✓"),
                    4 => Loc.T("4-Finger Press Detected ✓", "Tekan 4 Jari Terdeteksi ✓"),
                    5 => Loc.T("5-Finger Press Detected ✓", "Tekan 5 Jari Terdeteksi ✓"),
                    _ => Loc.T("Multi-Finger Gesture Detected ✓", "Aksi Gestur Multi-Jari Terdeteksi ✓")
                };
                GestureIntercepted?.Invoke(label);
            }
            catch { }
            return 0;
        }
    }

    private sealed class PointerSink : ITypedEventHandlerPointer
    {
        private readonly int _kind; // 0=Pressed, 1=Moved, 2=Released
        public PointerSink(int kind) => _kind = kind;

        public int Invoke(IntPtr sender, IntPtr args)
        {
            try
            {
                if (args == IntPtr.Zero) return 0;
                var pea = WinRT.MarshalInspectable<PointerEventArgs>.FromAbi(args);
                if (pea is null) return 0;

                pea.Handled = true;
                var pos = pea.CurrentPoint.Position;

                if (_kind == 0)
                {
                    _trackingManip = true;
                    _startX = pos.X;
                    _startY = pos.Y;
                }
                else if (_kind == 1 && _trackingManip)
                {
                    double dx = pos.X - _startX;
                    double dy = pos.Y - _startY;
                    if (Math.Sqrt(dx * dx + dy * dy) >= 24.0)
                    {
                        string dir = Math.Abs(dy) >= Math.Abs(dx)
                            ? (dy > 0
                                ? Loc.T("3/4-Finger Swipe Down (Minimize Blocked) ✓", "Swipe 3/4 Jari Bawah (Minimize Dicegah) ✓")
                                : Loc.T("3/4-Finger Swipe Up (Task View Blocked) ✓", "Swipe 3/4 Jari Atas (Task View Dicegah) ✓"))
                            : (dx > 0
                                ? Loc.T("3/4-Finger Swipe Right (App Switch Blocked) ✓", "Swipe 3/4 Jari Kanan (Switch App Dicegah) ✓")
                                : Loc.T("3/4-Finger Swipe Left (App Switch Blocked) ✓", "Swipe 3/4 Jari Kiri (Switch App Dicegah) ✓"));
                        GestureIntercepted?.Invoke(dir);
                        _startX = pos.X;
                        _startY = pos.Y;
                    }
                }
                else if (_kind == 2)
                {
                    _trackingManip = false;
                }
            }
            catch { }
            return 0;
        }
    }
}
