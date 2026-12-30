using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// BACKLOG-AB14, 2b: no setting may get lost on the settings page. Every setting must have a
/// place in the page (Configuration/syncpage.js): a field in AREAS, a per-person list in PERSON,
/// written on save from another field (DERIVED), or deliberately not edited (NOT_EDITED). Every
/// field of a per-person record must be edited by a PERSON item (field:) or editor (holds:).
/// </summary>
public class PageCoverageTests
{
    private static readonly string Page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "syncpage.js"));

    private static string[] Settings => typeof(PluginConfiguration)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite)
        .Select(p => p.Name)
        .ToArray();

    private static string[] PersonLists =>
        Regex.Matches(Page, @"\blist:\s*'([A-Za-z0-9]+)'").Select(m => m.Groups[1].Value).Distinct().ToArray();

    private static string[] OnThePage =>
        Regex.Matches(Page, @"\bkey:\s*'([A-Za-z0-9]+)'").Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(Page, @"\bkeys:\s*\[([^\]]*)\]").SelectMany(m => Names(m.Groups[1].Value)))
            .Concat(PersonLists)
            .Distinct()
            .ToArray();

    private static string[] List(string name)
    {
        var match = Regex.Match(Page, @"const " + name + @" = \[([^\]]*)\];");
        Assert.True(match.Success, name + " isn't in syncpage.js");
        return Names(match.Groups[1].Value);
    }

    private static string[] Declared => List("DERIVED").Concat(List("NOT_EDITED")).ToArray();

    private static string[] Names(string list) => Regex.Matches(list, "'([A-Za-z0-9]+)'").Select(m => m.Groups[1].Value).ToArray();

    [Fact]
    public void Every_setting_has_a_place()
    {
        var placed = OnThePage.Concat(Declared).ToHashSet();

        Assert.Empty(Settings.Except(placed));
    }

    [Fact]
    public void The_page_names_only_real_settings()
    {
        var settings = Settings.ToHashSet();

        Assert.Empty(OnThePage.Concat(Declared).Except(settings));
    }

    [Fact]
    public void A_setting_has_one_place()
    {
        Assert.Empty(Declared.Intersect(OnThePage));
        Assert.Equal(Declared.Length, Declared.Distinct().Count());
    }

    [Fact]
    public void What_the_server_writes_itself_is_not_edited()
    {
        Assert.Empty(AdminSettings.ServerOwnedNames.Except(List("NOT_EDITED")));
        Assert.Empty(AdminSettings.ServerOwnedNames.Intersect(OnThePage));
    }

    [Fact]
    public void Every_service_key_is_a_write_only_field_on_the_page()
    {
        var secrets = Regex.Matches(Page, @"\bkey:\s*'([A-Za-z0-9]+)',\s*kind:\s*'secret'").Select(m => m.Groups[1].Value).OrderBy(n => n);

        Assert.Equal(AdminSettings.WriteOnlyNames.OrderBy(n => n), secrets);
    }

    [Fact]
    public void Every_field_of_a_per_person_record_has_a_place()
    {
        var edited = Regex.Matches(Page, @"\bfield:\s*'([A-Za-z0-9]+)'").Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(Page, @"\bholds:\s*\[([^\]]*)\]").SelectMany(m => Names(m.Groups[1].Value)))
            .ToHashSet();
        // A name that isn't a setting is caught by The_page_names_only_real_settings.
        var records = PersonLists
            .Select(name => typeof(PluginConfiguration).GetProperty(name)?.PropertyType)
            .Where(type => type is { IsGenericType: true })
            .Select(type => type!.GetGenericArguments()[0])
            .Where(type => type != typeof(Guid))
            .ToArray();

        Assert.NotEmpty(records);
        Assert.Empty(records.SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.Name is not "UserId" and not "UserName" && !edited.Contains(p.Name))
            .Select(p => type.Name + "." + p.Name)));
    }

    [Fact]
    public void Every_per_person_list_but_the_accounts_is_edited_in_People()
    {
        var perPerson = typeof(PluginConfiguration).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericArguments()[0].GetProperty("UserId")?.PropertyType == typeof(Guid))
            .Select(p => p.Name)
            .Except(new[] { nameof(PluginConfiguration.UserScrobKeys), nameof(PluginConfiguration.UserSeerrLinks) });

        Assert.Empty(perPerson.Except(PersonLists));
    }

    [Fact]
    public void About_is_the_last_area_after_Settings()
    {
        var areas = Regex.Matches(Page, @"\bid: '([a-z]+)', name: '").Select(m => m.Groups[1].Value).ToArray();

        Assert.Equal(new[] { "setup", "about" }, areas.TakeLast(2));
    }

    [Fact]
    public void About_says_what_build_yaml_and_the_manifest_say()
    {
        static string Plain(string text) => Regex.Replace(text.Replace('\u2019', '\''), @"\s+", " ").Trim();
        var about = Plain(Regex.Match(Page, @"const ABOUT_DESCRIPTION = '([^']*)';").Groups[1].Value);
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "build.yaml"));
        var description = Plain(Regex.Match(yaml, @"(?ms)^description: >\s*\n(.*?)^[a-z]+:").Groups[1].Value);
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json")));

        Assert.NotEmpty(about);
        Assert.StartsWith(about, description, StringComparison.Ordinal);
        Assert.StartsWith(about, Plain(manifest.RootElement[0].GetProperty("description").GetString()!), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_link_out_opens_in_a_new_tab_and_tells_the_other_site_nothing()
    {
        Assert.NotEmpty(Regex.Matches(Page, "target=\"_blank\""));
        Assert.Empty(Regex.Matches(Page, "target=\"_blank\"(?! rel=\"noopener noreferrer\")"));
        Assert.All(Regex.Matches(Page, @"\['(https?://[^']+)'").Select(m => m.Groups[1].Value), url => Assert.StartsWith("https://github.com/migingermohawk/", url, StringComparison.Ordinal));
    }

    [Fact]
    public void About_shows_the_version_build_yaml_has()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "build.yaml"));
        var version = Regex.Match(yaml, "(?m)^version: \"([0-9.]+)\"").Groups[1].Value;

        var about = new SettingsAdminController(Stub.Create<MediaBrowser.Controller.Library.IUserManager>((_, _) => null)).GetAbout().Value!;

        Assert.Equal(version, about.Version);
    }
}
