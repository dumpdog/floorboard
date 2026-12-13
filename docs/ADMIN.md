# Admin web GUI

The admin page at `/admin`: what each tab does, what needs a restart, how it is secured and its JSON API; for people who set up Floorboard and for developers.

Set up and change Floorboard from a browser instead of editing files over SSH. Open `http://<host>:8095/admin`.

| Tab | What you can do |
|---|---|
| Overview | version, uptime, source health, counts, and a searchable list of every room, light, thermostat, media room, camera, alarm and sensor the panel shows (with the Home Assistant entity id) |
| Panel | server-wide default panel style (`glass` or `studio`) and color mode (`dark` or `light`); applies live to `/admin` and open panels following the server default |
| Home Assistant | source (Home Assistant or Crestron Home), address, access token (write-only), **Test connection**, `ha.exclude` rules with a live preview of what they hide |
| Speakers | the `players.json` list: reorder, rename, remove, add from the Home Assistant media players found, add Plexamp, Plex token (write-only), automatic players |
| Floor plan | floors (name, level, short label; add a floor from an SVG, with the viewBox read from the file; delete a floor with its rooms and devices), file list, upload an SVG (sanitised), edit `floorplan.json` with validation errors shown, download, delete unused SVGs. Panels reload at once. Placing devices is done in the panel's own edit mode (pencil button, or long-press the level indicator). **Doors and windows** are edited here: see below |
| Security | allow arming / disarming from the panel |
| Logs | recent host log lines |
| Admin | change the password, sign out |

The page is a second Vite entry of the panel build (`panel/admin/index.html`, source `panel/src/admin/`), served from `<www>/admin/`. It shares the panel's look and follows the configured `panel.style` and `panel.theme` live (including on the setup and sign-in screens).

### Tab details

| Tab | Cards and fields |
|---|---|
| Overview | **Host**: version, uptime, source, source health, counts, speakers, floor plan revision, **Restart host**. **What the source maps**: searchable lists of rooms, lights, scenes, thermostats, media, cameras, alarms and sensors, with entity ids |
| Panel | **Default theme**: Style (Glass or Studio), Color mode (Dark or Light), **Save defaults** (updates `/admin` and panels following the server default immediately) |
| Home Assistant | **Source** (Home Assistant or Crestron Home; the Crestron box has Controller address, Setup user, Password, **Save credentials**). **Home Assistant connection**: Address, Long-lived access token (**Save token**), **Test connection** (shows the Home Assistant version and counts). **Exclude entities**: one pattern per line (letters, digits, `_` `.` `-` and `*`), **Load entities from Home Assistant** shows which entities each pattern hides, **Save settings** |
| Speakers | **Speakers on the panel**: reorder, rename (up to 80 characters), remove. **Add from Home Assistant** (**Find media players in Home Assistant**). **Plexamp**: Name, Plexamp address, Plex server address, library, **Add Plexamp**; **Plex token** (**Save Plex token**). **Automatic players**: platforms, patterns never to add. **Save speakers** writes `players.json` |
| Floor plan | **Floors**, **Doors and windows**, **Add a floor**, **Files**, **Upload an SVG**, **floorplan.json** (Validate, Save floorplan.json, Revert to stored, Download), and a note on placing devices in the panel |
| Security | **Alarm control from the panel**: Allow arming, Allow disarming, **Save** |
| Logs | **Host log**: Refresh, Follow |
| Admin | **Change the admin password**, **Session** (Sign out) |

**Floors** edits `floors[]` of the plan: name, level and short label per floor (**Save floors** validates and saves), and **Delete**, which asks first, removes the floor with its rooms, devices and openings, and saves at once (the last floor cannot be deleted; the SVG file stays until you delete it under Files). **Add a floor** uploads an SVG (sanitised, the `viewBox` is read from the file), names it, gives it a level and a short label, and adds it to the plan. Placing devices and linking rooms is done in the panel's edit mode ([FLOORPLAN.md](FLOORPLAN.md#edit-mode)).

### Doors and windows editor

