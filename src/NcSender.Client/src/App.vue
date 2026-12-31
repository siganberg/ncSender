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
  <!-- Remote Control Gate (shown when a remote client has no control).
       The "Connecting to server..." spinner has been removed — for the
       kiosk / local Electron path hasFullControl resolves to true
       immediately, and remote browsers still fall through here once
       the WebSocket handshake completes. During the brief pre-handshake
       window nothing renders so the ground color is the Electron
       BrowserWindow background rather than a spinner card. -->
  <RemoteControlGate
    v-if="remoteStateInitialized && !hasFullControl"
    :mobile="isMobileView"
    @open-file-manager="showGateFileManager = true"
  />

  <!-- File Manager Dialog (accessible from Remote Control Gate) -->
  <FileManagerDialog
    v-if="remoteStateInitialized && !hasFullControl"
    :show="showGateFileManager"
    :loading-disabled="true"
    @close="showGateFileManager = false"
  />

  <!-- Mobile View -->
  <MobileView
    v-else-if="isMobileView"
    :status="{ ...status, connected: isConnected }"
    :jog-config="jogConfig"
    @update:stepSize="jogConfig.stepSize = $event"
    @update:feedRate="jogConfig.feedRate = $event"
  />

  <!-- Desktop View -->
  <AppShell v-else>
    <template #top-toolbar>
      <TopToolbar

        :sender-status="currentSenderStatus"
        :last-alarm-code="lastAlarmCode"
        :update-state="updateState"
        :pendant-connection-type="pendantConnectionType"
        :dongle-connected="dongleConnected"
        :workspace="workspace"
        @toggle-theme="toggleTheme"
        @unlock="handleUnlock"
        @change-workspace="handleWorkspaceChange"
        @set-units="setUnits"
        @show-update-dialog="openUpdateDialog"
        @show-bluetooth="showWirelessDialog = true"
        :on-show-settings="openSettings"
      />
    </template>

    <template #main>
      <GCodeVisualizer
        :view="viewport"
        :theme="theme"
        :sender-status="currentSenderStatus"
        :machine-state="serverState.machineState"
        :job-loaded="serverState.jobLoaded"
        :work-coords="status.workCoords"
        :machine-coords="status.machineCoords"
        :work-offset="status.wco"

        :grid-size-x="gridSizeX"
        :grid-size-y="gridSizeY"
        :z-max-travel="zMaxTravel"
        :machine-orientation="machineOrientation"
        :spindle-rpm-target="status.spindleRpmTarget"
        :spindle-rpm-actual="status.spindleRpmActual"
        :current-tool="status.tool"
        :tool-length-set="status.toolLengthSet"
        :alarm-message="alarmMessage"
        :alarm-code="lastAlarmCode"
        :alarm-from-startup="alarmFromStartup"
        @change-view="viewport = $event"
      />
      <RightPanel
        :status="{ ...status, connected: isConnected }"
        :console-lines="consoleLines"
        :jog-config="jogConfig"
        :job-loaded="serverState.jobLoaded"
        :grid-size-x="gridSizeX"
        :grid-size-y="gridSizeY"
        :z-max-travel="zMaxTravel"
        :machine-orientation="machineOrientation"
        :sender-status="currentSenderStatus"
        @update:jog-step="jogConfig.stepSize = $event"
        @update:jog-feed-rate="jogConfig.feedRate = $event"
        @clear-console="clearConsole"
      />
    </template>

    <!-- Utility bar hidden for now -->
    <!-- <template #utility-bar>
      <UtilityBar
        :connected="status.connected"
        :theme="theme"
        @toggle-theme="toggleTheme"
      />
    </template> -->
  </AppShell>

  <!-- Dialogs (hidden in mobile view) -->
  <template v-if="!isMobileView">
    <!-- Dialog moved outside AppShell to avoid overflow clipping -->
    <Dialog v-if="showSettings" @close="closeSettings" :show-header="false" size="medium">
    <div class="settings-container">
      <div class="tabs">
        <div class="sidebar-header">
          <span class="sidebar-header__eyebrow">ncSender</span>
          <span class="sidebar-header__title">Settings</span>
        </div>
        <div class="sidebar-nav">
          <button
            v-for="tab in settingsTabs"
            :key="tab.id"
            class="tab-button"
            :class="{ active: activeTab === tab.id }"
            @click="activeTab = tab.id"
          >
            <span class="tab-icon" v-html="tab.icon"></span>
            <span class="tab-label">{{ tab.label }}</span>
            <span v-if="activeTab === tab.id" class="tab-caret" aria-hidden="true"></span>
          </button>
        </div>
        <div class="sidebar-footer">
          <button class="sidebar-close" @click="closeSettings">Close</button>
        </div>
      </div>

      <div class="tab-content">
        <!-- General Tab -->
        <div v-if="activeTab === 'general'" class="tab-panel tab-panel--general">
          <div class="settings-section">
            <h3 class="section-title">CNC Connection Setup</h3>
            <ConnectionSetup />
          </div>

          <div class="settings-section" :class="{ 'settings-section--disabled': !canControlRemoteAccess }">
            <h3 class="section-title">Remote Control Settings</h3>
            <div v-if="!canControlRemoteAccess" class="settings-disabled-overlay">
              <div class="settings-disabled-message">
                Remote control settings can only be changed from the host machine.
              </div>
            </div>
            <div class="setting-item setting-item--with-note">
              <div class="setting-item-content">
                <label class="setting-label">Remote Control Port</label>
                <div class="settings-note">
                  Note: Port changes require restarting the application to take effect.
                </div>
                <div
                  v-if="serverPortStatus"
                  class="settings-note"
                  :class="serverPortStatus.kind === 'error' ? 'settings-note--error' : 'settings-note--success'"
                  role="status"
                >
                  {{ serverPortStatus.text }}
                </div>
              </div>
              <input
                type="number"
                class="setting-input setting-input--right"
                v-model="connectionSettings.serverPort"
                :disabled="!canControlRemoteAccess"
                min="1024"
                max="65535"
                @blur="commitServerPort"
                @keydown.enter.prevent="($event.target as HTMLInputElement).blur()"
              >
            </div>
            <div class="setting-item setting-item--with-note">
              <div class="setting-item-content">
                <label class="setting-label">Allow Remote Control</label>
                <div class="settings-note">
                  When enabled, remote browser clients can control the machine. When disabled, they can only manage files.
                </div>
              </div>
              <ToggleSwitch :model-value="connectionSettings.remoteControlEnabled" :disabled="!canControlRemoteAccess" @update:model-value="toggleRemoteControl" />
            </div>
          </div>

          <div class="settings-section">
            <h3 class="section-title">Application Settings</h3>
            <div class="settings-group">
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Park on Pause</label>
                  <div class="settings-note">
                    Note: Ensure that the parking parameters ($41, $42, $56, $57, $58, $59) are properly configured as part of your setup.
                  </div>
                </div>
                <ToggleSwitch v-model="useDoorAsPause" />
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Tips &amp; Tricks at Startup</label>
                  <div class="settings-note">
                    Show a tip each time ncSender starts.
                    <button type="button" class="settings-link" @click="openTips">Show tips now</button>
                  </div>
                </div>
                <ToggleSwitch v-model="tipsOnStartup" />
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Units</label>
                  <div class="settings-note">
                    Choose between Metric (mm) and Imperial (inches) for coordinates, distances, and feed rates.
                  </div>
                </div>
                <div class="units-toggle">
                  <button :class="['units-button', { active: unitsPreference === 'metric' }]" @click="setUnits('metric')">Metric (mm)</button>
                  <button :class="['units-button', { active: unitsPreference === 'imperial' }]" @click="setUnits('imperial')">Imperial (in)</button>
                </div>
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Machine Home Location</label>
                  <div class="settings-note">
                    Specify where your machine's physical home position (0,0) is located on the machine table.
                  </div>
                </div>
                <select class="setting-select" v-model="homeLocation" @change="saveHomeLocation">
                  <option value="back-left">Back-Left (Default)</option>
                  <option value="back-right">Back-Right</option>
                  <option value="front-left">Front-Left</option>
                  <option value="front-right">Front-Right</option>
                </select>
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Safe Z Height</label>
                  <div class="settings-note">
                    Machine-coordinate Z position used for safe height moves (e.g. before tracing, go-to-zero, move spindle). Decrease if your machine triggers limits at Z0. Allowed range: {{ safeZMin }} to 0 {{ unitsPreference === 'imperial' ? 'in' : 'mm' }}.
                  </div>
                </div>
                <div class="setting-input-with-unit">
                  <UnitInput :unit="unitsPreference === 'imperial' ? 'in' : 'mm'" class="setting-input" v-model="safeZHeight" @change="saveSafeZHeight" />
                  <span class="setting-unit">{{ unitsPreference === 'imperial' ? 'in' : 'mm' }}</span>
                </div>
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Enable Browser Debug Logging</label>
                  <div class="settings-note">
                    Enables console logging for debugging. Useful for troubleshooting issues.
                  </div>
                </div>
                <ToggleSwitch v-model="consoleSettings.debugLogging" />
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Stop Deceleration Fallback</label>
                  <div class="settings-note">
                    Stopping a job waits for the machine to finish decelerating before Soft Reset. This delay is only used if the controller isn't reporting status (minimum 1s).
                  </div>
                </div>
                <select class="setting-select" v-model="pauseBeforeStop" @change="savePauseBeforeStop">
                  <option :value="0">None (Immediate)</option>
                  <option :value="250">Short (250ms)</option>
                  <option :value="500">Medium (500ms)</option>
                  <option :value="1000">Long (1s)</option>
                  <option :value="2000">Extra Long (2s)</option>
                </select>
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Work Offset After Reset</label>
                  <div class="settings-note">
                    A Stop or a program's end (M30) puts the controller back in G54. When you were in G55 to G59: ask whether to switch back, always switch back (shown in the console), or stay in G54 without asking.
                  </div>
                </div>
                <select class="setting-select" v-model="workOffsetAfterReset" @change="saveWorkOffsetAfterReset">
                  <option value="ask">Ask</option>
                  <option value="switch">Always switch back</option>
                  <option value="stay">Always stay in G54</option>
                </select>
              </div>
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">Status Polling Interval</label>
                  <div class="settings-note">
                    How often the app queries the CNC controller for status updates. Faster polling gives smoother position updates but uses more bandwidth.
                  </div>
                </div>
                <select class="setting-select" v-model="pollingInterval" @change="savePollingInterval">
                  <option :value="50">Fast (50ms)</option>
                  <option :value="100">Normal (100ms)</option>
                  <option :value="150">Relaxed (150ms)</option>
                </select>
              </div>
              <div class="setting-item">
                <label class="setting-label">Accent / Gradient Color</label>
                <div class="color-controls">
                  <div class="color-picker-container">
                    <ColorPicker v-model="accentColor" @change="saveColors" />
                    <ColorPicker v-model="gradientColor" @change="saveColors" />
                  </div>
                  <button class="reset-colors-button" @click="resetColors">Reset</button>
                </div>
              </div>
              <div class="setting-item">
                <div class="setting-item-content">
                  <label class="setting-label">Visualizer Overlay Opacity</label>
                  <div class="settings-note">
                    How solid the buttons and panels over the toolpath are. Lower lets more of the toolpath show through.
                  </div>
                </div>
                <select class="setting-select" v-model="overlayOpacity" @change="saveOverlayOpacity">
                  <option v-for="v in [50, 60, 70, 80, 90, 100]" :key="v" :value="v">{{ v === 100 ? 'Solid (100%)' : `${v}%` }}</option>
                </select>
              </div>
            </div>
          </div>

          <div v-if="isKiosk" class="settings-section">
            <h3 class="section-title">Screen Orientation</h3>
            <div class="settings-note" style="margin-bottom: var(--gap-sm);">Rotate the host display for portrait or inverted mounting. This only affects the kiosk screen, not remote clients.</div>
            <div class="rotation-options">
              <button
                v-for="opt in [
                  { value: 'normal', label: 'Normal' },
                  { value: 'right', label: 'Right' },
                  { value: 'left', label: 'Left' },
                  { value: 'inverted', label: 'Inverted' }
                ]"
                :key="opt.value"
                :class="['rotation-card', { active: selectedRotation === opt.value }]"
                @click="selectedRotation = opt.value"
              >
                <svg class="rotation-icon" viewBox="0 0 48 48" fill="none" xmlns="http://www.w3.org/2000/svg">
                  <template v-if="opt.value === 'normal'">
                    <rect x="4" y="6" width="40" height="28" rx="2" stroke="currentColor" stroke-width="2" />
                    <line x1="24" y1="34" x2="24" y2="40" stroke="currentColor" stroke-width="2" />
                    <line x1="16" y1="40" x2="32" y2="40" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
                  </template>
                  <template v-if="opt.value === 'right'">
                    <rect x="10" y="4" width="28" height="40" rx="2" stroke="currentColor" stroke-width="2" />
                    <line x1="38" y1="24" x2="44" y2="24" stroke="currentColor" stroke-width="2" />
                    <line x1="44" y1="16" x2="44" y2="32" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
                  </template>
                  <template v-if="opt.value === 'left'">
                    <rect x="10" y="4" width="28" height="40" rx="2" stroke="currentColor" stroke-width="2" />
                    <line x1="10" y1="24" x2="4" y2="24" stroke="currentColor" stroke-width="2" />
                    <line x1="4" y1="16" x2="4" y2="32" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
                  </template>
                  <template v-if="opt.value === 'inverted'">
                    <rect x="4" y="14" width="40" height="28" rx="2" stroke="currentColor" stroke-width="2" />
                    <line x1="24" y1="14" x2="24" y2="8" stroke="currentColor" stroke-width="2" />
                    <line x1="16" y1="8" x2="32" y2="8" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
                  </template>
                </svg>
                <span class="rotation-label">{{ opt.label }}</span>
              </button>
            </div>
            <div class="rotation-actions">
              <button
                class="units-button active"
                :disabled="rotationApplying"
                @click="applyRotation"
              >
                {{ rotationApplying ? 'Applying...' : 'Apply' }}
              </button>
            </div>
            <div v-if="rotationStatus" class="settings-note" style="margin-top: var(--gap-xs);">
              {{ rotationStatus }}
            </div>
          </div>

        </div>

        <!-- Advanced Tab (Auxiliary I/O — moved out of General because it's
             a wiring-time setup, not a per-session toggle) -->
        <div v-if="activeTab === 'advanced'" class="tab-panel tab-panel--advanced">
          <div class="settings-section">
            <h3 class="section-title">Auxiliary I/O</h3>
            <div class="settings-group">
              <div class="setting-item">
                <label class="setting-label">TLS Source</label>
                <select class="setting-select" v-model.number="tlsIndex" @change="saveTlsIndex">
                  <option v-for="i in probeOptionCount" :key="i - 1" :value="i - 1">{{ i - 1 }}</option>
                </select>
              </div>
            </div>
            <div class="io-switches-table-container">
              <table class="io-switches-table">
                <colgroup>
                  <col class="col-enabled">
                  <col class="col-name">
                  <col class="col-output">
                  <col class="col-badges">
                  <col class="col-actions">
                </colgroup>
                <thead>
                  <tr>
                    <th>Enabled</th>
                    <th>Name</th>
                    <th>Output</th>
                    <th>Options</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-if="dustBoot.paired" class="aux-row--locked" title="Added for your paired AutoDustBoot. It can't be changed.">
                    <td><ToggleSwitch :modelValue="true" disabled /></td>
                    <td>{{ DUST_BOOT_NAME }}</td>
                    <td class="aux-command">
                      <span>Expand</span>
                      <span class="aux-command__off">Retract</span>
                    </td>
                    <td></td>
                    <td>
                      <span class="aux-lock" title="Added for your paired AutoDustBoot. It can't be changed.">
                        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                          <rect x="5" y="11" width="14" height="10" rx="2"></rect>
                          <path d="M8 11V7a4 4 0 0 1 8 0v4"></path>
                        </svg>
                      </span>
                    </td>
                  </tr>
                  <tr v-for="(output, index) in auxOutputs" :key="output.id">
                    <td>
                      <ToggleSwitch v-model="output.enabled" @update:modelValue="saveAuxOutputs" />
                    </td>
                    <td>{{ output.name }}</td>
                    <td class="aux-command">
                      <span>{{ auxCommandLabel(output.on) }}</span>
                      <span v-if="auxOffLabel(output.on)" class="aux-command__off">Off: {{ auxOffLabel(output.on) }}</span>
                    </td>
                    <td>
                      <span v-if="output.holdToActivate || output.quickSec" class="aux-badges">
                        <span v-if="output.holdToActivate" class="aux-badge">Hold</span>
                        <span v-if="output.quickSec" class="aux-badge">AutoOff</span>
                      </span>
                    </td>
                    <td>
                      <button class="switch-edit-btn" @click="startAuxEdit(index)" title="Edit">
                        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                          <path d="M11 4H4a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-7" />
                          <path d="M18.5 2.5a2.121 2.121 0 0 1 3 3L12 15l-4 1 1-4 9.5-9.5z" />
                        </svg>
                      </button>
                    </td>
                  </tr>
                </tbody>
              </table>
              <button class="aux-add-btn" @click="addAuxOutput">
                <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                  <line x1="12" y1="5" x2="12" y2="19"></line>
                  <line x1="5" y1="12" x2="19" y2="12"></line>
                </svg>
                Add Output
              </button>
            </div>
          </div>
        </div>

        <!-- Tool Changer Tab: how the tool changer is set up (moved out of the
             Tool Library, which is just the tools) and when the loaded tool is
             measured automatically. -->
        <div v-if="activeTab === 'toolChanger'" class="tab-panel tab-panel--tool-changer">
          <!-- Tool Numbering: what the T in M6 T5 names. Yours to choose even
               while a tool changer plugin owns the Setup rows below. -->
          <div class="settings-section">
            <h3 class="section-title">Tool Numbering</h3>
            <p class="section-description">What the T in a tool change (M6 T5) refers to. It decides which tool each button loads.</p>
            <div class="numbering-modes" role="radiogroup">
              <button type="button" role="radio" class="numbering-mode"
                :class="{ 'numbering-mode--active': toolNumbering !== 'toolId' }"
                :aria-checked="toolNumbering !== 'toolId'"
                @click="selectToolNumbering('slot')">
                <div class="numbering-mode__title">Slot (classic)</div>
                <p>M6 T5 loads the tool in slot 5. Each slot uses the tool you assigned to it in the Tool Library (its name and stored length), or a plain Tool 5 if none. Tools in no slot aren't used. The Manual button changes a tool outside the magazine by hand.</p>
              </button>
              <button type="button" role="radio" class="numbering-mode"
                :class="{ 'numbering-mode--active': toolNumbering === 'toolId' }"
                :aria-checked="toolNumbering === 'toolId'"
                @click="selectToolNumbering('toolId')">
                <div class="numbering-mode__title">Tool ID</div>
                <p>M6 T5 loads the tool with Tool ID 5 in the Tool Library, whichever slot it is in. A tool in no slot is changed by hand and gets its own button. Use this to keep the tool numbers from your CAM.</p>
              </button>
            </div>
            <p v-if="toolNumberingError" class="numbering-error" role="alert">{{ toolNumberingError }}</p>
          </div>

          <div class="settings-section">
            <h3 class="section-title">Setup</h3>
            <div v-if="toolSourceName" class="settings-note">
              Controls are disabled because they are currently controlled by Plugin: {{ toolSourceName }}
            </div>
            <div class="settings-group">
              <div class="setting-item">
                <label class="setting-label">Magazine Size</label>
                <MagazineSizeSelect
                  :tool-count="toolCount"
                  :disabled="toolCountDisabled"
                  :probe-slot="showProbeButton ? (probeToolNumber || 99) : null"
                  @update:tool-count="handleToolCountUpdate"
                />
              </div>
              <div class="setting-item">
                <label class="setting-label">TLS</label>
                <ToggleSwitch :model-value="showTLSButton" :disabled="toolCountDisabled" @update:model-value="handleShowTLSButtonUpdate" />
              </div>
              <div class="setting-item">
                <label class="setting-label">Probe</label>
                <ToggleSwitch :model-value="showProbeButton" :disabled="toolCountDisabled" @update:model-value="handleShowProbeButtonUpdate" />
              </div>
            </div>
          </div>

          <!-- Automatic measuring sends the plugin's $TLS, so it needs TLS on AND a
               tool changer plugin owning the tool settings (toolCountDisabled). -->
          <div v-if="showTLSButton && toolCountDisabled" class="settings-section">
            <h3 class="section-title">Tool Length Measuring</h3>
            <!-- Section description, not a setting: job start always measures an
                 unmeasured tool (the safety net); the toggle below adds homing. -->
            <p class="section-description">After the machine is powered on, the tool in the spindle needs to be measured once before it cuts. If you haven't done it, ncSender measures it for you when you start a job. Turn on the option below to have it measured right after homing instead.</p>
            <div class="settings-group">
              <div class="setting-item setting-item--with-note">
                <div class="setting-item-content">
                  <label class="setting-label">TLS after homing</label>
                  <div class="settings-note">After homing, the gantry moves to the tool setter on its own to measure the tool. Keep your hands clear of the machine.</div>
                </div>
                <ToggleSwitch v-model="tlsAfterHome" />
              </div>
            </div>
          </div>
        </div>

        <!-- Setup Tab: the guided set-up flows as tiles, each opening its own dialog -->
        <div v-if="activeTab === 'setup'" class="tab-panel tab-panel--setup">
          <div class="setup-intro">
            <h3 class="section-title">Setup guides</h3>
            <div class="settings-note">Step-by-step guides for setting up your machine. Run any of them again at any time.</div>
          </div>
          <div class="setup-grid">
            <div class="setup-tile">
              <span class="setup-tile__icon" aria-hidden="true"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94l-3.76 3.76z" /></svg></span>
              <h4 class="setup-tile__title">Machine Setup Wizard</h4>
              <p class="setup-tile__note">Guided setup for a new controller: connection, travel, switches and probe, homing and safety limits, checked live on the machine.</p>
              <button type="button" class="setup-tile__btn" @click="openSetupWizard">Run setup wizard</button>
            </div>
          </div>
        </div>

        <!-- Tools Tab -->
        <div v-if="activeTab === 'tools'" class="tab-panel tab-panel--tools">
          <ToolsTab
            :max-tool-count="toolCount"
            :tool-count="toolCount"
            :show-manual-button="showManualButton"
            :show-tls-button="showTLSButton"
            :show-probe-button="showProbeButton"
            :probe-tool-number="probeToolNumber"
            :tool-count-disabled="toolCountDisabled"
            :tool-source-name="toolSourceName"
            @update:tool-count="handleToolCountUpdate"
            @update:show-manual-button="handleShowManualButtonUpdate"
            @update:show-tls-button="handleShowTLSButtonUpdate"
            @update:show-probe-button="handleShowProbeButtonUpdate"
            @close="closeSettings"
          />
        </div>

        <!-- Controls Tab -->
        <div v-if="activeTab === 'keyboard'" class="tab-panel tab-panel--keyboard">
          <ControlsTab />
        </div>

        <!-- Plugins Tab -->
        <div v-if="activeTab === 'plugins'" class="tab-panel tab-panel--plugins">
          <PluginsTab />
        </div>

        <!-- Logs Tab -->
        <div v-if="activeTab === 'logs'" class="tab-panel tab-panel--logs">
          <LogsTab />
        </div>

        <!-- Config Tab (FluidNC) -->
        <div v-if="activeTab === 'config'" class="tab-panel tab-panel--config">
          <ConfigTab />
        </div>

        <!-- Backup Tab -->
        <div v-if="activeTab === 'backup'" class="tab-panel tab-panel--backup">
          <BackupTab />
        </div>

        <!-- Firmware Tab -->
        <div v-if="activeTab === 'firmware'" class="tab-panel tab-panel--firmware">
          <!-- Loading State -->
          <div v-if="isFirmwareLoading" class="firmware-loading">
            <div class="loading-spinner"></div>
            <p>Loading firmware settings...</p>
            <p class="loading-hint">Fetching firmware data from controller</p>
          </div>

          <!-- Error State -->
          <div v-else-if="firmwareError" class="firmware-error">
            <p class="error-message">{{ firmwareError }}</p>
            <button @click="loadFirmwareData" class="retry-button">Retry</button>
          </div>

          <!-- No Data State (Not Connected) -->
          <div v-else-if="!firmwareData && !status.connected" class="firmware-empty">
            <p>Connect to a CNC controller to query firmware settings</p>
          </div>

          <!-- Firmware Data Display -->
          <div v-else-if="firmwareData" class="firmware-content">
            <!-- Header with search and submit -->
            <div class="firmware-header">
              <input
                type="search"
                v-autofocus-search
                v-model="firmwareSearchQuery"
                placeholder="Search Firmware Settings..."
                class="firmware-search-input"
              />
              <button
                @click="refreshFirmwareData"
                class="refresh-firmware-button"
                :disabled="!status.connected || isFirmwareLoading"
                title="Force refresh firmware settings from controller ($EG, $ES, $ESH, $$)"
              >
                <svg xmlns="http://www.w3.org/2000/svg" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                  <polyline points="23 4 23 10 17 10"></polyline>
                  <polyline points="1 20 1 14 7 14"></polyline>
                  <path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"></path>
                </svg>
                Reload
              </button>
              <button @click="importFirmwareSettings" class="import-export-button">
                Import
              </button>
              <button @click="exportFirmwareSettings" class="import-export-button">
                Export
              </button>
              <button
                @click="submitFirmwareChanges"
                class="submit-changes-button"
                :disabled="!hasFirmwareChanges"
              >
                Submit{{ hasFirmwareChanges ? ` (${Object.keys(firmwareChanges).length})` : '' }}
              </button>
            </div>

            <!-- Firmware Settings Table -->
            <div class="firmware-table-container">
              <table class="firmware-table">
                <thead>
                  <tr>
                    <th class="col-setting">$ Setting</th>
                    <th class="col-description">Description</th>
                    <th class="col-value">Value</th>
                  </tr>
                </thead>
                <tbody>
                  <tr
                    v-for="setting in filteredFirmwareSettings"
                    :key="setting.id"
                    class="firmware-row"
                  >
                    <td class="col-setting">
                      <div class="setting-id">{{ setting.id }}</div>
                      <div class="setting-group" v-if="setting.group">{{ setting.group.name }}</div>
                    </td>
                    <td class="col-description">
                      <div class="setting-name">
                        {{ setting.name }}
                        <span v-if="setting.halDetails && setting.halDetails[7] === '1'" class="requires-restart-badge" title="Changing this setting requires controller restart">
                          Requires Restart
                        </span>
                      </div>
                      <div
                        class="setting-hal-description"
                        v-if="setting.halDetails && setting.halDetails[4]"
                        v-html="setting.halDetails[4].replace(/\\n/g, '<br>')"
                      ></div>
                      <div class="setting-details" v-if="(setting.unit || setting.min || setting.max) && setting.dataType !== 7">
                        <span v-if="setting.unit">Unit: {{ setting.unit }}</span>
                        <span v-if="setting.min">Min: {{ setting.min }}</span>
                        <span v-if="setting.max">Max: {{ setting.max }}</span>
                      </div>
                    </td>
                    <td class="col-value">
                      <!-- Named bitfield (toggle sliders) -->
                      <div v-if="isNamedBitfield(setting)" class="bitfield-toggles">
                        <template
                          v-for="(bitName, index) in setting.format.split(',')"
                          :key="index"
                        >
                          <template v-if="bitName.trim() !== 'N/A' && bitName.trim() !== ''">
                            <span class="bitfield-name">{{ bitName.trim() }}</span>
                            <label class="toggle-switch">
                              <input
                                type="checkbox"
                                :checked="isBitSet(firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : setting.value, index)"
                                @change="toggleBit(setting, index)"
                              />
                              <span class="toggle-slider"></span>
                            </label>
                          </template>
                        </template>
                      </div>

                      <!-- Axis bitfield (uses standard axis order) -->
                      <div v-else-if="isAxisBitfield(setting)" class="bitfield-toggles">
                        <template
                          v-for="(axisLabel, index) in getAxisBitLabels(setting)"
                          :key="`${setting.id}-${axisLabel}`"
                        >
                          <span class="bitfield-name">{{ axisLabel }}</span>
                          <label class="toggle-switch">
                            <input
                              type="checkbox"
                              :checked="isBitSet(firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : setting.value, index)"
                              @change="toggleBit(setting, index)"
                            />
                            <span class="toggle-slider"></span>
                          </label>
                        </template>
                      </div>

                      <!-- DataType 0-1, 3-5: Integers (int8, uint8, int16, uint16, int32, uint32) -->
                      <div v-else-if="setting.dataType === 0" class="toggle-input-container">
                        <ToggleSwitch
                          :model-value="getBooleanSettingValue(setting)"
                          @update:modelValue="updateBooleanSetting(setting, $event)"
                        />
                      </div>
                      <div v-else-if="isRadioSetting(setting)" class="radio-input-container">
                        <label
                          v-for="option in getRadioOptions(setting)"
                          :key="`${setting.id}-${option.value}`"
                          class="radio-option"
                        >
                          <input
                            type="radio"
                            :name="`firmware-setting-${setting.id}`"
                            :value="option.value"
                            :checked="String(firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : setting.value ?? '') === option.value"
                            @change="updateNumericSetting(setting, option.value)"
                          />
                          <span>{{ option.label }}</span>
                        </label>
                      </div>
                      <div v-else-if="[1, 3, 4, 5].includes(setting.dataType)" class="numeric-input-container">
                        <input
                          type="number"
                          :value="firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : (setting.value !== undefined ? setting.value : '')"
                          @input="updateNumericSetting(setting, $event.target.value)"
                          @keydown.enter="$event.target.blur()"
                          :min="(setting.halDetails && setting.halDetails[8] === '1') ? undefined : (setting.min || undefined)"
                          :max="setting.max || undefined"
                          step="1"
                          :class="['setting-numeric-input', { 'has-changes': firmwareChanges[setting.id] !== undefined }]"
                          :placeholder="setting.format || ''"
                        />
                      </div>

                      <!-- DataType 6: Float -->
                      <div v-else-if="setting.dataType === 6" class="numeric-input-container">
                        <input
                          type="number"
                          :value="firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : (setting.value !== undefined ? setting.value : '')"
                          @input="updateNumericSetting(setting, $event.target.value)"
                          @keydown.enter="$event.target.blur()"
                          :min="(setting.halDetails && setting.halDetails[8] === '1') ? undefined : (setting.min || undefined)"
                          :max="setting.max || undefined"
                          step="any"
                          :class="['setting-numeric-input', { 'has-changes': firmwareChanges[setting.id] !== undefined }]"
                          :placeholder="setting.format || ''"
                        />
                      </div>

                      <!-- DataType 7: Bitfield, MAC address, or G-code string -->
                      <div v-else-if="setting.dataType === 7">
                        <!-- MAC address input (format: x(17)) -->
                        <div v-if="setting.format && setting.format.toLowerCase() === 'x(17)'" class="string-input-container">
                          <input
                            type="text"
                            :value="firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : (setting.value || '')"
                            @input="updateMacAddress(setting, $event.target.value)"
                            @keydown.enter="$event.target.blur()"
                            :maxlength="setting.max ? parseInt(setting.max) : undefined"
                            :class="['setting-string-input', { 'has-changes': firmwareChanges[setting.id] !== undefined }]"
                            placeholder="XX:XX:XX:XX:XX:XX"
                          />
                        </div>
                        <!-- G-code string input (format: x(127) or other x(...) values) -->
                        <div v-else-if="setting.format && setting.format.toLowerCase().startsWith('x(')" class="string-input-container">
                          <input
                            type="text"
                            :value="firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : (setting.value || '')"
                            @input="updateGcodeString(setting, $event.target.value)"
                            @keydown.enter="$event.target.blur()"
                            :maxlength="setting.max ? parseInt(setting.max) : undefined"
                            :class="['setting-string-input', { 'has-changes': firmwareChanges[setting.id] !== undefined }]"
                            placeholder="G-code commands (use | as separator)"
                          />
                        </div>
                        <!-- Bitfield toggles -->
                        <div v-else-if="setting.format" class="bitfield-toggles">
                          <template
                            v-for="(bitName, index) in setting.format.split(',')"
                            :key="index"
                          >
                            <template v-if="bitName.trim() !== 'N/A' && bitName.trim() !== ''">
                              <span class="bitfield-name">{{ bitName.trim() }}</span>
                              <label class="toggle-switch">
                                <input
                                  type="checkbox"
                                  :checked="isBitSet(firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : setting.value, index)"
                                  @change="toggleBit(setting, index)"
                                />
                                <span class="toggle-slider"></span>
                              </label>
                            </template>
                          </template>
                        </div>
                      </div>

                      <!-- DataType 8: String -->
                      <div v-else-if="setting.dataType === 8" class="string-input-container">
                        <input
                          type="text"
                          :value="firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : (setting.value || '')"
                          @input="updateStringSetting(setting, $event.target.value)"
                          @keydown.enter="$event.target.blur()"
                          :minlength="setting.min ? parseInt(setting.min) : undefined"
                          :maxlength="setting.max ? parseInt(setting.max) : undefined"
                          :class="['setting-string-input', { 'has-changes': firmwareChanges[setting.id] !== undefined }]"
                          :placeholder="setting.format || ''"
                        />
                      </div>

                      <!-- DataType 9: IP Address -->
                      <div v-else-if="setting.dataType === 9" class="string-input-container">
                        <input
                          type="text"
                          :value="firmwareChanges[setting.id] !== undefined ? firmwareChanges[setting.id] : (setting.value || '')"
                          @input="updateIpAddress(setting, $event.target.value)"
                          @keydown.enter="$event.target.blur()"
                          maxlength="15"
                          :class="['setting-string-input', { 'has-changes': firmwareChanges[setting.id] !== undefined }]"
                          placeholder="192.168.1.1"
                        />
                      </div>

                      <!-- Default display for other data types -->
                      <div v-else>
                        <span class="setting-value-display">{{ setting.value || '—' }}</span>
                        <span class="setting-unit" v-if="setting.unit && setting.value">{{ setting.unit }}</span>
                      </div>
                    </td>
                  </tr>
                  <tr v-if="filteredFirmwareSettings.length === 0">
                    <td colspan="3" class="no-results">No settings found matching "{{ firmwareSearchQuery }}"</td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- Footer info -->
            <div class="firmware-footer">
              <div class="firmware-footer__info">
                <span v-if="importSummary" class="import-summary">Import: {{ importSummary.changed }} setting(s) changed out of {{ importSummary.total }} total. Settings are not saved until submitted.</span>
                <span v-else>Last updated: {{ new Date(firmwareData.timestamp).toLocaleString() }}</span>
                <span class="firmware-footer__count">{{ filteredFirmwareSettings.length }} of {{ Object.keys(firmwareData.settings || {}).length }} settings</span>
              </div>
              <button @click="openFirmwareFlasher" class="flash-firmware-button">
                Flash Firmware
              </button>
            </div>
          </div>
        </div>
      </div>

    </div>
  </Dialog>

  <!-- Firmware export save-to-drive picker (kiosk mode) -->
  <FileBrowserDialog
    v-if="showFirmwareDrivePicker"
    title="Save firmware settings to external drive"
    mode="save"
    :extensions="['.txt', '.grbl']"
    :default-filename="firmwareExportFilename"
    :on-submit="saveFirmwareToPath"
    @close="showFirmwareDrivePicker = false"
    @done="onFirmwareSavedToDrive"
  />

  <!-- Firmware flash open-from-drive picker (kiosk mode) -->
  <FileBrowserDialog
    v-if="showFirmwareOpenPicker"
    title="Select firmware .hex from external drive"
    mode="open"
    :extensions="['.hex']"
    :on-submit="openHexFromPath"
    @close="showFirmwareOpenPicker = false"
    @done="showFirmwareOpenPicker = false"
  />

  <!-- Unhomed action warning: shown when user tries a motion command
       (tool button, terminal Send) while the machine hasn't been homed. -->
  <!-- Unhomed action warning migrated to server-owned GateDialog
       (POST /api/gate/ensure-homed). GateHost renders it. -->

  <!-- Units Change Confirmation Dialog -->
  <AuxOutputDialog
    v-if="editingAuxIndex !== null"
    :output="auxEditState"
    :is-new="editingAuxIndex === -1"
    :commands="availableOnCommands"
    :off-label="auxOffLabel"
    @save="saveAuxEdit"
    @delete="deleteEditingAux"
    @cancel="cancelAuxEdit"
  />
  <Dialog v-if="showUnitsConfirmDialog" @close="showUnitsConfirmDialog = false" :show-header="false" size="small" :z-index="10001">
    <ConfirmPanel
      title="Change Units"
      :message="`You are switching to ${pendingUnitsChange === 'imperial' ? 'Imperial (inches)' : 'Metric (mm)'}. We'll also issue a ${pendingUnitsChange === 'imperial' ? 'G20' : 'G21'} command for your convenience.\n\nThis can still be overridden by your program at runtime or by sending a manual unit-switch command.`"
      confirm-text="OK"
      variant="primary"
      @confirm="confirmUnitsChange"
      @cancel="showUnitsConfirmDialog = false; pendingUnitsChange = null"
    />
  </Dialog>

  <!-- Application Update Dialog -->
  <UpdateDialog
    v-if="showUpdateDialog && updateState.supported"
    :state="updateState"
    @close="closeUpdateDialog"
    @check="handleManualCheckForUpdates"
    @download-install="handleDownloadAndInstallUpdate"
    @download-only="handleDownloadUpdateOnly"
    @channel-change="handleChannelChange"
    @load-versions="handleLoadVersions"
    @install-version="handleInstallVersion"
  />

  <!-- Wireless USB Dialog (toolbar icon) -->
  <!-- ncSender Accessories (toolbar icon) — firmware and activation for every
       accessory, wired or wireless, in one place. -->
  <AccessoriesDialog
    v-if="showWirelessDialog"
    @close="showWirelessDialog = false"
  />


    <!-- Plugin Dialog -->
    <PluginDialog />
    <PluginFilePicker />

  <!-- Gate Dialog Host (server-owned safety prompts) -->
  <SetupWizard v-if="showSetupWizard && hasFullControl" @close="onSetupWizardClosed" />
  <AutoZeroAirCalibrationDialog v-if="ncZeroAirCalibrationOpen && hasFullControl" @close="ncZeroAirCalibrationOpen = false" />
  <BacklashDialog v-if="backlashOpen && hasFullControl" @close="backlashOpen = false" />
  <TipsDialog
    v-if="showTipsDialog && hasFullControl"
    :start-after-id="tipsLastShownId"
    v-model:show-at-startup="tipsOnStartup"
    @close="onTipsClosed"
  />
  <GateHost />

  <!-- Plugin Modal Dialog -->
  <ModalDialog
    :isOpen="showPluginModal"
    :content="pluginModalContent"
    :closable="pluginModalClosable"
    @close="dismissPluginModal"
  />

  <!-- Firmware Flasher Dialog -->
  <Dialog v-if="showFirmwareFlasher" @close="closeFirmwareFlasher" :show-header="true" size="small">
    <template #title>Flash Firmware</template>
    <div class="firmware-flasher-container">
      <div class="flash-warning-box">
        <svg class="flash-warning-icon" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
          <path d="M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/>
          <line x1="12" y1="9" x2="12" y2="13"/>
          <line x1="12" y1="17" x2="12.01" y2="17"/>
        </svg>
        <div class="flash-warning-body">
          <strong>Heads up</strong>
          <p>Flashing disconnects the machine and replaces the current firmware. Make sure the file matches your controller before continuing.</p>
        </div>
      </div>

      <div class="flash-form-group">
        <div class="flash-label-row">
          <label class="flash-label">Device Port</label>
          <button class="flash-refresh-btn" @click="fetchFlashPorts" :disabled="firmwareFlashState.isFlashing" title="Refresh ports">
            ↻
          </button>
        </div>
        <select v-model="firmwareFlashState.selectedPort" class="flash-select" :disabled="firmwareFlashState.isFlashing">
          <option value="">Select a port...</option>
          <optgroup label="USB Serial Ports">
            <option v-for="port in firmwareFlashPorts" :key="port.path" :value="port.path">
              {{ port.path }}{{ port.manufacturer ? ` (${port.manufacturer})` : '' }}
            </option>
          </optgroup>
          <optgroup label="DFU Mode (Alternative)">
            <option value="SLB_DFU">SLB_DFU (DFU Mode Device)</option>
          </optgroup>
        </select>
      </div>

      <div class="flash-form-group">
        <label class="flash-label">Firmware File (.hex)</label>
        <div class="flash-file-wrapper">
          <input
            type="file"
            accept=".hex"
            @change="handleHexFileSelect"
            class="flash-file-input-hidden"
            ref="hexFileInputRef"
            :disabled="firmwareFlashState.isFlashing"
          />
          <button
            type="button"
            class="flash-file-btn"
            @click="chooseHexFile"
            :disabled="firmwareFlashState.isFlashing"
          >
            Choose File
          </button>
          <span class="flash-file-name">{{ firmwareFlashState.hexFileName || 'No file selected' }}</span>
        </div>
      </div>

      <div class="flash-progress-container">
        <div class="flash-progress-header">
          <span>Progress</span>
          <span
            class="flash-status-badge"
            :class="{
              'flashing': firmwareFlashState.status === 'flashing',
              'success': firmwareFlashState.status === 'success',
              'error': firmwareFlashState.status === 'error'
            }"
          >
            {{ firmwareFlashState.status === 'flashing' ? 'Flashing...' : firmwareFlashState.status === 'success' ? 'Complete' : firmwareFlashState.status === 'error' ? 'Error' : 'Idle' }}
          </span>
        </div>
        <div class="flash-progress-bar">
          <div
            class="flash-progress-fill"
            :class="{ 'success': firmwareFlashState.status === 'success', 'error': firmwareFlashState.status === 'error' }"
            :style="{ width: (firmwareFlashState.total > 0 ? (firmwareFlashState.progress / firmwareFlashState.total * 100) : 0) + '%' }"
          ></div>
        </div>
        <div class="flash-progress-text">
          {{ firmwareFlashState.total > 0 ? Math.round(firmwareFlashState.progress / firmwareFlashState.total * 100) : 0 }}%
        </div>
      </div>

      <div class="flash-form-group">
        <div class="flash-label-row">
          <label class="flash-label">Messages</label>
          <button class="flash-copy-btn" @click="copyFlashMessages" title="Copy messages">
            Copy
          </button>
        </div>
        <div class="flash-messages" ref="flashMessagesRef">
          <div
            v-for="(msg, index) in firmwareFlashState.messages"
            :key="index"
            :class="['flash-message', msg.type]"
          >
            [{{ msg.time }}] {{ msg.text }}
          </div>
        </div>
      </div>

      <div class="flash-button-row" :class="{ 'flash-button-row--centered': flashIsFinished }">
        <template v-if="flashIsFinished">
          <button class="flash-btn-primary" @click="closeFirmwareFlasher">Close</button>
        </template>
        <template v-else>
          <button class="flash-btn-secondary" @click="closeFirmwareFlasher" :disabled="firmwareFlashState.isFlashing">Cancel</button>
          <button
            class="flash-btn-primary"
            @click="startFirmwareFlash"
            :disabled="firmwareFlashState.isFlashing || !firmwareFlashState.selectedPort || !firmwareFlashState.hexContent"
          >
            {{ firmwareFlashState.isFlashing ? 'Flashing...' : 'Flash Firmware' }}
          </button>
        </template>
      </div>
    </div>
  </Dialog>
  </template>

  <LinkQrOverlay />

