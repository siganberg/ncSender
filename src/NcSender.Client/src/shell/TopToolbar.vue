<!--
  This file is part of ncSender.

  ncSender is free software: you can redistribute it and/or modify
  it under the terms of the GNU General Public License as published by
  the Free Software Foundation, either version 3 of the License, or
  (at your option) any later version.

  ncSender is distributed in the hope that it will be useful,
  but WITHOUT ANY WARRANTY; without even the implied warranty of
  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
  GNU General Public License for more details.

  You should have received a copy of the GNU General Public License
  along with ncSender. If not, see <https://www.gnu.org/licenses/>.
-->

<template>
  <div class="toolbar" :class="statusClass">
    <div class="toolbar__left">
      <img
        src="/assets/ncsender.svg"
        alt="ncSender Logo"
        class="logo-image logo-image--clickable"
        @click="showGamepadDebug = !showGamepadDebug"
        title="Toggle Gamepad Debug"
      />
      <div class="logo-container">
        <span
          class="logo"
          @mousedown="startKioskExitPress"
          @mouseup="cancelKioskExitPress"
          @mouseleave="cancelKioskExitPress"
          @touchstart.prevent="startKioskExitPress"
          @touchend="cancelKioskExitPress"
          @touchcancel="cancelKioskExitPress"
        >ncSender</span>
        <div class="version-row">
          <span
            class="version"
            :class="{ 'version--action': updateSupported }"
            @click="onVersionClick"
            :title="updateSupported ? 'Open update center' : 'Version information'"
          >
            v{{ appVersion }}
          </span>
          <!-- Just a tag that something is going on; the version and details
               are one click away in the update centre. -->
          <button
            v-if="shouldShowUpdateIndicator"
            class="update-tag"
            :class="{
              'update-tag--busy': isCheckingUpdates || isDownloadingUpdate,
              'update-tag--error': hasUpdateError
            }"
            @click="emit('show-update-dialog')"
            @contextmenu.prevent="copyUpdateStatus"
            :title="updateIndicatorTitle"
          >
            <span v-if="isCheckingUpdates || isDownloadingUpdate" class="spinner"></span>
            <template v-else-if="hasUpdateError">!</template>
            <svg v-else width="10" height="10" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path d="M12 5v14M5 12l7 7 7-7" />
            </svg>
          </button>
        </div>
      </div>
      <div class="workspace-selector">
        <label class="workspace-label" for="workspace-select">WS:</label>
        <select
          id="workspace-select"
          class="workspace-select"
          :value="workspace"
          @change="onWorkspaceChange($event)"
          :disabled="isWorkspaceDisabled"
        >
          <option v-for="ws in workspaces" :key="ws" :value="ws">{{ ws }}</option>
        </select>
      </div>
      <button
        class="machine-info-button"
        :class="{ 'pin-triggered': hasAnyPinTriggered }"
        @click="showMachineInfo = !showMachineInfo"
        @blur="handleMachineInfoBlur"
        title="Machine Information"
      >
        <span :class="['pin-led', 'pin-led--large', { 'pin-led--active': hasAnyPinTriggered }]"></span>
      </button>
      <div v-if="showMachineInfo" class="machine-info-tooltip">
        <div class="machine-info-header">
          <h3>Pins</h3>
        </div>
        <div class="machine-info-content">
          <div class="machine-info-section">
            <div class="pins-grid">
              <div class="pin-item">
                <span class="pin-name">X Limit</span>
                <span :class="['pin-led', { 'pin-led--active': getPinState('X') }]"></span>
              </div>
              <div class="pin-item">
                <span class="pin-name">Y Limit</span>
                <span :class="['pin-led', { 'pin-led--active': getPinState('Y') }]"></span>
              </div>
              <div class="pin-item">
                <span class="pin-name">Z Limit</span>
                <span :class="['pin-led', { 'pin-led--active': getPinState('Z') }]"></span>
              </div>
              <div class="pin-item">
                <span class="pin-name">A Limit</span>
                <span :class="['pin-led', { 'pin-led--active': getPinState('A') }]"></span>
              </div>
              <div class="pin-item">
                <span class="pin-name">Probe</span>
                <span :class="['pin-led', { 'pin-led--active': isProbeTriggered }]"></span>
              </div>
              <div class="pin-item">
                <span class="pin-name">TLS</span>
                <span :class="['pin-led', { 'pin-led--active': isTLSTriggered }]"></span>
              </div>
              <div class="pin-item">
                <span class="pin-name">Door</span>
                <span :class="['pin-led', { 'pin-led--active': getPinState('D') }]"></span>
              </div>
              <!-- Inputs of connected accessories (RapidChangeATC Air, Wireless I/O). -->
              <div v-for="pin in accessoryPins.list" :key="pin.key" class="pin-item">
                <span class="pin-name">{{ pin.label }}</span>
                <span :class="['pin-led', {
                  'pin-led--active': pin.triggered && !pin.plain,
                  'pin-led--on': pin.triggered && pin.plain,
                  'pin-led--clear': pin.known && !pin.triggered && pin.plain,
                  'pin-led--off': !pin.known
                }]"></span>
              </div>
            </div>
          </div>
        </div>
      </div>
      <!-- Pendant Button -->
      <button
        class="pendant-button"
        :class="{ 'pendant-button--connected': dongleConnected }"
        @click="$emit('show-bluetooth')"
        :title="dongleConnected ? 'ncSender Accessories — Wireless USB connected' : 'ncSender Accessories — Wireless USB not connected'"
      >
        <svg class="pendant-icon" width="28" height="28" viewBox="0 0 28 28" fill="none" xmlns="http://www.w3.org/2000/svg">
          <!-- Body - dark charcoal fill -->
          <rect x="5" y="1" width="18" height="26" rx="4" fill="#2d3748" stroke="#4a5568" stroke-width="1"/>
          <!-- LCD Display - cyan/teal glow -->
          <rect x="8" y="4" width="12" height="6" rx="1.5" fill="#0d9488" stroke="#14b8a6" stroke-width="0.5"/>
          <!-- Display lines - bright cyan -->
          <line x1="9.5" y1="6" x2="15" y2="6" stroke="#5eead4" stroke-width="1" stroke-linecap="round"/>
          <line x1="9.5" y1="8" x2="13" y2="8" stroke="#5eead4" stroke-width="1" stroke-linecap="round"/>
          <!-- MPG Rotary encoder wheel - metallic silver -->
          <circle cx="14" cy="18" r="5.5" fill="#718096" stroke="#a0aec0" stroke-width="1"/>
          <circle cx="14" cy="18" r="2.5" fill="#4a5568" stroke="#718096" stroke-width="0.5"/>
          <!-- Encoder notch indicator - bright marker -->
          <circle cx="14" cy="13.5" r="1" fill="#f59e0b"/>
          <!-- Side buttons - orange accent -->
          <rect x="6" y="11" width="2.5" height="2" rx="0.5" fill="#f59e0b"/>
          <rect x="19.5" y="11" width="2.5" height="2" rx="0.5" fill="#f59e0b"/>
        </svg>
      </button>
    </div>
    <div class="toolbar__center">
      <div class="machine-state">
        <span>{{ machineStateText }}</span>
      </div>
      <!-- Unlock button moved to alarm box in GCodeVisualizer -->
    </div>
    <div class="toolbar__actions">
      <!-- Metric / imperial, the same setting as Settings > General > Units.
           Tapping the other side asks for confirmation first. Not during a
           job: switching sends G20/G21 to the controller. -->
      <div class="unit-seg" :data-units="unitsPreference === 'imperial' ? 'imperial' : 'metric'" role="group" :aria-label="'Switch units (metric / imperial)'" :title="'Switch units (metric / imperial)'">
        <span class="unit-seg__thumb" aria-hidden="true"></span>
        <button
          class="unit-seg__btn"
          :aria-pressed="unitsPreference !== 'imperial'"
          :disabled="isJobRunning"
          @click="unitsPreference === 'imperial' && emit('set-units', 'metric')"
        >MM</button>
        <button
          class="unit-seg__btn"
          :aria-pressed="unitsPreference === 'imperial'"
          :disabled="isJobRunning"
          @click="unitsPreference !== 'imperial' && emit('set-units', 'imperial')"
        >IN</button>
      </div>
      <button class="theme-toggle" @click="$emit('toggle-theme')" title="Toggle theme">
        <svg class="theme-icon" width="32" height="32"><use href="#emoji-sun"></use></svg>
      </button>
      <button class="theme-toggle" @click="props.onShowSettings" title="Settings" :disabled="isJobRunning">
        <svg class="theme-icon" width="32" height="32"><use href="#emoji-gear"></use></svg>
      </button>
    </div>
  </div>

  <!-- Gamepad Debug Overlay -->
  <GamepadDebugOverlay :enabled="showGamepadDebug" @close="showGamepadDebug = false" />

