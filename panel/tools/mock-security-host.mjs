// Tiny mock of the Floorboard host for working on the Security tab: `node tools/mock-security-host.mjs [port]` (default 8095, the port `npm run dev` proxies to).
// Serves a snapshot with invented rooms, cameras, one alarm and sensors over the HP1 WebSocket bus, SVG placeholder pictures at
// /api/camera/<id>/snapshot and /mjpeg, the built panel from ../dist (run `npm run build` first), and handles alarm.arm / alarm.disarm (code 1234 is accepted, anything else gives an error). No real data.
//
// With a fixture folder it also serves a floor plan with doors and windows: `node tools/mock-security-host.mjs 8095 tools/fixtures/openings [armed]`
// (the folder holds floorplan.json, the SVGs and mock.json with the rooms and door/window/motion sensors; `armed` starts the alarm armed away).
// That mode also answers a small part of the admin API (no login) so the admin Floor plan editor can be tried: session, floorplans, floorplans/<file>
// (GET, PUT floorplan.json) and security/sensors. `POST /mock/toggle/<sensor id>` flips a sensor, to see a door open and close live.
import http from 'node:http';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const port = Number(process.argv[2] || 8095);
const rooms = [{ id: 1, name: 'Hall' }, { id: 2, name: 'Garage' }, { id: 3, name: 'Garden' }, { id: 4, name: 'Kitchen' }];
const cameras = [
  { id: 11, name: 'Front Door', roomId: 1, online: true, state: 'recording', stream: true },
  { id: 12, name: 'Driveway', roomId: 2, online: true, state: 'idle', stream: true },
  { id: 13, name: 'Back Garden', roomId: 3, online: true, state: 'idle', stream: true },
  { id: 14, name: 'Side Gate', roomId: 3, online: false, state: 'unavailable', stream: false },
].map((c) => ({ ...c, snapshotUrl: `/api/camera/${c.id}/snapshot`, streamUrl: `/api/camera/${c.id}/mjpeg` }));
const fixtureDir = process.argv[3] ? path.resolve(process.argv[3]) : null;
const armedStart = process.argv[4] === 'armed';
const alarms = [{ id: 21, name: 'House', roomId: 1, online: true, state: armedStart ? 'armed_away' : 'disarmed', codeFormat: 'number', codeArmRequired: true, modes: ['away', 'home', 'night', 'vacation', 'custom_bypass'], changedBy: 'Keypad' }];
const sensors = [
  { id: 31, name: 'Front Door', roomId: 1, online: true, class: 'door', on: false },
  { id: 32, name: 'Back Door', roomId: 4, online: true, class: 'door', on: true },
  { id: 33, name: 'Kitchen Window', roomId: 4, online: true, class: 'window', on: false },
  { id: 34, name: 'Hall Motion', roomId: 1, online: true, class: 'motion', on: false },
  { id: 35, name: 'Garage Smoke', roomId: 2, online: true, class: 'smoke', on: false },
  { id: 36, name: 'Basement Leak', roomId: 2, online: false, class: 'moisture', on: false },
];
let planJson = null, rev = 1;
if (fixtureDir) {
  const mock = JSON.parse(fs.readFileSync(path.join(fixtureDir, 'mock.json'), 'utf8'));
  planJson = fs.readFileSync(path.join(fixtureDir, 'floorplan.json'), 'utf8');
  rooms.length = 0; mock.rooms.forEach((name, i) => rooms.push({ id: i + 1, name }));
  sensors.length = 0;
  mock.sensors.forEach((s, i) => sensors.push({ id: 31 + i, name: s.name, roomId: rooms.find((r) => r.name === s.room).id, online: s.online !== false, class: s.class, on: !!s.on,
    entityId: 'binary_sensor.' + s.name.toLowerCase().replace(/[^a-z0-9]+/g, '_'), changed: Date.now() - (i + 1) * 7 * 60000 }));
  cameras.length = 0; alarms[0].roomId = 1;
}
let seq = 1;
const clients = new Set();

