<!--
  AutoZeroAir calibration. Each probe is a little off its drawing; the user
  measures it with calipers, six readings typed against a picture that turns
  to show each one, and the six sizes its routines depend on are saved
  (probe.nczeroair.calibration). The server then probes with them. The hole
  is taken as centred in the block. Opening it again shows the saved
  readings, to change them.

  The window carries its own styles so both editions can use it.
-->
<template>
  <Dialog :show-header="false" size="small-plus" max-width="1120px" max-height="94vh" :z-index="10045" :close-on-backdrop-click="false" @close="emit('close')">
    <div class="azd">
      <aside class="azd__rail">
        <div class="azd__brand">
          <span class="azd__brand-icon" aria-hidden="true">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 17 17 3l4 4L7 21z" /><path d="m7 13 2 2M10 10l2 2M13 7l2 2" /></svg>
          </span>
          <div>
            <div class="azd__brand-title">{{ tr('cal.title') }}</div>
            <div class="azd__brand-sub">{{ tr('cal.probe') }}</div>
          </div>
        </div>
        <ol class="azd__steps">
          <li v-for="(s, i) in stepNames" :key="s" class="azd__step" :class="{ 'is-active': i === step, 'is-done': i < step }">
            <span class="azd__step-num">{{ i + 1 }}</span>{{ tr(`cal.steps.${s}`) }}
          </li>
        </ol>
        <div class="azd__state">
          <strong>{{ tr(saved ? 'cal.state.calibrated' : 'cal.state.notCalibrated') }}</strong>
          <span>{{ tr(saved ? 'cal.state.yours' : 'cal.state.drawing') }}</span>
        </div>
        <button type="button" class="azd__btn azd__rail-close" @click="emit('close')">{{ tr('cal.close') }}</button>
      </aside>

      <section class="azd__page">
        <header class="azd__head">
          <h2 class="azd__title">{{ tr(`cal.${page}.title`) }}</h2>
          <p class="azd__sub">{{ tr(`cal.${page}.sub`) }}</p>
        </header>

        <div class="azd__body">
          <!-- With calipers -->
          <div v-if="page === 'calipers'" class="azd__split">
            <div class="azd__figure">
              <div class="azd__figure-bar">
                <span class="azd__figure-cap">{{ tr(view === 'up' ? 'cal.view.upCap' : 'cal.view.downCap') }}</span>
                <div class="azd__seg">
                  <button type="button" :class="{ 'is-on': view === 'up' }" @click="showView('up')">{{ tr('cal.view.up') }}</button>
                  <button type="button" :class="{ 'is-on': view === 'down' }" @click="showView('down')">{{ tr('cal.view.down') }}</button>
                </div>
              </div>
              <AutoZeroAirCalFigure :scene="view" :active="active" :seat-label="tr('cal.fig.seat')" :lip-label="tr('cal.fig.lip')" :label="tr(view === 'up' ? 'cal.view.upCap' : 'cal.view.downCap')" @pick="focusField" />
              <p class="azd__figure-note">{{ tr('cal.calipers.sides') }}</p>
            </div>
            <div class="azd__fields">
              <div v-for="f in FIELDS" :key="f.key" class="azd__field" :class="{ 'is-active': active === f.key }" @click="focusField(f.key)">
                <span class="azd__badge">{{ f.key }}</span>
                <label :for="`azd-${f.key}`">{{ tr(`cal.fields.${f.key}`) }}</label>
                <div class="azd__field-row">
                  <div class="azd__inwrap">
                    <input :id="`azd-${f.key}`" :ref="(el) => setInput(f.key, el)" v-model="typed[f.key]" inputmode="decimal" @focus="activate(f.key)" @change="commit(f.key)">
                    <span>mm</span>
                  </div>
                  <span class="azd__nominal">{{ tr('cal.drawing', { value: fmt(AZA_CALIPER_NOMINAL[f.key]) }) }}</span>
                </div>
                <div v-if="fieldBad(f.key)" class="azd__field-err">{{ tr('cal.fieldError', { max: AZA_TOLERANCE }) }}</div>
              </div>
            </div>
          </div>

          <!-- Review -->
          <div v-else class="azd__col">
            <p class="azd__how">{{ tr('cal.review.fromCalipers') }}</p>
            <div class="azd__tbl-wrap">
              <table>
                <thead><tr><th>{{ tr('cal.review.what') }}</th><th>{{ tr('cal.review.drawingCol') }}</th><th>{{ tr('cal.review.yours') }}</th><th>{{ tr('cal.review.diff') }}</th></tr></thead>
                <tbody>
                  <tr v-for="k in AZA_KEYS" :key="k">
                    <td>{{ tr(`cal.rows.${k}`) }}</td>
                    <td>{{ fmt(AZA_NOMINAL[k]) }}</td>
                    <td>{{ fmt(result[k]) }}</td>
                    <td class="azd__diff" :class="{ 'is-zero': Math.abs(result[k] - AZA_NOMINAL[k]) < 0.005 }">{{ signed(result[k] - AZA_NOMINAL[k]) }}</td>
                  </tr>
                </tbody>
              </table>
            </div>
            <div v-if="error" class="azd__error" role="alert">{{ error }}</div>
            <div v-if="savedNow" class="azd__notice"><span><strong>{{ tr('cal.saved') }}</strong> {{ tr('cal.savedText') }}</span></div>
          </div>
        </div>

        <footer class="azd__foot">
          <div>
            <button v-if="saved" type="button" class="azd__btn azd__btn--danger" :disabled="busy" @click="confirmReset = true">{{ tr('cal.reset') }}</button>
          </div>
          <div class="azd__foot-right">
            <button v-if="page === 'calipers'" type="button" class="azd__btn azd__btn--primary" :disabled="anyFieldBad" @click="step = 1">{{ tr('cal.next') }}</button>
            <template v-else>
              <button v-if="!savedNow" type="button" class="azd__btn" :disabled="busy" @click="step = 0">{{ tr('cal.back') }}</button>
              <button v-if="!savedNow" type="button" class="azd__btn azd__btn--primary" :disabled="busy" @click="save">{{ tr('cal.save') }}</button>
              <button v-else type="button" class="azd__btn azd__btn--primary" @click="emit('close')">{{ tr('cal.done') }}</button>
            </template>
          </div>
        </footer>
      </section>

      <WizardCloseConfirm
        v-if="confirmReset"
        :title="tr('cal.resetTitle')"
        :message="tr('cal.resetText')"
        :keep-label="tr('cal.resetKeep')"
        :close-label="tr('cal.reset')"
        @keep="confirmReset = false"
        @close="reset"
      />
    </div>
  </Dialog>
