using WinDiagPro.Models;

namespace WinDiagPro.Services;

public static class KeyboardLayoutDefinitions
{
    // Styled cleanly after Lenovo Diagnostics Evolution's Keyboard Layout selector
    public static IReadOnlyList<KeyboardLayoutOption> AvailableLayouts { get; } =
    [
        new(KeyboardLayoutMode.UsLaptop78Ultrabook, "US - 78 Keys (Notebook Compact, No Numpad / No Home-PgUp-PgDn)", "Layout laptop/ultrabook modern tanpa Numpad & tanpa kolom Home/End/PgUp/PgDn"),
        new(KeyboardLayoutMode.UsLaptop84Compact,   "US - 84 Keys (Notebook 75%, No Numpad + Home/PgUp/PgDn)",        "Layout laptop 75% tanpa Numpad dengan kolom navigasi Home/PgUp/PgDn/End"),
        new(KeyboardLayoutMode.UsLaptop101Numpad,   "US - 101 Keys (Notebook Full with Numpad)",                        "Layout laptop 15\"/16\" penuh dengan Numpad terintegrasi"),
        new(KeyboardLayoutMode.UsDesktop104Ansi,    "US - 104 Keys (Standard Desktop ANSI)",                            "Layout keyboard PC desktop standar penuh ANSI dengan Numpad"),
        new(KeyboardLayoutMode.UsDesktop87Tkl,      "US - 87 Keys (Desktop Tenkeyless / TKL)",                          "Layout keyboard PC desktop tanpa Numpad dengan klaster panah terpisah"),
        new(KeyboardLayoutMode.IsoDesktop105UkEu,   "UK / ISO - 105 Keys (Standard Desktop ISO)",                       "Layout ISO Eropa/UK dengan Enter tinggi & tombol \\| tambahan")
    ];

    public static string GetLocalizedDescription(KeyboardLayoutMode mode) => mode switch
    {
        KeyboardLayoutMode.UsLaptop78Ultrabook => Loc.T(
            "Modern laptop/ultrabook layout without Numpad and without Home/End/PgUp/PgDn column",
            "Layout laptop/ultrabook modern tanpa Numpad & tanpa kolom Home/End/PgUp/PgDn"),
        KeyboardLayoutMode.UsLaptop84Compact => Loc.T(
            "Compact 75% laptop layout without Numpad, with right Home/PgUp/PgDn/End navigation column",
            "Layout laptop 75% tanpa Numpad dengan kolom navigasi Home/PgUp/PgDn/End"),
        KeyboardLayoutMode.UsLaptop101Numpad => Loc.T(
            "Full 15\"/16\" notebook layout with integrated Numpad",
            "Layout laptop 15\"/16\" penuh dengan Numpad terintegrasi"),
        KeyboardLayoutMode.UsDesktop104Ansi => Loc.T(
            "Standard full-size ANSI desktop PC keyboard with Numpad",
            "Layout keyboard PC desktop standar penuh ANSI dengan Numpad"),
        KeyboardLayoutMode.UsDesktop87Tkl => Loc.T(
            "Tenkeyless desktop PC keyboard without Numpad and separate arrow cluster",
            "Layout keyboard PC desktop tanpa Numpad dengan klaster panah terpisah"),
        KeyboardLayoutMode.IsoDesktop105UkEu => Loc.T(
            "European / UK ISO desktop layout with tall Enter key and extra \\| key",
            "Layout ISO Eropa/UK dengan Enter tinggi & tombol \\| tambahan"),
        _ => ""
    };

    public static (List<KeyDefinition> Keys, double TotalWidthUnits, double TotalHeightUnits) GetLayout(KeyboardLayoutMode mode) => mode switch
    {
        KeyboardLayoutMode.UsLaptop78Ultrabook => BuildLaptop78Ultrabook(),
        KeyboardLayoutMode.UsLaptop84Compact => BuildLaptop84Compact(),
        KeyboardLayoutMode.UsDesktop104Ansi => BuildDesktopFull(isIso: false),
        KeyboardLayoutMode.UsDesktop87Tkl => BuildDesktopTkl(),
        KeyboardLayoutMode.IsoDesktop105UkEu => BuildDesktopFull(isIso: true),
        _ => BuildLaptop101Numpad()
    };

