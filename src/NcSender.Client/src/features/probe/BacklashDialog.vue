<!--
  Backlash check. A 3D probe touches one surface ten times and backs off until
  it lets go; the gap between the two is the slack in that axis. The result can
  be held against the controller's own compensation and, once confirmed, written
  to it. The probe has to be touched by hand first, every time it opens.
-->
<template>
  <Dialog :show-header="false" size="small-plus" max-width="1000px" max-height="94vh" :z-index="10045" :close-on-backdrop-click="false" @close="close">
    <div class="bkl">
      <header class="bkl__head">
        <div>
          <h2>Backlash check</h2>
          <p>Measures the slack in one axis at a time with a 3D probe.</p>
        </div>
        <div class="bkl__light" :class="`is-${light.tone}`" role="status"><i></i>{{ light.text }}</div>
      </header>

      <div class="bkl__body">
        <section class="bkl__setup">
          <div>
            <span class="bkl__lbl">Move toward the surface in</span>
            <SegmentedSlider v-model="approach" :options="OPTIONS" :disabled="busy" aria-label="Direction of the touch" />
          </div>

          <svg class="bkl__fig" viewBox="0 0 320 120" role="img" :aria-label="`The probe moves in ${approach} until it touches, then backs off until it lets go`">
            <rect x="236" y="14" width="60" height="92" rx="4" class="bkl__fig-block" />
            <line x1="40" y1="42" x2="206" y2="42" class="bkl__fig-in" /><path d="m198 36 10 6-10 6" class="bkl__fig-in" />
            <line x1="212" y1="78" x2="128" y2="78" class="bkl__fig-out" /><path d="m136 72-10 6 10 6" class="bkl__fig-out" />
            <circle cx="222" cy="60" r="13" class="bkl__fig-tip" />
            <text x="40" y="32">1. Touch, moving {{ approach }}</text>
            <text x="40" y="100">2. Back off until it lets go</text>
          </svg>

          <ul class="bkl__tips">
            <li>Put the tip within 10 mm of a solid, clamped surface: {{ PLACE[approach] }}.</li>
            <li>Turn the spindle off. The probe presses 0.2 mm past each touch.</li>
            <li>If your controller already compensates for backlash, a run shows only what is left.</li>
          </ul>

          <div class="bkl__jog">
            <StepControl :current-step="jogStep" :current-feed-rate="jogFeedRate" @update:step="jogStep = $event" @update:feed-rate="jogFeedRate = $event" />
            <JogControls :current-step="jogStep" :feed-rate="jogFeedRate" :disabled="busy" custom-class="jog-controls-probe" @center-click="stop" />
          </div>
        </section>

        <section class="bkl__results">
          <div class="bkl__results-head">
            <span class="bkl__lbl">Results</span>
            <button v-if="runs.length" type="button" class="bkl__link" :disabled="busy" @click="clearAll">{{ confirmClear ? 'Delete all measurements?' : 'Delete all' }}</button>
          </div>
          <p v-if="!runs.length" class="bkl__empty">Nothing measured yet. One run takes about half a minute.</p>

          <template v-for="group in groups" :key="group.axis">
            <div v-if="group.summary" class="bkl__sum">
              <strong>{{ group.axis }} axis</strong>
              <p>{{ describe(group.summary) }}</p>
              <p v-if="group.items.some(({ run }) => run.compensation)" class="bkl__note">This includes the slack your controller already compensates for.</p>
              <p v-if="group.axis !== 'Z' && group.summary.places < SUGGESTED_PLACES" class="bkl__note">Optional: slack can change along an axis. For a fuller picture, also measure near each end and in the middle.</p>
              <p v-if="group.axis === 'Z'" class="bkl__note">Z often reads near zero, because gravity takes up the slack.</p>
            </div>
            <article v-for="{ run, result } in group.items" :key="run.id" class="bkl__card" :class="`is-${result.verdict}`">
              <div class="bkl__card-top">
                <strong>{{ label(run.approach) }}</strong>
                <small>at machine {{ group.axis }} {{ fmtPlace(run.at) }} {{ unit }} · {{ when(run.date) }}</small>
                <span v-if="result.verdict !== 'unsteady'" class="bkl__value">{{ fmt(result.slack) }} {{ unit }}</span>
                <button type="button" class="bkl__del" :disabled="busy" :aria-label="`Delete the ${run.approach} measurement at ${fmtPlace(run.at)} ${unit}`" title="Delete" @click="remove(run.id)">×</button>
              </div>
              <p v-if="run.compensation">Left over with {{ fmt(run.compensation) }} {{ unit }} of compensation on.</p>
              <p v-if="result.verdict === 'none'">Too small to tell from the probe's own play.</p>
              <p v-else-if="result.verdict === 'over'">Below zero: the controller compensates for more slack than there is.</p>
              <p v-else-if="result.verdict === 'unsteady'">The readings differ too much to trust, so this run is left out of the summary. Check that the probe, the surface and the spindle mount are tight.</p>
              <div class="bkl__dots" role="img" :aria-label="`Readings: ${run.readings.map(fmt).join(', ')} ${unit}`">
                <i v-for="(v, i) in run.readings" :key="i" :style="{ left: `${dotAt(run.readings, v)}%` }"></i>
              </div>
              <small>{{ run.readings.length }} readings, {{ fmt(Math.min(...run.readings)) }} to {{ fmt(Math.max(...run.readings)) }} {{ unit }}</small>
              <input class="bkl__noteinput" type="text" maxlength="120" placeholder="Add a note (optional)" :aria-label="`Note for the ${run.approach} measurement at ${fmtPlace(run.at)} ${unit}`" :value="run.note" @change="setNote(run.id, ($event.target as HTMLInputElement).value)">
            </article>
          </template>

          <section v-if="runs.length" class="bkl__comp">
            <div class="bkl__results-head">
              <span class="bkl__lbl">Controller compensation</span>
              <button v-if="comp" type="button" class="bkl__link" :disabled="busy || writing" @click="compare">Read again</button>
            </div>
            <template v-if="!comp">
              <p class="bkl__note">Hold these results against the backlash settings in your controller.</p>
              <button type="button" class="bkl__btn" :disabled="busy || comparing || status !== 'idle'" @click="compare">{{ comparing ? 'Reading…' : 'Compare with controller' }}</button>
            </template>
            <p v-else-if="!comp.supported" class="bkl__note">This controller has no backlash settings. In grblHAL they are only there when the firmware was built with backlash compensation, which is off by default.</p>
            <template v-else>
              <table class="bkl__table">
                <thead><tr><th scope="col">Axis</th><th scope="col">Now</th><th scope="col">Measured</th><th scope="col">Result</th></tr></thead>
                <tbody>
                  <tr v-for="row in rows" :key="row.axis">
                    <th scope="row">
                      <label><input v-if="row.state === 'change'" v-model="picked" type="checkbox" :value="row.axis" :disabled="busy || writing || confirming"> {{ row.axis }} <small>${{ SETTING[row.axis] }}</small></label>
                    </th>
                    <td>{{ fmt(row.current) }}</td>
                    <td>{{ row.target === null ? '–' : fmt(row.target) }}</td>
                    <td>{{ VERDICT[row.state] }}<template v-if="row.smallest"> Slack is uneven, so this is the smallest: more would over-correct elsewhere.</template></td>
                  </tr>
                </tbody>
              </table>
              <div v-if="confirming" class="bkl__confirm" role="alertdialog" aria-label="Overwrite the controller's settings">
                <strong>Overwrite in the controller?</strong>
                <p v-for="row in chosen" :key="row.axis">{{ row.axis }} (${{ SETTING[row.axis] }}): {{ fmt(row.current) }} → {{ fmt(row.target!) }} {{ unit }}</p>
                <p class="bkl__note">The axis then moves this much extra at each change of direction. Write down the old value if you may want it back.</p>
                <div>
                  <button type="button" class="bkl__btn" :disabled="writing" @click="confirming = false">Cancel</button>
                  <button type="button" class="bkl__btn bkl__btn--primary" :disabled="writing || busy || status !== 'idle'" @click="write">{{ writing ? 'Writing…' : 'Overwrite' }}</button>
                </div>
              </div>
              <button v-else-if="rows.some((row) => row.state === 'change')" type="button" class="bkl__btn" :disabled="!chosen.length || busy || status !== 'idle'" @click="confirming = true">Write to controller…</button>
              <p v-if="written" class="bkl__written" role="status">{{ written }}</p>
            </template>
          </section>

          <p v-if="groups.some((g) => g.summary && g.summary.state !== 'none')" class="bkl__note">Look for a mechanical cause first: a loose belt, nut, coupling or bearing. Software compensation can correct position, but cutting forces still move a loose axis.</p>
        </section>
      </div>

      <footer class="bkl__foot">
        <span v-if="error" class="bkl__error" role="alert">{{ error }}</span>
        <button type="button" class="bkl__btn" :disabled="busy" @click="close">Close</button>
        <button v-if="busy" type="button" class="bkl__btn bkl__btn--stop" @click="stop">Stop</button>
        <button v-else-if="status === 'alarm'" type="button" class="bkl__btn bkl__btn--primary" @click="unlock">Unlock</button>
        <button v-else type="button" class="bkl__btn bkl__btn--primary" :disabled="!!blocked" @click="measure">{{ blocked || `Measure ${approach[0]}` }}</button>
      </footer>
    </div>
  </Dialog>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import Dialog from '@/components/Dialog.vue';
