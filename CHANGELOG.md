# Changelog

All notable changes to this project are documented here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow `build.yaml`.

## [0.2.3.0] - 2026-12-08

### Fixed

- Covers failed to download when RomM is served under a sub-path (for example `https://host/romm`).
- Unlinking a RomM account answered with an error when RomM could not be reached, although the link was removed.
- The linked-accounts file is created readable by its owner only from the start, instead of being narrowed after
  it was written.
- An empty library folder setting no longer breaks the Games library menus and the franchise collections task.
- A blank platform name now falls back to the platform's short name, and an impossible release date no longer
  stops the sync.
- Pressing Play twice quickly no longer opens two game players.
- The browser also refuses a RomM token-page link that carries a user name or password (the server already did).
- The "Link your RomM account" dialog can no longer open twice or send the pair code twice, and Cancel while
  linking no longer starts the game anyway.
- Exiting a game whose emulator has nothing to save no longer replaces the latest save state with an empty one.
- The settings page no longer stays stuck on its loading spinner when loading or saving fails, and shows that a
  password is saved right after saving one.
- The first sync no longer creates a second Games library when Jellyfin's library path is written differently
  (for example with `/./`).

## [0.2.2.1] - 2026-12-08

### Fixed

- A "RomM address for people" that contains a user name or password (`https://user:pw@host`) is no longer turned
  into the token-page link, so those credentials are never sent to signed-in users.

## [0.2.2.0] - 2026-12-08

### Added

- Setting "RomM address for people" (optional): when set, the "Link your RomM account" dialog shows a link that
  opens the person's Client API tokens page in RomM (`/client-api-tokens`). `GET /RomM/Account` returns it as
  `rommTokensUrl` (http(s) only).

### Fixed

- The settings page still showed the "RomM public URL" field that 0.2.1.0 had stopped using, and its intro still
  said everybody shares one RomM account.

## [0.2.1.0] - 2026-12-08

First public release.

### Added

- Releases on GitHub: a `v<version>` tag tests, builds and publishes the zip as a GitHub Release and adds it to
  `manifest.json` on the `manifest` branch (`.github/workflows/release.yaml`).

### Changed

- No built-in RomM address: a fresh install asks for the RomM URL; until it is set, RomM calls fail with a clear
  "The RomM URL is not set" error and the sync task says what to fill in. Removed the unused "RomM public URL" setting.
- `scripts/package.sh` needs the base URL the repository will be served from.
- The TV message video and the docs no longer name a particular server.

## [0.2.0.0] - 2026-12-08

### Added

- Per-person RomM accounts: a Jellyfin user links their own RomM account with a RomM client-token pair code (`POST /RomM/Account/Link`); no RomM password reaches Jellyfin. Their games, BIOS and saves then go through their RomM account (Bearer token); "Load State" loads their own newest state. Tokens live in `accounts.json` (mode 0600) in the plugin's data folder, not in the settings. `GET/DELETE /RomM/Account`, admin `GET /RomM/Accounts` and `DELETE /RomM/Accounts/{userId}`.
- Setting "Unlinked users play as the shared account" (default on); off returns 403 `linkRequired` and Play asks for a pair code.
- Play asks unlinked users to link (or, when allowed, to play as the shared account, remembered per browser); the game shows who you play as.
- Controller play for a TV browser (Chrome on Google TV, TV Bro, Fire TV Silk): hold Select + Start to save and exit; the remote's Back saves and exits; Jellyfin's gamepad-to-key bridge is muted while a game runs so B no longer navigates Jellyfin.
- `/RomM/Launch` (the .strm target) returns a 12 s video telling the Android TV app's users to play in the TV browser (`scripts/make-tv-slate.sh`).
- The player script is `/RomM/player.js`, tested with `node --test`.

## [0.1.6.3] - 2026-12-08

### Fixed

- 133 game collections kept getting movie art back: before they were locked, Jellyfin had downloaded TMDb images (folder.jpg, backdrop.jpg, landscape.jpg) into their own folders, and its local-image scan re-attached folder.jpg as the poster on every scan. The collections task now deletes image files from the plugin's own collection folders (never the movie collections'), and logs why it changes each collection.

## [0.1.6.1] - 2026-12-08

### Fixed

- The collections task read members from `LinkedChildren[].ItemId`, which is empty for collections loaded from the database: it re-added every game on each scan and found no game covers, so TMDb movie art stayed. It now uses `GetLinkedChildren()`.

