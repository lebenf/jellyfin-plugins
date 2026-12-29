using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>Merges the safe groups after each library scan, if the user turned that on.</summary>
public class PostScanTask(VersionGrouperService service) : ILibraryPostScanTask
{
    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (service.AutoMerge)
        {
            await service.MergeSafeAsync(true, cancellationToken).ConfigureAwait(false);
        }

        progress.Report(100);
    }
}
