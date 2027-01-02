import { test, beforeEach, afterEach, mock } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { transformSync } from 'esbuild';

const source = readFileSync(new URL('../src/lib/coolant-switch.ts', import.meta.url), 'utf8');
const { code } = transformSync(source, { loader: 'ts', format: 'esm' });
const { createCoolantConfirm, COOLANT_CONFIRM_MS } = await import(`data:text/javascript,${encodeURIComponent(code)}`);

let machine;
let switches;
let confirm;

beforeEach(() => {
    mock.timers.enable({ apis: ['setTimeout'] });
    machine = { M7: false, M8: false };
    switches = { flood: false, mist: false };
    confirm = createCoolantConfirm(
        (onCommand) => machine[onCommand],
        (key, on) => { switches[key] = on; }
    );
});

afterEach(() => mock.timers.reset());

test('a switch the controller ignored goes back to the reported state', () => {
    switches.mist = true;
    confirm.sent('mist', 'M7');

    mock.timers.tick(COOLANT_CONFIRM_MS - 1);
    assert.equal(switches.mist, true, 'moves at once and waits for the controller');
    mock.timers.tick(1);
    assert.equal(switches.mist, false);
});

test('a switch the controller followed stays where it is', () => {
    switches.mist = true;
    confirm.sent('mist', 'M7');
    machine.M7 = true;

    mock.timers.tick(COOLANT_CONFIRM_MS);
    assert.equal(switches.mist, true);
});

test('a second click restarts the wait, and flood and mist wait apart', () => {
    switches.mist = true;
    confirm.sent('mist', 'M7');
    mock.timers.tick(COOLANT_CONFIRM_MS - 100);
    switches.mist = false;
    machine.M7 = true;
    confirm.sent('mist', 'M7');
    switches.flood = true;
    confirm.sent('flood', 'M8');

    mock.timers.tick(100);
    assert.equal(switches.mist, false, 'the first wait no longer counts');
    mock.timers.tick(COOLANT_CONFIRM_MS - 100);
    assert.deepEqual(switches, { flood: false, mist: true });
});

test('nothing is touched after the view closes', () => {
    switches.mist = true;
    confirm.sent('mist', 'M7');
    confirm.dispose();

    mock.timers.tick(COOLANT_CONFIRM_MS);
    assert.equal(switches.mist, true);
});
