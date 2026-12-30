using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

[assembly: Guid("4a69c8aa-f72f-4868-87dc-c484dc3f912d")]

namespace Jellyfin.Plugin.ScrunchSync;

/// <summary>
/// Admin-managed settings and shared credentials for the Scrunchee app
/// -
/// shared credentials, tracker visibility, content defaults, comments/
/// recommendations visibility, playback behavior, and layout, each as a
/// server-wide default, a specific per-person override, or both.
/// Everything is entered and managed from this plugin's own admin config
/// page - the app only ever reads, via <see cref="Api.KeysController"/>.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    // Every change to the configuration goes through here, so a save from the settings page
    // and a change the plugin makes itself (the remote key reset) can't undo each other.
    private readonly object _configurationLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="xmlSerializer">Instance of the <see cref="IXmlSerializer"/> interface.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        Cache = new Api.ServiceCache(
            System.IO.Path.Combine(applicationPaths.CachePath, "scrunchee-sync"),
            () => Math.Max(0, (long)Configuration.CacheMaxSizeMb) * 1024 * 1024);
        if (Api.CompanionRemoteKeys.EnsureSecret(Configuration))
        {
            SaveConfiguration();
        }
    }

    /// <summary>
    /// Gets the current plugin instance, so <see cref="Api.KeysController"/> can reach
    /// <see cref="BasePlugin{TConfigurationType}.Configuration"/> without its own DI registration.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <summary>
    /// Gets the disk cache shared by every device, under Jellyfin's cache folder.
    /// </summary>
    internal Api.ServiceCache Cache { get; }

    /// <inheritdoc />
    public override string Name => "Scrunchee Sync";

    /// <summary>
    /// Saves a new configuration from the settings page, or from Jellyfin's own
    /// plugin-configuration API. Settings the plugin writes itself
    /// (<see cref="ServerOwnedAttribute"/>) always keep the server's value.
    /// </summary>
    /// <param name="configuration">The new configuration.</param>
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        lock (_configurationLock)
        {
            if (configuration is PluginConfiguration incoming && !ReferenceEquals(incoming, Configuration))
            {
                Api.AdminSettings.KeepServerOwned(Configuration, incoming);
            }

            base.UpdateConfiguration(configuration);
        }
    }

    /// <summary>
    /// A change the plugin makes itself, applied to the live configuration and saved.
    /// </summary>
    /// <param name="change">Makes the change; returns whether anything changed (and needs saving).</param>
    internal void ChangeConfiguration(Func<PluginConfiguration, bool> change)
    {
        lock (_configurationLock)
        {
            if (change(Configuration))
            {
                SaveConfiguration();
            }
        }
    }

    /// <summary>
    /// Builds the next configuration from the current one and saves it, as one step.
    /// </summary>
    /// <param name="next">Gives the next configuration, or null to change nothing.</param>
    /// <returns>The saved configuration, or null.</returns>
    internal PluginConfiguration? ReplaceConfiguration(Func<PluginConfiguration, PluginConfiguration?> next)
    {
        lock (_configurationLock)
        {
            var replacement = next(Configuration);
            if (replacement != null)
            {
                UpdateConfiguration(replacement);
            }

            return replacement;
        }
    }

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("4a69c8aa-f72f-4868-87dc-c484dc3f912d");

    /// <inheritdoc />
    public override string Description =>
        "Admin-managed settings and shared credentials for the Scrunchee app - server-wide or per-person, your choice";

    /// <inheritdoc />
    /// <remarks>
    /// Two separate pages, not one - confirmed directly against the real
    /// jellyfin-plugin-trakt's own Plugin.cs (v25): Jellyfin's
    /// DashboardController serves exactly one embedded resource per
    /// registered page Name via GET /web/ConfigurationPage?name=&lt;Name&gt;,
    /// with no mechanism that auto-resolves a companion .js file from the
    /// HTML's data-controller attribute. The HTML's
    /// data-controller="__plugin/scrunchsyncjs" only works because a
    /// second page named "scrunchsyncjs" is registered below, pointing at
    /// the .js file specifically. Registering only the HTML page (the
    /// original bug here) leaves the script permanently unservable and
    /// unreachable - the page renders (static HTML), but nothing on it is
    /// ever wired up, since the script that would do that never loads.
    /// </remarks>
    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "ScrunchSync",
            DisplayName = "Scrunchee Sync",
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.syncpage.html",
            // Listed in the dashboard's side menu, not only under
            // Dashboard > Plugins. MenuSection is not set: jellyfin-web
            // (PluginDrawerSection.tsx) never reads it and always shows
            // plugin pages under one "Plugins" heading.
            EnableInMainMenu = true,
            MenuIcon = "sync",
        };
        yield return new PluginPageInfo
        {
            Name = "scrunchsyncjs",
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.syncpage.js",
        };
    }
}
