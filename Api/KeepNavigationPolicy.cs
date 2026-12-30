namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Whether content pages keep the navigation on one kind of device (Home and
/// navigation, Keep navigation on content pages): a person's own setting for that kind of device if
/// they have one, else the server's. Empty or "user" leaves it to each person in the app (on by
/// default there).
/// </summary>
public static class KeepNavigationPolicy
{
    /// <summary>
    /// Resolves the value sent to the app.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"on" or "off" when the plugin decides; empty when the person chooses.</returns>
    public static string Resolve(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "on", "off" });
}
