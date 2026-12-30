using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Jellyfin.Plugin.ScrunchSync.Api;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// SYNC-02: someone allowed to refresh libraries may scan or refresh only a library they can
/// see; the root of every library, a folder inside a library and a hidden library read as not
/// found. Administrators may use any folder.
/// </summary>
[Collection("Plugin.Instance")]
public sealed class LibraryRefreshTests : IDisposable
{
    private static readonly Guid Visible = Guid.NewGuid();
    private static readonly Guid Hidden = Guid.NewGuid();
    private static readonly Guid Root = Guid.NewGuid();
    private static readonly Guid Inside = Guid.NewGuid();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "scrunchsync-refresh-test-" + Guid.NewGuid().ToString("N"));

    private readonly Dictionary<Guid, BaseItem> _items = new()
    {
        [Visible] = new CollectionFolder { Id = Visible },
        [Hidden] = new CollectionFolder { Id = Hidden },
        [Root] = new AggregateFolder { Id = Root },
        [Inside] = new Folder { Id = Inside },
    };

    public LibraryRefreshTests()
    {
        ControllerTestKit.InstallPlugin(new PluginConfiguration { AllowLibraryRefresh = true }, _root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private LibraryRefreshController Controller(bool admin, List<Guid>? asked = null)
    {
        var library = Stub.Create<ILibraryManager>((m, args) =>
            m.Name == "GetItemById" && args?.Length == 1 && args[0] is Guid id && _items.TryGetValue(id, out var item) ? item : null);
        return new LibraryRefreshController(
            ControllerTestKit.Caller(Guid.NewGuid(), admin),
            Stub.Create<ITaskManager>((_, _) => null),
            library,
            Stub.Create<IFileSystem>((_, _) => null),
            Stub.Create<ILogger<LibraryRefreshController>>((_, _) => null),
            (folder, _) =>
            {
                asked?.Add(folder.Id);
                return folder.Id == Visible;
            }).WithRequest();
    }

    private static int? StatusOf<T>(ActionResult<T> answer) => answer.Result switch
    {
        null => 200,
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => null,
    };

    [Theory]
    [InlineData("visible", 200)]
    [InlineData("hidden", 404)]
    [InlineData("root", 404)]
    [InlineData("inside", 404)]
    [InlineData("missing", 404)]
    public async Task A_profile_sees_the_status_of_only_a_library_it_can_see(string which, int status)
    {
        var answer = await Controller(admin: false).GetLibraryStatus(Id(which));

        Assert.Equal(status, StatusOf(answer));
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("root")]
    [InlineData("inside")]
    [InlineData("missing")]
    public async Task A_profile_cant_refresh_anything_but_a_library_it_can_see(string which)
    {
        foreach (var mode in new[] { "scan", "metadata" })
        {
            var answer = await Controller(admin: false).RefreshLibrary(Id(which), mode);

            Assert.Equal(404, StatusOf(answer));
        }
    }

    [Fact]
    public async Task A_profile_may_refresh_a_library_it_can_see()
    {
        var answer = await Controller(admin: false).RefreshLibrary(Visible, "scan");

        Assert.Equal(200, StatusOf(answer));
        Assert.True(answer.Value!.Started);
    }

    [Theory]
    [InlineData("visible")]
    [InlineData("hidden")]
    [InlineData("root")]
    [InlineData("inside")]
    public async Task An_administrator_may_use_any_folder_and_isnt_checked(string which)
    {
        var asked = new List<Guid>();

        var answer = await Controller(admin: true, asked).GetLibraryStatus(Id(which));

        Assert.Equal(200, StatusOf(answer));
        Assert.Empty(asked);
    }

    [Fact]
    public async Task A_profile_not_allowed_to_refresh_is_refused_first()
    {
        Plugin.Instance!.Configuration.AllowLibraryRefresh = false;

        var answer = await Controller(admin: false).GetLibraryStatus(Visible);

        Assert.Equal(403, StatusOf(answer));
    }

    private static Guid Id(string which) => which switch
    {
        "visible" => Visible,
        "hidden" => Hidden,
        "root" => Root,
        "inside" => Inside,
        _ => Guid.NewGuid(),
    };
}
