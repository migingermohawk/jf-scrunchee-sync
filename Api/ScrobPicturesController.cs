using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Which Scrob account belongs to which Jellyfin user, so the app can show the Jellyfin picture
/// in place of the Scrob one (see <see cref="JellyfinPicturesPolicy"/>). Built from the Scrob
/// API keys under Accounts and services: each key is asked who it belongs to (Scrob's
/// <c>GET /auth/me</c>, which this server's Scrob accepts with an API key). Only the two ids go
/// back, never a key, so any signed-in person may read it; Jellyfin already lists its users to them.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1")]
[Produces("application/json")]
public class ScrobPicturesController : ControllerBase
{
    // A key's Scrob account never changes, so it is asked once per base URL and key.
    private static readonly ConcurrentDictionary<string, int> _scrobIdByKey = new();

    // A key Scrob didn't answer for is asked again only after a while, so one bad key or an
    // unreachable Scrob doesn't cost every app start the full timeout.
    private static readonly ConcurrentDictionary<string, DateTime> _failedUntil = new();

    private static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScrobPicturesController"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    public ScrobPicturesController(IHttpClientFactory httpClientFactory, IUserManager userManager)
    {
        _httpClientFactory = httpClientFactory;
        _userManager = userManager;
    }

    /// <summary>
    /// Lists the Scrob user id of every Jellyfin user with a Scrob key and a Jellyfin picture.
    /// Anyone else is left out, so the app keeps their Scrob picture: no Jellyfin picture, or a
    /// key Scrob does not answer for.
    /// </summary>
    /// <returns>One link per Jellyfin user whose Scrob account was found.</returns>
    [HttpGet("scrob-pictures")]
    [Authorize]
    public async Task<ActionResult<List<ScrobPictureLink>>> GetLinks()
    {
        var config = Plugin.Instance!.Configuration;
        var baseUrl = config.ScrobBaseUrl.TrimEnd('/');
        if (baseUrl.Length == 0)
        {
            return new List<ScrobPictureLink>();
        }

        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        var entries = config.UserScrobKeys
            .Where(k => !string.IsNullOrWhiteSpace(k.ScrobApiKey) && _userManager.GetUserById(k.UserId)?.ProfileImage is not null)
            .ToList();
        var ids = await Task.WhenAll(entries.Select(e => ScrobIdFor(client, baseUrl, e.ScrobApiKey))).ConfigureAwait(false);
        var links = new List<ScrobPictureLink>();
        for (var i = 0; i < entries.Count; i++)
        {
            var picture = _userManager.GetUserById(entries[i].UserId)?.ProfileImage;
            if (ids[i] is int scrobId && picture is not null)
            {
                links.Add(new ScrobPictureLink
                {
                    ScrobUserId = scrobId,
                    JellyfinUserId = entries[i].UserId.ToString("N"),
                    ImageTag = picture.LastModified.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                });
            }
        }

        return links;
    }

    private static async Task<int?> ScrobIdFor(HttpClient client, string baseUrl, string apiKey)
    {
        var cacheKey = baseUrl + "\n" + apiKey;
        if (_scrobIdByKey.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        if (_failedUntil.TryGetValue(cacheKey, out var until) && DateTime.UtcNow < until)
        {
            return null;
        }

        var scrobId = await LookUpAsync(client, baseUrl, apiKey).ConfigureAwait(false);
        if (scrobId is int id)
        {
            _scrobIdByKey[cacheKey] = id;
            _failedUntil.TryRemove(cacheKey, out _);
        }
        else
        {
            _failedUntil[cacheKey] = DateTime.UtcNow + RetryFailedAfter;
        }

        return scrobId;
    }

    private static async Task<int?> LookUpAsync(HttpClient client, string baseUrl, string apiKey)
    {
        try
        {
            // The client's timeout stops at the headers; this one covers the body too.
            using var deadline = new CancellationTokenSource(client.Timeout);
            var url = $"{baseUrl}/api/proxy/auth/me?api_key={Uri.EscapeDataString(apiKey)}";
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await ServiceHttp.ReadLimitedAsync(response.Content, deadline.Token).ConfigureAwait(false);
            if (json == null)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("id", out var id)
                && id.TryGetInt32(out var scrobId))
            {
                return scrobId;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or System.IO.IOException)
        {
            // Unreachable or not a Scrob answer: left out, tried again later.
        }

        return null;
    }
}

/// <summary>
/// One Scrob account and the Jellyfin user it belongs to.
/// </summary>
public class ScrobPictureLink
{
    /// <summary>
    /// Gets or sets the Scrob user id.
    /// </summary>
    public int ScrobUserId { get; set; }

    /// <summary>
    /// Gets or sets the Jellyfin user id (32 hex digits, no dashes, as Jellyfin's own API writes it).
    /// </summary>
    public string JellyfinUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a tag that changes whenever the Jellyfin picture does, so the app fetches it again.
    /// </summary>
    public string ImageTag { get; set; } = string.Empty;
}
