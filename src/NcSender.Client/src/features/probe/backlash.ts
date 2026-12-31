import { ref } from 'vue';

// Opened from the Probe dialog, rendered by App.vue like the other guides.
export const backlashOpen = ref(false);

export const APPROACHES = ['X+', 'X-', 'Y+', 'Y-', 'Z-'] as const;
export type Approach = typeof APPROACHES[number];
export type BacklashAxis = 'X' | 'Y' | 'Z';

/** Below this, mm, a hobby probe's own play and the machine's slack can't be told apart. */
export const PROBE_PLAY = 0.02;
const MIN_READINGS = 5;

export type BacklashVerdict = 'slack' | 'none' | 'unsteady';

export interface BacklashResult {
  approach: Approach;
  axis: BacklashAxis;
  /** The median of the readings, mm. */
  slack: number;
  /** From the smallest reading to the largest, mm. */
  spread: number;
  /** How far apart the touches of the one surface were, mm. */
  touchSpread: number;
  readings: number[];
  verdict: BacklashVerdict;
}

/** What a run's readings say, or null when there are too few to say anything. */
export function judgeBacklash(approach: Approach, readings: number[], touchSpread: number): BacklashResult | null {
  if (readings.length < MIN_READINGS) return null;
  const sorted = [...readings].sort((a, b) => a - b);
  const mid = sorted.length >> 1;
  const slack = sorted.length % 2 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
  const spread = sorted[sorted.length - 1] - sorted[0];
  const allowed = Math.max(PROBE_PLAY, slack / 4);
  const unsteady = spread > allowed || touchSpread > allowed || slack < -PROBE_PLAY;
  return {
    approach, axis: approach[0] as BacklashAxis, slack, spread, touchSpread, readings,
    verdict: unsteady ? 'unsteady' : slack < PROBE_PLAY ? 'none' : 'slack',
  };
}
