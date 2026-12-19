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
  <section class="viewport">
    <!-- Full canvas with floating toolbars -->
    <div ref="canvas" class="viewport__canvas" @contextmenu="handleContextMenu">
      <!-- Loading Overlay -->
      <div v-if="isLoading" class="loading-overlay">
        <div class="loading-content" :class="{ 'loading-content--error': loadingError }">
          <div class="loading-header">
            <span class="loading-message">{{ loadingMessage }}</span>
            <div v-if="!loadingError" class="loading-percent">{{ loadingProgress }}%</div>
          </div>
          <div class="loading-bar-container">
            <div class="loading-bar" :style="{ width: `${loadingProgress}%` }"></div>
          </div>
          <div v-if="loadingError" class="loading-actions">
            <button class="loading-close-btn" @click="closeLoadingError">Close</button>
          </div>
        </div>
      </div>

      <!-- Split View Labels Overlay -->
      <div v-if="view === 'split'" class="split-view-labels">
        <div class="split-label split-label--top">Top</div>
        <div class="split-label split-label--side">Side</div>
        <div class="split-label split-label--3d">3D</div>
        <div class="split-divider split-divider--vertical"></div>
        <div class="split-divider split-divider--horizontal"></div>
      </div>

      <!-- Top floating toolbar -->
      <div class="floating-toolbar floating-toolbar--top">
        <div class="view-buttons" role="group" aria-label="Change viewport">
          <div class="preset-buttons">
            <button
              v-for="preset in presets"
              :key="preset.id"
              :class="['view-button', { active: view === preset.id }]"
              @click="onViewButtonClick(preset.id)"
              @pointerdown="startViewButtonHold(preset.id, $event)"
              @pointerup="cancelViewButtonHold"
              @pointerleave="cancelViewButtonHold"
              @pointercancel="cancelViewButtonHold"
              @contextmenu.prevent
            >
              {{ preset.label }}
            </button>
          </div>
          <div class="toggle-group">
            <div class="spindle-toggle">
              <label class="switch">
                <input type="checkbox" :checked="spindleViewMode" @change="spindleViewMode = !spindleViewMode">
                <span class="slider"></span>
              </label>
              <span>Spindle View</span>
            </div>
            <div class="spindle-toggle">
              <label class="switch">
                <input type="checkbox" :checked="autoFitMode" @change="autoFitMode = !autoFitMode">
                <span class="slider"></span>
              </label>
              <span>Auto-Fit</span>
            </div>
          </div>
        </div>
        <div class="file-controls">
          <input
            ref="fileInput"
            type="file"
            accept=".nc,.gcode,.gc,.ngc,.tap,.txt"
            @change="handleFileLoad"
            style="display: none"
          />
          <button v-if="hasFile" @click="clearFile" class="clear-button" :disabled="isJobRunning">
            Clear
          </button>
          <button @click="chooseGcodeFile" class="load-button upload-button" title="Upload G-code" :disabled="isJobRunning">
            <svg width="26" height="26"><use href="#emoji-upload"></use></svg>
          </button>
          <button @click="showFileManager = true" class="load-button folder-button" title="Open Folder" :disabled="isJobRunning">
            <svg width="24" height="24"><use href="#emoji-folder"></use></svg>
          </button>
        </div>
      </div>

      <!-- Job Info / Progress bar - top center -->
      <div class="progress-bar-container progress-bar-container--top">
        <ProgressBar />
      </div>

      <!-- Segment Legend - right side center -->
      <div class="floating-toolbar floating-toolbar--right">
        <div class="legend-group" role="group" aria-label="Current segment legend">
          <div
            v-for="tool in toolPathColors"
            :key="tool.number"
            class="legend-item"
            :class="{ 'legend-item--disabled': !tool.visible }"
            @click="toggleTool(tool.number)"
          >
            <span
              class="dot"
              :class="{ 'dot--disabled': !tool.visible }"
              :style="{ backgroundColor: '#' + tool.color.toString(16).padStart(6, '0') }"
            ></span>
            <span class="legend-label">Tool T{{ tool.number }}</span>
          </div>
          <div class="legend-item" :class="{ 'legend-item--disabled': !showSpindle }" @click="toggleSpindle">
            <span class="dot dot--spindle" :class="{ 'dot--disabled': !showSpindle }"></span>
            <span class="legend-label">Spindle</span>
          </div>
          <div
            v-if="hasFile"
            class="legend-item"
            :class="{ 'legend-item--disabled': !showExtents }"
            @click="toggleExtents"
          >
            <span class="dot dot--extents" :class="{ 'dot--disabled': !showExtents }"></span>
            <span class="legend-label">Extents</span>
          </div>
        </div>
      </div>

      <!-- Tools list - bottom right above current tool -->
      <div v-if="legendEntries.length > 0 || showTlsTool || showProbeTool || showManualTool" class="tools-legend tools-legend--bottom">
        <!-- Scroll Up Button -->
        <button
          v-if="legendEntries.length > 8"
          class="tools-scroll-btn tools-scroll-btn--up"
          @mousedown="startScrollPress('up')"
          @mouseup="stopScrollPress"
          @mouseleave="stopScrollPress"
          @touchstart="startScrollPress('up')"
          @touchend="stopScrollPress"
          @touchcancel="stopScrollPress"
          aria-label="Scroll tools up"
        >
          <svg width="24" height="24" viewBox="0 0 24 24" fill="none" xmlns="http://www.w3.org/2000/svg">
            <path d="M12 8L6 14L18 14L12 8Z" fill="currentColor"/>
          </svg>
        </button>

        <!-- Scrollable container for numbered tools -->
        <!-- Tool buttons (tool-id concept): the magazine's slots first, in
             slot order, each with its SLOT pill; then every other tool in
             the Tool Library by Tool ID, as regular buttons. A button always
             loads its tool by Tool ID. -->
        <div v-if="legendEntries.length > 0" ref="toolsScrollContainer" class="tools-scrollable">
          <div
            v-for="e in legendEntries"
            :key="e.key"
            class="tools-legend__item"
            :class="{
              'active': e.num !== null && currentTool === e.num,
              'used': e.id !== null && toolsUsed.includes(e.id),
              'disabled': isToolActionsDisabled || e.num === null,
              'tools-legend__item--no-command': e.num === null,
              'long-press-triggered': toolPress[e.key]?.triggered,
              'blink-border': toolPress[e.key]?.blinking,
              'expanded': showToolInfo === e.key,
              'tools-legend__item--unknown': e.unknown
            }"
            :style="e.id !== null && toolsUsed.includes(e.id) ? { boxShadow: `inset 0 0 0 3px ${getToolColor(e.id)}` } : {}"
            :title="getEntryTooltip(e)"
            @mousedown="isToolActionsDisabled || e.num === null ? null : startToolPress(e.key, $event)"
            @mouseup="isToolActionsDisabled || e.num === null ? null : endToolPress(e.key)"
            @mouseleave="isToolActionsDisabled || e.num === null ? null : cancelToolPress(e.key)"
            @touchstart="isToolActionsDisabled || e.num === null ? null : startToolPress(e.key, $event)"
            @touchend="isToolActionsDisabled || e.num === null ? null : endToolPress(e.key)"
            @touchcancel="isToolActionsDisabled || e.num === null ? null : cancelToolPress(e.key)"
          >
            <div class="long-press-indicator long-press-horizontal" :style="{ width: `${toolPress[e.key]?.progress || 0}%` }"></div>
            <!-- Small dot in the top-right corner when the tool has a stored
                 TLO in the tool library. -->
            <span
              v-if="toolHasTlo(e.tool)"
              class="tools-legend__tlo-dot"
              :title="`TLO stored (${formatDiameter(e.tool?.offsets?.tlo ?? 0)}${getDistanceUnitLabel(appStore.unitsPreference.value)})`"
            ></span>
            <!-- Only a magazine slot gets the SLOT pill; any other tool is a
                 regular button. -->
            <span v-if="e.slot !== null" class="tools-legend__pill">
              <span class="tools-legend__pill-word">Slot</span>
              <span class="tools-legend__pill-num">{{ e.slot }}</span>
            </span>
            <span v-if="showToolInfo !== e.key" class="tools-legend__id" :class="{ 'tools-legend__id--empty': e.id === null }">{{ e.id !== null ? `Tool ${e.id}` : 'Empty' }}</span>
            <!-- Expanded: the tool's name first; diameter and type only when
                 it has no name. -->
            <span v-if="showToolInfo === e.key && e.tool" class="tool-name-expanded">
              <span class="tool-id-label">#{{ e.id }}</span>
              <template v-if="e.tool.name && e.tool.name.trim()"> · {{ e.tool.name.trim() }}</template>
              <template v-else>
                <span v-if="e.tool.diameter"> · Ø{{ formatDiameter(e.tool.diameter) }}{{ getDistanceUnitLabel(appStore.unitsPreference.value) }}</span>
                <span v-if="e.tool.type"> · {{ toolTypeLabel(e.tool.type) }}</span>
              </template>
            </span>
          </div>
        </div>

        <!-- Scroll Down Button -->
        <button
          v-if="legendEntries.length > 8"
          class="tools-scroll-btn tools-scroll-btn--down"
          @mousedown="startScrollPress('down')"
          @mouseup="stopScrollPress"
          @mouseleave="stopScrollPress"
          @touchstart="startScrollPress('down')"
          @touchend="stopScrollPress"
          @touchcancel="stopScrollPress"
          aria-label="Scroll tools down"
        >
          <svg width="24" height="24" viewBox="0 0 24 24" fill="none" xmlns="http://www.w3.org/2000/svg">
            <path d="M12 16L6 10L18 10L12 16Z" fill="currentColor"/>
          </svg>
        </button>

        <!-- Manual Tool: Slot numbering only, M6 T<magazine size + 1> (a manual
             change). With Tool ID numbering, tools outside the magazine have
             buttons of their own. -->
        <div
          v-if="showManualTool"
          :key="'manual'"
          class="tools-legend__item manual-tool"
          :class="{
            'active': currentTool > numberOfToolsToShow && currentTool < probeToolNumber,
            'used': toolsUsed.some(t => t > numberOfToolsToShow && t < probeToolNumber),
            'disabled': isToolActionsDisabled,
            'long-press-triggered': toolPress['manual']?.triggered,
            'blink-border': toolPress['manual']?.blinking
          }"
          :title="`${manualToolLabel} (Hold to change)`"
          @mousedown="isToolActionsDisabled ? null : startToolPress('manual', $event)"
          @mouseup="isToolActionsDisabled ? null : endToolPress('manual')"
          @mouseleave="isToolActionsDisabled ? null : cancelToolPress('manual')"
          @touchstart="isToolActionsDisabled ? null : startToolPress('manual', $event)"
          @touchend="isToolActionsDisabled ? null : endToolPress('manual')"
          @touchcancel="isToolActionsDisabled ? null : cancelToolPress('manual')"
        >
          <div class="long-press-indicator long-press-horizontal" :style="{ width: `${toolPress['manual']?.progress || 0}%` }"></div>
          <span class="tools-legend__label">{{ manualToolLabel }}</span>
        </div>

        <!-- Probe Tool -->
        <div
          v-if="showProbeTool"
          :key="'probe'"
          class="tools-legend__item probe-tool"
          :class="{
            'active': currentTool === probeToolNumber,
            'disabled': isToolActionsDisabled,
            'long-press-triggered': toolPress['probe']?.triggered,
            'blink-border': toolPress['probe']?.blinking
          }"
          :title="`Probe (Hold to load T${probeToolNumber})`"
          @mousedown="isToolActionsDisabled ? null : startToolPress('probe', $event)"
          @mouseup="isToolActionsDisabled ? null : endToolPress('probe')"
          @mouseleave="isToolActionsDisabled ? null : cancelToolPress('probe')"
          @touchstart="isToolActionsDisabled ? null : startToolPress('probe', $event)"
          @touchend="isToolActionsDisabled ? null : endToolPress('probe')"
          @touchcancel="isToolActionsDisabled ? null : cancelToolPress('probe')"
        >
          <div class="long-press-indicator long-press-horizontal" :style="{ width: `${toolPress['probe']?.progress || 0}%` }"></div>
          <!-- Same TLO dot as the slot buttons: the probe lives in the tool
               library under its own tool number, so its stored offset shows
               here too. -->
          <span
            v-if="toolHasTlo(probeLibraryTool)"
            class="tools-legend__tlo-dot"
            :title="`TLO stored (${formatDiameter(probeLibraryTool?.offsets?.tlo ?? 0)}${getDistanceUnitLabel(appStore.unitsPreference.value)})`"
          ></span>
          <span class="tools-legend__pill">
            <span class="tools-legend__pill-word">Probe</span>
            <svg class="tools-legend__pill-icon" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path fill-rule="evenodd" d="M8.5 2h7a2 2 0 0 1 2 2v3.5a2 2 0 0 1-2 2h-7a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2zm.75 4.25a.75.75 0 0 0 0 1.5h5.5a.75.75 0 0 0 0-1.5z"/><path d="M9.3 10h5.4l-1.5 2.4h-2.4z"/><rect x="11.1" y="12.2" width="1.8" height="5.6" rx=".5"/><circle cx="12" cy="19.9" r="2.5"/></svg>
          </span>
          <span class="tools-legend__id">Tool {{ probeToolNumber }}</span>
        </div>

        <!-- TLS Tool -->
        <div
          v-if="showTlsTool"
          :key="'tls'"
          class="tools-legend__item tls-tool"
          :class="{
            'disabled': isToolActionsDisabled || currentTool === 0,
            'glow': shouldTLSGlow,
            'long-press-triggered': toolPress['tls']?.triggered,
            'blink-border': toolPress['tls']?.blinking
          }"
          title="TLS - Tool Length Setter (Hold to measure current tool)"
          @mousedown="isToolActionsDisabled || currentTool === 0 ? null : startToolPress('tls', $event)"
          @mouseup="isToolActionsDisabled || currentTool === 0 ? null : endToolPress('tls')"
          @mouseleave="isToolActionsDisabled || currentTool === 0 ? null : cancelToolPress('tls')"
          @touchstart="isToolActionsDisabled || currentTool === 0 ? null : startToolPress('tls', $event)"
          @touchend="isToolActionsDisabled || currentTool === 0 ? null : endToolPress('tls')"
          @touchcancel="isToolActionsDisabled || currentTool === 0 ? null : cancelToolPress('tls')"
        >
          <div class="long-press-indicator long-press-horizontal" :style="{ width: `${toolPress['tls']?.progress || 0}%` }"></div>
          <span class="tools-legend__label">TLS</span>
        </div>
      </div>

      <!-- I/O Switches controls - lower left -->
      <div class="coolant-controls" :class="{ 'controls-disabled': isCoolantDisabled }">
        <div
          v-for="(switchConfig, key) in enabledIOSwitches"
          :key="key"
          :class="['spindle-toggle', { 'spindle-toggle--hold': switchConfig.holdToActivate }]"
          :title="switchConfig.holdToActivate ? `${switchConfig.label} (Hold 1s to ${ioSwitchStates[key] ? 'turn off' : 'turn on'})` : undefined"
          @mousedown="switchConfig.holdToActivate && !isCoolantDisabled ? startAuxHold(key, $event) : null"
          @mouseup="switchConfig.holdToActivate ? endAuxHold(key) : null"
          @mouseleave="switchConfig.holdToActivate ? cancelAuxHold(key) : null"
          @touchstart.passive="switchConfig.holdToActivate && !isCoolantDisabled ? startAuxHold(key, $event) : null"
          @touchend="switchConfig.holdToActivate ? endAuxHold(key) : null"
          @touchcancel="switchConfig.holdToActivate ? cancelAuxHold(key) : null"
        >
          <div
            v-if="switchConfig.holdToActivate"
            class="long-press-indicator long-press-horizontal aux-hold-fill"
            :style="{ width: `${auxHoldState[key]?.progress || 0}%` }"
          ></div>
          <div
            v-if="switchConfig.holdToActivate"
            class="switch switch--hold"
            :class="{ 'is-on': ioSwitchStates[key], 'is-disabled': isIOSwitchDisabled(key) }"
            role="switch"
            :aria-checked="ioSwitchStates[key]"
            :aria-disabled="isIOSwitchDisabled(key)"
          >
            <span class="slider"></span>
          </div>
          <label v-else class="switch">
            <input
              type="checkbox"
              :checked="ioSwitchStates[key]"
              @change="toggleIOSwitch(key)"
              :disabled="isIOSwitchDisabled(key)"
            >
            <span class="slider"></span>
          </label>
          <span class="spindle-toggle-name">
            {{ switchConfig.label }}<span v-if="switchConfig.holdToActivate || switchConfig.quickSec" class="aux-badges"><span v-if="switchConfig.holdToActivate" class="hold-sup">Hold</span><span v-if="switchConfig.quickSec" class="hold-sup">AutoOff</span></span>
          </span>
        </div>
      </div>

      <!-- Alarm: a dialog scoped to the visualizer card (centred in it, no
           full-screen scrim), styled like the app's dialogs rather than a
           glowing banner. -->
      <div class="visualizer-dialog" v-if="alarmMessage">
        <div class="visualizer-dialog__panel alarm-message-warning" role="alertdialog" aria-live="assertive">
          <h3 class="visualizer-dialog__title">{{ alarmHelp ? alarmHelp.title : 'Alarm' }}</h3>
          <div class="visualizer-dialog__content alarm-message-body">
            <div class="visualizer-dialog__icon" aria-hidden="true">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                <path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" />
                <path d="M12 9v4" />
                <path d="M12 17h.01" />
              </svg>
            </div>
            <div class="visualizer-dialog__text">
              <p v-if="alarmHelp" class="visualizer-dialog__message">{{ alarmHelp.fix }}</p>
              <p v-if="alarmCode != null || !alarmHelp" :class="alarmHelp ? 'visualizer-dialog__detail' : 'visualizer-dialog__message'">
                <span v-if="alarmCode != null" class="visualizer-dialog__code">Alarm {{ alarmCode }}</span>
                {{ alarmMessage }}
              </p>
            </div>
          </div>
          <p v-if="unlockBlocked" class="visualizer-dialog__blocked">
            The controller refuses to unlock while the cause is still active. Release the E-stop, clear the switch, or fix the motor fault input, and it will unlock on the next try.
          </p>
          <div class="visualizer-dialog__actions alarm-message-right">
            <button class="alarm-unlock-btn" :class="{ unlocking }" :disabled="unlocking" @click="handleUnlock">
              <span v-if="unlocking" class="alarm-unlock-btn__spinner" aria-hidden="true"></span>
              <svg v-else width="16" height="16" viewBox="0 0 24 24" fill="none" xmlns="http://www.w3.org/2000/svg">
                <path d="M17 11H7C5.89543 11 5 11.8954 5 13V19C5 20.1046 5.89543 21 7 21H17C18.1046 21 19 20.1046 19 19V13C19 11.8954 18.1046 11 17 11Z" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
                <circle cx="12" cy="16" r="1" fill="currentColor"/>
                <path d="M7 11V7C7 5.67392 7.52678 4.40215 8.46447 3.46447C9.40215 2.52678 10.6739 2 12 2C13.3261 2 14.5979 2.52678 15.5355 3.46447C16.4732 4.40215 17 5.67392 17 7V11" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
              </svg>
              <template v-if="unlocking">Unlocking… {{ unlockSecondsLeft }}s</template>
              <template v-else>Press to Unlock</template>
            </button>
          </div>
        </div>
      </div>

      <!-- Out of bounds warning: the single place this is shown (pre-run and
           while running) so the Job Info card stays a plain info card. -->
      <!-- Banners below hide while the alarm dialog is up: they share its
           z-index, paint after it and covered its Unlock button. -->
      <div class="out-of-bounds-warning" v-if="showOutOfBoundsWarning && !alarmMessage">
        <span class="out-of-bounds-warning__icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" />
            <path d="M12 9v4" />
            <path d="M12 17h.01" />
          </svg>
        </span>
        <span>{{ outOfBoundsMessage }}</span>
      </div>

      <!-- Job start is measuring the loaded tool: nothing measured it since
           power-up, and the Z0 kept in the controller needs its length. -->
      <div
        v-if="(measureBeforeJobTool > 0 || measureAfterHomeTool > 0) && !alarmMessage"
        class="zero-keep-step"
        role="status"
      >
        <span class="zero-keep-step__icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M12 2v14" />
            <path d="M7 11l5 5 5-5" />
            <path d="M5 21h14" />
          </svg>
        </span>
        <span v-if="measureBeforeJobTool > 0">Measuring T{{ measureBeforeJobTool }} before the job: it has no measured length, and your Z0 needs it.</span>
        <span v-else>Measuring T{{ measureAfterHomeTool }} after homing: nothing has measured it since power-up.</span>
      </div>

      <!-- The stream is holding for an accessory that stopped answering (e.g.
           the dust boot while its radio reconnects): the last move is re-sent
           when it is back, and the job pauses with a dialog if it never is.
           Same card as the measuring banner, in violet. -->
      <div
        v-if="accessoryWait"
        class="zero-keep-step zero-keep-step--accessory"
        role="status"
      >
        <span class="zero-keep-step__icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M5 12.55a11 11 0 0 1 14.08 0" />
            <path d="M1.42 9a16 16 0 0 1 21.16 0" />
            <path d="M8.53 16.11a6 6 0 0 1 6.95 0" />
            <path d="M12 20h.01" />
          </svg>
        </span>
        <span>Waiting for the {{ accessoryWait }} to answer. Its last move is sent again as soon as it reconnects.</span>
      </div>

      <!-- A tool change is touching off the OUTGOING tool first so the Z0 set
           before any tool length reference carries over. Same card as the
           out-of-bounds warning, in blue; gone as soon as the step ends
           (ZERO_KEEP_END, tool change done, stop or alarm). -->
      <div
        v-if="zeroKeepStepTool > 0 && !alarmMessage"
        class="zero-keep-step"
        :class="{ 'zero-keep-step--raised': showOutOfBoundsWarning }"
        role="status"
      >
        <span class="zero-keep-step__icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <path d="M12 2v14" />
            <path d="M7 11l5 5 5-5" />
            <path d="M5 21h14" />
          </svg>
        </span>
        <span>Measuring T{{ appStore.status.zeroKeepTool }} first to keep your Z0. The new tool is measured right after.</span>
      </div>

      <!-- Z0 set before a Tool Length Reference: information only. The next
           tool setter run measures this tool and keeps the Z0. -->
      <div
        v-if="tlrZeroNotice && !(zeroKeepStepTool > 0) && !alarmMessage"
        class="tlr-zero-notice"
        :class="{ 'tlr-zero-notice--raised': showOutOfBoundsWarning, 'tlr-zero-notice--problem': tlrZeroNotice === 'swapped' }"
        role="status"
      >
        <span class="tlr-zero-notice__icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
            <circle cx="12" cy="12" r="10" />
            <path d="M12 16v-4" />
            <path d="M12 8h.01" />
          </svg>
        </span>
        <span v-if="tlrZeroNotice === 'swapped'">Z0 was set with T{{ appStore.status.zeroTool }}, but T{{ appStore.status.tool }} is in the spindle now. Set Z0 again before cutting.</span>
        <span v-else-if="tlrZeroNotice === 'unmeasured'">T{{ appStore.status.tool }} has no measured length. Run TLS now, or it's measured automatically when the job starts.</span>
        <span v-else>Z0 is set, no tool length reference yet. At the next tool change T{{ appStore.status.tool }} is measured first, so your Z0 carries over.</span>
      </div>

      <!-- Tool ID numbering: tools this program uses that no magazine slot
           holds. They still run, as manual changes; this says so before Start
           instead of as a hand-load prompt mid-job. Never blocks Start. Tap
           to load them into the magazine when there is room to. -->
      <button
        v-if="magazineNotice && !isJobActive && props.jobLoaded && !alarmMessage"
        class="maint-notice"
        :class="{ 'maint-notice--static': !magazineMappable }"
        role="status"
        :style="{ bottom: magazineNoticeBottom + 'px' }"
        @click="magazineMappable && (showMagazineMap = true)"
      >
        <span class="maint-notice__icon" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><circle cx="12" cy="12" r="10" /><path d="M12 7v6m0 3.5v.5" /></svg>
        </span>
        <span class="maint-notice__text">{{ magazineNotice }}</span>
      </button>

      <!-- Override Controls - above control buttons -->
      <div class="override-controls">
        <div class="override-panel">
          <div class="override-row">
            <span class="override-label">Feedrate</span>
            <div class="override-value-stack">
              <span class="override-value">{{ formatFeedRate(appStore.status.feedRate, appStore.unitsPreference.value) }} {{ getFeedRateUnitLabel(appStore.unitsPreference.value) }}</span>
            </div>
          </div>
          <div class="override-stepper">
            <button
              class="override-step"
              :disabled="overrideControls.feed.value <= OVERRIDE_MIN"
              aria-label="Decrease by 10%"
              @pointerdown.prevent="overrideControls.startRepeat(() => overrideControls.feed.step(-10))"
              @pointerup="overrideControls.stopRepeat"
              @pointerleave="overrideControls.stopRepeat"
              @pointercancel="overrideControls.stopRepeat"
              @contextmenu.prevent
            >−</button>
            <button
              class="override-current"
              :class="{ 'is-default': overrideControls.feed.value === 100 }"
              title="Reset to 100%"
              @click="overrideControls.feed.reset()"
            >{{ overrideControls.feed.value }}%</button>
            <button
              class="override-step"
              :disabled="overrideControls.feed.value >= OVERRIDE_MAX"
              aria-label="Increase by 10%"
              @pointerdown.prevent="overrideControls.startRepeat(() => overrideControls.feed.step(10))"
              @pointerup="overrideControls.stopRepeat"
              @pointerleave="overrideControls.stopRepeat"
              @pointercancel="overrideControls.stopRepeat"
              @contextmenu.prevent
            >+</button>
          </div>
        </div>
        <!-- Spindle panel. Always one row of three cells, the same shape
             as Feedrate — only what the cells DO changes:
               program running  → override stepper (unchanged; an override
                                  only means anything while a program runs)
               spindle turning  → [ − ][ STOP ][ + ], stepping re-issues at
                                  the new speed like the feedrate override
               otherwise        → [ CW ][ rpm ][ CCW ], tap rpm for presets
             The live readout stays in the header throughout, so nothing
             needs a second place to show the speed. -->
        <div class="override-panel">
          <div class="override-row">
            <span class="override-label">Spindle</span>
            <div class="override-value-stack">
              <span class="override-value">{{ `${appStore.status.spindleRpmActual} / ${appStore.status.spindleRpmTarget} rpm` }}</span>
            </div>
          </div>
          <div class="override-stepper">
            <template v-if="isJobRunning">
              <button
                class="override-step"
                :disabled="overrideControls.spindle.value <= OVERRIDE_MIN"
                aria-label="Decrease by 10%"
                @pointerdown.prevent="overrideControls.startRepeat(() => overrideControls.spindle.step(-10))"
                @pointerup="overrideControls.stopRepeat"
                @pointerleave="overrideControls.stopRepeat"
                @pointercancel="overrideControls.stopRepeat"
                @contextmenu.prevent
              >−</button>
              <button
                class="override-current"
                :class="{ 'is-default': overrideControls.spindle.value === 100 }"
                title="Reset to 100%"
                @click="overrideControls.spindle.reset()"
              >{{ overrideControls.spindle.value }}%</button>
              <button
                class="override-step"
                :disabled="overrideControls.spindle.value >= OVERRIDE_MAX"
                aria-label="Increase by 10%"
                @pointerdown.prevent="overrideControls.startRepeat(() => overrideControls.spindle.step(10))"
                @pointerup="overrideControls.stopRepeat"
                @pointerleave="overrideControls.stopRepeat"
                @pointercancel="overrideControls.stopRepeat"
                @contextmenu.prevent
              >+</button>
            </template>

            <!-- Turning: centre stops, flanks trim the speed live. -->
            <template v-else-if="isSpindleTurning">
              <button
                class="override-step"
                :disabled="!canStepRpmDown"
                aria-label="Decrease spindle speed"
                @pointerdown.prevent="overrideControls.startRepeat(() => { stepRpm(-1); resendAtCurrentSpeed(); })"
                @pointerup="overrideControls.stopRepeat"
                @pointerleave="overrideControls.stopRepeat"
                @pointercancel="overrideControls.stopRepeat"
                @contextmenu.prevent
              >−</button>
              <button
                class="override-current spindle-run__stop"
                :disabled="!storeIsConnected"
                @click="sendSpindleStop"
                title="Stop spindle (M5)"
              >STOP</button>
              <button
                class="override-step"
                :disabled="!canStepRpmUp"
                aria-label="Increase spindle speed"
                @pointerdown.prevent="overrideControls.startRepeat(() => { stepRpm(1); resendAtCurrentSpeed(); })"
                @pointerup="overrideControls.stopRepeat"
                @pointerleave="overrideControls.stopRepeat"
                @pointercancel="overrideControls.stopRepeat"
                @contextmenu.prevent
              >+</button>
            </template>

            <!-- Idle: the flanks start it, the centre sets the speed. -->
            <template v-else>
              <!-- Starting the spindle is a 1 s hold, never a tap: a brush
                   against the screen must not spin it up. -->
              <button
                class="override-step spindle-run__dir"
                :disabled="isSpindleRunDisabled"
                title="Hold to start spindle clockwise (M3)"
                @pointerdown.prevent="startSpindleHold('cw')"
                @pointerup="cancelSpindleHold"
                @pointerleave="cancelSpindleHold"
                @pointercancel="cancelSpindleHold"
                @contextmenu.prevent
              >
                <span class="spindle-run__hold-fill" :style="{ width: `${spindleHold.dir === 'cw' ? spindleHold.progress : 0}%` }"></span>
                <svg class="spindle-run__icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                  <path d="M21 12a9 9 0 1 1-3.5-7.1"/><polyline points="21 3 21 8 16 8"/>
                  <text x="12" y="12" class="spindle-run__icon-text">CW</text>
                </svg>
                <span>HOLD</span>
              </button>
              <button
                class="override-current spindle-run__value"
                :class="{ 'is-open': showSpindlePresets }"
                :disabled="isSpindleRunDisabled"
                title="Tap for preset speeds"
                @click.stop="toggleSpindlePresets"
              >{{ spindleRPM }}</button>
              <button
                class="override-step spindle-run__dir"
                :disabled="isSpindleRunDisabled"
                title="Hold to start spindle counter-clockwise (M4)"
                @pointerdown.prevent="startSpindleHold('ccw')"
                @pointerup="cancelSpindleHold"
                @pointerleave="cancelSpindleHold"
                @pointercancel="cancelSpindleHold"
                @contextmenu.prevent
              >
                <span class="spindle-run__hold-fill" :style="{ width: `${spindleHold.dir === 'ccw' ? spindleHold.progress : 0}%` }"></span>
                <svg class="spindle-run__icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                  <path d="M3 12a9 9 0 1 0 3.5-7.1"/><polyline points="3 3 3 8 8 8"/>
                  <text x="12" y="12" class="spindle-run__icon-text">CCW</text>
                </svg>
                <span>HOLD</span>
              </button>
            </template>

            <div v-if="showSpindlePresets" class="spindle-run__presets" @pointerdown.stop>
              <button
                v-for="v in rpmPresets"
                :key="v"
                class="spindle-run__preset"
                :class="{ 'is-current': v === spindleRPM }"
                @click="applyPreset(v)"
              >{{ v }}</button>
            </div>
          </div>
        </div>
      </div>

      <!-- Control buttons - bottom center -->
      <!-- Probing no longer disables the whole group: Cycle, Trace and From
           Line each gate on isProbing themselves, so Stop stays live as the
           way to abort a running probe. -->
      <div class="control-buttons" :class="{ 'controls-disabled': !store.isConnected.value || (store.homingStartupRequired.value && !store.isHomed.value) }">
        <button
          class="control-btn control-btn--primary"
          :disabled="!canStartOrResume || (isJobRunning && !isOnHold)"
          @click="handleCycle"
          :title="isOnHold ? 'Resume Job' : 'Start Job'"
        >
          <svg class="btn-icon" viewBox="0 0 24 24" fill="currentColor"><path d="M6 4l14 8-14 8V4z"/></svg>
          {{ isOnHold ? 'Resume' : 'Cycle' }}
        </button>
        <!-- Pause: shown when job is active (running/hold) -->
        <button
          v-if="isJobActive"
          class="control-btn control-btn--secondary"
          :disabled="!canPause"
          @click="handlePause"
          title="Pause Job"
        >
          <svg class="btn-icon" viewBox="0 0 24 24" fill="currentColor"><rect x="6" y="4" width="4" height="16" rx="1"/><rect x="14" y="4" width="4" height="16" rx="1"/></svg>
          Pause
        </button>
        <button
          class="control-btn control-btn--danger"
          @click="handleStop"
          :title="store.isProbing.value ? 'Stop Probe' : 'Stop Job'"
        >
          <svg class="btn-icon" viewBox="0 0 24 24" fill="currentColor"><rect x="5" y="5" width="14" height="14" rx="1"/></svg>
          Stop
        </button>
        <!-- From Line: shown when no job is active -->
        <button
          v-if="!isJobActive"
          class="control-btn control-btn--start-from-line"
          :disabled="!canStartFromLine"
          @click="openStartFromLineDialog()"
          title="Start from specific line"
        >
          <svg class="btn-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
            <path d="M4 6h16M4 12h16M4 18h7" />
            <path d="M15 15l4 4m0-4l-4 4" />
          </svg>
          From Line
        </button>
      </div>

      <!-- Probe button - bottom right -->
      <button class="probe-button" @click="openProbeDialog" title="Probe" :disabled="isProbeDisabled">
        <span class="probe-label">Probe</span>
        <svg class="probe-icon" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path fill-rule="evenodd" d="M8.5 2h7a2 2 0 0 1 2 2v3.5a2 2 0 0 1-2 2h-7a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2zm.75 4.25a.75.75 0 0 0 0 1.5h5.5a.75.75 0 0 0 0-1.5z"/><path d="M9.3 10h5.4l-1.5 2.4h-2.4z"/><rect x="11.1" y="12.2" width="1.8" height="5.6" rx=".5"/><circle cx="12" cy="19.9" r="2.5"/></svg>
      </button>
    </div>
  </section>

  <!-- Probe Dialog -->
  <ProbeDialog
    :show="showProbeDialog"
    :is-probing="store.isProbing.value"
    :probe-active="getPinState('P')"
    @close="showProbeDialog = false"
  />

  <!-- File Manager Dialog -->
  <FileManagerDialog
    :show="showFileManager"
    @close="showFileManager = false"
  />

  <!-- Start from Line Dialog -->
  <MagazineMapDialog
    v-if="showMagazineMap"
    :filename="props.jobLoaded?.filename || ''"
    :program-tools="magazineProgramTools"
    :slot-count="magazineSlots"
    :tools="libraryTools"
    :loaded-tool="toolAlreadyLoaded"
    @close="showMagazineMap = false"
    @mapped="showMagazineMap = false"
  />
  <StartFromLineDialog
    :show="showStartFromLineDialog"
    :filename="props.jobLoaded?.filename || ''"
    :total-lines="props.jobLoaded?.totalLines || 0"
    :initial-line="startFromLineInitial"
    @close="showStartFromLineDialog = false"
    @started="handleStartFromLineSuccess"
  />


  <!-- Transform Context Menu (Top/Front view) -->
  <TransformContextMenu
    :visible="showTransformMenu"
    :x="transformMenuX"
    :y="transformMenuY"
    :view="props.view"
    :has-file="hasFile"
    :can-reset="canResetTransform"
    :is-connected="storeIsConnected"
    :world-x="worldCoordX"
    :world-y="worldCoordY"
    @rotate="handleTransformRotate"
    @mirror="handleTransformMirror"
    @offset="handleTransformOffset"
    @reset="handleTransformReset"
    @move-spindle="handleMoveSpindleHere"
    @close="closeTransformMenu"
  />

  <!-- Offset Dialog -->
  <OffsetDialog
    :show="showOffsetDialog"
    :view="props.view"
    @apply="handleOffsetApply"
    @close="showOffsetDialog = false"
  />

  <!-- Move Spindle Dialog -->
  <Dialog
    v-if="showMoveSpindleDialog"
    size="small"
    :show-header="false"
    :close-on-backdrop-click="false"
    @close="showMoveSpindleDialog = false"
  >
    <div class="move-to-dialog">
      <div class="move-to-header">
        <h2>Move To</h2>
      </div>
      <p class="move-to-description">
        Move spindle to specified machine coordinates. Z will move to safe height first.
      </p>
      <div class="move-to-content">
        <div class="move-to-input-group">
          <label class="move-to-label">X</label>
          <UnitInput :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
            ref="moveSpindleXInput"
            class="move-to-input"
            v-model="moveSpindleX"
            @keydown.enter="executeMoveSpindle"
          />
          <span class="move-to-unit">{{ getDistanceUnitLabel(appStore.unitsPreference.value) }}</span>
        </div>
        <div class="move-to-input-group">
          <label class="move-to-label">Y</label>
          <UnitInput :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
            class="move-to-input"
            v-model="moveSpindleY"
            @keydown.enter="executeMoveSpindle"
          />
          <span class="move-to-unit">{{ getDistanceUnitLabel(appStore.unitsPreference.value) }}</span>
        </div>
      </div>
      <div class="move-to-actions">
        <button class="move-to-btn move-to-btn-secondary" @click="showMoveSpindleDialog = false">Cancel</button>
        <button class="move-to-btn move-to-btn-primary" @click="executeMoveSpindle">Move</button>
      </div>
    </div>
  </Dialog>

  <FileBrowserDialog
    v-if="showGcodePicker"
    title="Load G-code from external drive"
    mode="open"
    :extensions="['.nc', '.gcode', '.gc', '.ngc', '.tap', '.txt']"
    :on-submit="loadGcodeFromPath"
    @close="showGcodePicker = false"
    @done="showGcodePicker = false"
  />