const frame = (obj) => `HP1|${Math.floor(Math.random() * 1e6)}|1|1|${JSON.stringify(obj)}`;
function wsSend(sock, text) {
  const b = Buffer.from(text); let h;
  if (b.length < 126) h = Buffer.from([0x81, b.length]);
  else if (b.length < 65536) { h = Buffer.alloc(4); h[0] = 0x81; h[1] = 126; h.writeUInt16BE(b.length, 2); }
  else { h = Buffer.alloc(10); h[0] = 0x81; h[1] = 127; h.writeBigUInt64BE(BigInt(b.length), 2); }
  sock.write(Buffer.concat([h, b]));
}
const snapshot = () => ({ v: 1, type: 'snapshot', seq, rooms, lights: [], scenes: [], media: [], thermostats: [], players: [], cameras, alarms, sensors, ...(planJson ? { floorplanRev: rev } : {}) });
const broadcast = (o) => { for (const c of clients) wsSend(c, frame(o)); };
const delta = (k, id, prop, value) => { const t = { camera: cameras, alarm: alarms, sensor: sensors }[k]; t.find((x) => x.id === id)[prop] = value; broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [{ k, id, prop, value }] }); };

function onCommand(sock, c) {
  if (c.cmd === 'hello') return wsSend(sock, frame(snapshot()));
  if (c.cmd !== 'alarm.arm' && c.cmd !== 'alarm.disarm') return;
  const a = alarms.find((x) => x.id === c.id);
  if (!a || c.code !== '1234') return wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message: 'Invalid code' }));
  if (c.cmd === 'alarm.disarm') { delta('alarm', a.id, 'state', 'disarmed'); delta('alarm', a.id, 'changedBy', 'Panel'); return; }
  delta('alarm', a.id, 'state', 'arming');
  setTimeout(() => { delta('alarm', a.id, 'state', c.mode === 'custom_bypass' ? 'armed_custom_bypass' : 'armed_' + c.mode); delta('alarm', a.id, 'changedBy', 'Panel'); }, 2500);
}

function readFrames(sock, buf) {   // client frames are masked; only text frames and close are handled
  while (buf.length >= 2) {
    let len = buf[1] & 0x7f, off = 2;
    if (len === 126) { len = buf.readUInt16BE(2); off = 4; } else if (len === 127) { len = Number(buf.readBigUInt64BE(2)); off = 10; }
    if (buf.length < off + 4 + len) break;
    const mask = buf.subarray(off, off + 4), data = Buffer.from(buf.subarray(off + 4, off + 4 + len));
    for (let i = 0; i < len; i++) data[i] ^= mask[i % 4];
    const op = buf[0] & 0x0f;
    if (op === 8) { sock.end(); return Buffer.alloc(0); }
    if (op === 1) { try { onCommand(sock, JSON.parse(data.toString())); } catch { /* ignore */ } }
    buf = buf.subarray(off + 4 + len);
  }
  return buf;
}

