// Scrunchee Sync's settings page (BACKLOG-AB14, 2b). Plain HTML and Jellyfin's own components
// (emby-input, emby-select, emby-checkbox, emby-button, list items, Material icons), so it follows
// the dashboard's dark and light themes. It reads and saves only through the plugin's
// administrator API (/ScrunchSync/v1/admin/...), so it can later move out of the dashboard, and a
// save sends only the settings that changed.
//
// Every setting has a place: tests/PageCoverageTests.cs reads the `key:` and `keys:` names in
// AREAS, the `list:` names in PERSON (each person's own settings), DERIVED and NOT_EDITED, and
// fails when a setting is in none of them. It also fails when a field of a per-person record has
// no `field:` or `holds:` in PERSON.

const LOG = 'ScrunchSync:';
const ADMIN = 'ScrunchSync/v1/admin/';

// Kept for older apps, not edited: the two labels tag rules replaced, which no page has edited
// since; and the secret the plugin writes itself (the key reset replaces it).
const NOT_EDITED = ['BadgeStreamingLabel', 'LocalCopyLabel', 'CompanionRemoteSecret'];

// Written on save from another field, never shown: HideWatchedContent follows HideWatchedScope
// for apps older than the scope.
const DERIVED = ['HideWatchedContent'];

const CHOOSE = 'Let each person choose';
const SEARCH_ROWS = [['both', 'New in library and Trending'], ['library', 'New in library'], ['trending', 'Trending'], ['none', 'None']];

const SEASONS = [
    ['newyear', 'New Year'], ['valentines', 'Valentine’s Day'], ['easter', 'Easter'], ['summer', 'Summer holidays'],
    ['halloween', 'Halloween'], ['bonfire', 'Bonfire Night'], ['christmas', 'Christmas']
];
const DEFAULT_SEASONS = [
    { Season: 'halloween', Enabled: true, StartMonth: 10, StartDay: 1, EndMonth: 10, EndDay: 31 },
    { Season: 'christmas', Enabled: true, StartMonth: 12, StartDay: 1, EndMonth: 12, EndDay: 26 }
];
const NAV_TABS = [['libraries', 'Libraries'], ['liveTv', 'Live TV'], ['discovery', 'Discovery'], ['social', 'Social'], ['search', 'Search'], ['downloads', 'Downloads']];
const LIBRARY_TABS = [['recommended', 'Recommended'], ['browse', 'Browse'], ['genres', 'Genres'], ['collections', 'Collections'], ['playlists', 'Playlists'], ['watched', 'Watched']];
const TRACKERS = [['scrob', 'Scrob'], ['trakt', 'Trakt'], ['simkl', 'Simkl']];
const WATCH_SCOPES = [['off', 'Off'], ['library', 'Library items'], ['discovery', 'Discovery titles'], ['both', 'Library and Discovery']];
const TAG_ICONS = ['label', 'sell', 'bookmark', 'flag', 'star', 'favorite', 'verified', 'new', 'bolt', 'fire', 'celebration', 'info', 'warning', 'block', 'lock', 'visibility', 'visibility_off', 'cloud', 'cloud_download', 'cloud_sync', 'download', 'save', 'hard_drive', 'storage', 'dns', 'public', 'language', 'schedule', 'movie', 'tv', 'theaters', 'live_tv', 'music', 'headphones', 'subtitles', 'hd', 'sd', 'high_quality', 'games', 'books', 'school', 'child', 'family', 'home', 'person', 'group'];
const TAG_COLOURS = [['green', 'Green'], ['lightBlue', 'Light blue'], ['blue', 'Blue'], ['teal', 'Teal'], ['amber', 'Amber'], ['orange', 'Orange'], ['red', 'Red'], ['pink', 'Pink'], ['purple', 'Purple'], ['grey', 'Grey']];
const TAG_DOWNLOADS = [['allow', 'Downloads allowed'], ['warn', 'Ask before downloading'], ['block', 'Downloads blocked']];

function userChoice(defaultText) {
    return ['user', CHOOSE + (defaultText ? ' (' + defaultText + ' at first)' : '')];
}

const ON_OFF = [['on', 'On'], ['off', 'Off']];

