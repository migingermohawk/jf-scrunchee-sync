using System;
using System.Collections.Generic;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ScrunchSync.Configuration;

/// <summary>
/// One Jellyfin user's stored scrob API key. A plain <see cref="Dictionary{TKey,TValue}"/>
/// keyed by user id isn't used here because Jellyfin's plugin config
/// serializer is the standard .NET <c>XmlSerializer</c>, which doesn't
/// support <see cref="Dictionary{TKey,TValue}"/> directly - a flat list of
/// simple POCOs serializes cleanly instead.
/// </summary>
public class UserScrobKey
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this key belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - purely
    /// informational (looked up again by id when actually serving a
    /// request), stored alongside so the admin page doesn't need a live
    /// Jellyfin API call just to label each row.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the user's own scrob API key.
    /// </summary>
    public string ScrobApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the user's own scrob account username: the app's "my own scrob rating" resolution
    /// needs this (scrob's API has no "who am I" endpoint from the key
    /// alone - it resolves identity via a username search filtered to
    /// is_self, see ScrobClient's own doc), and this field never existed
    /// here at all, so a plugin-synced setup could never satisfy it even
    /// with a perfectly correct base URL/API key. Distinct from
    /// <see cref="UserName"/> above (that's the Jellyfin display name) -
    /// a person's scrob username can differ from their Jellyfin one.
    /// </summary>
    public string ScrobUsername { get; set; } = string.Empty;
}

/// <summary>
/// One Jellyfin user's admin-set preference for whether Jellyfin collection
/// rows show on their home screen in the Scrunchee app - deliberately
/// per-user (unlike the shared media-badge settings below), since whether
/// someone wants collection rows on their own home screen is a personal
/// preference, not a server-wide fact.
/// </summary>
public class UserShowCollectionRows
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this preference belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether collection rows show on this user's home screen.
    /// </summary>
    public bool ShowCollectionRows { get; set; }

    /// <summary>
    /// Gets or sets which source these rows come from - "collections",
    /// "playlists", or "tags" (matches the app's own TaggedRowSource enum
    /// names exactly - see lib/services/tagged_collection_filter.dart).
    /// Only meaningful when <see cref="ShowCollectionRows"/> is true.
    /// </summary>
    public string Source { get; set; } = "collections";

    /// <summary>
    /// Gets or sets the Jellyfin tag to group rows by. Only used when
    /// <see cref="Source"/> is "tags".
    /// </summary>
    public string TagName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the maximum number of rows/items for the tag source.
    /// Only used when <see cref="Source"/> is "tags".
    /// </summary>
    public int TagLimit { get; set; } = 10;
}

/// <summary>
/// One Jellyfin user's manually-mapped Seerr account id. Deliberately just
/// an id the admin enters themselves (not resolved or auto-created via
/// Seerr's own "Sign in with Jellyfin"/Jellyfin-linked-account mechanism) -
/// the server's Seerr accounts stay fully independent/local, only this
/// plugin knows about the pairing; Seerr accounts are never auto-linked.
/// </summary>
public class UserSeerrLink
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this mapping belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this person's existing Seerr user id (the numeric id
    /// Seerr assigns its own accounts) - found in Seerr's own admin Users
    /// page or that user's profile URL, entered here by hand.
    /// </summary>
    public int SeerrUserId { get; set; }

    /// <summary>
    /// Gets or sets whether this person's Discovery/Trending rows show on
    /// their Home screen (the app's own "Show Discovery Rows" toggle)
    /// - admin-default per user, same
    /// tier as every other synced field, still overridable by the user
    /// themselves in the app. Only meaningful once this mapping actually
    /// connects them to Seerr; defaults true (matches the app's own
    /// existing default) so admins who never touch this field see no
    /// behavior change.
    /// </summary>
    public bool ShowTrending { get; set; } = true;
}

/// <summary>
/// One Jellyfin user's admin-set override for their own main nav tab order -
/// absent from <see cref="PluginConfiguration.UserNavTabOrders"/> means "no
/// override, use the shared <see cref="PluginConfiguration.MainNavTabOrder"/>
/// default," same absent-means-default convention as every other per-user
/// list here.
/// </summary>
public class UserNavTabOrder
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's own nav tab order override, same
    /// comma-joined shape as <see cref="PluginConfiguration.MainNavTabOrder"/>.
    /// </summary>
    public string NavTabOrder { get; set; } = string.Empty;
}

/// <summary>
/// One Jellyfin user's admin-set override for their own Home row order/
/// visibility - absent from <see cref="PluginConfiguration.UserHomeRowOrders"/>
/// means "no override, use the shared <see cref="PluginConfiguration.HomeRowOrder"/>/
/// <see cref="PluginConfiguration.HomeHiddenRows"/> defaults," same reasoning as
/// <see cref="UserNavTabOrder"/>.
/// </summary>
public class UserHomeRowOrder
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's own Home row order override, same
    /// comma-joined bare-row-id shape as <see cref="PluginConfiguration.HomeRowOrder"/>.
    /// </summary>
    public string HomeRowOrder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's own hidden-rows override, same shape as
    /// <see cref="PluginConfiguration.HomeHiddenRows"/>.
    /// </summary>
    public string HomeHiddenRows { get; set; } = string.Empty;
}

/// <summary>
/// One Jellyfin user's admin-set override for their own library-detail-screen
/// tab order/visibility (Recommended/Browse/Genres/Collections/Playlists) -
/// absent from <see cref="PluginConfiguration.UserLibraryTabOrders"/> means
/// "no override, use the shared <see cref="PluginConfiguration.LibraryTabOrder"/>/
/// <see cref="PluginConfiguration.LibraryHiddenTabs"/> defaults." A
/// per-library override already exists app-side (set directly in the app,
/// never synced) and wins over this when set - see the app's own
/// <c>resolveLibraryTabOrder</c> for the full precedence.
/// Same reasoning/tier as <see cref="UserHomeRowOrder"/>.
/// </summary>
public class UserLibraryTabOrder
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's own library-tab order override, same
    /// comma-joined shape as <see cref="PluginConfiguration.LibraryTabOrder"/>.
    /// </summary>
    public string LibraryTabOrder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's own hidden-library-tabs override, same shape
    /// as <see cref="PluginConfiguration.LibraryHiddenTabs"/>.
    /// </summary>
    public string LibraryHiddenTabs { get; set; } = string.Empty;
}

