# Home Assistant media players (kind "ha")

Using Home Assistant `media_player`s (Sonos, WiiM and others) as Floorboard speakers, including the Plex library on them; for people who set up speakers and for developers of the player module.

Any HA `media_player` (Sonos, WiiM / LinkPlay, SpinSync, ...) can be a player on the host: state is pushed by HA `state_changed` (no polling), transport/mode/volume
are `media_player.*` services, browse is `media_player/browse_media`, search is `media_player/search_media` (only when the entity reports SEARCH_MEDIA).
Code: `src/Floorboard.Core/Media/HaMediaPlayer.cs`, the shared HA session `Ha/HaLink.cs` (own websocket, separate from `HaSource`).
The HA url and token come from `config.json` (`ha.url`, `ha.tokenFile`); they are used even when the home source is not Home Assistant.

## players.json
Array form or object form. `haAutoPlayers` adds every media_player of the listed entity registry platforms that is not excluded, disabled or `unavailable` at start (once, at startup).

    {"players":[
       {"id":"plexamp-1","name":"Plexamp","kind":"plexamp","url":"http://plexamp.local:32500","plexUrl":"http://plex.local:32400","library":"Music","tokenRef":"plex"},
       {"id":"sonos-living","name":"Living Room","kind":"ha","entityId":"media_player.living_room_sonos"}
     ],
     "haAutoPlayers":{"platforms":["sonos","linkplay"],"exclude":["media_player.living_room_tv","media_player.garage_*"]}}

ha entry options: `libraryPlayer` (plexamp player whose Plex library this player shows/searches; absent = the first plexamp player, `""` = none),
`plexServerId` (HA's Plex machine id; absent = found from HA's own "Plex" browse node), and optional `tv` (TV companion overlay, see below). Auto players get id `ha-<object id>`, the HA friendly name,
and `haAutoPlayers.libraryPlayer` / `includeUnavailable` (default false) are optional. `exclude` entries are entity id globs (`*` allowed).
See `samples/players.example.json`.

## Turntable and other line-in sources (`sonosLineIn`)
A Sonos Port (or Connect) with a turntable on its line-in is a **source**, not a speaker: it has no queue, no transport and no room media card. Declare it in `players.json` with `kind: "sonosLineIn"` (the admin page, Speakers: tick **Line-in source** on the entry):

    { "id": "turntable", "name": "Turntable", "kind": "sonosLineIn", "entityId": "media_player.example_port", "icon": "turntable" }

- It is not a player (`players` in the snapshot, the Media page and the Zones chips do not list it) and the host hides its `media_player` from the room media devices. The Home Assistant entity itself is untouched.
- Every Sonos `kind: "ha"` player lists it at the top of its Media page root (a row with the turntable icon, `player.play` key `source:turntable`); non-Sonos entities (checked through the entity registry platform) do not.
- Choosing it on speaker S calls `media_player.play_media` on S with `media_content_type: "music"` and `media_content_id: "x-rincon-stream:<RINCON uid>"`. The uid is the Port entity's `unique_id` in the Home Assistant entity registry (`config/entity_registry/get`), read in the background once the session is up. If it cannot be read, the host calls `media_player.join` on the Port with S as member and `select_source` `Line-in` on the Port instead. A player on the Port's own entity just selects `Line-in`.
- While a speaker plays it (its `media_content_id` is that stream, or it is grouped to the Port and reports source `Line-in`, or it is the Port) the player reads `Turntable` with the turntable icon instead of `Line-in` or a raw `x-rincon-stream:` uri; there is no seek bar and no next / previous.
- `icon` is a short icon name (default `turntable`); the panel knows `turntable` and draws anything else as the music note. Bus: STATE-BUS 1.16, `player.playSource`.

## TV companion now-playing (`tv`)
A speaker connected to a TV (for example a Sonos soundbar on HDMI/optical TV audio) normally reports only `TV` while watching Android TV / NVIDIA Shield. Adding a `tv` block on a `kind: "ha"` player overlays the active TV app and live poster, title, episode, and progress from Home Assistant companion entities (`src/Floorboard.Core/Media/TvOverlay.cs`, watched via `HaLink.WatchPattern`):

    {
      "id": "sonos-living",
      "name": "Living Room",
      "kind": "ha",
      "entityId": "media_player.living_room_sonos",
      "tv": {
        "appEntities": [
          "media_player.living_room_shield",
          "media_player.living_room_shield_cast",
          "remote.living_room_shield"
        ],
        "mediaEntities": [
          "media_player.plex_*living_room_shield*",
          "media_player.*jellyfin*living_room*"
        ],
        "sources": [ "TV" ],
        "when": "tv"
      }
    }

