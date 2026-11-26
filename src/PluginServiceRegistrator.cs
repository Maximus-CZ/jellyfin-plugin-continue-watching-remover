using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Registers the index.html injection, the reset service and the guard against stale playback reports.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddTransient<IStartupFilter, IndexInjectionStartupFilter>();
        serviceCollection.AddSingleton<ProgressResetter>();
        serviceCollection.AddSingleton<ForgottenItemsStore>();
        serviceCollection.AddHostedService<ForgottenItemsGuard>();
    }
}
