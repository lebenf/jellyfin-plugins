using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using Jellyfin.Plugin.Shared;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.IO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SubtitlesOnTheFly;

/// <summary>A subtitle chosen in the player.</summary>
/// <param name="SubtitleId">The id returned by Jellyfin's remote subtitle search.</param>
public record DownloadRequest([Required] string SubtitleId);

/// <summary>A downloaded subtitle, ready to be shown.</summary>
/// <param name="Format">The subtitle format, e.g. srt.</param>
/// <param name="Text">The subtitle file contents.</param>
/// <param name="Saved">Whether the subtitle was also saved on the server.</param>
public record DownloadResult(string Format, string Text, bool Saved);

/// <summary>An error the client can translate.</summary>
/// <param name="Code">Suffix of the "error." key in the i18n files.</param>
public record DownloadError(string Code);

/// <summary>Serves the client files and downloads subtitles for the player.</summary>
[ApiController]
[Route("SubtitlesOnTheFly")]
public class SubtitlesOnTheFlyController(
    ILibraryManager libraryManager,
    ISubtitleManager subtitleManager,
    IProviderManager providerManager,
    IFileSystem fileSystem,
    ILogger<SubtitlesOnTheFlyController> logger) : ControllerBase
{
    private static readonly Dictionary<string, string> _webFiles = new(StringComparer.Ordinal)
    {
        ["core.js"] = "text/javascript; charset=utf-8",
        ["client.js"] = "text/javascript; charset=utf-8",
        ["client.css"] = "text/css; charset=utf-8"
    };

    /// <summary>Gets a client file. Anonymous because script tags cannot authenticate.</summary>
    /// <param name="name">The file name.</param>
    /// <returns>The file.</returns>
    [HttpGet("Web/{name}")]
    [AllowAnonymous]
    public ActionResult GetWebFile([FromRoute] string name)
        => _webFiles.TryGetValue(name, out var contentType) && WebResources.Open(name) is { } stream
            ? File(stream, contentType)
            : NotFound();

    /// <summary>Gets the interface strings, with English for anything untranslated.</summary>
    /// <param name="language">A language tag such as it or pt-BR.</param>
    /// <returns>The strings.</returns>
    [HttpGet("Strings/{language}")]
    [AllowAnonymous]
    public ActionResult<Dictionary<string, string>> GetStrings([FromRoute] string language)
        => WebResources.GetStrings(language);

    /// <summary>
    /// Downloads a subtitle once, saves it and returns its text. Unlike Jellyfin's own endpoint
    /// it reports failures, and showing the result does not use up a second download.
    /// </summary>
    /// <param name="itemId">The video id.</param>
    /// <param name="request">The chosen subtitle.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The subtitle.</returns>
    [HttpPost("Items/{itemId}/Download")]
    [Authorize(Policy = Policies.SubtitleManagement)]
    public async Task<ActionResult<DownloadResult>> Download(
        [FromRoute] Guid itemId,
        [FromBody] DownloadRequest request,
        CancellationToken cancellationToken)
    {
        // Resolve the item as the calling user, so parental controls and library access apply.
        if (!Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var userId)
            || libraryManager.GetItemById<Video>(itemId, userId) is not { } video)
        {
            return NotFound(new DownloadError("itemNotFound"));
        }

        SubtitleResponse subtitle;
        byte[] content;
        try
        {
            subtitle = await subtitleManager.GetRemoteSubtitles(request.SubtitleId, cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await using (subtitle.Stream.ConfigureAwait(false))
            {
                await subtitle.Stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            }

            content = buffer.ToArray();
        }
        catch (RateLimitExceededException ex)
        {
            logger.LogWarning(ex, "Subtitle provider download limit reached");
            return StatusCode(StatusCodes.Status429TooManyRequests, new DownloadError("rateLimited"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not download subtitle {SubtitleId} for {Path}", request.SubtitleId, video.Path);
            return StatusCode(StatusCodes.Status502BadGateway, new DownloadError("downloadFailed"));
        }

        var saved = await SaveAsync(video, subtitle, content).ConfigureAwait(false);
        if (saved)
        {
            providerManager.QueueRefresh(
                video.Id,
                new MetadataRefreshOptions(new DirectoryService(fileSystem)),
                RefreshPriority.High);
        }

        return new DownloadResult(subtitle.Format.ToLowerInvariant(), SubtitleText.Decode(content), saved);
    }

    private async Task<bool> SaveAsync(Video video, SubtitleResponse subtitle, byte[] content)
    {
        try
        {
            await subtitleManager.UploadSubtitle(video, new SubtitleResponse
            {
                Language = subtitle.Language,
                Format = subtitle.Format,
                IsForced = subtitle.IsForced,
                IsHearingImpaired = subtitle.IsHearingImpaired,
                Stream = new MemoryStream(content)
            }).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            // Typical with read-only media folders. Jellyfin does not fall back by itself.
            logger.LogInformation("Could not save next to {Path} ({Reason}), using the metadata folder", video.Path, ex.Message);
        }

        try
        {
            var path = SubtitleText.GetSavePath(
                video.GetInternalMetadataPath(),
                video.Path,
                subtitle,
                System.IO.File.Exists);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await System.IO.File.WriteAllBytesAsync(path, content).ConfigureAwait(false);
            logger.LogInformation("Saved subtitle to {Path}", path);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not save subtitle for {Path}", video.Path);
            return false;
        }
    }
}
