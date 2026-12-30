using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

public class PolicyTests
{
    private static readonly string?[] Values =
        { null, "", "on", "off", "user", "small", "medium", "large", "missing", "always", "stable", "beta", "prerelease", "allow", "deny", "none", "own", "all", "junk" };

    /// <summary>Every policy's answer for every pair of person and server values.</summary>
    internal static string Matrix()
    {
        var sb = new StringBuilder();
        void Row(string name, Func<string?, string?, string> f)
        {
            foreach (var u in Values)
            {
                foreach (var s in Values)
                {
                    sb.Append(name).Append('|').Append(u ?? "null").Append('|').Append(s ?? "null").Append('=').Append(f(u, s)).Append('\n');
                }
            }
        }

        Row("autocheck", AutoCheckUpdatesPolicy.Resolve);
        Row("downloads", DownloadsPolicy.Resolve);
        Row("glow", FocusGlowPolicy.Resolve);
        Row("popout", FocusPopOutPolicy.Resolve);
        Row("pictures", JellyfinPicturesPolicy.Resolve);
        Row("keepnav", KeepNavigationPolicy.Resolve);
        Row("notifications", RequestNotificationsPolicy.Resolve);
        Row("hero", SeerrHeroPolicy.Resolve);
        Row("channel-may", (u, s) => UpdateChannelPolicy.Resolve(u, s, true));
        Row("channel-maynot", (u, s) => UpdateChannelPolicy.Resolve(u, s, false));
        foreach (var serverAllows in new[] { true, false })
        {
            var config = new PluginConfiguration
            {
                AllowFixVersion = serverAllows,
                AllowRemoveAllAccounts = serverAllows,
                AllowLibraryRefresh = serverAllows,
                AllowStreamReplace = serverAllows,
            };
            foreach (var u in Values)
            {
                var o = new UserContentDefaults
                {
                    FixVersionOverride = u ?? string.Empty,
                    RemoveAllAccountsOverride = u ?? string.Empty,
                    LibraryRefreshOverride = u ?? string.Empty,
                    StreamReplaceOverride = u ?? string.Empty,
                    ProfileManagementOverride = u ?? string.Empty,
                };
                sb.Append("allow|").Append(serverAllows).Append('|').Append(u ?? "null").Append('=')
                    .Append(FixVersionController.IsAllowed(config, o)).Append(RemoveAllAccountsPolicy.IsAllowed(config, o))
                    .Append(LibraryRefreshController.IsAllowed(config, o)).Append(StreamReplaceController.IsAllowed(config, o))
                    .Append(FixVersionController.IsAllowed(config, null)).Append('\n');
                config.ProfileManagement = serverAllows ? "own" : "junk";
                sb.Append("profiles|").Append(serverAllows).Append('|').Append(u ?? "null").Append('=')
                    .Append(RemoveAllAccountsPolicy.ProfileManagementFor(config, o)).Append(RemoveAllAccountsPolicy.ProfileManagementFor(config, null)).Append('\n');
            }
        }

        // Cancelling a Seerr request: cancel|own request|administrator or request manager|already downloaded|delete media.
        foreach (var owner in new[] { true, false })
        {
            foreach (var manager in new[] { true, false })
            {
                foreach (var downloaded in new[] { true, false })
                {
                    foreach (var deleteMedia in new[] { true, false })
                    {
                        sb.Append("cancel|").Append(owner).Append('|').Append(manager).Append('|').Append(downloaded).Append('|').Append(deleteMedia).Append('=')
                            .Append(StreamReplaceController.DecideCancel(owner, manager, downloaded, deleteMedia)).Append('\n');
                    }
                }
            }
        }

        // Whether cancelling deletes the files too: cancelfiles|administrator or request manager|delete media.
        foreach (var manager in new[] { true, false })
        {
            foreach (var deleteMedia in new[] { true, false })
            {
                sb.Append("cancelfiles|").Append(manager).Append('|').Append(deleteMedia).Append('=')
                    .Append(StreamReplaceController.CancelDeletesFiles(manager, deleteMedia)).Append('\n');
            }
        }

        // Which folder may be scanned or refreshed: refreshfolder|administrator|folder|library|can see it.
        foreach (var admin in new[] { true, false })
        {
            foreach (var folder in new[] { true, false })
            {
                foreach (var library in new[] { true, false })
                {
                    foreach (var canSee in new[] { true, false })
                    {
                        sb.Append("refreshfolder|").Append(admin).Append('|').Append(folder).Append('|').Append(library).Append('|').Append(canSee).Append('=')
                            .Append(LibraryRefreshController.MayUseFolder(admin, folder, library, canSee)).Append('\n');
                    }
                }
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Writes tests/policy-matrix.txt from the current code when
    /// WRITE_POLICY_MATRIX names the tests folder (only to record a deliberate change).
    /// </summary>
    [Fact]
    public void Record_matrix_when_asked()
    {
        var folder = Environment.GetEnvironmentVariable("WRITE_POLICY_MATRIX");
        if (!string.IsNullOrEmpty(folder))
        {
            File.WriteAllText(Path.Combine(folder, "policy-matrix.txt"), Matrix());
        }
    }

    [Fact]
    public void Policies_answer_exactly_as_recorded()
    {
        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "policy-matrix.txt"));
        Assert.Equal(expected, Matrix());
    }

    [Fact]
    public void A_persons_choice_wins_over_the_server()
    {
        Assert.Equal("off", KeepNavigationPolicy.Resolve("off", "on"));
        Assert.Equal("on", KeepNavigationPolicy.Resolve(null, "on"));
        Assert.Equal(string.Empty, KeepNavigationPolicy.Resolve("user", "on"));
    }

    [Fact]
    public void The_empty_search_page_follows_the_person_then_the_server()
    {
        Assert.Equal("none", SearchPagePolicy.ResolveRows("none", "both"));
        Assert.Equal("library", SearchPagePolicy.ResolveRows(null, "library"));
        Assert.Equal(string.Empty, SearchPagePolicy.ResolveRows("user", "library"));
        Assert.Equal(string.Empty, SearchPagePolicy.ResolveRows(null, "user"));
        Assert.Equal(string.Empty, SearchPagePolicy.ResolveRows(null, "nonsense"));
        Assert.Equal("off", SearchPagePolicy.ResolveRecent("off", "on"));
        Assert.Equal("on", SearchPagePolicy.ResolveRecent(string.Empty, "on"));
        Assert.Equal(string.Empty, SearchPagePolicy.ResolveRecent("user", "off"));
    }

    [Fact]
    public void Prerelease_needs_the_allow_list()
    {
        Assert.Equal("prerelease", UpdateChannelPolicy.Resolve("prerelease", null, true));
        Assert.Equal("beta", UpdateChannelPolicy.Resolve("prerelease", null, false));
    }

    [Fact]
    public void Seerr_hero_is_off_when_nothing_is_set()
    {
        Assert.Equal("off", SeerrHeroPolicy.Resolve(null, null));
        Assert.Equal(string.Empty, SeerrHeroPolicy.Resolve(null, "user"));
    }
}

public class TagRulesTests
{
    [Fact]
    public void A_persons_selection_replaces_the_full_set()
    {
        var me = Guid.NewGuid();
        var config = new PluginConfiguration();
        config.TagRules.Add(new TagRule { Id = "a", Name = "Streaming", OffersReplacement = true });
        config.TagRules.Add(new TagRule { Id = "b", Name = "Local" });
        Assert.Equal(2, TagRulesResolver.RulesFor(config, me).Count);

        config.UserTagRuleSelections.Add(new UserTagRuleSelection { UserId = me, RuleIds = new List<string> { "b" } });
        Assert.Equal(new[] { "b" }, TagRulesResolver.RulesFor(config, me).Select(r => r.Id));
        Assert.Equal(2, TagRulesResolver.RulesFor(config, Guid.NewGuid()).Count);
    }
}

public class SeerrProxyRulesTests
{
    [Theory]
    [InlineData("GET", "auth/me")]
    [InlineData("GET", "discover/trending")]
    [InlineData("GET", "discover/movies")]
    [InlineData("GET", "discover/tv/network/49")]
    [InlineData("GET", "discover/genreslider/movie")]
    [InlineData("GET", "movie/550")]
    [InlineData("GET", "tv/1399/recommendations")]
    [InlineData("GET", "person/287/combined_credits")]
    [InlineData("GET", "search")]
    [InlineData("GET", "search/keyword")]
    [InlineData("GET", "service/radarr")]
    [InlineData("GET", "service/sonarr/2")]
    [InlineData("GET", "watchproviders/tv")]
    [InlineData("GET", "request")]
    [InlineData("POST", "request")]
    public void The_apps_calls_are_allowed(string method, string path)
    {
        Assert.True(SeerrProxyRules.IsAllowed(method, path));
    }

