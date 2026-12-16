<!--
  RapidChangeATC Air (the wireless board in a RapidChange ATC magazine): its two
  sensors and its dust cover, inside the Accessories dialog. Every setting is
  kept on the device. Nothing moves when this opens: a servo moves only when
  a position is stepped, or Go / Open / Close is pressed.

  The same file serves both editions, so all text comes in through `labels`.
-->
<template>
  <!-- Deep sleep: off the air, so it shows as not connected. Say why, and how to get it back. -->
  <section v-if="!connected && power?.hibernating" class="rc-card">
    <div class="rc-card-header"><h3 class="rc-card-title">{{ labels.hibernatingTitle }}</h3></div>
    <p class="rc-note rc-note--flush rc-note--big">{{ whyText }}</p>
    <p class="rc-note rc-note--big">{{ wakeText }}</p>
  </section>
  <section v-else-if="!connected" class="rc-card">
    <div class="rc-card-header"><h3 class="rc-card-title">{{ labels.settings }}</h3></div>
    <p class="rc-note rc-note--flush">{{ labels.connectFirst }}</p>
  </section>

  <section v-if="connected && !settings" class="rc-card">
    <div class="rc-card-header">
      <h3 class="rc-card-title">{{ labels.settings }}</h3>
    </div>
    <p v-if="resting" class="rc-note rc-note--flush">{{ labels.wakeForSettings }}</p>
    <p v-else-if="error" class="rc-msg">{{ error }}</p>
    <p v-else class="rc-note rc-note--flush">{{ labels.reading }}</p>
  </section>

  <template v-if="connected && settings">
    <section class="rc-card">
      <div class="rc-card-header">
        <h3 class="rc-card-title">{{ labels.options }}</h3>
      </div>
      <p v-if="resting" class="rc-note rc-note--flush rc-note--below">{{ labels.restingNote }}</p>
      <table class="rc-inputs">
        <thead>
          <tr>
            <th>{{ labels.sensor }}</th><th>{{ labels.state }}</th>
            <th v-if="canDisable">{{ labels.enabled }}</th><th>{{ labels.invert }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="s in sensors" :key="s.key">
            <td><span class="rc-input-name">{{ s.label }}</span></td>
            <td>
              <span class="rc-input-state">
                <span :class="['rc-led', { 'rc-led--active': s.enabled && !!state?.awake && s.triggered, 'rc-led--unknown': state == null || !state.awake || !s.enabled }]"></span>
                {{ state == null || !state.awake || !s.enabled ? '—' : s.triggered ? labels.triggered : labels.idle }}
              </span>
            </td>
            <td v-if="canDisable">
              <ToggleSwitch :model-value="s.enabled" :disabled="saving"
                            @update:model-value="(v: boolean) => save({ [s.enableKey]: v })" />
            </td>
            <td>
              <ToggleSwitch :model-value="settings[s.key]" :disabled="saving || !s.enabled"
                            @update:model-value="(v: boolean) => save({ [s.key]: v })" />
            </td>
          </tr>
        </tbody>
      </table>
      <div class="rc-row">
        <span class="rc-row-label">{{ labels.filter }}<span class="rc-unit">ms</span></span>
        <div class="rc-step">
          <button type="button" class="rc-step__btn" :aria-label="labels.decrease" :disabled="draft.filterMs <= 0"
                  @pointerdown.prevent="hold('filterMs', -1)" @pointerup="release" @pointerleave="release"
                  @pointercancel="release" @contextmenu.prevent>−</button>
          <input class="rc-step__input" type="number" inputmode="numeric" :value="draft.filterMs"
                 @change="typed('filterMs', $event)" />
          <button type="button" class="rc-step__btn" :aria-label="labels.increase" :disabled="draft.filterMs >= 50"
                  @pointerdown.prevent="hold('filterMs', 1)" @pointerup="release" @pointerleave="release"
                  @pointercancel="release" @contextmenu.prevent>+</button>
        </div>
      </div>
      <!-- Opening and closing the cover is in the page header. -->
      <div class="rc-row">
        <span class="rc-row-label">{{ labels.hasCover }}</span>
        <ToggleSwitch :model-value="settings.hasCover" :disabled="saving"
                      @update:model-value="(v: boolean) => save({ hasCover: v })" />
      </div>
      <p class="rc-note">{{ labels.sensorsNote }}</p>
    </section>

    <!-- Servo tuning, hidden for now (showServoTuning). -->
    <section v-if="settings.hasCover && showServoTuning" class="rc-card rc-card--cover rc-card--tall">
      <div class="rc-card-header">
        <h3 class="rc-card-title">{{ labels.cover }}</h3>
      </div>
      <template v-if="true">
        <div v-for="servo in servos" :key="servo.id" class="rc-servo">
          <div class="rc-servo-head">
            <span class="rc-servo-title">{{ servo.title }}</span>
            <button type="button" class="rc-btn rc-btn--primary" :disabled="saving || !servoDirty(servo)"
                    @click="saveServo(servo)">{{ labels.savePositions }}</button>
          </div>
          <div v-for="f in servo.fields" :key="f.key" class="rc-row">
            <span class="rc-row-label">{{ f.label }}<span class="rc-unit">µs</span></span>
            <div class="rc-row-controls">
              <div class="rc-step">
                <button type="button" class="rc-step__btn" :aria-label="labels.decrease" :disabled="draft[f.key] <= 500"
                        @pointerdown.prevent="hold(f.key, -10, servo.id)" @pointerup="release" @pointerleave="release"
                        @pointercancel="release" @contextmenu.prevent>−</button>
                <input class="rc-step__input" type="number" inputmode="numeric" :value="draft[f.key]"
                       @change="typed(f.key, $event, servo.id)" />
                <button type="button" class="rc-step__btn" :aria-label="labels.increase" :disabled="draft[f.key] >= 2500"
                        @pointerdown.prevent="hold(f.key, 10, servo.id)" @pointerup="release" @pointerleave="release"
                        @pointercancel="release" @contextmenu.prevent>+</button>
              </div>
              <button type="button" class="rc-btn" @click="go(servo.id, draft[f.key])">{{ labels.go }}</button>
            </div>
          </div>
        </div>

        <div class="rc-row">
          <span class="rc-row-label">{{ labels.travelTime }}<span class="rc-unit">ms</span></span>
          <div class="rc-step">
            <button type="button" class="rc-step__btn" :aria-label="labels.decrease" :disabled="draft.moveMs <= 100"
                    @pointerdown.prevent="hold('moveMs', -50)" @pointerup="release" @pointerleave="release"
                    @pointercancel="release" @contextmenu.prevent>−</button>
            <input class="rc-step__input" type="number" inputmode="numeric" :value="draft.moveMs"
                   @change="typed('moveMs', $event)" />
            <button type="button" class="rc-step__btn" :aria-label="labels.increase" :disabled="draft.moveMs >= 5000"
                    @pointerdown.prevent="hold('moveMs', 50)" @pointerup="release" @pointerleave="release"
                    @pointercancel="release" @contextmenu.prevent>+</button>
          </div>
        </div>
        <p class="rc-note">{{ labels.coverNote }}</p>
      </template>
    </section>

    <section class="rc-card">
      <div class="rc-card-header"><h3 class="rc-card-title">{{ labels.powerSaving }}</h3></div>
      <div v-if="settings.hibernateMin != null" class="rc-row rc-row--first">
        <span class="rc-row-label">{{ labels.hibernateAfter }}<span class="rc-unit">min</span></span>
        <div class="rc-step">
          <button type="button" class="rc-step__btn" :aria-label="labels.decrease" :disabled="draft.hibernateMin <= 0"
                  @pointerdown.prevent="hold('hibernateMin', -30)" @pointerup="release" @pointerleave="release"
                  @pointercancel="release" @contextmenu.prevent>−</button>
          <input class="rc-step__input" type="number" inputmode="numeric" :value="draft.hibernateMin"
                 @change="typed('hibernateMin', $event)" />
          <button type="button" class="rc-step__btn" :aria-label="labels.increase" :disabled="draft.hibernateMin >= 10080"
                  @pointerdown.prevent="hold('hibernateMin', 30)" @pointerup="release" @pointerleave="release"
                  @pointercancel="release" @contextmenu.prevent>+</button>
        </div>
      </div>
      <template v-if="power">
        <div class="rc-row" :class="{ 'rc-row--first': settings.hibernateMin == null }">
          <span class="rc-row-label">{{ labels.quiet }}</span>
          <ToggleSwitch :model-value="power.quietEnabled" @update:model-value="(v: boolean) => saveQuiet({ enabled: v })" />
        </div>
        <div v-if="power.quietEnabled" class="rc-row">
          <span class="rc-row-label">{{ labels.quietFrom }}</span>
          <input class="rc-time" type="time" :value="power.quietStart"
                 @change="saveQuiet({ start: ($event.target as HTMLInputElement).value })" />
        </div>
        <div v-if="power.quietEnabled" class="rc-row">
          <span class="rc-row-label">{{ labels.quietWake }}</span>
          <input class="rc-time" type="time" :value="power.quietWake"
                 @change="saveQuiet({ wake: ($event.target as HTMLInputElement).value })" />
        </div>
      </template>
      <p class="rc-note">{{ labels.powerSavingNote }}</p>
    </section>

    <p v-if="error" class="rc-msg">{{ error }}</p>
  </template>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref, watch } from 'vue';
