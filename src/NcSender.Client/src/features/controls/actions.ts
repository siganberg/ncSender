/*
 * This file is part of ncSender.
 *
 * ncSender is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * ncSender is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with ncSender. If not, see <https://www.gnu.org/licenses/>.
 */

import { commandRegistry } from '@/lib/command-registry';
import { api } from '@/lib/api.js';
import { useAppStore } from '@/composables/use-app-store';
import { keyBindingStore } from './key-binding-store';
import { jogStart, jogStop, jogHeartbeat, jogStep } from '../jog/api';
import { getSettings, updateSettings } from '@/lib/settings-store.js';

const DEFAULT_TRAVEL_MM = 400;
const DEFAULT_TRAVEL_IN = 16;
const HEARTBEAT_INTERVAL_MS = 250;

function getJogSettings(): { step: number; xyFeedRate: number; zFeedRate: number; unitCode: 'G20' | 'G21' } {
  const store = useAppStore();
  const step = store.jogConfig.stepSize;
  const feedRate = store.jogConfig.feedRate;
  const xyFeed = Number.isFinite(feedRate) && feedRate > 0 ? feedRate : 3000;
  const zFeed = Math.max(1, xyFeed / 2);
  const unitCode = store.unitsPreference.value === 'imperial' ? 'G20' : 'G21';
  return { step, xyFeedRate: xyFeed, zFeedRate: zFeed, unitCode };
}

function getAxisTravel(axis: 'X' | 'Y' | 'Z', isImperial: boolean): number {
  const store = useAppStore();
  const fallback = isImperial ? DEFAULT_TRAVEL_IN : DEFAULT_TRAVEL_MM;
  let raw: number | null = null;
  if (axis === 'X') raw = store.gridSizeX.value;
  else if (axis === 'Y') raw = store.gridSizeY.value;
  else if (axis === 'Z') raw = store.zMaxTravel.value;
  const valueMm = typeof raw === 'number' && Number.isFinite(raw) && raw > 0 ? raw : null;
  if (!valueMm) return fallback;
  return isImperial ? valueMm / 25.4 : valueMm;
}

export const JOG_ACTIONS: Record<string, { axis: 'X' | 'Y' | 'Z'; direction: 1 | -1 }> = {
  JogXPlus: { axis: 'X', direction: 1 },
  JogXMinus: { axis: 'X', direction: -1 },
  JogYPlus: { axis: 'Y', direction: 1 },
  JogYMinus: { axis: 'Y', direction: -1 },
  JogZPlus: { axis: 'Z', direction: 1 },
  JogZMinus: { axis: 'Z', direction: -1 }
};

export const DIAGONAL_JOG_ACTIONS: Record<string, { xDir: 1 | -1; yDir: 1 | -1 }> = {
  JogXPlusYPlus: { xDir: 1, yDir: 1 },
  JogXPlusYMinus: { xDir: 1, yDir: -1 },
  JogXMinusYPlus: { xDir: -1, yDir: 1 },
  JogXMinusYMinus: { xDir: -1, yDir: -1 }
};

const jogActionLabels: Record<string, string> = {
  JogXPlus: 'Jog X+ (Right)',
  JogXMinus: 'Jog X- (Left)',
  JogYPlus: 'Jog Y+ (Top)',
  JogYMinus: 'Jog Y- (Bottom)',
  JogZPlus: 'Jog Z+ (Up)',
  JogZMinus: 'Jog Z- (Down)',
  JogXPlusYPlus: 'Jog X+ Y+ (Top Right)',
  JogXPlusYMinus: 'Jog X+ Y- (Bottom Right)',
  JogXMinusYPlus: 'Jog X- Y+ (Top Left)',
  JogXMinusYMinus: 'Jog X- Y- (Bottom Left)'
};

const jogActionDescriptions: Record<string, string> = {
  JogXPlus: 'Step jog along the positive X axis',
  JogXMinus: 'Step jog along the negative X axis',
  JogYPlus: 'Step jog along the positive Y axis',
  JogYMinus: 'Step jog along the negative Y axis',
  JogZPlus: 'Step jog along the positive Z axis',
  JogZMinus: 'Step jog along the negative Z axis',
  JogXPlusYPlus: 'Step jog diagonally to the top right corner',
  JogXPlusYMinus: 'Step jog diagonally to the bottom right corner',
  JogXMinusYPlus: 'Step jog diagonally to the top left corner',
  JogXMinusYMinus: 'Step jog diagonally to the bottom left corner'
};

