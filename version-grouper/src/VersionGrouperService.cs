using System.Globalization;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>Finds, merges and splits versions. Never touches the files themselves.</summary>
public class VersionGrouperService
{
    private static readonly string[] _movieProviders = ["Tmdb", "Imdb"];
    private static readonly string[] _seriesProviders = ["Tvdb", "Tmdb", "Imdb"];
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<VersionGrouperService> _logger;
    private readonly string _statePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly State _state;

    /// <summary>Initializes a new instance of the <see cref="VersionGrouperService"/> class.</summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="applicationPaths">The application paths.</param>
    /// <param name="logger">The logger.</param>
    public VersionGrouperService(ILibraryManager libraryManager, IApplicationPaths applicationPaths, ILogger<VersionGrouperService> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
        _statePath = Path.Combine(applicationPaths.PluginConfigurationsPath, "Jellyfin.Plugin.VersionGrouper.json");
        _state = File.Exists(_statePath)
            ? JsonSerializer.Deserialize<State>(File.ReadAllText(_statePath)) ?? new State()
            : new State();
    }

    /// <summary>Gets a value indicating whether safe groups are merged after each scan.</summary>
    public bool AutoMerge => _state.AutoMerge;

    /// <summary>Turns automatic merging on or off.</summary>
    /// <param name="enabled">The new value.</param>
    /// <returns>A task.</returns>
    public Task SetAutoMergeAsync(bool enabled) => LockedAsync(() =>
    {
        _state.AutoMerge = enabled;
        Save();
        return Task.FromResult(true);
    });

    /// <summary>Gets everything the page shows. Changes nothing.</summary>
    /// <returns>The overview.</returns>
    public Task<Overview> GetOverviewAsync() => LockedAsync(() =>
    {
        var groups = FindGroups();
        return Task.FromResult(new Overview(
            _state.AutoMerge,
            groups.Where(g => !IsIgnored(g)).Select(g => ToDto(g)).ToList(),
            groups.Where(IsIgnored).Select(g => ToDto(g)).ToList(),
            _state.Merges.Select(ToDto).OfType<MergeDto>().OrderByDescending(m => m.Date).ToList()));
    });

    /// <summary>Merges some or all files of a group.</summary>
    /// <param name="key">The group key.</param>
    /// <param name="ids">The files to merge.</param>
    /// <returns>False if the group changed in the meantime or cannot be merged.</returns>
    public Task<bool> MergeAsync(string key, IReadOnlyCollection<Guid> ids) => LockedAsync(async () =>
    {
        var group = FindGroups().Find(g => g.Key == key);
        var files = group?.Members.Select(m => m.File).Where(f => ids.Contains(f.Id)).ToList();
        if (files is null || files.Count < 2 || files.Count != ids.Count || files.Count(f => f.HasLocalVersions) > 1)
        {
            return false;
        }

        await MergeAsync(key, files, false).ConfigureAwait(false);
        Save();
        return true;
    });

