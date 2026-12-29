using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.SubtitlesOnTheFly;

/// <summary>Searches and shows subtitles without leaving the web player.</summary>
public class Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
    : BasePlugin<BasePluginConfiguration>(applicationPaths, xmlSerializer)
{
    /// <inheritdoc />
    public override string Name => "Subtitles On The Fly";

    /// <inheritdoc />
    public override string Description => "Search, download and sync subtitles from inside the web player.";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("5b0f2c1e-7a53-4c0e-9d0b-6f1f1c0f7a42");
}
