import * as THREE from 'three';
import modelUrl from './models/autozeroair.ncfx?url';

/**
 * The AutoZeroAir probe, baked from its STEP (models/autozeroair.ncfx): "NCFX",
 * header length, JSON header, then the buffers. Its origin is the hole's
 * centre at the level of the seat, in mm, top up. The caller owns the
 * geometries and disposes them.
 */
export async function loadAutoZeroAirModel(): Promise<{ role: string; geometry: THREE.BufferGeometry }[]> {
  const buffer = await (await fetch(modelUrl)).arrayBuffer();
  const view = new DataView(buffer);
  if (view.getUint32(0, true) !== 0x5846434e) throw new Error('Not a probe model');
  const headerLength = view.getUint32(4, true);
  const header = JSON.parse(new TextDecoder().decode(new Uint8Array(buffer, 8, headerLength)));
  const base = 8 + headerLength;
  const [ox, oy, oz] = header.origin;
  return header.groups.map((g: any) => {
    const q = new Uint16Array(buffer, base + g.pos, g.verts * 3);
    const position = new Float32Array(g.verts * 3);
    for (let i = 0; i < position.length; i += 3) {
      position[i] = ox + q[i] * header.scale;
      position[i + 1] = oy + q[i + 1] * header.scale;
      position[i + 2] = oz + q[i + 2] * header.scale;
    }
    const n = new Int8Array(buffer, base + g.nrm, g.verts * 3);
    const normal = new Float32Array(g.verts * 3);
    for (let i = 0; i < normal.length; i++) normal[i] = n[i] / 127;
    const Index = g.index === 'u32' ? Uint32Array : Uint16Array;
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.BufferAttribute(position, 3));
    geometry.setAttribute('normal', new THREE.BufferAttribute(normal, 3));
    geometry.setIndex(new THREE.BufferAttribute(new Index(buffer, base + g.idx, g.tris * 3).slice(), 1));
    return { role: g.role as string, geometry };
  });
}

/**
 * The probe pictures' lighting, as a matcap: the usual one, or a brighter one
 * for polished steel and the board, which came out dull under the usual one.
 */
export function matcapTexture(bright: boolean): THREE.CanvasTexture {
  const size = 256;
  const c = document.createElement('canvas');
  c.width = c.height = size;
  const ctx = c.getContext('2d')!;
  ctx.fillStyle = bright ? '#565e69' : '#1a1e24';
  ctx.fillRect(0, 0, size, size);
  const key = ctx.createRadialGradient(size * 0.36, size * 0.30, 0, size * 0.5, size * 0.5, size * 0.62);
  const stops: [number, string][] = bright
    ? [[0, '#ffffff'], [0.2, '#f1f4f8'], [0.55, '#bcc4cf'], [0.85, '#7c8592'], [1, '#565e69']]
    : [[0, '#ffffff'], [0.18, '#dfe5ec'], [0.5, '#8c97a5'], [0.82, '#444c57'], [1, '#1f242b']];
  stops.forEach(([at, tone]) => key.addColorStop(at, tone));
  ctx.fillStyle = key;
  ctx.beginPath(); ctx.arc(size / 2, size / 2, size / 2, 0, Math.PI * 2); ctx.fill();
  return new THREE.CanvasTexture(c);
}
