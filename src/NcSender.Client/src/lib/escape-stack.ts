const escapeHandlers: Array<() => void> = ((window as any).__ncDialogEscStack ||= []);

if (!(window as any).__ncDialogEscBound) {
  window.addEventListener('keydown', (e: KeyboardEvent) => {
    if (e.key !== 'Escape') return;
    // ESC in a search box with text clears it first; the next ESC closes.
    const target = e.target;
    if (target instanceof HTMLInputElement && target.type === 'search' && target.value) {
      e.preventDefault();
      target.value = '';
      target.dispatchEvent(new Event('input', { bubbles: true }));
      return;
    }
    const top = escapeHandlers[escapeHandlers.length - 1];
    if (top) top();
  });
  (window as any).__ncDialogEscBound = true;
}

export function pushEscapeHandler(handler: () => void): () => void {
  escapeHandlers.push(handler);
  return () => {
    const i = escapeHandlers.lastIndexOf(handler);
    if (i !== -1) escapeHandlers.splice(i, 1);
  };
}