</template>

<script setup lang="ts">
import UnitInput from '@/components/UnitInput.vue';
import { ref, computed, onMounted, onUnmounted, watch, nextTick, reactive } from 'vue';
import { getAlarmHelp } from '@/lib/alarm-help';
import * as THREE from 'three';
import GCodeVisualizer from './visualizer/gcode-visualizer.js';
import { createGridLines, createGridTickLabels, createWorkspaceOutline, createSideViewGrid, createCoordinateAxes, createDynamicAxisLabels, createHomeIndicator, setHomeIndicatorOpacity, getOverlayOpacity, generateCuttingPointer } from './visualizer/helpers.js';
import { api } from './api';
import { BRIDGE_DEVICE, bridgeOutputIndex, parseBridgeOutputs, auxOffCommand, auxQuickSec, pluginOutputRef } from '../../lib/aux-outputs';
import { pluginOutputs, findPluginOutput, watchPluginOutputs } from '../../lib/plugin-outputs';
import { dustBoot, watchDustBoot, dustBootCommand, sendDustBoot, setDustBootTarget, DUST_BOOT_OUTPUT_ID, DUST_BOOT_NAME, DUST_BOOT_ON, DUST_BOOT_OFF } from '../../lib/dust-boot';
import { useSpindleControl } from '../../composables/useSpindleControl';
import { getToolsFromInit } from '@/lib/init';
import { getSettings, updateSettings, settingsStore } from '../../lib/settings-store.js';
import { useToolpathStore } from './store';
import { useAppStore } from '../../composables/use-app-store';
import Dialog from '../../components/Dialog.vue';
import ConfirmPanel from '../../components/ConfirmPanel.vue';
import FileBrowserDialog from '../../components/FileBrowserDialog.vue';
import { useKioskDetection } from '../../composables/useKioskDetection';
import { ensureHomed } from '../../composables/useUnhomedGuard';
import ProgressBar from '../../components/ProgressBar.vue';
import ProbeDialog from '../probe/ProbeDialog.vue';
import FileManagerDialog from '../file-manager/FileManagerDialog.vue';
import StartFromLineDialog from './StartFromLineDialog.vue';
import MagazineMapDialog from '../tools/MagazineMapDialog.vue';
import TransformContextMenu from './TransformContextMenu.vue';
import OffsetDialog from './OffsetDialog.vue';
import { rotateGCode, mirrorGCode, offsetGCode } from './transform/gcode-transformer';
import { useOverrideControls, OVERRIDE_MIN, OVERRIDE_MAX } from '@/composables/use-override-controls';
import { formatFeedRate, getFeedRateUnitLabel, formatDistance, getDistanceUnitLabel, mmToInches, inchesToMm } from '@/lib/units';
import ToggleSwitch from '@/components/ToggleSwitch.vue';
import { toolTypeLabel } from '@/features/tools/tool-types';
// Probing is now handled server-side

const store = useToolpathStore();
const appStore = useAppStore();
const { isJobRunning, isConnected: storeIsConnected } = appStore;
const overrideControls = useOverrideControls();

const safeZHeightMm = computed(() => getSettings()?.safeZHeight ?? -5);

type AxisHome = 'min' | 'max';
type MachineOrientation = {
  xHome: AxisHome;
  yHome: AxisHome;
  zHome: AxisHome;
  homeCorner: 'front-left' | 'front-right' | 'back-left' | 'back-right';
};

const presets = [
  { id: 'top', label: 'Top' },
  { id: 'front', label: 'Side' },
  { id: 'iso', label: '3D' },
  { id: 'split', label: 'Split' }
] as const;

const DEFAULT_GRID_SIZE_MM = 400;
const DEFAULT_Z_TRAVEL_MM = 100;

const props = withDefaults(defineProps<{
  view: 'top' | 'front' | 'iso' | 'split';
  theme: 'light' | 'dark';
  senderStatus?: string;
  machineState?: { isToolChanging?: boolean };
  jobLoaded?: { filename: string; loadedAt?: string; currentLine: number; totalLines: number; status: 'running' | 'paused' | 'stopped' | 'completed'; sourceFile?: string; isTemporary?: boolean } | null;
  workCoords?: { x: number; y: number; z: number; a: number };
  machineCoords?: { x: number; y: number; z: number; a: number };
  workOffset?: { x: number; y: number; z: number; a: number };
  gridSizeX?: number;
  gridSizeY?: number;
  zMaxTravel?: number | null;
  machineOrientation?: MachineOrientation;
  spindleRpmTarget?: number;
  spindleRpmActual?: number;
  alarmMessage?: string;
  alarmCode?: number | string | null;
  alarmFromStartup?: boolean;
  currentTool?: number;
  toolLengthSet?: boolean;
}>(), {
  view: 'top', // Default to top view
  theme: 'dark', // Default to dark theme
  senderStatus: 'connecting',
  machineState: () => ({ isToolChanging: false }),
  workCoords: () => ({ x: 0, y: 0, z: 0, a: 0 }),
  machineCoords: () => ({ x: 0, y: 0, z: 0, a: 0 }),
  workOffset: () => ({ x: 0, y: 0, z: 0, a: 0 }),
  gridSizeX: DEFAULT_GRID_SIZE_MM,
  gridSizeY: DEFAULT_GRID_SIZE_MM,
  zMaxTravel: DEFAULT_Z_TRAVEL_MM,
  machineOrientation: () => ({ xHome: 'min', yHome: 'max', zHome: 'max', homeCorner: 'back-left' }),
  spindleRpmTarget: 0,
  spindleRpmActual: 0,
  jobLoaded: null,
  toolLengthSet: false
});

const emit = defineEmits<{
  (e: 'change-view', value: 'top' | 'front' | 'iso' | 'split'): void;
}>();

const normalizedSenderStatus = computed(() => (props.senderStatus || '').toLowerCase());

const isToolChanging = computed(() => normalizedSenderStatus.value === 'tool-changing');
const isConnecting = computed(() => normalizedSenderStatus.value === 'connecting');
const isAlarm = computed(() => normalizedSenderStatus.value === 'alarm');
const alarmHelp = computed(() => getAlarmHelp(props.alarmCode, appStore.status.Pn || '', !!props.alarmFromStartup));

// Unlock: grblHAL refuses $X while the cause is still present (E-stop held,
// limit switch engaged, ...). Instead of making the user hammer the button,
// one press starts a 30 s attempt that retries the reset + unlock sequence
// every few seconds until the alarm clears or the time runs out.
const UNLOCK_WINDOW_SEC = 30;
const UNLOCK_RETRY_MS = 3000;
const unlocking = ref(false);
const unlockSecondsLeft = ref(0);
let unlockTicker: ReturnType<typeof setInterval> | null = null;
let unlockRun = 0;

const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));

// grblHAL answers $X with error 79 while the cause of the alarm is still
// present (E-stop held, limit engaged, motor fault input asserted). The
// retry loop keeps going, but the user needs to know the board is waiting
// on them, not on the button.
const unlockBlocked = ref(false);
const sendUnlockSequence = async (silent: boolean) => {
  // Only the first attempt is echoed to the terminal; the retries are
  // just polling and would flood it with identical lines and error:79s.
  const meta = { sourceId: 'client', silent };
  try {
    await api.sendCommand('\x18', { meta });
    await sleep(500);
    const res: any = await api.sendCommand('$X', { meta });
    unlockBlocked.value = res?.status === 'error' && Number(res?.errorCode) === 79;
  } catch (error) {
    console.error('Failed to send unlock command:', error);
  }
};

const stopUnlockAttempt = () => {
  unlockRun += 1;
  unlocking.value = false;
  unlockBlocked.value = false;
  unlockSecondsLeft.value = 0;
  if (unlockTicker) {
    clearInterval(unlockTicker);
    unlockTicker = null;
  }
};

const handleUnlock = async () => {
  if (unlocking.value) return;
  const run = ++unlockRun;
  unlocking.value = true;
  unlockSecondsLeft.value = UNLOCK_WINDOW_SEC;
  const startedAt = Date.now();
  unlockTicker = setInterval(() => {
    const left = UNLOCK_WINDOW_SEC - Math.floor((Date.now() - startedAt) / 1000);
    unlockSecondsLeft.value = Math.max(0, left);
    if (left <= 0) stopUnlockAttempt();
  }, 250);

  let attempt = 0;
  while (run === unlockRun && Date.now() - startedAt < UNLOCK_WINDOW_SEC * 1000) {
    await sendUnlockSequence(attempt++ > 0);
    if (run !== unlockRun) break;
    await sleep(UNLOCK_RETRY_MS);
  }
  if (run === unlockRun) stopUnlockAttempt();
};

// The alarm cleared (dialog goes away) or the component is torn down: stop retrying.
watch(() => props.alarmMessage, (msg) => { if (!msg) stopUnlockAttempt(); });
onUnmounted(() => stopUnlockAttempt());
const isHomingRequired = computed(() => normalizedSenderStatus.value === 'homing-required');
const isHoming = computed(() => normalizedSenderStatus.value === 'homing');

// Check if door is open via Pn pin state (even if status is idle)
const isDoorOpenViaPn = computed(() => {
  const pnString = appStore.status.Pn || '';
  return pnString.includes('D');
});

// Z0 was set while no Tool Length Reference existed. 'kept': the next tool
// setter run will measure the same tool and keep that Z0. 'swapped': a
// different tool is in the spindle now, so the Z0 can't be carried over.
// Outgoing tool being touched off right now to keep Z0 (0 = not in that step).
// A tool is loaded but nothing has measured it since power-up (no Tool Length
// Reference). A Z0 kept in the controller from an earlier session is only right
// once the tool is measured again, so point at TLS until something does:
// TLS itself, a tool change, or the Z0 carry-over. Job start also measures it
// automatically; this is the reminder for everything before that.
const shouldTLSGlow = computed(() =>
  (props.currentTool ?? 0) > 0 && !props.toolLengthSet);

const measureBeforeJobTool = computed(() => Number((appStore.status as any).measureBeforeJobTool) || 0);
const measureAfterHomeTool = computed(() => Number((appStore.status as any).measureAfterHomeTool) || 0);

const zeroKeepStepTool = computed(() => Number((appStore.status as any).zeroKeepTool) || 0);
// Display name for the accessory being waited for; unknown devices show as-is.
const ACCESSORY_NAMES: Record<string, string> = { autodustboot: 'dust boot' };
const accessoryWait = computed(() => {
  const id = String((appStore.status as any).accessoryWait || '');
  return id ? (ACCESSORY_NAMES[id] ?? id) : '';
});

// The measure-before-job / Z0 carry-over notes only apply when a tool changer
// plugin owns the tool settings and offers a tool setter: the same rule the
// server uses before it measures (LoadedToolMeasure.IsNeeded). Without one, a
// tool number left over from before (e.g. ATC removed, plugin disabled) must
// not promise a measurement that will never run.
const toolChangerSource = ref<string>('');
const toolChangerMeasures = computed(() => showTlsTool.value && toolChangerSource.value.trim() !== '');

const tlrZeroNotice = computed<'' | 'kept' | 'swapped' | 'unmeasured'>(() => {
  const st = appStore.status as any;
  if (!toolChangerMeasures.value) return '';
  // Same moment the TLS button blinks, with nothing else explaining it: say
  // why, and that job start takes care of it. Not while a job or tool change
  // runs (the job-start banner covers that), and a Z0 set this session gets
  // the notes below instead, which already say the tool will be measured.
  if (shouldTLSGlow.value && !st.zeroSetWithoutTlr && !isToolChanging.value && !isJobActive.value)
    return 'unmeasured';
  if (!st.zeroSetWithoutTlr || props.toolLengthSet
      // Mid tool change the tool number passes through T0 and the new tool
      // before the new one is measured; that is the Z0 being carried over,
      // not a swap. The blue step banner covers this stretch.
      || isToolChanging.value) return '';
  return (st.zeroTool ?? 0) === (st.tool ?? 0) ? 'kept' : 'swapped';
});

const isMachineConnected = computed(() => {
  const status = normalizedSenderStatus.value;
  return storeIsConnected.value && status !== 'setup-required' && status !== 'connecting';
});

// Job control computed properties
const isOnHold = computed(() => {
  const state = normalizedSenderStatus.value;
  return state === 'hold';
});

const canStartOrResume = computed(() => {
  if (!isMachineConnected.value) return false;

  // Don't allow start/resume when door is open (detected via Pn pin state or status)
  if (isDoorOpenViaPn.value) return false;

  const state = normalizedSenderStatus.value;

  // Don't allow start/resume when status is 'door'
  if (state === 'door') return false;

  if (props.jobLoaded?.filename && state === 'idle') {
    return true;
  }

  if (state === 'hold') {
    return true;
  }

  return false;
});

// Tool ID numbering with a magazine: the program's tools that no slot holds
// (in the Tool Library without a slot, or not in it at all). Slot numbering
// has nothing to report: every T there is a slot.
// The program's tools a tool changer would load (not T0, not the probe).
const magazineProgramTools = computed(() => {
  const probe = probeToolNumber.value;
  return toolsUsed.value
    .filter(tn => tn > 0 && tn !== probe)
    .map(tn => ({ toolId: tn, line: toolFirstLines.value[tn] ?? 0 }));
});
// The tool in the spindle, when the program starts with it and never goes back
// to it after another tool: its M6 is skipped, so there is nothing to load.
const toolAlreadyLoaded = computed<number | null>(() => {
  const tn = props.currentTool ?? 0;
  return tn > 0 && toolsUsed.value[0] === tn && !toolsReselected.value.has(tn) ? tn : null;
});
const magazineMissingIds = computed<number[]>(() => {
  if (toolNumbering.value !== 'toolId' || !magazineSlots.value) return [];
  const inMagazine = new Set(legendEntries.value.filter(e => e.slot !== null && e.id !== null).map(e => e.id));
  return magazineProgramTools.value.map(p => p.toolId)
    .filter(tn => !inMagazine.has(tn) && tn !== toolAlreadyLoaded.value);
});
// The map dialog has something to offer: a missing tool the library knows,
// and a slot that is empty or holds a tool this program doesn't use.
const magazineMappable = computed(() => {
  if (!magazineMissingIds.value.length) return false;
  const known = new Set(libraryTools.value.map((tl: any) => tl.toolId));
  if (!magazineMissingIds.value.some(tn => known.has(tn))) return false;
  const used = new Set(toolsUsed.value);
  return legendEntries.value.some(e => e.slot !== null && (e.id === null || !used.has(e.id)));
});
const showMagazineMap = ref(false);
// Opens once per program load, on the clients open when it was loaded. A
// program restored by a page reload a while later gets the notice only.
let magazinePromptedFor: string | null = null;
const MAGAZINE_PROMPT_WINDOW_MS = 2 * 60 * 1000;
const maybePromptMagazine = () => {
  const job = props.jobLoaded;
  if (!job?.filename || isJobActive.value) return;
  const key = `${job.filename}|${job.loadedAt ?? ''}`;
  if (magazinePromptedFor === key) return;
  magazinePromptedFor = key;
  const at = job.loadedAt ? Date.parse(job.loadedAt) : NaN;
  if (!Number.isFinite(at) || Date.now() - at > MAGAZINE_PROMPT_WINDOW_MS) return;
  if (magazineMappable.value) showMagazineMap.value = true;
};

const magazineNotice = computed(() => {
  const missing = magazineMissingIds.value.map(tn => `T${tn}`);
  if (!missing.length) return null;
  return missing.length === 1
    ? `${missing[0]} isn't in the magazine. It will be hand-loaded.`
    : `${missing.length} tools aren't in the magazine: ${missing.join(', ')}. They will be hand-loaded.`;
});

// Same lane as the TLR notice and the out-of-bounds warning; stacks above them.
const magazineNoticeBottom = computed(() => {
  let bottom = showOutOfBoundsWarning.value ? 256 : 186;
  if (tlrZeroNotice.value && !(zeroKeepStepTool.value > 0) && !props.alarmMessage) bottom += 66;
  return bottom;
});

const isJobActive = computed(() => {
  const state = normalizedSenderStatus.value;
  return state === 'running' || state === 'hold' || state === 'door' || state === 'tool-changing';
});

const canPause = computed(() => {
  if (!isMachineConnected.value || !props.jobLoaded?.filename) return false;
  const state = normalizedSenderStatus.value;
  return state === 'running' || state === 'tool-changing';
});

const canStop = computed(() => {
  if (!isMachineConnected.value || !props.jobLoaded?.filename) return false;
  const state = normalizedSenderStatus.value;
  return state === 'running' || state === 'hold' || state === 'door' || state === 'tool-changing';
});

const isToolActionsDisabled = computed(() => isToolChanging.value || isJobRunning.value || isConnecting.value || isAlarm.value || isHoming.value);
const isProbeDisabled = computed(() => isJobRunning.value || isConnecting.value || isAlarm.value || isHomingRequired.value || isHoming.value);
const isCoolantDisabled = computed(() => isConnecting.value || isAlarm.value || isHomingRequired.value || isHoming.value);
// The AutoDustBoot is also locked during a tool change: lowered at the rack it
// hits it (the server refuses an expand then too).
const isIOSwitchDisabled = (key: string) =>
  isCoolantDisabled.value || (key === DUST_BOOT_OUTPUT_ID && isToolChanging.value);

// Spindle run. Stricter than the I/O switches: those are coolant and aux
// outputs, this spins a cutter, so it also refuses while a job owns the
// machine and while the door is open. The stop button is deliberately NOT
// gated on any of this — stopping must stay available whenever there is a
// connection to stop through.
const {
  spindleRPM, rpmPresets, stepRpm, canStepRpmDown, canStepRpmUp,
  sendSpindleCW, sendSpindleCCW, sendSpindleStop, isSpindleTurning, resendAtCurrentSpeed,
} = useSpindleControl();
const isSpindleRunDisabled = computed(() =>
  isCoolantDisabled.value || isJobRunning.value || isDoorOpenViaPn.value
);

// Single tap on the value opens the preset list. It floats over the
// canvas, so any pointer down elsewhere closes it again.
const showSpindlePresets = ref(false);
const closePresetsOnOutside = () => { showSpindlePresets.value = false; };
const toggleSpindlePresets = () => {
  if (isSpindleRunDisabled.value) return;
  showSpindlePresets.value = !showSpindlePresets.value;
};
const applyPreset = (v: number) => {
  spindleRPM.value = v;
  showSpindlePresets.value = false;
};
watch(showSpindlePresets, (open) => {
  if (open) window.addEventListener('pointerdown', closePresetsOnOutside, { once: true });
  else window.removeEventListener('pointerdown', closePresetsOnOutside);
});
onUnmounted(() => window.removeEventListener('pointerdown', closePresetsOnOutside));

// Template refs
const canvas = ref<HTMLElement>();
const fileInput = ref<HTMLInputElement>();
const { isKiosk } = useKioskDetection();
const showGcodePicker = ref(false);

const chooseGcodeFile = () => {
  if (isKiosk.value) {
    showGcodePicker.value = true;
    return;
  }
  fileInput.value?.click();
};

const loadGcodeFromPath = async (payload: { fullPath?: string }) => {
  if (!payload.fullPath) return { success: false, error: 'No file selected' };
  try {
    const res = await fetch(`${api.baseUrl}/api/external-drives/read?path=${encodeURIComponent(payload.fullPath)}`);
    if (!res.ok) return { success: false, error: `Read failed (${res.status})` };
    const blob = await res.blob();
    const name = payload.fullPath.split(/[\\/]/).pop() || 'program.nc';
    const file = new File([blob], name, { type: 'text/plain' });
    isLoading.value = true;
    loadingError.value = false;
    loadingMessage.value = 'Uploading file...';
    loadingProgress.value = 0;
    await api.uploadGCodeFile(file);
    return { success: true };
  } catch (err: any) {
    const msg = err?.message || 'Failed to load file';
    loadingMessage.value = msg;
    loadingError.value = true;
    return { success: false, error: msg };
  }
};

// Configuration: Enable/disable auto-snap on tool buttons scroll
const ENABLE_TOOL_BUTTON_SNAP = false;

// Reactive state
const hasFile = ref(false);
const isLoading = ref(false);
// Set while a transform / reset has asked the server to reload the file
// and we are waiting for the resulting gcode-updated → content-ready
// round trip. The overlay stays up across that hand-off instead of being
// dropped by the caller and raised again by handleGCodeUpdate, which is
// what used to read as a flicker. Cleared when content lands, or by a
// safety timer if the server never answers.
let loadHandoffTimer: ReturnType<typeof setTimeout> | null = null;
const beginLoadHandoff = () => {
  if (loadHandoffTimer !== null) clearTimeout(loadHandoffTimer);
  loadHandoffTimer = setTimeout(() => {
    loadHandoffTimer = null;
    isLoading.value = false;
  }, 15000);
};
const endLoadHandoff = () => {
  if (loadHandoffTimer !== null) {
    clearTimeout(loadHandoffTimer);
    loadHandoffTimer = null;
  }
};
const loadingProgress = ref(0);
const loadingMessage = ref('');
const loadingError = ref(false);
const showRapids = ref(true); // Default to shown
const showCutting = ref(true); // Default to shown (includes both feed and arcs)
const showSpindle = ref(true); // Default to shown
const showExtents = ref(true); // Wireframe AABB around the program's toolpath; defaults shown
const spindleViewMode = ref(false); // Spindle view mode - off by default
const autoFitMode = ref(false); // Auto-fit mode - off by default
const toolPathColors = ref<{ number: number; color: number; visible: boolean }[]>([]); // Tool colors for legend
const showFileManager = ref(false);
const showProbeDialog = ref(false);
const showStartFromLineDialog = ref(false);
const startFromLineInitial = ref(1);

// Transform context menu and offset dialog state
const showTransformMenu = ref(false);
const transformMenuX = ref(0);
const transformMenuY = ref(0);
let rightClickStartTime = 0;
let rightClickStartPos = { x: 0, y: 0 };
const worldCoordX = ref(0);
const worldCoordY = ref(0);
const showOffsetDialog = ref(false);
const showMoveSpindleDialog = ref(false);
const moveSpindleX = ref(0);
const moveSpindleY = ref(0);
const moveSpindleXInput = ref<HTMLInputElement | null>(null);
const isTransforming = ref(false);

// Can reset if the current file is temporary (has been transformed) and has a source file
const canResetTransform = computed(() => {
  return !!props.jobLoaded?.isTemporary && !!props.jobLoaded?.sourceFile;
});

// Helper to get pin state from Pn string
const getPinState = (pinKey: string): boolean => {
  const pnString = appStore.status.Pn || '';
  return pnString.includes(pinKey);
};

// I/O Switches - dynamically loaded from settings
const ioSwitchesConfig = ref<any>({});
const ioSwitchStates = reactive<Record<string, boolean>>({});

// Off command for an output's on command; see lib/aux-outputs.
const getOffCommand = (onCommand: string): string => auxOffCommand(onCommand);

// Helper to extract pin number from M64 Pn command
const getM64PinNumber = (onCommand: string): number | null => {
  if (!onCommand) return null;
  const m64Match = onCommand.toUpperCase().match(/M64\s*P(\d+)/);
  if (m64Match) {
    return parseInt(m64Match[1], 10);
  }
  return null;
};

const enabledIOSwitches = computed(() => {
  const enabled: Record<string, any> = {};
  const config = ioSwitchesConfig.value;

  // A paired AutoDustBoot always gets its own switch, first in the list.
  if (dustBoot.paired) {
    enabled[DUST_BOOT_OUTPUT_ID] = { label: DUST_BOOT_NAME, on: DUST_BOOT_ON, off: DUST_BOOT_OFF, holdToActivate: false };
    ioSwitchStates[DUST_BOOT_OUTPUT_ID] = dustBoot.expanded;
  }

  // Support new auxOutputs array format
  if (Array.isArray(config)) {
    for (const output of config) {
      if (output && output.enabled) {
        // A plugin's output is only there while its plugin runs.
        if (pluginOutputRef(output.on) && !findPluginOutput(output.on)) continue;
        const key = output.id || output.name?.toLowerCase().replace(/\s+/g, '-') || `aux-${Math.random()}`;
        enabled[key] = {
          label: output.name || `Output`,
          on: output.on,
          off: getOffCommand(output.on),
          holdToActivate: output.holdToActivate === true,
          quickSec: auxQuickSec(output.quickSec),
        };
        // Initialize state if not exists
        if (!(key in ioSwitchStates)) {
          ioSwitchStates[key] = false;
        }
      }
    }
  } else {
    // Legacy ioSwitches object format
    const switchOrder = ['flood', 'mist'];
    for (const key of switchOrder) {
      const switchConfig = config[key];
      if (switchConfig && switchConfig.enabled) {
        const onCommand = switchConfig.on;
        const defaultLabel = key.charAt(0).toUpperCase() + key.slice(1);
        enabled[key] = {
          label: switchConfig.name || defaultLabel,
          on: onCommand,
          off: getOffCommand(onCommand)
        };
        // Initialize state if not exists
        if (!(key in ioSwitchStates)) {
          ioSwitchStates[key] = false;
        }
      }
    }
  }
  return enabled;
});
const lastExecutedLine = ref<number>(0); // Track the last executed line number
const showOutOfBoundsWarning = ref(false); // Show warning if G-code exceeds boundaries
const showPreRunState = computed(() => {
  // Pre-run state: file loaded but job not yet started (status is null)
  return !!props.jobLoaded?.filename && props.jobLoaded?.status === null;
});
const toolInventory = ref<Record<number, any> | null>(null); // Tool inventory data from plugin
const showToolInfo = ref<string | null>(null); // Currently displayed tool info popup
const outOfBoundsAxes = ref<string[]>([]);
const outOfBoundsDirections = ref<string[]>([]);
const outOfBoundsMessage = computed(() => {
  const base = 'Toolpath exceeds machine boundaries';
  if (!showOutOfBoundsWarning.value) return '';

  // Prefer direction list; map Z+/Z- to friendly phrases, keep X/Y as-is
  const dirs = outOfBoundsDirections.value || [];
  if (dirs.length > 0) {
    const zMax = resolveZTravel(props.zMaxTravel);
    const mapped = dirs.map((d) => {
      if (d === 'Z+') return 'Z above 0';
      if (d === 'Z-') return zMax != null ? `Z below machine limit (-${zMax})` : 'Z below machine limit';
      return d;
    });
    return `${base} at ${mapped.join(', ')}`;
  }

  // Fallback to axes list
  if (outOfBoundsAxes.value && outOfBoundsAxes.value.length > 0) {
    return `${base} at ${outOfBoundsAxes.value.join(', ')}`;
  }

  return base;
});
let currentGCodeBounds: any = null; // Store current G-code bounds
let isInitialLoad = true; // Flag to prevent watchers from firing during initial settings load

// Tools detected from program (lines containing M6 with Tn)
const toolsUsed = ref<number[]>([]);
// Tool -> line (1-based) of its first M6
const toolFirstLines = ref<Record<number, number>>({});
// Tools the program goes back to after another one (M6 T1, M6 T2, M6 T1)
const toolsReselected = ref<Set<number>>(new Set());

// Number of tools to display (from settings)
const numberOfToolsToShow = ref<number>(0);
// Settings → Tool Changer → Tool Numbering: 'slot' (classic, T<n> is slot n,
// with a Manual button) or 'toolId' (T<n> is the tool with Tool ID n).
const toolNumbering = ref<string>('slot');
// The Manual button only when there is a tool changer to handle it.
const showManualTool = computed(() =>
  toolNumbering.value !== 'toolId' && (!!toolChangerSource.value || numberOfToolsToShow.value > 0));
const showTlsTool = ref<boolean>(false);
const showProbeTool = ref<boolean>(false);
// The probe's tool number comes from the tool provider (the ATC plugin's
// Probe Auto-Loader lets the user pick it); 99 is the historical default.
const probeToolNumber = ref<number>(99);

// Experiment (tool-id concept): the tool buttons come from the Tool Library.
// The magazine's slots come first (slot order), then every other library
// tool by Tool ID; a loaded tool the library doesn't know gets a button of
// its own while it's in the spindle. Holding a button sends M6 T<Tool ID>.
// The Manual Tool Changer has no magazine, so it gets no slot buttons.
const libraryTools = ref<any[]>([]);
// `num` is what the button sends and matches the loaded tool against: the
// Tool ID. An empty slot sends its slot number, which the tool changer reads
// as that slot when no library tool has that ID. If one does (it lives
// elsewhere), T<slot> would load that tool instead, so that slot is disabled.
type LegendEntry = { key: string; slot: number | null; id: number | null; num: number | null; tool: any | null; unknown?: boolean };
// tool.count is the slot count for every tool changer (the Manual Tool Changer
// reports 0 unless it drives a RapidChangeSolo).
const magazineSlots = computed(() => numberOfToolsToShow.value);
const legendEntries = computed<LegendEntry[]>(() => {
  const probe = showProbeTool.value ? probeToolNumber.value : -1;
  const out: LegendEntry[] = [];
  const seen = new Set<number>();
  for (let slot = 1; slot <= magazineSlots.value; slot++) {
    const tool = toolInventory.value?.[slot] ?? null;
    const id = tool?.toolId ?? null;
    // A slot loads its assigned tool; with none it has nothing to load and is
    // disabled. (With the Tool Library off every slot holds its built-in Tool N.)
    const num = id;
    if (num !== null) seen.add(num);
    out.push({ key: `s${slot}`, slot, id, num, tool });
  }
  // Library tools only become buttons when a tool changer is set up.
  if (!magazineSlots.value && !toolChangerSource.value) return out;
  const rest: LegendEntry[] = libraryTools.value
    .filter((tl: any) => Number.isInteger(tl.toolId) && tl.toolId > 0 && tl.toolId !== probe && !seen.has(tl.toolId))
    .map((tl: any) => { seen.add(tl.toolId); return { key: `i${tl.toolId}`, slot: null, id: tl.toolId, num: tl.toolId, tool: tl }; });
  // A loaded tool the library doesn't know (e.g. set with M61): shown in ID
  // order among the others, flagged, until another tool is loaded.
  const cur = props.currentTool ?? 0;
  // With Slot numbering a tool past the magazine is the Manual button's.
  if (cur > 0 && cur !== probe && !seen.has(cur) && !showManualTool.value) {
    rest.push({ key: `i${cur}`, slot: null, id: cur, num: cur, tool: null, unknown: true });
  }
  rest.sort((x, y) => (x.id ?? 0) - (y.id ?? 0));
  return out.concat(rest);
});
const probeLibraryTool = computed(() =>
  libraryTools.value.find((tl: any) => tl.toolId === probeToolNumber.value) ?? toolInventory.value?.[probeToolNumber.value] ?? null);
const entryByKey = (key: string) => legendEntries.value.find(e => e.key === key);
// The magazine map dialog: mapped from another client, or a job started,
// leaves nothing to ask here. (Here, below everything it watches.)
watch([magazineMappable, isJobActive], ([mappable, active]) => {
  if (!mappable || active) showMagazineMap.value = false;
});
const toolHasTlo = (tool: any): boolean => {
  const tlo = tool?.offsets?.tlo;
  return typeof tlo === 'number' && Math.abs(tlo) > 0.0001;
};
const getEntryTooltip = (e: LegendEntry): string => {
  if (e.id === null) return e.num !== null ? `Tool T${e.num} (Hold to change)` : 'Empty';
  if (e.unknown) return `Tool ${e.id} is not in the Tool Library`;
  const base = props.currentTool === e.id
    ? `Tool T${e.id} (Current - Hold to unload)`
    : `Tool T${e.id} (Hold to change)`;
  return e.tool?.name ? `${base} - ${e.tool.name}` : base;
};

// Manual tool label - show tool number when manual tool is active
const manualToolLabel = computed(() => {
  const tool = props.currentTool ?? 0;
  const toolCount = numberOfToolsToShow.value;
  const isManualToolActive = tool > toolCount && tool < probeToolNumber.value;

  if (toolCount === 0 && showManualTool.value) {
    return `T${tool}`;
  }
  if (isManualToolActive) {
    return `Manual (T${tool})`;
  }
  return 'Manual';
});

// Tool press state for long-press interaction
const toolPress = ref<Record<number | string, { start: number; progress: number; raf?: number; active: boolean; triggered: boolean; blinking: boolean }>>({});

// Three.js objects
let scene: THREE.Scene;
let camera: THREE.OrthographicCamera;
let renderer: THREE.WebGLRenderer;
let controls: any;
let gcodeVisualizer: GCodeVisualizer;
let animationId: number | null = null;
let renderDirty = true;
let idleFrameCount = 0;
const IDLE_FRAMES_BEFORE_STOP = 10; // a few settled frames, then the loop parks itself

// ---- Render budget ---------------------------------------------------------
// The machine reports position at ~10 Hz; between reports the spindle is
// interpolated. Frames asked for explicitly by the user (input, a toggle)
// render on the next animation frame; frames driven by data (a status
// report, a job line) and animation frames follow the budget below.
let lastAutoFrameAt = 0;
// Two budgets. While the drawn spindle is still travelling towards the
// reported position, frames run at the display rate: with the shadow pass
// gone a frame costs ~3 ms on the kiosk, and anything less than full rate
// was visibly choppy on fast moves. Animations that only decorate a
// stationary scene (spinning spindle model) are spaced for 30 fps. User
// interaction bypasses both (see requestRender).
const MOTION_FRAME_INTERVAL_MS = 0;   // every animation frame
const DECOR_FRAME_INTERVAL_MS = 30;   // just under two 60 Hz frames
let autoFrameIntervalMs = MOTION_FRAME_INTERVAL_MS;
// Safety valve for machines slower than the kiosk this was tuned on: if a
// frame's CPU cost averages above what fits in a 60 Hz slot with headroom,
// motion drops to every other frame rather than falling behind and
// heating the board. The Q6A sits at ~5 ms, well under this.
const SLOW_FRAME_MS = 11;
let renderCostEmaMs = 0;
const noteRenderCost = (costMs: number) => {
  renderCostEmaMs = renderCostEmaMs === 0 ? costMs : renderCostEmaMs * 0.9 + costMs * 0.1;
};
let lastFrameTimeMs = 0;
// Interpolation time constant: how long the drawn spindle takes to cover
// ~63% of the distance to the reported position. Expressed in time, not
// per-frame, so the feel is the same at 30 and 60 fps.
const SPINDLE_SMOOTH_TAU_MS = 70;
// Below this the interpolation has visibly arrived; snap so the loop can
// stop instead of chasing the last hundredths of a millimetre for seconds.
const SPINDLE_SNAP_MM = 0.02;
let axisLabelsGroup: THREE.Group;
let cuttingPointer: THREE.Group;
let resizeObserver: ResizeObserver;
let directionalLight: THREE.DirectionalLight;
let gridGroup: THREE.Group;
// Machine-coord tick numbers on the grid (opposite-home edges).
let gridTickLabelsGroup: THREE.Group | null = null;
// Workspace-Z0 outline layer — border + crosshair axes + label + WCO
// tick numbers. Geometry bakes in workOffset so we add at (0,0,0) and
// rebuild on WCO change.
let workspaceOutlineGroup: THREE.Group | null = null;
let splitSideGridGroup: THREE.Group | null = null; // XZ grid for split view's side viewport
let splitSideAxisLabels: THREE.Group | null = null; // Axis labels without Y for split view's side viewport
let machineBoundsBoxGroup: THREE.LineSegments | null = null; // Cyan wireframe AABB hugging the machine's physical travel ($130/$131/$132). Sits in the scene (not the path group) so it stays fixed in machine coords regardless of WCO.
let axesGroup: THREE.Group;
let homeIndicatorGroup: THREE.Group | null = null;
let gridZLevel = 0; // Store grid Z level to keep home indicator grounded

