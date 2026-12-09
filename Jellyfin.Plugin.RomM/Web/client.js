/*
 * RomM for Jellyfin - client side.
 * Loaded into Jellyfin Web (and Jellyfin Desktop, which runs the server's web client).
 * When Play is pressed on a game from the RomM library, open the EmulatorJS player in a
 * full-screen overlay instead of Jellyfin's video player. Everything else is left alone:
 * if the lookup fails, Jellyfin's normal Play runs (fail open; this is UX, not security).
 */
(function () {
    'use strict';

    if (window.__rommClientLoaded) {
        return;
    }
    window.__rommClientLoaded = true;

    var PLAY_SELECTOR = '.btnPlay, .btnResume, [data-action="play"], [data-action="resume"]';
    var LOOKUP_BATCH = 100;
    var EXIT_SAVE_TIMEOUT_MS = 5000;

    // Jellyfin item id -> RomM rom id (string) or null when the item is not a RomM game.
    var cache = new Map();
    var bypassNextClick = false;

    function api() {
        return window.ApiClient;
    }

    /** RomM rom id from a Jellyfin item: NFO uniqueid "romm", or the "romm-N" tag. */
    function rommIdOf(item) {
        var ids = item.ProviderIds || {};
        var keys = Object.keys(ids);
        for (var i = 0; i < keys.length; i++) {
            if (keys[i].toLowerCase() === 'romm' && /^\d+$/.test(ids[keys[i]])) {
                return ids[keys[i]];
            }
        }
        var tags = item.Tags || [];
        for (var j = 0; j < tags.length; j++) {
            var m = /^romm-(\d+)$/.exec(tags[j]);
            if (m) {
                return m[1];
            }
        }
        return null;
    }

    function itemIdFor(el) {
        var card = el.closest('[data-id]');
        if (card) {
            return card.getAttribute('data-id');
        }
        var m = /[?&]id=([0-9a-f]{32})/i.exec(window.location.hash || window.location.search || '');
        return m ? m[1] : null;
    }

    function lookup(ids) {
        var client = api();
        var need = ids.filter(function (id) { return id && !cache.has(id); });
        if (!client || need.length === 0) {
            return Promise.resolve();
        }
        var batches = [];
        for (var i = 0; i < need.length; i += LOOKUP_BATCH) {
            batches.push(need.slice(i, i + LOOKUP_BATCH));
        }
        return Promise.all(batches.map(function (batch) {
            return client.getItems(client.getCurrentUserId(), { Ids: batch.join(','), Fields: 'ProviderIds,Tags' })
                .then(function (result) {
                    batch.forEach(function (id) { cache.set(id, null); });
                    (result.Items || []).forEach(function (item) { cache.set(item.Id, rommIdOf(item)); });
                });
        }));
    }

    // Prefetch: look up movie cards and the open details page so Play clicks are answered from cache.
    var scanTimer = null;
    function scheduleScan() {
        if (scanTimer) {
            return;
        }
        scanTimer = window.setTimeout(function () {
            scanTimer = null;
            var ids = [];
            document.querySelectorAll('[data-id][data-type="Movie"]').forEach(function (el) {
                ids.push(el.getAttribute('data-id'));
            });
            var page = /[?&]id=([0-9a-f]{32})/i.exec(window.location.hash || '');
            if (page) {
                ids.push(page[1]);
            }
            lookup(ids).catch(function (err) { console.warn('[RomM] lookup failed', err); });
        }, 300);
    }

    // One game at a time: the running game's overlay, for the gamepad guard, history and the player's exit request.
    var active = null;
    var SHARED_CHOICE_KEY = 'romm-play-shared-';

    // While a game runs, Jellyfin's gamepad bridge still turns controller buttons into key events on this page
    // (B = Escape = back, A = Enter). Swallow them so the controller drives only the game.
    function swallowBridgeKeys(e) {
        if (active && GamesUi.isBridgeKeyEvent(e)) {
            e.preventDefault();
            e.stopImmediatePropagation();
        }
    }
    window.addEventListener('keydown', swallowBridgeKeys, true);
    window.addEventListener('keyup', swallowBridgeKeys, true);

    // TV remote or browser Back while playing: save and close the game instead of leaving the page.
    window.addEventListener('popstate', function () {
        if (active && !active.closing) {
            active.historyPopped = true;
            closeOverlay(active);
        }
    });

    // The player asks to close (controller: hold Select + Start).
    window.addEventListener('message', function (ev) {
        if (active && ev.origin === window.location.origin && ev.data && ev.data.type === 'romm-request-exit') {
            closeOverlay(active);
        }
    });

    function closeOverlay(game) {
        if (game.closing) {
            return;
        }
        game.closing = true;
        game.exit.disabled = true;
        game.exit.textContent = 'Saving...';
        var done = false;
        function finish() {
            if (done) {
                return;
            }
            done = true;
            window.removeEventListener('message', onSaved);
            game.overlay.remove();
            document.documentElement.style.overflow = '';
            active = null;
            if (!game.historyPopped && window.history.state && window.history.state.rommGame) {
                window.history.back();
            }
            if (game.previousFocus && game.previousFocus.focus) {
                game.previousFocus.focus();
            }
        }
        function onSaved(ev) {
            if (ev.origin === window.location.origin && ev.data && ev.data.type === 'romm-saved') {
                finish();
            }
        }
        window.addEventListener('message', onSaved);
        // Ask the player to upload a save state before it goes away; never wait forever.
        try {
            game.iframe.contentWindow.postMessage({ type: 'romm-exit' }, window.location.origin);
        } catch (e) {
            finish();
            return;
        }
        window.setTimeout(finish, EXIT_SAVE_TIMEOUT_MS);
    }

    var BUTTON_STYLE = 'min-width:44px;min-height:44px;padding:0 16px;border-radius:22px;border:1px solid rgba(255,255,255,.4);' +
        'background:rgba(0,0,0,.65);color:#fff;font:600 15px system-ui,sans-serif;cursor:pointer;';

    function startGame(itemId, romId, account) {
        if (active) {
            return;
        }
        var client = api();
        var overlay = document.createElement('div');
        overlay.className = 'romm-overlay';
        overlay.setAttribute('role', 'dialog');
        overlay.setAttribute('aria-modal', 'true');
        overlay.setAttribute('aria-label', 'Game player');
        overlay.style.cssText = 'position:fixed;inset:0;z-index:2147483000;background:#000;';

        var iframe = document.createElement('iframe');
        iframe.title = 'Game';
        iframe.allow = 'fullscreen; gamepad; autoplay';
        iframe.style.cssText = 'border:0;width:100%;height:100%;display:block;';
        iframe.src = client.getUrl('RomM/Play/' + encodeURIComponent(romId)) +
            '?api_key=' + encodeURIComponent(client.accessToken());

        var bar = document.createElement('div');
        bar.style.cssText = 'position:absolute;top:12px;right:12px;display:flex;gap:10px;align-items:center;';
        var who = document.createElement('span');
        who.style.cssText = 'color:rgba(255,255,255,.75);font:500 13px system-ui,sans-serif;';
        who.textContent = account && account.linked ? 'Playing as ' + account.rommUsername : 'Playing as the shared account';
        var exit = document.createElement('button');
        exit.type = 'button';
        exit.textContent = 'Exit game';
        exit.setAttribute('aria-label', 'Exit game and save');
        exit.style.cssText = BUTTON_STYLE;
        bar.appendChild(who);
        bar.appendChild(exit);

        overlay.appendChild(iframe);
        overlay.appendChild(bar);
        document.body.appendChild(overlay);
        document.documentElement.style.overflow = 'hidden';

        var game = { overlay: overlay, iframe: iframe, exit: exit, previousFocus: document.activeElement, closing: false, historyPopped: false };
        active = game;
        exit.addEventListener('click', function () { closeOverlay(game); });
        // A history entry for the game, so the TV remote's Back closes it (see popstate above).
        window.history.pushState({ rommGame: true }, '');
        iframe.focus();

        // "Last played" in Jellyfin; failure here must not block the game.
        client.markPlayed(client.getCurrentUserId(), itemId, new Date())
            .catch(function (err) { console.warn('[RomM] could not mark played', err); });
    }

    function showLinkDialog(account, onPlay, onClose) {
        var client = api();
        var backdrop = document.createElement('div');
        backdrop.className = 'romm-link-dialog';
        backdrop.setAttribute('role', 'dialog');
        backdrop.setAttribute('aria-modal', 'true');
        backdrop.setAttribute('aria-labelledby', 'romm-link-title');
        backdrop.style.cssText = 'position:fixed;inset:0;z-index:2147483001;background:rgba(0,0,0,.75);display:flex;align-items:center;justify-content:center;';
        var box = document.createElement('div');
        box.style.cssText = 'max-width:560px;margin:16px;padding:24px;border-radius:14px;background:#101826;color:#eef3fa;font:15px/1.5 system-ui,sans-serif;';
        box.innerHTML =
            '<h2 id="romm-link-title" style="margin:0 0 12px;font-size:20px">Link your RomM account</h2>' +
            '<p style="margin:0 0 8px">Your saves are kept in your own RomM account. Link it once:</p>' +
            '<ol style="margin:0 0 12px;padding-left:20px">' +
            '<li id="romm-link-step1">Open RomM and go to your profile, <b>Client API tokens</b>.</li>' +
            '<li>Create a token with the scopes <code>roms.read platforms.read assets.read assets.write firmware.read me.read</code>.</li>' +
            '<li>Choose <b>Pair</b> on that token and type the code below (it works once and expires quickly).</li>' +
            '</ol>';
        var tokensPage = GamesUi.tokensPageLink(account);
        if (tokensPage) {
            var step1 = box.querySelector('#romm-link-step1');
            step1.textContent = '';
            var open = document.createElement('a');
            open.href = tokensPage;
            open.target = '_blank';
            open.rel = 'noopener noreferrer';
            open.textContent = 'Open your Client API tokens page in RomM';
            open.style.cssText = 'color:#f2a93b;font-weight:700;';
            step1.appendChild(open);
            step1.appendChild(document.createTextNode(' (signed in to RomM as yourself).'));
        }
        var input = document.createElement('input');
        input.type = 'text';
        input.autocomplete = 'off';
        input.setAttribute('aria-label', 'Pair code');
        input.placeholder = 'Pair code';
        input.style.cssText = 'width:100%;box-sizing:border-box;min-height:44px;padding:8px 12px;border-radius:8px;border:1px solid #4a5a73;background:#0b111b;color:#fff;font:600 18px system-ui,sans-serif;letter-spacing:.08em;';
        var message = document.createElement('p');
        message.setAttribute('role', 'status');
        message.style.cssText = 'min-height:1.5em;margin:8px 0;color:#ffcf7a;';
        var buttons = document.createElement('div');
        buttons.style.cssText = 'display:flex;flex-wrap:wrap;gap:10px;justify-content:flex-end;';
        function button(text, primary) {
            var b = document.createElement('button');
            b.type = 'button';
            b.textContent = text;
            b.style.cssText = BUTTON_STYLE + (primary ? 'background:#f2a93b;color:#101826;border-color:#f2a93b;' : '');
            buttons.appendChild(b);
            return b;
        }
        var cancel = button('Cancel', false);
        var shared = account && account.allowShared ? button('Play as the shared account', false) : null;
        var link = button('Link and play', true);
        box.appendChild(input);
        box.appendChild(message);
        box.appendChild(buttons);
        backdrop.appendChild(box);
        document.body.appendChild(backdrop);
        input.focus();

        var closed = false;
        function close() {
            if (!closed) {
                closed = true;
                backdrop.remove();
                if (onClose) {
                    onClose();
                }
            }
        }
        cancel.addEventListener('click', close);
        if (shared) {
            shared.addEventListener('click', function () {
                window.localStorage.setItem(SHARED_CHOICE_KEY + client.getCurrentUserId(), '1');
                close();
                onPlay(account);
            });
        }
        function submit() {
            if (link.disabled || closed) {
                return;
            }
            var code = input.value.trim();
            if (!code) {
                message.textContent = 'Type the pair code RomM showed you.';
                return;
            }
            link.disabled = true;
            message.textContent = 'Linking...';
            client.ajax({
                type: 'POST',
                url: client.getUrl('RomM/Account/Link'),
                data: JSON.stringify({ code: code }),
                contentType: 'application/json',
                dataType: 'json'
            }).then(function (result) {
                if (closed) {
                    return; // Cancelled while linking: the link is kept, the game does not start.
                }
                close();
                onPlay({ linked: true, rommUsername: result.rommUsername, allowShared: account && account.allowShared });
            }, function () {
                if (closed) {
                    return;
                }
                link.disabled = false;
                message.textContent = 'RomM did not accept that code. Codes work once and expire quickly; make a new one.';
            });
        }
        link.addEventListener('click', submit);
        input.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') {
                submit();
            }
        });
    }

    // True from Play until the game starts or the link dialog closes, so a double click or a repeated remote
    // press starts one game and opens at most one link dialog.
    var launching = false;

    function launch(itemId, romId) {
        if (active || launching) {
            return;
        }
        launching = true;
        var done = function () { launching = false; };
        var client = api();
        var account;
        try {
            account = client.getJSON(client.getUrl('RomM/Account'));
        } catch (e) {
            done();
            return;
        }
        Promise.resolve(account)
            .then(function (a) { return a; }, function () { return null; })
            .then(function (a) {
                var choseShared = window.localStorage.getItem(SHARED_CHOICE_KEY + client.getCurrentUserId()) === '1';
                if (GamesUi.linkDialogNeeded(a, choseShared)) {
                    showLinkDialog(a, function (linkedAccount) { startGame(itemId, romId, linkedAccount); }, done);
                } else {
                    done();
                    startGame(itemId, romId, a);
                }
            })
            .catch(done);
    }

    /*
     * Games library menus. Jellyfin has no game library type, so the games live in a Movies-type library and
     * Jellyfin Web shows movie menus. Inside that one library only: rename "Movies" to "Games" and "Tags"
     * (which hold each game's platform) to "Platforms", hide sort and filter options games have no data for,
     * and show a controller instead of a film reel on cards without a cover. Matching uses Jellyfin's stable
     * attributes (data-id, data-filter, section classes, tab index), never the translated text.
     */
    var GamesUi = {
        labels: { firstTab: 'Games', tags: 'Platforms' },
        collectionTag: 'RomM Games',
        placeholderIcon: 'sports_esports',
        // Sort keys (first token of the radio's data-id) with no data for games.
        hiddenSortKeys: ['Runtime', 'OfficialRating', 'CriticRating'],
        // Filter sections (class on .emby-collapse) that only make sense for video.
        hiddenFilterSections: ['features', 'videoTypeFilters'],
        hiddenFilters: ['IsResumable'],

        /** True when the hash route is a library view of the Games library. */
        isGamesLibraryView: function (hash, libraryId) {
            if (!libraryId || !hash) {
                return false;
            }
            var query = hash.indexOf('?') >= 0 ? hash.slice(hash.indexOf('?') + 1) : '';
            var params = new URLSearchParams(query);
            var norm = function (id) { return (id || '').replace(/-/g, '').toLowerCase(); };
            return norm(params.get('topParentId')) === norm(libraryId) || norm(params.get('parentId')) === norm(libraryId);
        },

        /** True for a sort option (radio data-id such as "Runtime,SortName,ProductionYear") to hide. */
        isHiddenSort: function (dataId) {
            var key = (dataId || '').split(',')[0];
            return GamesUi.hiddenSortKeys.indexOf(key) >= 0;
        },

        /** 'hide', 'rename' or null for a filter section, from its class list. */
        filterSectionAction: function (classNames) {
            var classes = (classNames || '').split(/\s+/);
            for (var i = 0; i < classes.length; i++) {
                if (GamesUi.hiddenFilterSections.indexOf(classes[i]) >= 0) {
                    return 'hide';
                }
                if (classes[i] === 'tagFilters') {
                    return 'rename';
                }
            }
            return null;
        },

        /**
         * Collections query for the current view. Jellyfin lists every collection in every movie-type library,
         * so in the Games library ask for the plugin's tagged collections only, and everywhere else leave out
         * the plugin's collections, which are the locked ones (Jellyfin 10.11 has no "exclude tag" filter).
         */
        collectionQuery: function (query, libraryId) {
            var types = String((query && query.IncludeItemTypes) || '').split(',');
            if (types.indexOf('BoxSet') < 0 || !libraryId) {
                return query;
            }
            var copy = {};
            Object.keys(query).forEach(function (k) { copy[k] = query[k]; });
            var norm = function (id) { return String(id || '').replace(/-/g, '').toLowerCase(); };
            if (norm(query.ParentId) === norm(libraryId)) {
                copy.Tags = GamesUi.collectionTag;
            } else {
                copy.IsLocked = false;
            }
            return copy;
        },

        /** True when Play should first ask to link a RomM account (account: GET /RomM/Account, or null on error). */
        linkDialogNeeded: function (account, choseShared) {
            if (!account || account.linked) {
                return false; // A failed lookup never blocks play; the server still decides.
            }
            return !account.allowShared || !choseShared;
        },

        /** RomM's token-page URL from GET /RomM/Account, only when it is http(s) without a user name or password; otherwise null. */
        tokensPageLink: function (account) {
            var url = account && account.rommTokensUrl;
            if (typeof url !== 'string' || !/^https?:\/\/[^/]/i.test(url)) {
                return null;
            }
            try {
                var parsed = new URL(url);
                var web = parsed.protocol === 'http:' || parsed.protocol === 'https:';
                return web && !parsed.username && !parsed.password ? url : null;
            } catch (e) {
                return null;
            }
        },

        /** True for the synthetic key events Jellyfin's gamepad bridge raises (key "GamepadA", "GamepadB", ...). */
        isBridgeKeyEvent: function (event) {
            return !!event && typeof event.key === 'string' && event.key.indexOf('Gamepad') === 0;
        },

        /** True for a single filter checkbox (data-filter) to hide. */
        isHiddenFilter: function (dataFilter) {
            return GamesUi.hiddenFilters.indexOf(dataFilter || '') >= 0;
        }
    };
    window.__rommGamesUi = GamesUi;

    var gamesLibraryId = null;
    var gamesLibraryLookup = null;
    function loadGamesLibraryId() {
        var client = api();
        if (gamesLibraryId || gamesLibraryLookup || !client || !client.getCurrentUserId()) {
            return;
        }
        gamesLibraryLookup = client.getJSON(client.getUrl('RomM/Library'))
            .then(function (result) { gamesLibraryId = result && result.id; scheduleGamesUi(); })
            .catch(function () { /* No Games library yet: menus stay as Jellyfin made them. */ })
            .then(function () { gamesLibraryLookup = null; });
    }

    // Route every collections list through collectionQuery (wrapped once, on the shared ApiClient).
    function wrapGetItems() {
        var client = api();
        if (!client || client.__rommGetItemsWrapped || typeof client.getItems !== 'function') {
            return;
        }
        var original = client.getItems;
        client.getItems = function (userId, query) {
            return original.call(client, userId, GamesUi.collectionQuery(query || {}, gamesLibraryId));
        };
        client.__rommGetItemsWrapped = true;
    }

    function applyGamesUi() {
        wrapGetItems();
        loadGamesLibraryId();
        var inGames = GamesUi.isGamesLibraryView(window.location.hash, gamesLibraryId);

        // The tab bar is shared between pages: label it on the way in, restore it on the way out.
        var firstTab = document.querySelector('.headerTabs .emby-tab-button[data-index="0"] .emby-button-foreground, .emby-tabs .emby-tab-button[data-index="0"] .emby-button-foreground');
        if (firstTab) {
            if (inGames && firstTab.textContent !== GamesUi.labels.firstTab) {
                firstTab.setAttribute('data-romm-original', firstTab.textContent);
                firstTab.textContent = GamesUi.labels.firstTab;
            } else if (!inGames && firstTab.hasAttribute('data-romm-original')) {
                firstTab.textContent = firstTab.getAttribute('data-romm-original');
                firstTab.removeAttribute('data-romm-original');
            }
        }

        if (!inGames) {
            return;
        }

        document.querySelectorAll('.page:not(.hide) .cardImageIcon.movie').forEach(function (icon) {
            icon.classList.remove('movie');
            icon.classList.add(GamesUi.placeholderIcon);
        });

        document.querySelectorAll('.dialog input[name="SortBy"]').forEach(function (input) {
            var label = input.closest('label');
            if (label && GamesUi.isHiddenSort(input.getAttribute('data-id'))) {
                label.classList.add('hide');
            }
        });

        document.querySelectorAll('.dialog .emby-collapse').forEach(function (section) {
            var action = GamesUi.filterSectionAction(section.className);
            if (action === 'hide') {
                section.classList.add('hide');
            } else if (action === 'rename') {
                var title = section.querySelector('.emby-collapsible-title');
                if (title) {
                    title.textContent = GamesUi.labels.tags;
                }
            }
        });

        document.querySelectorAll('.dialog input[data-filter]').forEach(function (input) {
            var label = input.closest('label');
            if (label && GamesUi.isHiddenFilter(input.getAttribute('data-filter'))) {
                label.classList.add('hide');
            }
        });
    }

    var gamesUiTimer = null;
    function scheduleGamesUi() {
        if (gamesUiTimer) {
            return;
        }
        gamesUiTimer = window.setTimeout(function () {
            gamesUiTimer = null;
            applyGamesUi();
        }, 50);
    }

    document.addEventListener('click', function (e) {
        if (bypassNextClick || !e.target || !e.target.closest) {
            return;
        }
        var button = e.target.closest(PLAY_SELECTOR);
        if (!button) {
            return;
        }
        var itemId = itemIdFor(button);
        if (!itemId) {
            return;
        }
        if (cache.has(itemId)) {
            var known = cache.get(itemId);
            if (known) {
                e.preventDefault();
                e.stopImmediatePropagation();
                launch(itemId, known);
            }
            return;
        }
        // Not looked up yet: hold the click, look it up, then either launch or replay the click.
        e.preventDefault();
        e.stopImmediatePropagation();
        lookup([itemId])
            .catch(function (err) { console.warn('[RomM] lookup failed', err); })
            .then(function () {
                var romId = cache.get(itemId);
                if (romId) {
                    launch(itemId, romId);
                    return;
                }
                bypassNextClick = true;
                try {
                    button.click();
                } finally {
                    bypassNextClick = false;
                }
            });
    }, true);

    new MutationObserver(function () {
        scheduleScan();
        scheduleGamesUi();
    }).observe(document.documentElement, { childList: true, subtree: true });
    window.addEventListener('hashchange', function () {
        scheduleScan();
        scheduleGamesUi();
    });
    scheduleScan();
    scheduleGamesUi();
})();