// The areas, in the order of the app's own Settings, then People and the plugin's Settings.
// Field kinds: check, choice, number, text, secret, note, custom (an editor below).
const AREAS = [
    { id: 'overview', name: 'Overview', icon: 'dashboard' },
    {
        id: 'look', name: 'Look & feel', icon: 'palette', sections: [
            { title: 'Start-up', fields: [
                { key: 'SplashScreenEnabled', kind: 'check', label: 'Show the splash screen when the app opens' },
                { key: 'SplashScreenDurationSeconds', kind: 'number', min: 0, max: 5, label: 'Splash screen length (seconds)', help: 'How long the logo shows, from 0 to 5 seconds.' }
            ] },
            { title: 'Tag badges', fields: [
                { key: 'ShowMediaSourceBadges', kind: 'check', label: 'Show tag badges on posters', help: 'A badge on the posters of titles that carry a tag from the rules below.' },
                { key: 'MediaSourceBadgePosition', kind: 'choice', label: 'Badge position', options: [['topLeft', 'Top left'], ['topRight', 'Top right'], ['middleLeft', 'Middle left'], ['middleRight', 'Middle right'], ['bottomLeft', 'Bottom left'], ['bottomRight', 'Bottom right']] },
                { key: 'TagRules', kind: 'custom', editor: 'tagRules' }
            ] },
            { title: 'Viewing', fields: [
                { key: 'LiveTvDefaultFavorites', kind: 'check', label: 'Live TV opens on Favourites' },
                { key: 'HideSpoilers', kind: 'check', label: 'Hide spoilers', help: 'Blurs the pictures and summaries of episodes not yet watched.' },
                { key: 'EpisodeAction', kind: 'choice', label: 'Choosing an episode', options: [['play', 'Plays it'], ['details', 'Opens its page']] },
                { key: 'HideWatchedScope', kind: 'choice', label: 'Hide titles already watched', emptyAs: 'off', options: [['off', 'Off'], ['library', 'In the library'], ['discovery', 'In Discovery'], ['both', 'In the library and Discovery']], help: 'In Discovery also takes them out of Search and a cast member’s full list.' },
                { key: 'HideNotInterestedEverywhere', kind: 'check', label: 'Hide “Not interested” titles everywhere', help: 'Search included. Meant for children: they can’t bring a title back themselves. You can, from People.' }
            ] },
            { title: 'Focus on TV and desktop', fields: [
                { key: 'FocusPopOut', kind: 'choice', label: 'Focus pop-out', help: 'How much a focused poster grows. Phones always use Small.', options: [userChoice('Small'), ['off', 'Off (the ring only)'], ['small', 'Small'], ['medium', 'Medium'], ['large', 'Large']] },
                { key: 'FocusGlow', kind: 'choice', label: 'Focus glow', help: 'A soft glow around the focused item, as well as the ring.', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']] }
            ] }
        ]
    },
    {
        id: 'home', name: 'Home and navigation', icon: 'home', sections: [
            { title: 'Home', fields: [
                { keys: ['HomeRowOrder', 'HomeHiddenRows'], kind: 'custom', editor: 'homeRows', label: 'Home rows', help: 'Which rows Home shows, and in what order. Use the arrows (or drag) to move a row; untick it to hide it.' },
                { key: 'RowItemLimit', kind: 'choice', number: true, label: 'Titles per row', help: 'How many titles a row shows before its “View all”.', options: [['0', CHOOSE], ['5', '5'], ['10', '10'], ['15', '15'], ['20', '20'], ['25', '25'], ['30', '30']] }
            ] },
            { title: 'Seasonal', fields: [
                { key: 'SeasonalRows', kind: 'check', label: 'Seasonal rows on Home and Discovery', help: 'While a season is on, for example “Halloween in your library”.' },
                { key: 'SeasonalRequestRows', kind: 'check', label: 'Seasonal rows to request on Home', help: 'Shown even when someone has Seerr rows on Home turned off.' },
                { key: 'SeasonalEffects', kind: 'check', label: 'Seasonal effects', help: 'Snow for Christmas, cobwebs for Halloween and the like. They never cover anything you can select.' },
                { keys: ['Seasons', 'SeasonsConfigured'], kind: 'custom', editor: 'seasons' }
            ] },
            { title: 'Navigation', fields: [
                { key: 'MainNavTabOrder', kind: 'custom', editor: 'navTabs', label: 'Tabs', help: 'The order of the main tabs. Home and Settings always stay where they are.' },
                { keys: ['LibraryTabOrder', 'LibraryHiddenTabs'], kind: 'custom', editor: 'libraryTabs', label: 'Library tabs', help: 'The tabs inside a library, and which show.' },
                { key: 'NavigationStyle', kind: 'choice', label: 'Sidebar style on TV and desktop', options: [['', CHOOSE], ['faded', 'Faded'], ['solid', 'Solid']] },
                { key: 'KeepNavMobile', kind: 'choice', label: 'Keep the navigation on content pages: phones and tablets', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']] },
                { key: 'KeepNavTv', kind: 'choice', label: 'Keep the navigation on content pages: TVs', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']] },
                { key: 'KeepNavDesktop', kind: 'choice', label: 'Keep the navigation on content pages: desktops', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']], help: 'On keeps the sidebar or bottom bar on title, cast and genre pages and the like. Off opens them full screen.' },
                { key: 'ClockEnabled', kind: 'choice', label: 'Clock on TV', help: 'The time at the end of the top bar.', options: [['', CHOOSE + ' (on at first)'], ['on', 'On'], ['off', 'Off']] },
                { key: 'ClockFormat', kind: 'choice', label: 'Clock format', options: [['', CHOOSE + ' (24-hour at first)'], ['24', '24-hour'], ['12', '12-hour (AM/PM)']] }
            ] },
            { title: 'Search', fields: [
                { key: 'SearchRows', kind: 'choice', label: 'Rows before anything is typed', help: 'Trending needs Seerr.', options: [userChoice('both')].concat(SEARCH_ROWS) },
                { key: 'RecentSearches', kind: 'choice', label: 'Recent searches', help: 'Kept on the person’s own device only. Off also clears the ones already there.', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']] }
            ] }
        ]
    },
    {
        id: 'playback', name: 'Playback', icon: 'play_circle', sections: [
            { title: 'Skipping', fields: [
                { key: 'AutoSkipIntro', kind: 'check', label: 'Skip intros' },
                { key: 'AutoSkipCredits', kind: 'check', label: 'Skip credits' },
                { key: 'AutoSkipDelay', kind: 'number', min: 1, max: 30, label: 'Wait before skipping (seconds)', help: 'Time to cancel a skip, from 1 to 30 seconds.' },
                { key: 'ForceSkipMarkerFallback', kind: 'check', label: 'Guess when there are no markers', help: 'Uses the patterns below on chapter names when the server has no intro or credits markers.' },
                { key: 'IntroPattern', kind: 'text', check: 'pattern', label: 'Intro pattern', help: 'A regular expression for chapter names. Leave blank for the app’s own.' },
                { key: 'CreditsPattern', kind: 'text', check: 'pattern', label: 'Credits pattern' }
            ] },
            { title: 'Send to & Remote', fields: [
                { key: 'ShowCompanionRemote', kind: 'choice', label: 'Send to & Remote', help: 'Phones send titles to TVs and control them.', options: [['', CHOOSE + ' (on at first)'], ['on', 'On'], ['off', 'Off']] },
                { key: 'CompanionRemoteHost', kind: 'choice', label: 'Receive on TV and desktop', help: 'Off stops TVs and desktops receiving at all. Send to & Remote has to be on as well.', options: [['', 'Let each device choose (on at first)'], ['on', 'On'], ['off', 'Off']] }
            ] }
        ]
    },
    {
        id: 'downloads', name: 'Downloads', icon: 'download', sections: [
            { title: 'Downloads by device', fields: [
                { key: 'DownloadsMobile', kind: 'choice', label: 'Phones and tablets', options: [['', CHOOSE + ' (on at first)'], ['on', 'On'], ['off', 'Off']] },
                { key: 'DownloadsTv', kind: 'choice', label: 'TVs', options: [['', CHOOSE + ' (on at first)'], ['on', 'On'], ['off', 'Off']] },
                { key: 'DownloadsDesktop', kind: 'choice', label: 'Desktops', options: [['', CHOOSE + ' (on at first)'], ['on', 'On'], ['off', 'Off']], help: 'Off hides downloading on that kind of device. Titles already downloaded stay.' }
            ] }
        ]
    },
    {
        id: 'accounts', name: 'Accounts and services', icon: 'manage_accounts', sections: [
            { title: 'Discovery limits', note: 'These are applied by the Scrunchee app; they aren’t a hard lock. Seerr itself isn’t limited, so use them as a filter, not as parental control.', fields: [
                { key: 'DiscoveryRestrictionsEnabled', kind: 'check', label: 'Apply the rating and genre limits', help: 'In Discovery, Server Requests and Seerr results in Search.' },
                { key: 'DiscoveryMaxMovieCertification', kind: 'choice', label: 'Highest rating shown', help: 'Titles with no UK rating are hidden too.', options: [['', 'No limit'], ['U', 'U'], ['PG', 'PG'], ['12A', '12A / 12'], ['15', '15'], ['18', '18']] },
                { key: 'DiscoveryExcludedGenres', kind: 'custom', editor: 'genres', label: 'Hidden genres' },
                { key: 'DiscoveryWatchRegion', kind: 'text', upper: true, maxlength: 2, label: 'Streaming region', help: 'A two-letter country code, for example GB. Blank means GB.' },
                { key: 'DiscoveryStreamingPlatforms', kind: 'custom', editor: 'platforms', label: 'Streaming platforms shown' }
            ] },
            { title: 'Requests', fields: [
                { key: 'RequestLabel', kind: 'text', label: 'Request button name', help: 'For example “Download”. Leave blank for “Request”.' },
                { key: 'Request4kLabel', kind: 'text', label: 'Second request button name', help: 'Shown to accounts Seerr lets request 4K, for example “Stream”. Leave blank for “Request in 4K”.' },
                { key: 'SeerrInHero', kind: 'choice', label: 'Seerr’s trending titles at the top of Home', options: [['off', 'Off'], ['on', 'On'], ['user', CHOOSE]] },
                { key: 'RequestNotifications', kind: 'choice', label: 'Request notifications in the app', help: 'When a person’s own requests are approved, declined or available.', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']] }
            ] },
            { title: 'Trackers', fields: [
                { key: 'ShowTraktIntegration', kind: 'check', label: 'Show Trakt in the app' },
                { key: 'ShowSimklIntegration', kind: 'check', label: 'Show Simkl in the app' },
                { key: 'DefaultTracker', kind: 'choice', label: 'Default tracker', help: 'Discovery hides titles this tracker has as watched.', options: [['', CHOOSE], ['scrob', 'Scrob'], ['trakt', 'Trakt'], ['simkl', 'Simkl']] },
                { key: 'TrackerCapabilityDefaults', kind: 'custom', editor: 'trackers' }
            ] },
            { title: 'Comments and recommendations', fields: [
                { key: 'ShowTraktComments', kind: 'check', label: 'Trakt comments' },
                { key: 'ShowTmdbComments', kind: 'check', label: 'TMDB comments' },
                { key: 'ShowScrobComments', kind: 'check', label: 'Scrob comments' },
                { key: 'ShowScrobRecommendations', kind: 'check', label: 'Scrob recommendations row' },
                { key: 'ShowScrobFriendsRatings', kind: 'check', label: 'Friends’ Scrob ratings' },
                { key: 'JellyfinPicturesForScrob', kind: 'choice', label: 'Jellyfin pictures for Scrob people', help: 'Only what the app shows changes; nothing is written to Scrob.', options: [['user', CHOOSE], ['always', 'Always'], ['missing', 'Only when Scrob has none'], ['off', 'Off (Scrob pictures only)']] }
            ] }
        ]
    },
    {
        id: 'updates', name: 'Updates', icon: 'system_update', sections: [
            { title: 'Updates', fields: [
                { key: 'UpdateChannel', kind: 'choice', label: 'Update channel', help: 'People not allowed Pre-release (below) get Beta instead.', options: [['user', CHOOSE], ['stable', 'Stable'], ['beta', 'Beta'], ['prerelease', 'Pre-release']] },
                { key: 'AutoCheckUpdates', kind: 'choice', label: 'Check for updates on start-up', options: [userChoice('on'), ['on', 'On'], ['off', 'Off']] },
                { key: 'BetaSource', kind: 'choice', label: 'Where Beta updates come from', help: 'Stable always comes from GitHub and Pre-release from the developer server (Settings).', options: [['', 'The app’s own setting'], ['github', 'GitHub'], ['forgejo', 'The developer server']] },
                { key: 'PrereleaseUserIds', kind: 'custom', editor: 'peopleList', label: 'Who may use Pre-release', help: 'Everyone can use Stable and Beta.' }
            ] }
        ]
    },
    {
        id: 'perms', name: 'Who can do what', icon: 'admin_panel_settings', sections: [
            { title: 'Everyone may', note: 'Administrators can always do all of this.', fields: [
                { key: 'AllowLibraryRefresh', kind: 'check', label: 'Refresh the library they’re looking at', help: 'Others wait 5 minutes after any scan, and 15 minutes between their own.' },
                { key: 'ProfileManagement', kind: 'choice', label: 'Manage profiles', help: 'A profile’s picture, PIN, server connections and signing it out. Switching profiles is always allowed.', options: [['all', 'Every profile'], ['own', 'Only their own'], ['none', 'Nobody (switching only)']] },
                { key: 'AllowRemoveAllAccounts', kind: 'check', label: 'Remove all accounts and profiles from a device', help: 'Signs every profile out on that device. Nothing changes on this server.' },
                { key: 'AllowStreamReplace', kind: 'check', label: 'Replace a stream-only title with a local copy', help: 'Removes the stream copy from its Radarr or Sonarr and requests a download.' },
                { key: 'AllowFixVersion', kind: 'check', label: 'Use “Fix this version”', help: 'Marks the release behind a bad file as failed, deletes the file and searches for another.' },
                { key: 'FixVersionSeerrIssue', kind: 'check', label: 'Open a Seerr issue for each “Fix this version”', help: 'Names the person and the reason they picked.' },
                { kind: 'note', text: 'Only administrators and request managers can delete a title’s downloaded files when cancelling a request. Anyone can cancel their own request.' }
            ] },
            { title: 'Request managers', fields: [
                { key: 'RequestManagerUserIds', kind: 'custom', editor: 'peopleList', label: 'Who may manage other people’s requests', help: 'Cancel and refresh anyone’s request, and delete downloaded files when cancelling.' }
            ] },
            { title: 'Locked by admin', fields: [
                { key: 'LockedByAdmin', kind: 'check', label: 'Lock what this plugin manages', help: 'People can’t change these settings in the app; their own changes are kept but not used while locked.' }
            ] }
        ]
    },
    { id: 'people', name: 'People', icon: 'group' },
    {
        id: 'setup', name: 'Settings', icon: 'settings', intro: 'For the plugin itself: where the services are, and their keys. Keys are never shown again once saved; leave a key blank to keep it.', sections: [
            { title: 'Seerr', test: 'seerr', fields: [
                { key: 'SeerrBaseUrl', kind: 'text', check: 'address', label: 'Address', help: 'For example http://192.0.2.10:5055.' },
                { key: 'SeerrApiKey', kind: 'secret', label: 'API key', help: 'From Seerr’s Settings, General. It stays on this server.' },
                { key: 'UserSeerrLinks', kind: 'custom', editor: 'seerrLinks', label: 'Seerr accounts', help: 'Pair each person with their own Seerr account. Nothing is created on Seerr.' }
            ] },
            { title: 'TMDB', test: 'tmdb', fields: [
                { key: 'TmdbApiKey', kind: 'secret', label: 'API key', help: 'Used for everyone. The app asks this server, which asks TMDB.' },
                { key: 'CacheMaxSizeMb', kind: 'number', min: 0, max: 1048576, label: 'Picture cache size (MB)', help: 'Pictures and answers kept on this server for every device. 0 turns it off.' },
                { key: 'CacheImageTargetKb', kind: 'number', min: 0, max: 10240, label: 'Picture size (KB)', help: 'Pictures are shrunk towards this size. 0 keeps them as TMDB sends them.' },
                { kind: 'custom', editor: 'cache' }
            ] },
            { title: 'Trakt and Simkl apps', test: 'trakt', note: 'The Scrunchee app has no Trakt or Simkl app of its own. Register yours at trakt.tv/oauth/applications and simkl.com/settings/developer and enter them here once.', fields: [
                { key: 'TraktClientId', kind: 'text', label: 'Trakt client ID' },
                { key: 'TraktClientSecret', kind: 'secret', label: 'Trakt client secret' },
                { key: 'SimklClientId', kind: 'text', label: 'Simkl client ID' }
            ] },
            { title: 'Scrob', test: 'scrob', fields: [
                { key: 'ScrobBaseUrl', kind: 'text', check: 'address', label: 'Address' },
                { key: 'UserScrobKeys', kind: 'custom', editor: 'scrobKeys', label: 'Scrob keys', help: 'One per person, from their Scrob account.' }
            ] },
            { title: 'Send to & Remote', fields: [
                { kind: 'custom', editor: 'resetKeys' }
            ] },
            { title: 'Developer server', test: 'forgejo', note: 'Only for the Scrunchee developer’s own server. Leave this blank.', fields: [
                { key: 'ForgejoBaseUrl', kind: 'text', check: 'address', label: 'Forgejo address' },
                { key: 'ForgejoApiKey', kind: 'secret', label: 'Forgejo token', help: 'Needs to read the Scrunchee repository, and to write issues for the app’s “Send log”.' }
            ] },
            { title: 'Danger zone', fields: [
                { kind: 'custom', editor: 'danger' }
            ] }
        ]
    },
    { id: 'about', name: 'About', icon: 'info' }
];

// ---------- About ----------

// The same words as build.yaml's (and manifest.json's) description; tests/PageCoverageTests.cs
// checks they stay in step.
const ABOUT_DESCRIPTION = 'The server-side companion to the Scrunchee app. An admin sets the shared services (TMDB, Trakt, Simkl, Seerr, Scrob), most of the app’s settings and who may do what, once, from a page in the Jellyfin dashboard - as a server default with per-person overrides - instead of on every device. It also runs the Seerr and library actions the app needs the server for.';

const ABOUT_FEATURES = [
    'Most of the app’s settings in one place, in areas that follow the app’s own Settings, each with a server default for everyone.',
    'People: what is set just for one person, and Preview, which shows exactly what their app receives.',
    'Seerr and TMDB are reached through this server, so their keys never leave it; TMDB pictures are kept in a shared cache.',
    'Tag rules: badges on posters, and what happens when someone downloads a tagged title.',
    'Who can do what: library refresh (only libraries a person can see), profiles, replacing stream copies, “Fix this version” and request managers.',
    'Test buttons for every connection, and when each person’s app last synced and which version it runs.'
];

const ABOUT_LINKS = {
    repository: ['https://github.com/migingermohawk/jf-scrunchee-sync', 'Scrunchee Sync on GitHub'],
    related: [
        ['https://github.com/migingermohawk/jf-scrunchee-nfo-manager', 'Scrunchee NFO Manager'],
        ['https://github.com/migingermohawk/scrunchee', 'the Scrunchee app']
    ]
};

// Every link out of the page opens in a new tab and tells the other site nothing.
function externalLink(href, text) {
    return '<a is="emby-linkbutton" class="button-link ssLink" href="' + esc(href) + '" target="_blank" rel="noopener noreferrer">' + esc(text) + '</a>';
}

function aboutHtml() {
    const version = state.version ? 'Version ' + state.version : 'Version unknown';
    return '<h2 class="sectionTitle">About</h2>'
        + '<div class="ssSection"><h3>Scrunchee Sync</h3><p class="ssVersion">' + esc(version) + '</p><p>' + esc(ABOUT_DESCRIPTION) + '</p></div>'
        + '<div class="ssSection"><h3>What it does</h3><ul class="ssFeatures">' + ABOUT_FEATURES.map(function (f) { return '<li>' + esc(f) + '</li>'; }).join('') + '</ul></div>'
        + '<div class="ssSection"><h3>Links</h3><p>' + externalLink(ABOUT_LINKS.repository[0], ABOUT_LINKS.repository[1]) + '</p>'
        + '<p class="fieldDescription">Related: ' + ABOUT_LINKS.related.map(function (l) { return externalLink(l[0], l[1]); }).join(' · ') + '</p></div>';
}

const state = {
    area: 'overview',
    loaded: false,
    original: null,
    draft: null,
    secretsSet: {},
    clear: new Set(),
    people: [],
    homeRows: [],
    tags: [],
    seerrUsers: undefined,
    errors: {},
    problems: {},
    tests: {},
    message: '',
    person: null,
    personFilter: 'all',
    preview: null,
    hidden: null,
    hiddenNames: {},
    gone: [],
    version: null
};

// ---------- each person's own settings (SYNC-14) ----------

// What can be set for one person, by area. Leaving a value empty follows the server default.
//   pick:   one field of a per-person record, from a list ('user' or 'choose': they choose in the app).
//   bool:   one true/false field of a per-person record (null follows the server).
//   text:   one text field of a per-person record (blank follows the server).
//   single: a per-person record holding one value; no record follows the server.
//   own:    a per-person record whose fields are all theirs while it exists.
//   editor: as own, edited with an editor from EDITORS.
//   inline: an editor that is always shown; parts left empty follow the server.
//   member: whether the person is on a list of people.
// "server" names the area setting it differs from; "holds" names the record fields an editor writes.
// Lists are named in full (not through CONTENT or SEASONAL) so tests/PageCoverageTests.cs finds them.
const CONTENT = 'UserContentDefaultsOverrides';
const SEASONAL = 'UserSeasonalOverrides';
const THEY_CHOOSE = 'They choose in the app';
const ALLOW = [['allow', 'Allowed'], ['deny', 'Not allowed']];
const PICK_ON_OFF = [['on', 'On'], ['off', 'Off'], ['user', THEY_CHOOSE]];

const PERSON = [
    { area: 'look', title: 'Start-up', items: [
        { kind: 'own', list: 'UserSplashSettingsOverrides', label: 'Splash screen', server: ['SplashScreenEnabled', 'SplashScreenDurationSeconds'],
            summary: function () { return state.draft.SplashScreenEnabled ? 'on, ' + state.draft.SplashScreenDurationSeconds + ' s' : 'off'; },
            fields: [
            { field: 'SplashScreenEnabled', kind: 'check', label: 'Show the splash screen when the app opens', from: 'SplashScreenEnabled' },
            { field: 'SplashScreenDurationSeconds', kind: 'number', min: 0, max: 5, label: 'Splash screen length (seconds)', from: 'SplashScreenDurationSeconds' }
        ] }
    ] },
    { area: 'look', title: 'Tag badges', items: [
        { kind: 'editor', list: 'UserTagRuleSelections', editor: 'personTagRules', label: 'Tag rules', holds: ['RuleIds'], server: 'TagRules',
            summary: function () { return (state.draft.TagRules || []).length ? 'every rule' : 'no rules yet'; },
            start: function () { return { RuleIds: (state.draft.TagRules || []).map(function (r) { return r.Id; }) }; } }
    ] },
    { area: 'look', title: 'Viewing', items: [
        { kind: 'bool', list: 'UserContentDefaultsOverrides', field: 'LiveTvDefaultFavorites', server: 'LiveTvDefaultFavorites', label: 'Live TV opens on Favourites' },
        { kind: 'bool', list: 'UserContentDefaultsOverrides', field: 'HideSpoilers', server: 'HideSpoilers', label: 'Hide spoilers' },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'EpisodeAction', server: 'EpisodeAction', label: 'Choosing an episode', options: [['play', 'Plays it'], ['details', 'Opens its page']] },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'HideWatchedScopeOverride', server: 'HideWatchedScope', label: 'Hide titles already watched', options: [['off', 'Off'], ['library', 'In the library'], ['discovery', 'In Discovery'], ['both', 'In the library and Discovery']] },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'HideNotInterestedEverywhereOverride', server: 'HideNotInterestedEverywhere', label: 'Hide “Not interested” titles everywhere', options: ON_OFF }
    ] },
    { area: 'look', title: 'Focus on TV and desktop', items: [
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'FocusPopOutOverride', server: 'FocusPopOut', label: 'Focus pop-out', options: [['off', 'Off (the ring only)'], ['small', 'Small'], ['medium', 'Medium'], ['large', 'Large'], ['user', THEY_CHOOSE]] },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'FocusGlowOverride', server: 'FocusGlow', label: 'Focus glow', options: PICK_ON_OFF }
    ] },
    { area: 'home', title: 'Home', items: [
        { kind: 'editor', list: 'UserHomeRowOrders', editor: 'personHomeRows', label: 'Home rows', holds: ['HomeRowOrder', 'HomeHiddenRows'], server: ['HomeRowOrder', 'HomeHiddenRows'],
            summary: function () { return 'the server’s rows and order'; },
            start: function () { return { HomeRowOrder: state.draft.HomeRowOrder || '', HomeHiddenRows: state.draft.HomeHiddenRows || '' }; } },
        { kind: 'single', list: 'UserRowItemLimits', field: 'RowItemLimit', number: true, server: 'RowItemLimit', label: 'Titles per row', options: [['5', '5'], ['10', '10'], ['15', '15'], ['20', '20'], ['25', '25'], ['30', '30']] },
        { kind: 'own', list: 'UserShowCollectionRowsPrefs', label: 'Collection rows on Home', none: 'Off', ownLabel: 'On', help: 'Rows of their Jellyfin collections, playlists or one tag. Only set per person.',
            active: function (r) { return r.ShowCollectionRows !== false; },
            start: function () { return { ShowCollectionRows: true, Source: 'collections', TagName: '', TagLimit: 10 }; },
            fields: [
                { field: 'ShowCollectionRows', kind: 'fixed' },
                { field: 'Source', kind: 'choice', label: 'Rows from', options: [['collections', 'Their collections'], ['playlists', 'Their playlists'], ['tags', 'One tag']] },
                { field: 'TagName', kind: 'text', label: 'Tag', when: function (r) { return r.Source === 'tags'; } },
                { field: 'TagLimit', kind: 'number', min: 1, max: 50, label: 'Most rows from the tag', when: function (r) { return r.Source === 'tags'; } }
            ] }
    ] },
    { area: 'home', title: 'Seasonal', items: [
        { kind: 'pick', list: 'UserSeasonalOverrides', field: 'SeasonalRowsOverride', server: 'SeasonalRows', label: 'Seasonal rows on Home and Discovery', options: ON_OFF },
        { kind: 'pick', list: 'UserSeasonalOverrides', field: 'SeasonalRequestRowsOverride', server: 'SeasonalRequestRows', label: 'Seasonal rows to request on Home', options: ON_OFF },
        { kind: 'pick', list: 'UserSeasonalOverrides', field: 'SeasonalEffectsOverride', server: 'SeasonalEffects', label: 'Seasonal effects', options: ON_OFF },
        { kind: 'inline', list: 'UserSeasonalOverrides', editor: 'personSeasons', label: 'Seasons', holds: ['SeasonOverrides'], server: 'Seasons',
            active: function (r) { return (r.SeasonOverrides || []).length > 0; } }
    ] },
    { area: 'home', title: 'Navigation', items: [
        { kind: 'editor', list: 'UserNavTabOrders', editor: 'personNavTabs', label: 'Tabs', holds: ['NavTabOrder'], server: 'MainNavTabOrder',
            summary: function () { return 'the server’s order'; },
            start: function () { return { NavTabOrder: state.draft.MainNavTabOrder || '' }; } },
        { kind: 'editor', list: 'UserLibraryTabOrders', editor: 'personLibraryTabs', label: 'Library tabs', holds: ['LibraryTabOrder', 'LibraryHiddenTabs'], server: ['LibraryTabOrder', 'LibraryHiddenTabs'],
            summary: function () { return 'the server’s tabs and order'; },
            start: function () { return { LibraryTabOrder: state.draft.LibraryTabOrder || '', LibraryHiddenTabs: state.draft.LibraryHiddenTabs || '' }; } },
        { kind: 'single', list: 'UserNavigationStyles', field: 'NavigationStyle', server: 'NavigationStyle', label: 'Sidebar style on TV and desktop', options: [['faded', 'Faded'], ['solid', 'Solid'], ['user', THEY_CHOOSE]] },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'KeepNavMobileOverride', server: 'KeepNavMobile', label: 'Keep the navigation on content pages: phones and tablets', options: PICK_ON_OFF },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'KeepNavTvOverride', server: 'KeepNavTv', label: 'Keep the navigation on content pages: TVs', options: PICK_ON_OFF },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'KeepNavDesktopOverride', server: 'KeepNavDesktop', label: 'Keep the navigation on content pages: desktops', options: PICK_ON_OFF }
    ] },
    { area: 'home', title: 'Search', items: [
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'SearchRowsOverride', server: 'SearchRows', label: 'Rows before anything is typed', options: SEARCH_ROWS.concat([['user', THEY_CHOOSE]]) },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'RecentSearchesOverride', server: 'RecentSearches', label: 'Recent searches', options: PICK_ON_OFF }
    ] },
    { area: 'playback', title: 'Skipping', items: [
        { kind: 'own', list: 'UserAutoSkipSettingsOverrides', label: 'Skipping', server: ['AutoSkipIntro', 'AutoSkipCredits', 'AutoSkipDelay', 'ForceSkipMarkerFallback', 'IntroPattern', 'CreditsPattern'],
            summary: function () {
                const d = state.draft;
                const what = [d.AutoSkipIntro ? 'intros' : '', d.AutoSkipCredits ? 'credits' : ''].filter(function (x) { return x; });
                return what.length ? 'skips ' + what.join(' and ') + ' after ' + d.AutoSkipDelay + ' s' : 'no skipping';
            },
            fields: [
            { field: 'AutoSkipIntro', kind: 'check', label: 'Skip intros', from: 'AutoSkipIntro' },
            { field: 'AutoSkipCredits', kind: 'check', label: 'Skip credits', from: 'AutoSkipCredits' },
            { field: 'AutoSkipDelay', kind: 'number', min: 1, max: 30, label: 'Wait before skipping (seconds)', from: 'AutoSkipDelay' },
            { field: 'ForceSkipMarkerFallback', kind: 'check', label: 'Guess when there are no markers', from: 'ForceSkipMarkerFallback' },
            { field: 'IntroPattern', kind: 'text', check: 'pattern', label: 'Intro pattern', help: 'Leave blank for the server’s.' },
            { field: 'CreditsPattern', kind: 'text', check: 'pattern', label: 'Credits pattern', help: 'Leave blank for the server’s.' }
        ] }
    ] },
    { area: 'playback', title: 'Send to & Remote', items: [
        { kind: 'single', list: 'UserCompanionRemotes', field: 'ShowCompanionRemote', server: 'ShowCompanionRemote', label: 'Send to & Remote', options: PICK_ON_OFF },
        { kind: 'single', list: 'UserCompanionRemoteHosts', field: 'CompanionRemoteHost', server: 'CompanionRemoteHost', label: 'Receive on TV and desktop', options: [['on', 'On'], ['off', 'Off'], ['user', 'Each device chooses']] }
    ] },
    { area: 'downloads', title: 'Downloads by device', items: [
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'DownloadsMobileOverride', server: 'DownloadsMobile', label: 'Phones and tablets', options: ON_OFF },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'DownloadsTvOverride', server: 'DownloadsTv', label: 'TVs', options: ON_OFF },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'DownloadsDesktopOverride', server: 'DownloadsDesktop', label: 'Desktops', options: ON_OFF }
    ] },
    { area: 'accounts', title: 'Discovery limits', items: [
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'DiscoveryRestrictionsOverride', server: 'DiscoveryRestrictionsEnabled', label: 'Apply the rating and genre limits', options: ON_OFF },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'DiscoveryMaxMovieCertification', server: 'DiscoveryMaxMovieCertification', label: 'Highest rating shown', options: [['U', 'U'], ['PG', 'PG'], ['12A', '12A / 12'], ['15', '15'], ['18', '18']] },
        { kind: 'text', list: 'UserContentDefaultsOverrides', field: 'DiscoveryExcludedGenres', server: 'DiscoveryExcludedGenres', label: 'Hidden genres (TMDB ids, separated by commas)', blank: 'none' },
        { kind: 'text', list: 'UserContentDefaultsOverrides', field: 'DiscoveryWatchRegion', server: 'DiscoveryWatchRegion', label: 'Streaming region', upper: true, maxlength: 2, blank: 'GB' },
        { kind: 'text', list: 'UserContentDefaultsOverrides', field: 'DiscoveryStreamingPlatforms', server: 'DiscoveryStreamingPlatforms', label: 'Streaming platforms shown (TMDB ids, separated by commas)', blank: 'every platform' }
    ] },
    { area: 'accounts', title: 'Requests', items: [
        { kind: 'text', list: 'UserContentDefaultsOverrides', field: 'RequestLabelOverride', server: 'RequestLabel', label: 'Request button name', blank: 'Request' },
        { kind: 'text', list: 'UserContentDefaultsOverrides', field: 'Request4kLabelOverride', server: 'Request4kLabel', label: 'Second request button name', blank: 'Request in 4K' },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'SeerrInHeroOverride', server: 'SeerrInHero', label: 'Seerr’s trending titles at the top of Home', options: PICK_ON_OFF },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'RequestNotificationsOverride', server: 'RequestNotifications', label: 'Request notifications in the app', options: PICK_ON_OFF }
    ] },
    { area: 'accounts', title: 'Trackers', items: [
        { kind: 'single', list: 'UserTraktVisibilityOverrides', field: 'ShowTraktIntegration', bool: true, server: 'ShowTraktIntegration', label: 'Trakt in the app', options: [['true', 'Shown'], ['false', 'Hidden']] },
        { kind: 'single', list: 'UserSimklVisibilityOverrides', field: 'ShowSimklIntegration', bool: true, server: 'ShowSimklIntegration', label: 'Simkl in the app', options: [['true', 'Shown'], ['false', 'Hidden']] },
        { kind: 'single', list: 'UserDefaultTrackers', field: 'DefaultTracker', server: 'DefaultTracker', label: 'Default tracker', options: [['scrob', 'Scrob'], ['trakt', 'Trakt'], ['simkl', 'Simkl'], ['choose', THEY_CHOOSE]] },
        { kind: 'inline', list: 'UserTrackerCapabilityOverrides', editor: 'personTrackers', label: 'What each tracker does', holds: ['Trackers'], server: 'TrackerCapabilityDefaults',
            active: function (r) { return (r.Trackers || []).length > 0; } }
    ] },
    { area: 'accounts', title: 'Comments and recommendations', items: [
        { kind: 'own', list: 'UserCommentsSettingsOverrides', label: 'Comments and recommendations', server: ['ShowTraktComments', 'ShowTmdbComments', 'ShowScrobComments', 'ShowScrobRecommendations', 'ShowScrobFriendsRatings'],
            summary: function () {
                const d = state.draft;
                const on = [['ShowTraktComments', 'Trakt'], ['ShowTmdbComments', 'TMDB'], ['ShowScrobComments', 'Scrob'], ['ShowScrobRecommendations', 'recommendations'], ['ShowScrobFriendsRatings', 'friends’ ratings']]
                    .filter(function (x) { return d[x[0]]; }).map(function (x) { return x[1]; });
                return on.length ? on.join(', ') : 'none';
            },
            fields: [
            { field: 'ShowTraktComments', kind: 'check', label: 'Trakt comments', from: 'ShowTraktComments' },
            { field: 'ShowTmdbComments', kind: 'check', label: 'TMDB comments', from: 'ShowTmdbComments' },
            { field: 'ShowScrobComments', kind: 'check', label: 'Scrob comments', from: 'ShowScrobComments' },
            { field: 'ShowScrobRecommendations', kind: 'check', label: 'Scrob recommendations row', from: 'ShowScrobRecommendations' },
            { field: 'ShowScrobFriendsRatings', kind: 'check', label: 'Friends’ Scrob ratings', from: 'ShowScrobFriendsRatings' }
        ] },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'JellyfinPicturesForScrobOverride', server: 'JellyfinPicturesForScrob', label: 'Jellyfin pictures for Scrob people', options: [['always', 'Always'], ['missing', 'Only when Scrob has none'], ['off', 'Off (Scrob pictures only)'], ['user', THEY_CHOOSE]] }
    ] },
    { area: 'updates', title: 'Updates', items: [
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'UpdateChannelOverride', server: 'UpdateChannel', label: 'Update channel', options: [['stable', 'Stable'], ['beta', 'Beta'], ['prerelease', 'Pre-release'], ['user', THEY_CHOOSE]], help: 'Choosing Pre-release for someone also lets them use it.' },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'AutoCheckUpdatesOverride', server: 'AutoCheckUpdates', label: 'Check for updates on start-up', options: PICK_ON_OFF },
        { kind: 'member', list: 'PrereleaseUserIds', label: 'May use Pre-release builds' }
    ] },
    { area: 'perms', title: 'Allowed', admins: 'Administrators can always do all of this.', items: [
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'LibraryRefreshOverride', server: 'AllowLibraryRefresh', label: 'Refresh the library they’re looking at', options: ALLOW },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'ProfileManagementOverride', server: 'ProfileManagement', label: 'Manage profiles', options: [['all', 'Every profile'], ['own', 'Only their own'], ['none', 'Nobody (switching only)']] },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'RemoveAllAccountsOverride', server: 'AllowRemoveAllAccounts', label: 'Remove all accounts and profiles from a device', options: ALLOW },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'StreamReplaceOverride', server: 'AllowStreamReplace', label: 'Replace a stream-only title with a local copy', options: ALLOW },
        { kind: 'pick', list: 'UserContentDefaultsOverrides', field: 'FixVersionOverride', server: 'AllowFixVersion', label: 'Use “Fix this version”', options: ALLOW },
        { kind: 'member', list: 'RequestManagerUserIds', label: 'Request manager: may manage other people’s requests' }
    ] },
    { area: 'perms', title: 'Locked by admin', items: [
        { kind: 'single', list: 'UserAdminLocks', field: 'Locked', bool: true, server: 'LockedByAdmin', label: 'Lock what this plugin manages', options: [['true', 'Locked'], ['false', 'Not locked']] }
    ] }
];

