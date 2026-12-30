using System;
using System.Collections.Generic;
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
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Server-side Seerr removal actions for the app. Seerr's
/// delete endpoints need its Manage Requests permission, which restricted
/// profiles don't have, so the plugin performs them with the stored admin
/// API key after checking, from the caller's own authenticated Jellyfin
/// session, that they're allowed to. Verified against Seerr's source:
/// <c>DELETE /media/{id}/file</c> is the call that reaches
/// Radarr/Sonarr (it resolves the instance from the media's own stored
/// service id and deletes the title with <c>deleteFiles=true</c>), while
/// <c>DELETE /media/{id}</c> only clears Seerr's own row - hence file first,
/// then media. That Seerr route first runs a Radarr/Sonarr *lookup* (an
/// online metadata call) under Seerr's fixed 10s arr timeout, which can
/// take over a minute (Seerr answers HTTP 500, "timeout of 10000ms
/// exceeded") - so the file
/// step now goes straight to the arr by the id Seerr already stored
/// (<c>externalServiceId</c>), no lookup, with a longer timeout. Seerr's route
/// is only the fallback when that id or the arr's settings can't be resolved.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/seerr")]
[Produces("application/json")]
[Authorize]
public class StreamReplaceController : ControllerBase
{
    // Seerr MediaStatus: 4 = partially available, 5 = available.
    private const int PartiallyAvailable = 4;
    private const string UnexpectedAnswer = "Seerr's answer wasn't what Scrunchee Sync expected.";

    private readonly IAuthorizationContext _authContext;
    private readonly ILibraryManager _libraryManager;
    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamReplaceController"/> class.
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    public StreamReplaceController(IAuthorizationContext authContext, ILibraryManager libraryManager)
        : this(authContext, libraryManager, ServiceHttp.Shared)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StreamReplaceController"/> class with its own
    /// way of reaching Seerr and Radarr/Sonarr (tests).
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="http">Sends the calls to Seerr and Radarr/Sonarr.</param>
    internal StreamReplaceController(IAuthorizationContext authContext, ILibraryManager libraryManager, ServiceHttp http)
    {
        _authContext = authContext;
        _libraryManager = libraryManager;
        _http = http;
    }

    /// <summary>
    /// Resolves whether a user may replace stream titles: their own
    /// override ("allow"/"deny") if set, else the server default.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userOverride">The caller's content-defaults override, if any.</param>
    /// <returns>True if allowed.</returns>
    public static bool IsAllowed(PluginConfiguration config, UserContentDefaults? userOverride) =>
        ChoicePolicy.AllowDeny(userOverride?.StreamReplaceOverride, config.AllowStreamReplace);

    /// <summary>
    /// Who may cancel a Seerr request, and who may delete its downloaded files with it.
    /// The requester may cancel their own request; an administrator or a request manager
    /// may cancel anyone's. Deleting files that are already downloaded (the app's
    /// "Cancel and delete downloaded media") needs an administrator or a request manager, even on
    /// one's own request. "Get a different version" (<see cref="ReplaceStream"/>) has its
    /// own permission and doesn't come through here.
    /// </summary>
    /// <param name="isOwner">Whether the caller made the request.</param>
    /// <param name="canManageOthers">Whether the caller is an administrator or a request manager.</param>
    /// <param name="alreadyDownloaded">Whether the title is already (partly) available.</param>
    /// <param name="deleteMedia">Whether the caller asked to delete the downloaded files too.</param>
    /// <returns>The answer.</returns>
    internal static CancelDecision DecideCancel(bool isOwner, bool canManageOthers, bool alreadyDownloaded, bool deleteMedia)
    {
        if (!isOwner && !canManageOthers)
        {
            return CancelDecision.NotYours;
        }

        if (deleteMedia && alreadyDownloaded && !canManageOthers)
        {
            return CancelDecision.DeleteNeedsManager;
        }

        return CancelDecision.Allowed;
    }

    /// <summary>
    /// Whether cancelling also deletes the title's files in Radarr/Sonarr: only when an
    /// administrator or a request manager asked to delete the media. A plain cancel removes a
    /// title that hasn't downloaded without its files, so files imported before Seerr shows the
    /// title as downloaded (its availability check runs every few minutes) are never deleted.
    /// </summary>
    /// <param name="canManageOthers">Whether the caller is an administrator or a request manager.</param>
    /// <param name="deleteMedia">Whether the caller asked to delete the media.</param>
    /// <returns>True when the files are deleted too.</returns>
    internal static bool CancelDeletesFiles(bool canManageOthers, bool deleteMedia) => canManageOthers && deleteMedia;

