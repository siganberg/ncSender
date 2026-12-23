// The axis buttons name the axes in the order they are probed. Every routine
// but BitZero's touches Z first, then X and Y, so its "XYZ" choice reads ZXY.
export const probeAxisLabel = (axis: string): string => (axis === 'XYZ' ? 'ZXY' : axis);