// Every item, numbered for the page's inputs.
const PERSON_ITEMS = [];
PERSON.forEach(function (g) { g.items.forEach(function (item) { item.index = PERSON_ITEMS.length; item.group = g; PERSON_ITEMS.push(item); }); });

// "Clear everyone's own settings": every per-person record. Kept: the lists of people
// (request managers, Pre-release), Scrob keys and Seerr accounts.
const PERSONAL_SETTINGS = PERSON_ITEMS.filter(function (i) { return i.kind !== 'member'; })
    .map(function (i) { return i.list; })
    .filter(function (list, i, all) { return all.indexOf(list) === i; });

function sameId(a, b) {
    return String(a || '').replace(/-/g, '').toLowerCase() === String(b || '').replace(/-/g, '').toLowerCase();
}

function records(list) {
    if (!Array.isArray(state.draft[list])) state.draft[list] = [];
    return state.draft[list];
}

function recordOf(list, id) {
    return (state.draft[list] || []).find(function (r) { return sameId(r.UserId, id); }) || null;
}

// A shared record (content, seasonal) starts with every field following the server.
function blankRecord(list) {
    const blank = {};
    PERSON_ITEMS.forEach(function (i) {
        if (i.list !== list || !i.field) return;
        blank[i.field] = i.kind === 'bool' ? null : '';
    });
    if (list === SEASONAL) blank.SeasonOverrides = [];
    if (list === 'UserTrackerCapabilityOverrides') blank.Trackers = [];
    return blank;
}

function ensureRecord(list, id, start) {
    let r = recordOf(list, id);
    if (!r) {
        r = Object.assign({ UserId: id, UserName: personName(id) }, start || blankRecord(list));
        records(list).push(r);
    }
    return r;
}

function dropRecord(list, id) {
    state.draft[list] = records(list).filter(function (r) { return !sameId(r.UserId, id); });
}

function isBlank(v) {
    return v === null || v === undefined || v === '' || (Array.isArray(v) && v.length === 0);
}

// A shared record with nothing left in it is taken out, so the person follows the server again.
function tidy(list, id) {
    const r = recordOf(list, id);
    if (!r) return;
    const empty = Object.keys(r).every(function (k) { return k === 'UserId' || k === 'UserName' || isBlank(r[k]); });
    if (empty) dropRecord(list, id);
}

// The person's own value for an item, '' when they follow the server.
function personValue(item, id) {
    if (item.kind === 'member') return (state.draft[item.list] || []).some(function (x) { return sameId(x, id); }) ? 'yes' : '';
    const r = recordOf(item.list, id);
    if (!r) return '';
    switch (item.kind) {
        case 'bool':
            return r[item.field] === null || r[item.field] === undefined ? '' : (r[item.field] ? 'on' : 'off');
        case 'pick':
        case 'text':
            return isBlank(r[item.field]) ? '' : String(r[item.field]);
        case 'single':
            if (item.bool) return r[item.field] === null || r[item.field] === undefined ? '' : String(!!r[item.field]);
            if (item.number) return r[item.field] > 0 ? String(r[item.field]) : '';
            return isBlank(r[item.field]) ? '' : String(r[item.field]);
        default:
            return !item.active || item.active(r) ? 'own' : '';
    }
}

function isOwn(item, id) {
    return personValue(item, id) !== '';
}

function ownCount(id) {
    return PERSON_ITEMS.filter(function (i) { return isOwn(i, id); }).length;
}

// The server's value of an area setting, in words, for "Server default (…)".
function serverText(item) {
    if (item.summary) return item.summary();
    const key = Array.isArray(item.server) ? null : item.server;
    const f = key ? findFieldByKey(key) : null;
    const v = key ? state.draft[key] : undefined;
    if (!f) return '';
    if (f.kind === 'check') {
        const options = item.options || ON_OFF;
        const yes = options.find(function (o) { return o[0] === 'on' || o[0] === 'allow' || o[0] === 'true'; });
        const no = options.find(function (o) { return o[0] === 'off' || o[0] === 'deny' || o[0] === 'false'; });
        return v ? (yes ? yes[1] : 'On') : (no ? no[1] : 'Off');
    }
    if (f.kind === 'number') return String(v);
    if (f.kind === 'text') return isBlank(v) ? (item.blank || 'blank') : String(v);
    if (f.kind === 'choice') return choiceText(f, v);
    if (f.kind === 'custom' && item.blank) return isBlank(v) ? item.blank : String(v);
    return '';
}

// An area choice's value in words; any "let each person choose" reads as "they choose".
function choiceText(f, v) {
    let value = String(v === null || v === undefined ? '' : v);
    if (value === '' && f.emptyAs !== undefined && !f.options.some(function (o) { return o[0] === ''; })) value = f.emptyAs;
    const o = f.options.find(function (x) { return x[0] === value; });
    if (!o) return value || 'blank';
    return o[0] === 'user' || /^Let each/.test(o[1]) ? 'they choose' : o[1];
}

