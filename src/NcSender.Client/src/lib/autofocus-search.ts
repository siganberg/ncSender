import type { Directive } from 'vue';
import { settingsStore } from './settings-store.js';
import { detect as detectKiosk } from '@/composables/useKioskDetection';

// Focus a page's search box when it opens, so a mouse-and-keyboard user can
// type straight away. Skipped wherever focusing would pop up an on-screen
// keyboard: touch-first devices, the kiosk, and when Pro's on-screen
// keyboard is on. A missing virtualKeyboardEnabled setting (community
// builds) counts as off; settings that haven't loaded yet skip the focus.
export async function shouldAutofocusSearch(): Promise<boolean> {
  if (!window.matchMedia?.('(hover: hover) and (pointer: fine)').matches) return false;
  if (!settingsStore.loaded) return false;
  if ((settingsStore.data as any)?.virtualKeyboardEnabled === true) return false;
  return !(await detectKiosk());
}

function typingElsewhere(el: HTMLElement): boolean {
  const active = document.activeElement as HTMLElement | null;
  return !!active && active !== el && active.matches('input, textarea, select, [contenteditable="true"]');
}

export const vAutofocusSearch: Directive<HTMLInputElement> = {
  mounted(el) {
    shouldAutofocusSearch().then((ok) => {
      if (ok && el.isConnected && !typingElsewhere(el)) el.focus({ preventScroll: true });
    });
  },
};
