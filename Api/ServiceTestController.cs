using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The settings page's Test buttons (SYNC-23): a plain answer right after an address or key is
/// typed in ("Seerr answered, version 2.7.3; the key works", "TMDB refused the key"), instead of
/// finding out from a broken app. Tests what the page sends, or what is saved when it sends
/// nothing; a key left blank means the saved one. Administrators only. Nothing is saved.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin/test")]
[Produces("application/json")]
[Authorize(Policy = Policies.RequiresElevation)]
public class ServiceTestController : ControllerBase
{
    private const string TmdbApi = "https://api.themoviedb.org/3";
    private const string TraktApi = "https://api.trakt.tv";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceTestController"/> class.
    /// </summary>
    public ServiceTestController()
        : this(ServiceHttp.Shared)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceTestController"/> class with its own
    /// way of reaching the services (tests).
    /// </summary>
    /// <param name="http">Sends the calls.</param>
    internal ServiceTestController(ServiceHttp http)
    {
        _http = http;
    }

    /// <summary>
    /// Tests one service: <c>seerr</c>, <c>tmdb</c>, <c>scrob</c>, <c>forgejo</c> or <c>trakt</c>.
    /// </summary>
    /// <param name="service">The service.</param>
    /// <param name="body">What to test; anything left out is the saved value.</param>
    /// <returns>Whether it works, and a sentence for the page.</returns>
    [HttpPost("{service}")]
    public async Task<ActionResult<ServiceTestResult>> Test([FromRoute] string service, [FromBody] ServiceTestRequest? body)
    {
        var config = Plugin.Instance!.Configuration;
        body ??= new ServiceTestRequest();
        string Pick(string? typed, string saved) => string.IsNullOrWhiteSpace(typed) ? saved : typed.Trim();
        return service.ToLowerInvariant() switch
        {
            "seerr" => await TestSeerrAsync(Pick(body.BaseUrl, config.SeerrBaseUrl), Pick(body.ApiKey, config.SeerrApiKey)).ConfigureAwait(false),
            "tmdb" => await TestTmdbAsync(Pick(body.ApiKey, config.TmdbApiKey)).ConfigureAwait(false),
            "scrob" => await TestScrobAsync(Pick(body.BaseUrl, config.ScrobBaseUrl), Pick(body.ApiKey, string.Empty)).ConfigureAwait(false),
            "forgejo" => await TestForgejoAsync(Pick(body.BaseUrl, config.ForgejoBaseUrl), Pick(body.ApiKey, config.ForgejoApiKey)).ConfigureAwait(false),
            "trakt" => await TestTraktAsync(Pick(body.ClientId, config.TraktClientId)).ConfigureAwait(false),
            _ => NotFound("Seerr, TMDB, Scrob, Forgejo and Trakt can be tested."),
        };
    }

    private static ServiceTestResult Result(bool ok, string message) => new() { Ok = ok, Message = message };

    /// <summary>
    /// What to say when a service didn't answer as hoped, or null when it answered (2xx).
    /// </summary>
    private static string? Trouble(string name, ServiceAnswer answer) =>
        answer.NoAnswer && answer.Status == HttpStatusCode.GatewayTimeout ? $"{name} didn't answer in time."
        : answer.NoAnswer ? $"Couldn't reach {name} at that address."
        : answer.TooLarge ? $"{name}'s answer was too large; is that the right address?"
        : answer.IsRedirect ? $"{name} answered with a redirect, which Scrunchee Sync doesn't follow. Enter the address it redirects to."
        : null;

    private static string? Version(ServiceAnswer answer)
    {
        using var doc = ServiceHttp.ParseOrNull(answer.Body);
        return doc == null ? null : ServiceHttp.StringOrNull(doc.RootElement, "version");
    }

    private async Task<ServiceTestResult> TestSeerrAsync(string baseUrl, string key)
    {
        if (string.IsNullOrEmpty(baseUrl))
        {
            return Result(false, "No Seerr address is set.");
        }

        if (SettingsCheck.AddressProblem(baseUrl) is string why)
        {
            return Result(false, "Seerr address: " + why);
        }

        var root = baseUrl.TrimEnd('/');
        var status = await ServiceHttp.SendAsync(_http.Client(Timeout), HttpMethod.Get, $"{root}/api/v1/status", null, HttpContext.RequestAborted).ConfigureAwait(false);
        if (Trouble("Seerr", status) is string trouble)
        {
            return Result(false, trouble);
        }

        var version = status.IsSuccess ? Version(status) : null;
        if (version == null)
        {
            return Result(false, $"Something answered at that address (HTTP {(int)status.Status}), but not Seerr.");
        }

        if (string.IsNullOrEmpty(key))
        {
            return Result(false, $"Seerr answered (version {version}), but no API key is set.");
        }

        var about = await ServiceHttp.SendAsync(_http.Client(key, Timeout), HttpMethod.Get, $"{root}/api/v1/settings/about", null, HttpContext.RequestAborted).ConfigureAwait(false);
        return about.IsSuccess
            ? Result(true, $"Seerr answered (version {version}); the key works.")
            : about.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? Result(false, $"Seerr answered (version {version}), but it refused the key. Use the API key from Seerr's Settings, General.")
                : Result(false, Trouble("Seerr", about) ?? $"Seerr answered (version {version}), but checking the key gave HTTP {(int)about.Status}.");
    }

    private async Task<ServiceTestResult> TestTmdbAsync(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return Result(false, "No TMDB key is set.");
        }