function esc(s) {
    return String(s === null || s === undefined ? '' : s).replace(/[&<>"']/g, function (c) {
        return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
}

function icon(name) {
    return '<span class="material-icons ' + name + '" aria-hidden="true"></span>';
}

function call(method, path, body, json) {
    const request = { type: method, url: ApiClient.getUrl(ADMIN + path) };
    if (json !== false) request.dataType = 'json';
    if (body !== undefined) {
        request.data = JSON.stringify(body);
        request.contentType = 'application/json';
    }
    return ApiClient.ajax(request);
}

function clone(v) {
    return JSON.parse(JSON.stringify(v));
}

function same(a, b) {
    return JSON.stringify(a) === JSON.stringify(b);
}

function areaOf(id) {
    return AREAS.find(function (a) { return a.id === id; });
}

function fieldKeys(f) {
    return f.keys || (f.key ? [f.key] : []);
}

function changedKeys() {
    if (!state.draft) return [];
    return Object.keys(state.draft).filter(function (k) {
        return k !== 'SecretsSet' && !same(state.draft[k], state.original[k]);
    });
}

// A list of per-person records counts one change for each person whose record changed.
function changeCount() {
    return changedKeys().reduce(function (n, k) { return n + changesIn(k); }, 0) + state.clear.size;
}

function changesIn(key) {
    const now = state.draft[key];
    const was = state.original[key];
    const perPerson = function (list) { return Array.isArray(list) && list.every(function (r) { return r && typeof r === 'object' && 'UserId' in r; }); };
    if (!perPerson(now) || !perPerson(was)) return 1;
    const ids = [];
    now.concat(was).forEach(function (r) { if (!ids.some(function (id) { return sameId(id, r.UserId); })) ids.push(r.UserId); });
    const find = function (list, id) { return list.find(function (r) { return sameId(r.UserId, id); }) || null; };
    return Math.max(1, ids.filter(function (id) { return !same(find(now, id), find(was, id)); }).length);
}

function personName(id) {
    const p = state.people.find(function (x) { return x.Id === id; });
    return p ? p.Name : '';
}

// ---------- checks before a save (the server checks again) ----------

function checkAddress(value) {
    if (!value) return null;
    if (/\s/.test(value)) return 'Take out the spaces.';
    let url;
    try {
        url = new URL(value);
    } catch (e) {
        url = null;
    }
    if (!url || (url.protocol !== 'http:' && url.protocol !== 'https:') || !url.hostname) {
        return 'It must start with http:// or https://, for example http://192.0.2.10:5055.';
    }
    if (url.search || url.hash || url.username || url.password) return 'Use just the address, without ?, # or a user name.';
    return null;
}

function checkPattern(value) {
    if (!value) return null;
    try {
        new RegExp(value);
        return null;
    } catch (e) {
        return 'It isn’t a valid pattern.';
    }
}

function setError(key, message) {
    if (message) state.errors[key] = message;
    else delete state.errors[key];
}

// ---------- fields ----------

function helpHtml(f, checkbox) {
    const key = fieldKeys(f)[0];
    let html = f.help ? '<div class="fieldDescription' + (checkbox ? ' checkboxFieldDescription' : '') + '">' + esc(f.help) + '</div>' : '';
    const error = key && (state.errors[key] || state.problems[key]);
    if (error) html += '<div class="fieldDescription ssFieldError" data-error-for="' + esc(key) + '">' + esc(error) + '</div>';
    else if (key) html += '<div class="fieldDescription ssFieldError" data-error-for="' + esc(key) + '" hidden></div>';
    return html;
}

function fieldHtml(f) {
    const d = state.draft;
    const key = f.key;
    switch (f.kind) {
        case 'check':
            return '<div class="checkboxContainer checkboxContainer-withDescription"><label><input is="emby-checkbox" type="checkbox" data-key="' + esc(key) + '" data-kind="check"' + (d[key] ? ' checked' : '') + ' /><span>' + esc(f.label) + '</span></label>' + helpHtml(f, true) + '</div>';
        case 'choice': {
            let value = String(d[key] === null || d[key] === undefined ? '' : d[key]);
            const known = f.options.some(function (o) { return o[0] === value; });
            if (!known && f.emptyAs !== undefined && value === '') value = f.emptyAs;
            const options = f.options.map(function (o) {
                return '<option value="' + esc(o[0]) + '"' + (o[0] === value ? ' selected' : '') + '>' + esc(o[1]) + '</option>';
            }).join('');
            return '<div class="selectContainer"><select is="emby-select" data-key="' + esc(key) + '" data-kind="choice"' + (f.number ? ' data-number="1"' : '') + ' label="' + esc(f.label) + '">' + options + '</select>' + helpHtml(f) + '</div>';
        }
        case 'number':
            return '<div class="inputContainer"><input is="emby-input" type="number" data-key="' + esc(key) + '" data-kind="number" min="' + f.min + '" max="' + f.max + '" step="1" label="' + esc(f.label) + '" value="' + esc(d[key]) + '" />' + helpHtml(f) + '</div>';
        case 'text':
            return '<div class="inputContainer"><input is="emby-input" type="text" data-key="' + esc(key) + '" data-kind="text"' + (f.check ? ' data-check="' + esc(f.check) + '"' : '') + (f.upper ? ' data-upper="1"' : '') + (f.maxlength ? ' maxlength="' + f.maxlength + '"' : '') + ' label="' + esc(f.label) + '" value="' + esc(d[key]) + '" />' + helpHtml(f) + '</div>';
        case 'secret': {
            const set = !!state.secretsSet[key];
            const clearing = state.clear.has(key);
            const status = clearing
                ? 'Will be removed when you save. <button type="button" class="ssLink" data-unclear="' + esc(key) + '">Keep it</button>'
                : set ? 'Set. <button type="button" class="ssLink" data-clear="' + esc(key) + '">Clear</button>' : 'Not set.';
            return '<div class="inputContainer"><input is="emby-input" type="password" autocomplete="new-password" data-key="' + esc(key) + '" data-kind="secret" label="' + esc(f.label) + '" placeholder="' + (set ? 'Set (leave blank to keep)' : 'Not set') + '" value="' + esc(d[key]) + '"' + (clearing ? ' disabled' : '') + ' />'
                + '<div class="fieldDescription">' + status + '</div>' + helpHtml(f) + '</div>';
        }
        case 'note':
            return '<p class="fieldDescription ssNote">' + esc(f.text) + '</p>';
        case 'custom':
            return '<div class="ssEditor" data-editor="' + esc(f.editor) + '" data-field-key="' + esc(fieldKeys(f)[0] || '') + '">' + EDITORS[f.editor].html(f) + '</div>';
        default:
            return '';
    }
}

function sectionHtml(s) {
    let title = '<h3>' + esc(s.title);
    if (s.test) {
        const result = state.tests[s.test];
        title += '<button is="emby-button" type="button" class="raised ssTest" data-service="' + esc(s.test) + '"><span>Test</span></button>';
        title += '<span class="ssTestResult' + (result ? (result.Ok ? ' ssGood' : ' ssBad') : '') + '" data-test-result="' + esc(s.test) + '">'
            + (result ? icon(result.Ok ? 'check_circle' : 'error') + esc(result.Message) : '') + '</span>';
    }
    title += '</h3>';
    const note = s.note ? '<p class="fieldDescription ssNote">' + esc(s.note) + '</p>' : '';
    return '<div class="ssSection">' + title + note + s.fields.map(function (f) { return fieldHtml(f) + exceptionsHtml(f); }).join('') + '</div>';
}

// ---------- editors ----------

function moveButtons(index, count) {
    return '<button is="paper-icon-button-light" type="button" data-move="-1" data-index="' + index + '" title="Move up" aria-label="Move up"' + (index === 0 ? ' disabled' : '') + '>' + icon('arrow_upward') + '</button>'
        + '<button is="paper-icon-button-light" type="button" data-move="1" data-index="' + index + '" title="Move down" aria-label="Move down"' + (index === count - 1 ? ' disabled' : '') + '>' + icon('arrow_downward') + '</button>';
}

function splitList(value) {
    return String(value || '').split(',').map(function (s) { return s.trim(); }).filter(function (s) { return s; });
}

// An ordered list of choices, optionally with a tick for "shown".
// conf.data: where the order is kept (the server settings, or one person's own record).
function orderEditor(conf) {
    const data = conf.data || function () { return state.draft; };
    function resolve() {
        const known = conf.options().map(function (o) { return o[0]; });
        const order = [];
        splitList(data()[conf.orderKey]).forEach(function (id) {
            if (known.indexOf(id) !== -1 && order.indexOf(id) === -1) order.push(id);
        });
        const added = [];
        known.forEach(function (id) {
            if (order.indexOf(id) === -1) added.push(id);
        });
        return conf.place ? conf.place(order, added) : order.concat(added);
    }
    return {
        html: function (f) {
            const options = conf.options();
            if (!options.length) return '<div class="fieldDescription">' + esc(conf.empty || 'Nothing to order yet.') + '</div>';
            const labels = {};
            options.forEach(function (o) { labels[o[0]] = o[1]; });
            const order = resolve();
            const hidden = conf.hiddenKey ? new Set(splitList(data()[conf.hiddenKey])) : null;
            let rows = '';
            order.forEach(function (id, i) {
                rows += '<div class="ssRow" draggable="true" data-id="' + esc(id) + '">' + icon('drag_handle')
                    + (hidden
                        ? '<div class="checkboxContainer ssGrow"><label><input is="emby-checkbox" type="checkbox" data-shown="' + esc(id) + '"' + (hidden.has(id) ? '' : ' checked') + ' /><span>' + esc(labels[id] || id) + '</span></label></div>'
                        : '<span class="ssGrow">' + esc(labels[id] || id) + '</span>')
                    + moveButtons(i, order.length) + '</div>';
            });
            return '<div class="fieldDescription">' + esc(f.label || '') + '</div><div class="ssRows">' + rows + '</div>' + helpHtml(f);
        },
        wire: function (el) {
            const rerender = function () { renderEditor(el); };
            const move = function (from, to) {
                const order = resolve();
                if (to < 0 || to >= order.length) return;
                const id = order.splice(from, 1)[0];
                order.splice(to, 0, id);
                data()[conf.orderKey] = order.join(',');
                changed();
                rerender();
            };
            el.addEventListener('click', function (e) {
                const b = e.target.closest('[data-move]');
                if (!b) return;
                const i = parseInt(b.getAttribute('data-index'), 10);
                move(i, i + parseInt(b.getAttribute('data-move'), 10));
            });
            el.addEventListener('change', function (e) {
                const box = e.target.closest('[data-shown]');
                if (!box) return;
                const id = box.getAttribute('data-shown');
                const hidden = splitList(data()[conf.hiddenKey]).filter(function (x) { return x !== id; });
                if (!box.checked) hidden.push(id);
                data()[conf.hiddenKey] = hidden.join(',');
                changed();
            });
            let dragged = null;
            el.addEventListener('dragstart', function (e) {
                const row = e.target.closest('.ssRow');
                if (!row) return;
                dragged = row.getAttribute('data-id');
                row.classList.add('ssDragging');
                if (e.dataTransfer) e.dataTransfer.setData('text/plain', dragged);
            });
            el.addEventListener('dragend', function () { dragged = null; });
            el.addEventListener('dragover', function (e) { if (dragged) e.preventDefault(); });
            el.addEventListener('drop', function (e) {
                const row = e.target.closest('.ssRow');
                if (!dragged || !row) return;
                e.preventDefault();
                const order = resolve();
                move(order.indexOf(dragged), order.indexOf(row.getAttribute('data-id')));
            });
        }
    };
}

function dayMonth(day, month) {
    return day && month ? (day < 10 ? '0' : '') + day + '/' + (month < 10 ? '0' : '') + month : '';
}

function parseDayMonth(text) {
    const m = /^(\d{1,2})\/(\d{1,2})$/.exec((text || '').trim());
    if (!m) return null;
    const day = parseInt(m[1], 10);
    const month = parseInt(m[2], 10);
    const days = [31, 29, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
    return month >= 1 && month <= 12 && day >= 1 && day <= days[month - 1] ? { day: day, month: month } : null;
}

function currentSeasons() {
    return state.draft.SeasonsConfigured ? state.draft.Seasons || [] : clone(DEFAULT_SEASONS);
}

function checkSeasons(seasons) {
    const seen = {};
    for (let i = 0; i < seasons.length; i++) {
        const s = seasons[i];
        const name = (SEASONS.find(function (x) { return x[0] === s.Season; }) || [s.Season, s.Season])[1];
        if (!s.StartDay || !s.StartMonth || !s.EndDay || !s.EndMonth) return name + ': enter both dates as day/month, for example 01/10.';
        if (seen[s.Season]) return name + ' is listed twice; remove one.';
        seen[s.Season] = true;
    }
    return null;
}

// Seerr is asked only once its address and key are saved, so the page makes no call that can
// only fail (the browser logs every failed call as an error).
function seerrReady() {
    return !!(state.original && String(state.original.SeerrBaseUrl || '').trim() && state.secretsSet.SeerrApiKey);
}

function pickerEditor(kind) {
    const cache = {};
    function load(region) {
        const path = kind === 'genres' ? 'genres' : 'watch-providers?region=' + encodeURIComponent(region);
        if (!cache[path]) cache[path] = call('GET', path).catch(function (err) { delete cache[path]; throw err; });
        return cache[path];
    }
    function region() {
        return String(state.draft.DiscoveryWatchRegion || 'GB').toUpperCase();
    }
    return {
        html: function (f) {
            return '<div class="fieldDescription ssPickerLabel">' + esc(f.label) + '</div><div class="ssPickerBody"><div class="fieldDescription">Loading the list from Seerr…</div></div>' + helpHtml(f);
        },
        wire: function (el, f) {
            const body = el.querySelector('.ssPickerBody');
            const selected = new Set(splitList(state.draft[f.key]));
            const byHand = function (why) {
                const label = el.querySelector('.ssPickerLabel');
                if (label) label.remove();
                body.innerHTML = '<div class="inputContainer"><input is="emby-input" type="text" data-key="' + esc(f.key) + '" data-kind="text" label="' + esc(f.label + ' (TMDB ids, separated by commas)') + '" value="' + esc(state.draft[f.key]) + '" />'
                    + '<div class="fieldDescription">' + esc(why) + '</div></div>';
            };
            if (!seerrReady()) {
                byHand('Set up Seerr under Settings to pick from a list. Until then you can enter TMDB ids by hand.');
                return;
            }
            load(region()).then(function (options) {
                const known = new Set(options.map(function (o) { return String(o.Id); }));
                let rows = options.map(function (o) {
                    return '<div class="checkboxContainer" data-name="' + esc(String(o.Name).toLowerCase()) + '"><label><input is="emby-checkbox" type="checkbox" value="' + esc(o.Id) + '"' + (selected.has(String(o.Id)) ? ' checked' : '') + ' /><span>' + esc(o.Name) + (o.Scope ? ' (' + esc(o.Scope) + ')' : '') + '</span></label></div>';
                }).join('');
                selected.forEach(function (id) {
                    if (!known.has(id)) rows += '<div class="checkboxContainer" data-name="' + esc(id) + '"><label><input is="emby-checkbox" type="checkbox" value="' + esc(id) + '" checked /><span>#' + esc(id) + ' (not in the list)</span></label></div>';
                });
                body.innerHTML = '<div class="inputContainer"><input is="emby-input" type="search" class="ssPickerFilter" label="Filter" /></div><div class="ssPicker">' + rows + '</div>'
                    + '<div class="fieldDescription">' + esc(kind === 'genres' ? 'Ticked genres are hidden. None ticked: nothing is hidden.' : 'Only the ticked platforms are shown. None ticked: every platform is shown.') + '</div>';
                body.querySelector('.ssPickerFilter').addEventListener('input', function (e) {
                    const q = e.target.value.trim().toLowerCase();
                    body.querySelectorAll('.ssPicker .checkboxContainer').forEach(function (row) {
                        row.hidden = !!q && row.getAttribute('data-name').indexOf(q) === -1;
                    });
                });
                body.querySelector('.ssPicker').addEventListener('change', function () {
                    state.draft[f.key] = Array.prototype.map.call(body.querySelectorAll('.ssPicker input:checked'), function (cb) { return cb.value; }).join(',');
                    changed();
                });
            }).catch(function () {
                byHand('Seerr couldn’t be asked for the list; try its Test button under Settings. You can enter TMDB ids by hand.');
            });
        }
    };
}

function personRowsEditor(conf) {
    return {
        html: function (f) {
            const entries = state.draft[f.key] || [];
            let html = '<div class="fieldDescription">' + esc(f.label) + '</div>';
            html += entries.length ? '<div class="ssRows">' + entries.map(function (entry, i) { return conf.row(entry, i); }).join('') + '</div>' : '<div class="fieldDescription">Nobody yet.</div>';
            const taken = new Set(entries.map(function (e) { return e.UserId; }));
            const free = state.people.filter(function (p) { return !taken.has(p.Id); });
            if (free.length) {
                html += '<div class="ssButtons"><div class="selectContainer" style="margin:0;"><select is="emby-select" class="ssAddPerson" label="Add someone">'
                    + free.map(function (p) { return '<option value="' + esc(p.Id) + '">' + esc(p.Name) + '</option>'; }).join('') + '</select></div>'
                    + '<button is="emby-button" type="button" class="raised ssAddPersonButton"><span>Add</span></button></div>';
            }
            return html + helpHtml(f);
        },
        wire: function (el, f) {
            el.addEventListener('click', function (e) {
                if (e.target.closest('.ssAddPersonButton')) {
                    const select = el.querySelector('.ssAddPerson');
                    if (!select || !select.value) return;
                    const list = state.draft[f.key] || [];
                    list.push(conf.blank(select.value, personName(select.value)));
                    state.draft[f.key] = list;
                    changed();
                    renderEditor(el);
                    return;
                }
                const remove = e.target.closest('[data-remove]');
                if (remove) {
                    state.draft[f.key].splice(parseInt(remove.getAttribute('data-remove'), 10), 1);
                    changed();
                    renderEditor(el);
                }
            });
            el.addEventListener('input', function (e) { conf.edit(e, state.draft[f.key]); });
            el.addEventListener('change', function (e) { conf.edit(e, state.draft[f.key]); });
        }
    };
}

// What each tracker does: conf.list gives the entries (the server's, or one person's own).
function trackersEditor(conf) {
    return {
        html: function () {
            const list = conf.list();
            let html = '<div class="fieldDescription">' + esc(conf.intro) + '</div>';
            TRACKERS.forEach(function (t) {
                const entry = list.find(function (e) { return String(e.Service).toLowerCase() === t[0]; });
                const on = !!entry;
                const e = entry || { WatchScope: 'off' };
                const check = function (field, label) {
                    return '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" data-tracker="' + t[0] + '" data-field="' + field + '"' + (e[field] ? ' checked' : '') + ' /><span>' + esc(label) + '</span></label></div>';
                };
                html += '<div class="ssItem"><div class="checkboxContainer checkboxContainer-withDescription"><label><input is="emby-checkbox" type="checkbox" data-tracker="' + t[0] + '" data-field="managed"' + (on ? ' checked' : '') + ' /><span>' + esc(conf.managed.replace('%s', t[1])) + '</span></label>'
                    + (on || !conf.otherwise ? '' : '<div class="fieldDescription checkboxFieldDescription">' + esc(conf.otherwise(t[0])) + '</div>') + '</div>';
                // What it does shows only once it is managed here.
                if (on) {
                    html += check('Scrobble', 'Scrobble what’s played')
                        + '<div class="selectContainer"><select is="emby-select" data-tracker="' + t[0] + '" data-field="WatchScope" label="Watched and unwatched marks">'
                        + WATCH_SCOPES.map(function (o) { return '<option value="' + o[0] + '"' + ((e.WatchScope || 'off') === o[0] ? ' selected' : '') + '>' + o[1] + '</option>'; }).join('')
                        + '</select></div>'
                        + check('Rate', 'Ratings') + check('ReadComments', 'Read comments') + check('WriteComments', 'Post comments');
                }
                html += '</div>';
            });
            return html;
        },
        wire: function (el) {
            el.addEventListener('change', function (e) {
                const input = e.target.closest('[data-tracker]');
                if (!input) return;
                const service = input.getAttribute('data-tracker');
                const field = input.getAttribute('data-field');
                const list = conf.list(true);
                const index = list.findIndex(function (x) { return String(x.Service).toLowerCase() === service; });
                if (field === 'managed') {
                    if (input.checked && index === -1) list.push({ Service: service, Scrobble: false, WatchScope: 'off', Rate: false, ReadComments: false, WriteComments: false });
                    if (!input.checked && index !== -1) list.splice(index, 1);
                    if (conf.after) conf.after();
                    changed();
                    renderEditor(el);
                    return;
                }
                if (index === -1) {
                    if (conf.after) conf.after();
                    return;
                }
                list[index][field] = input.type === 'checkbox' ? input.checked : input.value;
                changed();
            });
        }
    };
}

function removeButton(i) {
    return '<button is="paper-icon-button-light" type="button" data-remove="' + i + '" title="Remove" aria-label="Remove">' + icon('delete') + '</button>';
}

const HOME_ROWS = {
    orderKey: 'HomeRowOrder',
    hiddenKey: 'HomeHiddenRows',
    empty: 'No Home rows found on this server yet.',
    options: function () { return state.homeRows.map(function (o) { return [o.Id, o.Label]; }); },
    // As the app does: a seasonal row the saved order doesn't name goes after Continue Watching.
    place: function (order, added) {
        const seasonal = added.filter(function (id) { return id.indexOf('seasonal_') === 0; });
        const rest = order.concat(added.filter(function (id) { return id.indexOf('seasonal_') !== 0; }));
        rest.splice.apply(rest, [rest.indexOf('continue_watching') + 1, 0].concat(seasonal));
        return rest;
    }
};

// What a tracker does, in words.
function trackerText(t) {
    const does = [t.Scrobble ? 'scrobbles' : '', t.WatchScope && t.WatchScope !== 'off' ? 'marks ' + optionLabel(WATCH_SCOPES, t.WatchScope).toLowerCase() : '', t.Rate ? 'ratings' : '', t.ReadComments ? 'reads comments' : '', t.WriteComments ? 'posts comments' : '']
        .filter(function (y) { return y; });
    return does.length ? does.join(', ') : 'does nothing';
}

const EDITORS = {
    homeRows: orderEditor(HOME_ROWS),
    navTabs: orderEditor({ orderKey: 'MainNavTabOrder', options: function () { return NAV_TABS; } }),
    libraryTabs: orderEditor({ orderKey: 'LibraryTabOrder', hiddenKey: 'LibraryHiddenTabs', options: function () { return LIBRARY_TABS; } }),
    genres: pickerEditor('genres'),
    platforms: pickerEditor('platforms'),
    tagRules: {
        html: function () {
            const rules = state.draft.TagRules || [];
            let html = '<div class="fieldDescription">Tag rules give a Jellyfin tag a meaning in the app: a badge on its posters, an explanation when the badge is chosen, and what happens when someone downloads that title. With no rules, nothing gets a badge. A poster shows its badges in the order of the rules here.</div>';
            rules.forEach(function (r, i) {
                const select = function (field, label, options) {
                    return '<div class="selectContainer"><select is="emby-select" data-rule="' + i + '" data-field="' + field + '" label="' + esc(label) + '">'
                        + options.map(function (o) { return '<option value="' + esc(o[0]) + '"' + (r[field] === o[0] ? ' selected' : '') + '>' + esc(o[1]) + '</option>'; }).join('') + '</select></div>';
                };
                const input = function (field, label, value, extra) {
                    return '<div class="inputContainer"><input is="emby-input" type="text" data-rule="' + i + '" data-field="' + field + '" label="' + esc(label) + '" value="' + esc(value) + '"' + (extra || '') + ' /></div>';
                };
                const check = function (field, label) {
                    return '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" data-rule="' + i + '" data-field="' + field + '"' + (r[field] ? ' checked' : '') + ' /><span>' + esc(label) + '</span></label></div>';
                };
                html += '<div class="ssItem"><div class="ssItemHead"><h4>' + esc(r.Name || 'New rule') + '</h4>' + moveButtons(i, rules.length) + removeButton(i) + '</div>'
                    + input('Name', 'Name', r.Name)
                    + input('Tags', 'Tags (separated by commas)', (r.Tags || []).join(', '), ' list="ssTags"')
                    + input('Explanation', 'Explanation, shown when the badge is chosen', r.Explanation)
                    + select('Icon', 'Icon', TAG_ICONS.map(function (k) { return [k, k.replace(/_/g, ' ')]; }))
                    + select('Color', 'Colour', TAG_COLOURS)
                    + check('ShowBadge', 'Show a badge on posters')
                    + select('Download', 'Downloading to a device', TAG_DOWNLOADS)
                    + input('Message', 'Message when asking or blocking (optional)', r.Message)
                    + check('OffersReplacement', 'Offer to replace this copy (needs “Replace a stream-only title” in Who can do what)')
                    + '</div>';
            });
            html += '<datalist id="ssTags">' + state.tags.map(function (t) { return '<option value="' + esc(t) + '"></option>'; }).join('') + '</datalist>';
            return html + '<div class="ssButtons"><button is="emby-button" type="button" class="raised ssAddRule"><span>Add a tag rule</span></button></div>';
        },
        wire: function (el) {
            const edit = function (e) {
                const input = e.target.closest('[data-rule]');
                if (!input) return;
                const rule = state.draft.TagRules[parseInt(input.getAttribute('data-rule'), 10)];
                const field = input.getAttribute('data-field');
                if (input.type === 'checkbox') rule[field] = input.checked;
                else if (field === 'Tags') rule.Tags = splitList(input.value);
                else rule[field] = field === 'Name' || field === 'Explanation' || field === 'Message' ? input.value.trim() : input.value;
                changed();
            };
            el.addEventListener('input', edit);
            el.addEventListener('change', edit);
            el.addEventListener('click', function (e) {
                if (e.target.closest('.ssAddRule')) {
                    state.draft.TagRules = state.draft.TagRules || [];
                    state.draft.TagRules.push({ Id: 'r' + Date.now().toString(36) + Math.random().toString(36).slice(2, 6), Name: '', Tags: [], Explanation: '', Icon: 'label', Color: 'blue', ShowBadge: true, Download: 'allow', Message: '', OffersReplacement: false });
                } else if (e.target.closest('[data-remove]')) {
                    state.draft.TagRules.splice(parseInt(e.target.closest('[data-remove]').getAttribute('data-remove'), 10), 1);
                } else if (e.target.closest('[data-move]')) {
                    // Move up / Move down: the order of the rules is the order of the badges.
                    const b = e.target.closest('[data-move]');
                    const from = parseInt(b.getAttribute('data-index'), 10);
                    const to = from + parseInt(b.getAttribute('data-move'), 10);
                    const rules = state.draft.TagRules;
                    if (to < 0 || to >= rules.length) return;
                    rules.splice(to, 0, rules.splice(from, 1)[0]);
                } else {
                    return;
                }
                changed();
                renderEditor(el);
            });
        }
    },
    seasons: {
        html: function (f) {
            const seasons = currentSeasons();
            let html = '<div class="fieldDescription">Seasons repeat every year. Dates are day/month, for example 01/10. Easter moves, so check its dates each year.</div>';
            html += seasons.length ? '' : '<div class="fieldDescription">No seasons: nothing seasonal shows.</div>';
            seasons.forEach(function (s, i) {
                html += '<div class="ssItem"><div class="ssItemHead"><div class="checkboxContainer ssGrow" style="margin:0;"><label><input is="emby-checkbox" type="checkbox" data-season="' + i + '" data-field="Enabled"' + (s.Enabled !== false ? ' checked' : '') + ' /><span>On</span></label></div>' + removeButton(i) + '</div>'
                    + '<div class="selectContainer"><select is="emby-select" data-season="' + i + '" data-field="Season" label="Season">' + SEASONS.map(function (o) { return '<option value="' + o[0] + '"' + (s.Season === o[0] ? ' selected' : '') + '>' + esc(o[1]) + '</option>'; }).join('') + '</select></div>'
                    + '<div class="inputContainer"><input is="emby-input" type="text" data-season="' + i + '" data-field="Start" label="Starts (day/month)" placeholder="01/10" value="' + dayMonth(s.StartDay, s.StartMonth) + '" /></div>'
                    + '<div class="inputContainer"><input is="emby-input" type="text" data-season="' + i + '" data-field="End" label="Ends (day/month, included)" placeholder="31/10" value="' + dayMonth(s.EndDay, s.EndMonth) + '" /></div>'
                    + '</div>';
            });
            return html + helpHtml({ keys: ['Seasons'] }) + '<div class="ssButtons"><button is="emby-button" type="button" class="raised ssAddSeason"><span>Add a season</span></button></div>';
        },
        wire: function (el) {
            const store = function (seasons) {
                state.draft.Seasons = seasons;
                state.draft.SeasonsConfigured = true;
                setError('Seasons', checkSeasons(seasons));
                changed();
                showError(el.closest('.ssMain'), 'Seasons');
            };
            const edit = function (e) {
                const input = e.target.closest('[data-season]');
                if (!input) return;
                const seasons = currentSeasons();
                const s = seasons[parseInt(input.getAttribute('data-season'), 10)];
                const field = input.getAttribute('data-field');
                if (field === 'Enabled') s.Enabled = input.checked;
                else if (field === 'Season') s.Season = input.value;
                else {
                    const parsed = parseDayMonth(input.value);
                    s[field + 'Day'] = parsed ? parsed.day : 0;
                    s[field + 'Month'] = parsed ? parsed.month : 0;
                }
                store(seasons);
            };
            el.addEventListener('input', edit);
            el.addEventListener('change', edit);
            el.addEventListener('click', function (e) {
                const seasons = currentSeasons();
                if (e.target.closest('.ssAddSeason')) {
                    const used = seasons.map(function (s) { return s.Season; });
                    const next = SEASONS.find(function (s) { return used.indexOf(s[0]) === -1; });
                    seasons.push({ Season: next ? next[0] : 'halloween', Enabled: true, StartMonth: 0, StartDay: 0, EndMonth: 0, EndDay: 0 });
                } else if (e.target.closest('[data-remove]')) {
                    seasons.splice(parseInt(e.target.closest('[data-remove]').getAttribute('data-remove'), 10), 1);
                } else {
                    return;
                }
                store(seasons);
                renderEditor(el);
            });
        }
    },
    trackers: trackersEditor({
        intro: 'What each tracker does in the app. Until a tracker is managed here, each person sets it up in the app.',
        managed: 'Manage %s for everyone',
        list: function () { return state.draft.TrackerCapabilityDefaults || (state.draft.TrackerCapabilityDefaults = []); }
    }),
    peopleList: {
        html: function (f) {
            const chosen = new Set(state.draft[f.key] || []);
            const rows = state.people.map(function (p) {
                return '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" value="' + esc(p.Id) + '"' + (chosen.has(p.Id) ? ' checked' : '') + ' /><span>' + esc(p.Name) + (p.IsAdministrator ? ' (administrator)' : '') + '</span></label></div>';
            }).join('');
            return '<div class="fieldDescription">' + esc(f.label) + '</div>' + (rows || '<div class="fieldDescription">Nobody on this server yet.</div>') + helpHtml(f);
        },
        wire: function (el, f) {
            el.addEventListener('change', function () {
                const ticked = new Set(Array.prototype.map.call(el.querySelectorAll('input:checked'), function (cb) { return cb.value; }));
                // In the server's order, then anyone ticked who isn't on the server any more.
                const kept = (state.original[f.key] || []).filter(function (id) { return ticked.has(id) || !state.people.some(function (p) { return p.Id === id; }); });
                state.people.forEach(function (p) { if (ticked.has(p.Id) && kept.indexOf(p.Id) === -1) kept.push(p.Id); });
                state.draft[f.key] = kept;
                changed();
            });
        }
    },
    scrobKeys: personRowsEditor({
        row: function (entry, i) {
            const set = (state.secretsSet.ScrobApiKeys || []).indexOf(entry.UserId) !== -1;
            return '<div class="ssRow"><span class="ssGrow">' + esc(shownName(entry.UserId, entry.UserName)) + '</span>'
                + '<div class="inputContainer ssGrow" style="margin:0.5em 0;"><input is="emby-input" type="password" autocomplete="new-password" data-scrob="' + i + '" label="Scrob key" placeholder="' + (set ? 'Set (leave blank to keep)' : 'Not set') + '" value="' + esc(entry.ScrobApiKey) + '" /></div>'
                + removeButton(i) + '</div>';
        },
        blank: function (id, name) { return { UserId: id, UserName: name, ScrobApiKey: '', ScrobUsername: '' }; },
        edit: function (e, list) {
            const input = e.target.closest('[data-scrob]');
            if (!input) return;
            list[parseInt(input.getAttribute('data-scrob'), 10)].ScrobApiKey = input.value.trim();
            changed();
        }
    }),
    seerrLinks: personRowsEditor({
        row: function (entry, i) {
            let account;
            if (state.seerrUsers) {
                const known = state.seerrUsers.some(function (u) { return u.Id === entry.SeerrUserId; });
                account = '<div class="selectContainer ssGrow" style="margin:0.5em 0;"><select is="emby-select" data-seerr="' + i + '" data-field="SeerrUserId" label="Seerr account">'
                    + (known ? '' : '<option value="' + esc(entry.SeerrUserId || 0) + '" selected>' + (entry.SeerrUserId ? 'Seerr user ' + esc(entry.SeerrUserId) : 'Choose…') + '</option>')
                    + state.seerrUsers.map(function (u) { return '<option value="' + esc(u.Id) + '"' + (u.Id === entry.SeerrUserId ? ' selected' : '') + '>' + esc(u.DisplayName) + '</option>'; }).join('')
                    + '</select></div>';
            } else {
                account = '<div class="inputContainer ssGrow" style="margin:0.5em 0;"><input is="emby-input" type="number" min="1" data-seerr="' + i + '" data-field="SeerrUserId" label="Seerr user id" value="' + esc(entry.SeerrUserId || '') + '" /></div>';
            }
            return '<div class="ssRow"><span class="ssGrow">' + esc(shownName(entry.UserId, entry.UserName)) + '</span>' + account
                + '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" data-seerr="' + i + '" data-field="ShowTrending"' + (entry.ShowTrending === false ? '' : ' checked') + ' /><span>Trending</span></label></div>'
                + removeButton(i) + '</div>';
        },
        blank: function (id, name) { return { UserId: id, UserName: name, SeerrUserId: 0, ShowTrending: true }; },
        edit: function (e, list) {
            const input = e.target.closest('[data-seerr]');
            if (!input) return;
            const entry = list[parseInt(input.getAttribute('data-seerr'), 10)];
            if (input.getAttribute('data-field') === 'ShowTrending') entry.ShowTrending = input.checked;
            else entry.SeerrUserId = parseInt(input.value, 10) || 0;
            changed();
        }
    }),
    // ----- one person's own (People) -----
    personHomeRows: orderEditor(Object.assign({}, HOME_ROWS, { data: function () { return recordOf('UserHomeRowOrders', state.person) || {}; } })),
    personNavTabs: orderEditor({ orderKey: 'NavTabOrder', options: function () { return NAV_TABS; }, data: function () { return recordOf('UserNavTabOrders', state.person) || {}; } }),
    personLibraryTabs: orderEditor({ orderKey: 'LibraryTabOrder', hiddenKey: 'LibraryHiddenTabs', options: function () { return LIBRARY_TABS; }, data: function () { return recordOf('UserLibraryTabOrders', state.person) || {}; } }),
    personTrackers: trackersEditor({
        intro: 'Each tracker follows the server unless they have their own settings for it.',
        managed: 'Their own settings for %s',
        otherwise: function (service) {
            const t = (state.draft.TrackerCapabilityDefaults || []).find(function (e) { return String(e.Service).toLowerCase() === service; });
            return 'Server default: ' + (t ? trackerText(t) : 'not managed, they set it up in the app');
        },
        list: function (write) {
            const r = write ? ensureRecord('UserTrackerCapabilityOverrides', state.person) : recordOf('UserTrackerCapabilityOverrides', state.person);
            if (!r) return [];
            if (!Array.isArray(r.Trackers)) r.Trackers = [];
            return r.Trackers;
        },
        after: function () { tidy('UserTrackerCapabilityOverrides', state.person); }
    }),
    personTagRules: {
        html: function () {
            const rules = state.draft.TagRules || [];
            if (!rules.length) return '<div class="fieldDescription">There are no tag rules yet. Add them under Look &amp; feel.</div>';
            const r = recordOf('UserTagRuleSelections', state.person);
            const picked = new Set((r && r.RuleIds) || []);
            return '<div class="fieldDescription">The rules that apply to them. Unticked rules give them no badge and no download warning.</div>'
                + rules.map(function (rule) {
                    const name = rule.Name || (rule.Tags || []).join(', ') || 'A rule with no name';
                    return '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" value="' + esc(rule.Id) + '"' + (picked.has(rule.Id) ? ' checked' : '') + ' /><span>' + esc(name) + '</span></label></div>';
                }).join('');
        },
        wire: function (el) {
            el.addEventListener('change', function () {
                const r = recordOf('UserTagRuleSelections', state.person);
                if (!r) return;
                const ticked = new Set(Array.prototype.map.call(el.querySelectorAll('input:checked'), function (cb) { return cb.value; }));
                r.RuleIds = (state.draft.TagRules || []).map(function (rule) { return rule.Id; }).filter(function (ruleId) { return ticked.has(ruleId); });
                changed();
            });
        }
    },
    personSeasons: {
        html: function () {
            const r = recordOf(SEASONAL, state.person);
            const mine = (r && r.SeasonOverrides) || [];
            const server = currentSeasons();
            return SEASONS.map(function (s) {
                const sv = server.find(function (x) { return x.Season === s[0]; });
                const serverOn = !!sv && sv.Enabled !== false;
                const o = mine.find(function (x) { return x.Season === s[0]; }) || {};
                const words = serverOn ? 'on, ' + dayMonth(sv.StartDay, sv.StartMonth) + '–' + dayMonth(sv.EndDay, sv.EndMonth) : 'off';
                // Their own dates show once the season is on just for them, or has dates already.
                const on = o.State === 'on' || !!o.StartDay || !!o.EndDay;
                const errorKey = 'person:seasons:' + s[0];
                const error = state.errors[errorKey];
                let html = '<div class="selectContainer">' + selectHtml('data-pseason="' + s[0] + '" data-field="State"', s[1], [['', 'Server default (' + words + ')'], ['on', 'On'], ['off', 'Off']], o.State || '') + '</div>';
                if (on) {
                    html += '<div class="ssOwn"><div class="inputContainer"><input is="emby-input" type="text" data-pseason="' + s[0] + '" data-field="Start" label="Their own start (day/month)" placeholder="' + esc(serverOn ? dayMonth(sv.StartDay, sv.StartMonth) : '01/10') + '" value="' + dayMonth(o.StartDay, o.StartMonth) + '" /></div>'
                        + '<div class="inputContainer"><input is="emby-input" type="text" data-pseason="' + s[0] + '" data-field="End" label="Their own end (day/month, included)" placeholder="' + esc(serverOn ? dayMonth(sv.EndDay, sv.EndMonth) : '31/10') + '" value="' + dayMonth(o.EndDay, o.EndMonth) + '" />'
                        + '<div class="fieldDescription">' + (sv ? 'Leave both blank for the server’s dates.' : 'The server has no dates for it, so give both.') + '</div>'
                        + '<div class="fieldDescription ssFieldError" data-error-for="' + esc(errorKey) + '"' + (error ? '' : ' hidden') + '>' + esc(error || '') + '</div></div></div>';
                }
                return html;
            }).join('');
        },
        wire: function (el) {
            const edit = function (e) {
                const input = e.target.closest('[data-pseason]');
                if (!input) return;
                if (input.tagName === 'SELECT' && e.type === 'input') return;
                const season = input.getAttribute('data-pseason');
                const field = input.getAttribute('data-field');
                const r = ensureRecord(SEASONAL, state.person);
                if (!Array.isArray(r.SeasonOverrides)) r.SeasonOverrides = [];
                let o = r.SeasonOverrides.find(function (x) { return x.Season === season; });
                if (!o) {
                    o = { Season: season, State: '', StartMonth: 0, StartDay: 0, EndMonth: 0, EndDay: 0 };
                    r.SeasonOverrides.push(o);
                }
                const errorKey = 'person:seasons:' + season;
                let bad = false;
                if (field === 'State') {
                    o.State = input.value;
                } else {
                    const text = input.value.trim();
                    const parsed = parseDayMonth(text);
                    if (!text || parsed) {
                        o[field + 'Day'] = parsed ? parsed.day : 0;
                        o[field + 'Month'] = parsed ? parsed.month : 0;
                    }
                    bad = !!text && !parsed;
                }
                setError(errorKey, bad ? 'Enter the date as day/month, for example 01/10.' : !o.StartDay !== !o.EndDay ? 'Give both dates, or leave both blank.' : null);
                showError(el.closest('.ssMain'), errorKey);
                r.SeasonOverrides = r.SeasonOverrides.filter(function (x) { return x.State || x.StartDay || x.EndDay; });
                tidy(SEASONAL, state.person);
                changed();
                if (field === 'State') renderEditor(el);
            };
            el.addEventListener('input', edit);
            el.addEventListener('change', edit);
        }
    },
    cache: {
        html: function () {
            return '<div class="fieldDescription ssCacheStatus">Reading the cache…</div>';
        },
        wire: function (el) {
            loadCacheStatus(el.querySelector('.ssCacheStatus'));
        }
    },
    resetKeys: {
        html: function () {
            return '<p class="fieldDescription ssNote">Each person’s phones, TVs and desktops trust each other through a key from this plugin. If a phone is lost, or a device that shouldn’t have remote control any more is still on your network, reset the keys: everyone gets a new key and the old one stops working. Disabling a user or changing a password doesn’t do this on its own. Devices get the new key the next time Scrunchee starts; until then, Send to and Remote between them don’t work. Devices paired with a code are removed in the app instead (Settings, Paired devices).</p>'
                + '<div class="ssButtons"><button is="emby-button" type="button" class="raised ssResetKeys"><span>Reset everyone’s remote keys</span></button><span class="fieldDescription ssResetStatus"></span></div>';
        },
        wire: function (el) {
            el.querySelector('.ssResetKeys').addEventListener('click', function () {
                confirmThen('Everyone gets a new Send to & Remote key, and the old keys stop working. Send to and Remote between devices stop until each one starts Scrunchee again.', 'Reset everyone’s remote keys?', function () {
                    call('POST', 'remote-keys/reset', undefined, false).then(function () {
                        el.querySelector('.ssResetStatus').textContent = 'Keys reset. Each device gets its new key the next time Scrunchee starts.';
                    }).catch(function () { Dashboard.alert('The keys couldn’t be reset.'); });
                });
            });
        }
    },
    danger: {
        html: function () {
            return '<div class="ssButtons"><button is="emby-button" type="button" class="raised ssClearPersonal"><span>Clear everyone’s own settings…</span></button></div>'
                + '<div class="fieldDescription ssNote">Everyone goes back to the server defaults. Asks first.</div>'
                + '<div class="ssButtons"><button is="emby-button" type="button" class="raised ssEmptyCache"><span>Empty the picture cache…</span></button></div>'
                + '<div class="fieldDescription ssNote">It fills again as pictures are used.</div>';
        },
        wire: function (el, f, view) {
            el.querySelector('.ssClearPersonal').addEventListener('click', function () {
                if (changeCount()) {
                    Dashboard.alert('Save or discard your changes first.');
                    return;
                }
                confirmThen('Removed: every setting made for one person. That is their own Look & feel (splash screen, tag rules, viewing, focus), Home and navigation (Home rows and row length, collection rows, seasons, menu and library tabs, navigation style, keeping the navigation), Playback (skipping, Send to & Remote), Downloads, Accounts and services (Discovery limits, requests, trackers, Trakt and Simkl, comments), Updates and Who can do what, and each person’s own lock. Everyone then gets the server defaults. Kept: Scrob keys, Seerr accounts, request managers, the Pre-release list and hidden titles. This can’t be undone.', 'Clear everyone’s own settings?', function () {
                    const body = {};
                    PERSONAL_SETTINGS.forEach(function (k) { body[k] = []; });
                    Dashboard.showLoadingMsg();
                    call('POST', 'settings', body).then(function (saved) {
                        Dashboard.hideLoadingMsg();
                        useSettings(saved);
                        render(view);
                        Dashboard.alert('Everyone is back on the server defaults.');
                    }).catch(function () {
                        Dashboard.hideLoadingMsg();
                        Dashboard.alert('Nothing was cleared: the server refused.');
                    });
                });
            });
            el.querySelector('.ssEmptyCache').addEventListener('click', function () {
                confirmThen('Every picture and answer kept for the app is deleted. It fills again as pictures are used.', 'Empty the picture cache?', function () {
                    call('DELETE', 'cache', undefined, false).then(function () {
                        const status = view.querySelector('.ssCacheStatus');
                        if (status) loadCacheStatus(status);
                        Dashboard.alert('The cache is empty.');
                    }).catch(function () { Dashboard.alert('The cache couldn’t be emptied.'); });
                });
            });
        }
    }
};

function renderEditor(el) {
    const f = findField(el.getAttribute('data-editor'), el.getAttribute('data-field-key'));
    el.innerHTML = EDITORS[f.editor].html(f);
}

// The field an editor belongs to: the same editor can serve two settings (peopleList).
function findField(editor, key) {
    for (const a of AREAS) {
        for (const s of a.sections || []) {
            const f = s.fields.find(function (x) { return x.editor === editor && (!key || fieldKeys(x)[0] === key); });
            if (f) return f;
        }
    }
    return PERSON_ITEMS.find(function (x) { return x.editor === editor; }) || null;
}

function confirmThen(message, title, action) {
    if (typeof Dashboard.confirm === 'function') {
        Dashboard.confirm(message, title, function (ok) { if (ok) action(); });
    } else if (window.confirm(message)) {
        action();
    }
}

function formatBytes(bytes) {
    if (bytes >= 1073741824) return (bytes / 1073741824).toFixed(1) + ' GB';
    if (bytes >= 1048576) return Math.round(bytes / 1048576) + ' MB';
    return Math.round(bytes / 1024) + ' KB';
}

function loadCacheStatus(el) {
    return call('GET', 'cache').then(function (s) {
        el.textContent = s.MaxSizeMb > 0
            ? formatBytes(s.UsedBytes) + ' of ' + s.MaxSizeMb + ' MB used (' + s.Entries + ' item' + (s.Entries === 1 ? '' : 's') + ').'
            : 'The cache is off.';
    }).catch(function () { el.textContent = 'Couldn’t read the cache’s size.'; });
}

// ---------- areas ----------

// ---------- People: one person's settings, Preview, hidden titles ----------

function selectHtml(attrs, label, options, value) {
    return '<select is="emby-select" ' + attrs + ' label="' + esc(label) + '">'
        + options.map(function (o) { return '<option value="' + esc(o[0]) + '"' + (o[0] === value ? ' selected' : '') + '>' + esc(o[1]) + '</option>'; }).join('')
        + '</select>';
}

// Under a person's choice: whether it is theirs, with a way back to the server default.
function ownLine(item, value) {
    if (!value) return '';
    const reset = ' · <button type="button" class="ssLink" data-preset="' + item.index + '">Back to the server default</button>';
    if (value === 'user' || value === 'choose') return '<div class="fieldDescription">Not managed for them: they choose in the app.' + reset + '</div>';
    return '<div class="fieldDescription"><span class="ssTag">Set for this person</span>' + reset + '</div>';
}

function ownFieldsHtml(item, r) {
    return item.fields.map(function (f) {
        if (f.kind === 'fixed' || (f.when && !f.when(r))) return '';
        const attrs = 'data-pitem="' + item.index + '" data-pfield="' + esc(f.field) + '" data-pkind="' + f.kind + '"';
        const errorKey = 'person:' + item.list + ':' + f.field;
        const error = state.errors[errorKey];
        const errorHtml = '<div class="fieldDescription ssFieldError" data-error-for="' + esc(errorKey) + '"' + (error ? '' : ' hidden') + '>' + esc(error || '') + '</div>';
        const help = f.help ? '<div class="fieldDescription">' + esc(f.help) + '</div>' : '';
        switch (f.kind) {
            case 'check':
                return '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" ' + attrs + (r[f.field] ? ' checked' : '') + ' /><span>' + esc(f.label) + '</span></label></div>';
            case 'number':
                return '<div class="inputContainer"><input is="emby-input" type="number" ' + attrs + ' min="' + f.min + '" max="' + f.max + '" step="1" label="' + esc(f.label) + '" value="' + esc(r[f.field]) + '" />' + help + errorHtml + '</div>';
            case 'choice':
                return '<div class="selectContainer">' + selectHtml(attrs, f.label, f.options, String(r[f.field] || '')) + help + '</div>';
            default:
                return '<div class="inputContainer"><input is="emby-input" type="text" ' + attrs + ' label="' + esc(f.label) + '" value="' + esc(r[f.field]) + '" />' + help + errorHtml + '</div>';
        }
    }).join('');
}

function personItemHtml(item, id) {
    const value = personValue(item, id);
    const r = recordOf(item.list, id);
    const attrs = 'data-pitem="' + item.index + '"';
    const help = item.help ? '<div class="fieldDescription">' + esc(item.help) + '</div>' : '';
    switch (item.kind) {
        case 'member':
            return '<div class="checkboxContainer"><label><input is="emby-checkbox" type="checkbox" ' + attrs + (value ? ' checked' : '') + ' /><span>' + esc(item.label) + '</span></label></div>';
        case 'text': {
            const server = serverText(item);
            return '<div class="inputContainer"><input is="emby-input" type="text" ' + attrs + (item.maxlength ? ' maxlength="' + item.maxlength + '"' : '')
                + ' label="' + esc(item.label) + '" placeholder="' + esc('Server default: ' + server) + '" value="' + esc(value) + '" />'
                + '<div class="fieldDescription">' + esc('Leave blank for the server default (' + server + ').') + '</div>' + ownLine(item, value) + '</div>';
        }
        case 'pick':
        case 'bool':
        case 'single': {
            const options = [['', 'Server default (' + serverText(item) + ')']].concat(item.kind === 'bool' ? ON_OFF : item.options);
            return '<div class="selectContainer">' + selectHtml(attrs, item.label, options, value) + help + ownLine(item, value) + '</div>';
        }
        case 'own':
        case 'editor': {
            const options = [['', item.none || 'Server default (' + serverText(item) + ')'], ['own', item.ownLabel || 'Set for them']];
            let html = '<div class="selectContainer">' + selectHtml(attrs, item.label, options, value) + help + '</div>';
            if (value && r) {
                html += '<div class="ssOwn">' + (item.kind === 'own'
                    ? ownFieldsHtml(item, r)
                    : '<div class="ssEditor" data-editor="' + esc(item.editor) + '" data-field-key="' + esc(item.list) + '">' + EDITORS[item.editor].html(item) + '</div>') + '</div>';
            }
            return html;
        }
        case 'inline':
            return '<div class="fieldDescription">' + esc(item.label) + '</div><div class="ssEditor" data-editor="' + esc(item.editor) + '" data-field-key="' + esc(item.list) + '">' + EDITORS[item.editor].html(item) + '</div>';
        default:
            return '';
    }
}

function personOf(id) {
    return state.people.find(function (p) { return sameId(p.Id, id); }) || null;
}

function ago(iso) {
    if (!iso) return 'never';
    const minutes = Math.round((Date.now() - new Date(iso).getTime()) / 60000);
    if (minutes < 2) return 'just now';
    if (minutes < 60) return minutes + ' minutes ago';
    const hours = Math.round(minutes / 60);
    if (hours < 24) return hours === 1 ? 'an hour ago' : hours + ' hours ago';
    const days = Math.round(hours / 24);
    if (days === 1) return 'yesterday';
    if (days < 30) return days + ' days ago';
    return new Date(iso).toLocaleDateString();
}

function compareVersions(a, b) {
    const x = String(a || '').split(/[.+-]/).map(function (n) { return parseInt(n, 10) || 0; });
    const y = String(b || '').split(/[.+-]/).map(function (n) { return parseInt(n, 10) || 0; });
    for (let i = 0; i < Math.max(x.length, y.length); i++) {
        if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) - (y[i] || 0);
    }
    return 0;
}

// The newest app version any device on the server has synced with.
function newestVersion() {
    let newest = '';
    state.people.forEach(function (p) {
        (p.Devices || []).forEach(function (d) { if (d.AppVersion && compareVersions(d.AppVersion, newest) > 0) newest = d.AppVersion; });
    });
    return newest;
}

function deviceText(d) {
    return [d.DeviceName, d.AppVersion].filter(function (x) { return x; }).join(' · ') + ' · last sync ' + ago(d.LastSync);
}

function syncedText(p) {
    const d = (p.Devices || [])[0];
    return d ? deviceText(d) : 'Hasn’t synced with this server yet';
}

// A device of theirs whose app is older than the newest any device here has synced with.
function behind(p) {
    const newest = newestVersion();
    return (p.Devices || []).find(function (d) { return d.AppVersion && compareVersions(d.AppVersion, newest) < 0; }) || null;
}

function personRowHtml(p, current, detail) {
    const old = behind(p);
    const warn = old ? '<div class="listItemBodyText secondary ssWarn">' + esc((old.DeviceName || 'One device') + ' has an older app (' + old.AppVersion + ') than others here') + '</div>' : '';
    return '<button type="button" class="listItem listItem-button listItem-border" data-person="' + esc(p.Id) + '"' + (current ? ' aria-current="true"' : '') + '>'
        + icon(p.IsAdministrator ? 'admin_panel_settings' : 'person')
        + '<div class="listItemBody two-line"><div class="listItemBodyText">' + esc(p.Name) + '</div>'
        + '<div class="listItemBodyText secondary">' + esc(detail(p)) + '</div>' + warn + '</div>' + (current === undefined ? icon('chevron_right') : '') + '</button>';
}

function ownCountText(p) {
    const n = ownCount(p.Id);
    return (p.IsAdministrator ? 'Administrator · ' : '') + (n ? n + ' setting' + (n === 1 ? '' : 's') + ' of their own' : 'All server defaults');
}

function peopleHtml() {
    if (!state.people.length && !state.gone.length) return '<h2 class="sectionTitle">People</h2><p class="ssAreaIntro">Nobody on this server yet.</p>';
    if (!goneOf(state.person) && !personOf(state.person)) state.person = state.people.length ? state.people[0].Id : state.gone[0].Id;
    const p = personOf(state.person);
    const g = goneOf(state.person);
    const list = '<div class="paperList ssPeopleList">' + state.people.map(function (q) { return personRowHtml(q, !!p && sameId(q.Id, p.Id), ownCountText); }).join('')
        + state.gone.map(function (x) { return goneRowHtml(x, !!g && sameId(x.Id, g.Id)); }).join('') + '</div>';
    return '<h2 class="sectionTitle">People</h2><p class="ssAreaIntro">Pick a person to see what is set just for them. Everything else follows the server defaults in the other areas.</p>'
        + (state.gone.length ? cleanUpHtml() : '')
        + '<div class="ssPeopleLayout">' + list + '<div class="ssPerson">' + (g ? gonePersonHtml(g) : state.preview ? previewHtml(p) : personHtml(p)) + '</div></div>';
}

// ---------- people no longer on this server (SYNC-13) ----------

function goneOf(id) {
    return state.gone.find(function (x) { return sameId(x.Id, id); }) || null;
}

// A name for anyone the settings hold: theirs on the server, or the kept one, marked when they are gone.
function shownName(id, kept) {
    const p = personOf(id);
    if (p) return p.Name;
    return (kept || 'Someone') + ' (no longer on this server)';
}

function goneName(x) {
    return x.Name || 'Someone whose name wasn’t kept';
}

// What is kept for them, in words.
function keptText(x) {
    const parts = [];
    if (x.Settings) parts.push('their own settings');
    if (x.ScrobKey) parts.push('a Scrob key');
    if (x.SeerrAccount) parts.push('a Seerr account');
    if (x.HiddenTitles) parts.push(x.HiddenTitles + ' hidden title' + (x.HiddenTitles === 1 ? '' : 's'));
    return parts.length ? parts.join(', ') : 'nothing';
}

function goneRowHtml(x, current) {
    return '<button type="button" class="listItem listItem-button listItem-border" data-person="' + esc(x.Id) + '"' + (current ? ' aria-current="true"' : '') + '>'
        + icon('person_off')
        + '<div class="listItemBody two-line"><div class="listItemBodyText">' + esc(goneName(x)) + '</div>'
        + '<div class="listItemBodyText secondary ssWarn">No longer on this server</div>'
        + '<div class="listItemBodyText secondary">' + esc('Kept: ' + keptText(x)) + '</div></div></button>';
}

function cleanUpHtml() {
    const n = state.gone.length;
    return '<div class="ssButtons ssCleanUpBar"><span class="fieldDescription">' + esc(n === 1 ? 'One person is no longer on this server, but their settings are still kept.' : n + ' people are no longer on this server, but their settings are still kept.') + '</span>'
        + '<button is="emby-button" type="button" class="raised ssCleanUp"><span>Clean up…</span></button></div>';
}

function gonePersonHtml(x) {
    return '<div class="ssPersonHead"><h3>' + esc(goneName(x)) + ' <span class="ssWarn">(no longer on this server)</span></h3></div>'
        + '<p class="fieldDescription">Jellyfin no longer has this person, so nothing kept for them is used. Kept: ' + esc(keptText(x)) + '.</p>'
        + '<div class="ssButtons"><button is="emby-button" type="button" class="raised ssCleanUp"><span>Clean up…</span></button></div>';
}

// One clean-up for everyone no longer on this server; it asks first and says what goes.
function cleanUp(view) {
    if (changeCount()) {
        Dashboard.alert('Save or discard your changes first.');
        return;
    }
    const gone = state.gone.slice();
    if (!gone.length) return;
    const names = gone.map(goneName);
    const who = names.length === 1 ? names[0] : names.slice(0, -1).join(', ') + ' and ' + names[names.length - 1];
    const what = [];
    if (gone.some(function (x) { return x.Settings; })) what.push('their own settings, and their places as request manager or for Pre-release');
    const keys = gone.filter(function (x) { return x.ScrobKey; }).length;
    if (keys) what.push(keys === 1 ? 'a Scrob key' : keys + ' Scrob keys');
    const accounts = gone.filter(function (x) { return x.SeerrAccount; }).length;
    if (accounts) what.push(accounts === 1 ? 'a Seerr account pairing' : accounts + ' Seerr account pairings');
    const titles = gone.reduce(function (t, x) { return t + x.HiddenTitles; }, 0);
    if (titles) what.push(titles + ' hidden title' + (titles === 1 ? '' : 's'));
    what.push('when their apps last synced');
    confirmThen('Removed for ' + who + ', who ' + (gone.length === 1 ? 'is' : 'are') + ' no longer on this server: ' + what.join('; ')
        + '. Nobody still on this server is affected. This can’t be undone.',
    'Clean up?', function () {
        Dashboard.showLoadingMsg();
        call('POST', 'people/gone/clean-up', { Ids: gone.map(function (x) { return x.Id; }) }).then(function () {
            Dashboard.hideLoadingMsg();
            state.person = null;
            load(view);
        }).catch(function () {
            Dashboard.hideLoadingMsg();
            Dashboard.alert('Nothing was cleaned up: the server refused.');
        });
    });
}

function personHtml(p) {
    const own = state.personFilter === 'own';
    const count = ownCount(p.Id);
    let html = '<div class="ssPersonHead"><h3>' + esc(p.Name) + '</h3><button is="emby-button" type="button" class="raised ssPreviewButton"><span>' + icon('visibility') + ' Preview</span></button></div>'
        + '<p class="fieldDescription">' + (p.Devices || []).map(function (d) { return esc(deviceText(d)); }).join('<br>') + ((p.Devices || []).length ? '' : 'Hasn’t synced with this server yet.') + '</p>'
        + '<div class="ssButtons ssFilter" role="group" aria-label="Show">'
        + '<button is="emby-button" type="button" class="raised" data-filter="all" aria-pressed="' + !own + '"><span>All settings</span></button>'
        + '<button is="emby-button" type="button" class="raised" data-filter="own" aria-pressed="' + own + '"><span>Only their own (' + count + ')</span></button></div>';
    let lastArea = null;
    let shown = 0;
    PERSON.forEach(function (g) {
        const items = g.items.filter(function (i) { return !own || isOwn(i, p.Id); });
        if (!items.length) return;
        if (g.area !== lastArea) {
            html += '<h3 class="ssPersonArea">' + esc(areaOf(g.area).name) + '</h3>';
            lastArea = g.area;
        }
        html += '<div class="ssSection"><h4>' + esc(g.title) + '</h4>'
            + (g.admins && p.IsAdministrator ? '<p class="fieldDescription ssNote">' + esc(p.Name + ' is an administrator. ' + g.admins) + '</p>' : '')
            + items.map(function (i) { return personItemHtml(i, p.Id); }).join('') + '</div>';
        shown += items.length;
    });
    if (own && !shown) html += '<p class="fieldDescription">Nothing is set just for ' + esc(p.Name) + ': they get the server defaults.</p>';
    return html + hiddenHtml(p);
}

// ---------- Preview as this person (SYNC-22) ----------

// What the app receives, in words: [area, label, how]. how: choice (an empty value means they
// choose), yesno, order-home, order-tabs, order-library, list-home, list-library, trackers, seasons,
// rules, seerr; anything else reads as on/off or the text itself.
const PREVIEW = {
    CompanionRemoteKey: ['playback', 'Send to & Remote key'],
    ScrobApiKey: ['accounts', 'Scrob key'],
    ScrobUsername: ['accounts', 'Scrob user name'],
    ScrobBaseUrl: ['setup', 'Scrob address'],
    TmdbViaProxy: ['setup', 'TMDB through this server', 'yesno'],
    TmdbImagesViaProxy: ['setup', 'Pictures through this server’s cache', 'yesno'],
    TraktClientId: ['setup', 'Trakt app'],
    TraktClientSecret: ['setup', 'Trakt app secret'],
    SimklClientId: ['setup', 'Simkl app'],
    ShowMediaSourceBadges: ['look', 'Tag badges on posters'],
    MediaSourceBadgePosition: ['look', 'Badge position', 'choice'],
    BadgeStreamingLabel: ['look', 'Streaming badge (older apps)'],
    LocalCopyLabel: ['look', 'Local copy badge (older apps)'],
    TagRules: ['look', 'Tag rules', 'rules'],
    TagRulesManaged: ['look', 'Tag rules come from this server', 'yesno'],
    IncludeSeerrInHero: ['accounts', 'Seerr’s trending titles at the top of Home', 'choice', 'SeerrInHero'],
    RequestNotifications: ['accounts', 'Request notifications', 'choice'],
    DownloadsMobile: ['downloads', 'Downloads on phones and tablets', 'choice'],
    DownloadsTv: ['downloads', 'Downloads on TVs', 'choice'],
    DownloadsDesktop: ['downloads', 'Downloads on desktops', 'choice'],
    ShowCollectionRows: ['home', 'Collection rows on Home'],
    CollectionRowsSource: ['home', 'Collection rows from', 'source'],
    CollectionRowsTagName: ['home', 'Collection rows tag'],
    CollectionRowsTagLimit: ['home', 'Most rows from the tag'],
    SeerrBaseUrl: ['setup', 'Seerr address'],
    SeerrViaProxy: ['setup', 'Seerr through this server', 'yesno'],
    SeerrUserId: ['accounts', 'Seerr account', 'seerr'],
    SeerrShowTrending: ['accounts', 'Seerr trending rows'],
    ForgejoBaseUrl: ['setup', 'Developer server address'],
    ForgejoViaProxy: ['setup', 'Developer server through this server', 'yesno'],
    BetaSource: ['updates', 'Where Beta updates come from', 'choice'],
    AllowPrereleaseUpdates: ['updates', 'May use Pre-release builds', 'yesno'],
    UpdateChannel: ['updates', 'Update channel', 'choice'],
    CanManageRequests: ['perms', 'Request manager', 'yesno'],
    AutoCheckUpdates: ['updates', 'Check for updates on start-up', 'choice'],
    JellyfinPicturesForScrob: ['accounts', 'Jellyfin pictures for Scrob people', 'choice'],
    FocusPopOut: ['look', 'Focus pop-out', 'choice'],
    FocusGlow: ['look', 'Focus glow', 'choice'],
    KeepNavMobile: ['home', 'Keep the navigation: phones and tablets', 'choice'],
    KeepNavTv: ['home', 'Keep the navigation: TVs', 'choice'],
    KeepNavDesktop: ['home', 'Keep the navigation: desktops', 'choice'],
    SearchRows: ['home', 'Search: rows before anything is typed', 'choice'],
    RecentSearches: ['home', 'Search: recent searches', 'choice'],
    SplashScreenEnabled: ['look', 'Splash screen'],
    SplashScreenDurationSeconds: ['look', 'Splash screen length (seconds)'],
    MainNavTabOrder: ['home', 'Tabs', 'order-tabs'],
    HomeRowOrder: ['home', 'Home rows', 'order-home'],
    HomeHiddenRows: ['home', 'Hidden Home rows', 'list-home'],
    LibraryTabOrder: ['home', 'Library tabs', 'order-library'],
    LibraryHiddenTabs: ['home', 'Hidden library tabs', 'list-library'],
    ShowTraktIntegration: ['accounts', 'Trakt in the app'],
    ShowSimklIntegration: ['accounts', 'Simkl in the app'],
    TrackerCapabilities: ['accounts', 'What each tracker does', 'trackers'],
    AutoSkipIntro: ['playback', 'Skip intros'],
    AutoSkipCredits: ['playback', 'Skip credits'],
    ForceSkipMarkerFallback: ['playback', 'Guess when there are no markers'],
    AutoSkipDelay: ['playback', 'Wait before skipping (seconds)'],
    IntroPattern: ['playback', 'Intro pattern'],
    CreditsPattern: ['playback', 'Credits pattern'],
    LiveTvDefaultFavorites: ['look', 'Live TV opens on Favourites'],
    HideSpoilers: ['look', 'Hide spoilers'],
    EpisodeAction: ['look', 'Choosing an episode', 'choice'],
    DiscoveryMaxMovieCertification: ['accounts', 'Highest rating shown', 'choice'],
    DiscoveryExcludedGenres: ['accounts', 'Hidden genres'],
    DiscoveryWatchRegion: ['accounts', 'Streaming region'],
    DiscoveryStreamingPlatforms: ['accounts', 'Streaming platforms shown'],
    AllowStreamReplace: ['perms', 'Replace a stream-only title with a local copy', 'yesno'],
    AllowLibraryRefresh: ['perms', 'Refresh the library they’re looking at', 'yesno'],
    AllowRemoveAllAccounts: ['perms', 'Remove all accounts and profiles from a device', 'yesno'],
    ProfileManagement: ['perms', 'Manage profiles', 'choice'],
    RequestLabel: ['accounts', 'Request button name'],
    Request4kLabel: ['accounts', 'Second request button name'],
    AllowFixVersion: ['perms', 'Use “Fix this version”', 'yesno'],
    LockedByAdmin: ['perms', 'Locked by admin', 'yesno'],
    DefaultTracker: ['accounts', 'Default tracker', 'choice'],
    RowItemLimit: ['home', 'Titles per row', 'choice'],
    NavigationStyle: ['home', 'Sidebar style on TV and desktop', 'choice'],
    ClockEnabled: ['home', 'Clock on TV', 'choice'],
    ShowCompanionRemote: ['playback', 'Send to & Remote', 'choice'],
    CompanionRemoteHost: ['playback', 'Receive on TV and desktop', 'choice'],
    ClockFormat: ['home', 'Clock format', 'choice'],
    DiscoveryRestrictionsEnabled: ['accounts', 'Apply the rating and genre limits'],
    HideWatchedContent: ['look', 'Hide titles already watched (older apps)'],
    HideWatchedScope: ['look', 'Hide titles already watched', 'choice'],
    HideNotInterestedEverywhere: ['look', 'Hide “Not interested” titles everywhere'],
    SeasonalRows: ['home', 'Seasonal rows on Home and Discovery'],
    SeasonalRequestRows: ['home', 'Seasonal rows to request on Home'],
    SeasonalEffects: ['home', 'Seasonal effects'],
    Seasons: ['home', 'Seasons that are on', 'seasons'],
    ShowTraktComments: ['accounts', 'Trakt comments'],
    ShowTmdbComments: ['accounts', 'TMDB comments'],
    ShowScrobComments: ['accounts', 'Scrob comments'],
    ShowScrobRecommendations: ['accounts', 'Scrob recommendations row'],
    ShowScrobFriendsRatings: ['accounts', 'Friends’ Scrob ratings']
};

function homeRowLabel(id) {
    const row = state.homeRows.find(function (r) { return r.Id === id; });
    return row ? row.Label : id;
}

function labelsOf(value, labelOf) {
    const ids = splitList(value);
    return ids.length ? ids.map(labelOf).join(', ') : 'none';
}

function optionLabel(options, id) {
    const o = options.find(function (x) { return x[0] === id; });
    return o ? o[1] : id;
}

function previewValue(v) {
    const meta = PREVIEW[v.Name] || ['setup', v.Name];
    const x = v.Value;
    const how = meta[2];
    if (v.IsSecret) return x ? 'Set' : 'Not set';
    switch (how) {
        case 'order-home': return labelsOf(x, homeRowLabel);
        case 'list-home': return labelsOf(x, homeRowLabel);
        case 'order-tabs': return labelsOf(x, function (id) { return optionLabel(NAV_TABS, id); });
        case 'order-library':
        case 'list-library': return labelsOf(x, function (id) { return optionLabel(LIBRARY_TABS, id); });
        case 'trackers':
            return (x || []).length ? x.map(function (t) {
                return optionLabel(TRACKERS, String(t.Service).toLowerCase()) + ': ' + trackerText(t);
            }).join('; ') : 'none managed';
        case 'seasons':
            return (x || []).length ? x.map(function (s) {
                return optionLabel(SEASONS, s.Season) + ' (' + dayMonth(s.StartDay, s.StartMonth) + '–' + dayMonth(s.EndDay, s.EndMonth) + ')';
            }).join(', ') : 'none';
        case 'rules': {
            let rules = [];
            try { rules = JSON.parse(x || '[]'); } catch (e) { rules = []; }
            return rules.length ? rules.map(function (r) { return r.name || r.Name || r.label || '?'; }).join(', ') : 'none';
        }
        case 'source':
            return optionLabel([['collections', 'Their collections'], ['playlists', 'Their playlists'], ['tags', 'One tag']], x);
        case 'seerr':
            if (!x) return 'Not paired';
            return ((state.seerrUsers || []).find(function (u) { return u.Id === x; }) || { DisplayName: 'Seerr user ' + x }).DisplayName;
        default:
            break;
    }
    if (typeof x === 'boolean') return how === 'yesno' ? (x ? 'Yes' : 'No') : (x ? 'On' : 'Off');
    if (how === 'choice') {
        const f = findFieldByKey(meta[3] || v.Name);
        if (f && f.options && (x !== '' || f.options.some(function (o) { return o[0] === ''; }))) {
            const text = choiceText(f, x);
            return text === 'they choose' ? THEY_CHOOSE : text;
        }
        if (x === '' || x === 0) return THEY_CHOOSE;
    }
    return x === null || x === undefined || x === '' ? '—' : String(x);
}

function previewHtml(p) {
    const own = state.personFilter === 'own';
    let html = '<div class="ssPersonHead"><h3>What ' + esc(p.Name) + '’s app receives</h3><button is="emby-button" type="button" class="raised ssEditButton"><span>' + icon('edit') + ' Back to editing</span></button></div>'
        + '<p class="fieldDescription">Read-only. Their app picks this up the next time it syncs with this server.'
        + (changeCount() ? ' This shows what is saved: your unsaved changes aren’t in it yet.' : '') + '</p>'
        + '<div class="ssButtons ssFilter" role="group" aria-label="Show">'
        + '<button is="emby-button" type="button" class="raised" data-filter="all" aria-pressed="' + !own + '"><span>Everything</span></button>'
        + '<button is="emby-button" type="button" class="raised" data-filter="own" aria-pressed="' + own + '"><span>Only what’s set for them</span></button></div>';
    const preview = state.preview;
    if (preview.error) return html + '<p class="fieldDescription ssBad">' + esc(preview.error) + '</p>';
    if (!preview.values) return html + '<p class="fieldDescription">Loading…</p>';
    const values = preview.values.filter(function (v) { return !own || v.Source === 'person'; });
    AREAS.forEach(function (a) {
        const rows = values.filter(function (v) { return (PREVIEW[v.Name] || ['setup'])[0] === a.id; });
        if (!rows.length) return;
        html += '<h3 class="ssPersonArea">' + esc(a.name) + '</h3><div class="ssPreview">' + rows.map(function (v) {
            const mine = v.Source === 'person';
            return '<div class="ssPreviewRow"><span>' + esc((PREVIEW[v.Name] || ['', v.Name])[1]) + '</span><span class="ssPreviewValue">' + esc(previewValue(v)) + '</span>'
                + '<span class="fieldDescription' + (mine ? ' ssTag' : '') + '">' + (mine ? 'Set for them' : 'Server default') + '</span></div>';
        }).join('') + '</div>';
    });
    if (!values.length) html += '<p class="fieldDescription">Nothing is set just for ' + esc(p.Name) + '.</p>';
    return html;
}

function loadPreview(view) {
    const id = state.person;
    state.preview = { id: id };
    call('GET', 'people/' + encodeURIComponent(id) + '/preview').then(function (values) {
        if (!state.preview || state.preview.id !== id) return;
        state.preview.values = values;
        render(view);
    }).catch(function () {
        if (!state.preview || state.preview.id !== id) return;
        state.preview.error = 'The preview couldn’t be loaded.';
        render(view);
    });
}

// ---------- hidden titles (each person's "Not interested" and "Marked watched") ----------

const HIDDEN_LISTS = [['notInterested', 'Not interested', 'NotInterested'], ['markedWatched', 'Marked watched in Discovery', 'MarkedWatched']];

function hiddenHtml(p) {
    let html = '<h3 class="ssPersonArea">Hidden in Discovery</h3>';
    if (state.hidden === null) return html + '<p class="fieldDescription">Loading…</p>';
    if (state.hidden === false) return html + '<p class="fieldDescription ssBad">The hidden titles couldn’t be loaded.</p>';
    const mine = state.hidden.find(function (u) { return sameId(u.UserId, p.Id); }) || {};
    let any = false;
    HIDDEN_LISTS.forEach(function (l) {
        const entries = mine[l[2]] || [];
        if (!entries.length) return;
        any = true;
        html += '<div class="ssSection"><h4>' + esc(l[1]) + ' (' + entries.length + ')'
            + '<button is="emby-button" type="button" class="raised ssClearHidden" data-list="' + l[0] + '"><span>Clear all…</span></button></h4><div class="ssRows">'
            + entries.map(function (e) {
                const show = e.Key.indexOf('s:') === 0;
                const id = e.Key.substring(2);
                const name = e.Title || state.hiddenNames[e.Key] || (show ? 'Show' : 'Movie') + ' #' + id;
                return '<div class="ssRow"><a is="emby-linkbutton" class="ssGrow" target="_blank" rel="noopener noreferrer" href="https://www.themoviedb.org/' + (show ? 'tv' : 'movie') + '/' + esc(id) + '">' + esc(name) + '</a>'
                    + '<button is="paper-icon-button-light" type="button" class="ssRemoveHidden" data-list="' + l[0] + '" data-key="' + esc(e.Key) + '" title="Show it again" aria-label="Show it again">' + icon('delete') + '</button></div>';
            }).join('') + '</div></div>';
    });
    if (!any) html += '<p class="fieldDescription">' + esc(p.Name) + ' hasn’t hidden anything.</p>';
    else html += '<p class="fieldDescription">Changes here apply at once; they aren’t part of Save.</p>';
    return html;
}

function loadHidden(view) {
    call('GET', 'hidden').then(function (all) {
        state.hiddenLoading = false;
        state.hidden = all || [];
        resolveHiddenNames(view);
        if (state.area === 'people') render(view);
    }).catch(function () {
        state.hiddenLoading = false;
        state.hidden = false;
        if (state.area === 'people') render(view);
    });
}

// Titles the app saved without a name (a Discovery mark carries only the TMDB id) are looked
// up through this server's TMDB proxy, when it has a key.
function resolveHiddenNames(view) {
    if (!state.secretsSet.TmdbApiKey) return;
    (state.hidden || []).forEach(function (u) {
        HIDDEN_LISTS.forEach(function (l) {
            (u[l[2]] || []).forEach(function (e) {
                if (e.Title || state.hiddenNames[e.Key] !== undefined) return;
                state.hiddenNames[e.Key] = '';
                const kind = e.Key.indexOf('s:') === 0 ? 'tv' : 'movie';
                ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('ScrunchSync/v1/tmdb/3/' + kind + '/' + encodeURIComponent(e.Key.substring(2))), dataType: 'json' })
                    .then(function (data) {
                        state.hiddenNames[e.Key] = (data && (data.title || data.name)) || '';
                        if (state.area === 'people') render(view);
                    }).catch(function () { /* keep "Movie #id" */ });
            });
        });
    });
}