The Floor plan tab has a "Doors and windows" card that edits `openings[]` (docs/FLOORPLAN.md) on the plan of the selected floor (mouse, touch or pen):

- **Add**: press "+ Exterior door", "+ Interior door", "+ Bifold door", "+ Garage door" or "+ Window", then click or tap the plan. The opening gets a default length and lands selected.
- **Move**: drag it. With "Snap to walls" on it jumps onto the nearest wall line (within about 18 screen pixels) and takes the wall's angle.
- **Resize**: drag one of the two blue round ends along the opening (the other end stays put), or type the length. The limits depend on the type and scale with the plan.
- **Rotate**: drag the green handle (with "Snap angle to 90" on it snaps to 0/90/180/270), use the -90 / -15 / +15 / +90 buttons, or type the angle. **Flip swing side** mirrors a door across the wall.
- **Sensor**: a drop-down of the door, window, garage door and opening sensors the host knows, each with its live state (refreshed every few seconds), sensors that are not placed yet first. Open a door and watch which entry changes to OPEN to identify it. If the host cannot list sensors a text box takes the sensor name.
- **List**: every opening with its sensor, live state and a warning badge ("no sensor", "sensor not found"); below it the door/window sensors that are not placed yet.
- **Save doors and windows** writes the document through the same save as "Save floorplan.json" below (validated by the host, previous file kept as `.bak`; panels reload at once). Until then the changes are only in the text box ("Unsaved changes").

## What needs a restart

| Change | Effect |
|---|---|
| Floor plan JSON and SVG uploads or deletes | **live**: the store bumps its revision and every connected panel is told to reload |
| Panel defaults (`panel.style`, `panel.theme`) | **live**: saved to `config.json`, updated in memory, applied immediately to `/admin`, and broadcast (`panelDefaults`) to every connected panel with no restart needed |
| `config.json` settings (source, HA address, excludes, arm/disarm, Crestron host) | restart |
| Secrets (HA token, Plex token, Crestron login) | restart |
| `players.json` | restart |

A banner in the page shows when a restart is pending. **Restart** (banner, or Overview) makes the host exit with code 75 after answering. This is not an in-process
restart: Docker's restart policy brings it back (`unless-stopped`, `always` and `on-failure` all restart on a non-zero exit; the shipped compose file and Unraid
template use `unless-stopped`). Run outside Docker, the process simply ends and has to be started again by hand. The page waits and reloads itself.

## Security model

The panel itself has no login; the admin page does.

- **First run**: with no `<data>/secrets/admin.json`, the first visit to `/admin` shows "Set admin password" (8 to 200 characters). Whoever reaches the page first sets it, so do this on first start, on your own network. After that setup is refused.
- **Password storage**: PBKDF2-HMAC-SHA256, 210,000 iterations, random 16 byte salt, in `secrets/admin.json` (mode 0600 where the OS has modes). The password is never stored or logged.
- **Sessions**: random 32 byte token in a cookie that is `HttpOnly`, `SameSite=Strict`, and `Secure` when the request came over https (or `X-Forwarded-Proto: https`). Sessions live in memory (a restart signs everyone out), expire after 12 hours idle, and at most 20 are kept (the oldest is dropped). Changing the password ends all other sessions.
- **Brute force**: 5 failed sign-ins per minute per client address, then HTTP 429 with `Retry-After`. Behind a reverse proxy all clients share the proxy's address, so the limit is then shared.
- **CSRF**: every call other than GET needs the header `X-Floorboard-Admin: 1`, and an `Origin` header, when the browser sends one, must match the `Host`. Responses are `no-store`; the page is served with a strict Content-Security-Policy and `frame-ancestors 'none'`.
- **Secrets are write-only**: `PUT secret/ha-token`, `secret/plex-token`, `secret/crestron`. `GET secrets` returns only `{name, present, updated}`. Values are written atomically to the files named in `config.json` (HA token file, Plex token file, Crestron credentials file), never returned, and known secret values are replaced by `<secret>` in the log before it is printed or kept.
- **Writes** of `config.json`, `players.json` and `floorplan.json` are atomic (temp file, then swap) and keep the previous file as `.bak`. Port and paths are shown but cannot be changed here.
- **Transport**: the host speaks plain http. Anyone on the network path could read the password, so keep the page on a trusted LAN, or put it behind a reverse proxy with https.
- **Disable it**: `"admin": { "enabled": false }` in `config.json` (then `/admin` and `/api/admin` answer 404).
- **Reset a forgotten password**: stop the host, delete `secrets/admin.json` in the data folder, start it. The next visit to `/admin` sets a new password.