import ToggleSwitch from './ToggleSwitch.vue';
import { getApiBaseUrl } from '../lib/api-base';
import { api } from '../lib/api.js';
import { setRapidChangeSensors } from '../lib/accessory-pins';
import { rapidChangePower } from '../lib/rapid-change-power';

const props = defineProps<{ connected: boolean; labels: Record<string, string> }>();

interface Settings {
  hasCover: boolean;
  frontOpenUs: number; frontCloseUs: number; backOpenUs: number; backCloseUs: number;
  moveMs: number; invertTls: boolean; invertIr: boolean; filterMs: number;
  // Not every changer has both sensors. Missing on a firmware without the setting.
  enableTls?: boolean | null; enableIr?: boolean | null;
  // Minutes idle before it hibernates by itself (0 = never). Missing on older firmware.
  hibernateMin?: number | null;
}
interface Power { hibernating: boolean; why: string | null; wakeAt: number; quietEnabled: boolean; quietStart: string; quietWake: string }
interface State { tls: boolean; ir: boolean; coverOpen: boolean; hasCover: boolean | null; awake: boolean }
type NumKey = 'frontOpenUs' | 'frontCloseUs' | 'backOpenUs' | 'backCloseUs' | 'moveMs' | 'filterMs' | 'hibernateMin';
type ServoId = 'F' | 'B';