function removeHidden(view, path) {
    call('DELETE', 'hidden/' + path).then(function () { loadHidden(view); })
        .catch(function () { Dashboard.alert('It couldn’t be removed. Try again.'); });
}

// ---------- Overview (SYNC-24) ----------

const CONNECTIONS = [
    ['seerr', 'Seerr', function (d, s) { return !!(d.SeerrBaseUrl && s.SeerrApiKey); }, function (d, s) { return d.SeerrBaseUrl ? (s.SeerrApiKey ? '' : 'No API key yet') : 'Not set'; }],
    ['tmdb', 'TMDB', function (d, s) { return !!s.TmdbApiKey; }, function () { return 'No key yet'; }],
    ['scrob', 'Scrob', function (d) { return !!d.ScrobBaseUrl; }, function () { return 'Not set'; }],
    ['trakt', 'Trakt app', function (d) { return !!d.TraktClientId; }, function () { return 'Not set'; }],
    ['forgejo', 'Developer server', function (d, s) { return !!(d.ForgejoBaseUrl && s.ForgejoApiKey); }, function () { return 'Not set (only for the Scrunchee developer)'; }]
];

function overviewHtml() {
    const d = state.original || {};
    const s = state.secretsSet || {};
    const connections = CONNECTIONS.map(function (c) {
        const set = c[2](d, s);
        const result = state.tests[c[0]];
        const status = result ? result.Message : (set ? 'Set up. Test it to check it answers.' : c[3](d, s));
        return '<div class="listItem listItem-border">' + icon(set ? 'cloud_done' : 'cloud_off')
            + '<div class="listItemBody two-line"><div class="listItemBodyText">' + esc(c[1]) + '</div>'
            + '<div class="listItemBodyText secondary"><span class="ssTestResult' + (result ? (result.Ok ? ' ssGood' : ' ssBad') : '') + '" data-test-result="' + c[0] + '">' + esc(status) + '</span></div></div>'
            + (set ? '<button is="emby-button" type="button" class="raised ssTest" data-service="' + c[0] + '"><span>Test</span></button>' : '<button type="button" class="ssLink" data-area="setup">Set up</button>')
            + '</div>';
    }).join('');
    const people = state.people.map(function (p) { return personRowHtml(p, undefined, syncedText); }).join('')
        + state.gone.map(function (x) { return goneRowHtml(x, false); }).join('');
    return '<h2 class="sectionTitle">Overview</h2><p class="ssAreaIntro">Set the Scrunchee app up for everyone on this server in one place. The areas follow the app’s own Settings; each holds the server default for everyone. Each person’s own settings are under People.</p>'
        + '<div class="ssSection"><h3>Connections</h3><div class="paperList">' + connections + '</div></div>'
        + '<div class="ssSection"><h3>People</h3><p class="fieldDescription">When each person’s app last synced with this server, and which version it runs.</p><div class="paperList">' + (people || '<p class="fieldDescription">Nobody yet.</p>') + '</div></div>';
}