</template>

<script setup lang="ts">
import { computed, nextTick, onMounted, reactive, ref } from 'vue';
import Dialog from '@/components/Dialog.vue';
import WizardCloseConfirm from '@/components/WizardCloseConfirm.vue';
import AutoZeroAirCalFigure from './AutoZeroAirCalFigure.vue';
import { useAutoZeroAirText } from './autozeroair-text';
import { api } from '@/lib/api.js';
import { updateSettings } from '@/lib/settings-store.js';
import {
  AZA_CALIPER_NOMINAL, AZA_KEYS, AZA_NOMINAL, AZA_TOLERANCE, fromCalipers, outOfRange, toCalipers,
  type AzaCaliper, type AzaDimensions,
} from './nczeroair-calibration';

type CaliperKey = keyof AzaCaliper;
const FIELDS: { key: CaliperKey; view: 'up' | 'down' }[] = [
  { key: 'A', view: 'up' }, { key: 'B', view: 'up' }, { key: 'F', view: 'up' },
  { key: 'C', view: 'down' }, { key: 'D', view: 'down' }, { key: 'E', view: 'down' },
];

const emit = defineEmits<{ (e: 'close'): void }>();
const tr = useAutoZeroAirText();
const step = ref(0);
const stepNames = ['calipers', 'review'];
const page = computed(() => stepNames[step.value]);

const fmt = (n: number) => n.toFixed(2);
const signed = (n: number) => (Math.abs(n) < 0.005 ? '0.00' : `${n > 0 ? '+' : '−'}${Math.abs(n).toFixed(2)}`);
const parse = (text: string) => Number.parseFloat(String(text).replace(',', '.'));

