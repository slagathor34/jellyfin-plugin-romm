using System;
using System.IO;
using Jellyfin.Plugin.RomM.Accounts;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Library;
using Jellyfin.Plugin.RomM.Web;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM;

/// <summary>
/// Registers the plugin's services with Jellyfin's container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient(RommClient.HttpClientName);
        serviceCollection.AddSingleton<RommClient>();
        serviceCollection.AddSingleton<LibrarySynchronizer>();

        // Linked RomM accounts live beside the plugin's data, not in its settings (which admins can read via the API).
        serviceCollection.AddSingleton(provider => new RommAccountStore(
            Path.Combine(Plugin.Instance?.DataFolderPath ?? throw new InvalidOperationException("RomM plugin is not loaded"), "accounts.json"),
            provider.GetRequiredService<ILogger<RommAccountStore>>()));
        serviceCollection.AddTransient<IStartupFilter, ClientScriptStartupFilter>();
    }
}