    private static KeyDefinition K(string id, string label, int vk, double x, double y, double w = 1.0, double h = 1.0, string? sub = null, bool? ext = null) =>
        new() { Id = id, Label = label, SubLabel = sub, VirtualKey = vk, X = x, Y = y, Width = w, Height = h, IsExtended = ext };

    private static void AddMainAlphaBlock(
        List<KeyDefinition> keys,
        double startY,
        bool compactRightShift = false,
        bool laptopBottomRow = false,
        bool ultrabookHalfHeightArrows = false,
        bool isIso = false)
    {
        // Row 1: Number row (total width = 15.0u)
        double y = startY;
        keys.Add(K("Oem3", "`", 0xC0, 0, y, 1, 1, "~"));
        keys.Add(K("D1", "1", 0x31, 1, y, 1, 1, "!"));
        keys.Add(K("D2", "2", 0x32, 2, y, 1, 1, "@"));
        keys.Add(K("D3", "3", 0x33, 3, y, 1, 1, "#"));
        keys.Add(K("D4", "4", 0x34, 4, y, 1, 1, "$"));
        keys.Add(K("D5", "5", 0x35, 5, y, 1, 1, "%"));
        keys.Add(K("D6", "6", 0x36, 6, y, 1, 1, "^"));
        keys.Add(K("D7", "7", 0x37, 7, y, 1, 1, "&"));
        keys.Add(K("D8", "8", 0x38, 8, y, 1, 1, "*"));
        keys.Add(K("D9", "9", 0x39, 9, y, 1, 1, "("));
        keys.Add(K("D0", "0", 0x30, 10, y, 1, 1, ")"));
        keys.Add(K("OemMinus", "-", 0xBD, 11, y, 1, 1, "_"));
        keys.Add(K("OemPlus", "=", 0xBB, 12, y, 1, 1, "+"));
        keys.Add(K("Back", "Backspace", 0x08, 13, y, 2.0, 1));

        // Row 2: QWERTY row
        y = startY + 1.0;
        keys.Add(K("Tab", "Tab", 0x09, 0, y, 1.5, 1));
        string[] r2 = ["Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P"];
        for (int i = 0; i < r2.Length; i++)
            keys.Add(K(r2[i], r2[i], r2[i][0], 1.5 + i, y));
        keys.Add(K("Oem4", "[", 0xDB, 11.5, y, 1, 1, "{"));
        keys.Add(K("Oem6", "]", 0xDD, 12.5, y, 1, 1, "}"));
        if (isIso)
        {
            keys.Add(K("Enter", "Enter", 0x0D, 13.75, y, 1.25, 2.0, ext: false));
        }
        else
        {
            keys.Add(K("Oem5", "\\", 0xDC, 13.5, y, 1.5, 1, "|"));
        }

        // Row 3: ASDF row
        y = startY + 2.0;
        keys.Add(K("Caps", "Caps", 0x14, 0, y, 1.75, 1));
        string[] r3 = ["A", "S", "D", "F", "G", "H", "J", "K", "L"];
        for (int i = 0; i < r3.Length; i++)
            keys.Add(K(r3[i], r3[i], r3[i][0], 1.75 + i, y));
        keys.Add(K("Oem1", ";", 0xBA, 10.75, y, 1, 1, ":"));
        keys.Add(K("Oem7", "'", 0xDE, 11.75, y, 1, 1, "\""));
        if (isIso)
        {
            keys.Add(K("Oem5", "#", 0xDC, 12.75, y, 1.0, 1, "~"));
        }
        else
        {
            keys.Add(K("Enter", "Enter", 0x0D, 12.75, y, 2.25, 1, ext: false));
        }

        // Row 4: ZXCV row
        y = startY + 3.0;
        if (isIso)
        {
            keys.Add(K("LShift", "Shift", 0xA0, 0, y, 1.25, 1));
            keys.Add(K("Oem102", "\\", 0xE2, 1.25, y, 1.0, 1, "|"));
        }
        else
        {
            keys.Add(K("LShift", "Shift", 0xA0, 0, y, 2.25, 1));
        }
        string[] r4 = ["Z", "X", "C", "V", "B", "N", "M"];
        for (int i = 0; i < r4.Length; i++)
            keys.Add(K(r4[i], r4[i], r4[i][0], 2.25 + i, y));
        keys.Add(K("OemComma", ",", 0xBC, 9.25, y, 1, 1, "<"));
        keys.Add(K("OemPeriod", ".", 0xBE, 10.25, y, 1, 1, ">"));
        keys.Add(K("Oem2", "/", 0xBF, 11.25, y, 1, 1, "?"));
        if (compactRightShift)
        {
            keys.Add(K("RShift", "Shift", 0xA1, 12.25, y, 1.75, 1));
            keys.Add(K("Up", "▲", 0x26, 14.0, y, 1.0, 1));
        }
        else
        {
            keys.Add(K("RShift", "Shift", 0xA1, 12.25, y, 2.75, 1));
        }

        // Row 5: Bottom modifier row (total width = 15.0u)
        y = startY + 4.0;
        if (ultrabookHalfHeightArrows)
        {
            // Authentic modern 13"/14" laptop bottom row with half-height Up/Down arrows and NO Home/End/PgUp/PgDn
            keys.Add(K("LCtrl", "Ctrl", 0xA2, 0, y, 1.25, 1));
            keys.Add(K("LWin", "Win", 0x5B, 1.25, y, 1.25, 1));
            keys.Add(K("LAlt", "Alt", 0xA4, 2.5, y, 1.25, 1));
            keys.Add(K("Space", "Space", 0x20, 3.75, y, 6.25, 1));
            keys.Add(K("RAlt", "Alt", 0xA5, 10.0, y, 1.0, 1));
            keys.Add(K("RCtrl", "Ctrl", 0xA3, 11.0, y, 1.0, 1));
            keys.Add(K("Left", "◀", 0x25, 12.0, y, 1.0, 1.0));
            keys.Add(K("Up", "▲", 0x26, 13.0, y, 1.0, 0.5));
            keys.Add(K("Down", "▼", 0x28, 13.0, y + 0.5, 1.0, 0.5));
            keys.Add(K("Right", "▶", 0x27, 14.0, y, 1.0, 1.0));
        }
        else if (laptopBottomRow)
        {
            keys.Add(K("LCtrl", "Ctrl", 0xA2, 0, y, 1.25, 1));
            keys.Add(K("LWin", "Win", 0x5B, 1.25, y, 1.25, 1));
            keys.Add(K("LAlt", "Alt", 0xA4, 2.5, y, 1.25, 1));
            keys.Add(K("Space", "Space", 0x20, 3.75, y, 6.25, 1));
            keys.Add(K("RAlt", "Alt", 0xA5, 10.0, y, 1.0, 1));
            keys.Add(K("Menu", "Menu", 0x5D, 11.0, y, 1.0, 1));
            keys.Add(K("RCtrl", "Ctrl", 0xA3, 12.0, y, 1.0, 1));
            keys.Add(K("Left", "◀", 0x25, 13.0, y, 1.0, 1));
            keys.Add(K("Down", "▼", 0x28, 14.0, y, 1.0, 1));
        }
        else
        {
            keys.Add(K("LCtrl", "Ctrl", 0xA2, 0, y, 1.25, 1));
            keys.Add(K("LWin", "Win", 0x5B, 1.25, y, 1.25, 1));
            keys.Add(K("LAlt", "Alt", 0xA4, 2.5, y, 1.25, 1));
            keys.Add(K("Space", "Space", 0x20, 3.75, y, 6.25, 1));
            keys.Add(K("RAlt", isIso ? "AltGr" : "Alt", 0xA5, 10.0, y, 1.25, 1));
            keys.Add(K("RWin", "Win", 0x5C, 11.25, y, 1.25, 1));
            keys.Add(K("Menu", "Menu", 0x5D, 12.5, y, 1.25, 1));
            keys.Add(K("RCtrl", "Ctrl", 0xA3, 13.75, y, 1.25, 1));
        }
    }

