/*
 * This file is part of ncSender.
 *
 * ncSender is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */

export type AlarmPlacement = 'card' | 'over-probe' | 'bar';

export function getAlarmPlacement(probeOpen: boolean, anyDialogOpen: boolean): AlarmPlacement {
  if (probeOpen) return 'over-probe';
  return anyDialogOpen ? 'bar' : 'card';
}
