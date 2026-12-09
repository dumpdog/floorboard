# Floorboard panel

The panel project: how it is built, its structure and scripts, for developers. What the panel does for a user is in [../docs/PANEL.md](../docs/PANEL.md).

Touch-panel web app (Svelte 5, Vite, TypeScript) for a wall tablet or any browser, 1280x800 by design. It shows a floor plan with room glow, devices, media players, climate and scenes, and talks to the Floorboard host only through the state bus (`../docs/STATE-BUS.md`): a WebSocket at `/ws` on the page's own origin carrying `HP1|id|part|total|payload` frames in both directions. Art and floor plans are loaded from the host under `/api/...`.

Dark glass look with a light theme; touch targets are 44 px or more. **Low-power mode** (no backdrop blur, no animation) switches on automatically when the browser prefers reduced motion, or with `?lowpower=on`, or on the Status page.

## Develop
    npm install
    npm run dev       # http://localhost:5173/

`npm run dev` needs a host running on port 8095. The dev server forwards `/ws` and `/api/...` to it, so the panel always uses its own origin. To use another host: `VITE_HOST_URL=http://host:8095 npm run dev`, or put it in `.env.local`. `?ws=ws://host:port/` in the page URL overrides the WebSocket address.

Layouts follow the viewport (`lib/formfactor.ts`): `phone` (portrait, short side < 600), `phone-landscape` (short side < 500), `foldable-open` (both sides >= 600, aspect <= 1.35, short side < 900) and `tablet` (everything else, the 1280x800 design). All but the tablet use the bottom navigation bar; Home shows a Rooms | Plan switch whose choice is kept per form factor in localStorage (`fb_home_view`). Weather options are kept in `fb_weather`. `?form=phone|phone-landscape|foldable-open|tablet` forces a layout.

Other query options: `?theme=light`, `?lowpower=on|off|auto`. Routes are hashes: `#/home` (floor plan or Rooms list), `#/home?floor=<id>`, `#/devices`, `#/media`, `#/climate`, `#/security`, `#/status`; `#/room/<id>` opens that room's popup. In dev, `window.__hp` (store), `window.__ui` and `window.__fp` (floor plan) are available in the console. All page options and stored settings (`localStorage`) are listed in [../docs/PANEL.md](../docs/PANEL.md#addresses-and-settings-kept-in-the-browser).

Headless bus check: `node tools/ws-probe.mjs ws://localhost:8095/ '{"cmd":"light.on","id":1,"reqId":"x"}'` (Node 22+). Mock hosts for working without Home Assistant (`mock-security-host.mjs`, `mock-floors-host.mjs`) and their fixtures: [../docs/DEVELOPMENT.md](../docs/DEVELOPMENT.md#mock-hosts).

## Scripts
| script | what |
|---|---|
| `npm run dev` | Vite dev server with the host proxy |
| `npm test` | vitest (frames, model, rate limit, bus client, floor plan, route, admin logic, ...) |
| `npm run check` | svelte-check |
| `npm run build` | production build into `dist/` (the Docker image serves it from the host) |

## Structure
- `src/main.ts`, `src/App.svelte`: entry and shell (sidebar or bottom bar, pages, popups).
- `src/admin/`, `admin/index.html`: the admin page, a second Vite entry served at `/admin` ([../docs/ADMIN.md](../docs/ADMIN.md)).
- `src/lib/`: `frames.ts` (frame reassembly and chunking), `model.ts` (snapshot and delta model), `bus-client.ts` (glue: hello on gaps, throttle), `ws-transport.ts` (WebSocket, reconnects every 2 s), `transport.ts` (interface; tests use fakes), `store.svelte.ts` (state and commands), `browse.ts`, `zones.ts`, `ratelimit.ts`, `dial.ts`, `route.ts`, `lowpower.ts`, `formfactor.ts`, `homeview.ts`, `nav.ts`, `weather.ts`, `security.ts`.
- `src/lib/floorplan/`: floor plan document, matching by name, editor, pan/zoom, remote load and save.
- `src/screens/`, `src/popups/`, `src/components/`: pages, popups and shared widgets.
- `public/floorplans/`: sample plan shown when the host has none.
- `tools/`: `ws-probe.mjs` (headless bus probe), the mock hosts and `fixtures/`.

## Notes
- Progress bars use `positionMs + (now - positionAt)`, so the panel and host clocks should agree (NTP).
- Floor plan files are fetched without a file extension (`/api/floorplans/floorplan`, `/api/floorplans/<svg name>`).
