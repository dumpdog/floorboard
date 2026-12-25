using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Ha;
using Floorboard.Core.Media;
using Floorboard.Core.Tests.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Media
{
    public class TvOverlayTests
    {
        static JObject Fx(string n) { return JObject.Parse(MFx.Read(n)); }

        static TvCompanionConfig LivingRoomTvConfig()
        {
            return new TvCompanionConfig
            {
                AppEntities = new List<string> { "media_player.living_room_shield", "media_player.living_room_shield_cast", "remote.living_room_shield" },
                MediaEntities = new List<string> { "media_player.plex_*living_room_shield*", "media_player.*jellyfin*living_room*" },
                Sources = new List<string> { "TV" },
                When = "tv"
            };
        }

        sealed class TvRig
        {
            public FakeLink Link = new FakeLink();
            public HaMediaPlayer P;
            public List<PlayerDelta> Deltas = new List<PlayerDelta>();
            public long Clock = 1800000000000;

            public TvRig(TvCompanionConfig tv = null, string id = "sonos-living", string entity = "media_player.living_room_sonos")
            {
                P = new HaMediaPlayer(new PlayerConfig { Id = id, Name = "Living Room", Kind = "ha", EntityId = entity, Tv = tv ?? LivingRoomTvConfig() }, Link, null, () => Clock);
                P.Changed += d => { lock (Deltas) Deltas.AddRange(d); };
                P.Start();
            }

            public List<PlayerDelta> Take() { Thread.Sleep(60); lock (Deltas) { var l = Deltas.ToList(); Deltas.Clear(); return l; } }
        }

        // ------------------------------------------------------------------ streaming box off
        [Theory]
        [InlineData("off")]
        [InlineData("standby")]
        [InlineData("unavailable")]
        public void A_box_that_is_off_stops_the_overlay_despite_a_lingering_plex_session(string off)
        {
            const string sonos = "media_player.living_room_sonos", plex = "media_player.plex_living_room_shield",
                shield = "media_player.living_room_shield", remote = "remote.living_room_shield";
            var session = HaFx.S(plex, "playing", new { media_title = "Arrival", media_duration = 6000, media_position = 120, supported_features = FullTransport });
            var tvAudio = HaFx.S(sonos, "playing", new { source = "TV", media_title = "TV", media_duration = 100, media_position = 5 });

            var o = TvOverlay.Resolve(LivingRoomTvConfig(), tvAudio,
                new[] { HaFx.S(shield, off, new { }), HaFx.S(remote, "off", new { }), session }.ToDictionary(c => (string)c["entity_id"]));
            Assert.Equal("stopped", o.State);
            Assert.True(o.Idle);

            var r = new TvRig();
            r.Link.Push(shield, HaFx.S(shield, "playing", new { app_id = "com.plexapp.android" }));
            r.Link.Push(remote, HaFx.S(remote, "on", new { current_activity = "com.plexapp.android" }));
            r.Link.Push(plex, session);
            r.Link.Push(sonos, tvAudio);
            Assert.Equal("playing", r.P.State.State);
            Assert.Equal("Arrival", r.P.State.Title);
            Assert.Equal(6000000, r.P.State.DurationMs);
            Assert.Equal(120000, r.P.State.PositionMs);

            r.Link.Push(remote, HaFx.S(remote, "off", new { }));
            r.Link.Push(shield, HaFx.S(shield, off, new { }));
            Assert.Equal("stopped", r.P.State.State);
            Assert.Equal("", r.P.State.Title);
            Assert.Equal(0, r.P.State.DurationMs);
            Assert.Equal(0, r.P.State.PositionMs);
            Assert.False(r.P.State.CanNext);
            Assert.False(r.P.State.CanPrev);
        }

        [Fact]
        public void Rich_media_still_resolves_when_a_box_entity_is_awake_or_none_is_seen()
        {
            var plex = HaFx.S("media_player.plex_living_room_shield", "playing", new { media_title = "Arrival" });
            var o = Resolve(HaFx.S("media_player.living_room_shield", "off", new { }), HaFx.S("remote.living_room_shield", "on", new { }), plex);
            Assert.Equal("playing", o.State);
            Assert.Equal("Arrival", o.Title);

            // no app entity reported yet
            Assert.Equal("Arrival", Resolve(plex).Title);

            // no appEntities configured
            var tv = LivingRoomTvConfig();
            tv.AppEntities = new List<string>();
            var states = new[] { HaFx.S("remote.living_room_shield", "off", new { }), plex }.ToDictionary(c => (string)c["entity_id"]);
            Assert.Equal("Arrival", TvOverlay.Resolve(tv, Fx("ha-state-sonos-linein.json"), states).Title);
        }

        // ------------------------------------------------------------------ Transport companion
        const int Pause = 1, Seek = 2, Prev = 16, Next = 32, Play = 16384, FullTransport = Pause | Seek | Prev | Next | Play;

        static TvOverlayResult Resolve(params JObject[] companions)
        {
            return TvOverlay.Resolve(LivingRoomTvConfig(), Fx("ha-state-sonos-linein.json"), companions.ToDictionary(c => (string)c["entity_id"]));
        }

        [Fact]
        public void Transport_uses_the_rich_media_entity_when_it_can_control_playback()
        {
            var o = Resolve(
                HaFx.S("media_player.living_room_shield", "playing", new { app_id = "com.plexapp.android", supported_features = Pause | Play }),
                HaFx.S("media_player.plex_living_room_shield", "playing", new { media_title = "Arrival", supported_features = FullTransport }));
            Assert.Equal("media_player.plex_living_room_shield", o.TransportEntityId);
            Assert.Equal(FullTransport, o.TransportFeatures);
        }

        [Fact]
        public void Transport_skips_a_passive_observer_and_never_picks_a_remote()
        {
            var remote = HaFx.S("remote.living_room_shield", "on", new { current_activity = "com.plexapp.android", supported_features = FullTransport });
            var plex = HaFx.S("media_player.plex_living_room_shield", "playing", new { media_title = "Arrival", supported_features = 131584 });
            var o = Resolve(remote, plex,
                HaFx.S("media_player.living_room_shield", "on", new { app_id = "com.plexapp.android", supported_features = Pause | Play | Next }));
            Assert.Equal("Arrival", o.Title);
            Assert.Equal("media_player.living_room_shield", o.TransportEntityId);
            Assert.Equal(Pause | Play | Next, o.TransportFeatures);

            // a playing or paused app entity beats an earlier one that is only on
            o = Resolve(plex,
                HaFx.S("media_player.living_room_shield", "on", new { supported_features = Pause | Play }),
                HaFx.S("media_player.living_room_shield_cast", "paused", new { supported_features = FullTransport }));
            Assert.Equal("media_player.living_room_shield_cast", o.TransportEntityId);

            o = Resolve(remote, plex, HaFx.S("media_player.living_room_shield", "standby", new { supported_features = FullTransport }));
            Assert.Equal("", o.TransportEntityId);
            Assert.Equal(0, o.TransportFeatures);
        }

        [Fact]
        public void Transport_is_set_on_the_cast_and_app_only_overlays()
        {
            var shield = HaFx.S("media_player.living_room_shield", "idle", new { app_id = "com.netflix.ninja", supported_features = Pause | Play });
            Assert.Equal("media_player.living_room_shield", Resolve(shield).TransportEntityId);

            var o = Resolve(shield, HaFx.S("media_player.living_room_shield_cast", "playing", new { media_title = "Dreams", supported_features = FullTransport }));
            Assert.Equal("media_player.living_room_shield_cast", o.TransportEntityId);
        }

        [Fact]
        public async Task Transport_goes_to_the_companion_while_volume_stays_on_the_speaker()
        {
            const string sonos = "media_player.living_room_sonos", shield = "media_player.living_room_shield";
            var r = new TvRig();
            var primary = Fx("ha-state-sonos-linein.json");
            primary["attributes"]["supported_features"] = Next | Prev;
            r.Link.Push(sonos, primary);
            r.Link.Push(shield, HaFx.S(shield, "paused", new { app_id = "com.netflix.ninja", supported_features = Pause | Play | Next | Seek }));
            Assert.True(r.P.State.CanNext);
            Assert.False(r.P.State.CanPrev);

            foreach (var x in new[] { new[] { "play", "media_play" }, new[] { "pause", "media_pause" }, new[] { "playPause", "media_play_pause" }, new[] { "stop", "media_stop" },
                new[] { "next", "media_next_track" }, new[] { "prev", "media_previous_track" }, new[] { "seek", "media_seek" } })
            {
                await r.P.TransportAsync(x[0], 5000, CancellationToken.None);
                Assert.Equal(x[1], (string)r.Link.Last["service"]);
                Assert.Equal(shield, (string)r.Link.Last["target"]["entity_id"]);
            }
            await r.P.SetVolumeAsync(0.3, CancellationToken.None);
            Assert.Equal(sonos, (string)r.Link.Last["target"]["entity_id"]);

            // TV mode ends: back to the speaker
            r.Link.Push(sonos, HaFx.S(sonos, "playing", new { source = "Spotify", media_title = "Song", media_artist = "Artist", supported_features = Prev }));
            Assert.False(r.P.State.CanNext);
            Assert.True(r.P.State.CanPrev);
            await r.P.TransportAsync("playPause", 0, CancellationToken.None);
            Assert.Equal("media_pause", (string)r.Link.Last["service"]);
            Assert.Equal(sonos, (string)r.Link.Last["target"]["entity_id"]);
        }

        // ------------------------------------------------------------------ Active App Detection
        [Fact]
        public void Sonos_on_TV_with_Shield_running_Netflix_shows_Netflix_app()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "playing", new { app_id = "com.netflix.ninja", app_name = "Netflix", friendly_name = "Living Room Shield" }));

            var s = r.P.State;
            Assert.True(s.Online);
            Assert.Equal("playing", s.State);
            Assert.Equal("Netflix", s.Title);
            Assert.Equal("TV", s.Artist);
            Assert.Equal("", s.Album);
            Assert.Equal("", s.ArtUrl);
            Assert.Equal("com.netflix.ninja", s.AppId);
            Assert.Equal("Netflix", s.AppName);
            Assert.Equal(0, s.DurationMs);
            Assert.Equal(0.26, s.Volume.Value, 3);

            var j = s.ToJson();
            Assert.Equal("com.netflix.ninja", (string)j["appId"]);
            Assert.Equal("Netflix", (string)j["appName"]);
        }

        [Fact]
        public void Sonos_on_TV_with_Shield_running_Jellyfin_without_HA_Jellyfin_playing_shows_Jellyfin_app()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "idle", new { app_id = "org.jellyfin.androidtv" }));
            r.Link.Push("media_player.jellyfin_living_room_shield", HaFx.S("media_player.jellyfin_living_room_shield", "idle", new { }));

            var s = r.P.State;
            Assert.Equal("Jellyfin", s.Title);
            Assert.Equal("org.jellyfin.androidtv", s.AppId);
            Assert.Equal("Jellyfin", s.AppName);
            Assert.Equal("", s.ArtUrl);
            Assert.Equal("playing", s.State);
        }

        [Fact]
        public void Remote_entity_current_activity_is_used_when_on_and_skipped_when_off()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "standby", new { app_id = "com.netflix.ninja" }));
            r.Link.Push("remote.living_room_shield", HaFx.S("remote.living_room_shield", "on", new { current_activity = "com.google.android.youtube.tv" }));

            Assert.Equal("YouTube", r.P.State.Title);
            Assert.Equal("com.google.android.youtube.tv", r.P.State.AppId);
            Assert.Equal("YouTube", r.P.State.AppName);

            r.Link.Push("remote.living_room_shield", HaFx.S("remote.living_room_shield", "off", new { current_activity = "com.google.android.youtube.tv" }));
            // both app entities are now off or standby: the box is off, so the speaker's lingering TV audio is not playback
            Assert.Equal("stopped", r.P.State.State);
            Assert.Equal("", r.P.State.Title);
            Assert.Equal("", r.P.State.AppId);
            Assert.Equal("", r.P.State.AppName);
        }

        // ------------------------------------------------------------------ Rich Media Overlays (Plex, Plezy, Jellyfin)
        [Fact]
        public async Task Sonos_on_TV_with_Plex_movie_playing_overlays_title_poster_and_progress()
        {
            var r = new TvRig();
            DateTimeOffset updated = DateTimeOffset.FromUnixTimeMilliseconds(r.Clock - 2000);
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "playing", new { app_id = "com.plexapp.android", app_name = "Plex" }));
            r.Link.Push("media_player.plex_living_room_shield", HaFx.S("media_player.plex_living_room_shield", "playing", new
            {
                media_title = "Arrival",
                media_library_title = "Movies",
                media_duration = 6960,
                media_position = 1234.5,
                media_position_updated_at = updated.ToString("o"),
                entity_picture = "/api/media_player_proxy/media_player.plex_living_room_shield?token=SECRET_PLEX&cache=abc123"
            }));

            var s = r.P.State;
            Assert.Equal("playing", s.State);
            Assert.Equal("Arrival", s.Title);
            Assert.Equal("Plex", s.Artist);
            Assert.Equal("Movies", s.Album);
            Assert.Equal(6960000, s.DurationMs);
            Assert.Equal(1234500, s.PositionMs);
            Assert.Equal(r.Clock - 2000, s.PositionAt);
            Assert.Equal("com.plexapp.android", s.AppId);
            Assert.Equal("Plex", s.AppName);
            Assert.Matches("^/api/art/sonos-living/[0-9a-f]{20}$", s.ArtUrl);
            Assert.DoesNotContain("SECRET_PLEX", s.ToJson().ToString());

            string hash = s.ArtUrl.Substring(s.ArtUrl.LastIndexOf('/') + 1);
            var art = await r.P.GetArtAsync(hash, CancellationToken.None);
            Assert.NotNull(art);
            Assert.Contains("/api/media_player_proxy/media_player.plex_living_room_shield?token=SECRET_PLEX&cache=abc123", r.Link.Fetched);
        }

        [Fact]
        public void Sonos_on_TV_with_Plex_TV_episode_formats_series_season_and_episode()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.plex_living_room_shield", HaFx.S("media_player.plex_living_room_shield", "playing", new
            {
                media_title = "The Bear",
                media_series_title = "Severance",
                media_season = 2,
                media_episode = 5,
                media_library_title = "TV Shows",
                media_duration = 3000,
                media_position = 600,
                entity_picture = "/api/media_player_proxy/media_player.plex_living_room_shield?token=t1"
            }));

            var s = r.P.State;
            Assert.Equal("The Bear", s.Title);
            Assert.Equal("Severance \u00B7 S02E05", s.Artist);
            Assert.Equal("TV Shows", s.Album);
            Assert.Equal("com.plexapp.android", s.AppId);
            Assert.Equal("Plex", s.AppName);
            Assert.Matches("^/api/art/sonos-living/[0-9a-f]{20}$", s.ArtUrl);
        }

        [Fact]
        public void Sonos_on_TV_with_Plezy_playing_works_identically()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "playing", new { app_id = "com.plezy.app", app_name = "Plezy" }));
            r.Link.Push("media_player.plex_living_room_shield", HaFx.S("media_player.plex_living_room_shield", "playing", new
            {
                media_title = "Dune: Part Two",
                media_library_title = "Movies",
                media_duration = 9960,
                media_position = 1800,
                entity_picture = "/api/media_player_proxy/media_player.plex_living_room_shield?token=t2"
            }));

            var s = r.P.State;
            Assert.Equal("Dune: Part Two", s.Title);
            Assert.Equal("Plezy", s.Artist);
            Assert.Equal("Movies", s.Album);
            Assert.Equal("com.plezy.app", s.AppId);
            Assert.Equal("Plezy", s.AppName);
            Assert.Equal(9960000, s.DurationMs);
            Assert.Equal(1800000, s.PositionMs);
            Assert.Matches("^/api/art/sonos-living/[0-9a-f]{20}$", s.ArtUrl);

            // Also works when Plezy entity is matched directly without an awake app entity
            var r2 = new TvRig(new TvCompanionConfig { MediaEntities = new List<string> { "media_player.*plezy*living_room*" }, Sources = new List<string> { "TV" } });
            r2.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r2.Link.Push("media_player.plex_plezy_living_room", HaFx.S("media_player.plex_plezy_living_room", "paused", new
            {
                media_title = "Pilot",
                media_series_title = "Silo",
                media_season = "1",
                media_episode = "1",
                entity_picture = "/api/media_player_proxy/media_player.plex_plezy_living_room?token=t3"
            }));
            var s2 = r2.P.State;
            Assert.Equal("paused", s2.State);
            Assert.Equal("Pilot", s2.Title);
            Assert.Equal("Silo \u00B7 S01E01", s2.Artist);
            Assert.Equal("com.plezy.app", s2.AppId);
            Assert.Equal("Plezy", s2.AppName);
        }

        [Fact]
        public void Sonos_on_TV_with_Jellyfin_movie_and_episode_overlays_poster_and_metadata()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.jellyfin_living_room_shield", HaFx.S("media_player.jellyfin_living_room_shield", "playing", new
            {
                media_title = "The Box",
                media_series_title = "Andor",
                media_season = 1,
                media_episode = 3,
                media_duration = 2520,
                media_position = 420,
                entity_picture = "/api/media_player_proxy/media_player.jellyfin_living_room_shield?token=jf1"
            }));

            var s = r.P.State;
            Assert.Equal("playing", s.State);
            Assert.Equal("The Box", s.Title);
            Assert.Equal("Andor \u00B7 S01E03", s.Artist);
            Assert.Equal("Jellyfin", s.Album);
            Assert.Equal("org.jellyfin.androidtv", s.AppId);
            Assert.Equal("Jellyfin", s.AppName);
            Assert.Equal(2520000, s.DurationMs);
            Assert.Equal(420000, s.PositionMs);
            Assert.Matches("^/api/art/sonos-living/[0-9a-f]{20}$", s.ArtUrl);

            // Movie (no series title)
            r.Link.Push("media_player.jellyfin_living_room_shield", HaFx.S("media_player.jellyfin_living_room_shield", "playing", new
            {
                media_title = "Blade Runner 2049",
                media_duration = 9840,
                media_position = 100,
                entity_picture = "/api/media_player_proxy/media_player.jellyfin_living_room_shield?token=jf2"
            }));
            s = r.P.State;
            Assert.Equal("Blade Runner 2049", s.Title);
            Assert.Equal("Jellyfin", s.Artist);
            Assert.Equal("Jellyfin", s.Album);
            Assert.Equal("Jellyfin", s.AppName);
        }

        [Fact]
        public void Sonos_switching_from_TV_to_Spotify_turns_off_TV_overlay_immediately()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "playing", new { app_id = "com.netflix.ninja", app_name = "Netflix" }));
            Assert.Equal("Netflix", r.P.State.Title);
            Assert.Equal("com.netflix.ninja", r.P.State.AppId);
            Assert.Equal("Netflix", r.P.State.AppName);
            r.Take();

            // Sonos switches to Spotify music while Shield is still reporting Netflix
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-paused.json"));
            var s = r.P.State;
            Assert.Equal("paused", s.State);
            Assert.Equal("Example Track - Remix", s.Title);
            Assert.Equal("Example Artist", s.Artist);
            Assert.Equal("Example Album (Remixes)", s.Album);
            Assert.Equal("", s.AppId);
            Assert.Equal("", s.AppName);
            Assert.Matches("^/api/art/sonos-living/[0-9a-f]{20}$", s.ArtUrl);

            var deltas = r.Take();
            Assert.Contains(deltas, d => d.Prop == "appId" && (string)d.Value == "");
            Assert.Contains(deltas, d => d.Prop == "appName" && (string)d.Value == "");
            Assert.Contains(deltas, d => d.Prop == "title" && (string)d.Value == "Example Track - Remix");
        }

        [Fact]
        public void Cast_entity_with_rich_media_title_and_art_overlays_while_Sonos_on_TV()
        {
            var tv = new TvCompanionConfig
            {
                AppEntities = new List<string> { "media_player.bedroom_shield", "media_player.bedroom_shield_cast" },
                Sources = new List<string> { "TV" }
            };
            var r = new TvRig(tv, "sonos-bedroom", "media_player.bedroom_sonos");
            r.Link.Push("media_player.bedroom_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.bedroom_shield", HaFx.S("media_player.bedroom_shield", "idle", new { app_id = "com.spotify.tv.android" }));
            r.Link.Push("media_player.bedroom_shield_cast", HaFx.S("media_player.bedroom_shield_cast", "playing", new
            {
                app_id = "CC32E753",
                app_name = "Spotify",
                media_title = "Dreams",
                media_artist = "Fleetwood Mac",
                media_album_name = "Rumours",
                media_duration = 257,
                media_position = 42,
                entity_picture = "/api/media_player_proxy/media_player.bedroom_shield_cast?token=cast1"
            }));

            var s = r.P.State;
            Assert.Equal("playing", s.State);
            Assert.Equal("Dreams", s.Title);
            Assert.Equal("Fleetwood Mac", s.Artist);
            Assert.Equal("Rumours", s.Album);
            Assert.Equal(257000, s.DurationMs);
            Assert.Equal(42000, s.PositionMs);
            Assert.Equal("CC32E753", s.AppId);
            Assert.Equal("Spotify", s.AppName);
            Assert.Matches("^/api/art/sonos-bedroom/[0-9a-f]{20}$", s.ArtUrl);
        }

        [Fact]
        public async Task Priority_prefers_playing_media_over_paused_and_keeps_commands_on_primary_speaker()
        {
            var r = new TvRig();
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.plex_living_room_shield", HaFx.S("media_player.plex_living_room_shield", "paused", new { media_title = "Paused Movie" }));
            r.Link.Push("media_player.jellyfin_living_room_shield", HaFx.S("media_player.jellyfin_living_room_shield", "playing", new { media_title = "Active Show" }));

            Assert.Equal("Active Show", r.P.State.Title);
            Assert.Equal("Jellyfin", r.P.State.AppName);

            // Volume command still targets the Sonos speaker
            await r.P.SetVolumeAsync(0.45, CancellationToken.None);
            Assert.Equal("media_player.living_room_sonos", (string)r.Link.Last["target"]["entity_id"]);
            Assert.Equal("volume_set", (string)r.Link.Last["service"]);
        }

        [Fact]
        public void Disconnect_and_stop_clear_companion_states_and_dispose_watches()
        {
            var r = new TvRig();
            Assert.Equal(5, r.Link.PatternWatchers.Count);
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            r.Link.Push("media_player.living_room_shield", HaFx.S("media_player.living_room_shield", "playing", new { app_id = "com.netflix.ninja" }));
            Assert.Equal("Netflix", r.P.State.Title);

            r.Link.Drop();
            Assert.False(r.P.State.Online);
            Assert.Equal("", r.P.State.AppId);
            Assert.Equal("", r.P.State.AppName);

            // Reconnect with primary only: stale Shield overlay must NOT reappear
            r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            Assert.Equal("TV", r.P.State.Title);
            Assert.Equal("", r.P.State.AppId);

            r.P.Stop();
            Assert.Empty(r.Link.PatternWatchers);
            Assert.Empty(r.Link.Watchers);
        }

        [Theory]
        [InlineData("com.plexapp.android", "", "Plex")]
        [InlineData("com.plezy.app", "", "Plezy")]
        [InlineData("org.jellyfin.androidtv", "", "Jellyfin")]
        [InlineData("org.jellyfin.mobile", "", "Jellyfin")]
        [InlineData("com.netflix.ninja", "", "Netflix")]
        [InlineData("com.google.android.youtube.tv", "", "YouTube")]
        [InlineData("com.google.android.youtube.tvmusic", "", "YouTube Music")]
        [InlineData("com.teamsmart.videomanager.tv", "", "SmartTube")]
        [InlineData("com.liskovsoft.smarttubetv.beta", "", "SmartTube")]
        [InlineData("com.disney.disneyplus", "", "Disney+")]
        [InlineData("com.amazon.amazonvideo.livingroom", "", "Prime Video")]
        [InlineData("com.apple.atve.androidtv.appletv", "", "Apple TV")]
        [InlineData("com.spotify.tv.android", "", "Spotify")]
        [InlineData("tv.twitch.android.app", "", "Twitch")]
        [InlineData("com.hbo.hbonow", "", "Max")]
        [InlineData("com.wbd.stream", "", "Max")]
        [InlineData("org.xbmc.kodi", "", "Kodi")]
        [InlineData("com.neilturner.aerialviews", "", "Aerial Views")]
        [InlineData("com.google.android.tvlauncher", "", "Android TV")]
        [InlineData("com.google.android.apps.tv.launcherx", "", "Android TV")]
        [InlineData("com.custom.app", "Custom Name", "Custom Name")]
        [InlineData("com.example.my_player", "", "My player")]
        public void FriendlyAppName_maps_known_packages_and_falls_back_cleanly(string appId, string appName, string expected)
        {
            Assert.Equal(expected, TvOverlay.FriendlyAppName(appId, appName));
        }

        [Fact]
        public void IsTvActive_checks_when_sources_htastream_and_tv_title()
        {
            var tv = new TvCompanionConfig { Sources = new List<string> { "TV", "HDMI 1" }, When = "tv" };
            Assert.True(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "playing", new { source = "hdmi 1" })));
            Assert.True(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "playing", new { media_content_id = "x-sonos-htastream:RINCON_123:spdif" })));
            Assert.True(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "playing", new { media_title = "TV" })));
            Assert.False(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "playing", new { media_title = "TV", media_artist = "Band" })));
            Assert.False(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "playing", new { source = "Spotify", media_title = "Song", media_artist = "Artist" })));
            Assert.False(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "off", new { source = "TV" })));
            Assert.False(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "standby", new { source = "TV" })));
            Assert.False(TvOverlay.IsTvActive(tv, HaFx.S("media_player.s", "unavailable", new { source = "TV" })));

            var always = new TvCompanionConfig { When = "always" };
            Assert.True(TvOverlay.IsTvActive(always, HaFx.S("media_player.s", "idle", new { })));
            Assert.False(TvOverlay.IsTvActive(always, HaFx.S("media_player.s", "off", new { })));
            Assert.False(TvOverlay.IsTvActive(always, HaFx.S("media_player.s", "unavailable", new { })));
        }

        // ------------------------------------------------------------------ HaLink.WatchPattern
        [Fact]
        public async Task HaLink_WatchPattern_supports_globs_dynamic_entities_remote_and_unsubscribe()
        {
            FakeHaSocket sock = null;
            var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok", ReconnectMin = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(50) };
            o.SocketFactory = () =>
            {
                sock = new FakeHaSocket
                {
                    Answer = t => t == "get_states"
                        ? (JToken)new JArray(
                            HaFx.S("media_player.living_room_shield", "idle", new { app_id = "com.netflix.ninja" }),
                            HaFx.S("remote.living_room_shield", "on", new { current_activity = "com.netflix.ninja" }),
                            HaFx.S("light.living_room", "on", new { }))
                        : JValue.CreateNull()
                };
                return sock;
            };

            var link = new HaLink(o);
            var plexGot = new List<Tuple<string, JObject>>();
            var remoteGot = new List<Tuple<string, JObject>>();
            var wPlex = link.WatchPattern("media_player.plex_*living_room*", (id, st) => { lock (plexGot) plexGot.Add(Tuple.Create(id, st)); });
            var wRemote = link.WatchPattern("remote.*shield*", (id, st) => { lock (remoteGot) remoteGot.Add(Tuple.Create(id, st)); });
            link.Start();
            try
            {
                Assert.True(await HaTests.Until(() => link.IsUp));
                Assert.True(await HaTests.Until(() => { lock (remoteGot) return remoteGot.Count == 1; }));
                Assert.Equal("remote.living_room_shield", remoteGot[0].Item1);
                Assert.Equal("on", (string)remoteGot[0].Item2["state"]);

                // Late watcher gets cached matches immediately
                var late = new List<Tuple<string, JObject>>();
                var wLate = link.WatchPattern("media_player.*shield*", (id, st) => late.Add(Tuple.Create(id, st)));
                Assert.Single(late);
                Assert.Equal("media_player.living_room_shield", late[0].Item1);
                wLate.Dispose();

                // Dynamically arriving Plex entity via state_changed
                sock.Push(new JObject
                {
                    ["type"] = "event",
                    ["id"] = 1,
                    ["event"] = new JObject
                    {
                        ["event_type"] = "state_changed",
                        ["data"] = new JObject
                        {
                            ["entity_id"] = "media_player.plex_living_room_shield",
                            ["new_state"] = HaFx.S("media_player.plex_living_room_shield", "playing", new { media_title = "Arrival" })
                        }
                    }
                }.ToString());
                Assert.True(await HaTests.Until(() => { lock (plexGot) return plexGot.Count == 1; }));
                Assert.Equal("media_player.plex_living_room_shield", plexGot[0].Item1);
                Assert.Equal("Arrival", (string)plexGot[0].Item2["attributes"]["media_title"]);

                // Dynamic entity removed (new_state: null)
                sock.Push(new JObject
                {
                    ["type"] = "event",
                    ["id"] = 1,
                    ["event"] = new JObject
                    {
                        ["event_type"] = "state_changed",
                        ["data"] = new JObject
                        {
                            ["entity_id"] = "media_player.plex_living_room_shield",
                            ["new_state"] = JValue.CreateNull()
                        }
                    }
                }.ToString());
                Assert.True(await HaTests.Until(() => { lock (plexGot) return plexGot.Count == 2; }));
                Assert.Null(plexGot[1].Item2);

                // Unsubscribe stops further callbacks
                wPlex.Dispose();
                wRemote.Dispose();
                sock.Push(new JObject
                {
                    ["type"] = "event",
                    ["id"] = 1,
                    ["event"] = new JObject
                    {
                        ["event_type"] = "state_changed",
                        ["data"] = new JObject
                        {
                            ["entity_id"] = "remote.living_room_shield",
                            ["new_state"] = HaFx.S("remote.living_room_shield", "off")
                        }
                    }
                }.ToString());
                Thread.Sleep(60);
                lock (remoteGot) Assert.Single(remoteGot);
            }
            finally { link.Stop(); }
        }

        // ------------------------------------------------------------------ PlayersConfig tv block
        [Fact]
        public void PlayersConfig_parses_tv_block_and_defaults_and_rejects_malformed()
        {
            var f = PlayersConfig.LoadFile(@"{""players"":[
                {
                    ""id"":""sonos-living"",
                    ""name"":""Living Room"",
                    ""kind"":""ha"",
                    ""entityId"":""media_player.living_room_sonos"",
                    ""tv"":{
                        ""appEntities"":[""media_player.living_room_shield"",""remote.living_room_shield""],
                        ""mediaEntities"":[""media_player.plex_*living_room_shield*"",""media_player.*jellyfin*living_room*""],
                        ""sources"":[""TV"",""HDMI 1""],
                        ""when"":""always""
                    }
                },
                {
                    ""id"":""sonos-den"",
                    ""kind"":""ha"",
                    ""entityId"":""media_player.den_sonos"",
                    ""tv"":{
                        ""appEntities"":[""media_player.den_shield""]
                    }
                },
                {
                    ""id"":""sonos-kitchen"",
                    ""kind"":""ha"",
                    ""entityId"":""media_player.kitchen_sonos""
                }
            ]}");

            var living = f.Players[0].Tv;
            Assert.NotNull(living);
            Assert.Equal(new[] { "media_player.living_room_shield", "remote.living_room_shield" }, living.AppEntities.ToArray());
            Assert.Equal(new[] { "media_player.plex_*living_room_shield*", "media_player.*jellyfin*living_room*" }, living.MediaEntities.ToArray());
            Assert.Equal(new[] { "TV", "HDMI 1" }, living.Sources.ToArray());
            Assert.Equal("always", living.When);

            var den = f.Players[1].Tv;
            Assert.NotNull(den);
            Assert.Equal(new[] { "TV" }, den.Sources.ToArray());
            Assert.Equal("tv", den.When);

            Assert.Null(f.Players[2].Tv);

            Assert.Throws<FormatException>(() => PlayersConfig.LoadFile(@"[{""id"":""a"",""kind"":""ha"",""entityId"":""media_player.a"",""tv"":""nope""}]"));
            Assert.Throws<FormatException>(() => PlayersConfig.LoadFile(@"[{""id"":""a"",""kind"":""ha"",""entityId"":""media_player.a"",""tv"":{""when"":""never""}}]"));
            Assert.Throws<FormatException>(() => PlayersConfig.LoadFile(@"[{""id"":""a"",""kind"":""ha"",""entityId"":""media_player.a"",""tv"":{""appEntities"":""media_player.x""}}]"));
            Assert.Throws<FormatException>(() => PlayersConfig.LoadFile(@"[{""id"":""a"",""kind"":""ha"",""entityId"":""media_player.a"",""tv"":{""mediaEntities"":[123]}}]"));
        }
    }
}
