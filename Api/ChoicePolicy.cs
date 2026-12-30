using System;
using System.Linq;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The rule behind every per-person setting the plugin sends the app: a
/// person's own value when it is a valid choice, else the server's; "user"
/// means each person chooses in the app (sent as empty).
/// </summary>
internal static class ChoicePolicy
{
    /// <summary>
    /// Resolves a person's value against the server's.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <param name="choices">The valid values.</param>
    /// <param name="whenUnset">What to send when neither is set.</param>
    /// <param name="personMayChoose">Whether "user" (the person chooses) is a valid value.</param>
    /// <returns>One of <paramref name="choices"/>, empty when the person chooses, or <paramref name="whenUnset"/>.</returns>
    public static string Resolve(string? userValue, string? serverValue, string[] choices, string whenUnset = "", bool personMayChoose = true)
    {
        string Clean(string? value) =>
            value is not null && (choices.Contains(value, StringComparer.Ordinal) || (personMayChoose && value == "user")) ? value : string.Empty;

        var chosen = Clean(userValue);
        if (chosen.Length == 0)
        {
            chosen = Clean(serverValue);
        }

        return chosen switch
        {
            "" => whenUnset,
            "user" => string.Empty,
            _ => chosen,
        };
    }

    /// <summary>
    /// A permission: the person's "allow" or "deny" if set, else the server default.
    /// </summary>
    /// <param name="userOverride">The person's override.</param>
    /// <param name="serverDefault">The server default.</param>
    /// <returns>Whether it is allowed.</returns>
    public static bool AllowDeny(string? userOverride, bool serverDefault) => userOverride switch
    {
        "allow" => true,
        "deny" => false,
        _ => serverDefault,
    };
}
