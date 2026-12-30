using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Admin-only view of the shared disk cache (<see cref="ServiceCache"/>) for
/// the config page: how much it holds, and a button to empty it.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin/cache")]
[Produces("application/json")]
[Authorize(Policy = Policies.RequiresElevation)]
public class CacheAdminController : ControllerBase
{
    /// <summary>
    /// How much the cache holds now, its limit, and where it is.
    /// </summary>
    /// <returns>The cache's state.</returns>
    [HttpGet]
    public ActionResult<CacheStatus> Get()
    {
        var plugin = Plugin.Instance!;
        var (bytes, entries) = plugin.Cache.Stats();
        return new CacheStatus
        {
            UsedBytes = bytes,
            Entries = entries,
            MaxSizeMb = plugin.Configuration.CacheMaxSizeMb,
            Folder = plugin.Cache.Root,
        };
    }

    /// <summary>
    /// Empties the cache. Everything is fetched again when next asked for.
    /// </summary>
    /// <returns>No content.</returns>
    [HttpDelete]
    public IActionResult Clear()
    {
        Plugin.Instance!.Cache.Clear();
        return NoContent();
    }

    /// <summary>
    /// Applies a lowered limit straight away instead of on the next stored entry.
    /// </summary>
    /// <returns>The cache's state after trimming.</returns>
    [HttpPost("trim")]
    public ActionResult<CacheStatus> Trim()
    {
        Plugin.Instance!.Cache.Trim();
        return Get();
    }

    /// <summary>
    /// The cache's state.
    /// </summary>
    public class CacheStatus
    {
        /// <summary>
        /// Gets or sets the bytes on disk.
        /// </summary>
        public long UsedBytes { get; set; }

        /// <summary>
        /// Gets or sets the number of stored entries.
        /// </summary>
        public int Entries { get; set; }

        /// <summary>
        /// Gets or sets the limit in MB; 0 means off.
        /// </summary>
        public int MaxSizeMb { get; set; }

        /// <summary>
        /// Gets or sets the folder the cache is kept in.
        /// </summary>
        public string Folder { get; set; } = string.Empty;
    }
}