import SegmentedSlider from '@/components/SegmentedSlider.vue';
import StepControl from '../jog/StepControl.vue';
import JogControls from '../jog/JogControls.vue';
import { useAppStore } from '@/composables/use-app-store';
import { mmToInches } from '@/lib/units';
import {
  api, getBacklashCompensation, startBacklash, stopProbe, unlockMachine, writeBacklashCompensation,
  type BacklashCompensation,
} from './api';
import { updateSettings } from '@/lib/settings-store.js';
import { probeLight, useConnectionTest } from './connection-test';
import {
  APPROACHES, MAX_RUNS, SUGGESTED_PLACES, compareBacklash, judgeBacklash, judgeRun, summariseBacklash,
  type Approach, type BacklashAxis, type BacklashComparison, type BacklashRun, type BacklashSummary,
} from './backlash';

const emit = defineEmits<{ (e: 'close'): void }>();
const store = useAppStore();

const label = (way: Approach) => way.replace('-', '−');
const OPTIONS = APPROACHES.map((value) => ({ value, label: label(value) }));
const PLACE: Record<Approach, string> = {
  'X+': 'its left side, below the top',
  'X-': 'its right side, below the top',
  'Y+': 'its front side, below the top',
  'Y-': 'its back side, below the top',
  'Z-': 'its flat top',
};