/* ---- Calipers ---- */
const view = ref<'up' | 'down'>('up');
const active = ref<CaliperKey>('A');
const caliper = reactive<AzaCaliper>({ ...AZA_CALIPER_NOMINAL });
const typed = reactive<Record<CaliperKey, string>>({ A: '', B: '', C: '', D: '', E: '', F: '' });
const show = (v: AzaCaliper) => {
  Object.assign(caliper, v);
  for (const f of FIELDS) typed[f.key] = fmt(v[f.key]);
};
show(caliper);
const inputs: Partial<Record<CaliperKey, HTMLInputElement>> = {};
const setInput = (key: CaliperKey, el: unknown) => { if (el instanceof HTMLInputElement) inputs[key] = el; };
const activate = (key: CaliperKey) => {
  active.value = key;
  view.value = FIELDS.find((f) => f.key === key)!.view;
};
const focusField = async (key: string) => {
  if (active.value === key && document.activeElement === inputs[key as CaliperKey]) return;
  activate(key as CaliperKey);
  await nextTick();
  inputs[key as CaliperKey]?.focus();
  inputs[key as CaliperKey]?.select();
};
const showView = (v: 'up' | 'down') => {
  view.value = v;
  if (FIELDS.find((f) => f.key === active.value)!.view !== v) active.value = FIELDS.find((f) => f.view === v)!.key;
};
const commit = (key: CaliperKey) => {
  const n = parse(typed[key]);
  caliper[key] = Number.isFinite(n) ? n : AZA_CALIPER_NOMINAL[key];
  typed[key] = fmt(caliper[key]);
  savedNow.value = false;
};
const fieldBad = (key: CaliperKey) => !(Math.abs(caliper[key] - AZA_CALIPER_NOMINAL[key]) <= AZA_TOLERANCE);
const anyFieldBad = computed(() => FIELDS.some((f) => fieldBad(f.key)) || outOfRange(fromCalipers(caliper)));

/* ---- Review and save ---- */
const result = computed<AzaDimensions>(() => fromCalipers(caliper));
const busy = ref(false);
const error = ref('');
const saved = ref(false);
const savedNow = ref(false);

const save = async () => {
  busy.value = true;
  error.value = '';
  try {
    await updateSettings({ probe: { nczeroair: { calibration: { ...result.value, date: new Date().toISOString() } } } });
    saved.value = true;
    savedNow.value = true;
  } catch (e: any) {
    error.value = e?.message || String(e);
  } finally {
    busy.value = false;
  }
};
// Asked first: a slip of the finger must not cost the user their measurements.
const confirmReset = ref(false);
const reset = async () => {
  confirmReset.value = false;
  busy.value = true;
  error.value = '';
  try {
    await updateSettings({ probe: { nczeroair: { calibration: null } } });
    saved.value = false;
    savedNow.value = false;
    show(AZA_CALIPER_NOMINAL);
    step.value = 0;
  } catch (e: any) {
    error.value = e?.message || String(e);
  } finally {
    busy.value = false;
  }
};

// A saved calibration opens as the readings that give it, ready to change.
onMounted(async () => {
  try {
    const settings = await api.getSettings();
    const c = settings?.probe?.nczeroair?.calibration;
    if (!c || !AZA_KEYS.every((k) => Number.isFinite(c[k])) || outOfRange(c)) return;
    saved.value = true;
    show(toCalipers(c));
  } catch (e) {
    console.error('[AutoZeroAirCalibration] Failed to load the saved calibration', e);
  }
});
</script>