</template>

<script setup lang="ts">
import { computed, ref } from 'vue';
import { accessoryPins, watchAccessoryPins } from '../lib/accessory-pins';
import { prefetchAccessories } from '../lib/accessories-cache';
import { getApiBaseUrl } from '../lib/api-base';
import { useAppStore } from '../composables/use-app-store';
import GamepadDebugOverlay from '../features/controls/GamepadDebugOverlay.vue';
import packageJson from '../../../package.json';

type TopToolbarUpdateState = {
  supported?: boolean;
  isAvailable?: boolean;
  isChecking?: boolean;
  isDownloading?: boolean;
  latestVersion?: string | null;
  downloadPercent?: number;
  statusMessage?: string | null;
  error?: string | null;
};

const store = useAppStore();
const { isJobRunning, isConnected, senderStatus: storeSenderStatus, unitsPreference, serverVersion } = store;

const appVersion = computed(() => serverVersion.value || packageJson.version);

const props = defineProps<{
  workspace: string;
  senderStatus?: string;
  onShowSettings: () => void;
  lastAlarmCode?: number | string;
  updateState?: TopToolbarUpdateState;
  pendantConnectionType?: 'wifi' | 'bluetooth' | null;
  dongleConnected?: boolean;
}>();

const emit = defineEmits<{
  (e: 'toggle-theme'): void;
  (e: 'unlock'): void;
  (e: 'change-workspace', value: string): void;
  (e: 'set-units', value: 'metric' | 'imperial'): void;
  (e: 'show-update-dialog'): void;
  (e: 'show-bluetooth'): void;
}>();

