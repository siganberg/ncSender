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
  <Dialog v-if="show" @close="emit('close')" size="medium" :z-index="picker ? PICKER_Z : undefined">
    <div class="file-manager">
      <div class="file-manager__header">
        <div class="file-manager__title-row">
          <svg class="file-manager__icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
            <path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/>
          </svg>
          <h2 class="file-manager__title">
            {{ picker ? (picker.title || (picker.mode === 'save' ? 'Save file' : 'Choose a file')) : 'File Manager' }}
            <span v-if="activeTab === 'uploaded'" class="file-manager__title-count">
              ({{ fileCount }} {{ fileCount === 1 ? 'file' : 'files' }})
            </span>
          </h2>
        </div>
        <div v-if="showControllerTab && !picker" class="file-manager__tabs">
          <button
            class="file-manager__tab-button"
            :class="{ 'file-manager__tab-button--active': activeTab === 'uploaded' }"
            @click="activeTab = 'uploaded'"
          >
            Uploaded Files
          </button>
          <button
            class="file-manager__tab-button"
            :class="{ 'file-manager__tab-button--active': activeTab === 'controller' }"
            @click="activeTab = 'controller'"
          >
            Controller Files
          </button>
        </div>
        <div v-if="activeTab === 'uploaded'" class="file-manager__toolbar">
          <button class="file-manager__new-folder-btn" @click="createNewFolder" title="New Folder">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/>
              <line x1="12" y1="11" x2="12" y2="17"/>
              <line x1="9" y1="14" x2="15" y2="14"/>
            </svg>
            New Folder
          </button>
          <button class="file-manager__upload-btn" @click="triggerUpload" title="Upload File">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/>
              <polyline points="17 8 12 3 7 8"/>
              <line x1="12" y1="3" x2="12" y2="15"/>
            </svg>
            Upload
          </button>
          <input
            ref="fileInputRef"
            type="file"
            accept=".nc,.gcode,.gc,.ngc,.tap,.txt"
            style="display: none"
            @change="handleFileUpload"
          />
          <div v-if="picker?.mode !== 'save'" class="file-manager__search-wrapper">
            <svg class="file-manager__search-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <circle cx="11" cy="11" r="8"/>
              <path d="m21 21-4.35-4.35"/>
            </svg>
            <input
              type="text"
              class="file-manager__search"
              v-model="searchQuery"
              placeholder="Search files..."
            >
            <button
              v-if="searchQuery"
              class="file-manager__search-clear"
              @click="searchQuery = ''"
            >
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                <path d="M18 6L6 18M6 6l12 12"/>
              </svg>
            </button>
          </div>
        </div>
      </div>

      <!-- Filter indicator -->
      <div v-if="activeTab === 'uploaded' && searchQuery && filteredTree.length > 0" class="file-manager__filter-indicator">
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
          <polygon points="22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3"/>
        </svg>
        <span>Showing {{ filteredFileCount }} of {{ fileCount }} files</span>
        <button v-if="picker?.multiple" @click="pickAll" class="file-manager__filter-clear file-manager__filter-pick-all">
          {{ pickAction }} all {{ filteredFileCount }}
        </button>
        <button @click="searchQuery = ''" class="file-manager__filter-clear">
          Clear filter
        </button>
      </div>

      <div v-if="picker?.mode === 'save'" class="file-manager__save-in">
        Save in
        <b>Files</b>
        <template v-for="part in saveFolderParts" :key="part"> › <b>{{ part }}</b></template>
      </div>

      <div
        v-if="activeTab === 'uploaded'"
        class="file-manager__content"
        @dragover.prevent="handleRootDragOver"
        @dragleave="handleRootDragLeave"
        @drop.prevent="handleRootDrop"
        :class="{ 'file-manager__content--drop-target': isRootDropTarget }"
      >
        <div v-if="tree.length === 0 && !searchQuery" class="file-manager__empty">
          <svg class="file-manager__empty-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5">
            <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/>
            <polyline points="14,2 14,8 20,8"/>
            <line x1="12" y1="18" x2="12" y2="12"/>
            <line x1="9" y1="15" x2="15" y2="15"/>
          </svg>
          <p class="file-manager__empty-title">No files uploaded yet</p>
          <p class="file-manager__empty-hint">Upload a G-code file to get started</p>
        </div>

        <div v-else-if="filteredTree.length === 0 && searchQuery" class="file-manager__empty">
          <svg class="file-manager__empty-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5">
            <circle cx="11" cy="11" r="8"/>
            <path d="m21 21-4.35-4.35"/>
          </svg>
          <p class="file-manager__empty-title">No files found</p>
          <p class="file-manager__empty-hint">Try a different search term</p>
        </div>

        <!-- Sticky column headers - outside file-tree for proper sticky behavior -->
        <div v-if="filteredTree.length > 0" class="file-manager__columns">
          <!-- Spacer for toggle button (24px) -->
          <span class="file-manager__column-spacer"></span>
          <!-- Spacer for icon (40px) -->
          <span class="file-manager__column-icon-spacer"></span>
          <button
            class="file-manager__column file-manager__column--name"
            :class="{ 'file-manager__column--active': sortBy === 'name' }"
            @click="toggleSort('name')"
          >
            <span>Name</span>
            <svg v-if="sortBy === 'name'" class="file-manager__sort-icon" :class="{ 'file-manager__sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <polyline points="18 15 12 9 6 15"/>
            </svg>
          </button>
          <button
            class="file-manager__column file-manager__column--size"
            :class="{ 'file-manager__column--active': sortBy === 'size' }"
            @click="toggleSort('size')"
          >
            <span>Size</span>
            <svg v-if="sortBy === 'size'" class="file-manager__sort-icon" :class="{ 'file-manager__sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <polyline points="18 15 12 9 6 15"/>
            </svg>
          </button>
          <button
            class="file-manager__column file-manager__column--date"
            :class="{ 'file-manager__column--active': sortBy === 'date' }"
            @click="toggleSort('date')"
          >
            <span>Date Modified</span>
            <svg v-if="sortBy === 'date'" class="file-manager__sort-icon" :class="{ 'file-manager__sort-icon--desc': sortOrder === 'desc' }" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <polyline points="18 15 12 9 6 15"/>
            </svg>
          </button>
          <div class="file-manager__column file-manager__column--actions"></div>
        </div>

        <div v-if="filteredTree.length > 0" class="file-tree">
          <template v-for="node in filteredTree" :key="node.id">
            <TreeItem
              :node="node"
              :depth="0"
              :expanded-folders="expandedFolders"
              :loading-file="loadingFile"
              :renaming-id="renamingId"
              :drag-over-id="dragOverId"
              :drag-position="dragPosition"
              :loading-disabled="loadingDisabled"
              :picking="!!picker"
              :pick-label="picker?.multiple ? pickAction : ''"
              :selected-path="selectedPath"
              :picked-paths="pickedPaths"
              @toggle="toggleFolder"
              @select="selectNode"
              @pick="pickFile"
              @pick-close="pickAndClose"
              @load="loadFile"
              @delete="confirmDeleteItem"
              @rename-start="startRename"
              @rename-end="finishRename"
              @drag-start="handleDragStart"
              @drag-over="handleDragOver"
              @drag-leave="handleDragLeave"
              @drop="handleDrop"
            />
          </template>
        </div>
      </div>

      <ControllerFilesTab v-if="activeTab === 'controller'" />

      <div v-if="activeTab === 'uploaded' && storagePath && !picker" class="file-manager__storage-info" :title="storagePath">
        Storage: <em>{{ storagePath }}</em>
      </div>

      <template v-if="picker?.mode === 'save'">
        <div class="file-manager__save-name">
          <label for="file-picker-name">File name</label>
          <input
            id="file-picker-name"
            ref="saveNameInput"
            v-model="saveName"
            type="text"
            class="file-manager__search"
            @input="replaceTarget = null"
            @keydown.enter="submitSave"
          >
        </div>
        <div v-if="replaceTarget" class="file-manager__replace">
          <p><b>{{ replaceTarget.name }} already exists.</b> Replace it?</p>
          <button class="file-manager__footer-btn" @click="keepBoth">Keep both</button>
          <button class="file-manager__footer-btn file-manager__footer-btn--primary" @click="finishSave(replaceTarget)">Replace</button>
        </div>
      </template>

      <div v-if="picker" class="file-manager__footer file-manager__footer--picker">
        <span class="file-manager__footer-info">
          <template v-if="picker.multiple">{{ pickedCount ? `${pickedCount} added. Add a file again for another copy.` : `Tap ${pickAction} on each file you want.` }}</template>
          <template v-else-if="picker.mode === 'save'">Tap a folder to save in it, or a file to take its name.</template>
          <template v-else>Tap a file, then {{ pickAction }}. Double-tap opens it at once.</template>
        </span>
        <template v-if="picker.multiple">
          <button class="file-manager__footer-btn file-manager__footer-btn--primary" @click="emit('close')">Done</button>
        </template>
        <template v-else-if="picker.mode === 'save'">
          <button class="file-manager__footer-btn" @click="emit('close')">Cancel</button>
          <button class="file-manager__footer-btn file-manager__footer-btn--primary" :disabled="!saveName.trim()" @click="submitSave">Save</button>
        </template>
        <template v-else>
          <button class="file-manager__footer-btn" @click="emit('close')">Cancel</button>
          <button class="file-manager__footer-btn file-manager__footer-btn--primary" :disabled="!selectedFile" @click="selectedFile && pickFile(selectedFile)">{{ pickAction }}</button>
        </template>
      </div>
      <div v-else class="file-manager__footer">
        <button @click="emit('close')" class="file-manager__close-btn">Close</button>
      </div>
    </div>
  </Dialog>

  <!-- Delete Confirmation Dialog -->
  <Dialog v-if="showDeleteConfirm" @close="cancelDelete" :show-header="false" size="small" :z-index="10000">
    <ConfirmPanel
      :title="deleteTarget?.type === 'folder' ? 'Delete Folder' : 'Delete File'"
      :message="deleteConfirmMessage"
      cancel-text="Cancel"
      confirm-text="Delete"
      variant="danger"
      @cancel="cancelDelete"
      @confirm="executeDelete"
    />
  </Dialog>

  <!-- New Folder Dialog -->
  <Dialog v-if="showNewFolderDialog" @close="cancelNewFolder" :show-header="false" size="small" :z-index="picker ? PICKER_Z + 10 : 10000">
    <div class="new-folder-dialog">
      <h3 class="new-folder-dialog__title">New Folder</h3>
      <input
        ref="newFolderInput"
        type="text"
        class="new-folder-dialog__input"
        v-model="newFolderName"
        placeholder="Folder name"
        @keydown.enter="submitNewFolder"
        @keydown.escape="cancelNewFolder"
      >
      <div class="new-folder-dialog__actions">
        <button class="new-folder-dialog__cancel" @click="cancelNewFolder">Cancel</button>
        <button class="new-folder-dialog__submit" @click="submitNewFolder" :disabled="!newFolderName.trim()">Create</button>
      </div>
    </div>
  </Dialog>

  <FileBrowserDialog
    v-if="showUploadPicker"
    title="Upload G-code from external drive"
    mode="open"
    :extensions="['.nc', '.gcode', '.gc', '.ngc', '.tap', '.txt']"
    :on-submit="uploadFromPath"
    @close="showUploadPicker = false"
    @done="showUploadPicker = false"
  />
