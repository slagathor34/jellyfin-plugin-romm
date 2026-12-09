/*
 * RomM for Jellyfin - the player page script, served at /RomM/player.js and loaded by /RomM/Play/{romId}.
 * Every RomM call goes through the plugin, authenticated with the viewer's own Jellyfin token (api_key),
 * never RomM credentials. A controller exits with Select + Start held for a second.
 */
(function () {
    'use strict';

    /** Detects Select + Start (standard mapping buttons 8 and 9) held on any controller for holdMs; fires once per hold. */
    function ExitCombo(holdMs) {
        this.holdMs = holdMs;
        this.since = null;
        this.fired = false;
    }

    ExitCombo.prototype.update = function (pads, now) {
        var held = false;
        for (var i = 0; i < (pads || []).length; i++) {
            var b = pads[i] && pads[i].buttons;
            if (b && b[8] && b[8].pressed && b[9] && b[9].pressed) {
                held = true;
            }
        }
        if (!held) {
            this.since = null;
            this.fired = false;
            return false;
        }
        if (this.since === null) {
            this.since = now;
        }
        if (!this.fired && now - this.since >= this.holdMs) {
            this.fired = true;
            return true;
        }
        return false;
    };

    /** True when a core's save state holds bytes; null, undefined or an empty buffer must never replace a save. */
    function hasSaveData(state) {
        return !!state && (state.byteLength || state.length || 0) > 0;
    }

    window.__rommPlayer = { ExitCombo: ExitCombo, hasSaveData: hasSaveData };

    // Tests load this file without a page; only a real player page has the #game element.
    if (!document.getElementById('game')) {
        return;
    }

        // Served by the plugin at /RomM/Play/{romId}; every RomM call goes through the plugin,
        // authenticated with the viewer's own Jellyfin token (api_key), never RomM credentials.
        var match = /\/RomM\/Play\/(\d+)$/.exec(window.location.pathname);
        var romId = match ? match[1] : null;
        var key = new URLSearchParams(window.location.search).get('api_key') || '';
        var auth = '?api_key=' + encodeURIComponent(key);
        var statusEl = document.getElementById('status');
        var statusTimer = null;

        function status(text, sticky) {
            statusEl.textContent = text;
            window.clearTimeout(statusTimer);
            if (!sticky) {
                statusTimer = window.setTimeout(function () { statusEl.textContent = ''; }, 4000);
            }
        }

        function uploadState(state, screenshot) {
            // A core with nothing to save gives null or an empty buffer; never let that replace the last save.
            if (!hasSaveData(state)) {
                return Promise.reject(new Error('the game returned no save data'));
            }
            var form = new FormData();
            form.append('state', new Blob([state], { type: 'application/octet-stream' }), 'game.state');
            if (screenshot) {
                form.append('screenshot', new Blob([screenshot], { type: 'image/png' }), 'game.png');
            }
            return fetch('../State/' + romId + auth, { method: 'POST', body: form }).then(function (r) {
                if (!r.ok) {
                    throw new Error('HTTP ' + r.status);
                }
            });
        }

        function loadLatestState() {
            return fetch('../State/' + romId + auth).then(function (r) {
                if (r.status === 404) {
                    status('No saved state for this game yet.');
                    return null;
                }
                if (!r.ok) {
                    throw new Error('HTTP ' + r.status);
                }
                return r.arrayBuffer();
            }).then(function (buffer) {
                if (buffer) {
                    window.EJS_emulator.gameManager.loadState(new Uint8Array(buffer));
                    status('Loaded your latest saved state.');
                }
            });
        }

        if (!romId) {
            status('This player link is not valid.', true);
            return;
        }

        fetch('../Game/' + romId + auth).then(function (r) {
            if (!r.ok) {
                throw new Error(r.status === 409 ? 'this game cannot run in the browser' : 'HTTP ' + r.status);
            }
            return r.json();
        }).then(function (game) {
            window.EJS_player = '#game';
            window.EJS_core = game.core;
            window.EJS_gameID = Number(romId);
            window.EJS_gameName = game.name;
            window.EJS_gameUrl = '../Rom/' + romId + '/' + encodeURIComponent(game.fileName) + auth;
            if (game.biosFileName) {
                window.EJS_biosUrl = '../Bios/' + romId + '/' + encodeURIComponent(game.biosFileName) + auth;
            }
            window.EJS_pathtodata = '../ejs/';
            window.EJS_threads = Boolean(game.threads) && window.crossOriginIsolated === true;
            window.EJS_startOnLoaded = true;
            window.EJS_color = '#F2A93B';
            window.EJS_Buttons = { exitEmulation: false };
            window.EJS_defaultOptions = { 'save-state-location': 'browser' };
            window.EJS_onSaveState = function (e) {
                uploadState(e.state, e.screenshot)
                    .then(function () { status('Saved to RomM.'); })
                    .catch(function (err) { status('Could not save: ' + err.message, true); });
            };
            window.EJS_onLoadState = function () {
                loadLatestState().catch(function (err) { status('Could not load: ' + err.message, true); });
            };
            var loader = document.createElement('script');
            loader.src = '../ejs/loader.js';
            loader.onerror = function () { status('Could not load the emulator.', true); };
            document.body.appendChild(loader);
        }).catch(function (err) {
            status('Cannot start this game: ' + err.message, true);
        });

        // The Jellyfin overlay asks for a save before it closes; always answer so it never hangs.
        window.addEventListener('message', function (ev) {
            if (ev.origin !== window.location.origin || !ev.data || ev.data.type !== 'romm-exit') {
                return;
            }
            var reply = function () { window.parent.postMessage({ type: 'romm-saved' }, window.location.origin); };
            var emulator = window.EJS_emulator;
            if (!emulator || !emulator.started || !emulator.gameManager) {
                reply();
                return;
            }
            var state;
            try {
                state = emulator.gameManager.getState();
            } catch (e) {
                reply();
                return;
            }
            uploadState(state, null).then(reply, reply);
        });

    // Controller exit: poll the Gamepad API (works with Bluetooth controllers in Chromium browsers on Android TV).
    var combo = new ExitCombo(1000);
    var hinted = false;
    function pollControllers() {
        var pads = navigator.getGamepads ? Array.prototype.slice.call(navigator.getGamepads()) : [];
        if (!hinted && pads.some(function (p) { return p; })) {
            hinted = true;
            status('Controller ready. Hold Select + Start to save and exit.');
        }
        if (combo.update(pads, Date.now())) {
            window.parent.postMessage({ type: 'romm-request-exit' }, window.location.origin);
        }
        window.requestAnimationFrame(pollControllers);
    }
    window.requestAnimationFrame(pollControllers);
})();
