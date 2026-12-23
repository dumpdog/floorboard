using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    public partial class HaTests
    {
        static JArray FanStates() { return new JArray(
            HaFx.S("fan.den", "on", new { friendly_name = "Den Fan", supported_features = 49, percentage = 66.666667, percentage_step = 33.333333333 }),
            HaFx.S("fan.loft", "on", new { friendly_name = "Loft Fan", supported_features = 63, percentage = 40, percentage_step = 1, preset_modes = new[] { "auto", "sleep" }, preset_mode = "sleep", oscillating = true, direction = "reverse" }),
            HaFx.S("fan.gone", "unavailable", new { friendly_name = "Gone Fan" }),
            // same friendly name as the fan's light, but on another device and earlier by entity id
            HaFx.S("light.aaa_other", "off", new { friendly_name = "Den Fan" }),
            HaFx.S("light.den_fan_light", "on", new { friendly_name = "Den Fan", supported_color_modes = new[] { "onoff" } }),
            HaFx.S("light.dim", "off", new { friendly_name = "Dim", supported_color_modes = new[] { "brightness" } }),
            HaFx.S("light.plain", "off", new { friendly_name = "Plain" }),
            HaFx.S("switch.office_light", "on", new { friendly_name = "Office Light" })); }

        static JToken FanAnswer(string type)
        {
            switch (type)
            {
                case "get_states": return FanStates();
                case "config/area_registry/list": return HaFx.Areas();
                case "config/device_registry/list": return JArray.Parse("[{\"id\":\"dev_fan\",\"area_id\":\"kitchen\"},{\"id\":\"dev_other\",\"area_id\":\"kitchen\"}]");
                case "config/entity_registry/list": return JArray.Parse("[{\"entity_id\":\"fan.den\",\"device_id\":\"dev_fan\"},{\"entity_id\":\"light.den_fan_light\",\"device_id\":\"dev_fan\"},{\"entity_id\":\"light.aaa_other\",\"device_id\":\"dev_other\"}]");
            }
            return HaFx.Answer(type);
        }

        static void PushState(Rig r, string eid, JToken state)
        { r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = eid, ["new_state"] = state } } }.ToString()); }

        [Fact]
        public async Task FansAreMapped()
        {
            using (var r = await Rig.Start(null, FanAnswer))
            {
                var den = r.Ha.Model.GetFan(r.Id("ent:fan.den"));
                Assert.Equal("Den Fan", den.Name); Assert.Equal(r.Id("area:kitchen"), den.RoomId);
                Assert.True(den.On); Assert.True(den.Online); Assert.True(den.CanSpeed);
                Assert.Equal(67, den.Percentage); Assert.Equal(33.333, den.PercentageStep);
                Assert.Equal("", den.PresetMode); Assert.Empty(den.PresetModes); Assert.Null(den.Oscillating); Assert.Null(den.Direction);
                Assert.Equal(r.Id("ent:light.den_fan_light"), den.LightId);

                var loft = r.Ha.Model.GetFan(r.Id("ent:fan.loft"));
                Assert.Equal(40, loft.Percentage); Assert.Equal(1.0, loft.PercentageStep);
                Assert.Equal(new[] { "auto", "sleep" }, loft.PresetModes); Assert.Equal("sleep", loft.PresetMode);
                Assert.True(loft.Oscillating); Assert.Equal("reverse", loft.Direction); Assert.Null(loft.LightId);

                var gone = r.Ha.Model.GetFan(r.Id("ent:fan.gone"));
                Assert.False(gone.Online); Assert.False(gone.On); Assert.False(gone.CanSpeed); Assert.Equal(0, gone.Percentage); Assert.Equal(1.0, gone.PercentageStep);
                Assert.Equal(3, r.Ha.Model.Fans.Count);
            }
        }

        [Fact]
        public async Task OnOffLightsAreNotDimmableAndGetNoBrightness()
        {
            using (var r = await Rig.Start(null, FanAnswer))
            {
                Func<string, bool> dim = e => r.Ha.Model.GetLight(r.Id("ent:" + e)).Dimmable;
                Assert.False(dim("light.den_fan_light")); Assert.False(dim("switch.office_light")); Assert.True(dim("light.dim")); Assert.True(dim("light.plain"));

                var on = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + r.Id("ent:light.den_fan_light") + ",\"level\":0.4}");
                Assert.Equal("turn_on", (string)on["service"]); Assert.Empty((JObject)on["service_data"]);
                var off = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + r.Id("ent:light.den_fan_light") + ",\"level\":0}");
                Assert.Equal("turn_off", (string)off["service"]);
                var d = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + r.Id("ent:light.dim") + ",\"level\":0.4}");
                Assert.Equal(40, (int)d["service_data"]["brightness_pct"]);
            }
        }

        [Fact]
        public async Task FanLightIdFollowsTheLightComingAndGoing()
        {
            using (var r = await Rig.Start(null, FanAnswer))
            {
                int fan = r.Id("ent:fan.den"), light = r.Id("ent:light.den_fan_light");
                PushState(r, "light.den_fan_light", JValue.CreateNull());
                Assert.True(await Until(() => r.Ha.Model.GetFan(fan).LightId == null));
                PushState(r, "light.den_fan_light", HaFx.S("light.den_fan_light", "off", new { friendly_name = "Den Fan" }, "2026-12-07T01:00:09+00:00"));
                Assert.True(await Until(() => r.Ha.Model.GetFan(fan).LightId == light));
                PushState(r, "fan.den", JValue.CreateNull());
                Assert.True(await Until(() => r.Ha.Model.GetFan(fan) == null));
            }
        }

        [Fact]
        public async Task FanCommandsCallServices()
        {
            using (var r = await Rig.Start(null, FanAnswer))
            {
                int den = r.Id("ent:fan.den"), loft = r.Id("ent:fan.loft");
                Func<JObject, string, string, bool> call = (c, service, eid) => (string)c["domain"] == "fan" && (string)c["service"] == service && (string)c["target"]["entity_id"] == eid;
                Assert.True(call(await r.Cmd("{\"cmd\":\"fan.power\",\"id\":" + den + ",\"on\":true}"), "turn_on", "fan.den"));
                Assert.True(call(await r.Cmd("{\"cmd\":\"fan.power\",\"id\":" + den + ",\"on\":false}"), "turn_off", "fan.den"));
                var sp = await r.Cmd("{\"cmd\":\"fan.speed\",\"id\":" + den + ",\"percentage\":66.6}");
                Assert.True(call(sp, "set_percentage", "fan.den")); Assert.Equal(67, (int)sp["service_data"]["percentage"]);
                Assert.True(call(await r.Cmd("{\"cmd\":\"fan.speed\",\"id\":" + den + ",\"percentage\":0}"), "turn_off", "fan.den"));
                var pr = await r.Cmd("{\"cmd\":\"fan.preset\",\"id\":" + loft + ",\"presetMode\":\"auto\"}");
                Assert.True(call(pr, "set_preset_mode", "fan.loft")); Assert.Equal("auto", (string)pr["service_data"]["preset_mode"]);
                var os = await r.Cmd("{\"cmd\":\"fan.oscillate\",\"id\":" + loft + ",\"oscillating\":false}");
                Assert.True(call(os, "oscillate", "fan.loft")); Assert.False((bool)os["service_data"]["oscillating"]);
                var dr = await r.Cmd("{\"cmd\":\"fan.direction\",\"id\":" + loft + ",\"direction\":\"forward\"}");
                Assert.True(call(dr, "set_direction", "fan.loft")); Assert.Equal("forward", (string)dr["service_data"]["direction"]);
            }
        }

        [Fact]
        public async Task FanCommandsAreValidated()
        {
            using (var r = await Rig.Start(null, FanAnswer))
            {
                int den = r.Id("ent:fan.den"), loft = r.Id("ent:fan.loft"), gone = r.Id("ent:fan.gone");
                Func<string, string, Task> bad = async (json, part) => { var res = await r.D.DispatchAsync(json); Assert.False(res.Ok, json); Assert.Contains(part, res.Error); };
                await bad("{\"cmd\":\"fan.power\",\"id\":1,\"on\":true}", "unknown fan");
                await bad("{\"cmd\":\"fan.power\",\"id\":" + den + "}", "on");
                await bad("{\"cmd\":\"fan.speed\",\"id\":" + den + ",\"percentage\":101}", "percentage");
                await bad("{\"cmd\":\"fan.speed\",\"id\":" + gone + ",\"percentage\":50}", "no speed control");
                await bad("{\"cmd\":\"fan.preset\",\"id\":" + loft + ",\"presetMode\":\"turbo\"}", "preset");
                await bad("{\"cmd\":\"fan.oscillate\",\"id\":" + den + ",\"oscillating\":true}", "oscillate");
                await bad("{\"cmd\":\"fan.oscillate\",\"id\":" + loft + "}", "oscillating");
                await bad("{\"cmd\":\"fan.direction\",\"id\":" + den + ",\"direction\":\"forward\"}", "direction");
                await bad("{\"cmd\":\"fan.direction\",\"id\":" + loft + ",\"direction\":\"sideways\"}", "forward or reverse");
                Assert.Empty(r.Sock.Calls);
            }
        }

        [Fact]
        public async Task FanCommandsNeedASourceWithFans()
        {
            var res = await new CommandDispatcher(new FakeHome()).DispatchAsync("{\"cmd\":\"fan.power\",\"id\":1,\"on\":true}");
            Assert.False(res.Ok); Assert.Contains("no fans", res.Error);
        }

        [Fact]
        public async Task FansAndDimmableGoOnTheWire()
        {
            using (var r = await Rig.Start(null, FanAnswer))
            {
                var snap = JObject.Parse(Wire.Snapshot(r.Ha.Model));
                var den = (JObject)snap["fans"].Single(x => (int)x["id"] == r.Id("ent:fan.den"));
                Assert.Equal(new[] { "id", "name", "roomId", "on", "percentage", "percentageStep", "canSpeed", "presetMode", "presetModes", "oscillating", "direction", "lightId", "online" }, den.Properties().Select(p => p.Name));
                Assert.Equal(JTokenType.Null, den["oscillating"].Type); Assert.Equal(JTokenType.Null, den["direction"].Type); Assert.Equal(JTokenType.Array, den["presetModes"].Type);
                Assert.False((bool)snap["lights"].Single(x => (int)x["id"] == r.Id("ent:light.den_fan_light"))["dimmable"]);
                Assert.Empty((JArray)JObject.Parse(Wire.Snapshot(new HomeModel()))["fans"]);
                Assert.Equal(3, JArray.Parse(Wire.Dump("fans", r.Ha.Model)).Count);

                var delta = JObject.Parse(Wire.DeltaJson(5, new[] { new Delta { Kind = "fan", Id = 7, Prop = "percentage", Value = 33 }, new Delta { Kind = "light", Id = 8, Prop = "dimmable", Value = false } }));
                Assert.Equal("fan", (string)delta["changes"][0]["k"]); Assert.Equal(33, (int)delta["changes"][0]["value"]);
                Assert.Equal("dimmable", (string)delta["changes"][1]["prop"]); Assert.False((bool)delta["changes"][1]["value"]);
            }
        }

        [Fact]
        public void FloorplanAcceptsFanDevicesWithALight()
        {
            Func<string, string> plan = extra => "{\"version\":1,\"floors\":[{\"id\":\"g\",\"svg\":\"floorplans/g.svg\"}],\"devices\":[{\"kind\":\"fan\",\"name\":\"Den Fan\",\"x\":1,\"y\":2" + extra + "}]}";
            Assert.Null(FloorplanStore.ValidateJson(plan("")));
            Assert.Null(FloorplanStore.ValidateJson(plan(",\"light\":\"Den Fan Light\"")));
            Assert.Null(FloorplanStore.ValidateJson(plan(",\"light\":null")));
            foreach (var bad in new[] { "5", "\"a\\nb\"", "\"" + new string('x', 121) + "\"" })
                Assert.Contains(".light", FloorplanStore.ValidateJson(plan(",\"light\":" + bad)));
        }
    }
}
