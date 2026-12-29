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
    /// <summary>The foreground app of a Shield beats a stale paused Cast session; screensaver / launcher mean idle; the remote takes keys (STATE-BUS 1.15).</summary>
    public class TvForegroundTests
    {
        const string Tv = "media_player.living_room_tv", Shield = "media_player.living_room_shield", Cast = "media_player.living_room_shield_cast", Remote = "remote.living_room_shield";

        static TvCompanionConfig Cfg() { return new TvCompanionConfig { AppEntities = new List<string> { Shield, Cast, Remote }, When = "always" }; }

        static Dictionary<string, JObject> Scene(Action<Dictionary<string, JObject>> tweak = null)
        {
            var d = JArray.Parse(MFx.Read("ha-tv-shield-screensaver.json")).Cast<JObject>().ToDictionary(o => (string)o["entity_id"]);
            if (tweak != null) tweak(d);
            return d;
        }

        static TvOverlayResult Resolve(Dictionary<string, JObject> s) { return TvOverlay.Resolve(Cfg(), s[Tv], s); }

        [Fact]
        public void Paused_cast_podcast_does_not_beat_the_screensaver_in_front()
        {
            var o = Resolve(Scene());
            Assert.True(o.Idle);
            Assert.Equal("Aerial Views", o.Title);
            Assert.Equal("Aerial Views", o.AppName);
            Assert.Equal("", o.Artist);
            Assert.DoesNotContain("Slow Mornings", o.Title);
            Assert.Null(o.State);
        }

        [Fact]
        public void Screensaver_wins_when_only_the_remote_knows_the_foreground_app()
        {
            var o = Resolve(Scene(d => d.Remove(Shield)));
            Assert.True(o.Idle);
            Assert.Equal("Aerial Views", o.AppName);
        }

        [Fact]
        public void Launcher_is_idle_and_shows_no_app_name()
        {
            var o = Resolve(Scene(d =>
            {
                d[Shield] = HaFx.S(Shield, "on", new { app_id = "com.google.android.tvlauncher" });
                d[Remote] = HaFx.S(Remote, "on", new { current_activity = "com.google.android.tvlauncher" });
            }));
            Assert.True(o.Idle);
            Assert.Equal("", o.Title);
            Assert.Equal("", o.AppName);
            Assert.Equal("", o.AppId);
        }

        [Fact]
        public void A_playing_cast_session_still_wins_over_the_foreground_app()
        {
            var o = Resolve(Scene(d => d[Cast] = HaFx.S(Cast, "playing", new { app_id = "CAD366A1", app_name = "Spotify", media_title = "Slow Mornings", media_artist = "Example Podcast" })));
            Assert.False(o.Idle);
            Assert.Equal("Slow Mornings", o.Title);
            Assert.Equal("playing", o.State);
        }

        [Fact]
        public void Paused_cast_counts_when_it_is_the_app_in_front()
        {
            var o = Resolve(Scene(d =>
            {
                d[Shield] = HaFx.S(Shield, "on", new { app_id = "com.spotify.tv.android" });
                d[Remote] = HaFx.S(Remote, "on", new { current_activity = "com.spotify.tv.android" });
            }));
            Assert.False(o.Idle);
            Assert.Equal("Episode 212: Slow Mornings", o.Title);
            Assert.Equal("paused", o.State);
        }

        [Fact]
        public void Paused_cast_counts_when_there_is_no_foreground_info()
        {
            var o = Resolve(Scene(d => { d.Remove(Shield); d.Remove(Remote); }));
            Assert.False(o.Idle);
            Assert.Equal("Episode 212: Slow Mornings", o.Title);
            Assert.Equal("paused", o.State);
        }

        [Fact]
        public void A_real_app_in_front_keeps_the_app_only_overlay()
        {
            var o = Resolve(Scene(d =>
            {
                d[Cast] = HaFx.S(Cast, "paused", new { app_id = "CAD366A1", app_name = "Spotify", media_title = "Episode 212" });
                d[Shield] = HaFx.S(Shield, "on", new { app_id = "com.netflix.ninja" });
                d[Remote] = HaFx.S(Remote, "on", new { current_activity = "com.netflix.ninja" });
            }));
            Assert.False(o.Idle);
            Assert.Equal("Netflix", o.AppName);
            Assert.Equal("Netflix", o.Title);
        }

        [Fact]
        public void FindRemote_picks_a_reachable_remote_and_ignores_the_rest()
        {
            Assert.Equal(Remote, TvOverlay.FindRemote(Cfg(), Scene()));
            Assert.Equal(Remote, TvOverlay.FindRemote(Cfg(), Scene(d => d[Remote] = HaFx.S(Remote, "off"))));
            Assert.Equal("", TvOverlay.FindRemote(Cfg(), Scene(d => d[Remote] = HaFx.S(Remote, "unavailable"))));
            Assert.Equal("", TvOverlay.FindRemote(Cfg(), Scene(d => d.Remove(Remote))));
        }

        [Theory]
        [InlineData("com.neilturner.aerialviews", 1)]
        [InlineData("com.google.android.tvlauncher", 2)]
        [InlineData("com.google.android.apps.tv.launcherx", 2)]
        [InlineData("com.netflix.ninja", 0)]
        [InlineData("", 0)]
        public void IdleKind_knows_screensavers_and_launchers(string id, int kind) { Assert.Equal(kind, TvOverlay.IdleKind(id)); }

        sealed class Rig
        {
            public FakeLink Link = new FakeLink();
            public HaMediaPlayer P;
            public Rig()
            {
                P = new HaMediaPlayer(new PlayerConfig { Id = "tv-living", Name = "Living Room TV", Kind = "ha", EntityId = Tv, Tv = Cfg() }, Link, null, () => 1800000000000);
                P.Start();
                var s = Scene();
                foreach (var kv in s) Link.Push(kv.Key, kv.Value);
            }
        }

        [Fact]
        public void Player_state_is_idle_with_a_remote_and_not_playing()
        {
            var r = new Rig();
            var s = r.P.State;
            Assert.True(s.TvIdle);
            Assert.True(s.HasRemote);
            Assert.Equal("stopped", s.State);
            Assert.Equal("Aerial Views", s.Title);
            Assert.Equal(true, s.Props()["hasRemote"]);
            Assert.Equal(true, s.Props()["tvIdle"]);

            r.Link.Push(Remote, HaFx.S(Remote, "unavailable"));
            Assert.False(r.P.State.HasRemote);
        }

        [Theory]
        [InlineData("DPAD_UP")] [InlineData("DPAD_DOWN")] [InlineData("DPAD_LEFT")] [InlineData("DPAD_RIGHT")]
        [InlineData("DPAD_CENTER")] [InlineData("BACK")] [InlineData("HOME")] [InlineData("MEDIA_PLAY_PAUSE")]
        public async Task TvKey_sends_the_key_to_the_remote_entity(string key)
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.tvKey", ["player"] = "tv-living", ["key"] = key }, CancellationToken.None);
            var c = r.Link.Last;
            Assert.Equal("remote", (string)c["domain"]);
            Assert.Equal("send_command", (string)c["service"]);
            Assert.Equal(Remote, (string)c["target"]["entity_id"]);
            Assert.Equal(key, (string)c["service_data"]["command"]);
        }

        [Fact]
        public async Task TvKey_refuses_unknown_keys_and_players_without_a_remote()
        {
            var r = new Rig();
            var msgs = new List<JObject>();
            r.P.Message += m => msgs.Add(m);
            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.tvKey", ["player"] = "tv-living", ["key"] = "FACTORY_RESET" }, CancellationToken.None);
            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.tvKey", ["player"] = "tv-living", ["key"] = "DPAD_UP; reboot" }, CancellationToken.None);
            Assert.Equal(2, msgs.Count(m => (string)m["type"] == "error"));
            Assert.Empty(r.Link.Services);

            r.Link.Push(Remote, null); r.Link.Push(Remote, null);
            var r2 = new HaMediaPlayer(new PlayerConfig { Id = "x", Name = "X", Kind = "ha", EntityId = Tv, Tv = new TvCompanionConfig { AppEntities = new List<string> { Shield } } }, new FakeLink(), null, () => 0);
            var m2 = new List<JObject>(); r2.Message += m => m2.Add(m);
            await r2.HandleCommandAsync(new JObject { ["cmd"] = "player.tvKey", ["player"] = "x", ["key"] = "HOME" }, CancellationToken.None);
            Assert.Single(m2);
        }

        [Fact]
        public async Task TvLaunch_turns_the_remote_on_with_an_activity()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.tvLaunch", ["player"] = "tv-living", ["app"] = "com.netflix.ninja" }, CancellationToken.None);
            var c = r.Link.Last;
            Assert.Equal("remote", (string)c["domain"]);
            Assert.Equal("turn_on", (string)c["service"]);
            Assert.Equal(Remote, (string)c["target"]["entity_id"]);
            Assert.Equal("market://launch?id=com.netflix.ninja", (string)c["service_data"]["activity"]);

            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.tvLaunch", ["player"] = "tv-living", ["app"] = "https://www.youtube.com" }, CancellationToken.None);
            Assert.Equal("https://www.youtube.com", (string)r.Link.Last["service_data"]["activity"]);
            Assert.Throws<MediaException>(() => HaMediaPlayer.TvActivityFor("rm -rf /"));
            Assert.Throws<MediaException>(() => HaMediaPlayer.TvActivityFor("javascript://x"));
        }
    }
}