</template>

<script setup lang="ts">
import UnitInput from '@/components/UnitInput.vue';
import { computed, reactive, ref, watch, watchEffect, onMounted, onUnmounted, nextTick } from 'vue';
import AppShell from './shell/AppShell.vue';
import TopToolbar from './shell/TopToolbar.vue';
import GCodeVisualizer from './features/toolpath/GCodeVisualizer.vue';
import RightPanel from './shell/RightPanel.vue';
import MobileView from './features/mobile/MobileView.vue';
import RemoteControlGate from './features/remote-control/RemoteControlGate.vue';
import FileManagerDialog from './features/file-manager/FileManagerDialog.vue';
import UtilityBar from './components/UtilityBar.vue';
import Dialog from './components/Dialog.vue';
import ConfirmPanel from './components/ConfirmPanel.vue';
import PluginDialog from './components/PluginDialog.vue';
import PluginFilePicker from './components/PluginFilePicker.vue';
import GateHost from './components/GateHost.vue';
import ModalDialog from './components/ModalDialog.vue';
import ToggleSwitch from './components/ToggleSwitch.vue';
import AuxOutputDialog, { type AuxOutputForm } from './components/AuxOutputDialog.vue';
import TipsDialog from './components/TipsDialog.vue';
import SetupWizard from './components/SetupWizard.vue';
import AutoZeroAirCalibrationDialog from './features/probe/AutoZeroAirCalibrationDialog.vue';
import { ncZeroAirCalibrationOpen } from './features/probe/nczeroair-calibration';
import BacklashDialog from './features/probe/BacklashDialog.vue';
import { backlashOpen } from './features/probe/backlash';
import ConnectionSetup from './components/ConnectionSetup.vue';
import UpdateDialog from './components/UpdateDialog.vue';
import ColorPicker from './components/ColorPicker.vue';
import AccessoriesDialog from './components/AccessoriesDialog.vue';
import { api } from './lib/api.js';
import { dustBoot, watchDustBoot, DUST_BOOT_NAME } from './lib/dust-boot';
import { BRIDGE_DEVICE, BRIDGE_OUTPUT_COUNT, bridgeOnCommand, bridgeOutputIndex, auxOffCommand, auxQuickSec, pluginOnCommand, pluginOutputRef } from './lib/aux-outputs';
import { pluginOutputs, findPluginOutput, watchPluginOutputs } from './lib/plugin-outputs';
import { getApiBaseUrl } from './lib/api-base';
import { getSettings, settingsStore } from './lib/settings-store.js';
import { getPluginsFromInit, getInitData } from './lib/init';
import { useAppStore } from './composables/use-app-store';
import { useUpdateCenter } from './composables/use-update-center';
import ControlsTab from './features/controls/ControlsTab.vue';
import PluginsTab from './features/plugins/PluginsTab.vue';
import ToolsTab from './features/tools/ToolsTab.vue';
import { vAutofocusSearch } from '@/lib/autofocus-search';
import MagazineSizeSelect from './features/tools/MagazineSizeSelect.vue';
import LogsTab from './features/logs/LogsTab.vue';
import ConfigTab from './features/config/ConfigTab.vue';
import BackupTab from './features/backup/BackupTab.vue';
import FileBrowserDialog from './components/FileBrowserDialog.vue';
import { useKioskDetection } from './composables/useKioskDetection';
import LinkQrOverlay from './components/LinkQrOverlay.vue';
import { installKioskLinkInterceptor } from './lib/kiosk-links';
import { keyBindingStore } from './features/controls';
import { initDebugLogger, setDebugEnabled } from './lib/debug-logger';
import { mmToInches, inchesToMm } from './lib/units';

