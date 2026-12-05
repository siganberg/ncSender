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
  <div class="tools-tab">
    <div class="tools-content">
      <div class="tools-inner-content">
        <!-- Header with search and actions -->
        <div class="tools-header">
        <!-- One box for every column: see tool-search.ts for what it reads. -->
        <div class="tool-search-wrap">
          <input
            type="search"
            v-autofocus-search
            class="tool-search"
            v-model="searchQuery"
            autocomplete="off"
            spellcheck="false"
            placeholder='Search tools: ball, 6mm, 1/4", <4mm, t12'
          >
          <span v-if="searchQuery" class="tool-search__count">{{ filteredTools.length }} of {{ tools.length }}</span>
          <button v-if="searchQuery" type="button" class="tool-search__clear" aria-label="Clear search" @click="searchQuery = ''"><svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M18 6L6 18M6 6l12 12" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round"/></svg></button>
        </div>
        <button class="import-export-button" @click="importTools">Import</button>
        <button class="import-export-button" @click="exportTools">{{ isKiosk ? 'Save' : 'Export' }}</button>
        <button class="btn btn-primary" @click="addNewTool">Add Tool</button>
        <!-- How the search was read, a chip per term. -->
        <div v-if="searchTerms.length" class="tool-search-chips">
          <span
            v-for="(term, i) in searchTerms"
            :key="i"
            class="tool-search-chip"
            :class="{ 'tool-search-chip--unread': term.kind === 'unread' }"
          ><b>{{ chipLabel(term) }}</b>{{ chipValue(term) }}</span>
        </div>
      </div>


      <!-- Table container with empty state -->
      <div v-if="filteredTools.length === 0" class="empty-state">
        <div class="empty-state-text">{{ searchTerms.length ? 'No tools match' : 'No tools found' }}</div>
        <div class="empty-state-hint">{{ searchTerms.length ? 'The chips above show how the search was read.' : 'Click "Add Tool" to add your first tool' }}</div>
      </div>

      <!-- Tools table -->
      <div v-else ref="tableContainer" class="tools-table-container">
        <table class="tools-table">
        <thead>
          <tr>
            <th class="col-tool-id">
              <button class="sort-header" @click="toggleSort('toolId')">
                <span>Tool ID</span>
                <svg v-if="sortBy === 'toolId'" class="sort-icon" :class="{ 'sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                  <polyline points="18 15 12 9 6 15"/>
                </svg>
              </button>
            </th>
            <th class="col-description">
              <button class="sort-header" @click="toggleSort('name')">
                <span>Description</span>
                <svg v-if="sortBy === 'name'" class="sort-icon" :class="{ 'sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                  <polyline points="18 15 12 9 6 15"/>
                </svg>
              </button>
            </th>
            <th class="col-type">
              <button class="sort-header" @click="toggleSort('type')">
                <span>Type</span>
                <svg v-if="sortBy === 'type'" class="sort-icon" :class="{ 'sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                  <polyline points="18 15 12 9 6 15"/>
                </svg>
              </button>
            </th>
            <th class="col-diameter">
              <button class="sort-header" @click="toggleSort('diameter')">
                <span>Diameter ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})</span>
                <svg v-if="sortBy === 'diameter'" class="sort-icon" :class="{ 'sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                  <polyline points="18 15 12 9 6 15"/>
                </svg>
              </button>
            </th>
            <th class="col-tlo">
              <button class="sort-header" @click="toggleSort('tlo')">
                <span>TLO ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})</span>
                <svg v-if="sortBy === 'tlo'" class="sort-icon" :class="{ 'sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                  <polyline points="18 15 12 9 6 15"/>
                </svg>
              </button>
            </th>
            <th class="col-actions">Actions</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="tool in filteredTools" :key="tool.id" :data-tool-id="tool.id">
            <td class="col-tool-id">
              <div class="tool-id-cell tool-id-cell--clickable" @click.stop="openSlotSelector(tool, $event)">
                <span class="tool-id-text" :class="{ 'search-hit': isHit(tool, 'id') }">{{ tool.toolId }}</span>
                <span v-if="hasSlot(tool)" class="tool-number-badge">{{ slotLabel(tool.toolNumber!) }}</span>
                <span v-else-if="(props.toolCount || 0) > 0" class="tool-slot-placeholder">No Slot</span>
              </div>
            </td>
            <td class="col-description"><template v-for="(part, i) in markText(tool.name)" :key="i"><mark v-if="part.hit" class="search-hit">{{ part.text }}</mark><template v-else>{{ part.text }}</template></template></td>
            <td class="col-type"><template v-for="(part, i) in markText(formatType(tool.type))" :key="i"><mark v-if="part.hit" class="search-hit">{{ part.text }}</mark><template v-else>{{ part.text }}</template></template></td>
            <td class="col-diameter"><span :class="{ 'search-hit': isHit(tool, 'diameter') }">{{ formatCoordinate(tool.diameter, appStore.unitsPreference.value) }}</span></td>
            <td class="col-tlo"><span :class="{ 'search-hit': isHit(tool, 'tlo') }">{{ formatCoordinate(tool.offsets.tlo, appStore.unitsPreference.value) }}</span></td>
            <td class="col-actions">
              <div class="tool-actions">
                <template v-if="loadOffered">
                  <span v-if="isLoaded(tool)" class="tool-loaded-pill">In spindle</span>
                  <button
                    v-else
                    class="btn btn-primary tool-load-btn"
                    :disabled="!!loadBlocked(tool)"
                    :title="loadBlocked(tool) || `Load this tool: M6 T${loadNumber(tool)}`"
                    @click="askLoadTool(tool)"
                  >Load</button>
                </template>
                <button class="tool-icon-btn" :title="'Edit'" :aria-label="'Edit'" @click="editTool(tool)"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 20h4l10.5-10.5a2.1 2.1 0 0 0-3-3L5 17v3z"></path><path d="M14 8l3 3"></path></svg></button>
                <button class="tool-icon-btn tool-icon-btn--danger" :title="'Delete'" :aria-label="'Delete'" @click="deleteTool(tool)"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 7h16"></path><path d="M9 7V4h6v3"></path><path d="M6.5 7l1 13h9l1-13"></path><path d="M10 11v6M14 11v6"></path></svg></button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>

        <!-- Slot Carousel Section -->
        <div v-if="toolCount && toolCount > 0" class="slot-carousel-section">
          <button
            v-if="toolCount > visibleSlots"
            class="slot-carousel-btn slot-carousel-btn--left"
            @click="scrollSlotsLeft"
            :disabled="slotScrollOffset === 0"
          >
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" xmlns="http://www.w3.org/2000/svg">
              <path d="M15 18L9 12L15 6" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
            </svg>
          </button>
          <div class="slot-carousel-container">
            <div
              v-for="slotNum in visibleSlotRange"
              :key="slotNum"
              class="slot-box"
              :class="{ 'slot-box--assigned': getToolForSlot(slotNum), 'slot-box--clickable': getToolForSlot(slotNum) }"
              @click="scrollToToolInSlot(slotNum)"
            >
              <div class="slot-box-content">
                <span v-if="getToolForSlot(slotNum)" class="slot-tool-id">#{{ getToolForSlot(slotNum).toolId }}</span>
                <span v-else class="slot-empty">—</span>
              </div>
              <div class="slot-box-label">SLOT{{ slotNum }}</div>
            </div>
            <div
              v-if="probeSlot"
              class="slot-box slot-box--probe"
              :class="{ 'slot-box--assigned': getToolForSlot(probeSlot), 'slot-box--clickable': getToolForSlot(probeSlot) }"
              @click="scrollToToolInSlot(probeSlot)"
            >
              <div class="slot-box-content">
                <span v-if="getToolForSlot(probeSlot)" class="slot-tool-id">#{{ getToolForSlot(probeSlot).toolId }}</span>
                <span v-else class="slot-empty">—</span>
              </div>
              <div class="slot-box-label">PROBE</div>
            </div>
          </div>
          <button
            v-if="toolCount > visibleSlots"
            class="slot-carousel-btn slot-carousel-btn--right"
            @click="scrollSlotsRight"
            :disabled="slotScrollOffset >= toolCount - visibleSlots"
          >
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" xmlns="http://www.w3.org/2000/svg">
              <path d="M9 18L15 12L9 6" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
            </svg>
          </button>
        </div>

        <!-- Footer with tool count and controls -->
        <div class="tools-footer">
          <div class="tools-footer-content">
            <div class="tools-footer-row">
              <div class="tool-count">{{ tools.length }} tool{{ tools.length !== 1 ? 's' : '' }} total</div>
            </div>
            <div v-if="storagePath" class="tools-storage-info" :title="storagePath">
              Storage: <em>{{ storagePath }}</em>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- Tool Form Modal -->
    <div v-if="showToolForm" class="modal-overlay" @click.self="closeToolForm">
      <div class="modal-content">
        <div class="modal-header">{{ editingTool ? 'Edit Tool' : 'Add Tool' }}</div>
        <form @submit.prevent="saveTool" class="modal-form">
          <div class="modal-body">
            <!-- Tool ID and Assigned To T# -->
            <div class="form-row">
              <div class="form-group">
                <label class="form-label required">Tool ID</label>
                <input
                  type="number"
                  class="form-input"
                  :class="{ 'form-input--error': toolIdError }"
                  v-model.number="toolForm.toolId"
                  min="1"
                  step="1"
                  placeholder="e.g., 1, 2, 3..."
                  required
                >
                <div v-if="toolIdError" class="form-error-inline">{{ toolIdError }}</div>
              </div>
              <div v-if="maxToolCount > 0 || probeSlot" class="form-group">
                <label class="form-label">Assign to Magazine</label>
                <select class="form-select" v-model="toolForm.toolNumber">
                  <option :value="null">None (Not in magazine)</option>
                  <option
                    v-for="num in maxToolCount"
                    :key="num"
                    :value="num"
                  >
                    Slot{{ num }}{{ getToolNumberInfo(num) }}
                  </option>
                  <option v-if="probeSlot" :value="probeSlot">
                    Probe (T{{ probeSlot }}){{ getToolNumberInfo(probeSlot) }}
                  </option>
                </select>
              </div>
            </div>

            <!-- Tool Name -->
            <div class="form-group">
              <label class="form-label required">Tool Name / Description</label>
              <input
                type="text"
                class="form-input"
                v-model="toolForm.name"
                placeholder="e.g., 1/4in Flat Endmill"
                required
              >
              <div v-if="formErrors.name" class="form-error">{{ formErrors.name }}</div>
            </div>

            <!-- Tool Type -->
            <div class="form-group">
              <label class="form-label required">Tool Type</label>
              <select class="form-select" v-model="toolForm.type" required>
                <option v-for="t in TOOL_TYPES" :key="t.value" :value="t.value">{{ t.label }}</option>
              </select>
              <div v-if="neverSpins(toolForm.type)" class="form-note">The spindle never starts with this tool loaded: M3/M4 is refused, and a job that starts the spindle stops.</div>
            </div>

            <!-- Diameter and TLO -->
            <div class="form-row">
              <div class="form-group">
                <label class="form-label required">Diameter ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})</label>
                <UnitInput
                  v-model="toolForm.diameter"
                  :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
                  class="form-input"
                  :placeholder="diameterPlaceholder"
                  required
                />
                <div v-if="formErrors.diameter" class="form-error">{{ formErrors.diameter }}</div>
                <div v-else-if="diameterNote" class="form-note">{{ diameterNote }}</div>
              </div>
              <div class="form-group">
                <label class="form-label">TLO ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})</label>
                <UnitInput
                  v-model="toolForm.offsets.tlo"
                  :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
                  class="form-input"
                  :placeholder="tloPlaceholder"
                />
              </div>
            </div>

            <!-- TLS X/Y/Z Offsets -->
            <div class="form-row form-row-3">
              <div class="form-group">
                <label class="form-label">
                  TLS X Offset ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})
                  <InfoTooltip text="Shifts where the tool-length probe is performed on the X axis for this specific tool. Use when the tool sits off spindle center (e.g. a laser or camera module mounted alongside the spindle)." />
                </label>
                <UnitInput
                  v-model="toolForm.offsets.x"
                  :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
                  class="form-input"
                  :placeholder="tloPlaceholder"
                />
              </div>
              <div class="form-group">
                <label class="form-label">
                  TLS Y Offset ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})
                  <InfoTooltip text="Shifts where the tool-length probe is performed on the Y axis for this specific tool. Use when the tool sits off spindle center (e.g. a laser or camera module mounted alongside the spindle)." />
                </label>
                <UnitInput
                  v-model="toolForm.offsets.y"
                  :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
                  class="form-input"
                  :placeholder="tloPlaceholder"
                />
              </div>
              <div class="form-group">
                <label class="form-label">
                  TLS Z Offset ({{ getDistanceUnitLabel(appStore.unitsPreference.value) }})
                  <InfoTooltip text="Per-tool adjustment to the probe start height, added on top of the plugin's Seek Start Z. Positive raises the start (further from the toolsetter — safer for long tools). Negative lowers it (closer to the toolsetter — for short tools that wouldn't reach from the default start height)." />
                </label>
                <UnitInput
                  v-model="toolForm.offsets.z"
                  :unit="getDistanceUnitLabel(appStore.unitsPreference.value)"
                  class="form-input"
                  :placeholder="tloPlaceholder"
                />
              </div>
            </div>

            <!-- Notes -->
            <div class="form-group">
              <label class="form-label">Notes</label>
              <textarea
                class="form-textarea"
                v-model="toolForm.metadata.notes"
                placeholder="Any additional information about this tool..."
              ></textarea>
            </div>

            <!-- SKU -->
            <div class="form-group">
              <label class="form-label">SKU / Part Number</label>
              <input
                type="text"
                class="form-input"
                v-model="toolForm.metadata.sku"
                placeholder="e.g., MANUFACTURER-12345"
              >
            </div>
          </div>

          <!-- Footer -->
          <div class="modal-footer">
            <button type="button" class="btn btn-secondary" @click="closeToolForm">Cancel</button>
            <button type="submit" class="btn btn-primary" :disabled="hasFormErrors">{{ editingTool ? 'Save Changes' : 'Add Tool' }}</button>
          </div>
        </form>
      </div>
    </div>

    <!-- Hidden file input for import -->
    <input
      ref="importFileInput"
      type="file"
      accept=".json"
      style="display: none"
      @change="handleImport"
    >

    <!-- Save Error Dialog -->
    <!-- Above the tool form overlay (z-index 99999) -->
    <Dialog v-if="showSaveErrorDialog" @close="showSaveErrorDialog = false" :show-header="false" size="small" :z-index="100000">
      <ConfirmPanel
        title="Error Saving Tool"
        :message="saveErrorMessage"
        :show-cancel="false"
        confirm-text="OK"
        variant="primary"
        @confirm="showSaveErrorDialog = false"
      />
    </Dialog>

    <!-- Load Confirmation Dialog -->
    <Dialog v-if="loadToolRef" @close="loadToolRef = null" :show-header="false" size="small">
      <ConfirmPanel
        :title="'Load this tool?'"
        :subject-id="`T${loadToolNumber}`"
        :subject-name="loadToolRef.name || `T${loadToolNumber}`"
        :message="`This sends M6 T${loadToolNumber} and closes Settings. The machine moves to change the tool.`"
        :show-cancel="true"
        :confirm-text="`Load T${loadToolNumber}`"
        :cancel-text="'Cancel'"
        variant="primary"
        @confirm="confirmLoadTool"
        @cancel="loadToolRef = null"
      />
    </Dialog>

    <!-- Delete Confirmation Dialog -->
    <Dialog v-if="showDeleteConfirmDialog" @close="showDeleteConfirmDialog = false" :show-header="false" size="small">
      <ConfirmPanel
        title="Delete this tool?"
        :subject-id="`T${deleteToolRef?.toolId}`"
        :subject-name="deleteToolRef?.name || `T${deleteToolRef?.toolId}`"
        :subject-detail="deleteToolDetail"
        message="This can't be undone."
        :show-cancel="true"
        :confirm-text="`Delete T${deleteToolRef?.toolId}`"
        cancel-text="Keep it"
        variant="danger"
        @confirm="confirmDeleteTool"
        @cancel="showDeleteConfirmDialog = false"
      />
    </Dialog>

    <!-- Delete Error Dialog -->
    <Dialog v-if="showDeleteErrorDialog" @close="showDeleteErrorDialog = false" :show-header="false" size="small">
      <ConfirmPanel
        title="Error Deleting Tool"
        :message="deleteErrorMessage"
        :show-cancel="false"
        confirm-text="OK"
        variant="primary"
        @confirm="showDeleteErrorDialog = false"
      />
    </Dialog>

    <!-- Export Warning Dialog -->
    <Dialog v-if="showExportWarningDialog" @close="showExportWarningDialog = false" :show-header="false" size="small">
      <ConfirmPanel
        title="No Tools to Export"
        message="There are no tools in your library to export."
        :show-cancel="false"
        confirm-text="OK"
        variant="primary"
        @confirm="showExportWarningDialog = false"
      />
    </Dialog>

    <!-- Import Error Dialog -->
    <Dialog v-if="showImportErrorDialog" @close="showImportErrorDialog = false" :show-header="false" size="small">
      <ConfirmPanel
        title="Import Error"
        :message="importErrorMessage"
        :show-cancel="false"
        confirm-text="OK"
        variant="primary"
        @confirm="showImportErrorDialog = false"
      />
    </Dialog>

    <!-- Import Conflict Dialog -->
    <Dialog v-if="showImportConflictDialog" @close="showImportConflictDialog = false" :show-header="false" size="small">
      <ConfirmPanel
        title="Confirm Import"
        :message="importConflictMessage"
        :show-cancel="true"
        confirm-text="Replace and Import"
        cancel-text="Cancel"
        variant="primary"
        @confirm="confirmImportWithConflicts"
        @cancel="showImportConflictDialog = false"
      />
    </Dialog>

    <!-- Import Success Dialog -->
    <Dialog v-if="showImportSuccessDialog" @close="showImportSuccessDialog = false" :show-header="false" size="small">
      <ConfirmPanel
        title="Import Successful"
        :message="importSuccessMessage"
        :show-cancel="false"
        confirm-text="OK"
        variant="primary"
        @confirm="showImportSuccessDialog = false"
      />
    </Dialog>

    <!-- Slot Selector Popup -->
    <Teleport to="body">
      <div v-if="showSlotSelector" class="slot-selector-overlay" @click="onSlotOverlayClick">
        <div
          ref="slotSelectorPopup"
          class="slot-selector-popup"
          :class="`slot-selector-popup--${slotSelectorSide}`"
          :style="{ ...slotSelectorPosition, '--slot-columns': slotSelectorColumns }"
          @click.stop
        >
          <div class="slot-selector-header">
            <b>Put T{{ slotSelectorTool?.toolId }} in</b>
            <span>{{ slotSelectorTool?.name }}</span>
          </div>
          <div class="slot-selector-grid slot-selector-grid--slots">
            <button
              v-for="num in (toolCount || 0)"
              :key="num"
              type="button"
              class="slot-selector-tile"
              :class="{
                'slot-selector-tile--active': slotSelectorTool?.toolNumber === num,
                'slot-selector-tile--empty': !getToolForSlot(num)
              }"
              @click="selectSlot(num)"
            >
              <span class="slot-selector-tile-label">Slot {{ num }}</span>
              <span class="slot-selector-tile-tool">{{ getToolForSlot(num) ? `T${getToolForSlot(num)?.toolId}` : 'Empty' }}</span>
            </button>
          </div>
          <div class="slot-selector-grid">
            <button
              v-if="probeSlot"
              type="button"
              class="slot-selector-tile"
              :class="{
                'slot-selector-tile--active': slotSelectorTool?.toolNumber === probeSlot,
                'slot-selector-tile--empty': !getToolForSlot(probeSlot)
              }"
              @click="selectSlot(probeSlot)"
            >
              <span class="slot-selector-tile-label">Probe</span>
              <span class="slot-selector-tile-tool">{{ getToolForSlot(probeSlot) ? `T${getToolForSlot(probeSlot)?.toolId}` : 'Empty' }}</span>
            </button>
            <button
              type="button"
              class="slot-selector-tile slot-selector-tile--none"
              :class="{ 'slot-selector-tile--active': slotSelectorTool?.toolNumber == null }"
              :style="{ gridColumn: probeSlot ? '2 / -1' : '1 / -1' }"
              @click="selectSlot(null)"
            >Not in the magazine</button>
          </div>
        </div>
      </div>
    </Teleport>

    <!-- Save-to-drive picker (kiosk mode) -->
    <FileBrowserDialog
      v-if="showDrivePicker"
      title="Save tool library to external drive"
      mode="save"
      :extensions="['.json']"
      :default-filename="toolsExportFilename"
      :on-submit="saveToolsToPath"
      @close="showDrivePicker = false"
      @done="onToolsSavedToDrive"
    />

    <!-- Open-from-drive picker (kiosk mode) -->
    <FileBrowserDialog
      v-if="showImportPicker"
      title="Import tool library from external drive"
      mode="open"
      :extensions="['.json']"
      :on-submit="importToolsFromPath"
      @close="showImportPicker = false"
      @done="showImportPicker = false"
    />
  </div>
