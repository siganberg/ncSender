// What the controller's network address may be: an IPv4 address, or a name
// the computer can look up ("fluidnc.local", "cnc", "mill.shop.lan").

const IPV4_SHAPE = /^\d{1,3}(\.\d{1,3}){3}$/;
const LABEL = /^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$/i;

export function isHostAddress(value: string | undefined | null): boolean {
  const host = (value ?? '').trim();
  if (!host || host.length > 253) return false;
  // Four groups of digits is meant as an IP address, so it has to be a real one.
  if (IPV4_SHAPE.test(host)) return host.split('.').every((part) => Number(part) <= 255);
  // A name: letters, digits and hyphens between dots; a closing dot is allowed.
  const labels = host.replace(/\.$/, '').split('.');
  // All digits and dots, but not four groups: a mistyped IP address.
  if (labels.every((label) => /^\d+$/.test(label))) return false;
  return labels.every((label) => LABEL.test(label));
}
