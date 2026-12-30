# Contributing

Scrunchee Sync is a hobby project, built with [Claude Code](https://claude.com/claude-code).

## Bugs and ideas

Anyone can open an [issue](https://github.com/migingermohawk/jf-scrunchee-sync/issues).  I'll have a look when I can, but I can't promise a fix.

For a bug, tell me:

- which version of the plugin you're on (Dashboard → Plugins)
- which version of Jellyfin you're on
- what you did, and what happened

A log helps too (Dashboard → Logs).  Take out anything private first, like addresses, names and keys.

## Pull requests

I'm not taking pull requests, so only I can open them here.  You're welcome to make your own copy and change it however you like.  The [licence](LICENSE) is GPL-3.0.

## Build and test

You need the .NET 9 SDK.

```sh
dotnet build --configuration Release
dotnet test tests
```
