using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.VersionGrouper;

/// <summary>Groups the copies of a movie or episode under one title.</summary>
public class Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
    : BasePlugin<BasePluginConfiguration>(applicationPaths, xmlSerializer), IHasWebPages
{
    /// <inheritdoc />
    public override string Name => "Version Grouper";

    /// <inheritdoc />
    public override string Description => "Groups the copies of a movie or episode under one title, wherever the files are.";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("c1f5b0a9-3d0e-4b57-8c55-0e8a4b7d2f16");

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new()
        {
            Name = "VersionGrouper",
            DisplayName = Name,
            EmbeddedResourcePath = "Web/page.html",
            EnableInMainMenu = true,
            MenuIcon = "library_add_check"
        },
        new() { Name = "VersionGrouper.js", EmbeddedResourcePath = "Web/page.js" }
    ];
}
