<template>
  <Dialog :show-header="false" width="1180px" height="86vh" max-width="95vw" @close="$emit('close')">
    <div class="acc-container">
      <!-- Sidebar: one entry per accessory, so the list is always visible and
           the panel only ever shows the one you picked. Mirrors QuickCut. -->
      <aside class="acc-sidebar">
        <div class="acc-sidebar-header">
          <span class="acc-eyebrow">ncSender</span>
          <span class="acc-title">Accessories</span>
        </div>
        <nav class="acc-nav" v-if="loading && !accessories.length">
          <div v-for="n in 5" :key="n" class="acc-skel-row"><span class="acc-skel-bar"></span></div>
        </nav>
        <nav class="acc-nav" v-else>
          <template v-for="a in navRows" :key="a.id">
          <div v-if="a.divider" class="acc-nav-divider" role="separator"></div>
          <button type="button" class="acc-nav-btn"
                  :class="{ active: selectedId === a.id }" :disabled="busy" @click="selectedId = a.id">
            <span class="dot" :class="dotClass(a)"></span>
            <span class="acc-nav-label">{{ a.name }}</span>
            <!-- A badge here rather than in the panel: the point of the list is
                 to show, at a glance, which device wants something. -->
            <span v-if="a.connected && a.batteryPercent != null && a.batteryState !== 'usb'"
                  class="acc-nav-meta">{{ a.batteryPercent }}%</span>
            <span v-if="flashing[a.id]" class="acc-pill acc-pill--busy">…</span>
            <span v-else-if="a.connected && a.licensed === false" class="acc-pill acc-pill--warn">!</span>
            <span v-else-if="a.updateAvailable" class="acc-pill acc-pill--accent">↑</span>
          </button>
          </template>
        </nav>
        <!-- Close lives in the sidebar footer, matching Settings — it is the
             same kind of action in the same kind of dialog, so it belongs in
             the same place and wears the same weight. -->
        <div class="acc-sidebar-footer">
          <button class="acc-sidebar-close" @click="$emit('close')">Close</button>
        </div>
      </aside>

      <!-- Detail panel -->
      <div class="acc-main">
        <!-- A firmware update takes over the panel: nothing else may run
             while one does, so nothing else is shown. -->
        <div v-if="flashRow" class="acc-update" :class="'acc-update--' + flashRow.state">
          <div class="acc-update-head">
            <h2 class="acc-panel-title">{{ ui.updatingTitle(flashRow.name) }}</h2>
            <p class="acc-panel-sub">{{ ui.updatingSub }}</p>
          </div>
          <div class="acc-update-body">
            <div class="acc-uring">
              <svg viewBox="0 0 240 240" role="img" :aria-label="flashRow.message">
                <circle class="acc-uring-halo" cx="120" cy="120" r="108" />
                <circle class="acc-uring-track" cx="120" cy="120" r="92" />
                <circle class="acc-uring-arc" cx="120" cy="120" r="92"
                        :style="{ strokeDashoffset: String(578.05 * (1 - shownPercent / 100)) }" />
              </svg>
              <div class="acc-uring-text">
                <svg v-if="flashRow.state === 'done'" class="acc-uring-tick" width="110" height="110" viewBox="0 0 24 24"
                     fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round"
                     aria-hidden="true"><polyline points="20 6 9 17 4 12" /></svg>
                <span v-else class="acc-uring-pct">{{ shownPercent }}%</span>
                <span class="acc-uring-sub">{{ flashRow.state === 'done' ? ui.updateDone : flashEta }}</span>
              </div>
            </div>
            <div class="acc-update-side">
              <div v-for="s in flashSteps" :key="s.n" class="acc-step" :class="'acc-step--' + s.state">
                <span class="acc-step-mark" aria-hidden="true">{{ s.state === 'done' ? '✓' : s.n }}</span>
                <div class="acc-step-text">
                  <span class="acc-step-title">{{ s.title }}</span>
                  <span class="acc-step-note">{{ s.note }}</span>
                </div>
              </div>
              <!-- The ring and the steps already carry the percentage; a message that only repeats it is left out. -->
              <p v-if="flashRow.state === 'error' || !/\d\s*%/.test(flashRow.message ?? '')"
                 class="acc-update-msg" :class="{ 'acc-update-msg--error': flashRow.state === 'error' }">{{ flashRow.message }}</p>
              <p class="acc-update-warn">
                {{ ui.keepPowered(flashRow.name) }}
                <span class="acc-note-dim">{{ ui.flashSafety }}</span>
              </p>
            </div>
          </div>
        </div>

        <template v-else>
        <!-- First read: one large spinner in the middle of the page. -->
        <div class="acc-loading" v-if="loading" role="status">
          <span class="acc-loading-spin" aria-hidden="true"></span>
          <span class="acc-loading-text">{{ ui.checking }}</span>
        </div>
        <div class="acc-hero" v-else-if="selected">
          <div v-if="!roomy && selected.connected && selected.batteryPercent != null && selected.batteryState !== 'usb'"
               class="acc-bring" :class="{ 'acc-bring--low': selected.batteryLow }">
            <svg viewBox="0 0 68 68" role="img" :aria-label="batteryText(selected)">
              <circle class="acc-bring-track" cx="34" cy="34" r="29" />
              <circle class="acc-bring-arc" cx="34" cy="34" r="29"
                      :style="{ strokeDashoffset: String(182.2 * (1 - (selected.batteryPercent ?? 0) / 100)) }" />
            </svg>
            <span class="acc-bring-text">{{ selected.batteryPercent }}%</span>
          </div>
          <div class="acc-hero-text">
            <h2 class="acc-panel-title">
              {{ selected.name }}
            </h2>
            <div class="acc-chips">
              <span class="acc-chip" :class="statusClass">{{ statusText }}</span>
              <span v-if="selected.connected" class="acc-chip">{{ transportLabel(selected) }}</span>
              <!-- The RapidChangeATC Air rests in low power until a tool change, or Wake. -->
              <span v-if="rcPower" class="acc-chip" :class="rcPower.awake ? 'acc-status--ok' : 'acc-status--off'">
                {{ rcPower.awake ? rapidChangeLabels.awake : rapidChangeLabels.lowPower }}
              </span>
              <span v-if="rcPower?.error" class="acc-chip acc-chip--low">{{ rcPower.error }}</span>
              <span v-if="rcPower?.coverError" class="acc-chip acc-chip--low">{{ rcPower.coverError }}</span>
              <span v-if="!roomy && selected.connected && selected.batteryState" class="acc-chip"
                    :class="{ 'acc-chip--low': selected.batteryLow }">{{ batteryText(selected) }}</span>
              <span v-if="!roomy && selected.currentVersion" class="acc-chip">{{ ui.firmwareChip(selected.currentVersion) }}</span>
            </div>
          </div>
          <!-- The dust cover: open or closed. At rest the toggle wakes it first. -->
          <div v-if="rcPower && rcPower.hasCover !== false && rcPower.moveCover" class="acc-hero-toggle">
            <span class="acc-hero-toggle-text">
              <span class="acc-hero-toggle-label">{{ rapidChangeLabels.cover }}</span>
              <span class="acc-hero-toggle-state">{{ rcPower.coverOpen ? rapidChangeLabels.coverIsOpen : rapidChangeLabels.coverIsClosed }}</span>
            </span>
            <ToggleSwitch :model-value="rcPower.coverOpen" :disabled="rcPower.coverMoving"
                          @update:model-value="(v: boolean) => rcPower?.moveCover?.(v)" />
          </div>
          <!-- Deep sleep until its button is pressed; only offered on battery.
               Held for a second, since ncSender cannot wake it again. -->
          <button v-if="rcPower && selected.batteryState !== 'usb' && selected.batteryState !== 'charging'"
                  class="btn acc-hero-btn acc-hero-btn--plain acc-hero-btn--hold"
                  :disabled="rcPower.hibernating || rcPower.waking"
                  @pointerdown="hibernateHoldStart" @pointerup="hibernateHoldCancel"
                  @pointerleave="hibernateHoldCancel" @pointercancel="hibernateHoldCancel" @contextmenu.prevent>
            <div class="acc-hold-fill" :style="{ width: `${hibernateHold}%` }"></div>
            <span class="acc-btn-label">{{ rcPower.hibernating ? rapidChangeLabels.hibernating : rapidChangeLabels.hibernate }}</span>
            <span v-if="!rcPower.hibernating" class="acc-hold-hint">Hold</span>
          </button>
          <button v-if="rcPower && !rcPower.awake" class="btn btn--primary acc-hero-btn"
                  :disabled="rcPower.waking" @click="rcPower.wake?.()">
            {{ rcPower.waking ? rapidChangeLabels.waking : rapidChangeLabels.wake }}
          </button>
          <button v-if="selected.connected"
                  class="btn btn--primary acc-hero-btn"
                  :class="{ 'btn--idle': !selected.updateAvailable, 'btn--blocked': busy }"
                  :aria-disabled="!selected.updateAvailable"
                  :title="selected.updateAvailable ? ui.installVersion(selected.latestVersion) : ui.upToDateHoldHint"
                  @click="update(selected)"
                  @pointerdown="holdStart(selected)"
                  @pointerup="holdCancel" @pointerleave="holdCancel"
                  @contextmenu.prevent>
            <div class="long-press-indicator long-press-horizontal"
                 :style="{ width: `${holdProgress}%` }"></div>
            <span class="acc-btn-label">
              {{ selected.updateAvailable ? ui.updateTo(selected.latestVersion) : ui.update }}
            </span>
          </button>
          <input ref="fileInput" type="file" accept=".bin" class="acc-file" @change="onFilePicked" />
        </div>

        <div class="acc-panel" :class="{ 'acc-panel--roomy': roomy }" v-if="!loading && selected">
          <!-- A device with little to set leads with its vitals in large
               tiles, so the page is filled instead of half empty. -->
          <div class="acc-tiles" v-if="roomy">
            <div class="acc-tile acc-tile--battery" :class="{ 'acc-tile--low': selected.batteryLow }"
                 v-if="selected.connected && selected.batteryPercent != null && selected.batteryState !== 'usb'">
              <div class="acc-bring acc-bring--tile" :class="{ 'acc-bring--low': selected.batteryLow }">
                <svg viewBox="0 0 68 68" aria-hidden="true">
                  <circle class="acc-bring-track" cx="34" cy="34" r="29" />
                  <circle class="acc-bring-arc" cx="34" cy="34" r="29"
                          :style="{ strokeDashoffset: String(182.2 * (1 - (selected.batteryPercent ?? 0) / 100)) }" />
                </svg>
                <span class="acc-bring-text">{{ selected.batteryPercent }}%</span>
              </div>
              <div class="acc-tile-text">
                <span class="acc-tile-label">{{ ui.battery }}</span>
                <span class="acc-tile-value">{{ ((selected.batteryMv ?? 0) / 1000).toFixed(2) }} V</span>
                <span class="acc-tile-sub">{{ batteryStateText(selected) }}</span>
              </div>
            </div>
            <!-- On a cable with no cell reading: still say it is on power. -->
            <div class="acc-tile" v-else-if="selected.connected && selected.batteryState === 'usb'">
              <span class="acc-tile-label">{{ ui.battery }}</span>
              <span class="acc-tile-value">{{ 'Charging / USB' }}</span>
            </div>
            <div class="acc-tile" :class="'acc-tile--' + statusClass">
              <span class="acc-tile-label">{{ ui.connection }}</span>
              <span class="acc-tile-value">{{ statusText }}</span>
              <span class="acc-tile-sub">{{ selected.connected ? transportLabel(selected) : '—' }}</span>
            </div>
            <div class="acc-tile">
              <span class="acc-tile-label">{{ ui.firmware }}</span>
              <span class="acc-tile-value">{{ selected.currentVersion ? 'v' + selected.currentVersion : '—' }}</span>
              <span class="acc-tile-sub" :class="{ 'acc-tile-sub--accent': selected.updateAvailable }">
                {{ selected.latestVersion ? ui.latest + ' v' + selected.latestVersion : '—' }}
              </span>
            </div>
          </div>
          <!-- The scroller holds one block that flows into two columns. -->
          <div class="acc-cols" :class="{ 'acc-cols--split': !roomy, 'acc-cols--roomy': roomy }">

          <!-- The radio's own page owns pairing: the button that opens the
               window, and everything already paired to it. -->
          <section class="acc-card acc-card--grow" v-if="isDongle(selected.id) && selected.connected">
            <div class="acc-card-header">
              <h3 class="acc-card-title">{{ ui.pairedDevices }}</h3>
                <button class="acc-pair-btn acc-pair-btn--inline" v-if="!pairing" :disabled="!dongleReady || busy"
                        :title="dongleReady ? `Open a ${PAIR_WINDOW_SECONDS}s pairing window`
                                            : 'Requires an activated Wireless USB'"
                        @click="pairDevice">
                  <span class="acc-pair-plus" aria-hidden="true">+</span> Pair Device
                </button>
                <button class="acc-pair-btn acc-pair-btn--inline acc-pair-btn--live" v-else @click="cancelPairing"
                        title="Cancel pairing">
                  <span class="acc-pair-count">Pairing… {{ pairSecondsLeft }}s</span>
                  <span class="acc-pair-cancel">click to cancel</span>
                </button>
            </div>
            <ul class="acc-paired" v-if="pairedRows.length">
              <li v-for="p in pairedRows" :key="p.id">
                <span class="dot" :class="{ 'dot--on': p.connected }"></span>
                <span class="acc-paired-name">{{ p.name }}</span>
                <span class="acc-paired-state">{{ p.connected ? ui.connected : ui.offline }}</span>
                <button class="btn btn--danger-ghost" :disabled="pairing || busy || unpairing === p.id"
                        @click="unpairTarget = p.id">
                  {{ unpairing === p.id ? ui.unpairing : ui.unpair }}
                </button>
              </li>
            </ul>
            <p v-else class="acc-note acc-note--flush">{{ ui.noPaired }}</p>
          </section>

          <!-- Wireless probes: use or ignore it on the receiver's probe output.
               A probe that loses its link while touched holds the input
               triggered; turning it off here frees the input for another probe. -->
          <section class="acc-card" v-if="selected.probeIgnored != null">
            <div class="acc-card-header">
              <h3 class="acc-card-title">{{ 'Probe input' }}</h3>
            </div>
            <div class="acc-toggle-row">
              <span class="acc-toggle-label">{{ 'Use this probe' }}</span>
              <ToggleSwitch :model-value="!selected.probeIgnored" :disabled="probeSaving"
                            @update:model-value="(v: boolean) => setProbeIgnored(selected!, !v)" />
            </div>
            <p class="acc-note">
              {{ selected.probeIgnored ? 'Ignored. Its contact and lost-signal state no longer trigger the probe input, so another probe can be used.' : 'Its contact triggers the probe input through the Wireless Receiver.' }}
            </p>
            <p class="acc-note">{{ 'Reads backwards? Invert it on the controller: Firmware settings $6, on the pin the receiver is wired to (Probe or Toolsetter).' }}</p>
            <p v-if="probeError" class="msg msg--error">{{ probeError }}</p>
          </section>

          <!-- 3D Wireless Probe: normally open or normally closed contact.
               Kept on the probe; shown only when its firmware has the setting. -->
          <section class="acc-card" v-if="selected.probeNormallyClosed != null">
            <div class="acc-card-header">
              <h3 class="acc-card-title">Probe contact</h3>
            </div>
            <div class="acc-toggle-row">
              <span class="acc-toggle-label">Normally closed probe</span>
              <ToggleSwitch :model-value="selected.probeNormallyClosed" :disabled="contactSaving || !selected.connected"
                            @update:model-value="(v: boolean) => setProbeContact(selected!, v)" />
            </div>
            <p class="acc-note">
              {{ selected.probeNormallyClosed ? 'Normally closed: touching opens the contact. Saved on the probe.' : 'Normally open: touching closes the contact. Turn this on if your probe opens the contact when touched.' }}
            </p>
            <p v-if="contactError" class="msg msg--error">{{ contactError }}</p>
          </section>

          <!-- Wireless Receiver: its two wired inputs, ORed onto its output.
               Wireless I/O: its inputs, inverted here in ncSender (the board
               reports raw states and has no polarity setting). -->
          <section class="acc-card" v-if="selected.inputInverted != null">
            <div class="acc-card-header">
              <h3 class="acc-card-title">{{ hostInputs ? 'Inputs' : 'Wired inputs' }}</h3>
            </div>
            <table :class="['acc-inputs', { 'acc-inputs--pu': selected.inputPullUp != null }]">
              <thead>
                <tr><th>{{ 'Input' }}</th><th>{{ 'State' }}</th><th v-if="selected.inputPullUp != null">{{ 'Pull-up' }}</th><th>{{ 'Invert' }}</th></tr>
              </thead>
              <tbody>
                <tr v-for="n in selected.inputInverted.length" :key="n">
                  <td>
                    <span class="acc-input-name">Input {{ n }}</span>
                    <span v-if="hostInputs" class="acc-input-sub">IN{{ n }}</span>
                  </td>
                  <td>
                    <span class="acc-input-state">
                      <span :class="['acc-led', { 'acc-led--active': inputTriggered?.[n - 1] }]"></span>
                      {{ inputTriggered?.[n - 1] ? 'Triggered' : 'Idle' }}
                    </span>
                  </td>
                  <td v-if="selected.inputPullUp != null">
                    <ToggleSwitch :model-value="selected.inputPullUp[n - 1]" :disabled="invertSaving"
                                  @update:model-value="(v: boolean) => setInputPullUp(selected!, n, v)" />
                  </td>
                  <td>
                    <ToggleSwitch :model-value="selected.inputInverted[n - 1]" :disabled="invertSaving"
                                  @update:model-value="(v: boolean) => setInputInverted(selected!, n, v)" />
                  </td>
                </tr>
              </tbody>
            </table>
            <p v-if="hostInputs" class="acc-note">{{ "Invert an input whose sensor reads triggered while idle. This changes how ncSender reads the input everywhere, including the tool changer's sensor checks." }}</p>
            <p v-else class="acc-note">{{ 'Combined (OR) with the probes on the controller pin the receiver is wired to (Probe or Toolsetter). Invert an input whose sensor reads triggered while idle.' }}</p>
            <p v-if="selected.inputPullUp != null" class="acc-note">{{ 'Turn on Pull-up for a sensor that only pulls its signal to ground (NPN, open collector).' }}</p>
            <p v-if="invertError" class="msg msg--error">{{ invertError }}</p>
          </section>


          <RapidChangePanel v-if="selected.id === 'ncrapidchange'" :connected="selected.connected"
                            :labels="rapidChangeLabels" />

          <!-- Firmware. In the roomy layout the tile carries the versions, so
               the card stays only when it has something to say. -->
          <section class="acc-card" v-if="!roomy || selected.updateCheckError">
            <div class="acc-card-header">
              <h3 class="acc-card-title">Firmware</h3>
            </div>
            <div class="acc-grid">
              <div class="acc-field">
                <label>Installed</label>
                <div class="acc-value">{{ selected.currentVersion ? 'v' + selected.currentVersion : '—' }}</div>
              </div>
              <div class="acc-field">
                <label>Latest</label>
                <div class="acc-value">{{ selected.latestVersion ? 'v' + selected.latestVersion : '—' }}</div>
              </div>
            </div>
            <p v-if="selected.updateCheckError" class="acc-note acc-note--warn">
              {{ selected.updateCheckError }}
            </p>
            <p v-else-if="!selected.connected" class="acc-note">
              Connect this accessory to see its firmware.
            </p>
            <p v-else-if="!selected.updateAvailable && selected.latestVersion" class="acc-note">
              Up to date. <span class="acc-note-dim">Press and hold Update to flash a local .bin.</span>
            </p>
          </section>

          <!-- Activation -->
          <section class="acc-card" v-if="selected.connected && selected.licensed === false">
            <div class="acc-card-header">
              <h3 class="acc-card-title">Activation</h3>
              <button v-if="!needsInstallationId" class="btn btn--primary"
                      :disabled="activating" @click="activate">
                {{ activating ? 'Activating…' : 'Activate' }}
              </button>
            </div>

            <!-- The common case asks for nothing: hardware the store has seen
                 before is reactivated from its own fingerprint. -->
            <p v-if="!needsInstallationId" class="acc-note">
              This {{ selected.name }} is not activated.
              <span class="acc-note-dim">If it has been activated before, this needs nothing from you.</span>
            </p>

            <template v-else>
              <p class="acc-note">
                This {{ selected.name }} is new to the store. Enter the Installation ID that came with it.
              </p>
              <div class="acc-activate-row">
                <input v-model="installationId" class="text-input" type="text" placeholder="Installation ID"
                       :disabled="activating" @keyup.enter="activate" />
                <button class="btn btn--primary" :disabled="!installationId || activating" @click="activate">
                  {{ activating ? 'Activating…' : 'Activate' }}
                </button>
              </div>
            </template>

            <p v-if="activationError" class="msg msg--error">{{ activationError }}</p>
          </section>

          <!-- Configuration lives in the device's own plugin. This view owns
               firmware and activation; what the device is set up to DO is the
               plugin's business, and pointing at it is better than leaving the
               reader hunting for settings that were never here. -->
          <section class="acc-card" v-if="selected.pluginName">
            <div class="acc-card-header"><h3 class="acc-card-title">Configuration</h3></div>
            <p class="acc-note">
              Install the <strong>{{ selected.pluginName }}</strong> plugin to configure this
              {{ selected.name }}. Firmware and activation stay here.
            </p>
          </section>

          <!-- Device: pairing, activation and its ID. Pairing is never offered
               for the Wireless USB: it is the radio, so it cannot be paired
               to itself. -->
          <section class="acc-card">
            <div class="acc-card-header">
              <h3 class="acc-card-title">{{ ui.device }}</h3>
              <div class="acc-card-actions" v-if="!isDongle(selected.id)">
                <!-- On a USB cable the accessory can be told to pair, without
                     its own button. On a paired one that is a re-pair: it
                     forgets its radio first. -->
                <template v-if="selected.canPair">
                  <button class="acc-pair-btn acc-pair-btn--inline acc-pair-btn--live"
                          v-if="pairing && pairingAccessory === selected.id" @click="cancelPairing">
                    <span class="acc-pair-count">{{ ui.pairCountdown(pairSecondsLeft) }}</span>
                    <span class="acc-pair-cancel">{{ ui.clickToCancel }}</span>
                  </button>
                  <button class="acc-pair-btn acc-pair-btn--inline" v-else
                          :disabled="pairing || busy || unpairing === selected.id" @click="askPair(selected)">
                    {{ selected.paired ? ui.repair : ui.pair }}
                  </button>
                </template>
                <button v-if="selected.paired" class="btn btn--danger-ghost"
                        :disabled="pairing || busy || unpairing === selected.id"
                        @click="unpairTarget = selected.id">
                  {{ unpairing === selected.id ? ui.unpairing : ui.unpair }}
                </button>
              </div>
            </div>
            <p class="acc-note acc-note--flush" v-if="!isDongle(selected.id)">
              {{ selected.paired ? ui.pairedNote : selected.canPair ? ui.notPairedCableNote : ui.notPairedNote }}
            </p>
            <p v-if="pairNote && pairNote.id === selected.id" :class="pairNote.error ? 'msg msg--error' : 'acc-note acc-note--flush'">{{ pairNote.text }}</p>
            <div class="acc-grid acc-grid--device">
              <div class="acc-field">
                <label>{{ ui.activation }}</label>
                <div class="acc-value">
                  {{ selected.licensed === true ? ui.activated : selected.licensed === false ? ui.notActivated : '—' }}
                </div>
              </div>
              <div class="acc-field" v-if="selected.deviceId">
                <label>{{ ui.deviceId }}</label>
                <button type="button" class="acc-copy" :title="selected.deviceId"
                        @click="copyDeviceId(selected.deviceId)">
                  <span class="acc-value acc-value--mono">{{ shortId(selected.deviceId) }}</span>
                  <span class="acc-copy-label">{{ copied ? ui.copied : ui.copy }}</span>
                </button>
              </div>
            </div>
            <div class="acc-field acc-radio" v-if="selected.radioPower != null">
              <label>Radio power (dBm)</label>
              <SegmentedSlider :model-value="selected.radioPower" :options="radioPowerOptions(selected)" :disabled="radioPowerSaving"
                               :aria-label="'Radio power'"
                               @update:model-value="(v: number) => setRadioPower(selected!, v)" />
              <p class="acc-note">{{ 'Leave it on Normal unless devices drop out at a distance. If accessories stop working after you raise it, set it back to Normal.' }}</p>
              <p v-if="radioPowerLimit(selected)" class="acc-note">This receiver's board cannot run above {{ radioPowerLimit(selected) }}, so higher levels are not offered.</p>
              <p v-if="radioPowerError" class="msg msg--error">{{ radioPowerError }}</p>
            </div>
          </section>

          </div>
        </div>
        </template>
      </div>
    </div>

    <Dialog v-if="mismatch" @close="mismatch = null" :show-header="false" size="small">
      <ConfirmPanel
        title="This does not look like the right firmware"
        :message="`&quot;${mismatch.file.name}&quot; is not named like ${mismatch.target.name} firmware ` +
                  `(expected ${mismatch.target.assetPrefix}…). These accessories share the same ` +
                  `processor, so the wrong image will install and run — leaving the device working ` +
                  `as something else. Flash it anyway?`"
        confirm-text="Flash anyway" cancel-text="Cancel" variant="danger"
        @confirm="confirmMismatch" @cancel="mismatch = null" />
    </Dialog>

    <Dialog v-if="repairTarget" @close="repairTarget = null" :show-header="false" size="small">
      <ConfirmPanel
        :title="ui.repairTitle"
        :message="ui.repairMessage(nameFor(repairTarget))"
        :confirm-text="ui.repair" :cancel-text="ui.cancel" variant="danger"
        @confirm="pairAccessory(repairTarget)" @cancel="repairTarget = null" />
    </Dialog>

    <Dialog v-if="unpairTarget" @close="unpairTarget = null" :show-header="false" size="small">
      <ConfirmPanel
        title="Unpair device"
        :message="`Unpair ${nameFor(unpairTarget)} from this Wireless USB? You'll need to re-pair it to use it again.`"
        confirm-text="Unpair" cancel-text="Cancel" variant="danger"
        @confirm="doUnpair" @cancel="unpairTarget = null" />
    </Dialog>
  </Dialog>
