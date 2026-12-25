<!--
  The pictures of the AutoZeroAir calibration guide, on the real probe (baked
  from its STEP, models/autozeroair.ncfx): hole up ("up"), and turned over to
  show its seat and lip ("down").

  Both carry the caliper sizes as lettered dimension lines; the active one
  closes on its size like caliper jaws, and the probe turns over when the
  view changes.

  Its own small WebGL view; it stops when the dialog closes.
-->
<template>
  <div ref="host" class="azc" role="img" :aria-label="label">
    <canvas ref="canvas" class="azc__canvas"></canvas>
    <svg class="azc__over" :viewBox="`0 0 ${size.w} ${size.h}`" aria-hidden="true">
      <template v-if="!turning">
        <text v-for="t in texts" :key="t.text + t.x" :x="t.x" :y="t.y" text-anchor="middle" class="azc__text">{{ t.text }}</text>
        <g
          v-for="d in dims"
          :key="d.key + (d.key === active ? '-on' : '')"
          class="azc__dim"
          :class="{ 'is-on': d.key === active }"
          :style="{ '--jx': `${d.jx}px`, '--jy': `${d.jy}px` }"
          @click="emit('pick', d.key)"
        >
          <path :d="d.ext" class="azc__dim-ext" />
          <path :d="d.line" class="azc__dim-line" pathLength="1" />
          <path :d="d.jawA" class="azc__jaw azc__jaw--a" />
          <path :d="d.jawB" class="azc__jaw azc__jaw--b" />
          <rect :x="d.mx - 13" :y="d.my - 13" width="26" height="26" rx="7" class="azc__dim-box" />
          <text :x="d.mx" :y="d.my + 5" text-anchor="middle" class="azc__dim-key">{{ d.key }}</text>
        </g>
      </template>
    </svg>
  </div>
</template>