</template>

<script setup lang="ts">
import { ref, computed, nextTick, onMounted, onUnmounted, watch } from 'vue';
import { pushEscapeHandler } from '@/lib/escape-stack';
import { vAutofocusSearch } from '@/lib/autofocus-search';
import { api } from '../../lib/api.js';
import Dialog from '../../components/Dialog.vue';
import ConfirmPanel from '../../components/ConfirmPanel.vue';
import FileBrowserDialog from '../../components/FileBrowserDialog.vue';
import InfoTooltip from '../../components/InfoTooltip.vue';
import UnitInput from '@/components/UnitInput.vue';
import { useKioskDetection } from '../../composables/useKioskDetection';
import { formatCoordinate, getDistanceUnitLabel } from '@/lib/units';
import { useAppStore } from '@/composables/use-app-store';
import { TOOL_TYPES, toolTypeLabel, neverSpins } from './tool-types';
import { highlightParts, matchTool, parseToolSearch, type SearchCell, type SearchTerm } from './tool-search';
import { ensureHomed } from '@/composables/useUnhomedGuard';

const { isKiosk } = useKioskDetection();
const showDrivePicker = ref(false);
const showImportPicker = ref(false);
const toolsExportFilename = computed(() => `tool-library-${new Date().toISOString().split('T')[0]}.json`);

