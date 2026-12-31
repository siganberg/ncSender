import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';

const { outputFiles } = await build({
    entryPoints: [fileURLToPath(new URL('../src/features/probe/backlash.ts', import.meta.url))],
    bundle: true, write: false, format: 'esm', platform: 'node',
    define: { 'process.env.NODE_ENV': '"production"' }
});
const { judgeBacklash, summariseBacklash } = await import(`data:text/javascript;base64,${Buffer.from(outputFiles[0].text).toString('base64')}`);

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

const run = (approach, at, slack, wobble) => ({ approach, at, readings: near(slack, wobble), touchSpread: 0.004 });

test('one run is enough for a summary', () => {
    const s = summariseBacklash('X', [run('X+', -400, 0.12)]);
    assert.equal(s.state, 'even');
    assert.equal(s.places, 1);
});

test('alike everywhere is even; larger in one place is uneven, and says where', () => {
    assert.equal(summariseBacklash('X', [run('X+', -700, 0.12), run('X+', -400, 0.13), run('X+', -50, 0.12)]).state, 'even');
    const s = summariseBacklash('X', [run('X+', -700, 0.05), run('X+', -400, 0.14), run('X+', -50, 0.05)]);
    assert.equal(s.state, 'uneven');
    assert.equal(s.maxAt, -400);
    assert.equal(s.places, 3);
});

test('X+ and X- on one block should agree', () => {
    assert.equal(summariseBacklash('X', [run('X+', -400, 0.12), run('X-', -370, 0.12)]).state, 'even');
    assert.equal(summariseBacklash('X', [run('X+', -400, 0.12), run('X-', -370, 0.2)]).state, 'directions');
});

test('runs at one spot that disagree point to the setup, not the axis', () => {
    assert.equal(summariseBacklash('X', [run('X+', -400, 0.05), run('X+', -401, 0.14)]).state, 'repeats');
});

test('other axes and unsteady runs stay out of the summary', () => {
    const s = summariseBacklash('X', [run('X+', -400, 0.12), run('Y+', -400, 0.5), run('X+', -100, 0.3, 0.1)]);
    assert.equal(s.runs, 1);
    assert.equal(s.state, 'even');
    assert.equal(summariseBacklash('Z', [run('X+', -400, 0.12)]), null);
});

test('small gaps everywhere mean no backlash found', () => {
    assert.equal(summariseBacklash('Y', [run('Y+', -400, 0.01), run('Y-', -100, 0.005)]).state, 'none');
});
