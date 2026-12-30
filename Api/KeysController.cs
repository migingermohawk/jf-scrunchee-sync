using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Self-service read endpoint for the Scrunchee app - a caller only ever
/// gets *their own* scrob API key and collection-rows preference back
/// (resolved from their own authenticated Jellyfin session, never a
/// route/query parameter, so one user can't read another's) plus the
/// shared scrob base URL, media source badge settings, Seerr base URL and
/// Forgejo base URL. Every value here is entered and managed from the plugin's own
/// admin settings page (<c>Configuration/syncpage.html</c>/<c>.js</c>) -
/// this controller has no write endpoint at all. Seerr's API key is not
/// sent: the app reaches Seerr through <see cref="SeerrProxyController"/>.
/// Nor are the TMDB key and the Forgejo token: the app reaches those through
/// <see cref="TmdbProxyController"/> and <see cref="ForgejoProxyController"/>.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1")]
[Produces("application/json")]
public class KeysController : ControllerBase
{
    private readonly IAuthorizationContext _authContext;
    private readonly ISessionManager _sessionManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="KeysController"/> class.
    /// </summary>
    /// <param name="authContext">Instance of the <see cref="IAuthorizationContext"/> interface.</param>
    /// <param name="sessionManager">Instance of the <see cref="ISessionManager"/> interface.</param>
    public KeysController(IAuthorizationContext authContext, ISessionManager sessionManager)
    {
        _authContext = authContext;
        _sessionManager = sessionManager;
    }

    /// <summary>
    /// Returns the calling user's own scrob API key (empty string if none
    /// is set for them), the shared scrob base URL, whether TMDB is reachable
    /// through this server, the shared media source badge settings, the caller's own
    /// collection-rows preference (false if the admin hasn't set one for
    /// them yet), the shared Seerr base URL, the caller's own
    /// mapped Seerr user id (null if the admin hasn't paired this Jellyfin
    /// user to a Seerr account yet), and the shared Forgejo base URL and
    /// whether Forgejo is reachable through this server.
    /// </summary>
    /// <returns>The calling user's keys.</returns>
    [HttpGet("keys")]
    [Authorize]
    public async Task<ActionResult<UserKeysResponse>> GetKeys()
    {
        var authInfo = await _authContext.GetAuthorizationInfo(Request).ConfigureAwait(false);
        var userId = authInfo.UserId;

        // Normally there since the plugin first loaded; a configuration file edited by hand may
        // have lost it.
        Plugin.Instance!.ChangeConfiguration(CompanionRemoteKeys.EnsureSecret);
        var config = Plugin.Instance.Configuration;
        RecordSync(userId, authInfo.DeviceId);
        return BuildKeys(config, userId, authInfo.User?.HasPermission(PermissionKind.IsAdministrator) ?? false);
    }

    /// <summary>
    /// Notes when this person's app synced, from which device and version, for the settings
    /// page. The version and device name come from Jellyfin's session for this device: the app
    /// sends a fixed "Scrunchee 1.0" to the plugin's own endpoints, but its session has the
    /// real ones. Best effort: it never stops the keys being returned.
    /// </summary>
    private void RecordSync(Guid userId, string? deviceId)
    {
        try
        {
            var session = _sessionManager.Sessions.FirstOrDefault(s => s.UserId == userId && s.DeviceId == deviceId);
            PeopleSeenStore.Record(userId, deviceId, session?.DeviceName, session?.ApplicationVersion, DateTime.UtcNow);
        }
        catch (Exception)
        {
            // Who synced when is only shown on the settings page.
        }
    }