</template>

<script setup lang="ts">
import { ref, computed, reactive, watch, onMounted, onUnmounted, unref } from 'vue';
import Dialog from './Dialog.vue';
import ConfirmPanel from './ConfirmPanel.vue';
import ToggleSwitch from './ToggleSwitch.vue';
import SegmentedSlider from './SegmentedSlider.vue';
import RapidChangePanel from './RapidChangePanel.vue';
import { getApiBaseUrl } from '../lib/api-base';
import { api } from '../lib/api.js';
import { accessoriesCache } from '../lib/accessories-cache';
import { rapidChangePower } from '../lib/rapid-change-power';

defineEmits(['close']);
const baseUrl = getApiBaseUrl();





interface Accessory {
  id: string; name: string; transport: string;
  connected: boolean; licensed: boolean | null;
  deviceId: string; currentVersion: string; latestVersion: string;
  updateAvailable: boolean; downloadUrl: string; updateCheckError?: string | null;
  availability?: string | null;
  pluginName?: string | null;
  assetPrefix?: string;
  paired?: boolean;
  canPair?: boolean;
  batteryState?: 'battery' | 'charging' | 'full' | 'usb' | null;
  batteryPercent?: number | null; batteryMv?: number | null; batteryLow?: boolean;
  probeIgnored?: boolean | null;
  probeNormallyClosed?: boolean | null;
  inputInverted?: boolean[] | null;
  inputPullUp?: boolean[] | null;
  radioPower?: number | null;
  radioPowerMax?: number | null;
}

