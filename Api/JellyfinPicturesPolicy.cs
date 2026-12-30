namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// When the app shows each person's Jellyfin picture in place of their Scrob one (Social,
/// Friends, watched-by and comments; display only, Scrob is never changed): "off", "missing"
/// (only where the Scrob account has no picture) or "always". A person's own setting if they
/// have one, else the server's. The server default is "user", so each person chooses in the app
/// (Always by default there) until an admin decides for them.
/// </summary>
public static class JellyfinPicturesPolicy
{
    /// <summary>
    /// Resolves the value sent to the app.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"off", "missing" or "always" when the plugin decides; empty when the person chooses.</returns>
    public static string Resolve(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "off", "missing", "always" });
}
