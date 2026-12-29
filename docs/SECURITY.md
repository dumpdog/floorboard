# Security tab: cameras, alarm and zones

Setting up and using the Security tab (cameras, alarm, door and window sensors), and its safety limits; for people who run Floorboard.

The Security tab shows your cameras, the alarm panel and its door / window / motion zones. Everything comes from Home Assistant; Floorboard adds
no new device integrations. The bus details are in [STATE-BUS.md](STATE-BUS.md) (v1.8) and [SECURITY-CONTRACT.md](SECURITY-CONTRACT.md).

## Setup in Home Assistant

1. **Cameras**: add the UniFi Protect integration (or any integration that provides `camera.*` entities). Each camera needs a `camera.*` entity that is enabled.
   UniFi Protect creates several entities per camera (high, medium, low resolution, package camera): hide or `ha.exclude` the ones you do not want, for example `camera.*_low`. Streams you keep are told apart by name: `Yard (High)`, `Yard (Medium)`.
2. **Alarm**: add the Elk integration (Elk M1) or any integration that provides `alarm_control_panel.*`. Zones that the integration exposes as `binary_sensor.*`
   with a device class of door, window, motion and so on appear as zones.
3. **Areas**: put the cameras, the alarm and the zone sensors in Home Assistant areas (directly or through their device), as for lights. Entities without an area
   are listed under "Unassigned".
4. Restart the host or wait a few seconds: registry changes are picked up automatically.

## What shows up

| Home Assistant | Floorboard |
|---|---|
| `camera.*` | camera: snapshot and live MJPEG through the host, with the person, vehicle, animal, package and motion sensors of the same device |
| `alarm_control_panel.*` | alarm: state, the arm modes the panel supports, arm / disarm with the keypad code |
| `lock.*` | door lock: state, battery, who changed it; lock, and unlock when allowed |
| `binary_sensor.*` with a security device class (door, window, garage_door, opening, motion, occupancy, presence, smoke, gas, carbon_monoxide, moisture, tamper, vibration, safety, sound) | zone sensor |

Disabled and hidden entities are skipped, and `ha.exclude` globs apply (`camera.*_low`, `binary_sensor.*_tamper`).
The arm modes (away, home, night, vacation, custom bypass) come from what the alarm entity supports.

## Floor plan of doors and windows

Between the cameras and the sensor list the Security tab shows the floor plan with every door and window drawn where it is (add them in the admin page, Floor plan tab, "Doors and windows"; format in [FLOORPLAN.md](FLOORPLAN.md)). Each opening is linked to a door/window sensor and coloured from its state: green closed, amber open, red open while an alarm is armed, grey dashed when the sensor is unavailable, plain when no sensor is linked. Tap one for its name, state and room. Rooms where a motion or occupancy sensor is detecting something are tinted. Sensors without a Home Assistant area show the plan room of their opening instead of "Unassigned". The section is hidden when there is no floor plan. With several floors the level indicator and the vertical swipe switch floor, as on Home.

## Using the tab

- **Alarm card**: the state in words (Disarmed, Armed away, Arming, Entry delay, Alarm triggered...), who changed it when the panel reports that, a **Disarm** button while armed, arming, in entry delay or triggered, and one button per arm mode the alarm supports, in the order Away, Home, Night, Vacation, Bypass. A panel that needs a code opens a keypad (up to 12 characters, digits only when the panel's code format is `number`); the code is sent with the command and cleared at once. Wrong codes and refusals show under the card.
- **Cameras**: a grid of snapshots, refreshed every 2 s while the tab is visible (every 10 s in low-power mode, not at all while the page is hidden). Tap a camera for its live view, which opens an MJPEG stream through the host and closes it when you leave. The live view zooms (1x, 2x, 3x, or double-tap; drag or use the arrow keys to look around) and has a **Full screen** button; Escape leaves full screen first.
- **Detections**: when the camera's Home Assistant device has person, vehicle, animal, package or motion sensors, the snapshot shows a badge for each one that is active or changed in the last 15 minutes, and the live view lists them all with the time.
- **Locks**: one tile per lock; a tap opens its popup and never locks or unlocks by itself. **Lock** is one tap. To unlock, hold the button for a second, or use **Unlock…** and **Confirm unlock** (keyboard, screen reader). The popup asks for the lock's code or the action PIN when they are needed. The state shown is always the one the lock reported; without a confirmation in 10 seconds the popup says so.
- **Floor plan** and **Sensors**: as described above; the sensor list shows active (open, motion) sensors first, then quiet ones, then offline ones.
- The Security item in the navigation shows a dot when an alarm is armed, arming or triggered (red when triggered).
- With nothing to show the tab explains how to add cameras, an alarm and sensors in Home Assistant.

## Config

```json
"security": { "allowArm": true, "allowDisarm": true, "allowUnlock": false }
```

Set `allowDisarm` to `false` to make the panel unable to disarm (it can still show state and arm). `allowArm: false` blocks arming too.
Unlocking doors is off until you set `allowUnlock` to `true` (admin page, Security); set an action PIN there as well if the panel hangs where guests can reach it.
The host refuses the command before it talks to Home Assistant.

## Safety notes

- **The panel has no login.** Anyone who can open the panel's address can see the cameras and press the alarm buttons. Run the host on a LAN-only
  network or VLAN, or put a reverse proxy with authentication in front of it. Do not expose it to the internet.
- **Codes go only to Home Assistant.** The code typed on the panel keypad is sent over the state bus to the host and straight into the Home Assistant
  `call_service`. The host does not log, store, echo or broadcast it, and error messages are scrubbed of it. Use `https` for the panel (reverse proxy) if the
  network is not trusted, since the bus itself is plain WebSocket.
- **Camera and token isolation.** The panel only ever sees `/api/camera/<id>/...` URLs. The Home Assistant address and token stay on the host.
- At most 4 live streams run at once; more are refused with 503. Snapshots and streams are never cached.
- Consider `allowDisarm: false` for wall panels in shared or public spaces, and keep disarming on the Elk keypad or in the Home Assistant app.
- The Crestron source has no cameras or alarm: the Security tab is empty and the camera routes answer 404.
