# Floorboard panel

Touch-panel web app (Svelte 5, Vite, TypeScript) for a wall tablet or any browser, 1280x800 by design. It shows a floor plan with room glow, devices, media players, climate and scenes, and talks to the Floorboard host only through the state bus (`../docs/STATE-BUS.md`): a WebSocket at `/ws` on the page's own origin carrying `HP1|id|part|total|payload` frames in both directions. Art and floor plans are loaded from the host under `/api/...`.

Dark glass look with a light theme; touch targets are 44 px or more. **Low-power mode** (no backdrop blur, no animation) switches on automatically when the browser prefers reduced motion, or with `?lowpower=on`, or on the Status page.

## Develop
    npm install
    npm run dev       # http://localhost:5173/

`npm run dev` needs a host running on port 8095. The dev server forwards `/ws` and `/api/...` to it, so the panel always uses its own origin. To use another host: `VITE_HOST_URL=http://host:8095 npm run dev`, or put it in `.env.local`. `?ws=ws://host:port/` in the page URL overrides the WebSocket address.

Other query options: `?theme=light`, `?lowpower=on|off|auto`. Routes are hashes: `#/home` (floor plan), `#/devices`, `#/media`, `#/climate`, `#/status`; `#/room/<id>` opens that room's popup. In dev, `window.__hp` is the store.

Headless bus check: `node tools/ws-probe.mjs ws://localhost:8095/ '{"cmd":"light.on","id":1,"reqId":"x"}'` (Node 22+).

## Scripts
| script | what |
|---|---|
| `npm run dev` | Vite dev server with the host proxy |
| `npm test` | vitest (frames, model, rate limit, bus client, floor plan, route, ...) |
| `npm run check` | svelte-check |
| `npm run build` | production build into `dist/` (the Docker image serves it from the host) |

## Structure
- `src/main.ts`, `src/App.svelte`: entry and shell (sidebar, pages, popups).
- `src/lib/`: `frames.ts` (frame reassembly and chunking), `model.ts` (snapshot and delta model), `bus-client.ts` (glue: hello on gaps, throttle), `ws-transport.ts` (WebSocket, reconnects every 2 s), `transport.ts` (interface; tests use fakes), `store.svelte.ts` (state and commands), `browse.ts`, `zones.ts`, `ratelimit.ts`, `dial.ts`, `route.ts`, `lowpower.ts`.
- `src/lib/floorplan/`: floor plan document, matching by name, editor, pan/zoom, remote load and save.
- `src/screens/`, `src/popups/`, `src/components/`: pages, popups and shared widgets.
- `public/floorplans/`: sample plan shown when the host has none.
- `tools/ws-probe.mjs`: headless bus probe.

## Notes
- Progress bars use `positionMs + (now - positionAt)`, so the panel and host clocks should agree (NTP).
- Floor plan files are fetched without a file extension (`/api/floorplans/floorplan`, `/api/floorplans/<svg name>`).
