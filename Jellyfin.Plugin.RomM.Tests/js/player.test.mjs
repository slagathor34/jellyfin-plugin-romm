// Tests for Jellyfin.Plugin.RomM/Web/player.js (node --test). The real file runs in a vm sandbox; the
// game does not start because the stub document has no #game element.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const source = readFileSync(fileURLToPath(new URL('../../Jellyfin.Plugin.RomM/Web/player.js', import.meta.url)), 'utf8');
const window = { location: { pathname: '/RomM/Play/42', search: '' }, addEventListener: () => {}, setTimeout: () => 0, clearTimeout: () => {} };
const sandbox = { window, document: { getElementById: () => null }, URLSearchParams, console, navigator: {} };
vm.createContext(sandbox);
vm.runInContext(source, sandbox);
const { ExitCombo, hasSaveData } = window.__rommPlayer;

const pad = (...pressed) => ({ buttons: Array.from({ length: 17 }, (_, i) => ({ pressed: pressed.includes(i) })) });
const SELECT = 8, START = 9;

test('holding Select + Start for a second asks to exit, once', () => {
    const combo = new ExitCombo(1000);
    assert.equal(combo.update([pad(SELECT, START)], 0), false);
    assert.equal(combo.update([pad(SELECT, START)], 999), false);
    assert.equal(combo.update([pad(SELECT, START)], 1000), true);
    assert.equal(combo.update([pad(SELECT, START)], 1500), false, 'fires once per hold');
});

test('letting go early cancels, and a new hold starts the clock again', () => {
    const combo = new ExitCombo(1000);
    combo.update([pad(SELECT, START)], 0);
    combo.update([pad(SELECT)], 600);
    assert.equal(combo.update([pad(SELECT, START)], 900), false);
    assert.equal(combo.update([pad(SELECT, START)], 1800), false);
    assert.equal(combo.update([pad(SELECT, START)], 1900), true);
});

test('after firing, releasing re-arms the combo', () => {
    const combo = new ExitCombo(1000);
    combo.update([pad(SELECT, START)], 0);
    assert.equal(combo.update([pad(SELECT, START)], 1000), true);
    combo.update([pad()], 1100);
    combo.update([pad(SELECT, START)], 1200);
    assert.equal(combo.update([pad(SELECT, START)], 2200), true);
});

test('Select or Start alone, other buttons and no controller never exit', () => {
    const combo = new ExitCombo(1000);
    for (const pads of [[pad(SELECT)], [pad(START)], [pad(0, 1, 2, 3)], [], [null]]) {
        combo.update(pads, 0);
        assert.equal(combo.update(pads, 5000), false, JSON.stringify(pads));
    }
});

test('the combo can come from any connected controller', () => {
    const combo = new ExitCombo(1000);
    combo.update([pad(), pad(SELECT, START)], 0);
    assert.equal(combo.update([pad(), pad(SELECT, START)], 1000), true);
});

test('only a state with bytes counts as save data, so an empty one never overwrites the last save', () => {
    assert.equal(hasSaveData(new Uint8Array([1, 2, 3])), true);
    assert.equal(hasSaveData(new Uint8Array([1]).buffer), true);
    assert.equal(hasSaveData(new Uint8Array(0)), false);
    assert.equal(hasSaveData(new ArrayBuffer(0)), false);
    assert.equal(hasSaveData(null), false);
    assert.equal(hasSaveData(undefined), false);
});