- `appEntities`: exact entity IDs or `*` glob patterns on `media_player.*` or `remote.*` (Android TV Remote, Google Cast, `remote.*` `current_activity`).
- `mediaEntities`: exact entity IDs or `*` glob patterns on `media_player.*` for rich playback integrations (Plex, Plezy, Jellyfin, Emby). Dynamic entities that appear in HA after startup are picked up automatically via `state_changed`.
- `sources`: primary speaker `source` names (case-insensitive) that enable the overlay; defaults to `["TV"]`. Sonos HDMI/optical (`x-sonos-htastream:`) and bare `media_title: "TV"` are also recognized automatically.
- `when`: `"tv"` (default — overlay applies only while the primary speaker is in TV mode, so switching to Spotify or Sonos Favorites immediately clears `appId`/`appName` and shows the speaker's own music) or `"always"` (overlay applies whenever the primary entity is online and not `off`/`standby`, useful for standalone TV players).
- `apps`: optional app shortcuts of the TV remote, `[{ "name", "app" }]`, see [HOST.md](HOST.md#tv-app-shortcuts-playersjson).
- Resolution priority when active: (1) active `playing`/`paused` entity in `mediaEntities` (title, `"Series · S02E05"` episode subtitle, proxied `/api/art/<id>/<hash>` poster, live duration/position, and `appId`/`appName`), (2) active `playing`/`paused` Cast/app entity in `appEntities` with its own rich `media_title`, else the first awake app/`remote.*` entity mapped to a clean display name (`Netflix`, `YouTube`, `Plex`, `Plezy`, `Jellyfin`, `SmartTube`, `Disney+`, `Prime Video`, `Apple TV`, `Spotify`, `Twitch`, `Max`, `Kodi`, etc.), (3) fallback to the primary speaker's own fields.
- Volume, mute, browse and search always stay on the primary speaker entity.
- Transport (play, pause, stop, next, previous, seek) goes to the active companion `media_player.*` while the overlay is active, and to the primary entity otherwise (STATE-BUS 1.14). `remote.*` entities only name the app; they never take commands.

## Audio + video rooms (TV + streaming box + speaker)

A room with a TV and a speaker shows as two devices in one room, with `TV | Speaker` tabs on the panel. It needs only Home Assistant's local integrations (for example LG webOS, Android TV Remote, Google Cast, Plex, Sonos) and a [Universal Media Player](https://www.home-assistant.io/integrations/universal/) that makes one well-behaved "TV" out of them: power by Wake-on-LAN or HDMI-CEC, inputs from the TV, volume from whatever actually makes the sound. The entity ids, names and MAC address below are examples.

### A. Shared soundbar (TV -> eARC -> Sonos Arc)
The TV's sound comes out of the soundbar, so the TV's volume controls drive the soundbar. The soundbar stays a speaker of its own (music, grouping).

    # configuration.yaml
    wake_on_lan:

    media_player:
      - platform: universal
        name: Living Room TV
        unique_id: living_room_tv
        device_class: tv
        children:
          - media_player.living_room_shield
          - media_player.living_room_lg
        commands:
          turn_on:
            action: wake_on_lan.send_magic_packet
            data:
              mac: "AA:BB:CC:DD:EE:FF"
          turn_off:
            action: media_player.turn_off
            target: { entity_id: media_player.living_room_lg }
          select_source:
            action: media_player.select_source
            target: { entity_id: media_player.living_room_lg }
            data: { source: "{{ source }}" }
          volume_set:
            action: media_player.volume_set
            target: { entity_id: media_player.living_room_arc }
            data: { volume_level: "{{ volume_level }}" }
          volume_up:
            action: media_player.volume_up
            target: { entity_id: media_player.living_room_arc }
          volume_down:
            action: media_player.volume_down
            target: { entity_id: media_player.living_room_arc }
          volume_mute:
            action: media_player.volume_mute
            target: { entity_id: media_player.living_room_arc }
            data: { is_volume_muted: "{{ is_volume_muted }}" }
        attributes:
          state: media_player.living_room_lg
          source: media_player.living_room_lg|source
          source_list: media_player.living_room_lg|source_list
          volume_level: media_player.living_room_arc|volume_level
          is_volume_muted: media_player.living_room_arc|is_volume_muted

`players.json`: the soundbar is the player, with the streaming box as its TV companion:

    { "id": "living-arc", "name": "Living Room", "kind": "ha", "entityId": "media_player.living_room_arc",
      "tv": { "appEntities": [ "media_player.living_room_shield", "remote.living_room_shield" ],
              "mediaEntities": [ "media_player.plex_*living_room_shield*" ] } }

### B. Split audio (LG TV on its own speakers, separate Sonos for music)
Here the TV controls its own sound. If the TV can only step its volume (external or passthrough audio), give the universal player just `volume_up` and `volume_down`: the panel then shows **-** and **+** buttons instead of a slider.

    media_player:
      - platform: universal
        name: Bedroom TV
        unique_id: bedroom_tv
        device_class: tv
        children:
          - media_player.bedroom_lg
        commands:
          turn_on:
            action: wake_on_lan.send_magic_packet
            data:
              mac: "AA:BB:CC:DD:EE:FF"
          turn_off:
            action: media_player.turn_off
            target: { entity_id: media_player.bedroom_lg }
          select_source:
            action: media_player.select_source
            target: { entity_id: media_player.bedroom_lg }
            data: { source: "{{ source }}" }
          volume_up:
            action: media_player.volume_up
            target: { entity_id: media_player.bedroom_lg }
          volume_down:
            action: media_player.volume_down
            target: { entity_id: media_player.bedroom_lg }
          volume_mute:
            action: media_player.volume_mute
            target: { entity_id: media_player.bedroom_lg }
            data: { is_volume_muted: "{{ is_volume_muted }}" }
        attributes:
          state: media_player.bedroom_lg
          source: media_player.bedroom_lg|source
          source_list: media_player.bedroom_lg|source_list
          is_volume_muted: media_player.bedroom_lg|is_volume_muted

    // players.json
    { "id": "bedroom-tv", "name": "Bedroom TV", "kind": "ha", "entityId": "media_player.bedroom_tv",
      "tv": { "appEntities": [ "media_player.bedroom_shield", "remote.bedroom_shield" ], "when": "always" } },
    { "id": "bedroom-sonos", "name": "Bedroom", "kind": "ha", "entityId": "media_player.bedroom_sonos" }

### Finishing up
- Give the universal player and the speaker the room's **area** (the `unique_id` makes that possible in the HA UI).
- Hide the raw entities behind it from the panel with `ha.exclude` in `config.json` (the raw TV and streaming box), so the room shows just **TV** and **Speaker**. Excluded entities still work as TV companions.
- A media device shows what it plays when a `kind: "ha"` player is configured on the same entity (that is the `playerId` link). The tab with the TV icon is the entity with `device_class: tv`.
- Speakers that report grouping (Sonos, LinkPlay) can be grouped with each other from **Group** on the card or the Zones chips on the Media page; the universal TV cannot.

### Foreground app, screensaver and the Shield remote
- The app really in front (the `remote.*` `current_activity`, or an Android TV `media_player` `app_id` that is a package name) decides what the room shows. A **playing** Cast session (Spotify, YouTube, ...) still wins; a **paused** one only counts when it is that foreground app or when nothing reports a foreground app. A podcast left paused in Cast no longer hides a Shield that sits on its screensaver.
- A screensaver (Aerial Views, Android TV ambient mode) shows its name and is not playback (`tvIdle`, state `stopped`); the launcher shows nothing.
- Put the Android TV Remote integration's `remote.*` entity in `tv.appEntities` (as in the examples above). The player then has `hasRemote` and the panel shows a remote on the TV card: D-pad, OK, Back, Home, play/pause and app shortcuts (YouTube, Netflix, Plex, Jellyfin, Disney+, Prime Video). It opens by itself while nothing rich plays; **Remote** toggles it. Keys go through `remote.send_command`, apps through `remote.turn_on` with `activity` (`market://launch?id=<package>`).

## Speaker sound settings
Bass, treble, balance, sub level, surround levels, loudness, night sound, speech enhancement, subwoofer, surround and crossfade show under a **Sound** button when Home Assistant has them as `number.*`, `switch.*` or `select.*` entities (`src/Floorboard.Core/Media/HaSpeakerAudio.cs`, STATE-BUS 1.24). Nothing to configure:
- They must belong to the same Home Assistant **device** as the speaker's `media_player`. Names are never used, so `number.unnamed_room_bass` works; settings of another device are never picked up.
- The setting is recognised by the entity's `translation_key`, else by the end of its `unique_id` or entity id. Anything outside the list above (status light, touch controls, audio delay) is left out.
- Disabled entities are skipped, and unavailable ones are hidden until they come back. The device's entities are read when the host connects to Home Assistant: after enabling one, restart the host.

## Plex library on a Sonos
The HA player's browse root shows a "Plex library" folder (the Plexamp menu, paths `plex-library`, `albums`, `album/ID`, ...), search goes to the Plex library, and
`player.play` with a Plexamp item key plays on the Sonos as `media_player.play_media {media_content_type:"music", media_content_id:"plex://<serverId>/<ratingKey>", enqueue:"replace"}`.
`shuffle:true` calls `shuffle_set` first. HA's own Plex integration node (`Plex` in the root) works too, with HA's ids. This needs the Plex integration in Home Assistant and a Plex token in `secrets/plex-token`.

## Wiring (library use)
    var ha = new HaOptions { Url = haUrl, Token = haToken, Log = Log };   // same values as for HaSource
    var hook = PlayerHubHook.Create(playersJson, _ => plexToken, Log, ha: ha);
    hook.Attach(bus); hook.Start();  // Start also starts the HA session
