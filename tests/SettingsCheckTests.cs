using System;
using System.IO;
using System.Text.Json;
using Jellyfin.Extensions.Json;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-11 (BACKLOG-AB14): addresses and patterns are checked before a save, and a save with
/// a problem changes nothing.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class SettingsCheckTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-check-test-" + Guid.NewGuid().ToString("N"));

    public SettingsCheckTests()
    {
        ControllerTestKit.InstallPlugin(new PluginConfiguration { SeerrBaseUrl = "http://seerr.example.com:5055" }, _root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://192.0.2.10:5055")]
    [InlineData("https://seerr.example.com")]
    [InlineData("https://example.com/seerr")]
    public void Good_addresses_pass(string address) => Assert.Null(SettingsCheck.AddressProblem(address));

    [Theory]
    [InlineData("seerr.example.com:5055")]
    [InlineData("192.0.2.10:5055")]
    [InlineData("ftp://seerr.example.com")]
    [InlineData("http://")]
    [InlineData(" http://seerr.example.com")]
    [InlineData("http://seerr.example.com/?x=1")]
    [InlineData("http://user:pw@seerr.example.com")]
    [InlineData("/api/v1")]
    public void Addresses_that_cannot_work_are_refused(string address) => Assert.NotNull(SettingsCheck.AddressProblem(address));

    [Theory]
    [InlineData("", true)]
    [InlineData(PluginConfiguration.DefaultIntroPattern, true)]
    [InlineData("^op(?:\\s?\\d+)?$", true)]
    [InlineData("(intro", false)]
    [InlineData("[a-", false)]
    public void Patterns_are_checked(string pattern, bool ok) => Assert.Equal(ok, SettingsCheck.PatternProblem(pattern) == null);

    [Fact]
    public void A_save_with_a_bad_address_changes_nothing_and_says_why()
    {
        var result = Settings().SaveSettings(Json("{\"SeerrBaseUrl\":\"seerr.example.com:5055\",\"TmdbApiKey\":\"new\",\"CacheMaxSizeMb\":1}"));

        var refused = Assert.IsType<BadRequestObjectResult>(result.Result);
        var problem = Assert.Single(Assert.IsType<SaveProblems>(refused.Value).Problems);
        Assert.Equal("SeerrBaseUrl", problem.Setting);
        Assert.StartsWith("Seerr address: it must start with http:// or https://", problem.Message, StringComparison.Ordinal);
        Assert.Equal("http://seerr.example.com:5055", Plugin.Instance!.Configuration.SeerrBaseUrl);
        Assert.Equal(string.Empty, Plugin.Instance.Configuration.TmdbApiKey);
        Assert.NotEqual(1, Plugin.Instance.Configuration.CacheMaxSizeMb);
    }

    [Fact]
    public void A_bad_pattern_for_one_person_is_refused()
    {
        var result = Settings().SaveSettings(Json("{\"UserAutoSkipSettingsOverrides\":[{\"UserId\":\"" + Guid.NewGuid().ToString("N") + "\",\"UserName\":\"Profile 2\",\"IntroPattern\":\"(intro\"}]}"));

        var problem = Assert.Single(Assert.IsType<SaveProblems>(Assert.IsType<BadRequestObjectResult>(result.Result).Value).Problems);
        Assert.StartsWith("Intro pattern for Profile 2:", problem.Message, StringComparison.Ordinal);
        Assert.Empty(Plugin.Instance!.Configuration.UserAutoSkipSettingsOverrides);
    }

    [Fact]
    public void A_bad_value_saved_before_the_checks_does_not_block_other_saves()
    {
        Plugin.Instance!.Configuration.ScrobBaseUrl = "scrob.example.com";

        var result = Settings().SaveSettings(Json("{\"CacheMaxSizeMb\":100}"));

        Assert.IsNotType<BadRequestObjectResult>(result.Result);
        Assert.Equal(100, Plugin.Instance.Configuration.CacheMaxSizeMb);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    private static SettingsAdminController Settings() =>
        new SettingsAdminController(Stub.Create<IUserManager>((_, _) => null)).WithRequest();
}
