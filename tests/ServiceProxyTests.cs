using System;
using System.Collections.Generic;
using System.IO;
using Jellyfin.Plugin.ScrunchSync.Api;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

public class TmdbProxyRulesTests
{
    [Theory]
    [InlineData("movie/550/videos")]
    [InlineData("movie/550")]
    [InlineData("tv/1399")]
    [InlineData("tv/1399/credits")]
    [InlineData("movie/550/reviews")]
    [InlineData("search/company")]
    [InlineData("company/420")]
    [InlineData("network/49")]
    [InlineData("discover/movie")]
    [InlineData("genre/tv/list")]
    public void AppCallsAreAllowed(string path) => Assert.NotNull(TmdbProxyRules.MaxAgeFor(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("account")]
    [InlineData("authentication/token/new")]
    [InlineData("movie/550/rating")]
    [InlineData("movie/550/../../account")]
    [InlineData("movie/550%2Fvideos")]
    [InlineData("movie/abc/videos")]
    [InlineData("list/1")]
    public void EverythingElseIsRefused(string? path) => Assert.Null(TmdbProxyRules.MaxAgeFor(path));

    [Fact]
    public void QueryKeepsOnlyKnownNamesInAFixedOrder()
    {
        var query = TmdbProxyRules.CleanQuery(new List<KeyValuePair<string, string>>
        {
            new("query", "A24 Films"),
            new("api_key", "someone-elses-key"),
            new("page", "2"),
            new("append_to_response", "account_states"),
        });
        Assert.Equal("page=2&query=A24%20Films", query);
    }

    [Theory]
    [InlineData("w300", "abc123.jpg", true)]
    [InlineData("original", "a_b-C.png", true)]
    [InlineData("h632", "x.svg", true)]
    [InlineData("w300", "../secret.jpg", false)]
    [InlineData("w300", "abc.exe", false)]
    [InlineData("big", "abc.jpg", false)]
    [InlineData("w300", "", false)]
    public void PicturesNeedASizeAndAPlainFileName(string size, string file, bool allowed) =>
        Assert.Equal(allowed, TmdbProxyRules.IsImageAllowed(size, file));
}

public class ForgejoProxyRulesTests
{
    [Theory]
    [InlineData("repos/scrunchee/scrunchee-dev/releases")]
    [InlineData("repos/scrunchee/scrunchee-dev/labels")]
    public void ScrunchReadsAreAllowed(string path) => Assert.NotNull(ForgejoProxyRules.ReadMaxAge(path));

    [Theory]
    [InlineData("repos/scrunchee/other-repo/releases")]
    [InlineData("repos/scrunchee/scrunchee-dev/releases/latest")]
    [InlineData("repos/scrunchee/scrunchee-dev/contents/README.md")]
    [InlineData("user")]
    [InlineData("repos/search")]
    [InlineData(null)]
    public void OtherReadsAreRefused(string? path) => Assert.Null(ForgejoProxyRules.ReadMaxAge(path));

    [Fact]
    public void OnlyFilingAnIssueMayWrite()
    {
        Assert.True(ForgejoProxyRules.IsWriteAllowed("repos/scrunchee/scrunchee-dev/issues"));
        Assert.False(ForgejoProxyRules.IsWriteAllowed("repos/scrunchee/scrunchee-dev/releases"));
        Assert.False(ForgejoProxyRules.IsWriteAllowed("repos/scrunchee/other-repo/issues"));
    }

    [Theory]
    [InlineData("v0.84.0+425/scrunchee-android-arm64.apk", "v0.84.0+425", "scrunchee-android-arm64.apk")]
    [InlineData("test/aa99/scrunchee-setup.exe", "test/aa99", "scrunchee-setup.exe")]
    public void DownloadsSplitIntoTagAndFile(string path, string tag, string file)
    {
        Assert.True(ForgejoProxyRules.TrySplitDownload(path, out var t, out var f));
        Assert.Equal(tag, t);
        Assert.Equal(file, f);
    }

