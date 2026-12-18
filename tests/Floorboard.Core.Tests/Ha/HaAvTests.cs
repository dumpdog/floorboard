using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    /// <summary>MediaRoom capabilities, relative volume and player links (STATE-BUS 1.14).</summary>
    public partial class HaTests
    {
        const int Speaker = 4 | 8 | 1024 | 524288, Tv = 128 | 256 | 1024;

        static JToken AvAnswer(string type)
        {
            switch (type)
            {
                case "get_states":
                    return new JArray(
                        HaFx.S("media_player.speaker", "playing", new { friendly_name = "Speaker", device_class = "speaker", volume_level = 0.3, supported_features = Speaker }),
                        HaFx.S("media_player.tv", "on", new { friendly_name = "Television", device_class = "tv", supported_features = Tv }),
                        HaFx.S("media_player.cast", "idle", new { friendly_name = "Cast", supported_features = 0 }));
                case "config/area_registry/list": return JArray.Parse("[{\"area_id\":\"den\",\"name\":\"Den\"}]");
                case "config/device_registry/list": return new JArray();
                case "config/entity_registry/list":
                    return new JArray(new[] { "speaker", "tv", "cast" }.Select(n => new JObject { ["entity_id"] = "media_player." + n, ["area_id"] = "den" }));
            }
            return JValue.CreateNull();
        }

        static MediaRoom Av(Rig r, string name) { return r.Ha.Model.Media.First(m => m.Name == name); }
        static JObject Snap(Rig r, string name) { return (JObject)JObject.Parse(Wire.Snapshot(r.Ha.Model))["media"].First(m => (string)m["name"] == name); }

        [Fact]
        public async Task MediaCapabilitiesAndRelativeVolumeControl()
        {
            using (var r = await Rig.Start(answer: AvAnswer))
            {
                var sp = Av(r, "Speaker"); var tv = Av(r, "Television"); var cast = Av(r, "Cast");
                Assert.Equal("speaker", sp.DeviceClass); Assert.False(sp.CanPower); Assert.True(sp.CanGroup); Assert.True(sp.CanVolume); Assert.True(sp.CanVolumeStep);
                Assert.Equal("tv", tv.DeviceClass); Assert.True(tv.CanPower); Assert.False(tv.CanGroup); Assert.False(tv.CanVolume); Assert.True(tv.CanVolumeStep);
                Assert.Equal("", cast.DeviceClass); Assert.False(cast.CanPower); Assert.False(cast.CanVolumeStep);

                Assert.Equal("discrete", (string)Snap(r, "Speaker")["volumeControl"]);
                var t = Snap(r, "Television");
                Assert.Equal("relative", (string)t["volumeControl"]); Assert.False((bool)t["canVolume"]); Assert.True((bool)t["canVolumeStep"]);
                Assert.True((bool)t["canPower"]); Assert.False((bool)t["canGroup"]); Assert.Equal("tv", (string)t["deviceClass"]); Assert.Equal("", (string)t["playerId"]);
                Assert.Equal("none", (string)Snap(r, "Cast")["volumeControl"]);

                // a capability change alone re-sends volumeControl
                var clone = tv.Clone(); clone.CanVolumeStep = false;
                var delta = r.Ha.Model.Upsert(clone);
                Assert.Contains("volumeControl", Wire.DeltaJson(r.Ha.Model.Seq, delta));
            }
        }

        [Fact]
        public async Task VolumeStepCallsVolumeUpAndDownAndRejectsBadRequests()
        {
            using (var r = await Rig.Start(answer: AvAnswer))
            {
                int tv = Av(r, "Television").Id;
                var c = await r.Cmd("{\"cmd\":\"media.volumeStep\",\"id\":" + tv + ",\"dir\":\"up\"}");
                Assert.Equal("volume_up", (string)c["service"]); Assert.Equal("media_player.tv", (string)c["target"]["entity_id"]);
                c = await r.Cmd("{\"cmd\":\"media.volumeStep\",\"id\":" + tv + ",\"dir\":\"down\"}");
                Assert.Equal("volume_down", (string)c["service"]);

                Assert.False((await r.D.DispatchAsync("{\"cmd\":\"media.volumeStep\",\"id\":" + tv + ",\"dir\":\"left\"}")).Ok);
                Assert.False((await r.D.DispatchAsync("{\"cmd\":\"media.volumeStep\",\"id\":" + Av(r, "Cast").Id + ",\"dir\":\"up\"}")).Ok);
                Assert.Equal(2, r.Sock.Calls.Count);

                var plain = new FakeHome(); plain.Model.Upsert(new MediaRoom { Id = 7, CanVolumeStep = true });
                var res = await new Floorboard.Core.Bus.CommandDispatcher(plain).DispatchAsync("{\"cmd\":\"media.volumeStep\",\"id\":7,\"dir\":\"up\"}");
                Assert.False(res.Ok); Assert.Empty(plain.Writes);
            }
        }

        [Fact]
        public async Task LinkPlayersSetsPlayerIdAndSurvivesUpdatesAndRebuilds()
        {
            using (var r = await Rig.Start(answer: AvAnswer))
            {
                string last = null; r.Ha.Model.Changed += (seq, d) => last = Wire.DeltaJson(seq, d);
                r.Ha.LinkPlayers(new System.Collections.Generic.Dictionary<string, string> { { "Media_Player.Speaker", "sonos-den" } });
                Assert.Equal("sonos-den", Av(r, "Speaker").PlayerId); Assert.Null(Av(r, "Television").PlayerId);
                Assert.Contains("\"playerId\"", last); Assert.Equal("sonos-den", (string)Snap(r, "Speaker")["playerId"]);

                r.Sock.Push(new JObject
                {
                    ["type"] = "event", ["id"] = 1,
                    ["event"] = new JObject
                    {
                        ["event_type"] = "state_changed",
                        ["data"] = new JObject { ["entity_id"] = "media_player.speaker", ["new_state"] = HaFx.S("media_player.speaker", "paused", new { friendly_name = "Speaker", volume_level = 0.6, supported_features = Speaker }, "2026-12-07T02:00:00+00:00") }
                    }
                }.ToString());
                Assert.True(await Until(() => Av(r, "Speaker").Volume == 0.6));
                Assert.Equal("sonos-den", Av(r, "Speaker").PlayerId);

                r.Ha.Apply((JArray)AvAnswer("get_states"), (JArray)AvAnswer("config/area_registry/list"), new JArray(), (JArray)AvAnswer("config/entity_registry/list"), null);
                Assert.Equal("sonos-den", Av(r, "Speaker").PlayerId);

                r.Ha.LinkPlayers(new System.Collections.Generic.Dictionary<string, string>());
                Assert.Equal("", (string)Snap(r, "Speaker")["playerId"]);
            }
        }

        [Fact]
        public void HiddenMediaEntitiesAreNotMediaRoomsBeforeOrAfterTheLoad()
        {
            var ha = HaSource.Create(new HaOptions());
            ha.Apply((JArray)AvAnswer("get_states"), (JArray)AvAnswer("config/area_registry/list"), new JArray(), (JArray)AvAnswer("config/entity_registry/list"), null);
            Assert.Contains(ha.Model.Media, m => m.Name == "Speaker");
            ha.HideMediaEntities(new[] { "Media_Player.Speaker" });   // a line-in source (turntable on a Port) is not a media device
            Assert.DoesNotContain(ha.Model.Media, m => m.Name == "Speaker"); Assert.Contains(ha.Model.Media, m => m.Name == "Television");
            ha.Apply((JArray)AvAnswer("get_states"), (JArray)AvAnswer("config/area_registry/list"), new JArray(), (JArray)AvAnswer("config/entity_registry/list"), null);
            Assert.DoesNotContain(ha.Model.Media, m => m.Name == "Speaker");
            ha.HideMediaEntities(new string[0]);
            Assert.Contains(ha.Model.Media, m => m.Name == "Speaker");
        }

        [Fact]
        public void LinkPlayersBeforeTheFirstLoadAppliesOnLoad()
        {
            var ha = HaSource.Create(new HaOptions());
            ha.LinkPlayers(new System.Collections.Generic.Dictionary<string, string> { { "media_player.speaker", "sonos-den" } });
            ha.Apply((JArray)AvAnswer("get_states"), (JArray)AvAnswer("config/area_registry/list"), new JArray(), (JArray)AvAnswer("config/entity_registry/list"), null);
            Assert.Equal("sonos-den", ha.Model.Media.First(m => m.Name == "Speaker").PlayerId);
        }
    }
}