interface Tool {
  id: number;
  toolId: number;
  toolNumber: number | null;
  name: string;
  type: string;
  diameter: number;
  offsets: {
    tlo: number;
    x: number;
    y: number;
    z: number;
  };
  metadata: {
    notes: string;
    image: string;
    sku: string;
  };
  dimensions?: {
    flute_length: number | null;
    overall_length: number | null;
    taper_angle: number | null;
    radius: number | null;
    stickout: number | null;
  };
  specs?: {
    material: string | null;
    coating: string | null;
  };
  life?: {
    enabled: boolean;
    total_minutes: number | null;
    used_minutes: number;
    remaining_minutes: number | null;
    usage_count: number;
  };
}

type SortField = 'toolId' | 'name' | 'type' | 'diameter' | 'tlo';
type SortOrder = 'asc' | 'desc';

const props = defineProps<{
  maxToolCount?: number;
  toolCount?: number;
  showManualButton?: boolean;
  showTlsButton?: boolean;
  showProbeButton?: boolean;
  // Tool number the Probe legend button loads (tool.probeToolNumber).
  // When the Probe button is on, this number is offered as a "Probe" slot
  // so the probe can live in the library and keep a TLO like any tool.
  probeToolNumber?: number;
  toolCountDisabled?: boolean;
  toolSourceName?: string | null;
}>();

const emit = defineEmits<{
  close: [];
  'update:toolCount': [value: number];
  'update:showManualButton': [value: boolean];
  'update:showTlsButton': [value: boolean];
  'update:showProbeButton': [value: boolean];
}>();

// App store for units preference
const appStore = useAppStore();

// Computed
// No magazine (e.g. the Manual Tool Changer) means no slots to offer.
const maxToolCount = computed(() => props.maxToolCount ?? 0);
// The probe's slot number, or null when there is no Probe button.
const probeSlot = computed<number | null>(() => (props.showProbeButton ? (props.probeToolNumber || 99) : null));
// A slot outside the current magazine (left from a bigger one, or from a
// tool changer that is now off) isn't shown; it is kept, so it comes back
// with the magazine.
const hasSlot = (tool: Tool) =>
  tool.toolNumber !== null
  && (tool.toolNumber === probeSlot.value || tool.toolNumber <= (props.toolCount || 0));
const slotLabel = (num: number) => (num === probeSlot.value ? 'Probe' : `Slot${num}`);

// What M6 T<n> loads, from the server (Tool Numbering: slot or Tool ID).
const activeTools = ref<{ id: number; toolId: number | null }[]>([]);
const loadActiveTools = async (): Promise<boolean> => {
  try {
    const response = await fetch(`${api.baseUrl}/api/tools/active`);
    if (!response.ok) return false;
    activeTools.value = await response.json();
    return true;
  } catch (error) {
    console.error('Error loading active tools:', JSON.stringify(String(error)));
    return false;
  }
};
let offToolsUpdated: (() => void) | null = null;
const loadOffered = computed(() =>
  ((props.toolCount || 0) > 0 || !!props.toolSourceName) && activeTools.value.some(a => a.id > 0));
const loadNumber = (tool: Tool): number | null =>
  activeTools.value.find(a => a.id === tool.id)?.toolId ?? null;
const isLoaded = (tool: Tool) => {
  const n = loadNumber(tool);
  return n !== null && n > 0 && appStore.status.tool === n;
};
const loadBlocked = (tool: Tool): string => {
  if (!appStore.isConnected.value) return 'Connect to the machine to load a tool';
  if (!appStore.hasFullControl.value) return 'This screen can\'t control the machine';
  if (appStore.isJobRunning.value || appStore.serverState.jobLoaded?.status === 'paused') return 'A job is running or paused';
  const status = appStore.senderStatus.value;
  if (status !== 'idle' && status !== 'homing-required') return `The machine is busy (${status})`;
  const n = loadNumber(tool);
  if (n === null) return 'No T number loads this tool: with Slot numbering, assign it a slot';
  if (activeTools.value.filter(a => a.toolId === n).length > 1) return `More than one tool has Tool ID ${n}: give each its own`;
  if (isLoaded(tool)) return 'This tool is in the spindle';
  return '';
};
const loadToolRef = ref<Tool | null>(null);
const loadToolNumber = ref<number | null>(null);
const askLoadTool = (tool: Tool) => {
  if (loadBlocked(tool)) return;
  loadToolNumber.value = loadNumber(tool);
  loadToolRef.value = tool;
};
// Sends only the T number that was confirmed, and only while it still
// loads this tool.
const confirmLoadTool = async () => {
  const tool = loadToolRef.value;
  const n = loadToolNumber.value;
  loadToolRef.value = null;
  if (!tool || n === null) return;
  const stillLoads = () => !loadBlocked(tool) && loadNumber(tool) === n;
  if (!(await loadActiveTools()) || !stillLoads()) return;
  emit('close');
  if (!(await ensureHomed('M6'))) return;
  if (!(await loadActiveTools()) || !stillLoads()) return;
  try {
    await api.triggerToolChange(n);
  } catch (error) {
    console.error('[ToolsTab] Failed to load tool:', JSON.stringify({ tool: n, error: String(error) }));
  }
};
const diameterPlaceholder = computed(() => appStore.unitsPreference.value === 'imperial' ? '0.2500' : '6.350');
const tloPlaceholder = computed(() => appStore.unitsPreference.value === 'imperial' ? '0.0000' : '0.000');