// Get centralized store
const store = useAppStore();

const updateCenter = useUpdateCenter();
const updateState = updateCenter.state;
updateCenter.ensureListeners();

// Detect mobile view from URL query parameter OR screen size
const windowWidth = ref(typeof window !== 'undefined' ? window.innerWidth : 1024);
const windowHeight = ref(typeof window !== 'undefined' ? window.innerHeight : 768);

const isMobileView = computed(() => {
  if (typeof window === 'undefined') return false;

  // Check if mobile=true query parameter is set
  const params = new URLSearchParams(window.location.search);
  if (params.get('mobile') === 'true') return true;

  // Auto-detect mobile based on screen dimensions
  // A device is considered mobile if EITHER dimension is <= 600px
  // This catches phones in both portrait and landscape orientations
  // Portrait: width 375px, height 667px -> width <= 600 ✓
  // Landscape: width 667px, height 375px -> height <= 600 ✓
  const isMobileDevice = windowWidth.value <= 600 || windowHeight.value <= 600;

  return isMobileDevice;
});

// Update window dimensions on resize
if (typeof window !== 'undefined') {
  window.addEventListener('resize', () => {
    windowWidth.value = window.innerWidth;
    windowHeight.value = window.innerHeight;
  });
}

// Initialize settings from settings store (loaded in main.ts)
const initialSettings = getSettings();

// Initialize debug logger from settings
initDebugLogger();

// LOCAL UI STATE (not synchronized across clients)
const theme = ref<'light' | 'dark'>(initialSettings?.theme || 'dark');
const viewport = ref<'top' | 'front' | 'iso' | 'split'>(initialSettings?.defaultGcodeView || 'top');
const defaultView = ref<'top' | 'front' | 'iso' | 'split'>(initialSettings?.defaultGcodeView || 'top');
const workspace = ref(initialSettings?.workspace || 'G54');
const showSettings = ref(false);
let isInitialThemeLoad = true;
const showUpdateDialog = ref(false);
const showWirelessDialog = ref(false);
const pendantConnectionType = ref<'usb' | 'espnow' | null>(null);
const dongleConnected = ref(false);
const showGateFileManager = ref(false);

// Plugin modal dialog state
const showPluginModal = ref(false);
const pluginModalContent = ref('');

// Dismissing a plugin/keepout modal on one client closes it everywhere:
// $NCSENDER_CLEAR_MSG is answered with a cnc-command-result broadcast that
// every client already turns into a close (see the handler below), and it
// clears the persisted pluginMessage so the dialog doesn't come back on reload.
const dismissPluginModal = () => {
  if (!showPluginModal.value) return;
  showPluginModal.value = false;
  api.sendCommandViaWebSocket({ command: '$NCSENDER_CLEAR_MSG', meta: { sourceId: 'client' } }).catch(() => {});
};
const pluginModalClosable = ref(true);

// Firmware flasher dialog state
const showFirmwareFlasher = ref(false);
const firmwareFlashPorts = ref<Array<{ path: string; manufacturer?: string }>>([]);
const flashMessagesRef = ref<HTMLElement | null>(null);
const firmwareFlashState = ref({
  isFlashing: false,
  progress: 0,
  total: 0,
  status: 'idle', // idle, flashing, success, error
  messages: [] as Array<{ type: string; text: string; time: string }>,
  hexContent: null as string | null,
  hexFileName: '',
  selectedPort: ''
});

// Flash reached a terminal state — flip the footer to a single Close
// button so the operator doesn't stare at Cancel + Flash Firmware after
// the operation already finished.
const flashIsFinished = computed(() => (
  firmwareFlashState.value.status === 'success'
  || firmwareFlashState.value.status === 'error'
));

const fetchFlashPorts = async () => {
  try {
    const response = await fetch('/api/serial-ports');
    if (response.ok) {
      const data = await response.json();
      // Filter out debug serial ports
      const filtered = (data || []).filter((port: { path: string; manufacturer?: string }) => {
        const pathLower = port.path.toLowerCase();
        const manufacturerLower = (port.manufacturer || '').toLowerCase();
        // Exclude debug ports (common patterns: cu.debug, tty.debug, CMSIS-DAP, etc.)
        return !pathLower.includes('debug') && !manufacturerLower.includes('debug') && !manufacturerLower.includes('cmsis');
      });
      firmwareFlashPorts.value = filtered;

      // Auto-select if only one port available
      if (filtered.length === 1 && !firmwareFlashState.value.selectedPort) {
        firmwareFlashState.value.selectedPort = filtered[0].path;
      }
    }
  } catch (error) {
    console.error('Failed to fetch serial ports:', error);
  }
};

const openFirmwareFlasher = async () => {
  firmwareFlashState.value = {
    isFlashing: false,
    progress: 0,
    total: 0,
    status: 'idle',
    messages: [{ type: 'info', text: 'Ready to flash firmware...', time: new Date().toLocaleTimeString() }],
    hexContent: null,
    hexFileName: '',
    selectedPort: ''
  };
  showFirmwareFlasher.value = true;
  await fetchFlashPorts();
};

const closeFirmwareFlasher = () => {
  if (firmwareFlashState.value.isFlashing) {
    if (!confirm('Flashing is in progress. Are you sure you want to close?')) {
      return;
    }
  }
  showFirmwareFlasher.value = false;
};

const addFlashMessage = (type: string, text: string) => {
  firmwareFlashState.value.messages.push({
    type,
    text,
    time: new Date().toLocaleTimeString()
  });
  // Auto-scroll to bottom
  nextTick(() => {
    if (flashMessagesRef.value) {
      flashMessagesRef.value.scrollTop = flashMessagesRef.value.scrollHeight;
    }
  });
};

const hexFileInputRef = ref<HTMLInputElement | null>(null);
const showFirmwareOpenPicker = ref(false);

const chooseHexFile = () => {
  if (isFirmwareKiosk.value) {
    showFirmwareOpenPicker.value = true;
    return;
  }
  hexFileInputRef.value?.click();
};

const applyHexContent = (name: string, text: string) => {
  if (!name.endsWith('.hex')) {
    addFlashMessage('error', 'Please select a .hex file');
    return false;
  }
  firmwareFlashState.value.hexContent = text;
  firmwareFlashState.value.hexFileName = name;
  addFlashMessage('info', `File loaded: ${name}`);
  return true;
};

const handleHexFileSelect = (event: Event) => {
  const target = event.target as HTMLInputElement;
  const file = target.files?.[0];
  if (!file) {
    firmwareFlashState.value.hexContent = null;
    firmwareFlashState.value.hexFileName = '';
    return;
  }
  if (!file.name.endsWith('.hex')) {
    addFlashMessage('error', 'Please select a .hex file');
    target.value = '';
    firmwareFlashState.value.hexFileName = '';
    return;
  }
  const reader = new FileReader();
  reader.onload = (e) => applyHexContent(file.name, e.target?.result as string);
  reader.readAsText(file);
};

const openHexFromPath = async (payload: { fullPath?: string }) => {
  if (!payload.fullPath) return { success: false, error: 'No file selected' };
  try {
    const res = await fetch(`${api.baseUrl}/api/external-drives/read?path=${encodeURIComponent(payload.fullPath)}`);
    if (!res.ok) return { success: false, error: `Read failed (${res.status})` };
    const text = await res.text();
    const name = payload.fullPath.split(/[\\/]/).pop() || 'firmware.hex';
    if (!applyHexContent(name, text)) return { success: false, error: 'Not a .hex file' };
    return { success: true };
  } catch (err: any) {
    return { success: false, error: err?.message || 'Failed to read file' };
  }
};

const startFirmwareFlash = async () => {
  const { selectedPort, hexContent } = firmwareFlashState.value;

  if (!selectedPort) {
    addFlashMessage('error', 'Please select a port');
    return;
  }

  if (!hexContent) {
    addFlashMessage('error', 'Please select a firmware file');
    return;
  }

  firmwareFlashState.value.isFlashing = true;
  firmwareFlashState.value.status = 'flashing';
  addFlashMessage('info', 'Starting firmware flash...');

  try {
    const response = await fetch('/api/firmware/flash', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        port: selectedPort,
        hex: hexContent,
        isDFU: selectedPort === 'SLB_DFU'
      })
    });

    if (!response.ok) {
      let errorMsg = 'Flash failed';
      try {
        const error = await response.json();
        errorMsg = error.message || error.error || errorMsg;
      } catch { /* response may not be JSON */ }
      throw new Error(errorMsg);
    }

    addFlashMessage('info', 'Flash command sent, waiting for response...');
  } catch (error: any) {
    firmwareFlashState.value.isFlashing = false;
    firmwareFlashState.value.status = 'error';
    addFlashMessage('error', `Flash error: ${error.message}`);
  }
};

const copyFlashMessages = async () => {
  const messages = firmwareFlashState.value.messages
    .map(msg => `[${msg.time}] [${msg.type.toUpperCase()}] ${msg.text}`)
    .join('\n');

  try {
    await navigator.clipboard.writeText(messages);
    addFlashMessage('info', 'Messages copied to clipboard');
  } catch (error) {
    // Fallback for older browsers
    const textarea = document.createElement('textarea');
    textarea.value = messages;
    document.body.appendChild(textarea);
    textarea.select();
    document.execCommand('copy');
    document.body.removeChild(textarea);
    addFlashMessage('info', 'Messages copied to clipboard');
  }
};

const openUpdateDialog = () => {
  if (!updateState.supported) {
    return;
  }
  updateCenter.clearError();
  showUpdateDialog.value = true;
  if (!updateState.isAvailable && !updateState.isChecking && !updateState.isDownloading) {
    handleManualCheckForUpdates();
  }
};

const closeUpdateDialog = () => {
  showUpdateDialog.value = false;
  updateCenter.clearError();
};

const handleManualCheckForUpdates = async () => {
  try {
    await updateCenter.checkForUpdates({ force: true });
  } catch (error) {
    console.error('Failed to check for updates:', error);
  }
};

const handleDownloadAndInstallUpdate = async () => {
  try {
    await updateCenter.downloadAndInstall();
  } catch (error) {
    console.error('Failed to download and install update:', error);
  }
};

const handleDownloadUpdateOnly = async () => {
  try {
    await updateCenter.downloadOnly();
  } catch (error) {
    console.error('Failed to download update package:', error);
  }
};

const handleChannelChange = async (channel: string) => {
  try {
    await updateCenter.setChannel(channel);
  } catch (error) {
    console.error('Failed to change update channel:', error);
  }
};

const handleLoadVersions = async () => {
  try {
    await updateCenter.loadVersions();
  } catch (error) {
    console.error('Failed to load versions:', error);
  }
};

const handleInstallVersion = async (tag: string) => {
  try {
    await updateCenter.installVersion(tag);
  } catch (error) {
    console.error('Failed to install version:', error);
  }
};

// SHARED STATE FROM STORE (read-only refs from centralized store)
const { serverState, status, consoleLines, websocketConnected, lastAlarmCode, alarmMessage, alarmFromStartup, gridSizeX, gridSizeY, zMaxTravel, machineOrientation, isConnected, senderStatus: senderStatusRef, hasFullControl, remoteStateLoading, remoteStateInitialized, isLocalClient } = store;

const currentSenderStatus = computed(() => senderStatusRef.value ?? serverState.senderStatus ?? 'connecting');

// Can control remote access settings (Electron or local browser clients)
const canControlRemoteAccess = computed(() => api.isElectron || isLocalClient.value);

// Jog config (from app store - shared state)
const { jogConfig } = store;

// Fetch alarm description (delegate to store)
const fetchAlarmDescription = store.setLastAlarmCode;

