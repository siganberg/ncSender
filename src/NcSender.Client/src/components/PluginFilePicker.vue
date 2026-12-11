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

<!--
  The File Manager as a file picker for plugins: window.ncFiles.

    ncFiles.open({ title?, action?, extensions?, folder? })      -> { path, name } | null
    ncFiles.open({ multiple: true, onPick(file), action?, ... }) -> [{ path, name }, ...] when closed
      onPick gets one { path, name } per Add, or an array of them for "Add all".
    ncFiles.save({ title?, folder?, name?, extensions? })        -> { path, name } | null

  Paths are relative to the File Manager root, as /api/gcode-files/file?path=
  takes them. The plugin reads or writes the file itself. Plugins check
  `window.ncFiles` before using it, so they keep working on older versions.
-->
<template>
  <FileManagerDialog
    :show="!!request"
    :picker="request"
    @pick="onPick"
    @close="finish(null)"
  />
</template>

<script setup lang="ts">
import { ref, onMounted, onUnmounted } from 'vue';
import FileManagerDialog, { type FilePickerRequest, type PickedFile } from '../features/file-manager/FileManagerDialog.vue';

interface OpenOptions extends Omit<FilePickerRequest, 'mode'> {
  onPick?: (file: PickedFile | PickedFile[]) => void;
}

const request = ref<FilePickerRequest | null>(null);
let current: { resolve: (v: any) => void; options: OpenOptions; picked: PickedFile[] } | null = null;

const finish = (value: PickedFile | null) => {
  const c = current;
  if (!c) return;
  current = null;
  request.value = null;
  c.resolve(c.options.multiple ? c.picked : value);
};

const start = (mode: 'open' | 'save', options: OpenOptions = {}) => {
  // A second call while one is open replaces it; the first gets its "cancelled" answer.
  if (current) finish(null);
  return new Promise<any>((resolve) => {
    const opts = { ...options, multiple: mode === 'open' && !!options.multiple };
    current = { resolve, options: opts, picked: [] };
    request.value = {
      mode,
      title: opts.title,
      action: opts.action,
      multiple: opts.multiple,
      extensions: Array.isArray(opts.extensions) ? opts.extensions : undefined,
      folder: opts.folder,
      name: opts.name,
    };
  });
};

const onPick = (file: PickedFile | PickedFile[]) => {
  if (!current) return;
  if (!current.options.multiple) { if (!Array.isArray(file)) finish(file); return; }
  current.picked.push(...(Array.isArray(file) ? file : [file]));
  try {
    current.options.onPick?.(file);
  } catch (err) {
    console.error('[ncFiles] onPick failed', err);
  }
};

const ncFiles = {
  version: 1,
  open: (options?: OpenOptions) => start('open', options),
  save: (options?: OpenOptions) => start('save', options),
  isOpen: () => !!current,
};

onMounted(() => { (window as any).ncFiles = ncFiles; });
onUnmounted(() => {
  finish(null);
  if ((window as any).ncFiles === ncFiles) delete (window as any).ncFiles;
});
</script>
