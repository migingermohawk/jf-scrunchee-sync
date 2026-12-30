using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// "Fix this version": replaces a bad movie
/// or episode file with a different release. The app sends the Jellyfin
/// item; the plugin finds the Radarr/Sonarr that holds that file among the
/// instances configured in Seerr (stream and download arrs alike), marks the
/// grab behind it as failed (which blocklists that exact release), deletes
/// the file, drops the dead Jellyfin entry, and starts a search. Optionally
/// opens a Seerr issue with the reason. Runs under the stored admin keys
/// after checking the caller's permission and that they can see the item.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/seerr/fix-version")]
[Produces("application/json")]
[Authorize]
public class FixVersionController : ControllerBase
{
    // Radarr/Sonarr history event types.
    private const string Grabbed = "grabbed";
    private const string Imported = "downloadFolderImported";

    private static readonly Dictionary<string, (int IssueType, string Label)> Reasons = new()
    {
        ["wontPlay"] = (1, "won't play"),
        ["badQuality"] = (1, "bad video quality"),
        ["wrongLanguage"] = (2, "wrong language"),
        ["badAudioOrSubs"] = (4, "bad audio or subtitles"),
    };

    private readonly IAuthorizationContext _authContext;
    private readonly ILibraryManager _libraryManager;
    private readonly ServiceHttp _http;
    private readonly ILogger<FixVersionController>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FixVersionController"/> class.
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="logger">Optional logger.</param>
    public FixVersionController(
        IAuthorizationContext authContext,
        ILibraryManager libraryManager,
        ILogger<FixVersionController>? logger = null)
        : this(authContext, libraryManager, ServiceHttp.Shared, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FixVersionController"/> class with its own
    /// way of reaching Seerr and Radarr/Sonarr (tests).
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="http">Sends the calls to Seerr and Radarr/Sonarr.</param>
    /// <param name="logger">Optional logger.</param>
    internal FixVersionController(
        IAuthorizationContext authContext,
        ILibraryManager libraryManager,
        ServiceHttp http,
        ILogger<FixVersionController>? logger = null)
    {
        _authContext = authContext;
        _libraryManager = libraryManager;
        _http = http;
        _logger = logger;
    }

    /// <summary>
    /// Resolves whether a non-admin user may use "Fix this version": their
    /// own override ("allow"/"deny") if set, else the server default.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userOverride">The caller's content-defaults override, if any.</param>
    /// <returns>True if allowed.</returns>
    public static bool IsAllowed(PluginConfiguration config, UserContentDefaults? userOverride) =>
        ChoicePolicy.AllowDeny(userOverride?.FixVersionOverride, config.AllowFixVersion);

    /// <summary>
    /// Blocklists the release behind the item's file, deletes the file and
    /// searches for another. Movies and single episodes only.
    /// </summary>
    /// <param name="body">The Jellyfin item and the reason.</param>
    /// <returns>What happened, plus a ticket for <see cref="GetStatus"/>.</returns>
    [HttpPost]
    public async Task<ActionResult<FixVersionResult>> Fix([FromBody] FixVersionRequest body)
    {
        if (!Reasons.TryGetValue(body.Reason ?? string.Empty, out var reason))
        {
            return BadRequest("reason must be one of: " + string.Join(", ", Reasons.Keys));
        }

        var caller = await ResolveCallerAsync().ConfigureAwait(false);
        if (caller.Error != null)
        {
            return caller.Error;
        }

        var item = _libraryManager.GetItemById(body.ItemId);
        if (item == null || (caller.User != null && !item.IsVisible(caller.User)))
        {
            return NotFound("Item not found.");
        }

        var target = ReadTarget(item);
        if (target == null)
        {
            return BadRequest("Only movies and single episodes can be fixed, and they need a TMDB (movie) or TVDB (series) id.");
        }

        var instances = await GetArrInstancesAsync(caller, target.IsMovie).ConfigureAwait(false);
        if (instances == null)
        {
            return StatusCode(502, "Couldn't read the Radarr/Sonarr list from Seerr.");
        }

        var candidates = new List<ArrFile>();
        foreach (var instance in instances)
        {
            var found = await FindFileAsync(instance, target).ConfigureAwait(false);
            if (found != null)
            {
                candidates.Add(found);
            }
        }

        var owner = PickOwner(candidates, item.Path);
        if (owner == null)
        {
            return candidates.Count == 0
                ? NotFound($"No {(target.IsMovie ? "Radarr" : "Sonarr")} has a file for this {(target.IsMovie ? "movie" : "episode")}.")
                : StatusCode(409, "More than one Radarr/Sonarr has a file for this and none matches the one Jellyfin plays.");
        }

        var result = new FixVersionResult
        {
            Ticket = new FixVersionTicket
            {
                IsMovie = target.IsMovie,
                InstanceId = owner.Instance.Id,
                ArrItemId = owner.ArrItemId,
                EpisodeIds = owner.EpisodeIds,
            },
        };

        // 1. Blocklist the release (best effort: a file imported by hand has no grab).
        var history = await GetHistoryAsync(owner).ConfigureAwait(false);
        var grabId = PickGrab(history, owner);
        if (grabId is int id)
        {
            var failed = await ServiceHttp.SendAsync(owner.Instance.Client, HttpMethod.Post, $"{owner.Instance.BaseUrl}/history/failed/{id}", null).ConfigureAwait(false);
            result.Blocklisted = failed.IsSuccess;
        }

        // 2. Delete the file. 404 = already gone, the goal state.
        var filePath = target.IsMovie ? "moviefile" : "episodefile";
        var del = await ServiceHttp.SendAsync(owner.Instance.Client, HttpMethod.Delete, $"{owner.Instance.BaseUrl}/{filePath}/{owner.FileId}", null).ConfigureAwait(false);
        if (!del.IsSuccess && del.Status != HttpStatusCode.NotFound)
        {
            result.Error = $"Couldn't delete the file ({owner.Instance.Name} HTTP {(int)del.Status}).";
            return result;
        }

        result.Deleted = true;

        // Sonarr's "Unmonitor Deleted Episodes" setting unmonitors an episode
        // when its file is deleted; re-enable monitoring before searching.
        if (!target.IsMovie && owner.EpisodeIds.Length > 0)
        {
            await SetEpisodesMonitoredAsync(owner.Instance, owner.EpisodeIds, _logger).ConfigureAwait(false);
        }

        // 3. Search for another release, rather than relying on the arr's
        // own "redownload failed" setting.
        object command = target.IsMovie
            ? new { name = "MoviesSearch", movieIds = new[] { owner.ArrItemId } }
            : new { name = "EpisodeSearch", episodeIds = owner.EpisodeIds };
        var search = await ServiceHttp.SendAsync(owner.Instance.Client, HttpMethod.Post, $"{owner.Instance.BaseUrl}/command", command).ConfigureAwait(false);
        result.Searching = search.IsSuccess;
        if (!search.IsSuccess)
        {
            result.Error = $"File deleted, but starting the search failed ({owner.Instance.Name} HTTP {(int)search.Status}).";
        }

        // 4. Seerr issue (server setting), best effort.
        if (Plugin.Instance!.Configuration.FixVersionSeerrIssue)
        {
            result.IssueOpened = await OpenIssueAsync(caller, target, reason, item).ConfigureAwait(false);
        }

        // Sonarr's EpisodeFileDeletedEvent handler can run asynchronously after
        // DELETE returns and flip monitored back to false; verify and re-apply.
        if (!target.IsMovie && owner.EpisodeIds.Length > 0)
        {
            await VerifyEpisodesMonitoredAsync(owner.Instance, owner.EpisodeIds, logger: _logger).ConfigureAwait(false);
        }

        // Drop the deleted entry off the request path so Jellyfin's SQLite
        // write lock doesn't stall the HTTP response.
        _ = Task.Run(() => DropIfGone(item));

        return result;
    }

    /// <summary>
    /// Where a fix has got to: "searching" (no download yet), "downloading"
    /// (in the arr's queue), "imported" (the arr has a file, Jellyfin not yet)
    /// or "ready" (Jellyfin has it).
    /// </summary>
    /// <param name="isMovie">From the ticket.</param>
    /// <param name="instanceId">From the ticket.</param>
    /// <param name="arrItemId">From the ticket: Radarr movie id or Sonarr series id.</param>
    /// <param name="episodeIds">From the ticket: Sonarr episode ids (comma-separated).</param>
    /// <returns>The state.</returns>
    [HttpGet("status")]
    public async Task<ActionResult<FixVersionStatus>> GetStatus(
        [FromQuery] bool isMovie,
        [FromQuery] int instanceId,
        [FromQuery] int arrItemId,
        [FromQuery] string? episodeIds = null)
    {
        var caller = await ResolveCallerAsync().ConfigureAwait(false);
        if (caller.Error != null)
        {
            return caller.Error;
        }

        var instance = (await GetArrInstancesAsync(caller, isMovie).ConfigureAwait(false))?.FirstOrDefault(i => i.Id == instanceId);
        if (instance == null)
        {
            return NotFound("That Radarr/Sonarr isn't configured in Seerr any more.");
        }

        var episodes = (episodeIds ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => int.TryParse(e, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0)
            .Where(v => v > 0)
            .ToArray();

        bool hasFile;
        int? tmdbId = null;
        int? tvdbId = null;
        var seasonEpisode = new List<(int Season, int Episode)>();
        if (isMovie)
        {
            var movie = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/movie/{arrItemId}", null).ConfigureAwait(false);
            if (!movie.IsSuccess)
            {
                return StatusCode(502, $"{instance.Name} HTTP {(int)movie.Status}");
            }

            using var doc = ServiceHttp.ParseOrNull(movie.Body);
            var root = doc?.RootElement ?? default;
            hasFile = ServiceHttp.IsTrue(root, "hasFile");
            tmdbId = IntOrNull(root, "tmdbId");
        }
        else
        {
            hasFile = episodes.Length > 0;
            var unmonitored = new List<int>();
            foreach (var episodeId in episodes)
            {
                var ep = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/episode/{episodeId}", null).ConfigureAwait(false);
                if (!ep.IsSuccess)
                {
                    return StatusCode(502, $"{instance.Name} HTTP {(int)ep.Status}");
                }

                using var doc = ServiceHttp.ParseOrNull(ep.Body);
                var root = doc?.RootElement ?? default;
                hasFile &= ServiceHttp.IsTrue(root, "hasFile");
                if (!ServiceHttp.IsTrue(root, "monitored"))
                {
                    unmonitored.Add(episodeId);
                }

                seasonEpisode.Add((IntOrNull(root, "seasonNumber") ?? -1, IntOrNull(root, "episodeNumber") ?? -1));
            }

            if (unmonitored.Count > 0)
            {
                // Sonarr's "Unmonitor Deleted Episodes" disk scan can fire well after
                // DELETE /episodefile returns; re-monitor whenever status polling sees it.
                await SetEpisodesMonitoredAsync(instance, unmonitored.ToArray(), _logger).ConfigureAwait(false);
            }

            if (hasFile)
            {
                var series = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/series/{arrItemId}", null).ConfigureAwait(false);
                if (series.IsSuccess)
                {
                    using var doc = ServiceHttp.ParseOrNull(series.Body);
                    tvdbId = IntOrNull(doc?.RootElement ?? default, "tvdbId");
                }
            }
        }

        if (hasFile)
        {
            return new FixVersionStatus { State = InJellyfin(isMovie, tmdbId, tvdbId, seasonEpisode) ? "ready" : "imported" };
        }

        var queuePath = isMovie
            ? $"queue/details?movieId={arrItemId}"
            : $"queue/details?seriesId={arrItemId}";
        var queue = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/{queuePath}", null).ConfigureAwait(false);
        var downloading = false;
        if (queue.IsSuccess)
        {
            using var doc = ServiceHttp.ParseOrNull(queue.Body);
            downloading = ServiceHttp.Items(doc?.RootElement ?? default).Any(q =>
                isMovie || (IntOrNull(q, "episodeId") is int e && episodes.Contains(e)));
        }

        return new FixVersionStatus { State = downloading ? "downloading" : "searching" };
    }

    /// <summary>
    /// Picks the arr whose file is the one Jellyfin plays: the only one with
    /// a file, else the one whose file name matches Jellyfin's (paths differ
    /// between containers, names don't).
    /// </summary>
    /// <param name="candidates">One entry per arr that has a file.</param>
    /// <param name="jellyfinPath">The Jellyfin item's file path.</param>
    /// <returns>The owner, or null when there's none or it's ambiguous.</returns>
    internal static ArrFile? PickOwner(IReadOnlyList<ArrFile> candidates, string? jellyfinPath)
    {
        var distinct = new List<ArrFile>(candidates.Count);
        foreach (var c in candidates)
        {
            if (!distinct.Any(d => d.FileId == c.FileId && string.Equals(d.Instance.BaseUrl, c.Instance.BaseUrl, StringComparison.OrdinalIgnoreCase)))
            {
                distinct.Add(c);
            }
        }

        if (distinct.Count <= 1)
        {
            return distinct.FirstOrDefault();
        }

        var name = FileName(jellyfinPath);
        var matches = distinct.Where(c => name.Length > 0 && string.Equals(FileName(c.Path), name, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>
    /// The grab that produced the current file: the grab with the same
    /// download id as the import of that file name, else the latest grab
    /// whose release name is the file's scene name, else the latest grab.
    /// </summary>
    /// <param name="history">History records for the movie/episode, any order.</param>
    /// <param name="file">The file being replaced.</param>
    /// <returns>The history record id to mark failed, or null if there was no grab.</returns>
    internal static int? PickGrab(IReadOnlyList<ArrHistory> history, ArrFile file)
    {
        var grabs = history.Where(h => h.EventType == Grabbed).OrderByDescending(h => h.Date).ToList();
        if (grabs.Count == 0)
        {
            return null;
        }

        var name = FileName(file.Path);
        var import = history
            .Where(h => h.EventType == Imported && !string.IsNullOrEmpty(h.DownloadId) && name.Length > 0 && string.Equals(FileName(h.ImportedPath), name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(h => h.Date)
            .FirstOrDefault();
        var byDownload = import == null ? null : grabs.FirstOrDefault(g => g.DownloadId == import.DownloadId);
        var byScene = string.IsNullOrEmpty(file.SceneName)
            ? null
            : grabs.FirstOrDefault(g => string.Equals(g.SourceTitle, file.SceneName, StringComparison.OrdinalIgnoreCase));
        return (byDownload ?? byScene ?? grabs[0]).Id;
    }

    private static string FileName(string? path) =>
        string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/').Split('/').Last();

    private static int? IntOrNull(JsonElement e, string name) => ServiceHttp.IntOrNull(e, name);

    private static string? StringOrNull(JsonElement e, string name) => ServiceHttp.StringOrNull(e, name);

    private static Target? ReadTarget(BaseItem item)
    {
        static int? Id(IHasProviderIds? i, MediaBrowser.Model.Entities.MetadataProvider p) =>
            int.TryParse(i?.GetProviderId(p), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

        switch (item)
        {
            case Movie movie when Id(movie, MediaBrowser.Model.Entities.MetadataProvider.Tmdb) is int tmdb:
                return new Target { IsMovie = true, TmdbId = tmdb };
            case Episode episode when Id(episode.Series, MediaBrowser.Model.Entities.MetadataProvider.Tvdb) is int tvdb
                && episode.ParentIndexNumber is int season
                && episode.IndexNumber is int number:
                return new Target
                {
                    IsMovie = false,
                    TvdbId = tvdb,
                    SeriesTmdbId = Id(episode.Series, MediaBrowser.Model.Entities.MetadataProvider.Tmdb),
                    Season = season,
                    Episode = number,
                };
            default:
                return null;
        }
    }

    private async Task<ArrFile?> FindFileAsync(ArrInstance instance, Target target)
    {
        if (target.IsMovie)
        {
            var movies = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/movie?tmdbId={target.TmdbId}", null).ConfigureAwait(false);
            if (!movies.IsSuccess)
            {
                return null;
            }

            using var doc = ServiceHttp.ParseOrNull(movies.Body);
            foreach (var m in ServiceHttp.Items(doc?.RootElement ?? default))
            {
                if (IntOrNull(m, "id") is int movieId && m.TryGetProperty("movieFile", out var f) && IntOrNull(f, "id") is int fileId)
                {
                    return new ArrFile
                    {
                        Instance = instance,
                        ArrItemId = movieId,
                        FileId = fileId,
                        Path = StringOrNull(f, "path") ?? StringOrNull(f, "relativePath"),
                        SceneName = StringOrNull(f, "sceneName"),
                    };
                }
            }

            return null;
        }

        var series = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/series?tvdbId={target.TvdbId}", null).ConfigureAwait(false);
        if (!series.IsSuccess)
        {
            return null;
        }

        int seriesId;
        using (var doc = ServiceHttp.ParseOrNull(series.Body))
        {
            if (IntOrNull(ServiceHttp.Items(doc?.RootElement ?? default).FirstOrDefault(), "id") is not int id)
            {
                return null;
            }

            seriesId = id;
        }

        var episodes = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/episode?seriesId={seriesId}", null).ConfigureAwait(false);
        if (!episodes.IsSuccess)
        {
            return null;
        }

        int fileIdFound;
        var episodeIds = new List<int>();
        using (var doc = ServiceHttp.ParseOrNull(episodes.Body))
        {
            var all = ServiceHttp.Items(doc?.RootElement ?? default).ToList();
            var match = all.FirstOrDefault(e => IntOrNull(e, "seasonNumber") == target.Season && IntOrNull(e, "episodeNumber") == target.Episode);
            if (match.ValueKind != JsonValueKind.Object || IntOrNull(match, "episodeFileId") is not int fid || fid <= 0)
            {
                return null;
            }

            fileIdFound = fid;
            // A multi-episode file covers several episodes; search them all.
            episodeIds.AddRange(all.Where(e => IntOrNull(e, "episodeFileId") == fid).Select(e => IntOrNull(e, "id")).OfType<int>());
        }

        var file = await ServiceHttp.SendAsync(instance.Client, HttpMethod.Get, $"{instance.BaseUrl}/episodefile/{fileIdFound}", null).ConfigureAwait(false);
        string? path = null;
        string? sceneName = null;
        if (file.IsSuccess)
        {
            using var doc = ServiceHttp.ParseOrNull(file.Body);
            var root = doc?.RootElement ?? default;
            path = StringOrNull(root, "path") ?? StringOrNull(root, "relativePath");
            sceneName = StringOrNull(root, "sceneName");
        }

        return new ArrFile
        {
            Instance = instance,
            ArrItemId = seriesId,
            FileId = fileIdFound,
            EpisodeIds = episodeIds.ToArray(),
            Path = path,
            SceneName = sceneName,
        };
    }

    private async Task<List<ArrHistory>> GetHistoryAsync(ArrFile file)
    {
        var url = file.EpisodeIds.Length == 0
            ? $"{file.Instance.BaseUrl}/history/movie?movieId={file.ArrItemId}"
            : $"{file.Instance.BaseUrl}/history/series?seriesId={file.ArrItemId}";
        var resp = await ServiceHttp.SendAsync(file.Instance.Client, HttpMethod.Get, url, null).ConfigureAwait(false);
        var list = new List<ArrHistory>();
        if (!resp.IsSuccess)
        {
            return list;
        }

        using var doc = ServiceHttp.ParseOrNull(resp.Body);
        foreach (var h in ServiceHttp.Items(doc?.RootElement ?? default))
        {
            if (IntOrNull(h, "id") is not int historyId
                || (file.EpisodeIds.Length > 0 && (IntOrNull(h, "episodeId") is not int ep || !file.EpisodeIds.Contains(ep))))
            {
                continue;
            }

            var data = h.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;
            list.Add(new ArrHistory
            {
                Id = historyId,
                EventType = StringOrNull(h, "eventType") ?? string.Empty,
                Date = h.TryGetProperty("date", out var dt) && dt.ValueKind == JsonValueKind.String && dt.TryGetDateTime(out var parsed) ? parsed : DateTime.MinValue,
                SourceTitle = StringOrNull(h, "sourceTitle"),
                DownloadId = StringOrNull(h, "downloadId"),
                ImportedPath = data.ValueKind == JsonValueKind.Object ? StringOrNull(data, "importedPath") : null,
            });
        }

        return list;
    }

    private async Task<bool> OpenIssueAsync(Caller caller, Target target, (int IssueType, string Label) reason, BaseItem item)
    {
        var tmdb = target.IsMovie ? target.TmdbId : target.SeriesTmdbId;
        if (tmdb == null)
        {
            return false;
        }

        var lookup = await ServiceHttp.SendAsync(caller.SeerrClient, HttpMethod.Get, $"{caller.SeerrBaseUrl}/api/v1/{(target.IsMovie ? "movie" : "tv")}/{tmdb}", null).ConfigureAwait(false);
        if (!lookup.IsSuccess)
        {
            return false;
        }

        int? mediaId;
        using (var doc = ServiceHttp.ParseOrNull(lookup.Body))
        {
            var root = doc?.RootElement ?? default;
            mediaId = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("mediaInfo", out var mi) ? IntOrNull(mi, "id") : null;
        }

        if (mediaId == null)
        {
            return false;
        }

        var issue = await ServiceHttp.SendAsync(caller.SeerrClient, HttpMethod.Post, $"{caller.SeerrBaseUrl}/api/v1/issue", new
        {
            issueType = reason.IssueType,
            message = $"Fix this version ({caller.UserName}): {reason.Label}. The release behind \"{FileName(item.Path)}\" was blocklisted, the file deleted, and a search started.",
            mediaId,
            problemSeason = target.IsMovie ? 0 : target.Season,
            problemEpisode = target.IsMovie ? 0 : target.Episode,
        }).ConfigureAwait(false);
        return issue.IsSuccess;
    }

    /// <summary>
    /// Drops the item's Jellyfin entry once its file is gone, so no dead
    /// entry shows until the next scan (as replacing a stream does). Nothing on disk is
    /// touched; watch state is keyed by provider ids, so it carries over to
    /// the replacement. Best effort.
    /// </summary>
    private void DropIfGone(BaseItem item)
    {
        try
        {
            if (!string.IsNullOrEmpty(item.Path) && !System.IO.File.Exists(item.Path))
            {
                _libraryManager.DeleteItem(item, new DeleteOptions { DeleteFileLocation = false });
            }
        }
        catch (Exception)
        {
            // Left for the next library scan.
        }
    }

    private bool InJellyfin(bool isMovie, int? tmdbId, int? tvdbId, List<(int Season, int Episode)> episodes)
    {
        if (isMovie)
        {
            return tmdbId != null && _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = new[] { BaseItemKind.Movie },
                HasAnyProviderId = new Dictionary<string, string> { ["Tmdb"] = tmdbId.Value.ToString(CultureInfo.InvariantCulture) },
                Recursive = true,
            }).Any(i => !string.IsNullOrEmpty(i.Path) && System.IO.File.Exists(i.Path));
        }

        if (tvdbId == null || episodes.Count == 0)
        {
            return false;
        }

        var series = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Series },
            HasAnyProviderId = new Dictionary<string, string> { ["Tvdb"] = tvdbId.Value.ToString(CultureInfo.InvariantCulture) },
            Recursive = true,
        }).OfType<Series>();
        return series.Any(s =>
        {
            var have = s.GetRecursiveChildren(c => c is Episode && !string.IsNullOrEmpty(c.Path) && System.IO.File.Exists(c.Path))
                .OfType<Episode>()
                .Select(e => (e.ParentIndexNumber ?? -1, e.IndexNumber ?? -1))
                .ToHashSet();
            return episodes.All(have.Contains);
        });
    }

    private async Task<List<ArrInstance>?> GetArrInstancesAsync(Caller caller, bool isMovie)
    {
        var kind = isMovie ? "radarr" : "sonarr";
        var settings = await ServiceHttp.SendAsync(caller.SeerrClient, HttpMethod.Get, $"{caller.SeerrBaseUrl}/api/v1/settings/{kind}", null).ConfigureAwait(false);
        if (!settings.IsSuccess)
        {
            return null;
        }

        using var doc = ServiceHttp.ParseOrNull(settings.Body);
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<ArrInstance>();
        foreach (var m in doc.RootElement.EnumerateArray())
        {
            var key = StringOrNull(m, "apiKey");
            var host = StringOrNull(m, "hostname");
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(host) || IntOrNull(m, "id") is not int id || IntOrNull(m, "port") is not int port)
            {
                continue;
            }

            var ssl = ServiceHttp.IsTrue(m, "useSsl");
            var basePath = (StringOrNull(m, "baseUrl") ?? string.Empty).TrimEnd('/');
            var baseUrl = $"{(ssl ? "https" : "http")}://{host}:{port}{basePath}/api/v3";
            // Seerr often has multiple profiles (e.g. Downloads vs 4K/Stream) pointing at the same server.
            if (list.Any(existing => string.Equals(existing.BaseUrl, baseUrl, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            list.Add(new ArrInstance
            {
                Id = id,
                Name = StringOrNull(m, "name") ?? (isMovie ? "Radarr" : "Sonarr"),
                BaseUrl = baseUrl,
                // Deleting on a cloud/debrid mount can be slow.
                Client = _http.Client(key, TimeSpan.FromMinutes(3)),
            });
        }

        return list;
    }

    private async Task<Caller> ResolveCallerAsync()
    {
        var authInfo = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        var isAdmin = authInfo.User?.HasPermission(PermissionKind.IsAdministrator) ?? false;
        var config = Plugin.Instance!.Configuration;
        var contentOverride = config.UserContentDefaultsOverrides.FirstOrDefault(k => k.UserId == authInfo.UserId);
        if (!isAdmin && !IsAllowed(config, contentOverride))
        {
            return new Caller { Error = StatusCode(403, "\"Fix this version\" isn't enabled for this profile.") };
        }

        if (string.IsNullOrWhiteSpace(config.SeerrBaseUrl) || string.IsNullOrWhiteSpace(config.SeerrApiKey))
        {
            return new Caller { Error = BadRequest("Seerr isn't configured on the server.") };
        }

        var client = _http.Client(config.SeerrApiKey, TimeSpan.FromSeconds(60));
        return new Caller
        {
            User = authInfo.User,
            UserName = authInfo.User?.Username ?? "unknown user",
            SeerrBaseUrl = config.SeerrBaseUrl.TrimEnd('/'),
            SeerrClient = client,
        };
    }

    /// <summary>One Radarr/Sonarr instance, as configured in Seerr.</summary>
    internal sealed class ArrInstance
    {
        public int Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public string BaseUrl { get; init; } = string.Empty;

        public HttpClient Client { get; init; } = null!;
    }

    /// <summary>The file an arr has for the movie/episode.</summary>
    internal sealed class ArrFile
    {
        public ArrInstance Instance { get; init; } = null!;

        /// <summary>Gets the Radarr movie id, or the Sonarr series id.</summary>
        public int ArrItemId { get; init; }

        public int FileId { get; init; }

        /// <summary>Gets the Sonarr episode ids the file covers (empty for a movie).</summary>
        public int[] EpisodeIds { get; init; } = Array.Empty<int>();

        public string? Path { get; init; }

        public string? SceneName { get; init; }
    }

    /// <summary>One history record.</summary>
    internal sealed class ArrHistory
    {
        public int Id { get; init; }

        public string EventType { get; init; } = string.Empty;

        public DateTime Date { get; init; }

        public string? SourceTitle { get; init; }

        public string? DownloadId { get; init; }

        public string? ImportedPath { get; init; }
    }

    internal static async Task<bool> SetEpisodesMonitoredAsync(
        ArrInstance instance,
        int[] episodeIds,
        ILogger? logger = null)
    {
        var url = $"{instance.BaseUrl}/episode/monitor";
        var resp = await ServiceHttp.SendAsync(
            instance.Client,
            HttpMethod.Put,
            url,
            new { episodeIds, monitored = true }).ConfigureAwait(false);
        if (!resp.IsSuccess)
        {
            logger?.LogWarning("ScrunchSync: PUT {Url} failed with HTTP {Status}", url, (int)resp.Status);
        }

        return resp.IsSuccess;
    }

    internal static async Task VerifyEpisodesMonitoredAsync(
        ArrInstance instance,
        int[] episodeIds,
        Func<TimeSpan, Task>? delayAsync = null,
        ILogger? logger = null)
    {
        if (episodeIds.Length == 0)
        {
            return;
        }

        await (delayAsync ?? Task.Delay)(TimeSpan.FromMilliseconds(1500)).ConfigureAwait(false);
        var episode = await ServiceHttp.SendAsync(
            instance.Client,
            HttpMethod.Get,
            $"{instance.BaseUrl}/episode/{episodeIds[0]}",
            null).ConfigureAwait(false);

        if (episode.IsSuccess)
        {
            using var doc = ServiceHttp.ParseOrNull(episode.Body);
            if (doc?.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("monitored", out var monitored) &&
                monitored.ValueKind == JsonValueKind.True)
            {
                return;
            }
        }

        await SetEpisodesMonitoredAsync(instance, episodeIds, logger).ConfigureAwait(false);
    }

    private sealed class Target
    {
        public bool IsMovie { get; init; }

        public int? TmdbId { get; init; }

        public int? TvdbId { get; init; }

        public int? SeriesTmdbId { get; init; }

        public int Season { get; init; }

        public int Episode { get; init; }
    }

    private sealed class Caller
    {
        public Jellyfin.Database.Implementations.Entities.User? User { get; init; }

        public string UserName { get; init; } = string.Empty;

        public string SeerrBaseUrl { get; init; } = string.Empty;

        public HttpClient SeerrClient { get; init; } = null!;

        public ActionResult? Error { get; init; }
    }
}

/// <summary>
/// Body of the fix-version call.
/// </summary>
public class FixVersionRequest
{
    /// <summary>Gets or sets the Jellyfin item id (a movie or an episode).</summary>
    public Guid ItemId { get; set; }

    /// <summary>Gets or sets "wontPlay", "badQuality", "wrongLanguage" or "badAudioOrSubs".</summary>
    public string? Reason { get; set; }
}

/// <summary>
/// What identifies a fix for the status call.
/// </summary>
public class FixVersionTicket
{
    /// <summary>Gets or sets a value indicating whether it's a movie (Radarr) rather than an episode (Sonarr).</summary>
    public bool IsMovie { get; set; }

    /// <summary>Gets or sets the Seerr id of the Radarr/Sonarr instance.</summary>
    public int InstanceId { get; set; }

    /// <summary>Gets or sets the Radarr movie id or Sonarr series id.</summary>
    public int ArrItemId { get; set; }

    /// <summary>Gets or sets the Sonarr episode ids (empty for a movie).</summary>
    public int[] EpisodeIds { get; set; } = Array.Empty<int>();
}

/// <summary>
/// Outcome of a fix; each step is reported so a half-finished one is visible.
/// </summary>
public class FixVersionResult
{
    /// <summary>Gets or sets a value indicating whether the release was blocklisted (false when no grab was found, e.g. a manual import).</summary>
    public bool Blocklisted { get; set; }

    /// <summary>Gets or sets a value indicating whether the file was deleted.</summary>
    public bool Deleted { get; set; }

    /// <summary>Gets or sets a value indicating whether the search was started.</summary>
    public bool Searching { get; set; }

    /// <summary>Gets or sets a value indicating whether a Seerr issue was opened.</summary>
    public bool IssueOpened { get; set; }

    /// <summary>Gets or sets the ticket for the status call.</summary>
    public FixVersionTicket? Ticket { get; set; }

    /// <summary>Gets or sets a human-readable error when something failed part-way.</summary>
    public string? Error { get; set; }
}

/// <summary>
/// Where a fix has got to.
/// </summary>
public class FixVersionStatus
{
    /// <summary>Gets or sets "searching", "downloading", "imported" or "ready".</summary>
    public string State { get; set; } = "searching";
}