// State
const tools = ref<Tool[]>([]);
const storagePath = ref('');
const searchQuery = ref('');
const sortBy = ref<SortField>('toolId');
const sortOrder = ref<SortOrder>('asc');
const showToolForm = ref(false);
const editingTool = ref<Tool | null>(null);
const importFileInput = ref<HTMLInputElement | null>(null);
const tableContainer = ref<HTMLElement | null>(null);
const formErrors = ref<Record<string, string>>({});

// Dialog state
const showSaveErrorDialog = ref(false);
const saveErrorMessage = ref('');
const showDeleteConfirmDialog = ref(false);
const deleteToolRef = ref<Tool | null>(null);
// The tool's row, for the delete prompt: "Ø 6.350 mm · TLO -52.104".
const deleteToolDetail = computed(() => {
  const tool = deleteToolRef.value;
  if (!tool) return '';
  const units = appStore.unitsPreference.value;
  return `Ø ${formatCoordinate(tool.diameter, units)} ${getDistanceUnitLabel(units)} · TLO ${formatCoordinate(tool.offsets.tlo, units)}`;
});
const showDeleteErrorDialog = ref(false);
const deleteErrorMessage = ref('');
const showExportWarningDialog = ref(false);
const showImportErrorDialog = ref(false);
const importErrorMessage = ref('');
const showImportConflictDialog = ref(false);
const importConflictMessage = ref('');
const importConflictTools = ref<Tool[]>([]);
const showImportSuccessDialog = ref(false);
const importSuccessMessage = ref('');

// Slot carousel state
const slotScrollOffset = ref(0);
const visibleSlots = 18;

// Slot selector popup state
const showSlotSelector = ref(false);
const slotSelectorTool = ref<Tool | null>(null);
const slotSelectorPopup = ref<HTMLElement | null>(null);
const slotSelectorPosition = ref<Record<string, string>>({});
const slotSelectorSide = ref<'right' | 'below' | 'above'>('right');
const slotSelectorColumns = computed(() => {
  const count = props.toolCount || 0;
  return count > 8 ? 6 : count === 5 || count === 6 ? 3 : 4;
});

// Tool form data
const defaultToolForm = () => ({
  id: 0,
  toolId: 0,
  toolNumber: null as number | null,
  name: '',
  type: 'flat',
  diameter: 0,
  offsets: {
    tlo: 0,
    x: 0,
    y: 0,
    z: 0
  },
  metadata: {
    notes: '',
    image: '',
    sku: ''
  },
  dimensions: {
    flute_length: null,
    overall_length: null,
    taper_angle: null,
    radius: null,
    stickout: null
  },
  specs: {
    material: null,
    coating: null
  },
  life: {
    enabled: false,
    total_minutes: null,
    used_minutes: 0,
    remaining_minutes: null,
    usage_count: 0
  }
});

const toolForm = ref(defaultToolForm());

// The search box: what was typed, read into terms; the cells each tool
// matched, to highlight them; and what a chip says about a term.
const searchTerms = computed(() => parseToolSearch(searchQuery.value, appStore.unitsPreference.value, (type) => formatType(type)));
const searchCells = computed(() => new Map(tools.value.map(tool => [tool.id, matchTool(tool, searchTerms.value)])));
const isHit = (tool: Tool, cell: SearchCell) => searchTerms.value.length > 0 && !!searchCells.value.get(tool.id)?.has(cell);
const markText = (text: string) => highlightParts(text, searchTerms.value);
const CHIP_LABELS: Record<SearchTerm['kind'], string> = {
  text: 'Text', id: 'Tool ID', diameter: 'Diameter', idOrDiameter: 'Tool ID or diameter',
  tloSet: 'TLO', tloNotSet: 'TLO', unread: 'Read as text',
};
const chipLabel = (term: SearchTerm) => CHIP_LABELS[term.kind];
const chipValue = (term: SearchTerm) => (term.kind === 'tloSet' ? 'set' : term.kind === 'tloNotSet' ? 'not set' : term.value);

// Computed
const filteredTools = computed(() => {
  let result = tools.value;

  // Filter by search: every term must match
  if (searchTerms.value.length) {
    result = result.filter(tool => matchTool(tool, searchTerms.value) !== null);
  }

  // Sort based on current sort settings
  result = [...result].sort((a, b) => {
    let comparison = 0;

    if (sortBy.value === 'toolId') {
      comparison = a.toolId - b.toolId;
    } else if (sortBy.value === 'name') {
      comparison = a.name.localeCompare(b.name);
    } else if (sortBy.value === 'type') {
      comparison = a.type.localeCompare(b.type);
    } else if (sortBy.value === 'diameter') {
      comparison = a.diameter - b.diameter;
    } else if (sortBy.value === 'tlo') {
      comparison = a.offsets.tlo - b.offsets.tlo;
    }

    return sortOrder.value === 'asc' ? comparison : -comparison;
  });

  return result;
});

// Real-time Tool ID validation
const toolIdError = computed(() => {
  if (!toolForm.value.toolId || toolForm.value.toolId < 1) {
    return 'Tool ID must be a positive number';
  }

  // Check for duplicate Tool ID (excluding current tool when editing)
  const existingTool = tools.value.find(t =>
    t.toolId === toolForm.value.toolId && t.id !== editingTool.value?.id
  );
  if (existingTool) {
    return `Tool ID ${toolForm.value.toolId} is already in use`;
  }

  return null;
});

// Check if form has validation errors
const hasFormErrors = computed(() => {
  return !!toolIdError.value;
});

// Slot carousel computed
const visibleSlotRange = computed(() => {
  const count = props.toolCount || 0;
  if (count === 0) return [];

  const start = slotScrollOffset.value + 1;
  const end = Math.min(slotScrollOffset.value + visibleSlots, count);
  const range: number[] = [];
  for (let i = start; i <= end; i++) {
    range.push(i);
  }
  return range;
});

const getToolForSlot = (slotNum: number) => {
  return tools.value.find(t => t.toolNumber === slotNum);
};

const scrollSlotsLeft = () => {
  if (slotScrollOffset.value > 0) {
    slotScrollOffset.value = Math.max(0, slotScrollOffset.value - 1);
  }
};

const scrollSlotsRight = () => {
  const count = props.toolCount || 0;
  if (slotScrollOffset.value < count - visibleSlots) {
    slotScrollOffset.value = Math.min(count - visibleSlots, slotScrollOffset.value + 1);
  }
};

const scrollToToolInSlot = (slotNum: number) => {
  const tool = getToolForSlot(slotNum);
  if (!tool || !tableContainer.value) return;

  const row = tableContainer.value.querySelector(`tr[data-tool-id="${tool.id}"]`);
  if (row) {
    row.scrollIntoView({ behavior: 'smooth', block: 'center' });
    // Brief highlight effect
    row.classList.add('highlight-row');
    setTimeout(() => row.classList.remove('highlight-row'), 1500);
  }
};

// Beside the Tool ID with its caret on it, moved up or down to stay on screen.
// Where there's no room beside it (portrait), below or above it. More slots
// than fit scroll.
const openSlotSelector = async (tool: Tool, event: MouseEvent) => {
  // The number and its slot badge: the cell around them is much wider.
  const range = document.createRange();
  range.selectNodeContents(event.currentTarget as HTMLElement);
  const rect = range.getBoundingClientRect();
  slotSelectorTool.value = tool;
  slotSelectorPosition.value = { visibility: 'hidden' };
  showSlotSelector.value = true;
  await nextTick();
  const popup = slotSelectorPopup.value;
  if (!popup) return;
  const gap = 12, margin = 8, corner = 20;
  const width = popup.offsetWidth, height = popup.offsetHeight;
  const clamp = (value: number, min: number, max: number) => Math.max(min, Math.min(value, max));
  if (rect.right + gap + width + margin <= window.innerWidth) {
    const shown = Math.min(height, window.innerHeight - 2 * margin);
    const middle = rect.top + rect.height / 2;
    const top = clamp(middle - shown / 2, margin, window.innerHeight - margin - shown);
    slotSelectorSide.value = 'right';
    slotSelectorPosition.value = {
      left: `${rect.right + gap}px`,
      top: `${top}px`,
      maxHeight: `${shown}px`,
      '--caret': `${clamp(middle - top, corner, shown - corner)}px`
    };
  } else {
    const below = window.innerHeight - rect.bottom - gap - margin;
    const above = rect.top - gap - margin;
    const opensBelow = height <= below || below >= above;
    const left = clamp(rect.left - corner, margin, window.innerWidth - width - margin);
    slotSelectorSide.value = opensBelow ? 'below' : 'above';
    slotSelectorPosition.value = {
      left: `${left}px`,
      maxHeight: `${opensBelow ? below : above}px`,
      '--caret': `${clamp(rect.left + rect.width / 2 - left, corner, width - corner)}px`,
      ...(opensBelow ? { top: `${rect.bottom + gap}px` } : { bottom: `${window.innerHeight - rect.top + gap}px` })
    };
  }
  await nextTick();
  popup.querySelector('.slot-selector-grid--slots .slot-selector-tile--active')?.scrollIntoView({ block: 'nearest' });
};

