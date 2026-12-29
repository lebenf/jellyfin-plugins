using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SubtitlesOnTheFly;

/// <summary>Reads the client files embedded in the assembly.</summary>
internal static partial class WebResources
{
    private const string FallbackLanguage = "en";

    public static Stream? Open(string name)
        => typeof(WebResources).Assembly.GetManifestResourceStream("Web/" + name);

    /// <summary>
    /// Gets the strings for a language. Missing keys fall back from the regional
    /// variant (pt-BR) to the base language (pt) and finally to English.
    /// </summary>
    public static Dictionary<string, string> GetStrings(string language)
    {
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        Merge(strings, FallbackLanguage);

        if (LanguageTag().IsMatch(language))
        {
            var parts = language.Split('-', 2);
            var baseLanguage = parts[0].ToLowerInvariant();
            Merge(strings, baseLanguage);
            if (parts.Length == 2)
            {
                Merge(strings, baseLanguage + "-" + parts[1].ToUpperInvariant());
            }
        }

        return strings;
    }

    private static void Merge(Dictionary<string, string> target, string language)
    {
        using var stream = Open($"i18n/{language}.json");
        if (stream is null)
        {
            return;
        }

        foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!)
        {
            target[key] = value;
        }
    }

    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})?$")]
    private static partial Regex LanguageTag();
}
