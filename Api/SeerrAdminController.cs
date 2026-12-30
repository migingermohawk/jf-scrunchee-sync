using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Admin-only proxy for Seerr's own user list, so the config page's "Seerr
/// user mapping" section can offer a dropdown of real Seerr accounts
/// instead of the admin finding and typing a numeric id by hand.
/// Deliberately server-side, not a direct browser fetch from the Jellyfin
/// dashboard to Seerr - Seerr's server sends no CORS headers permitting a
/// cross-origin browser request, so this has to be a real server-to-server
/// call, proxied back to the browser as plain JSON. Gated to Jellyfin
/// admins only (<see cref="Policies.RequiresElevation"/>), unlike
/// <see cref="KeysController"/>'s self-service endpoint - this one exposes
/// the full Seerr user list, not just the caller's own data.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin")]
[Produces("application/json")]
[Authorize(Policy = Policies.RequiresElevation)]
public class SeerrAdminController : ControllerBase
{
    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrAdminController"/> class.
    /// </summary>
    public SeerrAdminController()
        : this(ServiceHttp.Shared)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrAdminController"/> class with its own
    /// way of reaching Seerr (tests).
    /// </summary>
    /// <param name="http">Sends the calls to Seerr.</param>
    internal SeerrAdminController(ServiceHttp http)
    {
        _http = http;
    }

    /// <summary>
    /// Fetches Seerr's own user list (id + display name only) server-side,
    /// using the stored admin API key. Confirmed against Seerr's real
    /// source (<c>server/routes/user/index.ts</c>) that
    /// <c>GET /api/v1/user?take=&amp;sort=displayname</c> returns
    /// <c>{ pageInfo, results: [{ id, displayName, ... }] }</c>, and that
    /// <c>id</c>/<c>displayName</c> are never in the admin-only
    /// filtered-field list (only <c>email</c>/<c>plexId</c>/token-shaped
    /// fields are), so they're always present regardless of the calling
    /// identity's own Seerr permission level.
    /// </summary>
    /// <returns>Seerr's user list, or an error if not reachable/configured.</returns>
    [HttpGet("seerr-users")]
    public async Task<ActionResult<List<SeerrUserSummary>>> GetSeerrUsers()
    {
        var (error, doc) = await GetSeerrJsonAsync("/api/v1/user?take=200&sort=displayname").ConfigureAwait(false);
        if (error != null)
        {
            return error;
        }

        var results = new List<SeerrUserSummary>();
        using (doc)
        {
            var root = doc!.RootElement;
            var list = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("results", out var resultsElement) ? resultsElement : default;
            foreach (var item in ServiceHttp.Items(list))
            {
                if (ServiceHttp.IntOrNull(item, "id") is not int id)
                {
                    continue;
                }

                var displayName = ServiceHttp.StringOrNull(item, "displayName");
                results.Add(new SeerrUserSummary
                {
                    Id = id,
                    DisplayName = string.IsNullOrWhiteSpace(displayName) ? $"User {id}" : displayName,
                });
            }
        }

        return results;
    }

