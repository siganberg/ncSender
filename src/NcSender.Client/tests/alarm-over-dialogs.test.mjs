import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { createServer } from 'vite';
import vue from '@vitejs/plugin-vue';
import { createRenderer, h, nextTick, ref } from 'vue';

const SRC = fileURLToPath(new URL('../src', import.meta.url));
const read = (file) => readFileSync(`${SRC}/${file}`, 'utf8');

// Vite compiles components it loads in Node for server rendering, which never
// mounts or unmounts them. These tests need the browser version.
function browserVue() {
    const plugin = vue();
    const { transform } = plugin;
    plugin.transform = function (code, id, options) {
        return transform.call(this, code, id, { ...options, ssr: false });
    };
    return plugin;
}

// Just enough of a DOM to mount a component and read its tree.
const node = (tag) => ({ tag, props: {}, children: [], parent: null });
const remove = (child) => {
    if (child.parent) child.parent.children.splice(child.parent.children.indexOf(child), 1);
    child.parent = null;
};
const { createApp } = createRenderer({
    createElement: node,
    createText: (text) => ({ ...node('#text'), text }),
    createComment: () => node('#comment'),
    setText: (el, text) => { el.text = text; },
    setElementText: (el, text) => { el.text = text; },
    setScopeId: () => {},
    patchProp: (el, key, _previous, value) => { el.props[key] = value; },
    parentNode: (el) => el.parent,
    nextSibling: (el) => el.parent?.children[el.parent.children.indexOf(el) + 1] ?? null,
    insert: (el, parent, anchor) => {
        remove(el);
        const at = anchor ? parent.children.indexOf(anchor) : parent.children.length;
        parent.children.splice(at, 0, el);
        el.parent = parent;
    },
    remove
});

let server;
let Dialog;
let getAlarmPlacement;
let trackOpenDialog;
let isAnyDialogOpen;

before(async () => {
    globalThis.window = { addEventListener() {}, removeEventListener() {}, location: { hostname: 'localhost' } };
    server = await createServer({
        configFile: false,
        root: SRC,
        logLevel: 'error',
        appType: 'custom',
        plugins: [browserVue()],
        resolve: { alias: { '@': SRC } },
        optimizeDeps: { noDiscovery: true },
        server: { middlewareMode: true, hmr: false, watch: null }
    });
    ({ default: Dialog } = await server.ssrLoadModule('/components/Dialog.vue'));
    ({ getAlarmPlacement } = await server.ssrLoadModule('/lib/alarm-placement.ts'));
    ({ trackOpenDialog, isAnyDialogOpen } = await server.ssrLoadModule('/composables/useOpenDialogs.ts'));
});

after(async () => {
    await server?.close();
    delete globalThis.window;
});

function mount(component) {
    const app = createApp(component);
    app.mount(node('root'));
    return app;
}

test('alarm stays in the visualizer card while no dialog is open', () => {
    assert.equal(getAlarmPlacement(false, false), 'card');
});

test('alarm goes over the probe dialog, and to the bar for any other dialog', () => {
    assert.equal(getAlarmPlacement(true, true), 'over-probe');
    assert.equal(getAlarmPlacement(false, true), 'bar');
});

test('the shared Dialog counts as open only while it is mounted', async () => {
    const outer = ref(false);
    const inner = ref(false);
    const app = mount({
        render: () => [outer.value ? h(Dialog) : null, inner.value ? h(Dialog) : null]
    });
    assert.equal(isAnyDialogOpen.value, false);

    outer.value = true;
    inner.value = true;
    await nextTick();
    assert.equal(isAnyDialogOpen.value, true);

    inner.value = false;
    await nextTick();
    assert.equal(isAnyDialogOpen.value, true, 'closing one of two dialogs leaves the other open');

    outer.value = false;
    await nextTick();
    assert.equal(isAnyDialogOpen.value, false);
    app.unmount();
});

test('an overlay that stays mounted counts only while it is shown', async () => {
    const shown = ref(false);
    const app = mount({
        setup() {
            trackOpenDialog(() => shown.value);
            return () => null;
        }
    });
    assert.equal(isAnyDialogOpen.value, false);

    shown.value = true;
    await nextTick();
    assert.equal(isAnyDialogOpen.value, true);

    shown.value = false;
    await nextTick();
    assert.equal(isAnyDialogOpen.value, false);

    shown.value = true;
    await nextTick();
    app.unmount();
    assert.equal(isAnyDialogOpen.value, false, 'unmounting while shown releases it');
});

test('alarm layers sit above the dialogs they must cover', () => {
    const zIndex = (file, pattern) => {
        const match = read(file).match(pattern);
        assert.ok(match, `no z-index found in ${file}`);
        return Number(match[1]);
    };
    const visualizer = 'features/toolpath/GCodeVisualizer.vue';
    const overProbe = zIndex(visualizer, /\.visualizer-dialog--over-probe \{[^}]*z-index: (\d+)/);
    const bar = zIndex(visualizer, /\.visualizer-dialog--bar \{[^}]*z-index: (\d+)/);
    const dialog = zIndex('components/Dialog.vue', /\.dialog-backdrop \{[^}]*z-index: (\d+)/);
    const calibration = zIndex('features/probe/AutoZeroAirCalibrationDialog.vue', /:z-index="(\d+)"/);
    const gates = zIndex('components/GateHost.vue', /:z-index="(\d+) \+ index"/);

    assert.ok(overProbe > dialog, 'above the probe dialog');
    assert.ok(overProbe > calibration, 'above the probe calibration dialog');
    assert.ok(overProbe < gates, 'below the gate dialogs');
    assert.ok(bar > gates, 'the bar is above the gate dialogs');
});
