using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DateAddedBadge;

/// <summary>
/// Wraps the server's image processor. Plugins register after the core services, so the original is already present.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        var original = serviceCollection.LastOrDefault(d => d.ServiceType == typeof(IImageProcessor) && !d.IsKeyedService);
        if (original is null)
        {
            return;
        }

        serviceCollection.Remove(original);
        serviceCollection.AddSingleton<IImageProcessor>(provider => new BadgeImageProcessor(
            CreateOriginal(provider, original),
            () => Plugin.Instance?.Configuration,
            Path.Combine(provider.GetRequiredService<IApplicationPaths>().CachePath, "date-added-badge"),
            provider.GetRequiredService<ILogger<BadgeImageProcessor>>()));
    }

    private static IImageProcessor CreateOriginal(IServiceProvider provider, ServiceDescriptor original)
        => (IImageProcessor)(original.ImplementationInstance
            ?? original.ImplementationFactory?.Invoke(provider)
            ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!));
}