const loading = ref(true);
// Starts from the last list read, so the menu shows before the devices answer.
const accessories = ref<Accessory[]>(accessoriesCache.list as Accessory[]);
const pairedNames = ref<string[]>([]);
const flashing = reactive<Record<string, { percent: number; message: string; state?: 'done' | 'error' }>>({});

const pairing = ref(false);
// Matches PAIR_WINDOW_MS in the dongle firmware. If one changes, so must the
// other — a countdown that outlives the beacon is worse than none.
const PAIR_WINDOW_SECONDS = 60;
const pairSecondsLeft = ref(0);
let pairTicker: ReturnType<typeof setInterval> | null = null;
const unpairing = ref<string | null>(null);
const unpairTarget = ref<string | null>(null);
// Pairing started from an accessory's own page, over its USB cable.
const pairingAccessory = ref<string | null>(null);
const repairTarget = ref<string | null>(null);
const pairNote = ref<{ id: string; text: string; error?: boolean } | null>(null);

// Which accessory the panel is showing. Defaults to whatever most wants
// attention, so opening the dialog lands on the thing you came for.
const selectedId = ref<string>('wireless-usb');

// The cabled radio: the Wireless USB, or the receiver board running the same
// firmware. Only one of the two rows is ever connected.
const DONGLE_IDS = ['wireless-usb', 'wireless-receiver'];
const isDongle = (id: string) => DONGLE_IDS.includes(id);
const installationId = ref('');
const activating = ref(false);
const activationError = ref('');
// Only true once the store has told us it does not recognise this device.
const needsInstallationId = ref(false);

const offs: Array<() => void> = [];

// Catalogue order, always: Wireless USB, Pendant, AutoDustBoot, RGB LED,
// ncProbe. This used to sort by connection state, which meant rows swapped
// places whenever a device came or went — you would reach for one and press
// another. A device's position is now something you can learn.
const rows = computed(() => {
  const paired = new Set(pairedNames.value.map(n => n.toLowerCase()));
  return accessories.value
    .map(a => ({
      ...a,
      // Reachable over the radio means paired — that is the only way it could
      // be reachable. This matters for the pendant, which the dongle relays
      // UNTAGGED and so never lists in $DEVICES: going by that list alone had
      // a connected pendant reporting "Not paired".
      paired: isDongle(a.id)
        ? a.connected
        : paired.has(a.id) || (a.connected && a.transport === 'wireless'),
    }));
});

// The sidebar leads with what this shop has (connected or paired), then a
// divider, then the rest of the catalogue. Not every customer owns every
// accessory. Each group keeps catalogue order.
const navRows = computed(() => {
  const have = rows.value.filter(a => a.connected || a.paired);
  const rest = rows.value.filter(a => !(a.connected || a.paired));
  return [...have, ...rest].map((a, i) => ({ ...a, divider: have.length > 0 && rest.length > 0 && i === have.length }));
});

const selected = computed(() => rows.value.find(a => a.id === selectedId.value) ?? rows.value[0]);

// Open on something the shop has, not on the first catalogue entry.
let pickedFirst = false;
watch(navRows, (list) => {
  if (pickedFirst || !list.length) return;
  pickedFirst = true;
  const first = list[0];
  const current = list.find(a => a.id === selectedId.value);
  if ((first.connected || first.paired) && !(current && (current.connected || current.paired))) selectedId.value = first.id;
});

// Activation state belongs to one device. Carrying a half-typed Installation ID
// or another device's error across a selection change is just confusing.
watch(selectedId, () => {
  installationId.value = '';
  activationError.value = '';
  needsInstallationId.value = false;
});

const subtitle = computed(() => {
  const a = selected.value;
  if (!a) return '';
  if (!a.connected) return a.paired ? 'Paired, but not currently connected.' : 'Not connected.';
  if (a.licensed === false) return 'Connected — activation required before it will work.';
  if (a.updateAvailable) return `Firmware v${a.latestVersion} is available.`;
  return 'Connected and up to date.';
});

// Every page has the same shape: a row of large tiles, then its cards.
const roomy = computed(() => true);

// Hibernate cannot be undone from here (only the board's button wakes it), so
// the button is held for a second while it fills.
const hibernateHold = ref(0);
let hibernateRaf: number | null = null;
let hibernateTimer: ReturnType<typeof setTimeout> | null = null;
function hibernateHoldCancel() {
  if (hibernateRaf !== null) { cancelAnimationFrame(hibernateRaf); hibernateRaf = null; }
  if (hibernateTimer !== null) { clearTimeout(hibernateTimer); hibernateTimer = null; }
  hibernateHold.value = 0;
}
function hibernateHoldStart() {
  hibernateHoldCancel();
  const startedAt = performance.now();
  const tick = () => {
    hibernateHold.value = Math.min(100, ((performance.now() - startedAt) / 1000) * 100);
    if (hibernateRaf !== null) hibernateRaf = requestAnimationFrame(tick);
  };
  hibernateRaf = requestAnimationFrame(tick);
  // The timer, not the animation, decides: a covered window pauses the animation.
  hibernateTimer = setTimeout(() => {
    hibernateHoldCancel();
    rapidChangePower.hibernate?.();
  }, 1000);
}

// Power state of the RapidChangeATC Air, once its panel has read it.
const rcPower = computed(() =>
  selected.value?.id === 'ncrapidchange' && selected.value.connected && rapidChangePower.awake != null ? rapidChangePower : null);

const statusText = computed(() => {
  const a = selected.value;
  if (!a) return '';
  if (!a.connected) return a.paired ? 'Offline' : 'Not connected';
  if (a.licensed === false) return 'Not activated';
  return 'Connected';
});

const statusClass = computed(() => {
  const a = selected.value;
  if (!a || !a.connected) return 'acc-status--off';
  return a.licensed === false ? 'acc-status--warn' : 'acc-status--ok';
});

const copied = ref(false);

async function copyDeviceId(id: string) {
  if (!id) return;
  try {
    await navigator.clipboard.writeText(id);
  } catch {
    // Same fallback the licence dialog uses: the clipboard API needs a secure
    // context, and ncSender is routinely reached over plain http on a LAN.
    const input = document.createElement('input');
    input.value = id;
    document.body.appendChild(input);
    input.select();
    document.execCommand('copy');
    document.body.removeChild(input);
  }
  copied.value = true;
  setTimeout(() => { copied.value = false; }, 2000);
}

function shortId(id: string) {
  return id.length > 20 ? `${id.slice(0, 10)}…${id.slice(-6)}` : id;
}

// True while ANY accessory is being flashed. Actions are withheld across the
// whole dialog, not just the busy row: pairing, unpairing and a second flash
// all contend for the same radio and the same dongle, and starting one mid
// transfer is how a good push turns into a failed one.
const busy = computed(() => Object.keys(flashing).length > 0);

// What the radio has paired, for its own page. Taken from the rows so it
// agrees with each device's own page: the pendant is not in the radio's
// device list (its link is untagged), but it is paired when it is reached
// over the radio.
const pairedRows = computed(() => rows.value
  .filter(a => !isDongle(a.id) && a.paired)
  .map(a => ({ id: a.id, name: a.name, connected: a.connected })));

const dongleReady = computed(() => {
  const d = accessories.value.find(a => isDongle(a.id) && a.connected);
  return !!d?.connected && d?.licensed === true;
});