// Split view cameras
let splitTopCamera: THREE.OrthographicCamera;
let splitFrontCamera: THREE.OrthographicCamera;
let splitIsoCamera: THREE.OrthographicCamera;

// Split view camera targets (for independent pan)
let splitTopCameraTarget = new THREE.Vector3(0, 0, 0);
let splitFrontCameraTarget = new THREE.Vector3(0, 0, 0);
let splitIsoCameraTarget = new THREE.Vector3(0, 0, 0);

// Track which split viewport is active during interaction
type SplitViewport = 'top' | 'front' | 'iso' | null;
let activeSplitViewport: SplitViewport = null;

const defaultOrientation: MachineOrientation = {
  xHome: 'min',
  yHome: 'max',
  zHome: 'max',
  homeCorner: 'back-left'
};

const resolvedOrientation = computed(() => props.machineOrientation ?? defaultOrientation);

const computeAxisBounds = (size: number | undefined, offset: number, home: AxisHome) => {
  const axisSize = typeof size === 'number' && !Number.isNaN(size) ? size : 0;
  if (home === 'max') {
    return {
      min: -axisSize - offset,
      max: -offset
    };
  }
  return {
    min: -offset,
    max: axisSize - offset
  };
};

const resolveGridSize = (value?: number) => {
  if (typeof value === 'number' && Number.isFinite(value) && value > 0) {
    return value;
  }
  return DEFAULT_GRID_SIZE_MM;
};

const resolveZTravel = (value?: number | null) => {
  if (typeof value === 'number' && Number.isFinite(value) && value > 0) {
    return value;
  }
  return DEFAULT_Z_TRAVEL_MM;
};

const computeGridBoundsFrom = (workOffset = props.workOffset) => {
  const gridSizeX = resolveGridSize(props.gridSizeX);
  const gridSizeY = resolveGridSize(props.gridSizeY);
  const workOffsetX = workOffset?.x ?? 0;
  const workOffsetY = workOffset?.y ?? 0;
  const workOffsetZ = workOffset?.z ?? 0;
  const orientation = resolvedOrientation.value;

  const xBounds = computeAxisBounds(gridSizeX, workOffsetX, orientation.xHome);
  const yBounds = computeAxisBounds(gridSizeY, workOffsetY, orientation.yHome);

  const zMax = resolveZTravel(props.zMaxTravel);
  const zBounds = zMax != null ? computeAxisBounds(zMax, workOffsetZ, orientation.zHome) : null;

  return {
    minX: xBounds.min,
    maxX: xBounds.max,
    minY: yBounds.min,
    maxY: yBounds.max,
    minZ: zBounds ? zBounds.min : undefined,
    maxZ: zBounds ? zBounds.max : undefined
  };
};

// Machine-centric bounds - fixed machine limits without WCO offset
// Used for out-of-bounds checking since toolpaths are now at machine coordinates
const computeMachineBounds = () => {
  const gridSizeX = resolveGridSize(props.gridSizeX);
  const gridSizeY = resolveGridSize(props.gridSizeY);
  const orientation = resolvedOrientation.value;

  // Fixed machine limits (no offset)
  const xBounds = computeAxisBounds(gridSizeX, 0, orientation.xHome);
  const yBounds = computeAxisBounds(gridSizeY, 0, orientation.yHome);

  const zMax = resolveZTravel(props.zMaxTravel);
  const zBounds = zMax != null ? computeAxisBounds(zMax, 0, orientation.zHome) : null;

  return {
    minX: xBounds.min,
    maxX: xBounds.max,
    minY: yBounds.min,
    maxY: yBounds.max,
    minZ: zBounds ? zBounds.min : undefined,
    maxZ: zBounds ? zBounds.max : undefined
  };
};

const disposeMachineBoundsBox = () => {
  if (!machineBoundsBoxGroup) return;
  if (scene) scene.remove(machineBoundsBoxGroup);
  if (machineBoundsBoxGroup.geometry) machineBoundsBoxGroup.geometry.dispose();
  const mat = machineBoundsBoxGroup.material;
  if (mat) {
    if (Array.isArray(mat)) mat.forEach(m => m.dispose());
    else mat.dispose();
  }
  machineBoundsBoxGroup = null;
};

// Build the cyan wireframe that hugs the machine's physical travel
// envelope ($130/$131/$132). Lives in the scene rather than inside
// gcodeVisualizer.group so it stays fixed in machine coords no matter
// how WCO drifts.
const rebuildMachineBoundsBox = (bounds = computeMachineBounds()) => {
  disposeMachineBoundsBox();
  if (!scene) return;
  const { minX, maxX, minY, maxY, minZ, maxZ } = bounds;
  if (
    typeof minX !== 'number' || typeof maxX !== 'number' ||
    typeof minY !== 'number' || typeof maxY !== 'number'
  ) return;

  const zMin = (typeof minZ === 'number') ? minZ : 0;
  const zMax = (typeof maxZ === 'number') ? maxZ : 0;
  // For a 2D (top / split) view where we don't have a Z extent, fall back
  // to a flat box at the grid floor — still useful as an outline.
  const flatZ = zMin === zMax;

  const c = [
    new THREE.Vector3(minX, minY, zMin),
    new THREE.Vector3(maxX, minY, zMin),
    new THREE.Vector3(maxX, maxY, zMin),
    new THREE.Vector3(minX, maxY, zMin),
    new THREE.Vector3(minX, minY, zMax),
    new THREE.Vector3(maxX, minY, zMax),
    new THREE.Vector3(maxX, maxY, zMax),
    new THREE.Vector3(minX, maxY, zMax),
  ];
  const edges: THREE.Vector3[] = [
    // bottom rectangle
    c[0], c[1], c[1], c[2], c[2], c[3], c[3], c[0],
  ];
  if (!flatZ) {
    edges.push(
      // top rectangle
      c[4], c[5], c[5], c[6], c[6], c[7], c[7], c[4],
      // verticals
      c[0], c[4], c[1], c[5], c[2], c[6], c[3], c[7]
    );
  }

  const geometry = new THREE.BufferGeometry().setFromPoints(edges);
  const material = new THREE.LineBasicMaterial({
    color: 0x77a9d7, // same cyan family as the machine grid
    transparent: true,
    opacity: 0.55,
    depthTest: false
  });
  machineBoundsBoxGroup = new THREE.LineSegments(geometry, material);
  machineBoundsBoxGroup.name = 'machine-bounds-box';
  machineBoundsBoxGroup.renderOrder = 1;
  // Hide in the dedicated Top view: that camera carries a deliberate ~3°
  // tilt off the +Z pole (so click-and-drag rotation doesn't gimbal-snap),
  // which makes the wireframe's back-top edge (z=0) project ~5px above the
  // back-bottom edge (z=minZ), creating a confusing duplicate horizontal
  // line right above the X tick labels. Split Top uses a separate, truly
  // straight-down camera so its edges overlap cleanly — leave it visible
  // there.
  machineBoundsBoxGroup.visible = props.view !== 'top';
  scene.add(machineBoundsBoxGroup);
};

const applyBoundsAndWarnings = () => {
  if (!gcodeVisualizer) return;
  // Use machine-centric bounds for out-of-bounds checking
  // Toolpaths are now at machine coordinates, so check against machine limits
  const machineBounds = computeMachineBounds();
  gcodeVisualizer.setGridBounds(machineBounds);
  showOutOfBoundsWarning.value = hasFile.value && gcodeVisualizer.hasOutOfBoundsMovement();
  outOfBoundsAxes.value = gcodeVisualizer.getOutOfBoundsAxes();
  outOfBoundsDirections.value = gcodeVisualizer.getOutOfBoundsDirections();
};

// Delta between current WCO and the WCO used at render time.
// Vertices are in parse-time machine coords; this delta shifts them to current machine coords.
const getWcoDelta = () => {
  if (!gcodeVisualizer) return { x: 0, y: 0, z: 0 };
  const wco = gcodeVisualizer.wco || { x: 0, y: 0, z: 0 };
  const renderWCO = gcodeVisualizer.renderWCO || { x: 0, y: 0, z: 0 };
  return {
    x: wco.x - renderWCO.x,
    y: wco.y - renderWCO.y,
    z: wco.z - renderWCO.z
  };
};

// Grid-view-grounded model: grid sits at machine bottom, workspace
// outline floats at WCO. grblHAL Z convention: zHome='max' → Z spans
// 0 (top) down to -zMax; zHome='min' → 0 (bottom) up to +zMax.
const computeZBottom = () => {
  const zMax = resolveZTravel(props.zMaxTravel);
  return resolvedOrientation.value.zHome === 'min' ? 0 : -zMax;
};

// Machine-coord tick labels on the grid — opposite-home edges,
// values grow from 0 (at home) outward.
const rebuildGridTickLabels = () => {
  if (!scene) return;
  if (gridTickLabelsGroup) {
    scene.remove(gridTickLabelsGroup);
    gridTickLabelsGroup.traverse((obj: any) => {
      if (obj.geometry) obj.geometry.dispose?.();
      if (obj.material) obj.material.dispose?.();
    });
    gridTickLabelsGroup = null;
  }
  if (props.view === 'front') return;
  gridTickLabelsGroup = createGridTickLabels({
    gridSizeX: resolveGridSize(props.gridSizeX),
    gridSizeY: resolveGridSize(props.gridSizeY),
    orientation: resolvedOrientation.value,
    units: appStore.unitsPreference.value,
    zBottom: computeZBottom(),
  });
  scene.add(gridTickLabelsGroup);
  requestRender();
};

// Rebuild the workspace-Z0 outline (border + red/green axes + label +
// WCO ticks). Geometry bakes WCO in directly, so we add the group at
// scene (0, 0, 0) and rebuild on WCO change.
const rebuildWorkspaceOutline = (overrideOffset: { x: number; y: number; z: number } | null = null) => {
  if (!scene) return;
  if (workspaceOutlineGroup) {
    scene.remove(workspaceOutlineGroup);
    workspaceOutlineGroup.traverse((obj: any) => {
      if (obj.geometry) obj.geometry.dispose?.();
      if (obj.material) obj.material.dispose?.();
    });
    workspaceOutlineGroup = null;
  }
  const wco = overrideOffset ?? props.workOffset ?? { x: 0, y: 0, z: 0 };
  workspaceOutlineGroup = createWorkspaceOutline({
    gridSizeX: resolveGridSize(props.gridSizeX),
    gridSizeY: resolveGridSize(props.gridSizeY),
    workOffset: wco,
    orientation: resolvedOrientation.value,
    units: appStore.unitsPreference.value,
  });
  workspaceOutlineGroup.position.set(0, 0, 0);
  scene.add(workspaceOutlineGroup);
  requestRender();
};

const rebuildGrid = (_workOffset = props.workOffset, viewType: 'top' | 'front' | 'iso' | 'split' = props.view, skipCameraFit = false) => {
  if (scene && gridGroup) {
    scene.remove(gridGroup);
  }

  // Remove split side grid if it exists
  if (scene && splitSideGridGroup) {
    scene.remove(splitSideGridGroup);
    splitSideGridGroup = null;
  }

  // Machine-centric: use WCO for crosshair position
  // WCO = raw workspace offset + G92 + TLO, which matches where toolpaths are rendered
  // The crosshair represents the work origin (0,0,0) in machine coordinates
  const wco = props.workOffset || { x: 0, y: 0, z: 0 };
  const crosshairOffset = { x: wco.x, y: wco.y, z: wco.z };

  // Store grid Z level for home indicator positioning
  gridZLevel = wco.z || 0;

  if (viewType === 'front') {
    gridGroup = createSideViewGrid({
      gridSizeX: resolveGridSize(props.gridSizeX),
      gridSizeZ: resolveZTravel(props.zMaxTravel),
      workOffset: crosshairOffset,
      orientation: resolvedOrientation.value,
      units: appStore.unitsPreference.value
    });
  } else {
    gridGroup = createGridLines({
      gridSizeX: resolveGridSize(props.gridSizeX),
      gridSizeY: resolveGridSize(props.gridSizeY),
      orientation: resolvedOrientation.value,
      units: appStore.unitsPreference.value,
      zBottom: computeZBottom(),
    });
  }

  if (scene) {
    scene.add(gridGroup);
  }

  // For split view, also create the side view grid (XZ plane)
  if (viewType === 'split') {
    splitSideGridGroup = createSideViewGrid({
      gridSizeX: resolveGridSize(props.gridSizeX),
      gridSizeZ: resolveZTravel(props.zMaxTravel),
      workOffset: crosshairOffset,
      orientation: resolvedOrientation.value,
      units: appStore.unitsPreference.value
    });
    if (scene) {
      scene.add(splitSideGridGroup);
    }
  }

  // Machine-coord tick labels on the grid's opposite-home edges.
  rebuildGridTickLabels();

  // Workspace outline layer (border + crosshair axes + label + WCO
  // ticks) — everything the old grid rendered except the mesh.
  rebuildWorkspaceOutline(_workOffset);

  // Cyan wireframe of the machine's physical travel envelope. Sits in
  // the scene at fixed machine coords — does NOT follow WCO so it
  // represents the real $130/$131/$132 limits regardless of work zero.
  rebuildMachineBoundsBox();

  // Position axes at crosshair (WCO position), on the grid surface
  if (axesGroup) {
    axesGroup.position.set(wco.x, wco.y, wco.z + 0.1);
  }

  // Rebuild axis labels at new WCO position
  if (scene && axisLabelsGroup) {
    scene.remove(axisLabelsGroup);
    axisLabelsGroup = createDynamicAxisLabels(wco, viewType === 'split' ? 'top' : viewType);
    scene.add(axisLabelsGroup);
  }
  if (scene && viewType === 'split' && splitSideAxisLabels) {
    scene.remove(splitSideAxisLabels);
    splitSideAxisLabels = createDynamicAxisLabels(wco, 'front');
    scene.add(splitSideAxisLabels);
  }

  applyBoundsAndWarnings();

  // Update home indicator to match grid Z level
  if (homeIndicatorGroup) {
    const basePosition = computeMachineOriginPosition();
    if (spindleViewMode.value) {
      const offset = {
        x: -currentSpindlePosition.x,
        y: -currentSpindlePosition.y,
        z: -currentSpindlePosition.z
      };
      homeIndicatorGroup.position.set(
        basePosition.x + offset.x,
        basePosition.y + offset.y,
        basePosition.z + offset.z
      );
    } else {
      homeIndicatorGroup.position.copy(basePosition);
    }
  }

  // Skip camera fitting when only WCO changed (e.g., during job run)
  if (!skipCameraFit && !autoFitMode.value) {
    rememberCamera();
    if (props.view === 'split') {
      updateSplitViewCameras();
    } else if (spindleViewMode.value) {
      // In spindle view mode, center at origin but keep the same frustum size
      const gridBounds = getGridBounds();
      fitCameraToBounds({ center: new THREE.Vector3(0, 0, 0), size: gridBounds.size });
    } else {
      fitCameraToBounds(getGridBounds());
      restoreCamera(props.view);
    }
  }

  requestRender();
};

// Mouse/touch controls
let isDragging = false;
let previousMousePosition = { x: 0, y: 0 };
let isRotating = false;
let isPanning = false;
let cameraTarget = new THREE.Vector3(0, 0, 0);
let pendingResizeFrame: number | null = null;

// Trying to turn Top or Side (right-drag, or a two-finger drag on touch)
// switches to 3D and keeps turning from the view on screen. The drag waits
// for a few pixels so a right-click or a pinch stays what it was.
const ORBIT_SWITCH_THRESHOLD_PX = 10;
let orbitSwitchArmed = false;
let orbitSwitchStart = { x: 0, y: 0 };
let orbitSwitchStartDistance = 0;
let orbitSwitchedThisDrag = false;
let orbitHandoff: { position: THREE.Vector3; target: THREE.Vector3; height: number } | null = null;

// True between webglcontextlost and webglcontextrestored. Every GL call in that
// window is rejected by the driver, which is how a single GPU blip turned into
// an endless "glTexStorage2D: Texture is immutable" flood and a blank canvas
// that only a page reload cleared.
let contextLost = false;

// requestRender(immediate)
//   immediate = true  -> the user is interacting (orbit, zoom, a toggle):
//                        draw on the very next animation frame.
//   immediate = false -> data changed (a position report, a job line, a
//                        state update): draw within the frame budget. These
//                        arrive up to tens of times a second during a job
//                        and drawing each one is what pinned the kiosk.
let renderImmediate = false;
const requestRender = (immediate = false) => {
  if (contextLost) return;
  renderDirty = true;
  if (immediate) renderImmediate = true;
  idleFrameCount = 0;
  if (animationId === null) {
    animationId = requestAnimationFrame(animate);
  }
};

// Spindle position interpolation with exponential smoothing
let targetSpindlePosition = { x: 0, y: 0, z: 0 };
let currentSpindlePosition = { x: 0, y: 0, z: 0 };
const machineOriginPosition = new THREE.Vector3();

const disposeHomeIndicator = () => {
  if (!homeIndicatorGroup) return;
  homeIndicatorGroup.traverse((child: any) => {
    if (child.material) {
      const materials = Array.isArray(child.material) ? child.material : [child.material];
      materials.forEach((mat) => {
        if (mat?.map && typeof mat.map.dispose === 'function') {
          mat.map.dispose();
        }
        if (typeof mat?.dispose === 'function') {
          mat.dispose();
        }
      });
    }
    if (child.geometry && typeof child.geometry.dispose === 'function') {
      child.geometry.dispose();
    }
  });
  homeIndicatorGroup = null;
};

const handleOverlayOpacityChange = () => {
  if (!homeIndicatorGroup) return;
  setHomeIndicatorOpacity(homeIndicatorGroup, getOverlayOpacity());
  requestRender();
};

const computeMachineOriginPosition = () => {
  // Machine home (origin) is always at machine z=0 — the top of the
  // wireframe envelope. Used to be tied to gridZLevel (WCO.z), which
  // visually placed the home indicator on the work-zero plane rather
  // than at the actual homed Z. Now anchored to z=0 so it sits at the
  // wireframe's top edge regardless of which workspace is active.
  machineOriginPosition.set(0, 0, 0);
  return machineOriginPosition;
};

const refreshHomeIndicator = () => {
  if (!scene) return;

  if (homeIndicatorGroup) {
    scene.remove(homeIndicatorGroup);
    disposeHomeIndicator();
  }

  homeIndicatorGroup = createHomeIndicator();
  setHomeIndicatorOpacity(homeIndicatorGroup, getOverlayOpacity());
  scene.add(homeIndicatorGroup);

  const basePosition = computeMachineOriginPosition();
  if (spindleViewMode.value) {
    const offset = {
      x: -currentSpindlePosition.x,
      y: -currentSpindlePosition.y,
      z: -currentSpindlePosition.z
    };
    homeIndicatorGroup.position.set(
      basePosition.x + offset.x,
      basePosition.y + offset.y,
      basePosition.z + offset.z
    );
  } else {
    homeIndicatorGroup.position.copy(basePosition);
  }
};

const initThreeJS = () => {
  if (!canvas.value) return;

  // Scene
  scene = new THREE.Scene();
  updateSceneBackground();

  // Orthographic Camera - Z-up orientation (standard CNC view)
  const measuredWidth = canvas.value.clientWidth;
  const measuredHeight = canvas.value.clientHeight;
  const safeWidth = measuredWidth > 0 ? measuredWidth : 1;
  const safeHeight = measuredHeight > 0 ? measuredHeight : 1;
  const aspect = safeWidth / safeHeight;
  const frustumSize = 200; // Initial viewport size in world units
  camera = new THREE.OrthographicCamera(
    (-frustumSize * aspect) / 2, // left
    (frustumSize * aspect) / 2,  // right
    frustumSize / 2,             // top
    -frustumSize / 2,            // bottom
    0.1,
    10000
  );
  // Position camera to match the initial view prop (avoids orientation flash)
  if (props.view === 'top') {
    camera.position.set(0, 0, 100);
    camera.up.set(0, 1, 0);
  } else if (props.view === 'front') {
    camera.position.set(0, -100, 0);
    camera.up.set(0, 0, 1);
  } else {
    // iso or split default
    camera.position.set(100, -100, 100);
    camera.up.set(0, 0, 1);
  }
  camera.lookAt(0, 0, 0);

  // Renderer
  renderer = new THREE.WebGLRenderer({ antialias: true });
  renderer.setSize(safeWidth, safeHeight);
  // No shadow map. Nothing in this scene has receiveShadow set, so the
  // shadow pass (an extra depth render of the spindle model every frame,
  // then PCF sampling in every lit fragment) never produced a visible
  // pixel. On the Radxa Q6A kiosk it was a measurable share of a 13 ms
  // frame.
  renderer.shadowMap.enabled = false;
  canvas.value.appendChild(renderer.domElement);

  // A lost GL context is recoverable, but only if the event is cancelled —
  // without preventDefault the browser never follows up with a restore, and the
  // viewport stays white until the page is reloaded. Seen in the field on one
  // machine whose driver dropped the context while the probe dialog had a
  // second renderer open.
  renderer.domElement.addEventListener('webglcontextlost', (event) => {
    event.preventDefault();
    contextLost = true;
    if (animationId !== null) { cancelAnimationFrame(animationId); animationId = null; }
    console.warn('[Visualizer] WebGL context lost — pausing render until it is restored');
  }, false);

  renderer.domElement.addEventListener('webglcontextrestored', () => {
    contextLost = false;
    console.warn('[Visualizer] WebGL context restored — resuming');
    // three re-uploads its own GL resources on the next frame; we just need to
    // ask for one, and to redraw rather than sit on a clean-but-empty canvas.
    renderDirty = true;
    idleFrameCount = 0;
    requestRender();
  }, false);

  // Lighting
  const ambientLight = new THREE.AmbientLight(0x404040, 0.6);
  scene.add(ambientLight);

  directionalLight = new THREE.DirectionalLight(0xffffff, 0.8);
  if (props.theme === 'dark') {
    directionalLight.position.set(50, 50, 50);
  } else {
    directionalLight.position.set(50, -20, 20);
  }
  scene.add(directionalLight);

  // Set initial grid Z level for home indicator positioning
  const initWorkOffset = props.workOffset || { x: 0, y: 0, z: 0 };
  gridZLevel = initWorkOffset.z || 0;

  // Grid with numbers and major/minor lines (use appropriate grid for initial view)
  if (props.view === 'front') {
    gridGroup = createSideViewGrid({
      gridSizeX: resolveGridSize(props.gridSizeX),
      gridSizeZ: resolveZTravel(props.zMaxTravel),
      workOffset: props.workOffset,
      orientation: resolvedOrientation.value,
      units: appStore.unitsPreference.value
    });
  } else {
    // For 'top', 'iso', and 'split' views, use XY grid as the main grid
    gridGroup = createGridLines({
      gridSizeX: resolveGridSize(props.gridSizeX),
      gridSizeY: resolveGridSize(props.gridSizeY),
      orientation: resolvedOrientation.value,
      units: appStore.unitsPreference.value,
      zBottom: computeZBottom(),
    });
  }
  scene.add(gridGroup);
  // Grid tick labels + workspace outline layers.
  rebuildGridTickLabels();
  rebuildWorkspaceOutline(props.workOffset);

  // For split view, also create the XZ grid for the side viewport
  if (props.view === 'split') {
    splitSideGridGroup = createSideViewGrid({
      gridSizeX: resolveGridSize(props.gridSizeX),
      gridSizeZ: resolveZTravel(props.zMaxTravel),
      workOffset: props.workOffset,
      orientation: resolvedOrientation.value,
      units: appStore.unitsPreference.value
    });
    scene.add(splitSideGridGroup);
  }

  // Initial machine-bounds wireframe.
  rebuildMachineBoundsBox();

  axesGroup = createCoordinateAxes(50);
  // Position axes at crosshair (WCO position), on the grid surface
  const initWco = props.workOffset || { x: 0, y: 0, z: 0 };
  axesGroup.position.set(initWco.x, initWco.y, initWco.z + 0.1);
  scene.add(axesGroup);

  // Add initial axis labels (positions are dynamic based on bounds)
  axisLabelsGroup = createDynamicAxisLabels(props.workOffset, props.view === 'split' ? 'top' : props.view);
  scene.add(axisLabelsGroup);

  // For split view, also create axis labels without Y for the side viewport
  if (props.view === 'split') {
    splitSideAxisLabels = createDynamicAxisLabels(props.workOffset, 'front');
    scene.add(splitSideAxisLabels);
  }

  // G-code visualizer
  gcodeVisualizer = new GCodeVisualizer();
  gcodeVisualizer.onOobUpdated(() => {
    // Only show OOB warning when a file is actually loaded — stale debounce
    // timers can fire after file unload with leftover hasOutOfBounds state
    if (!hasFile.value) {
      showOutOfBoundsWarning.value = false;
      return;
    }
    showOutOfBoundsWarning.value = gcodeVisualizer.hasOutOfBoundsMovement();
    outOfBoundsAxes.value = gcodeVisualizer.getOutOfBoundsAxes();
    outOfBoundsDirections.value = gcodeVisualizer.getOutOfBoundsDirections();
    requestRender();
  });
  scene.add(gcodeVisualizer.group);
  // Improve rapid color contrast in light theme
  if (props.theme === 'light') {
    gcodeVisualizer.setRapidColor(0xE67E22); // orange for light theme
  }

  // Use machine-centric bounds for out-of-bounds detection
  gcodeVisualizer.setGridBounds(computeMachineBounds());

  // Add cutting pointer/spindle
  updatePointerType();

  refreshHomeIndicator();

  // Set initial pointer and labels scale
  updatePointerScale();
  updateAxisLabelsScale();

  // Set initial pointer opacity after a delay (for async OBJ loading)
  setTimeout(() => {
    updatePointerOpacity();
  }, 500);

  // Add mouse/touch controls
  setupControls();

  // Initialize split view cameras
  initSplitViewCameras();

  // Fit camera to actual grid bounds before the first frame renders (avoids zoom flash)
  if (props.view === 'split') {
    updateSplitViewCameras();
  } else {
    fitCameraToBounds(getGridBounds(), props.view);
  }

  // Start animation loop
  animate();

  // Align renderer with layout as soon as dimensions are available
  handleResize();
};

const initSplitViewCameras = () => {
  if (!canvas.value) return;

  const measuredWidth = canvas.value.clientWidth;
  const measuredHeight = canvas.value.clientHeight;
  const safeWidth = measuredWidth > 0 ? measuredWidth : 1;
  const safeHeight = measuredHeight > 0 ? measuredHeight : 1;

  // Top camera for split view (top-left quadrant)
  const topAspect = (safeWidth / 2) / (safeHeight / 2);
  const frustumSize = 200;
  splitTopCamera = new THREE.OrthographicCamera(
    (-frustumSize * topAspect) / 2,
    (frustumSize * topAspect) / 2,
    frustumSize / 2,
    -frustumSize / 2,
    0.1,
    10000
  );
  splitTopCamera.position.set(0, 0, 100);
  splitTopCamera.up.set(0, 1, 0);
  splitTopCamera.lookAt(0, 0, 0);

  // Front/Side camera for split view (top-right quadrant)
  const frontAspect = (safeWidth / 2) / (safeHeight / 2);
  splitFrontCamera = new THREE.OrthographicCamera(
    (-frustumSize * frontAspect) / 2,
    (frustumSize * frontAspect) / 2,
    frustumSize / 2,
    -frustumSize / 2,
    0.1,
    10000
  );
  splitFrontCamera.position.set(0, -100, 0);
  splitFrontCamera.up.set(0, 0, 1);
  splitFrontCamera.lookAt(0, 0, 0);

  // Iso/3D camera for split view (bottom half - 2x width)
  const isoAspect = safeWidth / (safeHeight / 2);
  splitIsoCamera = new THREE.OrthographicCamera(
    (-frustumSize * isoAspect) / 2,
    (frustumSize * isoAspect) / 2,
    frustumSize / 2,
    -frustumSize / 2,
    0.1,
    10000
  );
  splitIsoCamera.position.set(100, -100, 100);
  splitIsoCamera.up.set(0, 0, 1);
  splitIsoCamera.lookAt(0, 0, 0);
};


const setupControls = () => {
  if (!canvas.value || !renderer) return;

  const element = renderer.domElement;

  // Mouse events
  element.addEventListener('mousedown', onMouseDown);
  element.addEventListener('mousemove', onMouseMove);
  element.addEventListener('mouseup', onMouseUp);
  element.addEventListener('wheel', onWheel, { passive: false });
  element.addEventListener('click', onCanvasClick);
  element.addEventListener('contextmenu', handleContextMenu);

  // Window-level listeners to catch mouse/touch release outside canvas
  window.addEventListener('mouseup', onMouseUp);
  window.addEventListener('touchend', onTouchEnd);

  // Touch events for mobile
  element.addEventListener('touchstart', onTouchStart, { passive: false });
  element.addEventListener('touchmove', onTouchMove, { passive: false });
  element.addEventListener('touchend', onTouchEnd);
};

// Track mouse movement to distinguish click from drag
let mouseDownPosition = { x: 0, y: 0 };
let mouseMoved = false;

// Track touch for double-tap detection
let lastTapTime = 0;
let lastTapPosition = { x: 0, y: 0 };
let touchEndTime = 0; // Track when touch ended to ignore synthetic click events

// Handle click on canvas to select toolpath segment
const onCanvasClick = (event: MouseEvent) => {
  // No segment selection while a job is running
  if (isJobRunning.value) return;

  // Skip synthetic click events from touch interactions (touch handlers already processed)
  // Synthetic clicks arrive within ~300ms after touchend
  if (Date.now() - touchEndTime < 500) {
    return;
  }

  // Only process if mouse didn't move much (not a drag)
  const dx = event.clientX - mouseDownPosition.x;
  const dy = event.clientY - mouseDownPosition.y;
  if (Math.abs(dx) > 5 || Math.abs(dy) > 5) return;

  // Only handle left clicks
  if (event.button !== 0) return;

  // Check if we have a toolpath to click on
  if (!gcodeVisualizer || !camera || !renderer) return;

  const rect = renderer.domElement.getBoundingClientRect();
  const clickX = event.clientX - rect.left;
  const clickY = event.clientY - rect.top;

  let activeCamera: THREE.OrthographicCamera = camera;
  let viewportX = clickX;
  let viewportY = clickY;
  let viewportWidth = rect.width;
  let viewportHeight = rect.height;

  // In split view, determine which viewport was clicked and use appropriate camera
  if (props.view === 'split' && splitTopCamera && splitFrontCamera && splitIsoCamera) {
    const halfWidth = rect.width / 2;
    const halfHeight = rect.height / 2;

    if (clickY < halfHeight) {
      // Top row
      if (clickX < halfWidth) {
        // Top-left: Top view
        activeCamera = splitTopCamera;
        viewportX = clickX;
        viewportY = clickY;
        viewportWidth = halfWidth;
        viewportHeight = halfHeight;
      } else {
        // Top-right: Side view
        activeCamera = splitFrontCamera;
        viewportX = clickX - halfWidth;
        viewportY = clickY;
        viewportWidth = halfWidth;
        viewportHeight = halfHeight;
      }
    } else {
      // Bottom: 3D view
      activeCamera = splitIsoCamera;
      viewportX = clickX;
      viewportY = clickY - halfHeight;
      viewportWidth = rect.width;
      viewportHeight = halfHeight;
    }
  }

  // Find the closest segment to the click point in screen space
  const lineNumber = gcodeVisualizer.getLineNumberFromScreenPoint(
    viewportX, viewportY, activeCamera, viewportWidth, viewportHeight, 15
  );

  if (lineNumber) {
    // Check for double-click to open Start From Line dialog
    if (event.detail === 2) {
      openStartFromLineDialog(lineNumber);
    } else {
      // Single click - update selected lines in store
      const lines = new Set<number>([lineNumber]);
      appStore.setSelectedGCodeLines(lines);
    }
  } else {
    // Clicked empty space - clear selection
    appStore.clearSelectedGCodeLines();
  }
};

// Detect which split viewport the mouse is in
const getSplitViewportAtPoint = (clientX: number, clientY: number): SplitViewport => {
  if (!canvas.value || props.view !== 'split') return null;

  const rect = canvas.value.getBoundingClientRect();
  const x = clientX - rect.left;
  const y = clientY - rect.top;
  const halfWidth = rect.width / 2;
  const halfHeight = rect.height / 2;

  // Top row
  if (y < halfHeight) {
    if (x < halfWidth) {
      return 'top'; // Top-left
    } else {
      return 'front'; // Top-right
    }
  } else {
    // Bottom row (full width = iso/3D)
    return 'iso';
  }
};

// Get the camera and target for a split viewport
const getSplitCameraAndTarget = (viewport: SplitViewport): { camera: THREE.OrthographicCamera | null; target: THREE.Vector3 | null } => {
  switch (viewport) {
    case 'top':
      return { camera: splitTopCamera, target: splitTopCameraTarget };
    case 'front':
      return { camera: splitFrontCamera, target: splitFrontCameraTarget };
    case 'iso':
      return { camera: splitIsoCamera, target: splitIsoCameraTarget };
    default:
      return { camera: null, target: null };
  }
};

const onMouseDown = (event: MouseEvent) => {
  // Real mouse events (not from touch simulation) should allow click handler
  // Note: Touch events call this with simulated MouseEvent, but we set lastInteractionWasTouch before
  isDragging = true;
  previousMousePosition = { x: event.clientX, y: event.clientY };
  mouseDownPosition = { x: event.clientX, y: event.clientY };

  // Track right-click for context menu (quick click vs hold for rotation)
  if (event.button === 2) {
    rightClickStartTime = Date.now();
    rightClickStartPos = { x: event.clientX, y: event.clientY };
  }

  // Detect which split viewport we're in
  if (props.view === 'split') {
    activeSplitViewport = getSplitViewportAtPoint(event.clientX, event.clientY);
  } else {
    activeSplitViewport = null;
  }

  // Only allow rotation in 3D view, not in top or side views
  const isOrthographicView = props.view === 'top' || props.view === 'front' ||
    (props.view === 'split' && activeSplitViewport !== 'iso');
  isPanning = event.button === 0; // Left click for panning in all views
  isRotating = event.button === 2 && !isOrthographicView; // Right click for rotation (3D only)
  armOrbitSwitch(event.button === 2, event.clientX, event.clientY);
};

const armOrbitSwitch = (wantsOrbit: boolean, x: number, y: number) => {
  orbitSwitchedThisDrag = false;
  orbitSwitchArmed = wantsOrbit && (props.view === 'top' || props.view === 'front');
  orbitSwitchStart = { x, y };
};

const switchToIsoFromCurrentView = () => {
  if (!camera) return;
  orbitSwitchArmed = false;
  orbitSwitchedThisDrag = true;
  const target = cameraTarget.clone();
  const offset = camera.position.clone().sub(target);
  const radius = offset.length();
  if (props.view === 'top' && radius > 1e-6) {
    // Straight down has no Z-up heading; start just south of the pole so
    // +Y stays at the top of the screen, as it was in Top
    const phi = 0.05;
    offset.set(0, -radius * Math.sin(phi), radius * Math.cos(phi));
  }
  orbitHandoff = {
    position: target.clone().add(offset),
    target,
    height: camera.top - camera.bottom,
  };
  isRotating = true;
  isPanning = false;
  emit('change-view', 'iso');
  updateSettings({ defaultGcodeView: 'iso' }).catch((error) => {
    console.error('[GCodeVisualizer] Failed to save view setting.', JSON.stringify({ error: error.message }));
  });
};

const applyOrbitHandoff = () => {
  if (!camera || !orbitHandoff) return;
  const { position, target, height } = orbitHandoff;
  orbitHandoff = null;
  const aspect = (camera.right - camera.left) / (camera.top - camera.bottom);
  camera.top = height / 2;
  camera.bottom = -height / 2;
  camera.right = height * aspect / 2;
  camera.left = -height * aspect / 2;
  camera.updateProjectionMatrix();
  cameraTarget.copy(target);
  camera.position.copy(position);
  camera.up.set(0, 0, 1);
  camera.lookAt(cameraTarget);
  updatePointerScale();
  updateAxisLabelsScale();
  markCameraMoved();
  requestRender(true);
};