    /// <summary>
    /// What one person's app gets from <see cref="GetKeys"/>: also used by the settings page's
    /// "Preview as this person".
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userId">The person.</param>
    /// <param name="isAdmin">Whether they are a Jellyfin administrator.</param>
    /// <returns>Their keys and settings.</returns>
    internal static UserKeysResponse BuildKeys(PluginConfiguration config, Guid userId, bool isAdmin)
    {
        var scrobEntry = config.UserScrobKeys.FirstOrDefault(k => k.UserId == userId);
        var seerrLink = config.UserSeerrLinks.FirstOrDefault(k => k.UserId == userId);
        var collectionRowsPref = config.UserShowCollectionRowsPrefs.FirstOrDefault(k => k.UserId == userId);
        var navTabOrderOverride = config.UserNavTabOrders.FirstOrDefault(k => k.UserId == userId);
        var homeRowOrderOverride = config.UserHomeRowOrders.FirstOrDefault(k => k.UserId == userId);
        var libraryTabOrderOverride = config.UserLibraryTabOrders.FirstOrDefault(k => k.UserId == userId);
        var splashOverride = config.UserSplashSettingsOverrides.FirstOrDefault(k => k.UserId == userId);
        var adminLock = config.UserAdminLocks.FirstOrDefault(k => k.UserId == userId);
        var traktVisOverride = config.UserTraktVisibilityOverrides.FirstOrDefault(k => k.UserId == userId);
        var simklVisOverride = config.UserSimklVisibilityOverrides.FirstOrDefault(k => k.UserId == userId);
        var autoSkipOverride = config.UserAutoSkipSettingsOverrides.FirstOrDefault(k => k.UserId == userId);
        var contentOverride = config.UserContentDefaultsOverrides.FirstOrDefault(k => k.UserId == userId);
        // An admin who sets a person's own channel to Pre-release has decided they may use it, whether or not they are on the Pre-release list.
        var mayUsePrerelease = config.PrereleaseUserIds.Contains(userId) || contentOverride?.UpdateChannelOverride == "prerelease";
        var seasonalOverride = config.UserSeasonalOverrides.FirstOrDefault(k => k.UserId == userId);
        var commentsOverride = config.UserCommentsSettingsOverrides.FirstOrDefault(k => k.UserId == userId);
        var trackerOverride = config.UserTrackerCapabilityOverrides.FirstOrDefault(k => k.UserId == userId);
        var defaultTracker = ResolveDefaultTracker(config, config.UserDefaultTrackers.FirstOrDefault(k => k.UserId == userId));

        return new UserKeysResponse
        {
            CompanionRemoteKey = CompanionRemoteKeys.KeyFor(config.CompanionRemoteSecret, userId),
            ScrobApiKey = scrobEntry?.ScrobApiKey ?? string.Empty,
            ScrobUsername = scrobEntry?.ScrobUsername ?? string.Empty,
            ScrobBaseUrl = config.ScrobBaseUrl,
            TmdbViaProxy = !string.IsNullOrWhiteSpace(config.TmdbApiKey),
            TmdbImagesViaProxy = config.CacheMaxSizeMb > 0,
            TraktClientId = config.TraktClientId,
            TraktClientSecret = config.TraktClientSecret,
            SimklClientId = config.SimklClientId,
            ShowMediaSourceBadges = config.ShowMediaSourceBadges,
            MediaSourceBadgePosition = config.MediaSourceBadgePosition,
            BadgeStreamingLabel = config.BadgeStreamingLabel,
            LocalCopyLabel = config.LocalCopyLabel,
            TagRules = TagRulesResolver.ToJson(config, userId),
            TagRulesManaged = config.TagRules.Count > 0,
            IncludeSeerrInHero = SeerrHeroPolicy.Resolve(contentOverride?.SeerrInHeroOverride, config.SeerrInHero),
            RequestNotifications = RequestNotificationsPolicy.Resolve(contentOverride?.RequestNotificationsOverride, config.RequestNotifications),
            DownloadsMobile = DownloadsPolicy.Resolve(contentOverride?.DownloadsMobileOverride, config.DownloadsMobile),
            DownloadsTv = DownloadsPolicy.Resolve(contentOverride?.DownloadsTvOverride, config.DownloadsTv),
            DownloadsDesktop = DownloadsPolicy.Resolve(contentOverride?.DownloadsDesktopOverride, config.DownloadsDesktop),
            ShowCollectionRows = collectionRowsPref?.ShowCollectionRows ?? false,
            CollectionRowsSource = collectionRowsPref?.Source ?? "collections",
            CollectionRowsTagName = collectionRowsPref?.TagName ?? string.Empty,
            CollectionRowsTagLimit = collectionRowsPref?.TagLimit ?? 10,
            SeerrBaseUrl = config.SeerrBaseUrl,
            SeerrViaProxy = !string.IsNullOrWhiteSpace(config.SeerrBaseUrl) && !string.IsNullOrWhiteSpace(config.SeerrApiKey),
            SeerrUserId = seerrLink?.SeerrUserId,
            SeerrShowTrending = seerrLink?.ShowTrending ?? true,
            ForgejoBaseUrl = config.ForgejoBaseUrl,
            ForgejoViaProxy = !string.IsNullOrWhiteSpace(config.ForgejoBaseUrl) && !string.IsNullOrWhiteSpace(config.ForgejoApiKey),
            BetaSource = config.BetaSource,
            AllowPrereleaseUpdates = mayUsePrerelease,
            CanManageRequests = config.RequestManagerUserIds.Contains(userId),
            AutoCheckUpdates = AutoCheckUpdatesPolicy.Resolve(contentOverride?.AutoCheckUpdatesOverride, config.AutoCheckUpdates),
            JellyfinPicturesForScrob = JellyfinPicturesPolicy.Resolve(contentOverride?.JellyfinPicturesForScrobOverride, config.JellyfinPicturesForScrob),
            FocusPopOut = FocusPopOutPolicy.Resolve(contentOverride?.FocusPopOutOverride, config.FocusPopOut),
            FocusGlow = FocusGlowPolicy.Resolve(contentOverride?.FocusGlowOverride, config.FocusGlow),
            KeepNavMobile = KeepNavigationPolicy.Resolve(contentOverride?.KeepNavMobileOverride, config.KeepNavMobile),
            KeepNavTv = KeepNavigationPolicy.Resolve(contentOverride?.KeepNavTvOverride, config.KeepNavTv),
            KeepNavDesktop = KeepNavigationPolicy.Resolve(contentOverride?.KeepNavDesktopOverride, config.KeepNavDesktop),
            SearchRows = SearchPagePolicy.ResolveRows(contentOverride?.SearchRowsOverride, config.SearchRows),
            RecentSearches = SearchPagePolicy.ResolveRecent(contentOverride?.RecentSearchesOverride, config.RecentSearches),
            UpdateChannel = UpdateChannelPolicy.Resolve(contentOverride?.UpdateChannelOverride, config.UpdateChannel, mayUsePrerelease),
            SplashScreenEnabled = splashOverride?.SplashScreenEnabled ?? config.SplashScreenEnabled,
            LockedByAdmin = adminLock?.Locked ?? config.LockedByAdmin,
            SplashScreenDurationSeconds = splashOverride?.SplashScreenDurationSeconds ?? config.SplashScreenDurationSeconds,
            MainNavTabOrder = string.IsNullOrEmpty(navTabOrderOverride?.NavTabOrder) ? config.MainNavTabOrder : navTabOrderOverride.NavTabOrder,
            HomeRowOrder = string.IsNullOrEmpty(homeRowOrderOverride?.HomeRowOrder) ? config.HomeRowOrder : homeRowOrderOverride.HomeRowOrder,
            // A per-user row that only customizes HomeRowOrder (never
            // touches its own hidden-rows list) used to discard the
            // General hidden-rows list entirely just because an override
            // row existed, re-showing everything the admin hid globally.
            // Falls back to the General list the same way HomeRowOrder
            // itself already does above, instead of keying off whether an
            // override row exists at all.
            HomeHiddenRows = string.IsNullOrEmpty(homeRowOrderOverride?.HomeHiddenRows) ? config.HomeHiddenRows : homeRowOrderOverride.HomeHiddenRows,
            LibraryTabOrder = string.IsNullOrEmpty(libraryTabOrderOverride?.LibraryTabOrder) ? config.LibraryTabOrder : libraryTabOrderOverride.LibraryTabOrder,
            // Same as HomeHiddenRows above: a per-user library-tab-order row that
            // never set its own hidden-tabs list used to wipe out the
            // General hidden-tabs list instead of inheriting it.
            LibraryHiddenTabs = string.IsNullOrEmpty(libraryTabOrderOverride?.LibraryHiddenTabs) ? config.LibraryHiddenTabs : libraryTabOrderOverride.LibraryHiddenTabs,
            ShowTraktIntegration = traktVisOverride?.ShowTraktIntegration ?? config.ShowTraktIntegration,
            ShowSimklIntegration = simklVisOverride?.ShowSimklIntegration ?? config.ShowSimklIntegration,
            TrackerCapabilities = WithDiscoveryScope(
                MergeTrackerCapabilities(config.TrackerCapabilityDefaults, trackerOverride?.Trackers),
                defaultTracker),
            DefaultTracker = defaultTracker,
            RowItemLimit = ResolveRowItemLimit(config, config.UserRowItemLimits.FirstOrDefault(k => k.UserId == userId)),
            NavigationStyle = ResolveNavigationStyle(config, config.UserNavigationStyles.FirstOrDefault(k => k.UserId == userId)),
            ShowCompanionRemote = NormalizeChoice(
                PersonOrServer(config.UserCompanionRemotes.FirstOrDefault(k => k.UserId == userId)?.ShowCompanionRemote, config.ShowCompanionRemote),
                "on",
                "off"),
            CompanionRemoteHost = NormalizeChoice(
                PersonOrServer(config.UserCompanionRemoteHosts.FirstOrDefault(k => k.UserId == userId)?.CompanionRemoteHost, config.CompanionRemoteHost),
                "on",
                "off"),
            ClockEnabled = NormalizeChoice(config.ClockEnabled, "on", "off"),
            ClockFormat = NormalizeChoice(config.ClockFormat, "12", "24"),
            AutoSkipIntro = autoSkipOverride?.AutoSkipIntro ?? config.AutoSkipIntro,
            AutoSkipCredits = autoSkipOverride?.AutoSkipCredits ?? config.AutoSkipCredits,
            ForceSkipMarkerFallback = autoSkipOverride?.ForceSkipMarkerFallback ?? config.ForceSkipMarkerFallback,
            AutoSkipDelay = autoSkipOverride?.AutoSkipDelay ?? config.AutoSkipDelay,
            IntroPattern = string.IsNullOrEmpty(autoSkipOverride?.IntroPattern) ? config.IntroPattern : autoSkipOverride.IntroPattern,
            CreditsPattern = string.IsNullOrEmpty(autoSkipOverride?.CreditsPattern) ? config.CreditsPattern : autoSkipOverride.CreditsPattern,
            LiveTvDefaultFavorites = contentOverride?.LiveTvDefaultFavorites ?? config.LiveTvDefaultFavorites,
            HideSpoilers = contentOverride?.HideSpoilers ?? config.HideSpoilers,
            EpisodeAction = string.IsNullOrEmpty(contentOverride?.EpisodeAction) ? config.EpisodeAction : contentOverride.EpisodeAction,
            DiscoveryMaxMovieCertification = string.IsNullOrEmpty(contentOverride?.DiscoveryMaxMovieCertification) ? config.DiscoveryMaxMovieCertification : contentOverride.DiscoveryMaxMovieCertification,
            DiscoveryExcludedGenres = string.IsNullOrEmpty(contentOverride?.DiscoveryExcludedGenres) ? config.DiscoveryExcludedGenres : contentOverride.DiscoveryExcludedGenres,
            DiscoveryWatchRegion = string.IsNullOrEmpty(contentOverride?.DiscoveryWatchRegion) ? config.DiscoveryWatchRegion : contentOverride.DiscoveryWatchRegion,
            DiscoveryStreamingPlatforms = string.IsNullOrEmpty(contentOverride?.DiscoveryStreamingPlatforms) ? config.DiscoveryStreamingPlatforms : contentOverride.DiscoveryStreamingPlatforms,
            AllowStreamReplace = StreamReplaceController.IsAllowed(config, contentOverride),
            AllowLibraryRefresh = isAdmin || LibraryRefreshController.IsAllowed(config, contentOverride),
            AllowFixVersion = isAdmin || FixVersionController.IsAllowed(config, contentOverride),
            AllowRemoveAllAccounts = isAdmin || RemoveAllAccountsPolicy.IsAllowed(config, contentOverride),
            ProfileManagement = isAdmin ? "all" : RemoveAllAccountsPolicy.ProfileManagementFor(config, contentOverride),
            RequestLabel = string.IsNullOrWhiteSpace(contentOverride?.RequestLabelOverride) ? config.RequestLabel : contentOverride.RequestLabelOverride,
            Request4kLabel = string.IsNullOrWhiteSpace(contentOverride?.Request4kLabelOverride) ? config.Request4kLabel : contentOverride.Request4kLabelOverride,
            DiscoveryRestrictionsEnabled = contentOverride?.DiscoveryRestrictionsOverride switch
            {
                "on" => true,
                "off" => false,
                _ => config.DiscoveryRestrictionsEnabled,
            },
            HideWatchedScope = ResolveHideWatchedScope(config, contentOverride),
            HideWatchedContent = ResolveHideWatchedScope(config, contentOverride) != "off",
            HideNotInterestedEverywhere = contentOverride?.HideNotInterestedEverywhereOverride switch
            {
                "on" => true,
                "off" => false,
                _ => config.HideNotInterestedEverywhere,
            },
            SeasonalRows = ResolveOnOff(seasonalOverride?.SeasonalRowsOverride, config.SeasonalRows),
            SeasonalRequestRows = ResolveOnOff(seasonalOverride?.SeasonalRequestRowsOverride, config.SeasonalRequestRows),
            SeasonalEffects = ResolveOnOff(seasonalOverride?.SeasonalEffectsOverride, config.SeasonalEffects),
            Seasons = ResolveSeasons(config, seasonalOverride?.SeasonOverrides),
            ShowTraktComments = commentsOverride?.ShowTraktComments ?? config.ShowTraktComments,
            ShowTmdbComments = commentsOverride?.ShowTmdbComments ?? config.ShowTmdbComments,
            ShowScrobComments = commentsOverride?.ShowScrobComments ?? config.ShowScrobComments,
            ShowScrobRecommendations = commentsOverride?.ShowScrobRecommendations ?? config.ShowScrobRecommendations,
            ShowScrobFriendsRatings = commentsOverride?.ShowScrobFriendsRatings ?? config.ShowScrobFriendsRatings,
        };
    }

