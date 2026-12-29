namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>What the plugin remembers between restarts, stored as JSON.</summary>
public class State
{
    /// <summary>Gets or sets a value indicating whether safe groups are merged after each scan.</summary>
    public bool AutoMerge { get; set; }

    /// <summary>Gets or sets, for each group key, the files the user does not want merged.</summary>
    public Dictionary<string, HashSet<Guid>> Ignored { get; set; } = [];

    /// <summary>Gets or sets the merges made by this plugin.</summary>
    public List<MergeRecord> Merges { get; set; } = [];
}

/// <summary>A merge that can be undone.</summary>
/// <param name="Id">The record id.</param>
/// <param name="Key">The group key.</param>
/// <param name="Title">The title at the time of the merge.</param>
/// <param name="PrimaryId">The version shown first.</param>
/// <param name="VersionIds">The versions placed behind it.</param>
/// <param name="Automatic">Whether it happened after a scan.</param>
/// <param name="Date">When it happened (UTC).</param>
public record MergeRecord(Guid Id, string Key, string Title, Guid PrimaryId, List<Guid> VersionIds, bool Automatic, DateTime Date);