</template>

<script setup lang="ts">
import { ref, watch, computed, nextTick, onUnmounted } from 'vue';
import { api } from '../toolpath/api';
import { settingsStore, updateSettings } from '../../lib/settings-store.js';
import { useAppStore } from '../../composables/use-app-store';
import Dialog from '../../components/Dialog.vue';
import ConfirmPanel from '../../components/ConfirmPanel.vue';
import TreeItem from './components/TreeItem.vue';
import ControllerFilesTab from './components/ControllerFilesTab.vue';
import FileBrowserDialog from '../../components/FileBrowserDialog.vue';
import { useKioskDetection } from '../../composables/useKioskDetection';

const store = useAppStore();

interface FileNode {
  id: string;
  name: string;
  type: 'file';
  path: string;
  size: number;
  uploadedAt: string;
}

interface FolderNode {
  id: string;
  name: string;
  type: 'folder';
  path: string;
  children: TreeNode[];
}

type TreeNode = FileNode | FolderNode;

/** What a plugin asked for when it opened the File Manager as a picker. */
export interface FilePickerRequest {
  mode: 'open' | 'save';
  title?: string;
  /** Label of the row button (multiple) or the Open button. */
  action?: string;
  /** Stay open and report every file picked. */
  multiple?: boolean;
  /** Only files with these endings, e.g. ['.nc', '.gcode']. */
  extensions?: string[];
  /** Folder to start in, relative to the File Manager root. */
  folder?: string;
  /** Save: the name to suggest. */
  name?: string;
}