const closeSlotSelector = () => {
  showSlotSelector.value = false;
  slotSelectorTool.value = null;
};

// A click outside closes it; on another tool's ID it moves there instead.
const onSlotOverlayClick = (event: MouseEvent) => {
  const openId = slotSelectorTool.value?.id;
  closeSlotSelector();
  const cell = document.elementsFromPoint(event.clientX, event.clientY)
    .find((el) => !el.closest('.slot-selector-overlay'))?.closest<HTMLElement>('.tool-id-cell--clickable');
  if (cell && cell.closest('tr')?.dataset.toolId !== String(openId)) cell.click();
};

const selectSlot = async (slotNum: number | null) => {
  if (!slotSelectorTool.value) return;

  const tool = slotSelectorTool.value;
  const oldSlotNum = tool.toolNumber;

  // If same slot, just close
  if (slotNum === oldSlotNum) {
    closeSlotSelector();
    return;
  }

  try {
    // Find if another tool is using the target slot
    const conflictingTool = slotNum !== null
      ? tools.value.find(t => t.toolNumber === slotNum && t.id !== tool.id)
      : null;

    if (conflictingTool) {
      // Swap operation: first unassign the conflicting tool
      await fetch(`${api.baseUrl}/api/tools/${conflictingTool.id}`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ...conflictingTool, toolNumber: null })
      });

      // Assign current tool to new slot
      await fetch(`${api.baseUrl}/api/tools/${tool.id}`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ...tool, toolNumber: slotNum })
      });

      // Assign conflicting tool to old slot (complete the swap)
      if (oldSlotNum !== null) {
        await fetch(`${api.baseUrl}/api/tools/${conflictingTool.id}`, {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ ...conflictingTool, toolNumber: oldSlotNum })
        });
      }
    } else {
      // Simple assignment, no swap needed
      await fetch(`${api.baseUrl}/api/tools/${tool.id}`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ...tool, toolNumber: slotNum })
      });
    }

    await loadTools();
    closeSlotSelector();
  } catch (error) {
    console.error('Error updating slot:', error);
  }
};

// Methods
const loadTools = async () => {
  try {
    const response = await fetch(`${api.baseUrl}/api/tools`);
    if (response.ok) {
      tools.value = await response.json();
      await loadActiveTools();
    } else {
      console.error('Failed to load tools');
    }
  } catch (error) {
    console.error('Error loading tools:', error);
  }
};

const loadToolsInfo = async () => {
  try {
    const response = await fetch(`${api.baseUrl}/api/tools/info`);
    if (response.ok) {
      const info = await response.json();
      storagePath.value = info.storagePath || '';
    }
  } catch (error) {
    console.error('Error loading tools info:', error);
  }
};


const formatType = toolTypeLabel;

const diameterNote = computed(() => {
  if (toolForm.value.type === 'pen') return 'Line width';
  if (toolForm.value.type === 'drag-knife') return 'Twice the blade offset';
  return '';
});

const toggleSort = async (field: SortField) => {
  if (sortBy.value === field) {
    sortOrder.value = sortOrder.value === 'asc' ? 'desc' : 'asc';
  } else {
    sortBy.value = field;
    sortOrder.value = field === 'toolId' ? 'asc' : 'desc';
  }

  try {
    await fetch(`${api.baseUrl}/api/settings`, {
      method: 'PATCH',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        toolLibrary: {
          sortBy: sortBy.value,
          sortOrder: sortOrder.value
        }
      })
    });
  } catch (error) {
    console.error('Error saving sort settings:', error);
  }
};

const getToolNumberInfo = (num: number) => {
  // If editing a tool and this is the current tool number, don't show any info
  if (editingTool.value?.toolNumber === num) {
    return '';
  }

  // Find if another tool is using this number
  const assignedTool = tools.value.find(t => t.toolNumber === num && t.id !== editingTool.value?.id);

  if (assignedTool) {
    // Editing swaps the two tools' slots; a new tool takes the slot and the
    // other tool is left without one
    const toolInfo = `#${assignedTool.toolId} - ${assignedTool.name}`;
    return editingTool.value
      ? ` (Swap with: ${toolInfo})`
      : ` (Replaces: ${toolInfo})`;
  }

  return '';
};

const addNewTool = () => {
  editingTool.value = null;
  toolForm.value = defaultToolForm();

  // Auto-populate with next available Tool ID
  const maxToolId = tools.value.length > 0
    ? Math.max(...tools.value.map(t => t.toolId || 0))
    : 0;
  toolForm.value.toolId = maxToolId + 1;

  formErrors.value = {};
  showToolForm.value = true;
};

const editTool = (tool: Tool) => {
  editingTool.value = tool;
  const toolCopy = JSON.parse(JSON.stringify(tool));

  // Tools saved without metadata (imports, plugins, the API) come back with
  // no metadata/offsets at all; the form binds metadata.notes and offsets.*
  // directly, so a missing object blanked the whole Tool Library tab.
  toolCopy.metadata = { notes: '', image: '', sku: '', ...(toolCopy.metadata || {}) };
  toolCopy.offsets = { tlo: 0, x: 0, y: 0, z: 0, ...(toolCopy.offsets || {}) };

  // Convert values to display units if in imperial mode
  const units = appStore.unitsPreference.value;
  if (units === 'imperial') {
    toolCopy.diameter = parseFloat((toolCopy.diameter / 25.4).toFixed(4));
    toolCopy.offsets.tlo = parseFloat((toolCopy.offsets.tlo / 25.4).toFixed(4));
    toolCopy.offsets.x = parseFloat(((toolCopy.offsets.x || 0) / 25.4).toFixed(4));
    toolCopy.offsets.y = parseFloat(((toolCopy.offsets.y || 0) / 25.4).toFixed(4));
    toolCopy.offsets.z = parseFloat(((toolCopy.offsets.z || 0) / 25.4).toFixed(4));
  }

  toolForm.value = toolCopy;
  formErrors.value = {};
  showToolForm.value = true;
};

const closeToolForm = () => {
  showToolForm.value = false;
  editingTool.value = null;
  toolForm.value = defaultToolForm();
  formErrors.value = {};
};

const releaseEscapes: Record<string, () => void> = {};
const closeOnEscape = (key: string, open: boolean, close: () => void) => {
  releaseEscapes[key]?.();
  delete releaseEscapes[key];
  if (open) releaseEscapes[key] = pushEscapeHandler(close);
};
watch(showToolForm, (open) => closeOnEscape('toolForm', open, closeToolForm));
watch(showSlotSelector, (open) => closeOnEscape('slotSelector', open, closeSlotSelector));

const validateToolForm = () => {
  formErrors.value = {};
  let isValid = true;

  if (!toolForm.value.toolId || toolForm.value.toolId < 1) {
    formErrors.value.toolId = 'Tool ID must be a positive number';
    isValid = false;
  } else {
    // Check for duplicate Tool ID (excluding current tool when editing)
    const existingTool = tools.value.find(t =>
      t.toolId === toolForm.value.toolId && t.id !== editingTool.value?.id
    );
    if (existingTool) {
      formErrors.value.toolId = `Tool ID ${toolForm.value.toolId} is already in use`;
      isValid = false;
    }
  }

  if (!toolForm.value.name || toolForm.value.name.trim() === '') {
    formErrors.value.name = 'Tool name is required';
    isValid = false;
  }

  if (!toolForm.value.diameter || toolForm.value.diameter <= 0) {
    formErrors.value.diameter = 'Diameter must be greater than 0';
    isValid = false;
  }

  return isValid;
};