// Under an area setting: who has their own value for it, with a link to them in People.
function exceptionsHtml(f) {
    const key = fieldKeys(f)[0];
    if (!key) return '';
    const items = PERSON_ITEMS.filter(function (i) { return i.server === key || (Array.isArray(i.server) && i.server.indexOf(key) !== -1); });
    if (!items.length) return '';
    const who = state.people.filter(function (p) { return items.some(function (i) { return isOwn(i, p.Id); }); });
    if (!who.length) return '';
    const names = who.map(function (p) { return '<button type="button" class="ssLink" data-person="' + esc(p.Id) + '">' + esc(p.Name) + '</button>'; });
    const list = names.length === 1 ? names[0] : names.slice(0, -1).join(', ') + ' and ' + names[names.length - 1];
    return '<div class="fieldDescription ssExceptions">' + list + (who.length === 1 ? ' has' : ' have') + ' their own setting.</div>';
}

// ---------- People: changes ----------

function onPersonField(view, e) {
    const input = e.target.closest('[data-pitem]');
    if (!input) return false;
    const item = PERSON_ITEMS[parseInt(input.getAttribute('data-pitem'), 10)];
    const id = state.person;
    const typing = e.type === 'input';
    if (input.tagName === 'SELECT' && typing) return true;
    if (input.type === 'checkbox' && typing) return true;
    const field = input.getAttribute('data-pfield');
    if (field) {
        const r = recordOf(item.list, id);
        if (!r) return true;
        const f = item.fields.find(function (x) { return x.field === field; });
        const errorKey = 'person:' + item.list + ':' + field;
        if (f.kind === 'check') r[field] = input.checked;
        else if (f.kind === 'number') {
            const n = Number(input.value);
            const ok = input.value !== '' && Number.isInteger(n) && n >= f.min && n <= f.max;
            setError(errorKey, ok ? null : 'Enter a whole number from ' + f.min + ' to ' + f.max + '.');
            if (ok) r[field] = n;
        } else if (f.kind === 'choice') r[field] = input.value;
        else {
            r[field] = input.value.trim();
            if (f.check === 'pattern') setError(errorKey, checkPattern(r[field]));
        }
        showError(view.querySelector('.ssMain'), errorKey);
        changed();
        // A choice can show or hide the fields below it.
        if (f.kind === 'choice' && !typing) renderPerson(view);
        return true;
    }
    const v = input.type === 'checkbox' ? (input.checked ? 'yes' : '') : input.value;
    switch (item.kind) {
        case 'member': {
            const list = (state.draft[item.list] || []).filter(function (x) { return !sameId(x, id); });
            if (v) list.push(id);
            state.draft[item.list] = list;
            break;
        }
        case 'text': {
            let text = v.trim();
            if (item.upper) text = text.toUpperCase();
            ensureRecord(item.list, id)[item.field] = text;
            tidy(item.list, id);
            break;
        }
        case 'bool':
            ensureRecord(item.list, id)[item.field] = v === '' ? null : v === 'on';
            tidy(item.list, id);
            break;
        case 'pick':
            ensureRecord(item.list, id)[item.field] = v;
            tidy(item.list, id);
            break;
        case 'single':
            if (v === '') dropRecord(item.list, id);
            else ensureRecord(item.list, id, {})[item.field] = item.number ? parseInt(v, 10) : item.bool ? v === 'true' : v;
            break;
        case 'own':
        case 'editor':
            if (v === '') dropRecord(item.list, id);
            else if (!recordOf(item.list, id)) ensureRecord(item.list, id, item.start ? item.start() : startFromServer(item));
            else if (item.start) Object.assign(recordOf(item.list, id), item.start());
            break;
        default:
            return true;
    }
    changed();
    if (!typing) renderPerson(view);
    return true;
}