export interface PickedFile { path: string; name: string }

interface Props {
  show: boolean;
  loadingDisabled?: boolean;
  /** Set when a plugin opened this as a file picker. */
  picker?: FilePickerRequest | null;
}

const props = defineProps<Props>();

const emit = defineEmits<{
  (e: 'close'): void;
  /** One file, or every file "Add all" took, in one go. */
  (e: 'pick', file: PickedFile | PickedFile[]): void;
}>();

// Over a plugin dialog (9999), under the kiosk's upload browser (10050).
const PICKER_Z = 10020;

const activeTab = ref<'uploaded' | 'controller'>('uploaded');
const showControllerTab = computed(() => store.status.hasSD || store.status.hasFTP);

const tree = ref<TreeNode[]>([]);
const storagePath = ref('');
const manuallyExpandedFolders = ref(new Set<string>());
const searchExpandedFolders = ref(new Set<string>());
const searchQuery = ref('');
const loadingFile = ref<string | null>(null);
const renamingId = ref<string | null>(null);

// Sorting state
type SortField = 'name' | 'size' | 'date';
type SortOrder = 'asc' | 'desc';
const sortBy = ref<SortField>('name');
const sortOrder = ref<SortOrder>('asc');

const toggleSort = async (field: SortField) => {
  if (sortBy.value === field) {
    sortOrder.value = sortOrder.value === 'asc' ? 'desc' : 'asc';
  } else {
    sortBy.value = field;
    sortOrder.value = field === 'name' ? 'asc' : 'desc'; // Default to desc for size/date
  }
  // Persist sorting preferences
  await updateSettings({
    fileManager: {
      sortBy: sortBy.value,
      sortOrder: sortOrder.value
    }
  });
};

// Combined expanded folders: manual + search-based
const expandedFolders = computed(() => {
  const combined = new Set(manuallyExpandedFolders.value);
  if (searchQuery.value) {
    searchExpandedFolders.value.forEach(id => combined.add(id));
  }
  return combined;
});

// Delete state
const showDeleteConfirm = ref(false);
const deleteTarget = ref<TreeNode | null>(null);

// New folder state
const showNewFolderDialog = ref(false);
const newFolderName = ref('');
const newFolderParentPath = ref('');
const newFolderInput = ref<HTMLInputElement | null>(null);

// Upload state
const fileInputRef = ref<HTMLInputElement | null>(null);
const { isKiosk } = useKioskDetection();
const showUploadPicker = ref(false);

const triggerUpload = () => {
  if (isKiosk.value) {
    showUploadPicker.value = true;
    return;
  }
  fileInputRef.value?.click();
};

const handleFileUpload = async (event: Event) => {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;

  try {
    await api.uploadGCodeFile(file);
    await fetchTree();
  } catch (error) {
    console.error('Error uploading file:', error);
  } finally {
    // Reset input so same file can be uploaded again
    input.value = '';
  }
};

