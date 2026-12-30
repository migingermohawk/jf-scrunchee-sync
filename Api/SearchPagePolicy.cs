namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The app's Search page before anything is typed (Home and navigation, Search): a person's own
/// setting if they have one, else the server's. Empty or "user" leaves it to each person in the app
/// (both rows, and recent searches on, by default there).
/// </summary>
public static class SearchPagePolicy
{
    /// <summary>
    /// Resolves which rows the empty Search page shows.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"both", "library", "trending" or "none" when the plugin decides; empty when the person chooses.</returns>
    public static string ResolveRows(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "both", "library", "trending", "none" });

    /// <summary>
    /// Resolves whether the app keeps recent searches.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"on" or "off" when the plugin decides; empty when the person chooses.</returns>
    public static string ResolveRecent(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "on", "off" });
}