    /// <summary>Merges every group without warnings.</summary>
    /// <param name="automatic">Whether this runs after a scan rather than on request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of merged groups.</returns>
    public Task<int> MergeSafeAsync(bool automatic, CancellationToken cancellationToken) => LockedAsync(async () =>
    {
        var count = 0;
        try
        {
            foreach (var group in FindGroups().Where(g => g.IsSafe && !IsIgnored(g)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await MergeAsync(group.Key, group.Members.Select(m => m.File).ToList(), automatic).ConfigureAwait(false);
                count++;
            }
        }
        finally
        {
            // Keep the records of what was done even if we were interrupted, so it can be undone.
            if (count > 0)
            {
                Save();
            }
        }

        _logger.LogInformation("Merged {Count} groups of versions", count);
        return count;
    });

    /// <summary>Hides a group from the proposals, or shows it again.</summary>
    /// <param name="key">The group key.</param>
    /// <param name="ignored">Whether to ignore it.</param>
    /// <returns>False if there is no such group.</returns>
    public Task<bool> SetIgnoredAsync(string key, bool ignored) => LockedAsync(() =>
    {
        if (!ignored)
        {
            var removed = _state.Ignored.Remove(key);
            Save();
            return Task.FromResult(removed);
        }

        var group = FindGroups().Find(g => g.Key == key);
        if (group is null)
        {
            return Task.FromResult(false);
        }

        Ignore(key, group.Members.Select(m => m.File.Id));
        Save();
        return Task.FromResult(true);
    });

    /// <summary>Undoes one merge and remembers not to propose it again.</summary>
    /// <param name="mergeId">The merge record id.</param>
    /// <returns>False if there is no such merge.</returns>
    public Task<bool> UndoAsync(Guid mergeId) => LockedAsync(async () =>
    {
        var record = _state.Merges.Find(m => m.Id == mergeId);
        if (record is null)
        {
            return false;
        }

        foreach (var version in record.VersionIds.Select(id => _libraryManager.GetItemById<Video>(id)).OfType<Video>())
        {
            // The primary may have changed since: Jellyfin promotes another version when its file is deleted.
            if (version.PrimaryVersionId is not { } primaryId)
            {
                continue;
            }

            if (_libraryManager.GetItemById<Video>(primaryId) is { } primary)
            {
                primary.LinkedAlternateVersions = primary.LinkedAlternateVersions.Where(l => l.ItemId != version.Id).ToArray();
                await SaveItemAsync(primary).ConfigureAwait(false);
            }

            version.SetPrimaryVersionId(null);
            await SaveItemAsync(version).ConfigureAwait(false);
        }

        Ignore(record.Key, record.VersionIds.Append(record.PrimaryId));
        _state.Merges.Remove(record);
        Save();
        _logger.LogInformation("Split the versions of {Title}", record.Title);
        return true;
    });

    /// <summary>Saves to the database only: MetadataEdit would also rewrite .nfo files next to the media.</summary>
    private static Task SaveItemAsync(Video video)
        => video.UpdateToRepositoryAsync(ItemUpdateType.MetadataImport, CancellationToken.None);

    /// <summary>Same steps as Jellyfin's own MergeVersions endpoint.</summary>
    private async Task MergeAsync(string key, IReadOnlyList<VideoFile> files, bool automatic)
    {
        // Keep an existing primary in place; otherwise the best picture comes first.
        var videos = files
            .OrderByDescending(f => f.HasLocalVersions)
            .ThenByDescending(f => f.Height ?? 0)
            .Select(f => _libraryManager.GetItemById<Video>(f.Id))
            .OfType<Video>()
            .ToList();
        if (videos.Count < 2)
        {
            return;
        }

        var primary = videos[0];
        var links = primary.LinkedAlternateVersions.ToList();
        void Link(Guid id)
        {
            if (links.TrueForAll(l => l.ItemId != id))
            {
                links.Add(new LinkedChild { ItemId = id, Type = LinkedChildType.LinkedAlternateVersion });
            }
        }

        foreach (var version in videos.Skip(1))
        {
            foreach (var nested in version.LinkedAlternateVersions.Select(l => l.ItemId).OfType<Guid>())
            {
                Link(nested);
                if (_libraryManager.GetItemById<Video>(nested) is { } nestedVideo)
                {
                    nestedVideo.SetPrimaryVersionId(primary.Id);
                    await SaveItemAsync(nestedVideo).ConfigureAwait(false);
                }
            }

            version.LinkedAlternateVersions = [];
            version.SetPrimaryVersionId(primary.Id);
            await SaveItemAsync(version).ConfigureAwait(false);

            // Playlists and collections must point to the version that stays visible.
            await _libraryManager.RerouteLinkedChildReferencesAsync(version.Id, primary.Id).ConfigureAwait(false);
            Link(version.Id);
        }

        primary.LinkedAlternateVersions = links.ToArray();
        await SaveItemAsync(primary).ConfigureAwait(false);

        var title = files[0].Title;
        _state.Merges.Add(new MergeRecord(
            Guid.NewGuid(),
            key,
            title,
            primary.Id,
            videos.Skip(1).Select(v => v.Id).ToList(),
            automatic,
            DateTime.UtcNow));
        _logger.LogInformation("Merged {Count} versions of {Title}", videos.Count, title);
    }

    private List<VersionGroup> FindGroups()
    {
        var libraries = _libraryManager.GetVirtualFolders()
            .SelectMany(f => f.Locations.Select(path => (Path: path.TrimEnd('/', '\\') + Path.DirectorySeparatorChar, f.ItemId)))
            .ToList();
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true
        });

