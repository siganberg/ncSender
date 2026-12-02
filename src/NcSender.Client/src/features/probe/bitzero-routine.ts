/*
 * The BitZero probe's moves, for the picture in the probe dialog. It follows
 * the routine the server sends (BitZeroStrategy.cs): keep the two in step when
 * either changes.
 *
 * Frame: the material's corner is the origin with the material toward +X +Y
 * (a front-left corner), Z up from the material's top. The bore's centre is
 * the corner itself, (0, 0). Millimetres.
 */
import type { AzaPoint, AzaRoutine, AzaStep } from './autozeroair-routine';

export type BzAxis = 'XYZ' | 'XY' | 'Z' | 'X' | 'Y';

/** bore: its radius. top, floor: above the material. over: from the bore's
 *  centre onto the plate, along each axis (15 mm on the diagonal). lie: where
 *  the middle of the plate is, in from the corner, when it lies upside down
 *  for Z. side: the lip's flat outer sides, outside the material's edges. */
export const BZ = { bore: 7.35, top: 13.42, floor: 3.2, over: 10.607, lie: 45, side: 3.1 } as const;

export function buildBitZeroRoutine(axis: BzAxis, bit: number): AzaRoutine {
  const r = bit / 2;
  const points: AzaPoint[] = [];
  const steps: AzaStep[] = [];
  let step = 0;
  const begin = (key: string, sets: string) => { steps.push({ key, sets }); step = steps.length - 1; };
  const go = (x: number, y: number, z: number) => points.push({ p: [x, y, z], step });
  const touch = (x: number, y: number, z: number, n: [number, number, number]) => points.push({ p: [x, y, z], step, n });

  if (axis === 'Z') {
    // The probe lies upside down on the material: the tool comes down on the
    // middle of its flat underside, clear of the lip and the bore.
    begin('top', 'Z');
    go(BZ.lie, BZ.lie, 30); touch(BZ.lie, BZ.lie, BZ.top, [0, 0, 1]); go(BZ.lie, BZ.lie, BZ.top + 3);
    return { points, steps, lead: 'z', start: 'z', end: 'z' };
  }

  if (axis === 'X' || axis === 'Y') {
    // The lip's flat outer side, like a touch plate: beside it, below its top,
    // on the straight part away from the round ear.
    const face = -BZ.side - r, out = -BZ.side - bit - 5, low = BZ.top - 5, along = 34;
    begin('edgeOnly', axis);
    if (axis === 'X') { go(out, along, low); touch(face, along, low, [-1, 0, 0]); go(face - 4, along, low); }
    else { go(along, out, low); touch(along, face, low, [0, -1, 0]); go(along, face - 4, low); }
    return { points, steps, lead: 'edge', start: 'edge', end: 'edgeSide' };
  }

  // In the bore, started a little off centre, as a hand-placed tool is.
  const w = BZ.bore - r, ox = 1.6, oy = -1.1, z = BZ.top - 6;
  begin('wallX', 'X');
  go(ox, oy, z);
  const chordX = Math.sqrt(w * w - oy * oy);
  touch(chordX, oy, z, [-1, 0, 0]); touch(-chordX, oy, z, [1, 0, 0]);
  go(0, oy, z);
  begin('wallY', 'Y');
  touch(0, w, z, [0, -1, 0]); touch(0, -w, z, [0, 1, 0]);
  go(0, 0, z);
  if (axis === 'XYZ') {
    // Out of the bore, diagonally onto the plate, and down onto its top.
    begin('overTop', 'Z');
    go(0, 0, z + 15); go(BZ.over, BZ.over, z + 15); touch(BZ.over, BZ.over, BZ.top, [0, 0, 1]);
    begin('back', 'X0 Y0');
    go(BZ.over, BZ.over, BZ.top + 3); go(0, 0, BZ.top + 3);
    return { points, steps, lead: 'bore', start: 'bore', end: 'xyz' };
  }
  return { points, steps, lead: 'bore', start: 'bore', end: 'bore' };
}
