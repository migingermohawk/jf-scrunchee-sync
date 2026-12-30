using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Whether a non-admin user may use "Remove all accounts and profiles from this
/// device" in the app: their own override ("allow"/"deny") if
/// set, else the server default. Admins are always allowed (checked by the caller).
/// </summary>
public static class RemoveAllAccountsPolicy
{
    /// <summary>
    /// Resolves the permission for one user.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userOverride">The caller's content-defaults override, if any.</param>
    /// <returns>True if allowed.</returns>
    public static bool IsAllowed(PluginConfiguration config, UserContentDefaults? userOverride) =>
        ChoicePolicy.AllowDeny(userOverride?.RemoveAllAccountsOverride, config.AllowRemoveAllAccounts);

    /// <summary>
    /// Which profiles a non-admin user may manage: their own override ("none",
    /// "own", "all") if set and valid, else the server default (and "all" if
    /// that is blank or unknown). Admins are always "all" (checked by the caller).
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userOverride">The caller's content-defaults override, if any.</param>
    /// <returns>"none", "own" or "all".</returns>
    public static string ProfileManagementFor(PluginConfiguration config, UserContentDefaults? userOverride)
    {
        static string? Valid(string? value) => value is "none" or "own" or "all" ? value : null;
        return Valid(userOverride?.ProfileManagementOverride) ?? Valid(config.ProfileManagement) ?? "all";
    }
}