// Settings tabs configuration
const activeTab = ref('general');
const allSettingsTabs = [
  { id: 'general', label: 'General', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M8 4.754a3.246 3.246 0 1 0 0 6.492 3.246 3.246 0 0 0 0-6.492M5.754 8a2.246 2.246 0 1 1 4.492 0 2.246 2.246 0 0 1-4.492 0"/><path d="M9.796 1.343c-.527-1.79-3.065-1.79-3.592 0l-.094.319a.873.873 0 0 1-1.255.52l-.292-.16c-1.64-.892-3.433.902-2.54 2.541l.159.292a.873.873 0 0 1-.52 1.255l-.319.094c-1.79.527-1.79 3.065 0 3.592l.319.094a.873.873 0 0 1 .52 1.255l-.16.292c-.892 1.64.901 3.434 2.541 2.54l.292-.159a.873.873 0 0 1 1.255.52l.094.319c.527 1.79 3.065 1.79 3.592 0l.094-.319a.873.873 0 0 1 1.255-.52l.292.16c1.64.893 3.434-.902 2.54-2.541l-.159-.292a.873.873 0 0 1 .52-1.255l.319-.094c1.79-.527 1.79-3.065 0-3.592l-.319-.094a.873.873 0 0 1-.52-1.255l.16-.292c.893-1.64-.902-3.433-2.541-2.54l-.292.159a.873.873 0 0 1-1.255-.52zm-2.633.283c.246-.835 1.428-.835 1.674 0l.094.319a1.873 1.873 0 0 0 2.693 1.115l.291-.16c.764-.415 1.6.42 1.184 1.185l-.159.292a1.873 1.873 0 0 0 1.116 2.692l.318.094c.835.246.835 1.428 0 1.674l-.319.094a1.873 1.873 0 0 0-1.115 2.693l.16.291c.415.764-.42 1.6-1.185 1.184l-.291-.159a1.873 1.873 0 0 0-2.693 1.116l-.094.318c-.246.835-1.428.835-1.674 0l-.094-.319a1.873 1.873 0 0 0-2.692-1.115l-.292.16c-.764.415-1.6-.42-1.184-1.185l.159-.291A1.873 1.873 0 0 0 1.945 8.93l-.319-.094c-.835-.246-.835-1.428 0-1.674l.319-.094A1.873 1.873 0 0 0 3.06 4.377l-.16-.292c-.415-.764.42-1.6 1.185-1.184l.292.159a1.873 1.873 0 0 0 2.692-1.115z"/></svg>' },
  { id: 'setup', label: 'Setup', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" viewBox="0 0 24 24"><path d="m15 4-1 2-2 1 2 1 1 2 1-2 2-1-2-1z"/><path d="m4 20 10-10"/><path d="M19 13l-.5 1-1 .5 1 .5.5 1 .5-1 1-.5-1-.5z"/></svg>' },
  { id: 'tools', label: 'Tool Library', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M8.5 0a.5.5 0 0 1 .5.5v2a.5.5 0 0 1-1 0v-2a.5.5 0 0 1 .5-.5M10.329 1.671a.5.5 0 0 1 .707 0l1.414 1.414a.5.5 0 1 1-.707.707L10.329 2.378a.5.5 0 0 1 0-.707M14.5 7a.5.5 0 0 1 .5.5v1a.5.5 0 0 1-.5.5h-13a.5.5 0 0 1-.5-.5v-1a.5.5 0 0 1 .5-.5zM3.5 9a.5.5 0 0 0-.5.5v5a.5.5 0 0 0 .5.5h1a.5.5 0 0 0 .5-.5v-5a.5.5 0 0 0-.5-.5zm3 0a.5.5 0 0 0-.5.5v5a.5.5 0 0 0 .5.5h1a.5.5 0 0 0 .5-.5v-5a.5.5 0 0 0-.5-.5zm3 0a.5.5 0 0 0-.5.5v5a.5.5 0 0 0 .5.5h1a.5.5 0 0 0 .5-.5v-5a.5.5 0 0 0-.5-.5zm3 0a.5.5 0 0 0-.5.5v5a.5.5 0 0 0 .5.5h1a.5.5 0 0 0 .5-.5v-5a.5.5 0 0 0-.5-.5z"/></svg>' },
  { id: 'toolChanger', label: 'Tool Changer', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M8 4.754a3.246 3.246 0 1 0 0 6.492 3.246 3.246 0 0 0 0-6.492M5.754 8a2.246 2.246 0 1 1 4.492 0 2.246 2.246 0 0 1-4.492 0"/><path d="M9.796 1.343c-.527-1.79-3.065-1.79-3.592 0l-.094.319a.873.873 0 0 1-1.255.52l-.292-.16c-1.64-.892-3.433.902-2.54 2.541l.159.292a.873.873 0 0 1-.52 1.255l-.319.094c-1.79.527-1.79 3.065 0 3.592l.319.094a.873.873 0 0 1 .52 1.255l-.16.292c-.892 1.64.901 3.434 2.541 2.54l.292-.159a.873.873 0 0 1 1.255.52l.094.319c.527 1.79 3.065 1.79 3.592 0l.094-.319a.873.873 0 0 1 1.255-.52l.292.16c1.64.893 3.434-.902 2.54-2.541l-.159-.292a.873.873 0 0 1 .52-1.255l.319-.094c1.79-.527 1.79-3.065 0-3.592l-.319-.094a.873.873 0 0 1-.52-1.255l.16-.292c.893-1.64-.902-3.433-2.541-2.54l-.292.159a.873.873 0 0 1-1.255-.52zm-2.633.283c.246-.835 1.428-.835 1.674 0l.094.319a1.873 1.873 0 0 0 2.693 1.115l.291-.16c.764-.415 1.6.42 1.184 1.185l-.159.292a1.873 1.873 0 0 0 1.116 2.692l.318.094c.835.246.835 1.428 0 1.674l-.319.094a1.873 1.873 0 0 0-1.115 2.693l.16.291c.415.764-.42 1.6-1.185 1.184l-.291-.159a1.873 1.873 0 0 0-2.693 1.116l-.094.318c-.246.835-1.428.835-1.674 0l-.094-.319a1.873 1.873 0 0 0-2.692-1.115l-.292.16c-.764.415-1.6-.42-1.184-1.185l.159-.291A1.873 1.873 0 0 0 1.945 8.93l-.319-.094c-.835-.246-.835-1.428 0-1.674l.319-.094A1.873 1.873 0 0 0 3.06 4.377l-.16-.292c-.415-.764.42-1.6 1.185-1.184l.292.159a1.873 1.873 0 0 0 2.692-1.115z"/></svg>' },
  { id: 'keyboard', label: 'Controls', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="2" y="4" width="20" height="16" rx="2"/><path d="M6 8h.01M10 8h.01M14 8h.01M18 8h.01M8 12h.01M12 12h.01M16 12h.01M7 16h10"/></svg>' },
  { id: 'firmware', label: 'Firmware', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M12.496 8a4.5 4.5 0 0 1-1.703 3.526L9.497 8.5l2.959-1.11q.04.3.04.61"/><path d="M16 8A8 8 0 1 1 0 8a8 8 0 0 1 16 0m-1 0a7 7 0 1 0-13.202 3.249l1.988-1.657a4.5 4.5 0 0 1 7.537-4.623L7.497 6.5l1 2.5 1.333 3.11c-.56.251-1.18.39-1.833.39a4.5 4.5 0 0 1-1.592-.29L4.747 14.2A7 7 0 0 0 15 8m-8.295.139a.25.25 0 0 0-.288-.376l-1.5.5.159.474.808-.27-.595.894a.25.25 0 0 0 .287.376l.808-.27-.595.894a.25.25 0 0 0 .287.376l1.5-.5-.159-.474-.808.27.596-.894a.25.25 0 0 0-.288-.376l-.808.27z"/></svg>' },
  { id: 'config', label: 'Config', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M14 4.5V14a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V2a2 2 0 0 1 2-2h5.5zm-3 0A1.5 1.5 0 0 1 9.5 3V1H4a1 1 0 0 0-1 1v12a1 1 0 0 0 1 1h8a1 1 0 0 0 1-1V4.5zM4.5 12.5A.5.5 0 0 1 5 12h3a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 10h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 8h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 6h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 4h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5"/></svg>' },
  { id: 'plugins', label: 'Plugin Manager', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M4.545 6.714 4.11 8H3a1 1 0 0 0-1 1v1a1 1 0 0 0 1 1h1.110l.436 1.286A1 1 0 0 0 5.494 13h.557a1 1 0 0 0 .948-.714L7.435 11h1.130l.436 1.286A1 1 0 0 0 9.949 13h.557a1 1 0 0 0 .948-.714L11.89 11H13a1 1 0 0 0 1-1V9a1 1 0 0 0-1-1h-1.11l-.436-1.286A1 1 0 0 0 10.506 6h-.557a1 1 0 0 0-.948.714L8.565 8H7.435L7 6.714A1 1 0 0 0 6.052 6h-.557a1 1 0 0 0-.948.714M6.724 9.5 6.27 11h-.48L5.335 9.5h1.389m3.553 0h1.389l-.455 1.5h-.479zm-5 1L4.822 9H3.5v1.5zm9 0V9h-1.323l-.455 1.5z"/></svg>' },
  { id: 'backup', label: 'Backup', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg>' },
  { id: 'advanced', label: 'Advanced', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33h.09a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82v.09a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/></svg>' },
  { id: 'logs', label: 'Logs', icon: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" fill="currentColor" viewBox="0 0 16 16"><path d="M14 4.5V14a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V2a2 2 0 0 1 2-2h5.5zm-3 0A1.5 1.5 0 0 1 9.5 3V1H4a1 1 0 0 0-1 1v12a1 1 0 0 0 1 1h8a1 1 0 0 0 1-1V4.5z"/><path d="M4.5 12.5A.5.5 0 0 1 5 12h3a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 10h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 8h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 6h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5m0-2A.5.5 0 0 1 5 4h6a.5.5 0 0 1 0 1H5a.5.5 0 0 1-.5-.5"/></svg>' },
];
const settingsTabs = computed(() =>
  allSettingsTabs.filter(t => {
    if (t.id === 'firmware') return serverState.displayFirmware;
    if (t.id === 'config') return serverState.displayConfig;
    return true;
  })
);


// Immediately reflect Default G-Code Preview changes in the live viewport
watch(defaultView, (newView) => {
  viewport.value = newView;
});


// Color customization (from settings store)
const accentColor = ref(initialSettings?.accentColor || '#1abc9c');
const gradientColor = ref(initialSettings?.gradientColor || '#34d399');
const overlayOpacity = ref(initialSettings?.overlayOpacity ?? 100);

const currentGradient = computed(() => {
  return `linear-gradient(135deg, ${accentColor.value} 0%, ${gradientColor.value} 100%)`;
});

// Tool settings
const toolCount = ref(initialSettings?.tool?.count ?? 0);
const toolSource = ref(initialSettings?.tool?.source ?? null);
// Footer controls are gated off only when a plugin tool-changer
// actively owns the settings. Treat null AND empty string as "no
// owner" so users whose `tool.source` was reset to "" by an older
// build aren't stuck with the controls greyed out.
const toolCountDisabled = computed(() => !!toolSource.value);
const showManualButton = ref(initialSettings?.tool?.manual ?? true);
// Settings → Tool Changer → Tool Numbering: 'slot' (classic, the default) or
// 'toolId'. Decides what M6 T<n> loads and whether the Manual button shows.
const toolNumbering = ref<string>(initialSettings?.tool?.numbering ?? 'slot');
// Refused while a job runs, or when the tool in the spindle has no number in
// the new scheme (the server says why); the old choice stays selected.
const toolNumberingError = ref('');
const selectToolNumbering = async (value: string) => {
  if (toolNumbering.value === value) return;
  const previous = toolNumbering.value;
  toolNumbering.value = value;
  toolNumberingError.value = '';
  const { updateSettings } = await import('./lib/settings-store.js');
  try {
    await updateSettings({ tool: { numbering: value } });
  } catch (error) {
    toolNumbering.value = previous;
    toolNumberingError.value = error instanceof Error ? error.message : String(error);
  }
};
const showTLSButton = ref(initialSettings?.tool?.tls ?? true);
const showProbeButton = ref(initialSettings?.tool?.probe ?? false);
const probeToolNumber = ref<number>(initialSettings?.tool?.probeToolNumber ?? 99);
// Measure the loaded tool after the first home since power-up (core, default
// off: the gantry moving by itself after homing has to be opted into).
const tlsAfterHome = ref(initialSettings?.tlsAfterHome === true);
watch(tlsAfterHome, async (value) => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({ tlsAfterHome: value });
});
const loadedPlugins = ref<Array<{ id: string; name: string }>>([]);

// Computed property to get the friendly plugin name from toolSource
const toolSourceName = computed(() => {
  if (!toolSource.value) return null;
  const plugin = loadedPlugins.value.find(p => p.id === toolSource.value);
  return plugin?.name || toolSource.value;
});

// Park on Pause setting
const useDoorAsPause = ref(initialSettings?.useDoorAsPause ?? false);

// Tips & Tricks: shown at startup unless opted out (Settings > General
// re-enables it); the dialog's own checkbox writes the same setting.
// tipsLastShownId makes the next start pick up at the following tip.
const tipsOnStartup = ref(initialSettings?.tipsOnStartup ?? true);
const tipsLastShownId = ref<number>(Number(initialSettings?.tipsLastShownId ?? 0) || 0);
const showTipsDialog = ref(false);

// Machine setup wizard: auto-opens once on a fresh install (after the
// connection setup), re-run any time from Settings > General.
const setupWizardCompleted = ref(initialSettings?.setupWizardCompleted ?? false);
const showSetupWizard = ref(false);
const openSetupWizard = () => { showSettings.value = false; showSetupWizard.value = true; };
const onSetupWizardClosed = (completed: boolean) => {
  showSetupWizard.value = false;
  if (completed) setupWizardCompleted.value = true;
};
const openTips = () => { showTipsDialog.value = true; };
const onTipsClosed = async (lastShownId: number | null) => {
  showTipsDialog.value = false;
  if (lastShownId == null || lastShownId === tipsLastShownId.value) return;
  tipsLastShownId.value = lastShownId;
  try {
    const { updateSettings } = await import('./lib/settings-store.js');
    await updateSettings({ tipsLastShownId: lastShownId });
  } catch (err) { console.error('Failed to save last shown tip:', err); }
};
watch(tipsOnStartup, async (value) => {
  try {
    const { updateSettings } = await import('./lib/settings-store.js');
    await updateSettings({ tipsOnStartup: value });
  } catch (err) { console.error('Failed to save tips setting:', err); }
});

// Home Location setting
const homeLocation = ref(initialSettings?.homeLocation ?? 'back-left');

// Units preference setting
const unitsPreference = ref(initialSettings?.unitsPreference ?? 'metric');
const showUnitsConfirmDialog = ref(false);
const pendingUnitsChange = ref<'metric' | 'imperial' | null>(null);

// Connection settings (from settings store)
const initialConnection = initialSettings?.connection;
const initialBaudRate = initialConnection?.baudRate ?? 115200;
const connectionSettings = reactive({
  type: initialConnection?.type === 'ethernet' || initialConnection?.type === 'websocket' ? 'Ethernet' : 'USB',
  protocol: initialConnection?.type === 'websocket' ? 'websocket' : 'telnet',
  baudRate: initialBaudRate.toString(),
  ipAddress: initialConnection?.ip || '192.168.5.1',
  port: initialConnection?.port ?? 23,
  serverPort: initialConnection?.serverPort ?? 8090,
  usbPort: initialConnection?.usbPort || '',
  remoteControlEnabled: initialSettings?.remoteControl?.enabled ?? false
});
// Last port the server has on disk. The input commits on blur only when
// the value differs from this and passes the server-side availability check.
const savedServerPort = ref<number>(initialConnection?.serverPort ?? 8090);
const serverPortStatus = ref<{ kind: 'error' | 'success'; text: string } | null>(null);

// Setup dialog connection settings (separate from main settings)

// Console settings
const consoleSettings = reactive({
  autoClearConsole: initialSettings?.autoClearConsole ?? true,
  debugLogging: initialSettings?.debugLogging ?? false
});

// Stop deceleration delay (pause before soft reset)
const pauseBeforeStop = ref(initialSettings?.pauseBeforeStop ?? 500);
const workOffsetAfterReset = ref(initialSettings?.workOffsetAfterReset ?? 'ask');

const pollingInterval = ref(initialSettings?.pollingInterval ?? 100);

// Safe Z Height setting (stored in mm on server, displayed in user's preferred units)
const safeZHeightRaw = initialSettings?.safeZHeight ?? -5;
const safeZHeight = ref(unitsPreference.value === 'imperial' ? mmToInches(safeZHeightRaw) : safeZHeightRaw);
const safeZMin = computed(() => unitsPreference.value === 'imperial' ? -0.4 : -10);
const safeZStep = computed(() => unitsPreference.value === 'imperial' ? 0.01 : 0.1);

const saveSafeZHeight = async () => {
  const isImperial = unitsPreference.value === 'imperial';
  const min = safeZMin.value;
  safeZHeight.value = Math.max(min, Math.min(0, safeZHeight.value));
  const valueMm = isImperial ? inchesToMm(safeZHeight.value) : safeZHeight.value;
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({ safeZHeight: valueMm });
};

// Screen rotation (kiosk only)
const kioskInitData = getInitData();
const isKiosk = ref(kioskInitData?.isKiosk ?? false);
// On the kiosk there is no browser to hand a link to and no way to dismiss a
// window that opens over the controls, so every outbound link — anchors,
// window.open, and anchors generated later from release notes — is turned into
// a QR code instead. Installed once here rather than per call site.
if (isKiosk.value) installKioskLinkInterceptor();
const screenRotation = ref(kioskInitData?.screenRotation ?? 'normal');
const selectedRotation = ref(kioskInitData?.screenRotation ?? 'normal');
const rotationApplying = ref(false);
const rotationStatus = ref('');

async function applyRotation() {
  rotationApplying.value = true;
  rotationStatus.value = '';
  try {
    const response = await fetch(`${api.baseUrl}/api/rotation`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ rotation: selectedRotation.value })
    });
    if (!response.ok) {
      const err = await response.json().catch(() => ({ error: 'Failed to set rotation' }));
      throw new Error(err.error || 'Failed to set rotation');
    }
    const result = await response.json();
    screenRotation.value = result.rotation;
  } catch (err: any) {
    rotationStatus.value = `Error: ${err.message}`;
  } finally {
    rotationApplying.value = false;
  }
}

// Helper function to compute OFF command based on ON command
// Off command for an output's on command; see lib/aux-outputs.
const getOffCommand = (onCommand: string): string => auxOffCommand(onCommand);

// TLS index assignment (probe is always 0)
const tlsIndex = ref<number>(initialSettings?.tlsIndex ?? 0);

// At least 1 option (0); more if PROBES=N reported by firmware
const probeOptionCount = computed(() => Math.max(1, store.status.probeCount));

const saveTlsIndex = async () => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({ tlsIndex: tlsIndex.value });
};

// Auxiliary Outputs settings (formerly I/O Switches)
// Convert old format to new array format for backward compatibility
const loadAuxOutputs = () => {
  const saved = initialSettings?.auxOutputs;
  if (Array.isArray(saved) && saved.length > 0) {
    return saved.map((item, index) => ({
      id: item.id || `aux-${index}`,
      enabled: item.enabled ?? true,
      name: item.name || `Output ${index + 1}`,
      on: item.on || 'M8',
      holdToActivate: item.holdToActivate ?? false,
      quickSec: auxQuickSec(item.quickSec),
    }));
  }
  // Migrate from old ioSwitches format
  const oldFormat = initialSettings?.ioSwitches;
  if (oldFormat) {
    const outputs = [];
    if (oldFormat.flood) {
      outputs.push({
        id: 'flood',
        enabled: oldFormat.flood.enabled ?? true,
        name: oldFormat.flood.name || 'Flood',
        on: oldFormat.flood.on || 'M8',
        holdToActivate: false,
        quickSec: 0,
      });
    }
    if (oldFormat.mist) {
      outputs.push({
        id: 'mist',
        enabled: oldFormat.mist.enabled ?? true,
        name: oldFormat.mist.name || 'Mist',
        on: oldFormat.mist.on || 'M7',
        holdToActivate: false,
        quickSec: 0,
      });
    }
    if (outputs.length > 0) return outputs;
  }
  // Default outputs
  return [
    { id: 'flood', enabled: true, name: 'Flood', on: 'M8', holdToActivate: false, quickSec: 0 },
    { id: 'mist', enabled: true, name: 'Mist', on: 'M7', holdToActivate: false, quickSec: 0 },
  ];
};

const auxOutputs = reactive(loadAuxOutputs());

// Auxiliary Output being edited in AuxOutputDialog: its index, -1 for a new
// one, null when the dialog is closed.
const editingAuxIndex = ref<number | null>(null);
const auxEditState = reactive<AuxOutputForm>({
  name: '',
  on: '',
  holdToActivate: false,
  quickSec: 0,
});

const availableOnCommands = computed(() => {
  const commands = [
    { value: 'M8', label: 'M8' },
    { value: 'M7', label: 'M7' }
  ];
  const outputPins = store.status.outputPins || 0;
  for (let i = 0; i < outputPins; i++) {
    commands.push({ value: `M64 P${i}`, label: `M64 P${i}` });
  }
  // Wireless I/O outputs, once one is paired.
  if (bridgePaired.value) {
    for (let i = 0; i < BRIDGE_OUTPUT_COUNT; i++) {
      commands.push({ value: bridgeOnCommand(i), label: auxCommandLabel(bridgeOnCommand(i)) });
    }
  }
  // Outputs that plugins added.
  for (const output of pluginOutputs.list) {
    commands.push({ value: pluginOnCommand(output.pluginId, output.id), label: output.name });
  }
  return commands;
});

// Readable name for a command in the table: bridge outputs show as
// "Wireless I/O OUT1" rather than their (DONGLE:…) sentinel.
const auxCommandLabel = (command: string): string => {
  // A plugin's output shows under the name the plugin gave it (its id while the plugin is off).
  const pluginRef = pluginOutputRef(command);
  if (pluginRef) return findPluginOutput(command)?.name ?? pluginRef.id;
  const index = bridgeOutputIndex(command) ?? bridgeOutputIndex((command || '').replace(/ 0\)$/, ' 1)'));
  return index === null ? command : `Wireless I/O OUT${index + 1}`;
};

// The off command, shown under the on command when it reads differently
// (a Wireless I/O output is the same OUTn both ways).
const auxOffLabel = (on: string): string => {
  const off = auxCommandLabel(getOffCommand(on));
  return off && off !== auxCommandLabel(on) ? off : '';
};

// Is an Wireless I/O paired with the Wireless USB?
const bridgePaired = ref(false);
const refreshBridgePaired = async () => {
  try {
    const res = await fetch(`${api.baseUrl}/api/dongle/devices`);
    if (!res.ok) return;
    const devices = await res.json();
    bridgePaired.value = Array.isArray(devices) && devices.some((dv: any) => dv?.name === BRIDGE_DEVICE);
  } catch {
    // Keep the last answer; the list just won't offer bridge outputs.
  }
};

const startAuxEdit = (index: number) => {
  editingAuxIndex.value = index;
  auxEditState.name = auxOutputs[index].name;
  auxEditState.on = auxOutputs[index].on;
  auxEditState.holdToActivate = auxOutputs[index].holdToActivate ?? false;
  auxEditState.quickSec = auxQuickSec(auxOutputs[index].quickSec);
};

const cancelAuxEdit = () => {
  editingAuxIndex.value = null;
};

const saveAuxOutputs = async () => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    auxOutputs: auxOutputs.map(o => ({
      id: o.id,
      enabled: o.enabled,
      name: o.name,
      on: o.on,
      holdToActivate: o.holdToActivate ?? false,
      quickSec: auxQuickSec(o.quickSec),
    }))
  });
};

const saveAuxEdit = async (value: AuxOutputForm) => {
  const index = editingAuxIndex.value;
  if (index === null) return;
  const fields = {
    name: value.name || `Output ${index === -1 ? auxOutputs.length + 1 : index + 1}`,
    on: value.on,
    holdToActivate: value.holdToActivate,
    quickSec: auxQuickSec(value.quickSec),
  };
  if (index === -1) auxOutputs.push({ id: `aux-${Date.now()}`, enabled: true, ...fields });
  else Object.assign(auxOutputs[index], fields);

  await saveAuxOutputs();
  editingAuxIndex.value = null;
};

// Add Output opens the dialog empty; nothing is saved until Save.
const addAuxOutput = () => {
  editingAuxIndex.value = -1;
  auxEditState.name = `Output ${auxOutputs.length + 1}`;
  auxEditState.on = 'M8';
  auxEditState.holdToActivate = false;
  auxEditState.quickSec = 0;
};

const deleteEditingAux = async () => {
  const index = editingAuxIndex.value;
  editingAuxIndex.value = null;
  if (index === null || index < 0) return;
  auxOutputs.splice(index, 1);
  await saveAuxOutputs();
};

// Firmware settings
const firmwareData = ref(null);
const isFirmwareLoading = ref(false);
const firmwareError = ref(null);
const firmwareSearchQuery = ref('');
const firmwareChanges = ref({}); // Track pending changes: { settingId: newValue }
const importSummary = ref(null); // { changed: number, total: number }

const AXIS_BIT_LABELS = ['X', 'Y', 'Z'];
const axisCount = computed(() => {
  const settings = firmwareData.value?.settings;
  if (!settings) return 0;

  let detected = 0;
  AXIS_BIT_LABELS.forEach((_, index) => {
    const settingId = (130 + index).toString();
    if (settings[settingId] !== undefined) {
      detected = index + 1;
    }
  });

  return detected;
});

// USB ports
const availableUsbPorts = ref([]);

// IP validation
const isValidIP = ref(true);

// Setup validation

// Main settings validation
const mainValidation = reactive({
  usbPort: true,
  ipAddress: true,
  port: true
});

// Custom dropdown states
const mainUsbDropdownOpen = ref(false);

// Load available USB ports
const loadUsbPorts = async () => {
  try {
    const response = await fetch(`${getApiBaseUrl()}/api/usb-ports`);
    if (response.ok) {
      const ports = await response.json();
      return ports;
    }
  } catch (error) {
    console.error('Error loading USB ports:', error);
  }
  return [];
};

const loadMainUsbPorts = async () => {
  availableUsbPorts.value = await loadUsbPorts();
};

const onProtocolChange = () => {
  connectionSettings.port = connectionSettings.protocol === 'websocket' ? 81 : 23;
};





// Custom dropdown functions

const selectMainUsbPort = (port) => {
  connectionSettings.usbPort = port.path;
  mainUsbDropdownOpen.value = false;

  // USB port is always valid (empty = Auto-Detect)
  if (connectionSettings.type === 'USB') {
    mainValidation.usbPort = true;
  }
};


const getSelectedMainPortDisplay = () => {
  if (!connectionSettings.usbPort) return 'Auto-Detect';
  const port = availableUsbPorts.value.find(p => p.path === connectionSettings.usbPort);
  return port ? port.path : connectionSettings.usbPort;
};

// Close dropdowns when clicking outside
const handleClickOutside = (event) => {
  const target = event.target;
  if (!target.closest('.custom-dropdown')) {
    mainUsbDropdownOpen.value = false;
  }
};

// Add click outside listener
onMounted(() => {
  document.addEventListener('click', handleClickOutside);

  window.addEventListener('message', (event) => {
    if (event.data.type === 'show-modal') {
      showPluginModal.value = true;
      pluginModalContent.value = event.data.content;
      pluginModalClosable.value = event.data.closable !== false;
    } else if (event.data.type === 'close-modal') {
      dismissPluginModal();
    } else if (event.data.type === 'send-command') {
      api.sendCommandViaWebSocket({
        command: event.data.command,
        displayCommand: event.data.displayCommand
      });
    }
  });

  api.on('plugin:show-modal', (data: any) => {
    showPluginModal.value = true;
    pluginModalContent.value = data.content;
    pluginModalClosable.value = data.closable !== false;
  });

  refreshBridgePaired();
  watchPluginOutputs();
  watchDustBoot();
  api.on('dongle:device-changed', refreshBridgePaired);
  api.on('plugin:close-modal', () => {
    showPluginModal.value = false;
  });

  // Listen for $NCSENDER_CLEAR_MSG command result to close modal on all clients
  api.on('cnc-command-result', (data: any) => {
    if (data.command === '$NCSENDER_CLEAR_MSG' && data.status === 'success') {
      showPluginModal.value = false;
    }
  });

  // Listen for firmware flash events
  api.on('flash:progress', (data: { value: number; total: number }) => {
    firmwareFlashState.value.progress = data.value;
    firmwareFlashState.value.total = data.total;
  });

  api.on('flash:message', (data: { type: string; content: string }) => {
    addFlashMessage(data.type?.toLowerCase() || 'info', data.content);
  });

  api.on('flash:end', () => {
    firmwareFlashState.value.isFlashing = false;
    firmwareFlashState.value.status = 'success';
    firmwareFlashState.value.progress = firmwareFlashState.value.total;
    addFlashMessage('success', 'Firmware flash completed! Please reconnect your device.');
  });

  api.on('flash:error', (data: { error: string }) => {
    firmwareFlashState.value.isFlashing = false;
    firmwareFlashState.value.status = 'error';
    addFlashMessage('error', `Flash error: ${data.error || 'Unknown error'}`);
  });

  // Check if there's a persisted modal in settings and restore it
  const settings = getSettings();
  if (settings?.pluginMessage?.modalPayload) {
    showPluginModal.value = true;
    pluginModalContent.value = settings.pluginMessage.modalPayload.content;
    pluginModalClosable.value = settings.pluginMessage.modalPayload.closable !== false;

    // Directly execute scripts from the persisted modal content.
    // ModalDialog's executeScripts() relies on v-html + Teleport + Transition
    // timing which is unreliable on restore. Extract and run the script here.
    const scriptMatch = settings.pluginMessage.modalPayload.content.match(/<script>([\s\S]*?)<\/script>/i);
    if (scriptMatch && scriptMatch[1]) {
      const s = document.createElement('script');
      s.textContent = scriptMatch[1];
      document.head.appendChild(s);
      document.head.removeChild(s);
    }
  }

  window.addEventListener('settings-changed', (event: Event) => {
    const detail = (event as CustomEvent)?.detail;
    if (detail?.jog) {
      if (typeof detail.jog.stepSize === 'number') {
        jogConfig.stepSize = detail.jog.stepSize;
      }
      if (typeof detail.jog.feedRate === 'number') {
        jogConfig.feedRate = detail.jog.feedRate;
      }
    }
    // "Always switch back" picked in the work offset popup, on any screen.
    if (typeof detail?.workOffsetAfterReset === 'string') {
      workOffsetAfterReset.value = detail.workOffsetAfterReset;
    }
    // Update debug logging state when settings change
    if (typeof detail?.debugLogging === 'boolean') {
      setDebugEnabled(detail.debugLogging);
    }
    // Update tool settings when changed (from server broadcast)
    if (detail?.tool) {
      if (Number.isInteger(detail.tool.probeToolNumber) && detail.tool.probeToolNumber > 0) {
        probeToolNumber.value = detail.tool.probeToolNumber;
      }
      if (typeof detail.tool.count === 'number') {
        // Only set the suppression flag if the assignment will
        // actually change the ref — otherwise Vue won't fire the
        // toolCount watcher, the flag stays set, and the user's NEXT
        // genuine change gets silently swallowed (which made the
        // Magazine Size dropdown feel hit-or-miss).
        if (detail.tool.count !== toolCount.value) {
          _toolCountFromBroadcast = true;
          toolCount.value = detail.tool.count;
        }
      }
      if (detail.tool.source !== undefined) {
        toolSource.value = detail.tool.source;
      }
    }
    if (detail?.unitsPreference) {
      unitsPreference.value = detail.unitsPreference;
    }
    // Apply accent/gradient color changes from other clients
    if (detail?.accentColor || detail?.gradientColor) {
      if (detail.accentColor) accentColor.value = detail.accentColor;
      if (detail.gradientColor) gradientColor.value = detail.gradientColor;
      applyColors();
    }
    if (detail?.overlayOpacity !== undefined) {
      overlayOpacity.value = detail.overlayOpacity;
      applyOverlayOpacity();
    }
  });
});

onUnmounted(() => {
  document.removeEventListener('click', handleClickOutside);
  if (bluetoothPollInterval) {
    clearInterval(bluetoothPollInterval);
  }
});

const openSettings = async () => {
  showSettings.value = true;

  // Reload settings from backend
  try {
    // Refresh the settings store so all components get the latest settings
    const { loadSettings, getSettings } = await import('./lib/settings-store.js');
    await loadSettings();

    const freshSettings = getSettings();
    if (freshSettings && freshSettings.connection) {
      // Update connection settings with fresh data from nested connection object
      const conn = freshSettings.connection;
      connectionSettings.type = conn.type === 'usb' ? 'USB' : 'Ethernet';
      connectionSettings.protocol = conn.protocol || 'telnet';
      connectionSettings.baudRate = conn.baudRate?.toString() || '115200';
      connectionSettings.ipAddress = conn.ip || '192.168.5.1';
      connectionSettings.port = conn.port || 23;
      connectionSettings.serverPort = conn.serverPort || 8090;
      savedServerPort.value = connectionSettings.serverPort;
      connectionSettings.usbPort = conn.usbPort || '';
    }
  } catch (error) {
    console.error('Failed to reload settings:', error);
  }

  // Load USB ports if connection type is USB
  if (connectionSettings.type === 'USB') {
    await loadMainUsbPorts();
  }
};

const closeSettings = () => {
  // Clear any pending firmware changes
  clearFirmwareChanges();
  // Close the dialog
  showSettings.value = false;
};

const loadFirmwareData = async ({ refresh = false, force = false } = {}) => {
  try {
    // Clear data when force refreshing to show loading state
    if (force) {
      firmwareData.value = null;
      firmwareChanges.value = {};
    }
    isFirmwareLoading.value = true;
    firmwareError.value = null;

    // GET endpoint now handles everything: checks file, queries controller if needed
    const data = await api.getFirmwareSettings({ refresh, force });
    firmwareData.value = data;
  } catch (error) {
    console.error('Error loading firmware data:', error);
    firmwareError.value = error.message;
  } finally {
    isFirmwareLoading.value = false;
  }
};

const refreshFirmwareData = () => {
  loadFirmwareData({ force: true });
};

// Load firmware data when firmware tab is opened
watch(activeTab, (newTab) => {
  if (newTab === 'firmware' && !isFirmwareLoading.value) {
    loadFirmwareData();
  }

  // Reload keyboard bindings when keyboard tab is opened (to pick up new macros)
  if (newTab === 'keyboard') {
    keyBindingStore.reload();
  }
});

// Also reload firmware when settings dialog opens while already on the firmware tab
watch(showSettings, (isOpen) => {
  if (isOpen && activeTab.value === 'firmware' && !isFirmwareLoading.value) {
    loadFirmwareData();
  }
});

// Check if there are pending firmware changes
const hasFirmwareChanges = computed(() => {
  return Object.keys(firmwareChanges.value).length > 0;
});

// Computed property to filter firmware settings based on search query
const filteredFirmwareSettings = computed(() => {
  if (!firmwareData.value || !firmwareData.value.settings) {
    return [];
  }

  const settings = Object.values(firmwareData.value.settings)
    .map((setting) => ({
      ...setting,
      id: setting.id.toString()
    }))
    .filter((setting) => {
      // Skip settings with dataType 7 (bitfield) that don't have a format
      // These show as raw bitwise values which are not useful
      if (setting.dataType === 7 && !setting.format) {
        return false;
      }

      // Skip bitfield settings where all bits are N/A
      if (setting.format && typeof setting.format === 'string') {
        const bits = setting.format.split(',').map(b => b.trim());
        const allNA = bits.every(bit => bit === 'N/A' || bit === '');
        if (allNA) {
          return false;
        }
      }

      return true;
    });

  if (!firmwareSearchQuery.value) {
    return settings.sort((a, b) => parseInt(a.id) - parseInt(b.id));
  }

  const query = firmwareSearchQuery.value.toLowerCase();
  return settings.filter((setting) => {
    return (
      setting.id.includes(query) ||
      setting.name && setting.name.toLowerCase().includes(query) ||
      setting.group && setting.group.name && setting.group.name.toLowerCase().includes(query)
    );
  }).sort((a, b) => parseInt(a.id) - parseInt(b.id));
});

const getHalDetail = (setting: any, index: number): string | undefined => {
  if (!setting || !Array.isArray(setting.halDetails)) {
    return undefined;
  }

  const value = setting.halDetails[index];
  return typeof value === 'string' ? value : undefined;
};

const isNamedBitfield = (setting: any): boolean => {
  if (!setting || !setting.format) {
    return false;
  }

  const halType = getHalDetail(setting, 2)?.toLowerCase();
  return (halType && halType.includes('bitfield')) || setting.dataType === 2;
};

const isRadioSetting = (setting: any): boolean => {
  if (!setting || setting.dataType !== 3) {
    return false;
  }

  if (typeof setting.format !== 'string') {
    return false;
  }

  const options = setting.format
    .split(',')
    .map(option => option.trim())
    .filter(Boolean);

  return options.length > 0;
};

const getRadioOptions = (setting: any): Array<{ label: string; value: string }> => {
  if (!setting || typeof setting.format !== 'string') {
    return [];
  }

  return setting.format
    .split(',')
    .map(option => option.trim())
    .filter(Boolean)
    .map((label, index) => ({ label, value: index.toString() }));
};

const isAxisBitfield = (setting: any): boolean => {
  if (!setting) {
    return false;
  }

  const halType = getHalDetail(setting, 2)?.toLowerCase();
  const halGroup = getHalDetail(setting, 3)?.toLowerCase();
  const hasFormat = typeof setting.format === 'string' && setting.format.trim().length > 0;

  return halType === 'bitfield' && !hasFormat && (halGroup === 'axes' || halGroup === 'axis');
};

const getAxisBitLabels = (setting: any): string[] => {
  const changeValue = firmwareChanges.value[setting?.id];
  const valuesToInspect = [changeValue, setting?.value, setting?.max];
  let maxValue = 0;

  for (const raw of valuesToInspect) {
    const parsed = typeof raw === 'string' ? parseInt(raw, 10)
      : typeof raw === 'number' ? raw
        : NaN;

    if (!Number.isNaN(parsed) && parsed > maxValue) {
      maxValue = parsed;
    }
  }

  let bitLength = 0;
  while ((maxValue >> bitLength) > 0) {
    bitLength += 1;
  }

  const inferredAxisCount = axisCount.value > 0 ? axisCount.value : 3;
  const finalCount = Math.min(
    AXIS_BIT_LABELS.length,
    Math.max(bitLength, inferredAxisCount)
  );

  return AXIS_BIT_LABELS.slice(0, finalCount);
};

// Helper function to check if a bit is set
const isBitSet = (value: string | number, bitIndex: number): boolean => {
  const numValue = typeof value === 'string' ? parseInt(value, 10) : value;
  return ((numValue >> bitIndex) & 1) === 1;
};

// Function to toggle a bit in a bitfield setting
const toggleBit = (setting: any, bitIndex: number) => {
  // Get current value (either from pending changes or original value)
  const currentValue = firmwareChanges.value[setting.id] !== undefined
    ? firmwareChanges.value[setting.id]
    : (typeof setting.value === 'string' ? parseInt(setting.value, 10) : (setting.value || 0));

  const newValue = currentValue ^ (1 << bitIndex); // XOR to toggle the bit

  // Track the change
  firmwareChanges.value[setting.id] = newValue;
};

const getBooleanSettingValue = (setting: any): boolean => {
  const pendingValue = firmwareChanges.value[setting?.id];
  const source = pendingValue !== undefined
    ? pendingValue
    : setting?.value;

  if (typeof source === 'boolean') {
    return source;
  }

  if (typeof source === 'number') {
    return source !== 0;
  }

  if (typeof source === 'string') {
    return source === '1' || source.toLowerCase() === 'true';
  }

  return false;
};

const updateBooleanSetting = (setting: any, enabled: boolean) => {
  const numericValue = enabled ? 1 : 0;
  const originalNumeric = (() => {
    if (typeof setting?.value === 'number') {
      return setting.value;
    }
    if (typeof setting?.value === 'string') {
      const parsed = parseInt(setting.value, 10);
      return Number.isNaN(parsed) ? 0 : parsed;
    }
    return 0;
  })();

  if (numericValue === originalNumeric) {
    delete firmwareChanges.value[setting.id];
    return;
  }

  firmwareChanges.value[setting.id] = numericValue;
};

// Function to track numeric setting changes (dataTypes 1-6: integers and float)
const updateNumericSetting = (setting: any, newValue: string) => {
  // Skip if value hasn't changed from original
  if (newValue === setting.value) {
    // Remove from changes if it matches original
    delete firmwareChanges.value[setting.id];
    return;
  }

  // Parse and validate numeric value
  // DataType 6 = float, others (1,3,4,5) are integers
  const numValue = setting.dataType === 6 ? parseFloat(newValue) : parseInt(newValue, 10);

  if (isNaN(numValue)) {
    console.error('Invalid numeric value');
    return;
  }

  // Validate min/max
  // Check halDetails[8] flag: if '1', allow empty/zero even with min value set
  const allowZero = setting.halDetails && setting.halDetails[8] === '1';

  const min = setting.min ? parseFloat(setting.min) : -Infinity;
  const max = setting.max ? parseFloat(setting.max) : Infinity;

  if (allowZero && numValue === 0) {
    // 0 is valid when halDetails[8] = '1' (typically means disabled/unlimited)
  } else if (numValue < min || numValue > max) {
    console.error(`Value must be between ${min} and ${max}${allowZero ? ' (or 0)' : ''}`);
    return;
  }

  // Track the change
  firmwareChanges.value[setting.id] = numValue;
};

const updateStringSetting = (setting: any, newValue: string) => {
  // Skip if value hasn't changed from original
  if (newValue === setting.value) {
    // Remove from changes if it matches original
    delete firmwareChanges.value[setting.id];
    return;
  }

  // Validate min/max length
  const minLength = setting.min ? parseInt(setting.min) : 0;
  const maxLength = setting.max ? parseInt(setting.max) : Infinity;

  if (newValue.length < minLength || newValue.length > maxLength) {
    console.error(`String length must be between ${minLength} and ${maxLength}`);
    return;
  }

  // Track the change
  firmwareChanges.value[setting.id] = newValue;
};

// Update MAC address setting (dataType 7 with format "x(17)")
const updateMacAddress = (setting: any, newValue: string) => {
  // Skip if value hasn't changed from original
  if (newValue === setting.value) {
    // Remove from changes if it matches original
    delete firmwareChanges.value[setting.id];
    return;
  }

  // Validate max length (max value represents max character length for dataType 7)
  const maxLength = setting.max ? parseInt(setting.max) : 17;
  if (newValue.length > maxLength) {
    console.error(`MAC address length cannot exceed ${maxLength} characters`);
    alert(`MAC address length cannot exceed ${maxLength} characters`);
    return;
  }

  // Validate MAC address format (XX:XX:XX:XX:XX:XX or XX-XX-XX-XX-XX-XX)
  const macRegex = /^([0-9A-Fa-f]{2}[:-]){5}([0-9A-Fa-f]{2})$/;

  if (!macRegex.test(newValue)) {
    console.error('Invalid MAC address format. Expected XX:XX:XX:XX:XX:XX');
    alert('Invalid MAC address format. Please use format: XX:XX:XX:XX:XX:XX');
    return;
  }

  // Track the change
  firmwareChanges.value[setting.id] = newValue;
};

// Update G-code string setting (dataType 7 with format "x(127)" or similar)
const updateGcodeString = (setting: any, newValue: string) => {
  // Skip if value hasn't changed from original
  if (newValue === setting.value) {
    // Remove from changes if it matches original
    delete firmwareChanges.value[setting.id];
    return;
  }

  // Validate max length (max value represents max character length for dataType 7)
  const maxLength = setting.max ? parseInt(setting.max) : Infinity;
  if (newValue.length > maxLength) {
    console.error(`G-code string length cannot exceed ${maxLength} characters`);
    alert(`G-code string length cannot exceed ${maxLength} characters`);
    return;
  }

  // Basic validation: ensure it contains valid G-code characters
  // Allow: letters, numbers, spaces, pipes (|), dots (.), minus (-), and other common G-code characters
  const validGcodeRegex = /^[A-Za-z0-9\s|.\-;:()$#*+=\[\]]*$/;

  if (!validGcodeRegex.test(newValue)) {
    console.error('Invalid G-code string. Contains invalid characters.');
    alert('Invalid G-code string. Please use valid G-code characters and | as separator for multiple commands.');
    return;
  }

  // Track the change
  firmwareChanges.value[setting.id] = newValue;
};

// Update IP address setting (dataType 9)
const updateIpAddress = (setting: any, newValue: string) => {
  // Skip if value hasn't changed from original
  if (newValue === setting.value) {
    // Remove from changes if it matches original
    delete firmwareChanges.value[setting.id];
    return;
  }

  // Validate IPv4 address format (0-255.0-255.0-255.0-255)
  const ipRegex = /^((25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)\.){3}(25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)$/;

  if (!ipRegex.test(newValue)) {
    console.error('Invalid IP address format. Expected format: XXX.XXX.XXX.XXX (0-255 for each octet)');
    alert('Invalid IP address format. Please use format: XXX.XXX.XXX.XXX (e.g., 192.168.1.1)');
    return;
  }

  // Track the change
  firmwareChanges.value[setting.id] = newValue;
};

// Submit all pending firmware changes
const submitFirmwareChanges = async () => {
  if (!hasFirmwareChanges.value) {
    return;
  }

  try {
    // Send each change as a $<id>=<value> command
    for (const [settingId, newValue] of Object.entries(firmwareChanges.value)) {
      await api.sendCommand(`$${settingId}=${newValue}`, { meta: { sourceId: 'client' } });

      // Update the local value in firmwareData
      if (firmwareData.value.settings[settingId]) {
        firmwareData.value.settings[settingId].value = newValue.toString();
      }
    }

    // Clear changes and import summary after successful submission
    firmwareChanges.value = {};
    importSummary.value = null;

    console.log('Firmware settings updated successfully');
  } catch (error) {
    console.error('Error submitting firmware changes:', error);
    alert('Failed to update firmware settings: ' + error.message);
  }
};

// Clear/abandon pending firmware changes
const clearFirmwareChanges = () => {
  firmwareChanges.value = {};
  importSummary.value = null;
};

// Export firmware settings to GRBL text format
// Kiosk detection + shared drive picker state (used by firmware export).
// Kept up here in App.vue since the firmware Export button lives here and
// the tab isn't its own component.
const { isKiosk: isFirmwareKiosk } = useKioskDetection();
const showFirmwareDrivePicker = ref(false);
const firmwareExportFilename = computed(() => `firmware-settings-${new Date().toISOString().split('T')[0]}.txt`);

const buildFirmwareExportText = () => {
  if (!firmwareData.value) return null;
  const lines = [];
  for (const [id, setting] of Object.entries(firmwareData.value.settings)) {
    lines.push(`$${id}=${setting.value}`);
  }
  return lines.join('\n');
};

const exportFirmwareSettings = () => {
  const text = buildFirmwareExportText();
  if (text === null) return;

  // Kiosk: no browser download — open picker so it lands on a USB.
  if (isFirmwareKiosk.value) {
    showFirmwareDrivePicker.value = true;
    return;
  }

  const blob = new Blob([text], { type: 'text/plain' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = firmwareExportFilename.value;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
  URL.revokeObjectURL(url);
};

const saveFirmwareToPath = async ({ targetPath, filename }) => {
  const text = buildFirmwareExportText();
  if (text === null) return { success: false, error: 'Firmware data not loaded' };
  const res = await fetch(`${window.location.origin}/api/external-drives/write`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      targetPath,
      filename: filename || firmwareExportFilename.value,
      content: text,
    }),
  });
  const data = await res.json().catch(() => null);
  if (!res.ok || !data) {
    return { success: false, error: (data && data.error) || `Save failed (HTTP ${res.status})` };
  }
  return data;
};

const onFirmwareSavedToDrive = () => {
  showFirmwareDrivePicker.value = false;
};

// Import firmware settings from JSON or GRBL text format
const importFirmwareSettings = () => {
  const input = document.createElement('input');
  input.type = 'file';
  input.accept = '.json,.grbl,.txt';

  input.onchange = async (e) => {
    const file = e.target.files[0];
    if (!file) return;

    try {
      const text = await file.text();
      let importedSettings = {};

      // Auto-detect format: try JSON first, then fallback to GRBL text format
      try {
        // Try parsing as JSON
        importedSettings = JSON.parse(text);
      } catch (jsonError) {
        // Not JSON, parse as GRBL text format ($<id>=<value>)
        const lines = text.split('\n');
        for (const line of lines) {
          const trimmed = line.trim();
          // Skip empty lines and comments
          if (!trimmed || trimmed.startsWith('#') || trimmed.startsWith(';')) {
            continue;
          }

          // Match $<id>=<value> format
          const match = trimmed.match(/^\$(\d+)\s*=\s*(.+)$/);
          if (match) {
            const id = match[1];
            const value = match[2].trim();
            importedSettings[id] = value;
          }
        }

        // If no valid settings were parsed, throw error
        if (Object.keys(importedSettings).length === 0) {
          throw new Error('No valid settings found in file. Expected format: $1=value or JSON');
        }
      }

      // Track only changes that differ from current values
      let changesCount = 0;
      for (const [id, value] of Object.entries(importedSettings)) {
        if (firmwareData.value.settings[id]) {
          const currentValue = firmwareData.value.settings[id].value;
          // Only track if the value is different
          if (String(value) !== String(currentValue)) {
            firmwareChanges.value[id] = value;
            changesCount++;
          }
        }
      }

      // Show summary in footer
      importSummary.value = {
        changed: changesCount,
        total: Object.keys(importedSettings).length
      };
    } catch (error) {
      console.error('Error importing settings:', error);
      alert('Failed to import settings: ' + error.message);
    }
  };

  input.click();
};

const updateAccentColor = (color: string) => {
  accentColor.value = color;
  applyColors();
};

const updateGradientColor = (color: string) => {
  gradientColor.value = color;
  applyColors();
};

const applyColors = () => {
  const root = document.documentElement;
  root.style.setProperty('--color-accent', accentColor.value);
  root.style.setProperty('--color-gradient', gradientColor.value);
  root.style.setProperty('--gradient-accent', currentGradient.value);
  // Notify listeners (e.g., 3D viewport) that accent color changed
  try {
    window.dispatchEvent(new CustomEvent('accent-color-change', { detail: { color: accentColor.value } }));
  } catch {}
};

const saveColors = async () => {
  applyColors();
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    accentColor: accentColor.value,
    gradientColor: gradientColor.value
  });
};