    // 1. US - 78 Keys (Ultrabook / Modern Laptop without Numpad & without Home/End/PgUp/PgDn)
    private static (List<KeyDefinition>, double, double) BuildLaptop78Ultrabook()
    {
        var keys = new List<KeyDefinition>();

        // Top row: 15 keys spanning 15.0u cleanly (NO Home, NO End, NO PgUp, NO PgDn)
        keys.Add(K("Esc", "Esc", 0x1B, 0, 0, 1.0, 0.85));
        for (int i = 1; i <= 12; i++)
            keys.Add(K($"F{i}", $"F{i}", 0x6F + i, i, 0, 1.0, 0.85));
        keys.Add(K("PrtSc", "PrtSc", 0x2C, 13, 0, 1.0, 0.85));
        keys.Add(K("Del", "Del", 0x2E, 14, 0, 1.0, 0.85));

        AddMainAlphaBlock(keys, startY: 1.0, compactRightShift: false, laptopBottomRow: false, ultrabookHalfHeightArrows: true);
        return (keys, 15.0, 6.0);
    }

    // 2. US - 84 Keys (Laptop 75% without Numpad, with right Home/PgUp/PgDn/End column)
    private static (List<KeyDefinition>, double, double) BuildLaptop84Compact()
    {
        var keys = new List<KeyDefinition>();

        keys.Add(K("Esc", "Esc", 0x1B, 0, 0, 1.0, 0.85));
        for (int i = 1; i <= 12; i++)
            keys.Add(K($"F{i}", $"F{i}", 0x6F + i, i, 0, 1.0, 0.85));
        keys.Add(K("PrtSc", "PrtSc", 0x2C, 13, 0, 1.0, 0.85));
        keys.Add(K("Ins", "Ins", 0x2D, 14, 0, 1.0, 0.85));
        keys.Add(K("Del", "Del", 0x2E, 15, 0, 1.0, 0.85));

        AddMainAlphaBlock(keys, startY: 1.0, compactRightShift: true, laptopBottomRow: true);

        keys.Add(K("Home", "Home", 0x24, 15.0, 1.0));
        keys.Add(K("PgUp", "PgUp", 0x21, 15.0, 2.0));
        keys.Add(K("PgDn", "PgDn", 0x22, 15.0, 3.0));
        keys.Add(K("End", "End", 0x23, 15.0, 4.0));
        keys.Add(K("Right", "▶", 0x27, 15.0, 5.0));

        return (keys, 16.0, 6.0);
    }

