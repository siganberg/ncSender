<!--
  A number for the probe dialog, sized for a touch screen: − [value unit] +.
  A press steps to the next whole step; holding repeats, in jumps that grow to
  ten and then a hundred steps. Tab goes from field to field. The value can still be typed, with a unit if it is in another one
  (1/4", 6mm, 100ipm: see lib/unit-input). `change` fires when a press ends or
  the field is left: the moment to save.
-->
<template>
  <div class="pst" :class="{ 'is-disabled': disabled, 'is-invalid': invalid }">
    <button
      type="button"
      class="pst__btn"
      tabindex="-1"
      :disabled="disabled || atMin"
      aria-label="−"
      @pointerdown.prevent="hold(-1)"
      @pointerup="release"
      @pointerleave="release"
      @pointercancel="release"
      @contextmenu.prevent
    >−</button>
    <label class="pst__field">
      <input
        class="pst__input"
        type="text"
        inputmode="decimal"
        autocomplete="off"
        ref="input"
        :style="{ width: `${Math.max(2, shown.length) + 0.6}ch` }"
        :disabled="disabled"
        @beforeinput="refuseOtherChars($event, field)"
        @input="onInput"
        @change="commit"
        @keydown="onKeydown"
        @blur="emit('change')"
      />
      <span v-if="unit" class="pst__unit">{{ unit }}</span>
    </label>
    <button
      type="button"
      class="pst__btn"
      tabindex="-1"
      :disabled="disabled || atMax"
      aria-label="+"
      @pointerdown.prevent="hold(1)"
      @pointerup="release"
      @pointerleave="release"
      @pointercancel="release"
      @contextmenu.prevent
    >+</button>
  </div>
</template>

<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { dropOtherChars, parseUnitValue, plainNumber, refuseOtherChars, showValue, unitField } from '@/lib/unit-input';

const props = withDefaults(defineProps<{
  modelValue: number | null | '';
  step?: number;
  min?: number;
  max?: number;
  unit?: string;
  disabled?: boolean;
  invalid?: boolean;
}>(), { step: 1, min: -Infinity, max: Infinity, unit: '', disabled: false, invalid: false });
const emit = defineEmits<{
  (e: 'update:modelValue', v: number): void;
  (e: 'change'): void;
}>();

const current = computed(() => (props.modelValue === '' || props.modelValue == null || Number.isNaN(Number(props.modelValue))
  ? null : Number(props.modelValue)));
const decimals = computed(() => {
  const s = String(props.step);
  return s.includes('.') ? s.length - s.indexOf('.') - 1 : 0;
});
// Four decimals at least, so a typed 6.35 or 0.0787 shows as typed whatever the
// step is; a converted value still does not trail a dozen decimals.
const shown = computed(() => (current.value == null ? '' : String(Number(current.value.toFixed(Math.max(4, decimals.value + 1))))));
const input = ref<HTMLInputElement | null>(null);
onMounted(() => showValue(input.value, shown.value));
watch(shown, (v) => showValue(input.value, v), { flush: 'post' });
const atMin = computed(() => current.value != null && current.value <= props.min + 1e-9);
const atMax = computed(() => current.value != null && current.value >= props.max - 1e-9);

const bump = (dir: number, times = 1) => {
  const step = props.step * times;
  const cur = current.value ?? 0;
  const next = dir > 0 ? Math.floor(cur / step + 1e-6) + 1 : Math.ceil(cur / step - 1e-6) - 1;
  const v = Math.min(props.max, Math.max(props.min, next * step));
  emit('update:modelValue', Number(v.toFixed(decimals.value + 2)));
};

let timer: ReturnType<typeof setTimeout> | null = null;
let held = false;
const release = () => {
  if (timer) { clearTimeout(timer); timer = null; }
  if (held) { held = false; emit('change'); }
};
// Held, the jumps grow: ten steps at a time after a moment, then a hundred.
// A short range never jumps.
const jump = (repeats: number) => {
  let times = repeats >= 16 ? 100 : repeats >= 8 ? 10 : 1;
  const range = props.max - props.min;
  while (times > 1 && Number.isFinite(range) && props.step * times * 5 > range) times /= 10;
  return times;
};
const hold = (dir: number) => {
  release();
  held = true;
  bump(dir);
  let repeats = 0;
  const again = () => { repeats += 1; bump(dir, jump(repeats)); timer = setTimeout(again, 120); };
  timer = setTimeout(again, 400);
};
onBeforeUnmount(() => { if (timer) clearTimeout(timer); });

// A plain number is followed as it is typed; anything else (1/4", 6mm) is read
// when the field is left or Enter is pressed, and shown as the number it became.
const field = computed(() => unitField(props.unit));
const onInput = (e: Event) => {
  const el = e.target as HTMLInputElement;
  dropOtherChars(el, field.value);
  const v = plainNumber(el.value);
  if (v != null) emit('update:modelValue', v);
};
const commit = (e: Event) => {
  const el = e.target as HTMLInputElement;
  const v = parseUnitValue(el.value, field.value);
  if (v != null) emit('update:modelValue', v);
  nextTick(() => { el.value = shown.value; });
};
const onKeydown = (e: KeyboardEvent) => {
  if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return;
  e.preventDefault();
  bump(e.key === 'ArrowUp' ? 1 : -1);
};
</script>

<style scoped>
.pst {
  display: flex; align-items: stretch; width: 100%; height: 40px; box-sizing: border-box;
  border: 1px solid color-mix(in srgb, var(--color-text-secondary) 30%, transparent);
  border-radius: 10px; background: var(--color-surface); overflow: hidden;
}
.pst:focus-within { border-color: var(--color-accent); box-shadow: 0 0 0 3px color-mix(in srgb, var(--color-accent) 20%, transparent); }
.pst.is-invalid { border-color: var(--color-error, #e45858); }
.pst.is-disabled { opacity: 0.55; }
.pst__btn {
  flex: 0 0 40px; border: 0; padding: 0;
  background: color-mix(in srgb, var(--color-text-secondary) 20%, var(--color-surface));
  color: var(--color-text-primary); font-family: inherit; font-size: 1.35rem; font-weight: 700; line-height: 1;
  cursor: pointer; touch-action: manipulation; user-select: none; -webkit-user-select: none;
}
.pst__btn:active:not(:disabled) { background: color-mix(in srgb, var(--color-accent) 35%, var(--color-surface)); }
.pst__btn:disabled { opacity: 0.4; cursor: default; }
.pst__field { flex: 1 1 0; min-width: 0; display: flex; align-items: center; justify-content: center; gap: 4px; padding: 0 4px; cursor: text; }
.pst__input {
  /* As wide as the number, so the number and its unit sit centred together. */
  flex: 0 1 auto; min-width: 0; padding: 0; border: 0; background: transparent; outline: none;
  color: var(--color-text-primary); font-family: inherit; font-size: 0.95rem; font-weight: 600;
  font-variant-numeric: tabular-nums; text-align: center;
  appearance: textfield; -moz-appearance: textfield;
}
.pst__input::-webkit-outer-spin-button, .pst__input::-webkit-inner-spin-button { -webkit-appearance: none; margin: 0; }
.pst__unit { flex: none; font-size: 0.78rem; color: var(--color-text-secondary); }
</style>
