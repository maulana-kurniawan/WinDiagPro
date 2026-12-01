using System.Globalization;

namespace WinDiagPro.Services;

public enum AppLanguage
{
    English,
    Indonesian
}

public interface ILocalizablePage
{
    void ApplyLocalization();
}

/// <summary>
/// Lightweight bilingual (English / Indonesian) localization service with persistent user preference
/// and instant live UI refresh across all pages without resetting active diagnostic tests.
/// </summary>
public static class Loc
{
    private static readonly string PrefPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WinDiagPro",
        "language.txt");

    public static AppLanguage CurrentLanguage { get; private set; }
    public static bool IsIndonesian => CurrentLanguage == AppLanguage.Indonesian;

    public static event Action? LanguageChanged;

    static Loc()
    {
        CurrentLanguage = LoadInitialLanguage();
    }

    private static AppLanguage LoadInitialLanguage()
    {
        try
        {
            if (File.Exists(PrefPath))
            {
                string saved = File.ReadAllText(PrefPath).Trim().ToLowerInvariant();
                if (saved == "id") return AppLanguage.Indonesian;
                if (saved == "en") return AppLanguage.English;
            }
        }
        catch { }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("id", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Indonesian
            : AppLanguage.English;
    }

    public static void SetLanguage(AppLanguage language)
    {
        if (CurrentLanguage == language) return;
        CurrentLanguage = language;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefPath)!);
            File.WriteAllText(PrefPath, language == AppLanguage.Indonesian ? "id" : "en");
        }
        catch { }

        LanguageChanged?.Invoke();
    }

    public static void ToggleLanguage()
    {
        SetLanguage(IsIndonesian ? AppLanguage.English : AppLanguage.Indonesian);
    }

    /// <summary>Returns the localized string matching the active language (English or Indonesian).</summary>
    public static string T(string en, string id) => IsIndonesian ? id : en;
}
