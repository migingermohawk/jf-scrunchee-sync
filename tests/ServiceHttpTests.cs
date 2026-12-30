using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-03 (BACKLOG-AB14): the plugin's own Seerr and Radarr/Sonarr calls follow no redirects
/// and read answers only up to the size limit.
/// </summary>
public class ServiceHttpTests
{
    [Fact]
    public async Task A_redirect_is_not_followed_so_the_key_stays_here()
    {
        var elsewhere = new TcpListener(IPAddress.Loopback, 0);
        var seerr = new TcpListener(IPAddress.Loopback, 0);
        elsewhere.Start();
        seerr.Start();
        try
        {
            var elsewherePort = ((IPEndPoint)elsewhere.LocalEndpoint).Port;
            var seerrPort = ((IPEndPoint)seerr.LocalEndpoint).Port;
            var served = ServeOnceAsync(seerr, $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{elsewherePort}/api/v1/settings/radarr\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

            // The real shared client, against a real socket.
            var client = ServiceHttp.Shared.Client("seerr-admin-key", TimeSpan.FromSeconds(10));
            var answer = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"http://127.0.0.1:{seerrPort}/api/v1/settings/radarr", null);

            Assert.Contains("X-Api-Key: seerr-admin-key", await served, StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Found, answer.Status);
            Assert.True(answer.IsRedirect);
            Assert.False(answer.IsSuccess);
            Assert.False(elsewhere.Pending());
        }
        finally
        {
            elsewhere.Stop();
            seerr.Stop();
        }
    }

    [Fact]
    public async Task A_body_that_never_finishes_ends_at_the_clients_timeout()
    {
        var seerr = new TcpListener(IPAddress.Loopback, 0);
        seerr.Start();
        using var stop = new CancellationTokenSource();
        try
        {
            var port = ((IPEndPoint)seerr.LocalEndpoint).Port;

            // Headers at once, then a body that never comes; the connection stays open.
            var served = ServeOnceAsync(seerr, "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 1000\r\n\r\n[", stop.Token);

            var client = ServiceHttp.Shared.Client("k", TimeSpan.FromSeconds(1));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var call = ServiceHttp.SendAsync(client, HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/settings/radarr", null);
            Assert.Same(call, await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(15))));
            var answer = await call;
            watch.Stop();

            Assert.True(answer.NoAnswer);
            Assert.Equal(HttpStatusCode.GatewayTimeout, answer.Status);
            Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(10));
            stop.Cancel();
            await served;
        }
        finally
        {
            seerr.Stop();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_past_the_limit_is_refused(bool saysItsLength)
    {
        var servers = new FakeServers();
        var size = ProxyGuard.MaxServiceAnswerBytes + 1;
        servers.Answer("GET", "http://seerr.example.com/api/v1/user", () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = saysItsLength ? new ByteArrayContent(new byte[size]) : new StreamContent(new Zeros(size)),
        });

        var answer = await ServiceHttp.SendAsync(new ServiceHttp(servers).Client("k", TimeSpan.FromSeconds(10)), HttpMethod.Get, "http://seerr.example.com/api/v1/user", null);

        Assert.True(answer.TooLarge);
        Assert.Equal(HttpStatusCode.BadGateway, answer.Status);
        Assert.Equal(string.Empty, answer.Body);
    }

    [Fact]
    public async Task A_service_that_cannot_be_reached_is_an_answer_not_an_exception()
    {
        var servers = new FakeServers();
        servers.Answer("GET", "http://seerr.example.com/api/v1/user", () => throw new HttpRequestException("refused"));

        var answer = await ServiceHttp.SendAsync(new ServiceHttp(servers).Client("k", TimeSpan.FromSeconds(10)), HttpMethod.Get, "http://seerr.example.com/api/v1/user", null);

        Assert.True(answer.NoAnswer);
        Assert.Equal(HttpStatusCode.BadGateway, answer.Status);
    }

    private static async Task<string> ServeOnceAsync(TcpListener listener, string response, CancellationToken holdOpenUntil = default)
    {
        using var connection = await listener.AcceptTcpClientAsync();
        var stream = connection.GetStream();
        var received = new StringBuilder();
        var buffer = new byte[8192];
        while (!received.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
            {
                break;
            }

            received.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
        if (holdOpenUntil.CanBeCanceled)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, holdOpenUntil);
            }
            catch (OperationCanceledException)
            {
                // The test is done with it.
            }
        }

        return received.ToString();
    }

    /// <summary>A stream of zeros that doesn't say how long it is.</summary>
    private sealed class Zeros : Stream
    {
        private long _left;

        public Zeros(long length) => _left = length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, _left);
            Array.Clear(buffer, offset, n);
            _left -= n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>
