<!--
  Backlash check. A 3D probe touches one surface ten times and backs off until
  it lets go; the gap between the two is the slack in that axis. It measures
  and explains, and changes nothing on the machine. The probe has to be touched
  by hand first, every time it opens.
-->
<template>
  <Dialog :show-header="false" size="small-plus" max-width="1000px" max-height="94vh" :z-index="10045" :close-on-backdrop-click="false" @close="close">
    <div class="bkl">
      <header class="bkl__head">
        <div>
          <h2>Backlash check</h2>
          <p>Measures the slack in one axis at a time with a 3D probe. It changes no settings.</p>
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
            <li>If your controller already compensates for backlash, this shows only what is left.</li>
          </ul>

          <div class="bkl__jog">
            <StepControl :current-step="jogStep" :current-feed-rate="jogFeedRate" @update:step="jogStep = $event" @update:feed-rate="jogFeedRate = $event" />
            <JogControls :current-step="jogStep" :feed-rate="jogFeedRate" :disabled="busy" custom-class="jog-controls-probe" @center-click="stop" />
          </div>
        </section>

        <section class="bkl__results">
          <span class="bkl__lbl">Results</span>
          <p v-if="!results.length" class="bkl__empty">Nothing measured yet. One run takes about half a minute.</p>
          <article v-for="r in results" :key="r.approach" class="bkl__card" :class="`is-${r.verdict}`">
            <div class="bkl__card-top">
              <strong>{{ r.axis }}</strong><small>touched in {{ r.approach }}</small>
              <span v-if="r.verdict === 'slack'" class="bkl__value">{{ fmt(r.slack) }} {{ unit }}</span>
            </div>
            <p v-if="r.verdict === 'slack'">Slack in this axis, with the probe's own play included.</p>
            <p v-else-if="r.verdict === 'none'">No backlash found. The reading, {{ fmt(r.slack) }} {{ unit }}, is too small to tell from the probe's own play.</p>
            <p v-else>The readings differ too much to trust. Check that the probe, the surface and the spindle mount are tight, then measure again.</p>
            <div class="bkl__dots" role="img" :aria-label="`Readings: ${r.readings.map(fmt).join(', ')} ${unit}`">
              <i v-for="(v, i) in r.readings" :key="i" :style="{ left: `${dotAt(r, v)}%` }"></i>
            </div>
            <small>{{ r.readings.length }} readings, {{ fmt(Math.min(...r.readings)) }} to {{ fmt(Math.max(...r.readings)) }} {{ unit }}</small>
          </article>
          <p v-if="results.some((r) => r.verdict === 'slack')" class="bkl__note">Look for a mechanical cause first: a loose belt, nut, coupling or bearing. Software compensation can correct position, but cutting forces still move a loose axis.</p>
          <p v-if="results.some((r) => r.axis === 'Z')" class="bkl__note">Z often reads near zero, because gravity takes up the slack.</p>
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
import { computed, ref } from 'vue';
import Dialog from '@/components/Dialog.vue';
import SegmentedSlider from '@/components/SegmentedSlider.vue';
import StepControl from '../jog/StepControl.vue';
import JogControls from '../jog/JogControls.vue';
import { useAppStore } from '@/composables/use-app-store';
import { mmToInches } from '@/lib/units';
import { startBacklash, stopProbe, unlockMachine } from './api';
import { probeLight, useConnectionTest } from './connection-test';
import { APPROACHES, judgeBacklash, type Approach, type BacklashResult } from './backlash';

const emit = defineEmits<{ (e: 'close'): void }>();
const store = useAppStore();

const OPTIONS = APPROACHES.map((value) => ({ value, label: value.replace('-', '−') }));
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
const results = ref<BacklashResult[]>([]);

const measure = async () => {
  const way = approach.value;
  running.value = true;
  error.value = '';
  results.value = results.value.filter((r) => r.approach !== way);
  try {
    const { backlashReadings, touchSpread } = await startBacklash(way);
    const result = judgeBacklash(way, backlashReadings ?? [], touchSpread ?? 0);
    if (!result) throw new Error('Too few readings. Measure again.');
    results.value = [...results.value, result]
      .sort((a, b) => APPROACHES.indexOf(a.approach) - APPROACHES.indexOf(b.approach));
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

const close = () => { if (!busy.value) emit('close'); };

const dotAt = (r: BacklashResult, v: number) => {
  const top = Math.max(0.05, ...r.readings) * 1.1;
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
.bkl__card.is-slack { border-left-color: #f2b134; }
.bkl__card.is-unsteady { border-left-color: #e45858; }
.bkl__card p { margin: 4px 0 8px; font-size: 14px; }
.bkl__card small { color: var(--color-text-secondary); }
.bkl__card-top { display: flex; align-items: baseline; gap: 8px; }
.bkl__card-top strong { font-size: 18px; }
.bkl__value { margin-left: auto; font-size: 22px; font-weight: 700; font-variant-numeric: tabular-nums; }
.bkl__dots { position: relative; height: 14px; margin: 0 6px 4px; border-bottom: 1px solid var(--color-border); }
.bkl__dots i { position: absolute; bottom: 2px; width: 8px; height: 8px; margin-left: -4px; border-radius: 50%; background: var(--color-accent); opacity: 0.6; }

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
