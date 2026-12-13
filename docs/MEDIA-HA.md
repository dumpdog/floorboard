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
- Resolution priority when active: (1) active `playing`/`paused` entity in `mediaEntities` (title, `"Series · S02E05"` episode subtitle, proxied `/api/art/<id>/<hash>` poster, live duration/position, and `appId`/`appName`), (2) active `playing`/`paused` Cast/app entity in `appEntities` with its own rich `media_title`, else the first awake app/`remote.*` entity mapped to a clean display name (`Netflix`, `YouTube`, `Plex`, `Plezy`, `Jellyfin`, `SmartTube`, `Disney+`, `Prime Video`, `Apple TV`, `Spotify`, `Twitch`, `Max`, `Kodi`, etc.), (3) fallback to the primary speaker's own fields.
- Volume, mute, browse, search, and transport commands always stay on the primary speaker entity.

## Plex library on a Sonos
The HA player's browse root shows a "Plex library" folder (the Plexamp menu, paths `plex-library`, `albums`, `album/ID`, ...), search goes to the Plex library, and
`player.play` with a Plexamp item key plays on the Sonos as `media_player.play_media {media_content_type:"music", media_content_id:"plex://<serverId>/<ratingKey>", enqueue:"replace"}`.
`shuffle:true` calls `shuffle_set` first. HA's own Plex integration node (`Plex` in the root) works too, with HA's ids. This needs the Plex integration in Home Assistant and a Plex token in `secrets/plex-token`.

## Wiring (library use)
    var ha = new HaOptions { Url = haUrl, Token = haToken, Log = Log };   // same values as for HaSource
    var hook = PlayerHubHook.Create(playersJson, _ => plexToken, Log, ha: ha);
    hook.Attach(bus); hook.Start();  // Start also starts the HA session