<style scoped>
/* A fixed window, and every page fills it: pictures, fields and tables stretch to the space there is. */
.azd { position: relative; display: flex; width: min(1040px, 94vw); height: min(860px, 90vh); border-radius: 16px; overflow: hidden; color: var(--color-text-primary); font-size: 15px; line-height: 1.45; }
.azd__rail { flex: 0 0 240px; display: flex; flex-direction: column; gap: 18px; padding: 24px 18px; background: color-mix(in srgb, var(--color-surface-muted) 55%, var(--color-surface)); border-right: 1px solid var(--color-border); }
.azd__brand { display: flex; align-items: center; gap: 10px; }
.azd__brand-icon { width: 38px; height: 38px; border-radius: 11px; display: flex; align-items: center; justify-content: center; background: color-mix(in srgb, var(--color-accent) 18%, transparent); color: var(--color-accent); }
.azd__brand-icon svg { width: 20px; height: 20px; }
.azd__brand-title { font-weight: 700; }
.azd__brand-sub { font-size: 12.5px; color: var(--color-text-secondary); }
.azd__steps { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 4px; }
.azd__step { display: flex; align-items: center; gap: 10px; padding: 9px 10px; border-radius: 10px; color: var(--color-text-secondary); font-size: 14.5px; }
.azd__step.is-active { background: var(--color-surface); color: var(--color-text-primary); font-weight: 600; box-shadow: inset 0 0 0 1px var(--color-border); }
.azd__step-num { width: 24px; height: 24px; border-radius: 50%; flex: 0 0 auto; display: flex; align-items: center; justify-content: center; font-size: 12px; font-weight: 700; background: color-mix(in srgb, var(--color-text-secondary) 22%, transparent); color: var(--color-text-secondary); }
.azd__step.is-active .azd__step-num { background: var(--color-accent); color: #fff; }
.azd__step.is-done .azd__step-num { background: color-mix(in srgb, var(--color-accent) 22%, transparent); color: var(--color-accent); }
.azd__state { margin-top: auto; font-size: 13px; color: var(--color-text-secondary); display: flex; flex-direction: column; gap: 2px; }
.azd__state strong { color: var(--color-text-primary); }

.azd__page { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; }
.azd__head { padding: 26px 32px 6px; }
.azd__title { margin: 0; font-size: 23px; font-weight: 700; }
.azd__sub { margin: 4px 0 0; color: var(--color-text-secondary); max-width: 62ch; }
.azd__body { flex: 1 1 auto; min-height: 0; overflow-y: auto; padding: 14px 32px 16px; display: flex; flex-direction: column; }
.azd__body > * { flex: 1 1 auto; min-height: 0; }
.azd__col { display: flex; flex-direction: column; min-height: 0; }
.azd__foot { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; padding: 14px 32px 20px; border-top: 1px solid var(--color-border); }
.azd__foot-right { display: flex; gap: 10px; margin-left: auto; }
.azd__btn { display: inline-flex; align-items: center; justify-content: center; gap: 8px; min-width: 120px; height: 44px; padding: 0 18px; border-radius: 10px; border: 1px solid transparent; font: inherit; font-size: 15px; font-weight: 600; cursor: pointer; background: var(--color-surface-muted); color: var(--color-text-primary); }
.azd__btn--primary { background: var(--color-accent); color: #fff; }
.azd__btn--danger { background: #d9534f; color: #fff; }
.azd__btn:disabled { opacity: 0.45; cursor: default; }


.azd__split { display: grid; grid-template-columns: minmax(0, 1fr) 300px; grid-template-rows: minmax(0, 1fr); gap: 22px; }
.azd__figure { border: 1px solid var(--color-border); border-radius: 14px; background: color-mix(in srgb, var(--color-surface-muted) 45%, var(--color-surface)); display: flex; flex-direction: column; min-width: 0; min-height: 0; flex: 1 1 auto; --azc-ratio: auto; --azc-height: 100%; }
.azd__figure :deep(.azc) { flex: 1 1 0; min-height: 220px; }
.azd__figure-bar { display: flex; align-items: center; justify-content: space-between; gap: 10px; padding: 10px 12px; flex-wrap: wrap; }
.azd__figure-cap { font-size: 13px; color: var(--color-text-secondary); }
.azd__figure-note { margin: 0; padding: 8px 14px 12px; font-size: 13px; color: var(--color-text-secondary); }
.azd__seg { display: inline-flex; padding: 3px; border-radius: 10px; background: var(--color-surface-muted); border: 1px solid var(--color-border); }
.azd__seg button { height: 34px; padding: 0 14px; border-radius: 8px; border: 0; font: inherit; font-size: 13.5px; font-weight: 600; background: transparent; color: var(--color-text-secondary); cursor: pointer; }
.azd__seg button.is-on { background: var(--color-surface); color: var(--color-text-primary); box-shadow: 0 1px 3px rgba(0, 0, 0, 0.18); }

.azd__fields { display: grid; grid-auto-rows: minmax(0, 1fr); gap: 8px; }
.azd__field { display: grid; grid-template-columns: 34px minmax(0, 1fr); gap: 4px 12px; align-items: center; align-content: center; padding: 8px 12px; border-radius: 12px; border: 1px solid var(--color-border); background: var(--color-surface); transition: box-shadow 0.15s, border-color 0.15s; }
.azd__field.is-active { border-color: var(--color-accent); box-shadow: 0 0 0 3px color-mix(in srgb, var(--color-accent) 18%, transparent); }
.azd__badge { grid-row: span 2; width: 34px; height: 34px; border-radius: 9px; display: flex; align-items: center; justify-content: center; font-weight: 800; font-size: 16px; background: var(--color-surface-muted); }
.azd__field.is-active .azd__badge { background: var(--color-accent); color: #fff; }
.azd__field label { font-weight: 600; font-size: 14.5px; }
.azd__field-row { display: flex; align-items: center; gap: 10px; }
.azd__inwrap { position: relative; flex: 0 0 128px; }
.azd__inwrap input { width: 100%; height: 44px; padding: 0 40px 0 12px; border-radius: 8px; border: 1px solid var(--color-border); background: var(--color-surface); color: var(--color-text-primary); font: inherit; font-size: 17px; font-weight: 600; text-align: right; font-variant-numeric: tabular-nums; }
.azd__inwrap input:focus { outline: none; border-color: var(--color-accent); }
.azd__inwrap > span { position: absolute; right: 12px; bottom: 12px; color: var(--color-text-secondary); font-weight: 600; font-size: 13px; pointer-events: none; }
.azd__nominal { font-size: 13px; color: var(--color-text-secondary); font-variant-numeric: tabular-nums; }
.azd__field-err { grid-column: 2; font-size: 13px; color: #ff7b76; }

.azd__notice { display: flex; gap: 10px; padding: 12px 14px; border-radius: 10px; margin-top: 12px; font-size: 14.5px; border: 1px solid color-mix(in srgb, var(--color-accent) 40%, var(--color-border)); background: color-mix(in srgb, var(--color-accent) 9%, var(--color-surface)); }
.azd__error { padding: 10px 14px; border-radius: 10px; margin-top: 12px; background: rgba(217, 83, 79, 0.15); color: #ff8888; font-size: 14.5px; }

.azd__how { color: var(--color-text-secondary); margin: 0 0 12px; }
.azd__tbl-wrap { overflow-x: auto; flex: 1 1 auto; min-height: 0; }
.azd table { width: 100%; height: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums; }
.azd thead tr { height: 1px; }
.azd th { text-align: right; font-size: 12px; letter-spacing: 0.06em; text-transform: uppercase; color: var(--color-text-secondary); font-weight: 600; padding: 6px 8px; }
.azd th:first-child, .azd td:first-child { text-align: left; }
.azd td { padding: 12px 8px; border-top: 1px solid var(--color-border); text-align: right; white-space: nowrap; font-size: 19px; }
.azd td:first-child { white-space: normal; font-size: 16px; }
.azd td:nth-child(3) { font-weight: 700; }
.azd__diff { font-weight: 700; }
.azd__diff.is-zero { color: var(--color-text-secondary); font-weight: 500; }

@media (max-width: 860px), (orientation: portrait) {
  .azd { flex-direction: column; height: min(1300px, 88vh); }
  .azd__rail { flex: 0 0 auto; flex-direction: row; flex-wrap: wrap; align-items: center; border-right: 0; border-bottom: 1px solid var(--color-border); padding: 14px 16px; gap: 12px; }
  .azd__steps { flex-direction: row; flex-wrap: wrap; }
  .azd__state { margin-top: 0; margin-left: auto; }
  .azd__head { padding: 20px 20px 4px; }
  .azd__body { padding: 12px 20px; }
  .azd__foot { padding: 12px 20px 16px; }
  /* The picture on top takes what the fields under it leave. */
  .azd__split { grid-template-columns: minmax(0, 1fr); grid-template-rows: minmax(0, 1fr) auto; }
  .azd__fields { grid-template-columns: repeat(2, minmax(0, 1fr)); grid-auto-rows: auto; }
}
@media (max-width: 560px) {
  .azd__fields { grid-template-columns: minmax(0, 1fr); }
}
</style>