const onMouseMove = (event: MouseEvent) => {
  if (!isDragging) return;

  const deltaX = event.clientX - previousMousePosition.x;
  const deltaY = event.clientY - previousMousePosition.y;

  // Determine which camera and target to use
  let activeCamera: THREE.OrthographicCamera | null = camera;
  let activeTarget: THREE.Vector3 = cameraTarget;

  if (props.view === 'split' && activeSplitViewport) {
    const { camera: splitCam, target: splitTarget } = getSplitCameraAndTarget(activeSplitViewport);
    if (splitCam && splitTarget) {
      activeCamera = splitCam;
      activeTarget = splitTarget;
    }
  }

  if (!activeCamera) return;

  if (orbitSwitchArmed) {
    const dx = event.clientX - orbitSwitchStart.x;
    const dy = event.clientY - orbitSwitchStart.y;
    if (dx * dx + dy * dy >= ORBIT_SWITCH_THRESHOLD_PX * ORBIT_SWITCH_THRESHOLD_PX) {
      switchToIsoFromCurrentView();
    }
    previousMousePosition = { x: event.clientX, y: event.clientY };
    return;
  }

  if (deltaX !== 0 || deltaY !== 0) markCameraMoved();

  if (isRotating) {
    const rotationSpeed = 0.005;

    const offset = activeCamera.position.clone().sub(activeTarget);
    const radius = offset.length();

    if (radius > 1e-6) {
      let theta = Math.atan2(offset.y, offset.x);
      let phi = Math.acos(Math.max(-1, Math.min(1, offset.z / radius)));

      theta -= deltaX * rotationSpeed;
      phi -= deltaY * rotationSpeed;

      const polarEpsilon = 0.05;
      phi = Math.max(polarEpsilon, Math.min(Math.PI - polarEpsilon, phi));

      offset.set(
        radius * Math.sin(phi) * Math.cos(theta),
        radius * Math.sin(phi) * Math.sin(theta),
        radius * Math.cos(phi),
      );
    }

    activeCamera.position.copy(activeTarget).add(offset);
    activeCamera.up.set(0, 0, 1);
    activeCamera.lookAt(activeTarget);
  } else if (isPanning) {
    // Pan camera by moving both position and target
    // For orthographic camera, base speed on frustum size instead of distance
    const frustumWidth = activeCamera.right - activeCamera.left;
    const panSpeed = frustumWidth * 0.0005; // Reduced from 0.001 to 0.0005 for slower panning

    // Calculate pan vectors based on camera orientation
    const right = new THREE.Vector3();
    const up = new THREE.Vector3();

    right.setFromMatrixColumn(activeCamera.matrix, 0); // Get camera's right vector
    up.setFromMatrixColumn(activeCamera.matrix, 1);    // Get camera's up vector

    // Apply panning
    const panDelta = new THREE.Vector3()
      .addScaledVector(right, -deltaX * panSpeed)
      .addScaledVector(up, deltaY * panSpeed);

    activeCamera.position.add(panDelta);
    activeTarget.add(panDelta);
    activeCamera.lookAt(activeTarget);
  }

  previousMousePosition = { x: event.clientX, y: event.clientY };
  requestRender(true);
};

const onMouseUp = (event: MouseEvent | Event) => {
  // Check for quick right-click release to show context menu
  if (event instanceof MouseEvent && event.button === 2) {
    const clickDuration = Date.now() - rightClickStartTime;
    const isValidView = props.view === 'top' || props.view === 'front' || props.view === 'iso';
    if (clickDuration < 300 && isValidView && !isJobRunning.value && !orbitSwitchedThisDrag) {
      showContextMenuAt(rightClickStartPos.x, rightClickStartPos.y);
    }
  }

  isDragging = false;
  isRotating = false;
  isPanning = false;
  orbitSwitchArmed = false;
  activeSplitViewport = null;
};

const updatePointerScale = (targetCamera?: THREE.OrthographicCamera) => {
  if (!cuttingPointer) return;

  const cam = targetCamera || camera;
  if (!cam) return;

  const frustumWidth = cam.right - cam.left;
  let scale = frustumWidth * 0.01; // 1% of visible width

  const minScale = 0.5; // Minimum scale limit for pointer (when zoomed in)
  const maxScale = 5;   // Maximum scale limit for pointer (when zoomed out)
  scale = Math.max(minScale, Math.min(scale, maxScale));

  cuttingPointer.scale.set(scale, scale, scale);
};

const updateAxisLabelsScale = (targetCamera?: THREE.OrthographicCamera) => {
  const cam = targetCamera || camera;
  if (!cam) return;

  const frustumWidth = cam.right - cam.left;
  let scale = frustumWidth * 0.005; // 0.5% of visible width

  const minScale = 0.15; // Minimum scale limit (when zoomed in)
  const maxScale = 1;    // Maximum scale limit - don't grow beyond original size
  scale = Math.max(minScale, Math.min(scale, maxScale));

  // Update axis labels scale
  if (axisLabelsGroup) {
    axisLabelsGroup.traverse((child: any) => {
      if (child.isSprite) {
        child.scale.set(30 * scale, 30 * scale, 1);
      }
    });
  }
  if (splitSideAxisLabels) {
    splitSideAxisLabels.traverse((child: any) => {
      if (child.isSprite) {
        child.scale.set(30 * scale, 30 * scale, 1);
      }
    });
  }

  // Update home indicator scale
  if (homeIndicatorGroup) {
    homeIndicatorGroup.scale.set(scale, scale, scale);
  }
};

// Compute mouse/touch position in normalized device coordinates within
// the given split viewport (or the whole canvas when viewport is null).
// NDC: x/y in [-1, 1], y up. Used for zoom-to-cursor so the world point
// under the pointer stays put as the frustum scales.
const ndcInViewport = (clientX: number, clientY: number,
                       viewport: SplitViewport): { x: number; y: number } | null => {
  if (!canvas.value) return null;
  const rect = canvas.value.getBoundingClientRect();
  let x0 = 0, y0 = 0, w = rect.width, h = rect.height;
  if (viewport === 'top')        { x0 = 0;              y0 = 0;               w = rect.width / 2; h = rect.height / 2; }
  else if (viewport === 'front') { x0 = rect.width / 2; y0 = 0;               w = rect.width / 2; h = rect.height / 2; }
  else if (viewport === 'iso')   { x0 = 0;              y0 = rect.height / 2; w = rect.width;     h = rect.height / 2; }
  if (w <= 0 || h <= 0) return null;
  const cx = clientX - rect.left - x0;
  const cy = clientY - rect.top  - y0;
  return { x: (cx / w) * 2 - 1, y: -((cy / h) * 2 - 1) };
};

// Scale the orthographic frustum by `zoomFactor` and shift the camera
// so the world point under (clientX, clientY) stays under the pointer.
// Applies range clamping (matches the original 1 / 2000 frustum-width
// limits) so pointer-anchored zoom can't sneak past them.
const zoomAroundPoint = (activeCamera: THREE.OrthographicCamera,
                         activeTarget: THREE.Vector3 | null,
                         viewport: SplitViewport,
                         clientX: number, clientY: number,
                         zoomFactor: number) => {
  markCameraMoved();
  const ndc = ndcInViewport(clientX, clientY, viewport);
  const before = ndc
    ? new THREE.Vector3(ndc.x, ndc.y, 0.5).unproject(activeCamera)
    : null;

  activeCamera.left   *= zoomFactor;
  activeCamera.right  *= zoomFactor;
  activeCamera.top    *= zoomFactor;
  activeCamera.bottom *= zoomFactor;

  const frustumWidth = activeCamera.right - activeCamera.left;
  if (frustumWidth < 1) {
    const scale = 1 / frustumWidth;
    activeCamera.left   *= scale;
    activeCamera.right  *= scale;
    activeCamera.top    *= scale;
    activeCamera.bottom *= scale;
  } else if (frustumWidth > 2000) {
    const scale = 2000 / frustumWidth;
    activeCamera.left   *= scale;
    activeCamera.right  *= scale;
    activeCamera.top    *= scale;
    activeCamera.bottom *= scale;
  }
  activeCamera.updateProjectionMatrix();

  if (before) {
    const after = new THREE.Vector3(ndc!.x, ndc!.y, 0.5).unproject(activeCamera);
    const delta = new THREE.Vector3().subVectors(before, after);
    activeCamera.position.add(delta);
    if (activeTarget) activeTarget.add(delta);
    activeCamera.updateProjectionMatrix();
  }
};

const onWheel = (event: WheelEvent) => {
  event.preventDefault();

  // Determine which camera + target the pointer is over.
  let activeCamera: THREE.OrthographicCamera | null = camera;
  let activeTarget: THREE.Vector3 | null = cameraTarget;
  let viewport: SplitViewport = null;

  if (props.view === 'split') {
    viewport = getSplitViewportAtPoint(event.clientX, event.clientY);
    if (viewport) {
      const { camera: splitCam, target: splitTgt } = getSplitCameraAndTarget(viewport);
      if (splitCam) {
        activeCamera = splitCam;
        activeTarget = splitTgt;
      }
    }
  }

  if (!activeCamera) return;

  const zoomFactor = event.deltaY > 0 ? 1.1 : 0.9;
  zoomAroundPoint(activeCamera, activeTarget, viewport,
                  event.clientX, event.clientY, zoomFactor);

  if (props.view !== 'split') {
    updatePointerScale();
    updateAxisLabelsScale();
  }
  requestRender(true);
};

// Touch events with two-finger panning support
let lastTouchDistance = 0;
let lastTwoFingerCenter = { x: 0, y: 0 };

let touchStartPosition = { x: 0, y: 0 };
let wasMultiTouchGesture = false; // Track if multi-touch gesture occurred

let touchStartedOnCanvas = false;

// Single-finger long-press → context menu. Mouse users right-click; touch
// users hold for ~500 ms. Two-finger tap was awkward and the midpoint
// between the two fingers gave the wrong machine coords for "Move To".
const LONG_PRESS_DURATION_MS = 500;
const LONG_PRESS_MOVE_THRESHOLD_PX = 12;
let longPressTimer: number | null = null;
let longPressFired = false;

const cancelLongPress = () => {
  if (longPressTimer !== null) {
    clearTimeout(longPressTimer);
    longPressTimer = null;
  }
};

const onTouchStart = (event: TouchEvent) => {
  touchStartedOnCanvas = true;
  if (event.touches.length === 1) {
    if (!wasMultiTouchGesture) {
      event.preventDefault();
      const touch = event.touches[0];
      touchStartPosition = { x: touch.clientX, y: touch.clientY };
      onMouseDown({ clientX: touch.clientX, clientY: touch.clientY, button: 0 } as MouseEvent);

      cancelLongPress();
      longPressFired = false;
      const isValidView = props.view === 'top' || props.view === 'front' || props.view === 'iso' ||
        props.view === 'split';
      if (isValidView && !isJobRunning.value) {
        const startX = touch.clientX;
        const startY = touch.clientY;
        longPressTimer = window.setTimeout(() => {
          longPressTimer = null;
          longPressFired = true;
          isDragging = false;
          isPanning = false;
          isRotating = false;
          showContextMenuAt(startX, startY);
        }, LONG_PRESS_DURATION_MS);
      }
    }
  } else if (event.touches.length === 2) {
    cancelLongPress();
    wasMultiTouchGesture = true;

    const touch1 = event.touches[0];
    const touch2 = event.touches[1];

    const centerX = (touch1.clientX + touch2.clientX) / 2;
    const centerY = (touch1.clientY + touch2.clientY) / 2;

    if (props.view === 'split') {
      activeSplitViewport = getSplitViewportAtPoint(centerX, centerY);
    } else {
      activeSplitViewport = null;
    }

    isDragging = true;
    const isOrthographicView = props.view === 'top' || props.view === 'front' ||
      (props.view === 'split' && activeSplitViewport !== 'iso');
    isRotating = !isOrthographicView;
    isPanning = false;

    lastTwoFingerCenter = { x: centerX, y: centerY };
    previousMousePosition = lastTwoFingerCenter;

    const dx = touch2.clientX - touch1.clientX;
    const dy = touch2.clientY - touch1.clientY;
    lastTouchDistance = Math.sqrt(dx * dx + dy * dy);
    armOrbitSwitch(true, centerX, centerY);
    orbitSwitchStartDistance = lastTouchDistance;

    lastTapTime = 0;
    lastTapPosition = { x: 0, y: 0 };
  }
};

const onTouchMove = (event: TouchEvent) => {
  event.preventDefault();
  if (event.touches.length === 1) {
    const touch = event.touches[0];

    if (longPressTimer !== null) {
      const dx = touch.clientX - touchStartPosition.x;
      const dy = touch.clientY - touchStartPosition.y;
      if (dx * dx + dy * dy > LONG_PRESS_MOVE_THRESHOLD_PX * LONG_PRESS_MOVE_THRESHOLD_PX) {
        cancelLongPress();
      }
    }
    if (longPressFired) return;

    onMouseMove({ clientX: touch.clientX, clientY: touch.clientY } as MouseEvent);
  } else if (event.touches.length === 2) {
    const touch1 = event.touches[0];
    const touch2 = event.touches[1];

    // Calculate new center for panning
    const newCenter = {
      x: (touch1.clientX + touch2.clientX) / 2,
      y: (touch1.clientY + touch2.clientY) / 2
    };

    // A pinch that spreads the fingers before they travel together is a
    // zoom, not a turn
    if (orbitSwitchArmed) {
      const spread = Math.hypot(touch2.clientX - touch1.clientX, touch2.clientY - touch1.clientY);
      const travel = Math.hypot(newCenter.x - orbitSwitchStart.x, newCenter.y - orbitSwitchStart.y);
      if (Math.abs(spread - orbitSwitchStartDistance) > Math.max(travel, ORBIT_SWITCH_THRESHOLD_PX)) {
        orbitSwitchArmed = false;
      }
    }

    // Pan based on center movement
    onMouseMove({ clientX: newCenter.x, clientY: newCenter.y } as MouseEvent);

    // Determine which camera + target to use for pinch zoom
    let activeCamera: THREE.OrthographicCamera | null = camera;
    let activeTarget: THREE.Vector3 | null = cameraTarget;
    let pinchViewport: SplitViewport = null;
    if (props.view === 'split' && activeSplitViewport) {
      pinchViewport = activeSplitViewport;
      const { camera: splitCam, target: splitTgt } = getSplitCameraAndTarget(activeSplitViewport);
      if (splitCam) {
        activeCamera = splitCam;
        activeTarget = splitTgt;
      }
    }

    if (!activeCamera) return;

    // Handle pinch zoom — anchored on the midpoint between the two
    // fingers so the world point under the pinch stays put.
    const dx = touch2.clientX - touch1.clientX;
    const dy = touch2.clientY - touch1.clientY;
    const distance = Math.sqrt(dx * dx + dy * dy);

    if (lastTouchDistance > 0) {
      const zoomFactor = lastTouchDistance / distance;
      zoomAroundPoint(activeCamera, activeTarget, pinchViewport,
                      newCenter.x, newCenter.y, zoomFactor);
      updatePointerScale();
      updateAxisLabelsScale();
      requestRender(true);
    }

    lastTouchDistance = distance;
    lastTwoFingerCenter = newCenter;
  }
};

const onTouchEnd = (event: TouchEvent) => {
  // Record touch end time to ignore synthetic click events
  touchEndTime = Date.now();

  // Ignore if touch didn't start on the canvas (e.g., jog buttons below visualizer)
  if (!touchStartedOnCanvas) return;
  if (event.touches.length === 0) touchStartedOnCanvas = false;

  // Reset multi-touch flag when all fingers are lifted
  if (event.touches.length === 0) {
    const wasMultiTouch = wasMultiTouchGesture;
    wasMultiTouchGesture = false;

    cancelLongPress();

    if (longPressFired) {
      longPressFired = false;
      onMouseUp();
      lastTouchDistance = 0;
      return;
    }

    if (wasMultiTouch) {
      onMouseUp();
      lastTouchDistance = 0;
      return;
    }
  } else {
    // Still have fingers down, don't process tap yet
    onMouseUp();
    lastTouchDistance = 0;
    return;
  }

  // No segment selection while a job is running
  if (isJobRunning.value) {
    onMouseUp();
    lastTouchDistance = 0;
    return;
  }

  // Check if this was a tap (no significant movement)
  const dx = touchStartPosition.x - mouseDownPosition.x;
  const dy = touchStartPosition.y - mouseDownPosition.y;
  const wasTap = Math.abs(dx) < 10 && Math.abs(dy) < 10;

  if (wasTap && gcodeVisualizer && camera && renderer) {
    const now = Date.now();
    const timeSinceLastTap = now - lastTapTime;
    const distFromLastTap = Math.sqrt(
      Math.pow(touchStartPosition.x - lastTapPosition.x, 2) +
      Math.pow(touchStartPosition.y - lastTapPosition.y, 2)
    );

    // Check if it's a double-tap (between 50-400ms and within 30px of last tap)
    // Minimum 50ms filters out hardware glitches where single tap generates multiple events
    const isDoubleTap = timeSinceLastTap > 50 && timeSinceLastTap < 400 && distFromLastTap < 30;

    // Use screen-space detection for accurate tapping on overlapping segments
    if (gcodeVisualizer && camera && renderer) {
      const rect = renderer.domElement.getBoundingClientRect();
      const tapX = touchStartPosition.x - rect.left;
      const tapY = touchStartPosition.y - rect.top;

      let activeCamera: THREE.OrthographicCamera = camera;
      let viewportX = tapX;
      let viewportY = tapY;
      let viewportWidth = rect.width;
      let viewportHeight = rect.height;

      // In split view, determine which viewport was tapped and use appropriate camera
      if (props.view === 'split' && splitTopCamera && splitFrontCamera && splitIsoCamera) {
        const halfWidth = rect.width / 2;
        const halfHeight = rect.height / 2;

        if (tapY < halfHeight) {
          // Top row
          if (tapX < halfWidth) {
            // Top-left: Top view
            activeCamera = splitTopCamera;
            viewportX = tapX;
            viewportY = tapY;
            viewportWidth = halfWidth;
            viewportHeight = halfHeight;
          } else {
            // Top-right: Side view
            activeCamera = splitFrontCamera;
            viewportX = tapX - halfWidth;
            viewportY = tapY;
            viewportWidth = halfWidth;
            viewportHeight = halfHeight;
          }
        } else {
          // Bottom: 3D view
          activeCamera = splitIsoCamera;
          viewportX = tapX;
          viewportY = tapY - halfHeight;
          viewportWidth = rect.width;
          viewportHeight = halfHeight;
        }
      }

      // Find the closest segment to the tap point in screen space
      const lineNumber = gcodeVisualizer.getLineNumberFromScreenPoint(
        viewportX, viewportY, activeCamera, viewportWidth, viewportHeight, 20
      );

      if (lineNumber) {
        if (isDoubleTap) {
          // Double-tap - open Start From Line dialog
          openStartFromLineDialog(lineNumber);
        } else {
          // Single tap - select the line
          const lines = new Set<number>([lineNumber]);
          appStore.setSelectedGCodeLines(lines);
        }
      } else if (!isDoubleTap) {
        // Tapped empty space - clear selection
        appStore.clearSelectedGCodeLines();
      }
    }

    // Update last tap tracking
    lastTapTime = now;
    lastTapPosition = { ...touchStartPosition };
  }

  onMouseUp();
  lastTouchDistance = 0;
};

const updateSceneBackground = () => {
  if (!scene) return;

  // Set background color based on theme
  const backgroundColor = props.theme === 'dark' ? 0x111827 : 0xf8fafc; // Dark blue-gray vs light gray
  scene.background = new THREE.Color(backgroundColor);
};

let lastSpindleUpdateTime = 0;
const spindleUpdateInterval = 1000 / 30; // 30 fps for spindle animation

const animate = () => {
  // Nothing may touch GL until the context comes back.
  if (contextLost) { animationId = null; return; }

  // Check if spindle is still converging (smoothing not settled)
  const isSmoothing = cuttingPointer && (
    Math.abs(targetSpindlePosition.x - currentSpindlePosition.x) > 0.001 ||
    Math.abs(targetSpindlePosition.y - currentSpindlePosition.y) > 0.001 ||
    Math.abs(targetSpindlePosition.z - currentSpindlePosition.z) > 0.001
  );

  // Keep rendering while the spindle model is spinning. Progressive
  // graying during a job is NOT a reason on its own: it only changes when
  // the spindle position changes, and every position report already asks
  // for a frame.
  const isAnimating = (props.spindleRpmActual ?? 0) > 0;

  if (!renderDirty && !isSmoothing && !isAnimating) {
    idleFrameCount++;
    if (idleFrameCount >= IDLE_FRAMES_BEFORE_STOP) {
      animationId = null;
      return;
    }
    animationId = requestAnimationFrame(animate);
    return;
  }

  // Only a user-driven request skips the budget; data-driven requests and
  // animation frames wait for the interval, which depends on whether the
  // spindle is actually moving.
  autoFrameIntervalMs = isSmoothing && renderCostEmaMs <= SLOW_FRAME_MS
    ? MOTION_FRAME_INTERVAL_MS
    : DECOR_FRAME_INTERVAL_MS;
  const frameNow = performance.now();
  if (!renderImmediate && frameNow - lastAutoFrameAt < autoFrameIntervalMs) {
    animationId = requestAnimationFrame(animate);
    return;
  }
  idleFrameCount = 0;
  renderDirty = false;
  renderImmediate = false;
  lastAutoFrameAt = frameNow;
  const frameDtMs = lastFrameTimeMs ? Math.min(100, frameNow - lastFrameTimeMs) : 16;
  lastFrameTimeMs = frameNow;
  const smoothAlpha = 1 - Math.exp(-frameDtMs / SPINDLE_SMOOTH_TAU_MS);

  animationId = requestAnimationFrame(animate);

  // Smoothly interpolate spindle position with exponential smoothing (no bouncing)
  if (cuttingPointer) {
    // Simple exponential moving average - always approaches target, never overshoots
    currentSpindlePosition.x += (targetSpindlePosition.x - currentSpindlePosition.x) * smoothAlpha;
    currentSpindlePosition.y += (targetSpindlePosition.y - currentSpindlePosition.y) * smoothAlpha;
    currentSpindlePosition.z += (targetSpindlePosition.z - currentSpindlePosition.z) * smoothAlpha;
    // Snap once the remaining distance is below what a pixel can show, so
    // a stopped machine doesn't keep the loop alive for seconds.
    if (Math.abs(targetSpindlePosition.x - currentSpindlePosition.x) < SPINDLE_SNAP_MM &&
        Math.abs(targetSpindlePosition.y - currentSpindlePosition.y) < SPINDLE_SNAP_MM &&
        Math.abs(targetSpindlePosition.z - currentSpindlePosition.z) < SPINDLE_SNAP_MM) {
      currentSpindlePosition.x = targetSpindlePosition.x;
      currentSpindlePosition.y = targetSpindlePosition.y;
      currentSpindlePosition.z = targetSpindlePosition.z;
    }

    // In spindle view mode, spindle stays at origin and everything else moves
    if (spindleViewMode.value) {
      // Keep spindle at origin
      cuttingPointer.position.set(0, 0, 0);

      // Move gcode/grid/axes in opposite direction
      const offset = {
        x: -currentSpindlePosition.x,
        y: -currentSpindlePosition.y,
        z: -currentSpindlePosition.z
      };
      if (gcodeVisualizer && gcodeVisualizer.group) {
        // Combine WCO delta (parse-time vs current) with spindle view offset
        const wcoDelta = getWcoDelta();
        gcodeVisualizer.group.position.set(wcoDelta.x + offset.x, wcoDelta.y + offset.y, wcoDelta.z + offset.z);
      }
      if (gridGroup) gridGroup.position.set(offset.x, offset.y, offset.z);
      if (gridTickLabelsGroup) gridTickLabelsGroup.position.set(offset.x, offset.y, offset.z);
      if (splitSideGridGroup) splitSideGridGroup.position.set(offset.x, offset.y, offset.z);
      if (machineBoundsBoxGroup) machineBoundsBoxGroup.position.set(offset.x, offset.y, offset.z);
      // Workspace outline geometry has WCO baked in — just apply the
      // spindle offset (same as the grid) to keep it glued to the bed.
      const wco = props.workOffset || { x: 0, y: 0, z: 0 };
      if (workspaceOutlineGroup) workspaceOutlineGroup.position.set(offset.x, offset.y, offset.z);
      if (axesGroup) axesGroup.position.set(wco.x + offset.x, wco.y + offset.y, wco.z + offset.z + 0.1);
      // Labels are positioned based on bounds - only apply spindle offset
      if (axisLabelsGroup) axisLabelsGroup.position.set(offset.x, offset.y, offset.z);
      if (splitSideAxisLabels) splitSideAxisLabels.position.set(offset.x, offset.y, offset.z);
      if (homeIndicatorGroup) {
        const basePosition = computeMachineOriginPosition();
        homeIndicatorGroup.position.set(
          basePosition.x + offset.x,
          basePosition.y + offset.y,
          basePosition.z + offset.z
        );
      }
      // Update camera target to origin but maintain camera position relative to it
      if (camera && (cameraTarget.x !== 0 || cameraTarget.y !== 0 || cameraTarget.z !== 0)) {
        const cameraOffset = camera.position.clone().sub(cameraTarget);
        cameraTarget.set(0, 0, 0);
        camera.position.copy(cameraTarget).add(cameraOffset);
        camera.lookAt(cameraTarget);
      }

      // Also update split view camera targets to origin
      if (props.view === 'split') {
        if (splitTopCamera && (splitTopCameraTarget.x !== 0 || splitTopCameraTarget.y !== 0 || splitTopCameraTarget.z !== 0)) {
          const offset = splitTopCamera.position.clone().sub(splitTopCameraTarget);
          splitTopCameraTarget.set(0, 0, 0);
          splitTopCamera.position.copy(splitTopCameraTarget).add(offset);
          splitTopCamera.lookAt(splitTopCameraTarget);
        }
        if (splitFrontCamera && (splitFrontCameraTarget.x !== 0 || splitFrontCameraTarget.y !== 0 || splitFrontCameraTarget.z !== 0)) {
          const offset = splitFrontCamera.position.clone().sub(splitFrontCameraTarget);
          splitFrontCameraTarget.set(0, 0, 0);
          splitFrontCamera.position.copy(splitFrontCameraTarget).add(offset);
          splitFrontCamera.lookAt(splitFrontCameraTarget);
        }
        if (splitIsoCamera && (splitIsoCameraTarget.x !== 0 || splitIsoCameraTarget.y !== 0 || splitIsoCameraTarget.z !== 0)) {
          const offset = splitIsoCamera.position.clone().sub(splitIsoCameraTarget);
          splitIsoCameraTarget.set(0, 0, 0);
          splitIsoCamera.position.copy(splitIsoCameraTarget).add(offset);
          splitIsoCamera.lookAt(splitIsoCameraTarget);
        }
      }
    } else {
      // Normal mode: spindle follows position
      cuttingPointer.position.set(currentSpindlePosition.x, currentSpindlePosition.y, currentSpindlePosition.z);
    }

    // Rotate cutting pointer when spindle is spinning (throttled to 30 fps)
    if (props.spindleRpmActual > 0) {
      const now = performance.now();
      if (now - lastSpindleUpdateTime >= spindleUpdateInterval) {
        const rotationSpeed = (10 * 2 * Math.PI) / 30;
        cuttingPointer.rotation.z += rotationSpeed;
        lastSpindleUpdateTime = now;
      }
    } else {
      cuttingPointer.rotation.z = 0;
    }
  }

  // Update execution distance every frame for smooth progressive graying
  if (gcodeVisualizer?.executionActive && lastExecutedLine.value > 0) {
    const ln = lastExecutedLine.value;
    const currentRange = gcodeVisualizer.lineDistanceRange.get(ln);
    if (currentRange) {
      // Current line has geometry — project spindle position onto its segments
      const execDist = gcodeVisualizer.getExecutionDistanceForPosition(ln, currentSpindlePosition);
      gcodeVisualizer._lastKnownExecDist = execDist;
      gcodeVisualizer.setExecutionDistance(execDist);
    } else {
      // Current line has no geometry (comment/empty) — use cached distance
      // to avoid expensive backward search every frame
      let dist = gcodeVisualizer._lastKnownExecDist ?? 0;
      if (!dist) {
        for (let i = ln - 1; i >= 1; i--) {
          const prevRange = gcodeVisualizer.lineDistanceRange.get(i);
          if (prevRange) { dist = prevRange.endDist; break; }
        }
      }
      gcodeVisualizer._lastKnownExecDist = dist;
      gcodeVisualizer.setExecutionDistance(dist);
    }
  }

  if (renderer && scene && camera) {
    const renderStart = performance.now();
    // Use CSS pixels (clientWidth/clientHeight) not device pixels (width/height)
    // THREE.js setViewport/setScissor expect CSS pixels when setPixelRatio is used
    const width = renderer.domElement.clientWidth;
    const height = renderer.domElement.clientHeight;

    if (props.view === 'split' && splitTopCamera && splitFrontCamera && splitIsoCamera) {
      // Split view rendering with scissor test
      const halfWidth = Math.floor(width / 2);
      const halfHeight = Math.floor(height / 2);

      renderer.setScissorTest(true);

      // Top-left: Top view (XY grid, axis labels with Y)
      if (gridGroup) gridGroup.visible = true;
      if (splitSideGridGroup) splitSideGridGroup.visible = false;
      if (axisLabelsGroup) axisLabelsGroup.visible = true;
      if (splitSideAxisLabels) splitSideAxisLabels.visible = false;
      updatePointerScale(splitTopCamera);
      updateAxisLabelsScale(splitTopCamera);
      renderer.setViewport(0, halfHeight, halfWidth, halfHeight);
      renderer.setScissor(0, halfHeight, halfWidth, halfHeight);
      renderer.render(scene, splitTopCamera);

      // Top-right: Side view (XZ grid, axis labels without Y)
      if (gridGroup) gridGroup.visible = false;
      if (splitSideGridGroup) splitSideGridGroup.visible = true;
      if (axisLabelsGroup) axisLabelsGroup.visible = false;
      if (splitSideAxisLabels) splitSideAxisLabels.visible = true;
      updatePointerScale(splitFrontCamera);
      updateAxisLabelsScale(splitFrontCamera);
      renderer.setViewport(halfWidth, halfHeight, halfWidth, halfHeight);
      renderer.setScissor(halfWidth, halfHeight, halfWidth, halfHeight);
      renderer.render(scene, splitFrontCamera);

      // Bottom: 3D view (XY grid, axis labels with Y)
      if (gridGroup) gridGroup.visible = true;
      if (splitSideGridGroup) splitSideGridGroup.visible = false;
      if (axisLabelsGroup) axisLabelsGroup.visible = true;
      if (splitSideAxisLabels) splitSideAxisLabels.visible = false;
      updatePointerScale(splitIsoCamera);
      updateAxisLabelsScale(splitIsoCamera);
      renderer.setViewport(0, 0, width, halfHeight);
      renderer.setScissor(0, 0, width, halfHeight);
      renderer.render(scene, splitIsoCamera);

      renderer.setScissorTest(false);
    } else {
      // Single view rendering - reset viewport to full size
      // Ensure main elements are visible and split-specific elements are hidden
      if (gridGroup) gridGroup.visible = true;
      if (splitSideGridGroup) splitSideGridGroup.visible = false;
      if (axisLabelsGroup) axisLabelsGroup.visible = true;
      if (splitSideAxisLabels) splitSideAxisLabels.visible = false;

      renderer.setViewport(0, 0, width, height);
      renderer.render(scene, camera);
    }
    noteRenderCost(performance.now() - renderStart);
  }
};

// Diagnostics hook: `window.__ncVisualizer.stats()` from the DevTools
// console (or over the DevTools protocol) reports what the last frame
// drew and what the scene contains, plus the running frame-cost average.
(window as any).__ncVisualizer = {
  stats: () => {
    if (!renderer || !scene) return null;
    const counts: Record<string, number> = {};
    let visible = 0;
    scene.traverse((o: any) => {
      if (!o.visible) return;
      visible++;
      const k = o.isSprite ? 'Sprite' : o.isLineSegments ? 'LineSegments' : o.isLine ? 'Line' : o.isPoints ? 'Points' : o.isMesh ? 'Mesh' : o.isGroup ? 'Group' : o.type;
      counts[k] = (counts[k] || 0) + 1;
    });
    const r = renderer.info.render;
    const m = renderer.info.memory;
    const groups: Record<string, { meshes: number; lines: number; sprites: number; materials: number }> = {};
    scene.children.forEach((top: any) => {
      const key = top.name || top.userData?.name || top.type;
      const g = { meshes: 0, lines: 0, sprites: 0, materials: 0 };
      const mats = new Set<any>();
      top.traverse((o: any) => {
        if (!o.visible) return;
        if (o.isSprite) g.sprites++;
        else if (o.isLine || o.isLineSegments) g.lines++;
        else if (o.isMesh) g.meshes++;
        if (o.material && (o.isMesh || o.isSprite || o.isLine || o.isLineSegments)) (Array.isArray(o.material) ? o.material : [o.material]).forEach((mm: any) => mats.add(mm));
      });
      g.materials = mats.size;
      groups[key] = groups[key] ? { meshes: groups[key].meshes + g.meshes, lines: groups[key].lines + g.lines, sprites: groups[key].sprites + g.sprites, materials: groups[key].materials + g.materials } : g;
    });
    return {
      groups,
      lastFrame: { drawCalls: r.calls, triangles: r.triangles, lines: r.lines, points: r.points },
      memory: { geometries: m.geometries, textures: m.textures },
      visibleObjects: visible,
      byType: counts,
      frameCostEmaMs: Number(renderCostEmaMs.toFixed(2)),
      pixelRatio: renderer.getPixelRatio(),
      size: { w: renderer.domElement.width, h: renderer.domElement.height },
      view: props.view,
    };
  },
};

const handleFileLoad = async (event: Event) => {
  const file = (event.target as HTMLInputElement).files?.[0];
  if (!file) {
    return;
  }

  isLoading.value = true;
  loadingError.value = false;
  loadingMessage.value = 'Uploading file...';
  loadingProgress.value = 0;

  try {
    // Upload file to server
    const result = await api.uploadGCodeFile(file);
    // File content will be received via WebSocket and handled in onGCodeUpdated

    // Clear the file input
    if (fileInput.value) {
      fileInput.value.value = '';
    }
  } catch (error) {
    console.error('Error loading file:', error);
    // Show error to user with close button
    const errorMessage = error instanceof Error ? error.message : 'Failed to upload file';
    loadingMessage.value = errorMessage;
    loadingError.value = true;
    // Clear the file input so user can try again
    if (fileInput.value) {
      fileInput.value.value = '';
    }
    return;
  }
};

// Transform context menu handlers - just prevent native menu, actual menu shown on mouseup
const handleContextMenu = (event: MouseEvent) => {
  // Prevent native context menu in views where we have custom menu
  if (props.view === 'top' || props.view === 'front' || props.view === 'iso') {
    event.preventDefault();
  }
};

const showContextMenuAt = (clientX: number, clientY: number) => {
  transformMenuX.value = clientX;
  transformMenuY.value = clientY;

  // Calculate machine coordinates for "Move Spindle Here". The renderer's
  // scene world is in machine space (spindle marker is positioned at MPos,
  // crosshair sits at WCO machine coords). Cast a ray from the camera
  // through the click and intersect the grid plane (Z = wco.z) — a plain
  // unproject() gives a point on the camera's mid-clipping plane, which
  // skews Y when the top view has its small anti-pole-flip tilt applied.
  if (canvas.value && camera) {
    const rect = canvas.value.getBoundingClientRect();
    const mouseX = clientX - rect.left;
    const mouseY = clientY - rect.top;
    const ndcX = (mouseX / rect.width) * 2 - 1;
    const ndcY = -(mouseY / rect.height) * 2 + 1;
    const raycaster = new THREE.Raycaster();
    raycaster.setFromCamera(new THREE.Vector2(ndcX, ndcY), camera);
    const gridZ = props.workOffset?.z ?? 0;
    const plane = new THREE.Plane(new THREE.Vector3(0, 0, 1), -gridZ);
    const target = new THREE.Vector3();
    if (raycaster.ray.intersectPlane(plane, target)) {
      worldCoordX.value = Math.round(target.x * 1000) / 1000;
      worldCoordY.value = Math.round(target.y * 1000) / 1000;
    }
  }

  // Defer the overlay mount one frame so the triggering right-click's
  // contextmenu event (which Chromium dispatches AFTER mouseup) lands on
  // the canvas — whose handler preventDefaults — not on the just-mounted
  // overlay. Otherwise the overlay's @contextmenu="close" handler eats
  // the same right-click that just opened the menu, closing it instantly.
  // Reproducible on Windows; Linux/macOS dispatch order made it work by
  // accident.
  requestAnimationFrame(() => {
    showTransformMenu.value = true;
  });
};

