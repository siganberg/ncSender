// Accessory inputs shown in the toolbar's Pins list.
//
// An accessory that has inputs of its own (the RapidChangeATC Air's tool
// setter and tool sensor, the Wireless I/O's inputs, a wireless probe) gets a
// row per input there, next to the controller's pins. The rows are there while
// the accessory is paired or on a cable, and go when it is unpaired; while it
// is asleep, resting in low power or out of range they stay, with no state. The state comes from
// what the device reports by itself: the server relays a sensor change at
// once, so a row follows the input without polling.

import { reactive } from 'vue';
import { api } from './api.js';

/**
 * `known` is false while the accessory is not answering: the row shows no state.
 * `plain`: on is as normal as off (a tool in the spindle), so it is no warning.
 */
export interface AccessoryPin { key: string; label: string; triggered: boolean; known: boolean; plain?: boolean }

interface Seen { registered: boolean; connected: boolean; payload: string }

const devices: Record<string, Seen> = {};
export const accessoryPins = reactive<{ list: AccessoryPin[] }>({ list: [] });

// Wireless probes, by the name they report under ("ncprobe" is the 3D probe's older name).
const PROBES: Record<string, string> = {
  nc3dair: '3D Wireless Probe', ncprobe: '3D Wireless Probe', nczeroair: 'Wireless Probe',
};

// Which RapidChangeATC Air sensors are in use: one that is turned off has no row.
const rapidChange = { tls: true, ir: true, asked: false };

/** Called when the sensors are turned on or off from the accessory's page. */
export function setRapidChangeSensors(tls: boolean, ir: boolean) {
  rapidChange.tls = tls;
  rapidChange.ir = ir;
  rebuild();
}

async function askRapidChangeSensors() {
  if (rapidChange.asked) return;
  rapidChange.asked = true;
  try {
    const res = await fetch(`${api.baseUrl}/api/accessories/ncrapidchange/sensors`);
    if (!res.ok) { rapidChange.asked = false; return; }
    const s = await res.json();
    setRapidChangeSensors(s?.tls !== false, s?.ir !== false);
  } catch {
    rapidChange.asked = false;
  }
}

// The leading digit of a state frame ("2:E:41:R" -> 2), or null for any other line.
function frameBits(payload: string): number | null {
  const m = /^(\d):[A-Z]:/.exec(payload);
  return m ? Number(m[1]) : null;
}

// A reply to a command ("$COVER:1 open") says nothing about the inputs.
const reportsInputs = (name: string, payload: string) =>
  name === 'xio' ? /(?:^|\s)in\d+=\d/.test(payload) : frameBits(payload) != null;

/** The rows of a device, from its last report (empty when it has not reported). */
export function pinsOf(name: string, payload: string, known = true): AccessoryPin[] {
  const bits = frameBits(payload);
  const pin = (key: string, label: string, on: boolean): AccessoryPin =>
    ({ key: `${name}:${key}`, label, triggered: known && on, known });
  if (name === 'ncrapidchange') {
    // Bit 0 = tool setter, bit 1 = tool sensor (IR beam).
    const pins: AccessoryPin[] = [];
    const k = known && bits != null;
    if (rapidChange.tls) pins.push({ ...pin('tls', 'RCA TLS', ((bits ?? 0) & 1) !== 0), known: k, triggered: k && ((bits ?? 0) & 1) !== 0 });
    if (rapidChange.ir) pins.push({ ...pin('ir', 'RCA Tool Sensor', ((bits ?? 0) & 2) !== 0), known: k, triggered: k && ((bits ?? 0) & 2) !== 0 });
    return pins;
  }
  if (name in PROBES) {
    // Bit 0 = the probe is touching.
    const k = known && bits != null;
    return [{ key: `${name}:contact`, label: PROBES[name], known: k, triggered: k && ((bits ?? 0) & 1) !== 0 }];
  }
  if (name === 'xio') {
    // "status … in0=0 in1=1 …" or "in 2 1 in0=0 in1=1 …", already inverted by the server.
    const pins: AccessoryPin[] = [];
    for (const m of payload.matchAll(/(?:^|\s)in(\d+)=(\d+)/g))
      pins.push({ ...pin(m[1], `I/O In ${Number(m[1]) + 1}`, m[2] !== '0'), plain: true });
    return pins.sort((a, b) => a.key.localeCompare(b.key, undefined, { numeric: true }));
  }
  return [];
}

function rebuild() {
  const list: AccessoryPin[] = [];
  for (const name of Object.keys(devices).sort()) {
    const d = devices[name];
    if (d.registered) list.push(...pinsOf(name, d.payload, d.connected));
  }
  accessoryPins.list = list;
}

function apply(name: string, payload: string) {
  // Resting in low power: its sensors are off, so the rows show no state.
  if (payload === '$SLEEP' && devices[name]) {
    devices[name].payload = '';
    rebuild();
    return;
  }
  if (!reportsInputs(name, payload)) return;
  const was = devices[name]?.connected;
  devices[name] = { registered: true, connected: true, payload };
  if (name === 'ncrapidchange' && !was) { rapidChange.asked = false; askRapidChangeSensors(); }
  rebuild();
}

// The server's list is what is registered: an unpaired device is no longer in it.
async function refresh() {
  try {
    const res = await fetch(`${api.baseUrl}/api/dongle/devices`);
    if (!res.ok) return;
    const all = await res.json();
    if (!Array.isArray(all)) return;
    for (const name of Object.keys(devices)) delete devices[name];
    for (const d of all) {
      const name = String(d?.name ?? '').toLowerCase();
      if (!name || !(d?.paired || d?.connected)) continue;
      const payload = String(d?.lastMessage ?? '');
      devices[name] = { registered: true, connected: !!d?.connected, payload: reportsInputs(name, payload) ? payload : '' };
      if (name === 'ncrapidchange' && d?.connected) askRapidChangeSensors();
    }
    rebuild();
  } catch {
    // Keep the last answer.
  }
}

let watching = false;
/** Start following accessory inputs. Safe to call more than once. */
export function watchAccessoryPins() {
  if (watching) return;
  watching = true;
  refresh();
  api.on('dongle:device-changed', refresh);
  api.on('dongle:device-message', (msg: any) => {
    const name = String(msg?.name ?? '').toLowerCase();
    if (name) apply(name, String(msg?.payload ?? ''));
  });
}
