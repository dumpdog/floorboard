using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Floorboard.Core.Media;
using Floorboard.Core.Tests.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Media
{
    /// <summary>STATE-BUS v1.24: all keys of the TV remote, app shortcuts from players.json, and the sound settings of a speaker found by device id.</summary>
    public class HaMediaExtrasTests
    {
        // ------------------------------------------------------------------ remote keys
        const string Tv = "media_player.example_tv", Remote = "remote.example_tv";

        static JObject Cmd(string cmd, object more)
        {
            var o = JObject.FromObject(more); o["cmd"] = cmd; o["player"] = "p"; o["reqId"] = "r"; return o;
        }

        static HaMediaPlayer TvPlayer(FakeLink link, List<JObject> msgs)
        {
            var p = new HaMediaPlayer(new PlayerConfig { Id = "p", Name = "TV", Kind = "ha", EntityId = Tv, Tv = new TvCompanionConfig { AppEntities = new List<string> { Remote }, When = "always" } }, link, null, () => 0);
            p.Message += m => msgs.Add(m); p.Start();
            link.Push(Remote, HaFx.S(Remote, "on")); link.Push(Tv, HaFx.S(Tv, "on"));
            return p;
        }

        [Fact]
        public async Task Every_documented_tv_key_reaches_the_remote()
        {
            var keys = ("DPAD_UP DPAD_DOWN DPAD_LEFT DPAD_RIGHT DPAD_CENTER BACK HOME MEDIA_PLAY_PAUSE VOLUME_UP VOLUME_DOWN MUTE POWER MENU INFO CHANNEL_UP CHANNEL_DOWN "
                + "CAPTIONS MEDIA_REWIND MEDIA_FAST_FORWARD").Split(' ');
            Assert.Equal(keys.OrderBy(x => x), HaMediaPlayer.TvKeys.OrderBy(x => x));
            var link = new FakeLink(); var msgs = new List<JObject>(); var p = TvPlayer(link, msgs);
            foreach (var k in keys)
            {
                await p.HandleCommandAsync(Cmd("player.tvKey", new { key = k }), CancellationToken.None);
                Assert.Equal("send_command", (string)link.Last["service"]);
                Assert.Equal(k == "MUTE" ? "VOLUME_MUTE" : k, (string)link.Last["service_data"]["command"]);   // Android's own MUTE is the microphone
                Assert.Equal(Remote, (string)link.Last["target"]["entity_id"]);
            }
            Assert.Empty(msgs); Assert.Equal(keys.Length, link.Services.Count);
        }

        [Theory]
        [InlineData("SLEEP")] [InlineData("POWER;HOME")] [InlineData("")]
        public async Task Other_tv_keys_are_refused(string key)
        {
            var link = new FakeLink(); var msgs = new List<JObject>(); var p = TvPlayer(link, msgs);
            await p.HandleCommandAsync(Cmd("player.tvKey", new { key }), CancellationToken.None);
            Assert.Equal("error", (string)Assert.Single(msgs)["type"]); Assert.Empty(link.Services);
        }

        // ------------------------------------------------------------------ app shortcuts
        static PlayerConfig Load(string tv) { return PlayersConfig.Load("[{\"id\":\"p\",\"kind\":\"ha\",\"entityId\":\"media_player.example_tv\",\"tv\":" + tv + "}]").Single(); }

        [Fact]
        public void Tv_apps_are_read_and_sent_with_the_player()
        {
            var cfg = Load("{\"apps\":[{\"name\":\" Radio \",\"app\":\"com.example.radio\"},{\"name\":\"Films\",\"app\":\"https://films.example.com/tv\"}]}");
            Assert.Equal(new[] { "Radio=com.example.radio", "Films=https://films.example.com/tv" }, cfg.Tv.Apps.Select(a => a.Name + "=" + a.App));
            var s = new HaMediaPlayer(cfg, new FakeLink()).State;
            Assert.Equal("[{\"name\":\"Radio\",\"app\":\"com.example.radio\"},{\"name\":\"Films\",\"app\":\"https://films.example.com/tv\"}]", s.ToJson()["tvApps"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.True(HomeModel.SameValue(s.Props()["tvApps"], s.Clone().Props()["tvApps"]));
        }

        [Fact]
        public void Tv_apps_absent_and_empty_are_different()
        {
            Assert.Null(Load("{}").Tv.Apps); Assert.Null(Load("{\"apps\":null}").Tv.Apps); Assert.Empty(Load("{\"apps\":[]}").Tv.Apps);
            Assert.False(new HaMediaPlayer(Load("{}"), new FakeLink()).State.ToJson().ContainsKey("tvApps"));
            Assert.Empty((JArray)new HaMediaPlayer(Load("{\"apps\":[]}"), new FakeLink()).State.ToJson()["tvApps"]);
        }

        [Theory]
        [InlineData("{}")] [InlineData("[\"com.example.radio\"]")] [InlineData("[{\"app\":\"com.example.radio\"}]")] [InlineData("[{\"name\":\"Radio\"}]")]
        [InlineData("[{\"name\":\" \",\"app\":\"com.example.radio\"}]")] [InlineData("[{\"name\":\"Bad\",\"app\":\"rm -rf /\"}]")] [InlineData("[{\"name\":1,\"app\":\"com.example.radio\"}]")]
        public void Bad_tv_apps_are_refused(string apps) { Assert.Throws<FormatException>(() => Load("{\"apps\":" + apps + "}")); }

        // ------------------------------------------------------------------ sound settings
        const string Speaker = "media_player.example_speaker";

        static JObject Reg(string entity, string device, string tk = null, string unique = null, string disabled = null)
        {
            return new JObject { ["entity_id"] = entity, ["device_id"] = device, ["translation_key"] = tk, ["unique_id"] = unique ?? "u-" + entity.GetHashCode(), ["disabled_by"] = disabled, ["platform"] = "example" };
        }
        static JObject Number(string id, double v, double min = -10, double max = 10) { return HaFx.S(id, v.ToString(System.Globalization.CultureInfo.InvariantCulture), new { min, max, step = 1, friendly_name = "Unnamed room" }); }
        static JObject Speech(string v) { return HaFx.S("select.unnamed_room_speech", v, new { options = new[] { "off", "low", "high" } }); }

        sealed class Rig
        {
            public readonly FakeLink Link = new FakeLink(); public readonly HaMediaPlayer P; public readonly List<JObject> Msgs = new List<JObject>(); readonly List<PlayerDelta> _deltas = new List<PlayerDelta>();
            public Rig(params JObject[] registry)
            {
                Link.Answer = c => (string)c["type"] == "config/entity_registry/list" ? (JToken)new JArray(registry) : JValue.CreateNull();
                P = new HaMediaPlayer(new PlayerConfig { Id = "p", Name = "Speaker", Kind = "ha", EntityId = Speaker }, Link, null, () => 0);
                P.Changed += d => { lock (_deltas) _deltas.AddRange(d); };
                P.Message += m => Msgs.Add(m);
                P.Start();
                Link.Push(Speaker, HaFx.S(Speaker, "playing", new { volume_level = 0.2 }));
            }
            public Dictionary<string, PlayerAudioSetting> Audio { get { return (P.State.Audio ?? new List<PlayerAudioSetting>()).ToDictionary(a => a.Key); } }
            public Task Set(string key, object value) { return P.HandleCommandAsync(Cmd("player.audio", new { key, value }), CancellationToken.None); }
            /// <summary>Waits for this many audio deltas (they arrive on pool threads), then returns and forgets everything received.</summary>
            public async Task<List<PlayerDelta>> Take(int audio)
            {
                Assert.True(await HaTests.Until(() => { lock (_deltas) return _deltas.Count(d => d.Prop == "audio") >= audio; }));
                lock (_deltas) { var l = _deltas.ToList(); _deltas.Clear(); return l; }
            }
        }

        static Rig Full()
        {
            var r = new Rig(
                Reg(Speaker, "dev1"),
                Reg("number.unnamed_room_a", "dev1", "bass"),
                Reg("number.unnamed_room_b", "dev1", null, "EXAMPLE123-treble"),
                Reg("number.unnamed_room_music_surround_level", "dev1"),
                Reg("switch.unnamed_room_c", "dev1", "night_mode"),
                Reg("switch.unnamed_room_loudness", "dev1", "LOUDNESS"),
                Reg("select.unnamed_room_speech", "dev1", "speech_dialog_level"),
                // not offered
                Reg("switch.unnamed_room_status_light", "dev1", "status_light"),
                Reg("number.unnamed_room_audio_delay", "dev1", "audio_delay"),
                Reg("switch.unnamed_room_crossfade", "dev1", "cross_fade", null, "integration"),
                Reg("number.example_speaker_balance", "dev2", "balance"),
                Reg("switch.example_speaker_surround", null, "surround_enabled"),
                Reg("sensor.unnamed_room_bass", "dev1", "bass"));
            r.Link.Push("number.unnamed_room_a", Number("number.unnamed_room_a", 3));
            r.Link.Push("number.unnamed_room_b", Number("number.unnamed_room_b", -2));
            r.Link.Push("number.unnamed_room_music_surround_level", Number("number.unnamed_room_music_surround_level", 0, -15, 15));
            r.Link.Push("switch.unnamed_room_c", HaFx.S("switch.unnamed_room_c", "off"));
            r.Link.Push("switch.unnamed_room_loudness", HaFx.S("switch.unnamed_room_loudness", "on"));
            r.Link.Push("select.unnamed_room_speech", Speech("low"));
            return r;
        }

        [Fact]
        public void Settings_are_found_by_device_id_and_only_from_the_allowlist()
        {
            var r = Full(); var a = r.Audio;
            Assert.Equal(new[] { "bass", "treble", "music_surround_level", "loudness", "night_sound", "speech_enhancement" }, r.P.State.Audio.Select(x => x.Key));
            Assert.Equal("Bass", a["bass"].Label); Assert.Equal(3.0, a["bass"].Value); Assert.Equal(-10, a["bass"].Min); Assert.Equal(10, a["bass"].Max); Assert.Equal(1, a["bass"].Step);
            Assert.Equal("Music surround", a["music_surround_level"].Label);
            Assert.Equal(true, a["loudness"].Value); Assert.Equal(false, a["night_sound"].Value);
            Assert.Equal("select", a["speech_enhancement"].Type); Assert.Equal("low", a["speech_enhancement"].Value); Assert.Equal(new[] { "off", "low", "high" }, a["speech_enhancement"].Options);
            Assert.DoesNotContain("number.example_speaker_balance", r.Link.Watchers.Keys);
            var j = (JArray)r.P.State.ToJson()["audio"];
            Assert.Equal("{\"key\":\"night_sound\",\"label\":\"Night sound\",\"type\":\"bool\",\"value\":false}", j[4].ToString(Newtonsoft.Json.Formatting.None));
        }

        [Fact]
        public void A_speaker_without_a_device_or_settings_has_no_audio_prop()
        {
            Assert.False(new Rig(Reg(Speaker, null), Reg("number.other_bass", null, "bass")).P.State.ToJson().ContainsKey("audio"));
            Assert.False(new Rig(Reg("number.other_bass", "dev1", "bass")).P.State.ToJson().ContainsKey("audio"));
            Assert.False(new Rig(Reg(Speaker, "dev1")).P.State.ToJson().ContainsKey("audio"));
        }

        [Fact]
        public void A_speech_switch_and_level_on_one_soundbar_get_their_own_keys()
        {
            var r = new Rig(Reg(Speaker, "dev1"), Reg("switch.unnamed_room_speech", "dev1", "dialog_level"), Reg("select.unnamed_room_speech", "dev1", "speech_dialog_level"));
            r.Link.Push("switch.unnamed_room_speech", HaFx.S("switch.unnamed_room_speech", "on")); r.Link.Push("select.unnamed_room_speech", Speech("high"));
            Assert.Equal(new[] { "speech_enhancement:bool", "speech_enhancement_level:select" }, r.P.State.Audio.Select(x => x.Key + ":" + x.Type));
        }

        [Fact]
        public async Task Changes_in_home_assistant_arrive_as_one_audio_delta_and_repeats_do_not()
        {
            var r = Full(); await r.Take(6);   // one per setting while the states arrive
            r.Link.Push("number.unnamed_room_a", Number("number.unnamed_room_a", 5));
            var d = Assert.Single(await r.Take(1), x => x.Prop == "audio"); Assert.Equal(5, (double)((JArray)d.Value)[0]["value"]);
            r.Link.Push("number.unnamed_room_a", Number("number.unnamed_room_a", 5));
            r.Link.Push(Speaker, HaFx.S(Speaker, "playing", new { volume_level = 0.2 }));
            r.Link.Push("number.unnamed_room_a", Number("number.unnamed_room_a", 6));
            d = Assert.Single(await r.Take(1), x => x.Prop == "audio"); Assert.Equal(6, (double)((JArray)d.Value)[0]["value"]);   // the repeats sent nothing
            r.Link.Push("number.unnamed_room_a", HaFx.S("number.unnamed_room_a", "unavailable"));
            r.Link.Push("switch.unnamed_room_c", null);
            Assert.DoesNotContain("bass", r.Audio.Keys); Assert.DoesNotContain("night_sound", r.Audio.Keys);
        }

        [Fact]
        public async Task Going_offline_or_stopping_clears_the_settings_and_the_watches()
        {
            var r = Full(); await r.Take(6);
            r.Link.Push(Speaker, HaFx.S(Speaker, "unavailable"));
            Assert.Null(r.P.State.Audio); Assert.Empty((JArray)(await r.Take(1)).Single(x => x.Prop == "audio").Value);
            r.Link.Push(Speaker, HaFx.S(Speaker, "playing")); Assert.Equal(6, r.Audio.Count);
            r.Link.Drop();
            Assert.Null(r.P.State.Audio); Assert.Equal(new[] { Speaker }, r.Link.Watchers.Keys);
            r.P.Stop(); Assert.Empty(r.Link.Watchers);
        }

        [Fact]
        public async Task Setting_a_value_calls_the_service_of_the_right_entity()
        {
            var r = Full();
            await r.Set("night_sound", true); Check(r, "switch", "turn_on", "switch.unnamed_room_c", "{}");
            await r.Set("loudness", false); Check(r, "switch", "turn_off", "switch.unnamed_room_loudness", "{}");
            await r.Set("bass", -10); Check(r, "number", "set_value", "number.unnamed_room_a", "{\"value\":-10.0}");
            await r.Set("speech_enhancement", "high"); Check(r, "select", "select_option", "select.unnamed_room_speech", "{\"option\":\"high\"}");
            Assert.Empty(r.Msgs);
        }

        static void Check(Rig r, string domain, string service, string entity, string data)
        {
            var c = r.Link.Last;
            Assert.Equal(domain + "." + service + " " + entity, c["domain"] + "." + c["service"] + " " + c["target"]["entity_id"]);
            Assert.Equal(data, c["service_data"].ToString(Newtonsoft.Json.Formatting.None));
        }

        [Theory]
        [InlineData("bass", 10.5)] [InlineData("bass", -11)] [InlineData("bass", "3")] [InlineData("bass", true)] [InlineData("loudness", "on")] [InlineData("loudness", 1)]
        [InlineData("speech_enhancement", "max")] [InlineData("speech_enhancement", false)] [InlineData("balance", 0)] [InlineData("status_light", true)] [InlineData("nope", true)]
        public async Task Bad_keys_and_values_are_refused(string key, object value)
        {
            var r = Full(); await r.Set(key, value);
            Assert.Equal("error", (string)Assert.Single(r.Msgs)["type"]); Assert.Equal("r", (string)r.Msgs[0]["reqId"]); Assert.Empty(r.Link.Services);
        }

        [Fact]
        public async Task Over_the_real_link_settings_are_found_after_connect_and_follow_pushes()
        {
            FakeHaSocket sock = null; const string Bass = "number.unnamed_room_a";
            var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok", ReconnectMin = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(50) };
            o.SocketFactory = () => sock = new FakeHaSocket
            {
                Answer = t => t == "get_states" ? (JToken)new JArray(HaFx.S(Speaker, "idle"), Number(Bass, 1))
                    : t == "config/entity_registry/list" ? new JArray(Reg(Speaker, "dev1"), Reg(Bass, "dev1", "bass")) : JValue.CreateNull()
            };
            var link = new HaLink(o); var p = new HaMediaPlayer(new PlayerConfig { Id = "p", Name = "S", Kind = "ha", EntityId = Speaker }, link);
            var seen = new List<string>(); link.WatchPattern("*", (id, s) => { lock (seen) seen.Add(id); });
            Func<double?> bass = () => { var a = p.State.Audio; return a == null ? (double?)null : (double)a[0].Value; };
            link.Start(); p.Start();
            try
            {
                Assert.True(await HaTests.Until(() => bass() == 1));
                sock.Push(new JObject { ["type"] = "event", ["id"] = 1, ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = Bass, ["new_state"] = Number(Bass, 4) } } }.ToString());
                Assert.True(await HaTests.Until(() => bass() == 4));
                lock (seen) Assert.All(seen, id => Assert.StartsWith("media_player.", id));   // patterns still only match players and remotes
            }
            finally { p.Stop(); link.Stop(); }
        }

        [Fact]
        public async Task The_dispatcher_routes_player_audio_and_checks_its_shape()
        {
            var link = new FakeLink(); link.Answer = c => (string)c["type"] == "config/entity_registry/list" ? (JToken)new JArray(Reg(Speaker, "dev1"), Reg("switch.unnamed_room_c", "dev1", "loudness")) : JValue.CreateNull();
            using (var hook = PlayerHubHook.Create("[{\"id\":\"p\",\"kind\":\"ha\",\"entityId\":\"" + Speaker + "\"}]", null, null, haLink: link))
            {
                hook.Hub.Start(); link.Push(Speaker, HaFx.S(Speaker, "idle")); link.Push("switch.unnamed_room_c", HaFx.S("switch.unnamed_room_c", "off"));
                var d = new CommandDispatcher(new FakeHome(), hook);
                Assert.True((await d.DispatchAsync("{\"cmd\":\"player.audio\",\"player\":\"p\",\"key\":\"loudness\",\"value\":true}")).Ok);
                Assert.Equal("turn_on", (string)link.Last["service"]);
                foreach (var bad in new[] { "\"key\":\"loudness\",\"value\":true", "\"player\":\"p\",\"value\":true", "\"player\":\"p\",\"key\":\"loudness\"", "\"player\":\"p\",\"key\":\"loudness\",\"value\":{}" })
                    Assert.False((await d.DispatchAsync("{\"cmd\":\"player.audio\"," + bad + "}")).Ok);
                Assert.Single(link.Services);
            }
        }
    }
}
