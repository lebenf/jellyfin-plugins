using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>
/// Finds copies of the same title and decides which groups are safe to merge.
/// Metadata alone is not enough: a wrong match gives two different videos the same id.
/// File names and running times must agree with it, otherwise a person has to decide.
/// Warnings are the suffix of the "warning." keys in the i18n files.
/// </summary>
internal static partial class DuplicateFinder
{
    /// <summary>Editions and frame rates change the running time a little; parts and extras a lot.</summary>
    private const double RuntimeTolerance = 0.15;

    /// <summary>Finds the groups with at least two files that are not grouped yet.</summary>
    public static List<VersionGroup> Find(IEnumerable<VideoFile> files)
        => files
            .Where(f => f.Key is not null)
            .GroupBy(f => f.Key!, StringComparer.Ordinal)
            .Select(g => (g.Key, Files: WithoutGroupedVersions(g.ToList())))
            .Where(g => g.Files.Count > 1)
            .Select(g => Check(g.Key, g.Files))
            .OrderBy(g => g.Members[0].File.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Members[0].File.Season)
            .ThenBy(g => g.Members[0].File.Episode)
            .ToList();

    /// <summary>A version that already sits behind another file of the group is represented by it.</summary>
    private static List<VideoFile> WithoutGroupedVersions(List<VideoFile> files)
    {
        var ids = files.Select(f => f.Id).ToHashSet();
        return files.Where(f => f.PrimaryId is not { } primary || !ids.Contains(primary)).ToList();
    }

    private static VersionGroup Check(string key, List<VideoFile> files)
    {
        var members = files
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Select(f => new GroupMember(f, CheckFile(f)))
            .ToList();
        var warnings = members.SelectMany(m => m.Warnings).ToHashSet(StringComparer.Ordinal);

        if (files.Select(GetPartNumber).Distinct().Count() > 1)
        {
            warnings.Add("parts");
        }

        var runtimes = files.Select(f => f.Runtime).OfType<TimeSpan>().Where(r => r > TimeSpan.Zero).ToList();
        if (runtimes.Count < files.Count)
        {
            warnings.Add("runtimeUnknown");
        }

        if (runtimes.Count > 1 && runtimes.Min() < runtimes.Max() * (1 - RuntimeTolerance))
        {
            warnings.Add("runtime");
        }

        if (files.Select(f => f.Imdb).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
        {
            warnings.Add("idsDiffer");
        }

        if (files.Count(f => f.HasLocalVersions) > 1)
        {
            warnings.Add("nestedVersions");
        }

        return new VersionGroup(key, members, warnings.Order(StringComparer.Ordinal).ToList());
    }

    private static List<string> CheckFile(VideoFile file)
    {
        var warnings = new List<string>();
        var name = Path.GetFileName(file.Path);
        if (ExtraPattern().IsMatch(name))
        {
            warnings.Add("extra");
        }

        if (file.IsEpisode)
        {
            if (!HasExpectedNumbers(file, name))
            {
                warnings.Add("numbers");
            }
        }
        else if (!HasExpectedYear(file, name))
        {
            warnings.Add("year");
        }

        return warnings;
    }

    /// <summary>The numbers written in the file name must be the ones Jellyfin understood.</summary>
    private static bool HasExpectedNumbers(VideoFile file, string name)
    {
        var match = EpisodePattern().Match(name);
        return match.Success
            && Number(match.Groups["season"]) == file.Season
            && Number(match.Groups["episode"]) == file.Episode
            && (Number(match.Groups["end"]) ?? file.Episode) == (file.EpisodeEnd ?? file.Episode);
    }

    /// <summary>If the file name has a year, it must be the year of the movie it was matched to.</summary>
    private static bool HasExpectedYear(VideoFile file, string name)
    {
        // Ignore numbers that belong to the title, as in "Blade Runner 2049".
        var years = YearPattern().Matches(name)
            .Select(m => m.Value)
            .Where(y => !file.Title.Contains(y, StringComparison.Ordinal))
            .Select(y => int.Parse(y, CultureInfo.InvariantCulture))
            .ToList();
        return file.Year is not { } year || years.Count == 0 || years.Any(y => Math.Abs(y - year) <= 1);
    }

    private static int? GetPartNumber(VideoFile file)
        => file.IsStacked ? null : Number(PartPattern().Match(Path.GetFileName(file.Path)).Groups["part"]);

    private static int? Number(Group group)
        => group.Success ? int.Parse(group.ValueSpan, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"(?<![a-z])s(eason|erie|tagione)?[ ._-]*(?<season>\d{1,2})[ ._-]*(x|e|ep|episode|episodio)[ ._-]*(?<episode>\d{1,3})([ ._]*-?[ ._]*e(?<end>\d{1,3}))?(?!\d)|(?<!\d)(?<season>\d{1,2})x(?<episode>\d{2,3})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex EpisodePattern();

    [GeneratedRegex(@"(?<![a-z])(cd|disc|disk|part|parte|pt|vol|volume)[ ._#-]*(?<part>\d{1,2})(?!\d)|(?<part>\d)[°º^]?[ ._]*tempo", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex PartPattern();

    [GeneratedRegex(@"[\[(._ -](trailer|featurettes?|sample|deleted[ ._]scenes?|making[ ._]of|bonus|extras?)(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraPattern();

    [GeneratedRegex(@"(?<!\d)(19|20)\d\d(?![\dpi])")]
    private static partial Regex YearPattern();
}
