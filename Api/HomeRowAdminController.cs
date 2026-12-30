using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Admin-only discovery of the Home row ids the app can order/hide, for the
/// config page's Home tab "Home row order" picker - modeled directly on
/// <see cref="LibraryAdminController"/>'s own tag-discovery endpoint.
///
/// Does not offer <c>home.continue</c>/<c>home.nextup</c> or their
/// per-library <c>.continue</c>/<c>.nextup</c> twins. Per the app's own
/// <c>DiscoverProvider._fetchHomeHubs</c>: Home always calls
/// <c>getHubsFromAllServers(includePlaybackHubs: false, ...)</c>, which
/// means those four row shapes are **never fetched for Home at all** - only
/// <c>.recent</c> ever renders there (Continue Watching is covered entirely
/// by the separate <c>continue_watching</c> sentinel row, which already
/// merges Resume + NextUp into one row for both Plex and Jellyfin). Offering
/// them would let an admin "order" a row that can never appear.
///
/// Nor the global <c>home.recent</c> ("Recently Added" across the whole
/// server). Traced <c>DataAggregationService.getHubsFromAllServers</c>: the
/// global-hub path only ever runs when <c>client.capabilities.richHubs</c>
/// is true, and <c>ServerCapabilities.jellyfin.richHubs</c> is hardcoded
/// <c>false</c> (only Plex's capability set has it true) - so for a
/// Jellyfin server this endpoint runs, not <c>fetchGlobalHubs</c>, every
/// single time, with no exceptions. Only the per-library
/// <c>library.&lt;id&gt;.recent</c> rows this loop already builds are ever
/// real for Jellyfin.
///
/// Extended to also offer the Seerr/scrob recommendation rows -
/// these turned out to be fixable after all, since (unlike Trakt, which
/// stays entirely local/per-device with nothing synced through this plugin)
/// their app-side ids are **fixed sentinel strings**
/// (<c>seerrTrendingMovies</c>/<c>seerrTrendingTv</c>/<c>seerrMyRequests</c>/
/// <c>scrobRecommendations</c>), not per-server-discovered composite keys -
/// there's nothing to "discover," only a decision of whether to offer the
/// slot at all, gated on whether the relevant integration is configured
/// for the server at all (not on whether any specific user currently has
/// it toggled on in the app - a default order can still usefully place the
/// row even for someone who hasn't enabled it yet).
///
/// Still out of reach: Trakt's recommendation row (<c>traktRecommendations</c>)
/// - Trakt login is local/per-device, never synced through this plugin at
/// all, so there's no signal here to gate on. And the app's own tagged/
/// collection row (<c>taggedRow.&lt;tag&gt;...</c>) - its id embeds each
/// user's own configured tag, so a single server-wide default order list
/// can't represent it as one shared slot the way every other row here works;
/// needs its own design before it can be added.
///
/// Also offers one
/// <c>seasonalRows</c> slot, "Seasons", standing for every active season's
/// rows - each season's "in your library" row, then its "to request" row
/// (1.43 listed two rows per season; the user wanted the one option). And
/// the tagged-row problem above is solved with one slot,
/// <c>taggedRows</c>: it stands for all of a user's tag/collection/playlist
/// rows (movies and TV), whatever that user picked, so changing a tag or
/// switching to collections keeps the same place in the order. The app
/// expands it (see its <c>resolveHomeRowOrder</c>).
///
/// Returns bare row identifiers, not the app's full composite
/// <c>MediaHub.homeRowId</c> key (which additionally prefixes the app's own
/// per-connection server id for the native rows - something this plugin,
/// running inside the Jellyfin server process, has no reason to know about).
/// The Seerr/scrob/Continue Watching ids are NOT server-id-prefixed at all
/// (fixed sentinels), so those pass through unchanged. The app composes the
/// native rows' full keys at sync time - see <c>runScrunchSync</c>'s own doc.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin")]
[Produces("application/json")]
[Authorize(Policy = Policies.RequiresElevation)]
public class HomeRowAdminController : ControllerBase
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="HomeRowAdminController"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public HomeRowAdminController(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Returns every Home row id/label pair this plugin can discover or
    /// otherwise knows is offerable: the fixed Continue Watching sentinel,
    /// one Recently Added row per real library (sorted case-insensitively
    /// by name - no global "Recently Added" option, since that never
    /// actually renders on a Jellyfin server), and - only when the
    /// relevant integration is configured at the server level - the
    /// Seerr trending/my-requests rows and the scrob recommendations row.
    /// </summary>
    /// <returns>The discoverable Home row options.</returns>
    [HttpGet("home-rows")]
    public ActionResult<List<HomeRowOption>> GetHomeRows()
    {
        var config = Plugin.Instance!.Configuration;
        var options = new List<HomeRowOption>
        {
            new HomeRowOption { Id = "continue_watching", Label = "Continue Watching" },
        };

        var seerrConfigured = !string.IsNullOrEmpty(config.SeerrBaseUrl) && !string.IsNullOrEmpty(config.SeerrApiKey);
        options.Add(new HomeRowOption { Id = "seasonalRows", Label = "Seasons (each season's in your library, then to request)" });
        options.Add(new HomeRowOption { Id = "taggedRows", Label = "Tag rows (each user's tag, collection or playlist rows)" });

        // Only library kinds the app actually gives a Home row to - traced
        // JellyfinMappers._libraryKindFromCollectionType: movies/tvshows map
        // to MediaKind.movie/.show, musicvideos/homevideos both map to
        // MediaKind.clip, and _fetchHomeHubs filters to exactly
        // movie/show/clip. Everything else (music, photos, boxsets,
        // playlists, mixed, or no CollectionType at all) maps to
        // MediaKind.unknown and never gets a Home row - offering it here
        // would be the same "orderable row that can never appear" bug
        // already fixed twice over for other row shapes.
        var eligibleTypes = new HashSet<CollectionTypeOptions>
        {
            CollectionTypeOptions.movies,
            CollectionTypeOptions.tvshows,
            CollectionTypeOptions.musicvideos,
            CollectionTypeOptions.homevideos,
        };
        var folders = _libraryManager.GetVirtualFolders()
            .Where(f => f.CollectionType.HasValue && eligibleTypes.Contains(f.CollectionType.Value));
        foreach (var folder in folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            options.Add(new HomeRowOption { Id = $"library.{folder.ItemId}.recent", Label = $"Recently Added in {folder.Name}" });
        }

        if (seerrConfigured)
        {
            options.Add(new HomeRowOption { Id = "seerrTrendingMovies", Label = "Seerr: Trending Movies" });
            options.Add(new HomeRowOption { Id = "seerrTrendingTv", Label = "Seerr: Trending TV" });
            options.Add(new HomeRowOption { Id = "seerrMyRequests", Label = "Seerr: My Requests" });
        }

        if (!string.IsNullOrEmpty(config.ScrobBaseUrl))
        {
            options.Add(new HomeRowOption { Id = "scrobRecommendations", Label = "Scrob Recommendations" });
        }

        return options;
    }
}

/// <summary>
/// One discoverable Home row - a bare row id (see <see cref="HomeRowAdminController.GetHomeRows"/>'s
/// own doc for the composite-key caveat) plus a human-readable label for
/// the admin picker.
/// </summary>
public class HomeRowOption
{
    /// <summary>
    /// Gets or sets the bare row id.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the human-readable label shown on the admin config page.
    /// </summary>
    public string Label { get; set; } = string.Empty;
}
