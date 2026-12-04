import type { Directive } from 'vue';
import { detect as detectKiosk } from '@/composables/useKioskDetection';

// Focus a page's search box when it opens, so a mouse-and-keyboard user can
// type straight away. Skipped wherever focusing would pop up an on-screen
// keyboard: touch-first devices and the kiosk.
export async function shouldAutofocusSearch(): Promise<boolean> {
  if (!window.matchMedia?.('(hover: hover) and (pointer: fine)').matches) return false;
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
