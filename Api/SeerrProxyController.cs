using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Passes the app's Seerr calls on to Seerr, so the server's Seerr API key
/// (a full Seerr admin key) never leaves the server. Each call is made as the
/// caller's own Seerr account (their pairing on the plugin page), so Seerr
/// applies that account's permissions, and only the calls in
/// <see cref="SeerrProxyRules"/> are passed on. The one exception is the list
/// of everyone's requests (header <c>X-Scrunchee-Scope: server</c>), read as
/// Seerr's admin account, showing only who each requester is (no e-mail
/// addresses or other account details).
/// The route ends in <c>/api/v1</c> so the app's Seerr paths map onto it
/// unchanged.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/seerr/api/v1")]
[Authorize]
public class SeerrProxyController : ControllerBase
{
    private const int MaxRequestBytes = 64 * 1024;
    private const string ScopeHeader = "X-Scrunchee-Scope";
    private const string SeerrAdminUserId = "1";

    // Seerr's key is a custom header, which .NET keeps when it follows a
    // redirect (it drops only Authorization), so this client follows none:
    // a redirect to another host would otherwise take the admin key with it.
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(60),
    };

    private readonly IAuthorizationContext _authContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrProxyController"/> class.
    /// </summary>
    /// <param name="authContext">The authorization context.</param>
    public SeerrProxyController(IAuthorizationContext authContext)
    {
        _authContext = authContext;
    }

    /// <summary>
    /// A Seerr read, e.g. <c>GET /ScrunchSync/v1/seerr/api/v1/discover/trending?page=1</c>.
    /// </summary>
    /// <param name="path">The Seerr path after <c>/api/v1/</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Seerr's response.</returns>
    [HttpGet("{*path}")]
    public Task<IActionResult> Get([FromRoute] string? path, CancellationToken cancellationToken) =>
        ForwardAsync(HttpMethod.Get, path, cancellationToken);

    /// <summary>
    /// A Seerr write; only making a request is allowed.
    /// </summary>
    /// <param name="path">The Seerr path after <c>/api/v1/</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Seerr's response.</returns>
    [HttpPost("{*path}")]
    public Task<IActionResult> Post([FromRoute] string? path, CancellationToken cancellationToken) =>
        ForwardAsync(HttpMethod.Post, path, cancellationToken);

    private async Task<IActionResult> ForwardAsync(HttpMethod method, string? path, CancellationToken cancellationToken)
    {
        ProxyGuard.Harden(Response);
        if (!SeerrProxyRules.IsAllowed(method.Method, path))
        {
            return StatusCode(403, "That Seerr call isn't available through Scrunchee Sync.");
        }

        var config = Plugin.Instance!.Configuration;
        if (string.IsNullOrWhiteSpace(config.SeerrBaseUrl) || string.IsNullOrWhiteSpace(config.SeerrApiKey))
        {
            return StatusCode(503, "Seerr isn't configured on the server.");
        }

        var userId = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).UserId;
        var link = config.UserSeerrLinks.FirstOrDefault(l => l.UserId == userId);
        if (link == null || link.SeerrUserId <= 0)
        {
            return StatusCode(403, "This profile isn't paired to a Seerr account.");
        }

        var serverScope = string.Equals(Request.Headers[ScopeHeader].ToString(), "server", StringComparison.OrdinalIgnoreCase);
        if (serverScope && !SeerrProxyRules.MayListServerRequests(method.Method, path))
        {
            return StatusCode(403, "Only the list of requests can be read for the whole server.");
        }

        var url = $"{config.SeerrBaseUrl.TrimEnd('/')}/api/v1/{path}{Request.QueryString.Value}";
        using var outgoing = new HttpRequestMessage(method, url);
        outgoing.Headers.Add("X-Api-Key", config.SeerrApiKey);
        // The caller's own account, or the admin account for the server-wide
        // request list only: whatever X-Api-User the app sends is ignored.
        outgoing.Headers.Add(
            "X-Api-User",
            serverScope ? SeerrAdminUserId : link.SeerrUserId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        outgoing.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        if (method == HttpMethod.Post)
        {
            var requestBody = await ProxyGuard.ReadBodyAsync(Request, MaxRequestBytes, cancellationToken).ConfigureAwait(false);
            if (requestBody == null)
            {
                return StatusCode(413, "Request too large.");
            }

            outgoing.Content = new ByteArrayContent(requestBody);
            outgoing.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        try
        {
            using var response = await Client.SendAsync(outgoing, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength > ProxyGuard.MaxServiceAnswerBytes)
            {
                return StatusCode(502, "Seerr's answer is too large.");
            }

            // Status, body and type only: Seerr's cookies and other headers stay here.
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var bytes = await ProxyGuard.ReadLimitedAsync(stream, ProxyGuard.MaxServiceAnswerBytes, cancellationToken).ConfigureAwait(false);
            if (bytes == null)
            {
                return StatusCode(502, "Seerr's answer is too large.");
            }

            var body = System.Text.Encoding.UTF8.GetString(bytes);
            if (serverScope && response.IsSuccessStatusCode)
            {
                body = SeerrProxyRules.ForServerList(body);
            }

            return new ContentResult
            {
                StatusCode = (int)response.StatusCode,
                Content = body,
                ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json",
            };
        }
        catch (HttpRequestException)
        {
            return StatusCode(502, "Seerr couldn't be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return StatusCode(504, "Seerr took too long to answer.");
        }
    }
}
