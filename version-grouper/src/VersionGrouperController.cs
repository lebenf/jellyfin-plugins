using Jellyfin.Plugin.Shared;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>A file shown on the page.</summary>
/// <param name="Id">The item id.</param>
/// <param name="Path">The path.</param>
/// <param name="Minutes">The running time.</param>
/// <param name="Height">The video height.</param>
/// <param name="Warnings">Why it looks out of place.</param>
public record FileDto(Guid Id, string Path, int? Minutes, int? Height, IReadOnlyList<string> Warnings);

/// <summary>A proposed group.</summary>
/// <param name="Key">The group key.</param>
/// <param name="Title">The movie or series title.</param>
/// <param name="Year">The year (movies).</param>
/// <param name="Season">The season (episodes).</param>
/// <param name="Episode">The episode (episodes).</param>
/// <param name="Warnings">Why it needs a review. Empty means safe.</param>
/// <param name="CanMerge">Whether all its files can be merged together.</param>
/// <param name="Files">The files.</param>
public record GroupDto(string Key, string Title, int? Year, int? Season, int? Episode, IReadOnlyList<string> Warnings, bool CanMerge, IReadOnlyList<FileDto> Files);

/// <summary>A merge that can be undone.</summary>
/// <param name="Id">The record id.</param>
/// <param name="Title">The movie or series title.</param>
/// <param name="Year">The year (movies).</param>
/// <param name="Season">The season (episodes).</param>
/// <param name="Episode">The episode (episodes).</param>
/// <param name="Automatic">Whether it happened after a scan.</param>
/// <param name="Date">When it happened.</param>
/// <param name="Paths">The files, main version first.</param>
public record MergeDto(Guid Id, string Title, int? Year, int? Season, int? Episode, bool Automatic, DateTime Date, IReadOnlyList<string> Paths);

/// <summary>Everything the page shows.</summary>
/// <param name="AutoMerge">Whether safe groups are merged after each scan.</param>
/// <param name="Groups">The proposals.</param>
/// <param name="Ignored">The proposals the user rejected.</param>
/// <param name="Merges">The merges made by this plugin.</param>
public record Overview(bool AutoMerge, IReadOnlyList<GroupDto> Groups, IReadOnlyList<GroupDto> Ignored, IReadOnlyList<MergeDto> Merges);

/// <summary>A request to merge files.</summary>
/// <param name="Key">The group key.</param>
/// <param name="Ids">The files to merge.</param>
public record MergeRequest(string Key, IReadOnlyList<Guid> Ids);

/// <summary>A request to ignore a group, or to stop ignoring it.</summary>
/// <param name="Key">The group key.</param>
/// <param name="Ignored">Whether to ignore it.</param>
public record IgnoreRequest(string Key, bool Ignored);

/// <summary>A request to change the settings.</summary>
/// <param name="AutoMerge">Whether to merge safe groups after each scan.</param>
public record SettingsRequest(bool AutoMerge);

/// <summary>The API behind the plugin page. Administrators only.</summary>
[ApiController]
[Route("VersionGrouper")]
[Authorize(Policy = Policies.RequiresElevation)]
public class VersionGrouperController(VersionGrouperService service) : ControllerBase
{
    /// <summary>Gets the proposals and past merges.</summary>
    /// <returns>The overview.</returns>
    [HttpGet]
    public Task<Overview> GetOverview() => service.GetOverviewAsync();

    /// <summary>Gets the interface strings.</summary>
    /// <param name="language">A language tag such as it or pt-BR.</param>
    /// <returns>The strings.</returns>
    [HttpGet("Strings/{language}")]
    public ActionResult<Dictionary<string, string>> GetStrings([FromRoute] string language) => WebResources.GetStrings(language);

    /// <summary>Merges files of a group.</summary>
    /// <param name="request">The request.</param>
    /// <returns>No content, or a conflict if the library changed in the meantime.</returns>
    [HttpPost("Merge")]
    public async Task<ActionResult> Merge([FromBody] MergeRequest request)
        => await service.MergeAsync(request.Key, request.Ids.Distinct().ToList()).ConfigureAwait(false) ? NoContent() : Conflict();

    /// <summary>Merges every safe group.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of merged groups.</returns>
    [HttpPost("MergeSafe")]
    public Task<int> MergeSafe(CancellationToken cancellationToken) => service.MergeSafeAsync(false, cancellationToken);

    /// <summary>Ignores a group, or stops ignoring it.</summary>
    /// <param name="request">The request.</param>
    /// <returns>No content.</returns>
    [HttpPost("Ignore")]
    public async Task<ActionResult> Ignore([FromBody] IgnoreRequest request)
        => await service.SetIgnoredAsync(request.Key, request.Ignored).ConfigureAwait(false) ? NoContent() : Conflict();

    /// <summary>Undoes a merge.</summary>
    /// <param name="id">The merge id.</param>
    /// <returns>No content.</returns>
    [HttpPost("Undo/{id}")]
    public async Task<ActionResult> Undo([FromRoute] Guid id)
        => await service.UndoAsync(id).ConfigureAwait(false) ? NoContent() : Conflict();

    /// <summary>Changes the settings.</summary>
    /// <param name="request">The settings.</param>
    /// <returns>No content.</returns>
    [HttpPost("Settings")]
    public async Task<ActionResult> SetSettings([FromBody] SettingsRequest request)
    {
        await service.SetAutoMergeAsync(request.AutoMerge).ConfigureAwait(false);
        return NoContent();
    }
}
