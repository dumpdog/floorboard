# Native Plexamp player module

The Plexamp player and Plex library module: how it controls Plexamp, browses and plays the Plex library, and keeps the token private; for developers and for people who set up a Plexamp player.

Code: `src/Floorboard.Core/Media/` (netstandard2.0, Newtonsoft.Json 13), tests `tests/Floorboard.Core.Tests/Media/`. Contract: `STATE-BUS.md` (player entity, `player.*`, `browse`).
The host controls a Plexamp headless player over its local HTTP API (timeline polling, `playback/*`, `playMedia`) and browses the Plex library with a Plex token.

## Wiring surface

```csharp
IPlayerHub hub = PlayerHub.FromConfig(PlayersConfig.Load(File.ReadAllText("players.json"), tokenRef => secretLookup(tokenRef)), new MediaHttp(), log);
hub.Changed += deltas => foreach d: send d.ToJson();          // {"k":"player","id":"plexamp-1","prop":"title","value":"..."}
hub.Message += m => send(m);                                   // complete wire messages: browse results and errors (carry reqId)
snapshot["players"] = hub.Players.Select(p => p.ToJson());
hub.Start();
// panel commands starting with "player." -> await hub.HandleAsync(cmd);
// HTTP GET /api/art/<playerId>/<hash> -> var a = await hub.GetArtAsync(playerId, hash); // a.Bytes, a.ContentType, null = 404
```

`PlayerHubHook` (used by the Docker host) does all of this against a `PanelBus`.

- `PlayerDelta` replaces `Delta` for players: `Delta.Id` in Model.cs is an int and player ids are strings. `ToJson()` gives the STATE-BUS change object.
- `Changed` is raised on thread-pool threads; `HandleAsync` never throws (failures become an `error` Message with the command's `reqId`).
- Everything is cancellable: `Stop()`/`Dispose()` cancel the poll loop and in-flight HTTP. No `async void`.

## players.json

```json
[{ "id": "plexamp-1", "name": "Plexamp", "kind": "plexamp", "url": "http://plexamp.local:32500", "plexUrl": "http://plex.local:32400",
   "library": "Music", "tokenRef": "plex" }]
```

`tokenEnv` (environment variable name) or `tokenRef` (a name resolved by the host; the Docker host resolves every `tokenRef` to the contents of `plexTokenFile`).
The token is never read from players.json itself. Source specific keys (for example a source id for the optional Crestron Home source) stay available to the home source through `PlayerConfig.Raw`.

## Behaviour

- Poll `/player/timeline/poll?wait=0` every 1.5 s. Only real changes are emitted; `positionMs/positionAt`
  only on first read, state change, track change, seek (actual vs predicted > 2.5 s) or every 10 s.
- Offline: Plexamp unreachable gives one `online=false` delta and one log line, then retries after 5, 10, 20, 40, 60 s (cap). Plex server problems never set the player offline
  (title stays empty, metadata retried every 5 s). Recovery logs once.
- Transport/mode: `playback/play|pause|stop|skipNext|skipPrevious|seekTo`, `setParameters shuffle=0|1 repeat=0|1|2`, optimistic state then forced re-poll.
- Play: `POST /playQueues` on Plex, then `playback/playMedia` short form first, full form (provider, address, port, protocol) as fallback; the working form is remembered. Verified by
  re-reading the timeline after 2.6 s. Result is "short", "full" or "unconfirmed".
- Browse paths (`player.browse path`): `""` root, `playlists`, `playlist/ID`, `artists`, `artist/ID`, `albums`, `album/ID`, `recent-added`, `recent-played` (100 max), `songs`,
  `favorites` (rated 8+), `queue`, `search`, `search/<artists|albums|songs>[/<letter>]`, `find/<text>`. Items: `{title, subtitle, artUrl, kind, path?, itemKey?}`:
  `path` opens it with `player.browse`, `itemKey` plays it with `player.play` (`album:ID`, `artist:ID`, `playlist:ID`, `track:ID`, `track:ID@album:ID`, `track:ID@playlist:ID`, `queue:ITEMID`).
  `player.play` also takes `shuffle:true`.
- `player.volume {player, volume 0..1}` sets Plexamp's own volume.
- Art: `artUrl = /api/art/<playerId>/<hash>` (served by the host, no login needed; see STATE-BUS v1.1), hash = first 20 hex of SHA-256 of the thumb path (one way; the player keeps hash to path in memory only, so a hash is unknown after a
  restart until the track is seen again). Bytes come from `/photo/:/transcode` 300x300 png with the token server side; 300 entries cached.

## Secrets

The Plex token goes only to the Plex server (query parameter) and into Plexamp's `playMedia` call. Every log line passes through a redactor, exceptions never
carry URLs, and a test asserts the token is absent from logs, deltas and panel JSON.

## Gotchas

- Plexamp answers 200 to a playMedia it ignores: only the timeline proves it played. Smart playlists exist once per library: filtered by section. Playlists are per Plex user (the token's).
- The Plex token must be a Plex user token that can see the music library and playlists; a different user shows different playlists/ratings.
- Hosts with self-signed certificates are trusted by host name (`SelfSignedTrust`).