const isWorkspaceDisabled = computed(() => !isConnected.value || isJobRunning.value);

const workspaces = ['G54', 'G55', 'G56', 'G57', 'G58', 'G59'];

const onWorkspaceChange = (e: Event) => {
  const target = e.target as HTMLSelectElement | null;
  const value = (target?.value || '').toUpperCase();
  if (workspaces.includes(value)) {
    emit('change-workspace', value);
  }
};

const pendantConnectionType = computed(() => props.pendantConnectionType ?? null);
const dongleConnected = computed(() => props.dongleConnected ?? false);
const resolvedSenderStatus = computed(() => (props.senderStatus || storeSenderStatus.value || 'unknown').toLowerCase());

// Check if door is open via Pn pin state (even if status is idle)
const isDoorOpenViaPn = computed(() => {
  const pnString = store.status.Pn || '';
  return pnString.includes('D');
});

// Effective status that accounts for door detected via Pn
const effectiveSenderStatus = computed(() => {
  if (isDoorOpenViaPn.value && resolvedSenderStatus.value !== 'door') {
    return 'door';
  }
  return resolvedSenderStatus.value;
});

const statusClass = computed(() => {
  const map = {
    running: 'run',
    jogging: 'jog',
    homing: 'home',
    'tool-changing': 'tool'
  } as Record<string, string>;
  const status = effectiveSenderStatus.value;
  return `state--${map[status] ?? status ?? 'unknown'}`;
});

const isAlarmState = computed(() => {
  return (props.lastAlarmCode !== undefined && props.lastAlarmCode !== null) ||
         resolvedSenderStatus.value === 'alarm';
});

const machineStateText = computed(() => {
  switch (effectiveSenderStatus.value) {
    case 'setup-required': return 'Setup Required';
    case 'connecting': return 'Connecting...';
    case 'idle': return 'Idle';
    case 'homing-required': return 'Homing Required';
    case 'running': return 'Running';
    case 'jogging': return 'Jogging';
    case 'probing': return 'Probing';
    case 'tool-changing': return 'Tool Changing';
    case 'alarm': return 'Alarm';
    case 'hold': return 'Hold';
    case 'homing': return 'Homing';
    case 'door': return 'Door Open';
    case 'check': return 'Check';
    case 'sleep': return 'Sleep';
    default: return 'Connected';
  }
});

// Machine info tooltip state
const showMachineInfo = ref(false);

const getPinState = (pinKey: string): boolean => {
  // Parse from Pn string (e.g., "XYZP" means X, Y, Z, and P are active)
  const pnString = store.status.Pn || '';
  return pnString.includes(pinKey);
};

// The controller's pins, and the accessories' own inputs listed with them.
const hasAnyPinTriggered = computed(() => {
  const pnString = store.status.Pn || '';
  return pnString.length > 0 || accessoryPins.list.some((pin) => pin.triggered && !pin.plain);
});

