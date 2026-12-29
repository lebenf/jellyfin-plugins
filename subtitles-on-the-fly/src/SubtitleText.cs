using System.Text;
using MediaBrowser.Controller.Subtitles;

namespace Jellyfin.Plugin.SubtitlesOnTheFly;

/// <summary>Helpers for subtitle files.</summary>
internal static class SubtitleText
{
    /// <summary>Decodes a subtitle as Unicode, or as Latin-1 when it is not valid UTF-8.</summary>
    public static string Decode(byte[] content)
    {
        try
        {
            using var reader = new StreamReader(
                new MemoryStream(content),
                new UTF8Encoding(false, throwOnInvalidBytes: true),
                detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(content);
        }
    }

    /// <summary>Builds an unused path that follows Jellyfin's naming (name.lang[.forced][.sdh].ext).</summary>
    public static string GetSavePath(string folder, string videoPath, SubtitleResponse subtitle, Func<string, bool> exists)
    {
        // Language and format come from a third party: never let them leave the folder.
        var language = Sanitize(subtitle.Language);
        var format = Sanitize(subtitle.Format);
        var name = Path.GetFileNameWithoutExtension(videoPath) + "." + language
            + (subtitle.IsForced ? ".forced" : string.Empty)
            + (subtitle.IsHearingImpaired ? ".sdh" : string.Empty);

        var path = Path.Combine(folder, $"{name}.{format}");
        for (var counter = 0; exists(path); counter++)
        {
            path = Path.Combine(folder, $"{name}.{counter}.{format}");
        }

        return path;
    }

    private static string Sanitize(string value)
    {
        var clean = value.ToLowerInvariant();
        return clean.Length > 0 && clean.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? clean
            : throw new ArgumentException($"Unexpected subtitle language or format: '{value}'");
    }
}