// A whole record starts as a copy of the server's values.
function startFromServer(item) {
    const start = {};
    item.fields.forEach(function (f) { start[f.field] = f.from ? state.draft[f.from] : ''; });
    return start;
}

function resetPersonItem(view, item) {
    const id = state.person;
    if (item.kind === 'pick' || item.kind === 'text') {
        const r = recordOf(item.list, id);
        if (r) r[item.field] = '';
        tidy(item.list, id);
    } else if (item.kind === 'bool') {
        const r = recordOf(item.list, id);
        if (r) r[item.field] = null;
        tidy(item.list, id);
    } else {
        dropRecord(item.list, id);
    }
    changed();
    renderPerson(view);
}

// Draws the person again where they are on the page, without scrolling to the top.
function renderPerson(view) {
    const y = window.scrollY;
    render(view);
    window.scrollTo(0, y);
}

function areaHtml(a) {
    if (a.id === 'overview') return overviewHtml();
    if (a.id === 'people') return peopleHtml();
    if (a.id === 'about') return aboutHtml();
    const intro = a.intro || 'Server defaults for everyone. A setting made for one person wins over these.';
    return '<h2 class="sectionTitle">' + esc(a.name) + '</h2><p class="ssAreaIntro">' + esc(intro) + '</p>' + a.sections.map(sectionHtml).join('');
}

