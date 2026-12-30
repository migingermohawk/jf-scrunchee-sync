using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// What every service proxy (Seerr, TMDB, Forgejo) does the same way: reading
/// the app's request body within a limit, the response headers that keep a
/// passed-on answer from being run as a page on the Jellyfin address, and
/// removing e-mail addresses from a service's JSON.
/// </summary>
internal static class ProxyGuard
{
    /// <summary>
    /// The largest answer read from a service whose answers aren't otherwise limited.
    /// </summary>
    public const long MaxServiceAnswerBytes = 16L * 1024 * 1024;

    /// <summary>
    /// Marks a passed-on answer as data only: the browser mustn't guess its
    /// type, and if it is ever opened as a page (an SVG, an HTML error page)
    /// it runs nothing and loads nothing.
    /// </summary>
    /// <param name="response">The response to the app.</param>
    /// <param name="sandbox">False for a file download, which a browser may refuse to save from a sandboxed answer.</param>
    public static void Harden(HttpResponse response, bool sandbox = true)
    {
        response.Headers["X-Content-Type-Options"] = "nosniff";
        if (sandbox)
        {
            response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        }
    }

    /// <summary>
    /// Reads the request body, stopping as soon as it passes
    /// <paramref name="maxBytes"/> instead of reading all of it first.
    /// </summary>
    /// <param name="request">The app's request.</param>
    /// <param name="maxBytes">The largest body accepted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The body, or null when it is larger than the limit.</returns>
    public static async Task<byte[]?> ReadBodyAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        if (request.ContentLength > maxBytes)
        {
            return null;
        }

        return await ReadLimitedAsync(request.Body, maxBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads a stream, stopping as soon as it passes <paramref name="maxBytes"/>.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="maxBytes">The largest length accepted.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The bytes, or null when there are more than the limit.</returns>
    public static async Task<byte[]?> ReadLimitedAsync(Stream stream, long maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Removes every <c>email</c> field from a service's JSON answer.
    /// </summary>
    /// <param name="json">The answer.</param>
    /// <returns>The answer without e-mail addresses; an empty object when it isn't JSON.</returns>
    public static string WithoutEmails(string json)
    {
        var root = Parse(json);
        RemoveEmails(root);
        return root?.ToJsonString() ?? "{}";
    }

    /// <summary>
    /// Removes every <c>email</c> field from a service's JSON answer.
    /// </summary>
    /// <param name="json">The answer, as UTF-8.</param>
    /// <returns>The answer without e-mail addresses; an empty object when it isn't JSON.</returns>
    public static byte[] WithoutEmails(byte[] json) =>
        Encoding.UTF8.GetBytes(WithoutEmails(Encoding.UTF8.GetString(json)));

    /// <summary>
    /// Parses JSON, or null when it isn't JSON.
    /// </summary>
    /// <param name="json">The text.</param>
    /// <returns>The parsed node, or null.</returns>
    internal static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Removes every <c>email</c> field, at any depth.
    /// </summary>
    /// <param name="node">The JSON to change in place.</param>
    internal static void RemoveEmails(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).Where(k => string.Equals(k, "email", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    obj.Remove(key);
                }

                foreach (var child in obj.Select(p => p.Value).ToList())
                {
                    RemoveEmails(child);
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    RemoveEmails(child);
                }

                break;
        }
    }
}