const closeTransformMenu = () => {
  showTransformMenu.value = false;
};

const handleTransformRotate = async (degrees: 90 | -90) => {
  await applyTransform('rotate', { degrees });
};

const handleTransformMirror = async (axis: 'x' | 'y') => {
  await applyTransform('mirror', { axis });
};

const handleTransformOffset = () => {
  showOffsetDialog.value = true;
};

const handleOffsetApply = async (offsetX: number, offsetY: number, offsetZ: number) => {
  showOffsetDialog.value = false;
  await applyTransform('offset', { offsetX, offsetY, offsetZ });
};

const handleTransformReset = async () => {
  const sourceFile = props.jobLoaded?.sourceFile;
  if (!sourceFile) return;

  isLoading.value = true;
  loadingMessage.value = 'Resetting to original...';
  loadingProgress.value = 0;

  try {
    beginLoadHandoff();
    await api.loadGCodeFile(sourceFile);
  } catch (error) {
    console.error('Error resetting to original:', error);
    endLoadHandoff();
    isLoading.value = false;
  }
};

const handleMoveSpindleHere = () => {
  if (!storeIsConnected.value) return;
  const isImperial = appStore.unitsPreference.value === 'imperial';
  const x = isImperial ? mmToInches(worldCoordX.value) : worldCoordX.value;
  const y = isImperial ? mmToInches(worldCoordY.value) : worldCoordY.value;
  moveSpindleX.value = parseFloat(x.toFixed(isImperial ? 4 : 3));
  moveSpindleY.value = parseFloat(y.toFixed(isImperial ? 4 : 3));
  showMoveSpindleDialog.value = true;
  nextTick(() => {
    moveSpindleXInput.value?.focus();
    moveSpindleXInput.value?.select();
  });
};

const executeMoveSpindle = async () => {
  if (!storeIsConnected.value) return;

  showMoveSpindleDialog.value = false;

  try {
    const isImperial = appStore.unitsPreference.value === 'imperial';
    const fmt = (mm: number) => {
      if (isImperial) return parseFloat(mmToInches(mm).toFixed(4));
      return parseFloat(mm.toFixed(3));
    };
    const unitCmd = isImperial ? 'G20' : 'G21';
    const xMm = isImperial ? inchesToMm(moveSpindleX.value) : moveSpindleX.value;
    const yMm = isImperial ? inchesToMm(moveSpindleY.value) : moveSpindleY.value;

    await api.sendCommand(unitCmd);
    await api.sendCommand(`G53 G0 Z${fmt(safeZHeightMm.value)}`);
    await api.sendCommand(`G53 G0 X${fmt(xMm)} Y${fmt(yMm)}`);
  } catch (error) {
    console.error('Error moving spindle:', error);
  }
};

const applyTransform = async (
  type: 'rotate' | 'mirror' | 'offset',
  params: { degrees?: 90 | -90; axis?: 'x' | 'y'; offsetX?: number; offsetY?: number }
) => {
  if (isTransforming.value || !hasFile.value) return;

  isTransforming.value = true;
  isLoading.value = true;
  loadingMessage.value = 'Applying transformation...';
  loadingProgress.value = 0;

  try {
    // Get source file info - only preserve sourceFile if it actually exists (real file from gcode-files)
    const currentFilename = props.jobLoaded?.filename || 'transformed.nc';
    const originalSourceFile = props.jobLoaded?.sourceFile || null;
    const nameForTransform = originalSourceFile || currentFilename;

    // Current G-code content (may already be transformed — transforms
    // chain). The client already holds it: the store cached it in
    // IndexedDB when the file loaded, so only fall back to a download if
    // the cache is missing or belongs to another file.
    loadingMessage.value = 'Reading G-code...';
    let content: string | null = null;
    try {
      const { getGCodeFromIDB } = await import('../../lib/gcode-store.js');
      const cached = await getGCodeFromIDB();
      if (cached?.content && cached.filename === currentFilename) content = cached.content;
    } catch { /* fall through to download */ }
    if (content === null) {
      loadingMessage.value = 'Downloading G-code...';
      content = await api.downloadGCodeFile((progress) => {
        loadingProgress.value = Math.round(progress.percent * 0.3);
      });
    }
    loadingProgress.value = 30;

    // Apply transformation
    loadingMessage.value = 'Transforming toolpath...';
    let transformed: string;

    const progressCallback = (percent: number) => {
      loadingProgress.value = 30 + Math.round(percent * 0.4);
    };

    if (type === 'rotate' && params.degrees !== undefined) {
      transformed = rotateGCode(content, params.degrees, { onProgress: progressCallback });
    } else if (type === 'mirror' && params.axis !== undefined) {
      transformed = mirrorGCode(content, params.axis, { onProgress: progressCallback });
    } else if (type === 'offset' && params.offsetX !== undefined && params.offsetY !== undefined) {
      transformed = offsetGCode(content, params.offsetX, params.offsetY, params.offsetZ ?? 0, { onProgress: progressCallback });
    } else {
      throw new Error('Invalid transform parameters');
    }

    // Create a transformed filename
    const baseName = nameForTransform.replace(/\.[^.]+$/, '');
    const ext = nameForTransform.match(/\.[^.]+$/)?.[0] || '.nc';
    const transformedFilename = `${baseName}_${type}${ext}`;

    // Load the transformed G-code
    loadingMessage.value = 'Loading transformed G-code...';
    loadingProgress.value = 70;

    // The server answers with gcode-updated; the store downloads the new
    // content and handleGCodeUpdate renders it and drops the overlay.
    beginLoadHandoff();
    await api.loadTempGCode(transformed, transformedFilename, originalSourceFile);
  } catch (error) {
    console.error('Error applying transform:', error);
    endLoadHandoff();
    isLoading.value = false;
  } finally {
    isTransforming.value = false;
  }
};

const closeLoadingError = () => {
  isLoading.value = false;
  loadingError.value = false;
  loadingMessage.value = '';
};

const handleGCodeUpdate = async (data: { filename: string; content?: string; timestamp: string }) => {
  try {
    // If no content provided, show loading and wait for gcode-content-ready event (new metadata-only flow)
    if (!data.content) {
      isLoading.value = true;
      loadingMessage.value = 'Downloading G-code...';
      // Mid hand-off the bar is already past this point; don't rewind it.
      if (loadHandoffTimer === null) loadingProgress.value = 0;
      return;
    }

    const content = data.content;
    endLoadHandoff();

    // Show loading for rendering
    isLoading.value = true;
    loadingMessage.value = 'Rendering toolpath...';
    loadingProgress.value = Math.max(loadingProgress.value, 50);

    // Reset completed lines before rendering new G-code
    if (gcodeVisualizer) {
      gcodeVisualizer.resetCompletedLines();
      gcodeVisualizer.clearSelectedLines();
    }
    // Clear selected lines in store when new file loads
    appStore.clearSelectedGCodeLines();

    // Use machine-centric bounds for out-of-bounds detection
    gcodeVisualizer.setGridBounds(computeMachineBounds());

    // Set WCO for machine-centric rendering
    if (props.workOffset) {
      gcodeVisualizer.setWCO(props.workOffset);
    }

    gcodeVisualizer.setSafeZHeight(safeZHeightMm.value);

    loadingProgress.value = 70;
    gcodeVisualizer.render(content);
    loadingProgress.value = 90;

    // Get tool colors from visualizer
    toolPathColors.value = gcodeVisualizer.getToolsInfo();

    // Detect tools used based on M6 lines with tool numbers
    toolsUsed.value = extractToolsFromGCode(content);
    nextTick(maybePromptMagazine);

    // Check if G-code has out of bounds movements
    showOutOfBoundsWarning.value = gcodeVisualizer.hasOutOfBoundsMovement();
    outOfBoundsAxes.value = gcodeVisualizer.getOutOfBoundsAxes();
    outOfBoundsDirections.value = gcodeVisualizer.getOutOfBoundsDirections();

    showRapids.value = true;
    showCutting.value = true;

    // Fit camera to content with automatic centering and zoom
    const gcodeBounds = gcodeVisualizer.getBounds();
    currentGCodeBounds = null;
    if (gcodeBounds && gcodeBounds.size.length() > 0) {
      currentGCodeBounds = gcodeBounds; // Store bounds for later use
      // Fit to current view (honors user's selection / default)
      if (props.view === 'split') {
        // Update split view cameras when G-code is loaded
        updateSplitViewCameras();
      } else if (autoFitMode.value) {
        programLoaded(gcodeBounds);
        fitCameraToBounds(gcodeBounds);
        restoreCamera(props.view);
      }
    }

    hasFile.value = true;

    // Set initial visibility for all line types
    gcodeVisualizer.setRapidVisibility(showRapids.value);
    gcodeVisualizer.setCuttingVisibility(showCutting.value);

    // Check if we have a last executed line (from server state on page load)
    // and mark all lines up to that point as completed
    // Check both lastExecutedLine (reactive state) and props.jobLoaded (server state on page-reload)
    // Include 'running' status - user may have refreshed page while job was running
    const jobStatus = props.jobLoaded?.status;
    const propsCurrentLine = props.jobLoaded?.currentLine ?? 0;
    const lineToRestore = Math.max(lastExecutedLine.value,
      (jobStatus === 'running' || jobStatus === 'stopped' || jobStatus === 'paused' || jobStatus === 'completed') ? propsCurrentLine : 0
    );

    if (lineToRestore > 0) {
      const completedLines = [];
      for (let i = 1; i <= lineToRestore; i++) {
        completedLines.push(i);
      }
      gcodeVisualizer.markLinesCompleted(completedLines);
      // Also update markedLines to keep track
      completedLines.forEach(ln => markedLines.add(ln));
    }

    // Update axis labels at crosshair position
    if (axisLabelsGroup) {
      scene.remove(axisLabelsGroup);
    }
    axisLabelsGroup = createDynamicAxisLabels(props.workOffset, props.view);
    scene.add(axisLabelsGroup);
    updatePointerScale();
    updateAxisLabelsScale();

    // Complete loading. One frame is enough for the new toolpath to be on
    // screen before the overlay lifts; a longer hold only made quick
    // transforms look like a blink.
    loadingProgress.value = 100;
    requestRender(true);
    setTimeout(() => {
      isLoading.value = false;
    }, 60);
  } catch (error) {
    console.error('Error rendering G-code:', error);
    endLoadHandoff();
    isLoading.value = false;
  }
};

const clearFile = async () => {
  try {
    // Clear on server and notify all clients
    await api.clearGCode();
    // Also clear locally immediately (don't rely solely on server broadcast)
    handleGCodeClear();
  } catch (error) {
    console.error('Error clearing G-code:', error);
    handleGCodeClear();
  }
};

const handleGCodeClear = () => {
  if (gcodeVisualizer) {
    gcodeVisualizer.clear();
  }
  // Clear tool colors
  toolPathColors.value = [];
  // Also clear G-code preview content
  if (store && typeof store.clearGCodePreview === 'function') {
    store.clearGCodePreview();
  }
  hasFile.value = false;
  showOutOfBoundsWarning.value = false;
  toolsUsed.value = [];
  if (fileInput.value) {
    fileInput.value.value = '';
  }
  // With nothing loaded, Auto-Fit shows the whole machine work area.
  currentGCodeBounds = null;
  if (autoFitMode.value && !spindleViewMode.value) {
    if (props.view === 'split') {
      updateSplitViewCameras();
    } else {
      fitCameraToBounds(getGridBounds());
      restoreCamera(props.view);
    }
  }
  requestRender();
};

const toggleRapids = () => {
  showRapids.value = !showRapids.value;
  if (gcodeVisualizer) {
    gcodeVisualizer.setRapidVisibility(showRapids.value);
  }
  requestRender(true);
};

const toggleCutting = () => {
  showCutting.value = !showCutting.value;
  if (gcodeVisualizer) {
    gcodeVisualizer.setCuttingVisibility(showCutting.value);
  }
  requestRender(true);
};

const toggleSpindle = () => {
  showSpindle.value = !showSpindle.value;
  if (cuttingPointer) {
    cuttingPointer.visible = showSpindle.value;
  }
  requestRender(true);
};

const toggleExtents = () => {
  showExtents.value = !showExtents.value;
  if (gcodeVisualizer) {
    gcodeVisualizer.setProgramBoundsBoxVisible(showExtents.value);
  }
  requestRender(true);
};

const updatePointerType = () => {
  if (cuttingPointer && scene) {
    scene.remove(cuttingPointer);
    cuttingPointer.traverse((child: any) => {
      if (child.geometry) child.geometry.dispose();
      if (child.material) {
        if (child.material.map) child.material.map.dispose();
        child.material.dispose();
      }
    });
  }
  cuttingPointer = generateCuttingPointer();
  // The head model arrives from an async OBJ load. With on-demand
  // rendering, nothing else may draw a frame before then, so a swapped
  // head stays invisible until the user touches the view. Draw when the
  // model lands.
  cuttingPointer.userData.onLoaded = () => requestRender(true);
  cuttingPointer.position.set(0, 0, 0);
  cuttingPointer.visible = showSpindle.value;
  if (scene) scene.add(cuttingPointer);
  updatePointerScale();
  // setBitVisible works both before and after the OBJ load completes
  // (pre-load it just queues the state). Set the initial visibility
  // here so the bit reflects the current tool from first paint.
  updateBitVisibilityFromTool();
};

const toggleTool = (toolNumber: number) => {
  if (!gcodeVisualizer) return;

  // Find and toggle the tool in our local array
  const tool = toolPathColors.value.find(t => t.number === toolNumber);
  if (tool) {
    tool.visible = !tool.visible;
    gcodeVisualizer.setToolVisibility(toolNumber, tool.visible);
    requestRender(true);
  }
};

// Get tool color from the color palette
const getToolColor = (toolNumber: number): string => {
  const tool = toolPathColors.value.find(t => t.number === toolNumber);
  if (tool) {
    return '#' + tool.color.toString(16).padStart(6, '0');
  }
  return '#1abc9c'; // Fallback to default accent color
};

// Probe dialog
const openProbeDialog = () => {
  // No Tool Length Reference gate here: a Z0 probed now is remembered by the
  // server and kept by the next tool setter run (see the info banner).
  showProbeDialog.value = true;
};

// Control button handlers
const handleCycle = async () => {
  if (!props.jobLoaded?.filename && !isOnHold.value) return;

  try {
    if (isOnHold.value) {
      // Resume job
      await api.controlGCodeJob('resume');
    } else {
      // Start new job
      await api.startGCodeJob(props.jobLoaded.filename);
    }
  } catch (error) {
    console.error('Error controlling job:', error);
  }
};

const handlePause = async () => {
  try {
    await api.controlGCodeJob('pause');
  } catch (error) {
    console.error('Error pausing job:', error);
  }
};

const handleStop = async () => {
  try {
    if (store.isProbing.value) {
      // The probe service clears its state and soft-resets the controller.
      const { stopProbe } = await import('../probe/api');
      await stopProbe();
      return;
    }
    // Send soft reset to stop/cancel any active operation
    await api.sendCommandViaWebSocket({
      command: '\x18'
    });
  } catch (error) {
    console.error('Error stopping job:', error);
  }
};

const openStartFromLineDialog = (lineNumber?: number) => {
  // Don't open dialog if start from line is not allowed (e.g., door open)
  if (!canStartFromLine.value) return;

  // Use provided lineNumber, or selected segment, or jobLoaded.currentLine from server state, or default to 1
  const selectedLines = appStore.selectedGCodeLines.value;
  const selectedLine = selectedLines.size === 1 ? [...selectedLines][0] : 0;
  const suggestedLine = lineNumber ?? (selectedLine || (props.jobLoaded?.currentLine || 0));
  startFromLineInitial.value = suggestedLine > 0 ? suggestedLine : 1;
  showStartFromLineDialog.value = true;
};

const handleStartFromLineSuccess = (_data: { line: number }) => {
  gcodeVisualizer?.clearSelectedLines();
};

const canStartFromLine = computed(() => {
  // Don't allow start from line when door is open
  if (isDoorOpenViaPn.value || normalizedSenderStatus.value === 'door') {
    return false;
  }

  // Only require homing if $22 bit 2 (Homing on startup required) is set
  const homingRequired = store.homingStartupRequired.value && !store.isHomed.value;

  return props.jobLoaded?.filename &&
         props.jobLoaded?.totalLines > 0 &&
         store.isConnected.value &&
         !homingRequired &&
         !isJobRunning.value &&
         !store.isProbing.value;
});

const getGridBounds = () => {
  // Machine-centric: grid bounds are fixed based on machine limits only
  // Z level is at WCO.z (work surface level)
  const gridSizeX = resolveGridSize(props.gridSizeX);
  const gridSizeY = resolveGridSize(props.gridSizeY);
  const orientation = resolvedOrientation.value;
  const wcoZ = props.workOffset?.z || 0;

  // Calculate fixed machine bounds (same logic as machineBounds in helpers.js)
  let minX, maxX, minY, maxY;
  if (orientation.xHome === 'max') {
    minX = -gridSizeX;
    maxX = 0;
  } else {
    minX = 0;
    maxX = gridSizeX;
  }
  if (orientation.yHome === 'max') {
    minY = -gridSizeY;
    maxY = 0;
  } else {
    minY = 0;
    maxY = gridSizeY;
  }

  const centerX = (minX + maxX) / 2;
  const centerY = (minY + maxY) / 2;
  const sizeX = maxX - minX;
  const sizeY = maxY - minY;

  const bounds = {
    center: new THREE.Vector3(
      centerX,
      centerY,
      wcoZ
    ),
    size: new THREE.Vector3(
      sizeX,
      sizeY,
      Math.max(sizeX, sizeY) * 0.15 // 15% of max grid dimension for Z
    )
  };

  return bounds;
};

// Each screen remembers where Top, Side and 3D were last panned, zoomed and
// turned to. Holding a view button resets that view to its default framing.
type CameraView = 'top' | 'front' | 'iso';
type SavedCamera = { position: number[]; target: number[]; height?: number };
const CAMERA_MEMORY_KEY = 'gcodeVisualizer.cameras';
const VIEW_BUTTON_HOLD_MS = 500;
const isCameraView = (view: string): view is CameraView => view === 'top' || view === 'front' || view === 'iso';
const isVector = (v: unknown): v is number[] => Array.isArray(v) && v.length === 3 && v.every(Number.isFinite);
type CameraMemory = Partial<Record<CameraView, SavedCamera>> & { program?: string };
const loadCameraMemory = (): CameraMemory => {
  try {
    return JSON.parse(localStorage.getItem(CAMERA_MEMORY_KEY) || '{}') || {};
  } catch {
    return {};
  }
};
let cameraMemory = loadCameraMemory();
let cameraMovedView: CameraView | null = null;
let rememberCameraTimer: number | null = null;

const saveCameraMemory = () => {
  try {
    localStorage.setItem(CAMERA_MEMORY_KEY, JSON.stringify(cameraMemory));
  } catch {
    // Unavailable storage only loses the memory, never the view
  }
};

const rememberCamera = () => {
  if (rememberCameraTimer !== null) {
    clearTimeout(rememberCameraTimer);
    rememberCameraTimer = null;
  }
  if (!cameraMovedView || !camera) return;
  // A camera sitting on its target has no direction and reads back as a
  // spun top-down view
  if (camera.position.distanceTo(cameraTarget) < 1e-3) {
    cameraMovedView = null;
    return;
  }
  cameraMemory[cameraMovedView] = {
    position: camera.position.toArray(),
    target: cameraTarget.toArray(),
    height: camera.top - camera.bottom,
  };
  cameraMovedView = null;
  saveCameraMemory();
};

const markCameraMoved = () => {
  if (!isCameraView(props.view)) return;
  cameraMovedView = props.view;
  if (rememberCameraTimer !== null) clearTimeout(rememberCameraTimer);
  rememberCameraTimer = window.setTimeout(rememberCamera, 400);
};

// A different program keeps only the 3D angle: the old pan and zoom framed
// another part. The same program loading again (a restart) keeps everything.
const programLoaded = (bounds: any) => {
  const program = [bounds.min, bounds.max].map((v: THREE.Vector3) => v.toArray().map((n) => n.toFixed(2)).join(',')).join(';');
  if (cameraMemory.program === program) return;
  rememberCamera();
  const iso = cameraMemory.iso;
  cameraMemory = { program };
  if (iso && isVector(iso.position) && isVector(iso.target)) {
    cameraMemory.iso = { position: iso.position.map((v, i) => v - iso.target[i]), target: [0, 0, 0] };
  }
  saveCameraMemory();
};

// Applied after the view's default fit, which sets the clipping planes.
// Auto-Fit with no program keeps only the angle: the saved pan and zoom
// framed a program that isn't there, and the fit shows the whole machine.
const restoreCamera = (view: string) => {
  if (!camera || !isCameraView(view)) return;
  const saved = cameraMemory[view];
  if (!saved || !isVector(saved.position) || !isVector(saved.target)) return;
  const position = new THREE.Vector3().fromArray(saved.position);
  const target = new THREE.Vector3().fromArray(saved.target);
  if (position.distanceTo(target) < 1e-3) {
    delete cameraMemory[view];
    saveCameraMemory();
    return;
  }
  const angleOnly = autoFitMode.value && !currentGCodeBounds;
  if (saved.height && saved.height > 0 && !angleOnly) {
    const aspect = (camera.right - camera.left) / (camera.top - camera.bottom);
    camera.top = saved.height / 2;
    camera.bottom = -saved.height / 2;
    camera.right = saved.height * aspect / 2;
    camera.left = -saved.height * aspect / 2;
    camera.updateProjectionMatrix();
    cameraTarget.copy(target);
    camera.position.copy(position);
  } else {
    const distance = camera.position.distanceTo(cameraTarget);
    if (distance < 1e-3) return;
    camera.position.copy(cameraTarget).addScaledVector(position.sub(target).normalize(), distance);
  }
  camera.lookAt(cameraTarget);
  updatePointerScale();
  updateAxisLabelsScale();
  requestRender(true);
};

let viewButtonHoldTimer: number | null = null;
let viewButtonHeld = false;

const cancelViewButtonHold = () => {
  if (viewButtonHoldTimer !== null) {
    clearTimeout(viewButtonHoldTimer);
    viewButtonHoldTimer = null;
  }
};

const startViewButtonHold = (viewType: 'top' | 'front' | 'iso' | 'split', event: PointerEvent) => {
  cancelViewButtonHold();
  viewButtonHeld = false;
  if (!isCameraView(viewType) || !event.isPrimary || event.button !== 0) return;
  viewButtonHoldTimer = window.setTimeout(() => {
    viewButtonHoldTimer = null;
    viewButtonHeld = true;
    rememberCamera();
    delete cameraMemory[viewType];
    saveCameraMemory();
    handleViewButtonClick(viewType);
  }, VIEW_BUTTON_HOLD_MS);
};

const onViewButtonClick = (viewType: 'top' | 'front' | 'iso' | 'split') => {
  if (viewButtonHeld) {
    viewButtonHeld = false;
    return;
  }
  handleViewButtonClick(viewType);
};

onUnmounted(() => {
  cancelViewButtonHold();
  rememberCamera();
});

const fitCameraToBounds = (bounds: any, viewType?: 'top' | 'front' | 'iso' | 'split') => {
  if (!bounds || !camera) return;

  // Use current view type if not specified
  const currentView = viewType || props.view;

  // For orthographic camera, adjust frustum to fit the G-code bounds
  const padding = 1.1; // 10% padding to give the camera breathing room
  const aspect = (camera.right - camera.left) / (camera.top - camera.bottom);

  const sizeX = bounds.size.x * padding;
  const sizeY = bounds.size.y * padding;
  const sizeZ = bounds.size.z * padding;

  // Set frustum based on the view type
  let frustumWidth, frustumHeight;

  switch (currentView) {
    case 'top':
      // Top view: fit X and Y dimensions
      if (sizeX / aspect > sizeY) {
        frustumWidth = sizeX;
        frustumHeight = sizeX / aspect;
      } else {
        frustumHeight = sizeY;
        frustumWidth = sizeY * aspect;
      }
      break;
    case 'front':
      // Front view: fit X and Z dimensions
      if (sizeX / aspect > sizeZ) {
        frustumWidth = sizeX;
        frustumHeight = sizeX / aspect;
      } else {
        frustumHeight = sizeZ;
        frustumWidth = sizeZ * aspect;
      }
      break;
    case 'iso':
    default:
      // 3D view: calculate the projected size for isometric view
      // The camera is positioned at (0.7, -0.7, 0.7), so we need to calculate
      // the apparent size from this viewing angle
      const projectedWidth = Math.sqrt(sizeX * sizeX + sizeY * sizeY); // XY diagonal
      const projectedHeight = Math.max(sizeZ, projectedWidth * 0.7); // Include Z height

      if (projectedWidth / aspect > projectedHeight) {
        frustumWidth = projectedWidth;
        frustumHeight = projectedWidth / aspect;
      } else {
        frustumHeight = projectedHeight;
        frustumWidth = projectedHeight * aspect;
      }
      break;
  }

  camera.left = -frustumWidth / 2;
  camera.right = frustumWidth / 2;
  camera.top = frustumHeight / 2;
  camera.bottom = -frustumHeight / 2;

  // Update near/far clipping planes based on scene size to prevent clipping
  // For orthographic cameras, use a large range to encompass grid, toolpath, and spindle model
  const maxSceneSize = Math.max(sizeX, sizeY, sizeZ, 500); // At least 500 units for grid + spindle
  camera.near = -maxSceneSize * 10;  // Allow objects "behind" camera in orthographic view
  camera.far = maxSceneSize * 10;    // Allow objects far in front (spindle extends above)

  camera.updateProjectionMatrix();

  // Update pointer and labels scale after changing frustum
  updatePointerScale();
  updateAxisLabelsScale();

  // Update camera target and position
  // For 3D view, adjust the target to pan the view up for better centering
  if (currentView === 'iso') {
    cameraTarget.set(bounds.center.x, bounds.center.y, bounds.center.z - bounds.size.z * 0.2);
  } else {
    cameraTarget.copy(bounds.center);
  }
  camera.up.set(0, 0, 1);

  // Position camera based on view type
  // Floored: before the grid or program has a size, 0 would put the camera
  // on its target (orthographic, so the distance never changes the zoom)
  const distance = Math.max(Math.max(sizeX, sizeY, sizeZ) * 2.2, 100);

  switch (currentView) {
    case 'top':
      camera.position.set(
        bounds.center.x,
        bounds.center.y,
        bounds.center.z + distance,
      );
      camera.up.set(0, 1, 0);
      break;
    case 'front':
      camera.position.set(bounds.center.x, bounds.center.y - distance, bounds.center.z);
      camera.up.set(0, 0, 1);
      break;
    case 'iso':
    default:
      // Isometric 3D view with Z up
      camera.position.set(
        bounds.center.x + distance * 0.7,
        bounds.center.y - distance * 0.7,
        bounds.center.z + distance * 0.7
      );
      camera.up.set(0, 0, 1);
      break;
  }

  camera.lookAt(cameraTarget);
};

const handleViewButtonClick = async (viewType: 'top' | 'front' | 'iso' | 'split') => {
  rememberCamera();

  // Save view preference to settings
  try {
    await updateSettings({ defaultGcodeView: viewType });
  } catch (error) {
    console.error('[GCodeVisualizer] Failed to save view setting.', JSON.stringify({ error: error.message }));
  }

  // Reset all line type visibility to true when changing views
  showRapids.value = true;
  showCutting.value = true;

  // Update visualizer visibility
  if (gcodeVisualizer) {
    gcodeVisualizer.setRapidVisibility(showRapids.value);
    gcodeVisualizer.setCuttingVisibility(showCutting.value);
  }

  // Always emit the view change (even if it's the same view)
  emit('change-view', viewType);

  // Always fit to view when clicking a view button
  if (viewType === 'split') {
    // For split view, update all split cameras to fit bounds
    updateSplitViewCameras();
  } else {
    if (spindleViewMode.value) {
      // In spindle view mode, center at origin
      // Use gcode bounds size if autoFit is ON, otherwise use grid bounds size
      const bounds = (autoFitMode.value && currentGCodeBounds) ? currentGCodeBounds : getGridBounds();
      fitCameraToBounds({ center: new THREE.Vector3(0, 0, 0), size: bounds.size }, viewType);
    } else if (autoFitMode.value && currentGCodeBounds) {
      fitCameraToBounds(currentGCodeBounds, viewType);
    } else {
      fitCameraToBounds(getGridBounds(), viewType);
    }
    restoreCamera(viewType);
  }
  requestRender(true);
};

const handleResize = () => {
  if (!canvas.value || !camera || !renderer) return;

  const width = canvas.value.clientWidth;
  const height = canvas.value.clientHeight;

  if (width <= 0 || height <= 0) {
    if (pendingResizeFrame == null) {
      pendingResizeFrame = requestAnimationFrame(() => {
        pendingResizeFrame = null;
        handleResize();
      });
    }
    return;
  }

  if (pendingResizeFrame != null) {
    cancelAnimationFrame(pendingResizeFrame);
    pendingResizeFrame = null;
  }

  const aspect = width / height;
  const frustumHeight = camera.top - camera.bottom;
  const frustumWidth = frustumHeight * aspect;

  camera.left = -frustumWidth / 2;
  camera.right = frustumWidth / 2;
  camera.updateProjectionMatrix();

  renderer.setSize(width, height);
  renderer.setPixelRatio(window.devicePixelRatio);

  // Update split view cameras if they exist
  updateSplitViewCameras();

  updatePointerScale();
  updateAxisLabelsScale();
  requestRender(true);
};

const updateSplitViewCameras = () => {
  if (!canvas.value || !splitTopCamera || !splitFrontCamera || !splitIsoCamera) return;

  const width = canvas.value.clientWidth;
  const height = canvas.value.clientHeight;
  const halfWidth = width / 2;
  const halfHeight = height / 2;

  // Get bounds to fit - respect autoFitMode and spindleViewMode settings
  let bounds = (autoFitMode.value && currentGCodeBounds) ? currentGCodeBounds : getGridBounds();
  if (!bounds) return;

  // In spindle view mode, center at origin but keep the same size
  if (spindleViewMode.value) {
    bounds = {
      center: new THREE.Vector3(0, 0, 0),
      size: bounds.size
    };
  }

  const padding = 1.1;
  const sizeX = bounds.size.x * padding;
  const sizeY = bounds.size.y * padding;
  const sizeZ = bounds.size.z * padding;

  // Top camera (top-left quadrant)
  const topAspect = halfWidth / halfHeight;
  let topFrustumWidth, topFrustumHeight;
  if (sizeX / topAspect > sizeY) {
    topFrustumWidth = sizeX;
    topFrustumHeight = sizeX / topAspect;
  } else {
    topFrustumHeight = sizeY;
    topFrustumWidth = sizeY * topAspect;
  }
  splitTopCamera.left = -topFrustumWidth / 2;
  splitTopCamera.right = topFrustumWidth / 2;
  splitTopCamera.top = topFrustumHeight / 2;
  splitTopCamera.bottom = -topFrustumHeight / 2;
  const topDistance = Math.max(sizeX, sizeY, sizeZ) * 2.2;
  splitTopCameraTarget.copy(bounds.center);
  splitTopCamera.position.set(bounds.center.x, bounds.center.y, bounds.center.z + topDistance);
  splitTopCamera.up.set(0, 1, 0);
  splitTopCamera.lookAt(splitTopCameraTarget);
  splitTopCamera.updateProjectionMatrix();

  // Front camera (top-right quadrant)
  const frontAspect = halfWidth / halfHeight;
  let frontFrustumWidth, frontFrustumHeight;
  if (sizeX / frontAspect > sizeZ) {
    frontFrustumWidth = sizeX;
    frontFrustumHeight = sizeX / frontAspect;
  } else {
    frontFrustumHeight = sizeZ;
    frontFrustumWidth = sizeZ * frontAspect;
  }
  splitFrontCamera.left = -frontFrustumWidth / 2;
  splitFrontCamera.right = frontFrustumWidth / 2;
  splitFrontCamera.top = frontFrustumHeight / 2;
  splitFrontCamera.bottom = -frontFrustumHeight / 2;
  const frontDistance = Math.max(sizeX, sizeY, sizeZ) * 2.2;
  splitFrontCameraTarget.copy(bounds.center);
  splitFrontCamera.position.set(bounds.center.x, bounds.center.y - frontDistance, bounds.center.z);
  splitFrontCamera.up.set(0, 0, 1);
  splitFrontCamera.lookAt(splitFrontCameraTarget);
  splitFrontCamera.updateProjectionMatrix();

  // Iso camera (bottom half - full width)
  const isoAspect = width / halfHeight;
  const projectedWidth = Math.sqrt(sizeX * sizeX + sizeY * sizeY);
  const projectedHeight = Math.max(sizeZ, projectedWidth * 0.7);
  let isoFrustumWidth, isoFrustumHeight;
  if (projectedWidth / isoAspect > projectedHeight) {
    isoFrustumWidth = projectedWidth;
    isoFrustumHeight = projectedWidth / isoAspect;
  } else {
    isoFrustumHeight = projectedHeight;
    isoFrustumWidth = projectedHeight * isoAspect;
  }
  splitIsoCamera.left = -isoFrustumWidth / 2;
  splitIsoCamera.right = isoFrustumWidth / 2;
  splitIsoCamera.top = isoFrustumHeight / 2;
  splitIsoCamera.bottom = -isoFrustumHeight / 2;
  const isoDistance = Math.max(sizeX, sizeY, sizeZ) * 2.2;
  splitIsoCameraTarget.set(bounds.center.x, bounds.center.y, bounds.center.z - bounds.size.z * 0.2);
  splitIsoCamera.position.set(
    bounds.center.x + isoDistance * 0.7,
    bounds.center.y - isoDistance * 0.7,
    bounds.center.z + isoDistance * 0.7
  );
  splitIsoCamera.up.set(0, 0, 1);
  splitIsoCamera.lookAt(splitIsoCameraTarget);
  splitIsoCamera.updateProjectionMatrix();
};

// View presets with Z-up orientation
const setCameraView = (viewType: 'top' | 'front' | 'iso' | 'split') => {
  if (!camera) return;

  const distance = camera.position.distanceTo(cameraTarget);
  const center = currentGCodeBounds ? currentGCodeBounds.center : new THREE.Vector3(0, 0, 0);

  // Update camera target
  cameraTarget.copy(center);

  switch (viewType) {
    case 'top':
      // Top view - looking down along Z axis with proper CNC orientation
      // Y points up on screen, X points right on screen
      camera.position.set(
        center.x,
        center.y,
        center.z + distance,
      );
      camera.up.set(0, 1, 0);
      break;
    case 'front':
      // Front view - looking along Y axis with Z up
      camera.position.set(center.x, center.y - distance, center.z);
      camera.up.set(0, 0, 1); // Z axis points up in front view
      break;
    case 'iso':
      // Isometric 3D view with Z up
      camera.position.set(
        center.x + distance * 0.7,
        center.y - distance * 0.7,
        center.z + distance * 0.7
      );
      camera.up.set(0, 0, 1); // Z axis points up in 3D view
      break;
  }

  camera.lookAt(cameraTarget);
};

// Update pointer opacity based on view
const updatePointerOpacity = () => {
  if (!cuttingPointer) return;

  const opacity = props.view === 'top' ? 0.3 : 1.0;
  if (cuttingPointer.userData?.setOpacity) {
    // The setter stores the value so the async OBJ load can apply it
    // later (otherwise the Top-view fade is lost after a page refresh).
    cuttingPointer.userData.setOpacity(opacity);
  } else {
    cuttingPointer.traverse((child) => {
      if (child.isMesh && child.material) {
        child.material.opacity = opacity;
      }
    });
  }
};

