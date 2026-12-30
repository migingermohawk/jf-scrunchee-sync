using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-01 (BACKLOG-AB14): "Cancel and delete downloaded media" is for administrators and request
/// managers only, while "Cancel request" and "Get a different version" (replace-stream)
/// work for a profile exactly as before. Runs the real controller against a fake Seerr
/// and Radarr and checks every call that reaches them.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class RequestCancelTests : IDisposable
{
    private const string SeerrApi = "http://seerr.example.com/api/v1";
    private const string RadarrApi = "http://radarr.example.com:7878/api/v3";
    private const int MySeerrId = 3;
    private const int OtherSeerrId = 4;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-cancel-test-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _me = Guid.NewGuid();
    private readonly PluginConfiguration _config = new();
    private readonly FakeServers _servers = new();

    public RequestCancelTests()
    {
        _config.SeerrBaseUrl = "http://seerr.example.com";
        _config.SeerrApiKey = "seerr-admin-key";
        _config.UserSeerrLinks.Add(new UserSeerrLink { UserId = _me, SeerrUserId = MySeerrId });
        _config.AllowStreamReplace = true;
        _config.TagRules.Add(new TagRule { Id = "s", Name = "Streaming", Tags = { "stream" }, OffersReplacement = true });

        ControllerTestKit.InstallPlugin(_config, _root);

        _servers.Answer("GET", $"{SeerrApi}/settings/radarr", HttpStatusCode.OK, "[{\"id\":0,\"isDefault\":true,\"is4k\":false,\"hostname\":\"radarr.example.com\",\"port\":7878,\"useSsl\":false,\"baseUrl\":\"\",\"apiKey\":\"arr-key\"}]");
        _servers.Answer("DELETE", $"{RadarrApi}/movie/42?deleteFiles=true&addImportExclusion=false", HttpStatusCode.OK, string.Empty);
        _servers.Answer("DELETE", $"{RadarrApi}/movie/42?deleteFiles=false&addImportExclusion=false", HttpStatusCode.OK, string.Empty);
        _servers.Answer("DELETE", $"{SeerrApi}/request/9", HttpStatusCode.NoContent, string.Empty);
        _servers.Answer("DELETE", $"{SeerrApi}/media/7", HttpStatusCode.NoContent, string.Empty);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task A_profile_cannot_delete_the_downloaded_media_of_its_own_request()
    {
        AnswerRequest(requestedBy: MySeerrId, mediaStatus: 5);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: true);

        var refused = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refused.StatusCode);
        Assert.Equal("Only an administrator or a request manager can delete downloaded media.", refused.Value);
        // Refused before anything was changed: only the request was read.
        Assert.Equal(new[] { $"GET {SeerrApi}/request/9" }, _servers.Calls);
    }

    [Fact]
    public async Task A_profile_can_still_cancel_a_downloaded_request_without_deleting()
    {
        AnswerRequest(requestedBy: MySeerrId, mediaStatus: 5);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: false);

        Assert.True(result.Value!.Removed);
        Assert.Null(result.Value.Error);
        Assert.Equal(new[] { $"GET {SeerrApi}/request/9", $"DELETE {SeerrApi}/request/9" }, _servers.Calls);
    }

    [Fact]
    public async Task A_profile_can_still_cancel_a_request_that_has_not_downloaded_and_its_files_are_kept()
    {
        AnswerRequest(requestedBy: MySeerrId, mediaStatus: 3);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: false);

        Assert.True(result.Value!.Removed);
        Assert.Null(result.Value.Error);
        Assert.Equal(RemovedFromArrAndSeerr(deleteFiles: false), _servers.Calls);
    }

    [Fact]
    public async Task A_plain_cancel_keeps_the_files_for_an_administrator_too()
    {
        AnswerRequest(requestedBy: OtherSeerrId, mediaStatus: 3);

        var result = await Controller(admin: true).CancelRequest(9, deleteMedia: false);

        Assert.True(result.Value!.Removed);
        Assert.Equal(RemovedFromArrAndSeerr(deleteFiles: false), _servers.Calls);
    }

    [Fact]
    public async Task Files_imported_before_seerr_shows_the_title_as_downloaded_are_kept()
    {
        // The app thinks it has downloaded and asks to delete; Seerr hasn't caught up yet.
        AnswerRequest(requestedBy: MySeerrId, mediaStatus: 3);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: true);

        Assert.True(result.Value!.Removed);
        Assert.Equal(RemovedFromArrAndSeerr(deleteFiles: false), _servers.Calls);
    }

    [Fact]
    public async Task Without_its_radarr_a_plain_cancel_stops_instead_of_using_seerrs_file_route()
    {
        _servers.Answer("GET", $"{SeerrApi}/settings/radarr", HttpStatusCode.OK, "[]");
        AnswerRequest(requestedBy: MySeerrId, mediaStatus: 3);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: false);

        Assert.False(result.Value!.Removed);
        Assert.Contains("Request left in place", result.Value.Error, StringComparison.Ordinal);
        Assert.Equal(new[] { $"GET {SeerrApi}/request/9", $"GET {SeerrApi}/settings/radarr" }, _servers.Calls);
    }

    [Fact]
    public async Task An_administrator_can_delete_the_downloaded_media()
    {
        AnswerRequest(requestedBy: OtherSeerrId, mediaStatus: 5);

        var result = await Controller(admin: true).CancelRequest(9, deleteMedia: true);

        Assert.True(result.Value!.Removed);
        Assert.Null(result.Value.Error);
        Assert.Equal(RemovedFromArrAndSeerr(deleteFiles: true), _servers.Calls);
    }

    [Fact]
    public async Task A_request_manager_can_delete_the_downloaded_media_of_anyones_request()
    {
        _config.RequestManagerUserIds.Add(_me);
        AnswerRequest(requestedBy: OtherSeerrId, mediaStatus: 5);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: true);

        Assert.True(result.Value!.Removed);
        Assert.Null(result.Value.Error);
        Assert.Equal(RemovedFromArrAndSeerr(deleteFiles: true), _servers.Calls);
    }

    [Fact]
    public async Task Someone_elses_request_is_still_refused()
    {
        AnswerRequest(requestedBy: OtherSeerrId, mediaStatus: 3);

        var result = await Controller(admin: false).CancelRequest(9, deleteMedia: false);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal(new[] { $"GET {SeerrApi}/request/9" }, _servers.Calls);
    }

    [Fact]
    public async Task Refreshing_a_request_keeps_the_files_and_files_it_again()
    {
        AnswerRequest(requestedBy: MySeerrId, mediaStatus: 3);
        _servers.Answer("POST", $"{SeerrApi}/request", HttpStatusCode.Created, "{\"id\":10}");

        var result = await Controller(admin: false).RefreshRequest(9);

        Assert.True(result.Value!.Removed);
        Assert.True(result.Value.Requested);
        Assert.Null(result.Value.Error);
        Assert.Equal(RemovedFromArrAndSeerr(deleteFiles: false).Append($"POST {SeerrApi}/request"), _servers.Calls);
    }

    [Fact]
    public async Task Get_a_different_version_still_works_for_a_profile_that_is_not_a_request_manager()
    {
        _servers.Answer("GET", $"{SeerrApi}/movie/550", HttpStatusCode.OK, "{\"id\":550,\"mediaInfo\":{\"id\":7,\"mediaType\":\"movie\",\"tmdbId\":550,\"status\":5,\"serviceId\":0,\"externalServiceId\":42}}");
        _servers.Answer("POST", $"{SeerrApi}/request", HttpStatusCode.Created, "{\"id\":10}");

        var result = await Controller(admin: false).ReplaceStream(new StreamReplaceRequest { TmdbId = 550, MediaType = "movie" });

        Assert.True(result.Value!.Removed);
        Assert.True(result.Value.Requested);
        Assert.Null(result.Value.Error);
        Assert.Equal(
            new[]
            {
                $"GET {SeerrApi}/movie/550",
                $"GET {SeerrApi}/settings/radarr",
                $"DELETE {RadarrApi}/movie/42?deleteFiles=true&addImportExclusion=false",
                $"DELETE {SeerrApi}/media/7",
                $"POST {SeerrApi}/request",
            },
            _servers.Calls);
        Assert.Equal("{\"mediaType\":\"movie\",\"mediaId\":550,\"userId\":3}", _servers.LastBody);
    }

    private static string[] RemovedFromArrAndSeerr(bool deleteFiles) =>
        new[]
        {
            $"GET {SeerrApi}/request/9",
            $"GET {SeerrApi}/settings/radarr",
            $"DELETE {RadarrApi}/movie/42?deleteFiles={(deleteFiles ? "true" : "false")}&addImportExclusion=false",
            $"DELETE {SeerrApi}/request/9",
            $"DELETE {SeerrApi}/media/7",
        };

    private void AnswerRequest(int requestedBy, int mediaStatus) =>
        _servers.Answer(
            "GET",
            $"{SeerrApi}/request/9",
            HttpStatusCode.OK,
            "{\"id\":9,\"type\":\"movie\",\"requestedBy\":{\"id\":" + requestedBy + "},\"media\":{\"id\":7,\"mediaType\":\"movie\",\"tmdbId\":550,\"status\":" + mediaStatus + ",\"serviceId\":0,\"externalServiceId\":42}}");

    private StreamReplaceController Controller(bool admin)
    {
        var title = new Movie { Tags = new[] { "stream" } };
        var library = Stub.Create<ILibraryManager>((m, _) => m.Name == "GetItemList" ? new List<BaseItem> { title } : null);
        return new StreamReplaceController(ControllerTestKit.Caller(_me, admin), library, new ServiceHttp(_servers)).WithRequest();
    }
}
