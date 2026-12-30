using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Fetches a service call for the app through <see cref="ServiceCache"/>:
/// a fresh enough entry is answered from disk; otherwise the call is made,
/// a successful answer is stored, and it is passed back. Only the status,
/// body and content type go back to the app, never the service's own headers.
/// </summary>
internal static class CachedFetch
{
    /// <summary>
    /// Answers from the cache, or fetches and stores.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="buildRequest">Builds the outgoing call (credentials included).</param>
    /// <param name="cacheKey">The entry's key; null to not cache this call.</param>
    /// <param name="maxAge">How old a stored answer may be; null for no limit.</param>
    /// <param name="maxBytes">The largest answer accepted.</param>
    /// <param name="serviceName">The service's name for error messages.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="onStored">Called after a fetched answer has been stored in the cache.</param>
    /// <param name="clean">Changes the answer's body before it is stored or passed on (removing e-mail addresses, say).</param>
    /// <returns>The answer.</returns>
    public static async Task<IActionResult> SendAsync(
        IHttpClientFactory httpClientFactory,
        Func<HttpRequestMessage> buildRequest,
        string? cacheKey,
        TimeSpan? maxAge,
        long maxBytes,
        string serviceName,
        CancellationToken cancellationToken,
        Action? onStored = null,
        Func<byte[], byte[]>? clean = null)
    {
        var cache = Plugin.Instance?.Cache;
        if (cacheKey != null && cache?.TryGet(cacheKey, maxAge) is { } hit)
        {
            return new PhysicalFileResult(hit.BodyPath, hit.ContentType);
        }

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        try
        {
            using var outgoing = buildRequest();
            using var response = await client.SendAsync(outgoing, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength > maxBytes)
            {
                return new StatusCodeResult(502);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var body = await ProxyGuard.ReadLimitedAsync(stream, maxBytes, cancellationToken).ConfigureAwait(false);
            if (body == null)
            {
                return new StatusCodeResult(502);
            }

            if (clean != null)
            {
                body = clean(body);
            }

            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            if (response.IsSuccessStatusCode && cacheKey != null)
            {
                if (cache?.Put(cacheKey, contentType, body) == true)
                {
                    onStored?.Invoke();
                }
            }

            var status = (int)response.StatusCode;
            return status == 200 ? new FileContentResult(body, contentType) : new StatusBodyResult(status, body, contentType);
        }
        catch (HttpRequestException)
        {
            return new ObjectResult(serviceName + " couldn't be reached.") { StatusCode = 502 };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ObjectResult(serviceName + " took too long to answer.") { StatusCode = 504 };
        }
    }

    /// <summary>
    /// For pictures: a cached copy is sent from disk; otherwise the service's
    /// answer is passed on to the app as it arrives and written to the cache
    /// at the same time, so the first device to load a picture doesn't wait
    /// for the whole of it to reach the server first. Only a complete answer
    /// is kept.
    /// </summary>
    /// <param name="context">The app's request.</param>
    /// <param name="cache">The cache; null to pass the answer on without keeping it.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="buildRequest">Builds the outgoing call.</param>
    /// <param name="cacheKey">The entry's key.</param>
    /// <param name="maxBytes">The largest answer accepted.</param>
    /// <param name="serviceName">The service's name for error messages.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="onStored">Called after a fetched answer has been stored in the cache.</param>
    /// <returns>The answer, or an empty result once it has been streamed.</returns>
    public static async Task<IActionResult> StreamAsync(
        HttpContext context,
        ServiceCache? cache,
        IHttpClientFactory httpClientFactory,
        Func<HttpRequestMessage> buildRequest,
        string cacheKey,
        long maxBytes,
        string serviceName,
        CancellationToken cancellationToken,
        Action? onStored = null)
    {
        if (cache?.TryGet(cacheKey, null) is { } hit)
        {
            return new PhysicalFileResult(hit.BodyPath, hit.ContentType);
        }

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        HttpResponseMessage response;
        try
        {
            using var outgoing = buildRequest();
            response = await client.SendAsync(outgoing, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return new ObjectResult(serviceName + " couldn't be reached.") { StatusCode = 502 };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ObjectResult(serviceName + " took too long to answer.") { StatusCode = 504 };
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxBytes)
            {
                return new StatusCodeResult(response.IsSuccessStatusCode ? 502 : (int)response.StatusCode);
            }

            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var temp = cache?.Enabled == true ? cache.NewTempFile() : null;
            var complete = false;
            try
            {
                context.Response.StatusCode = 200;
                context.Response.ContentType = contentType;
                if (response.Content.Headers.ContentLength is { } length)
                {
                    context.Response.ContentLength = length;
                }

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var copy = temp == null ? null : File.Create(temp);
                var chunk = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        // Too late for an error status: end the response unfinished.
                        context.Abort();
                        return new EmptyResult();
                    }

                    if (copy != null)
                    {
                        await copy.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }

                    await context.Response.Body.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                complete = true;
            }
            catch (IOException) when (!complete)
            {
                // The service or the app went away part-way: nothing is kept.
                context.Abort();
                return new EmptyResult();
            }
            finally
            {
                if (temp != null && !complete)
                {
                    TryDelete(temp);
                }
            }

            if (temp != null)
            {
                if (cache!.Adopt(cacheKey, contentType, temp) != null)
                {
                    onStored?.Invoke();
                }
                else
                {
                    TryDelete(temp);
                }
            }

            return new EmptyResult();
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// For the plugin's own use (not passed to the app): a service's answer,
    /// from the cache when fresh enough, otherwise fetched and, when
    /// successful, stored.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="buildRequest">Builds the outgoing call (credentials included).</param>
    /// <param name="cacheKey">The entry's key.</param>
    /// <param name="maxAge">How old a stored answer may be.</param>
    /// <param name="maxBytes">The largest answer accepted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status and body; status 502 and no body when the service couldn't be reached or answered too much.</returns>
    public static async Task<(int Status, byte[]? Body)> ReadAsync(
        IHttpClientFactory httpClientFactory,
        Func<HttpRequestMessage> buildRequest,
        string cacheKey,
        TimeSpan maxAge,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        var cache = Plugin.Instance?.Cache;
        if (cache?.TryGet(cacheKey, maxAge) is { } hit)
        {
            try
            {
                return (200, await File.ReadAllBytesAsync(hit.BodyPath, cancellationToken).ConfigureAwait(false));
            }
            catch (IOException)
            {
                // Removed by a trim in between: fetch it again.
            }
        }

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        try
        {
            using var outgoing = buildRequest();
            using var response = await client.SendAsync(outgoing, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength > maxBytes)
            {
                return (502, null);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var body = await ProxyGuard.ReadLimitedAsync(stream, maxBytes, cancellationToken).ConfigureAwait(false);
            if (body == null)
            {
                return (502, null);
            }

            if (response.IsSuccessStatusCode)
            {
                cache?.Put(cacheKey, response.Content.Headers.ContentType?.ToString() ?? "application/json", body);
            }

            return ((int)response.StatusCode, body);
        }
        catch (HttpRequestException)
        {
            return (502, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (504, null);
        }
    }

    /// <summary>
    /// A body with a status other than 200 (an error from the service, passed on as-is).
    /// </summary>
    private sealed class StatusBodyResult : IActionResult
    {
        private readonly int _status;
        private readonly byte[] _body;
        private readonly string _contentType;

        public StatusBodyResult(int status, byte[] body, string contentType)
        {
            _status = status;
            _body = body;
            _contentType = contentType;
        }

        public async Task ExecuteResultAsync(ActionContext context)
        {
            var response = context.HttpContext.Response;
            response.StatusCode = _status;
            response.ContentType = _contentType;
            await response.Body.WriteAsync(_body).ConfigureAwait(false);
        }
    }
}
