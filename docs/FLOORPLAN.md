# Floor plans (floorplan.json)

The floor plan format, how the panel draws and edits it, and how to draw your own SVG; for people setting up a home and for developers.

The panel draws one SVG per floor and overlays live state from the state bus. Everything is matched to the home source **by name**
(case-insensitive, whitespace-trimmed: the room, light, fan, media room or scene name as the source reports it), so a source rebuild that changes ids still maps. Source: `panel/src/lib/floorplan/`.
The sample plan (a small invented house) lives in `samples/floorplans/` (`floorplan.json`, `sample-house.svg`); it is embedded in the host and seeds the floor plan folder on first start,
and a copy in `panel/public/floorplans/` is the panel's fallback when the host is not reachable.

## Format

```json
{
  "version": 1,
  "floors":  [ { "id": "ground", "name": "Ground floor", "level": 0, "svg": "floorplans/sample-house.svg", "viewBox": "0 0 1000 640" } ],
  "rooms":   [ { "floorId": "ground", "svgId": "room-living-room", "roomName": "Living Room" } ],
  "devices": [ { "kind": "light", "name": "Kitchen Pendant", "x": 590, "y": 190, "floorId": "ground" } ],
  "openings": [ { "id": "o1", "type": "door-exterior", "floorId": "ground", "x": 250, "y": 40, "angle": 0, "length": 60, "sensor": "Front Door" } ]
}
```

