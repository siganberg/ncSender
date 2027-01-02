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
  <div v-if="show" class="plugin-dialog-backdrop" @click.self="handleBackdropClick">
    <div class="plugin-dialog-container">
      <div class="plugin-dialog">
        <div class="plugin-dialog-header">
          <h3>{{ dialogData.title }}</h3>
          <button v-if="isClosable" class="close-button" type="button" @click="closeDialog" aria-label="Close dialog">
            <svg xmlns="http://www.w3.org/2000/svg" width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round">
              <line x1="6" y1="6" x2="18" y2="18"/>
              <line x1="18" y1="6" x2="6" y2="18"/>
            </svg>
          </button>
        </div>
        <div
          class="plugin-dialog-content"
          ref="dialogContent"
          :key="contentKey"
          v-html="dialogData.content"
        ></div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount, nextTick } from 'vue';
import { api } from '@/lib/api';
import { trackOpenDialog } from '@/composables/useOpenDialogs';

interface PluginDialogData {
  pluginId: string;
  dialogId?: string;
  title: string;
  content: string;
  options: Record<string, any>;
}

const show = ref(false);
trackOpenDialog(() => show.value);
const dialogData = ref<PluginDialogData>({
  pluginId: '',
  title: '',
  content: '',
  options: {}
});
const dialogContent = ref<HTMLDivElement | null>(null);
// Rebuilds the content for each new dialog so its scripts start fresh
const contentKey = ref(0);
let showGeneration = 0;

let unsubscribe: (() => void) | null = null;

const isClosable = computed(() => {
  return dialogData.value.options.closable !== false;
});

const handlePluginDialog = async (data: PluginDialogData) => {
  // Same dialog again while open: keep its elements and don't rerun its scripts
  if (show.value
    && data.pluginId === dialogData.value.pluginId
    && data.title === dialogData.value.title
    && data.content === dialogData.value.content) {
    dialogData.value = data;
    return;
  }

  const generation = ++showGeneration;
  dialogData.value = data;
  contentKey.value++;
  show.value = true;

  // Send initial server state to plugin
  try {
    const currentState = await api.getServerState();
    window.postMessage({
      type: 'server-state-update',
      state: currentState
    }, '*');
  } catch (error) {
    console.warn('Failed to get initial server state for plugin:', error);
  }

  // Execute scripts after DOM is updated, for the latest dialog only
  nextTick(() => {
    if (generation === showGeneration) executeScripts();
  });
};

const executeScripts = () => {
  const contentEl = dialogContent.value;
  if (!contentEl) return;

  // Find all script tags in the content
  const scripts = contentEl.querySelectorAll('script');
  scripts.forEach((oldScript) => {
    const newScript = document.createElement('script');

    // Copy attributes
    Array.from(oldScript.attributes).forEach((attr) => {
      newScript.setAttribute(attr.name, attr.value);
    });

    // Copy script content
    newScript.textContent = oldScript.textContent;

    // Replace old script with new one to trigger execution
    oldScript.parentNode?.replaceChild(newScript, oldScript);
  });
};

const closeDialog = (response: any = null) => {
  // Send response back to server if dialogId exists
  if (dialogData.value.dialogId) {
    api.sendWebSocketMessage('plugin-dialog-response', {
      dialogId: dialogData.value.dialogId,
      response
    });
  }
  show.value = false;
};

const handleBackdropClick = () => {
  if (isClosable.value) {
    closeDialog();
  }
};

const handlePostMessage = (event: MessageEvent) => {
  if (!event.data || !event.data.type) return;

  // Handle close dialog message
  if (event.data.type === 'close-plugin-dialog') {
    closeDialog(event.data.data);
    return;
  }

  // Forward plugin-specific messages to the backend
  if (dialogData.value.pluginId && event.data.type === 'plugin-message') {
    // Extract the inner data object and forward that to the plugin via WebSocket
    api.sendWebSocketMessage(`plugin:${dialogData.value.pluginId}:message`, event.data.data);
  }
};

const handleKeydown = (event: KeyboardEvent) => {
  // Escape belongs to the file picker while a plugin has it open over this dialog
  if ((window as any).ncFiles?.isOpen?.()) return;
  if (event.key === 'Escape' && show.value && isClosable.value) {
    closeDialog();
  }
};

let serverStateUnsubscribe: (() => void) | null = null;
let cncDataUnsubscribe: (() => void) | null = null;
let cncDataQuietUnsubscribe: (() => void) | null = null;
let cncErrorUnsubscribe: (() => void) | null = null;
let closeDialogUnsubscribe: (() => void) | null = null;

const forwardServerState = (state: any) => {
  if (!show.value) return;

  // Forward server state updates to plugin dialog via postMessage
  window.postMessage({
    type: 'server-state-update',
    state: state
  }, '*');
};