function transportLabel(a: Accessory) {
  return a.transport === 'wireless' ? 'Wireless' : 'USB';
}
function dotClass(a: Accessory) {
  if (a.connected && a.licensed === false) return 'dot--warn';
  if (a.connected) return 'dot--on';
  return a.paired ? 'dot--idle' : '';
}
// "20% · 3.65 V", "Charging · 72% · 3.95 V", "Full · 4.18 V" or "Charging / USB".
function batteryText(a: Accessory) {
  if (a.batteryState === 'usb') return 'Charging / USB';
  const volts = `${((a.batteryMv ?? 0) / 1000).toFixed(2)} V`;
  if (a.batteryState === 'full') return `Full · ${volts}`;
  const level = `${a.batteryPercent}% · ${volts}`;
  if (a.batteryState === 'charging') return `Charging · ${level}`;
  return a.batteryLow ? `${level} · Low` : level;
}

// Takes effect on the receiver at once; the row is updated in place so the
// switch does not wait for the next poll.
// 3D probe contact type, saved on the probe itself.
const contactSaving = ref(false);
const contactError = ref('');
watch(selectedId, () => { contactError.value = ''; });
async function setProbeContact(a: Accessory, normallyClosed: boolean) {
  contactSaving.value = true;
  contactError.value = '';
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${a.id}/probe-contact`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ normallyClosed }),
    });
    if (!res.ok) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.error || body?.message || `HTTP ${res.status}`);
    }
    const row = accessories.value.find(x => x.id === a.id);
    if (row) row.probeNormallyClosed = normallyClosed;
  } catch (e: any) {
    contactError.value = e?.message ?? String(e);
  } finally {
    contactSaving.value = false;
  }
}

const probeSaving = ref(false);
const probeError = ref('');
watch(selectedId, () => { probeError.value = ''; });
async function setProbeIgnored(a: Accessory, ignored: boolean) {
  probeSaving.value = true;
  probeError.value = '';
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${a.id}/probe-ignore`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ignored }),
    });
    if (!res.ok) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.error || body?.message || `HTTP ${res.status}`);
    }
    const row = accessories.value.find(x => x.id === a.id);
    if (row) row.probeIgnored = ignored;
  } catch (e: any) {
    probeError.value = e?.message ?? String(e);
  } finally {
    probeSaving.value = false;
  }
}

// RapidChangeATC Air settings: the panel is shared with Pro, so its text is passed in.
const rapidChangeLabels: Record<string, string> = {
  settings: "Settings",
  connectFirst: "Connect the RapidChangeATC Air, by cable or paired to the Wireless Receiver, to see its settings.",
  reading: "Reading settings…",
  sensors: "Sensors",
  options: "Options",
  sensor: "Sensor",
  hibernate: "Hibernate",
  hibernating: "Hibernating…",
  powerSaving: "Power saving",
  hibernateAfter: "Hibernate after idle",
  quiet: "Daily quiet time",
  quietFrom: "Hibernate at",
  quietWake: "Wake at",
  powerSavingNote: "Hibernating switches it almost completely off. It comes back at the wake time, or when its button is pressed. Set idle to 0 to never hibernate by itself. The quiet time is only sent while ncSender is running, and never during a tool change or a job.",
  hibernatingTitle: "Hibernating",
  hibernatePress: "Press its button to wake it.",
  hibernateWakesAt: "It wakes by itself at {time}, or when its button is pressed.",
  hibernateConfirm: "Press again: only its button wakes it",
  whyHost: "ncSender put it into hibernation.",
  whyButton: "Its button was held to hibernate it.",
  whyNolink: "It lost the Wireless Receiver for 30 minutes.",
  whyNohost: "ncSender was not connected for 30 minutes.",
  whyIdle: "It was not used for the idle time you set.",
  whyLowbatt: "Its battery is low. Charge it.",
  whyUnpaired: "It was not paired for 10 minutes.",
  power: "Power",
  lowPower: "Low power",
  awake: "Awake",
  wake: "Wake",
  waking: "Waking…",
  restingNote: "Resting to save its battery: the sensors are off. Wake it to test them or to change its settings. It wakes by itself for a tool change.",
  awakeNote: "It goes back to low power after 30 seconds with no sensor change.",
  wakeForSettings: "Wake it to see its settings.",
  enabled: "Enabled",
  toolSetter: "Tool setter",
  irBeam: "IR beam",
  filter: "Glitch filter",
  sensorsNote: "Invert a sensor that reads triggered while nothing touches it. The filter is how long a change must hold before it counts. Saved on the device.",
  cover: "Dust cover",
  coverIsOpen: "Open",
  coverIsClosed: "Closed",
  open: "Open",
  close: "Close",
  hasCover: "Has a dust cover",
  frontServo: "Front servo",
  backServo: "Back servo",
  openPosition: "Open position",
  closedPosition: "Closed position",
  savePositions: "Save positions",
  go: "Go",
  travelTime: "Travel time",
  coverNote: "Stepping a position moves that servo there at once, so you can find each end by eye. Go moves it to the value shown. Save positions keeps both ends on the device; Open and Close use the saved ones.",
  noCoverNote: "Turn this on if the magazine has the servo dust cover.",
  state: 'State', invert: 'Invert', triggered: 'Triggered', idle: 'Idle',
  decrease: 'Decrease', increase: 'Increase',
};

// The battery tile shows the level and volts itself; this is only the state.
function batteryStateText(a: Accessory) {
  return a.batteryState === 'charging' ? ui.charging : a.batteryState === 'full' ? ui.full : a.batteryLow ? ui.low : '';
}

// Text for the dashboard markup this dialog shares with Pro.
const ui = {
  title: 'Accessories', checking: 'Checking connected accessories…',
  battery: 'Battery', connection: 'Connection',
  pairedDevices: 'Paired devices', noPaired: 'Nothing is paired yet. Press Pair Device, then put the accessory into pairing mode.',
  connected: 'Connected', offline: 'Offline', firmware: 'Firmware', latest: 'Latest', charging: 'Charging', full: 'Full', low: 'Low',
  update: 'Update', upToDateHoldHint: 'Up to date — press and hold to flash a local .bin',
  installVersion: (version: string) => `Install v${version}`,
  updateTo: (version: string) => `Update to v${version}`,
  firmwareChip: (version: string) => `Firmware ${version}`,
  device: 'Device', unpair: 'Unpair', unpairing: 'Unpairing…',
  pairedNote: 'Paired to this Wireless USB.', notPairedNote: 'Not paired. Use “Pair Device” and put it into pairing mode.',
  notPairedCableNote: 'Not paired. Press Pair to pair it over this USB cable.',
  pair: 'Pair', repair: 'Re-pair', cancel: 'Cancel',
  pairCountdown: (seconds: number) => `Pairing… ${seconds}s`,
  clickToCancel: 'click to cancel',
  repairTitle: 'Re-pair device',
  repairMessage: (name: string) => `Re-pair ${name}? It forgets the radio it is paired to and looks for one again. It will not work wirelessly until it has joined.`,
  pairStarted: 'Looking for the radio. It joins by itself within a minute.',
  pairNoRadio: 'Looking for a radio, but no Wireless USB or Wireless Receiver is connected to ncSender. Start pairing on the radio itself.',
  pairFailed: 'Could not start pairing. Check the USB cable and try again.',
  activation: 'Activation', activated: 'Activated', notActivated: 'Not activated',
  deviceId: 'Device ID', copy: 'Copy', copied: 'Copied',
  updatingTitle: (name: string) => `Updating ${name}`,
  updatingSub: 'Everything else waits until this finishes.', updateDone: 'Updated',
  stepPrepare: 'Prepare', stepPrepareNote: 'Download and check the firmware',
  stepSend: 'Send to the device',
  stepSendNote: (percent: number) => `${percent}% sent`,
  stepRestart: 'Restart', stepRestartNote: 'Comes back on the new firmware',
  timeLeft: (seconds: number) => `about ${seconds} s left`,
  keepPowered: (name: string) => `Keep ${name} powered and connected until this finishes.`,
  flashSafety: 'It writes to a spare slot and only switches over once verified, so an interrupted update leaves the current firmware working — but you will have to start again.',
};

// One update at a time, and while it runs it is the whole panel.
const flashRow = computed(() => {
  const id = Object.keys(flashing)[0];
  if (!id) return null;
  const f = flashing[id];
  return { id, name: nameFor(id), percent: f.percent || 0, message: f.message, state: f.state ?? 'working' };
});

// The number counts up to the reported percent instead of jumping.
const shownPercent = ref(0);
let percentTimer: ReturnType<typeof setInterval> | null = null;
let flashStart: { at: number; percent: number } | null = null;
const flashEta = ref('');
watch(() => flashRow.value?.percent ?? null, (target) => {
  if (target == null) {
    shownPercent.value = 0; flashStart = null; flashEta.value = '';
    if (percentTimer) { clearInterval(percentTimer); percentTimer = null; }
    return;
  }
  if (target < shownPercent.value) shownPercent.value = target;
  if (!percentTimer) {
    percentTimer = setInterval(() => {
      const goal = flashRow.value?.percent ?? 0;
      if (shownPercent.value < goal) shownPercent.value += 1;
    }, 18);
  }
  // Time left, from how fast it has gone so far.
  const now = performance.now();
  if (target > 0 && !flashStart) flashStart = { at: now, percent: target };
  const gained = flashStart ? target - flashStart.percent : 0;
  if (flashStart && gained >= 5 && target < 100 && flashRow.value?.state === 'working') {
    const seconds = Math.max(1, Math.round(((now - flashStart.at) / gained) * (100 - target) / 1000));
    flashEta.value = unref(ui).timeLeft(seconds);
  } else if (target >= 100 || gained < 5) {
    flashEta.value = '';
  }
});
onUnmounted(() => { if (percentTimer) clearInterval(percentTimer); });

const flashSteps = computed(() => {
  const f = flashRow.value;
  const u = unref(ui);
  const p = f?.percent ?? 0;
  const done = f?.state === 'done';
  const at = done ? 3 : p >= 100 ? 2 : p > 0 ? 1 : 0;
  const state = (i: number) => (i < at ? 'done' : i === at ? (f?.state === 'error' ? 'error' : 'now') : 'todo');
  return [
    { n: 1, title: u.stepPrepare, note: u.stepPrepareNote, state: state(0) },
    { n: 2, title: u.stepSend, note: u.stepSendNote(Math.min(100, p)), state: state(1) },
    { n: 3, title: u.stepRestart, note: u.stepRestartNote, state: state(2) },
  ];
});

// The Wireless I/O's inputs are inverted in ncSender, not on the device.
const hostInputs = computed(() => selected.value?.id === 'xio');

// Receiver wired inputs: same in-place update as the probe switch.
const invertSaving = ref(false);
const invertError = ref('');
watch(selectedId, () => { invertError.value = ''; });
async function setInputInverted(a: Accessory, input: number, inverted: boolean) {
  invertSaving.value = true;
  invertError.value = '';
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${a.id}/input-invert`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ input, inverted }),
    });
    if (!res.ok) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.error || body?.message || `HTTP ${res.status}`);
    }
    const row = accessories.value.find(x => x.id === a.id);
    if (row?.inputInverted) row.inputInverted[input - 1] = inverted;
  } catch (e: any) {
    invertError.value = e?.message ?? String(e);
  } finally {
    invertSaving.value = false;
  }
}

// Receiver wired inputs: internal pull-up, for sensors that only pull to ground.
async function setInputPullUp(a: Accessory, input: number, pullUp: boolean) {
  invertSaving.value = true;
  invertError.value = '';
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${a.id}/input-pullup`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ input, pullUp }),
    });
    if (!res.ok) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.error || body?.message || `HTTP ${res.status}`);
    }
    const row = accessories.value.find(x => x.id === a.id);
    if (row?.inputPullUp) row.inputPullUp[input - 1] = pullUp;
  } catch (e: any) {
    invertError.value = e?.message ?? String(e);
  } finally {
    invertSaving.value = false;
  }
}