const readBody = (req) => new Promise((ok) => { const a = []; req.on('data', (c) => a.push(c)); req.on('end', () => ok(Buffer.concat(a).toString('utf8'))); });
const json = (res, o, code = 200) => { res.writeHead(code, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(o)); };
async function fixtureRoutes(req, res) {   // floor plan files and the bits of the admin API the Floor plan tab uses
  const url = req.url.split('?')[0];
  let m = /^\/api\/floorplans\/([A-Za-z0-9_-]+)$/.exec(url);
  if (m) {
    if (m[1] === 'floorplan') { res.writeHead(200, { 'Content-Type': 'application/json' }); return res.end(planJson); }
    const file = path.join(fixtureDir, m[1] + '.svg');
    if (!fs.existsSync(file)) { res.writeHead(404); return res.end(); }
    res.writeHead(200, { 'Content-Type': 'image/svg+xml' }); return res.end(fs.readFileSync(file));
  }
  const tg = /^\/mock\/toggle\/(\d+)$/.exec(url);
  if (tg) { const s = sensors.find((x) => x.id === Number(tg[1])); if (s) { delta('sensor', s.id, 'on', !s.on); delta('sensor', s.id, 'changed', Date.now()); } return json(res, { ok: true }); }
  if (url === '/admin') { res.writeHead(302, { Location: '/admin/' }); return res.end(); }
  m = /^\/api\/admin\/(.*)$/.exec(url);
  if (!m) return false;
  const route = m[1];
  if (route === 'session') return json(res, { state: 'authenticated', minPassword: 8 });
  if (route === 'status') return json(res, { ok: true, restartNeeded: false, version: 'mock' });
  if (route === 'security/sensors') return json(res, { sensors: sensors.map((s) => ({ id: s.id, name: s.name, entityId: s.entityId, class: s.class, room: rooms.find((r) => r.id === s.roomId)?.name ?? '', online: s.online, on: s.on, changed: s.changed })) });
  if (route === 'floorplans' && req.method === 'GET') {
    const files = fs.readdirSync(fixtureDir).filter((n) => /\.(svg|json)$/.test(n) && n !== 'mock.json').map((n) => ({ name: n, kind: n.endsWith('.json') ? 'json' : 'svg', size: fs.statSync(path.join(fixtureDir, n)).size, modified: new Date().toISOString(), referenced: true }));
    return json(res, { rev, files, maxSvgKb: 512, maxJsonKb: 256 });
  }
  if (route === 'floorplans/validate') { try { JSON.parse(await readBody(req)); return json(res, { ok: true }); } catch { return json(res, { ok: false, error: 'not valid JSON' }); } }
  if (route === 'floorplans/floorplan.json' && req.method === 'PUT') {
    const body = await readBody(req);
    try { JSON.parse(body); } catch { return json(res, { ok: false, error: 'not valid JSON' }, 422); }
    planJson = body; rev++; broadcast({ v: 1, type: 'floorplan', rev }); return json(res, { ok: true, rev });
  }
  m = /^floorplans\/([A-Za-z0-9_-]+\.(svg|json))$/.exec(route);
  if (m && req.method === 'GET') {
    if (m[1] === 'floorplan.json') { res.writeHead(200, { 'Content-Type': 'application/json' }); return res.end(planJson); }
    const file = path.join(fixtureDir, m[1]); if (!fs.existsSync(file)) { res.writeHead(404); return res.end(); }
    res.writeHead(200, { 'Content-Type': 'image/svg+xml' }); return res.end(fs.readFileSync(file));
  }
  return json(res, { ok: false, error: 'not in the mock' }, 404);
}

const server = http.createServer(async (req, res) => {
  if (fixtureDir && (await fixtureRoutes(req, res)) !== false) return;
  const m = /^\/api\/camera\/(\d+)\/(snapshot|mjpeg)/.exec(req.url);
  const cam = m && cameras.find((c) => c.id === Number(m[1]));
  if (!cam) {   // everything else: the built panel (npm run build) so the page can be opened on this port without Vite
    const dist = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'dist');
    const rel = decodeURIComponent(req.url.split('?')[0]).replace(/^[/]+/, '') || 'index.html';
    let file = path.join(dist, rel);
    if (file.startsWith(dist) && fs.existsSync(file) && fs.statSync(file).isDirectory()) file = path.join(file, 'index.html');
    if (!file.startsWith(dist) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) { res.writeHead(404); return res.end(); }
    const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.json': 'application/json' };
    res.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream' }); return fs.createReadStream(file).pipe(res);
  }
  const hue = (cam.id * 47) % 360, t = new Date().toLocaleTimeString();
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 360"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="hsl(${hue},35%,28%)"/><stop offset="1" stop-color="hsl(${(hue + 60) % 360},40%,14%)"/></linearGradient></defs><rect width="640" height="360" fill="url(#g)"/><path d="M0 270 L640 230 V360 H0z" fill="rgba(0,0,0,.35)"/><text x="24" y="40" fill="#fff" font-family="sans-serif" font-size="22" opacity=".8">${cam.name} (mock)</text><text x="616" y="342" fill="#fff" font-family="monospace" font-size="18" text-anchor="end" opacity=".7">${t}</text></svg>`;
  res.writeHead(200, { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' }); res.end(svg);
});
server.on('upgrade', (req, sock) => {
  const key = req.headers['sec-websocket-key'];
  sock.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64') + '\r\n\r\n');
  clients.add(sock); let buf = Buffer.alloc(0);
  sock.on('data', (d) => { buf = readFrames(sock, Buffer.concat([buf, d])); });
  sock.on('close', () => clients.delete(sock)); sock.on('error', () => clients.delete(sock));
});
server.listen(port, () => console.log('mock security host on http://localhost:' + port));