    /// <summary>
    /// Replaces a stream-only title with a local copy: deletes its file via
    /// Seerr (removing it from the stream-side Radarr/Sonarr), clears
    /// Seerr's media row, then files a fresh download request as the caller's
    /// mapped Seerr user. Requires the server/per-user stream-replace
    /// setting.
    /// </summary>
    /// <param name="body">The title to replace.</param>
    /// <returns>What succeeded - removal and request are reported separately.</returns>
    [HttpPost("replace-stream")]
    public async Task<ActionResult<StreamReplaceResult>> ReplaceStream([FromBody] StreamReplaceRequest body)
    {
        if (body.MediaType != "movie" && body.MediaType != "tv")
        {
            return BadRequest("mediaType must be 'movie' or 'tv'.");
        }

        var ctx = await ResolveCallerAsync().ConfigureAwait(false);
        if (ctx.Error != null)
        {
            return ctx.Error;
        }

        var config = Plugin.Instance!.Configuration;
        var contentOverride = config.UserContentDefaultsOverrides.FirstOrDefault(k => k.UserId == ctx.UserId);
        if (!IsAllowed(config, contentOverride))
        {
            return StatusCode(403, "Replacing stream titles with local copies isn't enabled for this profile.");
        }

        // Only a title the app offers replacement for: one carrying a tag
        // from a tag rule with "offers replacement". Without this, any title
        // Seerr tracks - a local download too - could have its files deleted.
        if (!IsReplaceableTitle(config, ctx.UserId, body))
        {
            return StatusCode(403, "This title isn't tagged as a copy that can be replaced.");
        }

        var result = new StreamReplaceResult();
        var client = ctx.Client!;

        // Look the title up to get Seerr's own media row id (absent = Seerr
        // never tracked it, so there is nothing to remove, just request).
        var detail = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"{ctx.BaseUrl}/api/v1/{body.MediaType}/{body.TmdbId}", null).ConfigureAwait(false);
        int? mediaId = null;
        ArrTarget? arrTarget = null;
        if (detail.Status == HttpStatusCode.OK)
        {
            using var doc = ServiceHttp.ParseOrNull(detail.Body);
            if (doc == null)
            {
                return StatusCode(502, UnexpectedAnswer);
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("mediaInfo", out var mi)
                && ServiceHttp.IntOrNull(mi, "id") is int id)
            {
                mediaId = id;
                arrTarget = ReadArrTarget(mi, body.MediaType);
            }
        }
        else if (detail.Status != HttpStatusCode.NotFound)
        {
            return StatusCode(502, $"Seerr lookup failed (HTTP {(int)detail.Status}).");
        }

        if (mediaId.HasValue)
        {
            // File first (reaches the arr), then Seerr's own row.
            var fileError = await RemoveFromArrAsync(ctx, mediaId.Value, arrTarget!, deleteFiles: true).ConfigureAwait(false);
            if (fileError != null)
            {
                result.Error = $"Couldn't remove the stream copy ({fileError}).";
                return result;
            }

            var media = await ServiceHttp.SendAsync(client, HttpMethod.Delete, $"{ctx.BaseUrl}/api/v1/media/{mediaId}", null).ConfigureAwait(false);
            if (!media.IsSuccess)
            {
                result.Error = $"Stream file removed, but clearing it from Seerr failed (HTTP {(int)media.Status}).";
                return result;
            }
        }

        result.Removed = true;
        DropGoneItemsFromJellyfin(body);

        object payload = body.MediaType == "tv"
            ? new { mediaType = "tv", mediaId = body.TmdbId, seasons = "all", userId = ctx.SeerrUserId }
            : new { mediaType = "movie", mediaId = body.TmdbId, userId = ctx.SeerrUserId };
        var request = await ServiceHttp.SendAsync(client, HttpMethod.Post, $"{ctx.BaseUrl}/api/v1/request", payload).ConfigureAwait(false);
        if (request.IsSuccess)
        {
            result.Requested = true;
        }
        else
        {
            result.Error = request.Status == HttpStatusCode.Conflict
                ? "A request for this title already exists."
                : $"Stream copy removed, but the download request failed (Seerr HTTP {(int)request.Status}).";
        }

