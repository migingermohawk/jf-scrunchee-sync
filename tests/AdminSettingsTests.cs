using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions.Json;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// BACKLOG-AB14 (batch 2b, part 1): the settings page reads and saves through the plugin's own
/// admin API. A save applies what it sends and never the settings the plugin writes itself.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class AdminSettingsTests : IDisposable
{
    private static readonly Guid Person = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-settings-test-" + Guid.NewGuid().ToString("N"));
    private readonly PluginConfiguration _config = new()
    {
        TmdbApiKey = "tmdb-key",
        SeerrBaseUrl = "http://seerr.example.com",
        SeerrApiKey = "seerr-key",
        AllowStreamReplace = true,
        CacheMaxSizeMb = 512,
    };

    public AdminSettingsTests()
    {
        _config.UserScrobKeys.Add(new UserScrobKey { UserId = Person, UserName = "Profile 2", ScrobApiKey = "scrob-key" });
        _config.RequestManagerUserIds.Add(Person);
        _config.TagRules.Add(new TagRule { Id = "s", Name = "Streaming", Tags = { "stream" }, OffersReplacement = true });
        ControllerTestKit.InstallPlugin(_config, _root);
    }

    private static PluginConfiguration Live => Plugin.Instance!.Configuration;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Only_the_remote_secret_is_the_servers_own()
    {
        Assert.Equal(new[] { nameof(PluginConfiguration.CompanionRemoteSecret) }, AdminSettings.ServerOwnedNames);
    }

    [Fact]
    public void The_page_gets_every_setting_but_the_remote_secret()
    {
        Assert.NotEqual(string.Empty, Live.CompanionRemoteSecret);

        var settings = Page();

        Assert.Equal(string.Empty, settings.CompanionRemoteSecret);
        Assert.Equal("http://seerr.example.com", settings.SeerrBaseUrl);
        Assert.Equal(512, settings.CacheMaxSizeMb);
    }

    [Fact]
    public void Service_keys_are_write_only_the_page_learns_only_which_are_set()
    {
        Assert.Equal(new[] { "TmdbApiKey", "TraktClientSecret", "SeerrApiKey", "ForgejoApiKey" }, AdminSettings.WriteOnlyNames);
        var json = Settings().GetSettings().Value!;
        var settings = Page();

        Assert.Equal(string.Empty, settings.TmdbApiKey);
        Assert.Equal(string.Empty, settings.SeerrApiKey);
        Assert.Equal(string.Empty, Assert.Single(settings.UserScrobKeys).ScrobApiKey);
        Assert.Equal("Profile 2", settings.UserScrobKeys[0].UserName);
        var set = json["SecretsSet"]!.AsObject();
        Assert.True((bool)set["TmdbApiKey"]!);
        Assert.True((bool)set["SeerrApiKey"]!);
        Assert.False((bool)set["ForgejoApiKey"]!);
        Assert.False((bool)set["TraktClientSecret"]!);
        Assert.Equal(Person.ToString("N"), (string)set["ScrobApiKeys"]!.AsArray().Single()!);
        var text = json.ToJsonString();
        Assert.DoesNotContain("tmdb-key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("seerr-key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("scrob-key", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_left_blank_is_kept_and_a_key_typed_in_replaces_it()
    {
        Settings().SaveSettings(Json("{\"TmdbApiKey\":\"\",\"SeerrApiKey\":\"new-seerr-key\",\"UserScrobKeys\":[{\"UserId\":\"" + Person.ToString("N") + "\",\"UserName\":\"Profile 2\",\"ScrobApiKey\":\"\"}]}"));

        Assert.Equal("tmdb-key", Live.TmdbApiKey);
        Assert.Equal("new-seerr-key", Live.SeerrApiKey);
        Assert.Equal("scrob-key", Assert.Single(Live.UserScrobKeys).ScrobApiKey);
    }

    [Fact]
    public void Clear_removes_a_key_and_removing_a_persons_row_removes_theirs()
    {
        var saved = Settings().SaveSettings(Json("{\"ClearSecrets\":[\"TmdbApiKey\",\"CompanionRemoteSecret\",\"NotAKey\"],\"UserScrobKeys\":[]}")).Value!;

        Assert.Equal(string.Empty, Live.TmdbApiKey);
        Assert.Equal("seerr-key", Live.SeerrApiKey);
        Assert.Empty(Live.UserScrobKeys);
        Assert.NotEqual(string.Empty, Live.CompanionRemoteSecret);
        Assert.False((bool)saved["SecretsSet"]!["TmdbApiKey"]!);
    }

    [Fact]
    public void Saving_what_the_page_read_changes_nothing()
    {
        var before = JsonSerializer.Serialize(Live, JsonDefaults.Options);
        var page = JsonSerializer.SerializeToElement(Settings().GetSettings().Value!, JsonDefaults.Options);

        Settings().SaveSettings(page);

        Assert.Equal(before, JsonSerializer.Serialize(Live, JsonDefaults.Options));
    }

    [Fact]
    public void A_change_from_the_page_is_saved()
    {
        var page = Page();
        page.TmdbApiKey = "new-tmdb-key";
        page.UserScrobKeys[0].ScrobApiKey = "new-scrob-key";
        page.AllowStreamReplace = false;

        var saved = Settings().SaveSettings(JsonSerializer.SerializeToElement(page, JsonDefaults.Options)).Value!;

        Assert.Equal("new-tmdb-key", Live.TmdbApiKey);
        Assert.Equal("new-scrob-key", Live.UserScrobKeys[0].ScrobApiKey);
        Assert.False(Live.AllowStreamReplace);
        Assert.Equal(string.Empty, (string)saved["TmdbApiKey"]!);
        Assert.Equal(string.Empty, (string)saved["CompanionRemoteSecret"]!);
    }

    [Fact]
    public void A_save_changes_only_the_settings_it_names()
    {
        var secret = Live.CompanionRemoteSecret;

        Settings().SaveSettings(Json("{\"TmdbApiKey\":\"only-this\",\"NotASetting\":1}"));

        Assert.Equal("only-this", Live.TmdbApiKey);
        Assert.Equal("seerr-key", Live.SeerrApiKey);
        Assert.Equal(512, Live.CacheMaxSizeMb);
        Assert.Single(Live.TagRules);
        Assert.Equal(secret, Live.CompanionRemoteSecret);
    }

    [Fact]
    public void A_setting_sent_as_null_is_left_as_it_is()
    {
        Settings().SaveSettings(Json("{\"TagRules\":null,\"TmdbApiKey\":null}"));

        Assert.Single(Live.TagRules);
        Assert.Equal("tmdb-key", Live.TmdbApiKey);
    }

    [Fact]
    public void A_key_reset_while_the_page_is_open_survives_its_save()
    {
        var page = Page();
        var old = Live.CompanionRemoteSecret;
        new RemoteKeysAdminController().Reset();
        var reset = Live.CompanionRemoteSecret;
        Assert.NotEqual(old, reset);

        // Even a page that sends the old secret back.
        page.CompanionRemoteSecret = old;
        page.TmdbApiKey = "edited-meanwhile";
        Settings().SaveSettings(JsonSerializer.SerializeToElement(page, JsonDefaults.Options));

        Assert.Equal(reset, Live.CompanionRemoteSecret);
        Assert.Equal("edited-meanwhile", Live.TmdbApiKey);
    }

    [Fact]
    public void Jellyfins_own_configuration_api_keeps_the_secret_too()
    {
        var secret = Live.CompanionRemoteSecret;

        Plugin.Instance!.UpdateConfiguration(new PluginConfiguration { TmdbApiKey = "from-jellyfin", CompanionRemoteSecret = string.Empty });

        Assert.Equal("from-jellyfin", Live.TmdbApiKey);
        Assert.Equal(secret, Live.CompanionRemoteSecret);
    }

    [Fact]
    public void User_ids_are_read_in_either_form()
    {
        var other = Guid.NewGuid();

        Settings().SaveSettings(Json("{\"RequestManagerUserIds\":[\"" + Person.ToString("N") + "\",\"" + other.ToString("D") + "\"]}"));

        Assert.Equal(new[] { Person, other }, Live.RequestManagerUserIds);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"settings\"")]
    [InlineData("{\"CacheMaxSizeMb\":{\"a\":1}}")]
    public void Something_that_is_not_settings_is_refused_and_nothing_changes(string body)
    {
        var before = JsonSerializer.Serialize(Live, JsonDefaults.Options);

        var result = Settings().SaveSettings(Json(body));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(before, JsonSerializer.Serialize(Live, JsonDefaults.Options));
    }

    [Fact]
    public void The_people_are_listed_by_name_with_who_is_an_administrator()
    {
        var admin = new User("admin", "Default", "Default");
        admin.SetPermission(PermissionKind.IsAdministrator, true);
        var users = new[] { new User("Profile 3", "Default", "Default"), admin, new User("Profile 2", "Default", "Default") };
        var userManager = Stub.Create<IUserManager>((m, _) => m.Name == "GetUsers" ? users : null);

        var people = new SettingsAdminController(userManager).WithRequest().GetPeople().Value!;

        Assert.Equal(new[] { "admin", "Profile 2", "Profile 3" }, people.Select(p => p.Name));
        Assert.Equal(new[] { true, false, false }, people.Select(p => p.IsAdministrator));
        Assert.Equal(admin.Id, people[0].Id);
    }

    [Fact]
    public void The_settings_endpoints_are_for_administrators_only()
    {
        var authorize = Assert.Single(typeof(SettingsAdminController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        Assert.Equal(Policies.RequiresElevation, ((AuthorizeAttribute)authorize).Policy);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    private static PluginConfiguration Page() =>
        Settings().GetSettings().Value!.Deserialize<PluginConfiguration>(JsonDefaults.Options)!;

    private static SettingsAdminController Settings() =>
        new SettingsAdminController(Stub.Create<IUserManager>((_, _) => null)).WithRequest();
}
