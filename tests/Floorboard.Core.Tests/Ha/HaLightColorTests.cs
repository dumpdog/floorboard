using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    /// <summary>Light colour temperature, HS colour and effects (STATE-BUS v1.23). All entities are invented.</summary>
    public partial class HaTests
    {
        static JArray ColorStates() { return new JArray(
            HaFx.S("light.test_color", "on", new { friendly_name = "Test Color", brightness = 200, supported_color_modes = new[] { "color_temp", "hs" }, min_color_temp_kelvin = 2200, max_color_temp_kelvin = 6000,
                color_temp_kelvin = 2700, hs_color = new[] { 28.0, 65.0 }, effect_list = new[] { "Rainbow", "Candle" }, effect = "Rainbow" }),
            HaFx.S("light.test_white", "on", new { friendly_name = "Test White", supported_color_modes = new[] { "color_temp" } }),
            HaFx.S("light.test_rgb", "on", new { friendly_name = "Test RGB", supported_color_modes = new[] { "rgb" } }),
            HaFx.S("light.test_dim", "on", new { friendly_name = "Test Dim", supported_color_modes = new[] { "brightness" } }),
            HaFx.S("switch.test_light", "on", new { friendly_name = "Test Light", supported_color_modes = new[] { "color_temp", "hs" }, effect_list = new[] { "Rainbow" } })); }

        static JToken ColorAnswer(string type)
        {
            if (type == "get_states") return ColorStates();
            return type == "config/entity_registry/list" ? new JArray() : HaFx.Answer(type);
        }

        static Light OneLight(string state, object attrs, string eid = "light.test_one")
        {
            var ha = HaSource.Create(new HaOptions { Url = "http://ha.local:8123", Token = "tok" });
            ha.Apply(new JArray(HaFx.S(eid, state, attrs)), new JArray(), new JArray(), new JArray(), new JObject());
            return ha.Model.Lights.Single();
        }

        static string ColorCmd(int id, string rest) { return "{\"cmd\":\"light.color\",\"id\":" + id + rest + "}"; }

        [Theory]
        [InlineData("color_temp", "ct")] [InlineData("hs", "hs")] [InlineData("rgb", "hs")] [InlineData("rgbw", "hs")] [InlineData("rgbww", "hs")] [InlineData("xy", "hs")]
        [InlineData("xy,color_temp", "ct,hs")] [InlineData("hs,rgb,color_temp", "ct,hs")] [InlineData("brightness", "")] [InlineData("onoff", "")] [InlineData("white", "")] [InlineData("", "")]
        public void ColorModesAreMapped(string ha, string want)
        {
            var l = OneLight("on", new { supported_color_modes = ha.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries) });
            Assert.Equal(want, string.Join(",", l.ColorModes));
            Assert.Equal(want.Contains("ct"), l.KelvinMin.HasValue); Assert.Equal(want.Contains("ct"), l.KelvinMax.HasValue);
        }

        [Fact]
        public void LightWithoutColorAttributesHasNone()
        {
            var l = OneLight("on", new { });
            Assert.Empty(l.ColorModes); Assert.Empty(l.Effects); Assert.Equal("", l.Effect); Assert.Null(l.Kelvin); Assert.Null(l.KelvinMin); Assert.Null(l.KelvinMax); Assert.Null(l.Hs);
        }

        [Theory]
        [InlineData(2202.4, 6493.6, 2202, 6494)] [InlineData(null, null, 2000, 6500)] [InlineData(2700.0, null, 2700, 6500)]
        [InlineData(5000.0, 3000.0, 2000, 6500)] [InlineData(4000.0, 4000.0, 2000, 6500)] [InlineData(0.0, 5000.0, 2000, 5000)]
        public void KelvinBounds(double? min, double? max, int wantMin, int wantMax)
        {
            var l = OneLight("on", new { supported_color_modes = new[] { "color_temp" }, min_color_temp_kelvin = min, max_color_temp_kelvin = max });
            Assert.Equal(wantMin, l.KelvinMin); Assert.Equal(wantMax, l.KelvinMax);
        }

        [Fact]
        public void ActiveColorIsRoundedAndClamped()
        {
            var l = OneLight("on", new { supported_color_modes = new[] { "color_temp", "xy" }, color_temp_kelvin = 2702.6, hs_color = new[] { 365.0, 45.678 }, effect_list = new object[] { "Rainbow", "", null, " ", "Candle", "Rainbow" }, effect = " Candle " });
            Assert.Equal(2703, l.Kelvin); Assert.Equal(new[] { 360.0, 45.7 }, l.Hs); Assert.Equal(new[] { "Rainbow", "Candle" }, l.Effects); Assert.Equal("Candle", l.Effect);
            Assert.Null(OneLight("on", new { hs_color = new[] { 10.0 } }).Hs); Assert.Null(OneLight("on", new { hs_color = new object[] { "red", 5 } }).Hs);
            Assert.Null(OneLight("on", new { color_temp_kelvin = (object)null }).Kelvin); Assert.Equal("", OneLight("on", new { effect = (object)null }).Effect);
        }

        [Theory]
        [InlineData("off")] [InlineData("unavailable")]
        public void LightThatIsNotOnHasNoActiveColor(string state)
        {
            var l = OneLight(state, new { supported_color_modes = new[] { "color_temp", "hs" }, color_temp_kelvin = 2700, hs_color = new[] { 28.0, 65.0 }, effect_list = new[] { "Rainbow" }, effect = "Rainbow" });
            Assert.Null(l.Kelvin); Assert.Null(l.Hs); Assert.Equal("", l.Effect);
            Assert.Equal(new[] { "ct", "hs" }, l.ColorModes); Assert.Equal(new[] { "Rainbow" }, l.Effects); Assert.Equal(2000, l.KelvinMin);
        }

        [Fact]
        public async Task SwitchAsLightHasNoColor()
        {
            var l = OneLight("on", new { friendly_name = "Test Light", supported_color_modes = new[] { "color_temp", "hs" }, effect_list = new[] { "Rainbow" } }, "switch.test_light");
            Assert.Empty(l.ColorModes); Assert.Empty(l.Effects); Assert.Null(l.KelvinMin);
            using (var r = await Rig.Start(null, ColorAnswer))
            {
                int id = r.Id("ent:switch.test_light"), calls = r.Sock.Calls.Count();
                foreach (var rest in new[] { ",\"kelvin\":2700", ",\"hs\":[1,2]", ",\"effect\":\"Rainbow\"" }) Assert.False((await r.D.DispatchAsync(ColorCmd(id, rest))).Ok);
                await Assert.ThrowsAsync<FloorboardException>(() => r.Ha.SetLightColorAsync(id, 2700, null, null, null, CancellationToken.None));
                Assert.Equal(calls, r.Sock.Calls.Count());
            }
        }

        [Fact]
        public async Task ColorChangesArriveAsDeltas()
        {
            using (var r = await Rig.Start(null, ColorAnswer))
            {
                var deltas = new List<Delta>(); r.Ha.Model.Changed += (seq, d) => { lock (deltas) deltas.AddRange(d); };
                PushState(r, "light.test_color", HaFx.S("light.test_color", "on", new { friendly_name = "Test Color", brightness = 200, supported_color_modes = new[] { "color_temp", "hs" }, min_color_temp_kelvin = 2200, max_color_temp_kelvin = 6000,
                    color_temp_kelvin = (object)null, hs_color = new[] { 240.0, 90.0 }, effect_list = new[] { "Rainbow", "Candle" }, effect = "Rainbow" }, "2026-12-07T01:00:09+00:00"));
                Assert.True(await Until(() => { lock (deltas) return deltas.Count >= 2; }));
                lock (deltas) Assert.Equal(new[] { "hs", "kelvin" }, deltas.Select(d => d.Prop).OrderBy(p => p, StringComparer.Ordinal));
            }
        }

        [Fact]
        public async Task LightColorCallsTurnOn()
        {
            using (var r = await Rig.Start(null, ColorAnswer))
            {
                int id = r.Id("ent:light.test_color");
                Func<string, Task<JObject>> run = async rest =>
                {
                    var c = await r.Cmd(ColorCmd(id, rest));
                    Assert.Equal("light", (string)c["domain"]); Assert.Equal("turn_on", (string)c["service"]); Assert.Equal("light.test_color", (string)c["target"]["entity_id"]);
                    var data = (JObject)c["service_data"]; Assert.Single(data.Properties()); return data;
                };
                Assert.Equal(3000, (int)(await run(",\"kelvin\":3000"))["color_temp_kelvin"]);
                Assert.Equal(2200, (int)(await run(",\"kelvin\":2200,\"hs\":null"))["color_temp_kelvin"]);
                Assert.Equal(new[] { 210.5, 80.0 }, (await run(",\"hs\":[210.5,80]"))["hs_color"].Select(x => (double)x));
                Assert.Equal("Candle", (string)(await run(",\"effect\":\"Candle\""))["effect"]);
            }
        }

        [Theory]
        [InlineData("test_color", "", "exactly one")]
        [InlineData("test_color", ",\"kelvin\":3000,\"hs\":[1,2]", "exactly one")]
        [InlineData("test_color", ",\"kelvin\":3000,\"effect\":\"Candle\"", "exactly one")]
        [InlineData("test_color", ",\"hs\":[1,2],\"effect\":\"Candle\"", "exactly one")]
        [InlineData("test_color", ",\"kelvin\":2199", "2200..6000")]
        [InlineData("test_color", ",\"kelvin\":6001", "2200..6000")]
        [InlineData("test_color", ",\"kelvin\":\"3000\"", "invalid kelvin")]
        [InlineData("test_color", ",\"hs\":[361,50]", "hs must be")]
        [InlineData("test_color", ",\"hs\":[10,101]", "hs must be")]
        [InlineData("test_color", ",\"hs\":[-1,50]", "hs must be")]
        [InlineData("test_color", ",\"hs\":[10]", "hs must be")]
        [InlineData("test_color", ",\"hs\":[\"10\",20]", "hs must be")]
        [InlineData("test_color", ",\"hs\":10", "hs must be")]
        [InlineData("test_color", ",\"effect\":\"Disco\"", "does not have effect Disco")]
        [InlineData("test_color", ",\"effect\":\"\"", "does not have effect")]
        [InlineData("test_color", ",\"effect\":5", "invalid effect")]
        [InlineData("test_white", ",\"hs\":[10,20]", "has no colour")]
        [InlineData("test_white", ",\"effect\":\"Rainbow\"", "does not have effect")]
        [InlineData("test_rgb", ",\"kelvin\":3000", "has no colour temperature")]
        [InlineData("test_dim", ",\"kelvin\":3000", "has no colour temperature")]
        [InlineData("test_nothing", ",\"kelvin\":3000", "unknown light")]
        public async Task LightColorIsValidated(string light, string rest, string error)
        {
            using (var r = await Rig.Start(null, ColorAnswer))
            {
                int calls = r.Sock.Calls.Count();
                var res = await r.D.DispatchAsync(ColorCmd(r.Id("ent:light." + light), rest));
                Assert.False(res.Ok); Assert.Contains(error, res.Error); Assert.Equal(calls, r.Sock.Calls.Count());
            }
        }

        [Fact]
        public async Task LightColorNeedsASourceWithColors()
        {
            var res = await new CommandDispatcher(new FakeHome()).DispatchAsync(ColorCmd(1, ",\"kelvin\":3000"));
            Assert.False(res.Ok); Assert.Contains("no light colours", res.Error);
        }
    }
}
