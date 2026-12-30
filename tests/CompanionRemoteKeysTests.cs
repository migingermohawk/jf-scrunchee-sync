using System;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

public class CompanionRemoteKeysTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void A_secret_is_created_once()
    {
        var config = new PluginConfiguration();
        Assert.True(CompanionRemoteKeys.EnsureSecret(config));
        var secret = config.CompanionRemoteSecret;
        Assert.Equal(32, Convert.FromBase64String(secret).Length);
        Assert.False(CompanionRemoteKeys.EnsureSecret(config));
        Assert.Equal(secret, config.CompanionRemoteSecret);
    }

    [Fact]
    public void A_broken_secret_is_replaced()
    {
        var config = new PluginConfiguration { CompanionRemoteSecret = "not base64!" };
        Assert.True(CompanionRemoteKeys.EnsureSecret(config));
        Assert.Equal(32, Convert.FromBase64String(config.CompanionRemoteSecret).Length);
    }

    [Fact]
    public void Each_user_gets_their_own_stable_key()
    {
        var config = new PluginConfiguration();
        CompanionRemoteKeys.EnsureSecret(config);

        var a = CompanionRemoteKeys.KeyFor(config.CompanionRemoteSecret, UserA);
        Assert.Equal(32, Convert.FromBase64String(a).Length);
        Assert.Equal(a, CompanionRemoteKeys.KeyFor(config.CompanionRemoteSecret, UserA));
        Assert.NotEqual(a, CompanionRemoteKeys.KeyFor(config.CompanionRemoteSecret, UserB));
    }

    [Fact]
    public void Another_server_gives_other_keys()
    {
        var one = new PluginConfiguration();
        var two = new PluginConfiguration();
        CompanionRemoteKeys.EnsureSecret(one);
        CompanionRemoteKeys.EnsureSecret(two);
        Assert.NotEqual(
            CompanionRemoteKeys.KeyFor(one.CompanionRemoteSecret, UserA),
            CompanionRemoteKeys.KeyFor(two.CompanionRemoteSecret, UserA));
    }

    [Fact]
    public void No_secret_or_no_user_gives_no_key()
    {
        Assert.Equal(string.Empty, CompanionRemoteKeys.KeyFor(string.Empty, UserA));
        Assert.Equal(string.Empty, CompanionRemoteKeys.KeyFor(Convert.ToBase64String(new byte[32]), Guid.Empty));
    }
}

/// <summary>
/// SYNC-06 (BACKLOG-AB14): the settings page's reset button gives everyone a new key.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class RemoteKeysResetTests : IDisposable
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scrunchsync-keys-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_root))
        {
            System.IO.Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_reset_gives_everyone_a_new_key()
    {
        var config = new PluginConfiguration();
        CompanionRemoteKeys.EnsureSecret(config);
        var before = CompanionRemoteKeys.KeyFor(config.CompanionRemoteSecret, UserA);

        CompanionRemoteKeys.ResetSecret(config);

        Assert.Equal(32, Convert.FromBase64String(config.CompanionRemoteSecret).Length);
        var after = CompanionRemoteKeys.KeyFor(config.CompanionRemoteSecret, UserA);
        Assert.NotEqual(string.Empty, after);
        Assert.NotEqual(before, after);
        Assert.False(CompanionRemoteKeys.EnsureSecret(config));
    }

    [Fact]
    public void The_reset_button_changes_the_servers_secret_and_is_for_administrators_only()
    {
        var config = new PluginConfiguration();
        ControllerTestKit.InstallPlugin(config, _root);
        var before = config.CompanionRemoteSecret;
        Assert.NotEqual(string.Empty, before);

        var result = new RemoteKeysAdminController().Reset();

        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(result);
        Assert.NotEqual(before, Plugin.Instance!.Configuration.CompanionRemoteSecret);
        var authorize = Assert.Single(typeof(RemoteKeysAdminController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true));
        Assert.Equal(MediaBrowser.Common.Api.Policies.RequiresElevation, ((Microsoft.AspNetCore.Authorization.AuthorizeAttribute)authorize).Policy);
    }
}