/// <summary>
/// One Jellyfin user's admin-set override for their own Content-tab
/// defaults - absent from
/// <see cref="PluginConfiguration.UserContentDefaultsOverrides"/> means "no
/// override, use the shared defaults." Bundles all three fields into one
/// entity, same reasoning as <see cref="UserAutoSkipSettings"/> below.
/// </summary>
public class UserContentDefaults
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user sees Live TV's "Favorites" filter
    /// applied by default; null follows the server setting.
    /// </summary>
    public bool? LiveTvDefaultFavorites { get; set; }

    /// <summary>
    /// Gets or sets whether this user has spoiler-hiding turned on; null
    /// follows the server setting.
    /// </summary>
    public bool? HideSpoilers { get; set; }

    /// <summary>
    /// Gets or sets what tapping an episode card does for this user - "play"
    /// or "details" (matches the app's own EpisodeAction enum names exactly).
    /// </summary>
    public string EpisodeAction { get; set; } = "play";

    /// <summary>
    /// Gets or sets this user's Discovery UK rating cap (U/PG/12A/15/18, movies and TV; older US values still accepted). Empty falls back to the server default.
    /// </summary>
    public string DiscoveryMaxMovieCertification { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's excluded Discovery genres as comma-separated TMDB genre ids. Empty falls back to the server default.
    /// </summary>
    public string DiscoveryExcludedGenres { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's Streaming Platforms watch region (ISO country code, e.g. GB). Empty falls back to the server default.
    /// </summary>
    public string DiscoveryWatchRegion { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's Streaming Platforms picks as comma-separated TMDB provider ids. Empty falls back to the server default.
    /// </summary>
    public string DiscoveryStreamingPlatforms { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user may replace a stream-only title with a local copy: "allow", "deny", or empty for the server default.
    /// </summary>
    public string StreamReplaceOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user may start a library scan from the app: "allow", "deny", or empty for the server default.
    /// </summary>
    public string LibraryRefreshOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user may use "Remove all accounts and profiles from this device" in the app: "allow", "deny", or empty for the server default.
    /// </summary>
    public string RemoveAllAccountsOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which profiles this user may manage in the app: "none", "own", "all", or empty for the server default.
    /// </summary>
    public string ProfileManagementOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the app's normal request button for this user; empty uses the server one.
    /// </summary>
    public string RequestLabelOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the app's second (4K) request button for this user; empty uses the server one.
    /// </summary>
    public string Request4kLabelOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether Seerr's trending titles join the home hero carousel for this user: "on", "off", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string SeerrInHeroOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app shows request notifications for this user: "on", "off", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string RequestNotificationsOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the update channel for this user (app Settings, Updates): "stable", "beta", "prerelease", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string UpdateChannelOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app checks for updates on startup for this user: "on", "off", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string AutoCheckUpdatesOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets when the app shows Jellyfin pictures in place of Scrob ones for this user: "off", "missing" (only where Scrob has none), "always", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string JellyfinPicturesForScrobOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how much a focused poster grows on TV and desktop for this user: "off", "small", "medium", "large", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string FocusPopOutOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether focused cards glow on TV and desktop for this user: "on", "off", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string FocusGlowOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether content pages keep the navigation on phones and tablets for this user: "on", "off", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string KeepNavMobileOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether content pages keep the navigation on TVs for this user: "on", "off", "user", or empty for the server setting.
    /// </summary>
    public string KeepNavTvOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether content pages keep the navigation on desktops for this user: "on", "off", "user", or empty for the server setting.
    /// </summary>
    public string KeepNavDesktopOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which rows the empty Search page shows for this user: "both", "library", "trending", "none", "user" (the person chooses in the app), or empty for the server setting.
    /// </summary>
    public string SearchRowsOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app keeps this user's recent searches: "on", "off", "user", or empty for the server setting.
    /// </summary>
    public string RecentSearchesOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on phones and tablets for this user: "on", "off", or empty for the server setting.
    /// </summary>
    public string DownloadsMobileOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on TVs for this user: "on", "off", or empty for the server setting.
    /// </summary>
    public string DownloadsTvOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on desktops for this user: "on", "off", or empty for the server setting.
    /// </summary>
    public string DownloadsDesktopOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user may use "Fix this version": "allow", "deny", or empty for the server default.
    /// </summary>
    public string FixVersionOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user's Discovery restrictions (rating cap + excluded genres) are applied: "on", "off", or empty for the server default.
    /// </summary>
    public string DiscoveryRestrictionsOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets where this user's watched titles are hidden: "off", "library", "discovery", "both", or empty for the server default.
    /// </summary>
    public string HideWatchedScopeOverride { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user's "Not interested" titles are hidden everywhere, Search included: "on", "off", or empty for the server default.
    /// </summary>
    public string HideNotInterestedEverywhereOverride { get; set; } = string.Empty;
}

/// <summary>
/// One user's seasonal content settings, on the admin
/// page's Appearance tab under Seasonal content. Each switch is "on", "off",
/// or empty for the server default; a season not listed in
/// <see cref="SeasonOverrides"/> follows the server entirely.
/// </summary>
public class UserSeasonalSettings
{
    /// <summary>Gets or sets the Jellyfin user id.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the user's name, for the admin page only.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the Seasonal rows switch.</summary>
    public string SeasonalRowsOverride { get; set; } = string.Empty;

    /// <summary>Gets or sets the Seasonal rows to request switch.</summary>
    public string SeasonalRequestRowsOverride { get; set; } = string.Empty;

    /// <summary>Gets or sets the Seasonal effects switch.</summary>
    public string SeasonalEffectsOverride { get; set; } = string.Empty;

    /// <summary>Gets or sets the per-season overrides.</summary>
    public List<UserSeasonOverride> SeasonOverrides { get; set; } = new();
}

/// <summary>
/// One season of the server's seasonal content:
/// Home rows "Halloween in your library" / "to request",
/// Discovery rails and a seasonal effect while today falls between its
/// dates. Dates are day + month, repeating every year; an end before the
/// start wraps over New Year.
/// </summary>
public class SeasonEntry
{
    /// <summary>
    /// The season keys the app knows - the admin picks from these in a
    /// dropdown of the basic UK seasons.
    /// </summary>
    public static readonly string[] Keys = ["newyear", "valentines", "easter", "summer", "halloween", "bonfire", "christmas"];

    /// <summary>
    /// Gets or sets the season key, one of <see cref="Keys"/>.
    /// </summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the season is on for the server.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the start month (1-12).</summary>
    public int StartMonth { get; set; }

    /// <summary>Gets or sets the start day of the month.</summary>
    public int StartDay { get; set; }

    /// <summary>Gets or sets the end month (1-12).</summary>
    public int EndMonth { get; set; }

    /// <summary>Gets or sets the end day of the month (inclusive).</summary>
    public int EndDay { get; set; }

    /// <summary>
    /// The first-install seasons: Halloween 1-31 Oct and
    /// Christmas 1-26 Dec, both on.
    /// </summary>
    /// <returns>A fresh default list.</returns>
    public static List<SeasonEntry> Defaults() =>
    [
        new SeasonEntry { Season = "halloween", Enabled = true, StartMonth = 10, StartDay = 1, EndMonth = 10, EndDay = 31 },
        new SeasonEntry { Season = "christmas", Enabled = true, StartMonth = 12, StartDay = 1, EndMonth = 12, EndDay = 26 },
    ];
}

/// <summary>
/// One user's override for one season: on, off or the
/// server's choice, and optionally their own dates (all four set, or
/// none = the server's dates).
/// </summary>
public class UserSeasonOverride
{
    /// <summary>Gets or sets the season key, one of <see cref="SeasonEntry.Keys"/>.</summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>Gets or sets "on", "off", or empty for the server default.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>Gets or sets the user's own start month, 0 = server dates.</summary>
    public int StartMonth { get; set; }

    /// <summary>Gets or sets the user's own start day, 0 = server dates.</summary>
    public int StartDay { get; set; }

    /// <summary>Gets or sets the user's own end month, 0 = server dates.</summary>
    public int EndMonth { get; set; }

    /// <summary>Gets or sets the user's own end day, 0 = server dates.</summary>
    public int EndDay { get; set; }

    /// <summary>Gets a value indicating whether this override carries its own dates.</summary>
    public bool HasOwnDates => StartMonth is >= 1 and <= 12 && EndMonth is >= 1 and <= 12 && StartDay >= 1 && EndDay >= 1;
}

/// <summary>
/// One Jellyfin user's admin-set override for their own Comments-tab
/// settings (Trakt/TMDB/scrob comment visibility, scrob recommendations,
/// scrob friends' ratings) - absent from
/// <see cref="PluginConfiguration.UserCommentsSettingsOverrides"/> means "no
/// override, use the shared defaults." Bundles all five fields into one
/// entity, same reasoning as <see cref="UserAutoSkipSettings"/> below - all
/// five default off in the app already (deliberately opt-in, not a
/// surprise new feed appearing on connect), so a not-yet-configured plugin
/// changes nothing.
/// </summary>
public class UserCommentsSettings
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user sees Trakt comments.
    /// </summary>
    public bool ShowTraktComments { get; set; }

    /// <summary>
    /// Gets or sets whether this user sees TMDB comments.
    /// </summary>
    public bool ShowTmdbComments { get; set; }

    /// <summary>
    /// Gets or sets whether this user sees Scrob comments.
    /// </summary>
    public bool ShowScrobComments { get; set; }

    /// <summary>
    /// Gets or sets whether this user sees the Scrob Recommendations row.
    /// </summary>
    public bool ShowScrobRecommendations { get; set; }

    /// <summary>
    /// Gets or sets whether this user sees friends' Scrob ratings.
    /// </summary>
    public bool ShowScrobFriendsRatings { get; set; }
}

/// <summary>
/// One Jellyfin user's admin-set override for their own auto-skip
/// intro/credits settings - absent from
/// <see cref="PluginConfiguration.UserAutoSkipSettingsOverrides"/> means "no
/// override, use the shared defaults." Unlike splash/nav/home (one setting
/// or one tightly-paired group each), this bundles all six auto-skip
/// fields into a single per-user entity rather than six separate override
/// lists - someone on the server wanting to change this almost always wants
/// to change it as one unit, not toggle-by-toggle, same reasoning
/// <see cref="UserSplashSettings"/> already applied at a smaller scale.
/// </summary>
public class UserAutoSkipSettings
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user auto-skips intros.
    /// </summary>
    public bool AutoSkipIntro { get; set; }

    /// <summary>
    /// Gets or sets whether this user auto-skips credits.
    /// </summary>
    public bool AutoSkipCredits { get; set; }

    /// <summary>
    /// Gets or sets whether this user falls back to pattern-matching the
    /// item name when the server has no real intro/credits marker data.
    /// </summary>
    public bool ForceSkipMarkerFallback { get; set; }

    /// <summary>
    /// Gets or sets how many seconds this user waits before an auto-skip
    /// fires, giving them a window to cancel it.
    /// </summary>
    public int AutoSkipDelay { get; set; } = 5;

    /// <summary>
    /// Gets or sets this user's own intro-detection regex pattern.
    /// </summary>
    public string IntroPattern { get; set; } = PluginConfiguration.DefaultIntroPattern;

    /// <summary>
    /// Gets or sets this user's own credits-detection regex pattern.
    /// </summary>
    public string CreditsPattern { get; set; } = PluginConfiguration.DefaultCreditsPattern;
}

/// <summary>
/// One Jellyfin user's admin-set override for whether the Trakt row shows
/// in the app's Trackers hub - absent from
/// <see cref="PluginConfiguration.UserTraktVisibilityOverrides"/> means "no
/// override, use the shared <see cref="PluginConfiguration.ShowTraktIntegration"/>
/// default" (fewer settings for people on the server who have no use for
/// Trakt/Simkl), same
/// pattern as <see cref="UserNavTabOrder"/> - the app still lets the user
/// turn this back on for themselves (via its own "Managed by Plugin"
/// override screen), this only sets the default.
/// </summary>
public class UserTraktVisibility
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the Trakt row shows in this user's Trackers hub.
    /// </summary>
    public bool ShowTraktIntegration { get; set; } = true;
}

/// <summary>
/// What one tracker (scrob, Trakt, Simkl, or any later one, by its app-side
/// service name) does for a user - the app's tracker framework
/// capability toggles. Every tracker has the same set; one the app doesn't
/// support for a given tracker is simply ignored there. Only trackers listed
/// are managed: an empty list (the default) leaves every user's own app
/// settings alone ("no defaults - set by hand or by the plugin").
/// </summary>
public class TrackerCapabilitySettings
{
    /// <summary>
    /// Gets or sets the app-side service name ("scrob", "trakt", "simkl").
    /// </summary>
    public string Service { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether playback is scrobbled live to this tracker.
    /// </summary>
    public bool Scrobble { get; set; }

    /// <summary>
    /// Gets or sets which Mark as Watched/Unwatched reach this tracker:
    /// "off", "library", "discovery" or "both".
    /// </summary>
    public string WatchScope { get; set; } = "off";

    /// <summary>
    /// Gets or sets whether this tracker gets a row in the rating sheet.
    /// </summary>
    public bool Rate { get; set; }

    /// <summary>
    /// Gets or sets whether this tracker's comments show on detail pages.
    /// </summary>
    public bool ReadComments { get; set; }

    /// <summary>
    /// Gets or sets whether new comments are posted to this tracker too.
    /// </summary>
    public bool WriteComments { get; set; }
}

/// <summary>
/// One Jellyfin user's tracker capability overrides - a tracker listed here
/// replaces the server entry for that same tracker
/// (<see cref="PluginConfiguration.TrackerCapabilityDefaults"/>); trackers
/// not listed fall back to it.
/// </summary>
public class UserTrackerCapabilities
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this user's own per-tracker settings.
    /// </summary>
    public List<TrackerCapabilitySettings> Trackers { get; set; } = new();
}

/// <summary>
/// Same as <see cref="UserTraktVisibility"/>, for the Simkl row instead -
/// see that class's own doc comment for the full reasoning.
/// </summary>
public class UserSimklVisibility
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the Simkl row shows in this user's Trackers hub.
    /// </summary>
    public bool ShowSimklIntegration { get; set; } = true;
}