const uploadFromPath = async (payload: { fullPath?: string }) => {
  if (!payload.fullPath) return { success: false, error: 'No file selected' };
  try {
    const res = await fetch(`${api.baseUrl}/api/external-drives/read?path=${encodeURIComponent(payload.fullPath)}`);
    if (!res.ok) return { success: false, error: `Read failed (${res.status})` };
    const blob = await res.blob();
    const name = payload.fullPath.split(/[\\/]/).pop() || 'upload.nc';
    await api.uploadGCodeFile(new File([blob], name, { type: 'text/plain' }));
    await fetchTree();
    return { success: true };
  } catch (err: any) {
    return { success: false, error: err?.message || 'Failed to upload file' };
  }
};

// Drag state
const draggedNode = ref<TreeNode | null>(null);
const dragOverId = ref<string | null>(null);
const dragPosition = ref<'before' | 'inside' | 'after' | null>(null);
const isRootDropTarget = ref(false);

// ---- Picker (a plugin choosing a file) ----
const picker = computed(() => props.picker ?? null);
const pickAction = computed(() => picker.value?.action || (picker.value?.multiple ? 'Add' : 'Open'));
const selectedPath = ref<string | null>(null);
const selectedFile = ref<FileNode | null>(null);
const pickedPaths = ref(new Set<string>());
const pickedCount = ref(0);
const saveFolder = ref('');
const saveName = ref('');
const saveNameInput = ref<HTMLInputElement | null>(null);
const replaceTarget = ref<PickedFile | null>(null);

const extOf = (name: string) => {
  const i = name.lastIndexOf('.');
  return i > 0 ? name.slice(i).toLowerCase() : '';
};
const wantedExts = computed(() => (picker.value?.extensions ?? [])
  .map(e => (e.startsWith('.') ? e : '.' + e).toLowerCase()));

// Files the picker can offer: only the asked-for endings, and folders that hold some.
const sourceTree = computed<TreeNode[]>(() => {
  const exts = wantedExts.value;
  if (!picker.value || !exts.length) return tree.value;
  const keep = (nodes: TreeNode[]): TreeNode[] => nodes.flatMap((n): TreeNode[] => {
    if (n.type === 'file') return exts.includes(extOf(n.name)) ? [n] : [];
    return [{ ...n, children: keep(n.children) }];
  });
  return keep(tree.value);
});

const parentOf = (path: string) => (path.includes('/') ? path.slice(0, path.lastIndexOf('/')) : '');
const joinPath = (folder: string, name: string) => (folder ? `${folder}/${name}` : name);
const saveFolderParts = computed(() => saveFolder.value.split('/').filter(Boolean));

const flatFiles = (nodes: TreeNode[]): FileNode[] =>
  nodes.flatMap(n => (n.type === 'file' ? [n] : flatFiles(n.children)));

const selectNode = (node: TreeNode) => {
  selectedPath.value = node.path;
  if (node.type === 'file') {
    selectedFile.value = node;
    if (picker.value?.mode === 'save') {
      saveFolder.value = parentOf(node.path);
      saveName.value = node.name;
      replaceTarget.value = null;
    }
  } else {
    selectedFile.value = null;
    if (picker.value?.mode === 'save') {
      saveFolder.value = node.path;
      replaceTarget.value = null;
    }
  }
};

const pickFile = (node: FileNode) => {
  if (!picker.value) return;
  if (picker.value.mode === 'save') {
    selectNode(node);
    submitSave();
    return;
  }
  emit('pick', { path: node.path, name: node.name });
  if (picker.value.multiple) {
    pickedPaths.value = new Set(pickedPaths.value).add(node.path);
    pickedCount.value++;
  }
};

// Double-click / double-tap a file: pick it, and close the picker in every mode.
const pickAndClose = (node: FileNode) => {
  const several = !!picker.value?.multiple;
  pickFile(node);
  if (several) emit('close');
};

const pickAll = () => {
  const files = flatFiles(filteredTree.value);
  if (!files.length) return;
  emit('pick', files.map(f => ({ path: f.path, name: f.name })));
  const next = new Set(pickedPaths.value);
  files.forEach(f => next.add(f.path));
  pickedPaths.value = next;
  pickedCount.value += files.length;
};

// The name as typed, with the first asked-for ending added when it has none.
const saveFileName = () => {
  const name = saveName.value.trim().replace(/[\\/]/g, '-');
  if (!name) return '';
  const exts = wantedExts.value;
  if (exts.length) return exts.includes(extOf(name)) ? name : name + exts[0];
  return extOf(name) ? name : name + '.nc';
};

const existingFiles = computed(() => new Set(flatFiles(tree.value).map(f => f.path.toLowerCase())));

const submitSave = () => {
  const name = saveFileName();
  if (!name) return;
  const target = { path: joinPath(saveFolder.value, name), name };
  if (existingFiles.value.has(target.path.toLowerCase())) {
    replaceTarget.value = target;
    return;
  }
  finishSave(target);
};

const keepBoth = () => {
  const name = saveFileName();
  const ext = extOf(name);
  const stem = ext ? name.slice(0, -ext.length) : name;
  for (let i = 2; ; i++) {
    const candidate = `${stem} (${i})${ext}`;
    const path = joinPath(saveFolder.value, candidate);
    if (!existingFiles.value.has(path.toLowerCase())) { finishSave({ path, name: candidate }); return; }
  }
};

