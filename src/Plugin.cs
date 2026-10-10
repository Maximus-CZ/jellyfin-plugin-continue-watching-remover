using System;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Adds an "X" to cards in the home screen's Continue Watching row. Clicking it resets the
/// item's playback position (all versions) without touching the played/unplayed flag.
/// </summary>
public class Plugin : BasePlugin<BasePluginConfiguration>
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
    }

    public override string Name => "Continue Watching Remover";

    public override Guid Id => Guid.Parse("aa7a5f43-55a0-4f98-9a11-8f631a09bf3f");

    public override string Description => "Adds an X to Continue Watching cards that forgets the resume position but keeps the watched status.";
}