    /// <summary>
    /// The person's own value when they have one, else the server's.
    /// </summary>
    /// <param name="person">The person's value, if any.</param>
    /// <param name="server">The server value.</param>
    /// <returns>The value to use.</returns>
    private static string PersonOrServer(string? person, string server) =>
        string.IsNullOrWhiteSpace(person) ? server : person;

    /// <summary>
    /// "on" / "off" override, else the server value.
    /// </summary>
    /// <param name="userOverride">"on", "off" or empty.</param>
    /// <param name="server">The server value.</param>
    /// <returns>The resolved switch.</returns>
    internal static bool ResolveOnOff(string? userOverride, bool serverDefault) => userOverride switch
    {
        "on" => true,
        "off" => false,
        _ => serverDefault,
    };

    /// <summary>
    /// The seasons that are on for this user, with their
    /// dates: each server season the user hasn't turned off (an "on"
    /// override also turns on a season the server has off), with the
    /// user's own dates where they set them. A season only the user has on
    /// isn't in the server list, so it has no dates and is skipped
    /// unless the user set their own.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userSeasons">The caller's per-season overrides, if any.</param>
    /// <returns>The user's active season list.</returns>
    internal static List<ResolvedSeason> ResolveSeasons(PluginConfiguration config, List<UserSeasonOverride>? userSeasons)
    {
        var serverSeasons = config.ResolvedSeasons()
            .Where(s => SeasonEntry.Keys.Contains(s.Season))
            .GroupBy(s => s.Season)
            .ToDictionary(g => g.Key, g => g.First());
        var overrides = (userSeasons ?? new List<UserSeasonOverride>())
            .Where(o => SeasonEntry.Keys.Contains(o.Season))
            .GroupBy(o => o.Season)
            .ToDictionary(g => g.Key, g => g.First());

        var result = new List<ResolvedSeason>();
        foreach (var key in SeasonEntry.Keys)
        {
            serverSeasons.TryGetValue(key, out var season);
            overrides.TryGetValue(key, out var mine);
            var on = mine?.State switch
            {
                "on" => true,
                "off" => false,
                _ => season?.Enabled ?? false,
            };
            if (!on)
            {
                continue;
            }

            if (mine is { HasOwnDates: true })
            {
                result.Add(new ResolvedSeason(key, mine.StartMonth, mine.StartDay, mine.EndMonth, mine.EndDay));
            }
            else if (season is not null)
            {
                result.Add(new ResolvedSeason(key, season.StartMonth, season.StartDay, season.EndMonth, season.EndDay));
            }
        }

        return result;
    }

