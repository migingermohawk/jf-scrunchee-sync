using System;
using System.IO;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-22 (BACKLOG-AB14): "Preview as this person" shows what their app receives, each value
/// marked as the server default or set for them, and never shows a key.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class PersonPreviewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-preview-test-" + Guid.NewGuid().ToString("N"));
    private readonly User _person = new("Profile 2", "Default", "Default");
    private readonly PluginConfiguration _config = new() { FocusGlow = "on", TraktClientSecret = "trakt-secret", ScrobBaseUrl = "http://scrob.example.com" };

    public PersonPreviewTests()
    {
        _config.UserContentDefaultsOverrides.Add(new UserContentDefaults { UserId = _person.Id, FocusGlowOverride = "off" });
        _config.UserScrobKeys.Add(new UserScrobKey { UserId = _person.Id, ScrobApiKey = "scrob-key" });
        _config.RequestManagerUserIds.Add(_person.Id);
        ControllerTestKit.InstallPlugin(_config, _root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Each_value_says_whether_it_is_the_servers_or_set_for_them()
    {
        var preview = Preview().Value!;

        Assert.Equal(("off", "person"), Entry(preview, "FocusGlow"));
        Assert.Equal(("http://scrob.example.com", "server"), Entry(preview, "ScrobBaseUrl"));
        Assert.Equal("person", preview.Single(v => v.Name == "CanManageRequests").Source);
        Assert.Equal(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "keys-response-fields.txt")).Select(l => l.Split(':')[0]), preview.Select(v => v.Name));
    }

    [Fact]
    public void Keys_show_only_whether_they_are_set()
    {
        var preview = Preview().Value!;

        foreach (var name in new[] { "CompanionRemoteKey", "ScrobApiKey", "TraktClientSecret" })
        {
            var entry = preview.Single(v => v.Name == name);
            Assert.True(entry.IsSecret);
            Assert.True((bool)entry.Value!);
        }

        var text = System.Text.Json.JsonSerializer.Serialize(preview);
        Assert.DoesNotContain("scrob-key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("trakt-secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain(CompanionRemoteKeys.KeyFor(Plugin.Instance!.Configuration.CompanionRemoteSecret, _person.Id), text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_key_or_secret_the_app_receives_is_hidden_in_the_preview()
    {
        var looksSecret = typeof(UserKeysResponse).GetProperties()
            .Select(p => p.Name)
            .Where(n => n.Contains("Key", StringComparison.Ordinal) || n.Contains("Secret", StringComparison.Ordinal) || n.Contains("Token", StringComparison.Ordinal) || n.Contains("Password", StringComparison.Ordinal));
        Assert.Equal(looksSecret.OrderBy(n => n), PersonPreview.SecretFields.OrderBy(n => n));
    }

    [Fact]
    public void Someone_who_is_not_on_the_server_is_not_found()
    {
        var people = Stub.Create<IUserManager>((m, _) => null);

        Assert.IsType<NotFoundObjectResult>(new SettingsAdminController(people).WithRequest().Preview(Guid.NewGuid()).Result);
    }

    [Fact]
    public void The_server_default_leaves_out_only_this_persons_entries()
    {
        var other = Guid.NewGuid();
        _config.UserContentDefaultsOverrides.Add(new UserContentDefaults { UserId = other, FocusGlowOverride = "on" });
        _config.RequestManagerUserIds.Add(other);

        var without = PersonPreview.WithoutPerson(_config, _person.Id);

        Assert.Equal(other, Assert.Single(without.UserContentDefaultsOverrides).UserId);
        Assert.Equal(new[] { other }, without.RequestManagerUserIds);
        Assert.Empty(without.UserScrobKeys);
        Assert.Equal(2, _config.UserContentDefaultsOverrides.Count);
    }

    private static (string?, string) Entry(System.Collections.Generic.List<PreviewValue> preview, string name)
    {
        var entry = preview.Single(v => v.Name == name);
        return ((string?)entry.Value, entry.Source);
    }

    private ActionResult<System.Collections.Generic.List<PreviewValue>> Preview()
    {
        var people = Stub.Create<IUserManager>((m, args) => m.Name == "GetUserById" && (Guid)args![0]! == _person.Id ? _person : null);
        return new SettingsAdminController(people).WithRequest().Preview(_person.Id);
    }
}
