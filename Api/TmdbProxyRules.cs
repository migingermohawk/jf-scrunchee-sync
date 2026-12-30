using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The TMDB calls the app may make through <see cref="TmdbProxyController"/>,
/// how long each answer is kept in <see cref="ServiceCache"/>, and which
/// pictures may be fetched. Anything else is refused, so the server's TMDB
/// key is only used for what the app needs.
/// </summary>
internal static class TmdbProxyRules
{
    private const string Id = "[0-9]{1,10}";

    private static readonly (Regex Path, TimeSpan MaxAge)[] Reads =
    {
        // A title's details: its name for the settings page's hidden titles.
        (Compile($"(movie|tv)/{Id}"), TimeSpan.FromDays(1)),
        (Compile($"(movie|tv)/{Id}/videos"), TimeSpan.FromDays(1)),
        (Compile($"(movie|tv)/{Id}/credits"), TimeSpan.FromDays(1)),
        (Compile($"(movie|tv)/{Id}/reviews"), TimeSpan.FromHours(6)),
        (Compile("search/company"), TimeSpan.FromDays(30)),
        (Compile($"(company|network)/{Id}"), TimeSpan.FromDays(30)),
        (Compile("discover/(movie|tv)"), TimeSpan.FromDays(1)),
        (Compile("genre/(movie|tv)/list"), TimeSpan.FromDays(7)),
    };

    // The query parameters those calls use; anything else (api_key above all) is dropped.
    private static readonly HashSet<string> QueryNames = new(StringComparer.Ordinal)
    {
        "page", "query", "with_genres", "sort_by", "language",
    };

    private static readonly Regex ImageSize = Compile("(w[0-9]{2,4}|h[0-9]{2,4}|original)");

    private static readonly Regex ImageFile = Compile("[A-Za-z0-9_-]{1,64}\\.(jpg|jpeg|png|svg|webp)");

    /// <summary>
    /// How long the answer to <paramref name="path"/> may be kept, or null
    /// when the call isn't allowed.
    /// </summary>
    /// <param name="path">The TMDB path after <c>/3/</c>, without the query.</param>
    /// <returns>The age limit, or null when refused.</returns>
    public static TimeSpan? MaxAgeFor(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('%', StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var (rule, maxAge) in Reads)
        {
            if (rule.IsMatch(path))
            {
                return maxAge;
            }
        }

        return null;
    }

    /// <summary>
    /// The query to send on: only the allowed names, in a fixed order, so the
    /// same call from any device has the same cache key.
    /// </summary>
    /// <param name="query">The app's query parameters.</param>
    /// <returns>The query string without a leading <c>?</c>; empty when none are left.</returns>
    public static string CleanQuery(IEnumerable<KeyValuePair<string, string>> query) =>
        string.Join(
            "&",
            query
                .Where(p => QueryNames.Contains(p.Key))
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .ThenBy(p => p.Value, StringComparer.Ordinal)
                .Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));

    /// <summary>
    /// Whether a TMDB picture may be fetched: a size like <c>w300</c> or
    /// <c>original</c>, and a plain file name like <c>abc123.jpg</c>.
    /// </summary>
    /// <param name="size">The size part of the picture's address.</param>
    /// <param name="file">The file name.</param>
    /// <returns>True when allowed.</returns>
    public static bool IsImageAllowed(string? size, string? file) =>
        !string.IsNullOrEmpty(size) && !string.IsNullOrEmpty(file) && ImageSize.IsMatch(size) && ImageFile.IsMatch(file);

    private static Regex Compile(string pattern) =>
        new("^" + pattern + @"\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
}
