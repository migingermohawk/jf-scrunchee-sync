using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The plugin's own calls to Seerr, Radarr and Sonarr with a stored key (cancel, refresh,
/// replace a stream copy, fix a version, the admin page's pickers). Their keys travel in a
/// custom header, which .NET keeps when it follows a redirect (it drops only Authorization),
/// so these clients follow none: a redirect to another host would otherwise take the key with
/// it. Answers are read up to <see cref="ProxyGuard.MaxServiceAnswerBytes"/>, like the Seerr
/// proxy's.
/// </summary>
internal sealed class ServiceHttp
{
    /// <summary>
    /// The one used outside tests: a shared handler that follows no redirects.
    /// </summary>
    internal static readonly ServiceHttp Shared = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    });

    private readonly HttpMessageHandler _handler;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceHttp"/> class.
    /// </summary>
    /// <param name="handler">Sends the requests; tests pass their own.</param>
    internal ServiceHttp(HttpMessageHandler handler)
    {
        _handler = handler;
    }

    /// <summary>
    /// A client that sends <paramref name="apiKey"/> as <c>X-Api-Key</c>.
    /// </summary>
    /// <param name="apiKey">The service's key.</param>
    /// <param name="timeout">How long a call may take.</param>
    /// <returns>The client; the handler is shared, so disposing it is optional.</returns>
    public HttpClient Client(string apiKey, TimeSpan timeout)
    {
        var client = Client(timeout);
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    /// <summary>
    /// A client with no key of its own (the caller adds what the service needs).
    /// </summary>
    /// <param name="timeout">How long a call may take.</param>
    /// <returns>The client.</returns>
    public HttpClient Client(TimeSpan timeout) => new(_handler, disposeHandler: false) { Timeout = timeout };

    /// <summary>
    /// Sends one call and reads the answer within the limit. Never throws for the service's
    /// sake: unreachable is 502, too slow 504, a redirect is returned as it is (3xx), and an
    /// answer past the limit is 502 with <see cref="ServiceAnswer.TooLarge"/> set. The client's
    /// timeout covers the whole call, the body included: <see cref="HttpClient.Timeout"/> alone
    /// stops at the headers, so a service that sent them and then trickled the body could
    /// otherwise hold the call open for ever.
    /// </summary>
    /// <param name="client">From <see cref="Client"/>.</param>
    /// <param name="method">The method.</param>
    /// <param name="url">The full address.</param>
    /// <param name="body">A JSON body, or null.</param>
    /// <param name="cancellationToken">Stops the call early (for reads only: a sequence that deletes something isn't cut short half way).</param>
    /// <returns>The answer.</returns>
    public static async Task<ServiceAnswer> SendAsync(HttpClient client, HttpMethod method, string url, object? body, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body != null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (client.Timeout != Timeout.InfiniteTimeSpan)
        {
            deadline.CancelAfter(client.Timeout);
        }

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            var text = await ReadLimitedAsync(response.Content, deadline.Token).ConfigureAwait(false);
            return text == null
                ? new ServiceAnswer { Status = HttpStatusCode.BadGateway, TooLarge = true }
                : new ServiceAnswer { Status = response.StatusCode, Body = text };
        }
        catch (HttpRequestException)
        {
            return new ServiceAnswer { Status = HttpStatusCode.BadGateway, NoAnswer = true };
        }
        catch (OperationCanceledException)
        {
            return new ServiceAnswer { Status = HttpStatusCode.GatewayTimeout, NoAnswer = true };
        }
        catch (System.IO.IOException)
        {
            // The connection broke while the body was being read.
            return new ServiceAnswer { Status = HttpStatusCode.BadGateway, NoAnswer = true };
        }
    }

    /// <summary>
    /// Reads an answer as text, stopping as soon as it passes the limit.
    /// </summary>
    /// <param name="content">The answer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The text, or null when it is larger than the limit.</returns>
    public static async Task<string?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > ProxyGuard.MaxServiceAnswerBytes)
        {
            return null;
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var bytes = await ProxyGuard.ReadLimitedAsync(stream, ProxyGuard.MaxServiceAnswerBytes, cancellationToken).ConfigureAwait(false);
        return bytes == null ? null : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Parses a service's answer, or null when it isn't JSON.
    /// </summary>
    /// <param name="body">The answer.</param>
    /// <returns>The document (dispose it), or null.</returns>
    public static JsonDocument? ParseOrNull(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A whole-number field, or null when it is missing or not a 32-bit number.
    /// </summary>
    /// <param name="element">A JSON object (anything else gives null).</param>
    /// <param name="name">The field.</param>
    /// <returns>The number, or null.</returns>
    public static int? IntOrNull(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var number)
            ? number
            : null;

    /// <summary>
    /// A text field, or null when it is missing or not text.
    /// </summary>
    /// <param name="element">A JSON object (anything else gives null).</param>
    /// <param name="name">The field.</param>
    /// <returns>The text, or null.</returns>
    public static string? StringOrNull(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Whether a field is JSON true (missing or anything else is false).
    /// </summary>
    /// <param name="element">A JSON object (anything else gives false).</param>
    /// <param name="name">The field.</param>
    /// <returns>True only for <c>true</c>.</returns>
    public static bool IsTrue(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.True;

    /// <summary>
    /// The items of a JSON array; nothing when it isn't one.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The items.</returns>
    public static System.Collections.Generic.IEnumerable<JsonElement> Items(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : Array.Empty<JsonElement>();
}

/// <summary>
/// One answer from Seerr, Radarr or Sonarr.
/// </summary>
internal sealed class ServiceAnswer
{
    /// <summary>Gets the status (502 when unreachable or too large, 504 when too slow).</summary>
    public HttpStatusCode Status { get; init; }

    /// <summary>Gets the body as text (empty when there was none).</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the answer was past the size limit.</summary>
    public bool TooLarge { get; init; }

    /// <summary>Gets a value indicating whether the service couldn't be reached or didn't answer in time.</summary>
    public bool NoAnswer { get; init; }

    /// <summary>Gets a value indicating whether the service answered with a redirect, which isn't followed.</summary>
    public bool IsRedirect => (int)Status is >= 300 and < 400;

    /// <summary>Gets a value indicating whether the status is 2xx.</summary>
    public bool IsSuccess => (int)Status is >= 200 and < 300;
}