/// SYNC-16 (BACKLOG-AB14): an unexpected answer from Seerr or Radarr gives a message, never a
/// server error, and nothing is changed after it.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class UnexpectedAnswerTests : IDisposable
{
    private const string SeerrApi = "http://seerr.example.com/api/v1";
    private const string RadarrApi = "http://radarr.example.com:7878/api/v3";
    private const string RadarrSettings = "[{\"id\":0,\"isDefault\":true,\"is4k\":false,\"hostname\":\"radarr.example.com\",\"port\":7878,\"apiKey\":\"arr-key\"}]";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-answer-test-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _me = Guid.NewGuid();
    private readonly PluginConfiguration _config = new();
    private readonly FakeServers _servers = new();

    public UnexpectedAnswerTests()
    {
        _config.SeerrBaseUrl = "http://seerr.example.com";
        _config.SeerrApiKey = "seerr-admin-key";
        _config.UserSeerrLinks.Add(new UserSeerrLink { UserId = _me, SeerrUserId = 3 });
        ControllerTestKit.InstallPlugin(_config, _root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("{\"id\":9}")]
    [InlineData("{\"id\":9,\"requestedBy\":{\"id\":\"3\"}}")]
    [InlineData("[]")]
    public async Task A_request_answer_that_is_not_a_request_stops_the_cancel(string answer)
    {
        _servers.Answer("GET", $"{SeerrApi}/request/9", HttpStatusCode.OK, answer);

        var result = await Requests(admin: true).CancelRequest(9, deleteMedia: true);

        Assert.Equal(502, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal(new[] { $"GET {SeerrApi}/request/9" }, _servers.Calls);
    }

    [Fact]
    public async Task A_request_answer_that_is_not_a_request_stops_the_refresh()
    {
        _servers.Answer("GET", $"{SeerrApi}/request/9", HttpStatusCode.OK, "not json");

        var result = await Requests(admin: true).RefreshRequest(9);

        Assert.Equal(502, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Single(_servers.Calls);
    }

    [Fact]
    public async Task A_title_answer_that_is_not_json_stops_get_a_different_version()
    {
        _config.AllowStreamReplace = true;
        _config.TagRules.Add(new TagRule { Id = "s", Name = "Streaming", Tags = { "stream" }, OffersReplacement = true });
        _servers.Answer("GET", $"{SeerrApi}/movie/550", HttpStatusCode.OK, "<html></html>");

        var result = await Requests(admin: false).ReplaceStream(new StreamReplaceRequest { TmdbId = 550, MediaType = "movie" });

        Assert.Equal(502, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Single(_servers.Calls);
    }

    [Theory]
    [InlineData("{\"error\":\"nope\"}")]
    [InlineData("[{\"id\":0,\"isDefault\":true,\"is4k\":false,\"hostname\":\"radarr.example.com\",\"apiKey\":\"arr-key\"}]")]
    [InlineData("[1,2,3]")]
    public async Task Radarr_settings_seerr_cannot_give_leave_a_plain_cancel_in_place(string settings)
    {
        AnswerRequest(mediaStatus: 3);
        _servers.Answer("GET", $"{SeerrApi}/settings/radarr", HttpStatusCode.OK, settings);

        var result = await Requests(admin: false).CancelRequest(9, deleteMedia: false);

        Assert.False(result.Value!.Removed);
        Assert.Contains("Request left in place", result.Value.Error, StringComparison.Ordinal);
        Assert.Equal(new[] { $"GET {SeerrApi}/request/9", $"GET {SeerrApi}/settings/radarr" }, _servers.Calls);
    }

    [Fact]
    public async Task A_redirect_from_seerr_is_reported_not_followed()
    {
        AnswerRequest(mediaStatus: 3);
        _servers.Answer("GET", $"{SeerrApi}/settings/radarr", HttpStatusCode.Found, string.Empty);

        var result = await Requests(admin: true).CancelRequest(9, deleteMedia: true);

        // Radarr can't be found, and deleting media falls back to Seerr's own route.
        Assert.Contains($"DELETE {SeerrApi}/media/7/file", _servers.Calls);
        Assert.DoesNotContain(_servers.Calls, c => c.Contains("radarr.example.com", StringComparison.Ordinal));
        Assert.NotNull(result.Value);
    }

    [Fact]
    public async Task Odd_seerr_users_are_skipped_and_a_page_that_is_not_json_is_a_message()
    {
        _servers.Answer("GET", $"{SeerrApi}/user?take=200&sort=displayname", HttpStatusCode.OK, "{\"results\":[{\"id\":1,\"displayName\":\"Profile 1\"},{\"id\":\"2\"},{\"displayName\":\"no id\"},7,{\"id\":3}]}");
        var users = await Admin().GetSeerrUsers();
        Assert.Equal(new[] { (1, "Profile 1"), (3, "User 3") }, users.Value!.Select(u => (u.Id, u.DisplayName)));

        _servers.Answer("GET", $"{SeerrApi}/user?take=200&sort=displayname", HttpStatusCode.OK, "<html>login</html>");
        var refused = Assert.IsType<ObjectResult>((await Admin().GetSeerrUsers()).Result);
        Assert.Equal(502, refused.StatusCode);
        Assert.Contains("expected", (string)refused.Value!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_redirect_on_the_admin_page_says_so()
    {
        _servers.Answer("GET", $"{SeerrApi}/genres/movie", HttpStatusCode.MovedPermanently, string.Empty);

        var refused = Assert.IsType<ObjectResult>((await Admin().GetGenres()).Result);

        Assert.Equal(502, refused.StatusCode);
        Assert.Contains("redirect", (string)refused.Value!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Platforms_and_genres_of_the_wrong_shape_give_an_empty_list()
    {
        _servers.Answer("GET", $"{SeerrApi}/watchproviders/movies?watchRegion=GB", HttpStatusCode.OK, "{\"results\":[]}");
        _servers.Answer("GET", $"{SeerrApi}/watchproviders/tv?watchRegion=GB", HttpStatusCode.OK, "[{\"id\":8,\"name\":null},{\"name\":\"no id\"}]");
        _servers.Answer("GET", $"{SeerrApi}/genres/movie", HttpStatusCode.OK, "[{\"id\":28,\"name\":\"Action\"},\"x\"]");
        _servers.Answer("GET", $"{SeerrApi}/genres/tv", HttpStatusCode.OK, "{}");

        var platforms = (await Admin().GetWatchProviders()).Value!;
        var genres = (await Admin().GetGenres()).Value!;

        Assert.Equal(new[] { (8, "Provider 8") }, platforms.Select(p => (p.Id, p.Name)));
        Assert.Equal(new[] { (28, "Action") }, genres.Select(g => (g.Id, g.Name)));
    }

    [Fact]
    public async Task A_fix_status_with_answers_of_the_wrong_shape_is_still_an_answer()
    {
        _servers.Answer("GET", $"{SeerrApi}/settings/radarr", HttpStatusCode.OK, RadarrSettings);
        _servers.Answer("GET", $"{RadarrApi}/movie/5", HttpStatusCode.OK, "<html></html>");
        _servers.Answer("GET", $"{RadarrApi}/queue/details?movieId=5", HttpStatusCode.OK, "{}");
        var library = Stub.Create<ILibraryManager>((_, _) => null);
        var fix = new FixVersionController(ControllerTestKit.Caller(_me, admin: true), library, new ServiceHttp(_servers)).WithRequest();

        var status = await fix.GetStatus(isMovie: true, instanceId: 0, arrItemId: 5);

        Assert.Equal("searching", status.Value!.State);
    }

    [Fact]
    public async Task A_radarr_list_seerr_cannot_give_is_a_message()
    {
        _servers.Answer("GET", $"{SeerrApi}/settings/radarr", HttpStatusCode.OK, "{\"radarr\":[]}");
        var library = Stub.Create<ILibraryManager>((_, _) => null);
        var fix = new FixVersionController(ControllerTestKit.Caller(_me, admin: true), library, new ServiceHttp(_servers)).WithRequest();

        var status = await fix.GetStatus(isMovie: true, instanceId: 0, arrItemId: 5);

        Assert.IsType<NotFoundObjectResult>(status.Result);
    }

    private void AnswerRequest(int mediaStatus) =>
        _servers.Answer(
            "GET",
            $"{SeerrApi}/request/9",
            HttpStatusCode.OK,
            "{\"id\":9,\"type\":\"movie\",\"requestedBy\":{\"id\":3},\"media\":{\"id\":7,\"mediaType\":\"movie\",\"tmdbId\":550,\"status\":" + mediaStatus + ",\"serviceId\":0,\"externalServiceId\":42}}");

    private StreamReplaceController Requests(bool admin)
    {
        var title = new MediaBrowser.Controller.Entities.Movies.Movie { Tags = new[] { "stream" } };
        var library = Stub.Create<ILibraryManager>((m, _) => m.Name == "GetItemList" ? new List<MediaBrowser.Controller.Entities.BaseItem> { title } : null);
        return new StreamReplaceController(ControllerTestKit.Caller(_me, admin), library, new ServiceHttp(_servers)).WithRequest();
    }

    private SeerrAdminController Admin() => new SeerrAdminController(new ServiceHttp(_servers)).WithRequest();
}