## API

All under `/api/admin/`, JSON, behind the session unless noted. Errors are `{"ok":false,"error":"...","errors":[...]}`.

| Route | |
|---|---|
| `GET session` (no login), `POST setup`, `POST login` (no session needed), `POST logout`, `POST password {current,new}` | auth; `GET session` also returns `panel: { style, theme }` so `/admin` matches the configured theme before and after sign-in |
| `GET/PUT config` | editable settings: `source`, `ha.url`, `ha.exclude` (up to 500 patterns), `security.allowArm/allowDisarm`, `crestron.host`, `panel.style` (`"glass"` or `"studio"`), `panel.theme` (`"dark"` or `"light"`) (partial bodies allowed; `crestron.host` is required when the source is `crestron`); port and paths are read-only. Changing only `panel.style`/`panel.theme` applies live and broadcasts `panelDefaults` to connected panels without setting `restartNeeded`. The reply has the saved `config`, `restartNeeded` and what is `running`. Invalid input is 422 with `errors` |
| `GET secrets`, `PUT secret/ha-token {value}`, `PUT secret/plex-token {value}`, `PUT secret/crestron {user,password}` | write-only secrets |
| `POST test/ha {url, token?}` | connects, authenticates, returns HA version and counts (the stored token is used when `token` is omitted) |
| `GET/PUT players`, `GET discover/media-players` | speakers (`{players, haAutoPlayers}`; up to 64 players and 256 KB; a `token`, `password`, `secret`, `plexToken` or `apiKey` key is refused); discovery uses a one-off Home Assistant session with the stored token. The Home Assistant lists are cached for 15 s; a failure is 502 |
| `GET entities`, `GET ha/entities?domain=` | what the source maps; raw Home Assistant entity list with an `excluded` flag |
| `GET floorplans` (`{rev, files:[{name, size, modified, referenced, kind}], maxSvgKb, maxJsonKb}`), `GET floorplans/<file>` (download), `PUT floorplans/floorplan.json` (raw body), `POST floorplans/validate` (raw body), `POST floorplans/svg {name,svg}`, `DELETE floorplans/<name>.svg` | floor plans (the SVG that `floorplan.json` uses cannot be deleted) |
| `GET security/sensors` | the security sensors the source maps, live: `{id, name, entityId, class, room, online, on, changed}` (used by the doors and windows editor) |
| `GET status`, `GET logs?lines=200` (1 to 2000), `POST restart` | host: `status` returns version, uptime, source, health, counts, players, floor plan revision and `restartNeeded`; `restart` answers, then the host exits with code 75 about 0.4 s later |

Status codes: 401 not signed in, 403 missing header or foreign origin, 404, 405, 409 (setup when a password exists, deleting an SVG a floor uses, no token stored), 413 body too large, 422 validation failed, 429 too many sign-in failures, 502 Home Assistant did not answer.

Request bodies are capped at 2 MB (SVG upload 1 MB; the store limits are 512 KB per SVG, 256 KB for `floorplan.json`).

## Development

`cd panel && npm run dev` serves the panel and `/admin/` (the dev server proxies `/api` to a running host, see `VITE_HOST_URL` in [DEVELOPMENT.md](DEVELOPMENT.md)). Logic worth testing lives in `panel/src/admin/logic.ts`;
the host side is `src/Floorboard.Host/Admin/` with tests in `tests/Floorboard.Host.Tests`.
