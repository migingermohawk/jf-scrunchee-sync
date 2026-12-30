namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Which update channel the app follows (app: Settings, Updates): a person's own setting if they
/// have one, else the server's. The server default is "user", so each person chooses in the
/// app until an admin decides for them. Pre-release is only given to people on the allow list.
/// </summary>
public static class UpdateChannelPolicy
{
    /// <summary>
    /// Resolves the value sent to the app.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <param name="mayUsePrerelease">Whether the person is on the Pre-release allow list.</param>
    /// <returns>"stable", "beta" or "prerelease" when the plugin decides; empty when the person chooses.</returns>
    public static string Resolve(string? userValue, string? serverValue, bool mayUsePrerelease)
    {
        var chosen = ChoicePolicy.Resolve(userValue, serverValue, new[] { "stable", "beta", "prerelease" });
        return chosen == "prerelease" && !mayUsePrerelease ? "beta" : chosen;
    }
}