        // A v4 read access token goes in the Authorization header; a v3 key in the query.
        var client = _http.Client(Timeout);
        var url = $"{TmdbApi}/configuration";
        if (key.StartsWith("eyJ", StringComparison.Ordinal))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
        else
        {
            url += "?api_key=" + Uri.EscapeDataString(key);
        }

        var answer = await ServiceHttp.SendAsync(client, HttpMethod.Get, url, null, HttpContext.RequestAborted).ConfigureAwait(false);
        return answer.IsSuccess
            ? Result(true, "TMDB accepted the key.")
            : answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? Result(false, "TMDB refused the key.")
                : Result(false, Trouble("TMDB", answer) ?? $"TMDB answered HTTP {(int)answer.Status}.");
    }

    private async Task<ServiceTestResult> TestScrobAsync(string baseUrl, string key)
    {
        if (string.IsNullOrEmpty(baseUrl))
        {
            return Result(false, "No Scrob address is set.");
        }

        if (SettingsCheck.AddressProblem(baseUrl) is string why)
        {
            return Result(false, "Scrob address: " + why);
        }

        // Without a key, Scrob sends auth/me to its login page; has-users is open to anyone.
        var root = $"{baseUrl.TrimEnd('/')}/api/proxy/auth";
        var url = key.Length > 0 ? $"{root}/me?api_key={Uri.EscapeDataString(key)}" : $"{root}/has-users";
        var answer = await ServiceHttp.SendAsync(_http.Client(Timeout), HttpMethod.Get, url, null, HttpContext.RequestAborted).ConfigureAwait(false);
        if (Trouble("Scrob", answer) is string trouble)
        {
            return Result(false, trouble);
        }

        if (key.Length == 0)
        {
            using var doc = answer.IsSuccess ? ServiceHttp.ParseOrNull(answer.Body) : null;
            return doc?.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("has_users", out _)
                ? Result(true, "Scrob answered.")
                : Result(false, $"Something answered at that address (HTTP {(int)answer.Status}), but not Scrob.");
        }

        return answer.IsSuccess
            ? Result(true, "Scrob accepted the key.")
            : Result(false, answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "Scrob refused the key." : $"Scrob answered HTTP {(int)answer.Status}.");
    }

    private async Task<ServiceTestResult> TestForgejoAsync(string baseUrl, string token)
    {
        if (string.IsNullOrEmpty(baseUrl))
        {
            return Result(false, "No Forgejo address is set. Leave it blank unless this is the Scrunchee developer's own server.");
        }

        if (SettingsCheck.AddressProblem(baseUrl) is string why)
        {
            return Result(false, "Forgejo address: " + why);
        }

        var root = baseUrl.TrimEnd('/');
        var version = await ServiceHttp.SendAsync(_http.Client(Timeout), HttpMethod.Get, $"{root}/api/v1/version", null, HttpContext.RequestAborted).ConfigureAwait(false);
        if (Trouble("Forgejo", version) is string trouble)
        {
            return Result(false, trouble);
        }

        var number = version.IsSuccess ? Version(version) : null;
        if (number == null)
        {
            return Result(false, $"Something answered at that address (HTTP {(int)version.Status}), but not Forgejo.");
        }

        if (string.IsNullOrEmpty(token))
        {
            return Result(false, $"Forgejo answered (version {number}), but no token is set.");
        }

        var client = _http.Client(Timeout);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("token", token);
        var repo = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"{root}/api/v1/repos/{ForgejoProxyRules.Repository}", null, HttpContext.RequestAborted).ConfigureAwait(false);
        return repo.IsSuccess
            ? Result(true, $"Forgejo answered (version {number}); the token can read {ForgejoProxyRules.Repository}.")
            : Result(false, Trouble("Forgejo", repo) ?? $"Forgejo answered (version {number}), but the token can't read {ForgejoProxyRules.Repository} (HTTP {(int)repo.Status}).");
    }

    private async Task<ServiceTestResult> TestTraktAsync(string clientId)
    {
        if (string.IsNullOrEmpty(clientId))
        {
            return Result(false, "No Trakt client ID is set.");
        }

        var client = _http.Client(Timeout);
        client.DefaultRequestHeaders.Add("trakt-api-version", "2");
        client.DefaultRequestHeaders.Add("trakt-api-key", clientId);
        var answer = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"{TraktApi}/movies/trending?limit=1", null, HttpContext.RequestAborted).ConfigureAwait(false);
        return answer.IsSuccess
            ? Result(true, "Trakt accepted the client ID. The client secret is checked when someone signs in to Trakt.")
            : answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? Result(false, "Trakt refused the client ID.")
                : Result(false, Trouble("Trakt", answer) ?? $"Trakt answered HTTP {(int)answer.Status}.");
    }
}

/// <summary>
/// What a Test button sends: the values in the page's fields, or nothing for what is saved.
/// </summary>
public class ServiceTestRequest
{
    /// <summary>Gets or sets the address to test (Seerr, Scrob, Forgejo).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Gets or sets the key or token to test; blank tests the saved one.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Gets or sets the Trakt client ID to test.</summary>
    public string? ClientId { get; set; }
}

/// <summary>
/// A Test button's answer.
/// </summary>
public class ServiceTestResult
{
    /// <summary>Gets or sets a value indicating whether the service works with these values.</summary>
    public bool Ok { get; set; }

    /// <summary>Gets or sets a sentence for the page.</summary>
    public string Message { get; set; } = string.Empty;
}
