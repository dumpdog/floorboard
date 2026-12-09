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

ha entry options: `libraryPlayer` (plexamp player whose Plex library this player shows/searches; absent = the first plexamp player, `""` = none) and
`plexServerId` (HA's Plex machine id; absent = found from HA's own "Plex" browse node). Auto players get id `ha-<object id>`, the HA friendly name,
and `haAutoPlayers.libraryPlayer` / `includeUnavailable` (default false) are optional. `exclude` entries are entity id globs (`*` allowed).
See `samples/players.example.json`.

## Plex library on a Sonos
The HA player's browse root shows a "Plex library" folder (the Plexamp menu, paths `plex-library`, `albums`, `album/ID`, ...), search goes to the Plex library, and
`player.play` with a Plexamp item key plays on the Sonos as `media_player.play_media {media_content_type:"music", media_content_id:"plex://<serverId>/<ratingKey>", enqueue:"replace"}`.
`shuffle:true` calls `shuffle_set` first. HA's own Plex integration node (`Plex` in the root) works too, with HA's ids. This needs the Plex integration in Home Assistant and a Plex token in `secrets/plex-token`.

## Wiring (library use)
    var ha = new HaOptions { Url = haUrl, Token = haToken, Log = Log };   // same values as for HaSource
    var hook = PlayerHubHook.Create(playersJson, _ => plexToken, Log, ha: ha);
    hook.Attach(bus); hook.Start();  // Start also starts the HA session