const LIMITS: Record<NumKey, [number, number]> = {
  frontOpenUs: [500, 2500], frontCloseUs: [500, 2500], backOpenUs: [500, 2500], backCloseUs: [500, 2500],
  moveMs: [100, 5000], filterMs: [0, 50], hibernateMin: [0, 10080],
};

const root = `${getApiBaseUrl()}/api/accessories/ncrapidchange`;
const settings = ref<Settings | null>(null);
const state = ref<State | null>(null);
const error = ref('');
const saving = ref(false);
const moving = ref(false);
// Servo positions and travel time are hidden for now: the firmware defaults
// work, and the tuning confused regular users. Set true to bring them back.
const showServoTuning = false;
// While a move is in flight the toggle shows where it is going; otherwise it
// follows the device, which also moves the cover by itself (side button,
// wake, low power).
const coverTarget = ref<boolean | null>(null);
const coverOpen = computed(() => coverTarget.value ?? !!state.value?.coverOpen);
// What the steppers show. Servo positions stay here until Save positions;
// the two times are sent a moment after the last change.
const draft = reactive<Record<NumKey, number>>({
  frontOpenUs: 0, frontCloseUs: 0, backOpenUs: 0, backCloseUs: 0, moveMs: 0, filterMs: 0, hibernateMin: 0,
});

const canDisable = computed(() => settings.value?.enableTls != null && settings.value?.enableIr != null);
const sensors = computed(() => [
  { key: 'invertTls' as const, enableKey: 'enableTls' as const, label: props.labels.toolSetter,
    enabled: settings.value?.enableTls ?? true, triggered: !!state.value?.tls },
  { key: 'invertIr' as const, enableKey: 'enableIr' as const, label: props.labels.irBeam,
    enabled: settings.value?.enableIr ?? true, triggered: !!state.value?.ir },
]);
const servos = computed(() => [
  { id: 'F' as ServoId, title: props.labels.frontServo, fields: [
    { key: 'frontOpenUs' as NumKey, label: props.labels.openPosition },
    { key: 'frontCloseUs' as NumKey, label: props.labels.closedPosition },
  ] },
  { id: 'B' as ServoId, title: props.labels.backServo, fields: [
    { key: 'backOpenUs' as NumKey, label: props.labels.openPosition },
    { key: 'backCloseUs' as NumKey, label: props.labels.closedPosition },
  ] },
]);
type Servo = (typeof servos.value)[number];