    /// <summary>
    /// Streaming platforms for a region, movies and TV merged:
    /// backs the config page's platform picker so the
    /// admin ticks names instead of typing TMDB provider ids. Same data the
    /// app's Streaming Platforms row uses (Seerr's <c>/watchproviders</c>).
    /// </summary>
    /// <param name="region">ISO country code, e.g. GB.</param>
    /// <returns>Platforms sorted by TMDB's display priority.</returns>
    [HttpGet("watch-providers")]
    public async Task<ActionResult<List<SeerrPickerOption>>> GetWatchProviders([FromQuery] string region = "GB")
    {
        var code = string.IsNullOrWhiteSpace(region) ? "GB" : region.Trim().ToUpperInvariant();
        var merged = new Dictionary<int, (SeerrPickerOption Option, int Priority)>();
        foreach (var kind in new[] { "movies", "tv" })
        {
            var (error, doc) = await GetSeerrJsonAsync($"/api/v1/watchproviders/{kind}?watchRegion={code}").ConfigureAwait(false);
            if (error != null)
            {
                return error;
            }

            using var answer = doc!;
            foreach (var item in ServiceHttp.Items(answer.RootElement))
            {
                if (ServiceHttp.IntOrNull(item, "id") is not int id)
                {
                    continue;
                }

                var priority = ServiceHttp.IntOrNull(item, "displayPriority") ?? 999;
                if (merged.TryGetValue(id, out var existing) && existing.Priority <= priority)
                {
                    continue;
                }

                merged[id] = (new SeerrPickerOption
                {
                    Id = id,
                    Name = ServiceHttp.StringOrNull(item, "name") ?? $"Provider {id}",
                    LogoPath = ServiceHttp.StringOrNull(item, "logoPath"),
                }, priority);
            }
        }

        var sorted = new List<(SeerrPickerOption Option, int Priority)>(merged.Values);
        sorted.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : string.CompareOrdinal(a.Option.Name, b.Option.Name));
        return sorted.ConvertAll(x => x.Option);
    }

    /// <summary>
    /// Movie and TV genres merged: backs the
    /// config page's excluded-genre picker. TV has its own ids for some merged
    /// genres (e.g. 10759 Action &amp; Adventure) - both are listed.
    /// </summary>
    /// <returns>Genres sorted by name.</returns>
    [HttpGet("genres")]
    public async Task<ActionResult<List<SeerrPickerOption>>> GetGenres()
    {
        var merged = new Dictionary<int, SeerrPickerOption>();
        foreach (var kind in new[] { "movie", "tv" })
        {
            var (error, doc) = await GetSeerrJsonAsync($"/api/v1/genres/{kind}").ConfigureAwait(false);
            if (error != null)
            {
                return error;
            }

            using var answer = doc!;
            foreach (var item in ServiceHttp.Items(answer.RootElement))
            {
                if (ServiceHttp.IntOrNull(item, "id") is not int id)
                {
                    continue;
                }

                var name = ServiceHttp.StringOrNull(item, "name") ?? $"Genre {id}";
                if (merged.TryGetValue(id, out var existing))
                {
                    existing.Scope = "Movies & TV";
                    continue;
                }

                merged[id] = new SeerrPickerOption { Id = id, Name = name, Scope = kind == "movie" ? "Movies" : "TV" };
            }
        }

        var sorted = new List<SeerrPickerOption>(merged.Values);
        sorted.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return sorted;
    }

    /// <summary>
    /// One read from Seerr with the stored admin key: no redirects followed, the answer read up
    /// to the size limit, and an error the page can show for anything that isn't JSON.
    /// </summary>
    /// <param name="path">The path from the Seerr address, starting with <c>/api/v1/</c>.</param>
    /// <returns>An error for the page, or the parsed answer (dispose it).</returns>
    private async Task<(ActionResult? Error, JsonDocument? Doc)> GetSeerrJsonAsync(string path)
    {
        var config = Plugin.Instance!.Configuration;
        if (string.IsNullOrWhiteSpace(config.SeerrBaseUrl) || string.IsNullOrWhiteSpace(config.SeerrApiKey))
        {
            return (BadRequest("Seerr base URL/API key not configured yet."), null);
        }

        var client = _http.Client(config.SeerrApiKey, TimeSpan.FromSeconds(30));
        var answer = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"{config.SeerrBaseUrl.TrimEnd('/')}{path}", null, HttpContext.RequestAborted).ConfigureAwait(false);
        if (answer.NoAnswer)
        {
            return (StatusCode(502, "Could not reach Seerr - check the base URL."), null);
        }

        if (answer.TooLarge)
        {
            return (StatusCode(502, "Seerr's answer is too large."), null);
        }

        if (answer.IsRedirect)
        {
            return (StatusCode(502, "Seerr answered with a redirect, which Scrunchee Sync doesn't follow - enter the address it redirects to."), null);
        }

        if (!answer.IsSuccess)
        {
            return (StatusCode((int)answer.Status, "Seerr rejected the request - check the base URL/API key."), null);
        }

        var doc = ServiceHttp.ParseOrNull(answer.Body);
        return doc == null
            ? (StatusCode(502, "Seerr's answer wasn't what Scrunchee Sync expected - check the base URL."), null)
            : (null, doc);
    }
}

/// <summary>
/// One option in the config page's platform/genre pickers.
/// </summary>
public class SeerrPickerOption
{
    /// <summary>
    /// Gets or sets the TMDB id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the TMDB-relative logo path (platforms only).
    /// </summary>
    public string? LogoPath { get; set; }

    /// <summary>
    /// Gets or sets which catalogue a genre belongs to (genres only).
    /// </summary>
    public string? Scope { get; set; }
}

/// <summary>
/// Minimal projection of a Seerr user for the admin config page's dropdown.
/// </summary>
public class SeerrUserSummary
{
    /// <summary>
    /// Gets or sets the Seerr user's numeric id.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Gets or sets the Seerr user's display name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;
}
