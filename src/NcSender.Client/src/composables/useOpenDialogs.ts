/*
 * This file is part of ncSender.
 *
 * ncSender is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */

import { computed, onScopeDispose, ref, watch } from 'vue';

const openCount = ref(0);

export const isAnyDialogOpen = computed(() => openCount.value > 0);

/** Counts a full-screen dialog as open for as long as `isOpen` holds and its component lives. */
export function trackOpenDialog(isOpen: () => boolean = () => true): void {
  let counted = false;
  const set = (open: boolean) => {
    if (open === counted) return;
    counted = open;
    openCount.value += open ? 1 : -1;
  };
  watch(isOpen, set, { immediate: true });
  onScopeDispose(() => set(false));
}
