namespace WinDiagPro.Models;

public enum KeyboardLayoutMode
{
    UsLaptop78Ultrabook,
    UsLaptop84Compact,
    UsLaptop101Numpad,
    UsDesktop104Ansi,
    UsDesktop87Tkl,
    IsoDesktop105UkEu
}

public sealed record KeyboardLayoutOption(KeyboardLayoutMode Mode, string DisplayName, string Description)
{
    public override string ToString() => DisplayName;
}

public sealed class KeyDefinition
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? SubLabel { get; init; }
    public int VirtualKey { get; init; }
    public bool? IsExtended { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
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
