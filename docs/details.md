# Scrunchee Sync in detail

The longer version of the [README](../README.md): what's on each page, what each person can see, how the cache works, and the API.

## Where it fits

![Scrunchee on phone, TV and PC, your server at home with Jellyfin, both plugins, Seerr and Scrob, and the internet](overview.png)

Solid means needed, dotted means optional.

## The settings page

**Dashboard → Scrunchee Sync** (also under **Dashboard → Plugins**).  The areas on the left follow the app's own Settings, so a setting sits where you would look for it in the app.  On a phone they fold behind one menu button.

- **Overview**: whether Seerr, TMDB, Scrob, the Trakt app and the developer server are set up (each with **Test**), and when each person's app last synced and which version it runs.
- **Look & feel**: splash screen, tag rules (badges on posters and what happens on download), viewing defaults (Live TV favourites, spoilers, what tapping an episode does, hiding watched and "Not interested" titles), and on TV and desktop how much a focused poster grows and whether it glows.
- **Home and navigation**: Home row order and length, seasonal content, the menu and library tab order, the navigation style, whether content pages keep the navigation (per kind of device), the TV clock, and what the Search page shows before anything is typed.
- **Playback**: auto-skip for intros and credits, and Send to & Remote.
- **Downloads**: whether downloads are offered on phones and tablets, TVs and desktops.
- **Accounts and services**: Discovery limits, the request buttons and notifications, trackers and comments.
- **Updates**: the update channel, whether the app checks on startup, where Beta builds come from, and who gets Pre-release builds.
- **Who can do what**: the permissions listed above, request managers, and *Locked by admin*.
- **People**: pick a person to see and change what is set just for them.  Each choice reads *Server default (…)* with the server's value, or is set for them, or is left for them to choose in the app; *Only their own* lists just their exceptions.  **Preview** shows exactly what their app receives at its next sync, and the titles they have hidden in Discovery can be shown again from here.  People removed from Jellyfin whose settings, Scrob key or hidden titles are still kept are marked *no longer on this server*, and one **Clean up** (it asks first) removes all of it.
- **Settings**: the connections, each with a **Test** button: Seerr (address, API key, each person's Seerr account), TMDB (key and the shared cache), your own Trakt and Simkl app keys, Scrob (address and each person's API key), the Send to & Remote key reset, the developer server, and a danger zone.
- **About**: the version running, what the plugin does, and links to its GitHub repository, to NFO Manager and to the Scrunchee app.

Each area holds the server default for everyone; under a setting, the page names anyone who has their own.  Service keys are write-only: the page shows whether one is set, never the key itself.  Leave the field blank to keep it, or use **Clear**.  Changes are kept while you move between areas; the bar at the bottom says how many there are, and **Save** sends only those.

## Security: what every profile can see

The app connects to Trakt and Simkl itself, so **every signed-in Jellyfin profile receives those shared app keys**: the Trakt client id and secret, and the Simkl client id.  No one's Trakt or Simkl sign-in is stored on the server.

**The TMDB key and the Forgejo token are never sent to the app.**  The app asks the plugin, and the plugin asks TMDB (`/ScrunchSync/v1/tmdb/3/…`, pictures at `/ScrunchSync/v1/tmdb/image/…`) or Forgejo (`/ScrunchSync/v1/forgejo/…`) with the key added.  Only what the app needs is passed on: for TMDB, trailers, cast, reviews, studio and network details and logos, and genre browsing; for Forgejo, the Scrunchee repository's releases and labels, release files, and filing a log as an issue.  Nothing else the Forgejo token can reach (other repositories, settings) is passed on.  A release file is fetched only when Forgejo lists it in that release, and Forgejo's answers reach the app without e-mail addresses (after filing a log, the app gets back only the issue's number and address).

**Seerr's API key is never sent to the app.**  It is a full Seerr admin key, so the app reaches Seerr through the plugin instead (`/ScrunchSync/v1/seerr/api/v1/`).  Each call goes out as the caller's own Seerr account (the one paired to them on the settings page), so Seerr applies that account's permissions.  Only what the app needs is passed on: browsing, search, title and person details, the Radarr/Sonarr choices for a request, the person's own account, the list of requests, and making a request.  Seerr's settings, users and other admin calls are refused.  The one call made as Seerr's admin account is the list of everyone's requests (the app's *Server Requests*), showing only who each requester is (id, names, picture): no e-mail addresses or other account details.  The plugin's calls to Seerr, and to Radarr and Sonarr with the keys Seerr holds for them, don't follow redirects, so a key can't be carried to another address, and their answers are read only up to 16 MB.  A profile that isn't paired to a Seerr account can't use Seerr at all.

