using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Passes the app's Forgejo calls on (update checks, log uploads, update
/// downloads), so the server's Forgejo token never leaves the server. Only
/// the Scrunchee repository is reachable (<see cref="ForgejoProxyRules"/>).
/// Release lists and downloaded update files are kept in
/// <see cref="ServiceCache"/>, so each update is fetched from Forgejo once
/// and every other device gets it from this server. The API route ends in
/// <c>/api/v1</c> so the app's Forgejo paths map onto it unchanged.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/forgejo")]
[Authorize]
public class ForgejoProxyController : ControllerBase
{
    private const long MaxJsonBytes = 8L * 1024 * 1024;
    private const int MaxIssueBytes = 1024 * 1024;
    private const long MaxDownloadBytes = 1024L * 1024 * 1024;

    // At most two update files are fetched from Forgejo at once, and one
    // fetch per file: a second device asking for the same file waits and
    // then gets it from the cache.
    private static readonly SemaphoreSlim Downloads = new(2);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new();

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="ForgejoProxyController"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    public ForgejoProxyController(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// A Forgejo read, e.g. <c>GET /ScrunchSync/v1/forgejo/api/v1/repos/scrunchee/scrunchee-dev/releases</c>.
    /// </summary>
    /// <param name="path">The path after <c>/api/v1/</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Forgejo's answer.</returns>
    [HttpGet("api/v1/{*path}")]
    public async Task<IActionResult> Get([FromRoute] string? path, CancellationToken cancellationToken)
    {
        ProxyGuard.Harden(Response);
        var maxAge = ForgejoProxyRules.ReadMaxAge(path);
        if (maxAge == null)
        {
            return StatusCode(403, "That Forgejo call isn't available through Scrunchee Sync.");
        }

        if (!TryGetServer(out var baseUrl, out var token))
        {
            return StatusCode(503, "Forgejo isn't configured on the server.");
        }

        // Paging (page/limit) is the only query the app sends.
        var query = TmdbProxyRules.CleanQuery(
            new[] { "page", "limit" }
                .Where(n => Request.Query.ContainsKey(n))
                .Select(n => new System.Collections.Generic.KeyValuePair<string, string>(n, Request.Query[n].ToString())));
        var target = $"{baseUrl}/api/v1/{path}" + (query.Length > 0 ? "?" + query : string.Empty);
        return await CachedFetch.SendAsync(
            _httpClientFactory,
            () => Authorized(new HttpRequestMessage(HttpMethod.Get, target), token),
            "forgejo:" + target,
            maxAge,
            MaxJsonBytes,
            "Forgejo",
            cancellationToken,
            clean: ProxyGuard.WithoutEmails).ConfigureAwait(false);
    }

    /// <summary>
    /// Files an issue (the app's "send log"). Never cached. The app gets back
    /// the issue's number and address only.
    /// </summary>
    /// <param name="path">The path after <c>/api/v1/</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Forgejo's answer.</returns>
    [HttpPost("api/v1/{*path}")]
    public async Task<IActionResult> Post([FromRoute] string? path, CancellationToken cancellationToken)
    {
        ProxyGuard.Harden(Response);
        if (!ForgejoProxyRules.IsWriteAllowed(path))
        {
            return StatusCode(403, "That Forgejo call isn't available through Scrunchee Sync.");
        }

        if (!TryGetServer(out var baseUrl, out var token))
        {
            return StatusCode(503, "Forgejo isn't configured on the server.");
        }

        var body = await ProxyGuard.ReadBodyAsync(Request, MaxIssueBytes, cancellationToken).ConfigureAwait(false);
        if (body == null)
        {
            return StatusCode(413, "Request too large.");
        }

        return await CachedFetch.SendAsync(
            _httpClientFactory,
            () =>
            {
                var request = Authorized(new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/{path}"), token);
                request.Content = new ByteArrayContent(body);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                return request;
            },
            null,
            null,
            MaxJsonBytes,
            "Forgejo",
            cancellationToken,
            clean: ForgejoProxyRules.IssueSummary).ConfigureAwait(false);
    }

    /// <summary>
    /// A release file, e.g. <c>GET /ScrunchSync/v1/forgejo/download/v1.2.3/app-arm64.apk</c>.
    /// The file must be one of that release's files: the plugin looks it up
    /// in Forgejo and keeps it in the cache under Forgejo's id for it (which
    /// changes whenever the file is replaced), so later requests are answered
    /// from disk. A <c>v</c> the app adds is ignored.
    /// </summary>
    /// <param name="path">The release tag and file name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The file.</returns>
    [HttpGet("download/{*path}")]
    public async Task<IActionResult> Download([FromRoute] string? path, CancellationToken cancellationToken)
    {
        ProxyGuard.Harden(Response, sandbox: false);
        if (!ForgejoProxyRules.TrySplitDownload(path, out var tag, out var file))
        {
            return StatusCode(403, "That isn't a Scrunchee release file.");
        }

        if (!TryGetServer(out var baseUrl, out var token))
        {
            return StatusCode(503, "Forgejo isn't configured on the server.");
        }

        // The release, from the cache for five minutes like the release lists.
        var releaseUrl = $"{baseUrl}/api/v1/repos/{ForgejoProxyRules.Repository}/releases/tags/{Uri.EscapeDataString(tag)}";
        var (status, releaseBody) = await CachedFetch.ReadAsync(
            _httpClientFactory,
            () => Authorized(new HttpRequestMessage(HttpMethod.Get, releaseUrl), token),
            "forgejo:" + releaseUrl,
            TimeSpan.FromMinutes(5),
            MaxJsonBytes,
            cancellationToken).ConfigureAwait(false);
        if (status == 404)
        {
            return StatusCode(404, "That isn't a Scrunchee release file.");
        }

        if (releaseBody == null || status != 200)
        {
            return StatusCode(status >= 500 ? status : 502, "Forgejo couldn't be asked about that release.");
        }

        if (ForgejoProxyRules.FindAsset(System.Text.Encoding.UTF8.GetString(releaseBody), file) is not { } asset)
        {
            return StatusCode(404, "That isn't a Scrunchee release file.");
        }

        if (asset.Size > MaxDownloadBytes)
        {
            return StatusCode(502, "That file is too large.");
        }

        var cache = Plugin.Instance!.Cache;
        var cacheKey = $"forgejo-asset:{tag}/{file}#{asset.Id}";
        if (cache.TryGet(cacheKey, null) is { } hit)
        {
            return PhysicalFile(hit.BodyPath, hit.ContentType, file, enableRangeProcessing: true);
        }

        var fileLock = FileLocks.GetOrAdd(cacheKey, _ => new SemaphoreSlim(1, 1));
        await fileLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another request may have fetched it while this one waited.
            if (cache.TryGet(cacheKey, null) is { } stored)
            {
                return PhysicalFile(stored.BodyPath, stored.ContentType, file, enableRangeProcessing: true);
            }

            await Downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await FetchAsync(baseUrl, token, tag, file, cacheKey, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Downloads.Release();
            }
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<IActionResult> FetchAsync(string baseUrl, string token, string tag, string file, string cacheKey, CancellationToken cancellationToken)
    {
        var cache = Plugin.Instance!.Cache;
        var target = $"{baseUrl}/{ForgejoProxyRules.Repository}/releases/download/{tag}/{file}";
        var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(15);
        var temp = cache.NewTempFile();
        string contentType;
        try
        {
            using var request = Authorized(new HttpRequestMessage(HttpMethod.Get, target), token, json: false);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                DeleteQuietly(temp);
                return StatusCode((int)response.StatusCode, "Forgejo didn't return that file.");
            }

            if (response.Content.Headers.ContentLength > MaxDownloadBytes)
            {
                DeleteQuietly(temp);
                return StatusCode(502, "That file is too large.");
            }

            contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var destination = System.IO.File.Create(temp))
            {
                var chunk = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxDownloadBytes)
                    {
                        destination.Close();
                        DeleteQuietly(temp);
                        return StatusCode(502, "That file is too large.");
                    }

                    await destination.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (HttpRequestException)
        {
            DeleteQuietly(temp);
            return StatusCode(502, "Forgejo couldn't be reached.");
        }
        catch (OperationCanceledException)
        {
            DeleteQuietly(temp);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return StatusCode(504, "Forgejo took too long to answer.");
        }

        var kept = cache.Adopt(cacheKey, contentType, temp);
        if (kept != null)
        {
            return PhysicalFile(kept, contentType, file, enableRangeProcessing: true);
        }

        // Not kept (cache off, or larger than the cache): sent once, then removed.
        var stream = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        return File(stream, contentType, file, enableRangeProcessing: true);
    }

    private static bool TryGetServer(out string baseUrl, out string token)
    {
        var config = Plugin.Instance!.Configuration;
        baseUrl = config.ForgejoBaseUrl.Trim().TrimEnd('/');
        token = config.ForgejoApiKey.Trim();
        return baseUrl.Length > 0 && token.Length > 0;
    }

    private static HttpRequestMessage Authorized(HttpRequestMessage request, string token, bool json = true)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("token", token);
        if (json)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        return request;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            System.IO.File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