// Receiver radio power, kept on the receiver. The server puts the old level
// back when no device answers at the new one.
const radioPowerSaving = ref(false);
const radioPowerError = ref('');
watch(selectedId, () => { radioPowerError.value = ''; });
const radioPowerLevels = computed(() => [
  { value: 11, label: `${'Normal'} · 11` },
  { value: 13, label: `${'Medium'} · 13` },
  { value: 20, label: `${'High'} · 20` },
]);
// A board that failed a level never gets offered it again.
function radioPowerOptions(a: Accessory) {
  return radioPowerLevels.value.filter(o => a.radioPowerMax == null || o.value <= a.radioPowerMax);
}
function radioPowerLimit(a: Accessory) {
  const all = radioPowerLevels.value;
  if (a.radioPowerMax == null || a.radioPowerMax >= all[all.length - 1].value) return '';
  const shown = radioPowerOptions(a);
  return shown.length ? shown[shown.length - 1].label : '';
}
async function setRadioPower(a: Accessory, dbm: number) {
  radioPowerSaving.value = true;
  radioPowerError.value = '';
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${a.id}/radio-power`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ dbm }),
    });
    if (!res.ok) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.error || body?.message || `HTTP ${res.status}`);
    }
    const now = await res.json();
    const row = accessories.value.find(x => x.id === a.id);
    if (row) { row.radioPower = now.dbm; row.radioPowerMax = now.max; }
  } catch (e: any) {
    radioPowerError.value = e?.message ?? String(e);
  } finally {
    radioPowerSaving.value = false;
  }
}

// Receiver wired inputs: live state while the receiver page is open, so a
// sensor can be tested from here. Polled because the receiver only reports it
// when asked.
const inputTriggered = ref<boolean[] | null>(null);
let inputsTimer: ReturnType<typeof setInterval> | null = null;
async function pollInputs() {
  const row = selected.value;
  if (!row || row.inputInverted == null) return;
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${row.id}/inputs`);
    if (!res.ok) { inputTriggered.value = null; return; }
    const st = await res.json();
    inputTriggered.value = st.triggered;
    if (!invertSaving.value) { row.inputInverted = st.inverted; if (st.pullUp) row.inputPullUp = st.pullUp; }
  } catch { /* next tick retries */ }
}
function stopInputsPoll() {
  if (inputsTimer) { clearInterval(inputsTimer); inputsTimer = null; }
}
watch(() => selected.value?.inputInverted != null ? selected.value.id : null, (id) => {
  stopInputsPoll();
  inputTriggered.value = null;
  if (id) { pollInputs(); inputsTimer = setInterval(pollInputs, 500); }
}, { immediate: true });
onUnmounted(stopInputsPoll);

function nameFor(id: string | null) {
  return accessories.value.find(a => a.id === id)?.name ?? id ?? '';
}

// `check` hits GitHub for every product, so it runs when the dialog opens and
// after a flash — not on the poll that only needs connection state.
async function load(checkUpdates = false) {
  try {
    const res = await fetch(`${baseUrl}/api/accessories${checkUpdates ? '?check=true' : ''}`);
    if (res.ok) { accessories.value = await res.json(); accessoriesCache.list = accessories.value; }
    const devRes = await fetch(`${baseUrl}/api/dongle/devices`);
    if (devRes.ok) {
      const list = await devRes.json();
      // A device on a USB cable is listed too; only what the radio has paired counts here.
      pairedNames.value = (Array.isArray(list) ? list : []).filter((d: any) => d.paired !== false).map((d: any) => d.name ?? '');
    }
  } catch { /* transient — the next poll retries */ }
  finally {
    if (loading.value) {
      // First load: land on whatever needs attention rather than always the
      // first row — activation first, then an available update.
      const pick = accessories.value.find(a => a.connected && a.licensed === false)
                ?? accessories.value.find(a => a.updateAvailable)
                ?? accessories.value.find(a => a.connected);
      if (pick) selectedId.value = pick.id;
      loading.value = false;
    }
  }
}

// Press-and-hold opens a file picker, so a local .bin can be flashed even when
// the device reports itself up to date. Carried over from the per-device
// plugins this dialog replaces, where it is how a build gets onto hardware
// before it has been released. Held rather than clicked precisely because it
// bypasses the version check.
const fileInput = ref<HTMLInputElement | null>(null);
const holdTarget = ref<Accessory | null>(null);
const holdProgress = ref(0);
const HOLD_MS = 1000;
let holdRaf: number | null = null;
let holdTimer: ReturnType<typeof setTimeout> | null = null;
let holdStartAt = 0;
let holdFired = false;

// Fills left-to-right as the press is held, matching the jog panel's Home and
// zero buttons — same indicator element, same accent-at-0.22. A hold that
// gives no feedback is indistinguishable from a button that does not work.
function holdStart(a: Accessory) {
  if (busy.value) return;          // no second flash while one is running
  holdFired = false;
  holdTarget.value = a;
  holdStartAt = performance.now();
  holdProgress.value = 0;

  // The fill is animated with rAF, but completion is driven by a timer.
  // rAF is throttled to nothing when the window is occluded, and a hold that
  // silently fails to fire because the user glanced at another window is a
  // worse bug than a fill that pauses.
  const tick = () => {
    const elapsed = performance.now() - holdStartAt;
    holdProgress.value = Math.min(100, (elapsed / HOLD_MS) * 100);
    if (holdRaf !== null) holdRaf = requestAnimationFrame(tick);
  };
  holdRaf = requestAnimationFrame(tick);

  holdTimer = setTimeout(() => {
    holdFired = true;               // suppress the click that follows the release
    holdCancel();
    fileInput.value?.click();
  }, HOLD_MS);
}

function holdCancel() {
  if (holdRaf !== null) { cancelAnimationFrame(holdRaf); holdRaf = null; }
  if (holdTimer !== null) { clearTimeout(holdTimer); holdTimer = null; }
  holdProgress.value = 0;
}

async function onFilePicked(ev: Event) {
  const input = ev.target as HTMLInputElement;
  const file = input.files?.[0];
  const target = holdTarget.value;
  input.value = '';                 // so picking the same file twice still fires
  if (!file || !target) return;

  // Check the file looks like this device's firmware before sending it.
  // Most of these accessories are the same ESP32-S3, so a mismatched image
  // passes the header check the device itself makes and boots as the wrong
  // product — an ncProbe build on the Wireless USB leaves you with a dongle
  // that no longer relays anything. The device cannot catch this; only the
  // name can.
  const prefix = target.assetPrefix || '';
  if (prefix && !file.name.toLowerCase().startsWith(prefix.toLowerCase())) {
    mismatch.value = { file, target };
    return;
  }
  await sendFirmware(target, file);
}

const mismatch = ref<{ file: File; target: Accessory } | null>(null);

function confirmMismatch() {
  const m = mismatch.value;
  mismatch.value = null;
  if (m) sendFirmware(m.target, m.file);
}

async function sendFirmware(target: Accessory, file: File) {
  flashing[target.id] = { percent: 0, message: `Flashing ${file.name}…` };
  try {
    const form = new FormData();
    form.append('file', file);
    if (target.deviceId) form.append('deviceId', target.deviceId);
    // The dongle addresses itself by its row id (the server maps both dongle
    // rows to the cabled radio); peers by their radio name.
    const name = target.id;
    const res = await fetch(`${baseUrl}/api/dongle/devices/${name}/ota`, {
      method: 'POST', body: form,
    });
    if (!res.ok) {
      const err = await res.json().catch(() => ({}));
      flashing[target.id] = { percent: 0, message: err.error || 'Flash failed' };
      setTimeout(() => delete flashing[target.id], 5000);
    }
  } catch {
    delete flashing[target.id];
  }
}

async function update(a: Accessory) {
  // A click that arrives because a hold just fired is not a click.
  if (holdFired) { holdFired = false; return; }
  if (busy.value || !a.updateAvailable) return;
  flashing[a.id] = { percent: 0, message: 'Starting…' };
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${a.id}/update`, { method: 'POST' });
    if (!res.ok) {
      const err = await res.json().catch(() => ({}));
      flashing[a.id] = { percent: 0, message: err.error || 'Update failed' };
      setTimeout(() => delete flashing[a.id], 4000);
    }
  } catch {
    delete flashing[a.id];
  }
}

async function activate() {
  const target = selected.value;
  if (!target) return;
  // With no Installation ID the server reactivates from the device fingerprint.
  // Only if the store has never seen this device does it come back asking for
  // one, and only then does the field appear.
  if (needsInstallationId.value && !installationId.value) return;
  activating.value = true;
  activationError.value = '';
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${target.id}/activate`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ installationId: installationId.value.trim() || null }),
    });
    const data = await res.json().catch(() => ({}));
    if (res.ok && data.success) {
      installationId.value = '';
      needsInstallationId.value = false;
      await load(true);
    } else if (res.ok && data.needsInstallationId) {
      needsInstallationId.value = true;
      activationError.value = '';
    } else {
      activationError.value = data.error || 'Activation failed';
    }
  } catch (e: any) {
    activationError.value = e?.message || 'Activation failed';
  } finally {
    activating.value = false;
  }
}

function stopPairTicker() {
  if (pairTicker) { clearInterval(pairTicker); pairTicker = null; }
  pairSecondsLeft.value = 0;
}

// One countdown for the radio's pairing window, whoever opened it.
function startPairCountdown() {
  stopPairTicker();
  pairing.value = true;
  pairSecondsLeft.value = PAIR_WINDOW_SECONDS;
  pairTicker = setInterval(() => {
    pairSecondsLeft.value -= 1;
    // An accessory told to pair over its cable: stop as soon as it has joined.
    const joining = pairingAccessory.value;
    if (joining && pairSecondsLeft.value % 3 === 0) {
      load().then(() => {
        if (pairingAccessory.value === joining && !pairWasPaired && rows.value.find(a => a.id === joining)?.paired) endPairing();
      });
    }
    if (pairSecondsLeft.value <= 0) {
      endPairing();
      load();          // a device may have joined on the last tick
    }
  }, 1000);
}

function endPairing() {
  stopPairTicker();
  pairing.value = false;
  pairingAccessory.value = null;
}

async function pairDevice() {
  pairing.value = true;
  try { await fetch(`${baseUrl}/api/dongle/pair`, { method: 'POST' }); } catch { /* ignore */ }
  startPairCountdown();
}

let pairWasPaired = false;

// Pair on an unpaired accessory; a paired one asks first, since it forgets
// its radio before it looks for one.
function askPair(a: Accessory) {
  if (a.paired) repairTarget.value = a.id;
  else pairAccessory(a.id);
}

async function pairAccessory(id: string | null) {
  repairTarget.value = null;
  if (!id) return;
  pairNote.value = null;
  const u = ui;
  try {
    const res = await fetch(`${baseUrl}/api/accessories/${id}/pair`, { method: 'POST' });
    const body = await res.json().catch(() => null);
    if (!res.ok) { pairNote.value = { id, text: body?.error || u.pairFailed, error: true }; return; }
    pairWasPaired = !!rows.value.find(a => a.id === id)?.paired;
    pairNote.value = { id, text: body?.radio ? u.pairStarted : u.pairNoRadio };
    pairingAccessory.value = id;
    startPairCountdown();
  } catch {
    pairNote.value = { id, text: u.pairFailed, error: true };
  }
}

async function cancelPairing() {
  endPairing();
  try { await fetch(`${baseUrl}/api/dongle/pair/cancel`, { method: 'POST' }); } catch { /* ignore */ }
  load();
}
async function doUnpair() {
  const name = unpairTarget.value; unpairTarget.value = null;
  if (!name) return;
  unpairing.value = name;
  try { await fetch(`${baseUrl}/api/dongle/devices/${name}/unpair`, { method: 'POST' }); }
  catch { /* ignore */ }
  finally { unpairing.value = null; await load(); }
}