const resetColors = async () => {
  const defaultAccent = '#1abc9c';
  const defaultGradient = '#34d399';

  accentColor.value = defaultAccent;
  gradientColor.value = defaultGradient;
  applyColors();

  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    accentColor: defaultAccent,
    gradientColor: defaultGradient
  });
};

const applyOverlayOpacity = () => {
  const value = Number(overlayOpacity.value);
  overlayOpacity.value = Number.isFinite(value) ? Math.min(100, Math.max(50, Math.round(value / 10) * 10)) : 100;
  document.documentElement.style.setProperty('--overlay-alpha', `${overlayOpacity.value}%`);
  window.dispatchEvent(new CustomEvent('overlay-opacity-change'));
};

const saveOverlayOpacity = async () => {
  applyOverlayOpacity();
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    overlayOpacity: Number(overlayOpacity.value)
  });
};

// Guard flag to prevent settings-changed broadcast from echoing a PATCH back
let _toolCountFromBroadcast = false;

// Watch toolCount and save changes (server will broadcast to all clients)
// Only allow changes if not controlled by a plugin
watch(toolCount, async (newValue) => {
  if (_toolCountFromBroadcast) {
    _toolCountFromBroadcast = false;
    return;
  }
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    tool: {
      count: newValue,
      source: null
    }
  });
});