<script setup lang="ts">
import { onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue';
import * as THREE from 'three';
import { loadAutoZeroAirModel, matcapTexture } from './autozeroair-model';
import { AZA_BLOCK } from './nczeroair-calibration';

export type CalScene = 'up' | 'down';

const props = withDefaults(defineProps<{
  scene: CalScene;
  /** The caliper size being typed: its line is drawn in the accent colour. */
  active?: string;
  label?: string;
  seatLabel?: string;
  lipLabel?: string;
}>(), { active: '', label: '', seatLabel: '', lipLabel: '' });

const emit = defineEmits<{ (e: 'pick', key: string): void }>();

// Frame: the corner the probe would sit on is the origin, the material
// toward +X +Y, its top at z 0. The probe's outer faces are then at
// -10 and 50, its top at 25, the hole's centre at (20, 20). Millimetres.
type P3 = [number, number, number];
const B = AZA_BLOCK;
const LO = -B.side, HI = B.size - B.side;
const TURN_MS = 650;
const JAW = 4;                 // half a jaw's length, mm

const host = ref<HTMLDivElement | null>(null);
const canvas = ref<HTMLCanvasElement | null>(null);
const size = reactive({ w: 520, h: 400 });
const turning = ref(false);

interface Dim { key: string; ext: string; line: string; jawA: string; jawB: string; mx: number; my: number; jx: number; jy: number }
const dims = ref<Dim[]>([]);
const texts = ref<{ x: number; y: number; text: string }[]>([]);

const reduced = typeof window !== 'undefined' && !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

let renderer: THREE.WebGLRenderer | null = null;
let scene3: THREE.Scene;
let camera: THREE.PerspectiveCamera;
let probe: THREE.Group;
const owned: { dispose(): void }[] = [];
let raf = 0;
let resizeObserver: ResizeObserver | null = null;
let dirty = true;
let turn = props.scene === 'down' ? 1 : 0;   // 0 hole up, 1 turned over
let turnFrom = turn, turnTo = turn, turnStart = 0;

const textures: Record<string, THREE.CanvasTexture> = {};
function matcap(color: number, bright = false) {
  const kind = bright ? 'bright' : 'plain';
  if (!textures[kind]) { textures[kind] = matcapTexture(bright); owned.push(textures[kind]); }
  const m = new THREE.MeshMatcapMaterial({ matcap: textures[kind], color });
  owned.push(m);
  return m;
}
const geom = <G extends THREE.BufferGeometry>(g: G) => { owned.push(g); return g; };
function outline(mesh: THREE.Mesh, color: number, opacity = 0.5) {
  const m = new THREE.LineBasicMaterial({ color, transparent: true, opacity });
  owned.push(m);
  mesh.add(new THREE.LineSegments(geom(new THREE.EdgesGeometry(mesh.geometry, 40)), m));
}

function buildScene() {
  scene3 = new THREE.Scene();
  // A long lens: upright edges stay close to parallel, so the size lines read straight.
  camera = new THREE.PerspectiveCamera(18, 4 / 3, 5, 3000);
  camera.up.set(0, 0, 1);

  probe = new THREE.Group();
  scene3.add(probe);
  loadAutoZeroAirModel().then((groups) => {
    groups.forEach((g) => owned.push(g.geometry));
    if (!renderer) return;
    for (const g of groups) {
      let material: THREE.Material;
      if (g.role === 'led') {
        material = new THREE.MeshBasicMaterial({ color: 0x3ccf63 });
        owned.push(material);
      } else {
        material = matcap(g.role === 'body' ? 0xc9d0da : 0x2b323c);
      }
      const mesh = new THREE.Mesh(g.geometry, material);
      if (g.role === 'body') outline(mesh, 0x0d1219, 0.45);
      probe.add(mesh);
    }
  }).catch((error) => console.warn('[AutoZeroAirCalFigure] model failed to load', error));
}

/* ---- What is shown, and from where ---- */
function arrange() {
  const down = props.scene === 'down';
  const aim = down ? new THREE.Vector3(B.centre + 4, B.centre, 15) : new THREE.Vector3(B.centre + 6, B.centre + 6, 4);
  const aspect = size.w / Math.max(1, size.h);
  camera.position.copy(aim).addScaledVector(new THREE.Vector3(-0.62, -0.86, 0.78).normalize(), (down ? 291 : 300) * Math.max(1, 1 / aspect));
  camera.lookAt(aim);
  camera.updateMatrixWorld();
  dirty = true;
}

// Turned over about its left-to-right axis: the left lip stays left, the
// front lip goes to the back, and the top face lies where the seat was.
function placeProbe() {
  const k = turn < 0.5 ? 2 * turn * turn : 1 - Math.pow(-2 * turn + 2, 2) / 2;
  probe.rotation.set(k * Math.PI, 0, 0);
  // Lifted clear while it turns, then down on its top face.
  probe.position.set(B.centre, B.centre, k * B.top + Math.sin(k * Math.PI) * 34);
}

const px = (p: P3): [number, number] => {
  const v = new THREE.Vector3(...p).project(camera);
  return [(v.x + 1) / 2 * size.w, (1 - v.y) / 2 * size.h];
};
const at = (p: [number, number]) => `${p[0].toFixed(1)} ${p[1].toFixed(1)}`;

// A size from a to b, its line moved off the part by `off`. The jaws at its
// ends lie along `across`, a direction on the part (by default the way the
// line was moved), so they sit square to the part's edges in the picture
// and not to the screen.
function dim(key: string, a: P3, b: P3, off: P3, across: P3 = off): Dim {
  const add = (p: P3, d: P3, k = 1): P3 => [p[0] + d[0] * k, p[1] + d[1] * k, p[2] + d[2] * k];
  const a1 = px(a), b1 = px(b);
  const a3 = add(a, off), b3 = add(b, off);
  const a2 = px(a3), b2 = px(b3);
  const len = Math.hypot(b2[0] - a2[0], b2[1] - a2[1]) || 1;
  const ux = (b2[0] - a2[0]) / len, uy = (b2[1] - a2[1]) / len;
  const reach = JAW / Math.hypot(...across);
  const jaw = (p: P3) => `M${at(px(add(p, across, -reach)))}L${at(px(add(p, across, reach)))}`;
  // A line too short to carry its letter has it just beyond, the way the line was moved.
  const moved = Math.hypot(a2[0] - a1[0], a2[1] - a1[1]);
  const out = len < 64 && moved > 1 ? 24 / moved : 0;
  return {
    key,
    ext: `M${at(a1)}L${at(a2)}M${at(b1)}L${at(b2)}`,
    line: `M${at(a2)}L${at(b2)}`,
    jawA: jaw(a3), jawB: jaw(b3),
    mx: (a2[0] + b2[0]) / 2 + (a2[0] - a1[0]) * out, my: (a2[1] + b2[1]) / 2 + (a2[1] - a1[1]) * out,
    jx: ux * 14, jy: uy * 14,
  };
}

function overlay() {
  const full = B.top + B.lip;
  if (props.scene === 'up') {
    dims.value = [
      dim('A', [LO, LO, -B.lip], [HI, LO, -B.lip], [0, 0, -9]),
      dim('B', [LO, LO, -B.lip], [LO, HI, -B.lip], [0, 0, -9]),
      dim('F', [B.centre, B.centre, B.top], [B.centre, B.centre, B.top - B.depth], [0, 0, 0], [1, 0, 0]),
    ];
    texts.value = [];
  } else {
    // Turned over: the seat is at 25, the lip's edge at 29, the front lip at the back.
    dims.value = [
      // On the front face, which has no lip: from the top face (down here) up to the seat.
      dim('C', [28, LO, 0], [28, LO, B.top], [0, 0, 0], [1, 0, 0]),
      dim('D', [LO, LO, full], [0, LO, full], [0, 0, 10]),
      dim('E', [HI, HI - B.side, full], [HI, HI, full], [0, 0, 10]),
    ];
    const mk = (p: P3, text: string) => { const q = px(p); return { x: q[0], y: q[1] + 4, text }; };
    texts.value = [mk([27, 12, B.top], props.seatLabel), mk([LO / 2, 22, full], props.lipLabel), mk([24, HI - B.side / 2, full], props.lipLabel)];
  }
}

function resize() {
  if (!renderer || !host.value) return;
  size.w = Math.max(1, host.value.clientWidth);
  size.h = Math.max(1, host.value.clientHeight);
  renderer.setSize(size.w, size.h, false);
  camera.aspect = size.w / size.h;
  camera.updateProjectionMatrix();
  arrange();
}

function frame(now: number) {
  raf = requestAnimationFrame(frame);
  if (!renderer || document.hidden) return;
  if (turning.value) {
    const k = reduced ? 1 : Math.min(1, (now - turnStart) / TURN_MS);
    turn = turnFrom + (turnTo - turnFrom) * k;
    if (k >= 1) { turning.value = false; dirty = true; }
  }
  placeProbe();
  if (dirty && !turning.value) { overlay(); dirty = false; }
  renderer.render(scene3, camera);
}

onMounted(() => {
  if (!canvas.value) return;
  try {
    renderer = new THREE.WebGLRenderer({ canvas: canvas.value, antialias: true, alpha: true });
  } catch (e) {
    console.warn('[AutoZeroAirCalFigure] WebGL unavailable', e);
    return;
  }
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.setClearColor(0x000000, 0);
  buildScene();
  resizeObserver = new ResizeObserver(resize);
  if (host.value) resizeObserver.observe(host.value);
  resize();
  raf = requestAnimationFrame(frame);
});

// Top and underside are one probe: it turns over.
watch(() => props.scene, (now) => {
  if (!renderer) return;
  arrange();
  const target = now === 'down' ? 1 : 0;
  if (target === turn) return;
  turnFrom = turn; turnTo = target; turnStart = performance.now(); turning.value = true;
});
watch(() => [props.seatLabel, props.lipLabel], () => { if (renderer) arrange(); });

onBeforeUnmount(() => {
  cancelAnimationFrame(raf);
  resizeObserver?.disconnect();
  owned.forEach((o) => o.dispose());
  renderer?.dispose();
  renderer = null;
});
</script>

<style scoped>
/* Wide by default; a container that has room to give sets --azc-height to fill it. */
.azc { position: relative; width: 100%; aspect-ratio: var(--azc-ratio, 13 / 10); height: var(--azc-height, auto); }
.azc__canvas, .azc__over { position: absolute; inset: 0; width: 100%; height: 100%; display: block; }
.azc__over { font-family: inherit; overflow: visible; }
.azc__text { font-size: 13px; font-weight: 700; fill: #fff; paint-order: stroke; stroke: rgba(13, 18, 25, 0.75); stroke-width: 3px; }

.azc__dim { cursor: pointer; color: var(--color-text-primary); }
.azc__dim.is-on { color: var(--color-accent); }
.azc__dim-ext { stroke: currentColor; stroke-width: 1; opacity: 0.6; fill: none; }
.azc__dim-line { stroke: currentColor; stroke-width: 2; fill: none; }
.azc__dim.is-on .azc__dim-line { stroke-width: 3; stroke-dasharray: 1; animation: azc-draw 0.45s ease-out both; }
.azc__jaw { stroke: currentColor; stroke-width: 2; fill: none; opacity: 0; }
.azc__dim.is-on .azc__jaw { opacity: 1; stroke-width: 3.5; stroke-linecap: round; }
.azc__dim.is-on .azc__jaw--a { animation: azc-jaw-a 0.55s cubic-bezier(0.2, 0.9, 0.3, 1.2) both; }
.azc__dim.is-on .azc__jaw--b { animation: azc-jaw-b 0.55s cubic-bezier(0.2, 0.9, 0.3, 1.2) both; }
.azc__dim-box { fill: var(--color-surface); stroke: currentColor; stroke-width: 1.5; }
.azc__dim.is-on .azc__dim-box { fill: var(--color-accent); }
.azc__dim-key { font-size: 14px; font-weight: 800; fill: var(--color-text-primary); }
.azc__dim.is-on .azc__dim-key { fill: #fff; }
@keyframes azc-draw { from { stroke-dashoffset: 1; } to { stroke-dashoffset: 0; } }
/* The jaws start open, beyond the ends of the size, and close onto it. */
@keyframes azc-jaw-a { from { transform: translate(calc(var(--jx) * -1), calc(var(--jy) * -1)); opacity: 0; } to { transform: none; opacity: 1; } }
@keyframes azc-jaw-b { from { transform: translate(var(--jx), var(--jy)); opacity: 0; } to { transform: none; opacity: 1; } }

@media (prefers-reduced-motion: reduce) {
  .azc__dim.is-on .azc__dim-line, .azc__dim.is-on .azc__jaw--a, .azc__dim.is-on .azc__jaw--b { animation: none; }
}
</style>