onMounted(() => {
  // Release check runs ONCE, on open — it reaches out to GitHub for every
  // product, so it is not something to repeat on a timer.
  load(true);

  // Everything after that is event-driven. The server already tells us when a
  // device connects, drops or is paired, so polling every few seconds only
  // asked the same question over and over and answered it identically. A
  // coalescing delay keeps a burst of events (a dongle reattach re-seeds four
  // devices at once) to a single refresh.
  let refreshTimer: ReturnType<typeof setTimeout> | null = null;
  const refreshSoon = () => {
    if (refreshTimer) clearTimeout(refreshTimer);
    refreshTimer = setTimeout(async () => {
      refreshTimer = null;
      await load(false);
      // The open-time check ran before these devices had reported in, so the
      // server skipped their release lookup and their latest version is still
      // blank. Now that they are up, ask once more. The server caches the
      // GitHub answer, and this condition goes false as soon as the versions
      // land, so it settles after a single extra call rather than looping.
      if (accessories.value.some((a) => a.connected && !a.latestVersion && !a.updateCheckError))
        await load(true);
    }, 400);
  };
  offs.push(() => { if (refreshTimer) clearTimeout(refreshTimer); });

  const track = (ev: string, fn: (d: any) => void) => { offs.push(api.on(ev, fn)); };

  track('dongle:device-changed', refreshSoon);
  // The radio closes its pairing window as soon as a device has paired.
  track('dongle:pair-done', () => { if (pairing.value) endPairing(); refreshSoon(); });
  // A battery heartbeat ("0:H:12:B3648:P") changes its B field when the
  // device re-measures, about every 30 s; that is when the level can move.
  const lastBattery: Record<string, string> = {};
  track('dongle:device-message', (d: any) => {
    const fields = String(d?.payload ?? '').trim().split(':');
    if (fields.length < 5 || fields[1] !== 'H') return;
    const b = fields[fields.length - 2];
    if (!b.startsWith('B') || lastBattery[d.name] === b) return;
    lastBattery[d.name] = b;
    refreshSoon();
  });
  // The Wireless I/O reports an input the moment it changes.
  track('dongle:device-message', (d: any) => {
    if (hostInputs.value && String(d?.name ?? '').toLowerCase() === selected.value?.id) pollInputs();
  });
  track('pendant:status-changed', refreshSoon);

  // The cabled radio reports progress as "wireless-usb" whichever board it
  // is; credit it to the dongle row that is actually connected.
  const idOf = (d: any) => {
    const dev = d?.device ?? '';
    if (dev !== 'wireless-usb') return dev;
    return accessories.value.find(a => isDongle(a.id) && a.connected)?.id ?? dev;
  };
  track('plugin-ota:progress', (d: any) => {
    const id = idOf(d); if (!id) return;
    flashing[id] = { percent: d.percent ?? 0, message: `Updating… ${d.percent ?? 0}%` };
  });
  track('plugin-ota:message', (d: any) => {
    const id = idOf(d); if (!id || !flashing[id]) return;
    flashing[id] = { percent: flashing[id].percent, message: d.message ?? flashing[id].message };
  });
  track('plugin-ota:done', (d: any) => {
    const id = idOf(d); if (!id) return;
    flashing[id] = { percent: 100, message: 'Updated — restarting', state: 'done' };
    // The device reboots and re-reports its version, so re-check rather than
    // assume the new one took.
    setTimeout(async () => { delete flashing[id]; await load(true); }, 4000);
  });
  track('plugin-ota:error', (d: any) => {
    const id = idOf(d); if (!id) return;
    flashing[id] = { percent: 0, message: d.message || 'Update failed', state: 'error' };
    setTimeout(() => delete flashing[id], 6000);
  });
});

onUnmounted(() => {
  stopPairTicker();
  offs.forEach(off => off?.());
});
</script>

<style scoped>
/* Two-pane shell, matching the QuickCut plugin so the app reads as one product. */
/* Dialog renders our slot inside .dialog__content; without making that a flex
   column the two-pane shell has no height to fill and collapses to its text. */
:deep(.dialog__content) {
  display: flex; flex-direction: column; padding: 0;
  flex: 1 1 auto; min-height: 0; overflow: hidden;
}
.acc-container { display: flex; flex-direction: row; flex: 1 1 auto; min-height: 0; overflow: hidden; }

.acc-sidebar {
  display: flex; flex-direction: column; flex-shrink: 0; width: 256px;
  border-right: 1px solid var(--color-border);
  padding: 18px 12px 14px;
}
.acc-sidebar-header {
  display: flex; flex-direction: column; gap: 2px;
  padding: 0 4px 16px; margin-bottom: 12px;
  border-bottom: 1px solid var(--color-border);
}
.acc-eyebrow {
  font-size: 10px; font-weight: 700; letter-spacing: 0.14em; text-transform: uppercase;
  color: var(--color-accent); opacity: 0.85;
}
.acc-title { font-size: 1.05rem; font-weight: 600; color: var(--color-text-primary); }

.acc-nav { display: flex; flex-direction: column; gap: 6px; }
.acc-nav-divider { height: 1px; margin: 8px 4px; background: var(--color-border); flex: none; }

/* A shape to look at while the first query runs. The list is queried live
   from the devices, so the first call is not instant — showing the layout
   immediately reads as loading rather than as a dialog that failed to open. */