const jogActionGroup = 'Jogging';

const createJogId = () => `${Date.now()}-${Math.random().toString(16).slice(2)}`;

export interface ContinuousJogSession {
  jogId: string;
  stop: (reason?: string) => Promise<void>;
}

function createContinuousSession(jogId: string, onStop: string): ContinuousJogSession {
  const sendHeartbeat = () => {
    jogHeartbeat(jogId).catch((error) => {
      console.error('Failed to send jog heartbeat:', error);
    });
  };

  sendHeartbeat();
  const heartbeatTimer = window.setInterval(sendHeartbeat, HEARTBEAT_INTERVAL_MS);

  let stopped = false;

  return {
    jogId,
    stop: async (reason = 'keyboard-stop') => {
      if (stopped) {
        return;
      }
      stopped = true;
      clearInterval(heartbeatTimer);
      // Let the server handle 0x85 - it sends it atomically with the next jog command
      // or via finalizeSession() when stopping without a new jog
      try {
        await jogStop(jogId, reason);
      } catch (error) {
        console.error(`Failed to stop ${onStop}:`, error);
      }
    }
  };
}

export async function performJogStep(axis: 'X' | 'Y' | 'Z', direction: 1 | -1): Promise<void> {
  const { step, xyFeedRate, zFeedRate, unitCode } = getJogSettings();
  const along = step * direction;
  const distances = jogDistancesWithinLimits({ x: axis === 'X' ? along : 0, y: axis === 'Y' ? along : 0, z: axis === 'Z' ? along : 0 }, unitCode === 'G20');
  if (!distances) return;
  const distance = distances[axis]!;
  const feedRate = axis === 'Z' ? zFeedRate : xyFeedRate;

  const command = `$J=${unitCode} G91 ${axis}${distance} F${feedRate}`;
  await jogStep({
    command,
    displayCommand: command,
    axis,
    direction,
    feedRate,
    distance
  });
}

export async function performDiagonalJogStep(xDir: 1 | -1, yDir: 1 | -1): Promise<void> {
  const { step, xyFeedRate, unitCode } = getJogSettings();
  const distances = jogDistancesWithinLimits({ x: step * xDir, y: step * yDir, z: 0 }, unitCode === 'G20');
  if (!distances) return;
  const xDistance = distances.X!;
  const yDistance = distances.Y!;

  const command = `$J=${unitCode} G91 X${xDistance} Y${yDistance} F${xyFeedRate}`;
  await jogStep({
    command,
    displayCommand: command,
    axis: 'X',
    direction: xDir,
    feedRate: xyFeedRate,
    distance: step
  });
}

export async function startContinuousJogSession(axis: 'X' | 'Y' | 'Z', direction: 1 | -1): Promise<ContinuousJogSession | null> {
  const { xyFeedRate, zFeedRate, unitCode } = getJogSettings();
  const feedRate = axis === 'Z' ? zFeedRate : xyFeedRate;
  const isImperial = unitCode === 'G20';
  const travel = getAxisTravel(axis, isImperial) * direction;
  const distances = jogDistancesWithinLimits({ x: axis === 'X' ? travel : 0, y: axis === 'Y' ? travel : 0, z: axis === 'Z' ? travel : 0 }, isImperial);
  if (!distances) return null;
  const command = `$J=${unitCode} G91 ${jogWords(distances)} F${feedRate}`;
  const jogId = createJogId();

  try {
    await jogStart({
      jogId,
      command,
      displayCommand: command,
      axis,
      direction,
      feedRate
    });
  } catch (error) {
    console.error('Failed to start continuous jog session:', error);
    return null;
  }

  return createContinuousSession(jogId, 'continuous jog session');
}