const finishSave = (target: PickedFile) => {
  replaceTarget.value = null;
  emit('pick', target);
};

// Open the start folder and the folders above it.
const openStartFolder = () => {
  const folder = (picker.value?.folder || '').replace(/^\/+|\/+$/g, '');
  if (!folder) return;
  const walk = (nodes: TreeNode[]) => {
    for (const n of nodes) {
      if (n.type !== 'folder') continue;
      if (folder === n.path || folder.startsWith(n.path + '/')) {
        manuallyExpandedFolders.value.add(n.id);
        walk(n.children);
      }
    }
  };
  walk(tree.value);
};

const resetPicker = () => {
  selectedPath.value = null;
  selectedFile.value = null;
  pickedPaths.value = new Set();
  pickedCount.value = 0;
  replaceTarget.value = null;
  saveFolder.value = (picker.value?.folder || '').replace(/^\/+|\/+$/g, '');
  saveName.value = picker.value?.name || '';
};

const fileCount = computed(() => {
  const countFiles = (nodes: TreeNode[]): number => {
    return nodes.reduce((count, node) => {
      if (node.type === 'file') return count + 1;
      return count + countFiles(node.children);
    }, 0);
  };
  return countFiles(sourceTree.value);
});

const filteredFileCount = computed(() => {
  const countFiles = (nodes: TreeNode[]): number => {
    return nodes.reduce((count, node) => {
      if (node.type === 'file') return count + 1;
      return count + countFiles(node.children);
    }, 0);
  };
  return countFiles(filteredTree.value);
});

// Sort nodes based on current sort settings
const sortNodes = (nodes: TreeNode[]): TreeNode[] => {
  const sorted = [...nodes].sort((a, b) => {
    // Folders always come first
    if (a.type !== b.type) {
      return a.type === 'folder' ? -1 : 1;
    }

    let comparison = 0;
    if (sortBy.value === 'name') {
      comparison = a.name.localeCompare(b.name, undefined, { sensitivity: 'base' });
    } else if (sortBy.value === 'size') {
      const sizeA = a.type === 'file' ? a.size : 0;
      const sizeB = b.type === 'file' ? b.size : 0;
      comparison = sizeA - sizeB;
    } else if (sortBy.value === 'date') {
      const dateA = a.type === 'file' ? new Date(a.uploadedAt).getTime() : 0;
      const dateB = b.type === 'file' ? new Date(b.uploadedAt).getTime() : 0;
      comparison = dateA - dateB;
    }

    return sortOrder.value === 'asc' ? comparison : -comparison;
  });

  // Recursively sort folder children
  return sorted.map(node => {
    if (node.type === 'folder') {
      return { ...node, children: sortNodes(node.children) };
    }
    return node;
  });
};

const filteredTree = computed(() => {
  let result: TreeNode[];

  if (!searchQuery.value) {
    searchExpandedFolders.value.clear();
    result = sourceTree.value;
  } else {
    const query = searchQuery.value.toLowerCase().trim();
    const autoExpand = new Set<string>();

    const filterNodes = (nodes: TreeNode[]): TreeNode[] => {
      const filtered: TreeNode[] = [];

      for (const node of nodes) {
        if (node.type === 'file') {
          if (node.name.toLowerCase().includes(query) || node.path.toLowerCase().includes(query)) {
            filtered.push(node);
          }
        } else {
          const filteredChildren = filterNodes(node.children);
          if (filteredChildren.length > 0 || node.name.toLowerCase().includes(query)) {
            filtered.push({
              ...node,
              children: filteredChildren
            });
            // Track folders to auto-expand for search results
            if (filteredChildren.length > 0) {
              autoExpand.add(node.id);
            }
          }
        }
      }

      return filtered;
    };

    result = filterNodes(sourceTree.value);
    searchExpandedFolders.value = autoExpand;
  }

  // Apply sorting
  return sortNodes(result);
});

const deleteConfirmMessage = computed(() => {
  if (!deleteTarget.value) return '';
  if (deleteTarget.value.type === 'folder') {
    return `Are you sure you want to delete the folder "${deleteTarget.value.name}" and all its contents?`;
  }
  return `Are you sure you want to delete "${deleteTarget.value.name}"?`;
});

const toggleFolder = (folderId: string) => {
  if (manuallyExpandedFolders.value.has(folderId)) {
    manuallyExpandedFolders.value.delete(folderId);
  } else {
    manuallyExpandedFolders.value.add(folderId);
  }
};

const loadFile = async (node: FileNode) => {
  try {
    loadingFile.value = node.path;
    await api.loadGCodeFile(node.path);
    emit('close');
  } catch (error) {
    console.error('Error loading file:', error);
  } finally {
    loadingFile.value = null;
  }
};

const confirmDeleteItem = (node: TreeNode) => {
  deleteTarget.value = node;
  showDeleteConfirm.value = true;
};

const cancelDelete = () => {
  showDeleteConfirm.value = false;
  deleteTarget.value = null;
};

const executeDelete = async () => {
  if (!deleteTarget.value) return;

  try {
    if (deleteTarget.value.type === 'folder') {
      await api.deleteFolder(deleteTarget.value.path);
    } else {
      await api.deleteGCodeFile(deleteTarget.value.path);
    }
    await fetchTree();
  } catch (error) {
    console.error('Error deleting item:', error);
  } finally {
    showDeleteConfirm.value = false;
    deleteTarget.value = null;
  }
};