| Field | Meaning |
|---|---|
| `floors[].svg` | `floorplans/<name>.svg`; the panel takes the file name and asks the host for it, falling back to its shipped copy |
| `floors[].viewBox` | must equal the SVG's viewBox; device `x`,`y` are in these units |
| `floors[].level` | optional whole number from -9 to 99: 0 = ground, negative = basement, 1 = first floor up. Floors are ordered by level (lowest at the bottom of the indicator); a floor without a level takes its position in `floors[]` as its level, so a plan with no levels keeps the array order |
| `floors[].short` | optional 1 to 3 character label for the level indicator. Default: `G` for level 0, `B` for -1 (`B2` for -2), the number for upper levels, else the first letter of the name |
| `floors[].image` | optional background picture for the floor (a 3D render, e.g. from Sweet Home 3D). A file name under `floorplans/` in the panel project (`panel/public/floorplans/<name>.jpg`, so rebuild the panel) or an absolute `https://` / `data:` URL. It is stretched over the floor's `viewBox`, so export it with the same aspect ratio |
| `rooms[].svgId` | `id` of a shape in the SVG (rect, polygon, path or group) |
| `rooms[].polygon` | alternative to `svgId`: `"x,y x,y ..."` in SVG units (needs `floorId`), drawn by the panel |
| `rooms[].roomName` | room name in the source; `roomId` is an optional override (wins when that id exists). Optional when `label` is given |
| `rooms[].label` | display name. A room with a `label` and no `roomName` is a plain labelled room (no source room): no match, no warning, no popover |
| `devices[].kind` | `light`, `fan`, `shade`, `media`, `thermostat`, `lock`, `scene` are matched to the source and work: a light toggles (long-press for its level), a fan opens its popup (together with its light, see `devices[].light`), a media room or thermostat opens its popup, a scene is recalled. A `shade` (any Home Assistant cover: shade, blind, garage door, gate) shows how far it is closed and opens its popup; a `lock` shows a closed padlock, an open padlock or a warning triangle (jammed) and opens its popup, it never locks or unlocks from the plan |
| `devices[].name` | name of the light, fan, media room or scene in the source |
| `devices[].light` | optional, for `kind` `fan`: name of the light shown with the fan in its popup, when that is not the light on the same device (the fan's `lightId`, STATE-BUS v1.17). At most 120 characters |
| `devices[].room` | optional room name, to tell same-named items apart (scenes such as "All On" exist in several rooms) |
| `devices[].id` | optional id override; wins over the name when it exists. The editor never writes it |
| `devices[].icon` | optional icon name (`^[a-z0-9_-]{1,32}$`), for example `bulb` or `strip` |
| `devices[].x2`, `devices[].y2` | optional, a strip light drawn as a straight line from (`x`, `y`) to (`x2`, `y2`). Give both or neither |
| `devices[].points` | optional, a strip light drawn as a line through 2 to 32 points `[[x, y], ...]` in SVG units, for bends (L-shaped under-cabinet, U-shaped patio string lights). `x` and `y` are still required |

A strip light (`x`, `y` and `floorId` as for any light):

```json
{ "kind": "light", "name": "Under Cabinet", "icon": "strip", "x": 560, "y": 150, "points": [[560, 150], [700, 150], [700, 230]] }
```

## Limits

The host validates `floorplan.json` on every save (admin page, panel edit mode, `floorplan.save`). An invalid file is rejected with the reason and nothing changes.

| Rule | Limit |
|---|---|
| file size | 256 KB for `floorplan.json`, 512 KB per SVG |
| `version` | the whole number 1 |
| counts | 20 floors, 500 rooms, 1000 devices, 500 openings |
| `floors[]` | needs `id` (unique) and `svg` (`floorplans/<name>.svg` or just `<name>.svg`; the name is letters, digits, `_` and `-`, at most 48 characters). `viewBox`, when given, is four numbers. `level` is a whole number from -9 to 99. `short` is 1 to 3 characters |
| `rooms[]` | needs `roomName` or `label`, and `svgId` or `polygon`. `floorId`, when given, must be a floor |
| `devices[]` | `kind` is one of `light`, `fan`, `shade`, `media`, `thermostat`, `lock`, `scene`; needs `name` and numeric `x` and `y`; `icon`, when given, matches `^[a-z0-9_-]{1,32}$`; `x2` and `y2` are both numbers or both absent; `points`, when given, is 2 to 32 `[x, y]` pairs of numbers; `light`, when given, is a string of at most 120 characters. `floorId`, when given, must be a floor |
| `openings[]` | `id` unique and at most 64 characters; `length` greater than 0 and at most 10000; `sensor`, `cover`, `lock` and `label` at most 120 characters; `sensorEntity`, `coverEntity` and `lockEntity` at most 255 characters and shaped like an entity id (`binary_sensor.front_door`, `cover.garage_door`, `lock.front_door`) |

## Doors and windows (openings)

`openings[]` is optional. Each entry draws a door or window on a floor and can be linked to a security sensor, so the Security tab shows the plan with live open/closed state.

| Field | Meaning |
|---|---|
| `id` | unique text id (`o1`, `o2`, ...) |
| `type` | `door-exterior`, `door-interior`, `door-bifold`, `door-garage` or `window` |
| `floorId` | a floor of the plan (default: the first floor) |
| `x`, `y` | centre of the opening in the floor's SVG units (on the wall) |
| `angle` | degrees along the wall: 0 = the wall runs left to right, 90 = top to bottom (clockwise on screen) |
| `length` | width of the opening along the wall, in SVG units, greater than 0. The sample plan (viewBox 1000 wide) uses 60 for an exterior or bifold door (56 for an interior door), 150 for a garage door (2.5 doors), 80 for a window. Editor limits scale with the viewBox width: exterior/interior doors 36 to 120, bifold doors 30 to 160, garage 100 to 320, windows 24 to 400 (per 1000 units) |
| `sensor` | optional name of the security sensor (door, window, garage_door or opening class), matched case-insensitively like devices |
| `sensorEntity` | optional entity id (`binary_sensor.front_door`); wins over `sensor` when the host reports entity ids (STATE-BUS v1.10), else the name is used. The admin editor writes both |
| `cover` | optional name of the cover in this opening (garage door, gate, or the shade of a window), matched case-insensitively. A tap opens its controls. A garage door or gate that is not closed draws the opening as open; a shade is drawn as a bar over its window and does not change the window's state |
| `coverEntity` | optional entity id (`cover.garage_door`); wins over `cover` when the host reports entity ids (STATE-BUS v1.19) |
| `lock` | optional, doors only: name of the door lock, matched case-insensitively. A small badge beside the door shows its state by shape and colour (closed shackle, open shackle, warning triangle when jammed, question mark when unknown or offline). A tap opens the lock popup and never locks or unlocks by itself. With both a cover and a lock, a garage door opens the cover's controls and any other door the lock's |
| `lockEntity` | optional entity id (`lock.front_door`); wins over `lock` when the host reports entity ids (STATE-BUS v1.26) |
| `label` | optional display name (popover and lists) |
| `flip` | optional, doors: swing to the other side of the wall |

Drawing (`panel/src/lib/floorplan/openings.ts`, `OpeningsLayer.svelte`, `openings.css`): an exterior door is a thick gap with a heavy leaf and a dashed swing arc, an interior door is a slimmer gap with a lighter leaf and dashed swing arc, a bifold door is a slim gap with a V-shaped folded leaf, a garage door is a wide panel cut into segments, a window is a frame with a centre pane line (and mullions when wide). The swing (or bifold fold) goes to the +y side of the wall in its own frame (rotate with `angle`, mirror with `flip`).

Colour comes from the linked sensor: closed = green, open = amber, open while an alarm is armed (or alarming, or in entry delay) = red and slowly pulsing (no pulsing in low-power mode or with reduced motion), sensor unavailable or not on the bus = grey and dashed, no sensor named = plain outline. On the Home plan openings are drawn quietly and only an open one shows a colour. On the Security tab a tap on an opening shows its name, state, how long it has been in that state and its room.

Rooms for the Security sensor list: a door or window sensor that has no Home Assistant area (shown as "Unassigned") is listed under the plan room that contains its opening (point in the room shape, else the nearest room within 60 units).

Edit them in the admin page (Floor plan tab, "Doors and windows"): see [ADMIN.md](ADMIN.md). In the panel's own edit mode a tap on an exterior or interior door links its `lock`, and a tap on a garage door or window its `cover`; everything else about `openings` stays unchanged when it saves.

Entries that do not match show in the edit-mode "Unmatched entries" list and as an "N unmatched" pill. Nothing is shown as a warning
before the first snapshot arrives.

## The sample house

`sample-house.svg` + `floorplan.json` (floor `ground`, viewBox `0 0 1000 640`): five rooms with ids `room-living-room`, `room-kitchen`, `room-office`, `room-bedroom`, `room-bathroom`, matched to
rooms of the same names, plus a few lights, a speaker and two thermostats placed by name. Replace it with your own: edit the files in the floor plan folder (see below) or draw a new SVG.
Tip: draw the walls as an overlay `<polyline>` (not polygon/path), because the panel makes polygons and paths clickable, and an outline polygon would swallow room taps.

## Look

The line plan is restyled by CSS: dim floors, light walls, white labels. A room whose lights are on gets a warm yellow glow (outline, tinted
fill and a wide soft edge, stronger with the brightest light's level); devices are borderless icons. All of it is plain
SVG (no filters), so it stays cheap on small panels.

With `floors[].image` set the picture is the floor and the SVG only carries the hit areas: room fills, strokes, walls, doors, labels and the
outside area are hidden (ids and classes `.room`, `#walls`, `#doors`, `.labels`, `#outside`), while glows, device
buttons and taps still work. Trace each room over the picture: keep the room shapes as `<polygon>`/`<rect>`/`<path>` with an `id` in the
SVG (or use `rooms[].polygon`) at the positions the rooms have in the render. A glow is redrawn from the shape's own attributes, so a shape
inside a `<g transform=...>` glows in the wrong place: keep room shapes un-transformed.

## Temperatures

The plan can show temperatures. How they are displayed is a panel display option; nothing about it is stored in `floorplan.json`.

## What it shows

- Room glow: any light on lights the room warm yellow (fill opacity 0.08 + 0.14 x highest level, soft edge 0.10 + 0.12 x level); a small speaker badge in the room corner when
  its media room is on (green dot when the active source's player is playing).
- Light icon: glow opacity 0.3 + 0.7 x level, off = no glow. Media icon: accent ring when on, green dot when playing. Scene: chip.
- Gestures: drag to pan, pinch or wheel to zoom (1x to 6x, clamped), double-tap to reset. Tap a room for the room popup (thermostat dial, big vertical
  light sliders, scene chips, media card). Tap a light to toggle, long-press (0.5 s) for its level slider. Tap a media icon or a thermostat for its
  popup. Tap a scene chip to recall the scene.
- Commands are the same store calls as the Room page (`light.set`/`light.on`/`light.off`/`scene.recall`, sliders limited to one per 150 ms).

## Several floors

With more than one floor the panel shows a **level indicator**: a vertical pill on the right edge of the plan (all form factors, vertically centred, clear of the header, the round buttons and the bottom bar) with one round button per floor, the highest level at the top and the current one highlighted. Tap a floor to jump to it. A small yellow dot marks a floor with a light on. After a change the floor name shows beside the pill for 1.2 s.

Change floor with a vertical swipe on the plan: **swipe up goes one floor up, swipe down one floor down** (the plan moves with the finger, the old floor slides out and the new one in over about 250 ms). The gesture only counts when the plan is at its fitted zoom (up to 1.05x), one finger is down, it started off a device button, it is mostly vertical (|dy| > 1.5 x |dx|) and it is longer than 60 px or a quick flick (24 px or more at 0.5 px/ms). While zoomed in a vertical drag pans as before. On a desktop use Shift + mouse wheel, Page Up / Page Down or the arrow keys. At the top and bottom floor the plan only bounces; it does not wrap. Each floor starts fitted (pan and zoom are not shared between floors). Low-power mode and `prefers-reduced-motion` turn the slide and the bounce off; the floor still changes.

The last floor is remembered per device and floor plan (`localStorage` `hp_floor`), and `#/home?floor=<id>` opens the plan on that floor. On phones the Rooms list groups the room cards under floor headings (highest level first; rooms that are not on the plan go under "Other") when there is more than one floor. A three-floor test fixture is in `panel/tools/fixtures/three-floors` and `node panel/tools/mock-floors-host.mjs` serves it to the panel without a real home.

## Edit mode

Open edit mode from the Settings / Status page (`#/status`). Edit mode works on the floor you are looking at: switch floors with the indicator or a swipe, and everything you add lands on that floor. Drag icons to move them, tap one and **Delete from plan**, tap a room shape and pick its room (**Clear room** removes the link), and add unplaced lights, media rooms, thermostats ("Climate") and scenes from **Add to plan**: pick the kind, optionally filter by name or room, and the item lands in the middle of the current view. Edits are kept in `localStorage` (`hp_floorplan`, the "Unsaved draft" pill) until you save or "Discard edits".
Saving sends the whole document over the state bus (`floorplan.save`, STATE-BUS v1.2); the host validates it, writes `floorplan.json` in the floor plan folder
atomically (previous version kept as `floorplan.json.bak`) and every panel reloads the plan. On success the draft is cleared. A rejected save shows
the host's reason in the edit panel and keeps the draft. **Export floorplan.json** still downloads the file and copies it to the clipboard.

## Where the plan lives

- On the host: the folder `floorplansDir` from `config.json` (default `/data/floorplans`): `floorplan.json`, the SVGs, `rev.txt`. Seeded from the embedded sample when
  `floorplan.json` is missing; a restart never overwrites it. Served at `/api/floorplans/floorplan` (JSON) and
  `/api/floorplans/<svg name without .svg>` (no dots in the URL).
- The panel loads from there first (same origin as the page; the dev proxy elsewhere) and falls back to the shipped sample
  (`panel/public/floorplans/`). `floors[].svg` keeps the `floorplans/<name>.svg` form.
- A panel that has an unsaved draft is never overwritten by a reload; it shows "Newer plan on the host" and "Discard edits and load the newer plan".
- To put a new SVG on the host: copy it to `<floorplansDir>/<name>.svg`, or send `floorplan.svg.save {name, svg}` (sanitised), then save a floorplan.json that references it.

## Drawing a real house plan (Inkscape or Figma)

1. One SVG per floor, one drawing unit = 1 px, width about 1000 to 1600 units. Keep the aspect ratio near the panel area (about 3:2 to 16:10).
2. Draw each room as one closed shape (rect, polygon or path) with a fill (any; the panel recolours it). Give it an `id`:
   Inkscape: Object > Object Properties > ID; Figma: name the layer, it exports as the `id` when "Include id attribute" is on.
3. Put walls, door gaps, stairs and furniture in other groups. Do not give them ids you do not map; unmapped ids are only used
   in edit mode. Keep labels as `<text>` (the panel makes text and lines non-clickable).
4. Do not use filters, blur, masks, gradients, embedded bitmaps or fonts that need to be installed.
5. Export plain SVG (Inkscape: Save as "Plain SVG"; Figma: Export SVG, "Outline text" off). Make sure the root has a `viewBox`
   and copy the same value into `floors[].viewBox`. Run through SVGO or "Simplify" if over about 200 KB; aim for a few thousand nodes at most.
6. Copy the SVG to the floor plan folder, add the floor, rooms (use edit mode to assign shapes to rooms) and devices, export the JSON.