const forwardCNCData = (data: any) => {
  if (!show.value) return;

  // Forward cnc-data to plugin dialog via postMessage
  window.postMessage({
    type: 'cnc-data',
    data: data
  }, '*');
};

// Controller errors and alarms (GitHub #78), as { type: 'cnc-error', error }
const forwardCNCError = (error: any) => {
  if (!show.value) return;
  window.postMessage({ type: 'cnc-error', error }, '*');
};

const handleCloseDialog = (data: { dialogId: string }) => {
  // Close dialog if it matches the current dialog (multi-client sync)
  if (show.value && dialogData.value.dialogId === data.dialogId) {
    show.value = false;
  }
};

onMounted(() => {
  // Listen for plugin:show-dialog events from WebSocket
  unsubscribe = api.on('plugin:show-dialog', handlePluginDialog);

  // Subscribe to server state updates and forward to plugin
  serverStateUnsubscribe = api.onServerStateUpdated(forwardServerState);

  // Subscribe to cnc-data events and forward to plugin
  cncDataUnsubscribe = api.on('cnc-data', forwardCNCData);

  // Same for output the sender kept off the terminal (meta.quiet
  // terminalResponse) — plugins asked for it, so they still get it, and
  // it arrives as an ordinary cnc-data message on their side.
  cncDataQuietUnsubscribe = api.on('cnc-data-quiet', forwardCNCData);

  cncErrorUnsubscribe = api.on('cnc-error', forwardCNCError);

  // Listen for close-dialog events (multi-client sync)
  closeDialogUnsubscribe = api.on('plugin:close-dialog', handleCloseDialog);

  // Listen for postMessage events from dialog iframe
  window.addEventListener('message', handlePostMessage);
  window.addEventListener('keydown', handleKeydown);
});

onBeforeUnmount(() => {
  if (unsubscribe) {
    unsubscribe();
  }
  if (serverStateUnsubscribe) {
    serverStateUnsubscribe();
  }
  if (cncDataQuietUnsubscribe) {
    cncDataQuietUnsubscribe();
  }
  if (cncDataUnsubscribe) {
    cncDataUnsubscribe();
  }
  if (cncErrorUnsubscribe) {
    cncErrorUnsubscribe();
  }
  if (closeDialogUnsubscribe) {
    closeDialogUnsubscribe();
  }
  window.removeEventListener('message', handlePostMessage);
  window.removeEventListener('keydown', handleKeydown);
});
</script>

<style scoped>
.plugin-dialog-backdrop {
  position: fixed;
  top: 0;
  left: 0;
  width: 100%;
  height: 100%;
  background: rgba(0, 0, 0, 0.5);
  display: flex;
  justify-content: center;
  align-items: center;
  z-index: 9999;
}

.plugin-dialog-container {
  background: var(--color-surface);
  border-radius: 16px;
  box-shadow: 0 25px 50px -12px rgba(0, 0, 0, 0.25), 0 0 0 1px rgba(255, 255, 255, 0.1);
  width: auto;
  min-width: 320px;
  max-height: 85vh;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.plugin-dialog {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
}

.plugin-dialog-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: var(--gap-md);
  border-bottom: 1px solid var(--color-border);
  flex-shrink: 0;
}

.plugin-dialog-header h3 {
  margin: 0;
  font-size: 1.25rem;
  font-weight: 700;
  color: var(--color-text-primary);
}

.close-button {
  background: transparent;
  border: none;
  padding: 4px;
  cursor: pointer;
  color: var(--color-text-secondary);
  display: flex;
  align-items: center;
  justify-content: center;
  border-radius: var(--radius-small);
  transition: all 0.2s ease;
}

.close-button:hover {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
}

.plugin-dialog-content {
  flex: 1;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  color: var(--color-text-primary);
}

.plugin-dialog-content :deep(h1),
.plugin-dialog-content :deep(h2),
.plugin-dialog-content :deep(h3),
.plugin-dialog-content :deep(h4),
.plugin-dialog-content :deep(h5),
.plugin-dialog-content :deep(h6) {
  margin-top: 0;
  color: var(--color-text-primary);
}

.plugin-dialog-content :deep(p) {
  margin: var(--gap-sm) 0;
  line-height: 1.5;
}

.plugin-dialog-content :deep(pre) {
  background: var(--color-surface-muted);
  padding: var(--gap-sm);
  border-radius: var(--radius-small);
  overflow-x: auto;
  font-family: 'JetBrains Mono', monospace;
  font-size: 0.85rem;
}

.plugin-dialog-content :deep(button) {
  background: var(--color-accent);
  color: white;
  border: none;
  padding: var(--gap-sm) var(--gap-md);
  border-radius: var(--radius-small);
  cursor: pointer;
  font-weight: 500;
  transition: opacity 0.2s ease;
}

.plugin-dialog-content :deep(button:hover) {
  opacity: 0.9;
}
</style>