.acc-loading {
  flex: 1; min-height: 0; display: flex; flex-direction: column;
  align-items: center; justify-content: center; gap: 22px;
}
.acc-loading-spin {
  width: 84px; height: 84px; border-radius: 50%;
  border: 6px solid var(--color-border); border-top-color: var(--color-accent);
  animation: acc-spin 0.9s linear infinite;
}
.acc-loading-text { font-size: 1rem; color: var(--color-text-secondary); }
@keyframes acc-spin { to { transform: rotate(360deg); } }
.acc-skel-row { padding: 10px 12px; }
.acc-skel-bar {
  display: block; height: 10px; width: 70%; border-radius: 4px;
  background: var(--color-surface-raised);
  animation: acc-pulse 1.2s ease-in-out infinite;
}
.acc-skel-bar--wide { width: 100%; height: 14px; }
@keyframes acc-pulse { 0%, 100% { opacity: 0.45; } 50% { opacity: 0.8; } }
.acc-nav-btn {
  position: relative;
  appearance: none; display: flex; align-items: center; gap: 10px;
  padding: 10px 12px; background: transparent; border: none; border-radius: 8px;
  color: var(--color-text-secondary); font-size: 0.9rem; text-align: left; cursor: pointer;
  transition: background 0.15s ease, color 0.15s ease;
}
.acc-nav-btn:hover { background: color-mix(in srgb, var(--color-text-primary, #fff) 5%, transparent); color: var(--color-text-primary); }
.acc-nav-btn.active {
  background: linear-gradient(90deg,
    color-mix(in srgb, var(--color-accent) 16%, transparent) 0%,
    color-mix(in srgb, var(--color-accent) 8%, transparent) 100%);
  color: var(--color-text-primary);
}
/* Weight is set on the label itself, as the Settings tabs do: the button's
   own weight does not reach it. */
.acc-nav-label { flex: 1; min-width: 0; font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.acc-nav-btn.active .acc-nav-label { font-weight: 600; }

/* Lifted out of the flow and floated over the row's top-right corner.
   In-flow it competed with the name for width and truncated it —
   "AutoDustBoot" became "AutoDust…", which is worse than the badge is
   valuable. Overlapping costs nothing here because the names are short and
   the badge sits above their x-height. */

/* A one-glyph badge, so the list answers "which of these wants something?"
   without the reader parsing five rows of prose. */
.acc-pill {
  flex-shrink: 0; min-width: 16px; height: 16px; border-radius: 8px;
  display: inline-flex; align-items: center; justify-content: center;
  font-size: 10px; font-weight: 700; padding: 0 4px;
}
.acc-pill--warn   { background: #e0a03022; color: #e0a030; }
.acc-pill--accent { background: color-mix(in srgb, var(--color-accent) 20%, transparent); color: var(--color-accent); }
.acc-pill--busy   { background: var(--color-surface-raised); color: var(--color-text-secondary); }


/* Accent-outlined rather than the flat ghost it was: this is the only action
   in the sidebar and it was reading as disabled text. */
.acc-pair-btn {
  width: 100%; display: inline-flex; align-items: center; justify-content: center; gap: 6px;
  min-height: 38px; padding: 9px 14px;
  background: color-mix(in srgb, var(--color-accent) 10%, transparent);
  border: 1px solid color-mix(in srgb, var(--color-accent) 45%, transparent);
  border-radius: 8px;
  color: var(--color-accent);
  font-size: 0.86rem; font-weight: 600; letter-spacing: 0.01em; cursor: pointer;
  transition: background 0.15s ease, border-color 0.15s ease, opacity 0.15s ease;
}
.acc-pair-btn:hover:not(:disabled) {
  background: color-mix(in srgb, var(--color-accent) 18%, transparent);
  border-color: var(--color-accent);
}
.acc-pair-btn:disabled { opacity: 0.4; cursor: not-allowed; }
.acc-pair-plus { font-size: 1rem; line-height: 1; }
.acc-pair-btn--inline { width: auto; min-height: 44px; padding: 9px 18px; flex-shrink: 0; }
.acc-paired { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; }
.acc-paired li { display: flex; align-items: center; gap: 12px; min-height: 56px; padding: 6px 0; border-top: 1px solid var(--color-border); }
.acc-paired-name { flex: 1; min-width: 0; font-size: 1.05rem; font-weight: 600; color: var(--color-text-primary); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.acc-paired-state { font-size: 0.92rem; color: var(--color-text-secondary); white-space: nowrap; }

/* While the window is open the button becomes the countdown, and reveals
   Cancel on hover — one control, two jobs, no second button to hunt for. */
/* Two stacked lines, both centred: the countdown, and a standing note that
   the button cancels. Saying so outright beats hiding it behind a hover —
   there is nothing to discover, and it reads the same on a touchscreen. */
.acc-pair-btn--live {
  flex-direction: column; gap: 1px; padding: 7px 14px; min-height: 44px;
  background: color-mix(in srgb, var(--color-accent) 16%, transparent);
  border-color: var(--color-accent);
}
.acc-pair-count { font-variant-numeric: tabular-nums; }  /* no width jitter as it ticks */
.acc-pair-cancel {
  font-size: 0.68rem; font-weight: 500; letter-spacing: 0.01em;
  color: var(--color-text-secondary); opacity: 0.85;
}

.acc-sidebar-footer {
  padding-top: 14px; margin-top: auto;
  border-top: 1px solid var(--color-border);
  display: flex; justify-content: center;
}
/* Same treatment as the Settings dialog's Close. */
.acc-sidebar-close {
  display: inline-flex; align-items: center; justify-content: center; gap: 8px;
  min-width: 130px; min-height: 44px; padding: 12px 32px;
  background: var(--gradient-accent, var(--color-accent));
  border: none; border-radius: 8px; color: #fff; cursor: pointer;
  font-size: 0.95rem; font-weight: 600; letter-spacing: 0.01em;
  box-shadow: 0 2px 8px color-mix(in srgb, var(--color-accent) 25%, transparent);
  transition: filter 0.15s ease, box-shadow 0.15s ease, transform 0.05s ease;
}
.acc-sidebar-close:hover {
  filter: brightness(1.08);
  box-shadow: 0 4px 12px color-mix(in srgb, var(--color-accent) 35%, transparent);
}
.acc-sidebar-close:active { transform: translateY(1px); }

.acc-main { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; }
.acc-panel-header {
  flex: 0 0 auto; display: flex; flex-direction: column; gap: 4px;
  padding: 16px 20px; border-bottom: 1px solid var(--color-border);
}
.acc-panel-title { font-size: 1.05rem; font-weight: 700; color: var(--color-text-primary); margin: 0; }
.acc-panel-sub { font-size: 0.85rem; color: var(--color-text-secondary); margin: 0; }

.acc-panel { flex: 1 1 auto; min-height: 0; overflow-y: auto; padding: 18px 22px 8px; }
.acc-cols { column-count: 2; column-gap: 16px; }
/* Cards flow down two columns; the settings panel's cards are its own roots. */
.acc-cols > :deep(*), .acc-panel--loading > * { break-inside: avoid; margin: 0 0 16px; }
/* A device with one tall card (the dust cover): that card takes the right
   column and everything else stacks on the left. Rows have no gap, so the
   empty rows the tall card spans cost nothing. */
.acc-cols--split:has(.rc-card--tall) { column-count: auto; display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); column-gap: 16px; align-items: start; }
.acc-cols--split:has(.rc-card--tall) > :deep(*) { grid-column: 1; }
.acc-cols--split > :deep(.rc-card--tall) { grid-column: 2; grid-row: 1 / span 40; }
@media (max-width: 900px) {
  .acc-cols { column-count: 1; }
  .acc-cols--split:has(.rc-card--tall) { display: block; }
}
.acc-copy .acc-value--mono { white-space: nowrap; }

/* Roomy layout, for a device with little to set: a row of large tiles, then
   the cards in a two-column grid that shares the remaining height. */
.acc-panel--roomy { display: flex; flex-direction: column; gap: 16px; padding-bottom: 18px; }
.acc-tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr)); gap: 16px; flex: none; }
.acc-tile {
  display: flex; flex-direction: column; justify-content: center; gap: 4px; min-width: 0; min-height: 116px;
  padding: 18px 20px; border: 1px solid var(--color-border); border-radius: var(--radius-medium, 8px);
  background: var(--color-surface);
}
.acc-tile--battery { flex-direction: row; align-items: center; justify-content: flex-start; gap: 18px; }
.acc-tile-text { display: flex; flex-direction: column; gap: 4px; min-width: 0; }
.acc-tile-label { font-size: 0.75rem; font-weight: 700; letter-spacing: 0.07em; text-transform: uppercase; color: var(--color-text-secondary); }
.acc-tile-value { font-size: 1.7rem; font-weight: 700; line-height: 1.15; color: var(--color-text-primary); }
.acc-tile-sub { font-size: 0.92rem; color: var(--color-text-secondary); min-height: 1.2em; }
.acc-tile-label, .acc-tile-value, .acc-tile-sub { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.acc-tile-sub--accent { color: var(--color-accent); font-weight: 600; }
.acc-tile--acc-status--ok .acc-tile-value { color: #3ecf8e; }
.acc-tile--acc-status--off .acc-tile-value { color: var(--color-text-secondary); }
.acc-bring--tile { width: 96px; height: 96px; }
/* Sized for "100%", the widest it gets, to stay inside the ring. */
.acc-bring--tile .acc-bring-text { font-size: 1.05rem; letter-spacing: -0.01em; }
.acc-cols--roomy {
  column-count: auto; flex: none; display: grid; gap: 16px;
  grid-template-columns: repeat(2, minmax(0, 1fr)); grid-auto-rows: minmax(min-content, 300px); align-content: start;
}
.acc-cols--roomy > :deep(*) { margin: 0; }
.acc-cols--roomy > :deep(*:last-child:nth-child(odd)) { grid-column: 1 / -1; }
/* The dust cover card goes last, beside the Device card. With its servo
   settings shown it grows, so then it takes the full width. */
.acc-cols--roomy > :deep(.rc-card--cover) { order: 1; }
.acc-cols--roomy > :deep(.rc-card--cover.rc-card--tall) { grid-column: 1 / -1; }
.acc-cols--roomy:has(.rc-card--cover) > :deep(*:last-child:nth-child(odd)) { grid-column: auto; }
/* Same for the radio's list of paired devices, when there are other cards to put first. */
.acc-cols--roomy > .acc-card--grow:not(:first-child:nth-last-child(2)) { order: 1; grid-column: 1 / -1; }
.acc-cols--roomy:has(> .acc-card--grow:not(:first-child:nth-last-child(2))) > :deep(*:last-child:nth-child(odd)) { grid-column: auto; }
.acc-cols--roomy :deep(.acc-card) { padding: 22px; }
.acc-cols--roomy :deep(.rc-card) { padding: 22px; }
.acc-cols--roomy :deep(.rc-card-title) { font-size: 1.25rem; }
.acc-cols--roomy :deep(.rc-card-header) { margin-bottom: 16px; }
.acc-cols--roomy :deep(.acc-card-title) { font-size: 1.25rem; }
.acc-cols--roomy .acc-card-header { margin-bottom: 16px; }
.acc-cols--roomy .acc-note { font-size: 1rem; line-height: 1.5; }
.acc-cols--roomy .acc-toggle-row { padding: 16px; border: 1px solid var(--color-border); border-radius: var(--radius-medium, 8px); }
.acc-cols--roomy .acc-toggle-label { font-size: 1.15rem; font-weight: 600; }
.acc-cols--roomy .acc-value { font-size: 1.15rem; }
.acc-cols--roomy .acc-field label { font-size: 0.78rem; }
.acc-cols--roomy .acc-grid { grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); }
.acc-cols--roomy .acc-copy { flex-wrap: wrap; max-width: 100%; }
.acc-cols--roomy .acc-value--mono { font-size: 1rem; }
.acc-cols--roomy .acc-inputs { font-size: 1.05rem; }
/* Narrow or portrait: one card per row. */
@media (max-width: 900px), (orientation: portrait) {
  .acc-cols--roomy { grid-template-columns: minmax(0, 1fr); grid-auto-rows: auto; }
}

.acc-card {
  background: var(--color-surface); border: 1px solid var(--color-border);
  border-radius: var(--radius-medium, 8px); padding: 14px;
}
.acc-card-header { display: flex; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 10px; }
.acc-card-actions { display: flex; flex-wrap: wrap; justify-content: flex-end; align-items: center; gap: 8px; }
.acc-card-title { font-size: 0.95rem; font-weight: 600; color: var(--color-text-primary); margin: 0; }

.acc-field.acc-radio { gap: 8px; margin-top: 18px; }
.acc-field.acc-radio .acc-note { margin: 0; }
.acc-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 16px 20px; }
.acc-field { display: flex; flex-direction: column; gap: 4px; min-width: 0; }
.acc-field label { font-size: 0.72rem; font-weight: 600; letter-spacing: 0.02em; color: var(--color-text-secondary); text-transform: uppercase; }
.acc-value { font-size: 0.95rem; color: var(--color-text-primary); line-height: 1.3; }
.acc-value--mono { font-family: var(--font-mono, monospace); font-size: 0.8rem; }
.acc-value--low { color: #e0a030; }
.acc-field--wide { grid-column: 1 / -1; }

/* The id is long, opaque and the one thing here anyone needs to paste
   elsewhere — into an activation form or a support message — so the whole
   value is the target rather than a small icon beside it. */
.acc-copy {
  appearance: none; display: inline-flex; align-items: center; gap: 8px;
  padding: 5px 8px; margin: -2px -8px;
  background: transparent; border: 1px solid transparent; border-radius: 6px;
  color: var(--color-text-primary); cursor: pointer; text-align: left;
  transition: background 0.15s ease, border-color 0.15s ease;
}
.acc-copy:hover { background: var(--color-surface-raised); border-color: var(--color-border); }
.acc-copy-icon { display: inline-flex; color: var(--color-text-secondary); }
.acc-copy-label { font-size: 0.72rem; font-weight: 600; color: var(--color-text-secondary); letter-spacing: 0.02em; }
.acc-copy:hover .acc-copy-icon, .acc-copy:hover .acc-copy-label { color: var(--color-accent); }

.acc-status { font-size: 0.75rem; font-weight: 600; padding: 2px 8px; border-radius: 10px; }
.acc-status--ok   { background: #2ecc7122; color: #2ecc71; }
.acc-status--warn { background: #e0a03022; color: #e0a030; }
.acc-status--off  { background: var(--color-surface-raised); color: var(--color-text-secondary); }

.acc-toggle-row { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
.acc-toggle-label { font-size: 0.9rem; color: var(--color-text-primary); }
.acc-toggle-inline { display: inline-flex; align-items: center; gap: 10px; }
.acc-toggle-sub { font-size: 0.85rem; color: var(--color-text-secondary); }
.acc-inputs { width: 100%; border-collapse: collapse; table-layout: fixed; }
/* Fixed columns: "Idle" -> "Triggered" must not reflow the row. */
.acc-inputs th:nth-child(2), .acc-inputs td:nth-child(2) { width: 7.5rem; }
.acc-inputs th:last-child, .acc-inputs td:last-child { width: 4.75rem; }
.acc-inputs th { text-align: left; padding: 0 0 8px; font-size: 0.72rem; font-weight: 600; letter-spacing: 0.02em; color: var(--color-text-secondary); text-transform: uppercase; }
.acc-inputs td { padding: 12px 0; border-top: 1px solid var(--color-border); vertical-align: middle; }
.acc-inputs th:last-child, .acc-inputs td:last-child { text-align: right; white-space: nowrap; }
.acc-inputs td:last-child > * { display: inline-flex; }
.acc-inputs--pu th:nth-child(3), .acc-inputs--pu td:nth-child(3) { width: 4.75rem; text-align: right; white-space: nowrap; }
.acc-inputs--pu td:nth-child(3) > * { display: inline-flex; }
/* Name over its connector label, so a narrow card never wraps one row and not the other. */
.acc-input-name { display: block; font-size: 0.95rem; font-weight: 500; color: var(--color-text-primary); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.acc-input-sub { display: block; font-size: 0.8rem; color: var(--color-text-secondary); white-space: nowrap; }
.acc-input-state { white-space: nowrap; display: inline-flex; align-items: center; gap: 8px; font-size: 0.9rem; color: var(--color-text-primary); }
/* Same LED as the toolbar Pins panel: green idle, pulsing red triggered. */
.acc-led { width: 12px; height: 12px; border-radius: 50%; flex-shrink: 0; background: #28a745; box-shadow: 0 0 8px rgba(40, 167, 69, 0.8), 0 0 16px rgba(40, 167, 69, 0.4); }
.acc-led--active { background: #dc3545; box-shadow: 0 0 10px rgba(220, 53, 69, 0.9), 0 0 20px rgba(220, 53, 69, 0.5); animation: acc-led-pulse 1.5s ease-in-out infinite; }
@keyframes acc-led-pulse { 0%, 100% { box-shadow: 0 0 10px rgba(220, 53, 69, 0.9), 0 0 20px rgba(220, 53, 69, 0.5); } 50% { box-shadow: 0 0 4px rgba(220, 53, 69, 0.6), 0 0 8px rgba(220, 53, 69, 0.3); } }
.acc-note { margin: 10px 0 0; font-size: 0.82rem; color: var(--color-text-secondary); }
.acc-note--warn { color: #e0a030; }
.acc-note-dim { opacity: 0.65; }

.acc-flash-warn {
  margin: 10px 0 0; font-size: 0.78rem; line-height: 1.45; color: #e0a030;
}
.acc-flash-warn .acc-note-dim { color: var(--color-text-secondary); }

/* Visibly withheld rather than merely inert, so it is clear the dialog is
   busy rather than broken. */
.btn--blocked { opacity: 0.4; pointer-events: none; }

.acc-file { display: none; }

/* Same indicator the jog panel uses for its hold buttons. */
.long-press-indicator {
  position: absolute; background: var(--color-accent);
  opacity: 0.22; pointer-events: none;
}
.long-press-horizontal { left: 0; top: 0; width: 0%; height: 100%; }
/* The button becomes the positioning context, and its label must sit above
   the fill rather than under it. */
.acc-card-header .btn { position: relative; overflow: hidden; }
.acc-btn-label { position: relative; z-index: 1; }
/* Looks disabled but is NOT the disabled attribute: a disabled button fires
   no pointer events, so the press-and-hold — the one gesture that matters
   when there is no update to offer — would never reach it. The click is
   refused in script instead. */
.btn--idle {
  opacity: 0.5;
  background: var(--color-surface-raised);
  box-shadow: none;
}
.btn--idle:hover { opacity: 0.65; }

.acc-flash { margin-top: 12px; }
.acc-flash-msg {
  font-size: 0.82rem; color: var(--color-text-primary); margin-bottom: 8px;
  font-variant-numeric: tabular-nums;   /* the percentage must not jitter */
  /* Status text comes from the server, so it can carry a long unbreakable
     token (a URL, a filename). Wrap it rather than let it escape the card. */
  overflow-wrap: anywhere;
}

.acc-progress {
  position: relative; height: 10px; border-radius: 5px; overflow: hidden;
  background: var(--color-surface-raised);
  box-shadow: inset 0 1px 2px rgb(0 0 0 / 0.25);
}
.acc-progress__bar {
  position: relative; height: 100%; border-radius: 5px;
  background: var(--color-accent);
  /* Eased rather than linear: chunk acks arrive in bursts, and a linear
     transition makes that look like stuttering rather than progress. */
  transition: width 0.35s cubic-bezier(0.4, 0, 0.2, 1);
  overflow: hidden;
}
/* A sheen travelling along the filled portion. The percentage already says how
   far along it is; this says the transfer is still alive — which matters most
   during the long quiet stretch in the middle of a 900 KB push. */
.acc-progress__bar::after {
  content: ''; position: absolute; inset: 0;
  background: linear-gradient(
    100deg,
    transparent 20%,
    rgb(255 255 255 / 0.28) 50%,
    transparent 80%);
  background-size: 220% 100%;
  animation: acc-sheen 1.4s ease-in-out infinite;
}
@keyframes acc-sheen {
  from { background-position: 160% 0; }
  to   { background-position: -60% 0; }
}
/* Respect a reduced-motion preference: the bar still fills, it just stops
   shimmering. */
@media (prefers-reduced-motion: reduce) {
  .acc-progress__bar::after { animation: none; }
}

.acc-activate-row { display: flex; gap: 8px; margin-top: 10px; }
.acc-activate-row .text-input { flex: 1; }


.dot { width: 8px; height: 8px; border-radius: 50%; background: var(--color-text-secondary); opacity: 0.35; flex-shrink: 0; }
.dot--on { background: #2ecc71; opacity: 1; }
.dot--warn { background: #e0a030; opacity: 1; }
.dot--idle { background: #e0a030; opacity: 0.55; }

/* Buttons, inputs and messages are styled per component in this codebase
   rather than globally, so replacing this dialog's stylesheet left its
   controls unstyled. Carried over from the dialog this one replaces. */
.btn {
  padding: 8px 14px; border-radius: 8px; font-size: 0.85rem; font-weight: 600;
  border: 1px solid transparent; cursor: pointer; text-decoration: none; display: inline-flex; align-items: center;
}
.btn:disabled { opacity: 0.55; cursor: default; }
.btn--primary { background: var(--color-accent); color: #fff; }
.btn--ghost { background: transparent; border-color: rgba(128,128,128,0.35); color: inherit; }
.btn--danger-ghost { background: #dc3545; border-color: #dc3545; color: #fff; }
.btn--danger-ghost:hover:not(:disabled) { background: #c42f3e; border-color: #c42f3e; }
.text-input {
  width: 100%; box-sizing: border-box; padding: 10px 12px; border-radius: 8px;
  font-size: 0.9rem; letter-spacing: 0.02em;
  background: rgba(128,128,128,0.1); border: 1px solid rgba(128,128,128,0.25);
  color: inherit;
}
.text-input:focus { outline: none; border-color: var(--color-accent); }
.msg { font-size: 0.82rem; padding: 8px 10px; border-radius: 6px; }
.msg--error { color: #dc3545; background: rgba(220,53,69,0.1); }

/* ---- Dashboard layout ---- */
.acc-hero {
  display: flex; align-items: center; gap: 16px; flex-wrap: wrap;
  padding: 18px 22px; border-bottom: 1px solid var(--color-border);
}
.acc-hero-text { flex: 1 1 220px; min-width: 0; display: flex; flex-direction: column; gap: 8px; }
.acc-hero .acc-panel-title { font-size: 1.3rem; }
.acc-hero-btn { position: relative; overflow: hidden; min-height: 44px; padding: 0 18px; }
/* A switch in the page header (the dust cover), sized like the buttons beside it. */
.acc-hero-toggle {
  display: inline-flex; align-items: center; gap: 12px; min-height: 44px; padding: 0 14px;
  border: 1px solid var(--color-border); border-radius: var(--radius-small, 6px);
}
.acc-hero-toggle-text { display: flex; flex-direction: column; line-height: 1.15; }
.acc-hero-toggle-label { font-size: 0.85rem; font-weight: 600; color: var(--color-text-primary); }
.acc-hero-toggle-state { font-size: 0.72rem; color: var(--color-text-secondary); }
.acc-chips { display: flex; gap: 8px; flex-wrap: wrap; }
/* Hold to confirm: the fill grows across the button for a second. */
.acc-hero-btn--hold { display: inline-flex; flex-direction: column; align-items: center; justify-content: center; gap: 1px; touch-action: none; user-select: none; }
.acc-hold-fill { position: absolute; inset: 0 auto 0 0; background: color-mix(in srgb, var(--color-accent) 55%, transparent); pointer-events: none; }
.acc-hero-btn--hold .acc-btn-label, .acc-hold-hint { position: relative; }
.acc-hold-hint { font-size: 0.6rem; font-weight: 500; color: var(--color-accent); opacity: 0.7; line-height: 1; pointer-events: none; }
/* A second action in the page header: solid, but quieter than the primary one. */
.acc-hero-btn--plain {
  background: color-mix(in srgb, var(--color-text-secondary) 22%, var(--color-surface));
  border: 1px solid color-mix(in srgb, var(--color-text-secondary) 30%, transparent);
  color: var(--color-text-primary);
}
.acc-chip {
  padding: 4px 10px; border-radius: 999px; font-size: 0.75rem; font-weight: 600; white-space: nowrap;
  background: color-mix(in srgb, var(--color-text-secondary) 16%, transparent); color: var(--color-text-primary);
}
.acc-chip.acc-status--ok { background: rgba(40, 167, 69, 0.18); color: #3ecf8e; }
.acc-chip.acc-status--warn, .acc-chip--low { background: #e0a03022; color: #e0a030; }
.acc-chip.acc-status--off { color: var(--color-text-secondary); }

.acc-bring { position: relative; width: 68px; height: 68px; flex-shrink: 0; }
.acc-bring svg { width: 100%; height: 100%; transform: rotate(-90deg); }
.acc-bring circle { fill: none; stroke-width: 6; }
.acc-bring-track { stroke: color-mix(in srgb, var(--color-text-secondary) 22%, transparent); }
.acc-bring-arc { stroke: #3ecf8e; stroke-linecap: round; stroke-dasharray: 182.2; transition: stroke-dashoffset 0.6s ease; }
.acc-bring--low .acc-bring-arc { stroke: #e0a030; }
.acc-bring-text {
  position: absolute; inset: 0; display: grid; place-items: center;
  font-size: 0.95rem; font-weight: 700; color: var(--color-text-primary); font-variant-numeric: tabular-nums;
}

.acc-nav-meta { font-size: 0.75rem; font-weight: 600; color: var(--color-text-secondary); font-variant-numeric: tabular-nums; }
.acc-nav-btn:disabled { opacity: 0.45; cursor: default; }
.acc-note--flush { margin-top: 0; }
.acc-grid--device { margin-top: 12px; }

/* ---- Firmware update, the whole panel ---- */
.acc-update { flex: 1 1 auto; min-height: 0; display: flex; flex-direction: column; overflow-y: auto; }
.acc-update-head { display: flex; flex-direction: column; gap: 4px; padding: 18px 22px; border-bottom: 1px solid var(--color-border); }
.acc-update-head .acc-panel-title { font-size: 1.5rem; }
.acc-update-head .acc-panel-sub { font-size: 1rem; }
.acc-update-warn .acc-note-dim { opacity: 1; color: var(--color-text-secondary); }
.acc-update-body {
  flex: 1 1 auto; display: flex; align-items: center; justify-content: center; gap: 32px 44px; flex-wrap: wrap;
  padding: 28px 22px;
}
.acc-uring { position: relative; width: min(340px, 70vw); aspect-ratio: 1; flex-shrink: 0; }
.acc-uring > svg { width: 100%; height: 100%; transform: rotate(-90deg); }
.acc-uring circle { fill: none; }
.acc-uring-halo { stroke: var(--color-accent); stroke-width: 2; animation: acc-uring-glow 2.4s ease-in-out infinite; }
.acc-uring-track { stroke: color-mix(in srgb, var(--color-text-secondary) 22%, transparent); stroke-width: 16; }
.acc-uring-arc {
  stroke: var(--color-accent); stroke-width: 16; stroke-linecap: round; stroke-dasharray: 578.05;
  transition: stroke-dashoffset 0.25s linear, stroke 0.3s ease;
}
.acc-update--done .acc-uring-arc, .acc-update--done .acc-uring-halo { stroke: #3ecf8e; }
.acc-update--error .acc-uring-arc, .acc-update--error .acc-uring-halo { stroke: #dc3545; }
.acc-update--done .acc-uring-halo, .acc-update--error .acc-uring-halo { animation: none; opacity: 0.6; }
@keyframes acc-uring-glow { 0%, 100% { opacity: 0.3; } 50% { opacity: 0.9; } }
.acc-uring-text {
  position: absolute; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 4px;
}
.acc-uring-pct { font-size: 4.8rem; font-weight: 700; line-height: 1; color: var(--color-text-primary); font-variant-numeric: tabular-nums; }
.acc-uring-tick { color: #3ecf8e; }
.acc-uring-sub { min-height: 1.2em; font-size: 1.1rem; color: var(--color-text-secondary); }

.acc-update-side { flex: 1 1 400px; max-width: 520px; min-width: 0; display: flex; flex-direction: column; gap: 14px; }
.acc-step {
  display: flex; align-items: center; gap: 16px; padding: 18px 20px; border-radius: 14px;
  border: 1px solid var(--color-border); background: var(--color-surface);
}
.acc-step-mark {
  display: grid; place-items: center; width: 36px; height: 36px; border-radius: 50%; flex-shrink: 0;
  font-size: 1rem; font-weight: 700;
  background: color-mix(in srgb, var(--color-text-secondary) 20%, transparent); color: var(--color-text-secondary);
}
.acc-step-text { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
.acc-step-title { font-size: 1.15rem; font-weight: 600; color: var(--color-text-secondary); }
.acc-step-note { font-size: 0.95rem; color: var(--color-text-secondary); }
.acc-step--now { border-color: var(--color-accent); background: color-mix(in srgb, var(--color-accent) 12%, var(--color-surface)); }
.acc-step--now .acc-step-mark { background: var(--color-accent); color: #fff; }
.acc-step--now .acc-step-title, .acc-step--done .acc-step-title { color: var(--color-text-primary); }
.acc-step--done .acc-step-mark { background: rgba(40, 167, 69, 0.2); color: #3ecf8e; }
.acc-step--error { border-color: #dc3545; }
.acc-step--error .acc-step-mark { background: rgba(220, 53, 69, 0.2); color: #dc3545; }
.acc-update-msg { margin: 2px 0 0; font-size: 1rem; color: var(--color-text-secondary); }
.acc-update-msg--error { color: #dc3545; }
.acc-update-warn {
  margin: 0; padding: 16px 18px; border-radius: 14px; font-size: 0.95rem; line-height: 1.45;
  background: var(--color-surface); border: 1px solid var(--color-border); color: var(--color-text-primary);
}
@media (prefers-reduced-motion: reduce) {
  .acc-uring-halo { animation: none; }
  .acc-uring-arc, .acc-bring-arc { transition: none; }
}
</style>
