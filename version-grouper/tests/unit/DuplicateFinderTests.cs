using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.VersionGrouper;
using Xunit;

namespace VersionGrouper.Tests;

public class DuplicateFinderTests
{
    private static VideoFile Movie(string path, int minutes = 100, int year = 2010, string title = "Movie") => new()
    {
        Id = Guid.NewGuid(),
        Key = "movie:1",
        Title = title,
        Path = path,
        Year = year,
        Runtime = TimeSpan.FromMinutes(minutes)
    };

    private static VideoFile Episode(string path, int season, int episode, int? end = null) => new()
    {
        Id = Guid.NewGuid(),
        Key = "episode:1",
        Title = "Show",
        Path = path,
        IsEpisode = true,
        Season = season,
        Episode = episode,
        EpisodeEnd = end,
        Runtime = TimeSpan.FromMinutes(42)
    };

    private static string Warnings(params VideoFile[] files)
        => string.Join(',', Assert.Single(DuplicateFinder.Find(files)).Warnings);

    [Theory]
    [InlineData("/a/Fargo - ENG.avi", "/a/Fargo - ITA.avi")]
    [InlineData("/a/Movie.2010.720p.BluRay.x264.YIFY.mp4", "/b/Movie (2010) 1080p H265 AC3 5.1.mkv")]
    [InlineData("/a/Harry.Potter.Part.1.2010.mp4", "/b/Harry Potter part 1.avi")]
    public void VersionsAreSafe(string first, string second)
        => Assert.Empty(Warnings(Movie(first), Movie(second, 104)));

    [Theory]
    [InlineData("/a/Stalker.DVDRip.CD1-KG.avi", "/a/Stalker.DVDRip.CD2-KG.avi")]
    [InlineData("/a/Serpico [CD1][ENG].avi", "/a/Serpico [CD2][ENG].avi")]
    [InlineData("/a/La Dolce Vita Cd#2.avi", "/a/La Dolce Vita CD#1.avi")]
    [InlineData("/a/Il Nome Della Rosa 1.avi", "/a/Il nome della rosa - 2° tempo.avi")]
    [InlineData("/a/Guardians.mkv", "/a/Guardians Vol. 2.mkv")]
    public void PartsNeedReview(string first, string second)
        => Assert.Equal("parts", Warnings(Movie(first), Movie(second)));

    [Fact]
    public void PartsAlreadyJoinedByJellyfinAreAVersion()
        => Assert.Empty(Warnings(Movie("/a/Watchmen [CD1].avi") with { IsStacked = true }, Movie("/b/Watchmen.mkv")));

    [Fact]
    public void WrongYearNeedsReviewAndPointsAtTheFile()
    {
        var wrong = Movie("/a/Guardians of the Galaxy (2017).mkv", year: 2014);
        var group = Assert.Single(DuplicateFinder.Find([Movie("/a/Guardians of the Galaxy (2014).mkv", year: 2014), wrong]));
        Assert.Equal(["year"], group.Warnings);
        Assert.Equal(wrong.Id, Assert.Single(group.Members, m => m.Warnings.Count > 0).File.Id);
    }

    [Fact]
    public void NumbersInTheTitleAreNotYears()
        => Assert.Empty(Warnings(
            Movie("/a/Blade Runner 2049.mkv", year: 2017, title: "Blade Runner 2049"),
            Movie("/b/Blade.Runner.2049.2017.1080p.mkv", year: 2017, title: "Blade Runner 2049")));

    [Fact]
    public void ExtrasAndDifferentRuntimesNeedReview()
        => Assert.Equal("extra,runtime", Warnings(Movie("/a/Argonauts.mkv"), Movie("/a/Argonauts[TRAILER-Theatrical].mkv", 3)));

    [Fact]
    public void UnknownRuntimeNeedsReview()
        => Assert.Equal("runtimeUnknown", Warnings(Movie("/a/a.mkv"), Movie("/b/a.iso") with { Runtime = null }));

    [Fact]
    public void DifferentImdbIdsNeedReview()
        => Assert.Equal("idsDiffer", Warnings(Movie("/a/a.mkv") with { Imdb = "tt1" }, Movie("/b/a.mkv") with { Imdb = "tt2" }));

    [Theory]
    [InlineData("/a/Show.S01E02.720p.mkv", "/b/Show 1x02 Title.avi")]
    [InlineData("/a/Columbo s1 e2 [S].m4v", "/b/Two And A Half Men Season 01 Episode 02 - Title.avi")]
    [InlineData("/a/Jericho - 01x02 (HDTV).avi", "/b/Addams Family S1E02.mkv")]
    public void EpisodesWithMatchingNumbersAreSafe(string first, string second)
        => Assert.Empty(Warnings(Episode(first, 1, 2), Episode(second, 1, 2)));

    [Theory]
    [InlineData("/a/01.04.03- Conduit (01-10-1993).avi", "/a/01.05.04- The Jersey Devil (08-10-1993).avi")]
    [InlineData("/a/Yes Minister 1.1 - Open Government.avi", "/a/Yes Minister 1.6 - The Right To Know.avi")]
    [InlineData("/a/Show.S01E10.avi", "/a/Show.S01E12.avi")]
    public void EpisodesWithUnclearNumbersNeedReview(string first, string second)
        => Assert.Equal("numbers", Warnings(Episode(first, 1, 10), Episode(second, 1, 10)));

    [Fact]
    public void DoubleEpisodesMustHaveBothNumbers()
    {
        Assert.Empty(Warnings(Episode("/a/Show.S01E01E02.mkv", 1, 1, 2), Episode("/b/Show.S01E01-E02.mkv", 1, 1, 2)));
        Assert.Equal("numbers", Warnings(Episode("/a/Show.S01E01E02.mkv", 1, 1), Episode("/b/Show.S01E01.mkv", 1, 1)));
    }

    [Fact]
    public void GroupedVersionsAreNotProposedAgain()
    {
        var primary = Movie("/a/a.mkv");
        var version = Movie("/b/a.mkv") with { PrimaryId = primary.Id };
        Assert.Empty(DuplicateFinder.Find([primary, version]));
        Assert.Equal(2, Assert.Single(DuplicateFinder.Find([primary, version, Movie("/c/a.mkv")])).Members.Count);
    }

    [Fact]
    public void TranslationsHaveNoUnknownKeysAndKeepPlaceholders()
    {
        static Dictionary<string, string> Load(Stream stream) => JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        static string Placeholders(string text) => string.Join(',', Regex.Matches(text, @"\{\w+\}").Select(m => m.Value).Order());

        var assembly = typeof(DuplicateFinder).Assembly;
        var english = Load(assembly.GetManifestResourceStream("Web/i18n/en.json")!);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Web/i18n/", StringComparison.Ordinal)))
        {
            foreach (var (key, value) in Load(assembly.GetManifestResourceStream(name)!))
            {
                // Other languages may need plural forms English lacks (.few, .many).
                var reference = english.GetValueOrDefault(key) ?? english.GetValueOrDefault(Regex.Replace(key, @"\.(zero|two|few|many)$", ".other"));
                Assert.True(reference is not null, $"{name}: unknown key {key}");
                Assert.Equal(Placeholders(reference), Placeholders(value));
            }
        }
    }
}