        return result;
    }

    /// <summary>
    /// Whether the title is one the app offers replacement for: a Jellyfin
    /// movie or series with this TMDB id that carries a tag from one of the
    /// caller's tag rules with <see cref="TagRule.OffersReplacement"/>.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="body">The title.</param>
    /// <returns>True when replacement is offered for it.</returns>
    private bool IsReplaceableTitle(PluginConfiguration config, Guid userId, StreamReplaceRequest body)
    {
        var replaceableTags = TagRulesResolver.RulesFor(config, userId)
            .Where(r => r.OffersReplacement)
            .SelectMany(r => r.Tags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (replaceableTags.Count == 0)
        {
            return false;
        }

        return FindTitleItems(body).Any(item => item.Tags.Any(replaceableTags.Contains));
    }

    private IReadOnlyList<BaseItem> FindTitleItems(StreamReplaceRequest body) =>
        _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { body.MediaType == "tv" ? BaseItemKind.Series : BaseItemKind.Movie },
            HasAnyProviderId = new Dictionary<string, string> { ["Tmdb"] = body.TmdbId.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            Recursive = true,
        });

    /// <summary>
    /// Removes the replaced stream copy's Jellyfin entry straight away
    /// (otherwise Jellyfin keeps showing it until the next library
    /// refresh). Only items for this TMDB id whose file/folder is
    /// already gone from disk are dropped, so a copy still on disk anywhere is
    /// never touched; Jellyfin deletes nothing on disk itself. Best effort - a
    /// failure here just leaves it for the next scan.
    /// </summary>
    /// <param name="body">The replaced title.</param>
    private void DropGoneItemsFromJellyfin(StreamReplaceRequest body)
    {
        try
        {
            foreach (var item in FindTitleItems(body).Where(IsGoneFromDisk))
            {
                _libraryManager.DeleteItem(item, new DeleteOptions { DeleteFileLocation = false });
            }
        }
        catch (Exception)
        {
            // Left for the next library scan.
        }
    }

    private static bool IsGoneFromDisk(BaseItem item)
    {
        if (string.IsNullOrEmpty(item.Path))
        {
            return false;
        }

        if (!System.IO.File.Exists(item.Path) && !System.IO.Directory.Exists(item.Path))
        {
            return true;
        }

        // Sonarr can leave an empty series folder behind - gone if none of
        // its episode files are left.
        if (item is Folder folder)
        {
            var episodes = folder.GetRecursiveChildren(c => c is Video && !string.IsNullOrEmpty(c.Path));
            return episodes.Count > 0 && episodes.All(e => !System.IO.File.Exists(e.Path));
        }

        return false;
    }

    /// <summary>
    /// Cancels one of the caller's own Seerr requests. A
    /// request not yet downloaded is also removed from its Radarr/Sonarr
    /// (without its files, <see cref="CancelDeletesFiles"/>);
    /// a title that's already (partially) available is left alone unless
    /// <paramref name="deleteMedia"/> is set, which only an administrator or
    /// a request manager may do (<see cref="DecideCancel"/>; anyone else gets
    /// a 403 and nothing is changed). Always file first, then Seerr.
    /// </summary>
    /// <param name="requestId">Seerr request id.</param>
    /// <param name="deleteMedia">Also delete already-downloaded media.</param>
    /// <returns>What succeeded.</returns>
    [HttpDelete("request/{requestId:int}")]
    public async Task<ActionResult<StreamReplaceResult>> CancelRequest(int requestId, [FromQuery] bool deleteMedia = false)
    {
        var ctx = await ResolveCallerAsync().ConfigureAwait(false);
        if (ctx.Error != null)
        {
            return ctx.Error;
        }

        var client = ctx.Client!;
        var get = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"{ctx.BaseUrl}/api/v1/request/{requestId}", null).ConfigureAwait(false);
        if (get.Status == HttpStatusCode.NotFound)
        {
            return NotFound("Request not found.");
        }

        if (!get.IsSuccess)
        {
            return StatusCode(502, $"Seerr lookup failed (HTTP {(int)get.Status}).");
        }

        int ownerId;
        int? mediaId = null;
        int mediaStatus = 0;
        ArrTarget? arrTarget = null;
        using (var doc = ServiceHttp.ParseOrNull(get.Body))
        {
            var root = doc?.RootElement ?? default;
            if (RequesterId(root) is not int owner)
            {
                return StatusCode(502, UnexpectedAnswer);
            }

            ownerId = owner;
            if (root.TryGetProperty("media", out var m) && m.ValueKind == JsonValueKind.Object)
            {
                mediaId = ServiceHttp.IntOrNull(m, "id");
                arrTarget = ReadArrTarget(m, ServiceHttp.StringOrNull(root, "type"));
                mediaStatus = ServiceHttp.IntOrNull(m, "status") ?? 0;
            }
        }

        // Ownership comes from the request Seerr holds and the caller's own
        // session - never trust a client-supplied user id. Nothing has been
        // changed yet when either refusal is sent.
        var alreadyDownloaded = mediaStatus >= PartiallyAvailable;
        switch (DecideCancel(ownerId == ctx.SeerrUserId, ctx.CanManageOthers, alreadyDownloaded, deleteMedia))
        {
            case CancelDecision.NotYours:
                return StatusCode(403, "You can only cancel your own requests.");
            case CancelDecision.DeleteNeedsManager:
                return StatusCode(403, "Only an administrator or a request manager can delete downloaded media.");
        }

        var result = new StreamReplaceResult();
        if (mediaId.HasValue && (!alreadyDownloaded || deleteMedia))
        {
            var deleteFiles = CancelDeletesFiles(ctx.CanManageOthers, deleteMedia);
            var fileError = await RemoveFromArrAsync(ctx, mediaId.Value, arrTarget!, deleteFiles).ConfigureAwait(false);
            if (fileError != null)
            {
                result.Error = $"Couldn't remove the title from its Radarr/Sonarr ({fileError}). Request left in place.";
                return result;
            }
        }

        var del = await ServiceHttp.SendAsync(client, HttpMethod.Delete, $"{ctx.BaseUrl}/api/v1/request/{requestId}", null).ConfigureAwait(false);
        if (!del.IsSuccess)
        {
            result.Error = $"Cancelling the request failed (Seerr HTTP {(int)del.Status}).";
            return result;
        }

        result.Removed = true;
        if (mediaId.HasValue && (!alreadyDownloaded || deleteMedia))
        {
            var media = await ServiceHttp.SendAsync(client, HttpMethod.Delete, $"{ctx.BaseUrl}/api/v1/media/{mediaId}", null).ConfigureAwait(false);
            if (!media.IsSuccess)
            {
                result.Error = $"Request cancelled, but clearing the title from Seerr failed (HTTP {(int)media.Status}).";
            }
        }

        return result;
    }

    /// <summary>
    /// Refreshes a stuck request: removes the title from its Radarr/Sonarr (without its files, so
    /// anything imported before Seerr shows it as downloaded stays and is found again), deletes the Seerr
    /// request, then files the same request again as the original requester (same seasons, quality
    /// profile, folder and tags). The owner may do it for their own request; an administrator (or
    /// someone ticked as a request manager in the plugin) for anyone's. A title that is already (partly) in the library is left alone.
    /// </summary>
    /// <param name="requestId">Seerr request id.</param>
    /// <returns>What succeeded.</returns>
    [HttpPost("request/{requestId:int}/refresh")]
    public async Task<ActionResult<StreamReplaceResult>> RefreshRequest(int requestId)
    {
        var ctx = await ResolveCallerAsync().ConfigureAwait(false);
        if (ctx.Error != null)
        {
            return ctx.Error;
        }

        var client = ctx.Client!;
        var get = await ServiceHttp.SendAsync(client, HttpMethod.Get, $"{ctx.BaseUrl}/api/v1/request/{requestId}", null).ConfigureAwait(false);
        if (get.Status == HttpStatusCode.NotFound)
        {
            return NotFound("Request not found.");
        }

        if (!get.IsSuccess)
        {
            return StatusCode(502, $"Seerr lookup failed (HTTP {(int)get.Status}).");
        }

        int ownerId;
        int? mediaId = null;
        int mediaStatus = 0;
        ArrTarget? arrTarget = null;
        var body = new Dictionary<string, object?>();
        using (var doc = ServiceHttp.ParseOrNull(get.Body))
        {
            var root = doc?.RootElement ?? default;
            if (RequesterId(root) is not int owner)
            {
                return StatusCode(502, UnexpectedAnswer);
            }

            ownerId = owner;
            if (!root.TryGetProperty("media", out var m) || m.ValueKind != JsonValueKind.Object)
            {
                return BadRequest("The request has no title attached.");
            }

            mediaId = ServiceHttp.IntOrNull(m, "id");
            arrTarget = ReadArrTarget(m, ServiceHttp.StringOrNull(root, "type"));
            mediaStatus = ServiceHttp.IntOrNull(m, "status") ?? 0;

            var isMovie = arrTarget.IsMovie;
            body["mediaType"] = isMovie ? "movie" : "tv";
            body["mediaId"] = ServiceHttp.IntOrNull(m, "tmdbId") ?? 0;
            body["is4k"] = ServiceHttp.IsTrue(root, "is4k");
            body["userId"] = ownerId;
            if (!isMovie)
            {
                var seasons = new List<int>();
                if (root.TryGetProperty("seasons", out var seasonsEl))
                {
                    foreach (var s in ServiceHttp.Items(seasonsEl))
                    {
                        if (ServiceHttp.IntOrNull(s, "seasonNumber") is int n)
                        {
                            seasons.Add(n);
                        }
                    }
                }

                if (seasons.Count > 0)
                {
                    body["seasons"] = seasons;
                }
            }

            foreach (var name in new[] { "serverId", "profileId", "rootFolder", "languageProfileId" })
            {
                if (ServiceHttp.IntOrNull(root, name) is int number)
                {
                    body[name] = number;
                }
                else if (ServiceHttp.StringOrNull(root, name) is string text)
                {
                    body[name] = text;
                }
            }

            if (root.TryGetProperty("tags", out var tagsEl) && tagsEl.ValueKind == JsonValueKind.Array)
            {
                body["tags"] = ServiceHttp.Items(tagsEl).Where(t => t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out _)).Select(t => t.GetInt32()).ToList();
            }
        }

        if (ownerId != ctx.SeerrUserId && !ctx.CanManageOthers)
        {
            return StatusCode(403, "You can refresh your own requests; an administrator can refresh anyone's.");
        }

        if (mediaStatus >= PartiallyAvailable)
        {
            return BadRequest("It is already in the library, so there is nothing to refresh.");
        }

        var result = new StreamReplaceResult();
        if (mediaId.HasValue)
        {
            var fileError = await RemoveFromArrAsync(ctx, mediaId.Value, arrTarget!, deleteFiles: false).ConfigureAwait(false);
            if (fileError != null)
            {
                result.Error = $"Couldn't remove the title from its Radarr/Sonarr ({fileError}). Request left in place.";
                return result;
            }
        }

        var del = await ServiceHttp.SendAsync(client, HttpMethod.Delete, $"{ctx.BaseUrl}/api/v1/request/{requestId}", null).ConfigureAwait(false);
        if (!del.IsSuccess)
        {
            result.Error = $"Removing the old request failed (Seerr HTTP {(int)del.Status}).";
            return result;
        }

        result.Removed = true;
        if (mediaId.HasValue)
        {
            // Best effort: a leftover media record would keep the old status.
            await ServiceHttp.SendAsync(client, HttpMethod.Delete, $"{ctx.BaseUrl}/api/v1/media/{mediaId}", null).ConfigureAwait(false);
        }

        var create = await ServiceHttp.SendAsync(client, HttpMethod.Post, $"{ctx.BaseUrl}/api/v1/request", body).ConfigureAwait(false);
        if (!create.IsSuccess)
        {
            result.Error = $"The old request was removed, but filing it again failed (Seerr HTTP {(int)create.Status}). Request it again from Discovery.";
            return result;
        }

        result.Requested = true;
        return result;
    }

    private static ArrTarget ReadArrTarget(JsonElement media, string? fallbackType)
    {
        var type = ServiceHttp.StringOrNull(media, "mediaType") ?? fallbackType;
        return new ArrTarget
        {
            IsMovie = type != "tv",
            ServiceId = ServiceHttp.IntOrNull(media, "serviceId"),
            ExternalServiceId = ServiceHttp.IntOrNull(media, "externalServiceId"),
        };
    }

    /// <summary>
    /// The Seerr id of whoever made a request, or null when Seerr's answer isn't a request.
    /// </summary>
    private static int? RequesterId(JsonElement request) =>
        request.ValueKind == JsonValueKind.Object && request.TryGetProperty("requestedBy", out var by)
            ? ServiceHttp.IntOrNull(by, "id")
            : null;

    /// <summary>
    /// Removes a title from its Radarr/Sonarr, with its files when
    /// <paramref name="deleteFiles"/> is set. Goes direct to
    /// the arr by Seerr's stored <c>externalServiceId</c> - no lookup - and
    /// only falls back to Seerr's own <c>/media/{id}/file</c> route when that
    /// can't be resolved. That route always deletes the files, so without
    /// <paramref name="deleteFiles"/> there is no fallback. A title Seerr never sent to an arr has nothing to
    /// remove there.
    /// </summary>
    /// <param name="ctx">The caller.</param>
    /// <param name="seerrMediaId">Seerr's media row id.</param>
    /// <param name="target">Where the title is in Radarr/Sonarr.</param>
    /// <param name="deleteFiles">Whether the files are deleted too.</param>
    /// <returns>Null on success, else a short reason.</returns>
    private async Task<string?> RemoveFromArrAsync(Caller ctx, int seerrMediaId, ArrTarget target, bool deleteFiles)
    {
        if (target.ExternalServiceId is not int arrId)
        {
            // Pending/declined requests never reached an arr.
            return null;
        }

        var arrName = target.IsMovie ? "radarr" : "sonarr";
        var settings = await ServiceHttp.SendAsync(ctx.Client!, HttpMethod.Get, $"{ctx.BaseUrl}/api/v1/settings/{arrName}", null).ConfigureAwait(false);
        string? arrBase = null;
        string? arrKey = null;
        if (settings.IsSuccess)
        {
            using var doc = ServiceHttp.ParseOrNull(settings.Body);
            JsonElement? match = null;
            foreach (var server in ServiceHttp.Items(doc?.RootElement ?? default))
            {
                var id = ServiceHttp.IntOrNull(server, "id");
                if (target.ServiceId.HasValue && id == target.ServiceId.Value)
                {
                    match = server;
                    break;
                }

                if (match == null && ServiceHttp.IsTrue(server, "isDefault") && !ServiceHttp.IsTrue(server, "is4k"))
                {
                    match = server;
                }
            }

            if (match is JsonElement m && ServiceHttp.StringOrNull(m, "hostname") is string host && ServiceHttp.IntOrNull(m, "port") is int port)
            {
                var ssl = ServiceHttp.IsTrue(m, "useSsl");
                var basePath = (ServiceHttp.StringOrNull(m, "baseUrl") ?? string.Empty).TrimEnd('/');
                arrBase = $"{(ssl ? "https" : "http")}://{host}:{port}{basePath}/api/v3";
                arrKey = ServiceHttp.StringOrNull(m, "apiKey");
            }
        }

        if (arrBase == null || string.IsNullOrEmpty(arrKey))
        {
            if (!deleteFiles)
            {
                return "its Radarr/Sonarr wasn't found in Seerr's settings";
            }

            var file = await ServiceHttp.SendAsync(ctx.Client!, HttpMethod.Delete, $"{ctx.BaseUrl}/api/v1/media/{seerrMediaId}/file", null).ConfigureAwait(false);
            return file.IsSuccess ? null : $"Seerr HTTP {(int)file.Status}";
        }

        // Deleting files on a cloud/debrid mount can be slow; well past Seerr's 10s.
        var arr = _http.Client(arrKey, TimeSpan.FromMinutes(3));
        var path = target.IsMovie ? "movie" : "series";
        var del = await ServiceHttp.SendAsync(arr, HttpMethod.Delete, $"{arrBase}/{path}/{arrId}?deleteFiles={(deleteFiles ? "true" : "false")}&addImportExclusion=false", null).ConfigureAwait(false);

        // 404: already gone from the arr - the goal state. Some versions of Sonarr/Radarr answer a
        // delete of an id they do not have with a 500 ("Expected query to return 1 rows but returned
        // 0") instead; that is the same thing.
        if (del.IsSuccess || del.Status == HttpStatusCode.NotFound || IsMissingInArr(del))
        {
            return null;
        }

        return $"{(target.IsMovie ? "Radarr" : "Sonarr")} HTTP {(int)del.Status}{ArrMessage(del.Body)}";
    }

    private static bool IsMissingInArr(ServiceAnswer response) =>
        (int)response.Status >= 500 && response.Body.Contains("returned 0", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The arr's own explanation from an error body (its "message" field), shortened, with a leading ": ".
    /// </summary>
    private static string ArrMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("message", out var m)
                && m.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(m.GetString()))
            {
                var text = m.GetString()!.Trim();
                return ": " + (text.Length > 120 ? text[..120] + "..." : text);
            }
        }
        catch (JsonException)
        {
            // Not JSON: nothing to add.
        }

        return string.Empty;
    }

    private async Task<Caller> ResolveCallerAsync()
    {
        var authInfo = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        var config = Plugin.Instance!.Configuration;
        if (string.IsNullOrWhiteSpace(config.SeerrBaseUrl) || string.IsNullOrWhiteSpace(config.SeerrApiKey))
        {
            return new Caller { Error = BadRequest("Seerr isn't configured on the server.") };
        }

        var link = config.UserSeerrLinks.FirstOrDefault(k => k.UserId == authInfo.UserId);
        if (link == null || link.SeerrUserId <= 0)
        {
            return new Caller { Error = BadRequest("This profile isn't paired to a Seerr account.") };
        }

        var client = _http.Client(config.SeerrApiKey, TimeSpan.FromSeconds(60));
        return new Caller
        {
            IsAdmin = authInfo.User?.HasPermission(PermissionKind.IsAdministrator) ?? false,
            CanManageOthers = (authInfo.User?.HasPermission(PermissionKind.IsAdministrator) ?? false) || config.RequestManagerUserIds.Contains(authInfo.UserId),
            UserId = authInfo.UserId,
            SeerrUserId = link.SeerrUserId,
            BaseUrl = config.SeerrBaseUrl.TrimEnd('/'),
            Client = client,
        };
    }

    private sealed class Caller
    {
        public bool IsAdmin { get; set; }

        /// <summary>Gets or sets a value indicating whether the caller may cancel and refresh other people's requests (an administrator, or someone ticked in the plugin).</summary>
        public bool CanManageOthers { get; set; }

        public Guid UserId { get; set; }

        public int SeerrUserId { get; set; }

        public string BaseUrl { get; set; } = string.Empty;

        public HttpClient? Client { get; set; }

        public ActionResult? Error { get; set; }
    }

    private sealed class ArrTarget
    {
        public bool IsMovie { get; set; }

        public int? ServiceId { get; set; }

        public int? ExternalServiceId { get; set; }
    }
}

