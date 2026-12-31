/*
 * This file is part of ncSender.
 *
 * ncSender is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */

export const COOLANT_CONFIRM_MS = 1500;

/**
 * Flood and mist are switched with grblHAL's toggle bytes, which it drops in
 * some states (jogging, a tool change) and which can cross an M7/M8/M9 in the
 * running program. The switch moves at once; this puts it back to what the
 * controller reports if that turns out different.
 */
export function createCoolantConfirm(
  reported: (onCommand: string) => boolean,
  show: (switchKey: string, on: boolean) => void
) {
  const timers = new Map<string, ReturnType<typeof setTimeout>>();

  const cancel = (switchKey: string) => {
    clearTimeout(timers.get(switchKey));
    timers.delete(switchKey);
  };

  return {
    sent(switchKey: string, onCommand: string) {
      cancel(switchKey);
      timers.set(switchKey, setTimeout(() => {
        timers.delete(switchKey);
        show(switchKey, reported(onCommand));
      }, COOLANT_CONFIRM_MS));
    },
    dispose() {
      for (const key of [...timers.keys()]) cancel(key);
    }
  };
}
