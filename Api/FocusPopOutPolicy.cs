namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// How much a focused poster grows in the app on TV and desktop: a person's
/// override wins over the server setting; "user" (or nothing set) leaves it to the person.
/// </summary>
public static class FocusPopOutPolicy
{
    /// <summary>
    /// Resolves the value sent to the app.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"off", "small", "medium" or "large" when the plugin decides; empty when the person chooses.</returns>
    public static string Resolve(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "off", "small", "medium", "large" });
}
