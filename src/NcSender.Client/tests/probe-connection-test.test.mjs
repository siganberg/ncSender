import { test, beforeEach, afterEach } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';

const probeDir = fileURLToPath(new URL('../src/features/probe/', import.meta.url));

// One bundle, so the test and the module share the same Vue.
const { outputFiles } = await build({
    stdin: {
        contents: `export * from './connection-test.ts'; export { ref, nextTick, effectScope } from 'vue';`,
        resolveDir: probeDir
    },
    bundle: true, write: false, format: 'esm', platform: 'node',
    define: { 'process.env.NODE_ENV': '"production"' }
});
const { useConnectionTest, probeLight, ref, nextTick, effectScope } =
    await import(`data:text/javascript;base64,${Buffer.from(outputFiles[0].text).toString('base64')}`);

const TEXT = { ready: 'Plate ready', touching: 'Touch', test: 'Touch the plate' };
let scope, required, active, type, connection;

beforeEach(() => {
    scope = effectScope();
    required = ref(true);
    active = ref(false);
    type = ref('autozero-touch');
    scope.run(() => { connection = useConnectionTest(required, () => active.value, type); });
});

afterEach(() => scope.stop());

const set = async (target, value) => { target.value = value; await nextTick(); };

test('waits for a real touch, and stays passed once the probe lets go', async () => {
    assert.equal(connection.state.value, 'waiting');
    await set(active, true);
    assert.equal(connection.state.value, 'passed');
    await set(active, false);
    assert.equal(connection.state.value, 'passed');
});

test('is off when it is not asked for, and a touch before it does not count', async () => {
    await set(required, false);
    assert.equal(connection.state.value, 'off');
    await set(active, true);
    await set(active, false);
    await set(required, true);
    assert.equal(connection.state.value, 'waiting');
});

test('another probe type is tested anew', async () => {
    await set(active, true);
    await set(active, false);
    await set(type, '3d-probe');
    assert.equal(connection.state.value, 'waiting');
});

test('a probe already closed when the test begins has to open first', async () => {
    await set(required, false);
    await set(active, true);
    await set(required, true);
    assert.equal(connection.state.value, 'waiting');
    assert.match(probeLight(true, 'waiting', TEXT).text, /separate it/);
    await set(active, false);
    assert.equal(connection.state.value, 'waiting');
    await set(active, true);
    assert.equal(connection.state.value, 'passed');
});

test('the light says what the test waits for, and shows a touch only while there is one', () => {
    assert.deepEqual(probeLight(false, 'off', TEXT), { tone: 'ready', text: 'Plate ready' });
    assert.deepEqual(probeLight(false, 'waiting', TEXT), { tone: 'waiting', text: 'Touch the plate' });
    assert.deepEqual(probeLight(false, 'passed', TEXT), { tone: 'ready', text: 'Connection OK' });
    for (const state of ['off', 'passed']) {
        assert.deepEqual(probeLight(true, state, TEXT), { tone: 'touch', text: 'Touch' });
    }
});

test('every probe tab uses the real light, and holds its demo while the test waits', () => {
    const panels = readdirSync(probeDir).filter((name) => name.endsWith('Panel.vue'));
    assert.equal(panels.length, 6);
    for (const name of panels) {
        const source = readFileSync(probeDir + name, 'utf8');
        assert.match(source, /<ProbeStatusLight\s+:probe-active="probeActive"\s+:test="connectionTest"/, name);
        assert.match(source, /:still="isProbing \|\| connectionTest === 'waiting'"/, name);
        assert.doesNotMatch(source, /progress\.touching/, name);
    }
    for (const name of readdirSync(probeDir).filter((n) => n.endsWith('Figure.vue'))) {
        const lamp = readFileSync(probeDir + name, 'utf8').match(/ledMaterial\?\.color\.setHex\((.*)\);/);
        if (lamp) assert.equal(lamp[1], 'props.probeActive ? LED_HIT : LED_IDLE', name);
    }
});