// Watch showManualButton and save changes
watch(showManualButton, async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    tool: {
      manual: newValue
    }
  });
});

// Watch showTLSButton and save changes
watch(showTLSButton, async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    tool: {
      tls: newValue
    }
  });
});

// Watch showProbeButton and save changes
watch(showProbeButton, async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    tool: {
      probe: newValue
    }
  });
});

// Event handlers for Tools tab controls
const handleToolCountUpdate = async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  toolCount.value = newValue;
};

const handleShowManualButtonUpdate = async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  showManualButton.value = newValue;
};

const handleShowTLSButtonUpdate = async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  showTLSButton.value = newValue;
};

const handleShowProbeButtonUpdate = async (newValue) => {
  // Block changes when an active plugin owns the tool source. Treat
  // both null AND "" as "no owner" — older builds persisted "" on
  // plugin disable and would otherwise lock the controls forever.
  if (toolSource.value) {
    return;
  }
  showProbeButton.value = newValue;
};

// Watch useDoorAsPause and save changes
watch(useDoorAsPause, async (newValue) => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    useDoorAsPause: newValue
  });
});

// Save home location changes
const saveHomeLocation = async () => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    homeLocation: homeLocation.value
  });
};

// Save pause before stop setting
const savePauseBeforeStop = async () => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    pauseBeforeStop: Number(pauseBeforeStop.value)
  });
};

const saveWorkOffsetAfterReset = async () => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({ workOffsetAfterReset: workOffsetAfterReset.value });
};

const savePollingInterval = async () => {
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    pollingInterval: Number(pollingInterval.value)
  });
};

// Watch debugLogging and save changes
watch(() => consoleSettings.debugLogging, async (newValue) => {
  const { updateSettings } = await import('./lib/settings-store.js');
  setDebugEnabled(newValue);
  await updateSettings({
    debugLogging: newValue
  });
});

// Convert Safe Z Height display value when units change
watch(unitsPreference, (newUnits, oldUnits) => {
  if (newUnits === oldUnits) return;
  if (newUnits === 'imperial') {
    safeZHeight.value = parseFloat(mmToInches(safeZHeight.value).toFixed(3));
  } else {
    safeZHeight.value = parseFloat(inchesToMm(safeZHeight.value).toFixed(1));
  }
});

// Set units preference
const setUnits = async (units) => {
  pendingUnitsChange.value = units;
  showUnitsConfirmDialog.value = true;
};

const confirmUnitsChange = async () => {
  const units = pendingUnitsChange.value;
  if (!units) return;

  unitsPreference.value = units;
  const { updateSettings } = await import('./lib/settings-store.js');
  await updateSettings({
    unitsPreference: units
  });

  // Send G20 (imperial) or G21 (metric) command to controller
  const gcode = units === 'imperial' ? 'G20' : 'G21';
  const displayCommand = units === 'imperial' ? 'G20 (Switching to imperial)' : 'G21 (Switching to metric)';
  try {
    await api.sendCommandViaWebSocket({
      command: gcode,
      displayCommand: displayCommand,
      meta: { sourceId: 'client' }
    });
  } catch (error) {
    console.error('Failed to send unit command to controller:', error);
  }

  showUnitsConfirmDialog.value = false;
  pendingUnitsChange.value = null;
};

const validateIP = () => {
  if (connectionSettings.type === 'USB') {
    isValidIP.value = true;
    return;
  }

  const ipRegex = /^(?:(?:25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)\.){3}(?:25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)$/;
  isValidIP.value = ipRegex.test(connectionSettings.ipAddress);
};





const toggleRemoteControl = async (value: boolean) => {
  connectionSettings.remoteControlEnabled = value;
  try {
    const { updateSettings } = await import('./lib/settings-store.js');
    await updateSettings({ remoteControl: { enabled: value } });
  } catch (error) {
    console.error('Failed to toggle remote control:', error);
    connectionSettings.remoteControlEnabled = !value;
  }
};

// Commit the remote-control port when the field loses focus. The server
// checks that the port is numeric, unprivileged and not already bound by
// another program before we persist it; an invalid value stays in the box
// with the reason shown underneath, and nothing is saved.
const commitServerPort = async () => {
  const port = parseInt(String(connectionSettings.serverPort), 10);
  if (port === savedServerPort.value) {
    serverPortStatus.value = null;
    return;
  }
  if (!Number.isInteger(port) || port < 1024 || port > 65535) {
    serverPortStatus.value = { kind: 'error', text: 'Port must be a number between 1024 and 65535.' };
    return;
  }
  try {
    const res = await fetch(`${api.baseUrl}/api/server-port/check?port=${port}`);
    const check = await res.json();
    if (!check.valid || !check.available) {
      serverPortStatus.value = { kind: 'error', text: check.reason || `Port ${port} is not available.` };
      return;
    }
    const { updateSettings } = await import('./lib/settings-store.js');
    await updateSettings({ connection: { serverPort: port } });
    savedServerPort.value = port;
    serverPortStatus.value = { kind: 'success', text: `Port ${port} saved. Restart ncSender to apply.` };
  } catch (error) {
    console.error('Failed to save server port:', error);
    serverPortStatus.value = { kind: 'error', text: 'Could not verify the port. Try again.' };
  }
};


// Clear console (delegate to store)
const clearConsole = store.clearConsole;

// Poll Bluetooth status periodically
let bluetoothPollInterval: ReturnType<typeof setInterval> | null = null;

const pollBluetoothStatus = async () => {
  try {
    const response = await fetch('/api/pendant/status');
    if (response.ok) {
      const data = await response.json();
      pendantConnectionType.value = data.pendantConnectionType || null;
      dongleConnected.value = data.dongleConnected ?? false;
    }
  } catch {
    // Silently fail - Bluetooth may not be available
  }
};

onMounted(async () => {
  // Start polling pendant status
  pollBluetoothStatus();
  bluetoothPollInterval = setInterval(pollBluetoothStatus, 5000);
  updateCenter.ensureListeners();
  // Kick off an initial update check a few seconds after boot so the
  // header badge is populated without the user having to click the
  // version number. Fire-and-forget — network failures land as
  // updateState errors and the UI handles them.
  setTimeout(() => {
    updateCenter.checkForUpdates().catch(() => { /* handled via state */ });
  }, 5000);
  // Settings are already loaded in main.ts, just get them from the store
  const { getSettings } = await import('./lib/settings-store.js');
  const initialSettings = getSettings();

  // Check if settings are valid, show setup dialog if not
  // First run: the setup wizard owns the whole flow, connection included.
  // The plain connection dialog is kept for later reconfiguration.
  if (!setupWizardCompleted.value) {
    showSetupWizard.value = true;
  } else if (tipsOnStartup.value) {
    // Tip of the day, a beat after the UI has settled.
    setTimeout(() => { showTipsDialog.value = true; }, 1500);
  }

  // Alarm description is now read from machineState in use-app-store.ts
  // No need to fetch separately

  // Apply colors after settings are loaded
  applyColors();
  applyOverlayOpacity();

  // Use pre-loaded plugins if available
  const plugins = getPluginsFromInit();
  if (plugins && plugins.length > 0) {
    loadedPlugins.value = plugins;
  } else {
    // Fallback to fetching from API
    try {
      const response = await fetch('/api/plugins/loaded');
      if (response.ok) {
        loadedPlugins.value = await response.json();
      }
    } catch (error) {
      console.error('Failed to fetch loaded plugins:', error);
    }
  }

  // Mark initial theme load complete
  await nextTick();
  isInitialThemeLoad = false;

  // Note: WebSocket event listeners and state management are now
  // centralized in the store (see composables/use-app-store.ts)
  // and initialized in main.ts before the app mounts
});

// Watch for job changes to reset viewport
watch(() => store.currentJobFilename, (newFilename, oldFilename) => {
  if (newFilename && newFilename !== oldFilename) {
    viewport.value = defaultView.value;
  }
});

const applyTheme = (value: 'light' | 'dark') => {
  document.body.classList.remove('theme-dark', 'theme-light');
  document.body.classList.add(value === 'dark' ? 'theme-dark' : 'theme-light');
  document.documentElement.style.colorScheme = value;
};

watchEffect(() => applyTheme(theme.value));

// Watch theme changes and save to settings
watch(() => theme.value, async (newTheme) => {
  // Don't save during initial load
  if (!isInitialThemeLoad) {
    try {
      const { updateSettings } = await import('./lib/settings-store.js');
      await updateSettings({ theme: newTheme });
    } catch (error) {
      console.error('Failed to save theme setting', JSON.stringify({ error: error.message }));
    }
  }
});

const toggleTheme = () => {
  theme.value = theme.value === 'dark' ? 'light' : 'dark';
};

const handleUnlock = async () => {
  try {
    // Send soft-reset first
    await api.sendCommand('\x18', { meta: { sourceId: 'client' } });
    // Wait 500ms for controller to process soft-reset
    await new Promise(resolve => setTimeout(resolve, 500));
    // Then send unlock
    await api.sendCommand('$X', { meta: { sourceId: 'client' } });
  } catch (error) {
    console.error('Failed to send unlock command:', error);
  }
};

const handleWorkspaceChange = async (newWorkspace: string) => {
  try {
    // Optimistically update UI; server will confirm via status update
    workspace.value = newWorkspace;
    await api.sendCommandViaWebSocket({ command: newWorkspace, displayCommand: newWorkspace, meta: { sourceId: 'client' } });
  } catch (error) {
    console.error('Failed to change workspace:', error?.message || error);
  }
};

watch(
  () => serverState.machineState?.workspace,
  (newWorkspace) => {
    if (!newWorkspace) return;
    const normalized = String(newWorkspace).toUpperCase();
    if (workspace.value !== normalized) {
      workspace.value = normalized;
    }
  },
  { immediate: true }
);

const themeLabel = computed(() => (theme.value === 'dark' ? 'Dark' : 'Light'));

</script>