export async function startContinuousDiagonalJogSession(xDir: 1 | -1, yDir: 1 | -1): Promise<ContinuousJogSession | null> {
  const { xyFeedRate, unitCode } = getJogSettings();
  const isImperial = unitCode === 'G20';
  const distances = jogDistancesWithinLimits({ x: getAxisTravel('X', isImperial) * xDir, y: getAxisTravel('Y', isImperial) * yDir, z: 0 }, isImperial);
  if (!distances) return null;
  const command = `$J=${unitCode} G91 ${jogWords(distances)} F${xyFeedRate}`;
  const jogId = createJogId();

  try {
    await jogStart({
      jogId,
      command,
      displayCommand: command,
      axis: 'X', // Use X as primary axis for diagonal
      direction: xDir,
      feedRate: xyFeedRate
    });
  } catch (error) {
    console.error('Failed to start continuous diagonal jog session:', error);
    return null;
  }

  return createContinuousSession(jogId, 'continuous diagonal jog session');
}

type JogAxis = 'X' | 'Y' | 'Z';
type JogVector = { x: number; y: number; z: number };
const axisKey = (axis: JogAxis) => axis.toLowerCase() as 'x' | 'y' | 'z';

// How far an axis can jog one way, in the jog units. Homed, that's to the
// soft limit; otherwise the whole travel. Grbl's soft-limit range is 0 to
// +travel or -travel to 0 depending on the firmware (grblHAL's "set machine
// origin to 0" homing flag, Grbl's build options) as much as the home corner,
// so it's whichever range holds the machine position, the larger reach if
// both do (at 0), and the whole travel if neither does.
function axisReach(axis: JogAxis, sign: number, isImperial: boolean): number {
  const store = useAppStore();
  const travel = getAxisTravel(axis, isImperial);
  const travelMm = isImperial ? travel * 25.4 : travel;
  const pos = store.status.machineCoords[axisKey(axis)];
  if (!store.isHomed.value || !Number.isFinite(pos)) return travel;
  const margin = 0.05;
  const reaches = [{ min: 0, max: travelMm }, { min: -travelMm, max: 0 }]
    .filter((range) => pos >= range.min - 0.001 && pos <= range.max + 0.001)
    .map((range) => Math.max(0, sign > 0 ? range.max - margin - pos : pos - range.min - margin));
  if (reaches.length === 0) return travel;
  const mm = Math.max(...reaches);
  return isImperial ? mm / 25.4 : mm;
}

// The per-axis distances, in the jog units, for a jog along `vector`,
// shortened if needed so the move ends at the first soft limit its line
// meets. Grbl rejects a jog that would cross a soft limit (error:15) unless
// Limit jog commands ($40) is on: a held jog sends the whole travel, so it
// didn't move at all, and a step at a limit errored on every press. null
// when it can't move.
export function jogDistancesWithinLimits(vector: JogVector, isImperial: boolean): Partial<Record<JogAxis, number>> | null {
  const axes = (['X', 'Y', 'Z'] as const).filter((axis) => vector[axisKey(axis)] !== 0);
  if (axes.length === 0) return null;
  const scale = Math.min(1, ...axes.map((axis) => axisReach(axis, vector[axisKey(axis)], isImperial) / Math.abs(vector[axisKey(axis)])));
  const decimals = isImperial ? 4 : 3;
  const distances: Partial<Record<JogAxis, number>> = {};
  for (const axis of axes) distances[axis] = Number((vector[axisKey(axis)] * scale).toFixed(decimals));
  return axes.every((axis) => distances[axis] === 0) ? null : distances;
}

const jogWords = (distances: Partial<Record<JogAxis, number>>) =>
  (Object.entries(distances) as [JogAxis, number][]).map(([axis, value]) => `${axis}${value}`).join(' ');