// Probe pin state: Pn:P (server normalizes across protocols)
const isProbeTriggered = computed(() => {
  const pnString = store.status.Pn || '';
  return pnString.includes('P');
});

// TLS pin state: Pn:T (server normalizes grblHAL P:1 → Pn:T)
watchAccessoryPins();
prefetchAccessories(getApiBaseUrl());

const isTLSTriggered = computed(() => {
  const pnString = store.status.Pn || '';
  return pnString.includes('T');
});

const handleMachineInfoBlur = (event: FocusEvent) => {
  // Close tooltip when clicking outside
  const relatedTarget = event.relatedTarget as HTMLElement;
  if (!relatedTarget || !relatedTarget.closest('.machine-info-tooltip')) {
    setTimeout(() => {
      showMachineInfo.value = false;
    }, 150);
  }
};

const updateState = computed(() => props.updateState);
const updateSupported = computed(() => Boolean(updateState.value?.supported));
const hasUpdateAvailable = computed(() => Boolean(updateState.value?.supported && updateState.value?.isAvailable));
const isCheckingUpdates = computed(() => Boolean(updateState.value?.supported && updateState.value?.isChecking));
const isDownloadingUpdate = computed(() => Boolean(updateState.value?.supported && updateState.value?.isDownloading));
const hasUpdateError = computed(() => Boolean(updateState.value?.supported && updateState.value?.error));
const shouldShowUpdateIndicator = computed(() => hasUpdateAvailable.value || isCheckingUpdates.value || isDownloadingUpdate.value || hasUpdateError.value);
const updateVersionLabel = computed(() => updateState.value?.latestVersion || '');
const downloadPercentText = computed(() => {
  const percentRaw = updateState.value?.downloadPercent ?? 0;
  const percent = Math.max(0, Math.min(100, percentRaw));
  return `${Math.round(percent)}%`;
});
const updateIndicatorLabel = computed(() => {
  if (isDownloadingUpdate.value) {
    return `Downloading ${downloadPercentText.value}`;
  }
  if (hasUpdateAvailable.value) {
    return updateVersionLabel.value ? `Update v${updateVersionLabel.value}` : 'Update available';
  }
  if (isCheckingUpdates.value) {
    return 'Checking…';
  }
  if (hasUpdateError.value) {
    return 'Update issue';
  }
  return updateState.value?.statusMessage || 'Updates';
});
const updateIndicatorTitle = computed(() => {
  if (updateState.value?.error) {
    return updateState.value.error;
  }
  if (updateState.value?.statusMessage) {
    return updateState.value.statusMessage;
  }
  if (hasUpdateAvailable.value && updateVersionLabel.value) {
    return `New version ${updateVersionLabel.value} available`;
  }
  if (isDownloadingUpdate.value) {
    return `Downloading update (${downloadPercentText.value})`;
  }
  return 'Update status';
});

const updateStatusCopied = ref(false);
let updateStatusCopyTimer: ReturnType<typeof setTimeout> | null = null;

const showGamepadDebug = ref(false);

// Kiosk exit long-press (5 seconds)
const KIOSK_EXIT_HOLD_MS = 5000;
let kioskExitTimer: ReturnType<typeof setTimeout> | null = null;

const startKioskExitPress = () => {
  if (kioskExitTimer) return;
  kioskExitTimer = setTimeout(() => {
    kioskExitTimer = null;
    // Check if running in Electron with ncSender API
    const ncSenderApi = (window as any).ncSender;
    if (ncSenderApi?.app?.quit) {
      ncSenderApi.app.quit();
    }
  }, KIOSK_EXIT_HOLD_MS);
};

const cancelKioskExitPress = () => {
  if (kioskExitTimer) {
    clearTimeout(kioskExitTimer);
    kioskExitTimer = null;
  }
};

const copyUpdateStatus = async (event: MouseEvent) => {
  event.preventDefault();
  event.stopPropagation();
  const text = updateIndicatorTitle.value || updateIndicatorLabel.value;
  if (!text) {
    return;
  }
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      updateStatusCopied.value = true;
      if (updateStatusCopyTimer) {
        clearTimeout(updateStatusCopyTimer);
      }
      updateStatusCopyTimer = setTimeout(() => {
        updateStatusCopied.value = false;
        updateStatusCopyTimer = null;
      }, 1600);
    } else {
      window.prompt('Copy update status', text);
    }
  } catch (error) {
    console.error('Failed to copy update status:', error);
    window.prompt('Copy update status', text);
  }
};