    private const string Release = "{\"tag_name\":\"0.84.1+426\",\"draft\":false,\"assets\":[{\"name\":\"build-info.txt\",\"uuid\":\"aaa\",\"size\":750},{\"name\":\"scrunchee-android-arm64-v8a-0.84.1+426.apk\",\"uuid\":\"b0ec\",\"size\":83331308}]}";

    [Fact]
    public void A_release_file_is_found_with_forgejos_id_and_size()
    {
        var asset = ForgejoProxyRules.FindAsset(Release, "scrunchee-android-arm64-v8a-0.84.1+426.apk");
        Assert.Equal(("b0ec", 83331308L), asset);
    }

    [Theory]
    [InlineData("scrunchee-android-armeabi-v7a-0.84.1+426.apk")]
    [InlineData("SCRUNCHEE-ANDROID-ARM64-V8A-0.84.1+426.APK")]
    public void A_file_not_in_the_release_is_not_found(string file) => Assert.Null(ForgejoProxyRules.FindAsset(Release, file));

    [Theory]
    [InlineData("{\"draft\":true,\"assets\":[{\"name\":\"a.apk\",\"uuid\":\"x\",\"size\":1}]}")]
    [InlineData("{\"assets\":[{\"name\":\"a.apk\",\"size\":1}]}")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void Drafts_files_without_an_id_and_other_answers_find_nothing(string json) =>
        Assert.Null(ForgejoProxyRules.FindAsset(json, "a.apk"));

    [Fact]
    public void A_filed_issue_comes_back_as_its_number_and_address_only()
    {
        var body = System.Text.Encoding.UTF8.GetBytes("{\"number\":12,\"html_url\":\"http://forgejo/scrunchee/scrunchee-dev/issues/12\",\"user\":{\"login\":\"autoupdater\",\"email\":\"autoupdater@example.com\"}}");
        var result = System.Text.Encoding.UTF8.GetString(ForgejoProxyRules.IssueSummary(body));
        Assert.Equal("{\"number\":12,\"html_url\":\"http://forgejo/scrunchee/scrunchee-dev/issues/12\"}", result);
    }

    [Fact]
    public void An_error_from_filing_an_issue_is_passed_on_without_e_mail_addresses()
    {
        var body = System.Text.Encoding.UTF8.GetBytes("{\"message\":\"no\",\"user\":{\"email\":\"a@example.com\"}}");
        var result = System.Text.Encoding.UTF8.GetString(ForgejoProxyRules.IssueSummary(body));
        Assert.DoesNotContain("example.com", result, StringComparison.Ordinal);
        Assert.Contains("\"message\":\"no\"", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("scrunchee.apk")]
    [InlineData("v1/../../../etc/passwd")]
    [InlineData("v1/%2e%2e/x.apk")]
    [InlineData("v1/")]
    [InlineData("v1/a b.apk")]
    [InlineData(null)]
    public void BadDownloadPathsAreRefused(string? path) => Assert.False(ForgejoProxyRules.TrySplitDownload(path, out _, out _));
}

public sealed class ServiceCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-cache-test-" + Guid.NewGuid().ToString("N"));
    private long _max = 1000;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ServiceCache NewCache() => new(_root, () => _max);

    [Fact]
    public void StoredEntriesAreReturned()
    {
        var cache = NewCache();
        cache.Put("a", "image/jpeg", new byte[] { 1, 2, 3 });
        var hit = cache.TryGet("a", null);
        Assert.NotNull(hit);
        Assert.Equal("image/jpeg", hit!.ContentType);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(hit.BodyPath));
        Assert.Null(cache.TryGet("b", null));
    }