const approach = ref<Approach>('X+');
const jogStep = ref(1);
const jogFeedRate = ref(1000);

const imperial = computed(() => store.unitsPreference.value === 'imperial');
const unit = computed(() => (imperial.value ? 'in' : 'mm'));
const fmt = (mm: number) => (imperial.value ? mmToInches(mm).toFixed(4) : mm.toFixed(3));
const fmtPlace = (mm: number) => (imperial.value ? mmToInches(mm).toFixed(2) : mm.toFixed(1));
const when = (date: string) => new Date(date).toLocaleDateString();

/* A probe that has power but no signal looks fine until it is driven into the part. */
const probeActive = computed(() => (store.status.Pn || '').includes('P'));
const { state: test, reset: retest } = useConnectionTest(ref(true), () => probeActive.value, ref('3d-probe'));
const light = computed(() => probeLight(probeActive.value, test.value, {
  ready: 'Probe ready', touching: 'Touch', test: 'Push the probe tip gently to test it',
}));

const running = ref(false);
const busy = computed(() => running.value || store.isProbing.value);
const status = computed(() => String(store.senderStatus.value || '').toLowerCase());
const blocked = computed(() => (test.value === 'waiting' ? 'Waiting for probe touch'
  : probeActive.value ? 'Probe is touching'
  : status.value !== 'idle' ? 'Machine is not idle'
  : ''));

const error = ref('');