const onVersionClick = () => {
  if (updateSupported.value) {
    emit('show-update-dialog');
  }
};


</script>

<style scoped>
.toolbar {
  background: var(--color-surface);
  border-radius: var(--radius-medium);
  box-shadow: var(--shadow-elevated);
  padding: var(--gap-sm) var(--gap-md);
  display: flex;
  align-items: center;
  position: relative;
  gap: var(--gap-sm);
  border: 1px solid transparent;
  transition: border-color 0.3s ease, box-shadow 0.3s ease;
}

.toolbar__center {
  position: absolute;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 12px;
}

.toolbar__left {
  display: flex;
  align-items: center;
  gap: var(--gap-xs);
  flex: 1;
}

.logo-image {
  width: 40px;
  height: 40px;
  flex-shrink: 0;
  object-fit: contain;
  background: rgba(255, 255, 255, 0.9);
  border-radius: var(--radius-small);
  padding: 4px;
}

.logo-image--clickable {
  cursor: pointer;
  transition: transform 0.15s ease, opacity 0.15s ease;
}

.logo-image--clickable:hover {
  transform: scale(1.05);
  opacity: 0.9;
}

.logo-container {
  display: flex;
  flex-direction: column;
  gap: 0;
  line-height: 1.1;
}

.logo {
  font-weight: 700;
  font-size: 1.25rem;
  cursor: default;
  user-select: none;
  position: relative;
}

.version {
  font-size: 0.75rem;
  color: var(--color-text-secondary);
  font-weight: 500;
  opacity: 0.6;
  text-align: left;
}

.version--action {
  cursor: pointer;
  text-decoration: underline dotted transparent;
  transition: opacity 0.2s ease, text-decoration-color 0.2s ease;
}

.version--action:hover {
  opacity: 1;
  text-decoration-color: currentColor;
}

.machine-info-button {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  min-width: 40px;
  flex-shrink: 0;
  background: transparent;
  border: none;
  border-radius: var(--radius-small);
  cursor: pointer;
  transition: all 0.2s ease;
  margin-left: 0;
  padding: 0;
}

.machine-info-button:hover {
  background: var(--color-surface);
  color: var(--color-text-primary);
  border-color: var(--color-primary);
}

.machine-info-tooltip {
  position: absolute;
  top: calc(100% + 8px);
  left: 0;
  min-width: 280px;
  max-width: 400px;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-medium);
  box-shadow: var(--shadow-elevated);
  z-index: 1000;
  animation: fadeIn 0.15s ease;
}

@keyframes fadeIn {
  from {
    opacity: 0;
    transform: translateY(-4px);
  }
  to {
    opacity: 1;
    transform: translateY(0);
  }
}

.machine-info-header {
  padding: var(--gap-md);
  border-bottom: 1px solid var(--color-border);
}