const saveTool = async () => {
  if (!validateToolForm()) {
    return;
  }

  try {
    const toolData = { ...toolForm.value };

    // Convert values back to mm if in imperial mode
    const units = appStore.unitsPreference.value;
    if (units === 'imperial') {
      // The form shows inches rounded to 4 places, so converting an untouched
      // value back drifted (8 mm saved as 8.001). A value still showing what
      // Edit displayed keeps the tool's exact mm.
      const orig = editingTool.value;
      const toMm = (shown: number, mm: number | undefined) =>
        mm != null && shown === parseFloat((mm / 25.4).toFixed(4)) ? mm : shown * 25.4;
      toolData.diameter = toMm(toolData.diameter, orig?.diameter);
      toolData.offsets.tlo = toMm(toolData.offsets.tlo, orig?.offsets?.tlo);
      toolData.offsets.x = toMm(toolData.offsets.x || 0, orig ? (orig.offsets?.x || 0) : undefined);
      toolData.offsets.y = toMm(toolData.offsets.y || 0, orig ? (orig.offsets?.y || 0) : undefined);
      toolData.offsets.z = toMm(toolData.offsets.z || 0, orig ? (orig.offsets?.z || 0) : undefined);
    }

    console.log('Saving tool data:', JSON.stringify(toolData));

    if (editingTool.value) {
      // Check if we're swapping tool numbers
      const newToolNumber = toolData.toolNumber;
      const oldToolNumber = editingTool.value.toolNumber;

      // Find if another tool is using the target tool number
      const conflictingTool = tools.value.find(t =>
        t.toolNumber === newToolNumber &&
        t.id !== editingTool.value.id
      );

      if (conflictingTool && newToolNumber !== null && newToolNumber !== undefined) {
        // Swap operation needed
        console.log('Swapping tools:', { current: editingTool.value.id, conflicting: conflictingTool.id });

        // Step 1: Unassign the conflicting tool temporarily
        const unassignResponse = await fetch(`${api.baseUrl}/api/tools/${conflictingTool.id}`, {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            ...conflictingTool,
            toolNumber: null
          })
        });

        if (!unassignResponse.ok) {
          const error = await unassignResponse.json();
          console.log('Tool unassign error:', JSON.stringify(error));
          saveErrorMessage.value = 'Failed to unassign conflicting tool';
          showSaveErrorDialog.value = true;
          return;
        }

        // Step 2: Update the current tool with the new number
        const updateResponse = await fetch(`${api.baseUrl}/api/tools/${editingTool.value.id}`, {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(toolData)
        });

        if (!updateResponse.ok) {
          const error = await updateResponse.json();
          console.log('Tool update error:', JSON.stringify(error));
          const errorMsg = error.errors ? JSON.stringify(error.errors) : (error.error || 'Unknown error');
          saveErrorMessage.value = 'Failed to update tool: ' + errorMsg;
          showSaveErrorDialog.value = true;
          return;
        }

        // Step 3: If the original tool had a number, assign it to the conflicting tool (complete the swap)
        if (oldToolNumber !== null && oldToolNumber !== undefined) {
          const swapResponse = await fetch(`${api.baseUrl}/api/tools/${conflictingTool.id}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
              ...conflictingTool,
              toolNumber: oldToolNumber
            })
          });

          if (!swapResponse.ok) {
            console.log('Warning: Failed to complete swap by assigning old number to conflicting tool');
            // Don't fail the whole operation if this step fails
          }
        }
      } else {
        // No swap needed, just update normally
        const response = await fetch(`${api.baseUrl}/api/tools/${editingTool.value.id}`, {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(toolData)
        });

        if (!response.ok) {
          const errorMsg = await readError(response);
          console.log('Tool update error:', errorMsg);
          saveErrorMessage.value = 'Failed to update tool: ' + errorMsg;
          showSaveErrorDialog.value = true;
          return;
        }
      }
    } else {
      // Add new tool; it takes its slot from any tool holding it
      const response = await fetch(`${api.baseUrl}/api/tools?takeSlot=true`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(toolData)
      });

      if (!response.ok) {
        saveErrorMessage.value = 'Failed to add tool: ' + await readError(response);
        showSaveErrorDialog.value = true;
        return;
      }
    }

    await loadTools();
    closeToolForm();
  } catch (error) {
    console.error('Error saving tool:', error);
    saveErrorMessage.value = 'Failed to save tool';
    showSaveErrorDialog.value = true;
  }
};

/**
 * Read an error response without assuming it has a JSON body.
 *
 * Several server paths answer with no body at all — Results.NotFound(), and the
 * 400 the framework produces when a request fails model binding before the
 * handler runs. Calling .json() on those throws "Unexpected end of JSON input",
 * which lands in the catch and reports a generic failure, hiding the status
 * code that would have said what actually went wrong.
 */
async function readError(response: Response): Promise<string> {
  let body = '';
  try { body = await response.text(); } catch { /* nothing to read */ }
  if (body) {
    try {
      const parsed = JSON.parse(body);
      if (parsed?.errors) return JSON.stringify(parsed.errors);
      if (parsed?.error)  return parsed.error;
    } catch { return body.slice(0, 200); }
  }
  return `HTTP ${response.status}${response.statusText ? ' ' + response.statusText : ''}`;
}

const deleteTool = (tool: Tool) => {
  deleteToolRef.value = tool;
  showDeleteConfirmDialog.value = true;
};

const confirmDeleteTool = async () => {
  const tool = deleteToolRef.value;
  if (!tool) return;

  showDeleteConfirmDialog.value = false;

  try {
    const response = await fetch(`${api.baseUrl}/api/tools/${tool.id}`, {
      method: 'DELETE'
    });

    if (response.ok) {
      await loadTools();
    } else {
      const error = await response.json();
      deleteErrorMessage.value = 'Failed to delete tool: ' + (error.error || 'Unknown error');
      showDeleteErrorDialog.value = true;
    }
  } catch (error) {
    console.error('Error deleting tool:', error);
    deleteErrorMessage.value = 'Failed to delete tool';
    showDeleteErrorDialog.value = true;
  } finally {
    deleteToolRef.value = null;
  }
};

const buildToolsExportJson = () => JSON.stringify(tools.value, null, 2);

const exportTools = () => {
  if (tools.value.length === 0) {
    showExportWarningDialog.value = true;
    return;
  }

  // Kiosk: open drive picker so the file lands on a USB.
  if (isKiosk.value) {
    showDrivePicker.value = true;
    return;
  }

  const blob = new Blob([buildToolsExportJson()], { type: 'application/json' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = toolsExportFilename.value;
  a.click();
  URL.revokeObjectURL(url);
};

const saveToolsToPath = async ({ targetPath, filename }: { targetPath?: string; filename?: string }) => {
  const res = await fetch(`${(api as any).baseUrl}/api/external-drives/write`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      targetPath,
      filename: filename || toolsExportFilename.value,
      content: buildToolsExportJson(),
    }),
  });
  const data = await res.json().catch(() => null);
  if (!res.ok || !data) {
    return { success: false, error: (data && data.error) || `Save failed (HTTP ${res.status})` };
  }
  return data;
};

const onToolsSavedToDrive = () => {
  showDrivePicker.value = false;
};

const importTools = () => {
  if (isKiosk.value) {
    showImportPicker.value = true;
    return;
  }
  importFileInput.value?.click();
};

const ingestToolsJson = async (jsonText: string) => {
  try {
    const importedTools = JSON.parse(jsonText);
    if (!Array.isArray(importedTools)) {
      importErrorMessage.value = 'Invalid file format. Expected an array of tools.';
      showImportErrorDialog.value = true;
      return;
    }
    const conflicts = importedTools.filter(importTool =>
      tools.value.some(existingTool => existingTool.id === importTool.id)
    );
    if (conflicts.length > 0) {
      const conflictList = conflicts.map(t => `T${t.id}`).join(', ');
      importConflictMessage.value = `The following tool IDs already exist: ${conflictList}\n\nDo you want to replace existing tools and import?`;
      importConflictTools.value = importedTools;
      showImportConflictDialog.value = true;
      return;
    }
    await performImport(importedTools);
  } catch (error) {
    importErrorMessage.value = 'Failed to import tools. Invalid JSON file.';
    showImportErrorDialog.value = true;
    console.error('Import error:', error);
  }
};

const handleImport = async (event: Event) => {
  const target = event.target as HTMLInputElement;
  const file = target.files?.[0];
  if (!file) return;
  const reader = new FileReader();
  reader.onload = async (e) => {
    await ingestToolsJson(e.target?.result as string);
  };
  reader.readAsText(file);
  target.value = '';
};

const importToolsFromPath = async (payload: { fullPath?: string }) => {
  if (!payload.fullPath) return { success: false, error: 'No file selected' };
  try {
    const res = await fetch(`${api.baseUrl}/api/external-drives/read?path=${encodeURIComponent(payload.fullPath)}`);
    if (!res.ok) return { success: false, error: `Read failed (${res.status})` };
    const text = await res.text();
    await ingestToolsJson(text);
    return { success: true };
  } catch (err: any) {
    return { success: false, error: err?.message || 'Failed to read file' };
  }
};

const performImport = async (importedTools: Tool[]) => {
  // Merge tools
  const mergedTools = [...tools.value];
  importedTools.forEach(importTool => {
    const existingIndex = mergedTools.findIndex(t => t.id === importTool.id);
    if (existingIndex >= 0) {
      mergedTools[existingIndex] = importTool;
    } else {
      mergedTools.push(importTool);
    }
  });

  // Save via bulk update
  const response = await fetch(`${api.baseUrl}/api/tools`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(mergedTools)
  });

  if (response.ok) {
    await loadTools();
    importSuccessMessage.value = `Successfully imported ${importedTools.length} tool(s)`;
    showImportSuccessDialog.value = true;
  } else {
    const error = await response.json();
    importErrorMessage.value = 'Failed to import tools: ' + (error.error || 'Unknown error');
    showImportErrorDialog.value = true;
  }
};

const confirmImportWithConflicts = async () => {
  showImportConflictDialog.value = false;
  await performImport(importConflictTools.value);
  importConflictTools.value = [];
};

// Lifecycle
onMounted(async () => {
  offToolsUpdated = api.on('tools-updated', (list: any) => {
    if (Array.isArray(list)) activeTools.value = list;
  });
  await loadTools();
  await loadToolsInfo();

  // Load settings (max tool count and sort preferences)
  try {
    const response = await fetch(`${api.baseUrl}/api/settings`);
    if (response.ok) {
      const settings = await response.json();
      maxToolCount.value = settings?.tool?.count || 1;

      // Load tool library sort settings
      const toolLibrarySettings = settings?.toolLibrary;
      if (toolLibrarySettings?.sortBy) {
        sortBy.value = toolLibrarySettings.sortBy;
      }
      if (toolLibrarySettings?.sortOrder) {
        sortOrder.value = toolLibrarySettings.sortOrder;
      }
    }
  } catch (error) {
    console.error('Error loading settings:', error);
  }
});

onUnmounted(() => {
  Object.values(releaseEscapes).forEach((release) => release());
  offToolsUpdated?.();
});
</script>

<style scoped>
.tools-tab {
  display: flex;
  flex-direction: column;
  height: 100%;
  color: var(--color-text-primary);
}

.tools-content {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
  padding: 0;
}

.tools-inner-content {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
  flex: 1;
  min-height: 0;
}

.tool-settings {
  display: flex;
  gap: var(--gap-lg);
  align-items: center;
}

.tool-settings .setting-item {
  display: flex;
  align-items: center;
  gap: var(--gap-sm);
}

.tool-settings .setting-label {
  font-size: 0.85rem;
  color: var(--color-text-primary);
  white-space: nowrap;
}

.tool-settings .setting-select {
  padding: 6px 12px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  cursor: pointer;
}

.tool-settings .setting-select:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.tools-header {
  display: flex;
  /* The chips for a search take a second line, under the box. */
  flex-wrap: wrap;
  gap: var(--gap-sm);
  align-items: center;
  padding: var(--gap-sm);
  background: var(--color-surface);
  border-bottom: 1px solid var(--color-border);
  flex-shrink: 0;
}

.tool-search-wrap {
  position: relative;
  flex: 1;
  min-width: 0;
  display: flex;
}

.tool-search__count {
  position: absolute;
  right: 40px;
  top: 50%;
  transform: translateY(-50%);
  font-size: 0.78rem;
  color: var(--color-text-secondary);
  font-variant-numeric: tabular-nums;
  pointer-events: none;
}

.tool-search__clear {
  position: absolute;
  right: 6px;
  top: 50%;
  transform: translateY(-50%);
  width: 26px;
  height: 26px;
  padding: 0 !important;
  min-width: 0 !important;
  display: flex;
  align-items: center;
  justify-content: center;
  border: none !important;
  background: transparent !important;
  color: #93a2b4 !important;
  cursor: pointer;
}

.tool-search__clear:hover {
  color: var(--color-text-primary) !important;
}

.tool-search-chips {
  flex: 0 0 100%;
  padding: 0 2px 2px;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
}

.tool-search-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 2px 10px !important;
  min-width: 0 !important;
  border: 1px solid var(--color-border) !important;
  border-radius: 999px !important;
  background: var(--color-surface-muted) !important;
  color: var(--color-text-primary) !important;
  box-shadow: none !important;
  font-size: 0.8rem !important;
  font-weight: 400;
  line-height: 1.5;
}

.tool-search-chip b {
  font-weight: 600;
  color: var(--color-accent);
}

.tool-search-chip--unread {
  border-color: #e9b949 !important;
}

.tool-search-chip--unread b {
  color: #e9b949;
}

/* What made a tool qualify: the searched words, and the ID, diameter or TLO a number matched. */
.search-hit {
  padding: 0 3px;
  border-radius: 3px;
  background: color-mix(in srgb, var(--color-accent) 20%, transparent);
  box-shadow: inset 0 -1px 0 var(--color-accent);
  color: inherit;
}

.tool-search {
  flex: 1;
  min-width: 0;
  padding: var(--gap-sm) 96px var(--gap-sm) var(--gap-md);
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.9rem;
}

.tool-search:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

.tool-search::placeholder {
  color: var(--color-text-secondary);
}

.tool-search::-webkit-search-cancel-button {
  display: none;
}

.import-export-button {
  padding: var(--gap-sm) var(--gap-md);
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  cursor: pointer;
  transition: all 0.2s ease;
}

.import-export-button:hover {
  background: var(--color-border);
}

.tools-table-container {
  flex: 1;
  overflow-y: scroll;
  /* Portrait / narrow layouts: allow horizontal swipe so the Actions
     column (Edit + Delete) isn't clipped when the table is wider than
     the panel. Desktop stays untouched — the table fits and no scroll
     bar appears. */
  overflow-x: auto;
  min-height: 0;
  background: var(--color-surface);
  scrollbar-width: thin;
  scrollbar-color: var(--color-border) transparent;
  padding-bottom: 30px;
}

.tools-table-container::-webkit-scrollbar {
  width: 8px;
  height: 0;
}

.tools-table-container::-webkit-scrollbar-track {
  background: transparent;
}

.tools-table-container::-webkit-scrollbar-thumb {
  background: var(--color-border);
  border-radius: 4px;
}

.tools-table-container::-webkit-scrollbar-thumb:hover {
  background: var(--color-text-secondary);
}

.tools-table-container::-webkit-scrollbar-corner {
  background: transparent;
}

.tools-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.9rem;
}

.tools-table thead {
  position: sticky;
  top: 0;
  z-index: 10;
  background: var(--color-surface-muted);
}

.tools-table thead::before {
  content: '';
  position: absolute;
  left: 0;
  right: 0;
  top: -2px;
  height: 2px;
  background: var(--color-surface-muted);
  z-index: 11;
}

.tools-table thead::after {
  content: '';
  position: absolute;
  left: 0;
  right: 0;
  bottom: 0;
  height: 2px;
  background: var(--color-border);
}

.tools-table th {
  padding: var(--gap-sm) 10px;
  text-align: left;
  font-weight: 600;
  color: var(--color-text-primary);
  border-bottom: 2px solid var(--color-border);
  background: var(--color-surface-muted);
}

.tools-table th.col-actions {
  text-align: center;
}

.sort-header {
  display: flex;
  align-items: center;
  gap: 4px;
  background: none;
  border: none;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--color-text-primary);
  cursor: pointer;
  width: 100%;
  text-align: left;
}

.sort-header:hover {
  color: var(--color-accent);
}

.sort-icon {
  width: 14px;
  height: 14px;
  flex-shrink: 0;
  transition: transform 0.2s ease;
}

.sort-icon--desc {
  transform: rotate(180deg);
}

.tools-table tbody tr:first-child td {
  padding-top: var(--gap-md);
}

.tools-table tbody tr:last-child td {
  padding-bottom: var(--gap-md);
}

.tools-table td {
  padding: var(--gap-sm) 10px;
  border-bottom: 1px solid var(--color-border);
  vertical-align: middle;
}

.tools-table td:first-child {
  padding-left: var(--gap-sm);
}

.tools-table td:last-child {
  padding-right: var(--gap-sm);
}

.tools-table tbody tr:nth-child(even) {
  background: var(--color-surface-muted);
}

.tools-table tbody tr:hover {
  background: var(--color-border);
}

.tools-table tbody tr.highlight-row {
  animation: highlight-fade 1.5s ease-out;
}

@keyframes highlight-fade {
  0% {
    background: var(--color-accent);
  }
  100% {
    background: transparent;
  }
}

.col-tool-id {
  width: 10%;
  min-width: 80px;
  text-align: center;
}

.tool-id-cell {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 4px;
}

.tool-id-cell--clickable {
  cursor: pointer;
  padding: 4px 8px;
  border-radius: 4px;
  transition: background 0.15s ease;
}

.tool-id-cell--clickable:hover {
  background: var(--color-surface-muted);
}

.tool-slot-placeholder {
  font-size: 0.65rem;
  color: var(--color-text-secondary);
  opacity: 0.6;
}

.tool-id-text {
  font-size: 0.9rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.tool-number-badge {
  display: inline-block;
  padding: 2px 6px;
  border: 1px solid var(--color-warning, #f59e0b);
  border-radius: 3px;
  background: var(--color-warning, #f59e0b);
  color: #000;
  font-size: 0.65rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.02em;
}

.col-description {
  width: 32%;
}

.col-type {
  width: 15%;
}

.col-diameter {
  width: 12%;
}

.col-tlo {
  width: 12%;
}

.col-actions {
  width: 21%;
  text-align: center;
}

.tool-actions {
  display: flex;
  gap: 8px;
  justify-content: center;
  align-items: center;
  flex-wrap: nowrap;
}

.tool-actions .tool-load-btn,
.tool-loaded-pill {
  box-sizing: border-box;
  min-width: 84px;
  height: 40px;
  padding: 0 14px;
  border-radius: var(--radius-small, 8px);
  font-size: 0.85rem;
  font-weight: 600;
  white-space: nowrap;
}

.tool-actions .tool-load-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.tool-loaded-pill {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  border: 1px solid var(--color-accent);
  color: var(--color-accent);
}

.tool-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  width: 40px;
  height: 40px;
  padding: 0;
  border-radius: var(--radius-small, 8px);
  border: 1px solid var(--color-border);
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  cursor: pointer;
}

.tool-icon-btn:hover {
  border-color: var(--color-accent);
}

.tool-icon-btn--danger {
  border-color: color-mix(in srgb, var(--color-danger, #f87171) 45%, transparent);
  background: color-mix(in srgb, var(--color-danger, #f87171) 16%, var(--color-surface-muted));
  color: var(--color-danger, #f87171);
}

.tool-icon-btn--danger:hover {
  border-color: var(--color-danger, #f87171);
}

.tools-footer {
  padding: var(--gap-sm);
  border-top: 1px solid var(--color-border);
  background: var(--color-surface-muted);
  flex-shrink: 0;
}

.tools-footer-content {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.tools-footer-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.tools-footer .tool-count {
  color: var(--color-text-secondary);
  font-size: 0.85rem;
}

.tools-footer .settings-note {
  font-size: 0.8rem;
  color: var(--color-text-secondary);
  font-style: italic;
  text-align: left;
}

/* Slot Carousel Section */
.slot-carousel-section {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 12px 16px;
  background: var(--color-surface-muted);
  border-top: 1px solid var(--color-border);
  flex-shrink: 0;
}

.slot-carousel-btn {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 50px;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: 4px;
  color: var(--color-text-secondary);
  cursor: pointer;
  transition: all 0.15s ease;
  flex-shrink: 0;
}

.slot-carousel-btn:hover:not(:disabled) {
  background: var(--color-border);
  color: var(--color-text-primary);
}

.slot-carousel-btn:disabled {
  opacity: 0.3;
  cursor: not-allowed;
}

.slot-carousel-container {
  display: flex;
  gap: 6px;
  overflow: hidden;
}

.slot-box {
  display: flex;
  flex-direction: column;
  align-items: center;
  min-width: 50px;
  height: 50px;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: 4px;
  overflow: hidden;
}

.slot-box--assigned {
  background: var(--color-accent);
  border-color: var(--color-accent);
}

.slot-box--clickable {
  cursor: pointer;
}

.slot-box--clickable:hover {
  filter: brightness(1.1);
}

.slot-box-content {
  display: flex;
  align-items: center;
  justify-content: center;
  flex: 1;
  width: 100%;
  padding: 0 6px;
}

.slot-tool-id {
  font-size: 0.85rem;
  font-weight: 600;
  color: #fff;
}

.slot-empty {
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  opacity: 0.5;
}

.slot-box--probe { border-style: dashed; }

.slot-box-label {
  font-size: 0.6rem;
  font-weight: 600;
  text-transform: uppercase;
  color: var(--color-text-secondary);
  background: var(--color-surface-muted);
  width: 100%;
  text-align: center;
  padding: 2px 0;
  letter-spacing: 0.02em;
}

.slot-box--assigned .slot-box-label {
  background: color-mix(in srgb, var(--color-accent) 80%, #000);
  color: rgba(255, 255, 255, 0.9);
}

.tools-storage-info {
  font-size: 0.75rem;
  color: var(--color-text-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  margin-top: 4px;
}

.tool-count {
  color: var(--color-text-secondary);
  font-size: 0.9rem;
  text-align: center;
}

.btn {
  border: none;
  border-radius: var(--radius-small);
  padding: var(--gap-sm) var(--gap-md);
  cursor: pointer;
  font-weight: 600;
  font-size: 0.9rem;
  transition: background 0.2s ease;
}

.btn:hover {
  opacity: 0.9;
}

.btn:disabled {
  cursor: not-allowed;
  opacity: 0.6;
}

.btn-primary {
  background: var(--color-accent);
  color: white;
}

.btn-secondary {
  background: transparent;
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  padding: var(--gap-sm) var(--gap-md);
  color: var(--color-text-primary);
  cursor: pointer;
  font-weight: 600;
  font-size: 0.9rem;
  transition: all 0.2s ease;
}

.btn-secondary:hover {
  background: var(--color-surface-muted);
  border-color: var(--color-accent);
  color: var(--color-accent);
}

.btn-accent {
  background: var(--color-accent) !important;
  color: white !important;
  border: none !important;
}

.btn-danger {
  background: var(--color-danger, #f87171) !important;
  color: white !important;
  border: none !important;
}

.btn-small {
  padding: 10px 16px;
  font-size: 0.85rem;
}

.empty-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  text-align: center;
  padding: 40px 20px;
  color: var(--color-text-secondary);
  flex: 1;
  min-height: 0;
}

.empty-state-text {
  font-size: 1rem;
  margin-bottom: 8px;
}

.empty-state-hint {
  font-size: 0.9rem;
  opacity: 0.7;
}

/* Modal overlay for Add/Edit form */
.modal-overlay {
  position: fixed;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: rgba(0, 0, 0, 0.7);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 99999;
}

.modal-content {
  background: var(--color-surface);
  border-radius: var(--radius-medium);
  max-width: 640px;
  width: 90%;
  max-height: 80vh;
  box-shadow: 0 20px 60px rgba(0, 0, 0, 0.5);
  display: flex;
  flex-direction: column;
}

.modal-form {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.modal-body {
  flex: 1;
  overflow-y: auto;
  padding: 0 24px;
}

.modal-header {
  font-size: 1.3rem;
  font-weight: 600;
  color: var(--color-text-primary);
  padding: 24px 24px 16px;
  flex-shrink: 0;
}

.form-group {
  margin-bottom: 16px;
}

.form-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
}

.form-row-3 {
  grid-template-columns: 1fr 1fr 1fr;
}

.form-row .form-group {
  margin-bottom: 16px;
}

.form-label {
  display: flex;
  align-items: center;
  font-size: 0.9rem;
  font-weight: 500;
  color: var(--color-text-primary);
  margin-bottom: 6px;
  /* Keep label text and any inline InfoTooltip icon on one line. */
  white-space: nowrap;
}

.form-label.required::after {
  content: ' *';
  color: var(--color-error);
}

.form-input,
.form-select,
.form-textarea {
  width: 100%;
  padding: 8px 12px;
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  background: var(--color-surface);
  color: var(--color-text-primary);
  font-size: 0.9rem;
  font-family: inherit;
  box-sizing: border-box;
}

.form-input:focus,
.form-select:focus,
.form-textarea:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--color-accent) 20%, transparent);
}

.form-textarea {
  resize: vertical;
  min-height: 80px;
}

.form-error {
  color: var(--color-error);
  font-size: 0.85rem;
  margin-top: 4px;
}

.form-note {
  color: var(--color-text-secondary);
  font-size: 0.85rem;
  margin-top: 4px;
}

.form-input--error {
  border-color: #ff6b6b !important;
}

.form-input--error:focus {
  border-color: #ff6b6b !important;
}

.form-group {
  position: relative;
}

.form-error-inline {
  position: absolute;
  top: calc(100% + 4px);
  left: 0;
  background: #ff6b6b;
  color: white;
  padding: 6px 10px;
  border-radius: 4px;
  font-size: 0.8rem;
  white-space: nowrap;
  z-index: 1000;
  pointer-events: none;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.2);
}

.form-error-inline::before {
  content: '';
  position: absolute;
  bottom: 100%;
  left: 12px;
  border: 5px solid transparent;
  border-bottom-color: #ff6b6b;
}

.modal-footer {
  display: flex;
  justify-content: flex-end;
  gap: 12px;
  padding: 16px 24px 24px;
  border-top: 1px solid var(--color-border);
  flex-shrink: 0;
}

/* Slot Selector Popup */
.slot-selector-overlay {
  position: fixed;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  z-index: 99998;
}

.slot-selector-popup {
  position: fixed;
  box-sizing: border-box;
  width: min(calc(var(--slot-columns) * 92px + 28px), calc(100vw - 16px));
  --slot-popup-line: color-mix(in srgb, var(--color-text-primary) 28%, var(--color-surface-muted));
  padding: 14px;
  background: var(--color-surface-muted);
  border: 1px solid var(--slot-popup-line);
  border-radius: 12px;
  box-shadow: 0 14px 36px rgba(0, 0, 0, 0.4);
  display: flex;
  flex-direction: column;
  gap: 8px;
  z-index: 99999;
}

/* The caret: a turned square whose two outer edges carry the border. */
.slot-selector-popup::before {
  content: '';
  position: absolute;
  width: 14px;
  height: 14px;
  background: inherit;
  border: 1px solid var(--slot-popup-line);
  border-right: none;
  border-top: none;
}

.slot-selector-popup--right::before {
  left: -8px;
  top: var(--caret);
  transform: translateY(-50%) rotate(45deg);
}

.slot-selector-popup--below::before {
  top: -8px;
  left: var(--caret);
  transform: translateX(-50%) rotate(135deg);
}

.slot-selector-popup--above::before {
  bottom: -8px;
  left: var(--caret);
  transform: translateX(-50%) rotate(-45deg);
}

.slot-selector-header {
  display: flex;
  align-items: baseline;
  gap: 8px;
  margin-bottom: 4px;
  flex-shrink: 0;
  white-space: nowrap;
  color: var(--color-text-primary);
}

.slot-selector-header span {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 0.85rem;
  color: var(--color-text-secondary);
}

.slot-selector-grid {
  display: grid;
  grid-template-columns: repeat(var(--slot-columns), minmax(0, 1fr));
  gap: 8px;
  flex-shrink: 0;
}

.slot-selector-grid--slots {
  flex: 0 1 auto;
  min-height: 60px;
  overflow-y: auto;
  overscroll-behavior: contain;
  scrollbar-width: thin;
}

.slot-selector-tile {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 3px;
  height: 60px;
  padding: 0;
  border: none;
  border-radius: 10px;
  background: color-mix(in srgb, var(--color-text-primary) 12%, var(--color-surface-muted));
  color: var(--color-text-primary);
  font: inherit;
  cursor: pointer;
}

.slot-selector-tile:hover {
  box-shadow: inset 0 0 0 2px var(--color-accent);
}

.slot-selector-tile-label {
  font-size: 0.7rem;
  font-weight: 600;
}

.slot-selector-tile-tool {
  font-size: 1rem;
  font-weight: 700;
}

.slot-selector-tile--empty {
  background: var(--color-bg);
  color: var(--color-text-secondary);
}

.slot-selector-tile--none {
  font-size: 0.9rem;
  font-weight: 600;
}

.slot-selector-tile--active {
  background: var(--color-accent);
  color: white;
}
</style>
