using System;
using System.IO;
using System.Linq;
using System.Text;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// What the app reads from <c>/ScrunchSync/v1/keys</c> must not change by accident: phones and
/// TVs run older app versions for a while. The field list is recorded in
/// tests/keys-response-fields.txt; a deliberate, agreed change updates that file.
/// </summary>
public class KeysResponseTests
{
    internal static string Fields()
    {
        var sb = new StringBuilder();
        foreach (var p in typeof(UserKeysResponse).GetProperties().OrderBy(p => p.MetadataToken))
        {
            sb.Append(p.Name).Append(':').Append(p.PropertyType.Name).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Writes the file when WRITE_KEYS_FIELDS names the tests folder.</summary>
    [Fact]
    public void Record_fields_when_asked()
    {
        var folder = Environment.GetEnvironmentVariable("WRITE_KEYS_FIELDS");
        if (!string.IsNullOrEmpty(folder))
        {
            File.WriteAllText(Path.Combine(folder, "keys-response-fields.txt"), Fields());
        }
    }

    [Fact]
    public void The_apps_keys_answer_has_exactly_the_recorded_fields()
    {
        Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "keys-response-fields.txt")), Fields());
    }

    [Fact]
    public void An_administrator_may_do_everything_a_profile_may_be_allowed()
    {
        var config = new PluginConfiguration { AllowLibraryRefresh = false, AllowFixVersion = false, AllowRemoveAllAccounts = false, ProfileManagement = "none" };
        var person = Guid.NewGuid();

        var admin = KeysController.BuildKeys(config, person, isAdmin: true);
        var profile = KeysController.BuildKeys(config, person, isAdmin: false);

        Assert.True(admin.AllowLibraryRefresh && admin.AllowFixVersion && admin.AllowRemoveAllAccounts);
        Assert.Equal("all", admin.ProfileManagement);
        Assert.False(profile.AllowLibraryRefresh || profile.AllowFixVersion || profile.AllowRemoveAllAccounts);
        Assert.Equal("none", profile.ProfileManagement);
    }

    [Fact]
    public void A_persons_send_to_and_remote_choice_wins_over_the_server()
    {
        var person = Guid.NewGuid();
        var config = new PluginConfiguration { ShowCompanionRemote = "on", CompanionRemoteHost = "on" };
        config.UserCompanionRemotes.Add(new UserCompanionRemote { UserId = person, ShowCompanionRemote = "off" });

        Assert.Equal("off", KeysController.BuildKeys(config, person, false).ShowCompanionRemote);
        Assert.Equal("on", KeysController.BuildKeys(config, Guid.NewGuid(), false).ShowCompanionRemote);
        Assert.Equal("on", KeysController.BuildKeys(config, person, false).CompanionRemoteHost);
    }
}