const createNewFolder = () => {
  newFolderName.value = '';
  newFolderParentPath.value = picker.value?.mode === 'save' ? saveFolder.value : '';
  showNewFolderDialog.value = true;
  nextTick(() => {
    newFolderInput.value?.focus();
  });
};

const cancelNewFolder = () => {
  showNewFolderDialog.value = false;
  newFolderName.value = '';
};

const submitNewFolder = async () => {
  const name = newFolderName.value.trim();
  if (!name) return;

  try {
    const folderPath = newFolderParentPath.value
      ? `${newFolderParentPath.value}/${name}`
      : name;
    await api.createFolder(folderPath);
    await fetchTree();
    if (picker.value?.mode === 'save') saveFolder.value = folderPath;
    showNewFolderDialog.value = false;
    newFolderName.value = '';
  } catch (error) {
    console.error('Error creating folder:', error);
  }
};

const startRename = (node: TreeNode) => {
  renamingId.value = node.id;
};

const finishRename = async (payload: { node: TreeNode; newName: string }) => {
  if (renamingId.value === payload.node.id) {
    renamingId.value = null;
  }

  const { node, newName } = payload;
  if (!newName.trim() || newName === node.name) return;

  try {
    await api.renameItem(node.path, newName.trim());
    await fetchTree();
  } catch (error) {
    console.error('Error renaming item:', error);
  }
};

// Drag and drop handlers
const handleDragStart = (node: TreeNode) => {
  draggedNode.value = node;
};

const handleDragOver = (event: { node: TreeNode; position: 'before' | 'inside' | 'after'; clientY: number }) => {
  if (!draggedNode.value) return;
  if (draggedNode.value.id === event.node.id) return;

  // Prevent dropping folder into itself or its children
  if (draggedNode.value.type === 'folder' && event.node.path.startsWith(draggedNode.value.path + '/')) {
    return;
  }

  dragOverId.value = event.node.id;
  dragPosition.value = event.position;
  isRootDropTarget.value = false;
};

const handleDragLeave = () => {
  dragOverId.value = null;
  dragPosition.value = null;
};

const handleRootDragOver = (e: DragEvent) => {
  if (!draggedNode.value) return;

  // Only show root drop if not over any item
  const target = e.target as HTMLElement;
  if (target.closest('.tree-item')) return;

  isRootDropTarget.value = true;
  dragOverId.value = null;
  dragPosition.value = null;
};

const handleRootDragLeave = () => {
  isRootDropTarget.value = false;
};

const handleRootDrop = async () => {
  if (!draggedNode.value || !isRootDropTarget.value) return;

  // Move to root
  const sourcePath = draggedNode.value.path;
  const destPath = draggedNode.value.name;

  if (sourcePath !== destPath) {
    try {
      await api.moveItem(sourcePath, destPath);
      await fetchTree();
    } catch (error) {
      console.error('Error moving item:', error);
    }
  }

  draggedNode.value = null;
  isRootDropTarget.value = false;
};

const handleDrop = async (event: { source: TreeNode; target: TreeNode; position: 'before' | 'inside' | 'after' }) => {
  const { source, target, position } = event;

  let destinationPath: string;

  if (position === 'inside' && target.type === 'folder') {
    // Drop into folder
    destinationPath = `${target.path}/${source.name}`;
  } else {
    // Drop before/after - use target's parent folder
    const parentPath = target.path.includes('/')
      ? target.path.substring(0, target.path.lastIndexOf('/'))
      : '';
    destinationPath = parentPath ? `${parentPath}/${source.name}` : source.name;
  }

  if (source.path !== destinationPath) {
    try {
      await api.moveItem(source.path, destinationPath);
      await fetchTree();
    } catch (error) {
      console.error('Error moving item:', error);
    }
  }

  draggedNode.value = null;
  dragOverId.value = null;
  dragPosition.value = null;
};

const fetchTree = async () => {
  try {
    const data = await api.listGCodeFiles();
    tree.value = data.tree || [];
    storagePath.value = data.storagePath || '';
  } catch (error) {
    console.error('Error fetching files:', error);
    tree.value = [];
  }
};

// A sync plugin added or changed files: show them without a reopen.
const stopFilesChanged = api.on('gcode-files:changed', () => {
  if (props.show) void fetchTree();
});
onUnmounted(() => stopFilesChanged?.());

watch(() => props.show, async (isOpen) => {
  if (isOpen) {
    activeTab.value = 'uploaded';
    searchQuery.value = '';
    resetPicker();
    // Load sorting preferences from settings
    const fileManagerSettings = settingsStore.data?.fileManager;
    if (fileManagerSettings?.sortBy) {
      sortBy.value = fileManagerSettings.sortBy;
    }
    if (fileManagerSettings?.sortOrder) {
      sortOrder.value = fileManagerSettings.sortOrder;
    }
    await fetchTree();
    if (picker.value) {
      openStartFolder();
      if (picker.value.mode === 'save') nextTick(() => saveNameInput.value?.focus());
    }
  }
});
</script>

<style scoped>
.file-manager {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
}

.file-manager__header {
  padding: var(--gap-md);
  border-bottom: 1px solid var(--color-border);
  display: flex;
  flex-direction: column;
  gap: var(--gap-md);
}