    [Fact]
    public void OldEntriesAreMissesPastTheirAge()
    {
        var cache = NewCache();
        cache.Put("a", "application/json", new byte[] { 1 });
        Assert.NotNull(cache.TryGet("a", TimeSpan.FromHours(1)));
        Assert.Null(cache.TryGet("a", TimeSpan.Zero - TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TrimRemovesTheLeastRecentlyUsedFirst()
    {
        _max = 10_000;
        var cache = NewCache();
        cache.Put("old", "x", new byte[300]);
        cache.Put("used", "x", new byte[300]);
        cache.Put("new", "x", new byte[300]);
        var oldBody = cache.TryGet("old", null)!.BodyPath;
        var usedBody = cache.TryGet("used", null)!.BodyPath;
        var newBody = cache.TryGet("new", null)!.BodyPath;
        File.SetLastWriteTimeUtc(oldBody, DateTime.UtcNow.AddHours(-3));
        File.SetLastWriteTimeUtc(newBody, DateTime.UtcNow.AddHours(-1));
        File.SetLastWriteTimeUtc(usedBody, DateTime.UtcNow.AddHours(-2));

        // Room for two entries (with their small metadata files) at 90%.
        _max = 850;
        cache.Trim();

        Assert.False(File.Exists(oldBody));
        Assert.True(File.Exists(newBody));
        Assert.True(cache.Stats().Bytes <= 850);
    }

    [Fact]
    public void ZeroTurnsTheCacheOff()
    {
        _max = 0;
        var cache = NewCache();
        cache.Put("a", "x", new byte[] { 1 });
        Assert.Null(cache.TryGet("a", null));
        Assert.False(cache.Enabled);
    }

    [Fact]
    public void AnEntryLargerThanTheCacheIsNotStored()
    {
        _max = 100;
        var cache = NewCache();
        cache.Put("big", "x", new byte[200]);
        Assert.Null(cache.TryGet("big", null));
    }

    [Fact]
    public void ClearEmptiesIt()
    {
        var cache = NewCache();
        cache.Put("a", "x", new byte[10]);
        cache.Clear();
        Assert.Null(cache.TryGet("a", null));
        Assert.Equal(0, cache.Stats().Entries);
    }
}

public class ProxyGuardTests
{
    [Theory]
    [InlineData(10, 10, true)]
    [InlineData(11, 10, false)]
    [InlineData(200_000, 64 * 1024, false)]
    public async System.Threading.Tasks.Task Bodies_past_the_limit_are_refused_without_reading_them_all(int length, int max, bool accepted)
    {
        using var stream = new MemoryStream(new byte[length]);
        var result = await ProxyGuard.ReadLimitedAsync(stream, max, System.Threading.CancellationToken.None);
        Assert.Equal(accepted, result != null);
        if (!accepted)
        {
            // Stopped once past the limit rather than reading to the end.
            Assert.True(stream.Position < length || length <= 81920);
        }
    }

    [Fact]
    public async System.Threading.Tasks.Task A_declared_length_past_the_limit_is_refused_before_reading()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.ContentLength = 1_000_000;
        context.Request.Body = new MemoryStream(new byte[10]);
        var result = await ProxyGuard.ReadBodyAsync(context.Request, 64 * 1024, System.Threading.CancellationToken.None);
        Assert.Null(result);
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public void Answers_are_marked_as_data_and_downloads_skip_the_sandbox()
    {
        var page = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        ProxyGuard.Harden(page);
        Assert.Equal("nosniff", page.Headers["X-Content-Type-Options"].ToString());
        Assert.Contains("sandbox", page.Headers["Content-Security-Policy"].ToString(), StringComparison.Ordinal);

        var download = new Microsoft.AspNetCore.Http.DefaultHttpContext().Response;
        ProxyGuard.Harden(download, sandbox: false);
        Assert.Equal("nosniff", download.Headers["X-Content-Type-Options"].ToString());
        Assert.False(download.Headers.ContainsKey("Content-Security-Policy"));
    }
}

public sealed class PictureStreamingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-stream-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class Answer : System.Net.Http.HttpMessageHandler
    {
        private readonly System.Net.HttpStatusCode _status;
        private readonly byte[] _body;

        public Answer(System.Net.HttpStatusCode status, byte[] body)
        {
            _status = status;
            _body = body;
        }

        public int Calls { get; private set; }

        protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancellationToken)
        {
            Calls++;
            var response = new System.Net.Http.HttpResponseMessage(_status) { Content = new System.Net.Http.ByteArrayContent(_body) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            return System.Threading.Tasks.Task.FromResult(response);
        }
    }

    private sealed class Factory : System.Net.Http.IHttpClientFactory
    {
        private readonly System.Net.Http.HttpMessageHandler _handler;

        public Factory(System.Net.Http.HttpMessageHandler handler) => _handler = handler;

        public System.Net.Http.HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private static Microsoft.AspNetCore.Http.DefaultHttpContext NewContext()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static System.Threading.Tasks.Task<Microsoft.AspNetCore.Mvc.IActionResult> Stream(Microsoft.AspNetCore.Http.HttpContext context, ServiceCache? cache, Answer answer, long max = 1000, Action? onStored = null) =>
        CachedFetch.StreamAsync(
            context,
            cache,
            new Factory(answer),
            () => new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://image.example.com/t/p/w300/a.jpg"),
            "tmdb-image:w300/a.jpg",
            max,
            "TMDB",
            System.Threading.CancellationToken.None,
            onStored);

    [Fact]
    public async System.Threading.Tasks.Task The_first_load_is_passed_on_and_kept_and_the_next_comes_from_disk()
    {
        var cache = new ServiceCache(_root, () => 10_000);
        var answer = new Answer(System.Net.HttpStatusCode.OK, new byte[] { 1, 2, 3, 4 });
        var stored = false;
        var context = NewContext();

        var first = await Stream(context, cache, answer, onStored: () => stored = true);

        Assert.IsType<Microsoft.AspNetCore.Mvc.EmptyResult>(first);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("image/jpeg", context.Response.ContentType);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, ((MemoryStream)context.Response.Body).ToArray());
        Assert.True(stored);

        var second = await Stream(NewContext(), cache, answer);
        var file = Assert.IsType<Microsoft.AspNetCore.Mvc.PhysicalFileResult>(second);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(file.FileName));
        Assert.Equal(1, answer.Calls);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "tmp")));
    }

    [Fact]
    public async System.Threading.Tasks.Task An_error_from_the_service_is_passed_on_and_nothing_is_kept()
    {
        var cache = new ServiceCache(_root, () => 10_000);
        var result = await Stream(NewContext(), cache, new Answer(System.Net.HttpStatusCode.NotFound, new byte[] { 9 }));
        Assert.Equal(404, Assert.IsType<Microsoft.AspNetCore.Mvc.StatusCodeResult>(result).StatusCode);
        Assert.Null(cache.TryGet("tmdb-image:w300/a.jpg", null));
    }

    [Fact]
    public async System.Threading.Tasks.Task A_picture_past_the_limit_is_refused_and_not_kept()
    {
        var cache = new ServiceCache(_root, () => 10_000);
        var result = await Stream(NewContext(), cache, new Answer(System.Net.HttpStatusCode.OK, new byte[50]), max: 10);
        Assert.Equal(502, Assert.IsType<Microsoft.AspNetCore.Mvc.StatusCodeResult>(result).StatusCode);
        Assert.Null(cache.TryGet("tmdb-image:w300/a.jpg", null));
    }

    [Fact]
    public async System.Threading.Tasks.Task With_the_cache_off_the_picture_is_still_passed_on()
    {
        var context = NewContext();
        await Stream(context, null, new Answer(System.Net.HttpStatusCode.OK, new byte[] { 7, 8 }));
        Assert.Equal(new byte[] { 7, 8 }, ((MemoryStream)context.Response.Body).ToArray());
    }
}
