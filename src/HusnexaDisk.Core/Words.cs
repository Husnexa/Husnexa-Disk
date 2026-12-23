using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HusnexaDisk.Core;

/// <summary>
/// The words of the interface. English is the key and the fallback; other languages are JSON files
/// beside this class. A test makes sure that no sentence is missing in any of them.
/// </summary>
public static partial class Words
{
    public static readonly (string Code, string Name)[] Languages = [("en", "English"), ("ur", "اردو"), ("ar", "العربية"),
        ("es", "Español"), ("pt", "Português"), ("fr", "Français"), ("de", "Deutsch"), ("zh", "中文")];

    private static Dictionary<string, string>? _map;
    public static string Language { get; private set; } = "en";
    public static bool IsRtl => Language is "ur" or "ar";

    /// <summary>For written-out dates. All use the Gregorian calendar.</summary>
    public static CultureInfo DateCulture { get; private set; } = CultureInfo.CurrentCulture;

    public static void Use(string language)
    {
        if (!Languages.Any(l => l.Code == language)) language = "en";
        _map = language switch { "en" => null, "ur" or "ar" => Load(language).ToDictionary(p => p.Key, p => Sizes().Replace(p.Value, "\u202A\u200E$0\u200E\u202C")), _ => Load(language) };
        Language = language;
        DateCulture = language switch { "ur" => new CultureInfo("ur-PK"), "ar" => new CultureInfo("ar-EG"), "es" => new CultureInfo("es-ES"),
            "pt" => new CultureInfo("pt-BR"), "fr" => new CultureInfo("fr-FR"), "de" => new CultureInfo("de-DE"), "zh" => new CultureInfo("zh-CN"), _ => CultureInfo.CurrentCulture };
    }

    internal static Dictionary<string, string> Load(string language)
    {
        using var stream = typeof(Words).Assembly.GetManifestResourceStream($"HusnexaDisk.Core.Languages.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    /// <summary>Sizes written inside a sentence, such as "1 MB".</summary>
    [GeneratedRegex(@"\d+ [KMG]B")] private static partial Regex Sizes();

    /// <summary>Marks a text that is translated later, where it is shown.</summary>
    public static string Mark(string english) => english;

    public static string T(string english) => _map is not null && _map.TryGetValue(english, out string? s) ? s : english;

    public static string T(string english, params object?[] values)
    {
        object?[] shown = IsRtl ? Array.ConvertAll(values, v => (object?)Ltr(v?.ToString() ?? "")) : values;
        return string.Format(CultureInfo.CurrentCulture, T(english), shown);
    }

    /// <summary>Keeps paths, names and sizes in their own order inside a right-to-left sentence.</summary>
    public static string Ltr(string s) => IsRtl && s.Length > 0 && !s.Any(c => c is >= '\u0590' and <= '\u08FF') ? "\u202A\u200E" + s + "\u200E\u202C" : s;

    public static string Date(DateTime day) => day.ToString("D", DateCulture);

    internal static string Counted(long n, string noun)
    {
        string number = Format.Count(n);
        if (Language == "ar")
        {
            var (one, two, few, many, plain) = noun == "file"
                ? ("ملف واحد", "ملفان", "ملفات", "ملفًا", "ملف") : ("عنصر واحد", "عنصران", "عناصر", "عنصرًا", "عنصر");
            long rest = n % 100;
            return n == 1 ? one : n == 2 ? two : number + " " + (rest is >= 3 and <= 10 ? few : rest is >= 11 and <= 99 ? many : plain);
        }
        if (Language == "ur") return number + " " + (noun == "file" ? n == 1 ? "فائل" : "فائلیں" : n == 1 ? "چیز" : "چیزیں");
        bool file = noun == "file";
        switch (Language)
        {
            case "es": return number + (file ? n == 1 ? " archivo" : " archivos" : n == 1 ? " elemento" : " elementos");
            case "pt": return number + (file ? n == 1 ? " arquivo" : " arquivos" : n == 1 ? " item" : " itens");
            case "fr": return number + (file ? n < 2 ? " fichier" : " fichiers" : n < 2 ? " élément" : " éléments");
            case "de": return number + (file ? n == 1 ? " Datei" : " Dateien" : n == 1 ? " Element" : " Elemente");
            case "zh": return number + (file ? " 个文件" : " 个项目");
        }
        return number + " " + noun + (n == 1 ? "" : "s");
    }
}