    /// <summary>
    /// The user's hide-watched scope override if set, else the server one.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userOverride">The caller's content-defaults override, if any.</param>
    /// <returns>"off", "library", "discovery" or "both".</returns>
    internal static string ResolveHideWatchedScope(PluginConfiguration config, UserContentDefaults? userOverride) =>
        userOverride?.HideWatchedScopeOverride is "off" or "library" or "discovery" or "both"
            ? userOverride.HideWatchedScopeOverride
            : config.ResolvedHideWatchedScope();

    /// <summary>
    /// The user's default tracker: their own entry if set,
    /// else the server one; "choose" (or nothing) means the user picks
    /// in the app, sent as empty.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="userOverride">The caller's default-tracker override, if any.</param>
    /// <returns>A lowercase service name, or empty.</returns>
    internal static string ResolveDefaultTracker(PluginConfiguration config, UserDefaultTracker? userOverride)
    {
        var value = userOverride == null || string.IsNullOrWhiteSpace(userOverride.DefaultTracker)
            ? config.DefaultTracker
            : userOverride.DefaultTracker;
        return string.Equals(value, "choose", StringComparison.OrdinalIgnoreCase) ? string.Empty : (value ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>
    /// The caller's titles per row: their own override, else
    /// the server one; 0 means the user chooses in the app. Snapped to
    /// 5-30 in steps of 5, the app's own choices.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="userOverride">The caller's titles-per-row override, if any.</param>
    /// <returns>5-30, or 0.</returns>
    internal static int ResolveRowItemLimit(PluginConfiguration config, UserRowItemLimit? userOverride)
    {
        var value = userOverride is { RowItemLimit: > 0 } ? userOverride.RowItemLimit : config.RowItemLimit;
        return value <= 0 ? 0 : (Math.Clamp(value, 5, 30) + 2) / 5 * 5;
    }

    /// <summary>
    /// A server setting that is one of two fixed choices (the app's clock):
    /// the trimmed, lower-cased value when it is one of them,
    /// else empty (the user chooses in the app).
    /// </summary>
    /// <param name="value">The configured value.</param>
    /// <param name="first">One allowed value.</param>
    /// <param name="second">The other allowed value.</param>
    /// <returns>The allowed value, or empty.</returns>
    internal static string NormalizeChoice(string? value, string first, string second)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized == first || normalized == second ? normalized : string.Empty;
    }

    /// <summary>
    /// The caller's navigation style: their own override, else
    /// the server one; empty means the user chooses in the app. Only the
    /// app's own two styles are passed on.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="userOverride">The caller's navigation style override, if any.</param>
    /// <returns>faded, solid, or empty.</returns>
    internal static string ResolveNavigationStyle(PluginConfiguration config, UserNavigationStyle? userOverride)
    {
        var value = !string.IsNullOrWhiteSpace(userOverride?.NavigationStyle) ? userOverride!.NavigationStyle : config.NavigationStyle;
        value = (value ?? string.Empty).Trim().ToLowerInvariant();
        return value is "faded" or "solid" ? value : string.Empty;
    }

    /// <summary>
    /// The default tracker's watch-state scope always covers Discovery
    /// - otherwise Discovery marks would
    /// never reach the tracker Discovery reads them back from.
    /// </summary>
    /// <param name="trackers">Merged per-tracker settings.</param>
    /// <param name="defaultTracker">The user's default tracker, or empty.</param>
    /// <returns>The same list, with the default's scope widened if needed.</returns>
    internal static List<TrackerCapabilitySettings> WithDiscoveryScope(List<TrackerCapabilitySettings> trackers, string defaultTracker)
    {
        if (string.IsNullOrEmpty(defaultTracker))
        {
            return trackers;
        }

        return trackers.Select(t =>
        {
            if (!string.Equals(t.Service, defaultTracker, StringComparison.OrdinalIgnoreCase))
            {
                return t;
            }

            var scope = t.WatchScope switch
            {
                "library" or "both" => "both",
                _ => "discovery",
            };
            return scope == t.WatchScope ? t : new TrackerCapabilitySettings
            {
                Service = t.Service,
                Scrobble = t.Scrobble,
                WatchScope = scope,
                Rate = t.Rate,
                ReadComments = t.ReadComments,
                WriteComments = t.WriteComments,
            };
        }).ToList();
    }

    /// <summary>
    /// Per tracker: the user's own entry if there is one, else the server
    /// one. Trackers in neither list aren't returned (= not managed).
    /// </summary>
    /// <param name="defaults">Server entries.</param>
    /// <param name="overrides">The user's own entries, if any.</param>
    /// <returns>One entry per managed tracker.</returns>
    internal static List<TrackerCapabilitySettings> MergeTrackerCapabilities(
        List<TrackerCapabilitySettings> defaults,
        List<TrackerCapabilitySettings>? overrides)
    {
        var merged = new Dictionary<string, TrackerCapabilitySettings>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in defaults.Where(e => !string.IsNullOrWhiteSpace(e.Service)))
        {
            merged[entry.Service] = entry;
        }

        foreach (var entry in (overrides ?? new()).Where(e => !string.IsNullOrWhiteSpace(e.Service)))
        {
            merged[entry.Service] = entry;
        }

        return merged.Values.ToList();
    }
}

