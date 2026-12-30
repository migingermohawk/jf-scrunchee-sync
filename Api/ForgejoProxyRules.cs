using System;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The Forgejo calls the app may make through <see cref="ForgejoProxyController"/>:
/// reading the Scrunchee repository's releases and labels, filing a log as
/// an issue, and downloading a release's files. Only that one repository is
/// reachable, so the server's Forgejo token can't be used to read anything
/// else it has access to.
/// </summary>
internal static class ForgejoProxyRules
{
    /// <summary>
    /// The only repository the app's update checks and log uploads use.
    /// </summary>
    public const string Repository = "scrunchee/scrunchee-dev";

    private static readonly Regex Tag = Compile("[A-Za-z0-9._+-]{1,100}(/[A-Za-z0-9._+-]{1,100}){0,3}");

    private static readonly Regex File = Compile("[A-Za-z0-9._+-]{1,200}");

    /// <summary>
    /// How long the answer to a read may be kept, or null when the read isn't allowed.
    /// </summary>
    /// <param name="path">The path after <c>/api/v1/</c>, without the query.</param>
    /// <returns>The age limit, or null when refused.</returns>
    public static TimeSpan? ReadMaxAge(string? path) => path switch
    {
        "repos/" + Repository + "/releases" => TimeSpan.FromMinutes(5),
        "repos/" + Repository + "/labels" => TimeSpan.FromHours(1),
        _ => null,
    };

    /// <summary>
    /// Whether a write is allowed: filing an issue only.
    /// </summary>
    /// <param name="path">The path after <c>/api/v1/</c>, without the query.</param>
    /// <returns>True for the issue list.</returns>
    public static bool IsWriteAllowed(string? path) =>
        string.Equals(path, "repos/" + Repository + "/issues", StringComparison.Ordinal);

    /// <summary>
    /// Splits a download path (<c>{tag}/{file}</c>, where the tag may itself
    /// hold a few <c>/</c>) into its tag and file name.
    /// </summary>
    /// <param name="path">The path after <c>download/</c>.</param>
    /// <param name="tag">The release tag.</param>
    /// <param name="file">The file name.</param>
    /// <returns>True when both parts are well formed.</returns>
    public static bool TrySplitDownload(string? path, out string tag, out string file)
    {
        tag = string.Empty;
        file = string.Empty;
        if (string.IsNullOrEmpty(path) || path.Contains("..", StringComparison.Ordinal) || path.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        var cut = path.LastIndexOf('/');
        if (cut <= 0)
        {
            return false;
        }

        tag = path.Substring(0, cut);
        file = path.Substring(cut + 1);
        return Tag.IsMatch(tag) && File.IsMatch(file);
    }

    /// <summary>
    /// Finds <paramref name="file"/> among a release's files, from Forgejo's
    /// answer to <c>releases/tags/{tag}</c>. The file's id comes from
    /// Forgejo, never from the app, so only real release files are fetched
    /// and each is kept in the cache once. Draft releases are left out.
    /// </summary>
    /// <param name="releaseJson">Forgejo's answer.</param>
    /// <param name="file">The file name.</param>
    /// <returns>The file's Forgejo id and size, or null when the release has no such file.</returns>
    public static (string Id, long Size)? FindAsset(string releaseJson, string file)
    {
        if (ProxyGuard.Parse(releaseJson) is not JsonObject release
            || (release["draft"] is JsonValue draft && draft.TryGetValue<bool>(out var isDraft) && isDraft)
            || release["assets"] is not JsonArray assets)
        {
            return null;
        }

        foreach (var asset in assets)
        {
            if (asset is JsonObject a
                && a["name"] is JsonValue name && name.TryGetValue<string>(out var n) && string.Equals(n, file, StringComparison.Ordinal)
                && a["uuid"] is JsonValue uuid && uuid.TryGetValue<string>(out var id) && !string.IsNullOrEmpty(id))
            {
                var size = a["size"] is JsonValue s && s.TryGetValue<long>(out var bytes) ? bytes : 0;
                return (id, size);
            }
        }

        return null;
    }

    /// <summary>
    /// What the app gets back after filing an issue: its number and address
    /// only. Forgejo's full answer names the account the token belongs to,
    /// e-mail address included. An error answer is passed on without e-mail addresses.
    /// </summary>
    /// <param name="body">Forgejo's answer.</param>
    /// <returns>The trimmed answer.</returns>
    public static byte[] IssueSummary(byte[] body)
    {
        if (ProxyGuard.Parse(Encoding.UTF8.GetString(body)) is JsonObject issue
            && issue["number"] is JsonValue number
            && issue["html_url"] is JsonValue url)
        {
            var summary = new JsonObject { ["number"] = number.DeepClone(), ["html_url"] = url.DeepClone() };
            return Encoding.UTF8.GetBytes(summary.ToJsonString());
        }

        return ProxyGuard.WithoutEmails(body);
    }

    private static Regex Compile(string pattern) =>
        new("^" + pattern + @"\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
}