## [0.1.6.0] - 2026-12-08

### Fixed

- Games' Collections tab listed the 55 movie collections, and the Movies library listed the game collections: Jellyfin shows every collection in every movie-type library. The plugin's collections now carry the tag `RomM Games` and are locked; the web client asks for only that tag in the Games library and for unlocked collections everywhere else.
- 155 game collections had been matched to TMDb by name and showed movie posters: plugin collections are created locked, keep only the `RommFranchise` id and use a member game's cover as poster.
- Genres no longer contain "/" (Jellyfin's NFO reader splits on it): "Beat 'em Up", "Quiz & Trivia"; other "/" becomes " & ". Layout v3 rewrites NFOs, keeps posters.

## [0.1.5.0] - 2026-12-08

### Added

- Collections tab shows game series: a post-scan task keeps one Jellyfin collection per RomM franchise with two or more games (Mario, Mega Man, ...), touching only collections it made (provider id `RommFranchise`).
- Community rating from RomM's average rating (0-100 to 0-10), so rating sort works.
- `GET /RomM/Library` (signed in): the Games library id, for the web client.
- Web client tests (`node --test`) and a CI workflow for them.

### Changed

- In the Games library only, Jellyfin Web's movie menus read as games: first tab "Games", Tags filter "Platforms", controller placeholder for games without a cover; Runtime, Parental Rating and Critics Rating sorts, the Features and Video Types filter sections and the Resumable filter are hidden.
- Genres from different RomM sources are folded into one each (Sport/Sports, Role-playing (RPG)/Role-Playing, ...).
- Tags hold only the platform (the per-game `romm-N` and `RomM` tags made the filter unusable). Layout v2: the next sync rewrites each game's NFO but keeps its poster.

## [0.1.4.0] - 2026-12-08

### Changed

- Repository brought in line with jellyfin/jellyfin-plugin-template: projects moved to the root (`Jellyfin.Plugin.RomM/`, `Jellyfin.Plugin.RomM.Tests/`), CI now calls the template's shared `jellyfin-meta-plugins` build and test workflows (pinned, .NET 9), packaging uses jprm (hash-locked), `GetPages` and the settings checkbox use the template's form.
- Development SDK is Microsoft's .NET 9.0.321 tarball in `~/.dotnet9` (reads `.slnx`); `scripts/dotnet9.sh` is shared by `test.sh` and `package.sh`.

## [0.1.3.0] - 2026-12-08

### Added

- Reading RomM's game list reports progress per page of 500 (0-20 % of *Sync RomM games*); the first page asks RomM for the total (`with_total=true`). Without a total only completion is reported.

## [0.1.2.0] - 2026-12-08

### Added

- *Sync RomM games* reports progress per game: reading RomM 0-20 %, writing games 20-90 % (one step per game, forwarded at 0.1-point steps so 12,000 games do not flood the dashboard), library 90-100 %. Unchanged games count too.

### Changed

- StyleCop.Analyzers 1.2.0-beta.556 to 1.3.180 (Dependabot #1); one new SA1143 finding fixed in `LibraryLayout.CoverUri`, no behaviour change.

## [0.1.1.0] - 2026-12-08

### Fixed

- CI built with the runner's preinstalled .NET 11 SDK and then ran zero tests; `global.json` now pins SDK 9.0.x and `scripts/test.sh` refuses any other SDK.

- `/RomM/Rom`, `/RomM/Bios` and `/RomM/ejs` answer HEAD (forwarded to RomM as HEAD, no body). EmulatorJS sizes downloads with HEAD and stalled on "loading game data" when it got 405, which happened once its core was cached.

## [0.1.0.0] - 2026-12-08

### Added

- Scheduled task *Sync RomM games* that writes a Games library (`.strm`, `movie.nfo`, poster per game) from RomM 5.5 and creates the Jellyfin library on first run; idempotent, only removes its own `[romm-N]` folders.
- In-memory injection of a client script into Jellyfin Web that opens RomM games in an EmulatorJS overlay.
- `/RomM/*` proxy for ROMs, BIOS, EmulatorJS assets and save states, using one shared RomM service account kept on the server.
- Settings page, plugin repository packaging (`scripts/package.sh`), .NET 9 test gate (`scripts/test.sh`), CI workflow.
