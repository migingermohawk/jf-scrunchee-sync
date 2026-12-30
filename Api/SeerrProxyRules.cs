using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The Seerr calls the app may make through <see cref="SeerrProxyController"/>:
/// browsing, search, title and person details, the Radarr/Sonarr choices for
/// a request, the person's own Seerr account, the requests list, and making a
/// request. Everything else (Seerr's settings, users, other admin routes) is
/// refused, so the server's Seerr API key never acts beyond these.
/// </summary>
internal static class SeerrProxyRules
{
    private const string Id = "[0-9]{1,10}";

    private static readonly Regex[] Reads = Compile(
        "auth/me",
        "status",
        "watchproviders/(movies|tv)",
        "search",
        "search/(keyword|company)",
        $"service/(radarr|sonarr)(/{Id})?",
        "discover/trending",
        "discover/genreslider/(movie|tv)",
        "discover/(movies|tv)",
        $"discover/(movies|tv)/genre/{Id}",
        $"discover/movies/studio/{Id}",
        $"discover/tv/network/{Id}",
        $"(movie|tv)/{Id}",
        $"(movie|tv)/{Id}/(similar|recommendations)",
        $"person/{Id}",
        $"person/{Id}/combined_credits",
        "request");

    private static readonly Regex[] Writes = Compile("request");

    // The people on a request, and what the app may see of them.
    private static readonly string[] PersonKeys = { "requestedBy", "modifiedBy" };

    private static readonly string[] PersonFields =
    {
        "id", "displayName", "username", "plexUsername", "jellyfinUsername", "avatar", "userType",
    };

    /// <summary>
    /// Whether the app may make this call.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path after <c>/api/v1/</c>, without the query.</param>
    /// <returns>True when it is one of the allowed calls.</returns>
    public static bool IsAllowed(string method, string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('%', StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var rules = method.ToUpperInvariant() switch
        {
            "GET" => Reads,
            "POST" => Writes,
            _ => Array.Empty<Regex>(),
        };
        return rules.Any(r => r.IsMatch(path));
    }

    /// <summary>
    /// Whether this call may go out as Seerr's admin account instead of the
    /// caller's: only the list of everyone's requests (the app's "Server
    /// Requests"), which Seerr otherwise limits to the caller's own.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path after <c>/api/v1/</c>, without the query.</param>
    /// <returns>True for <c>GET request</c> only.</returns>
    public static bool MayListServerRequests(string method, string? path) =>
        string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) && string.Equals(path, "request", StringComparison.Ordinal);

    /// <summary>
    /// The server-wide request list as the app may see it: each request's
    /// <c>requestedBy</c> and <c>modifiedBy</c> keep only who the person is
    /// (id, names, picture), and every <c>email</c> field is removed. The list
    /// is read with Seerr's admin key, so keeping only these fields means a
    /// field a later Seerr adds to its people (settings, notification keys)
    /// isn't passed on to every profile.
    /// </summary>
    /// <param name="json">Seerr's response body.</param>
    /// <returns>The trimmed body; an empty object when it isn't JSON.</returns>
    public static string ForServerList(string json)
    {
        var root = ProxyGuard.Parse(json);
        KeepPersonFields(root);
        ProxyGuard.RemoveEmails(root);
        return root?.ToJsonString() ?? "{}";
    }

    private static void KeepPersonFields(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                {
                    if (PersonKeys.Contains(key, StringComparer.Ordinal) && value is JsonObject person)
                    {
                        var kept = new JsonObject();
                        foreach (var field in PersonFields)
                        {
                            if (person.TryGetPropertyValue(field, out var fieldValue))
                            {
                                kept[field] = fieldValue?.DeepClone();
                            }
                        }

                        obj[key] = kept;
                    }
                    else
                    {
                        KeepPersonFields(value);
                    }
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    KeepPersonFields(child);
                }

                break;
        }
    }

    private static Regex[] Compile(params string[] patterns) =>
        patterns.Select(p => new Regex("^" + p + @"\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100))).ToArray();
}