// Watch for view changes
watch(() => props.view, (newView) => {
  rememberCamera();
  if (newView === 'split') {
    // For split view, create both XY and XZ grids
    rebuildGrid(props.workOffset, 'split');
    updateSplitViewCameras();
    // Create axis labels for Top/3D (with Y) and Side (without Y)
    if (scene) {
      if (axisLabelsGroup) scene.remove(axisLabelsGroup);
      if (splitSideAxisLabels) scene.remove(splitSideAxisLabels);
      // Main axis labels (with Y) for Top and 3D viewports
      axisLabelsGroup = createDynamicAxisLabels(props.workOffset, 'top');
      scene.add(axisLabelsGroup);
      // Side axis labels (without Y) for Side viewport
      splitSideAxisLabels = createDynamicAxisLabels(props.workOffset, 'front');
      scene.add(splitSideAxisLabels);
    }
  } else {
    // Clean up split-specific elements
    if (scene && splitSideAxisLabels) {
      scene.remove(splitSideAxisLabels);
      splitSideAxisLabels = null;
    }
    setCameraView(newView);
    // Rebuild grid for the new view (top/3D uses XY grid, side uses XZ grid)
    rebuildGrid(props.workOffset, newView);
    // Rebuild axis labels (hide Y in side view)
    if (scene && axisLabelsGroup) {
      scene.remove(axisLabelsGroup);
      axisLabelsGroup = createDynamicAxisLabels(props.workOffset, newView);
      scene.add(axisLabelsGroup);
    }
    // Auto fit to view when changing views with the specific view type
    if (spindleViewMode.value) {
      // In spindle view mode, center at origin
      // Use gcode bounds size if autoFit is ON, otherwise use grid bounds size
      const bounds = (autoFitMode.value && currentGCodeBounds) ? currentGCodeBounds : getGridBounds();
      fitCameraToBounds({ center: new THREE.Vector3(0, 0, 0), size: bounds.size }, newView);
    } else if (autoFitMode.value && currentGCodeBounds) {
      fitCameraToBounds(currentGCodeBounds, newView);
    } else {
      fitCameraToBounds(getGridBounds(), newView);
    }
    restoreCamera(newView);
    if (newView === 'iso') applyOrbitHandoff();
  }
  orbitHandoff = null;
  // Update pointer opacity
  updatePointerOpacity();
});

// Watch for theme changes
watch(() => props.theme, (newTheme) => {
  updateSceneBackground();

  // Update light position based on theme
  if (directionalLight) {
    if (newTheme === 'dark') {
      directionalLight.position.set(50, 50, 50);
    } else {
      directionalLight.position.set(50, -20, 20);
    }
  }
  // Update rapid color for visibility by theme
  if (gcodeVisualizer) {
    if (newTheme === 'light') {
      gcodeVisualizer.setRapidColor(0xE67E22);
    } else {
      gcodeVisualizer.setRapidColor(0x00FF66);
    }
  }

  refreshHomeIndicator();
  requestRender();
});

// Watch for machine coordinate changes to update cutting pointer target position
// Machine-centric: spindle is positioned at MPos (machine coordinates), not WPos
// Use JSON.stringify for reliable change detection since object is updated in place
let lastMachineCoordsJson = '';
let spindleInitialized = false;
watch(
  () => props.machineCoords ? `${props.machineCoords.x},${props.machineCoords.y},${props.machineCoords.z}` : '',
  (newJson) => {
    if (!newJson || newJson === lastMachineCoordsJson) return;
    lastMachineCoordsJson = newJson;

    const coords = props.machineCoords;
    if (coords) {
      // Spindle position is at machine coordinates (MPos)
      // which matches the rendered paths (work coords + WCO)
      targetSpindlePosition.x = coords.x;
      targetSpindlePosition.y = coords.y;
      targetSpindlePosition.z = coords.z;

      // Initialize current position on first coordinate update
      if (!spindleInitialized) {
        currentSpindlePosition.x = targetSpindlePosition.x;
        currentSpindlePosition.y = targetSpindlePosition.y;
        currentSpindlePosition.z = targetSpindlePosition.z;
        spindleInitialized = true;
      }

      requestRender();
    }
  },
  { immediate: true }
);

// Track last WCO to avoid unnecessary grid rebuilds (WCO is reported on every status update)
let lastWCO = { x: 0, y: 0, z: 0 };

// Watch for work offset (WCO) changes to update the grid (crosshair position)
// WCO changes when G92, tool length offset, or active workspace changes
// NOTE: We do NOT re-render G-code here - parts stay at fixed machine positions
// The cameras, their targets and the views' saved cameras moved by `d`,
// so the program stays framed as it was.
let lastWCOSeen = false;
const followProgram = (d: THREE.Vector3) => {
  if (d.lengthSq() < 1e-12) return;
  if (camera) {
    camera.position.add(d);
    cameraTarget.add(d);
    camera.lookAt(cameraTarget);
  }
  ([[splitTopCamera, splitTopCameraTarget], [splitFrontCamera, splitFrontCameraTarget], [splitIsoCamera, splitIsoCameraTarget]] as const)
    .forEach(([cam, target]) => {
      if (!cam) return;
      cam.position.add(d);
      target.add(d);
      cam.lookAt(target);
    });
  for (const view of Object.keys(cameraMemory)) {
    const saved = (cameraMemory as any)[view];
    if (!saved || !isVector(saved.position) || !isVector(saved.target)) continue;
    saved.position = saved.position.map((v: number, i: number) => v + d.getComponent(i));
    saved.target = saved.target.map((v: number, i: number) => v + d.getComponent(i));
  }
  saveCameraMemory();
};

watch(() => props.workOffset, (newOffset) => {
  if (isToolChanging.value) {
    showOutOfBoundsWarning.value = false;
    return;
  }

  // Only process if WCO actually changed (avoid rebuilding grid on every status update)
  const wcoChanged = !newOffset ||
    Math.abs((newOffset.x || 0) - lastWCO.x) > 0.001 ||
    Math.abs((newOffset.y || 0) - lastWCO.y) > 0.001 ||
    Math.abs((newOffset.z || 0) - lastWCO.z) > 0.001;

  if (!wcoChanged) return;

  // Update last known WCO
  const moved = newOffset
    ? new THREE.Vector3((newOffset.x || 0) - lastWCO.x, (newOffset.y || 0) - lastWCO.y, (newOffset.z || 0) - lastWCO.z)
    : null;
  // The first offset after loading is where things were, not a move.
  const follow = moved && lastWCOSeen;
  if (newOffset) {
    lastWCO = { x: newOffset.x || 0, y: newOffset.y || 0, z: newOffset.z || 0 };
    lastWCOSeen = true;
  }

  // Rebuild grid to move crosshair
  rebuildGrid(newOffset, props.view, true);

  // Fast path: move group position instantly, debounced OOB recolor
  if (gcodeVisualizer && gcodeVisualizer.currentGCode) {
    gcodeVisualizer.updateWCO(newOffset);
    // The program moved with the new zero: its bounds are where it is now.
    const box = gcodeVisualizer.group ? new THREE.Box3().setFromObject(gcodeVisualizer.group) : null;
    if (box && !box.isEmpty()) {
      currentGCodeBounds = { min: box.min, max: box.max, center: box.getCenter(new THREE.Vector3()), size: box.getSize(new THREE.Vector3()) };
    }
    // With Auto-Fit the view goes with it, zoom and angle kept (not while a
    // job runs, nor in Spindle View, which follows the spindle).
    if (follow && autoFitMode.value && !spindleViewMode.value && !isJobActive.value) followProgram(moved);
    requestRender();
  }
}, { deep: true });

// When toolchange ends, recompute bounds and OOB once using the latest work offset
// Skip camera fit to preserve user's current zoom level
watch(isToolChanging, (nowChanging, wasChanging) => {
  if (nowChanging === false && wasChanging === true) {
    rebuildGrid(props.workOffset, props.view, true);

    // Apply WCO change that was skipped during toolchange (TLO may have changed)
    if (gcodeVisualizer && gcodeVisualizer.currentGCode && props.workOffset) {
      gcodeVisualizer.updateWCO(props.workOffset);
      requestRender();
    }
  }
});

// Auto-expand tool button when current tool changes
watch(() => props.currentTool, (newTool) => {
  const entry = newTool && newTool > 0 ? legendEntries.value.find(e => e.num === newTool) : undefined;
  if (entry?.tool) {
    showToolInfo.value = entry.key;
  }
});

// Collapse tool button when job completes or machine goes idle
watch(() => [normalizedSenderStatus.value, props.jobLoaded?.status], ([senderStatus, jobStatus]) => {
  if (senderStatus === 'idle' || jobStatus === 'completed' || jobStatus === 'stopped') {
    showToolInfo.value = null;
  }
});

// Watch for grid size changes to update the grid and bounds
watch(() => [props.gridSizeX, props.gridSizeY], () => {
  rebuildGrid(props.workOffset);
});

// Watch for units preference changes to rebuild grid with new spacing/labels
watch(() => appStore.unitsPreference.value, () => {
  rebuildGrid(props.workOffset);
});

// Watch for Z travel changes to update limits
watch(() => props.zMaxTravel, () => {
  applyBoundsAndWarnings();
  // Grid Z and tick labels read zBottom from zMaxTravel — rebuild so
  // they land at the new bed level.
  rebuildGrid(props.workOffset, props.view, true);
  if (!autoFitMode.value) {
    rememberCamera();
    if (props.view === 'split') {
      updateSplitViewCameras();
    } else if (spindleViewMode.value) {
      // In spindle view mode, center at origin but keep the same frustum size
      const gridBounds = getGridBounds();
      fitCameraToBounds({ center: new THREE.Vector3(0, 0, 0), size: gridBounds.size });
    } else {
      fitCameraToBounds(getGridBounds());
      restoreCamera(props.view);
    }
  }
});

// Watch for machine orientation changes to rebuild the grid and home indicator
watch(() => props.machineOrientation, () => {
  rebuildGrid(props.workOffset);
  refreshHomeIndicator();
}, { deep: true });


// Watch for auto-fit mode changes
watch(() => autoFitMode.value, async (isAutoFit) => {
  rememberCamera();
  // Don't save during initial load
  if (!isInitialLoad) {
    try {
      await updateSettings({ autoFit: isAutoFit });
    } catch (error) {
      console.error('[GCodeVisualizer] Failed to save auto-fit setting', JSON.stringify({ error: error.message }));
    }
  }

  // Update camera view
  if (props.view === 'split') {
    // For split view, update all split cameras
    updateSplitViewCameras();
  } else {
    if (spindleViewMode.value) {
      // In spindle view mode, center at origin
      // Use gcode bounds size if autoFit is ON, otherwise use grid bounds size
      const bounds = (isAutoFit && currentGCodeBounds) ? currentGCodeBounds : getGridBounds();
      fitCameraToBounds({ center: new THREE.Vector3(0, 0, 0), size: bounds.size });
    } else if (isAutoFit && currentGCodeBounds) {
      programLoaded(currentGCodeBounds);
      fitCameraToBounds(currentGCodeBounds);
      restoreCamera(props.view);
    } else {
      fitCameraToBounds(getGridBounds());
      restoreCamera(props.view);
    }
  }

  requestRender();
});

// Watch for spindle view mode changes
watch(() => spindleViewMode.value, async (isSpindleView) => {
  rememberCamera();
  // Don't save during initial load
  if (!isInitialLoad) {
    try {
      await updateSettings({ spindleView: isSpindleView });
    } catch (error) {
      console.error('[GCodeVisualizer] Failed to save spindle view setting', JSON.stringify({ error: error.message }));
    }
  }

  if (isSpindleView) {
    // In spindle view mode, move gcode/grid/axes so spindle stays centered at (0,0,0)
    // The spindle position stays at camera origin, so we offset everything else
    if (gcodeVisualizer && gcodeVisualizer.group) {
      // Offset will be calculated based on current spindle position
      const offset = {
        x: -currentSpindlePosition.x,
        y: -currentSpindlePosition.y,
        z: -currentSpindlePosition.z
      };
      // Combine WCO offset with spindle view offset
      const wcoDelta = getWcoDelta();
      gcodeVisualizer.group.position.set(wcoDelta.x + offset.x, wcoDelta.y + offset.y, wcoDelta.z + offset.z);
      if (gridGroup) gridGroup.position.set(offset.x, offset.y, offset.z);
      if (gridTickLabelsGroup) gridTickLabelsGroup.position.set(offset.x, offset.y, offset.z);
      if (splitSideGridGroup) splitSideGridGroup.position.set(offset.x, offset.y, offset.z);
      if (machineBoundsBoxGroup) machineBoundsBoxGroup.position.set(offset.x, offset.y, offset.z);
      // Workspace outline geometry has WCO baked in — just apply the
      // spindle offset (same as the grid) to keep it glued to the bed.
      const wco = props.workOffset || { x: 0, y: 0, z: 0 };
      if (workspaceOutlineGroup) workspaceOutlineGroup.position.set(offset.x, offset.y, offset.z);
      if (axesGroup) axesGroup.position.set(wco.x + offset.x, wco.y + offset.y, wco.z + offset.z + 0.1);
      // Labels are positioned based on bounds - only apply spindle offset
      if (axisLabelsGroup) axisLabelsGroup.position.set(offset.x, offset.y, offset.z);
      if (splitSideAxisLabels) splitSideAxisLabels.position.set(offset.x, offset.y, offset.z);
      if (homeIndicatorGroup) {
        const basePosition = computeMachineOriginPosition();
        homeIndicatorGroup.position.set(
          basePosition.x + offset.x,
          basePosition.y + offset.y,
          basePosition.z + offset.z
        );
      }
    }

    // Center camera on spindle (0,0,0) while maintaining current zoom level and angle
    if (camera) {
      // Calculate the offset from current target to camera
      const cameraOffset = camera.position.clone().sub(cameraTarget);

      // Set new target to origin (where spindle will be)
      cameraTarget.set(0, 0, 0);

      // Move camera by the same offset from new target (maintains viewing angle)
      camera.position.copy(cameraTarget).add(cameraOffset);
      camera.lookAt(cameraTarget);
    }

    // Also update split view camera targets to origin
    if (props.view === 'split') {
      if (splitTopCamera) {
        const offset = splitTopCamera.position.clone().sub(splitTopCameraTarget);
        splitTopCameraTarget.set(0, 0, 0);
        splitTopCamera.position.copy(splitTopCameraTarget).add(offset);
        splitTopCamera.lookAt(splitTopCameraTarget);
      }
      if (splitFrontCamera) {
        const offset = splitFrontCamera.position.clone().sub(splitFrontCameraTarget);
        splitFrontCameraTarget.set(0, 0, 0);
        splitFrontCamera.position.copy(splitFrontCameraTarget).add(offset);
        splitFrontCamera.lookAt(splitFrontCameraTarget);
      }
      if (splitIsoCamera) {
        const offset = splitIsoCamera.position.clone().sub(splitIsoCameraTarget);
        splitIsoCameraTarget.set(0, 0, 0);
        splitIsoCamera.position.copy(splitIsoCameraTarget).add(offset);
        splitIsoCamera.lookAt(splitIsoCameraTarget);
      }
    }
  } else {
    // Normal mode - reset to WCO delta (vertices are in parse-time machine coords)
    if (gcodeVisualizer && gcodeVisualizer.group) {
      const wcoDelta = getWcoDelta();
      gcodeVisualizer.group.position.set(wcoDelta.x, wcoDelta.y, wcoDelta.z);
    }
    if (gridGroup) gridGroup.position.set(0, 0, 0);
    if (gridTickLabelsGroup) gridTickLabelsGroup.position.set(0, 0, 0);
    if (splitSideGridGroup) splitSideGridGroup.position.set(0, 0, 0);
    if (machineBoundsBoxGroup) machineBoundsBoxGroup.position.set(0, 0, 0);
    // Workspace outline geometry has WCO baked in — reset to origin.
    const wco = props.workOffset || { x: 0, y: 0, z: 0 };
    if (workspaceOutlineGroup) workspaceOutlineGroup.position.set(0, 0, 0);
    // Position axes at WCO (crosshair), on the grid surface
    if (axesGroup) axesGroup.position.set(wco.x, wco.y, wco.z + 0.1);
    // Labels are positioned dynamically based on bounds - reset to origin
    if (axisLabelsGroup) axisLabelsGroup.position.set(0, 0, 0);
    if (splitSideAxisLabels) splitSideAxisLabels.position.set(0, 0, 0);
    if (homeIndicatorGroup) {
      const basePosition = computeMachineOriginPosition();
      homeIndicatorGroup.position.copy(basePosition);
    }
    // Respect Auto-Fit setting when exiting spindle view mode
    // Important: recompute bounds after resetting transforms so we don't use
    // stale, offset bounds captured while in spindle view.
    if (props.view === 'split') {
      // Update split cameras when exiting spindle view
      if (gcodeVisualizer && gcodeVisualizer.group) {
        const box = new THREE.Box3().setFromObject(gcodeVisualizer.group);
        if (!box.isEmpty()) {
          currentGCodeBounds = {
            min: box.min,
            max: box.max,
            center: box.getCenter(new THREE.Vector3()),
            size: box.getSize(new THREE.Vector3())
          };
        }
      }
      updateSplitViewCameras();
    } else if (autoFitMode.value) {
      if (gcodeVisualizer && gcodeVisualizer.group) {
        const box = new THREE.Box3().setFromObject(gcodeVisualizer.group);
        if (!box.isEmpty()) {
          const freshBounds = {
            min: box.min,
            max: box.max,
            center: box.getCenter(new THREE.Vector3()),
            size: box.getSize(new THREE.Vector3())
          };
          currentGCodeBounds = freshBounds;
          fitCameraToBounds(freshBounds);
        } else {
          fitCameraToBounds(getGridBounds());
        }
      } else {
        fitCameraToBounds(getGridBounds());
      }
      restoreCamera(props.view);
    } else {
      fitCameraToBounds(getGridBounds());
      restoreCamera(props.view);
    }
  }

  requestRender();
});

// Quick outputs (Settings > Auxiliary I/O) turn themselves off again after
// their time, so a drawbar or blow-off uses air only for that moment.
const auxQuickTimers: Record<string, ReturnType<typeof setTimeout>> = {};

const toggleIOSwitch = async (switchKey: string) => {
  const currentState = ioSwitchStates[switchKey];
  const newState = !currentState;
  ioSwitchStates[switchKey] = newState;

  clearTimeout(auxQuickTimers[switchKey]);
  delete auxQuickTimers[switchKey];
  const quickSec = enabledIOSwitches.value[switchKey]?.quickSec;
  if (newState && quickSec) {
    auxQuickTimers[switchKey] = setTimeout(() => {
      delete auxQuickTimers[switchKey];
      if (ioSwitchStates[switchKey]) toggleIOSwitch(switchKey);
    }, quickSec * 1000);
  }

  try {
    const switchConfig = enabledIOSwitches.value[switchKey];
    const onCmd = (switchConfig.on || '').toUpperCase();

    // AutoDustBoot: expand to the position saved on the boot, or retract.
    // Sent straight to the boot, so it moves at once even with a job queued.
    if (switchKey === DUST_BOOT_OUTPUT_ID) {
      if (isToolChanging.value || !dustBootCommand(newState)) { ioSwitchStates[switchKey] = currentState; return; } // no expand position saved yet
      setDustBootTarget(newState);
      await sendDustBoot(newState);
      return;
    }

    // Use grblHAL realtime toggle bytes for flood/mist — bypasses planner buffer
    if (onCmd === 'M8' || onCmd === 'M7') {
      const realtimeByte = onCmd === 'M8' ? 0xA0 : 0xA1;
      await api.sendCommandViaWebSocket({ command: String.fromCharCode(realtimeByte), displayCommand: newState ? onCmd : 'M9' });
      return;
    }

    // Other aux outputs (M64/M65, and Wireless I/O outputs, whose
    // (DONGLE:xio:out …) line the server relays to the bridge) — send as a
    // regular command, so plugin guards such as the Pneumatic ATC's
    // "no release while the spindle runs" apply to them too.
    const command = newState ? switchConfig.on : switchConfig.off;
    if (command) {
      await api.sendCommandViaWebSocket({
        command,
        displayCommand: command
      });
    }
  } catch (error) {
    console.error(`Failed to toggle ${switchKey}:`, error);
    ioSwitchStates[switchKey] = currentState; // Revert on error
    if (switchKey === DUST_BOOT_OUTPUT_ID) dustBoot.expanded = currentState;
  }
};

// --- Hold-to-activate aux outputs ---
// See Pro edition mirror for details. 1-second press-and-hold to toggle;
// filling progress bar shows completion; release before threshold cancels.
const AUX_HOLD_MS = 1000;

// Spindle CW/CCW start: same 1 s hold as the aux outputs, for the same
// reason — a spindle must never start from an accidental touch.
const SPINDLE_HOLD_MS = 1000;
const spindleHold = reactive<{ dir: 'cw' | 'ccw' | null; progress: number; start: number; raf?: number }>({ dir: null, progress: 0, start: 0 });
const cancelSpindleHold = () => {
  if (spindleHold.raf) cancelAnimationFrame(spindleHold.raf);
  spindleHold.raf = undefined;
  spindleHold.dir = null;
  spindleHold.progress = 0;
};
const startSpindleHold = (dir: 'cw' | 'ccw') => {
  if (isSpindleRunDisabled.value) return;
  cancelSpindleHold();
  spindleHold.dir = dir;
  spindleHold.start = performance.now();
  const tick = () => {
    if (spindleHold.dir !== dir) return;
    const elapsed = performance.now() - spindleHold.start;
    spindleHold.progress = Math.min(100, (elapsed / SPINDLE_HOLD_MS) * 100);
    if (elapsed >= SPINDLE_HOLD_MS) {
      cancelSpindleHold();
      if (dir === 'cw') sendSpindleCW(); else sendSpindleCCW();
      return;
    }
    spindleHold.raf = requestAnimationFrame(tick);
  };
  spindleHold.raf = requestAnimationFrame(tick);
};
const auxHoldState = reactive<Record<string, { active: boolean; progress: number }>>({});
const auxHoldTimers: Record<string, { timeout: any; raf: any; start: number }> = {};

const clearAuxHoldTimers = (switchKey: string) => {
  const t = auxHoldTimers[switchKey];
  if (!t) return;
  if (t.timeout) clearTimeout(t.timeout);
  if (t.raf) cancelAnimationFrame(t.raf);
  delete auxHoldTimers[switchKey];
};

const startAuxHold = (switchKey: string, ev?: Event) => {
  if (ev && (ev as MouseEvent).button !== undefined && (ev as MouseEvent).button !== 0) return;
  clearAuxHoldTimers(switchKey);
  auxHoldState[switchKey] = { active: true, progress: 0 };
  const start = performance.now();
  const raf = () => {
    const t = auxHoldTimers[switchKey];
    if (!t) return;
    const elapsed = performance.now() - t.start;
    auxHoldState[switchKey].progress = Math.min(100, (elapsed / AUX_HOLD_MS) * 100);
    if (elapsed < AUX_HOLD_MS) {
      t.raf = requestAnimationFrame(raf);
    }
  };
  auxHoldTimers[switchKey] = {
    start,
    raf: requestAnimationFrame(raf),
    timeout: setTimeout(() => {
      clearAuxHoldTimers(switchKey);
      auxHoldState[switchKey] = { active: false, progress: 0 };
      toggleIOSwitch(switchKey);
    }, AUX_HOLD_MS),
  };
};

const endAuxHold = (switchKey: string) => {
  if (auxHoldTimers[switchKey]) {
    clearAuxHoldTimers(switchKey);
    auxHoldState[switchKey] = { active: false, progress: 0 };
  }
};

const cancelAuxHold = (switchKey: string) => {
  endAuxHold(switchKey);
};

// Parse tools from G-code content by scanning for lines that include M6 and Tn
function extractToolsFromGCode(content: string): number[] {
  if (typeof content !== 'string' || !content) return [];

  const lines = content.split('\n');
  const seen = new Set<number>();
  const order: number[] = [];
  const firstLines: Record<number, number> = {};
  toolFirstLines.value = firstLines;
  const reselected = new Set<number>();
  toolsReselected.value = reselected;
  let last = -1;

  for (let i = 0; i < lines.length; i++) {
    const raw = lines[i];
    const line = raw.replace(/\((?:[^)]*)\)/g, '').replace(/;.*$/, '').trim(); // strip comments
    if (!line) continue;

    if (/\bM0?6\b/i.test(line)) {
      // Try to find Tn on same line
      const m = line.match(/\bT(\d+)\b/i);
      if (m) {
        const t = parseInt(m[1], 10);
        if (Number.isFinite(t) && !seen.has(t)) {
          seen.add(t);
          order.push(t);
          firstLines[t] = i + 1;
        } else if (t !== last) {
          reselected.add(t);
        }
        last = t;
      }
    }
  }

  return order;
}

// Tool press functionality - long press to change tool
const LONG_PRESS_MS_TOOL = 1000;
const DELAY_BEFORE_VISUAL_MS = 150;

const startToolPress = (toolNumber: number | string, _evt?: Event) => {
  if (_evt) _evt.preventDefault();
  if (isToolChanging.value) return;

  if (!toolPress.value[toolNumber]) {
    toolPress.value[toolNumber] = { start: 0, progress: 0, raf: undefined, active: false, triggered: false, blinking: false };
  }

  const state = toolPress.value[toolNumber];
  if (state.raf) cancelAnimationFrame(state.raf);

  state.start = performance.now();
  state.progress = 0;
  state.active = true;
  state.triggered = false;

  const tick = () => {
    if (!state.active) return;
    const elapsed = performance.now() - state.start;

    // Delay the visual indicator
    if (elapsed < DELAY_BEFORE_VISUAL_MS) {
      state.progress = 0;
    } else {
      const adjustedElapsed = elapsed - DELAY_BEFORE_VISUAL_MS;
      const pct = Math.min(100, (adjustedElapsed / (LONG_PRESS_MS_TOOL - DELAY_BEFORE_VISUAL_MS)) * 100);
      state.progress = pct;
    }

    if (elapsed >= LONG_PRESS_MS_TOOL && !state.triggered) {
      state.triggered = true;

      // Handle TLS specially - send $TLS command directly
      if (toolNumber === 'tls') {
        sendTLSCommand();
        state.progress = 0;
        state.active = false;
        return;
      }

      // Determine tool number to send
      let toolToLoad: number;
      const entry = typeof toolNumber === 'string' ? entryByKey(toolNumber) : undefined;
      if (toolNumber === 'manual') {
        // Manual tool (Slot numbering): the number past the magazine; pressed
        // with a manual tool in, it unloads.
        toolToLoad = props.currentTool > numberOfToolsToShow.value && props.currentTool < probeToolNumber.value
          ? 0 : numberOfToolsToShow.value + 1;
      } else if (entry) {
        // Library button: load by Tool ID; the loaded tool's button unloads.
        // An empty slot has nothing to load.
        if (entry.num === null) {
          state.progress = 0;
          state.active = false;
          state.blinking = true;
          setTimeout(() => { state.blinking = false; }, 400);
          return;
        }
        toolToLoad = props.currentTool === entry.num ? 0 : entry.num;
      } else if (toolNumber === 'probe') {
        // Probe tool - number comes from the tool provider (default T99)
        toolToLoad = props.currentTool === probeToolNumber.value ? 0 : probeToolNumber.value;
      } else {
        // Regular numbered tool - if this is the current tool, send T0 to unload, otherwise send the tool number
        toolToLoad = props.currentTool === toolNumber ? 0 : toolNumber as number;
      }

      sendToolChangeMacro(toolToLoad);
      state.progress = 0;
      state.active = false;
      return;
    }

    state.raf = requestAnimationFrame(tick);
  };

  state.raf = requestAnimationFrame(tick);
};

const endToolPress = (toolNumber: number | string) => {
  const state = toolPress.value[toolNumber];
  if (!state) return;

  if (state.raf) cancelAnimationFrame(state.raf);
  state.raf = undefined;

  // If not triggered (incomplete press), check if we should toggle expansion
  if (!state.triggered && state.active) {
    state.active = false;
    state.progress = 0;

    // If this is a numbered tool with inventory data, toggle expansion instead of blink
    if (typeof toolNumber === 'string' && entryByKey(toolNumber)?.tool) {
      toggleToolInfo(toolNumber);
    } else {
      // No inventory data - close any expanded tool and show blink feedback
      showToolInfo.value = null;
      state.blinking = true;
      setTimeout(() => {
        state.blinking = false;
      }, 400);
    }
  } else {
    state.active = false;
    state.progress = 0;
  }

  // Reset triggered after delay
  setTimeout(() => {
    state.triggered = false;
  }, 100);
};

const sendToolChangeMacro = async (toolNumber: number) => {
  if (!(await ensureHomed('M6'))) return;
  try {
    await api.triggerToolChange(toolNumber);
  } catch (error) {
    console.error('[GCodeVisualizer] Failed to request tool change macro', error);
  }
};

const sendTLSCommand = async () => {
  if (!(await ensureHomed('$TLS'))) return;
  try {
    await api.triggerTLS();
  } catch (error) {
    console.error('[GCodeVisualizer] Failed to execute TLS', error);
  }
};

const cancelToolPress = (toolNumber: number | string) => {
  const state = toolPress.value[toolNumber];
  if (!state) return;

  if (state.raf) cancelAnimationFrame(state.raf);
  state.raf = undefined;
  state.active = false;
  state.progress = 0;
  state.triggered = false;
};

// Ref for scrollable tools container
const toolsScrollContainer = ref<HTMLElement | null>(null);

// Long-press state for scroll buttons
let scrollAnimationFrame: number | null = null;
let scrollDirection: 'up' | 'down' | null = null;
let scrollTimeout: number | null = null;
let idleScrollTimeout: number | null = null; // Timeout to return to current tool after idle
let isMouseOverTools = false; // Track if mouse is over the tools container

// Drag scroll state for tools container
let isToolsDragging = false;
let toolsDragStartY = 0;
let toolsDragStartScrollTop = 0;

// Smooth continuous scroll using requestAnimationFrame
const smoothScroll = () => {
  if (!toolsScrollContainer.value || !scrollDirection) return;

  const scrollSpeed = 2; // Pixels per frame for smooth scrolling
  const delta = scrollDirection === 'up' ? -scrollSpeed : scrollSpeed;

  toolsScrollContainer.value.scrollTop += delta;

  // Continue scrolling
  scrollAnimationFrame = requestAnimationFrame(smoothScroll);
};

// Snap scroll position to nearest button alignment
const snapToNearestButton = () => {
  if (!toolsScrollContainer.value) return;

  const buttonHeight = 44;
  const gap = 10;
  const itemHeight = buttonHeight + gap;
  const currentScroll = toolsScrollContainer.value.scrollTop;

  // Find nearest snap point (multiple of itemHeight)
  const nearestIndex = Math.round(currentScroll / itemHeight);
  const snapPosition = nearestIndex * itemHeight;

  toolsScrollContainer.value.scrollTo({
    top: snapPosition,
    behavior: 'smooth'
  });
};

// Start continuous scroll on long press
const startScrollPress = (direction: 'up' | 'down') => {
  scrollDirection = direction;
  if (scrollAnimationFrame === null) {
    scrollAnimationFrame = requestAnimationFrame(smoothScroll);
  }
};

// Stop continuous scroll and snap to nearest button
const stopScrollPress = () => {
  if (scrollAnimationFrame !== null) {
    cancelAnimationFrame(scrollAnimationFrame);
    scrollAnimationFrame = null;
  }
  scrollDirection = null;

  // Snap to nearest button position (if enabled)
  if (ENABLE_TOOL_BUTTON_SNAP) {
    snapToNearestButton();
  }
};

// Handle mouse wheel scroll - snap to nearest button after scrolling stops
// Scrolling the tool list must never turn into a tool change: the finger that
// drags the list rests on a button long enough to count as a 1 s hold. Any
// scroll, or a drag past a few pixels, drops every hold in progress (and the
// tap-to-expand that a release would otherwise do).
const TOOL_DRAG_CANCEL_PX = 8;
const cancelAllToolPresses = () => {
  for (const state of Object.values(toolPress.value)) {
    if (!state?.active) continue;
    if (state.raf) cancelAnimationFrame(state.raf);
    state.raf = undefined;
    state.active = false;
    state.progress = 0;
  }
};

const handleToolsScroll = () => {
  cancelAllToolPresses();
  // Clear previous snap timeout
  if (scrollTimeout !== null) {
    clearTimeout(scrollTimeout);
  }

  // Set new timeout - snap to position after 150ms of no scrolling (if enabled)
  if (ENABLE_TOOL_BUTTON_SNAP) {
    scrollTimeout = window.setTimeout(() => {
      snapToNearestButton();
      scrollTimeout = null;
    }, 150);
  }
};

// Prevent wheel events from reaching the G-code visualizer
const handleToolsWheel = (event: WheelEvent) => {
  event.stopPropagation(); // Prevent event from bubbling to visualizer
};

// Handle mouse entering tools container
const handleToolsMouseEnter = () => {
  isMouseOverTools = true;

  // Clear idle timeout when mouse enters
  if (idleScrollTimeout !== null) {
    clearTimeout(idleScrollTimeout);
    idleScrollTimeout = null;
  }
};

// Handle mouse leaving tools container
const handleToolsMouseLeave = () => {
  isMouseOverTools = false;

  // End drag if in progress
  if (isToolsDragging) {
    handleDragEnd();
  }

  // Start 5-second idle timeout to return to current tool
  if (idleScrollTimeout !== null) {
    clearTimeout(idleScrollTimeout);
  }

  idleScrollTimeout = window.setTimeout(() => {
    scrollToCurrentTool();
    idleScrollTimeout = null;
  }, 5000);
};

// Handle drag start (mouse or touch)
const handleDragStart = (event: MouseEvent | TouchEvent) => {
  if (!toolsScrollContainer.value) return;

  // Clear any pending snap timeout
  if (scrollTimeout !== null) {
    clearTimeout(scrollTimeout);
    scrollTimeout = null;
  }

  isToolsDragging = true;

  // Get Y position from mouse or touch event
  if (event instanceof MouseEvent) {
    toolsDragStartY = event.clientY;
    event.preventDefault(); // Prevent text selection
  } else {
    toolsDragStartY = event.touches[0].clientY;
  }

  toolsDragStartScrollTop = toolsScrollContainer.value.scrollTop;

  // Add cursor style
  toolsScrollContainer.value.style.cursor = 'grabbing';
};

// Handle drag move (mouse or touch)
const handleDragMove = (event: MouseEvent | TouchEvent) => {
  if (!isToolsDragging || !toolsScrollContainer.value) return;

  // Get current Y position
  let currentY: number;
  if (event instanceof MouseEvent) {
    currentY = event.clientY;
  } else {
    currentY = event.touches[0].clientY;
    event.preventDefault(); // Prevent page scroll on touch devices
  }

  // Calculate delta and update scroll position
  const deltaY = toolsDragStartY - currentY;
  if (Math.abs(deltaY) > TOOL_DRAG_CANCEL_PX) cancelAllToolPresses();
  toolsScrollContainer.value.scrollTop = toolsDragStartScrollTop + deltaY;
};

// Handle drag end (mouse up, touch end, or mouse leave)
const handleDragEnd = () => {
  if (!isToolsDragging || !toolsScrollContainer.value) return;

  isToolsDragging = false;

  // Restore cursor
  toolsScrollContainer.value.style.cursor = 'grab';

  // Snap to nearest button (if enabled)
  if (ENABLE_TOOL_BUTTON_SNAP) {
    snapToNearestButton();
  }
};

// Scroll to show the current active tool
const scrollToCurrentTool = () => {
  if (!toolsScrollContainer.value || !props.currentTool) return;

  const toolNumber = props.currentTool;
  const buttonHeight = 44;
  const gap = 10;
  const itemHeight = buttonHeight + gap;

  // Calculate scroll position to center the current tool (or show it in view)
  // Scroll to position where current tool is at index 3 (middle of 8 visible tools)
  const targetIndex = legendEntries.value.findIndex(e => e.num === toolNumber);
  if (targetIndex < 0) return;
  const scrollPosition = Math.max(0, (targetIndex - 3) * itemHeight);

  toolsScrollContainer.value.scrollTo({
    top: scrollPosition,
    behavior: 'smooth'
  });
};

// Watch for current tool changes and scroll to it
watch(() => props.currentTool, () => {
  scrollToCurrentTool();
}, { flush: 'post' }); // Run after DOM updates