.machine-info-header h3 {
  margin: 0;
  font-size: 1rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.machine-info-content {
  padding: 15px;
}

.machine-info-section h4 {
  margin: 0 0 var(--gap-sm) 0;
  font-size: 0.85rem;
  font-weight: 600;
  color: var(--color-text-secondary);
  text-transform: uppercase;
  letter-spacing: 0.05em;
}

.pins-grid {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.pin-item {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: var(--gap-sm);
  background: var(--color-surface-muted);
  border-radius: var(--radius-small);
}

.pin-name {
  font-size: 0.9rem;
  font-weight: 500;
  color: var(--color-text-primary);
  font-family: monospace;
}

.pin-led-icon {
  flex-shrink: 0;
}

/* Glowing LED indicator */
.pin-led {
  width: 14px;
  height: 14px;
  border-radius: 50%;
  flex-shrink: 0;
  background: #28a745;
  box-shadow: 0 0 8px rgba(40, 167, 69, 0.8), 0 0 16px rgba(40, 167, 69, 0.4);
}

/* An accessory that is asleep or out of range: no state to show. */
.pin-led--off {
  background: var(--color-border);
  box-shadow: none;
}

/* An input where on is as normal as off. */
.pin-led--on {
  background: var(--color-accent);
  box-shadow: 0 0 8px color-mix(in srgb, var(--color-accent) 70%, transparent);
}
.pin-led--clear {
  box-sizing: border-box;
  background: transparent;
  border: 2px solid color-mix(in srgb, var(--color-text-secondary) 60%, transparent);
  box-shadow: none;
}

.pin-led--large {
  width: 18px;
  height: 18px;
}

.pin-led--active {
  background: #dc3545;
  box-shadow: 0 0 10px rgba(220, 53, 69, 0.9), 0 0 20px rgba(220, 53, 69, 0.5);
  animation: led-pulse-red 1.5s ease-in-out infinite;
}

@keyframes led-pulse-red {
  0%, 100% {
    box-shadow: 0 0 10px rgba(220, 53, 69, 0.9), 0 0 20px rgba(220, 53, 69, 0.5);
  }
  50% {
    box-shadow: 0 0 14px rgba(220, 53, 69, 1), 0 0 28px rgba(220, 53, 69, 0.7);
  }
}

.empty-state {
  padding: var(--gap-md);
  text-align: center;
  color: var(--color-text-secondary);
  font-size: 0.9rem;
}

.workspace-selector {
  display: flex;
  align-items: center;
  gap: 8px;
  background: var(--color-surface-muted);
  border-radius: var(--radius-small);
  padding: 4px 8px;
  height: 40px;
}

.workspace-label {
  color: var(--color-text-secondary);
  font-size: 0.9rem;
}

.workspace-select {
  background: var(--color-surface);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  padding: 4px 8px;
  font-size: 0.95rem;
}


.unit-seg {
  position: relative;
  display: inline-grid;
  grid-template-columns: 1fr 1fr;
  height: 40px;
  padding: 2px;
  border: 1px solid var(--color-border-strong, rgba(127, 127, 127, 0.35));
  border-radius: var(--radius-small);
  background: var(--color-surface-muted);
  box-shadow: inset 0 1px 3px rgba(0, 0, 0, 0.35);
  isolation: isolate;
}

/* The accent block that slides to the active unit. */
.unit-seg__thumb {
  position: absolute;
  z-index: 0;
  top: 2px;
  bottom: 2px;
  left: 2px;
  width: calc(50% - 2px);
  border-radius: calc(var(--radius-small) - 2px);
  background: var(--color-accent);
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.35);
  transition: transform 0.25s cubic-bezier(0.3, 0.7, 0.3, 1);
}

.unit-seg[data-units="imperial"] .unit-seg__thumb {
  transform: translateX(100%);
}

.unit-seg__btn {
  position: relative;
  z-index: 1;
  min-width: 40px;
  padding: 0 12px;
  border: none;
  background: transparent;
  color: var(--color-text-secondary);
  font: inherit;
  font-size: 0.8rem;
  font-weight: 700;
  letter-spacing: 0.05em;
  cursor: pointer;
  transition: color 0.25s ease;
}

.unit-seg__btn:hover:not(:disabled):not([aria-pressed="true"]) {
  color: var(--color-text-primary);
}

.unit-seg__btn[aria-pressed="true"] {
  color: #fff;
  cursor: default;
}

.unit-seg__btn:disabled {
  cursor: default;
  opacity: 0.6;
}

@media (prefers-reduced-motion: reduce) {
  .unit-seg__thumb,
  .unit-seg__btn {
    transition: none;
  }
}

.toolbar__actions {
  display: flex;
  align-items: center;
  gap: var(--gap-xs);
  flex: 1;
  justify-content: flex-end;
}

.version-row {
  display: flex;
  align-items: center;
  gap: 6px;
}

.update-tag {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 15px;
  height: 15px;
  padding: 0;
  border: none;
  border-radius: 50%;
  background: var(--color-accent);
  color: #fff;
  font-size: 0.6rem;
  font-weight: 800;
  line-height: 1;
  cursor: pointer;
  animation: updateTagPulse 2.4s ease-in-out infinite;
}

.update-tag--busy {
  background: transparent;
  animation: none;
}

.update-tag--error {
  background: #ff7a7a;
}

.update-tag .spinner {
  width: 10px;
  height: 10px;
}

@keyframes updateTagPulse {
  0%, 100% { opacity: 1; }
  50% { opacity: 0.55; }
}

button {
  border: none;
  border-radius: var(--radius-small);
  padding: 10px 18px;
  font-size: 0.95rem;
  cursor: pointer;
  transition: transform 0.15s ease, box-shadow 0.15s ease, background 0.15s ease;
}

button:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

button.primary {
  color: #fff;
  background: var(--gradient-accent);
  box-shadow: 0 8px 16px -12px rgba(26, 188, 156, 0.7);
}

button.ghost {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
}

button.danger {
  background: linear-gradient(135deg, #ff6b6b, rgba(255, 107, 107, 0.3));
  color: #fff;
}

.divider {
  width: 1px;
  height: 24px;
  background: var(--color-border);
  margin: 0 var(--gap-xs);
}

/* Machine state indicator */
.machine-state {
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 30px;
  font-weight: 600;
  color: white;
  text-shadow: 0 1px 2px rgba(0, 0, 0, 0.3);
  text-align: center;
  transition: text-shadow 0.3s ease;
}

/* Unlock icon button */
.unlock-icon-button {
  background: #dc3545;
  color: white;
  border: 2px solid #b84444;
  border-radius: var(--radius-small);
  padding: 8px 16px;
  cursor: pointer;
  transition: transform 0.15s ease, border-color 0.15s ease, background 0.15s ease;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  font-weight: 600;
}

.unlock-icon-button:hover {
  transform: translateY(-2px);
  border-color: #d85555;
  background: #ff4444;
}

.toolbar.state--idle .machine-state {
  color: var(--color-text-primary);
  text-shadow: none;
}

.toolbar.state--offline .machine-state {
  color: #6c757d;
  text-shadow: none;
}

.toolbar.state--run .machine-state {
  color: #28a745;
  text-shadow: none;
}

.toolbar.state--hold .machine-state {
  color: #ffc107;
  text-shadow: none;
}

.toolbar.state--jog .machine-state {
  color: #28a745;
  text-shadow: none;
}

.toolbar.state--probing .machine-state {
  color: #1abc9c;
  text-shadow: none;
}

.toolbar.state--alarm .machine-state {
  color: #dc3545;
  text-shadow: none;
}

.toolbar.state--door .machine-state {
  color: #fd7e14;
  text-shadow: none;
}

.toolbar.state--check .machine-state {
  color: #20c997;
  text-shadow: none;
}

.toolbar.state--home .machine-state {
  color: #007bff;
  text-shadow: none;
}

.toolbar.state--sleep .machine-state {
  color: #6c757d;
  text-shadow: none;
}

.toolbar.state--tool .machine-state {
  color: #c912a8;
  text-shadow: none;
}

.toolbar.state--setup-required .machine-state {
  color: #6c757d;
  text-shadow: none;
}

.toolbar.state--unknown .machine-state {
  color: #6c757d;
  text-shadow: none;
}

.toolbar.state--offline {
  border-color: #6c757d;
  box-shadow: var(--shadow-elevated), 0 0 15px rgba(108, 117, 125, 0.5);
}

.toolbar.state--connecting {
  border-color: var(--color-accent);
  box-shadow: var(--shadow-elevated), 0 0 14px rgba(26, 188, 156, 0.85);
}

.toolbar.state--idle {
  border-color: rgba(255, 255, 255, 0.3);
  box-shadow: var(--shadow-elevated), 0 0 15px rgba(255, 255, 255, 0.4);
}

.toolbar.state--run {
  border-color: #28a745;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(40, 167, 69, 0.6);
}

.toolbar.state--hold {
  border-color: #ffc107;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(255, 193, 7, 0.6);
}

.toolbar.state--jog {
  border-color: #28a745;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(40, 167, 69, 0.6);
}

.toolbar.state--probing {
  border-color: #1abc9c;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(26, 188, 156, 0.6);
}

.toolbar.state--alarm {
  border-color: #dc3545;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(220, 53, 69, 0.6);
}

.toolbar.state--door {
  border-color: #fd7e14;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(253, 126, 20, 0.6);
}

.toolbar.state--check {
  border-color: #20c997;
  box-shadow: var(--shadow-elevated), 0 0 15px rgba(32, 201, 151, 0.5);
}

.toolbar.state--home {
  border-color: #007bff;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(0, 123, 255, 0.6);
}

.toolbar.state--homing-required {
  border-color: var(--color-accent);
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(26, 188, 156, 0.6);
}

.toolbar.state--homing-required .machine-state {
  color: var(--color-accent);
  text-shadow: none;
}

.toolbar.state--sleep {
  border-color: #6c757d;
  box-shadow: var(--shadow-elevated), 0 0 15px rgba(108, 117, 125, 0.5);
}

.toolbar.state--tool {
  border-color: #c912a8;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(201, 18, 168, 0.6);
}

.toolbar.state--setup-required {
  border-color: #6c757d;
  box-shadow: var(--shadow-elevated), 0 0 20px rgba(108, 117, 125, 0.5);
}

.toolbar.state--unknown {
  border-color: #6c757d;
  box-shadow: var(--shadow-elevated), 0 0 15px rgba(108, 117, 125, 0.5);
}

/* Subtle pulsing for the Connecting... text */
.toolbar.state--connecting .machine-state {
  color: var(--color-accent);
  text-shadow: none;
  animation: pulse-text-teal 1.2s ease-in-out infinite;
}

@keyframes pulse-text-teal {
  0%, 100% { opacity: 0.8; }
  50% { opacity: 1; }
}

/* State glow. Animating box-shadow repainted the full-width toolbar
   on every frame (measured 170 paints/s on the kiosk during a job). The
   glow now lives on a pseudo-element with a fixed shadow, and only its
   opacity pulses — that runs on the compositor with no repaint. */
.toolbar::after {
  content: '';
  position: absolute;
  inset: -1px;
  border-radius: inherit;
  pointer-events: none;
  opacity: 0;
  will-change: opacity;
}
.toolbar.state--run::after,
.toolbar.state--jog::after        { box-shadow: 0 0 30px rgba(40, 167, 69, 0.9); animation: pulse-glow 2.5s infinite; }
.toolbar.state--hold::after       { box-shadow: 0 0 30px rgba(255, 193, 7, 0.9); animation: pulse-glow 2.5s infinite; }
.toolbar.state--probing::after    { box-shadow: 0 0 30px rgba(26, 188, 156, 0.9); animation: pulse-glow 2.5s infinite; }
.toolbar.state--alarm::after      { box-shadow: 0 0 30px rgba(220, 53, 69, 0.9); animation: pulse-glow 1s infinite; }
.toolbar.state--door::after       { box-shadow: 0 0 30px rgba(253, 126, 20, 0.9); animation: pulse-glow 2.5s infinite; }
.toolbar.state--home::after       { box-shadow: 0 0 30px rgba(0, 123, 255, 0.9); animation: pulse-glow 2.5s infinite; }
.toolbar.state--tool::after       { box-shadow: 0 0 30px rgba(201, 18, 168, 0.9); animation: pulse-glow 2.5s infinite; }
.toolbar.state--connecting::after { box-shadow: 0 0 30px rgba(26, 188, 156, 0.9); animation: pulse-glow-slow 1.6s ease-in-out infinite; }
.toolbar.state--homing-required::after { box-shadow: 0 0 30px rgba(26, 188, 156, 0.9); animation: pulse-glow-slow 2s ease-in-out infinite; }
@keyframes pulse-glow {
  0%, 50%, 100% { opacity: 0; }
  25%, 75% { opacity: 1; }
}
@keyframes pulse-glow-slow {
  0%, 100% { opacity: 0; }
  50% { opacity: 1; }
}

/* Theme toggle button */
.theme-toggle {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  padding: 4px 12px;
  cursor: pointer;
  transition: all 0.15s ease;
  display: flex;
  align-items: center;
  justify-content: center;
}

.theme-toggle:hover {
  background: var(--color-surface);
  transform: translateY(-1px);
}

.theme-icon {
  font-size: 1.1rem;
}

/* Pendant button */
.pendant-button {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  min-width: 40px;
  flex-shrink: 0;
  background: transparent;
  border: none;
  border-radius: var(--radius-small);
  cursor: pointer;
  padding: 4px;
  opacity: 0.6;
  transition: all 0.2s ease;
  margin-left: -8px;
}

.pendant-button .pendant-icon {
  filter: grayscale(1) drop-shadow(0 1px 2px rgba(0,0,0,0.2));
  transition: filter 0.2s ease;
}

.pendant-button:hover {
  background: var(--color-surface);
  opacity: 0.8;
}

.pendant-button--connected {
  opacity: 1;
}

.pendant-button--connected .pendant-icon {
  filter: drop-shadow(0 1px 3px rgba(0,0,0,0.3));
}

.pendant-button--connected:hover {
  filter: brightness(1.1);
}

.pendant-icon {
  flex-shrink: 0;
}

@media (max-width: 959px) {
  .toolbar {
    flex-direction: column;
    align-items: stretch;
    gap: var(--gap-md);
  }

  .toolbar__center {
    position: static;
    transform: none;
    left: auto;
    order: 1;
  }

  .toolbar__left {
    order: 2;
    flex-wrap: wrap;
    gap: var(--gap-xs);
    justify-content: center;
    flex: none;
  }

  .toolbar__actions {
    order: 3;
    flex-wrap: wrap;
    justify-content: center;
    flex: none;
  }

  .machine-state {
    font-size: 1.1rem;
    padding: 10px 20px;
    min-width: 100px;
  }
}
</style>
