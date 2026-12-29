using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    /// <summary>Detections and names of cameras (STATE-BUS v1.26). All entities are invented.</summary>
    public partial class HaTests
    {
        const string DetT0 = "2026-12-07T01:00:00+00:00", DetT1 = "2026-12-07T01:05:00+00:00";

        static JObject Reg(string eid, string dev, string key = null, string area = null, string category = null, string name = null)
        { return JObject.Parse(new JObject { ["entity_id"] = eid, ["device_id"] = dev, ["translation_key"] = key, ["area_id"] = area, ["entity_category"] = category, ["name"] = name }.ToString()); }   // parsed, so nulls are JSON nulls

        static JToken DetAnswer(string type)
        {
            switch (type)
            {
                case "get_states": return new JArray(
                    HaFx.S("camera.test_yard", "idle", new { friendly_name = "Test Yard" }), HaFx.S("camera.test_gate", "idle", new { friendly_name = "Test Gate" }),
                    HaFx.S("binary_sensor.test_yard_a", "on"), HaFx.S("binary_sensor.test_yard_b", "off"),
                    HaFx.S("binary_sensor.test_yard_c", "off", new { device_class = "motion" }),
                    HaFx.S("binary_sensor.test_yard_animal_detected", "off"), HaFx.S("binary_sensor.test_yard_package", "unavailable"),
                    HaFx.S("binary_sensor.test_yard_is_dark", "on"), HaFx.S("binary_sensor.test_yard_doorbell", "on", new { device_class = "occupancy" }), HaFx.S("binary_sensor.test_yard_privacy_mode", "on"),
                    HaFx.S("binary_sensor.test_other_person", "on"));
                case "config/device_registry/list": return JArray.Parse("[{\"id\":\"dev_yard\",\"area_id\":\"kitchen\"},{\"id\":\"dev_gate\",\"area_id\":\"living_room\"},{\"id\":\"dev_other\",\"area_id\":\"kitchen\"}]");
                case "config/entity_registry/list": return new JArray(
                    Reg("camera.test_yard", "dev_yard"), Reg("camera.test_gate", "dev_gate"),
                    Reg("binary_sensor.test_yard_a", "dev_yard", "person_detected"), Reg("binary_sensor.test_yard_b", "dev_yard", "smart_vehicle"), Reg("binary_sensor.test_yard_c", "dev_yard"),
                    Reg("binary_sensor.test_yard_animal_detected", "dev_yard"), Reg("binary_sensor.test_yard_package", "dev_yard"),
                    Reg("binary_sensor.test_yard_is_dark", "dev_yard", "is_dark"), Reg("binary_sensor.test_yard_doorbell", "dev_yard", "doorbell"), Reg("binary_sensor.test_yard_privacy_mode", "dev_yard"),
                    Reg("binary_sensor.test_other_person", "dev_other", "person_detected"));
            }
            return HaFx.Answer(type);
        }

        static Camera CameraOf(HaSource ha, string eid) { return ha.Model.Cameras.Single(c => c.Id == HaIds.Hash("ent:" + eid)); }
        static string Dets(Camera c) { return string.Join(",", c.Detections.Select(d => d.Type + (d.On ? "+" : "-"))); }

        [Fact]
        public async Task DetectionsComeFromTheCamerasDevice()
        {
            using (var r = await Rig.Start(null, DetAnswer))
            {
                var c = CameraOf(r.Ha, "camera.test_yard");
                Assert.Equal("person+,vehicle-,animal-,package-,motion-", Dets(c));   // key, key, suffix, suffix, device class; nothing for is_dark, doorbell and privacy
                long t0 = DateTimeOffset.Parse(DetT0).ToUnixTimeMilliseconds();
                Assert.Equal(new[] { t0, t0, t0, 0L, t0 }, c.Detections.Select(d => d.Changed).ToArray());   // an offline sensor has no useful time
                Assert.Empty(CameraOf(r.Ha, "camera.test_gate").Detections);
                var wire = (JObject)((JArray)JObject.Parse(Wire.Snapshot(r.Ha.Model))["cameras"]).Single(x => (string)x["name"] == "Test Yard");
                Assert.Equal("person", (string)wire["detections"][0]["type"]); Assert.True((bool)wire["detections"][0]["on"]); Assert.Equal(t0, (long)wire["detections"][0]["changed"]);
            }
        }

        [Fact]
        public async Task DetectionsAreLive()
        {
            using (var r = await Rig.Start(null, DetAnswer))
            {
                var deltas = new List<Delta>(); r.Ha.Model.Changed += (s, d) => { lock (deltas) deltas.AddRange(d); };
                PushState(r, "binary_sensor.test_yard_is_dark", HaFx.S("binary_sensor.test_yard_is_dark", "off", null, DetT1));
                var same = HaFx.S("binary_sensor.test_yard_b", "off", new { battery = 5 }, DetT1); same["last_changed"] = DetT0;   // only an attribute changed
                PushState(r, "binary_sensor.test_yard_b", same);
                PushState(r, "binary_sensor.test_yard_b", HaFx.S("binary_sensor.test_yard_b", "on", null, DetT1));   // has no device class, so it is not a sensor of its own
                Assert.True(await Until(() => Dets(CameraOf(r.Ha, "camera.test_yard")).Contains("vehicle+")));
                lock (deltas) { var d = Assert.Single(deltas); Assert.Equal("camera", d.Kind); Assert.Equal("detections", d.Prop); Assert.Equal(r.Id("ent:camera.test_yard"), d.Id); }
                PushState(r, "binary_sensor.test_yard_b", JValue.CreateNull());
                Assert.True(await Until(() => Dets(CameraOf(r.Ha, "camera.test_yard")) == "person+,animal-,package-,motion-"));
            }
        }

        static HaSource Cams(JArray states, JArray reg, Action<HaOptions> cfg = null)
        {
            var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok" }; if (cfg != null) cfg(o);
            var ha = HaSource.Create(o); ha.Apply(states, HaFx.Areas(), new JArray(), reg, null); return ha;
        }

        [Fact]
        public void UnusableSensorsAreSkippedAndDoublesMerge()
        {
            var disabled = Reg("binary_sensor.t_vehicle", "d"); disabled["disabled_by"] = "user"; var hidden = Reg("binary_sensor.t_animal", "d"); hidden["hidden_by"] = "user";
            var ha = Cams(new JArray(HaFx.S("camera.t", "idle"), HaFx.S("binary_sensor.t_vehicle", "on"), HaFx.S("binary_sensor.t_animal", "on"), HaFx.S("binary_sensor.t_package", "on"), HaFx.S("binary_sensor.x_motion", "on"),
                    HaFx.S("binary_sensor.t_left_person", "on", null, DetT0), HaFx.S("binary_sensor.t_right_person", "off", null, DetT1)),
                new JArray(Reg("camera.t", "d"), disabled, hidden, Reg("binary_sensor.t_package", "d", category: "diagnostic"), Reg("binary_sensor.x_motion", "d"), Reg("binary_sensor.t_left_person", "d"), Reg("binary_sensor.t_right_person", "d")),
                o => o.Exclude = new List<string> { "binary_sensor.x_*" });
            var p = Assert.Single(ha.Model.Cameras.Single().Detections);
            Assert.Equal("person", p.Type); Assert.True(p.On); Assert.Equal(DateTimeOffset.Parse(DetT0).ToUnixTimeMilliseconds(), p.Changed);   // two lenses: the active one counts
        }

        static string[] CamNames(HaSource ha) { return ha.Model.Cameras.Select(c => c.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray(); }

        [Fact]
        public void StreamsOfOneCameraAreToldApart()
        {
            var ha = Cams(new JArray(HaFx.S("camera.t_a", "idle", new { friendly_name = "Test Cam High resolution channel" }), HaFx.S("camera.t_b", "idle", new { friendly_name = "Test Cam Medium resolution channel" }),
                    HaFx.S("camera.t_c", "idle", new { friendly_name = "Test Cam Package camera" }), HaFx.S("camera.solo", "idle", new { friendly_name = "Solo Cam High resolution channel" })),
                new JArray(Reg("camera.t_a", "d", area: "kitchen"), Reg("camera.t_b", "d", area: "kitchen"), Reg("camera.t_c", "d", area: "living_room"), Reg("camera.solo", "d2", area: "kitchen")));
            Assert.Equal(new[] { "Solo Cam", "Test Cam (High)", "Test Cam (Medium)", "Test Cam (Package)" }, CamNames(ha));
        }

        [Theory]
        [InlineData("camera.t_high", "camera.t_low", "Cam (High)", "Cam (Low)")]                              // from the entity id
        [InlineData("camera.t", "camera.t_wide_lens", "Cam", "Cam (Wide Lens)")]                              // the differing part of the id
        [InlineData("camera.t_high_resolution_channel", "camera.t_high_resolution_channel_2", "Cam", "Cam (2)")]
        public void IdenticalNamesUseTheEntityId(string a, string b, string nameA, string nameB)
        {
            var ha = Cams(new JArray(HaFx.S(a, "idle", new { friendly_name = "Cam" }), HaFx.S(b, "idle", new { friendly_name = "Cam" })), new JArray(Reg(a, "d"), Reg(b, "d")));
            Assert.Equal(nameA, CameraOf(ha, a).Name); Assert.Equal(nameB, CameraOf(ha, b).Name);
        }

        [Fact]
        public void SameNameInAnotherRoomOrHiddenNeedsNoQualifier()
        {
            var states = new JArray(HaFx.S("camera.t_high", "idle", new { friendly_name = "Cam" }), HaFx.S("camera.t_low", "idle", new { friendly_name = "Cam" }));
            Assert.Equal(new[] { "Cam", "Cam" }, CamNames(Cams(states, new JArray(Reg("camera.t_high", "d1", area: "kitchen"), Reg("camera.t_low", "d2", area: "living_room")))));
            Assert.Equal(new[] { "Cam (High)", "Cam (Low)" }, CamNames(Cams(states, new JArray(Reg("camera.t_high", "d1", area: "kitchen"), Reg("camera.t_low", "d2", area: "kitchen")))));
            Assert.Equal(new[] { "Cam" }, CamNames(Cams(states, new JArray(Reg("camera.t_high", "d"), Reg("camera.t_low", "d")), o => o.Exclude = new List<string> { "*_low" })));
        }

        [Fact]
        public async Task QualifierGoesWhenTheOtherStreamGoes()
        {
            Func<string, JToken> answer = t => t == "get_states" ? new JArray(HaFx.S("camera.t_high", "idle", new { friendly_name = "Cam" }), HaFx.S("camera.t_low", "idle", new { friendly_name = "Cam" }))
                : t == "config/entity_registry/list" ? new JArray(Reg("camera.t_high", "d"), Reg("camera.t_low", "d")) : HaFx.Answer(t);
            using (var r = await Rig.Start(null, answer))
            {
                Assert.Equal(new[] { "Cam (High)", "Cam (Low)" }, CamNames(r.Ha));
                PushState(r, "camera.t_low", JValue.CreateNull());
                Assert.True(await Until(() => CamNames(r.Ha).SequenceEqual(new[] { "Cam" })));
                PushState(r, "camera.t_low", HaFx.S("camera.t_low", "idle", new { friendly_name = "Cam" }));
                Assert.True(await Until(() => CamNames(r.Ha).SequenceEqual(new[] { "Cam (High)", "Cam (Low)" })));
            }
        }
    }
}
