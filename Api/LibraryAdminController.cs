using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Admin-only read of this Jellyfin instance's own library, for the config
/// page's "Collection rows" section - specifically, the distinct tags
/// already in use on movies/shows, so an admin can pick a real, already-used
/// tag instead of typing one blind (same purpose as the app's own
/// TagPickerDialog, which does this client-side against whichever server is
/// connected - this is the server-side equivalent, querying Jellyfin's own
/// library directly via <see cref="ILibraryManager"/> rather than over
/// HTTP, since the plugin already runs inside the same process).
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin")]
[Produces("application/json")]
[Authorize(Policy = Policies.RequiresElevation)]
public class LibraryAdminController : ControllerBase
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryAdminController"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public LibraryAdminController(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Returns every distinct tag currently used on a movie or series in
    /// this Jellyfin instance's library, sorted case-insensitively.
    /// </summary>
    /// <returns>The distinct tag list.</returns>
    [HttpGet("tags")]
    public ActionResult<List<string>> GetTags()
    {
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Series },
            Recursive = true,
        };
        var items = _libraryManager.GetItemList(query);
        var tags = items
            .SelectMany(i => i.Tags ?? Array.Empty<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return tags;
    }
}