// Hide the cutting bit in the marker model when no tool is loaded. The
// rule applies only when the user has a tool changer configured (the
// tool legend shows N tools) or manual-tool mode is enabled — i.e. a
// setup where "T0" actually means "no tool". For users without any
// changer/manual config we leave the bit visible (no T0 concept).
const setMarkerBitVisible = (visible: boolean) => {
  const setter = (cuttingPointer as any)?.userData?.setBitVisible;
  if (typeof setter === 'function') setter(visible);
};

const updateBitVisibilityFromTool = () => {
  // Any tool changer (a magazine or a plugin, either tool numbering) knows
  // whether a tool is loaded; only without one is there no T0 to go by.
  const gated = numberOfToolsToShow.value > 0 || showManualTool.value || !!toolChangerSource.value;
  const visible = !gated ? true : (props.currentTool ?? 0) > 0;
  setMarkerBitVisible(visible);
  // Renderer only redraws on demand — kick it so the bit
  // appears/disappears immediately instead of waiting for the next
  // user interaction (drag/zoom).
  requestRender();
};

watch(
  () => [props.currentTool, numberOfToolsToShow.value, showManualTool.value, toolChangerSource.value] as const,
  updateBitVisibilityFromTool,
  { flush: 'post' }
);

// Setup scroll and mouse event listeners when container is mounted
watch(toolsScrollContainer, (container, oldContainer, onCleanup) => {
  if (container) {
    container.addEventListener('scroll', handleToolsScroll);
    container.addEventListener('wheel', handleToolsWheel, { passive: false });
    container.addEventListener('mouseenter', handleToolsMouseEnter);
    container.addEventListener('mouseleave', handleToolsMouseLeave);

    // Drag scrolling - mouse events
    container.addEventListener('mousedown', handleDragStart);
    document.addEventListener('mousemove', handleDragMove);
    document.addEventListener('mouseup', handleDragEnd);

    // Drag scrolling - touch events
    container.addEventListener('touchstart', handleDragStart, { passive: false });
    container.addEventListener('touchmove', handleDragMove, { passive: false });
    document.addEventListener('touchend', handleDragEnd);

    // Set cursor to indicate draggable
    container.style.cursor = 'grab';

    // Scroll to current tool on initial mount
    setTimeout(() => scrollToCurrentTool(), 100);

    // Cleanup function to remove event listeners
    onCleanup(() => {
      document.removeEventListener('mousemove', handleDragMove);
      document.removeEventListener('mouseup', handleDragEnd);
      document.removeEventListener('touchend', handleDragEnd);
    });
  }
});

// True if slot `t` has a bit assigned whose Tool Library TLO is non-zero —
// drives the tiny "TLO stored" dot on the slot button.
const hasStoredTlo = (t: number): boolean => {
  const tool = toolInventory.value?.[t];
  const tlo = tool?.offsets?.tlo;
  return typeof tlo === 'number' && Math.abs(tlo) > 0.0001;
};

// Load tool inventory from core tools API (uses pre-loaded data if available)
const loadToolInventory = async () => {
  // Use pre-loaded tools if available
  let tools = getToolsFromInit();
  if (!tools || tools.length === 0) {
    // Fallback to fetching from API
    try {
      // What tool changes use (depends on Tool Numbering), not the stored library.
      const response = await fetch(`${api.baseUrl}/api/tools/active`);
      if (response.ok) {
        tools = await response.json();
      }
    } catch (err) {
      // Error loading tools - gracefully degrade to basic tooltips
      toolInventory.value = null;
      return;
    }
  }

  // Convert tools array to lookup map by toolNumber for quick access
  if (Array.isArray(tools)) {
    libraryTools.value = tools;
    const inventory: Record<number, any> = {};
    tools.forEach((tool: any) => {
      if (tool.toolNumber !== null && tool.toolNumber !== undefined) {
        inventory[tool.toolNumber] = tool;
      }
    });
    toolInventory.value = inventory;
  }
};

const formatDiameter = (mm: number): string => {
  if (appStore.unitsPreference.value === 'imperial') {
    return mmToInches(mm).toFixed(3);
  }
  return mm.toFixed(3);
};

// Get enhanced tooltip for tool (includes inventory data if available)
const getToolTooltip = (toolNumber: number): string => {
  const baseText = props.currentTool === toolNumber
    ? `Tool T${toolNumber} (Current - Hold to unload)`
    : `Tool T${toolNumber} (Hold to change)`;

  const toolInfo = toolInventory.value?.[toolNumber];
  if (!toolInfo) return baseText;

  const details: string[] = [];
  if (toolInfo.name) details.push(toolInfo.name);
  if (toolInfo.diameter) details.push(`Ø${formatDiameter(toolInfo.diameter)}${getDistanceUnitLabel(appStore.unitsPreference.value)}`);
  if (toolInfo.type) details.push(toolTypeLabel(toolInfo.type));

  return details.length > 0 ? `${baseText}\n${details.join(' • ')}` : baseText;
};

// Toggle tool expansion (for click/tap interaction)
const toggleToolInfo = (toolNumber: string) => {
  if (showToolInfo.value === toolNumber) {
    showToolInfo.value = null;
  } else {
    showToolInfo.value = toolNumber;
  }
};

// Unsubscribe handles for the api event listeners registered in onMounted.
//
// These have to live at setup scope, not inside onMounted. They are called from
// onUnmounted, and a `const` declared inside the mount callback is not in scope
// there — the teardown threw "offToolsUpdated is not defined" before it could
// remove a single listener. Nothing unmounts this component in normal use, so
// the fault stayed hidden until a lost WebGL context forced a teardown mid-probe
// and took the whole app down with it. An uncaught throw in onUnmounted breaks
// Vue's render cycle, which is why the result was a white screen rather than a
// leaked listener.
let offToolsUpdated: (() => void) | undefined;
let offBridgeMessage: (() => void) | undefined;
let offGcodeUpdated: (() => void) | undefined;
let offGcodeContentReady: (() => void) | undefined;
let offGcodeDownloadProgress: (() => void) | undefined;

onMounted(async () => {
  // Load settings from store (already loaded in main.ts)
  const settings = getSettings();
  if (settings) {
    if (typeof settings.tool?.count === 'number') {
      numberOfToolsToShow.value = settings.tool.count;
    }
    if (typeof settings.tool?.numbering === 'string') {
      toolNumbering.value = settings.tool.numbering;
    }
    if (typeof settings.tool?.tls === 'boolean') {
      showTlsTool.value = settings.tool.tls;
    }
    if (typeof settings.tool?.source === 'string') {
      toolChangerSource.value = settings.tool.source;
    }
    if (typeof settings.tool?.probe === 'boolean') {
      showProbeTool.value = settings.tool.probe;
    }
    if (Number.isInteger(settings.tool?.probeToolNumber) && settings.tool.probeToolNumber > 0) {
      probeToolNumber.value = settings.tool.probeToolNumber;
    }
    if (typeof settings.autoFit === 'boolean') {
      autoFitMode.value = settings.autoFit;
    }
    if (typeof settings.spindleView === 'boolean') {
      spindleViewMode.value = settings.spindleView;
    }
    // Load I/O Switches configuration with defaults (support new auxOutputs or legacy ioSwitches)
    if (settings.auxOutputs && Array.isArray(settings.auxOutputs)) {
      ioSwitchesConfig.value = settings.auxOutputs;
    } else if (settings.ioSwitches) {
      ioSwitchesConfig.value = settings.ioSwitches;
    } else {
      ioSwitchesConfig.value = [
        { id: 'flood', enabled: true, name: 'Flood', on: 'M8' },
        { id: 'mist', enabled: true, name: 'Mist', on: 'M7' }
      ];
    }
  }

  // Initialize I/O switch states from machine status
  const initSwitchStates = () => {
    const config = ioSwitchesConfig.value;
    const activePins = appStore.status.outputPinsState || [];
    if (Array.isArray(config)) {
      for (const output of config) {
        if (!output.enabled) continue;
        const key = output.id;
        const onCmd = output.on;
        if (onCmd === 'M8') {
          ioSwitchStates[key] = appStore.status.floodCoolant ?? false;
        } else if (onCmd === 'M7') {
          ioSwitchStates[key] = appStore.status.mistCoolant ?? false;
        } else {
          // Check M64 Pn commands against outputPinsState
          const pinNumber = getM64PinNumber(onCmd);
          if (pinNumber !== null) {
            ioSwitchStates[key] = activePins.includes(pinNumber);
          } else {
            ioSwitchStates[key] = false;
          }
        }
      }
    } else {
      for (const [switchKey, switchConfig] of Object.entries(config)) {
        if (!(switchConfig as any).enabled) continue;
        const onCmd = (switchConfig as any).on;
        if (onCmd === 'M8') {
          ioSwitchStates[switchKey] = appStore.status.floodCoolant ?? false;
        } else if (onCmd === 'M7') {
          ioSwitchStates[switchKey] = appStore.status.mistCoolant ?? false;
        } else {
          const pinNumber = getM64PinNumber(onCmd);
          if (pinNumber !== null) {
            ioSwitchStates[switchKey] = activePins.includes(pinNumber);
          }
        }
      }
    }
  };
  initSwitchStates();

  // Wait for next tick to ensure all watchers have fired with isInitialLoad=true
  await nextTick();

  // Mark initial load complete so watchers can save changes
  isInitialLoad = false;

  // Load tool inventory from plugin (if available)
  await loadToolInventory();

  initThreeJS();
  window.addEventListener('resize', handleResize);
  window.addEventListener('overlay-opacity-change', handleOverlayOpacityChange);

  // Listen for settings changes (partial/delta updates)
  window.addEventListener('settings-changed', (event: any) => {
    const changedSettings = event.detail;

    // Apply only the changed settings
    if (changedSettings.tool?.count !== undefined) {
      numberOfToolsToShow.value = changedSettings.tool.count;
    }
    if (typeof changedSettings.tool?.numbering === 'string') {
      toolNumbering.value = changedSettings.tool.numbering;
    }
    if (changedSettings.tool?.tls !== undefined) {
      showTlsTool.value = changedSettings.tool.tls;
    }
    if (changedSettings.tool?.source !== undefined) {
      toolChangerSource.value = changedSettings.tool.source ?? '';
    }
    if (changedSettings.tool?.probe !== undefined) {
      showProbeTool.value = changedSettings.tool.probe;
    }
    if (Number.isInteger(changedSettings.tool?.probeToolNumber) && changedSettings.tool.probeToolNumber > 0) {
      probeToolNumber.value = changedSettings.tool.probeToolNumber;
    }
    // Update I/O Switches config when settings change (support new auxOutputs or legacy ioSwitches)
    if (changedSettings.auxOutputs !== undefined) {
      ioSwitchesConfig.value = changedSettings.auxOutputs;
    } else if (changedSettings.ioSwitches !== undefined) {
      ioSwitchesConfig.value = changedSettings.ioSwitches;
    }
  });

  // Watch for settings store changes (for reactive updates from Settings dialog)
  // Support new auxOutputs array or legacy ioSwitches object
  watch(() => settingsStore.data?.auxOutputs, (newAuxOutputs) => {
    if (newAuxOutputs) {
      ioSwitchesConfig.value = newAuxOutputs;
    }
  }, { deep: true });
  watch(() => settingsStore.data?.ioSwitches, (newIOSwitches) => {
    // Only use legacy format if auxOutputs is not present
    if (newIOSwitches && !settingsStore.data?.auxOutputs) {
      ioSwitchesConfig.value = newIOSwitches;
    }
  }, { deep: true });

  // Watch for flood coolant status changes and sync ALL outputs mapped to M8
  watch(() => appStore.status.floodCoolant, (newValue) => {
    const config = ioSwitchesConfig.value;
    const state = newValue ?? false;
    if (Array.isArray(config)) {
      for (const output of config) {
        if (output.enabled && output.on === 'M8') {
          ioSwitchStates[output.id] = state;
        }
      }
    } else {
      for (const [switchKey, switchConfig] of Object.entries(config)) {
        if ((switchConfig as any).enabled && (switchConfig as any).on === 'M8') {
          ioSwitchStates[switchKey] = state;
        }
      }
    }
  });

  // Watch for mist coolant status changes and sync ALL outputs mapped to M7
  watch(() => appStore.status.mistCoolant, (newValue) => {
    const config = ioSwitchesConfig.value;
    const state = newValue ?? false;
    if (Array.isArray(config)) {
      for (const output of config) {
        if (output.enabled && output.on === 'M7') {
          ioSwitchStates[output.id] = state;
        }
      }
    } else {
      for (const [switchKey, switchConfig] of Object.entries(config)) {
        if ((switchConfig as any).enabled && (switchConfig as any).on === 'M7') {
          ioSwitchStates[switchKey] = state;
        }
      }
    }
  });

  // Watch for output pins state changes and sync with M64 Pn switches
  watch(() => appStore.status.outputPinsState, (activePins) => {
    const config = ioSwitchesConfig.value;
    const pins = activePins || [];
    if (Array.isArray(config)) {
      for (const output of config) {
        if (!output.enabled) continue;
        const pinNumber = getM64PinNumber(output.on);
        if (pinNumber !== null) {
          ioSwitchStates[output.id] = pins.includes(pinNumber);
        }
      }
    } else {
      for (const [switchKey, switchConfig] of Object.entries(config)) {
        if (!(switchConfig as any).enabled) continue;
        const pinNumber = getM64PinNumber((switchConfig as any).on);
        if (pinNumber !== null) {
          ioSwitchStates[switchKey] = pins.includes(pinNumber);
        }
      }
    }
  }, { deep: true });

  // The AutoDustBoot switch follows the boot, wherever a move came from.
  watchDustBoot();
  watch(() => dustBoot.expanded, (v) => { ioSwitchStates[DUST_BOOT_OUTPUT_ID] = v; });

  // Plugin output switches follow what the plugin reports.
  watchPluginOutputs();
  watch(() => pluginOutputs.list, () => {
    const config = ioSwitchesConfig.value;
    if (!Array.isArray(config)) return;
    for (const output of config) {
      const registered = output?.enabled ? findPluginOutput(output.on) : null;
      if (registered) ioSwitchStates[output.id] = registered.on;
    }
  }, { immediate: true });

  // Bridge output switches follow what the bridge reports (out0=… out3=).
  offBridgeMessage = api.on('dongle:device-message', (msg: any) => {
    if (msg?.name !== BRIDGE_DEVICE) return;
    const states = parseBridgeOutputs(msg.payload);
    const config = ioSwitchesConfig.value;
    if (!Array.isArray(config)) return;
    for (const output of config) {
      const index = bridgeOutputIndex(output?.on);
      if (output?.enabled && index !== null && index in states) ioSwitchStates[output.id] = states[index];
    }
  });

  // Listen for tools updates via WebSocket
  offToolsUpdated = api.on('tools-updated', (tools: any[]) => {
    showToolInfo.value = null;
    if (Array.isArray(tools)) {
      libraryTools.value = tools;
      const inventory: Record<number, any> = {};
      tools.forEach((tool: any) => {
        if (tool.toolNumber !== null && tool.toolNumber !== undefined) {
          inventory[tool.toolNumber] = tool;
        }
      });
      toolInventory.value = inventory;
    } else {
      loadToolInventory();
    }
  });

  // Watch for container size changes
  if (canvas.value) {
    resizeObserver = new ResizeObserver((entries) => {
      for (const entry of entries) {
        handleResize();
      }
    });
    resizeObserver.observe(canvas.value);
  }

  // Set up WebSocket listeners for G-code events
  offGcodeUpdated = api.onGCodeUpdated(handleGCodeUpdate);
  offGcodeContentReady = api.on('gcode-content-ready', handleGCodeUpdate);

  // Listen for download progress
  offGcodeDownloadProgress = api.on('gcode-download-progress', (progress: { percent: number }) => {
    if (isLoading.value && loadingMessage.value === 'Downloading G-code...') {
      loadingProgress.value = Math.min(Math.round(progress.percent * 0.5), 50); // 0-50%
    }
  });

  // Check if there's already G-code loaded (for page reloads)
  // The WebSocket sends gcode-updated on connection, but there's a race condition
  // where the visualizer might mount before the event arrives. Load from IDB if available.
  // Only load from cache if the server has a job loaded - otherwise clear the visualizer
  try {
    if (props.jobLoaded?.filename) {
      const { getGCodeFromIDB } = await import('../../lib/gcode-store.js');
      const gcodeData = await getGCodeFromIDB();
      if (gcodeData?.content) {
        await handleGCodeUpdate({
          filename: gcodeData.filename,
          content: gcodeData.content,
          timestamp: new Date().toISOString()
        });
      }
    }
  } catch {
    // No existing G-code to load on mount (this is normal for first load)
  }

  // Listen for server state updates to track job progress
  let prevJobStatus: 'running' | 'paused' | 'stopped' | 'completed' | undefined = undefined;
  let hasRestoredInitialState = false;
  api.onServerStateUpdated((state: any) => {
    const status = state.jobLoaded?.status as 'running' | 'paused' | 'stopped' | 'completed' | undefined;

    // Restore lastExecutedLine from server state on initial load (for page reloads)
    // This handles the case when user refreshes page while job is running/paused/stopped/completed
    let didRestoreThisUpdate = false;
    if (!hasRestoredInitialState && state.jobLoaded && gcodeVisualizer) {
      const currentLine = state.jobLoaded.currentLine;
      // Include 'running' status - user may have refreshed page while job was running
      if (status && typeof currentLine === 'number' && currentLine > 0) {
        lastExecutedLine.value = currentLine;
        // Re-apply completed segments up to the restored line
        const restore: number[] = [];
        for (let i = 1; i <= currentLine; i++) {
          if (!markedLines.has(i)) { restore.push(i); markedLines.add(i); }
        }
        gcodeVisualizer.markLinesCompleted(restore);
        didRestoreThisUpdate = true;
      }
      hasRestoredInitialState = true;
    }

    // If a run is starting (not a page reload restore), reset completed markers so we start fresh
    // Skip reset if we just restored initial state - that means it's a page reload, not a new run
    if (status === 'running' && prevJobStatus !== 'running' && !didRestoreThisUpdate) {
      lastExecutedLine.value = 0;
      if (gcodeVisualizer) {
        gcodeVisualizer.setExecutionActive(false);
        gcodeVisualizer.resetCompletedLines();
      }
      markedLines.clear();
    }

    // Reset visualizer segments when file is unloaded
    if (!state.jobLoaded) {
      lastExecutedLine.value = 0;
      if (gcodeVisualizer) {
        gcodeVisualizer.setExecutionActive(false);
        gcodeVisualizer.resetCompletedLines();
      }
      markedLines.clear();
    }

    // If the user closed the job progress panel (status changed to null), also reset completed segments
    const statusValue = state.jobLoaded?.status;
    if (statusValue === null) {
      lastExecutedLine.value = 0;
      if (gcodeVisualizer) {
        gcodeVisualizer.setExecutionActive(false);
        gcodeVisualizer.resetCompletedLines();
        requestRender();
      }
      markedLines.clear();
    }

    // Deactivate execution mode when job stops running — bulk-apply completed colors
    if (prevJobStatus === 'running' && status !== 'running' && gcodeVisualizer?.executionActive) {
      gcodeVisualizer.setExecutionActive(false);
      // Permanently apply completed colors for all marked lines — one
      // buffer upload for the whole set, not one per line.
      for (const ln of markedLines) {
        gcodeVisualizer.completedLines.delete(ln); // Allow the batch to re-apply color
      }
      gcodeVisualizer.markLinesCompleted(markedLines);
    }

    prevJobStatus = status;
  });

  // Watch for jobLoaded changes to handle clearing and loading
  watch(() => props.jobLoaded?.filename, async (newValue, oldValue) => {
    if (oldValue && !newValue) {
      // Program was cleared
      handleGCodeClear();
    } else if (newValue && !hasFile.value) {
      // Filename available but visualizer empty - load from IDB
      try {
        const { getGCodeFromIDB } = await import('../../lib/gcode-store.js');
        const gcodeData = await getGCodeFromIDB();
        // Only load if IDB has matching filename (not stale from a previous session)
        if (gcodeData?.content && gcodeData.filename === newValue) {
          await handleGCodeUpdate({
            filename: gcodeData.filename,
            content: gcodeData.content,
            timestamp: new Date().toISOString()
          });
        }
      } catch {
        // No G-code in cache
      }
    }
  }, { immediate: true });

  // Initialize camera to the provided view (honors defaultGcodeView)
  setTimeout(() => {
    // No need to emit here; parent already owns the state

    // Ensure initial framing even when Auto-Fit is OFF and no G-code is loaded
    if (props.view === 'split') {
      updateSplitViewCameras();
    } else {
      setCameraView(props.view);
      if (spindleViewMode.value) {
        // In spindle view mode, center at origin
        // Use gcode bounds size if autoFit is ON, otherwise use grid bounds size
        const bounds = (autoFitMode.value && currentGCodeBounds) ? currentGCodeBounds : getGridBounds();
        fitCameraToBounds({ center: new THREE.Vector3(0, 0, 0), size: bounds.size }, props.view);
      } else if (autoFitMode.value && currentGCodeBounds) {
        fitCameraToBounds(currentGCodeBounds, props.view);
      } else {
        fitCameraToBounds(getGridBounds(), props.view);
      }
      restoreCamera(props.view);
    }

  }, 100);
});

onUnmounted(() => {
  if (animationId !== null) {
    cancelAnimationFrame(animationId);
    animationId = null;
  }

  if (pendingResizeFrame != null) {
    cancelAnimationFrame(pendingResizeFrame);
    pendingResizeFrame = null;
  }

  cancelLongPress();

  if (renderer) {
    renderer.dispose();
  }

  if (resizeObserver) {
    resizeObserver.disconnect();
  }

  window.removeEventListener('resize', handleResize);
  window.removeEventListener('overlay-opacity-change', handleOverlayOpacityChange);
  window.removeEventListener('mouseup', onMouseUp);
  window.removeEventListener('touchend', onTouchEnd);

  // Clean up api event listeners
  offToolsUpdated?.();
  offBridgeMessage?.();
  offGcodeUpdated?.();
  offGcodeContentReady?.();
  offGcodeDownloadProgress?.();

  if (scene && homeIndicatorGroup) {
    scene.remove(homeIndicatorGroup);
    disposeHomeIndicator();
  }

  disposeMachineBoundsBox();
});

// Track which line numbers have been marked as completed
const markedLines = new Set<number>();

watch(
  () => props.jobLoaded?.currentLine ?? 0,
  (newVal, oldVal) => {
    const nextRaw = typeof newVal === 'number' ? newVal : 0;
    const prevRaw = typeof oldVal === 'number' ? oldVal : 0;
    const next = Number.isFinite(nextRaw) ? Math.max(0, Math.floor(nextRaw)) : 0;
    const prev = Number.isFinite(prevRaw) ? Math.max(0, Math.floor(prevRaw)) : 0;

    if (lastExecutedLine.value !== next) {
      lastExecutedLine.value = next;
    }

    const visualizerReady = !!(gcodeVisualizer && gcodeVisualizer.lineNumberMap && gcodeVisualizer.lineNumberMap.size > 0);
    if (!visualizerReady) {
      if (next === 0) {
        markedLines.clear();
      }
      return;
    }

    // Activate execution mode when job starts running and line advances
    const jobStatus = props.jobLoaded?.status;
    if (jobStatus === 'running' && next > 0 && !gcodeVisualizer.executionActive && gcodeVisualizer.lineDistanceRange.size > 0) {
      gcodeVisualizer.setExecutionActive(true);
    }

    if (next <= 0) {
      if (prev > 0) {
        gcodeVisualizer.resetCompletedLines();
      }
      markedLines.clear();
      return;
    }

    if (next < prev) {
      gcodeVisualizer.resetCompletedLines();
      markedLines.clear();
      const batch: number[] = [];
      for (let i = 1; i <= next; i++) {
        if (!markedLines.has(i)) { batch.push(i); markedLines.add(i); }
      }
      gcodeVisualizer.markLinesCompleted(batch);
      return;
    }

    if (next > prev) {
      const start = Math.max(prev + 1, 1);
      const batch: number[] = [];
      for (let i = start; i <= next; i++) {
        if (!markedLines.has(i)) { batch.push(i); markedLines.add(i); }
      }
      gcodeVisualizer.markLinesCompleted(batch);
    }

    requestRender();
  },
  { immediate: true }
);

// Watch for selected lines changes from G-Code Preview
watch(() => [...appStore.selectedGCodeLines.value], (newLines) => {
  if (gcodeVisualizer) {
    gcodeVisualizer.highlightSelectedLines(newLines);
    requestRender();
  }
}, { deep: true });

// Watch for Start From Line requests from G-Code Preview (double-click on line number)
watch(() => appStore.startFromLineRequest.value, (lineNumber) => {
  if (lineNumber !== null && lineNumber > 0) {
    openStartFromLineDialog(lineNumber);
    appStore.clearStartFromLineRequest();
  }
});


</script>