    [Theory]
    [InlineData("GET", "settings/main")]
    [InlineData("GET", "settings/radarr")]
    [InlineData("GET", "user")]
    [InlineData("GET", "user/1")]
    [InlineData("POST", "user/import-from-jellyfin")]
    [InlineData("DELETE", "request/5")]
    [InlineData("POST", "request/5/approve")]
    [InlineData("POST", "media/5/available")]
    [InlineData("DELETE", "media/5")]
    [InlineData("POST", "movie/550")]
    [InlineData("GET", "movie/550/../../settings/main")]
    [InlineData("GET", "movie/%2e%2e/settings")]
    [InlineData("GET", "movie/abc")]
    [InlineData("GET", "")]
    [InlineData("GET", null)]
    [InlineData("PUT", "request")]
    [InlineData("GET", "movie/550\n")]
    [InlineData("GET", "auth/me\n")]
    public void Everything_else_is_refused(string method, string? path)
    {
        Assert.False(SeerrProxyRules.IsAllowed(method, path));
    }

    [Theory]
    [InlineData("GET", "request", true)]
    [InlineData("get", "request", true)]
    [InlineData("POST", "request", false)]
    [InlineData("GET", "auth/me", false)]
    [InlineData("GET", "movie/550", false)]
    [InlineData("GET", "user", false)]
    public void Only_the_request_list_is_read_for_the_whole_server(string method, string path, bool expected)
    {
        Assert.Equal(expected, SeerrProxyRules.MayListServerRequests(method, path));
    }