Answers passed on from these services are marked as data only (`nosniff`, and a sandbox for anything that could open as a page), and what the app sends is refused as soon as it passes the size limit.

Send to & Remote: the plugin creates one random secret for the server the first time it loads, and gives each signed-in person their own remote key derived from it.  The app's devices signed in as that person use it to find and trust each other on the network; another person's devices, or anything else on the network, cannot work it out.  The secret itself is never sent to the app.  If a phone is lost, or a device shouldn't have remote control any more, **Reset everyone's remote keys** (Settings → Send to & Remote) replaces the secret: everyone's devices get a new key the next time they sync with the server, and the old keys stop working (disabling the Jellyfin user or changing a password doesn't do this on its own).  Without the plugin, the app pairs devices with a code shown on the TV instead.

A person's own Scrob API key and remote key are only ever returned to that person: the plugin takes their identity from their Jellyfin session, never from a parameter.  Admin-only endpoints require a Jellyfin administrator.  Keys are stored in the plugin's configuration file on the server, protected by the server's own access controls, not encrypted.  The settings page in the Jellyfin dashboard, which only administrators can open, uses the plugin's own administrator-only settings endpoint (`/ScrunchSync/v1/admin/settings`).  Service keys (TMDB, Seerr, Forgejo, the Trakt client secret and each person's Scrob key) are write-only there: the page learns only whether each is set, a key left blank keeps the saved one, and Clear removes it.  The Send to & Remote secret isn't sent to the page at all, and a save never changes it.  Jellyfin's own plugin-configuration API still shows the keys to administrators, as does the configuration file on the server.  The page's Test buttons and "Preview as this person" never show a key either.

## Shared cache

What the plugin fetches from TMDB and Forgejo for the app is kept in Jellyfin's cache folder (`<cache>/scrunchee-sync`) and shared by every device: a picture or title one device has loaded is answered from disk for the next, and each app update is downloaded from Forgejo once (at most two updates are fetched at a time; a device asking for one already being fetched waits for it).  Answers are refreshed after a while (release lists after 5 minutes, reviews after 6 hours, most TMDB details after a day); pictures and update files don't change, so they stay until space is needed.  Pictures are shrunk toward a size you choose (100 KB each by default) the same way the NFO Manager shrinks artwork: Jellyfin's image encoder lowers the quality, then the width, until a picture fits, and smaller pictures are left alone.  The first device to load a picture gets the original, passed on as it arrives from TMDB while it is saved, and the smaller copy is made in the background.  Set the sizes under **Settings → TMDB** (2 GB in total by default; 0 for the picture size keeps pictures as TMDB sends them).  When it is full, what was used longest ago is removed first.  0 turns it off, and the app then loads TMDB pictures straight from TMDB.  The same section shows how much is in use and can empty it.

## API

`GET /ScrunchSync/v1/keys`, called as the signed-in Jellyfin user, returns that person's resolved settings and the shared keys described above.  `/ScrunchSync/v1/seerr/api/v1/…`, `/ScrunchSync/v1/tmdb/…` and `/ScrunchSync/v1/forgejo/…` pass the app's Seerr, TMDB and Forgejo calls on, as described under Security.  The other endpoints under `/ScrunchSync/v1/` serve the app's Seerr, library-scan and hidden-titles features; those under `/ScrunchSync/v1/admin/` serve the settings page and need an administrator.
