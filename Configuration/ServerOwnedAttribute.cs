using System;

namespace Jellyfin.Plugin.ScrunchSync.Configuration;

/// <summary>
/// Marks a setting the plugin writes itself, never the settings page (for example the Send to
/// &amp; Remote secret, replaced by the reset button). A save from the page, or from Jellyfin's own
/// plugin-configuration API, always keeps the server's value of these, so it can't undo a change
/// the server made while the page was open. The page's settings endpoint doesn't send them.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ServerOwnedAttribute : Attribute
{
}
