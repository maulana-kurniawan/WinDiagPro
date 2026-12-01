using WinDiagPro.Models;

namespace WinDiagPro.Services;

public static class KeyboardLayoutDefinitions
{
    public static (List<KeyDefinition> Keys, double TotalWidthUnits, double TotalHeightUnits) GetLayout(KeyboardLayoutMode mode) => mode switch
    {
        KeyboardLayoutMode.PcFullNumpad => BuildPcFullNumpad(),
        KeyboardLayoutMode.LaptopCompact => BuildLaptopCompact(),
        _ => BuildLaptopFullNumpad()
    };

    private static KeyDefinition K(string id, string label, int vk, double x, double y, double w = 1.0, double h = 1.0, string? sub = null, bool? ext = null) =>
        new() { Id = id, Label = label, SubLabel = sub, VirtualKey = vk, X = x, Y = y, Width = w, Height = h, IsExtended = ext };

    private static void AddMainAlphaBlock(List<KeyDefinition> keys, double startY, bool compactRightShift = false, bool laptopBottomRow = false)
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

        // Row 2: QWERTY row (total width = 15.0u)
        y = startY + 1.0;
        keys.Add(K("Tab", "Tab", 0x09, 0, y, 1.5, 1));
        string[] r2 = ["Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P"];
        for (int i = 0; i < r2.Length; i++)
            keys.Add(K(r2[i], r2[i], r2[i][0], 1.5 + i, y));
        keys.Add(K("Oem4", "[", 0xDB, 11.5, y, 1, 1, "{"));
        keys.Add(K("Oem6", "]", 0xDD, 12.5, y, 1, 1, "}"));
        keys.Add(K("Oem5", "\\", 0xDC, 13.5, y, 1.5, 1, "|"));

        // Row 3: ASDF row (total width = 15.0u)
        y = startY + 2.0;
        keys.Add(K("Caps", "Caps", 0x14, 0, y, 1.75, 1));
        string[] r3 = ["A", "S", "D", "F", "G", "H", "J", "K", "L"];
        for (int i = 0; i < r3.Length; i++)
            keys.Add(K(r3[i], r3[i], r3[i][0], 1.75 + i, y));
        keys.Add(K("Oem1", ";", 0xBA, 10.75, y, 1, 1, ":"));
        keys.Add(K("Oem7", "'", 0xDE, 11.75, y, 1, 1, "\""));
        keys.Add(K("Enter", "Enter", 0x0D, 12.75, y, 2.25, 1, ext: false));