// A held jog in a straight line along `direction` (any angle), at `feedRate`
// in the jog panel's units per minute, as far as it can go, so it runs
// until stopped as the other held jogs do. null when it can't move.
export async function startContinuousVectorJogSession(
  direction: JogVector,
  feedRate: number
): Promise<ContinuousJogSession | null> {
  const { unitCode } = getJogSettings();
  const isImperial = unitCode === 'G20';
  const axes = (['X', 'Y', 'Z'] as const).filter((axis) => direction[axisKey(axis)] !== 0);
  if (axes.length === 0) return null;
  const travelScale = Math.max(...axes.map((axis) => getAxisTravel(axis, isImperial) / Math.abs(direction[axisKey(axis)])));
  const distances = jogDistancesWithinLimits(
    { x: direction.x * travelScale, y: direction.y * travelScale, z: direction.z * travelScale },
    isImperial
  );
  if (!distances) return null;
  const feed = isImperial ? Math.max(0.1, Number(feedRate.toFixed(1))) : Math.max(1, Math.round(feedRate));
  const command = `$J=${unitCode} G91 ${jogWords(distances)} F${feed}`;
  const component = (axis: JogAxis) => direction[axisKey(axis)];
  const primary = axes.reduce((a, b) => (Math.abs(component(b)) > Math.abs(component(a)) ? b : a));
  const jogId = createJogId();

  try {
    await jogStart({
      jogId,
      command,
      displayCommand: command,
      axis: primary,
      direction: component(primary) > 0 ? 1 : -1,
      feedRate: feed
    });
  } catch (error) {
    console.error('Failed to start continuous vector jog session:', JSON.stringify((error as Error)?.message ?? error));
    return null;
  }

  return createContinuousSession(jogId, 'continuous vector jog session');
}

let coreActionsRegistered = false;

