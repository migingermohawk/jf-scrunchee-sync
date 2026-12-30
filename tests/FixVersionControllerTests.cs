using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ScrunchSync.Api;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

public class FixVersionControllerTests
{
    private static FixVersionController.ArrFile Candidate(int id, string baseUrl, int fileId, string path) =>
        new()
        {
            Instance = new FixVersionController.ArrInstance { Id = id, Name = $"Arr{id}", BaseUrl = baseUrl },
            ArrItemId = 10,
            FileId = fileId,
            Path = path,
        };

    [Fact]
    public void PickOwner_DeduplicatesSameServerAndFileAcrossSeerrProfiles()
    {
        var candidates = new[]
        {
            Candidate(1, "http://192.0.2.10:8989/api/v3", 42, "/tv/Daredevil/Season 02/Daredevil.S02E01.mkv"),
            Candidate(2, "HTTP://192.0.2.10:8989/api/v3", 42, "/tv/Daredevil/Season 02/Daredevil.S02E01.mkv"),
        };

        var picked = FixVersionController.PickOwner(candidates, "/media/tv/Daredevil/Season 02/Daredevil.S02E01.mkv");

        Assert.NotNull(picked);
        Assert.Equal(42, picked!.FileId);
    }

    [Fact]
    public void PickOwner_PicksMatchingFilenameAcrossDifferentServers()
    {
        var candidates = new[]
        {
            Candidate(1, "http://192.0.2.10:8989/api/v3", 42, "/tv/Daredevil/S02E01-1080p.mkv"),
            Candidate(2, "http://192.0.2.11:8989/api/v3", 99, "/tv/Daredevil/S02E01-2160p.mkv"),
        };

        var picked = FixVersionController.PickOwner(candidates, "/media/tv/Daredevil/S02E01-2160p.mkv");

        Assert.NotNull(picked);
        Assert.Equal(99, picked!.FileId);
    }

    [Fact]
    public void PickOwner_ReturnsNullWhenDifferentServersHaveSameFilename()
    {
        var candidates = new[]
        {
            Candidate(1, "http://192.0.2.10:8989/api/v3", 42, "/tv/Daredevil/S02E01.mkv"),
            Candidate(2, "http://192.0.2.11:8989/api/v3", 99, "/tv/Daredevil/S02E01.mkv"),
        };

        var picked = FixVersionController.PickOwner(candidates, "/media/tv/Daredevil/S02E01.mkv");

        Assert.Null(picked);
    }

    [Fact]
    public async Task VerifyEpisodesMonitoredAsync_ReappliesWhenSonarrUnmonitorsAsynchronously()
    {
        var requests = new List<(HttpMethod Method, string Path)>();
        var handler = new StubHandler(req =>
        {
            requests.Add((req.Method, req.RequestUri!.AbsolutePath));
            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"id\":101,\"monitored\":false}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.Accepted)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
        });

        var instance = new FixVersionController.ArrInstance
        {
            Id = 1,
            Name = "Sonarr",
            BaseUrl = "http://192.0.2.10:8989/api/v3",
            Client = new HttpClient(handler),
        };

        await FixVersionController.VerifyEpisodesMonitoredAsync(instance, new[] { 101 }, _ => Task.CompletedTask);

        Assert.Equal(2, requests.Count);
        Assert.Equal((HttpMethod.Get, "/api/v3/episode/101"), requests[0]);
        Assert.Equal((HttpMethod.Put, "/api/v3/episode/monitor"), requests[1]);
    }

    [Fact]
    public async Task VerifyEpisodesMonitoredAsync_SkipsReapplyWhenAlreadyMonitored()
    {
        var requests = new List<(HttpMethod Method, string Path)>();
        var handler = new StubHandler(req =>
        {
            requests.Add((req.Method, req.RequestUri!.AbsolutePath));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":101,\"monitored\":true}", Encoding.UTF8, "application/json"),
            };
        });

        var instance = new FixVersionController.ArrInstance
        {
            Id = 1,
            Name = "Sonarr",
            BaseUrl = "http://192.0.2.10:8989/api/v3",
            Client = new HttpClient(handler),
        };

        await FixVersionController.VerifyEpisodesMonitoredAsync(instance, new[] { 101 }, _ => Task.CompletedTask);

        Assert.Single(requests);
        Assert.Equal((HttpMethod.Get, "/api/v3/episode/101"), requests[0]);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