function render(view) {
    const a = areaOf(state.area) || AREAS[0];
    view.querySelector('.ssSide').innerHTML = AREAS.map(function (x) {
        return '<button type="button" class="listItem listItem-button" data-area="' + x.id + '"' + (x.id === a.id ? ' aria-current="page"' : '') + '>'
            + icon(x.icon) + '<div class="listItemBody"><div class="listItemBodyText">' + esc(x.name) + '</div></div></button>';
    }).join('');
    view.querySelector('.ssMenuCurrent').textContent = a.name;
    const main = view.querySelector('.ssMain');
    if (state.loaded && a.id === 'people' && state.hidden === null && !state.hiddenLoading) {
        state.hiddenLoading = true;
        loadHidden(view);
    }
    main.innerHTML = state.loaded ? areaHtml(a) : '<p class="fieldDescription">Loading…</p>';
    if (state.loaded) {
        main.querySelectorAll('.ssEditor').forEach(function (el) {
            const f = findField(el.getAttribute('data-editor'), el.getAttribute('data-field-key'));
            if (EDITORS[f.editor].wire) EDITORS[f.editor].wire(el, f, view);
        });
    }
    updateSaveBar(view);
}

function showError(main, key) {
    if (!main) return;
    const el = main.querySelector('[data-error-for="' + key + '"]');
    if (!el) return;
    const message = state.errors[key] || state.problems[key] || '';
    el.textContent = message;
    el.hidden = !message;
}

let currentView = null;

function changed() {
    if (currentView) updateSaveBar(currentView);
}

function updateSaveBar(view) {
    const bar = view.querySelector('.ssSaveBar');
    const count = changeCount();
    const errors = Object.keys(state.errors).length;
    bar.hidden = !count && !state.message;
    const text = state.message
        || (errors ? 'Fix the marked settings before saving. ' : '') + count + ' unsaved change' + (count === 1 ? '' : 's');
    bar.querySelector('.ssSaveText').textContent = text;
    bar.querySelector('.ssSave').disabled = !count;
    bar.querySelector('.ssDiscard').disabled = !count;
}

// ---------- loading and saving ----------

function useSettings(settings) {
    state.original = settings;
    state.draft = clone(settings);
    state.secretsSet = settings.SecretsSet || {};
    delete state.draft.SecretsSet;
    delete state.original.SecretsSet;
    state.clear = new Set();
    state.errors = {};
    state.problems = {};
}

function load(view) {
    state.loaded = false;
    state.preview = null;
    state.hidden = null;
    state.hiddenNames = {};
    render(view);
    Promise.all([
        call('GET', 'settings'),
        call('GET', 'people'),
        call('GET', 'home-rows').catch(function () { return []; }),
        call('GET', 'tags').catch(function () { return []; }),
        call('GET', 'people/gone').catch(function () { return []; }),
        call('GET', 'about').catch(function () { return null; })
    ]).then(function (r) {
        useSettings(r[0]);
        state.people = r[1];
        state.homeRows = r[2];
        state.tags = r[3];
        state.gone = r[4] || [];
        state.version = r[5] && r[5].Version;
        state.loaded = true;
        console.log(LOG, 'loaded', Object.keys(state.draft).length, 'setting(s),', state.people.length, 'people');
        render(view);
        loadSeerrUsers(view);
    }).catch(function (err) {
        console.error(LOG, 'loading failed', err && err.status);
        view.querySelector('.ssMain').innerHTML = '<p class="fieldDescription ssBad">The settings couldn’t be loaded. Only administrators can open this page.</p>';
    });
}

// The Seerr account list, when Seerr is set up; a plain id field otherwise.
function loadSeerrUsers(view) {
    state.seerrUsers = null;
    if (!seerrReady()) return;
    call('GET', 'seerr-users').then(function (users) {
        state.seerrUsers = users;
        const editor = view.querySelector('.ssEditor[data-editor="seerrLinks"]');
        if (editor) renderEditor(editor);
    }).catch(function () { state.seerrUsers = null; });
}

function save(view) {
    if (Object.keys(state.errors).length) {
        const first = Object.keys(state.errors)[0];
        const area = AREAS.find(function (a) { return (a.sections || []).some(function (s) { return s.fields.some(function (f) { return fieldKeys(f).indexOf(first) !== -1; }); }); });
        if (area && area.id !== state.area) {
            state.area = area.id;
            render(view);
        }
        Dashboard.alert('Nothing was saved. ' + Object.keys(state.errors).map(function (k) { return state.errors[k]; }).join(' '));
        return;
    }
    const body = {};
    changedKeys().forEach(function (k) { body[k] = state.draft[k]; });
    if (state.clear.size) body.ClearSecrets = Array.from(state.clear);
    // DERIVED: kept in step for apps older than the scope.
    if ('HideWatchedScope' in body) body.HideWatchedContent = body.HideWatchedScope !== 'off' && body.HideWatchedScope !== '';
    Dashboard.showLoadingMsg();
    call('POST', 'settings', body).then(function (saved) {
        Dashboard.hideLoadingMsg();
        console.log(LOG, 'saved', Object.keys(body).length, 'setting(s)');
        useSettings(saved);
        state.message = '';
        Dashboard.processPluginConfigurationUpdateResult();
        if ('CacheMaxSizeMb' in body || 'CacheImageTargetKb' in body) {
            call('POST', 'cache/trim').catch(function () { /* applied at the next store instead */ });
        }
        render(view);
        if ('SeerrBaseUrl' in body || 'SeerrApiKey' in body || body.ClearSecrets) loadSeerrUsers(view);
    }).catch(function (err) {
        Dashboard.hideLoadingMsg();
        console.error(LOG, 'save failed', err && err.status);
        const reasons = err && typeof err.json === 'function' ? err.json().catch(function () { return null; }) : Promise.resolve(null);
        reasons.then(function (answer) {
            const problems = (answer && answer.Problems) || [];
            state.problems = {};
            problems.forEach(function (p) { state.problems[p.Setting] = p.Message; });
            render(view);
            Dashboard.alert(problems.length
                ? 'Nothing was saved. ' + problems.map(function (p) { return p.Message; }).join(' ')
                : 'Nothing was saved: the server didn’t accept the changes.');
        });
    });
}

function discard(view) {
    state.draft = clone(state.original);
    state.clear = new Set();
    state.errors = {};
    state.problems = {};
    state.message = '';
    render(view);
}

// ---------- tests ----------

function testService(view, service) {
    const d = state.draft;
    const body = {
        seerr: { BaseUrl: d.SeerrBaseUrl, ApiKey: d.SeerrApiKey },
        tmdb: { ApiKey: d.TmdbApiKey },
        trakt: { ClientId: d.TraktClientId },
        scrob: { BaseUrl: d.ScrobBaseUrl },
        forgejo: { BaseUrl: d.ForgejoBaseUrl, ApiKey: d.ForgejoApiKey }
    }[service];
    const showing = function () { return view.querySelector('[data-test-result="' + service + '"]'); };
    const result = showing();
    if (result) {
        result.className = 'ssTestResult';
        result.textContent = 'Testing…';
    }
    call('POST', 'test/' + service, body).then(function (answer) {
        state.tests[service] = answer;
    }).catch(function () {
        state.tests[service] = { Ok: false, Message: 'The test couldn’t be run.' };
    }).then(function () {
        // Looked up again: the area may have been drawn anew while the test ran.
        const r = state.tests[service];
        const now = showing();
        if (!now) return;
        now.className = 'ssTestResult ' + (r.Ok ? 'ssGood' : 'ssBad');
        now.innerHTML = icon(r.Ok ? 'check_circle' : 'error') + esc(r.Message);
    });
}

// ---------- the page ----------

function onField(view, e) {
    const input = e.target.closest('[data-key]');
    if (!input) return;
    const key = input.getAttribute('data-key');
    const kind = input.getAttribute('data-kind');
    let value;
    if (kind === 'check') {
        value = input.checked;
    } else if (kind === 'number') {
        const f = findFieldByKey(key);
        const n = Number(input.value);
        const ok = input.value !== '' && Number.isInteger(n) && n >= f.min && n <= f.max;
        setError(key, ok ? null : 'Enter a whole number from ' + f.min + ' to ' + f.max + '.');
        value = ok ? n : state.draft[key];
    } else if (kind === 'choice' && input.getAttribute('data-number')) {
        value = parseInt(input.value, 10) || 0;
    } else {
        value = input.value;
        if (input.getAttribute('data-upper')) value = value.toUpperCase();
        if (kind === 'text') value = value.trim();
        const check = input.getAttribute('data-check');
        if (check) setError(key, check === 'address' ? checkAddress(value) : checkPattern(value));
    }
    delete state.problems[key];
    state.draft[key] = value;
    showError(view.querySelector('.ssMain'), key);
    if (key === 'DiscoveryWatchRegion' && e.type === 'change') {
        const picker = view.querySelector('.ssEditor[data-editor="platforms"]');
        if (picker) {
            renderEditor(picker);
            EDITORS.platforms.wire(picker, findField('platforms'), view);
        }
    }
    updateSaveBar(view);
}

function findFieldByKey(key) {
    for (const a of AREAS) {
        for (const s of a.sections || []) {
            const f = s.fields.find(function (x) { return x.key === key; });
            if (f) return f;
        }
    }
    return null;
}

let watchingUnload = false;

// Clicks in People and Overview: choosing a person, Preview, the filter, Reset, hidden titles.
function peopleClick(view, e) {
    const person = e.target.closest('[data-person]');
    if (person) {
        state.person = person.getAttribute('data-person');
        state.preview = null;
        const wasPeople = state.area === 'people';
        state.area = 'people';
        render(view);
        if (!wasPeople) window.scrollTo(0, 0);
        else if (window.matchMedia('(max-width: 50em)').matches) view.querySelector('.ssPerson').scrollIntoView();
        return true;
    }
    if (e.target.closest('.ssCleanUp')) {
        cleanUp(view);
        return true;
    }
    if (e.target.closest('.ssPreviewButton')) {
        loadPreview(view);
        renderPerson(view);
        return true;
    }
    if (e.target.closest('.ssEditButton')) {
        state.preview = null;
        renderPerson(view);
        return true;
    }
    const filter = e.target.closest('[data-filter]');
    if (filter) {
        state.personFilter = filter.getAttribute('data-filter');
        renderPerson(view);
        return true;
    }
    const reset = e.target.closest('[data-preset]');
    if (reset) {
        resetPersonItem(view, PERSON_ITEMS[parseInt(reset.getAttribute('data-preset'), 10)]);
        return true;
    }
    const clearHidden = e.target.closest('.ssClearHidden');
    if (clearHidden) {
        const list = HIDDEN_LISTS.find(function (l) { return l[0] === clearHidden.getAttribute('data-list'); });
        const name = personName(state.person);
        confirmThen('Every title on ' + name + '’s “' + list[1] + '” list shows again in Discovery. This can’t be undone.', 'Clear the whole list?', function () {
            removeHidden(view, encodeURIComponent(state.person) + '/' + list[0]);
        });
        return true;
    }
    const removeOne = e.target.closest('.ssRemoveHidden');
    if (removeOne) {
        removeHidden(view, encodeURIComponent(state.person) + '/' + removeOne.getAttribute('data-list') + '/' + encodeURIComponent(removeOne.getAttribute('data-key')));
        return true;
    }
    return false;
}

// The theme's page colour, for the save bar: Jellyfin paints it on the background layer or the
// document, not on the page itself.
function themeBackground() {
    const layers = [document.querySelector('.backgroundContainer'), document.documentElement, document.body];
    for (let i = 0; i < layers.length; i++) {
        const colour = layers[i] ? getComputedStyle(layers[i]).backgroundColor : '';
        if (colour && colour !== 'transparent' && !/^rgba\(.*,\s*0\)$/.test(colour)) return colour;
    }
    return 'Canvas';
}

export default function (view) {
    currentView = view;
    const main = view.querySelector('.ssMain');

    view.querySelector('.ssSide').addEventListener('click', function (e) {
        const b = e.target.closest('[data-area]');
        if (!b) return;
        state.area = b.getAttribute('data-area');
        view.classList.remove('ssMenuOpen');
        view.querySelector('.ssMenuButton').setAttribute('aria-expanded', 'false');
        render(view);
        window.scrollTo(0, 0);
    });
    view.querySelector('.ssMenuButton').addEventListener('click', function () {
        const open = !view.classList.contains('ssMenuOpen');
        view.classList.toggle('ssMenuOpen', open);
        this.setAttribute('aria-expanded', String(open));
    });
    main.addEventListener('click', function (e) {
        if (peopleClick(view, e)) return;
        const area = e.target.closest('[data-area]');
        if (area) {
            state.area = area.getAttribute('data-area');
            render(view);
            window.scrollTo(0, 0);
            return;
        }
        const test = e.target.closest('.ssTest');
        if (test) {
            testService(view, test.getAttribute('data-service'));
            return;
        }
        const clear = e.target.closest('[data-clear]');
        if (clear) {
            state.clear.add(clear.getAttribute('data-clear'));
            state.draft[clear.getAttribute('data-clear')] = '';
            render(view);
            return;
        }
        const unclear = e.target.closest('[data-unclear]');
        if (unclear) {
            state.clear.delete(unclear.getAttribute('data-unclear'));
            render(view);
        }
    });
    main.addEventListener('input', function (e) { if (!onPersonField(view, e)) onField(view, e); });
    main.addEventListener('change', function (e) { if (!onPersonField(view, e)) onField(view, e); });
    view.querySelector('.ssSave').addEventListener('click', function () { save(view); });
    view.querySelector('.ssDiscard').addEventListener('click', function () { discard(view); });

    // Unsaved changes are kept when leaving the page and coming back; closing the tab asks first.
    if (!watchingUnload) {
        watchingUnload = true;
        window.addEventListener('beforeunload', function (e) {
            if (changeCount()) {
                e.preventDefault();
                e.returnValue = '';
            }
        });
    }

    view.addEventListener('viewshow', function () {
        currentView = view;
        view.style.setProperty('--ssBg', themeBackground());
        if (state.loaded && changeCount()) {
            state.message = 'You have unsaved changes from before.';
            render(view);
            state.message = '';
            return;
        }
        load(view);
    });
}
