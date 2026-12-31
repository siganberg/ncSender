import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';

const { outputFiles } = await build({
    entryPoints: [fileURLToPath(new URL('../src/features/probe/backlash.ts', import.meta.url))],
    bundle: true, write: false, format: 'esm', platform: 'node',
    define: { 'process.env.NODE_ENV': '"production"' }
});
const { judgeBacklash } = await import(`data:text/javascript;base64,${Buffer.from(outputFiles[0].text).toString('base64')}`);

const near = (centre, wobble = 0.004) => Array.from({ length: 10 }, (_, i) => centre + (i % 2 ? wobble : -wobble));

test('steady readings give their median as the slack', () => {
    const result = judgeBacklash('Y-', near(0.12), 0.005);
    assert.equal(result.verdict, 'slack');
    assert.equal(result.axis, 'Y');
    assert.ok(Math.abs(result.slack - 0.12) < 1e-9);
});

test('a gap as small as the probe\'s own play is not called backlash', () => {
    assert.equal(judgeBacklash('X+', near(0.01), 0.002).verdict, 'none');
    assert.equal(judgeBacklash('X+', near(-0.003), 0.002).verdict, 'none');
});

test('readings that jump about, or a surface that moves, are not trusted', () => {
    assert.equal(judgeBacklash('X+', [...near(0.12).slice(1), 0.3], 0.005).verdict, 'unsteady');
    assert.equal(judgeBacklash('X+', near(0.12), 0.08).verdict, 'unsteady');
    assert.equal(judgeBacklash('X+', near(-0.1), 0.005).verdict, 'unsteady');
});

test('too few readings say nothing', () => {
    assert.equal(judgeBacklash('Z-', [0.1, 0.1, 0.1, 0.1], 0), null);
});
