// Tests for Jellyfin.Plugin.RomM/Web/client.js, run with `node --test` (scripts/test.sh).
// The real file runs in a vm sandbox with a minimal browser stub; the tests use its window.__rommGamesUi.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const source = readFileSync(fileURLToPath(new URL('../../Jellyfin.Plugin.RomM/Web/client.js', import.meta.url)), 'utf8');

function loadClient() {
    const noop = () => {};
    const document = { addEventListener: noop, querySelectorAll: () => [], querySelector: () => null, documentElement: {} };
    const window = { location: { hash: '', search: '' }, addEventListener: noop, setTimeout: () => 0, clearTimeout: noop };
    const sandbox = { window, document, URL, URLSearchParams, console, MutationObserver: class { observe() {} } };
    vm.createContext(sandbox);
    vm.runInContext(source, sandbox);
    return window.__rommGamesUi;
}

const ui = loadClient();
const LIB = '8f3e04c1bc361191c16f63a5c8f9c190';

test('recognises the Games library view by topParentId', () => {
    assert.equal(ui.isGamesLibraryView(`#/movies?topParentId=${LIB}&collectionType=movies`, LIB), true);
});

test('recognises dashed and upper-case ids and parentId routes', () => {
    const dashed = '8F3E04C1-BC36-1191-C16F-63A5C8F9C190';
    assert.equal(ui.isGamesLibraryView(`#/movies?topParentId=${dashed}`, LIB), true);
    assert.equal(ui.isGamesLibraryView(`#/list?parentId=${LIB}&genreId=1`, LIB), true);
});

test('leaves other libraries, other pages and an unknown library alone', () => {
    assert.equal(ui.isGamesLibraryView('#/movies?topParentId=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', LIB), false);
    assert.equal(ui.isGamesLibraryView('#/home', LIB), false);
    assert.equal(ui.isGamesLibraryView(`#/movies?topParentId=${LIB}`, null), false);
    assert.equal(ui.isGamesLibraryView('', LIB), false);
});

test('hides sort options games have no data for, by data-id', () => {
    assert.equal(ui.isHiddenSort('Runtime,SortName,ProductionYear'), true);
    assert.equal(ui.isHiddenSort('OfficialRating,SortName,ProductionYear'), true);
    assert.equal(ui.isHiddenSort('CriticRating,SortName,ProductionYear'), true);
});

test('keeps sort options that work for games', () => {
    for (const id of ['SortName,ProductionYear', 'Random', 'CommunityRating,SortName,ProductionYear', 'DateCreated,SortName,ProductionYear',
        'DatePlayed,SortName,ProductionYear', 'PlayCount,SortName,ProductionYear', 'PremiereDate,SortName,ProductionYear']) {
        assert.equal(ui.isHiddenSort(id), false, id);
    }
    assert.equal(ui.isHiddenSort(null), false);
});

test('hides video-only filter sections and renames Tags to Platforms', () => {
    assert.equal(ui.filterSectionAction('features emby-collapse'), 'hide');
    assert.equal(ui.filterSectionAction('videoTypeFilters emby-collapse'), 'hide');
    assert.equal(ui.filterSectionAction('tagFilters emby-collapse'), 'rename');
    assert.equal(ui.labels.tags, 'Platforms');
});

test('keeps filter sections that work for games', () => {
    for (const cls of ['emby-collapse', 'genreFilters emby-collapse', 'yearFilters emby-collapse', 'officialRatingFilters emby-collapse hide']) {
        assert.equal(ui.filterSectionAction(cls), null, cls);
    }
    assert.equal(ui.filterSectionAction(undefined), null);
});

test('hides only the Resumable checkbox among the standard filters', () => {
    assert.equal(ui.isHiddenFilter('IsResumable'), true);
    for (const f of ['IsPlayed', 'IsUnPlayed', 'IsFavorite']) {
        assert.equal(ui.isHiddenFilter(f), false, f);
    }
});

test('labels the first tab Games and uses a controller placeholder', () => {
    assert.equal(ui.labels.firstTab, 'Games');
    assert.equal(ui.placeholderIcon, 'sports_esports');
});