.file-manager__title-row {
  display: flex;
  align-items: center;
  gap: var(--gap-sm);
}

.file-manager__icon {
  width: 28px;
  height: 28px;
  color: var(--color-accent);
}

.file-manager__title {
  margin: 0;
  font-size: 1.25rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.file-manager__title-count {
  font-weight: 400;
  font-size: 1rem;
  color: var(--color-text-secondary);
}

.file-manager__tabs {
  display: flex;
  gap: 2px;
}

.file-manager__tab-button {
  padding: 6px 12px;
  background: transparent;
  border: none;
  border-radius: var(--radius-small) var(--radius-small) 0 0;
  color: var(--color-text-secondary);
  cursor: pointer;
  transition: all 0.2s ease;
  font-size: 0.85rem;
  font-weight: 500;
  position: relative;
  margin-bottom: -1px;
  min-width: 80px;
  height: 36px;
  display: flex;
  align-items: center;
  justify-content: center;
}

.file-manager__tab-button:hover {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
}

.file-manager__tab-button--active {
  background: transparent;
  color: var(--color-text-primary);
  font-weight: 600;
  border-bottom: 2px solid var(--color-accent);
}

.file-manager__toolbar {
  display: flex;
  gap: var(--gap-sm);
  align-items: center;
}

.file-manager__new-folder-btn {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 12px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  cursor: pointer;
  transition: all 0.2s ease;
  white-space: nowrap;
}

.file-manager__new-folder-btn:hover {
  background: var(--color-surface);
  border-color: var(--color-accent);
  color: var(--color-accent);
}

.file-manager__new-folder-btn svg {
  width: 18px;
  height: 18px;
}

.file-manager__upload-btn {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 12px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.85rem;
  cursor: pointer;
  transition: all 0.2s ease;
  white-space: nowrap;
}

.file-manager__upload-btn:hover {
  background: var(--color-surface);
  border-color: var(--color-accent);
  color: var(--color-accent);
}

.file-manager__upload-btn svg {
  width: 18px;
  height: 18px;
}

.file-manager__search-wrapper {
  flex: 1;
  position: relative;
  display: flex;
  align-items: center;
}

.file-manager__search-icon {
  position: absolute;
  left: 12px;
  width: 18px;
  height: 18px;
  color: var(--color-text-secondary);
  pointer-events: none;
}

.file-manager__search {
  width: 100%;
  padding: 10px 36px 10px 40px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.9rem;
  transition: all 0.2s ease;
}

.file-manager__search:focus {
  outline: none;
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px rgba(26, 188, 156, 0.1);
}

.file-manager__search::placeholder {
  color: var(--color-text-secondary);
}

.file-manager__search-clear {
  position: absolute;
  right: 8px;
  width: 24px;
  height: 24px;
  padding: 0;
  background: transparent;
  border: none;
  color: var(--color-text-secondary);
  cursor: pointer;
  display: flex;
  align-items: center;
  justify-content: center;
  border-radius: 50%;
  transition: all 0.2s ease;
}

.file-manager__search-clear:hover {
  background: var(--color-surface);
  color: var(--color-text-primary);
}

.file-manager__search-clear svg {
  width: 14px;
  height: 14px;
}

.file-manager__filter-indicator {
  display: flex;
  align-items: center;
  gap: var(--gap-sm);
  padding: 10px var(--gap-md);
  background: rgba(26, 188, 156, 0.1);
  border-bottom: 1px solid rgba(26, 188, 156, 0.2);
  color: var(--color-accent);
  font-size: 0.85rem;
}

.file-manager__filter-indicator svg {
  width: 16px;
  height: 16px;
  flex-shrink: 0;
}

.file-manager__filter-indicator span {
  flex: 1;
}

.file-manager__filter-clear {
  padding: 4px 10px;
  background: transparent;
  border: 1px solid var(--color-accent);
  border-radius: var(--radius-small);
  color: var(--color-accent);
  font-size: 0.8rem;
  cursor: pointer;
  transition: all 0.2s ease;
}

/* Column headers - direct child of scroll container for proper sticky */
.file-manager__columns {
  display: flex;
  align-items: center;
  gap: 12px; /* Same gap as tree item */
  padding: 8px 16px 8px 12px;
  border-bottom: 1px solid var(--color-border);
  background: var(--color-surface);
  position: sticky;
  top: 0;
  z-index: 10;
}

/* Spacer to match tree item toggle */
.file-manager__column-spacer {
  width: 24px;
  flex-shrink: 0;
}

/* Spacer to match tree item icon */
.file-manager__column-icon-spacer {
  width: 40px;
  flex-shrink: 0;
}

.file-manager__column {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 10px 0;
  background: transparent;
  border: none;
  color: var(--color-text-secondary);
  font-size: 0.8rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.15s ease;
  white-space: nowrap;
}

.file-manager__column:hover {
  color: var(--color-text-primary);
}

.file-manager__column--active {
  color: var(--color-text-primary);
}

.file-manager__column--name {
  flex: 1;
  justify-content: flex-start;
}

.file-manager__column--size {
  width: 80px;
  justify-content: flex-end;
  padding-right: 12px;
  flex-shrink: 0;
}

.file-manager__column--date {
  width: 140px;
  justify-content: flex-end;
  padding-right: 12px;
  flex-shrink: 0;
}

.file-manager__column--actions {
  /* Match tree item actions: 3 buttons (36px each) + 2 gaps (8px each) = 124px */
  width: 124px;
  flex-shrink: 0;
}

.file-manager__sort-icon {
  width: 14px;
  height: 14px;
  flex-shrink: 0;
  transition: transform 0.15s ease;
}

.file-manager__sort-icon--desc {
  transform: rotate(180deg);
}

.file-manager__filter-clear:hover {
  background: var(--color-accent);
  color: white;
}

.file-manager__content {
  flex: 1;
  overflow-y: auto;
  /* No padding - sticky header needs to be at true top */
  transition: background-color 0.2s ease;
}

.file-manager__content--drop-target {
  background: rgba(26, 188, 156, 0.05);
  outline: 2px dashed var(--color-accent);
  outline-offset: -4px;
}

.file-manager__empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  height: 100%;
  min-height: 250px;
  padding: 8px;
  color: var(--color-text-secondary);
}

