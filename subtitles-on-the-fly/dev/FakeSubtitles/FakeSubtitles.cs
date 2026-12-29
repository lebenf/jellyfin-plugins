using System.Text;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Providers;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace FakeSubtitles;

/// <summary>Development only: subtitles without an account, a quota or a network.</summary>
public class Plugin(IApplicationPaths paths, IXmlSerializer serializer) : BasePlugin<BasePluginConfiguration>(paths, serializer)
{
    public override string Name => "Fake Subtitles";

    public override Guid Id => Guid.Parse("0d7c9f2a-1111-4222-8333-444455556666");
}

public class Registrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        => serviceCollection.AddSingleton<ISubtitleProvider, Provider>();
}

public class Provider : ISubtitleProvider
{
    public string Name => "Fake";

    public IEnumerable<VideoContentType> SupportedMediaTypes => [VideoContentType.Movie, VideoContentType.Episode];

    public Task<IEnumerable<RemoteSubtitleInfo>> Search(SubtitleSearchRequest request, CancellationToken cancellationToken)
    {
        RemoteSubtitleInfo Info(string id, string name, int downloads) => new()
        {
            Id = $"{id}-{request.Language}",
            Name = name,
            ProviderName = Name,
            Format = "srt",
            ThreeLetterISOLanguageName = request.Language,
            DownloadCount = downloads
        };

        return Task.FromResult<IEnumerable<RemoteSubtitleInfo>>(request.Language == "deu"
            ? []
            :
            [
                Info("good", "Test.Movie.2020.1080p.WEB-DL.x264-OTHER", 90000),
                Info("limit", "Quota.Exceeded.Example", 5),
                Info("good", "Test.Movie.2020.720p.BluRay.x264.YIFY", 1200),
                Info("broken", "Broken.Download.Example", 1)
            ]);
    }

    public Task<SubtitleResponse> GetSubtitles(string id, CancellationToken cancellationToken)
    {
        var parts = id.Split('-');
        if (parts[0] == "limit")
        {
            throw new RateLimitExceededException("Fake quota");
        }

        if (parts[0] == "broken")
        {
            throw new InvalidOperationException("Fake failure");
        }

        // One cue per second, so tests can read the time from the text.
        var text = new StringBuilder();
        for (var i = 0; i < 120; i++)
        {
            var start = TimeSpan.FromSeconds(i);
            text.Append($"{i + 1}\n{start:hh\\:mm\\:ss},000 --> {start:hh\\:mm\\:ss},990\n<i>perché</i> second {i}\n\n");
        }

        return Task.FromResult(new SubtitleResponse
        {
            Language = parts[1],
            Format = "srt",
            Stream = new MemoryStream(Encoding.UTF8.GetBytes(text.ToString()))
        });
    }
}