/* ---- Measurements, kept in the settings so a note still means something next month ---- */
const runs = ref<BacklashRun[]>([]);
const groups = computed(() => (['X', 'Y', 'Z'] as BacklashAxis[]).map((axis) => ({
  axis,
  summary: summariseBacklash(axis, runs.value),
  items: runs.value.filter((run) => run.approach[0] === axis).sort((a, b) => a.at - b.at)
    .map((run) => ({ run, result: judgeRun(run)! })),
})).filter((group) => group.items.length));

const describe = (s: BacklashSummary) => {
  const range = `${fmt(s.min)} to ${fmt(s.max)} ${unit.value}`;
  switch (s.state) {
    case 'none': return 'No backlash found.';
    case 'even': return s.runs === 1 ? `Slack of ${fmt(s.max)} ${unit.value}.`
      : `Even slack in ${s.runs} runs: ${range}.`;
    case 'uneven': return `Uneven slack: ${range}, largest at machine ${s.axis} ${fmtPlace(s.maxAt)}. That can be a sign of wear there.`;
    case 'directions': return `The two directions disagree (${range}). Slack is the same both ways, so check the probe and that the block is clamped.`;
    case 'repeats': return `Runs at the same spot disagree (${range}). If you adjusted the machine in between, delete the older run. If not, check that the probe, the block and the spindle mount are tight.`;
  }
};

const save = async (next: BacklashRun[]) => {
  confirming.value = false;
  runs.value = next;
  try {
    await updateSettings({ probe: { backlash: { runs: next } } });
  } catch (e) {
    error.value = `Not saved: ${e instanceof Error ? e.message : String(e)}`;
  }
};
const setNote = (id: string, note: string) => save(runs.value.map((run) => (run.id === id ? { ...run, note: note.trim() } : run)));
const remove = (id: string) => save(runs.value.filter((run) => run.id !== id));

const confirmClear = ref(false);
const clearAll = () => {
  if (confirmClear.value) save([]);
  confirmClear.value = !confirmClear.value;
};

onMounted(async () => {
  try {
    const saved = (await api.getSettings())?.probe?.backlash?.runs;
    if (Array.isArray(saved)) runs.value = saved.filter((run) => APPROACHES.includes(run?.approach) && judgeBacklash(run.approach, run.readings ?? [], run.touchSpread));
  } catch (e) {
    console.error('[Backlash] Failed to load the saved measurements', e);
  }
});

/* ---- The controller's own compensation ---- */
const SETTING: Record<BacklashAxis, number> = { X: 160, Y: 161, Z: 162 };
const VERDICT: Record<BacklashComparison['state'], string> = {
  change: 'Differs.',
  match: 'Matches.',
  unmeasured: 'No usable run yet.',
  conflict: 'The runs disagree. Sort that out first.',
  toolarge: 'More than 1 mm. Repair this instead of compensating.',
};
const comp = ref<BacklashCompensation | null>(null);
const comparing = ref(false);
const picked = ref<BacklashAxis[]>([]);
const confirming = ref(false);
const writing = ref(false);
const written = ref('');
const rows = computed(() => (['X', 'Y', 'Z'] as BacklashAxis[])
  .filter((axis) => comp.value?.values[axis] !== undefined)
  .map((axis) => compareBacklash(axis, runs.value, comp.value!.values[axis]!)));
const chosen = computed(() => rows.value.filter((row) => row.state === 'change' && picked.value.includes(row.axis)));

const compare = async () => {
  comparing.value = true;
  confirming.value = false;
  error.value = written.value = '';
  try {
    comp.value = await getBacklashCompensation();
    picked.value = [];
  } catch (e) {
    comp.value = null;
    error.value = e instanceof Error ? e.message : String(e);
  } finally {
    comparing.value = false;
  }
};

const write = async () => {
  const axes = chosen.value.map((row) => `${row.axis} was ${fmt(row.current)}, now ${fmt(row.target!)} ${unit.value}`);
  writing.value = true;
  error.value = written.value = '';
  try {
    comp.value = await writeBacklashCompensation(Object.fromEntries(chosen.value.map((row) => [row.axis, row.target!])));
    written.value = `Written and checked: ${axes.join('; ')}. Home the machine and set your zero again before you cut. Then measure again: the reading should be near zero.`;
  } catch (e) {
    comp.value = null;
    error.value = `${e instanceof Error ? e.message : String(e)}. Compare again to see what the controller holds.`;
  } finally {
    picked.value = [];
    confirming.value = writing.value = false;
  }
};

