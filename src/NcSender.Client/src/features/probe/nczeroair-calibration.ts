import { ref } from 'vue';

// The AutoZeroAir calibration guide is opened from the Probe dialog, but
// App.vue renders it, inside #app like the other guides: a dialog teleported
// to <body> sits above the kiosk's on-screen keyboard, so its fields can't be
// typed into.
export const ncZeroAirCalibrationOpen = ref(false);

/** The probe as drawn, mm (NcZeroAirStrategy.cs and NcZeroAirDimensions.cs). */
export const AZA_BLOCK = { size: 60, depth: 20, top: 25, lip: 4, side: 10, centre: 20 } as const;

/** What the probing routines use, mm: the server's NcZeroAirDimensions. */
export interface AzaDimensions { top: number; floor: number; centreA: number; centreB: number; sideA: number; sideB: number }
export const AZA_KEYS = ['top', 'floor', 'centreA', 'centreB', 'sideA', 'sideB'] as const;
export const AZA_NOMINAL: AzaDimensions = { top: 25, floor: 5, centreA: 20, centreB: 20, sideA: 10, sideB: 10 };
/** Further than this from the drawing is a wrong reading (NcZeroAirDimensions.Tolerance). */
export const AZA_TOLERANCE = 1.5;

/** The six caliper readings: A, B widths, C seat to top, D, E lip thickness, F hole depth. */
export interface AzaCaliper { A: number; B: number; C: number; D: number; E: number; F: number }
export const AZA_CALIPER_NOMINAL: AzaCaliper = { A: 60, B: 60, C: 25, D: 10, E: 10, F: 20 };

// Calipers cannot find the hole's centre, so it is taken as the middle of the block.
export const fromCalipers = (v: AzaCaliper): AzaDimensions => ({
  top: v.C,
  floor: v.C - v.F,
  centreA: v.A / 2 - v.D,
  centreB: v.B / 2 - v.E,
  sideA: v.D,
  sideB: v.E,
});

/** The readings that give these sizes: what a saved calibration opens as. */
export const toCalipers = (d: AzaDimensions): AzaCaliper => ({
  A: 2 * (d.centreA + d.sideA),
  B: 2 * (d.centreB + d.sideB),
  C: d.top,
  D: d.sideA,
  E: d.sideB,
  F: d.top - d.floor,
});

export const outOfRange = (d: AzaDimensions) =>
  AZA_KEYS.some((k) => !(Math.abs(d[k] - AZA_NOMINAL[k]) <= AZA_TOLERANCE));
