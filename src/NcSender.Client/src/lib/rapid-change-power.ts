// The RapidChangeATC Air's power state, shared between its settings panel
// (which reads it and wakes the board) and the Accessories page header (which
// shows it and carries the Wake button).
import { reactive } from 'vue';

export const rapidChangePower = reactive({
  /** null until the board has been read. */
  awake: null as boolean | null,
  waking: false,
  error: '',
  wake: null as (() => void) | null,
  hibernating: false,
  hibernate: null as (() => void) | null,
  // The dust cover, opened and closed from the page header. hasCover is null
  // while not known (asleep since ncSender started).
  hasCover: null as boolean | null,
  coverOpen: false,
  coverMoving: false,
  coverError: '',
  moveCover: null as ((open: boolean) => void) | null,
});