<style scoped>
/* Loading */
.remote-loading {
  position: fixed;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: linear-gradient(135deg, #1a1f2e 0%, #0f1318 100%);
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 16px;
  z-index: 10000;
}

.remote-loading p {
  color: #8b95a5;
  font-size: 14px;
  margin: 0;
}

.loading-spinner {
  width: 40px;
  height: 40px;
  border: 3px solid rgba(26, 188, 156, 0.2);
  border-top-color: #1abc9c;
  border-radius: 50%;
  animation: spin 1s linear infinite;
}

@keyframes spin {
  to { transform: rotate(360deg); }
}

/* Settings Container */
.settings-container {
  display: flex;
  flex-direction: row;
  height: 100%;
  flex: 1;
  min-height: 0;
  /* Clip the tab-content's scrollbar to the dialog's rounded shape — otherwise
     a scrolled tab (like General) shows a squared-off right edge. */
  border-radius: var(--radius-medium);
  overflow: hidden;
}

/* Sidebar (left navigation rail) */
.tabs {
  display: flex;
  flex-direction: column;
  flex-shrink: 0;
  width: 236px;
  border-right: 1px solid var(--color-border);
  background: linear-gradient(180deg,
    color-mix(in srgb, var(--color-surface-muted) 96%, transparent) 0%,
    var(--color-surface-muted) 100%);
  border-radius: var(--radius-medium) 0 0 var(--radius-medium);
  padding: 22px 14px 14px;
  gap: 0;
  overflow-y: auto;
}

/* Sidebar header — anchors the rail so it doesn't look like a floating list */
.sidebar-header {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 0 12px 18px;
  margin-bottom: 12px;
  border-bottom: 1px solid var(--color-border);
}
.sidebar-header__eyebrow {
  font-size: 10px;
  font-weight: 700;
  letter-spacing: 0.14em;
  text-transform: uppercase;
  color: var(--color-accent);
  opacity: 0.85;
}
.sidebar-header__title {
  font-size: 1.05rem;
  font-weight: 600;
  color: var(--color-text-primary);
  letter-spacing: -0.01em;
}

/* Nav list */
.sidebar-nav {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.tab-button {
  display: flex;
  align-items: center;
  gap: 14px;
  padding: 12px 14px;
  background: transparent;
  border: none;
  border-radius: 8px;
  color: var(--color-text-secondary);
  cursor: pointer;
  transition: background 0.15s ease, color 0.15s ease;
  font-size: 0.95rem;
  font-weight: 500;
  width: 100%;
  text-align: left;
  position: relative;
}

/* Icon color follows the button's state via currentColor on the inline SVGs. */
.tab-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  color: var(--color-text-secondary);
  opacity: 0.75;
  transition: color 0.15s ease, opacity 0.15s ease;
  flex-shrink: 0;
  padding-top: 0;
  font-size: unset;
}
.tab-icon :deep(svg) {
  display: block;
  width: 18px;
  height: 18px;
}

.tab-label {
  flex: 1;
  min-width: 0;
  font-weight: 500;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.tab-button:hover {
  background: color-mix(in srgb, var(--color-text-primary, #fff) 5%, transparent);
  color: var(--color-text-primary);
}
.tab-button:hover .tab-icon {
  color: var(--color-accent);
  opacity: 1;
}

.tab-button.active {
  /* Filled pill in accent tint — much stronger visual anchor than the
     stock hover state, without dominating the whole rail. */
  background: linear-gradient(90deg,
    color-mix(in srgb, var(--color-accent) 16%, transparent) 0%,
    color-mix(in srgb, var(--color-accent) 8%, transparent) 100%);
  color: var(--color-text-primary);
  font-weight: 600;
  box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--color-accent) 22%, transparent);
}
.tab-button.active .tab-icon {
  color: var(--color-accent);
  opacity: 1;
}
.tab-button.active .tab-label {
  font-weight: 600;
}

/* Little right-side caret dot — a signal cue that the panel is
   "connected" to this menu item. Subtle, doesn't dominate. */
.tab-caret {
  width: 6px;
  height: 6px;
  border-radius: 999px;
  background: var(--color-accent);
  box-shadow: 0 0 8px color-mix(in srgb, var(--color-accent) 70%, transparent);
  flex-shrink: 0;
}

/* Sidebar footer holds the Close action — pushed to the bottom by margin-top: auto. */
.sidebar-footer {
  margin-top: auto;
  padding-top: 14px;
  border-top: 1px solid var(--color-border);
  display: flex;
  justify-content: center;
}

.sidebar-close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  min-width: 130px;
  min-height: 44px;
  padding: 12px 32px;
  background: var(--gradient-accent, var(--color-accent));
  border: none;
  border-radius: 8px;
  color: #fff;
  cursor: pointer;
  transition: filter 0.15s ease, box-shadow 0.15s ease, transform 0.05s ease;
  font-size: 0.95rem;
  font-weight: 600;
  letter-spacing: 0.01em;
  box-shadow: 0 2px 8px color-mix(in srgb, var(--color-accent) 25%, transparent);
}
.sidebar-close svg {
  color: currentColor;
  flex-shrink: 0;
}
.sidebar-close:hover {
  filter: brightness(1.08);
  box-shadow: 0 4px 12px color-mix(in srgb, var(--color-accent) 35%, transparent);
}
.sidebar-close:active {
  transform: translateY(1px);
}

.tab-icon {
  font-size: 1.1rem;
  padding-top: 2px;
}

.tab-label {
  font-weight: 600;
}

/* Tab Content */
.tab-content {
  flex: 1;
  overflow-y: auto;
  background: var(--color-surface);
  display: flex;
  flex-direction: column;
  position: relative;
  /* Mirror the dialog's border-radius on the right edge so the tab-content
     background doesn't square off the dialog's rounded corners. */
  border-radius: 0 var(--radius-medium) var(--radius-medium) 0;
}

.tab-panel {
  display: flex;
  flex-direction: column;
  gap: var(--gap-lg);
  flex: 1;
}

/* Setup tab: guides as square tiles, three per row; more guides just add tiles. */
.tab-panel--setup {
  gap: 0;
}
.setup-grid {
  display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 16px;
  padding: 12px 20px 20px;
}
.setup-tile {
  aspect-ratio: 1 / 1;
  display: flex; flex-direction: column; align-items: flex-start; gap: 8px;
  padding: 20px; border-radius: 14px; border: 1px solid var(--color-border);
  background: linear-gradient(160deg, color-mix(in srgb, var(--color-accent) 14%, var(--color-surface)), var(--color-surface) 70%);
  transition: border-color 0.15s ease, transform 0.15s ease, box-shadow 0.15s ease;
}
.setup-tile:hover {
  border-color: color-mix(in srgb, var(--color-accent) 55%, var(--color-border));
  transform: translateY(-2px);
  box-shadow: 0 8px 22px rgba(0, 0, 0, 0.25);
}
.setup-tile__icon {
  width: 52px; height: 52px; border-radius: 14px; flex: 0 0 auto;
  display: flex; align-items: center; justify-content: center;
  background: var(--color-accent); color: #fff; margin-bottom: 6px;
}
.setup-tile__icon svg { width: 26px; height: 26px; }
.setup-tile__title { margin: 0; font-size: 1.08rem; font-weight: 700; color: var(--color-text-primary); }
.setup-tile__note { margin: 0; font-size: 0.86rem; line-height: 1.45; color: var(--color-text-secondary); }
.setup-tile__btn {
  margin-top: auto; align-self: stretch; padding: 10px 16px; border-radius: 10px; border: none; cursor: pointer;
  background: var(--color-accent); color: #fff; font: inherit; font-weight: 600;
  transition: filter 0.15s ease;
}
.setup-tile__btn:hover { filter: brightness(1.08); }
/* Three per row in landscape, two in portrait (the kiosk's tall screen gives
   the Settings panel about the same width either way, so go by orientation). */
@media (orientation: portrait) { .setup-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
@media (max-width: 480px) { .setup-grid { grid-template-columns: 1fr; } .setup-tile { aspect-ratio: auto; } }
.setup-intro {
  padding: 20px 20px 4px;
}
.setup-intro .section-title { margin: 0 0 4px; }

.tab-panel--general,
.tab-panel--tool-changer {
  gap: 0;
}

.tab-panel--general .settings-section,
.tab-panel--tool-changer .settings-section,
.tab-panel--advanced .settings-section {
  margin: 15px 20px;
}

/* Backup tab — child cards handle their own visual style, so we apply the
   outer padding on the panel itself (rather than per-card margin like General). */
.tab-panel--backup {
  padding: 15px 20px;
}

/* Settings Sections */
.settings-section {
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-medium);
  padding: var(--gap-md);
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.04);
  position: relative;
}

.settings-section--disabled {
  pointer-events: none;
}

.settings-disabled-overlay {
  position: absolute;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: rgba(0, 0, 0, 0.5);
  border-radius: var(--radius-medium);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 10;
}

.settings-disabled-message {
  background: var(--color-surface);
  color: var(--color-text-primary);
  padding: var(--gap-sm) var(--gap-md);
  border-radius: var(--radius-small);
  font-size: 0.9rem;
  text-align: center;
  max-width: 80%;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.2);
}

.section-title {
  margin: 0 0 var(--gap-md) 0;
  font-size: 1.2rem;
  font-weight: 600;
  color: var(--color-text-primary);
  border-bottom: 1px solid var(--color-border);
  padding-bottom: var(--gap-xs);
}

.settings-note {
  font-size: 0.8rem;
  color: var(--color-text-secondary);
  line-height: 1.3;
  text-align: left;
  font-style: italic;
  margin-top: 4px;
}

.settings-note--error {
  color: #ff6b6b;
  font-style: normal;
}

.settings-note--success {
  color: var(--color-accent);
  font-style: normal;
}

/* Card-style description under a section title (same as the plugin
   dialogs' .pa-card-help): plain text, not a setting. */
.section-description {
  margin: 0 0 var(--gap-sm);
  color: var(--color-text-secondary);
  font-size: 0.95rem;
  font-style: normal;
  line-height: 1.45;
}

.setting-item--with-note {
  align-items: flex-start;
}

.setting-item-content {
  display: flex;
  flex-direction: column;
  flex: 1;
  margin-right: var(--gap-md);
}

/* Setting Items */
.setting-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: var(--gap-sm) 0;
  border-bottom: 1px solid var(--color-border);
}

.setting-item:last-child {
  border-bottom: none;
}

.setting-label {
  font-weight: 500;
  color: var(--color-text-primary);
  flex: 1;
  margin-right: var(--gap-md);
  white-space: nowrap;
}

/* Form Controls */
.setting-select,
.setting-input {
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  padding: 8px 12px;
  color: var(--color-text-primary);
  font-size: 0.9rem;
  transition: all 0.2s ease;
  min-width: 120px;
}

.setting-select:focus,
.setting-input:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

.setting-select:hover,
.setting-input:hover {
  border-color: var(--color-accent);
}

.setting-select:disabled,
.setting-input:disabled {
  opacity: 0.6;
  cursor: not-allowed;
  pointer-events: none;
  border-color: var(--color-border);
}

/* Auxiliary Outputs Table */
.io-switches-table-container {
  /* Narrow portrait panels (~460px) can't hold all 6 columns at their
     natural widths — enable horizontal scroll instead of letting the
     fixed layout crush cells into each other and overlap text. */
  overflow-x: auto;
}

.io-switches-table {
  width: 100%;
  min-width: 480px;
  border-collapse: collapse;
  table-layout: fixed;
}


.io-switches-table thead th {
  text-align: left;
  padding: var(--gap-sm) var(--gap-md);
  font-weight: 600;
  color: var(--color-text-secondary);
  font-size: 0.85rem;
  border-bottom: 2px solid var(--color-border);
  background: var(--color-surface-muted);
}

.io-switches-table tbody tr {
  border-bottom: 1px solid var(--color-border);
}

.io-switches-table tbody tr:last-child {
  border-bottom: none;
}

.io-switches-table tbody tr:hover {
  background: var(--color-surface-muted);
}

.io-switches-table td,
.io-switches-table th {
  padding: var(--gap-sm) var(--gap-md);
  vertical-align: middle;
}

/* Column widths using colgroup in template. Name and Output share what the
   narrow columns leave; editing is in AuxOutputDialog. */
.io-switches-table .col-enabled { width: 72px; }
.io-switches-table .col-name { width: 32%; }
.io-switches-table .col-output { width: auto; }
.io-switches-table .col-badges { width: 190px; }
.io-switches-table .col-actions { width: 64px; }

.io-switches-table td.aux-command {
  font-family: monospace;
  font-size: 0.9rem;
  color: var(--color-text-secondary);
}

.io-switches-table td.aux-command span {
  display: block;
}

.io-switches-table td.aux-command .aux-command__off {
  margin-top: 2px;
  font-size: 0.78rem;
  opacity: 0.75;
}

/* Hold and AutoOff badges: side by side, stacking when the column is narrow. */
.aux-badges {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px;
}

.aux-badge {
  padding: 4px 12px;
  border-radius: 12px;
  font-size: 0.8rem;
  font-weight: 500;
  white-space: nowrap;
  color: #fff;
  background: var(--color-accent);
}

.io-switches-table th:nth-child(1),
.io-switches-table td:nth-child(1) {
  text-align: center;
}

.io-switches-table td.command-cell {
  font-family: monospace;
  font-size: 0.9rem;
  color: var(--color-text-secondary);
}

.aux-lock {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  color: var(--color-text-secondary);
}

.switch-edit-btn {
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 6px;
  border: none;
  background: transparent;
  color: var(--color-text-secondary);
  cursor: pointer;
  border-radius: var(--radius-sm);
  opacity: 0.6;
  transition: opacity 0.2s, color 0.2s, background 0.2s;
}

.switch-edit-btn:hover {
  opacity: 1;
  color: var(--color-accent);
  background: var(--color-surface-muted);
}

/* Auxiliary Output Inline Edit */
.aux-inline-input,
.aux-inline-select {
  box-sizing: border-box;
  width: 100%;
  padding: 6px 8px;
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  font-size: 0.9rem;
  transition: all 0.2s ease;
}

.aux-inline-select {
  font-family: monospace;
  cursor: pointer;
}

.aux-inline-input:hover,
.aux-inline-select:hover {
  border-color: var(--color-accent);
}

.aux-inline-input:focus,
.aux-inline-select:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

.aux-actions-cell {
  display: flex;
  justify-content: center;
  gap: 4px;
  white-space: nowrap;
}

.io-switches-table td:last-child {
  text-align: center;
}

/* Big enough to tap on the touchscreen. */
.io-switches-table .switch-edit-btn {
  display: inline-flex;
  width: 40px;
  height: 40px;
  padding: 0;
  opacity: 1;
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  background: var(--color-surface-muted);
}

.io-switches-table .switch-edit-btn svg,
.io-switches-table .aux-lock svg {
  width: 18px;
  height: 18px;
}

.io-switches-table .aux-lock {
  width: 40px;
  height: 40px;
  color: var(--color-text-secondary);
}

.aux-btn-save,
.aux-btn-cancel,
.aux-btn-delete {
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 6px;
  border: none;
  border-radius: var(--radius-small);
  cursor: pointer;
  transition: all 0.2s ease;
  flex-shrink: 0;
}

.aux-btn-save {
  background: var(--color-accent);
  color: white;
}

.aux-btn-save:hover {
  opacity: 0.9;
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

.aux-btn-cancel {
  background: var(--color-surface-muted);
  color: var(--color-text-secondary);
  border: 1px solid var(--color-border);
}

.aux-btn-cancel:hover {
  border-color: var(--color-accent);
  color: var(--color-text-primary);
}

.aux-btn-delete {
  background: transparent;
  color: var(--color-text-secondary);
  border: 1px solid var(--color-border);
}

.aux-btn-delete:hover {
  border-color: #dc3545;
  color: #dc3545;
  background: rgba(220, 53, 69, 0.1);
}

.aux-add-btn {
  display: flex;
  align-items: center;
  gap: 6px;
  margin-top: var(--gap-md);
  padding: 8px 16px;
  border: 1px dashed var(--color-border);
  border-radius: var(--radius-small);
  background: transparent;
  color: var(--color-text-secondary);
  font-size: 0.9rem;
  cursor: pointer;
  transition: all 0.2s ease;
}

.aux-add-btn:hover {
  border-color: var(--color-accent);
  color: var(--color-accent);
  background: rgba(26, 188, 156, 0.05);
}

.setting-value {
  color: var(--color-text-secondary);
  font-size: 0.9rem;
}

.setting-input:disabled {
  background: var(--color-surface);
  color: var(--color-text-secondary);
  opacity: 0.6;
  cursor: not-allowed;
}

.setting-input:disabled:hover {
  border-color: var(--color-border);
}

.setting-input.invalid {
  border-color: #dc3545;
  box-shadow: 0 0 0 3px rgba(220, 53, 69, 0.1);
}

.setting-input.invalid:focus {
  border-color: #dc3545;
  box-shadow: 0 0 0 3px rgba(220, 53, 69, 0.2);
}

.setting-input--right {
  text-align: right;
}

.setting-checkbox {
  width: 18px;
  height: 18px;
  accent-color: var(--color-accent);
  cursor: pointer;
}

/* Toggle Switch */
.toggle-switch {
  position: relative;
  display: inline-block;
  width: 50px;
  height: 24px;
  cursor: pointer;
}

.toggle-switch input[type="checkbox"] {
  opacity: 0;
  width: 0;
  height: 0;
}

.toggle-slider {
  position: absolute;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: 24px;
  transition: all 0.3s ease;
  cursor: pointer;
}

.toggle-slider:before {
  position: absolute;
  content: "";
  height: 18px;
  width: 18px;
  left: 2px;
  top: 2px;
  background: white;
  border-radius: 50%;
  transition: all 0.3s ease;
  box-shadow: 0 2px 4px rgba(0, 0, 0, 0.2);
}

.toggle-switch input:checked + .toggle-slider {
  background: var(--gradient-accent);
  border-color: var(--color-accent);
}

.toggle-switch input:checked + .toggle-slider:before {
  transform: translateX(26px);
}

.toggle-switch:hover .toggle-slider {
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

/* Color Picker */
.color-controls {
  display: flex;
  align-items: center;
  gap: var(--gap-sm);
}

.color-picker-container {
  display: flex;
  align-items: center;
  gap: var(--gap-xs);
}

.color-picker {
  width: 40px;
  height: 32px;
  border: none;
  border-radius: var(--radius-small);
  cursor: pointer;
  background: transparent;
  padding: 0;
}

.color-picker::-webkit-color-swatch-wrapper {
  padding: 0;
  border: none;
  border-radius: var(--radius-small);
}

.color-picker::-webkit-color-swatch {
  border: 2px solid var(--color-border);
  border-radius: var(--radius-small);
  transition: all 0.2s ease;
}

.color-picker:hover::-webkit-color-swatch {
  border-color: var(--color-accent);
  transform: scale(1.05);
}

.reset-colors-button {
  padding: 6px 12px;
  font-size: 0.85rem;
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  background: var(--color-surface);
  color: var(--color-text-primary);
  cursor: pointer;
  transition: all 0.2s ease;
}

.reset-colors-button:hover {
  border-color: var(--color-accent);
  background: var(--color-surface-muted);
}

.color-preview {
  width: 24px;
  height: 24px;
  border-radius: 50%;
  border: 2px solid var(--color-border);
  box-shadow: var(--shadow-elevated);
}

.gradient-preview {
  border-radius: var(--radius-small);
  width: 32px;
}

.color-value {
  font-family: 'SF Mono', Monaco, monospace;
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  background: var(--color-surface-muted);
  padding: 4px 8px;
  border-radius: var(--radius-small);
  min-width: 70px;
  text-align: center;
}

/* Units Toggle */
.units-toggle {
  display: flex;
  gap: var(--gap-sm);
}

.units-button {
  background: var(--color-surface-muted);
  color: var(--color-text-secondary);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  padding: 8px 16px;
  font-size: 0.9rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
  white-space: nowrap;
}

.units-button:hover {
  background: var(--color-surface);
  color: var(--color-text-primary);
  border-color: var(--color-accent);
}

.units-button.active {
  background: var(--gradient-accent);
  color: white;
  border-color: transparent;
  box-shadow: 0 2px 8px rgba(26, 188, 156, 0.2);
}

/* Screen Rotation */
.rotation-options {
  display: flex;
  gap: var(--gap-xs);
  flex-wrap: wrap;
  justify-content: flex-end;
}

.rotation-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 4px;
  padding: 6px 10px;
  background: var(--color-surface-muted);
  border: 2px solid var(--color-border);
  border-radius: var(--radius-medium);
  cursor: pointer;
  transition: all 0.15s ease;
}

.rotation-card:hover {
  border-color: var(--color-accent);
  background: var(--color-surface);
}

.rotation-card.active {
  border-color: var(--color-accent);
  background: rgba(26, 188, 156, 0.1);
}

.rotation-actions {
  display: flex;
  justify-content: flex-end;
  margin-top: var(--gap-xs);
}

.rotation-icon {
  width: 36px;
  height: 36px;
  color: var(--color-text-secondary);
}

.rotation-card.active .rotation-icon {
  color: var(--color-accent);
}

.rotation-label {
  font-size: 0.7rem;
  color: var(--color-text-secondary);
  font-weight: 500;
}

.rotation-card.active .rotation-label {
  color: var(--color-accent);
}

/* Save Button */
.setting-item--action {
  justify-content: flex-end;
  padding-top: var(--gap-md);
  border-bottom: none;
}

.connection-buttons {
  display: flex;
  gap: var(--gap-sm);
}


.save-button {
  background: var(--gradient-accent);
  color: white;
  border: none;
  border-radius: var(--radius-small);
  padding: 10px 24px;
  font-size: 0.9rem;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.2s ease;
  box-shadow: 0 2px 8px rgba(26, 188, 156, 0.2);
}

.save-button:hover {
  transform: translateY(-1px);
  box-shadow: 0 4px 12px rgba(26, 188, 156, 0.3);
}

.save-button:active {
  transform: translateY(0);
}

/* Responsive Design */
@media (max-width: 768px) {
  .settings-container {
    max-height: 80vh;
  }

  /* Narrow the sidebar on small screens — icons-only would be an option but
     the current dialog width still gives room for shortened labels. */
  .tabs {
    width: 160px;
    padding: var(--gap-sm) 4px;
  }

  .tab-button {
    padding: 8px 10px;
    font-size: 0.85rem;
  }

  .setting-item {
    flex-direction: column;
    align-items: flex-start;
    gap: var(--gap-xs);
  }

  .setting-label {
    margin-right: 0;
    margin-bottom: var(--gap-xs);
  }

  .setting-select,
  .setting-input {
    width: 100%;
    min-width: unset;
  }
}

/* Setup Dialog Styles */

/* Custom USB Port Dropdown Styles */
.custom-dropdown {
  position: relative;
  width: 100%;
  max-width: 280px;
  margin-left: auto;
}

.dropdown-trigger {
  width: 100%;
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: var(--gap-xs) var(--gap-sm);
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  cursor: pointer;
  transition: all 0.2s ease;
  font-size: 0.9rem;
}

.dropdown-trigger span:first-child {
  text-align: right;
  flex: 1;
}

.dropdown-trigger:hover {
  background: var(--color-surface);
  border-color: var(--color-accent);
}

.dropdown-trigger:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 2px rgba(26, 188, 156, 0.2);
}

.dropdown-trigger.invalid {
  border-color: #ef4444;
  background: rgba(239, 68, 68, 0.1);
}

.dropdown-trigger.invalid:hover {
  border-color: #dc2626;
  background: rgba(239, 68, 68, 0.15);
}

.dropdown-trigger.invalid:focus {
  border-color: #ef4444;
  box-shadow: 0 0 0 2px rgba(239, 68, 68, 0.2);
}