function servoDirty(servo: Servo) {
  const s = settings.value;
  return !!s && servo.fields.some(f => draft[f.key] !== s[f.key]);
}

async function call<T>(path: string, body?: unknown, quiet = false): Promise<T | null> {
  const headers: Record<string, string> = {};
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (quiet) headers['X-NcSender-Quiet-Log'] = '1';
  const res = await fetch(root + path, {
    method: body === undefined ? 'GET' : 'POST',
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!res.ok) {
    const err = await res.json().catch(() => null);
    throw new Error(err?.error || err?.message || `HTTP ${res.status}`);
  }
  const text = await res.text();
  return text ? JSON.parse(text) as T : null;
}

function adopt(s: Settings) {
  settings.value = s;
  (Object.keys(LIMITS) as NumKey[]).forEach((k) => { draft[k] = s[k] ?? 0; });
  setRapidChangeSensors(s.enableTls ?? true, s.enableIr ?? true);
}

async function loadSettings(retry = false) {
  error.value = '';
  try {
    const s = await call<Settings>('/settings', undefined, retry);
    if (s) adopt(s);
  } catch (e: any) {
    error.value = e?.message ?? String(e);
  }
}

async function save(patch: Partial<Settings>) {
  saving.value = true;
  error.value = '';
  try {
    const s = await call<Settings>('/settings', patch);
    if (s) {
      // Unsaved servo positions stay as they are being stepped.
      const keep = { ...draft };
      const before = settings.value;
      adopt(s);
      if (before) {
        (['frontOpenUs', 'frontCloseUs', 'backOpenUs', 'backCloseUs'] as NumKey[]).forEach((k) => {
          if (!(k in patch) && keep[k] !== before[k]) draft[k] = keep[k];
        });
      }
    }
  } catch (e: any) {
    error.value = e?.message ?? String(e);
    if (settings.value) { draft.moveMs = settings.value.moveMs; draft.filterMs = settings.value.filterMs; }
  } finally {
    saving.value = false;
  }
}

function saveServo(servo: Servo) {
  return save(servo.id === 'F'
    ? { frontOpenUs: draft.frontOpenUs, frontCloseUs: draft.frontCloseUs }
    : { backOpenUs: draft.backOpenUs, backCloseUs: draft.backCloseUs });
}

// One move in flight per servo; a newer position waits and replaces any
// older one still waiting, so holding a stepper cannot flood the radio.
const goBusy: Record<ServoId, boolean> = { F: false, B: false };
const goNext: Record<ServoId, number | null> = { F: null, B: null };
async function go(servo: ServoId, us: number) {
  if (goBusy[servo]) { goNext[servo] = us; return; }
  goBusy[servo] = true;
  error.value = '';
  try {
    await call('/servo-go', { servo, us });
  } catch (e: any) {
    error.value = e?.message ?? String(e);
    goNext[servo] = null;
  } finally {
    goBusy[servo] = false;
    const next = goNext[servo];
    goNext[servo] = null;
    if (next != null && next !== us) go(servo, next);
  }
}

async function moveCover(open: boolean) {
  moving.value = true;
  coverTarget.value = open;
  error.value = '';
  rapidChangePower.coverError = '';
  try {
    await call('/cover', { open });
    if (state.value) state.value = { ...state.value, coverOpen: open };
  } catch (e: any) {
    error.value = e?.message ?? String(e);
    rapidChangePower.coverError = error.value;
  } finally {
    coverTarget.value = null;
    moving.value = false;
  }
}

// The two times: sent once the stepping stops.
let timeTimer: ReturnType<typeof setTimeout> | null = null;
function changed(key: NumKey, servo?: ServoId) {
  if (servo) { go(servo, draft[key]); return; }
  if (timeTimer) clearTimeout(timeTimer);
  timeTimer = setTimeout(() => {
    timeTimer = null;
    const s = settings.value;
    if (!s) return;
    const patch: Partial<Settings> = {};
    if (draft.moveMs !== s.moveMs) patch.moveMs = draft.moveMs;
    if (draft.filterMs !== s.filterMs) patch.filterMs = draft.filterMs;
    if (s.hibernateMin != null && draft.hibernateMin !== s.hibernateMin) patch.hibernateMin = draft.hibernateMin;
    if (Object.keys(patch).length) save(patch);
  }, 600);
}

function setValue(key: NumKey, value: number, servo?: ServoId) {
  const [min, max] = LIMITS[key];
  const v = Math.min(max, Math.max(min, Math.round(value)));
  if (v === draft[key]) return;
  draft[key] = v;
  changed(key, servo);
}

function typed(key: NumKey, ev: Event, servo?: ServoId) {
  const input = ev.target as HTMLInputElement;
  const v = Number(input.value);
  if (input.value.trim() === '' || Number.isNaN(v)) { input.value = String(draft[key]); return; }
  setValue(key, v, servo);
  input.value = String(draft[key]);
}

// Press steps once; holding repeats.
let holdDelay: ReturnType<typeof setTimeout> | null = null;
let holdRepeat: ReturnType<typeof setInterval> | null = null;
function release() {
  if (holdDelay) { clearTimeout(holdDelay); holdDelay = null; }
  if (holdRepeat) { clearInterval(holdRepeat); holdRepeat = null; }
}
function hold(key: NumKey, step: number, servo?: ServoId) {
  release();
  setValue(key, draft[key] + step, servo);
  holdDelay = setTimeout(() => {
    holdRepeat = setInterval(() => setValue(key, draft[key] + step, servo), 90);
  }, 450);
}

// Live sensor and cover state while the page is open. The two sensors come
// from the device the moment they change (onPushed); the poll is the fallback
// and carries the cover state, which the device only reports when asked.
let stateTimer: ReturnType<typeof setInterval> | null = null;
let statePending = false;
let pushes = 0;
async function pollState() {
  if (statePending) return;
  statePending = true;
  const before = pushes;
  try {
    const polled = await call<State>('/state', undefined, true);
    // A sensor change that arrived during the poll is newer than its answer.
    state.value = before !== pushes && state.value
      ? { ...polled, tls: state.value.tls, ir: state.value.ir }
      : polled;
  } catch {
    state.value = null;
  } finally {
    statePending = false;
  }
}
// "2:E:41:R": bit 0 = tool setter, bit 1 = IR beam.
function onPushed(msg: any) {
  if (String(msg?.name ?? '').toLowerCase() !== 'ncrapidchange') return;
  const payload = String(msg?.payload ?? '');
  if (payload === '$SLEEP') {
    if (state.value) state.value = { ...state.value, awake: false, tls: false, ir: false };
    return;
  }
  const m = /^([0-3]):[A-Z]:/.exec(payload);
  if (!m || !state.value) return;
  if (!state.value.awake) { pollState(); return; }
  const bits = Number(m[1]);
  pushes++;
  state.value = { ...state.value, tls: (bits & 1) !== 0, ir: (bits & 2) !== 0 };
}
let offPushed: (() => void) | null = null;
// The board rests in low power with its sensors off. Opening this page does
// not wake it: Wake does, and the board goes back to rest by itself after
// 30 seconds with no sensor change.
const resting = computed(() => state.value != null && !state.value.awake);
// Hibernation and the daily quiet time. Read even while the board is offline:
// a hibernating board is off the air, and this is what says so.
const power = ref<Power | null>(null);
async function loadPower() {
  try { power.value = await call<Power>('/power', undefined, true); } catch { /* keep the last answer */ }
}
async function saveQuiet(patch: { enabled?: boolean; start?: string; wake?: string }) {
  const p = power.value;
  if (!p) return;
  error.value = '';
  try {
    power.value = await call<Power>('/quiet', {
      enabled: patch.enabled ?? p.quietEnabled, start: patch.start ?? p.quietStart, wake: patch.wake ?? p.quietWake,
    });
  } catch (e: any) {
    error.value = e?.message ?? String(e);
    loadPower();
  }
}
const whyText = computed(() => {
  const why = power.value?.why ?? '';
  const key = 'why' + why.charAt(0).toUpperCase() + why.slice(1);
  return props.labels[key] ?? '';
});
const wakeText = computed(() => {
  const at = power.value?.wakeAt ?? 0;
  if (!at) return props.labels.hibernatePress;
  const time = new Date(at).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  return props.labels.hibernateWakesAt.replace('{time}', time);
});

// The state and the Wake button are shown in the page header (rapidChangePower).
async function wake() {
  rapidChangePower.waking = true;
  rapidChangePower.error = '';
  try {
    await call('/wake', {});
    await pollState();
    if (!settings.value) loadSettings();
  } catch (e: any) {
    rapidChangePower.error = e?.message ?? String(e);
  } finally {
    rapidChangePower.waking = false;
  }
}
// Deep sleep: off the air until its button is pressed, so it then shows offline.
async function hibernate() {
  rapidChangePower.hibernating = true;
  rapidChangePower.error = '';
  try {
    await call('/hibernate', {});
  } catch (e: any) {
    rapidChangePower.error = e?.message ?? String(e);
  } finally {
    rapidChangePower.hibernating = false;
  }
}
watch(() => state.value?.awake ?? null, (awake) => { rapidChangePower.awake = awake; }, { immediate: true });
// Woken by something else (a tool change): read the settings it could not give at rest.
watch(() => state.value?.awake, (awake) => { if (awake && !settings.value) loadSettings(true); });
function stop() {
  if (stateTimer) { clearInterval(stateTimer); stateTimer = null; }
  if (timeTimer) { clearTimeout(timeTimer); timeTimer = null; }
  release();
}
function start() {
  stop();
  rapidChangePower.error = '';
  loadPower();
  if (!props.connected) { settings.value = null; state.value = null; return; }
  // On a cable it answers at rest too; over the radio this waits for a wake.
  pollState().then(() => { if (!resting.value || !settings.value) loadSettings(true); });
  let ticks = 0;
  stateTimer = setInterval(() => {
    pollState();
    // Settings that did not load are asked for again, slowly and off the log.
    if (!settings.value && !saving.value && !resting.value && ++ticks % 5 === 0) loadSettings(true);
  }, 1000);
}
watch(() => props.connected, start);
// The cover's toggle lives in the page header: it reads and moves the cover through here.
watch(() => [settings.value?.hasCover ?? state.value?.hasCover ?? null, coverOpen.value, moving.value] as const,
  ([has, open, busy]) => {
    rapidChangePower.hasCover = has;
    rapidChangePower.coverOpen = open;
    rapidChangePower.coverMoving = busy;
  }, { immediate: true });
onMounted(() => { rapidChangePower.moveCover = moveCover; rapidChangePower.wake = wake; rapidChangePower.hibernate = hibernate; offPushed = api.on('dongle:device-message', onPushed); start(); });
onUnmounted(() => { rapidChangePower.moveCover = null; rapidChangePower.hasCover = null; rapidChangePower.wake = null; rapidChangePower.hibernate = null; rapidChangePower.awake = null; offPushed?.(); offPushed = null; stop(); });
</script>

<style scoped>
/* The Accessories dialog's card look; its own styles are scoped to it. */
.rc-card {
  background: var(--color-surface); border: 1px solid var(--color-border);
  border-radius: var(--radius-medium, 8px); padding: 14px;
}
.rc-card-header { display: flex; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 10px; flex-wrap: wrap; }
.rc-card-title { font-size: 0.95rem; font-weight: 600; color: var(--color-text-primary); margin: 0; }
.rc-actions { display: inline-flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.rc-cover-state { font-size: 0.85rem; color: var(--color-text-secondary); margin-right: 4px; }

/* Columns size to their content and nothing wraps: the name takes what is left. */
.rc-inputs { width: 100%; border-collapse: collapse; table-layout: auto; }
.rc-inputs th, .rc-inputs td { white-space: nowrap; }
.rc-inputs th:first-child, .rc-inputs td:first-child { width: 100%; }
.rc-inputs th:not(:first-child), .rc-inputs td:not(:first-child) { padding-left: 16px; }
.rc-inputs th:nth-child(n+3), .rc-inputs td:nth-child(n+3) { text-align: right; }
.rc-inputs td:nth-child(n+3) > * { display: inline-flex; }
.rc-inputs th { text-align: left; padding-top: 0; padding-bottom: 8px; font-size: 0.72rem; font-weight: 600; letter-spacing: 0.02em; color: var(--color-text-secondary); text-transform: uppercase; }
.rc-inputs td { padding-top: 12px; padding-bottom: 12px; border-top: 1px solid var(--color-border); vertical-align: middle; }
.rc-input-name { font-size: 0.95rem; font-weight: 500; color: var(--color-text-primary); }
/* Wide enough for "Triggered", so the columns stay put when the state changes. */
.rc-input-state { display: inline-flex; align-items: center; gap: 8px; min-width: 8rem; font-size: 0.9rem; color: var(--color-text-primary); }
.rc-led { width: 12px; height: 12px; border-radius: 50%; flex-shrink: 0; background: #28a745; box-shadow: 0 0 8px rgba(40, 167, 69, 0.8), 0 0 16px rgba(40, 167, 69, 0.4); }
.rc-led--active { background: #dc3545; box-shadow: 0 0 10px rgba(220, 53, 69, 0.9), 0 0 20px rgba(220, 53, 69, 0.5); }
.rc-power { display: flex; align-items: center; gap: 10px; }
.rc-power-state { font-size: 0.9rem; font-weight: 600; color: var(--color-text-secondary); }
.rc-note--below { margin-bottom: 12px; }
.rc-note--big { font-size: 1rem; line-height: 1.5; }
.rc-time {
  height: 44px; padding: 0 12px; border-radius: 8px; border: 1px solid var(--color-border);
  background: var(--color-surface); color: var(--color-text-primary); font-family: inherit; font-size: 1rem;
  font-variant-numeric: tabular-nums; color-scheme: dark light;
}
.rc-led--unknown { background: var(--color-border); box-shadow: none; }

.rc-row {
  display: flex; align-items: center; justify-content: space-between; gap: 10px 12px; flex-wrap: wrap;
  padding: 10px 0; border-top: 1px solid var(--color-border);
}
.rc-row--first { border-top: 0; padding-top: 0; }
.rc-row-label { font-size: 0.9rem; color: var(--color-text-primary); }
.rc-unit { margin-left: 6px; font-size: 0.8rem; color: var(--color-text-secondary); }
.rc-row-controls { display: inline-flex; align-items: center; gap: 8px; }

.rc-servo { margin-top: 4px; }
.rc-servo-head {
  display: flex; align-items: center; justify-content: space-between; gap: 8px; flex-wrap: wrap;
  padding: 12px 0 8px; border-top: 1px solid var(--color-border);
}
.rc-servo-title { font-size: 0.72rem; font-weight: 600; letter-spacing: 0.02em; color: var(--color-text-secondary); text-transform: uppercase; }

/* − [value] +, the app's stepper look. */
.rc-step {
  display: inline-flex; align-items: stretch; height: 40px; box-sizing: border-box; overflow: hidden;
  border: 1px solid color-mix(in srgb, var(--color-text-secondary) 28%, transparent);
  border-radius: 10px; background: var(--color-surface);
}
.rc-step:focus-within { border-color: var(--color-accent); }
.rc-step__btn {
  flex: 0 0 44px; border: 0; cursor: pointer; touch-action: manipulation; user-select: none; -webkit-user-select: none;
  background: color-mix(in srgb, var(--color-text-secondary) 20%, var(--color-surface));
  color: var(--color-text-primary); font-family: inherit; font-size: 1.45rem; font-weight: 700; line-height: 1;
}
.rc-step__btn:active:not(:disabled) { background: color-mix(in srgb, var(--color-accent) 35%, var(--color-surface)); }
.rc-step__btn:disabled { opacity: 0.4; cursor: default; }
.rc-step__input {
  width: 7ch; min-width: 0; padding: 0; border: 0; background: transparent; outline: none; text-align: center;
  color: var(--color-text-primary); font-family: inherit; font-size: 0.95rem; font-weight: 600; font-variant-numeric: tabular-nums;
  appearance: textfield; -moz-appearance: textfield;
}
.rc-step__input::-webkit-outer-spin-button, .rc-step__input::-webkit-inner-spin-button { -webkit-appearance: none; margin: 0; }

.rc-btn {
  height: 40px; padding: 0 14px; border-radius: 8px; font-family: inherit; font-size: 0.85rem; font-weight: 600; cursor: pointer;
  border: 1px solid color-mix(in srgb, var(--color-text-secondary) 28%, transparent);
  background: color-mix(in srgb, var(--color-text-secondary) 20%, var(--color-surface)); color: var(--color-text-primary);
}
.rc-btn--primary { background: var(--color-accent); border-color: transparent; color: #fff; }
.rc-btn:disabled { opacity: 0.55; cursor: default; }

.rc-note { margin: 10px 0 0; font-size: 0.82rem; color: var(--color-text-secondary); }
.rc-note--flush { margin-top: 0; }
.rc-msg { margin: 0; font-size: 0.82rem; padding: 8px 10px; border-radius: 6px; color: #dc3545; background: rgba(220, 53, 69, 0.1); }
</style>