        // Row 4: ZXCV row (total width = 15.0u)
        y = startY + 3.0;
        keys.Add(K("LShift", "Shift", 0xA0, 0, y, 2.25, 1));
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
        if (laptopBottomRow)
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
            keys.Add(K("RAlt", "Alt", 0xA5, 10.0, y, 1.25, 1));
            keys.Add(K("RWin", "Win", 0x5C, 11.25, y, 1.25, 1));
            keys.Add(K("Menu", "Menu", 0x5D, 12.5, y, 1.25, 1));
            keys.Add(K("RCtrl", "Ctrl", 0xA3, 13.75, y, 1.25, 1));
        }
    }

    // 1. Full Layout dengan Numpad (Laptop Full Size)
    private static (List<KeyDefinition>, double, double) BuildLaptopFullNumpad()
    {
        var keys = new List<KeyDefinition>();

        // Function row (compact laptop top row, height 0.85u)
        double fw = 15.0 / 16.0; // 16 keys cleanly span 15.0u main deck
        keys.Add(K("Esc", "Esc", 0x1B, 0, 0, fw, 0.85));
        for (int i = 1; i <= 12; i++)
            keys.Add(K($"F{i}", $"F{i}", 0x6F + i, i * fw, 0, fw, 0.85));
        keys.Add(K("PrtSc", "PrtSc", 0x2C, 13 * fw, 0, fw, 0.85));
        keys.Add(K("Ins", "Ins", 0x2D, 14 * fw, 0, fw, 0.85));
        keys.Add(K("Del", "Del", 0x2E, 15 * fw, 0, fw, 0.85));

        // Top nav strip above numpad (x = 15.35 .. 19.35)
        double npX = 15.35;
        keys.Add(K("Home", "Home", 0x24, npX, 0, 1, 0.85));
        keys.Add(K("End", "End", 0x23, npX + 1, 0, 1, 0.85));
        keys.Add(K("PgUp", "PgUp", 0x21, npX + 2, 0, 1, 0.85));
        keys.Add(K("PgDn", "PgDn", 0x22, npX + 3, 0, 1, 0.85));

        // Main QWERTY block with integrated laptop arrows
        AddMainAlphaBlock(keys, startY: 1.0, compactRightShift: true, laptopBottomRow: true);
        // Right arrow sits cleanly at x=15.0? Wait: npX starts at 15.35, let's adjust npX=16.25 so Right Arrow fits at x=15.0!
        // Let's rebuild top nav & numpad at npX = 16.25 with Right Arrow at x=15.0!
        keys.RemoveAll(k => k.Id is "Home" or "End" or "PgUp" or "PgDn");
        npX = 16.25;
        keys.Add(K("Home", "Home", 0x24, npX, 0, 1, 0.85));
        keys.Add(K("End", "End", 0x23, npX + 1, 0, 1, 0.85));
        keys.Add(K("PgUp", "PgUp", 0x21, npX + 2, 0, 1, 0.85));
        keys.Add(K("PgDn", "PgDn", 0x22, npX + 3, 0, 1, 0.85));

        // Right Arrow neatly adjacent to Down Arrow
        keys.Add(K("Right", "▶", 0x27, 15.0, 5.0, 1.0, 1.0));

        // Laptop Numpad (4 columns x 5 rows)
        keys.Add(K("NumLock", "Num", 0x90, npX, 1.0));
        keys.Add(K("NumDiv", "/", 0x6F, npX + 1, 1.0));
        keys.Add(K("NumMul", "*", 0x6A, npX + 2, 1.0));
        keys.Add(K("NumSub", "-", 0x6D, npX + 3, 1.0));

        keys.Add(K("Num7", "7", 0x67, npX, 2.0, sub: "Home"));
        keys.Add(K("Num8", "8", 0x68, npX + 1, 2.0, sub: "▲"));
        keys.Add(K("Num9", "9", 0x69, npX + 2, 2.0, sub: "PgUp"));
        keys.Add(K("NumAdd", "+", 0x6B, npX + 3, 2.0, 1.0, 2.0));

        keys.Add(K("Num4", "4", 0x64, npX, 3.0, sub: "◀"));
        keys.Add(K("Num5", "5", 0x65, npX + 1, 3.0));
        keys.Add(K("Num6", "6", 0x66, npX + 2, 3.0, sub: "▶"));

        keys.Add(K("Num1", "1", 0x61, npX, 4.0, sub: "End"));
        keys.Add(K("Num2", "2", 0x62, npX + 1, 4.0, sub: "▼"));
        keys.Add(K("Num3", "3", 0x63, npX + 2, 4.0, sub: "PgDn"));
        keys.Add(K("NumEnter", "Enter", 0x0D, npX + 3, 4.0, 1.0, 2.0, ext: true));

        keys.Add(K("Num0", "0", 0x60, npX, 5.0, 2.0, 1.0, sub: "Ins"));
        keys.Add(K("NumDot", ".", 0x6E, npX + 2, 5.0, sub: "Del"));

        return (keys, 20.25, 6.0);
    }

    // 2. Full Layout Numpad Versi PC (Desktop ANSI 104-Key)
    private static (List<KeyDefinition>, double, double) BuildPcFullNumpad()
    {
        var keys = new List<KeyDefinition>();

        // Function Row with authentic desktop gaps (Esc | F1-F4 | F5-F8 | F9-F12)
        keys.Add(K("Esc", "Esc", 0x1B, 0, 0));
        for (int i = 0; i < 4; i++) keys.Add(K($"F{i + 1}", $"F{i + 1}", 0x70 + i, 2.0 + i, 0));
        for (int i = 0; i < 4; i++) keys.Add(K($"F{i + 5}", $"F{i + 5}", 0x74 + i, 6.5 + i, 0));
        for (int i = 0; i < 4; i++) keys.Add(K($"F{i + 9}", $"F{i + 9}", 0x78 + i, 11.0 + i, 0));

        // Navigation Cluster Top (x = 15.35)
        double navX = 15.35;
        keys.Add(K("PrtSc", "PrtSc", 0x2C, navX, 0));
        keys.Add(K("ScrLk", "ScrLk", 0x91, navX + 1, 0));
        keys.Add(K("Pause", "Pause", 0x13, navX + 2, 0));

        // Main Alpha block starts at y = 1.3 (authentic gap below F-row)
        double mainY = 1.3;
        AddMainAlphaBlock(keys, startY: mainY, compactRightShift: false, laptopBottomRow: false);

        // Navigation Cluster (Ins/Home/PgUp, Del/End/PgDn)
        keys.Add(K("Ins", "Ins", 0x2D, navX, mainY));
        keys.Add(K("Home", "Home", 0x24, navX + 1, mainY));
        keys.Add(K("PgUp", "PgUp", 0x21, navX + 2, mainY));

        keys.Add(K("Del", "Del", 0x2E, navX, mainY + 1));
        keys.Add(K("End", "End", 0x23, navX + 1, mainY + 1));
        keys.Add(K("PgDn", "PgDn", 0x22, navX + 2, mainY + 1));

        // Inverted-T Dedicated Arrow Cluster
        keys.Add(K("Up", "▲", 0x26, navX + 1, mainY + 3));
        keys.Add(K("Left", "◀", 0x25, navX, mainY + 4));
        keys.Add(K("Down", "▼", 0x28, navX + 1, mainY + 4));
        keys.Add(K("Right", "▶", 0x27, navX + 2, mainY + 4));

        // Full Desktop Numpad Cluster (x = 18.7)
        double npX = 18.7;
        keys.Add(K("NumLock", "Num", 0x90, npX, mainY));
        keys.Add(K("NumDiv", "/", 0x6F, npX + 1, mainY));
        keys.Add(K("NumMul", "*", 0x6A, npX + 2, mainY));
        keys.Add(K("NumSub", "-", 0x6D, npX + 3, mainY));

        keys.Add(K("Num7", "7", 0x67, npX, mainY + 1, sub: "Home"));
        keys.Add(K("Num8", "8", 0x68, npX + 1, mainY + 1, sub: "▲"));
        keys.Add(K("Num9", "9", 0x69, npX + 2, mainY + 1, sub: "PgUp"));
        keys.Add(K("NumAdd", "+", 0x6B, npX + 3, mainY + 1, 1.0, 2.0));

        keys.Add(K("Num4", "4", 0x64, npX, mainY + 2, sub: "◀"));
        keys.Add(K("Num5", "5", 0x65, npX + 1, mainY + 2));
        keys.Add(K("Num6", "6", 0x66, npX + 2, mainY + 2, sub: "▶"));

        keys.Add(K("Num1", "1", 0x61, npX, mainY + 3, sub: "End"));
        keys.Add(K("Num2", "2", 0x62, npX + 1, mainY + 3, sub: "▼"));
        keys.Add(K("Num3", "3", 0x63, npX + 2, mainY + 3, sub: "PgDn"));
        keys.Add(K("NumEnter", "Enter", 0x0D, npX + 3, mainY + 3, 1.0, 2.0, ext: true));

        keys.Add(K("Num0", "0", 0x60, npX, mainY + 4, 2.0, 1.0, sub: "Ins"));
        keys.Add(K("NumDot", ".", 0x6E, npX + 2, mainY + 4, sub: "Del"));

        return (keys, 22.7, 6.3);
    }

    // 3. Layout Laptop Tanpa Numpad (Compact 75% / Ultrabook)
    private static (List<KeyDefinition>, double, double) BuildLaptopCompact()
    {
        var keys = new List<KeyDefinition>();

        // Compact Function Row (16 keys across 16.0u)
        keys.Add(K("Esc", "Esc", 0x1B, 0, 0, 1.0, 0.85));
        for (int i = 1; i <= 12; i++)
            keys.Add(K($"F{i}", $"F{i}", 0x6F + i, i, 0, 1.0, 0.85));
        keys.Add(K("PrtSc", "PrtSc", 0x2C, 13, 0, 1.0, 0.85));
        keys.Add(K("Ins", "Ins", 0x2D, 14, 0, 1.0, 0.85));
        keys.Add(K("Del", "Del", 0x2E, 15, 0, 1.0, 0.85));

        // Main alpha block with compact right shift & integrated arrows
        AddMainAlphaBlock(keys, startY: 1.0, compactRightShift: true, laptopBottomRow: true);

        // Right-edge compact laptop navigation column + Right arrow (x = 15.0)
        keys.Add(K("Home", "Home", 0x24, 15.0, 1.0));
        keys.Add(K("PgUp", "PgUp", 0x21, 15.0, 2.0));
        keys.Add(K("PgDn", "PgDn", 0x22, 15.0, 3.0));
        keys.Add(K("End", "End", 0x23, 15.0, 4.0));
        keys.Add(K("Right", "▶", 0x27, 15.0, 5.0));

        return (keys, 16.0, 6.0);
    }
}
