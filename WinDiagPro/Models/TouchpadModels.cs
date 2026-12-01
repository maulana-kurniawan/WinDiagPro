namespace WinDiagPro.Models;

public sealed class TouchContact
{
    public int ContactId { get; set; }
    public double NormalizedX { get; set; } // 0..1
    public double NormalizedY { get; set; } // 0..1
    public bool IsTouching { get; set; }
}

public sealed class TouchpadFrame
{
    public List<TouchContact> Contacts { get; set; } = new();
    public bool PhysicalButtonDown { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
}

public sealed class TouchpadDeviceInfo
{
    public bool HasPrecisionTouchpad { get; set; }
    public string DeviceName { get; set; } = "Standard Pointer / Touchpad";
    public string HardwareId { get; set; } = "-";
    public int MaxContacts { get; set; } = 5;
}