    // 3. US - 101 Keys (Notebook Full with Numpad)
    private static (List<KeyDefinition>, double, double) BuildLaptop101Numpad()
    {
        var keys = new List<KeyDefinition>();

        double fw = 15.0 / 16.0;
        keys.Add(K("Esc", "Esc", 0x1B, 0, 0, fw, 0.85));
        for (int i = 1; i <= 12; i++)
            keys.Add(K($"F{i}", $"F{i}", 0x6F + i, i * fw, 0, fw, 0.85));
        keys.Add(K("PrtSc", "PrtSc", 0x2C, 13 * fw, 0, fw, 0.85));
        keys.Add(K("Ins", "Ins", 0x2D, 14 * fw, 0, fw, 0.85));
        keys.Add(K("Del", "Del", 0x2E, 15 * fw, 0, fw, 0.85));

        double npX = 16.25;
        keys.Add(K("Home", "Home", 0x24, npX, 0, 1, 0.85));
        keys.Add(K("End", "End", 0x23, npX + 1, 0, 1, 0.85));
        keys.Add(K("PgUp", "PgUp", 0x21, npX + 2, 0, 1, 0.85));
        keys.Add(K("PgDn", "PgDn", 0x22, npX + 3, 0, 1, 0.85));

        AddMainAlphaBlock(keys, startY: 1.0, compactRightShift: true, laptopBottomRow: true);
        keys.Add(K("Right", "▶", 0x27, 15.0, 5.0, 1.0, 1.0));

        AddNumpadCluster(keys, npX, 1.0);
        return (keys, 20.25, 6.0);
    }

    // 4 & 6. Desktop Full (ANSI 104 / ISO 105)
    private static (List<KeyDefinition>, double, double) BuildDesktopFull(bool isIso)
    {
        var keys = new List<KeyDefinition>();
        AddDesktopFunctionAndNavCluster(keys);
        AddMainAlphaBlock(keys, startY: 1.3, compactRightShift: false, laptopBottomRow: false, isIso: isIso);
        AddNumpadCluster(keys, 18.7, 1.3);
        return (keys, 22.7, 6.3);
    }

