// Headless check of the dev WebSocket bus (Node 22+ global WebSocket). Usage: node tools/ws-probe.mjs [url] [json command ...]
// Prints reassembled messages for a few seconds; each extra argument is sent as a command after hello.
const url = process.argv[2] && process.argv[2].startsWith('ws') ? process.argv[2] : 'ws://localhost:8095/';
const cmds = process.argv.slice(process.argv[2] && process.argv[2].startsWith('ws') ? 3 : 2);
const ws = new WebSocket(url);
const parts = {};
ws.onopen = () => { ws.send(JSON.stringify({ cmd: 'hello', client: 'web' })); let t = 800; for (const c of cmds) { setTimeout(() => ws.send(c), t); t += 1500; } setTimeout(() => process.exit(0), t + 2500); };
ws.onmessage = (e) => {
  const p = String(e.data).split('|'); const id = p[1];
  parts[id] = (parts[id] || '') + p.slice(4).join('|');
  if (p[2] === p[3]) {
    const j = JSON.parse(parts[id]); delete parts[id];
    if (j.type === 'snapshot') console.log('snapshot seq', j.seq, 'rooms', j.rooms.length, 'lights', j.lights.length, 'scenes', j.scenes.length, 'media', j.media.length, 'players', j.players.length, 'frames', p[3]);
    else console.log(JSON.stringify(j));
  }
};