export function registerCoreKeyboardActions(): void {
  if (coreActionsRegistered) {
    return;
  }

  const store = useAppStore();

  const canJog = () => {
    if (!keyBindingStore.isInputActive.value) {
      return false;
    }
    // Mirror the jog-button gate (JogPanel.motionControlsDisabled / store.homingStartupRequired):
    // only require the machine to be homed when $22 bit 2 (Homing on startup
    // required) is set. Without this, keyboard jogs were silently blocked on
    // machines that don't enforce homing (e.g. FluidNC with $22=0) even
    // though the on-screen jog buttons worked.
    const { isConnected, isHomed, isProbing, isJobRunning, homingStartupRequired } = store;
    if (!isConnected.value) return false;
    if (isProbing.value) return false;
    if (isJobRunning.value) return false;
    if (homingStartupRequired.value && !isHomed.value) return false;
    return true;
  };

  Object.entries(JOG_ACTIONS).forEach(([id, meta]) => {
    commandRegistry.register({
      id,
      label: jogActionLabels[id],
      group: jogActionGroup,
      description: jogActionDescriptions[id],
      handler: () => performJogStep(meta.axis, meta.direction),
      isEnabled: canJog
    });
  });

  Object.entries(DIAGONAL_JOG_ACTIONS).forEach(([id, meta]) => {
    commandRegistry.register({
      id,
      label: jogActionLabels[id],
      group: jogActionGroup,
      description: jogActionDescriptions[id],
      handler: () => performDiagonalJogStep(meta.xDir, meta.yDir),
      isEnabled: canJog
    });
  });

  // Gamepad only: which stick axis jogs each machine axis at variable speed.
  (['X', 'Y', 'Z'] as const).forEach((axis) => {
    commandRegistry.register({
      id: `StickJog${axis}`,
      label: `Variable-speed stick ${axis}`,
      group: jogActionGroup,
      description: 'Gamepad only: bind it by pushing the stick toward the + direction',
      handler: () => {},
      isEnabled: canJog
    });
  });

  // Job Control Actions
  const jobGroup = 'Job';

  const canStartOrResume = () => {
    if (!keyBindingStore.isInputActive.value) {
      return false;
    }
    const { isConnected, serverState, senderStatus, status: machineStatus } = store;

    // Don't allow start/resume when door is open (detected via Pn pin state)
    const pnString = machineStatus.Pn || '';
    if (pnString.includes('D')) {
      return false;
    }

    const status = senderStatus.value;

    // Don't allow start/resume when status is 'door'
    if (status === 'door') {
      return false;
    }

    const hasJob = Boolean(serverState.jobLoaded?.filename);

    return isConnected.value && hasJob && (status === 'idle' || status === 'hold');
  };

  const canPause = () => {
    if (!keyBindingStore.isInputActive.value) {
      return false;
    }
    const { isConnected, serverState, senderStatus } = store;
    const status = senderStatus.value;
    const hasJob = Boolean(serverState.jobLoaded?.filename);

    return isConnected.value && hasJob && (status === 'running' || status === 'tool-changing');
  };

  const canStop = () => {
    if (!keyBindingStore.isInputActive.value) {
      return false;
    }
    const { isJobRunning } = store;
    return isJobRunning.value;
  };

  commandRegistry.register({
    id: 'JobStart',
    label: 'Start / Resume Job',
    group: jobGroup,
    description: 'Start or resume the current G-code job',
    handler: async () => {
      try {
        const status = store.senderStatus.value;
        const isOnHold = status === 'hold' || status === 'door';

        if (isOnHold) {
          await api.controlGCodeJob('resume');
        } else if (store.serverState.jobLoaded?.filename) {
          await api.startGCodeJob(store.serverState.jobLoaded.filename);
        }
      } catch (error) {
        console.error('Failed to start/resume job:', error);
      }
    },
    isEnabled: canStartOrResume,
    requiresLongPress: true
  });

  commandRegistry.register({
    id: 'JobPause',
    label: 'Pause Job',
    group: jobGroup,
    description: 'Pause the running G-code job',
    handler: async () => {
      try {
        await api.controlGCodeJob('pause');
      } catch (error) {
        console.error('Failed to pause job:', error);
      }
    },
    isEnabled: canPause
  });

  commandRegistry.register({
    id: 'JobStop',
    label: 'Stop Job',
    group: jobGroup,
    description: 'Stop the running G-code job',
    handler: async () => {
      try {
        await api.stopGCodeJob();
      } catch (error) {
        console.error('Failed to stop job:', error);
      }
    },
    isEnabled: canStop
  });

  // Jog Step Controls - dispatch events that StepControl listens for
  commandRegistry.register({
    id: 'CycleSteps',
    label: 'Cycle Jog Steps',
    group: jogActionGroup,
    description: 'Cycle through jog step groups',
    handler: () => {
      window.dispatchEvent(new CustomEvent('jog-step-cycle'));
    },
    isEnabled: () => keyBindingStore.isInputActive.value
  });

  commandRegistry.register({
    id: 'SetStep0.1',
    label: 'Set Step Small',
    group: jogActionGroup,
    description: 'Set jog step to small group',
    handler: () => {
      window.dispatchEvent(new CustomEvent('jog-step-set', { detail: { category: 0 } }));
    },
    isEnabled: () => keyBindingStore.isInputActive.value
  });

  commandRegistry.register({
    id: 'SetStep1',
    label: 'Set Step Medium',
    group: jogActionGroup,
    description: 'Set jog step to medium group',
    handler: () => {
      window.dispatchEvent(new CustomEvent('jog-step-set', { detail: { category: 1 } }));
    },
    isEnabled: () => keyBindingStore.isInputActive.value
  });

  commandRegistry.register({
    id: 'SetStep10',
    label: 'Set Step Large',
    group: jogActionGroup,
    description: 'Set jog step to large group',
    handler: () => {
      window.dispatchEvent(new CustomEvent('jog-step-set', { detail: { category: 2 } }));
    },
    isEnabled: () => keyBindingStore.isInputActive.value
  });

  // Machine Control Actions
  const machineGroup = 'Machine';

  const canHome = () => {
    if (!keyBindingStore.isInputActive.value) {
      return false;
    }
    const { isConnected } = store;
    return isConnected.value;
  };

  commandRegistry.register({
    id: 'Home',
    label: 'Home Machine',
    group: machineGroup,
    description: 'Home the machine',
    handler: async () => {
      try {
        await api.sendCommand('$H');
      } catch (error) {
        console.error('Failed to home machine:', error);
      }
    },
    isEnabled: canHome,
    requiresLongPress: true
  });

  // Probe Actions
  const probeGroup = 'Probe';

  commandRegistry.register({
    id: 'StartProbe',
    label: 'Start Probe',
    group: probeGroup,
    description: 'Start probing (only when probe dialog is open)',
    handler: () => {
      window.dispatchEvent(new Event('probe-start-shortcut'));
    },
    isEnabled: () => keyBindingStore.isInputActive.value
  });

  coreActionsRegistered = true;
}