    // 5. Desktop Tenkeyless / TKL (87 Keys)
    private static (List<KeyDefinition>, double, double) BuildDesktopTkl()
    {
        var keys = new List<KeyDefinition>();
        AddDesktopFunctionAndNavCluster(keys);
        AddMainAlphaBlock(keys, startY: 1.3, compactRightShift: false, laptopBottomRow: false, isIso: false);
        return (keys, 18.35, 6.3);
    }

    private static void AddDesktopFunctionAndNavCluster(List<KeyDefinition> keys)
    {
        keys.Add(K("Esc", "Esc", 0x1B, 0, 0));
        for (int i = 0; i < 4; i++) keys.Add(K($"F{i + 1}", $"F{i + 1}", 0x70 + i, 2.0 + i, 0));
        for (int i = 0; i < 4; i++) keys.Add(K($"F{i + 5}", $"F{i + 5}", 0x74 + i, 6.5 + i, 0));
        for (int i = 0; i < 4; i++) keys.Add(K($"F{i + 9}", $"F{i + 9}", 0x78 + i, 11.0 + i, 0));

        double navX = 15.35;
        double mainY = 1.3;
        keys.Add(K("PrtSc", "PrtSc", 0x2C, navX, 0));
        keys.Add(K("ScrLk", "ScrLk", 0x91, navX + 1, 0));
        keys.Add(K("Pause", "Pause", 0x13, navX + 2, 0));

        keys.Add(K("Ins", "Ins", 0x2D, navX, mainY));
        keys.Add(K("Home", "Home", 0x24, navX + 1, mainY));
        keys.Add(K("PgUp", "PgUp", 0x21, navX + 2, mainY));

        keys.Add(K("Del", "Del", 0x2E, navX, mainY + 1));
        keys.Add(K("End", "End", 0x23, navX + 1, mainY + 1));
        keys.Add(K("PgDn", "PgDn", 0x22, navX + 2, mainY + 1));

        keys.Add(K("Up", "▲", 0x26, navX + 1, mainY + 3));
        keys.Add(K("Left", "◀", 0x25, navX, mainY + 4));
        keys.Add(K("Down", "▼", 0x28, navX + 1, mainY + 4));
        keys.Add(K("Right", "▶", 0x27, navX + 2, mainY + 4));
    }

    private static void AddNumpadCluster(List<KeyDefinition> keys, double npX, double startY)
    {
        keys.Add(K("NumLock", "Num", 0x90, npX, startY));
        keys.Add(K("NumDiv", "/", 0x6F, npX + 1, startY));
        keys.Add(K("NumMul", "*", 0x6A, npX + 2, startY));
        keys.Add(K("NumSub", "-", 0x6D, npX + 3, startY));

        keys.Add(K("Num7", "7", 0x67, npX, startY + 1, sub: "Home"));
        keys.Add(K("Num8", "8", 0x68, npX + 1, startY + 1, sub: "▲"));
        keys.Add(K("Num9", "9", 0x69, npX + 2, startY + 1, sub: "PgUp"));
        keys.Add(K("NumAdd", "+", 0x6B, npX + 3, startY + 1, 1.0, 2.0));

        keys.Add(K("Num4", "4", 0x64, npX, startY + 2, sub: "◀"));
        keys.Add(K("Num5", "5", 0x65, npX + 1, startY + 2));
        keys.Add(K("Num6", "6", 0x66, npX + 2, startY + 2, sub: "▶"));

        keys.Add(K("Num1", "1", 0x61, npX, startY + 3, sub: "End"));
        keys.Add(K("Num2", "2", 0x62, npX + 1, startY + 3, sub: "▼"));
        keys.Add(K("Num3", "3", 0x63, npX + 2, startY + 3, sub: "PgDn"));
        keys.Add(K("NumEnter", "Enter", 0x0D, npX + 3, startY + 3, 1.0, 2.0, ext: true));

        keys.Add(K("Num0", "0", 0x60, npX, startY + 4, 2.0, 1.0, sub: "Ins"));
        keys.Add(K("NumDot", ".", 0x6E, npX + 2, startY + 4, sub: "Del"));
    }
}