const measure = async () => {
  const way = approach.value;
  running.value = true;
  confirming.value = false;
  written.value = '';
  error.value = '';
  confirmClear.value = false;
  try {
    const compensated = await getBacklashCompensation().then(({ values }) => values[way[0] as BacklashAxis] ?? 0, () => null);
    const { backlashReadings, touchSpread, touchPosition } = await startBacklash(way);
    const readings = backlashReadings ?? [];
    if (touchPosition == null || !judgeBacklash(way, readings, touchSpread ?? 0, compensated ?? 0)) throw new Error('Too few readings. Measure again.');
    const date = new Date().toISOString();
    await save([...runs.value, { id: date, approach: way, at: touchPosition, date, note: '', readings, touchSpread: touchSpread ?? 0, compensation: compensated }].slice(-MAX_RUNS));
  } catch (e) {
    const message = e instanceof Error ? e.message : String(e);
    error.value = message.includes('ALARM:5') ? 'No touch was reported. Move closer, and check that the probe is plugged fully in.' : message;
    retest();
  } finally {
    running.value = false;
  }
};

const stop = async () => {
  if (!busy.value) return;
  try {
    await stopProbe();
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e);
  }
};

const unlock = async () => {
  try {
    await unlockMachine();
    error.value = '';
  } catch (e) {
    error.value = e instanceof Error ? e.message : String(e);
  }
};

const close = () => { if (!busy.value && !writing.value) emit('close'); };

const dotAt = (readings: number[], v: number) => {
  const top = Math.max(0.05, ...readings) * 1.1;
  return Math.min(100, Math.max(0, (v / top) * 100));
};
</script>