<style scoped>
/* Loading Overlay */
.loading-overlay {
  position: absolute;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: rgba(0, 0, 0, 0.75);
  backdrop-filter: blur(4px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  /* Stay invisible for the first 200 ms. A rotate or mirror of a small
     file finishes inside that window, so the overlay never paints and
     the toolpath simply changes in place. Slow loads still get it. */
  animation: loading-overlay-in 120ms ease-out 200ms both;
}
@keyframes loading-overlay-in {
  from { opacity: 0; }
  to { opacity: 1; }
}

.loading-content {
  background: var(--color-surface);
  border-radius: 12px;
  padding: 24px 32px;
  min-width: 400px;
  box-shadow: 0 8px 32px rgba(0, 0, 0, 0.4);
}

.loading-content--error .loading-header {
  justify-content: center;
}

.loading-content--error .loading-message {
  font-size: 1.1rem;
}

.loading-content--error .loading-bar {
  width: 100% !important;
  background: rgba(239, 68, 68, 0.4);
}

.loading-actions {
  display: flex;
  justify-content: center;
  margin-top: 16px;
}

.loading-close-btn {
  background: var(--color-primary, #3b82f6);
  border: none;
  color: white;
  font-size: 0.875rem;
  cursor: pointer;
  padding: 8px 24px;
  border-radius: 6px;
  transition: all 0.15s ease;
}

.loading-close-btn:hover {
  background: var(--color-primary-hover, #2563eb);
}

.loading-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 12px;
}

.loading-message {
  font-size: 14px;
  color: var(--color-text-secondary);
  font-weight: 500;
}

.loading-percent {
  font-size: 32px;
  font-weight: bold;
  color: var(--color-primary);
  min-width: 80px;
  text-align: right;
}

.loading-bar-container {
  height: 24px;
  background: rgba(255, 255, 255, 0.1);
  border-radius: 12px;
  overflow: hidden;
  box-shadow: inset 0 2px 4px rgba(0, 0, 0, 0.3);
  border: 1px solid rgba(255, 255, 255, 0.2);
}

.loading-bar {
  height: 100%;
  background: linear-gradient(90deg, #3b82f6 0%, #60a5fa 100%);
  transition: width 0.3s ease;
  border-radius: 12px;
  box-shadow: 0 0 15px rgba(59, 130, 246, 0.7);
}

/* Disable control buttons when not homed */
.controls-disabled {
  opacity: 0.5;
  pointer-events: none;
}

.viewport {
  background: var(--color-surface);
  border-radius: var(--radius-medium);
  box-shadow: var(--shadow-elevated);
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0; /* Allows flex child to shrink below content size */
  width: 100%;
}

.floating-toolbar {
  position: absolute;
  z-index: 10;
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  background: transparent;
  border-radius: 8px;
  padding: 4px 8px;
  flex-wrap: wrap;
  gap: 8px;
  /* Toolbar bar itself is transparent to clicks so right-click on the empty
     space between button groups passes through to the canvas. Children
     re-enable pointer-events so the buttons stay clickable. */
  pointer-events: none;
}

.floating-toolbar > * {
  pointer-events: auto;
}

.floating-toolbar--top {
  /* View buttons left, Clear / Upload / Files right: flush with the same
     16 px side gap as the tool buttons, 12 px from the top. */
  top: 12px;
  left: 16px;
  right: 16px;
  padding: 0;
}

.floating-toolbar--right {
  position: absolute;
  left: 16px;
  padding: 0;
  top: 50%;
  transform: translateY(-50%);
  display: flex;
  flex-direction: column;
  gap: 8px;
  pointer-events: auto;
}

/* Override Controls - bottom center above control buttons */
.override-controls {
  position: absolute;
  bottom: 78px;
  left: 50%;
  transform: translateX(-50%);
  z-index: 10;
  display: flex;
  flex-direction: row;
  gap: 12px;
  pointer-events: auto;
  width: max-content;
}

.override-panel {
  /* Slightly more opaque instead of backdrop-filter: a blur over the live
     WebGL canvas re-samples the canvas on every 3D frame. */
  background: var(--color-surface-muted-overlay);
  border-radius: var(--radius-small);
  padding: 8px 16px 16px;
  /* Fixed, not min-: the spindle panel swaps between three different sets
     of cells and .override-controls is a centred max-content row, so a
     content-sized panel would let a longer label resize this card AND
     shift the Feedrate card beside it. box-sizing is border-box globally,
     so this includes the padding: 250 - 32 = 218 inner. */
  width: 250px;
}

.override-row {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 8px;
  margin-bottom: 6px;
}

.override-label {
  font-size: 1.05rem;
  font-weight: 600;
  color: var(--color-text-primary);
  white-space: nowrap;
  margin-top: 1px;
}

.override-value {
  font-size: 0.95rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.override-value-stack {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
  gap: 2px;
}

.override-stepper {
  position: relative;   /* anchors .spindle-run__presets */
  display: flex;
  align-items: stretch;
  gap: 8px;
}

.override-step,
.override-current {
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  background: var(--color-surface-overlay);
  color: var(--color-text-primary);
  font-weight: 600;
  cursor: pointer;
  touch-action: manipulation;
  user-select: none;
  -webkit-user-select: none;
  transition: background 0.12s ease, border-color 0.12s ease, transform 0.08s ease;
}

.override-step {
  width: 52px;
  height: 48px;
  font-size: 1.6rem;
  line-height: 1;
}

.override-current {
  flex: 1;
  height: 48px;
  font-size: 1.35rem;
  color: var(--color-accent);
  font-variant-numeric: tabular-nums;
}

/* Spindle run cells. Each reuses .override-step or .override-current, so
   the card keeps exactly the Feedrate card's geometry in every state. */
.spindle-run__dir {
  position: relative;
  overflow: hidden;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 1px;
  font-size: 0.6rem;
  font-weight: 700;
  letter-spacing: 0.04em;
  color: var(--color-accent);
}

.spindle-run__dir .spindle-run__icon { width: 26px; height: 26px; position: relative; }
.spindle-run__dir > span:not(.spindle-run__hold-fill) { position: relative; }
.spindle-run__icon-text {
  font-size: 6.5px;
  font-weight: 800;
  fill: currentColor;
  stroke: none;
  text-anchor: middle;
  dominant-baseline: central;
  letter-spacing: 0;
}
.spindle-run__hold-fill {
  position: absolute;
  left: 0;
  top: 0;
  bottom: 0;
  background: color-mix(in srgb, var(--color-accent) 30%, transparent);
  pointer-events: none;
}
.spindle-run__dir:disabled { opacity: 0.5; cursor: not-allowed; }
.spindle-run__icon { flex-shrink: 0; }

.spindle-run__value { position: relative; }
.spindle-run__value.is-open {
  border-color: var(--color-accent);
  background: color-mix(in srgb, var(--color-accent) 12%, var(--color-surface-overlay));
}

.spindle-run__stop {
  background: linear-gradient(135deg, color-mix(in srgb, #ff6b6b max(var(--overlay-alpha), 90%), transparent), color-mix(in srgb, #ff6b6b calc(max(var(--overlay-alpha), 90%) * 0.85), transparent));
  border-color: transparent;
  color: #fff !important;
  font-size: 1.05rem;
  letter-spacing: 0.02em;
}

.spindle-run__stop:hover:not(:disabled) { filter: brightness(1.08); }

/* Preset speeds: a two-column card so even a 24000-rpm machine shows the
   whole list without scrolling. */
.spindle-run__presets {
  position: absolute;
  bottom: calc(100% + 10px);
  left: 50%;
  transform: translateX(-50%);
  display: grid;
  grid-template-columns: repeat(2, minmax(84px, 1fr));
  gap: 4px;
  padding: 6px;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-medium);
  box-shadow: var(--shadow-elevated);
  z-index: 20;
}

.spindle-run__presets::after {
  content: '';
  position: absolute;
  top: 100%;
  left: 50%;
  transform: translateX(-50%);
  border: 7px solid transparent;
  border-top-color: var(--color-border);
}

.spindle-run__preset {
  min-height: 44px;
  padding: 0 12px;
  border: 1px solid transparent;
  border-radius: var(--radius-small);
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  font-size: 1rem;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  cursor: pointer;
  touch-action: manipulation;
  transition: background 0.12s ease, color 0.12s ease;
}

.spindle-run__preset:hover { border-color: var(--color-accent); }
.spindle-run__preset.is-current { background: var(--gradient-accent); color: #fff; }

.override-current.is-default {
  color: var(--color-text-primary);
}

.override-step:active:not(:disabled),
.override-current:active {
  transform: scale(0.96);
  border-color: var(--color-accent);
}

.override-step:disabled {
  opacity: 0.4;
  cursor: default;
}

.tools-legend {
  margin-top: 6px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  align-items: flex-end;
}

.tools-legend--bottom {
  position: absolute;
  right: 16px;
  top: 48%;
  transform: translateY(-50%);
  pointer-events: none; /* display-only to avoid blocking controls */
}

.tools-scrollable {
  display: flex;
  flex-direction: column;
  gap: 10px;
  align-items: flex-end;
  max-height: 422px; /* 8 buttons × 44px + 7 gaps × 10px = 352px + 70px */
  overflow-y: auto;
  overflow-x: visible;
  align-self: flex-end;
  scrollbar-width: none; /* Firefox */
  -ms-overflow-style: none; /* IE and Edge */
  pointer-events: auto; /* Catch pointer events in gap areas */
  cursor: pointer; /* Show pointer cursor */
}

/* Hide scrollbar for Chrome, Safari and Opera */
.tools-scrollable::-webkit-scrollbar {
  display: none;
}

.tools-scroll-btn {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 122px;
  height: 32px;
  background: var(--color-surface-muted-overlay);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  cursor: pointer;
  pointer-events: auto;
  transition: background 0.15s ease, transform 0.1s ease;
  flex-shrink: 0;
}

.tools-scroll-btn:hover {
  background: var(--color-surface);
}

.tools-scroll-btn:active {
  transform: scale(0.95);
}

.tools-scroll-btn svg {
  opacity: 0.7;
}

.tools-legend__item {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  background: var(--color-surface-muted-overlay);
  padding: 10px 20px;
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  transition: background 0.15s ease, transform 0.15s ease, box-shadow 0.15s ease, min-width 0.3s ease, max-width 0.3s ease;
  box-shadow: inset 0 0 0 1px var(--color-border);
  overflow: hidden;
  cursor: pointer;
  user-select: none;
  pointer-events: auto;
  width: 122px;
  min-width: 122px;
  max-width: 122px;
  min-height: 44px;
  flex-shrink: 0;
  white-space: nowrap;
}

/* TLO-stored indicator — small accent dot in the top-right corner of a
   slot button. Signals that the assigned tool has a stored TLO in the
   library, so a probe on the next M6 can be skipped (library strategy)
   or the value can be used as a reference. */
.tools-legend__tlo-dot {
  position: absolute;
  top: 5px;
  right: 5px;
  width: 8px;
  height: 8px;
  border-radius: 999px;
  background: var(--color-accent);
  box-shadow: 0 0 6px color-mix(in srgb, var(--color-accent) 60%, transparent);
  pointer-events: none;
  z-index: 2;
}
.tools-legend__item.active .tools-legend__tlo-dot {
  background: #fff;
  box-shadow: 0 0 6px rgba(255, 255, 255, 0.7);
}

.tools-legend__item.active {
  opacity: 1;
  background: var(--color-accent-overlay);
  color: #fff;
  transform: none;
  cursor: default;
}

/* Disabled items (e.g. TLS with no tool loaded) dim through colour, not
   opacity, so the button stays opaque over the visualizer. */
/* An empty slot whose number belongs to a library tool kept elsewhere: it has
   nothing to load, so it reads clearly as unavailable, not just busy. */
.tools-legend__item--no-command {
  opacity: 0.4;
}

.tools-legend__item.disabled {
  color: var(--color-text-muted, var(--color-text-secondary));
  background: color-mix(in srgb, var(--color-surface-muted) 70%, var(--color-surface));
  box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--color-border) 60%, transparent);
  cursor: not-allowed;
  pointer-events: none;
}

/* The loaded tool keeps its highlight while the buttons are locked (a tool
   change, a job): the new tool shows the moment it is picked up, not only
   once the change finishes. Without this the disabled grey above, declared
   later with the same specificity, hid it until after the TLS. */
.tools-legend__item.active.disabled {
  background: var(--color-accent);
  color: #fff;
  box-shadow: none;
}

.tools-legend__item.disabled .tools-legend__label {
  color: var(--color-text-muted, var(--color-text-secondary));
}

.tools-legend__item.disabled .tools-legend__dot,
.tools-legend__item.disabled .dot {
  filter: grayscale(1);
  opacity: 0.5;
}

.tools-legend__item .long-press-indicator {
  position: absolute;
  left: 0;
  top: 0;
  height: 100%;
  background: var(--color-accent);
  opacity: 0.22;
  pointer-events: none;
  transition: width 0.05s linear;
}

.tools-legend__item:active .long-press-indicator {
  background: rgba(255, 255, 255, 0.35);
  opacity: 1;
}

/* Current-tool slot has a solid accent background, so an accent-colored
   fill (or even a 35% white fill via :active pseudo) reads as almost
   nothing — the progress sweep vanishes. Force a high-contrast white
   fill on the active slot regardless of press state so the long-press
   indicator stays visible during the whole gesture. */
.tools-legend__item.active .long-press-indicator {
  background: rgba(255, 255, 255, 0.55);
  opacity: 1;
}

.tools-legend__item.long-press-triggered:not(.active) {
  background: var(--color-surface-muted) !important;
  color: var(--color-text-primary) !important;
  transform: none !important;
  /* Keep the tool segment color border - don't override it */
}

@keyframes blink-border-tool {
  0%, 100% { box-shadow: inset 0 0 0 2px #ff6b6b; }
  50% { box-shadow: inset 0 0 0 1px var(--color-border); }
}

.tools-legend__item.blink-border {
  animation: blink-border-tool 0.4s ease-in-out;
}




/* TLS attention pulse (tool loaded but not measured). Same treatment as
   the Home button: a solid off-red fill that stays opaque, with a dark
   overlay breathing on top through opacity — the compositor animates
   that without repainting, and nothing behind the button shows through.
   Off-red rather than the accent so it reads as "needs attention". */
.tools-legend__item.glow {
  position: relative;
  overflow: hidden;
  background: #d9534f;
  border-color: #d9534f;
  color: white;
}

.tools-legend__item.glow .tools-legend__label {
  position: relative;
  z-index: 1;
  color: white;
}

.tools-legend__item.glow::after {
  content: '';
  position: absolute;
  inset: 0;
  border-radius: inherit;
  pointer-events: none;
  background: rgba(20, 20, 30, 0.55);
  animation: attention-breathe 1.4s ease-in-out infinite;
  will-change: opacity;
}

@keyframes attention-breathe {
  0%, 100% { opacity: 0; }
  50% { opacity: 1; }
}

.tools-legend__label {
  min-width: 32px;
  text-align: center;
  font-size: 1.2rem;
  font-weight: 500;
  text-transform: uppercase;
}

/* "Tool 15" in the button, the pocket as a pill on its left edge: the word
   small on top, the pocket number big underneath ("SLOT" / "1"), in the
   same 122x44 button. Probe / Manual pills carry a single small word. */
.tools-legend__item:has(.tools-legend__pill) {
  padding-left: 46px;
  padding-right: 6px;
}
.tools-legend__pill {
  position: absolute;
  left: 0;
  top: 0;
  bottom: 0;
  width: 40px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 1px;
  line-height: 1;
  text-transform: uppercase;
  white-space: nowrap;
  background: color-mix(in srgb, var(--color-text-primary) 10%, transparent);
  color: var(--color-text-secondary);
  z-index: 1;
}
.tools-legend__pill-word {
  font-size: 0.6rem;
  font-weight: 700;
  letter-spacing: 0.04em;
}
.tools-legend__pill-num {
  font-size: 1.2rem;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}
/* A pocket with no tool assigned: quiet, so the loaded pockets stand out. */
.tools-legend__id--empty {
  font-size: 0.85rem;
  font-weight: 500;
  font-style: italic;
  color: var(--color-text-secondary);
  opacity: 0.7;
}

/* Probe: the probe button's icon, small, over the word. */
.tools-legend__item--unknown {
  outline: 2px dashed var(--color-warning, #f59e0b);
  outline-offset: -2px;
}

.tools-legend__pill-icon {
  width: 18px;
  height: 18px;
}

/* Manual: the word runs up the pill, bottom to top. */
.tools-legend__pill--word {
  writing-mode: vertical-rl;
  transform: rotate(180deg);
  font-size: 0.66rem;
  font-weight: 700;
  letter-spacing: 0.06em;
}
.tools-legend__item.active .tools-legend__pill {
  background: rgba(255, 255, 255, 0.22);
  color: #fff;
}
.tools-legend__id {
  position: relative;
  z-index: 1;
  font-size: 1.02rem;
  font-weight: 600;
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}

.tools-legend__item.manual-tool,
.tools-legend__item.tls-tool,
.tools-legend__item.probe-tool {
  width: auto;
  min-width: 122px;
  justify-content: center;
}

.tools-legend__item.manual-tool .tools-legend__label,
.tools-legend__item.tls-tool .tools-legend__label,
.tools-legend__item.probe-tool .tools-legend__label {
  text-align: center;
  flex: none;
}

.tools-legend__item.manual-tool .tools-legend__label {
  font-size: 1rem;
}

.tools-legend__icon {
  display: block;
  width: 40px;
  height: 16px;
}

.tools-legend__icon .bit-body {
  fill: currentColor;
  opacity: 0.3;
}

.tools-legend__icon .bit-shank {
  fill: currentColor;
  opacity: 0.6;
}

.tools-legend__item.active .bit-body {
  opacity: 0.5;
}

.tools-legend__item.active .bit-shank {
  opacity: 0.8;
}

.manual-tool-indicator {
  display: flex;
  gap: 3px;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 16px;
}

.manual-tool-indicator .bar {
  width: 3px;
  height: 12px;
  background: currentColor;
  opacity: 0.4;
  border-radius: 1px;
}

.tools-legend__item.active .manual-tool-indicator .bar {
  opacity: 0.7;
}

.tls-tool-indicator {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 16px;
}

.tls-tool-indicator svg {
  width: 20px;
  height: 20px;
  opacity: 0.4;
}

.tools-legend__item.active .tls-tool-indicator svg {
  opacity: 0.7;
}

.floating-toolbar.floating-toolbar--bottom {
  bottom: 16px;
  left: 16px;
  flex-direction: column;
  align-items: flex-start;
  justify-content: flex-start;
}

.file-controls {
  display: flex;
  gap: var(--gap-xs);
}

.load-button, .clear-button, .toggle-button {
  border: none;
  border-radius: var(--radius-small);
  /* Touch height, same as the view buttons (was ~38 px). */
  min-height: 50px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0 8px;
  cursor: pointer;
  font-size: 16px;
  font-weight: 500;
  background: var(--color-accent);
  color: white;
  width: 70px;
}

.load-button:disabled, .clear-button:disabled, .toggle-button:disabled {
  opacity: 0.4;
  cursor: not-allowed;
  filter: grayscale(50%);
}

.clear-button {
  background: var(--color-surface-muted-overlay);
  color: var(--color-text-primary);
}

.upload-button {
  background: var(--color-surface-muted-overlay);
  color: var(--color-text-primary);
}

.folder-button {
  background: var(--color-surface-muted-overlay);
  color: var(--color-text-primary);
}

.toggle-button {
  background: #6c757d;
}

.load-button:hover:not(:disabled), .clear-button:hover:not(:disabled), .toggle-button:hover:not(:disabled) {
  opacity: 0.8;
}

h2 {
  margin: 0;
}

.view-buttons {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 16px;
}

.preset-buttons {
  display: flex;
  gap: var(--gap-xs);
}

.toggle-group {
  display: flex;
  flex-direction: column;
  gap: 4px;
  /* The switch itself sits 16 px from the visualizer's edge, like the tool
     buttons on the right: cancel the rows' own 10 px padding (the row stays
     the touch / hover area). The lower-left I/O switches line up with these. */
  margin-left: -10px;
}

.legend-group {
  display: flex;
  flex-direction: column;
  gap: 4px;
  width: 100%;
  max-width: 220px;
  margin-top: -8px;
  /* Colour dots 16 px from the edge, like the switches: cancel the items'
     12 px padding (the item stays the touch / hover area). */
  margin-left: -12px;
}

.view-button {
  border: none;
  border-radius: var(--radius-small);
  /* Touch height, same as Clear / Upload / Files (was ~40 px). */
  min-height: 50px;
  padding: 0 16px;
  cursor: pointer;
  background: var(--color-surface-muted-overlay);
  color: var(--color-text-secondary);
  font-size: 16px;
  font-weight: 500;
  /* Holding resets the view: no text selection or touch callout */
  user-select: none;
  -webkit-user-select: none;
  -webkit-touch-callout: none;
}

.view-button.active {
  background: var(--gradient-accent-overlay);
  color: #fff;
}

.spindle-toggle {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  background: transparent;
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  cursor: pointer;
  transition: all 0.15s ease;
  user-select: none;
  font-size: 16px;
  font-weight: 500;
}

.spindle-toggle:hover {
  background: rgba(255, 255, 255, 0.1);
}

/* Hold-to-activate aux slider — see Pro edition mirror for details.
   Accent-color fill sweeps across the whole row (slider + label). */
.spindle-toggle--hold {
  position: relative;
  overflow: hidden;
  border-radius: var(--radius-small);
  cursor: pointer;
}
.spindle-toggle--hold .aux-hold-fill {
  position: absolute;
  left: 0;
  top: 0;
  height: 100%;
  width: 0%;
  background: var(--color-accent);
  opacity: 0.22;
  pointer-events: none;
  border-radius: var(--radius-small);
  transition: width 40ms linear;
  z-index: 0;
}
.spindle-toggle--hold > .switch,
.spindle-toggle--hold > .spindle-toggle-name {
  position: relative;
  z-index: 1;
}
.switch--hold { cursor: pointer; }
.switch--hold.is-on .slider { background-color: var(--color-accent-overlay); }
.switch--hold.is-on .slider::before { transform: translateX(calc(var(--switch-width) - var(--switch-height))); }
.switch--hold.is-disabled { opacity: 0.5; cursor: not-allowed; }
/* Hold and Quick badges stack, so they take one badge's width. */
.aux-badges {
  display: inline-flex;
  flex-direction: column;
  align-items: stretch;
  gap: 2px;
  margin-left: 4px;
  vertical-align: middle;
}
.aux-badges .hold-sup {
  margin-left: 0;
  vertical-align: baseline;
  text-align: center;
}

.hold-sup {
  font-size: 8px;
  font-weight: 700;
  letter-spacing: 0.05em;
  text-transform: uppercase;
  color: var(--color-accent);
  vertical-align: super;
  margin-left: 3px;
  padding: 1px 4px;
  border-radius: 3px;
  background: color-mix(in srgb, var(--color-accent) 15%, transparent);
  line-height: 1;
}

.switch {
  /* Sized for touch (was 40 x 22). The knob and its travel follow these. */
  --switch-width: 50px;
  --switch-height: 28px;
  --switch-knob: 22px;
  position: relative;
  display: inline-block;
  width: var(--switch-width);
  height: var(--switch-height);
  flex-shrink: 0;
}

.switch input {
  opacity: 0;
  width: 0;
  height: 0;
}

.slider {
  position: absolute;
  cursor: pointer;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background-color: color-mix(in srgb, #ccc var(--overlay-alpha), transparent);
  transition: 0.3s;
  border-radius: var(--switch-height);
  box-shadow: inset 0 0 0 1px rgba(0, 0, 0, 0.3);
}

.slider:before {
  position: absolute;
  content: "";
  height: var(--switch-knob);
  width: var(--switch-knob);
  left: 3px;
  bottom: 3px;
  background-color: white;
  transition: 0.3s;
  border-radius: 50%;
}

input:checked + .slider {
  background-color: var(--color-accent-overlay);
}

input:checked + .slider:before {
  transform: translateX(calc(var(--switch-width) - var(--switch-height)));
}

/* Disabled state for switch */
.switch input:disabled + .slider {
  opacity: 0.5;
  cursor: not-allowed;
}

.viewport__canvas {
  flex: 1;
  position: relative;
  border-radius: var(--radius-medium);
  border: 1px solid var(--color-border);
  background: repeating-linear-gradient(
    45deg,
    rgba(26, 188, 156, 0.05),
    rgba(26, 188, 156, 0.05) 20px,
    transparent 20px,
    transparent 40px
  );
  overflow: hidden; /* Ensures canvas corners are clipped to container */
  isolation: isolate; /* Creates a new stacking context */
  min-height: 0; /* Allows flex child to shrink below content size */
  height: 100%;
  width: 100%;
}

.viewport__canvas canvas {
  border-radius: var(--radius-medium);
  width: 100% !important;
  height: 100% !important;
}


.legend-item {
  display: flex;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  background: transparent;
  padding: 8px 12px;
  border-radius: var(--radius-small);
  font-size: 16px;
  font-weight: 500;
  color: var(--color-text-primary);
  cursor: pointer;
  transition: all 0.15s ease;
  user-select: none;
  width: 100%;
}

.legend-label {
  flex: 1 1 auto;
  text-align: left;
  font-size: 16px;
}

.legend-item .dot {
  flex-shrink: 0;
}

.legend-item:hover {
  background: rgba(255, 255, 255, 0.1);
  transform: translateY(-1px);
}

.legend-item--disabled {
  opacity: 0.5;
}

/* Coolant controls - lower left */
.coolant-controls {
  position: absolute;
  bottom: 16px;
  left: 6px;   /* + the rows' 10 px padding = switch 16 px from the edge */
  /* No panel behind the switches: they sit on the view like the
     Spindle View / Auto-Fit toggles at the top left. */
  background: transparent;
  padding: 0;
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  z-index: 10;
  display: flex;
  flex-direction: column;
  gap: 4px;   /* same as Spindle View / Auto-Fit */
}

/* Tool indicator - lower right */
.tool-indicator {
  position: absolute;
  bottom: 16px;
  right: 16px;
  background: rgba(26, 188, 156, 0.2); /* accent tint */
  padding: 8px 16px;
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  z-index: 10;
  pointer-events: none;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
  box-shadow: inset 0 0 0 2px var(--color-accent);
}

.tool-label {
  font-size: 0.75rem;
  opacity: 0.7;
}

.tool-value {
  font-size: 1.25rem;
  font-weight: 600;
  color: var(--color-accent);
}

.legend-item--disabled:hover {
  background: rgba(255, 255, 255, 0.05);
}

.dot {
  width: 22px;
  height: 14px;
  border-radius: 7px;
  display: inline-block;
  transition: all 0.15s ease;
}

.dot--disabled {
  opacity: 0.3;
  filter: grayscale(100%);
}

.dot--rapid {
  background: #00ff66; /* match visualizer rapid (dark theme) */
}

.dot--cutting {
  background: #3e85c7;
}

.dot--spindle {
  background: #9ea3aa;
}

.dot--extents {
  background: #e0a040;
}

/* Light theme: use high-contrast rapid color */
body.theme-light .dot--rapid {
  background: #E67E22;
}

@media (max-width: 1279px) and (orientation: portrait) {
  .viewport {
    height: 50vh;
    min-height: 300px;
    max-height: 50vh;
  }
}

@media (max-width: 959px) {
  .viewport__legend {
    flex-wrap: wrap;
  }
}

@media (max-width: 959px) and (orientation: portrait) {
  .viewport {
    height: 50vh;
    min-height: 280px;
    max-height: 50vh;
  }
}

/* Alarm message warning */
/* Visualizer-scoped dialog: a panel centred in the visualizer card only
   (the card underneath stays visible and interactive). Same anatomy as the app's gate dialogs (centred
   title, icon badge beside the text, centred actions) so alarms read as
   part of the same family, without the old glowing red border. */
.visualizer-dialog {
  position: absolute;
  inset: 0;
  /* Above every banner and popup in the card (highest is 20) so nothing
     can cover the Unlock button; only the file-loading overlay sits higher. */
  z-index: 30;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
  pointer-events: none;
}

.visualizer-dialog__panel {
  pointer-events: auto;
  display: flex;
  flex-direction: column;
  gap: var(--gap-md, 16px);
  width: min(460px, 100%);
  padding: var(--gap-lg, 24px);
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-medium);
  box-shadow: var(--shadow-elevated, 0 20px 40px rgba(0, 0, 0, 0.35));
  color: var(--color-text-primary);
}

.visualizer-dialog__title {
  margin: 0;
  font-size: 1.25rem;
  font-weight: 600;
  line-height: 1.25;
  text-align: center;
  color: var(--color-text-primary);
}

.visualizer-dialog__content {
  display: flex;
  align-items: center;
  gap: 18px;
}

.visualizer-dialog__icon {
  flex: 0 0 auto;
  width: 64px;
  height: 64px;
  border-radius: 18px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(255, 107, 107, 0.16);
  color: #ff6b6b;
}
.visualizer-dialog__icon svg { width: 34px; height: 34px; }

.visualizer-dialog__text {
  flex: 1 1 auto;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.visualizer-dialog__message {
  margin: 0;
  color: var(--color-text-primary);
  font-size: 0.95rem;
  line-height: 1.5;
}

.visualizer-dialog__detail {
  margin: 0;
  color: var(--color-text-muted, var(--color-text-secondary));
  font-size: 0.8rem;
  line-height: 1.45;
}

.visualizer-dialog__code {
  display: inline-block;
  margin-right: 6px;
  padding: 1px 6px;
  border-radius: 4px;
  background: rgba(255, 107, 107, 0.16);
  color: #ff6b6b;
  font-size: 0.7rem;
  font-weight: 600;
  letter-spacing: 0.02em;
  vertical-align: 1px;
}

.visualizer-dialog__blocked {
  margin: -4px 0 0;
  padding: 10px 12px;
  border-radius: var(--radius-small);
  background: rgba(255, 107, 107, 0.12);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  line-height: 1.45;
}

.visualizer-dialog__actions {
  display: flex;
  justify-content: center;
  gap: var(--gap-sm, 10px);
  margin-top: var(--gap-sm, 8px);
}

.alarm-unlock-btn {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 140px;
  justify-content: center;
  background: linear-gradient(135deg, #ff6b6b, rgba(255, 107, 107, 0.8));
  color: white;
  border: none;
  border-radius: var(--radius-small);
  padding: 12px 24px;
  font-size: 0.95rem;
  font-weight: 500;
  cursor: pointer;
  transition: transform 0.15s ease, box-shadow 0.15s ease;
}

.alarm-unlock-btn:disabled,
.alarm-unlock-btn.unlocking {
  cursor: default;
  background: color-mix(in srgb, #ff6b6b 55%, var(--color-surface));
  transform: none;
  box-shadow: none;
}

.alarm-unlock-btn__spinner {
  width: 14px;
  height: 14px;
  border-radius: 50%;
  border: 2px solid rgba(255, 255, 255, 0.35);
  border-top-color: white;
  animation: alarm-unlock-spin 0.8s linear infinite;
}

@keyframes alarm-unlock-spin {
  to { transform: rotate(360deg); }
}

.alarm-unlock-btn:not(:disabled):hover {
  transform: translateY(-1px);
  box-shadow: 0 4px 8px rgba(255, 107, 107, 0.3);
}

.alarm-unlock-btn:active {
  transform: translateY(0);
}

/* Out of bounds warning */
.out-of-bounds-warning {
  position: absolute;
  bottom: 186px;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  align-items: center;
  gap: 10px;
  max-width: min(520px, calc(100% - 48px));
  overflow: hidden;
  background: #d9534f;
  border: 1px solid #d9534f;
  color: white;
  padding: 10px 16px;
  border-radius: var(--radius-medium);
  font-size: 0.9rem;
  font-weight: 500;
  line-height: 1.4;
  box-shadow: var(--shadow-elevated, 0 12px 28px rgba(0, 0, 0, 0.35));
  z-index: 11;
  /* Slide up on appear, then a gentle nudge every few seconds so the eye
     keeps returning to it. Transform/opacity only: cheap on the
     compositor, never a box-shadow or filter keyframe over the canvas. */
  animation:
    oob-enter 0.35s cubic-bezier(0.2, 0.8, 0.2, 1) both,
    oob-nudge 3s ease-in-out 0.6s infinite;
  will-change: transform;
}
.out-of-bounds-warning > span { position: relative; z-index: 1; }
/* Whole card breathes: opaque red base with a dark overlay whose opacity
   swings (same trick as the TLS / Home pulses, no transparency). */
.out-of-bounds-warning::after {
  content: '';
  position: absolute;
  inset: 0;
  border-radius: inherit;
  pointer-events: none;
  background: rgba(20, 20, 30, 0.45);
  animation: attention-breathe 1.4s ease-in-out infinite;
  will-change: opacity;
}

.out-of-bounds-warning__icon {
  flex: 0 0 auto;
  position: relative;
  overflow: hidden;
  width: 32px;
  height: 32px;
  border-radius: 9px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: white;
  color: #d9534f;
}
.out-of-bounds-warning__icon svg { width: 18px; height: 18px; }

/* The out-of-bounds card, in blue: same slot, entrance, nudge and breathing
   overlay, so it reads as "something is happening, look here". */
.zero-keep-step {
  position: absolute;
  bottom: 186px;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  align-items: center;
  gap: 10px;
  max-width: min(520px, calc(100% - 48px));
  overflow: hidden;
  background: #2f6fed;
  border: 1px solid #2f6fed;
  color: white;
  padding: 10px 16px;
  border-radius: var(--radius-medium);
  font-size: 0.9rem;
  font-weight: 500;
  line-height: 1.4;
  box-shadow: var(--shadow-elevated, 0 12px 28px rgba(0, 0, 0, 0.35));
  z-index: 12;
  animation:
    oob-enter 0.35s cubic-bezier(0.2, 0.8, 0.2, 1) both,
    oob-nudge 3s ease-in-out 0.6s infinite;
  will-change: transform;
}
.zero-keep-step--raised { bottom: 256px; }
.zero-keep-step > span { position: relative; z-index: 1; }
.zero-keep-step::after {
  content: '';
  position: absolute;
  inset: 0;
  border-radius: inherit;
  pointer-events: none;
  background: rgba(20, 20, 30, 0.35);
  animation: attention-breathe 1.4s ease-in-out infinite;
  will-change: opacity;
}
.zero-keep-step__icon {
  flex: 0 0 auto;
  position: relative;
  width: 32px;
  height: 32px;
  border-radius: 9px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: white;
  color: #2f6fed;
}
.zero-keep-step__icon svg { width: 18px; height: 18px; }
.zero-keep-step--accessory { background: #7c4dff; border-color: #7c4dff; }
.zero-keep-step--accessory .zero-keep-step__icon { color: #7c4dff; }

/* Same card as the measuring banner (.zero-keep-step): solid blue, white icon
   tile, slide-in and the periodic nudge. Orange for the one case the Z0 can't
   be carried over. Raised above the out-of-bounds card when both show. */
.maint-notice {
  position: absolute;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  align-items: center;
  gap: 10px;
  max-width: min(560px, calc(100% - 48px));
  background: #ef4444;
  border: 1px solid #ef4444;
  color: white;
  padding: 10px 16px;
  border-radius: var(--radius-medium);
  font: inherit;
  font-size: 0.9rem;
  font-weight: 500;
  line-height: 1.4;
  text-align: left;
  cursor: pointer;
  box-shadow: var(--shadow-elevated, 0 12px 28px rgba(0, 0, 0, 0.35));
  z-index: 11;
  animation: oob-enter 0.35s cubic-bezier(0.2, 0.8, 0.2, 1) both;
}
.maint-notice--static { cursor: default; }
.maint-notice__icon {
  flex: 0 0 auto;
  width: 32px;
  height: 32px;
  border-radius: 9px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: white;
  color: #ef4444;
}
.maint-notice__icon svg { width: 18px; height: 18px; }
.maint-notice__text { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

.tlr-zero-notice {
  position: absolute;
  bottom: 186px;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  align-items: center;
  gap: 10px;
  max-width: min(560px, calc(100% - 48px));
  overflow: hidden;
  background: #2f6fed;
  border: 1px solid #2f6fed;
  color: white;
  padding: 10px 16px;
  border-radius: var(--radius-medium);
  font-size: 0.9rem;
  font-weight: 500;
  line-height: 1.4;
  box-shadow: var(--shadow-elevated, 0 12px 28px rgba(0, 0, 0, 0.35));
  z-index: 11;
  animation:
    oob-enter 0.35s cubic-bezier(0.2, 0.8, 0.2, 1) both,
    oob-nudge 3s ease-in-out 0.6s infinite;
  will-change: transform;
}
.tlr-zero-notice > span { position: relative; z-index: 1; }
.tlr-zero-notice--raised { bottom: 256px; }
.tlr-zero-notice--problem { background: #e08a1e; border-color: #e08a1e; }
.tlr-zero-notice__icon {
  flex: 0 0 auto;
  position: relative;
  width: 32px;
  height: 32px;
  border-radius: 9px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: white;
  color: #2f6fed;
}
.tlr-zero-notice--problem .tlr-zero-notice__icon { color: #e08a1e; }
.tlr-zero-notice__icon svg { width: 18px; height: 18px; }

@keyframes oob-enter {
  from { opacity: 0; transform: translate(-50%, 12px); }
  to   { opacity: 1; transform: translate(-50%, 0); }
}

@keyframes oob-nudge {
  0%, 84%, 100% { transform: translate(-50%, 0); }
  88% { transform: translate(-50%, -6px); }
  92% { transform: translate(-50%, 0); }
  96% { transform: translate(-50%, -3px); }
}

@keyframes warningPulse {
  0%, 50%, 100% {
    border-color: #dc3545;
    box-shadow: 0 4px 12px rgba(0, 0, 0, 0.3), 0 0 20px rgba(220, 53, 69, 0.6);
  }
  25%, 75% {
    border-color: #dc3545;
    box-shadow: 0 4px 12px rgba(0, 0, 0, 0.3), 0 0 30px rgba(220, 53, 69, 0.9);
  }
}

.warning-icon {
  flex-shrink: 0;
}

/* Progress bar container - top center */
.progress-bar-container {
  position: absolute;
  left: 50%;
  transform: translateX(-50%);
  z-index: 15;
  pointer-events: auto;
}

.progress-bar-container--top {
  top: 12px;   /* level with the top buttons */
  width: min(380px, calc(100% - 400px));
}

/* Control buttons */
.control-buttons {
  position: absolute;
  bottom: 12px;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  gap: 12px;
  z-index: 10;
}

.control-btn {
  --btn-color: var(--color-accent);
  --btn-fade: 0.8;
  --btn-color-end: var(--btn-color);
  --btn-alpha: var(--overlay-alpha);
  background: linear-gradient(135deg,
    color-mix(in srgb, var(--btn-color) var(--btn-alpha), transparent),
    color-mix(in srgb, var(--btn-color-end) calc(var(--btn-alpha) * var(--btn-fade)), transparent));
  border: none;
  border-radius: var(--radius-medium);
  padding: 18px 22px;
  font-size: 1rem;
  font-weight: 500;
  cursor: pointer;
  transition: transform 0.15s ease, box-shadow 0.15s ease, background 0.15s ease;
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 110px;
  justify-content: center;
  white-space: nowrap;
}

.control-btn:hover {
  transform: translateY(-1px);
}

.control-btn:active {
  transform: translateY(0);
}

.control-btn--primary {
  --btn-color-end: var(--color-gradient);
  --btn-fade: 1;
  color: white;
  box-shadow: 0 4px 12px -4px rgba(26, 188, 156, 0.5);
}

.control-btn--primary:hover {
  box-shadow: 0 6px 16px -6px rgba(26, 188, 156, 0.6);
}

.control-btn--secondary {
  --btn-color: var(--color-surface-muted);
  --btn-fade: 1;
  color: var(--color-text-primary);
  box-shadow: 0 2px 8px -2px rgba(0, 0, 0, 0.1);
}

.control-btn--secondary:hover {
  --btn-color: var(--color-surface);
  box-shadow: 0 4px 12px -4px rgba(0, 0, 0, 0.15);
}

.control-btn--danger {
  --btn-color: #ff6b6b;
  --btn-alpha: max(var(--overlay-alpha), 90%);
  color: white;
  box-shadow: 0 4px 12px -4px rgba(255, 107, 107, 0.5);
}

.control-btn--danger:hover {
  box-shadow: 0 6px 16px -6px rgba(255, 107, 107, 0.6);
}

.control-btn--start-from-line {
  --btn-color: #8b5cf6;
  color: white;
  box-shadow: 0 4px 12px -4px rgba(139, 92, 246, 0.5);
}

.control-btn--start-from-line:hover {
  box-shadow: 0 6px 16px -6px rgba(139, 92, 246, 0.6);
}

.control-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
  transform: none !important;
}

.btn-icon {
  width: 16px;
  height: 16px;
  display: inline-block;
  vertical-align: middle;
  fill: currentColor;
}

/* Probe button - bottom right */
.probe-button {
  position: absolute;
  bottom: 16px;
  right: 16px;
  width: 80px;
  height: 80px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 0;
  padding: 0;
  background: var(--gradient-accent-overlay);
  color: #fff;
  border: none;
  border-radius: var(--radius-small);
  box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.18),
    0 4px 14px -4px color-mix(in srgb, var(--color-accent) 55%, transparent);
  cursor: pointer;
  transition: filter 0.15s ease, box-shadow 0.15s ease, transform 0.15s ease;
  z-index: 10;
}

.probe-button:hover {
  filter: brightness(1.08);
  box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.28),
    0 6px 18px -4px color-mix(in srgb, var(--color-accent) 70%, transparent);
  transform: translateY(-1px);
}

.probe-button:active {
  filter: brightness(0.96);
  transform: translateY(0);
}

.probe-button:disabled {
  opacity: 0.5;
  cursor: not-allowed;
  pointer-events: none;
}

.probe-label {
  font-size: 0.85rem;
  line-height: 1.1;
  font-weight: 700;
  letter-spacing: 0.06em;
  text-transform: uppercase;
  color: #fff;
}

.probe-icon {
  width: 40px;
  height: 40px;
  color: #fff;
}

/* Confirmation Dialog */
.confirm-dialog {
  padding: var(--gap-lg);
  display: flex;
  flex-direction: column;
  gap: var(--gap-md);
}

.confirm-dialog__title {
  margin: 0;
  font-size: 1.25rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.confirm-dialog__message {
  margin: 0;
  color: var(--color-text-secondary);
  line-height: 1.5;
}

.confirm-dialog__actions {
  display: flex;
  gap: var(--gap-sm);
  justify-content: flex-end;
  margin-top: var(--gap-sm);
}

.confirm-dialog__btn {
  padding: 10px 24px;
  border-radius: var(--radius-small);
  font-size: 0.95rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
  border: none;
}

.confirm-dialog__btn--cancel {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
}

.confirm-dialog__btn--cancel:hover {
  background: var(--color-surface);
  border-color: var(--color-accent);
}

.confirm-dialog__btn--danger {
  background: linear-gradient(135deg, #ff6b6b, rgba(255, 107, 107, 0.8));
  color: white;
}

.confirm-dialog__btn--danger:hover {
  transform: translateY(-1px);
  box-shadow: 0 4px 8px rgba(255, 107, 107, 0.3);
}


/* Tool Expansion */
.tools-legend__item.expanded {
  min-width: 300px;
  max-width: 300px;
  justify-content: flex-start;
  /* Keep overflow: hidden from the base rule — otherwise the
     long-press fill overlay escapes the rounded corners when the
     button is expanded. The fadeInFromRight animation only offsets
     10px so it still reads fine clipped. */
}

.tool-name-expanded {
  font-size: 0.95rem;
  color: var(--color-text-primary);
  opacity: 0;
  animation: fadeInFromRight 0.3s ease forwards;
  animation-delay: 0.15s;
  padding-right: 8px;
  font-weight: 500;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.tools-legend__item.active .tool-name-expanded {
  color: #fff;
}

@keyframes fadeInFromRight {
  from {
    opacity: 0;
    transform: translateX(10px);
  }
  to {
    opacity: 1;
    transform: translateX(0);
  }
}

/* Split View Styles */
.split-view-labels {
  position: absolute;
  inset: 0;
  pointer-events: none;
  z-index: 5;
}

.split-label {
  position: absolute;
  padding: 4px 10px;
  background: rgba(0, 0, 0, 0.6);
  color: rgba(255, 255, 255, 0.9);
  font-size: 0.75rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.05em;
  border-radius: 4px;
  backdrop-filter: blur(4px);
}

.split-label--top {
  top: 8px;
  right: calc(50% + 8px);
}

.split-label--side {
  top: 8px;
  left: calc(50% + 8px);
}

.split-label--3d {
  top: calc(50% + 8px);
  left: 50%;
  transform: translateX(-50%);
}

.split-divider {
  position: absolute;
  background: rgba(255, 255, 255, 0.15);
}

.split-divider--vertical {
  left: 50%;
  top: 0;
  bottom: 50%;
  width: 1px;
  transform: translateX(-0.5px);
}

.split-divider--horizontal {
  top: 50%;
  left: 0;
  right: 0;
  height: 1px;
  transform: translateY(-0.5px);
}

/* Light theme split view adjustments */
:global(.theme-light) .split-label {
  background: rgba(255, 255, 255, 0.85);
  color: rgba(0, 0, 0, 0.8);
}

:global(.theme-light) .split-divider {
  background: rgba(0, 0, 0, 0.15);
}

/* Move To Dialog */
.move-to-dialog {
  display: flex;
  flex-direction: column;
  gap: var(--gap-md);
  padding: var(--gap-md);
  width: 280px;
  overflow: hidden;
}

.move-to-header h2 {
  margin: 0;
  font-size: 1.5rem;
  font-weight: 600;
  text-align: center;
}

.move-to-description {
  margin: 0;
  font-size: 0.875rem;
  color: var(--color-text-secondary);
  text-align: center;
}

.move-to-content {
  display: flex;
  flex-direction: column;
  gap: var(--gap-sm);
}

.move-to-input-group {
  display: flex;
  flex-direction: column;
  gap: var(--gap-xs);
  flex: 1;
}

.move-to-label {
  font-size: 1rem;
  font-weight: 700;
  color: var(--color-text);
  text-align: center;
}

.move-to-input {
  padding: 10px 12px;
  border: 1px solid rgba(255, 255, 255, 0.2);
  border-radius: 6px;
  background: var(--color-surface);
  color: var(--color-text);
  font-size: 1.1rem;
  text-align: center;
  font-family: var(--font-mono);
}

.move-to-input:focus {
  outline: none;
  border-color: var(--color-primary);
  box-shadow: 0 0 0 2px rgba(59, 130, 246, 0.2);
}

.move-to-unit {
  font-size: 0.85rem;
  color: var(--color-text-muted);
  text-align: center;
}

.move-to-actions {
  display: flex;
  justify-content: center;
  gap: var(--gap-sm);
  padding-top: var(--gap-sm);
  border-top: 1px solid var(--color-border);
}

.move-to-btn {
  padding: 10px 20px;
  border-radius: 6px;
  font-size: 0.95rem;
  font-weight: 500;
  cursor: pointer;
  border: none;
  transition: all 0.15s ease;
}

.move-to-btn-primary {
  background: var(--color-primary, #3b82f6);
  color: white;
}

.move-to-btn-primary:hover {
  background: var(--color-primary-hover, #2563eb);
}

.move-to-btn-secondary {
  background: var(--color-surface-secondary, rgba(255,255,255,0.1));
  color: var(--color-text);
  border: 1px solid var(--color-border);
}

.move-to-btn-secondary:hover {
  background: var(--color-surface-hover, rgba(255,255,255,0.15));
}

@supports not (color: color-mix(in srgb, red 50%, transparent)) {
  .control-btn { background: linear-gradient(135deg, var(--btn-color), var(--btn-color-end)); }
  .slider { background-color: #ccc; }
  .spindle-run__value.is-open { background: var(--color-surface-muted); }
  .spindle-run__stop { background: linear-gradient(135deg, #ff6b6b, rgba(255, 107, 107, 0.85)); }
}

</style>
