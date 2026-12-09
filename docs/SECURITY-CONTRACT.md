# Security tab: bus contract (STATE-BUS v1.8, additive)

The cameras, alarms and sensors part of the state bus (the original v1.8 draft; STATE-BUS.md has the current text including the v1.10 sensor fields), for developers of a panel or a host source.

Source: Home Assistant. Cameras from `camera.*` (e.g. UniFi Protect), alarm panels from `alarm_control_panel.*` (e.g. Elk),
zone sensors from `binary_sensor.*` with a security device class. Same area -> room mapping and registry filtering as lights
(skip disabled/hidden, `ha.exclude` globs apply, area from entity else device). Ids from HaIds.

## Snapshot fields (always present, may be empty)
```json
"cameras": [{"id":N,"name":"Front Door","roomId":N,"online":true,"state":"idle|recording|streaming|unavailable",
             "stream":true, "snapshotUrl":"/api/camera/N/snapshot", "streamUrl":"/api/camera/N/mjpeg"}],
"alarms":  [{"id":N,"name":"House","roomId":N,"online":true,
             "state":"disarmed|armed_home|armed_away|armed_night|armed_vacation|armed_custom_bypass|arming|pending|disarming|triggered|unavailable",
             "codeFormat":"number|text|null","codeArmRequired":true,
             "modes":["away","home","night","vacation","custom_bypass"], "changedBy":"string or null"}],
"sensors": [{"id":N,"name":"Back Door","roomId":N,"online":true,"class":"door","on":false}]
```
- `modes`: from `supported_features` (ARM_HOME=1, ARM_AWAY=2, ARM_NIGHT=4, TRIGGER=8, ARM_CUSTOM_BYPASS=16, ARM_VACATION=32).
- `codeFormat`: HA attribute `code_format` (`number`, `text` or null = no code); `codeArmRequired`: attribute `code_arm_required` (default true).
- camera `stream`: supported_features STREAM (2); `online`: state != unavailable.
- sensor classes kept: door, window, garage_door, opening, motion, occupancy, presence, smoke, gas, carbon_monoxide, moisture, tamper,
  vibration, safety, sound. `on` = state "on" (open / motion / alarm).

## Deltas
`{"k":"camera"|"alarm"|"sensor","id":N,"prop":"state|online|on|changedBy|...","value":...}` with `seq`, like lights.

## Commands
- `{"cmd":"alarm.arm","id":N,"mode":"away|home|night|vacation|custom_bypass","code":"1234"?,"reqId":"..."}`
  -> `alarm_control_panel.alarm_arm_<mode>` with `code` when given.
- `{"cmd":"alarm.disarm","id":N,"code":"1234","reqId":"..."}` -> `alarm_control_panel.alarm_disarm`.
- Failures (wrong code, unsupported mode) -> `{"type":"error","reqId":..,"message":..}` using HA's message. The code is never
  logged, never stored, never echoed back, never broadcast.
- Host config `security.allowDisarm` (default true) and `security.allowArm` (default true): when false, the command is rejected.

## HTTP (host)
- `GET /api/camera/<id>/snapshot` -> image (HA `/api/camera_proxy/<entity_id>` with the bearer token), `Cache-Control: no-store`. 404 for an unknown id.
- `GET /api/camera/<id>/mjpeg` -> passthrough of HA `/api/camera_proxy_stream/<entity_id>` (multipart/x-mixed-replace), ends when the
  client disconnects. At most 4 concurrent streams (503 beyond). The HA URL and token never reach the panel.
