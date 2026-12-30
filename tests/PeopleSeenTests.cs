using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-24 (BACKLOG-AB14): each person's last sync, device and app version, recorded on /keys
/// and shown to the settings page.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class PeopleSeenTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-seen-test-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _person = Guid.NewGuid();

    public PeopleSeenTests()
    {
        PeopleSeenStore.FolderOverride = _root;
        ControllerTestKit.InstallPlugin(new PluginConfiguration(), _root);
    }

    public void Dispose()
    {
        PeopleSeenStore.FolderOverride = null;
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_sync_is_kept_per_device_with_the_latest_first()
    {
        var start = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        PeopleSeenStore.Record(_person, "tv-1", "Living room TV", "0.86.0", start);
        PeopleSeenStore.Record(_person, "phone-1", "Phone", "0.85.3", start.AddMinutes(1));
        PeopleSeenStore.Record(_person, "tv-1", null, null, start.AddMinutes(2));

        var devices = PeopleSeenStore.For(_person);

        Assert.Equal(new[] { "tv-1", "phone-1" }, devices.Select(d => d.DeviceId));
        Assert.Equal("Living room TV", devices[0].DeviceName);
        Assert.Equal("0.86.0", devices[0].AppVersion);
        Assert.Equal(start.AddMinutes(2), devices[0].LastSync);
        Assert.True(File.Exists(Path.Combine(_root, "people-seen.json")));
    }

    [Fact]
    public void Only_the_latest_devices_are_kept()
    {
        var start = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < PeopleSeenStore.MaxDevicesPerPerson + 3; i++)
        {
            PeopleSeenStore.Record(_person, "device-" + i, "Device " + i, "0.86.0", start.AddMinutes(i));
        }

        var devices = PeopleSeenStore.For(_person);

        Assert.Equal(PeopleSeenStore.MaxDevicesPerPerson, devices.Count);
        Assert.Equal("device-12", devices[0].DeviceId);
        Assert.DoesNotContain(devices, d => d.DeviceId == "device-0");
    }

    [Fact]
    public async Task Keys_records_the_sessions_real_device_and_version_and_answers_as_before()
    {
        var session = new SessionInfo(null!, null!) { UserId = _person, DeviceId = "tv-2", DeviceName = "Bedroom TV", ApplicationVersion = "0.86.1" };
        var sessions = Stub.Create<ISessionManager>((m, _) => m.Name == "get_Sessions" ? new[] { session } : null);
        var auth = Stub.Create<IAuthorizationContext>((_, _) => Task.FromResult(new AuthorizationInfo
        {
            User = new User("profile2", "Default", "Default") { Id = _person },
            DeviceId = "tv-2",
            Device = "Scrunchee",
            Version = "1.0",
        }));
        var keys = new KeysController(auth, sessions) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

        var answer = (await keys.GetKeys()).Value!;

        Assert.NotEqual(string.Empty, answer.CompanionRemoteKey);
        var device = Assert.Single(PeopleSeenStore.For(_person));
        Assert.Equal(("Bedroom TV", "0.86.1"), (device.DeviceName, device.AppVersion));
    }

    [Fact]
    public void People_show_the_last_sync_and_every_device()
    {
        var when = new DateTime(2026, 12, 23, 9, 30, 0, DateTimeKind.Utc);
        var user = new User("Profile 2", "Default", "Default") { Id = _person };
        PeopleSeenStore.Record(_person, "phone-2", "Phone", "0.86.0", when);
        PeopleSeenStore.Record(_person, "tv-3", "TV", "0.85.3", when.AddHours(1));
        var userManager = Stub.Create<IUserManager>((m, _) => m.Name == "GetUsers" ? new[] { user, new User("Profile 3", "Default", "Default") } : null);

        var people = new SettingsAdminController(userManager).WithRequest().GetPeople().Value!;

        var p2 = people.Single(p => p.Id == _person);
        Assert.Equal(when.AddHours(1), p2.LastSync);
        Assert.Equal(("TV", "0.85.3"), (p2.DeviceName, p2.AppVersion));
        Assert.Equal(new[] { "TV", "Phone" }, p2.Devices.Select(d => d.DeviceName));
        var p3 = people.Single(p => p.Name == "Profile 3");
        Assert.Null(p3.LastSync);
        Assert.Empty(p3.Devices);
    }
}