/// <summary>
/// The answer of <see cref="StreamReplaceController.DecideCancel"/>.
/// </summary>
internal enum CancelDecision
{
    /// <summary>The cancel (and any deletion asked for) may go ahead.</summary>
    Allowed,

    /// <summary>Someone else's request, and the caller can't manage other people's.</summary>
    NotYours,

    /// <summary>Deleting downloaded media needs an administrator or a request manager.</summary>
    DeleteNeedsManager,
}

/// <summary>
/// Body of the replace-stream call.
/// </summary>
public class StreamReplaceRequest
{
    /// <summary>
    /// Gets or sets the TMDB id of the title.
    /// </summary>
    public int TmdbId { get; set; }

    /// <summary>
    /// Gets or sets "movie" or "tv".
    /// </summary>
    public string MediaType { get; set; } = string.Empty;
}

/// <summary>
/// Outcome of a removal action; <see cref="Removed"/> and <see cref="Requested"/> are reported separately so a half-finished sequence is visible to the app.
/// </summary>
public class StreamReplaceResult
{
    /// <summary>
    /// Gets or sets a value indicating whether the stream copy / request was removed.
    /// </summary>
    public bool Removed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the replacement download request was filed.
    /// </summary>
    public bool Requested { get; set; }

    /// <summary>
    /// Gets or sets a human-readable error when something failed part-way.
    /// </summary>
    public string? Error { get; set; }
}