/// <summary>
/// Response body for <see cref="KeysController.GetKeys"/>.
/// </summary>
public class UserKeysResponse
{
    /// <summary>
    /// Gets or sets the calling user's Send to and Remote key (base64): the
    /// app's devices signed in as this user find and trust each other with it.
    /// </summary>
    public string CompanionRemoteKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's own scrob API key. Empty when none is set.
    /// </summary>
    public string ScrobApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's own scrob account username - only a
    /// fallback for an unforked/older scrob instance whose API has no "who
    /// am I" endpoint from the key alone; a scrunchee-dev fork resolves
    /// this from the API key directly instead. Empty when none is set.
    /// </summary>
    public string ScrobUsername { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the shared scrob base URL. Empty when unset.
    /// </summary>
    public string ScrobBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether TMDB is set up on the server:
    /// the app then reaches it through <see cref="TmdbProxyController"/>
    /// (<c>/ScrunchSync/v1/tmdb/3</c>). The key itself is never sent.
    /// </summary>
    public bool TmdbViaProxy { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the app should load TMDB
    /// pictures through this server (<c>/ScrunchSync/v1/tmdb/image</c>), so
    /// they are kept in the shared cache. False when the cache is off.
    /// </summary>
    public bool TmdbImagesViaProxy { get; set; }

    /// <summary>
    /// Gets or sets the shared Trakt app client ID. Empty when unset.
    /// </summary>
    public string TraktClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the shared Trakt app client secret. Empty when unset.
    /// </summary>
    public string TraktClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the shared Simkl app client ID. Empty when unset.
    /// </summary>
    public string SimklClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether media source badges are shown at all. Shared
    /// across the server. False when unconfigured.
    /// </summary>
    public bool ShowMediaSourceBadges { get; set; }

    /// <summary>
    /// Gets or sets which corner/edge the badge renders in - one of
    /// "topLeft", "topRight", "middleLeft", "middleRight", "bottomLeft",
    /// "bottomRight". Shared across the server.
    /// </summary>
    public string MediaSourceBadgePosition { get; set; } = "topLeft";

    /// <summary>
    /// Gets or sets the tag/label meaning "streaming-only, no local copy".
    /// Shared across the server.
    /// </summary>
    public string BadgeStreamingLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the tag/label meaning "has a local copy downloaded".
    /// Shared across the server.
    /// </summary>
    public string LocalCopyLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the tag rules for the calling user as a JSON array: the server's, or the ones picked for this person.
    /// </summary>
    public string TagRules { get; set; } = "[]";

    /// <summary>
    /// Gets or sets a value indicating whether the plugin holds any tag rules at all; when false the app keeps its own.
    /// </summary>
    public bool TagRulesManaged { get; set; }

    /// <summary>
    /// Gets or sets whether Seerr's trending titles join the home hero for the calling user: "on", "off", or empty when the person chooses.
    /// </summary>
    public string IncludeSeerrInHero { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app shows request notifications for the calling user: "on", "off", or empty when the person chooses.
    /// </summary>
    public string RequestNotifications { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on phones and tablets for the calling user: "on", "off", or empty when the plugin says nothing.
    /// </summary>
    public string DownloadsMobile { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on TVs for the calling user.
    /// </summary>
    public string DownloadsTv { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on desktops for the calling user.
    /// </summary>
    public string DownloadsDesktop { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether collection rows show on the calling user's own
    /// home screen. Per-user, unlike the badge settings above. False when
    /// the admin hasn't set a preference for this user yet.
    /// </summary>
    public bool ShowCollectionRows { get; set; }

    /// <summary>
    /// Gets or sets which source the calling user's collection rows come
    /// from - "collections", "playlists", or "tags". Only meaningful when
    /// <see cref="ShowCollectionRows"/> is true.
    /// </summary>
    public string CollectionRowsSource { get; set; } = "collections";

    /// <summary>
    /// Gets or sets the Jellyfin tag to group the calling user's rows by.
    /// Only used when <see cref="CollectionRowsSource"/> is "tags".
    /// </summary>
    public string CollectionRowsTagName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the maximum number of rows/items for the calling
    /// user's tag source. Only used when <see cref="CollectionRowsSource"/>
    /// is "tags".
    /// </summary>
    public int CollectionRowsTagLimit { get; set; } = 10;

    /// <summary>
    /// Gets or sets the shared Seerr/Jellyseerr base URL. Empty when unset.
    /// </summary>
    public string SeerrBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the app should reach Seerr
    /// through <see cref="SeerrProxyController"/>: true when Seerr is set up on
    /// the server. Seerr's API key itself is never sent to the app.
    /// </summary>
    public bool SeerrViaProxy { get; set; }

    /// <summary>
    /// Gets or sets the calling user's own mapped Seerr user id. Null when
    /// the admin hasn't paired this Jellyfin user to a Seerr account yet.
    /// </summary>
    public int? SeerrUserId { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user's Discovery/Trending rows show
    /// on their Home screen - the app's own "Show Discovery Rows" toggle.
    /// True by default (matches the app's own existing default) when the
    /// admin hasn't set a preference for this user yet.
    /// </summary>
    public bool SeerrShowTrending { get; set; } = true;

    /// <summary>
    /// Gets or sets the shared Forgejo base URL used for update checks.
    /// Empty when unset.
    /// </summary>
    public string ForgejoBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether Forgejo is set up on the
    /// server: the app then reaches it through <see cref="ForgejoProxyController"/>
    /// (<c>/ScrunchSync/v1/forgejo</c>). The token itself is never sent.
    /// </summary>
    public bool ForgejoViaProxy { get; set; }

    /// <summary>
    /// Gets or sets where the app's Beta channel reads from: "github",
    /// "forgejo", or empty to leave it to the app's own setting.
    /// </summary>
    public string BetaSource { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this user may use the app's
    /// Pre-release update channel.
    /// </summary>
    public bool AllowPrereleaseUpdates { get; set; }

    /// <summary>
    /// Gets or sets the update channel the calling user follows (app Settings, Updates): "stable", "beta", "prerelease", or empty when the person chooses.
    /// </summary>
    public string UpdateChannel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the calling user may cancel and refresh other people's requests without being an administrator.
    /// </summary>
    public bool CanManageRequests { get; set; }

    /// <summary>
    /// Gets or sets whether the app checks for updates on startup for the calling user: "on", "off", or empty when the person chooses.
    /// </summary>
    public string AutoCheckUpdates { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when the app shows Jellyfin pictures in place of Scrob ones for the calling user: "off", "missing", "always", or empty when the person chooses.
    /// </summary>
    public string JellyfinPicturesForScrob { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how much a focused poster grows on TV and desktop: "off", "small", "medium" or "large"; empty when the person chooses in the app.
    /// </summary>
    public string FocusPopOut { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether focused cards glow on TV and desktop: "on" or "off"; empty when the person chooses in the app.
    /// </summary>
    public string FocusGlow { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether content pages keep the navigation on phones and tablets: "on" or "off"; empty when the person chooses in the app.
    /// </summary>
    public string KeepNavMobile { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether content pages keep the navigation on TVs: "on" or "off"; empty when the person chooses in the app.
    /// </summary>
    public string KeepNavTv { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether content pages keep the navigation on desktops: "on" or "off"; empty when the person chooses in the app.
    /// </summary>
    public string KeepNavDesktop { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which rows the empty Search page shows: "both", "library", "trending" or "none"; empty when the person chooses in the app.
    /// </summary>
    public string SearchRows { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app keeps recent searches: "on" or "off"; empty when the person chooses in the app.
    /// </summary>
    public string RecentSearches { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the calling user's splash screen shows on
    /// startup - their own override if the admin set one (see
    /// <see cref="Configuration.UserSplashSettings"/>), the shared General
    /// default otherwise.
    /// </summary>
    public bool SplashScreenEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets how long the splash screen shows, in seconds, resolved
    /// the same per-user-then-General way as <see cref="SplashScreenEnabled"/>.
    /// Only meaningful when <see cref="SplashScreenEnabled"/> is true.
    /// </summary>
    public int SplashScreenDurationSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets the calling user's main navigation tab order - comma-
    /// joined tab ids, their own override if the admin set one (see
    /// <see cref="Configuration.UserNavTabOrder"/>), the shared General
    /// default otherwise.
    /// </summary>
    public string MainNavTabOrder { get; set; } = "libraries,liveTv,discovery,social,search,downloads";

    /// <summary>
    /// Gets or sets the calling user's Home row order, comma-joined bare
    /// row ids, resolved the same per-user-then-General way as
    /// <see cref="MainNavTabOrder"/> (see <see cref="Configuration.UserHomeRowOrder"/>).
    /// Empty when neither the user nor the admin has set one.
    /// </summary>
    public string HomeRowOrder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which Home rows are hidden by default, same shape as
    /// <see cref="HomeRowOrder"/>.
    /// </summary>
    public string HomeHiddenRows { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's library-detail-screen tab order
    /// (Recommended/Browse/Genres/Collections/Playlists), resolved the same
    /// per-user-then-General way as <see cref="MainNavTabOrder"/> (see
    /// <see cref="Configuration.UserLibraryTabOrder"/>). Empty when neither
    /// the user nor the admin has set one - the app's own per-library
    /// override (never synced) wins over this when set.
    /// </summary>
    public string LibraryTabOrder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which library tabs are hidden by default, same shape as
    /// <see cref="LibraryTabOrder"/>.
    /// </summary>
    public string LibraryHiddenTabs { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the calling user should see the Trakt row in
    /// the app's Trackers hub - their own override if the admin set one
    /// (see <see cref="Configuration.UserTraktVisibility"/>), the shared
    /// General default otherwise. True (shown) by default.
    /// </summary>
    public bool ShowTraktIntegration { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the calling user should see the Simkl row in
    /// the app's Trackers hub, resolved the same way as
    /// <see cref="ShowTraktIntegration"/> (see
    /// <see cref="Configuration.UserSimklVisibility"/>). True (shown) by
    /// default.
    /// </summary>
    public bool ShowSimklIntegration { get; set; } = true;

    /// <summary>
    /// Gets or sets the calling user's managed tracker capabilities (app,
    /// one entry per managed tracker: their own override for a
    /// tracker if the admin set one, the server entry otherwise. A
    /// tracker not listed isn't managed.
    /// </summary>
    public List<TrackerCapabilitySettings> TrackerCapabilities { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the calling user auto-skips intros - their own
    /// override if the admin set one (see
    /// <see cref="Configuration.UserAutoSkipSettings"/>), the shared
    /// default otherwise. Off by default.
    /// </summary>
    public bool AutoSkipIntro { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user auto-skips credits, resolved
    /// the same way as <see cref="AutoSkipIntro"/>. Off by default.
    /// </summary>
    public bool AutoSkipCredits { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user falls back to pattern-matching
    /// when the server has no real marker data, resolved the same way as
    /// <see cref="AutoSkipIntro"/>. Off by default.
    /// </summary>
    public bool ForceSkipMarkerFallback { get; set; }

    /// <summary>
    /// Gets or sets how many seconds the calling user waits before an
    /// auto-skip fires, resolved the same way as <see cref="AutoSkipIntro"/>.
    /// </summary>
    public int AutoSkipDelay { get; set; } = 5;

    /// <summary>
    /// Gets or sets the calling user's intro-detection regex, resolved the
    /// same way as <see cref="AutoSkipIntro"/>.
    /// </summary>
    public string IntroPattern { get; set; } = Configuration.PluginConfiguration.DefaultIntroPattern;

    /// <summary>
    /// Gets or sets the calling user's credits-detection regex, resolved
    /// the same way as <see cref="AutoSkipIntro"/>.
    /// </summary>
    public string CreditsPattern { get; set; } = Configuration.PluginConfiguration.DefaultCreditsPattern;

    /// <summary>
    /// Gets or sets whether the calling user sees Live TV's "Favorites"
    /// filter applied by default - their own override if the admin set one
    /// (see <see cref="Configuration.UserContentDefaults"/>), the shared
    /// default otherwise. Off by default.
    /// </summary>
    public bool LiveTvDefaultFavorites { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user has spoiler-hiding on by
    /// default, resolved the same way as
    /// <see cref="LiveTvDefaultFavorites"/>. Off by default.
    /// </summary>
    public bool HideSpoilers { get; set; }

    /// <summary>
    /// Gets or sets the calling user's default episode-card tap action -
    /// "play" or "details", resolved the same way as
    /// <see cref="LiveTvDefaultFavorites"/>.
    /// </summary>
    public string EpisodeAction { get; set; } = "play";

    /// <summary>
    /// Gets or sets the calling user's Discovery movie-certification cap, resolved like <see cref="EpisodeAction"/>. Empty means no cap.
    /// </summary>
    public string DiscoveryMaxMovieCertification { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's excluded Discovery genres (comma-separated TMDB genre ids). Empty means none.
    /// </summary>
    public string DiscoveryExcludedGenres { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's Streaming Platforms watch region, resolved like <see cref="EpisodeAction"/>.
    /// </summary>
    public string DiscoveryWatchRegion { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's Streaming Platforms picks (comma-separated TMDB provider ids). Empty shows every platform.
    /// </summary>
    public string DiscoveryStreamingPlatforms { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the calling user may replace a stream-only title with a local copy, resolved server default + per-user override.
    /// </summary>
    public bool AllowStreamReplace { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user may start a library scan: admins always, others by server default + per-user override.
    /// </summary>
    public bool AllowLibraryRefresh { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user may remove every account and profile from their device: admins always, others by server default + per-user override. True unless denied.
    /// </summary>
    public bool AllowRemoveAllAccounts { get; set; } = true;

    /// <summary>
    /// Gets or sets which profiles the calling user may manage: "none", "own" or "all"; admins always "all".
    /// </summary>
    public string ProfileManagement { get; set; } = "all";

    /// <summary>
    /// Gets or sets the name of the app's normal request button for the calling user: server default + per-user override; empty means the app's own wording.
    /// </summary>
    public string RequestLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the app's second (4K) request button for the calling user; empty means the app's own wording.
    /// </summary>
    public string Request4kLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the calling user may use "Fix this version": admins always, others by server default + per-user override.
    /// </summary>
    public bool AllowFixVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether everything this plugin manages is locked for the calling user: their own override, else the server default.
    /// </summary>
    public bool LockedByAdmin { get; set; }

    /// <summary>
    /// Gets or sets the calling user's default tracker: a service name, or empty when the user chooses in the app.
    /// </summary>
    public string DefaultTracker { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the calling user's titles per row: 5-30, or 0 when the user chooses in the app.
    /// </summary>
    public int RowItemLimit { get; set; }

    /// <summary>
    /// Gets or sets the calling user's navigation style: faded or solid, or empty when the user chooses in the app.
    /// </summary>
    public string NavigationStyle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the TV clock is on: "on", "off", or empty when the user chooses in the app.
    /// </summary>
    public string ClockEnabled { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app shows its Companion Remote: "on", "off", or empty when the user chooses in the app. The user's own override, else the server default.
    /// </summary>
    public string ShowCompanionRemote { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user's TV and desktop devices receive Send to and remote control: "on", "off", or empty when the device chooses. The user's own override, else the server default.
    /// </summary>
    public string CompanionRemoteHost { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the TV clock's format: "12", "24", or empty when the user chooses in the app.
    /// </summary>
    public string ClockFormat { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether Discovery restrictions apply to this user, resolved from the per-user override, else the server default.
    /// </summary>
    public bool DiscoveryRestrictionsEnabled { get; set; }

    /// <summary>
    /// Gets or sets whether fully-watched titles are hidden anywhere - true
    /// unless <see cref="HideWatchedScope"/> is "off". For apps that predate
    /// the scope.
    /// </summary>
    public bool HideWatchedContent { get; set; }

    /// <summary>
    /// Gets or sets where the calling user's fully-watched titles are hidden:
    /// "off", "library", "discovery" or "both" - their own
    /// override if the admin set one, the server value otherwise.
    /// </summary>
    public string HideWatchedScope { get; set; } = "off";

    /// <summary>
    /// Gets or sets whether the calling user's "Not interested" titles are
    /// hidden everywhere, Search included, resolved like
    /// <see cref="DiscoveryRestrictionsEnabled"/>.
    /// </summary>
    public bool HideNotInterestedEverywhere { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user sees seasonal Home rows and
    /// Discovery rails, server default + per-user override.
    /// </summary>
    public bool SeasonalRows { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the calling user sees the seasonal "to request"
    /// Home rows even with Seerr rows on Home off,
    /// server default + per-user override.
    /// </summary>
    public bool SeasonalRequestRows { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the calling user sees seasonal effects (app,
    /// server default + per-user override.
    /// </summary>
    public bool SeasonalEffects { get; set; } = true;

    /// <summary>
    /// Gets or sets the seasons that are on for the calling user, with their
    /// dates. The app works out which are active today.
    /// </summary>
    public List<ResolvedSeason> Seasons { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the calling user sees Trakt comments by
    /// default - their own override if the admin set one (see
    /// <see cref="Configuration.UserCommentsSettings"/>), the shared
    /// default otherwise. Off by default (deliberately opt-in).
    /// </summary>
    public bool ShowTraktComments { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user sees TMDB comments by
    /// default, resolved the same way as <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowTmdbComments { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user sees Scrob comments by
    /// default, resolved the same way as <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowScrobComments { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user sees the Scrob Recommendations
    /// row by default, resolved the same way as
    /// <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowScrobRecommendations { get; set; }

    /// <summary>
    /// Gets or sets whether the calling user sees friends' Scrob ratings by
    /// default, resolved the same way as <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowScrobFriendsRatings { get; set; }
}

/// <summary>
/// One season that's on for the calling user: its key and
/// day + month dates, repeating yearly; an end before the start wraps over
/// New Year.
/// </summary>
/// <param name="Season">One of <see cref="SeasonEntry.Keys"/>.</param>
/// <param name="StartMonth">Start month (1-12).</param>
/// <param name="StartDay">Start day.</param>
/// <param name="EndMonth">End month (1-12).</param>
/// <param name="EndDay">End day, inclusive.</param>
public record ResolvedSeason(string Season, int StartMonth, int StartDay, int EndMonth, int EndDay);
