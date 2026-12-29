namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>What the finder needs to know about a video in the library.</summary>
public record VideoFile
{
    /// <summary>Gets the item id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the identity shared by all copies of the same title, or null if unknown.</summary>
    public required string? Key { get; init; }

    /// <summary>Gets the title to show.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the file path.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the production year.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the IMDb id (movies only).</summary>
    public string? Imdb { get; init; }

    /// <summary>Gets a value indicating whether this is an episode.</summary>
    public bool IsEpisode { get; init; }

    /// <summary>Gets the season number.</summary>
    public int? Season { get; init; }

    /// <summary>Gets the episode number.</summary>
    public int? Episode { get; init; }

    /// <summary>Gets the last episode number, for files with several episodes.</summary>
    public int? EpisodeEnd { get; init; }

    /// <summary>Gets the running time, including every part of a multi-part video.</summary>
    public TimeSpan? Runtime { get; init; }

    /// <summary>Gets the video height.</summary>
    public int? Height { get; init; }

    /// <summary>Gets a value indicating whether Jellyfin already joined the parts (CD1, CD2) of this video.</summary>
    public bool IsStacked { get; init; }

    /// <summary>Gets a value indicating whether Jellyfin found other versions in the same folder.</summary>
    public bool HasLocalVersions { get; init; }

    /// <summary>Gets the version this one is already grouped under.</summary>
    public Guid? PrimaryId { get; init; }
}

/// <summary>A file in a group.</summary>
/// <param name="File">The file.</param>
/// <param name="Warnings">Why this file looks out of place.</param>
public record GroupMember(VideoFile File, IReadOnlyList<string> Warnings);

/// <summary>Files that seem to be the same title.</summary>
/// <param name="Key">The shared identity.</param>
/// <param name="Members">The files.</param>
/// <param name="Warnings">Every reason to have a person look at it. Empty means safe.</param>
public record VersionGroup(string Key, IReadOnlyList<GroupMember> Members, IReadOnlyList<string> Warnings)
{
    /// <summary>Gets a value indicating whether the group can be merged without asking.</summary>
    public bool IsSafe => Warnings.Count == 0;
}
