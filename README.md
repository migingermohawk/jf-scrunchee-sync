# Scrunchee Sync

[![Version](https://img.shields.io/github/v/release/migingermohawk/jf-scrunchee-sync?label=version&color=6d3b7a)](https://github.com/migingermohawk/jf-scrunchee-sync/releases)
![C# on .NET 9](https://img.shields.io/badge/C%23-.NET_9-512BD4?logo=dotnet&logoColor=white)
[![Jellyfin 10.11](https://img.shields.io/badge/Jellyfin-10.11-00A4DC?logo=jellyfin&logoColor=white)](#install)
[![Licence: GPL-3.0](https://img.shields.io/badge/licence-GPL--3.0-blue)](LICENSE)

A Jellyfin plugin that sets up the [Scrunchee](https://github.com/migingermohawk/scrunchee) app for you and your family.  It goes with the app, and doesn't do anything without it.

![The settings page, and the app picking its settings up on a phone](docs/settings.png)

## Why it exists

Scrunchee can connect to a lot of things: Seerr, Scrob, TMDB, Trakt, Simkl.  Each one wants an address or a long key, and typing those in with a TV remote is horrible.  Doing it again on every phone and TV, for the whole family, just isn't going to happen.

So this keeps all of that on your Jellyfin server instead.  You set it up once, on one page in the Jellyfin dashboard.  When someone signs in to the app, it picks up everything it needs.  The same goes for the app's settings: change one here and everyone gets it the next time their app syncs.  If someone needs something different, you can change it just for them.

## What it does

- **Settings for everyone**: how the app looks, the rows on Home, playback, downloads, comments, updates and more
- **Different settings per person**: pick someone and change only what they need.  Preview shows you exactly what their app will get
- **Let people choose, or don't**: leave a setting up to them, set a default they can take over in the app, or lock it
- **Who can do what**: requests, library scans, managing profiles, deleting files
- **Connects your services once**: Seerr, TMDB, Scrob, Trakt and Simkl, with Test buttons so you know they work
- **Keeps keys on the server**: your Seerr and TMDB keys never go to anyone's phone
- **Saves pictures from TMDB** so they load faster for everyone and aren't downloaded over and over

## Do you need it?

No, it's optional.  Scrunchee works fine on its own with a normal Jellyfin server.  Every setting is in the app too, so each person can set up their own device and put in their own keys.  If it's just you on one or two devices, that's probably all you need.

It's worth installing if:

- there are a few of you, or you've got a few devices
- you're the one who ends up setting everything up
- you don't want your Seerr or TMDB keys sitting on everyone's phones
- you want a say in what people can do

A few things in the app only work with it, because they need something running on the server:

- letting people who aren't admins start a library scan
- swapping the wrong version of a film or TV episode for a better one, through Seerr
- your devices finding each other for Send to & Remote without a pairing code

## Install

You need Jellyfin **10.11**.  It doesn't work with Jellyfin 12 yet, but [that's coming](#whats-coming).

1. In Jellyfin: **Dashboard → Plugins → Repositories → Add**.
2. Name: `Scrunchee Sync`.  URL:
   ```
   https://raw.githubusercontent.com/migingermohawk/jf-scrunchee-sync/main/manifest.json
   ```
3. **Dashboard → Plugins → Catalog**: install *Scrunchee Sync* and restart Jellyfin.

Updates then appear in Jellyfin's Plugins page like any other plugin.

**Manually**: download the zip from a [release](https://github.com/migingermohawk/jf-scrunchee-sync/releases), unzip it into a new folder under Jellyfin's `plugins` folder, and restart Jellyfin.

## Good to know

- Trakt and Simkl are the exception on keys.  The app talks to those itself, so anyone who signs in with a Jellyfin login gets the Trakt and Simkl app keys.
- Keys are stored in the plugin's settings file on your server.  They aren't encrypted, so look after that file.
- Requests go through as each person's own Seerr account, so Seerr's own limits still apply.

[More detail](docs/details.md) covers every page, exactly what each person can see, the cache and the API.

## What's coming

- **Jellyfin 12 support.**  For now, stay on 10.11 if you want to use this.
- **A standalone Docker app.**  It will do the job of both plugins, Scrunchee Sync and NFO Manager, in one place next to your server instead of inside Jellyfin.

## What's Scrunchee?

[Scrunchee](https://github.com/migingermohawk/scrunchee) is a Jellyfin app for Android phones, Android TV, Windows and Linux, cloned from [Plezy](https://github.com/edde746/plezy) and built on from there.  You use it to watch what's on your Jellyfin server, find and request new things, and see what your friends are watching.

I made both for myself and my family.  They're built around a local setup: your own Jellyfin server at home.  There's no Scrunchee account and no cloud service in the middle.

## Docs

- [Sync in detail](docs/details.md): every page, what each person can see, the cache and the API
- [Scrunchee](https://github.com/migingermohawk/scrunchee): the app this is for
- [Scrunchee's feature list](https://github.com/migingermohawk/scrunchee/blob/main/docs/features.md): what the app can do
- [Scrunchee NFO Manager](https://github.com/migingermohawk/jf-scrunchee-nfo-manager): the other plugin, for tags, details and artwork

## Built with AI

I used [Claude Code](https://claude.com/claude-code) to build this.  It wrote most of the code.  I decided what it should do and tested it on my own server with the app.

## Help and bugs

This is a hobby project.  You can open an [issue](https://github.com/migingermohawk/jf-scrunchee-sync/issues) and I'll have a look when I can, but I can't promise a fix, and I'm not taking pull requests.  Tell me which version of the plugin and of Jellyfin you're on, and what happened.  There's a bit more in [Contributing](CONTRIBUTING.md).

## Build it yourself

```sh
dotnet build --configuration Release
dotnet test tests
```

It's built for Jellyfin **10.11**.  Other versions, including 12, will show it as *Not supported*.

## Licence

[GPL-3.0](LICENSE), the same as the Jellyfin packages it uses.
