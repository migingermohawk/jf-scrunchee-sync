using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Library;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-13 (BACKLOG-AB14): what is kept for people removed from Jellyfin is listed for the
/// settings page, and one clean-up removes it all, never touching anyone still on the server.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class GonePeopleTests : IDisposable
{
    private static readonly Guid Here = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Gone = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid NoName = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-gone-test-" + Guid.NewGuid().ToString("N"));
    private readonly PluginConfiguration _config = new();

    public GonePeopleTests()
    {
        foreach (var id in new[] { Here, Gone })
        {
            var name = id == Here ? "Profile 2" : "Profile 9";
            _config.UserContentDefaultsOverrides.Add(new UserContentDefaults { UserId = id, UserName = name, FocusGlowOverride = "off" });
            _config.UserSplashSettingsOverrides.Add(new UserSplashSettings { UserId = id, UserName = name, SplashScreenEnabled = false });
            _config.UserScrobKeys.Add(new UserScrobKey { UserId = id, UserName = name, ScrobApiKey = "scrob-key" });
            _config.UserSeerrLinks.Add(new UserSeerrLink { UserId = id, UserName = name, SeerrUserId = 7 });
            _config.RequestManagerUserIds.Add(id);
        }

        _config.PrereleaseUserIds.Add(Gone);
        _config.PrereleaseUserIds.Add(NoName);
        HiddenTitlesStore.FolderOverride = Path.Combine(_root, "hidden");
        PeopleSeenStore.FolderOverride = _root;
        ControllerTestKit.InstallPlugin(_config, _root);
        foreach (var id in new[] { Here, Gone })
        {
            HiddenTitlesStore.Apply(id, new[]
            {
                new HiddenTitleChange { List = "notInterested", Key = "m:1", Title = "A" },
                new HiddenTitleChange { List = "markedWatched", Key = "s:2", Title = "B" },
            });
            PeopleSeenStore.Record(id, "tv-" + id.ToString("N"), "TV", "0.86.0", DateTime.UtcNow);
        }
    }

    private static PluginConfiguration Live => Plugin.Instance!.Configuration;

    public void Dispose()
    {
        HiddenTitlesStore.FolderOverride = null;
        PeopleSeenStore.FolderOverride = null;
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static SettingsAdminController Controller() =>
        new SettingsAdminController(Stub.Create<IUserManager>((m, _) =>
            m.Name == "GetUsers" ? new[] { new User("Profile 2", "Default", "Default") { Id = Here } } : null)).WithRequest();

    [Fact]
    public void People_no_longer_on_the_server_are_listed_with_what_is_kept()
    {
        var gone = Controller().GetGone().Value!;

        Assert.Equal(new[] { NoName, Gone }, gone.Select(p => p.Id));
        var named = gone.Single(p => p.Id == Gone);
        Assert.Equal("Profile 9", named.Name);
        // Their own content settings and splash screen, and their places on both lists of people.
        Assert.Equal(4, named.Settings);
        Assert.True(named.ScrobKey && named.SeerrAccount);
        Assert.Equal(2, named.HiddenTitles);
        var unnamed = gone.Single(p => p.Id == NoName);
        Assert.Equal((string.Empty, 1, false, false, 0), (unnamed.Name, unnamed.Settings, unnamed.ScrobKey, unnamed.SeerrAccount, unnamed.HiddenTitles));
    }

    [Fact]
    public void Clean_up_removes_everything_kept_for_them_and_nothing_of_anyone_on_the_server()
    {
        var left = Controller().CleanUpGone(new GoneCleanUp { Ids = { Gone, NoName, Here } }).Value!;

        Assert.Empty(left);
        Assert.Empty(GonePeople.Find(Live, new HashSet<Guid> { Here }, HiddenTitlesStore.ReadAll()));
        Assert.All(new[] { Live.UserContentDefaultsOverrides.Select(r => r.UserId), Live.UserSplashSettingsOverrides.Select(r => r.UserId), Live.UserScrobKeys.Select(r => r.UserId), Live.UserSeerrLinks.Select(r => r.UserId), Live.RequestManagerUserIds },
            ids => Assert.Equal(new[] { Here }, ids));
        Assert.Empty(Live.PrereleaseUserIds);
        Assert.Empty(HiddenTitlesStore.Read(Gone).NotInterested);
        Assert.Empty(PeopleSeenStore.For(Gone));

        // Profile 2 is on the server: everything of theirs stays.
        Assert.Equal("off", Live.UserContentDefaultsOverrides.Single().FocusGlowOverride);
        Assert.Equal("scrob-key", Live.UserScrobKeys.Single().ScrobApiKey);
        Assert.Equal(2, HiddenTitlesStore.Read(Here).NotInterested.Count + HiddenTitlesStore.Read(Here).MarkedWatched.Count);
        Assert.Single(PeopleSeenStore.For(Here));
    }

    [Fact]
    public void Clean_up_removes_only_the_people_it_was_given()
    {
        var left = Controller().CleanUpGone(new GoneCleanUp { Ids = { NoName } }).Value!;

        Assert.Equal(new[] { Gone }, left.Select(p => p.Id));
        Assert.Contains(Gone, Live.PrereleaseUserIds);
        Assert.DoesNotContain(NoName, Live.PrereleaseUserIds);
    }

    [Fact]
    public void Clean_up_with_nobody_changes_nothing()
    {
        var before = System.Text.Json.JsonSerializer.Serialize(Live);

        var left = Controller().CleanUpGone(null).Value!;

        Assert.Equal(2, left.Count);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(Live));
    }
}