    [Fact]
    public void E_mail_addresses_are_removed_at_every_depth()
    {
        const string body = "{\"pageInfo\":{\"results\":1},\"results\":[{\"id\":5,\"requestedBy\":{\"id\":3,\"displayName\":\"Sam\",\"email\":\"sam@example.com\"},\"modifiedBy\":{\"Email\":\"a@example.com\"}}]}";
        var result = SeerrProxyRules.ForServerList(body);
        Assert.DoesNotContain("example.com", result, StringComparison.Ordinal);
        Assert.Contains("\"displayName\":\"Sam\"", result, StringComparison.Ordinal);
    }

    [Fact]
    public void People_on_the_server_list_keep_only_who_they_are()
    {
        const string body = "{\"results\":[{\"id\":5,\"requestedBy\":{\"id\":3,\"displayName\":\"Sam\",\"username\":\"sam\",\"avatar\":\"/a.png\",\"permissions\":2,\"settings\":{\"pushbulletAccessToken\":\"secret-token\"},\"jellyfinAuthToken\":\"secret-jf\"},\"media\":{\"tmdbId\":550,\"requests\":[{\"requestedBy\":{\"id\":4,\"plexToken\":\"secret-plex\"}}]}}]}";
        var result = SeerrProxyRules.ForServerList(body);
        Assert.DoesNotContain("secret", result, StringComparison.Ordinal);
        Assert.DoesNotContain("permissions", result, StringComparison.Ordinal);
        Assert.Contains("\"displayName\":\"Sam\"", result, StringComparison.Ordinal);
        Assert.Contains("\"username\":\"sam\"", result, StringComparison.Ordinal);
        Assert.Contains("\"avatar\":\"/a.png\"", result, StringComparison.Ordinal);
        Assert.Contains("\"tmdbId\":550", result, StringComparison.Ordinal);
    }

    [Fact]
    public void A_body_that_is_not_json_is_not_passed_on()
    {
        Assert.Equal("{}", SeerrProxyRules.ForServerList("<html>sam@example.com</html>"));
    }
}
