using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Drawing;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Passes the app's TMDB calls and TMDB pictures on, so the server's TMDB
/// key never leaves the server. Answers and pictures are kept in
/// <see cref="ServiceCache"/> and shared by every device, so a title one
/// device has opened is answered from disk for the next. Only the calls in
/// <see cref="TmdbProxyRules"/> are passed on. The data route ends in
/// <c>/3</c> so the app's TMDB paths map onto it unchanged.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/tmdb")]
[Authorize]
public class TmdbProxyController : ControllerBase
{
    private const string ApiBase = "https://api.themoviedb.org/3/";
    private const string ImageBase = "https://image.tmdb.org/t/p/";
    private const long MaxJsonBytes = 4L * 1024 * 1024;
    private const long MaxImageBytes = 20L * 1024 * 1024;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IImageEncoder _imageEncoder;
    private readonly ILogger<TmdbProxyController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbProxyController"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="imageEncoder">Jellyfin's image encoder, for shrinking cached pictures.</param>
    /// <param name="logger">The logger.</param>
    public TmdbProxyController(IHttpClientFactory httpClientFactory, IImageEncoder imageEncoder, ILogger<TmdbProxyController> logger)
    {
        _httpClientFactory = httpClientFactory;
        _imageEncoder = imageEncoder;
        _logger = logger;
    }

    /// <summary>
    /// A TMDB read, e.g. <c>GET /ScrunchSync/v1/tmdb/3/movie/550/videos</c>.
    /// </summary>
    /// <param name="path">The TMDB path after <c>/3/</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>TMDB's answer.</returns>
    [HttpGet("3/{*path}")]
    public async Task<IActionResult> Get([FromRoute] string? path, CancellationToken cancellationToken)
    {
        ProxyGuard.Harden(Response);
        var maxAge = TmdbProxyRules.MaxAgeFor(path);
        if (maxAge == null)
        {
            return StatusCode(403, "That TMDB call isn't available through Scrunchee Sync.");
        }

        var key = Plugin.Instance!.Configuration.TmdbApiKey.Trim();
        if (key.Length == 0)
        {
            return StatusCode(503, "TMDB isn't configured on the server.");
        }

        var query = TmdbProxyRules.CleanQuery(Request.Query.SelectMany(q => q.Value.Select(v => new System.Collections.Generic.KeyValuePair<string, string>(q.Key, v ?? string.Empty))));
        var target = ApiBase + path + (query.Length > 0 ? "?" + query : string.Empty);
        return await CachedFetch.SendAsync(
            _httpClientFactory,
            () => BuildTmdbRequest(target, key),
            "tmdb:" + target,
            maxAge,
            MaxJsonBytes,
            "TMDB",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A TMDB picture, e.g. <c>GET /ScrunchSync/v1/tmdb/image/w300/abc123.jpg</c>.
    /// Pictures at one address never change, so they are kept until space runs out.
    /// The first load is passed on as it arrives from TMDB while it is saved,
    /// and a newly stored picture is then shrunk toward the admin's target
    /// size in the background (<see cref="CachedImageShrinker"/>).
    /// </summary>
    /// <param name="size">The size, e.g. <c>w300</c> or <c>original</c>.</param>
    /// <param name="file">The file name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The picture.</returns>
    [HttpGet("image/{size}/{file}")]
    public async Task<IActionResult> GetImage([FromRoute] string size, [FromRoute] string file, CancellationToken cancellationToken)
    {
        ProxyGuard.Harden(Response);
        if (!TmdbProxyRules.IsImageAllowed(size, file))
        {
            return StatusCode(403, "That isn't a TMDB picture.");
        }

        var target = ImageBase + size + "/" + file;
        var cacheKey = "tmdb-image:" + size + "/" + file;
        var plugin = Plugin.Instance!;
        var targetBytes = Math.Max(0, (long)plugin.Configuration.CacheImageTargetKb) * 1024;
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return await CachedFetch.StreamAsync(
            HttpContext,
            plugin.Cache,
            _httpClientFactory,
            () => new HttpRequestMessage(HttpMethod.Get, target),
            cacheKey,
            MaxImageBytes,
            "TMDB",
            cancellationToken,
            () => CachedImageShrinker.Queue(plugin.Cache, _imageEncoder, cacheKey, file, targetBytes, _logger)).ConfigureAwait(false);
    }

    // A v4 read access token (a JWT) goes in the Authorization header; a v3 key in the query.
    private static HttpRequestMessage BuildTmdbRequest(string target, string key)
    {
        var isReadToken = key.StartsWith("eyJ", StringComparison.Ordinal);
        var url = isReadToken ? target : target + (target.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "api_key=" + Uri.EscapeDataString(key);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (isReadToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }
}