/// <summary>
/// One user's default tracker: a service
/// name, or "choose" to let them pick in the app whatever the server
/// default says.
/// </summary>
public class UserDefaultTracker
{
    /// <summary>Gets or sets the Jellyfin user id this override belongs to.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the display name shown on the admin config page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the tracker's service name, or "choose".</summary>
    public string DefaultTracker { get; set; } = string.Empty;
}

/// <summary>
/// One user's titles per row: 5-30, or 0 to
/// use the server default.
/// </summary>
public class UserRowItemLimit
{
    /// <summary>Gets or sets the Jellyfin user id this override belongs to.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the display name shown on the admin config page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the titles per row, or 0 for the server default.</summary>
    public int RowItemLimit { get; set; }
}

/// <summary>
/// One user's navigation style: faded, solid
/// or empty to use the server default.
/// </summary>
public class UserNavigationStyle
{
    /// <summary>Gets or sets the Jellyfin user id this override belongs to.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the display name shown on the admin config page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the style (faded or solid), or empty for the server default.</summary>
    public string NavigationStyle { get; set; } = string.Empty;
}

/// <summary>
/// One user's Companion Remote setting: "on", "off"
/// or empty to use the server default.
/// </summary>
public class UserCompanionRemote
{
    /// <summary>Gets or sets the Jellyfin user id this override belongs to.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the display name shown on the admin config page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets "on", "off", or empty for the server default.</summary>
    public string ShowCompanionRemote { get; set; } = string.Empty;
}

