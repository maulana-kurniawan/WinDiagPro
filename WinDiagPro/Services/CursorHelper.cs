using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using WinRT;

namespace WinDiagPro.Services;

/// <summary>
/// Creates a genuine 100% transparent WinUI 3 InputCursor via official WinAppSDK IInputCursorStaticsInterop
/// (resolved through CsWinRT ActivationFactory.Get so it works reliably in unpackaged self-contained WinAppSDK apps)
/// + Win32 CreateCursor, and applies it cleanly to UIElement.ProtectedCursor.
/// </summary>
public static class CursorHelper
{
    private static readonly Guid IID_IInputCursorStaticsInterop = new("ac6f5065-90c4-46ce-beb7-05e138e54117");

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateCursor(nint hInst, int xHotSpot, int yHotSpot, int nWidth, int nHeight, byte[] pvANDPlane, byte[] pvXORPlane);

    private static readonly PropertyInfo? ProtectedCursorProp =
        typeof(UIElement).GetProperty("ProtectedCursor", BindingFlags.NonPublic | BindingFlags.Instance);

    private static InputCursor? _cachedTransparentCursor;

    public static unsafe InputCursor? GetTransparentCursor()
    {
        if (_cachedTransparentCursor is not null) return _cachedTransparentCursor;

        try
        {
            // 32x32 cursor: AND mask = all 0xFF (keep screen pixel), XOR mask = all 0x00 (draw nothing) -> 100% invisible
            byte[] andMask = new byte[32 * 4];
            Array.Fill(andMask, (byte)0xFF);
            byte[] xorMask = new byte[32 * 4];

            nint hCursor = CreateCursor(0, 0, 0, 32, 32, andMask, xorMask);
            if (hCursor == 0) return null;

            // Resolve InputCursor activation factory via CsWinRT ActivationFactory.Get (works in unpackaged self-contained WinAppSDK!)
            using var factoryRef = ActivationFactory.Get("Microsoft.UI.Input.InputCursor");
            if (factoryRef is null || factoryRef.ThisPtr == 0) return null;

            Guid iid = IID_IInputCursorStaticsInterop;
            int qiHr = Marshal.QueryInterface(factoryRef.ThisPtr, ref iid, out nint interopPtr);
            if (qiHr != 0 || interopPtr == 0) return null;

            try
            {
                // IInputCursorStaticsInterop vtable:
                // 0: QueryInterface, 1: AddRef, 2: Release, 3: GetIids, 4: GetRuntimeClassName, 5: GetTrustLevel,
                // 6: CreateFromHCursor(IntPtr hCursor, out IntPtr inputCursor)
                nint* vtable = *(nint**)interopPtr;
                var createFromHCursor = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtable[6];
                nint cursorAbi = 0;
                int hr = createFromHCursor(interopPtr, hCursor, &cursorAbi);
                if (hr != 0 || cursorAbi == 0) return null;

                _cachedTransparentCursor = MarshalInspectable<InputCursor>.FromAbi(cursorAbi);
                return _cachedTransparentCursor;
            }
            finally
            {
                Marshal.Release(interopPtr);
            }
        }
        catch
        {
            return null;
        }
    }

    public static void SetElementCursor(UIElement? element, InputCursor? cursor)
    {
        if (element is null || ProtectedCursorProp is null) return;
        try
        {
            ProtectedCursorProp.SetValue(element, cursor);
        }
        catch { }
    }
}
