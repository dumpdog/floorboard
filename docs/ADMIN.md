# Admin web GUI

The admin page at `/admin`: what each tab does, what needs a restart, how it is secured and its JSON API; for people who set up Floorboard and for developers.

Set up and change Floorboard from a browser instead of editing files over SSH. Open `http://<host>:8095/admin`.

| Tab | What you can do |
|---|---|
| Overview | version, uptime, source health, counts, **Run Setup Wizard**, and a searchable list of every room, light, thermostat, media room, camera, alarm and sensor the panel shows (with the Home Assistant entity id and an **Open in HA** link) |
| Panel | server-wide default panel style (`glass` or `studio`), color mode (`dark` or `light`), and home view (`plan` or `rooms`); applies live to `/admin` and open panels following the server default |
| Home Assistant | source (Home Assistant or Crestron Home), address, access token (write-only), **Test connection**, `ha.exclude` rules with a live preview of what they hide, **Quick actions**: the scripts and buttons to show on the panel and which of them ask to confirm (`ha.actions`, `ha.confirmActions`), **Switches**: the switches to show, and which switches count as lights (`ha.switches`, `ha.lightSwitches`) |
| Speakers | the `players.json` list: reorder, rename, remove, add from the Home Assistant media players found, add Plexamp, Plex token (write-only), automatic players |
| Floor plan | floors (name, level, short label; add a floor from an SVG, with the viewBox read from the file; delete a floor with its rooms and devices), file list, upload an SVG (sanitised), edit `floorplan.json` with validation errors shown, download, delete unused SVGs. Panels reload at once. Placing devices is done in the panel's own edit mode (pencil button, or long-press the level indicator). **Doors and windows** are edited here: see below |
| Security | allow arming / disarming from the panel |
| Logs | recent host log lines |
| Admin | change the password, sign out, restore a [backup](#backups) |

The page is a second Vite entry of the panel build (`panel/admin/index.html`, source `panel/src/admin/`), served from `<www>/admin/`. It shares the panel's look and follows the configured `panel.style` and `panel.theme` live (including on the setup and sign-in screens).

## Guided Setup Wizard (`#/setup`)

On a fresh install (when no Home Assistant or Crestron credentials are configured yet and `admin.setupCompleted` is `false`), signing in or setting the initial admin password automatically opens the 6-step **Setup Wizard** at `/admin/#/setup`. You can re-run it anytime from **Overview → Run Setup Wizard**, or exit back to the normal dashboard via **Exit to Admin Dashboard**.

1. **Connect Home Assistant**: enter your Home Assistant URL (with a live Docker `localhost` warning) and long-lived access token; **Test & Connect** validates the connection, saves it, reloads the host live in-process, and shows discovered floor, room, and device counts, including locks, shades and covers, switches, and scripts and actions when there are any.
2. **Rooms & Filter Devices**: groups discovered Home Assistant areas by floor, highlights unassigned entities, and provides click-to-exclude toggles alongside collapsible wildcard exclude patterns (`ha.exclude`, applied live).
3. **Speakers & TV Now Playing**: lists discovered speakers with one-click checkboxes, automatically suggests same-room TV / Shield / Plex Now Playing links (`tv.appEntities` / `tv.mediaEntities`), and offers an optional Plexamp / Plex token drawer (`players.json`, applied live).
4. **Floor Plan**: generate a single or multi-floor architectural starter floor plan from Home Assistant in one click (`POST /api/admin/floorplans/starter`), upload one or more custom SVGs with automatic room matching (`POST /api/admin/floorplans/match-svg`), or switch to **Rooms view** (`panel.homeMode: "rooms"`).
5. **Look & Security**: live-preview **Studio** / **Glass** and **Dark** / **Light** cards (updating the wizard and open panels immediately) plus alarm arm/disarm checkboxes when an alarm panel is detected, then marks setup complete when a source is connected (`POST /api/admin/setup/complete`).
6. **Review**: honest configuration summary (showing connected, skipped, or sample states) with direct links to open the panel, place doors & windows, or view the Admin Dashboard. Wizard steps live in the URL (`#/setup/1`–`#/setup/6`) so browser Back and reload keep your place.

### Tab details

| Tab | Cards and fields |
|---|---|
| Overview | **Host**: version, uptime, source, source health, counts, speakers, floor plan revision, **Run Setup Wizard**, **Restart host**. **What the source maps**: searchable lists of rooms, lights, scenes, thermostats, media, cameras, alarms and sensors, with entity ids |
| Panel | **Default theme & home screen**: Style (Glass or Studio), Color mode (Dark or Light), Home screen default (Floor plan or Rooms list), **Save defaults** (updates `/admin` and panels following the server default immediately) |
| Home Assistant | **Source** (Home Assistant or Crestron Home; the Crestron box has Controller address, Setup user, Password, **Save credentials**). **Home Assistant connection**: Address, Long-lived access token (**Save address and token**), **Test connection** (shows the Home Assistant version and counts). **Exclude entities**: one pattern per line (letters, digits, `_` `.` `-` and `*`), **Load entities from Home Assistant** shows which entities each pattern hides, **Save settings**. **Quick actions** and **Switches**: load, tick, save (see [below](#switches)) |
| Speakers | **Speakers on the panel**: reorder, rename (up to 80 characters), remove. **Add from Home Assistant** (**Find media players in Home Assistant**). **Plexamp**: Name, Plexamp address, Plex server address, library, **Add Plexamp**; **Plex token** (**Save Plex token**). **Automatic players**: platforms, patterns never to add. **Save speakers** writes `players.json` |
| Floor plan | **Floors**, **Doors and windows**, **Add a floor**, **Files**, **Backups** (floor plan files only), **Upload an SVG**, **floorplan.json** (Validate, Save floorplan.json, Revert to stored, Download), and a note on placing devices in the panel |
| Security | **Alarm control from the panel**: Allow arming, Allow disarming, **Save** |
| Logs | **Host log**: Refresh, Follow |
| Admin | **Change the admin password**, **Session** (Sign out), **Backups** |

**Floors** edits `floors[]` of the plan: name, level and short label per floor (**Save floors** validates and saves), and **Delete**, which asks first, removes the floor with its rooms, devices and openings, and saves at once (the last floor cannot be deleted; the SVG file stays until you delete it under Files). **Add a floor** uploads an SVG (sanitised, the `viewBox` is read from the file), names it, gives it a level and a short label, and adds it to the plan. Placing devices and linking rooms is done in the panel's edit mode ([FLOORPLAN.md](FLOORPLAN.md#edit-mode)).

### Switches

The **Switches** card on the Home Assistant tab lists `switch.*` and `input_boolean.*` entities. None is on the panel until you tick **Show** (`ha.switches`) and press **Save switches**. Configuration and diagnostic entities (status LEDs and the like), and disabled, hidden or excluded ones, are not listed. A box ticked by a wildcard pattern in `config.json` cannot be unticked on its own.

- **Warnings**: "May power network or camera gear" or "May power a fridge or freezer" appears when the entity id or name suggests it (camera, router, modem, network, switch, UPS, server, NAS, hub, bridge, fridge, freezer...). It is a guess from the name: it does not block anything, and a switch without a warning is not proven safe.
- **Switches treated as lights** (`ha.lightSwitches`): by default a `switch.*` with "light" or "bulb" in its id or name is a light, except LEDs and motion or camera switches. **Choose them myself instead of by name** starts from that same list and lets you tick each switch. Turning it off goes back to the name rule.

### Links to Home Assistant

**Open in HA** opens Home Assistant's entity list, searched for that entity, in a new tab: rename it or set its area there. The link uses the saved `ha.url`, so it only works when your browser can reach that address too (an internal Docker name does not). Nothing is linked when the address is not plain `http://` or `https://`, or contains a user name.

### Backups

Every save keeps the previous file next to it as `.bak`. The **Backups** card (Admin tab: all of them; Floor plan tab: the plan and its SVGs) lists them with size and date and restores one with **Restore**, after a confirmation.

- A restore **swaps** the two files: the backup becomes the live file and the current file becomes the backup. Restore again to undo. There is one backup per file, so a new save replaces it.
- The backup is checked first with the rules of a normal save. A damaged one is refused and the live file stays as it is. A `config.json` backup that turns the admin page off is refused too, because it could not be undone from there.
- It applies live. Only a different `port` or `floorplansDir` needs a restart.
- Only `config.json`, `players.json`, `floorplan.json` and the plan SVGs can be listed or restored, never secrets or the admin password. `players.json` is left out when `playersFile` points somewhere other than the data folder.

### Doors and windows editor

The Floor plan tab has a "Doors and windows" card that edits `openings[]` (docs/FLOORPLAN.md) on the plan of the selected floor (mouse, touch or pen):

- **Add**: press "+ Exterior door", "+ Interior door", "+ Bifold door", "+ Garage door" or "+ Window", then click or tap the plan (or press **Add at center** for keyboard placement). The opening gets a default length and lands selected.
- **Move**: drag it, or edit its X and Y coordinates in the fields below. With "Snap to walls" on it jumps onto the nearest wall line (within about 18 screen pixels) and takes the wall's angle.
- **Resize**: drag one of the two blue round ends along the opening (the other end stays put), or type the length. The limits depend on the type and scale with the plan.
- **Rotate**: drag the green handle (with "Snap angle to 90" on it snaps to 0/90/180/270), use the -90 / -15 / +15 / +90 buttons, or type the angle. **Flip swing side** mirrors a door across the wall.
- **Sensor**: a drop-down of the door, window, garage door and opening sensors the host knows, each with its live state (refreshed every few seconds), sensors that are not placed yet first. Open a door and watch which entry changes to OPEN to identify it. If the host cannot list sensors a text box takes the sensor name.
- **List**: every opening with its sensor, live state and a warning badge ("no sensor", "sensor not found"); below it the door/window sensors that are not placed yet.
- **Save doors and windows** writes the document through the same save as "Save floorplan.json" below (validated by the host, previous file kept as `.bak`; panels reload at once). Until then the changes are only in the text box ("Unsaved changes").

## Live reload and restarts

| Change | Effect |
|---|---|
| Floor plan JSON, starter plan generation, and SVG uploads or deletes | **live**: the store bumps its revision and every connected panel reloads |
| Panel defaults (`panel.style`, `panel.theme`, `panel.homeMode`) | **live**: saved to `config.json`, updated in memory, applied immediately to `/admin`, and broadcast (`panelDefaults`) to every connected panel |
| `config.json` settings (source, HA address, excludes, arm/disarm, Crestron host) | **live**: saved to `config.json` and reloaded in-process (`reloaded: true`, `restartNeeded: false`) without restarting the container; panels receive a fresh snapshot automatically |
| Secrets (HA token, Plex token, Crestron login) | **live**: written atomically and reloaded in-process |
| `players.json` | **live**: validated, written atomically, and player hub reloaded in-process |
| `port`, `admin.enabled`, or file paths edited manually in `config.json` | restart |

A banner in the page appears only if a restart is pending (for example in test/embedded hosts without live reload). **Restart** (banner, or Overview) makes the host exit with code 75 after answering. Docker's restart policy brings it back (`unless-stopped`, `always` and `on-failure` all restart on a non-zero exit; the shipped compose file and Unraid template use `unless-stopped`). Run outside Docker, the process simply ends and has to be started again by hand. The page waits and reloads itself.

## Security model

The panel itself has no login; the admin page does.

- **First run**: with no `<data>/secrets/admin.json`, the first visit to `/admin` shows "Set admin password" (8 to 200 characters). Whoever reaches the page first sets it, so do this on first start, on your own network. After that setup is refused.
- **Password storage**: PBKDF2-HMAC-SHA256, 210,000 iterations, random 16 byte salt, in `secrets/admin.json` (mode 0600 where the OS has modes). The password is never stored or logged.
- **Sessions**: random 32 byte token in a cookie that is `HttpOnly`, `SameSite=Strict`, and `Secure` when the request came over https (or `X-Forwarded-Proto: https`). Sessions live in memory (a restart signs everyone out), expire after 12 hours idle, and at most 20 are kept (the oldest is dropped). Changing the password ends all other sessions.
- **Brute force**: 5 failed sign-ins per minute per client address, then HTTP 429 with `Retry-After`. Behind a reverse proxy all clients share the proxy's address, so the limit is then shared.
- **CSRF**: every call other than GET needs the header `X-Floorboard-Admin: 1`, and an `Origin` header, when the browser sends one, must match the `Host`. Responses are `no-store`; the page is served with a strict Content-Security-Policy and `frame-ancestors 'none'`.
- **Secrets are write-only**: `PUT secret/ha-token`, `secret/plex-token`, `secret/crestron`. `GET secrets` returns only `{name, present, updated}`. Values are written atomically to the files named in `config.json` (HA token file, Plex token file, Crestron credentials file), never returned, and known secret values are replaced by `<secret>` in the log before it is printed or kept.
- **Writes** of `config.json`, `players.json` and `floorplan.json` are atomic (temp file, then swap) and keep the previous file as `.bak`. Restoring one works from a fixed list of file names ([Backups](#backups)), so no request can reach `secrets/` or another path. Port and paths are shown but cannot be changed here.
- **Transport**: the host speaks plain http. Anyone on the network path could read the password, so keep the page on a trusted LAN, or put it behind a reverse proxy with https.
- **Disable it**: `"admin": { "enabled": false }` in `config.json` (then `/admin` and `/api/admin` answer 404).
- **Reset a forgotten password**: stop the host, delete `secrets/admin.json` in the data folder, start it. The next visit to `/admin` sets a new password.

## API

All under `/api/admin/`, JSON, behind the session unless noted. Errors are `{"ok":false,"error":"...","errors":[...]}`.

| Route | |
|---|---|
| `GET session` (no login), `POST setup`, `POST login` (no session needed), `POST logout`, `POST password {current,new}` | auth; `GET session` also returns `configured`, `setupNeeded`, and `panel: { style, theme, homeMode }` so `/admin` matches the configured theme before and after sign-in and auto-launches `#/setup` on first run |
| `POST setup/connect-ha {url, token?}` | tests Home Assistant live, saves `source: "ha"`, `ha.url`, and `ha-token`, triggers an in-process live reload, and returns `{ok, reloaded, version, location, floors, areas, lights, mediaPlayers, cameras, climate, scenes, alarms, sensors, locks, covers, switches, scripts}` (`switches`: `switch` and `input_boolean`; `scripts`: `script`, `button` and `input_button`; both without config and diagnostic entities) |
| `POST setup/complete` | marks `admin.setupCompleted = true` in `config.json` |
| `GET/PUT config` | editable settings: `source`, `ha.url`, `ha.exclude`, `ha.actions`, `ha.confirmActions`, `ha.switches`, `ha.lightSwitches` (`null` = by name) (up to 500 entries each), `security.allowArm/allowDisarm`, `crestron.host`, `admin.setupCompleted`, `panel.style` (`"glass"` or `"studio"`), `panel.theme` (`"dark"` or `"light"`), `panel.homeMode` (`"plan"` or `"rooms"`) (partial bodies allowed; `crestron.host` is required when the source is `crestron`); port and paths are read-only. Updates apply live in-process (`reloaded: true`, `restartNeeded: false`) and broadcast `panelDefaults` / fresh snapshots to connected panels. Invalid input is 422 with `errors`. The answer also has `haUrl`, the saved Home Assistant address for links (no trailing slash, `""` when it is not a plain http(s) address) |
| `GET secrets`, `PUT secret/ha-token {value}`, `PUT secret/plex-token {value}`, `PUT secret/crestron {user,password}` | write-only secrets (reloads live in-process) |
| `POST test/ha {url, token?}` | connects, authenticates, returns HA version and counts (the stored token is used when `token` is omitted) |
| `GET/PUT players`, `GET discover/media-players`, `GET discover/setup?refresh=1` | speakers (`{players, haAutoPlayers}`; up to 64 players and 256 KB; secret-like keys refused; `PUT players` reloads live in-process). `discover/setup` returns full wizard discovery data (`floors`, `areas` with per-domain counts, `locks`, `covers`, `switches` and `scripts` for the whole home and per area without excluded entities, `unassignedCount`, mapped `entities` with `excluded`, classified `speakers` with `suggestedTv`, `hasAlarm`, and `isSamplePlan`). Home Assistant snapshots are cached for 15 s (bypassed with `?refresh=1`); a failure is 502 |
| `GET entities`, `GET ha/entities?domain=` | what the source maps; raw Home Assistant entity list with an `excluded` flag and the registry `category` (`config`, `diagnostic` or empty). Both also return `haUrl` |
| `GET floorplans` (`{rev, files:[{name, size, modified, referenced, kind}], maxSvgKb, maxJsonKb}`), `GET floorplans/<file>` (download), `PUT floorplans/floorplan.json` (raw body), `POST floorplans/validate` (raw body), `POST floorplans/svg {name,svg}`, `POST floorplans/starter {replaceSample?}`, `POST floorplans/match-svg {name,svg,floorId?,floorName?,level?,shortLabel?,replaceSample?}`, `DELETE floorplans/<name>.svg` | floor plans; `starter` generates single or multi-floor starter SVGs and initial device placements from Home Assistant floors & areas; `match-svg` sanitizes an uploaded SVG and auto-matches room shapes to Home Assistant areas (the SVG that `floorplan.json` uses cannot be deleted) |
| `GET backups` | `{ok, backups:[{id, name, size, modifiedUtc}]}`; `id` is `config.json`, `players.json`, `floorplan.json` or `floorplans/<name>.svg` |
| `POST backups/restore {id}` | checks the backup, swaps it with the live file and applies it: `{ok, id, reloaded, restartNeeded, rev?, backups}` (`rev` for floor plan files). 400 unknown id, 404 no backup, 422 backup not valid |
| `GET security/sensors` | the security sensors the source maps, live: `{id, name, entityId, class, room, online, on, changed}` (used by the doors and windows editor) |
| `GET status`, `GET logs?lines=200` (1 to 2000), `POST restart` | host: `status` returns version, uptime, source, health, counts, players, floor plan revision and `restartNeeded`; `restart` answers, then the host exits with code 75 about 0.4 s later |

Status codes: 401 not signed in, 403 missing header or foreign origin, 404, 405, 409 (setup when a password exists, deleting an SVG a floor uses, no token stored), 413 body too large, 422 validation failed, 429 too many sign-in failures, 502 Home Assistant did not answer.

Request bodies are capped at 2 MB (SVG upload 1 MB; the store limits are 512 KB per SVG, 256 KB for `floorplan.json`).

## Development

`cd panel && npm run dev` serves the panel and `/admin/` (the dev server proxies `/api` to a running host, see `VITE_HOST_URL` in [DEVELOPMENT.md](DEVELOPMENT.md)). Logic worth testing lives in `panel/src/admin/logic.ts`;
the host side is `src/Floorboard.Host/Admin/` with tests in `tests/Floorboard.Host.Tests`.
