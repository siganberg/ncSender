// Outputs that plugins registered with ncSender (pluginContext.outputs): the
// list, and what each one is now. The server sends the whole list again on
// every change.

import { reactive } from 'vue';
import { api } from './api.js';
import { pluginOutputRef } from './aux-outputs';

export interface PluginOutput {
  pluginId: string;
  id: string;
  name: string;
  on: boolean;
}

export const pluginOutputs = reactive<{ list: PluginOutput[] }>({ list: [] });

const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

/** The registered output an on/off command names, or null (also when its plugin is off). */
export function findPluginOutput(command: string | undefined | null): PluginOutput | null {
  const ref = pluginOutputRef(command);
  if (!ref) return null;
  return pluginOutputs.list.find((o) => same(o.pluginId, ref.pluginId) && same(o.id, ref.id)) ?? null;
}

let watching = false;

/** Starts following the list; safe to call from every component that needs it. */
export function watchPluginOutputs(): void {
  if (watching) return;
  watching = true;
  api.on('plugin:outputs', (list: unknown) => {
    if (Array.isArray(list)) pluginOutputs.list = list as PluginOutput[];
  });
  fetch(`${api.baseUrl}/api/plugins/outputs`)
    .then((res) => (res.ok ? res.json() : null))
    .then((list) => {
      if (Array.isArray(list)) pluginOutputs.list = list as PluginOutput[];
    })
    .catch(() => {
      // The next change from the server fills it in.
    });
}
