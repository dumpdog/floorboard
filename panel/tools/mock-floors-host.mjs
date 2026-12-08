// Mock Floorboard host for working on several floors: `node tools/mock-floors-host.mjs [port] [fixtureDir]` (default 8095, tools/fixtures/three-floors).
// Serves a snapshot with invented rooms and lights that match the fixture floor plan (Upstairs level 1, Ground floor level 0, Basement level -1),
// the plan files at /api/floorplans/<name> (no extension, like the real host), handles light.on / light.off / light.set and floorplan.save (kept in memory),
// and serves the built panel from ../dist (run `npm run build` first). No real data.
import http from 'node:http';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const port = Number(process.argv[2] || 8095);
const fixture = path.resolve(process.argv[3] || path.join(here, 'fixtures', 'three-floors'));
const names = ['Living Room', 'Kitchen', 'Office', 'Bedroom', 'Bathroom', 'Loft', 'Guest Room', 'Study', 'Rec Room', 'Laundry', 'Garden Shed'];
const rooms = names.map((name, i) => ({ id: i + 1, name }));
const roomId = (n) => rooms.find((r) => r.name === n).id;
const lightDefs = [['Living Room Lights', 'Living Room', 1], ['Kitchen Pendant', 'Kitchen', 0], ['Office Lamp', 'Office', 0], ['Bedroom Lamp', 'Bedroom', 0], ['Bathroom Light', 'Bathroom', 0],
  ['Loft Lamp', 'Loft', 1], ['Guest Room Light', 'Guest Room', 0], ['Study Lamp', 'Study', 0], ['Rec Room Lights', 'Rec Room', 0], ['Laundry Light', 'Laundry', 0], ['Shed Light', 'Garden Shed', 0]];
const lights = lightDefs.map(([name, room, on], i) => ({ id: 100 + i, name, roomId: roomId(room), level: on ? 0.8 : 0, on: !!on, online: true }));
let seq = 1, rev = 1;
let planJson = fs.readFileSync(path.join(fixture, 'floorplan.json'), 'utf8');
const clients = new Set();

const frame = (obj) => `HP1|${Math.floor(Math.random() * 1e6)}|1|1|${JSON.stringify(obj)}`;
function wsSend(sock, text) {
  const b = Buffer.from(text); let h;
  if (b.length < 126) h = Buffer.from([0x81, b.length]);
  else if (b.length < 65536) { h = Buffer.alloc(4); h[0] = 0x81; h[1] = 126; h.writeUInt16BE(b.length, 2); }
  else { h = Buffer.alloc(10); h[0] = 0x81; h[1] = 127; h.writeBigUInt64BE(BigInt(b.length), 2); }
  sock.write(Buffer.concat([h, b]));
}
const snapshot = () => ({ v: 1, type: 'snapshot', seq, rooms, lights, scenes: [], media: [], thermostats: [], players: [], cameras: [], alarms: [], sensors: [], weather: [], floorplanRev: rev });
const broadcast = (o) => { for (const c of clients) wsSend(c, frame(o)); };
function setLight(id, on, level) {
  const l = lights.find((x) => x.id === id); if (!l) return;
  l.on = on; l.level = on ? (level ?? (l.level || 1)) : 0;
  broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [{ k: 'light', id, prop: 'on', value: l.on }, { k: 'light', id, prop: 'level', value: l.level }] });
}
const frames = new Map();   // HP1 uplink reassembly for long commands (floorplan.save)
function onText(sock, text) {
  const m = /^HP1\|([^|]*)\|(\d+)\|(\d+)\|([\s\S]*)$/.exec(text);
  if (m) {
    const [, id, part, total, body] = m; const k = id + sock.remotePort; const acc = frames.get(k) ?? [];
    acc[Number(part) - 1] = body; frames.set(k, acc);
    if (acc.filter((x) => x !== undefined).length < Number(total)) return;
    frames.delete(k); text = acc.join('');
  }
  let c; try { c = JSON.parse(text); } catch { return; }
  if (c.cmd === 'hello') return wsSend(sock, frame(snapshot()));
  if (c.cmd === 'light.on') return setLight(c.id, true);
  if (c.cmd === 'light.off') return setLight(c.id, false);
  if (c.cmd === 'light.set') return setLight(c.id, c.level > 0, c.level);
  if (c.cmd === 'floorplan.get') return wsSend(sock, frame({ v: 1, type: 'floorplan', rev, reqId: c.reqId }));
  if (c.cmd === 'floorplan.save') { planJson = c.json; rev++; broadcast({ v: 1, type: 'floorplan', rev }); }
}
function readFrames(sock, buf) {   // client frames are masked; text frames and close only
  while (buf.length >= 2) {
    let len = buf[1] & 0x7f, off = 2;
    if (len === 126) { len = buf.readUInt16BE(2); off = 4; } else if (len === 127) { len = Number(buf.readBigUInt64BE(2)); off = 10; }
    if (buf.length < off + 4 + len) break;
    const mask = buf.subarray(off, off + 4), data = Buffer.from(buf.subarray(off + 4, off + 4 + len));
    for (let i = 0; i < len; i++) data[i] ^= mask[i % 4];
    const op = buf[0] & 0x0f;
    if (op === 8) { sock.end(); return Buffer.alloc(0); }
    if (op === 1) onText(sock, data.toString());
    buf = buf.subarray(off + 4 + len);
  }
  return buf;
}

const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.json': 'application/json', '.png': 'image/png' };
const send = (res, file) => { res.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-store' }); fs.createReadStream(file).pipe(res); };
const server = http.createServer((req, res) => {
  const url = decodeURIComponent(req.url.split('?')[0]);
  const f = /^\/api\/floorplans\/([A-Za-z0-9_-]{1,48})$/.exec(url);
  if (f) {
    if (f[1] === 'floorplan') { res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }); return res.end(planJson); }
    const file = path.join(fixture, f[1] + '.svg');
    if (fs.existsSync(file)) return send(res, file);
    res.writeHead(404); return res.end();
  }
  const dist = path.join(here, '..', 'dist');
  const file = path.join(dist, url.replace(/^[/]+/, '') || 'index.html');
  if (!file.startsWith(dist) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) { res.writeHead(404); return res.end(); }
  send(res, file);
});
server.on('upgrade', (req, sock) => {
  const key = req.headers['sec-websocket-key'];
  sock.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64') + '\r\n\r\n');
  clients.add(sock); let buf = Buffer.alloc(0);
  sock.on('data', (d) => { buf = readFrames(sock, Buffer.concat([buf, d])); });
  sock.on('close', () => clients.delete(sock)); sock.on('error', () => clients.delete(sock));
});
server.listen(port, () => console.log('mock floors host on http://localhost:' + port));