<style scoped>
.bkl { display: flex; flex-direction: column; width: min(960px, 94vw); max-height: 90vh; color: var(--color-text-primary); font-size: 15px; line-height: 1.45; }
.bkl__head { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; padding: 22px 26px 14px; border-bottom: 1px solid var(--color-border); }
.bkl__head h2 { margin: 0; font-size: 22px; }
.bkl__head p { margin: 2px 0 0; color: var(--color-text-secondary); }
.bkl__light { flex: none; display: flex; align-items: center; gap: 8px; padding: 6px 12px; border-radius: 999px; border: 1px solid var(--color-border); font-size: 13px; font-weight: 600; }
.bkl__light i { flex: none; width: 9px; height: 9px; border-radius: 50%; background: #3ccf63; }
.bkl__light.is-waiting i { background: #f2b134; }
.bkl__light.is-touch i { background: #e45858; }

.bkl__body { flex: 1 1 auto; min-height: 0; overflow-y: auto; display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); }
.bkl__setup, .bkl__results { display: flex; flex-direction: column; gap: 14px; padding: 18px 26px; min-width: 0; }
.bkl__setup { border-right: 1px solid var(--color-border); }
.bkl__lbl { display: block; margin-bottom: 8px; font-size: 12px; font-weight: 700; letter-spacing: 0.06em; text-transform: uppercase; color: var(--color-text-secondary); }
.bkl__fig { width: 100%; border: 1px solid var(--color-border); border-radius: 10px; background: var(--color-surface-muted); }
.bkl__fig text { font-size: 11px; font-weight: 600; fill: var(--color-text-primary); }
.bkl__fig-block { fill: color-mix(in srgb, var(--color-text-secondary) 45%, transparent); }
.bkl__fig-tip { fill: #e45858; }
.bkl__fig-in, .bkl__fig-out { fill: none; stroke-width: 2.5; stroke-linecap: round; stroke-linejoin: round; }
.bkl__fig-in { stroke: var(--color-accent); }
.bkl__fig-out { stroke: #f2b134; }
.bkl__tips { margin: 0; padding-left: 18px; font-size: 14px; color: var(--color-text-secondary); }
.bkl__jog { display: flex; flex-direction: column; align-items: center; gap: 8px; }
.bkl__jog :deep(.jog-controls-probe .jog-xy) { width: 150px; height: 150px !important; }
.bkl__jog :deep(.jog-controls-probe .jog-za-wrapper) { height: 150px; }

.bkl__empty, .bkl__note { margin: 0; font-size: 14px; color: var(--color-text-secondary); }
.bkl__card { padding: 12px 14px; border: 1px solid var(--color-border); border-left: 4px solid #3ccf63; border-radius: 10px; }
.bkl__card.is-slack, .bkl__card.is-over { border-left-color: #f2b134; }
.bkl__card.is-unsteady { border-left-color: #e45858; }
.bkl__card p { margin: 4px 0 8px; font-size: 14px; }
.bkl__card small { color: var(--color-text-secondary); }
.bkl__results-head { display: flex; justify-content: space-between; align-items: baseline; }
.bkl__link { border: 0; background: none; color: var(--color-text-secondary); font: inherit; font-size: 13px; text-decoration: underline; cursor: pointer; }
.bkl__sum p { margin: 2px 0 0; font-size: 14px; }
.bkl__del { width: 32px; height: 32px; border: 0; border-radius: 8px; background: none; color: var(--color-text-secondary); font-size: 20px; line-height: 1; cursor: pointer; }
.bkl__noteinput { width: 100%; height: 38px; margin-top: 8px; padding: 0 10px; border: 1px solid var(--color-border); border-radius: 8px; background: var(--color-surface-muted); color: var(--color-text-primary); font: inherit; font-size: 14px; }
.bkl__card-top { display: flex; align-items: baseline; gap: 8px; }
.bkl__card-top strong { font-size: 18px; }
.bkl__card-top small { flex: 1 1 auto; }
.bkl__value { font-size: 20px; white-space: nowrap; font-weight: 700; font-variant-numeric: tabular-nums; }
.bkl__dots { position: relative; height: 14px; margin: 0 6px 4px; border-bottom: 1px solid var(--color-border); }
.bkl__dots i { position: absolute; bottom: 2px; width: 8px; height: 8px; margin-left: -4px; border-radius: 50%; background: var(--color-accent); opacity: 0.6; }

.bkl__comp { display: flex; flex-direction: column; align-items: flex-start; gap: 10px; padding: 12px 14px; border: 1px solid var(--color-border); border-radius: 10px; }
.bkl__comp .bkl__results-head, .bkl__table, .bkl__confirm { width: 100%; }
.bkl__comp .bkl__lbl { margin: 0; }
.bkl__table { border-collapse: collapse; font-size: 14px; font-variant-numeric: tabular-nums; }
.bkl__table th, .bkl__table td { padding: 6px 10px 6px 0; text-align: left; vertical-align: top; border-bottom: 1px solid var(--color-border); }
.bkl__table thead th { font-size: 12px; color: var(--color-text-secondary); }
.bkl__table tbody th { white-space: nowrap; }
.bkl__table input { width: 18px; height: 18px; vertical-align: -3px; accent-color: var(--color-accent); }
.bkl__table small { font-weight: 400; color: var(--color-text-secondary); }
.bkl__confirm { box-sizing: border-box; padding: 12px; border: 1px solid #f2b134; border-radius: 8px; }
.bkl__confirm p { margin: 6px 0; font-size: 14px; }
.bkl__confirm > div { display: flex; justify-content: flex-end; gap: 10px; }
.bkl__written { margin: 0; font-size: 14px; }

.bkl__foot { display: flex; align-items: center; justify-content: flex-end; gap: 10px; padding: 14px 26px 18px; border-top: 1px solid var(--color-border); }
.bkl__error { margin-right: auto; font-size: 14px; color: #ff8888; }
.bkl__btn { min-width: 120px; height: 44px; padding: 0 18px; border: 0; border-radius: 10px; font: inherit; font-weight: 600; cursor: pointer; background: var(--color-surface-muted); color: var(--color-text-primary); }
.bkl__btn--primary { background: var(--color-accent); color: #fff; }
.bkl__btn--stop { background: #d9534f; color: #fff; }
.bkl__btn:disabled { opacity: 0.45; cursor: default; }

@media (max-width: 860px), (orientation: portrait) {
  .bkl__body { grid-template-columns: minmax(0, 1fr); }
  .bkl__setup { border-right: 0; border-bottom: 1px solid var(--color-border); }
}
</style>