/// <summary>
/// One user's receiving setting for Send to and the remote: "on", "off"
/// or empty to use the server default.
/// </summary>
public class UserCompanionRemoteHost
{
    /// <summary>Gets or sets the Jellyfin user id this override belongs to.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the display name shown on the admin config page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets "on", "off", or empty for the server default.</summary>
    public string CompanionRemoteHost { get; set; } = string.Empty;
}

/// <summary>
/// One user's "Locked by admin" override.
/// </summary>
public class UserAdminLock
{
    /// <summary>Gets or sets the Jellyfin user id this override belongs to.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the display name shown on the admin config page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether everything the plugin manages is locked for this user.</summary>
    public bool Locked { get; set; }
}

/// <summary>
/// One Jellyfin user's admin-set override for their own splash screen
/// settings - absent from <see cref="PluginConfiguration.UserSplashSettings"/>
/// means "no override, use the shared <see cref="PluginConfiguration.SplashScreenEnabled"/>/
/// <see cref="PluginConfiguration.SplashScreenDurationSeconds"/> defaults."
/// Scoped , same reasoning as
/// <see cref="UserNavTabOrder"/>.
/// </summary>
public class UserSplashSettings
{
    /// <summary>
    /// Gets or sets the Jellyfin user id this override belongs to.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the display name shown on the admin config page - same
    /// purpose as <see cref="UserScrobKey.UserName"/>.
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether this user's own splash screen shows on startup.
    /// </summary>
    public bool SplashScreenEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets this user's own splash screen duration, in seconds.
    /// </summary>
    public int SplashScreenDurationSeconds { get; set; } = 2;
}