test('collections in the Games library are only the game collections', () => {
    const q = ui.collectionQuery({ IncludeItemTypes: 'BoxSet', ParentId: LIB, Recursive: true, SortBy: 'SortName' }, LIB);
    assert.equal(q.Tags, 'RomM Games');
    assert.equal(q.IsLocked, undefined);
    assert.equal(q.SortBy, 'SortName');
});

test('collections anywhere else leave the locked game collections out', () => {
    for (const parent of ['bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb', undefined]) {
        const q = ui.collectionQuery({ IncludeItemTypes: 'BoxSet', ParentId: parent, Recursive: true }, LIB);
        assert.equal(q.IsLocked, false, String(parent));
        assert.equal(q.Tags, undefined);
    }
});

test('queries that are not about collections pass through unchanged', () => {
    const query = { IncludeItemTypes: 'Movie', ParentId: LIB };
    assert.deepEqual(ui.collectionQuery(query, LIB), { IncludeItemTypes: 'Movie', ParentId: LIB });
    assert.deepEqual(ui.collectionQuery({ IncludeItemTypes: 'Movie,BoxSet' }, null), { IncludeItemTypes: 'Movie,BoxSet' });
});

test('dashed library ids and comma lists are matched', () => {
    const q = ui.collectionQuery({ IncludeItemTypes: 'BoxSet,Folder', ParentId: '8F3E04C1-BC36-1191-C16F-63A5C8F9C190' }, LIB);
    assert.equal(q.Tags, 'RomM Games');
});

test('the caller query is not mutated', () => {
    const query = { IncludeItemTypes: 'BoxSet', ParentId: LIB };
    ui.collectionQuery(query, LIB);
    assert.deepEqual(query, { IncludeItemTypes: 'BoxSet', ParentId: LIB });
});

test('an unlinked user is asked to link unless sharing is allowed and they chose to play shared', () => {
    assert.equal(ui.linkDialogNeeded({ linked: true, allowShared: true }, false), false);
    assert.equal(ui.linkDialogNeeded({ linked: true, allowShared: false }, false), false);
    assert.equal(ui.linkDialogNeeded({ linked: false, allowShared: true }, false), true);
    assert.equal(ui.linkDialogNeeded({ linked: false, allowShared: true }, true), false);
    assert.equal(ui.linkDialogNeeded({ linked: false, allowShared: false }, true), true, 'a remembered choice cannot bypass a required link');
});

test('a missing or failed account lookup never blocks play', () => {
    assert.equal(ui.linkDialogNeeded(null, false), false);
});

test("recognises Jellyfin's synthetic gamepad key events and nothing else", () => {
    for (const key of ['GamepadA', 'GamepadB', 'GamepadDPadUp', 'GamepadLeftThumbStickLeft']) {
        assert.equal(ui.isBridgeKeyEvent({ key }), true, key);
    }
    for (const key of ['Escape', 'Enter', 'ArrowUp', 'a', '', undefined]) {
        assert.equal(ui.isBridgeKeyEvent({ key }), false, String(key));
    }
    assert.equal(ui.isBridgeKeyEvent(null), false);
});

test('the link to RomM\'s token page is only ever an http(s) address the server sent', () => {
    assert.equal(ui.tokensPageLink({ rommTokensUrl: 'https://games.example.org/client-api-tokens' }), 'https://games.example.org/client-api-tokens');
    assert.equal(ui.tokensPageLink({ rommTokensUrl: 'http://romm.local/client-api-tokens' }), 'http://romm.local/client-api-tokens');
    assert.equal(ui.tokensPageLink({ rommTokensUrl: 'javascript:alert(1)' }), null);
    assert.equal(ui.tokensPageLink({ rommTokensUrl: '//evil.example/x' }), null);
    assert.equal(ui.tokensPageLink({ rommTokensUrl: null }), null);
    assert.equal(ui.tokensPageLink({}), null);
    assert.equal(ui.tokensPageLink(null), null);
    assert.equal(ui.tokensPageLink({ rommTokensUrl: 'https://user:pw@games.example.org/client-api-tokens' }), null);
    assert.equal(ui.tokensPageLink({ rommTokensUrl: 'https://user@games.example.org/client-api-tokens' }), null);
});
