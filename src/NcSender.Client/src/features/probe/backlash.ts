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

/** A measurement as it is saved (probe.backlash.runs); lengths in mm, `at` in machine coordinates. */
export interface BacklashRun {
  id: string;
  approach: Approach;
  at: number;
  date: string;
  note: string;
  readings: number[];
  touchSpread: number;
}

export const MAX_RUNS = 60;
export const SUGGESTED_PLACES = 3;
/** Touches closer than this along the axis are the same spot, mm. */
const SAME_SPOT = 5;
/** Touches closer than this are one place on the axis: the two sides of a block, say. */
const SAME_PLACE = 50;

export interface BacklashSummary {
  axis: BacklashAxis;
  /** none: nothing found. even: alike everywhere. The others say what disagrees. */
  state: 'none' | 'even' | 'uneven' | 'directions' | 'repeats';
  places: number;
  runs: number;
  min: number;
  max: number;
  /** Where the slack was largest, machine mm. */
  maxAt: number;
}

const differ = (a: number, b: number) => Math.abs(a - b) > Math.max(PROBE_PLAY, Math.min(a, b) / 4);

/** What an axis's runs say together. Unsteady runs don't count; null when none is left. */
export function summariseBacklash(axis: BacklashAxis, runs: BacklashRun[]): BacklashSummary | null {
  const good = runs.flatMap((run) => {
    const result = judgeBacklash(run.approach, run.readings, run.touchSpread);
    return result && result.axis === axis && result.verdict !== 'unsteady'
      ? [{ approach: run.approach, at: run.at, slack: result.slack }] : [];
  }).sort((a, b) => a.at - b.at);
  if (!good.length) return null;

  let places = 1;
  let from = good[0].at;
  for (const { at } of good) if (at - from > SAME_PLACE) { places++; from = at; }

  const low = good.reduce((a, b) => (b.slack < a.slack ? b : a));
  const high = good.reduce((a, b) => (b.slack > a.slack ? b : a));
  const clash = (test: (a: typeof low, b: typeof low) => boolean) =>
    good.some((a, i) => good.slice(i + 1).some((b) => differ(a.slack, b.slack) && test(a, b)));
  const apart = (a: typeof low, b: typeof low) => Math.abs(a.at - b.at);

  const state = clash((a, b) => a.approach === b.approach && apart(a, b) <= SAME_SPOT) ? 'repeats'
    : clash((a, b) => a.approach !== b.approach && apart(a, b) <= SAME_PLACE) ? 'directions'
    : differ(low.slack, high.slack) ? 'uneven'
    : high.slack < PROBE_PLAY ? 'none'
    : 'even';
  return { axis, state, places, runs: good.length, min: low.slack, max: high.slack, maxAt: high.at };
}
