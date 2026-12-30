using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The app's Discovery "Not interested" and "marked watched" lists, per user.
/// The first user-writable store in this
/// plugin: a caller only ever reads or changes *their own* lists (user taken
/// from their authenticated Jellyfin session, never a parameter). Admins can
/// read every user's lists and remove entries - the way back for a user whose
/// "Not interested" titles are hidden everywhere.
/// </summary>
/// <remarks>
/// Stored as one small JSON file per user in the plugin's data folder, not in
/// <see cref="Configuration.PluginConfiguration"/> - the admin page saves the
/// whole configuration at once and would overwrite a user's change made while
/// it was open.
/// </remarks>
[ApiController]
[Route("ScrunchSync/v1")]
[Produces("application/json")]
public class HiddenTitlesController : ControllerBase
{
    private readonly IAuthorizationContext _authContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="HiddenTitlesController"/> class.
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    public HiddenTitlesController(IAuthorizationContext authContext)
    {
        _authContext = authContext;
    }

    /// <summary>
    /// Returns the calling user's own lists.
    /// </summary>
    /// <returns>The caller's hidden titles.</returns>
    [HttpGet("hidden")]
    [Authorize]
    public async Task<ActionResult<HiddenTitles>> GetOwn()
    {
        var userId = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).UserId;
        return HiddenTitlesStore.Read(userId);
    }

    /// <summary>
    /// Applies adds/removes to the calling user's own lists and returns the
    /// result. One call carries every change the app queued while offline.
    /// </summary>
    /// <param name="body">The changes.</param>
    /// <returns>The caller's hidden titles after the change.</returns>
    [HttpPost("hidden")]
    [Authorize]
    public async Task<ActionResult<HiddenTitles>> UpdateOwn([FromBody] HiddenTitlesChange body)
    {
        var userId = (await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false)).UserId;
        if (body.Changes.Any(c => !HiddenTitlesStore.IsValidList(c.List) || !HiddenTitlesStore.IsValidKey(c.Key)))
        {
            return BadRequest("Each change needs list 'notInterested' or 'markedWatched' and a key like 'm:123' or 's:456'.");
        }

        return HiddenTitlesStore.Apply(userId, body.Changes);
    }

    /// <summary>
    /// Admin only: every user's lists (users with nothing hidden are left out).
    /// </summary>
    /// <returns>One entry per user.</returns>
    [HttpGet("admin/hidden")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<List<UserHiddenTitles>> GetAll() => HiddenTitlesStore.ReadAll();

    /// <summary>
    /// Admin only: removes one title from a user's list.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="list">"notInterested" or "markedWatched".</param>
    /// <param name="key">The title key, e.g. "m:123".</param>
    /// <returns>That user's lists after the change.</returns>
    [HttpDelete("admin/hidden/{userId}/{list}/{key}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<HiddenTitles> AdminRemove([FromRoute] Guid userId, [FromRoute] string list, [FromRoute] string key)
    {
        if (!HiddenTitlesStore.IsValidList(list) || !HiddenTitlesStore.IsValidKey(key))
        {
            return BadRequest("Unknown list or key.");
        }

        return HiddenTitlesStore.Apply(userId, new List<HiddenTitleChange> { new() { List = list, Key = key, Remove = true } });
    }

    /// <summary>
    /// Admin only: empties one of a user's lists.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="list">"notInterested" or "markedWatched".</param>
    /// <returns>That user's lists after the change.</returns>
    [HttpDelete("admin/hidden/{userId}/{list}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<HiddenTitles> AdminClear([FromRoute] Guid userId, [FromRoute] string list)
    {
        if (!HiddenTitlesStore.IsValidList(list))
        {
            return BadRequest("Unknown list.");
        }

        return HiddenTitlesStore.Clear(userId, list);
    }
}

/// <summary>
/// File-backed per-user store behind <see cref="HiddenTitlesController"/>.
/// </summary>
public static class HiddenTitlesStore
{
    /// <summary>The app's "Not interested" list.</summary>
    public const string NotInterestedList = "notInterested";

    /// <summary>The app's Discovery "marked watched" list.</summary>
    public const string MarkedWatchedList = "markedWatched";

    private const int MaxTitleLength = 300;

    private static readonly object _lock = new();
    private static readonly Regex _keyPattern = new(@"^[ms]:\d{1,10}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    /// <summary>
    /// Gets or sets the folder the per-user files live in. Defaults to the
    /// plugin's own data folder; tests point it elsewhere.
    /// </summary>
    public static string? FolderOverride { get; set; }

    private static string Folder => FolderOverride ?? Path.Combine(Plugin.Instance!.DataFolderPath, "hidden");

    /// <summary>Whether <paramref name="list"/> names one of the two lists.</summary>
    /// <param name="list">The list name.</param>
    /// <returns>True if known.</returns>
    public static bool IsValidList(string? list) => list == NotInterestedList || list == MarkedWatchedList;

    /// <summary>Whether <paramref name="key"/> is an app title key ("m:123" / "s:456").</summary>
    /// <param name="key">The key.</param>
    /// <returns>True if well-formed.</returns>
    public static bool IsValidKey(string? key) => key != null && _keyPattern.IsMatch(key);

    /// <summary>Reads a user's lists (empty when they have none).</summary>
    /// <param name="userId">The user.</param>
    /// <returns>Their lists.</returns>
    public static HiddenTitles Read(Guid userId)
    {
        lock (_lock)
        {
            return ReadUnlocked(userId);
        }
    }

    /// <summary>Reads every user's lists, skipping users with nothing hidden.</summary>
    /// <returns>One entry per user.</returns>
    public static List<UserHiddenTitles> ReadAll()
    {
        lock (_lock)
        {
            if (!Directory.Exists(Folder))
            {
                return new List<UserHiddenTitles>();
            }

            var result = new List<UserHiddenTitles>();
            foreach (var file in Directory.GetFiles(Folder, "*.json"))
            {
                if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var userId))
                {
                    continue;
                }

                var lists = ReadUnlocked(userId);
                if (lists.NotInterested.Count == 0 && lists.MarkedWatched.Count == 0)
                {
                    continue;
                }

                result.Add(new UserHiddenTitles { UserId = userId, NotInterested = lists.NotInterested, MarkedWatched = lists.MarkedWatched });
            }

            return result;
        }
    }

    /// <summary>Applies adds/removes in order and saves.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="changes">The changes (already validated).</param>
    /// <returns>Their lists after the change.</returns>
    public static HiddenTitles Apply(Guid userId, IEnumerable<HiddenTitleChange> changes)
    {
        lock (_lock)
        {
            var lists = ReadUnlocked(userId);
            foreach (var change in changes)
            {
                var target = change.List == NotInterestedList ? lists.NotInterested : lists.MarkedWatched;
                var existing = target.FindIndex(t => t.Key == change.Key);
                if (change.Remove)
                {
                    if (existing >= 0)
                    {
                        target.RemoveAt(existing);
                    }

                    continue;
                }

                var title = (change.Title ?? string.Empty).Trim();
                if (title.Length > MaxTitleLength)
                {
                    title = title[..MaxTitleLength];
                }

                if (existing >= 0)
                {
                    // Re-adding keeps the original date; fills in a title
                    // the first add didn't have.
                    if (title.Length > 0)
                    {
                        target[existing].Title = title;
                    }

                    continue;
                }

                target.Add(new HiddenTitle { Key = change.Key, Title = title, AddedAt = DateTime.UtcNow });
            }

            WriteUnlocked(userId, lists);
            return lists;
        }
    }

    /// <summary>Empties one list and saves.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="list">The list name (already validated).</param>
    /// <returns>Their lists after the change.</returns>
    public static HiddenTitles Clear(Guid userId, string list)
    {
        lock (_lock)
        {
            var lists = ReadUnlocked(userId);
            (list == NotInterestedList ? lists.NotInterested : lists.MarkedWatched).Clear();
            WriteUnlocked(userId, lists);
            return lists;
        }
    }

    /// <summary>Removes everything a user hid (their file), for someone no longer on the server.</summary>
    /// <param name="userId">The user.</param>
    public static void Forget(Guid userId)
    {
        lock (_lock)
        {
            var path = PathFor(userId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static string PathFor(Guid userId) => Path.Combine(Folder, userId.ToString("N") + ".json");

    private static HiddenTitles ReadUnlocked(Guid userId)
    {
        var path = PathFor(userId);
        if (!File.Exists(path))
        {
            return new HiddenTitles();
        }

        try
        {
            return JsonSerializer.Deserialize<HiddenTitles>(File.ReadAllText(path)) ?? new HiddenTitles();
        }
        catch (JsonException)
        {
            // A damaged file shouldn't lock the user out of Discovery - start
            // over (the app re-sends its local copy on the next sync).
            return new HiddenTitles();
        }
    }

    private static void WriteUnlocked(Guid userId, HiddenTitles lists)
    {
        Directory.CreateDirectory(Folder);
        var path = PathFor(userId);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(lists, _json));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>
/// One user's two lists.
/// </summary>
public class HiddenTitles
{
    /// <summary>Gets or sets the titles the user marked "Not interested".</summary>
    public List<HiddenTitle> NotInterested { get; set; } = new();

    /// <summary>Gets or sets the Discovery titles the user marked watched.</summary>
    public List<HiddenTitle> MarkedWatched { get; set; } = new();
}

/// <summary>
/// <see cref="HiddenTitles"/> plus whose they are, for the admin page.
/// </summary>
public class UserHiddenTitles : HiddenTitles
{
    /// <summary>Gets or sets the Jellyfin user id.</summary>
    public Guid UserId { get; set; }
}

/// <summary>
/// One hidden title.
/// </summary>
public class HiddenTitle
{
    /// <summary>Gets or sets the app's key: "m:&lt;tmdbId&gt;" (movie) or "s:&lt;tmdbId&gt;" (show).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the title as the app showed it. May be empty.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets when it was first added (UTC).</summary>
    public DateTime AddedAt { get; set; }
}

/// <summary>
/// Body of <see cref="HiddenTitlesController.UpdateOwn"/>.
/// </summary>
public class HiddenTitlesChange
{
    /// <summary>Gets or sets the changes, applied in order.</summary>
    public List<HiddenTitleChange> Changes { get; set; } = new();
}

/// <summary>
/// One add or remove.
/// </summary>
public class HiddenTitleChange
{
    /// <summary>Gets or sets the list: "notInterested" or "markedWatched".</summary>
    public string List { get; set; } = string.Empty;

    /// <summary>Gets or sets the title key, e.g. "m:123".</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the title, for the admin page (adds only, optional).</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets a value indicating whether this removes the key instead of adding it.</summary>
    public bool Remove { get; set; }
}
