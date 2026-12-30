namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Whether Seerr's trending titles join the home hero carousel: a person's own
/// setting if they have one, else the server's. The server default is "off", so the option
/// is hidden in the app until an admin allows it. "user" lets each person choose in the app.
/// </summary>
public static class SeerrHeroPolicy
{
    /// <summary>
    /// Resolves the value sent to the app.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"on" or "off" when the plugin decides; empty when the person chooses.</returns>
    public static string Resolve(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "on", "off" }, whenUnset: "off");
}
