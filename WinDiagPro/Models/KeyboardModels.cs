namespace WinDiagPro.Models;

public enum KeyboardLayoutMode
{
    LaptopFullNumpad,
    PcFullNumpad,
    LaptopCompact
}

public sealed class KeyDefinition
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? SubLabel { get; init; }
    public int VirtualKey { get; init; }
    public bool? IsExtended { get; init; } // Distinguishes Numpad Enter (extended=true) vs Main Enter (extended=false), etc.
    public double X { get; init; }         // In keycap units (1u = standard key width)
    public double Y { get; init; }         // In keycap units
    public double Width { get; init; } = 1.0;
    public double Height { get; init; } = 1.0;
    public bool IsSpacer { get; init; }
}

public sealed class KeyboardEventInfo
{
    public int VirtualKey { get; init; }
    public int ScanCode { get; init; }
    public bool IsExtended { get; init; }
    public bool IsKeyDown { get; init; }
    public string KeyName { get; init; } = string.Empty;
    public DateTime Timestamp { get; init; } = DateTime.Now;
}
