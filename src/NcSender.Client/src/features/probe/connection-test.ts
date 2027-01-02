import { computed, ref, watch, type Ref } from 'vue';

/** off: not asked for. waiting: Start Probe is locked until a touch. passed: touched. */
export type ConnectionTestState = 'off' | 'waiting' | 'passed';

/**
 * The connection test: Start Probe stays locked until the controller reports a
 * touch. A probe that is closed when the test begins has to open first, so a
 * shorted one never passes. Another probe type is another probe: it is tested anew.
 */
export function useConnectionTest(required: Ref<boolean>, probeActive: () => boolean, probeType: Ref<string>) {
  const passed = ref(false);
  const reset = () => { passed.value = false; };

  watch(probeActive, (active) => {
    if (active) passed.value = true;
  });
  watch([required, probeType], reset);

  const state = computed<ConnectionTestState>(() => (!required.value ? 'off' : passed.value ? 'passed' : 'waiting'));
  return { state, reset };
}

export interface ProbeLight {
  tone: 'ready' | 'waiting' | 'touch';
  text: string;
}

export function probeLight(
  probeActive: boolean,
  test: ConnectionTestState,
  text: { ready: string; touching: string; test: string }
): ProbeLight {
  if (probeActive) {
    return { tone: 'touch', text: test === 'waiting' ? 'Already touching: separate it, then touch again' : text.touching };
  }
  if (test === 'waiting') return { tone: 'waiting', text: text.test };
  return { tone: 'ready', text: test === 'passed' ? 'Connection OK' : text.ready };
}