        var files = items.OfType<Video>()
            .Where(v => !string.IsNullOrEmpty(v.Path))
            .Select(v => ToFile(v, libraries.Find(l => v.Path.StartsWith(l.Path, StringComparison.Ordinal)).ItemId));
        return DuplicateFinder.Find(files)
            .Select(g => _state.Ignored.TryGetValue(g.Key, out var ignored) && g.Members.Any(m => ignored.Contains(m.File.Id)) && !IsIgnored(g)
                // A new file joined a group the user had rejected: ask again, never merge by itself.
                ? g with { Warnings = [.. g.Warnings, "previouslyIgnored"] }
                : g)
            .ToList();
    }

    private VideoFile ToFile(Video video, string? library)
    {
        var parts = video.AdditionalParts.Length > 0 ? video.GetAdditionalParts().ToList() : [];
        var ticks = parts.Aggregate(video.RunTimeTicks, (sum, part) => sum + part.RunTimeTicks);
        var episode = video as Episode;
        return new VideoFile
        {
            Id = video.Id,
            Key = library is null ? null : GetKey(video) is { } key ? library + ":" + key : null,
            Title = episode is null ? video.Name : episode.SeriesName ?? video.Name,
            Path = video.Path,
            Year = video.ProductionYear,
            Imdb = episode is null ? GetProviderId(video, "Imdb") : null,
            IsEpisode = episode is not null,
            Season = episode?.ParentIndexNumber,
            Episode = episode?.IndexNumber,
            EpisodeEnd = episode?.IndexNumberEnd,
            Runtime = ticks is { } t ? TimeSpan.FromTicks(t) : null,
            Height = video.Height > 0 ? video.Height : null,
            IsStacked = parts.Count > 0,
            HasLocalVersions = video.LocalAlternateVersions.Length > 0,
            PrimaryId = video.PrimaryVersionId
        };
    }

    /// <summary>Copies in different libraries are left apart: users may not see both.</summary>
    private static string? GetKey(Video video)
    {
        if (video is Movie)
        {
            return GetIdentity(video, _movieProviders) is { } movie ? "movie:" + movie : null;
        }

        // Without season and episode numbers there is nothing reliable to compare.
        if (video is not Episode { ParentIndexNumber: { } season, IndexNumber: { } number } episode)
        {
            return null;
        }

        var series = episode.Series is { } s ? GetIdentity(s, _seriesProviders) ?? s.Id.ToString("N") : null;
        return series is null
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"episode:{series}:{season}:{number}:{episode.IndexNumberEnd}");
    }

    private static string? GetIdentity(BaseItem item, string[] providers)
        => providers.Select(p => GetProviderId(item, p) is { } id ? p + "-" + id : null).FirstOrDefault(id => id is not null);

    private static string? GetProviderId(BaseItem item, string provider)
        => item.ProviderIds.TryGetValue(provider, out var id) && !string.IsNullOrWhiteSpace(id) ? id : null;

    private bool IsIgnored(VersionGroup group)
        => _state.Ignored.TryGetValue(group.Key, out var ignored) && group.Members.All(m => ignored.Contains(m.File.Id));

    private void Ignore(string key, IEnumerable<Guid> ids)
    {
        if (!_state.Ignored.TryGetValue(key, out var ignored))
        {
            _state.Ignored[key] = ignored = [];
        }

        ignored.UnionWith(ids);
    }

    private static GroupDto ToDto(VersionGroup group)
    {
        var first = group.Members[0].File;
        return new GroupDto(
            group.Key,
            first.Title,
            first.IsEpisode ? null : first.Year,
            first.Season,
            first.Episode,
            group.Warnings,
            group.Members.Count(m => m.File.HasLocalVersions) <= 1,
            group.Members.Select(m => new FileDto(m.File.Id, m.File.Path, (int?)m.File.Runtime?.TotalMinutes, m.File.Height, m.Warnings)).ToList());
    }

    private MergeDto? ToDto(MergeRecord record)
    {
        // Hide records whose versions were split in Jellyfin itself, or whose files are gone.
        var versions = record.VersionIds
            .Select(id => _libraryManager.GetItemById<Video>(id))
            .OfType<Video>()
            .Where(v => v.PrimaryVersionId.HasValue)
            .ToList();
        if (versions.Count == 0)
        {
            return null;
        }

        var primary = _libraryManager.GetItemById<Video>(versions[0].PrimaryVersionId!.Value);
        var episode = versions[0] as Episode;
        return new MergeDto(
            record.Id,
            record.Title,
            episode is null ? versions[0].ProductionYear : null,
            episode?.ParentIndexNumber,
            episode?.IndexNumber,
            record.Automatic,
            record.Date,
            versions.Prepend(primary).OfType<Video>().Select(v => v.Path).ToList());
    }

    private void Save()
    {
        // Write to a temporary file first, so a crash cannot leave half a file behind.
        var temporary = _statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_state, _jsonOptions));
        File.Move(temporary, _statePath, true);
    }

    private async Task<T> LockedAsync<T>(Func<Task<T>> action)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }
}
