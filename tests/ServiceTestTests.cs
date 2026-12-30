using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-23 (BACKLOG-AB14): the Test buttons give a plain answer for Seerr, TMDB, Scrob,
/// Forgejo and Trakt, with the typed-in values or the saved ones.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class ServiceTestTests : IDisposable
{
    private const string Seerr = "http://seerr.example.com";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-test-test-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServers _servers = new();
    private readonly PluginConfiguration _config = new() { SeerrBaseUrl = Seerr, SeerrApiKey = "saved-seerr-key", TmdbApiKey = "saved-tmdb-key", TraktClientId = "trakt-id" };

    public ServiceTestTests()
    {
        ControllerTestKit.InstallPlugin(_config, _root);
        _servers.Answer("GET", $"{Seerr}/api/v1/status", HttpStatusCode.OK, "{\"version\":\"2.7.3\"}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Seerr_with_the_saved_key()
    {
        _servers.Answer("GET", $"{Seerr}/api/v1/settings/about", HttpStatusCode.OK, "{}");

        var result = await Test("seerr");

        Assert.True(result.Ok);
        Assert.Equal("Seerr answered (version 2.7.3); the key works.", result.Message);
        Assert.Equal(new[] { "saved-seerr-key" }, _servers.SentKeys);
    }

    [Fact]
    public async Task Seerr_with_a_typed_in_key_it_refuses()
    {
        _servers.Answer("GET", $"{Seerr}/api/v1/settings/about", HttpStatusCode.Forbidden, "{}");

        var result = await Test("seerr", new ServiceTestRequest { ApiKey = "typed-key" });

        Assert.False(result.Ok);
        Assert.StartsWith("Seerr answered (version 2.7.3), but it refused the key.", result.Message, StringComparison.Ordinal);
        Assert.Equal(new[] { "typed-key" }, _servers.SentKeys);
    }

    [Theory]
    [InlineData("seerr.example.com:5055", "Seerr address: it must start with http:// or https://")]
    [InlineData("http://unreachable.example.com", "Couldn't reach Seerr at that address.")]
    [InlineData("http://redirects.example.com", "Seerr answered with a redirect")]
    [InlineData("http://other.example.com", "Something answered at that address (HTTP 200), but not Seerr.")]
    public async Task Seerr_problems_are_said_plainly(string address, string start)
    {
        _servers.Answer("GET", "http://unreachable.example.com/api/v1/status", () => throw new HttpRequestException("refused"));
        _servers.Answer("GET", "http://redirects.example.com/api/v1/status", HttpStatusCode.Found, string.Empty);
        _servers.Answer("GET", "http://other.example.com/api/v1/status", HttpStatusCode.OK, "<html></html>");

        var result = await Test("seerr", new ServiceTestRequest { BaseUrl = address });

        Assert.False(result.Ok);
        Assert.StartsWith(start, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tmdb_accepts_or_refuses_the_key()
    {
        _servers.Answer("GET", "https://api.themoviedb.org/3/configuration?api_key=saved-tmdb-key", HttpStatusCode.OK, "{}");
        _servers.Answer("GET", "https://api.themoviedb.org/3/configuration?api_key=wrong", HttpStatusCode.Unauthorized, "{}");

        Assert.Equal((true, "TMDB accepted the key."), Pair(await Test("tmdb")));
        Assert.Equal((false, "TMDB refused the key."), Pair(await Test("tmdb", new ServiceTestRequest { ApiKey = "wrong" })));
    }

    [Fact]
    public async Task Trakt_checks_the_client_id()
    {
        _servers.Answer("GET", "https://api.trakt.tv/movies/trending?limit=1", () =>
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        });

        var result = await Test("trakt");

        Assert.True(result.Ok);
        Assert.StartsWith("Trakt accepted the client ID.", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Forgejo_answers_but_the_token_cant_read()
    {
        _servers.Answer("GET", "http://forgejo.example.com/api/v1/version", HttpStatusCode.OK, "{\"version\":\"11.0.1\"}");
        _servers.Answer("GET", $"http://forgejo.example.com/api/v1/repos/{ForgejoProxyRules.Repository}", HttpStatusCode.NotFound, "{}");

        var forgejo = await Test("forgejo", new ServiceTestRequest { BaseUrl = "http://forgejo.example.com", ApiKey = "token" });
        var unset = await Test("forgejo");

        Assert.False(forgejo.Ok);
        Assert.Contains("can't read", forgejo.Message, StringComparison.Ordinal);
        Assert.StartsWith("No Forgejo address is set.", unset.Message, StringComparison.Ordinal);
    }

    /// <summary>Answers as a real Scrob does: without a key, auth/me goes to the login page.</summary>
    [Theory]
    [InlineData("http://scrob.example.com", null, true, "Scrob answered.")]
    [InlineData("http://scrob.example.com/", null, true, "Scrob answered.")]
    [InlineData("http://new.example.com", null, true, "Scrob answered.")]
    [InlineData("http://scrob.example.com", "good", true, "Scrob accepted the key.")]
    [InlineData("http://scrob.example.com", "wrong", false, "Scrob refused the key.")]
    [InlineData("http://redirects.example.com", null, false, "Scrob answered with a redirect, which Scrunchee Sync doesn't follow. Enter the address it redirects to.")]
    [InlineData("http://page.example.com", null, false, "Something answered at that address (HTTP 200), but not Scrob.")]
    [InlineData("http://json.example.com", null, false, "Something answered at that address (HTTP 200), but not Scrob.")]
    [InlineData("http://locked.example.com", null, false, "Something answered at that address (HTTP 401), but not Scrob.")]
    public async Task Scrob_with_and_without_a_key(string address, string? key, bool ok, string message)
    {
        const string Auth = "/api/proxy/auth";
        _servers.Answer("GET", $"http://scrob.example.com{Auth}/me", HttpStatusCode.Found, string.Empty);
        _servers.Answer("GET", $"http://scrob.example.com{Auth}/has-users", HttpStatusCode.OK, "{\"has_users\":true}");
        _servers.Answer("GET", $"http://scrob.example.com{Auth}/me?api_key=good", HttpStatusCode.OK, "{\"id\":1}");
        _servers.Answer("GET", $"http://scrob.example.com{Auth}/me?api_key=wrong", HttpStatusCode.Unauthorized, "{}");
        _servers.Answer("GET", $"http://new.example.com{Auth}/has-users", HttpStatusCode.OK, "{\"has_users\":false}");
        _servers.Answer("GET", $"http://redirects.example.com{Auth}/has-users", HttpStatusCode.MovedPermanently, string.Empty);
        _servers.Answer("GET", $"http://page.example.com{Auth}/has-users", HttpStatusCode.OK, "<html></html>");
        _servers.Answer("GET", $"http://json.example.com{Auth}/has-users", HttpStatusCode.OK, "[]");
        _servers.Answer("GET", $"http://locked.example.com{Auth}/has-users", HttpStatusCode.Unauthorized, "{}");

        var result = await Test("scrob", new ServiceTestRequest { BaseUrl = address, ApiKey = key });

        Assert.Equal((ok, message), Pair(result));
    }

    [Fact]
    public async Task Nothing_else_can_be_tested_and_it_is_for_administrators_only()
    {
        var result = await new ServiceTestController(new ServiceHttp(_servers)).WithRequest().Test("jellyfin", null);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        var authorize = Assert.Single(typeof(ServiceTestController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        Assert.Equal(Policies.RequiresElevation, ((AuthorizeAttribute)authorize).Policy);
    }

    private static (bool, string) Pair(ServiceTestResult r) => (r.Ok, r.Message);

    private async Task<ServiceTestResult> Test(string service, ServiceTestRequest? body = null) =>
        (await new ServiceTestController(new ServiceHttp(_servers)).WithRequest().Test(service, body)).Value!;
}