.file-manager__empty-icon {
  width: 64px;
  height: 64px;
  margin-bottom: var(--gap-md);
  opacity: 0.4;
}

.file-manager__empty-title {
  margin: 0;
  font-size: 1rem;
  font-weight: 500;
  color: var(--color-text-primary);
}

.file-manager__empty-hint {
  margin: var(--gap-xs) 0 0 0;
  font-size: 0.875rem;
  opacity: 0.7;
}

.file-tree {
  display: flex;
  flex-direction: column;
  padding: 0 8px 8px 8px; /* Add padding for tree items */
}

.file-manager__storage-info {
  padding: 8px 16px;
  font-size: 0.75rem;
  color: var(--color-text-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  border-top: 1px solid var(--color-border);
}

.file-manager__footer {
  padding: var(--gap-md);
  border-top: 1px solid var(--color-border);
  display: flex;
  justify-content: center;
  background: var(--color-surface);
  border-radius: 0 0 16px 16px;
}

.file-manager__close-btn {
  padding: 10px 32px;
  background: var(--gradient-accent);
  color: white;
  border: none;
  border-radius: var(--radius-small);
  font-size: 0.95rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
}

.file-manager__close-btn:hover {
  transform: translateY(-1px);
  box-shadow: 0 4px 12px rgba(26, 188, 156, 0.3);
}

/* New Folder Dialog */
.new-folder-dialog {
  padding: var(--gap-lg);
}

.new-folder-dialog__title {
  margin: 0 0 var(--gap-md) 0;
  font-size: 1.1rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.new-folder-dialog__input {
  width: 100%;
  padding: 12px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  color: var(--color-text-primary);
  font-size: 0.95rem;
  margin-bottom: var(--gap-md);
}

.new-folder-dialog__input:focus {
  outline: none;
  border-color: var(--color-accent);
}

.new-folder-dialog__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--gap-sm);
}

.new-folder-dialog__cancel,
.new-folder-dialog__submit {
  padding: 10px 20px;
  border-radius: var(--radius-small);
  font-size: 0.9rem;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s ease;
}

.new-folder-dialog__cancel {
  background: transparent;
  border: 1px solid var(--color-border);
  color: var(--color-text-secondary);
}

.new-folder-dialog__cancel:hover {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
}

.new-folder-dialog__submit {
  background: var(--color-accent);
  border: none;
  color: white;
}

.new-folder-dialog__submit:hover:not(:disabled) {
  background: var(--color-accent-hover, #16a085);
}

.new-folder-dialog__submit:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

/* ---- Picker (opened by a plugin) ---- */
.file-manager__save-in {
  padding: 10px var(--gap-md);
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  border-bottom: 1px solid var(--color-border);
}

.file-manager__save-in b {
  color: var(--color-text-primary);
  font-weight: 600;
}

.file-manager__save-name {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 12px var(--gap-md) 0;
  border-top: 1px solid var(--color-border);
}

.file-manager__save-name label {
  font-size: 0.8rem;
  font-weight: 600;
  color: var(--color-text-secondary);
}

.file-manager__save-name .file-manager__search {
  padding-left: 12px;
  height: 44px;
  box-sizing: border-box;
}

.file-manager__replace {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin: 12px var(--gap-md) 0;
  padding: 12px 14px;
  border-radius: var(--radius-small);
  background: color-mix(in srgb, #f0b955 14%, transparent);
}

.file-manager__replace p {
  flex: 1;
  min-width: 180px;
  margin: 0;
  color: var(--color-text-primary);
  line-height: 1.4;
}

.file-manager__footer--picker {
  justify-content: flex-end;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.file-manager__footer-info {
  margin-right: auto;
  color: var(--color-text-secondary);
  font-size: 0.85rem;
}

.file-manager__footer-btn {
  height: 46px;
  padding: 0 22px;
  border: none;
  border-radius: var(--radius-small);
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  font-size: 0.95rem;
  font-weight: 600;
  cursor: pointer;
}

.file-manager__footer-btn--primary {
  background: var(--gradient-accent);
  color: white;
}

.file-manager__footer-btn:disabled {
  opacity: 0.5;
  cursor: default;
}

.file-manager__filter-pick-all {
  margin-left: auto;
  height: 36px;
  padding: 0 14px;
  border: none;
  background: var(--gradient-accent);
  color: white;
  font-weight: 600;
}
</style>
