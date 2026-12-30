namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Whether focused cards glow in the app on TV and desktop (Look & feel, Display,
/// Focus Glow): a person's own setting if they have one, else the server's. The server default is
/// "user", so each person chooses in the app (on by default there) until an admin decides for them.
/// </summary>
public static class FocusGlowPolicy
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
