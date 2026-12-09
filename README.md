# Jellyfin RomM plugin

Last updated: 2026-12-08 06:04 PM PST

![build](https://github.com/slagathor34/jellyfin-plugin-romm/actions/workflows/build.yaml/badge.svg) ![test](https://github.com/slagathor34/jellyfin-plugin-romm/actions/workflows/test.yaml/badge.svg) ![license: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)

Browse your [RomM](https://github.com/rommapp/romm) games as a **Games** library in Jellyfin and play
them in **Jellyfin Web** and **Jellyfin Desktop** with RomM's EmulatorJS. TV and phone apps can browse
the games but cannot play them (they cannot run a browser emulator).

> **AI disclosure:** this plugin was developed primarily with [Claude Code](https://www.anthropic.com/claude-code),
> an AI coding assistant, under the maintainer's direction. The maintainer runs and tests it on their own Jellyfin
> and RomM servers. Every change passes the automated tests (xUnit and `node --test`) and the template's analyzers,
> with all warnings treated as errors, before release. Judge for yourself whether that suits you; issues and reviews are welcome.

## How it works

1. **Sync** (scheduled task *Sync RomM games*, every 6 hours, or *Sync games now* on the settings page):
   the plugin reads RomM's rom list with a RomM service account and writes a folder per game
   under `/config/romm-library/<Platform>/<Game> (<year>) [romm-<id>]/`: a `.strm`, a `movie.nfo`
   (title, plot, year, genres, publishers, `uniqueid type="romm"`, tags `RomM` and `romm-<id>`) and
   the RomM cover as `poster.*`. The NFO carries title, plot, year, genres (source duplicates folded), a 0-10
   rating, publishers (Studios) and the platform as the only tag. The first sync creates the Jellyfin library
   ("Games", movie type, local metadata only). Re-runs only touch games that changed in RomM; only `[romm-N]`
   folders are ever deleted. A franchise index (`.romm-franchises.json`) feeds the collections task.
2. **Collections**: after every library scan, a post-scan task keeps one Jellyfin collection per franchise with
   two or more games (Mario, Mega Man, ...). It only changes collections it made (provider id `RommFranchise`),
   keeps them locked (no online metadata), tagged `RomM Games`, and gives each a member game's cover.
3. **Play**: the plugin adds a small script to Jellyfin Web's `index.html` in memory (the web folder is
   read-only, nothing on disk changes). Pressing Play on a RomM game opens a full-screen overlay with the
   player page `/RomM/Play/<id>` instead of Jellyfin's video player.
4. **Proxy**: the player loads the ROM, BIOS, EmulatorJS files and save states through `/RomM/*` on the
   Jellyfin server, authenticated with the viewer's own Jellyfin login. The RomM password never reaches a
   browser.
5. **Save states**: *Save State* in the emulator, and *Exit game*, store a state in RomM under the player's own
   RomM account (or the shared service account, see below); *Load State* loads their newest one.

## The Games library menus

Jellyfin has no game library type, so the games are a Movies-type library. In that library only, the plugin's
web script makes the menus read as games:

| Menu | In the Games library |
|---|---|
| Tabs | **Games**, Suggestions, Favorites, **Collections** (game series), Genres |
| Sort | Name, Random, Community Rating, Date Added, Date Played, Play Count, Release Date (Runtime, Parental and Critics Rating hidden) |
| Filter | Played, Unplayed, Favorites, Genres, **Platforms** (the Tags filter), Years (Resumable, Features, Video Types hidden) |
| Cards | a controller icon for games without a cover |

## Accounts: everyone plays as themselves

Each person links their own RomM account once, so their saves and save states live in their RomM account:

1. In RomM: your profile, **Client API tokens** (the dialog links straight there when the setting "RomM address for
   people" is filled in), create a token with the scopes
   `roms.read platforms.read assets.read assets.write firmware.read me.read`.
2. Choose **Pair** on that token: RomM shows a short code (it works once and expires quickly).
3. In Jellyfin, press Play on any game: the dialog asks for the code. Done; the game shows "Playing as <you>".

Jellyfin never sees a RomM password; it stores only that token (file `accounts.json` in the plugin's data folder,
owner-only), and RomM grants it at most what the person's RomM role allows. Unlink from the plugin settings page
(admins) or revoke the token in RomM. With **"Unlinked users play as the shared account"** on (the default),
people who have not linked play as the service account (shared saves); off, they must link first.

## Playing on the TV with a controller

The Jellyfin **Android TV / Google TV / Fire TV app is a native app**: it cannot run the emulator, so pressing
Play there shows a short video saying where games play. On the TV itself:

1. Install a Chromium browser on the TV (Chrome on Google TV, TV Bro, or Silk on Fire TV) and open your
   Jellyfin server's web address in it.
2. Pair the Bluetooth controller with the TV (Android settings). The browser hands it to the game (Gamepad API).
3. Play a game. **Hold Select + Start for a second** to save and exit; the remote's **Back** also saves and exits.
   While a game runs, Jellyfin's own controller navigation is muted, so B stays a game button.

## Requirements

- Jellyfin 10.11.x (the plugin targets .NET 9 and ABI 10.11.0.0).
- RomM 5.5.x reachable from the Jellyfin server.
- A RomM user for the plugin (for example `jellyfin`, Viewer role or higher). It reads the game list for the
  sync, and people who have not linked their own account play as it when that is allowed. Its password is
  entered once on the plugin settings page and stored only in Jellyfin's admin-only plugin settings.

## Install

1. Jellyfin: Dashboard, Plugins, Repositories, add
   `https://raw.githubusercontent.com/slagathor34/jellyfin-plugin-romm/manifest/manifest.json`.
2. Catalog, *RomM*, Install, then restart Jellyfin.
3. Dashboard, Plugins, *RomM*: enter the RomM URL, username and password, Save, *Sync games now*.

Releases are on the [Releases page](https://github.com/slagathor34/jellyfin-plugin-romm/releases). To host your
own plugin repository instead, run `scripts/package.sh <base-url>` and serve `artifacts/repo` at `<base-url>`.

## Settings

| Setting | Default | Meaning |
|---|---|---|
| RomM URL | empty (required) | RomM as seen from the Jellyfin server, for example `http://romm:8080` |
| RomM address for people | empty (optional) | RomM as people open it in a browser; the link dialog then opens their Client API tokens page directly |
| RomM username / password | `jellyfin` / empty | The service account; the password is never sent back to the page |
| Unlinked users play as the shared account | on | Off: everyone must link their own RomM account |
| Library name / folder | `Games` / `/config/romm-library` | Absolute folder the plugin owns |
| Jellyfin URL | `http://127.0.0.1:8096` | Written into the `.strm` files |
| Leave out platforms | empty | Comma separated RomM slugs, e.g. `ps2,switch` |
| Only playable | on | Only games EmulatorJS can run |

## HTTP endpoints

| Endpoint | Auth | Purpose |
|---|---|---|
| `GET /RomM/client.js` | none | Overlay script injected into Jellyfin Web |
| `GET /RomM/Play/{romId}` | none (no data in it) | Player page; COOP/COEP, `frame-ancestors 'self'`, `no-referrer` |
| `GET /RomM/Library` | Jellyfin | The Games library id (the web script relabels only that library) |
| `GET/DELETE /RomM/Account`, `POST /RomM/Account/Link` | Jellyfin | The signed-in user's RomM link: status, unlink, link with a pair code |
| `GET /RomM/Accounts`, `DELETE /RomM/Accounts/{userId}` | Jellyfin admin | Who is linked to which RomM account (no tokens); unlink a user |
| `GET /RomM/player.js` | none (no data in it) | The player page's script (controller exit, saves) |
| `GET /RomM/Game/{romId}` | Jellyfin | Core, file name, BIOS; 409 if not playable in a browser |
| `GET /RomM/Rom/{romId}/{name}` | Jellyfin | ROM bytes (Range); the server picks the file, the name is ignored |
| `GET /RomM/Bios/{romId}/{name}` | Jellyfin | Platform BIOS |
| `GET/POST /RomM/State/{romId}` | Jellyfin | Newest save state / store one (64 MB max) |
| `GET /RomM/ejs/{path}` | none (public on RomM too) | EmulatorJS files; allow-listed relative paths only |
| `GET/HEAD /RomM/Launch/{romId}` | none | `.strm` target; a 12 s video for native apps saying games play in the TV browser |

## Development

Layout, build and CI follow [jellyfin/jellyfin-plugin-template](https://github.com/jellyfin/jellyfin-plugin-template):
`Jellyfin.Plugin.RomM/` (plugin) and `Jellyfin.Plugin.RomM.Tests/` at the root, `Jellyfin.Plugin.RomM.slnx`,
`build.yaml`, `Directory.Build.props`, the template's `.editorconfig` and analyzers (all warnings are errors).

- **SDK:** .NET 9.0.200 or newer (reads `.slnx`); Jellyfin 10.11 runs on .NET 9 and `global.json` pins 9.0.x.
  `scripts/dotnet9.sh` finds it (`$DOTNET9`, `~/.dotnet9`, or `dotnet` on the PATH) and refuses anything
  older. Homebrew's `dotnet@9` is the 9.0.1xx band and cannot read `.slnx`.
- **Test:** `scripts/test.sh`: restore, build (`-warnaserror`), test the solution, as the template's test workflow does.
- **Package:** `scripts/package.sh <base-url>` runs **jprm** (the template's packaging tool, hash-locked in
  `scripts/requirements-jprm.txt`, installed into `artifacts/.jprm-venv`): `jprm plugin build` reads `build.yaml`
  and writes `romm_<version>.zip` (DLL + `meta.json`); `jprm repo add` updates `artifacts/repo/manifest.json`.
  Copy the live `manifest.json` into `artifacts/repo/` first to keep older versions listed.
- **Tests:** xUnit v3, 258 tests, plus 23 `node --test` tests (client.js and player.js) for the web client's logic (`Jellyfin.Plugin.RomM.Tests/js/`), against real code: a real temp folder, real XML, a real `HttpClient` pipeline
  answering like RomM, the real controller with a real `HttpContext`. Every addition was mutation-checked
  (deliberate bugs must turn a test red).

### Template conformance

| Template item | Here |
|---|---|
| Project layout, `.slnx`, `build.yaml`, `Directory.Build.props`, `.editorconfig`, analyzers, GPLv3 | Same |
| `Plugin` (`BasePlugin<PluginConfiguration>`, `IHasWebPages`, `Instance`), `Configuration/` + `configPage.html` | Same pattern |
| Package references `ExcludeAssets=runtime`, version = server | Same (10.11.11) |
| CI `build.yaml` / `test.yaml` calling `jellyfin-meta-plugins` | Same, but pinned to a commit instead of `@master`, with .NET 9 inputs |
| `publish.yaml` | Replaced by `release.yaml`: a `v<version>` tag publishes a GitHub Release and updates `manifest.json` on the `manifest` branch (the template's workflow uploads to Jellyfin's own servers) |
| `scan-codeql.yaml` | Not yet added |
| `changelog.yaml`, `command-*.yaml`, `sync-labels.yaml` | Not used: Jellyfin-org release and label bots; `CHANGELOG.md` is kept by hand |
| `.github/renovate.json` | Dependabot instead (already set up; Renovate needs its GitHub app); Jellyfin packages limited to 10.11 patches |
| `.vscode/` debug setup | Not used: it debugs a local Jellyfin source checkout |
| (addition) `test-js.yaml` | Runs the `client.js` tests (`node --test`); the template's test workflow only runs `dotnet test` |

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| Games lost genres, years and descriptions | Someone ran "Replace all metadata" on the library: run a normal refresh of the Games library |
| Sync task fails "Set the RomM URL and password" | Enter them under Dashboard, Plugins, RomM |
| Sync task fails with HTTP 401/403 | Wrong RomM password, or the RomM user lacks access |
| Play opens Jellyfin's video player | Hard-reload Jellyfin Web (the injected script loads with index.html); check `/RomM/client.js` returns JavaScript |
| Player says "cannot run in the browser" | RomM has no EmulatorJS core for that platform (turn on *Only playable*) |
| Game shows but is black/silent forever | Check the browser console for `/RomM/ejs/` 502s: RomM unreachable from Jellyfin |
| `scripts/test.sh` dies with exit 132 in a container on Apple M4 | Known .NET SIGILL in M4 Linux VMs (dotnet/sdk#45885); use the native SDK as the script does |
| `MSB1003: Specify a project or solution file` | The SDK is older than 9.0.200 and cannot read `.slnx`; install 9.0.200 or newer |

## Known limitations

- Native Jellyfin apps (Android TV, phones) cannot play; their Play shows a short video pointing to the TV browser.
- Threaded cores (PSP `ppsspp`, DOS, 3DS) need cross-origin isolation, which an overlay inside Jellyfin Web
  does not have; they run single-threaded or not at all. Open `/RomM/Play/<id>` directly for those.
- People who play as the service account share its save states.
- Jellyfin Web DOM changes can break Play interception; the script fails open (Jellyfin's own Play runs).
- Jellyfin lists every collection in every movie-type library and has no "exclude tag" filter, so outside the
  Games library the script hides the game collections by asking for unlocked collections only. A movie
  collection you lock yourself is therefore also hidden from the Movies Collections tab.
- **Never refresh the Games library with "Replace all metadata".** Jellyfin then drops the games' details and
  does not read the NFO files back (every game loses genres, years, ratings and descriptions).
  A normal refresh (Scan for new and updated files, or "Search for missing metadata") restores them from the NFOs.
- Jellyfin's normal metadata merge keeps tags an item already has, so a tag removed from the NFO can linger on
  existing games until their tags are empty; layout changes that touch tags need a check of the Platforms filter.