.dropdown-arrow {
  font-size: 0.7rem;
  color: var(--color-text-secondary);
  transition: transform 0.2s ease;
}

.dropdown-trigger[aria-expanded="true"] .dropdown-arrow {
  transform: rotate(180deg);
}

.dropdown-menu {
  position: absolute;
  top: 100%;
  left: 0;
  right: 0;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  box-shadow: var(--shadow-elevated);
  z-index: 1000;
  max-height: 200px;
  overflow-y: auto;
  margin-top: 2px;
}

.dropdown-item {
  padding: var(--gap-sm);
  cursor: pointer;
  transition: background-color 0.2s ease;
  border-bottom: 1px solid var(--color-border);
}

.dropdown-item:last-child {
  border-bottom: none;
}

.dropdown-item:hover {
  background: var(--color-surface-muted);
}

.dropdown-item.disabled {
  cursor: not-allowed;
  opacity: 0.6;
  background: var(--color-surface-muted);
}

.dropdown-item.disabled:hover {
  background: var(--color-surface-muted);
}

.port-path {
  font-size: 0.9rem;
  color: var(--color-text-primary);
  font-weight: 500;
  line-height: 1.2;
  text-align: right;
}

.port-manufacturer {
  font-size: 0.75rem;
  color: var(--color-text-secondary);
  font-style: italic;
  margin-top: 2px;
  line-height: 1.2;
  text-align: right;
}

/* Mobile responsive for custom dropdown */
@media (max-width: 768px) {
  .dropdown-menu {
    max-height: 150px;
  }

  .port-path {
    font-size: 0.85rem;
  }

  .port-manufacturer {
    font-size: 0.7rem;
  }
}

/* Firmware Tab Styles */
.firmware-loading {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: var(--gap-xl);
  gap: var(--gap-md);
  text-align: center;
  height: 100%;
}

.loading-spinner {
  width: 40px;
  height: 40px;
  border: 3px solid var(--color-border);
  border-top-color: var(--color-accent);
  border-radius: 50%;
  animation: spin 1s linear infinite;
}

@keyframes spin {
  to { transform: rotate(360deg); }
}

.loading-hint {
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  font-style: italic;
}

.firmware-error {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: var(--gap-xl);
  gap: var(--gap-md);
  text-align: center;
}

.error-message {
  color: #dc3545;
  font-weight: 500;
  padding: var(--gap-md);
  background: rgba(220, 53, 69, 0.1);
  border: 1px solid rgba(220, 53, 69, 0.3);
  border-radius: var(--radius-small);
}

.retry-button {
  padding: var(--gap-sm) var(--gap-lg);
  background: var(--color-accent);
  color: white;
  border: none;
  border-radius: var(--radius-small);
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
}

.retry-button:hover {
  background: var(--color-accent-hover);
  transform: translateY(-1px);
  box-shadow: 0 2px 8px rgba(26, 188, 156, 0.3);
}

.firmware-empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: var(--gap-xl);
  text-align: center;
  color: var(--color-text-secondary);
  font-style: italic;
}

.tab-panel--keyboard,
.tab-panel--plugins,
.tab-panel--firmware,
.tab-panel--config,
.tab-panel--tools,
.tab-panel--logs {
  padding: 0;
  gap: 0;
  overflow: hidden;
  height: 100%;
  position: absolute;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  display: flex;
  flex-direction: column;
}

.firmware-content {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
}

.firmware-header {
  display: flex;
  flex-wrap: wrap;
  gap: var(--gap-xs);
  align-items: center;
  padding: var(--gap-sm);
  background: var(--color-surface);
  border-bottom: 1px solid var(--color-border);
  flex-shrink: 0;
}

.firmware-search-input {
  flex: 1 1 180px;
  min-width: 0;
  padding: var(--gap-sm) var(--gap-md);
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.9rem;
}

.firmware-search-input:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

.clear-search-button,
.import-export-button {
  padding: var(--gap-sm) 10px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  cursor: pointer;
  transition: all 0.2s ease;
  flex-shrink: 0;
}

.clear-search-button:hover,
.import-export-button:hover {
  background: var(--color-border);
}

.refresh-firmware-button {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: var(--gap-sm) 10px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  cursor: pointer;
  transition: all 0.2s ease;
  flex-shrink: 0;
}

.refresh-firmware-button:hover:not(:disabled) {
  background: var(--color-border);
}

.refresh-firmware-button:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.flash-firmware-button {
  padding: var(--gap-sm) var(--gap-md);
  background: linear-gradient(135deg, #e67e22, #d35400);
  border: none;
  border-radius: var(--radius-small);
  color: white;
  font-size: 0.85rem;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.2s ease;
}

.flash-firmware-button:hover {
  background: linear-gradient(135deg, #d35400, #c0392b);
  transform: translateY(-1px);
  box-shadow: 0 2px 8px rgba(230, 126, 34, 0.3);
}

.submit-changes-button {
  padding: var(--gap-sm) var(--gap-md);
  background: var(--color-accent);
  color: white !important;
  border: none;
  border-radius: var(--radius-small);
  font-size: 0.9rem;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.2s ease;
  box-shadow: 0 2px 4px rgba(26, 188, 156, 0.2);
  flex-shrink: 0;
}

.submit-changes-button:hover:not(:disabled) {
  background: #1fa882;
  color: white !important;
  transform: translateY(-1px);
  box-shadow: 0 4px 8px rgba(26, 188, 156, 0.3);
}

.submit-changes-button:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.refresh-button {
  padding: var(--gap-sm) var(--gap-md);
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
}

.refresh-button:hover:not(:disabled) {
  background: var(--color-accent);
  color: white;
  border-color: var(--color-accent);
  transform: translateY(-1px);
}

.refresh-button:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.firmware-table-container {
  flex: 1;
  overflow-y: auto;
  overflow-x: hidden;
}

.firmware-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.9rem;
}

.firmware-table thead {
  position: sticky;
  top: 0;
  z-index: 10;
  background: var(--color-surface-muted);
}

.firmware-table thead::before {
  content: '';
  position: absolute;
  left: 0;
  right: 0;
  top: -2px;
  height: 2px;
  background: var(--color-surface-muted);
  z-index: 11;
}

.firmware-table thead::after {
  content: '';
  position: absolute;
  left: 0;
  right: 0;
  bottom: 0;
  height: 2px;
  background: var(--color-border);
}

.firmware-table th {
  padding: var(--gap-sm) var(--gap-md);
  text-align: left;
  font-weight: 600;
  color: var(--color-text-primary);
  border-bottom: 2px solid var(--color-border);
  background: var(--color-surface-muted);
}

.firmware-table th.col-setting {
  text-align: center;
}

.firmware-table th.col-value {
  text-align: right;
}

.firmware-table tbody tr:first-child td {
  padding-top: var(--gap-lg);
}

.firmware-table tbody tr:last-child td {
  padding-bottom: var(--gap-lg);
}

.firmware-table td {
  padding: var(--gap-md);
  border-bottom: 1px solid var(--color-border);
  vertical-align: top;
}

.firmware-table td:first-child {
  padding-left: var(--gap-md);
}

.firmware-table td:last-child {
  padding-right: var(--gap-md);
}

.firmware-row:nth-child(even) {
  background: var(--color-surface-muted);
}

.firmware-row:hover {
  background: var(--color-border);
}

.col-setting {
  width: 10%;
  min-width: 80px;
  text-align: center;
}

.col-description {
  width: 65%;
}

.col-value {
  width: 25%;
  text-align: right;
}

.setting-id {
  font-weight: 700;
  color: var(--color-text-primary);
  font-size: 1.3rem;
}

.setting-group {
  font-size: 0.75rem;
  color: var(--color-text-secondary);
  margin-top: 2px;
  background: var(--color-surface-muted);
  padding: 6px 12px;
  border-radius: 12px;
  border: 1px solid var(--color-accent);
  display: inline-flex;
  align-items: center;
  justify-content: center;
}

.setting-name {
  font-weight: 700;
  color: var(--color-text-primary);
  margin-bottom: 4px;
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.requires-restart-badge {
  display: inline-block;
  padding: 2px 8px;
  background: #ff9800;
  color: #000;
  font-size: 0.7rem;
  font-weight: 600;
  border-radius: 3px;
  text-transform: uppercase;
  letter-spacing: 0.5px;
}

.setting-hal-description {
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  margin-bottom: 6px;
  line-height: 1.4;
  white-space: pre-line;
}

.setting-details {
  font-size: 0.8rem;
  color: var(--color-text-secondary);
  display: flex;
  gap: var(--gap-md);
}

.setting-value-display {
  font-weight: 600;
  color: var(--color-accent);
  font-size: 1rem;
}

.setting-input-with-unit {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-left: auto;
}

.setting-input-with-unit .setting-input {
  width: 70px;
  text-align: right;
}

.setting-unit {
  margin-left: 4px;
  color: var(--color-text-secondary);
  font-size: 0.85rem;
}

.no-results {
  text-align: center;
  padding: var(--gap-xl);
  color: var(--color-text-secondary);
  font-style: italic;
}

.firmware-footer {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: var(--gap-md);
  padding: var(--gap-sm) var(--gap-md);
  border-top: 1px solid var(--color-border);
  background: var(--color-surface-muted);
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  flex-shrink: 0;
}

.firmware-footer__info {
  display: flex;
  align-items: center;
  gap: var(--gap-md);
  flex: 1;
  min-width: 0;
  overflow: hidden;
}

.firmware-footer__count {
  white-space: nowrap;
  flex-shrink: 0;
}

.firmware-footer .flash-firmware-button {
  flex-shrink: 0;
}

.firmware-footer .import-summary {
  color: var(--color-accent);
  font-weight: 600;
}

/* Bitfield Toggle Switches */
.bitfield-toggles {
  display: grid;
  grid-template-columns: 1fr auto;
  gap: var(--gap-sm) var(--gap-md);
  align-items: center;
  width: 100%;
}

.radio-input-container {
  display: flex;
  flex-wrap: wrap;
  gap: var(--gap-md);
  align-items: center;
}

.radio-option {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 0.9rem;
  color: var(--color-text-primary);
}

.radio-option input[type="radio"] {
  accent-color: var(--color-accent);
}

.bitfield-item {
  display: contents;
}

.bitfield-name {
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  text-align: left;
}

.toggle-switch {
  justify-self: center;
}

.toggle-switch {
  position: relative;
  display: inline-block;
  width: 44px;
  height: 24px;
}

.toggle-switch input {
  opacity: 0;
  width: 0;
  height: 0;
}

.toggle-slider {
  position: absolute;
  cursor: pointer;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background-color: var(--color-border);
  transition: 0.3s;
  border-radius: 24px;
}

.toggle-slider:before {
  position: absolute;
  content: "";
  height: 18px;
  width: 18px;
  left: 3px;
  bottom: 3px;
  background-color: white;
  transition: 0.3s;
  border-radius: 50%;
}

.toggle-switch input:checked + .toggle-slider {
  background-color: var(--color-accent);
}

.toggle-switch input:checked + .toggle-slider:before {
  transform: translateX(20px);
}

.toggle-switch input:focus + .toggle-slider {
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.2);
}

/* Numeric and String Input */
.toggle-input-container,
.numeric-input-container,
.string-input-container {
  display: flex;
  justify-content: flex-end;
  align-items: center;
}

.setting-numeric-input,
.setting-string-input {
  width: 60%;
  min-width: 100px;
  max-width: 300px;
  padding: 10px 10px !important;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.9rem;
  text-align: right;
  transition: all 0.2s ease;
}

.setting-numeric-input:focus,
.setting-string-input:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
  background: var(--color-surface);
}

.setting-numeric-input:invalid,
.setting-string-input:invalid {
  border-color: #dc3545;
}

.setting-numeric-input.has-changes,
.setting-string-input.has-changes {
  border-color: var(--color-accent);
  background: rgba(26, 188, 156, 0.05);
  font-weight: 600;
}

.setting-numeric-input::placeholder,
.setting-string-input::placeholder {
  color: var(--color-text-secondary);
  opacity: 0.5;
}

.firmware-json-details {
  margin-top: var(--gap-md);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  background: var(--color-surface-muted);
}

.firmware-json-details summary {
  padding: var(--gap-sm) var(--gap-md);
  cursor: pointer;
  font-weight: 500;
  color: var(--color-text-primary);
  user-select: none;
  transition: background 0.2s ease;
}

.firmware-json-details summary:hover {
  background: var(--color-surface);
}

.firmware-json {
  margin: 0;
  padding: var(--gap-md);
  background: var(--color-surface);
  border-top: 1px solid var(--color-border);
  border-radius: 0 0 var(--radius-small) var(--radius-small);
  font-size: 0.85rem;
  font-family: 'Courier New', monospace;
  overflow-x: auto;
  max-height: 400px;
  overflow-y: auto;
  color: var(--color-text-secondary);
}

/* Firmware Flasher Dialog Styles */
.firmware-flasher-container {
  display: flex;
  flex-direction: column;
  gap: 18px;
  padding: 20px;
}

.flash-warning-box {
  display: flex;
  gap: 14px;
  padding: 14px 16px;
  background: color-mix(in srgb, #ed8936 10%, transparent);
  border: 1px solid color-mix(in srgb, #ed8936 28%, transparent);
  border-radius: 10px;
  color: var(--color-text-primary);
}

.flash-warning-icon {
  flex-shrink: 0;
  color: #ed8936;
  margin-top: 1px;
}

.flash-warning-body {
  display: flex;
  flex-direction: column;
  gap: 3px;
  font-size: 0.85rem;
  line-height: 1.45;
}

.flash-warning-body strong {
  color: #ed8936;
  font-weight: 600;
  font-size: 0.85rem;
}

.flash-warning-body p {
  margin: 0;
  color: var(--color-text-secondary);
}

.flash-form-group {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.flash-label-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.flash-refresh-btn {
  padding: 4px 8px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: 4px;
  color: var(--color-text-primary);
  font-size: 0.9rem;
  cursor: pointer;
  transition: all 0.2s ease;
}

.flash-refresh-btn:hover:not(:disabled) {
  background: var(--color-surface);
}

.flash-refresh-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.flash-copy-btn {
  padding: 4px 10px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: 4px;
  color: var(--color-text-primary);
  font-size: 0.8rem;
  cursor: pointer;
  transition: all 0.2s ease;
}

.flash-copy-btn:hover {
  background: var(--color-surface);
}

.flash-label {
  font-weight: 600;
  font-size: 0.9rem;
  color: var(--color-text-secondary);
}

.flash-select {
  width: 100%;
  padding: 10px 12px;
  border: 1px solid var(--color-border);
  border-radius: 6px;
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  font-size: 0.9rem;
}

.flash-select:focus {
  outline: none;
  border-color: var(--color-accent);
}

.flash-select:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.flash-file-wrapper {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 12px;
  border: 1px solid var(--color-border);
  border-radius: 6px;
  background: var(--color-surface-muted);
}

.flash-file-input-hidden {
  display: none;
}

.flash-file-btn {
  padding: 6px 14px;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: 4px;
  color: var(--color-text-primary);
  font-size: 0.85rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
  white-space: nowrap;
}

.flash-file-btn:hover:not(:disabled) {
  background: var(--color-surface-hover, #3a3a3a);
  border-color: var(--color-accent);
}

.flash-file-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.flash-file-name {
  color: var(--color-text-secondary);
  font-size: 0.85rem;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.flash-progress-container {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.flash-progress-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.flash-status-badge {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 4px 10px;
  border-radius: 12px;
  font-size: 0.75rem;
  font-weight: 600;
  background: rgba(160, 174, 192, 0.2);
  color: #a0aec0;
}

.flash-status-badge.flashing {
  background: rgba(74, 144, 226, 0.2);
  color: #4a90e2;
}

.flash-status-badge.success {
  background: rgba(56, 161, 105, 0.2);
  color: #38a169;
}

.flash-status-badge.error {
  background: rgba(229, 62, 62, 0.2);
  color: #e53e3e;
}

.flash-progress-bar {
  height: 8px;
  background: var(--color-surface-muted);
  border-radius: 4px;
  overflow: hidden;
}

.flash-progress-fill {
  height: 100%;
  background: linear-gradient(90deg, #4a90e2, #63b3ed);
  border-radius: 4px;
  transition: width 0.2s ease;
}

.flash-progress-fill.success {
  background: linear-gradient(90deg, #38a169, #68d391);
}

.flash-progress-fill.error {
  background: linear-gradient(90deg, #e53e3e, #fc8181);
}

.flash-progress-text {
  font-size: 0.8rem;
  color: var(--color-text-secondary);
  text-align: center;
}

.flash-messages {
  height: 120px;
  overflow-y: auto;
  padding: 10px;
  background: var(--color-surface-muted);
  border-radius: 6px;
  font-family: 'JetBrains Mono', monospace;
  font-size: 0.75rem;
  line-height: 1.5;
  user-select: text;
  cursor: text;
  flex-shrink: 0;
}

.flash-message {
  margin-bottom: 2px;
}

.flash-message.info {
  color: #63b3ed;
}

.flash-message.error {
  color: #fc8181;
}

.flash-message.success {
  color: #68d391;
}

.flash-button-row {
  display: flex;
  gap: 12px;
  justify-content: center;
  margin-top: 8px;
}

.flash-button-row--centered {
  justify-content: center;
}

.flash-btn-primary,
.flash-btn-secondary {
  min-width: 130px;
  padding: 10px 24px;
  border: none;
  border-radius: 8px;
  font-size: 0.95rem;
  font-weight: 600;
  cursor: pointer;
  transition: opacity 0.15s ease, transform 0.15s ease, box-shadow 0.15s ease;
}

.flash-btn-primary {
  background: var(--gradient-accent, linear-gradient(135deg, var(--color-accent), color-mix(in srgb, var(--color-accent) 82%, black)));
  color: var(--color-on-accent, #fff);
}

.flash-btn-primary:hover:not(:disabled) {
  transform: translateY(-1px);
  box-shadow: 0 6px 14px color-mix(in srgb, var(--color-accent) 30%, transparent);
}

.flash-btn-primary:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.flash-btn-secondary {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
}

.flash-btn-secondary:hover:not(:disabled) {
  background: var(--color-surface);
  border-color: var(--color-accent);
}

.flash-btn-secondary:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}
.settings-link {
  background: none;
  border: none;
  padding: 0;
  margin-left: 4px;
  color: var(--color-accent);
  cursor: pointer;
  font: inherit;
  text-decoration: underline;
}
.settings-section--wizard { padding: 0; overflow: hidden; }
.wizard-card {
  display: flex; align-items: center; gap: 16px; padding: 18px 20px;
  background: linear-gradient(135deg, color-mix(in srgb, var(--color-accent) 14%, var(--color-surface)), var(--color-surface));
}
.wizard-card__icon {
  width: 46px; height: 46px; border-radius: 12px; flex: 0 0 auto;
  display: flex; align-items: center; justify-content: center;
  background: var(--color-accent); color: #fff;
}
.wizard-card__icon svg { width: 24px; height: 24px; }
.wizard-card__text { flex: 1 1 auto; min-width: 0; }
.wizard-card__title { margin: 0 0 4px; }
.wizard-card__btn {
  flex: 0 0 auto; padding: 10px 18px; border-radius: 10px; border: none; cursor: pointer;
  background: var(--color-accent); color: #fff; font: inherit; font-weight: 600;
  transition: transform 0.15s ease, filter 0.15s ease;
}
.wizard-card__btn:hover { transform: translateY(-1px); filter: brightness(1.08); }
@media (max-width: 640px) {
  .wizard-card { flex-wrap: wrap; }
  .wizard-card__btn { width: 100%; }
}
.numbering-modes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.numbering-mode:hover:not(.numbering-mode--active) {
  border-color: color-mix(in srgb, var(--color-accent) 50%, var(--color-border));
}

@media (max-width: 720px) {
  .numbering-modes { grid-template-columns: 1fr; }
}

.numbering-mode {
  /* A choice: tap a card to use that numbering. */
  appearance: none;
  text-align: left;
  font: inherit;
  background: transparent;
  cursor: pointer;
  padding: 12px 14px;
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-secondary);
  font-size: 0.9rem;
  line-height: 1.5;
}

.numbering-mode p {
  margin: 4px 0 0;
}

.numbering-error {
  margin: 10px 0 0;
  padding: 10px 12px;
  border-radius: 8px;
  background: color-mix(in srgb, #e5484d 14%, transparent);
  color: var(--color-text-primary);
  font-size: 0.85rem;
}

.numbering-mode__title {
  font-weight: 600;
  color: var(--color-text-primary);
}

.numbering-mode--active {
  border-color: var(--color-accent);
  background: color-mix(in srgb, var(--color-accent) 8%, transparent);
}
</style>
