using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using WinDiagPro.Models;

namespace WinDiagPro.Services;

/// <summary>
/// Captures Windows Precision Touchpad multi-finger HID reports via Win32 Raw Input (WM_INPUT),
/// intercepts WM_MOUSEWHEEL / WM_MOUSEHWHEEL reliably even over WinUI ScrollViewer,
/// and supports optional Cursor-Lock (WH_MOUSE_LL) so physical touchpad testing never drifts cursor outside the app.
/// </summary>
public sealed class TouchpadService : IDisposable
{
    private const uint WM_INPUT = 0x00FF;
    private const uint WM_SETCURSOR = 0x0020;
    private const uint WM_ACTIVATE = 0x0006;
    private const uint WM_MOUSEWHEEL = 0x020A;
    private const uint WM_MOUSEHWHEEL = 0x020E;
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;

    private const uint RID_INPUT = 0x10000003;
    private const uint RIDI_PREPARSEDDATA = 0x20000005;
    private const uint RIM_TYPEHID = 2;
    private const ushort HID_USAGE_PAGE_DIGITIZER = 0x0D;
    private const ushort HID_USAGE_DIGITIZER_TOUCH_PAD = 0x05;
    private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    private const ushort HID_USAGE_GENERIC_X = 0x30;
    private const ushort HID_USAGE_GENERIC_Y = 0x31;
    private const ushort HID_USAGE_DIGITIZER_TIP_SWITCH = 0x42;
    private const ushort HID_USAGE_DIGITIZER_CONTACT_ID = 0x51;
    private const ushort HID_USAGE_DIGITIZER_CONTACT_COUNT = 0x54;
    private const ushort HID_USAGE_PAGE_BUTTON = 0x09;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int x;
        public int y;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_VALUE_CAPS
    {
        public ushort UsagePage;
        public byte ReportID;
        [MarshalAs(UnmanagedType.U1)] public bool IsAlias;
        public ushort BitField;
        public ushort LinkCollection;
        public ushort LinkUsage;
        public ushort LinkUsagePage;
        [MarshalAs(UnmanagedType.U1)] public bool IsRange;
        [MarshalAs(UnmanagedType.U1)] public bool IsStringRange;
        [MarshalAs(UnmanagedType.U1)] public bool IsDesignatorRange;
        [MarshalAs(UnmanagedType.U1)] public bool IsAbsolute;
        [MarshalAs(UnmanagedType.U1)] public bool HasNull;
        public byte Reserved;
        public ushort BitSize;
        public ushort ReportCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)]
        public ushort[] Reserved2;
        public uint UnitsExp;
        public uint Units;
        public int LogicalMin;
        public int LogicalMax;
        public int PhysicalMin;
        public int PhysicalMax;
        public ushort UsageMin;
        public ushort UsageMax;
        public ushort StringMin;
        public ushort StringMax;
        public ushort DesignatorMin;
        public ushort DesignatorMax;
        public ushort DataIndexMin;
        public ushort DataIndexMax;
    }

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, UIntPtr uIdSubclass, UIntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, IntPtr pData, ref uint pcbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr hCursor);

    [DllImport("user32.dll")]
    private static extern int ShowCursor(bool bShow);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(ref RECT lpRect);

    [DllImport("user32.dll", EntryPoint = "ClipCursor")]
    private static extern bool ReleaseClipCursor(IntPtr lpRect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);

    private const int IDC_ARROW = 32512;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(int reportType, [Out] HIDP_VALUE_CAPS[] valueCaps, ref ushort valueCapsLength, IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint usageValue, IntPtr preparsedData, byte[] report, uint reportLength);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usageList, ref uint usageLength, IntPtr preparsedData, byte[] report, uint reportLength);

    private IntPtr _hwnd = IntPtr.Zero;
    private readonly List<IntPtr> _subclassedChildHwnds = new();
    private SUBCLASSPROC? _subclassProc;
    private LowLevelMouseProc? _mouseHookProc;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private readonly UIntPtr _subclassId = new(0x57445450);
    private readonly Dictionary<IntPtr, DeviceHidCache> _deviceCache = new();

    // Official Windows 11 OS-level 3/4/5-finger global gesture interceptor (via shared process singleton)
    private bool _subscribedGlobalGuard;

    // Hybrid multi-packet contact accumulator (many Synaptics/ELAN PTP devices send 1-2 contacts per HID report when 3-5 fingers touch)
    private readonly List<TouchContact> _pendingContacts = new();
    private int _expectedContactsRemaining;
    private bool _isListening;

    private bool _cursorHiddenByUs;

    public bool LockCursorDuringTest { get; set; }
    public bool HideCursorActive { get; private set; }
    public bool SuppressPageWheelScroll { get; set; } = true;
    public bool IsOsGestureControllerActive => OsTouchpadGestureGuard.IsActive;

    public event Action<TouchpadFrame>? FrameReceived;
    public event Action<int, int>? WheelScrollDetected; // (deltaX, deltaY)
    public event Action<bool>? MouseClickCaptured; // true = right click, false = left click
    public event Action<string>? GlobalGestureCaptured;
    public event Action? WindowDeactivated;

    public void LockAndHideCursorToWindow()
    {
        LockCursorDuringTest = true;

        // Teleport cursor into the center of our window client area & clip to a 2x2 box so it can NEVER escape onto sidebar/other apps!
        if (_hwnd != IntPtr.Zero && GetClientRect(_hwnd, out var rc))
        {
            var pt = new POINT { X = (rc.Left + rc.Right) / 2, Y = (rc.Top + rc.Bottom) / 2 };
            if (ClientToScreen(_hwnd, ref pt))
            {
                SetCursorPos(pt.X, pt.Y);
                var clip = new RECT { Left = pt.X, Top = pt.Y, Right = pt.X + 2, Bottom = pt.Y + 2 };
                ClipCursor(ref clip);
            }
        }

        SetCursorHidden(true);
    }

    public void UnlockAndRestoreCursor()
    {
        LockCursorDuringTest = false;
        ReleaseClipCursor(IntPtr.Zero);
        SetCursorHidden(false);
    }

    public void SetCursorHidden(bool hidden)
    {
        HideCursorActive = hidden;
        if (hidden && !_cursorHiddenByUs)
        {
            _cursorHiddenByUs = true;
            SetCursor(IntPtr.Zero);
            while (ShowCursor(false) >= 0) { }
        }
        else if (!hidden && _cursorHiddenByUs)
        {
            _cursorHiddenByUs = false;
            while (ShowCursor(true) < 0) { }
            SetCursor(LoadCursor(IntPtr.Zero, IDC_ARROW));
        }
    }

    private sealed class DeviceHidCache
    {
        public byte[] PreparsedData = [];
        public List<ContactCollectionInfo> ContactCollections = new();
    }

    private sealed class ContactCollectionInfo
    {
        public ushort LinkCollection;
        public int MinX;
        public int MaxX;
        public int MinY;
        public int MaxY;
    }

    public Task<TouchpadDeviceInfo> DetectTouchpadAsync()
    {
        return Task.Run(() =>
        {
            var info = new TouchpadDeviceInfo();
            try
            {
                using var s = new ManagementObjectSearcher("SELECT Name, DeviceID FROM Win32_PnPEntity WHERE Status='OK'");
                foreach (ManagementObject obj in s.Get())
                {
                    string name = obj["Name"]?.ToString() ?? "";
                    if (name.Contains("touch pad", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("touchpad", StringComparison.OrdinalIgnoreCase))
                    {
                        info.HasPrecisionTouchpad = true;
                        info.DeviceName = name;
                        info.HardwareId = obj["DeviceID"]?.ToString() ?? "-";
                        break;
                    }
                }
            }
            catch { }
            return info;
        });
    }

    public bool StartListening(IntPtr hwnd)
    {
        StopListening();
        if (hwnd == IntPtr.Zero) return false;

        _hwnd = hwnd;
        _subclassProc = WindowSubclassProc;

        if (!SetWindowSubclass(_hwnd, _subclassProc, _subclassId, UIntPtr.Zero))
            return false;

        // Also subclass WinUI 3 child DesktopChildSiteBridge HWNDs so WM_SETCURSOR hides cursor reliably over XAML!
        _subclassedChildHwnds.Clear();
        EnumChildWindows(_hwnd, (childHwnd, _) =>
        {
            if (SetWindowSubclass(childHwnd, _subclassProc, _subclassId, UIntPtr.Zero))
            {
                _subclassedChildHwnds.Add(childHwnd);
            }
            return true;
        }, IntPtr.Zero);

        var rid = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = HID_USAGE_PAGE_DIGITIZER,
                usUsage = HID_USAGE_DIGITIZER_TOUCH_PAD,
                dwFlags = 0,
                hwndTarget = _hwnd
            }
        };

        bool ok = RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        _isListening = ok;

        // Low-level mouse hook catches WM_MOUSEWHEEL/WM_MOUSEHWHEEL reliably (even before DirectManipulation!) and enables optional Cursor Lock
        _mouseHookProc = MouseHookCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, GetModuleHandle(curMod?.ModuleName), 0);

        // Engage official Windows 11 TouchpadGesturesController (routes 3/4/5-finger gestures to our app instead of Windows Shell!)
        SetOsGlobalGestureInterception(true);

        return ok;
    }

    public void SetOsGlobalGestureInterception(bool enabled)
    {
        if (enabled)
        {
            if (!_subscribedGlobalGuard)
            {
                OsTouchpadGestureGuard.GestureIntercepted += OnOsGuardGestureIntercepted;
                _subscribedGlobalGuard = true;
            }
            OsTouchpadGestureGuard.SetEnabled(true);
        }
        else
        {
            OsTouchpadGestureGuard.SetEnabled(false);
            if (_subscribedGlobalGuard)
            {
                OsTouchpadGestureGuard.GestureIntercepted -= OnOsGuardGestureIntercepted;
                _subscribedGlobalGuard = false;
            }
        }
    }

    private void OnOsGuardGestureIntercepted(string label)
    {
        GlobalGestureCaptured?.Invoke(label);
    }

    public void StopListening()
    {
        UnlockAndRestoreCursor();
        SetOsGlobalGestureInterception(false);

        if (_mouseHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
        _mouseHookProc = null;

        if (_subclassProc is not null)
        {
            foreach (var ch in _subclassedChildHwnds)
            {
                try { RemoveWindowSubclass(ch, _subclassProc, _subclassId); } catch { }
            }
            _subclassedChildHwnds.Clear();
        }

        if (_hwnd != IntPtr.Zero)
        {
            if (_isListening)
            {
                var rid = new[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_DIGITIZER,
                        usUsage = HID_USAGE_DIGITIZER_TOUCH_PAD,
                        dwFlags = RIDEV_REMOVE,
                        hwndTarget = IntPtr.Zero
                    }
                };
                RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                _isListening = false;
            }

            if (_subclassProc is not null)
            {
                RemoveWindowSubclass(_hwnd, _subclassProc, _subclassId);
                _subclassProc = null;
            }
            _hwnd = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _hwnd != IntPtr.Zero && GetForegroundWindow() == _hwnd)
        {
            int msg = wParam.ToInt32();

            if (msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL)
            {
                var ms = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                short delta = (short)((ms.mouseData >> 16) & 0xFFFF);
                if (msg == WM_MOUSEWHEEL)
                    WheelScrollDetected?.Invoke(0, delta);
                else
                    WheelScrollDetected?.Invoke(delta, 0);

                if (SuppressPageWheelScroll)
                    return (IntPtr)1;
            }

            if (LockCursorDuringTest)
            {
                if (msg == WM_MOUSEMOVE)
                {
                    return (IntPtr)1;
                }
                if (msg == WM_LBUTTONDOWN)
                {
                    MouseClickCaptured?.Invoke(false);
                    return (IntPtr)1;
                }
                if (msg == WM_LBUTTONUP)
                {
                    return (IntPtr)1;
                }
                if (msg == WM_RBUTTONDOWN)
                {
                    MouseClickCaptured?.Invoke(true);
                    return (IntPtr)1;
                }
                if (msg == WM_RBUTTONUP)
                {
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private IntPtr WindowSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass, UIntPtr dwRefData)
    {
        if (uMsg == WM_INPUT)
        {
            try { ProcessRawInput(lParam); } catch { }
        }
        else if (uMsg == WM_SETCURSOR && (HideCursorActive || LockCursorDuringTest))
        {
            // Completely hide the Windows arrow cursor over the app during active 1:1 touchpad testing
            SetCursor(IntPtr.Zero);
            return (IntPtr)1;
        }
        else if (uMsg == WM_ACTIVATE)
        {
            int state = (int)(wParam.ToInt64() & 0xFFFF);
            if (state == 0) // WA_INACTIVE -> always safely release cursor lock & restore cursor
            {
                UnlockAndRestoreCursor();
                WindowDeactivated?.Invoke();
            }
        }
        else if (uMsg == WM_MOUSEWHEEL || uMsg == WM_MOUSEHWHEEL)
        {
            short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            if (uMsg == WM_MOUSEWHEEL)
                WheelScrollDetected?.Invoke(0, delta);
            else
                WheelScrollDetected?.Invoke(delta, 0);

            if (SuppressPageWheelScroll)
                return IntPtr.Zero;
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void ProcessRawInput(IntPtr hRawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size <= headerSize)
            return;

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(hRawInput, RID_INPUT, buffer, ref size, headerSize) != size)
                return;

            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (header.dwType != RIM_TYPEHID) return;

            int hidOffset = (int)headerSize;
            int dwSizeHid = Marshal.ReadInt32(buffer, hidOffset);
            int dwCount = Marshal.ReadInt32(buffer, hidOffset + 4);
            if (dwSizeHid <= 0 || dwCount <= 0) return;

            var cache = GetOrCreateCache(header.hDevice);
            if (cache is null || cache.ContactCollections.Count == 0) return;

            byte[] report = new byte[dwSizeHid];
            IntPtr preparsedPtr = Marshal.AllocHGlobal(cache.PreparsedData.Length);
            try
            {
                Marshal.Copy(cache.PreparsedData, 0, preparsedPtr, cache.PreparsedData.Length);

                for (int r = 0; r < dwCount; r++)
                {
                    int reportStart = hidOffset + 8 + (r * dwSizeHid);
                    if (reportStart + dwSizeHid > size) break;
                    Marshal.Copy(IntPtr.Add(buffer, reportStart), report, 0, dwSizeHid);

                    ParseAndEmitTouchpadReport(cache, preparsedPtr, report);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(preparsedPtr);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private DeviceHidCache? GetOrCreateCache(IntPtr hDevice)
    {
        if (_deviceCache.TryGetValue(hDevice, out var cached))
            return cached;

        uint preparsedSize = 0;
        GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, IntPtr.Zero, ref preparsedSize);
        if (preparsedSize == 0) return null;

        IntPtr ptr = Marshal.AllocHGlobal((int)preparsedSize);
        try
        {
            if (GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, ptr, ref preparsedSize) == uint.MaxValue)
                return null;

            byte[] preparsedBytes = new byte[preparsedSize];
            Marshal.Copy(ptr, preparsedBytes, 0, (int)preparsedSize);

            if (HidP_GetCaps(ptr, out var caps) != HIDP_STATUS_SUCCESS)
                return null;

            ushort valCount = caps.NumberInputValueCaps;
            if (valCount == 0) return null;

            var valCaps = new HIDP_VALUE_CAPS[valCount];
            if (HidP_GetValueCaps(0, valCaps, ref valCount, ptr) != HIDP_STATUS_SUCCESS)
                return null;

            var collections = new Dictionary<ushort, ContactCollectionInfo>();
            for (int i = 0; i < valCount; i++)
            {
                var vc = valCaps[i];
                if (vc.UsagePage == HID_USAGE_PAGE_GENERIC && (vc.UsageMin == HID_USAGE_GENERIC_X || vc.UsageMin == HID_USAGE_GENERIC_Y))
                {
                    if (!collections.TryGetValue(vc.LinkCollection, out var col))
                    {
                        col = new ContactCollectionInfo { LinkCollection = vc.LinkCollection };
                        collections[vc.LinkCollection] = col;
                    }

                    if (vc.UsageMin == HID_USAGE_GENERIC_X)
                    {
                        col.MinX = vc.LogicalMin;
                        col.MaxX = Math.Max(vc.LogicalMax, vc.LogicalMin + 1);
                    }
                    else if (vc.UsageMin == HID_USAGE_GENERIC_Y)
                    {
                        col.MinY = vc.LogicalMin;
                        col.MaxY = Math.Max(vc.LogicalMax, vc.LogicalMin + 1);
                    }
                }
            }

            var newCache = new DeviceHidCache
            {
                PreparsedData = preparsedBytes,
                ContactCollections = collections.Values.Where(c => c.MaxX > c.MinX && c.MaxY > c.MinY).OrderBy(c => c.LinkCollection).ToList()
            };

            _deviceCache[hDevice] = newCache;
            return newCache;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private void ParseAndEmitTouchpadReport(DeviceHidCache cache, IntPtr preparsedPtr, byte[] report)
    {
        uint reportLen = (uint)report.Length;

        ushort[] btnUsages = new ushort[8];
        uint btnCount = (uint)btnUsages.Length;
        bool buttonDown = HidP_GetUsages(0, HID_USAGE_PAGE_BUTTON, 0, btnUsages, ref btnCount, preparsedPtr, report, reportLen) == HIDP_STATUS_SUCCESS && btnCount > 0;

        uint contactCount = 0;
        bool hasContactCount = HidP_GetUsageValue(0, HID_USAGE_PAGE_DIGITIZER, 0, HID_USAGE_DIGITIZER_CONTACT_COUNT, out contactCount, preparsedPtr, report, reportLen) == HIDP_STATUS_SUCCESS;

        // Hybrid PTP reporting protocol:
        // First packet of a frame carries ContactCount = N (>0); subsequent continuation packets carry ContactCount = 0 until all N contacts arrive.
        if (hasContactCount && contactCount > 0)
        {
            _pendingContacts.Clear();
            _expectedContactsRemaining = (int)contactCount;
        }

        int slotsReadThisReport = 0;
        foreach (var col in cache.ContactCollections)
        {
            if (_expectedContactsRemaining > 0 && slotsReadThisReport >= _expectedContactsRemaining)
                break;

            if (HidP_GetUsageValue(0, HID_USAGE_PAGE_GENERIC, col.LinkCollection, HID_USAGE_GENERIC_X, out uint rawX, preparsedPtr, report, reportLen) != HIDP_STATUS_SUCCESS)
                continue;
            if (HidP_GetUsageValue(0, HID_USAGE_PAGE_GENERIC, col.LinkCollection, HID_USAGE_GENERIC_Y, out uint rawY, preparsedPtr, report, reportLen) != HIDP_STATUS_SUCCESS)
                continue;

            HidP_GetUsageValue(0, HID_USAGE_PAGE_DIGITIZER, col.LinkCollection, HID_USAGE_DIGITIZER_CONTACT_ID, out uint contactId, preparsedPtr, report, reportLen);

            ushort[] digUsages = new ushort[8];
            uint digCount = (uint)digUsages.Length;
            bool tipSwitch = false;
            if (HidP_GetUsages(0, HID_USAGE_PAGE_DIGITIZER, col.LinkCollection, digUsages, ref digCount, preparsedPtr, report, reportLen) == HIDP_STATUS_SUCCESS)
            {
                for (int u = 0; u < digCount; u++)
                {
                    if (digUsages[u] == HID_USAGE_DIGITIZER_TIP_SWITCH)
                    {
                        tipSwitch = true;
                        break;
                    }
                }
            }

            slotsReadThisReport++;
            if (tipSwitch)
            {
                double nx = Math.Clamp((double)((int)rawX - col.MinX) / (col.MaxX - col.MinX), 0.0, 1.0);
                double ny = Math.Clamp((double)((int)rawY - col.MinY) / (col.MaxY - col.MinY), 0.0, 1.0);
                _pendingContacts.Add(new TouchContact
                {
                    ContactId = (int)contactId,
                    NormalizedX = nx,
                    NormalizedY = ny,
                    IsTouching = true
                });
            }
        }

        if (_expectedContactsRemaining > 0)
        {
            _expectedContactsRemaining = Math.Max(0, _expectedContactsRemaining - slotsReadThisReport);
        }

        // Emit complete frame once all contacts of the current scan arrived (or immediately if no remaining contacts)
        if (_expectedContactsRemaining == 0)
        {
            var frame = new TouchpadFrame
            {
                Contacts = _pendingContacts.ToList(),
                PhysicalButtonDown = buttonDown
            };
            _pendingContacts.Clear();
            FrameReceived?.Invoke(frame);
        }
    }

    public void Dispose() => StopListening();
}