/// <summary>
/// Plugin configuration: a shared TMDB API key (one value for the whole
/// server), a shared Seerr base URL + admin API key, plus per-user lists of
/// scrob API keys and Seerr user-id mappings. All entered and managed
/// entirely from this plugin's own admin page - the Scrunchee app only ever
/// reads them.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Default intro-detection regex - copied verbatim from the app's own
    /// SettingsService.defaultIntroPattern (lib/services/settings_service.dart)
    /// so a not-yet-configured plugin still matches what the app itself
    /// would use.
    /// </summary>
    public const string DefaultIntroPattern = @"(?:^|\b)(?:intro(?:duction)?|opening)(?:\b|$)|^op(?:\s?\d+)?$";

    /// <summary>
    /// Default credits-detection regex - copied verbatim from the app's own
    /// SettingsService.defaultCreditsPattern, same reasoning as
    /// <see cref="DefaultIntroPattern"/>.
    /// </summary>
    public const string DefaultCreditsPattern = @"(?:^|\b)(?:outro|closing|credits?|ending)(?:\b|$)|^ed(?:\s?\d+)?$";

    /// <summary>
    /// Gets or sets the shared TMDB API key, the same value every user gets
    /// back - TMDB has no per-user concept in Scrunchee today.
    /// </summary>
    [WriteOnly]
    public string TmdbApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server's Send to and Remote secret (base64, 32 random
    /// bytes). Created when the plugin first loads; each user's key is derived
    /// from it (<see cref="Api.CompanionRemoteKeys"/>). Never sent to the app, nor to the
    /// settings page.
    /// </summary>
    [ServerOwned]
    public string CompanionRemoteSecret { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the client ID of the Trakt app (registered at
    /// trakt.tv/oauth/applications) that the Scrunchee app signs in to Trakt
    /// with. Shared by the server. The app has no built-in value,
    /// so without this - or a value entered in the app -
    /// Trakt sign-in is unavailable.
    /// </summary>
    public string TraktClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the client secret of the same Trakt app. A real
    /// credential, stored in plain text in the plugin's configuration like
    /// the other keys (see README) and, once synced, readable on the app
    /// device - the same exposure it had when it was built into the app.
    /// </summary>
    [WriteOnly]
    public string TraktClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the client ID of the Simkl app (registered at
    /// simkl.com/settings/developer) that the Scrunchee app signs in to Simkl
    /// with. Shared by the server; see <see cref="TraktClientId"/>.
    /// </summary>
    public string SimklClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether media source badges (a poster/thumbnail overlay
    /// showing whether an item is streaming-only or has a local copy
    /// downloaded) are shown at all - shared across the server, same as
    /// TMDB. Defaults false: moved out of the app's own per-device settings
    /// -
    /// without this plugin configured, there's no shared tag scheme to
    /// match against, so badges default off rather than showing anything
    /// unconfigured/wrong.
    /// </summary>
    public bool ShowMediaSourceBadges { get; set; }

    /// <summary>
    /// Gets or sets which corner/edge of the poster the badge renders in -
    /// one of "topLeft", "topRight", "middleLeft", "middleRight",
    /// "bottomLeft", "bottomRight" (matches the app's own
    /// MediaSourceBadgePosition enum names exactly). Shared across the
    /// server.
    /// </summary>
    public string MediaSourceBadgePosition { get; set; } = "topLeft";

    /// <summary>
    /// Gets or sets the Jellyfin tag/Plex label that means "this item is
    /// streaming-only, no local copy". Shared across the server.
    /// </summary>
    public string BadgeStreamingLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Jellyfin tag/Plex label that means "this item has a
    /// local copy downloaded". Shared across the server.
    /// </summary>
    public string LocalCopyLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the shared scrob base URL, e.g. http://scrob.example.com:7330.
    /// One shared instance per server, same as TMDB - not per-user (each
    /// user still has their own <see cref="UserScrobKey.ScrobApiKey"/>).
    /// Without this, the Scrunchee app has no way to know where the
    /// server's scrob instance actually is, even once a per-user API key
    /// is set - comments/ratings/recommendations all silently no-op with no
    /// base URL configured.
    /// </summary>
    public string ScrobBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Seerr/Jellyseerr base URL, e.g. http://seerr.example.com:5055.
    /// One shared instance per server, same as TMDB - not per-user.
    /// </summary>
    public string SeerrBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Seerr/Jellyseerr admin API key (Settings &gt; General
    /// &gt; API Key on the Seerr server itself). This is a genuine
    /// full-admin credential - combined with an <c>X-Api-User</c> header it
    /// can act as any Seerr user, not just read data - so unlike the scrob
    /// key (per-user, narrow scope) this one carries real blast radius if
    /// extracted from a device. Accepted as a deliberate tradeoff for a
    /// single-server, self-administered setup (see /D1).
    /// </summary>
    [WriteOnly]
    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Forgejo base URL used for the Scrunchee app's
    /// Beta/Prerelease update channels, e.g. https://git.example.com. One
    /// shared instance per server, same as TMDB/Seerr - not per-user.
    /// Replaces the app's previous approach of hardcoding this value into
    /// source - a real, working Forgejo PAT no longer needs
    /// to ship live inside every distributed build.
    /// </summary>
    public string ForgejoBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Forgejo Personal Access Token used for the same
    /// update checks and the app's log uploads. It stays on the server: the
    /// app reaches Forgejo through <see cref="Api.ForgejoProxyController"/>,
    /// which only reaches the Scrunchee repository.
    /// </summary>
    [WriteOnly]
    public string ForgejoApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the size, in MB, of the disk cache shared by every
    /// device (<see cref="Api.ServiceCache"/>): TMDB pictures and answers,
    /// and Forgejo release lists and update files. When it is full, what was
    /// used longest ago is removed first. 0 turns the cache off, and the app
    /// then loads TMDB pictures straight from TMDB.
    /// </summary>
    public int CacheMaxSizeMb { get; set; } = 2048;

    /// <summary>
    /// Gets or sets the size, in KB, each TMDB picture in the shared cache is
    /// shrunk toward, the same way the NFO Manager shrinks artwork (lower
    /// quality first, then smaller width). Small pictures already under it
    /// are left alone. 0 keeps pictures as TMDB sends them.
    /// </summary>
    public int CacheImageTargetKb { get; set; } = 100;

    /// <summary>
    /// Gets or sets where the app's Beta (minor releases) channel reads from:
    /// "github" (the public Scrunchee repository), "forgejo" (the Forgejo
    /// server above) or empty, which leaves it to each app's own setting
    /// (GitHub by default). The Pre-release channel always reads Forgejo.
    /// Server-wide.
    /// </summary>
    public string BetaSource { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Jellyfin users allowed the app's Pre-release update
    /// channel. Everyone gets Stable and Beta; only
    /// these users see Pre-release.
    /// </summary>
    public List<Guid> PrereleaseUserIds { get; set; } = new();

    /// <summary>
    /// Gets or sets the Jellyfin users who may cancel and refresh other people's Seerr requests
    /// from the app even though they are not administrators. Administrators always can.
    /// </summary>
    public List<Guid> RequestManagerUserIds { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the Scrunchee app's splash screen animation
    /// shows on startup. Shared/admin-default across the server, same
    /// tier as <see cref="ShowMediaSourceBadges"/> - a user can still
    /// override this for themselves in the app, which stops future syncs
    /// from touching their local value (see the app's
    /// <c>scrunchFieldOverridesForProfile</c>).
    /// </summary>
    public bool SplashScreenEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets how long the splash screen shows, in seconds. Only
    /// meaningful when <see cref="SplashScreenEnabled"/> is true.
    /// </summary>
    public int SplashScreenDurationSeconds { get; set; } = 2;

    /// <summary>
    /// Gets or sets the default order of the app's freely-reorderable main
    /// navigation tabs - a comma-joined list of tab ids (Libraries, Live TV,
    /// Discovery, Search, Downloads; matches the app's own
    /// <c>NavigationTabId</c> enum names exactly). Shared/admin-default
    /// across the server, same tier as <see cref="SplashScreenEnabled"/>
    /// - a user can still reorder tabs for themselves in the app, which
    /// stops future syncs from touching their local order.
    /// </summary>
    public string MainNavTabOrder { get; set; } = "libraries,liveTv,discovery,social,search,downloads";

    /// <summary>
    /// Gets or sets the default order of Home's rows, as a comma-joined list
    /// of bare row ids (see <see cref="Api.HomeRowAdminController"/>'s own
    /// doc for the id scheme and its scope boundary). Empty means the admin
    /// hasn't set a default. Shared/admin-default across the server, same
    /// tier as <see cref="SplashScreenEnabled"/>/<see cref="MainNavTabOrder"/>.
    /// </summary>
    public string HomeRowOrder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which Home rows are hidden by default, same id scheme
    /// and comma-joined shape as <see cref="HomeRowOrder"/>.
    /// </summary>
    public string HomeHiddenRows { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the default order of a library's own detail-screen tabs
    /// (Recommended/Browse/Genres/Collections/Playlists - matches the app's
    /// own <c>LibraryTabType</c> enum names exactly). Empty means the admin
    /// hasn't set a default. Shared/admin-default across the server, same
    /// tier as <see cref="MainNavTabOrder"/>/<see cref="HomeRowOrder"/>. The
    /// app's own per-library override (set directly in the app, never
    /// synced) wins over this when set.
    /// </summary>
    public string LibraryTabOrder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets which library tabs are hidden by default, same id scheme
    /// and comma-joined shape as <see cref="LibraryTabOrder"/>. Only
    /// genres/collections/playlists are meaningfully hideable (Recommended/
    /// Browse always show in the app, matching its own existing master
    /// switches) - hiding them here is a no-op, not an error.
    /// </summary>
    public string LibraryHiddenTabs { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the per-user scrob API keys.
    /// </summary>
    public List<UserScrobKey> UserScrobKeys { get; set; } = new();

    /// <summary>
    /// Gets or sets the per-user Jellyfin-to-Seerr id mappings - see
    /// <see cref="UserSeerrLink"/>.
    /// </summary>
    public List<UserSeerrLink> UserSeerrLinks { get; set; } = new();

    /// <summary>
    /// Gets or sets the per-user collection-rows preferences - see
    /// <see cref="UserShowCollectionRows"/>.
    /// </summary>
    public List<UserShowCollectionRows> UserShowCollectionRowsPrefs { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user nav tab order overrides - see
    /// <see cref="UserNavTabOrder"/>. A user with no entry here gets
    /// <see cref="MainNavTabOrder"/> instead.
    /// </summary>
    public List<UserNavTabOrder> UserNavTabOrders { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user Home row order overrides - see
    /// <see cref="UserHomeRowOrder"/>. A user with no entry here gets
    /// <see cref="HomeRowOrder"/>/<see cref="HomeHiddenRows"/> instead.
    /// </summary>
    public List<UserHomeRowOrder> UserHomeRowOrders { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user library-tab order/visibility overrides - see
    /// <see cref="UserLibraryTabOrder"/>. A user with no entry here gets
    /// <see cref="LibraryTabOrder"/>/<see cref="LibraryHiddenTabs"/> instead.
    /// </summary>
    public List<UserLibraryTabOrder> UserLibraryTabOrders { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user splash screen overrides - see
    /// <see cref="UserSplashSettings"/>. A user with no entry here gets
    /// <see cref="SplashScreenEnabled"/>/<see cref="SplashScreenDurationSeconds"/>
    /// instead. Named <c>UserSplashSettingsOverrides</c>, not
    /// <c>UserSplashSettings</c>, to avoid a property sharing its own
    /// element type's name.
    /// </summary>
    public List<UserSplashSettings> UserSplashSettingsOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets the server default for "Locked by admin" (app Feature
    /// 42 / ): when on, the app shows everything this plugin
    /// manages read-only, with no way to switch it back to manual, and
    /// ignores (without deleting) the user's own manual overrides. Off by
    /// default.
    /// </summary>
    public bool LockedByAdmin { get; set; }

    /// <summary>
    /// Gets or sets per-user "Locked by admin" overrides - see
    /// <see cref="UserAdminLock"/>; a user with no entry gets <see cref="LockedByAdmin"/>.
    /// </summary>
    public List<UserAdminLock> UserAdminLocks { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the Trakt row shows in the Trackers hub by
    /// default, for every user without their own override below. True
    /// (shown) by default, matching the app's own existing behavior.
    /// </summary>
    public bool ShowTraktIntegration { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the Simkl row shows in the Trackers hub by
    /// default, for every user without their own override below. True
    /// (shown) by default, matching the app's own existing behavior.
    /// </summary>
    public bool ShowSimklIntegration { get; set; } = true;

    /// <summary>
    /// Gets or sets per-user Trakt-row-visibility overrides - see
    /// <see cref="UserTraktVisibility"/>. A user with no entry here gets
    /// <see cref="ShowTraktIntegration"/> instead.
    /// </summary>
    public List<UserTraktVisibility> UserTraktVisibilityOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user Simkl-row-visibility overrides - see
    /// <see cref="UserSimklVisibility"/>. A user with no entry here gets
    /// <see cref="ShowSimklIntegration"/> instead.
    /// </summary>
    public List<UserSimklVisibility> UserSimklVisibilityOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets the server tracker capability settings, one entry per
    /// managed tracker - see <see cref="TrackerCapabilitySettings"/>. Empty
    /// by default: nothing managed until the admin adds a tracker.
    /// </summary>
    public List<TrackerCapabilitySettings> TrackerCapabilityDefaults { get; set; } = new();

    /// <summary>
    /// Gets or sets the server default tracker:
    /// the tracker ("scrob", "trakt", "simkl", or a later
    /// one) Discovery reads watched titles back from, instead of keeping its
    /// own marked-watched list. Empty = each user chooses in the app.
    /// </summary>
    public string DefaultTracker { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets per-user default trackers - see <see cref="UserDefaultTracker"/>.
    /// </summary>
    public List<UserDefaultTracker> UserDefaultTrackers { get; set; } = new();

    /// <summary>
    /// Gets or sets the server titles per row:
    /// how many titles every row in the app shows before its
    /// View All card, 5-30 in steps of 5. 0 = each user chooses in the app.
    /// </summary>
    public int RowItemLimit { get; set; }

    /// <summary>
    /// Gets or sets per-user titles per row - see <see cref="UserRowItemLimit"/>.
    /// </summary>
    public List<UserRowItemLimit> UserRowItemLimits { get; set; } = new();

    /// <summary>
    /// Gets or sets the server navigation style:
    /// how the desktop/TV sidebar looks - faded (transparent,
    /// as on TV) or solid. Empty = each user chooses in the app.
    /// </summary>
    public string NavigationStyle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the app shows its on-screen clock on TV (app
    /// in the top bar of each screen): "on", "off", or empty to leave it to each user.
    /// Server-wide - there is no per-user override.
    /// </summary>
    public string ClockEnabled { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the clock's time format: "12", "24",
    /// or empty to leave it to each user. Server-wide.
    /// </summary>
    public string ClockFormat { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets per-user navigation styles - see <see cref="UserNavigationStyle"/>.
    /// </summary>
    public List<UserNavigationStyle> UserNavigationStyles { get; set; } = new();

    /// <summary>
    /// Gets or sets the server default for showing the app's Companion
    /// Remote: "on", "off", or empty to leave it to each user
    /// (off by default in the app).
    /// </summary>
    public string ShowCompanionRemote { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets per-user Companion Remote overrides - see <see cref="UserCompanionRemote"/>.
    /// </summary>
    public List<UserCompanionRemote> UserCompanionRemotes { get; set; } = new();

    /// <summary>
    /// Gets or sets whether the app's TV and desktop devices receive Send to and
    /// remote control: "on", "off", or empty to leave it to
    /// each device (on by default on desktop and TV).
    /// </summary>
    public string CompanionRemoteHost { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets per-user receiving overrides - see <see cref="UserCompanionRemoteHost"/>.
    /// </summary>
    public List<UserCompanionRemoteHost> UserCompanionRemoteHosts { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user tracker capability overrides - see
    /// <see cref="UserTrackerCapabilities"/>.
    /// </summary>
    public List<UserTrackerCapabilities> UserTrackerCapabilityOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets whether auto-skip-intro is on by default for a user
    /// with no override below. Off by default, matching the app's own
    /// existing default.
    /// </summary>
    public bool AutoSkipIntro { get; set; }

    /// <summary>
    /// Gets or sets whether auto-skip-credits is on by default. Off by
    /// default, matching the app's own existing default.
    /// </summary>
    public bool AutoSkipCredits { get; set; }

    /// <summary>
    /// Gets or sets whether the pattern-matching fallback is on by default
    /// when the server has no real marker data. Off by default, matching
    /// the app's own existing default.
    /// </summary>
    public bool ForceSkipMarkerFallback { get; set; }

    /// <summary>
    /// Gets or sets the default auto-skip delay, in seconds.
    /// </summary>
    public int AutoSkipDelay { get; set; } = 5;

    /// <summary>
    /// Gets or sets the default intro-detection regex.
    /// </summary>
    public string IntroPattern { get; set; } = DefaultIntroPattern;

    /// <summary>
    /// Gets or sets the default credits-detection regex.
    /// </summary>
    public string CreditsPattern { get; set; } = DefaultCreditsPattern;

    /// <summary>
    /// Gets or sets per-user auto-skip overrides - see
    /// <see cref="UserAutoSkipSettings"/>. A user with no entry here gets
    /// the six shared defaults above instead.
    /// </summary>
    public List<UserAutoSkipSettings> UserAutoSkipSettingsOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets whether Live TV's "Favorites" filter is applied by
    /// default. Off by default, matching the app's own existing default.
    /// </summary>
    public bool LiveTvDefaultFavorites { get; set; }

    /// <summary>
    /// Gets or sets whether spoiler-hiding is on by default. Off by
    /// default, matching the app's own existing default.
    /// </summary>
    public bool HideSpoilers { get; set; }

    /// <summary>
    /// Gets or sets the default episode-card tap action - "play" or
    /// "details".
    /// </summary>
    public string EpisodeAction { get; set; } = "play";

    /// <summary>
    /// Gets or sets the server Discovery UK rating cap (U/PG/12A/15/18, movies and TV; older US values still accepted); empty means no cap.
    /// </summary>
    public string DiscoveryMaxMovieCertification { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server's excluded Discovery genres as comma-separated TMDB genre ids; empty means none.
    /// </summary>
    public string DiscoveryExcludedGenres { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server Streaming Platforms watch region (ISO country code); the app treats empty as GB.
    /// </summary>
    public string DiscoveryWatchRegion { get; set; } = "GB";

    /// <summary>
    /// Gets or sets the server's Streaming Platforms picks as comma-separated TMDB provider ids; empty shows every platform.
    /// </summary>
    public string DiscoveryStreamingPlatforms { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server default for whether users may replace a stream-only title with a local copy: removes the stream copy via Seerr's admin key, then requests a download. Off by default.
    /// </summary>
    public bool AllowStreamReplace { get; set; }

    /// <summary>
    /// Gets or sets the server default for whether non-admin users may start a library scan from the app - Jellyfin's own "Scan Media Library" task, with cooldowns. Admins always can. Off by default.
    /// </summary>
    public bool AllowLibraryRefresh { get; set; }

    /// <summary>
    /// Gets or sets the server default for whether users may use "Remove all accounts and profiles from this device" in the app - the wipe of every profile, connection and saved setting on that device. Admins always can. On by default, so nothing changes until it is switched off or denied for a user.
    /// </summary>
    public bool AllowRemoveAllAccounts { get; set; } = true;

    /// <summary>
    /// Gets or sets the server default for which profiles a user may manage in the app: "none" (switch only), "own" (the profile they are signed in as: picture, PIN, servers, sign out) or "all". Admins can always manage all. "all" by default, so nothing changes until it is lowered.
    /// </summary>
    public string ProfileManagement { get; set; } = "all";

    /// <summary>
    /// Gets or sets the server name of the app's normal request button, for example "Download". Empty keeps the app's own wording.
    /// </summary>
    public string RequestLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server name of the app's second request button, shown to accounts that can request in 4K, for example "Stream". Empty keeps the app's own wording.
    /// </summary>
    public string Request4kLabel { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether Seerr's trending titles join the home hero carousel: "off" (the default), "on", or "user" to let each person choose in the app.
    /// </summary>
    public string SeerrInHero { get; set; } = "off";

    /// <summary>
    /// Gets or sets whether the app shows request notifications: "user" (the default, each person chooses in the app), "on" or "off".
    /// </summary>
    public string RequestNotifications { get; set; } = "user";

    /// <summary>
    /// Gets or sets the server update channel (app Settings, Updates): "user" (the default, each person chooses in the app), "stable", "beta" or "prerelease" (only for people on the Pre-release allow list; others get beta).
    /// </summary>
    public string UpdateChannel { get; set; } = "user";

    /// <summary>
    /// Gets or sets whether the app checks for updates on startup: "user" (the default, each person chooses in the app), "on" or "off".
    /// </summary>
    public string AutoCheckUpdates { get; set; } = "user";

    /// <summary>
    /// Gets or sets when the app shows each person's Jellyfin picture in place of their Scrob one (Social, Friends, watched-by, comments; display only): "user" (the default, each person chooses in the app, where it starts on Always), "off", "missing" (only where Scrob has none) or "always".
    /// </summary>
    public string JellyfinPicturesForScrob { get; set; } = "user";

    /// <summary>
    /// Gets or sets how much a focused poster or row card grows on TV and desktop: "user" (the default, each person chooses in the app, where it starts on Small), "off" (the ring only), "small", "medium" or "large".
    /// </summary>
    public string FocusPopOut { get; set; } = "user";

    /// <summary>
    /// Gets or sets whether a focused poster, card or circle glows on TV and desktop: "user" (the default, each person chooses in the app, where it starts on), "on" or "off".
    /// </summary>
    public string FocusGlow { get; set; } = "user";

    /// <summary>
    /// Gets or sets whether content pages (titles, cast and genre pages, grids, profiles, Settings pages) keep the sidebar or bottom bar on phones and tablets: "user" (the default, each person chooses in the app, where it starts on), "on" or "off".
    /// </summary>
    public string KeepNavMobile { get; set; } = "user";

    /// <summary>
    /// Gets or sets the same for TVs: "user" (the default), "on" or "off".
    /// </summary>
    public string KeepNavTv { get; set; } = "user";

    /// <summary>
    /// Gets or sets the same for desktops (Windows, Linux): "user" (the default), "on" or "off".
    /// </summary>
    public string KeepNavDesktop { get; set; } = "user";

    /// <summary>
    /// Gets or sets which rows the app's Search page shows before anything is typed: "both" (New in library and Trending), "library", "trending", "none", or "user" (each person chooses in the app).
    /// </summary>
    public string SearchRows { get; set; } = "user";

    /// <summary>
    /// Gets or sets whether the app keeps recent searches: "on", "off" (saved ones are cleared too), or "user" (each person chooses in the app).
    /// </summary>
    public string RecentSearches { get; set; } = "user";

    /// <summary>
    /// Gets or sets the server default for whether non-admin users may use "Fix this version": blocklist the release behind a file in its own Radarr/Sonarr, delete the file, and search for another. Admins always can. Off by default.
    /// </summary>
    public bool AllowFixVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether each "Fix this version" also opens a Seerr issue naming the user and the reason. On by default.
    /// </summary>
    public bool FixVersionSeerrIssue { get; set; } = true;

    /// <summary>
    /// Gets or sets the server default for whether Discovery restrictions (rating cap + excluded genres) are applied in the app. Off by default.
    /// </summary>
    public bool DiscoveryRestrictionsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the on/off "hide fully-watched" switch, kept in step with
    /// <see cref="HideWatchedScope"/> (on = anything but "off") for apps that
    /// predate the scope.
    /// </summary>
    public bool HideWatchedContent { get; set; }

    /// <summary>
    /// Gets or sets where fully-watched movies/shows are hidden (app Feature
    /// 46, ): "off", "library" (Home rails + Library Browse),
    /// "discovery" (Discovery rows/grids, Search's Discover results, a cast
    /// member's View All) or "both". Empty is "off". Per-user override on
    /// <see cref="UserContentDefaults.HideWatchedScopeOverride"/>.
    /// </summary>
    public string HideWatchedScope { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the server default for hiding "Not interested" titles
    /// everywhere, Search and cast View All included, not just Discovery rows.
    /// Meant for child accounts: the user then has no way to
    /// bring a title back, only the admin page's hidden-titles list. Off by
    /// default.
    /// </summary>
    public bool HideNotInterestedEverywhere { get; set; }

    /// <summary>
    /// Gets or sets the server default for seasonal Home rows and
    /// Discovery rails. On by default.
    /// </summary>
    public bool SeasonalRows { get; set; } = true;

    /// <summary>
    /// Gets or sets the server default for the seasonal "to request" Home
    /// rows, which show even with Seerr rows on Home off.
    /// Only applies while <see cref="SeasonalRows"/> is on. On by default.
    /// </summary>
    public bool SeasonalRequestRows { get; set; } = true;

    /// <summary>
    /// Gets or sets the server default for seasonal effects (snow,
    /// cobwebs, ...) on Home and Discovery. On by default.
    /// </summary>
    public bool SeasonalEffects { get; set; } = true;

    /// <summary>
    /// Gets or sets the server's seasons. Starts empty rather than
    /// pre-filled - XmlSerializer appends to a pre-filled list instead of
    /// replacing it - so <see cref="ResolvedSeasons"/> supplies
    /// <see cref="SeasonEntry.Defaults"/> until the admin first saves.
    /// </summary>
    public List<SeasonEntry> Seasons { get; set; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether the admin has saved the season
    /// list at least once (an empty saved list means no seasons at all).
    /// </summary>
    public bool SeasonsConfigured { get; set; }

    /// <summary>
    /// The server's seasons, defaults until first saved.
    /// </summary>
    /// <returns>The season list.</returns>
    public List<SeasonEntry> ResolvedSeasons() => SeasonsConfigured ? Seasons : SeasonEntry.Defaults();

    /// <summary>
    /// The server scope.
    /// </summary>
    /// <returns>"off", "library", "discovery" or "both".</returns>
    public string ResolvedHideWatchedScope() =>
        string.IsNullOrEmpty(HideWatchedScope) ? "off" : HideWatchedScope;

    /// <summary>
    /// Gets or sets per-user Content-tab overrides - see
    /// <see cref="UserContentDefaults"/>. A user with no entry here gets
    /// the three shared defaults above instead.
    /// </summary>
    public List<UserContentDefaults> UserContentDefaultsOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets per-user seasonal content settings - see
    /// <see cref="UserSeasonalSettings"/>.
    /// </summary>
    public List<UserSeasonalSettings> UserSeasonalOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets whether Trakt comments show by default. Off by
    /// default, matching the app's own existing (deliberately opt-in)
    /// default.
    /// </summary>
    public bool ShowTraktComments { get; set; }

    /// <summary>
    /// Gets or sets whether TMDB comments show by default. Off by
    /// default, same reasoning as <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowTmdbComments { get; set; }

    /// <summary>
    /// Gets or sets whether Scrob comments show by default. Off by
    /// default, same reasoning as <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowScrobComments { get; set; }

    /// <summary>
    /// Gets or sets whether the Scrob Recommendations row shows by
    /// default. Off by default, same reasoning as
    /// <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowScrobRecommendations { get; set; }

    /// <summary>
    /// Gets or sets whether friends' Scrob ratings show by default. Off by
    /// default, same reasoning as <see cref="ShowTraktComments"/>.
    /// </summary>
    public bool ShowScrobFriendsRatings { get; set; }

    /// <summary>
    /// Gets or sets per-user Comments-tab overrides - see
    /// <see cref="UserCommentsSettings"/>. A user with no entry here gets
    /// the five shared defaults above instead.
    /// </summary>
    public List<UserCommentsSettings> UserCommentsSettingsOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets the server's tag rules: tags the
    /// admin gives a meaning to - a badge, an explanation and what happens
    /// when someone downloads that title. Empty by default, so nothing about
    /// any kind of title is built in.
    /// </summary>
    public List<TagRule> TagRules { get; set; } = new();

    /// <summary>
    /// Gets or sets per-person tag rule selections - see <see cref="UserTagRuleSelection"/>.
    /// A person with no entry gets every rule above.
    /// </summary>
    public List<UserTagRuleSelection> UserTagRuleSelections { get; set; } = new();

    /// <summary>
    /// Gets or sets whether downloading is offered on phones and tablets: "on", "off", or empty to leave it to the app (on unless the person turned it off).
    /// </summary>
    public string DownloadsMobile { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on TVs: "on", "off", or empty to leave it to the app.
    /// </summary>
    public string DownloadsTv { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether downloading is offered on desktops: "on", "off", or empty to leave it to the app.
    /// </summary>
    public string DownloadsDesktop { get; set; } = string.Empty;
}

/// <summary>
/// One tag rule: which Jellyfin tags / Plex labels it
/// matches, what it is called, how its badge looks and what it does to
/// downloading a title to a device.
/// </summary>
public class TagRule
{
    /// <summary>Gets or sets the stable id, used by per-person selections.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the name shown in the app.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the tags or labels this rule matches (any one of them).</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>Gets or sets the text shown when the badge is tapped.</summary>
    public string Explanation { get; set; } = string.Empty;

    /// <summary>Gets or sets the icon key from the app's curated set.</summary>
    public string Icon { get; set; } = "label";

    /// <summary>Gets or sets the colour key from the app's curated set.</summary>
    public string Color { get; set; } = "blue";

    /// <summary>Gets or sets a value indicating whether the rule shows a badge.</summary>
    public bool ShowBadge { get; set; } = true;

    /// <summary>Gets or sets what the rule does to downloading to a device: "allow", "warn" or "block".</summary>
    public string Download { get; set; } = "allow";

    /// <summary>Gets or sets the message shown when a download is asked about or blocked.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the badge's sheet offers replacing this version.</summary>
    public bool OffersReplacement { get; set; }
}

/// <summary>
/// Which of the server's tag rules apply to one person; their own list
/// replaces the full set for them.
/// </summary>
public class UserTagRuleSelection
{
    /// <summary>Gets or sets the Jellyfin user id.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the user name, for display on the admin page.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the ids of the rules that apply to this person.</summary>
    public List<string> RuleIds { get; set; } = new();
}
