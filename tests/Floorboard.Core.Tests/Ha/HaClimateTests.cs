using System;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Climate;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    public partial class HaTests
    {
        static JToken ClimateAnswer(string type)
        {
            if (type != "get_states") return HaFx.Answer(type);
            return new JArray(
                HaFx.S("climate.studio", "heat", new
                {
                    friendly_name = "Studio", current_temperature = 20.5, temperature = 21, hvac_modes = new[] { "off", "heat" }, hvac_action = "Heating", current_humidity = 41.26,
                    fan_modes = new[] { "auto", "low" }, fan_mode = "low", preset_modes = new[] { "home", "eco" }, preset_mode = "eco", swing_modes = new[] { "off", "vertical" }, swing_mode = "vertical",
                    min_temp = 7, max_temp = 30,
                }),
                HaFx.S("climate.bare", "heat", new { friendly_name = "Bare", temperature = 21, hvac_modes = new[] { "off", "heat" } }),
                HaFx.S("climate.junk", "heat", new
                {
                    friendly_name = "Junk", temperature = 21, hvac_action = "warp", current_humidity = 0, fan_modes = new[] { "-", "", "   ", "high" }, fan_mode = "-",
                    preset_modes = new[] { "-" }, preset_mode = "   ", swing_modes = new[] { "" }, swing_mode = "", min_temp = 30, max_temp = 7,
                }));
        }
        static Thermostat Thermo(Rig r, string eid) { return r.Ha.Model.Thermostats.Single(t => t.Id == r.Id("ent:" + eid)); }

        [Fact]
        public async Task ClimateExtrasAreMapped()
        {
            using (var r = await Rig.Start(null, ClimateAnswer))
            {
                var t = Thermo(r, "climate.studio");
                Assert.Equal("heating", t.Action); Assert.Equal(41.3, t.Humidity);
                Assert.Equal(new[] { "auto", "low" }, t.FanModes); Assert.Equal("low", t.FanMode);
                Assert.Equal(new[] { "home", "eco" }, t.PresetModes); Assert.Equal("eco", t.PresetMode);
                Assert.Equal(new[] { "off", "vertical" }, t.SwingModes); Assert.Equal("vertical", t.SwingMode);
                Assert.Equal(7.0, t.MinTemp); Assert.Equal(30.0, t.MaxTemp);
                Assert.Equal(20.5, t.CurrentTemp); Assert.Equal(21.0, t.Setpoint); Assert.Equal("heat", t.Mode);
            }
        }

        [Fact]
        public async Task ClimateWithoutExtrasGetsEmptyDefaults()
        {
            using (var r = await Rig.Start(null, ClimateAnswer))
            {
                var t = Thermo(r, "climate.bare");
                Assert.Equal("", t.Action); Assert.Null(t.Humidity); Assert.Null(t.MinTemp); Assert.Null(t.MaxTemp);
                Assert.Equal("", t.FanMode); Assert.Equal("", t.PresetMode); Assert.Equal("", t.SwingMode);
                Assert.Empty(t.FanModes); Assert.Empty(t.PresetModes); Assert.Empty(t.SwingModes);
            }
        }

        [Fact]
        public async Task ClimateJunkValuesAreDropped()
        {
            using (var r = await Rig.Start(null, ClimateAnswer))
            {
                var t = Thermo(r, "climate.junk");
                Assert.Equal("", t.Action); Assert.Null(t.Humidity);   // 0 % is not a reading
                Assert.Equal(new[] { "high" }, t.FanModes); Assert.Equal("", t.FanMode);
                Assert.Empty(t.PresetModes); Assert.Equal("", t.PresetMode); Assert.Empty(t.SwingModes); Assert.Equal("", t.SwingMode);
                Assert.Null(t.MinTemp); Assert.Null(t.MaxTemp);   // min above max
            }
        }

        [Theory]
        [InlineData(-5, null)]
        [InlineData(100, 100.0)]
        [InlineData(100.4, null)]
        [InlineData(0.04, null)]
        public async Task ClimateHumidityRange(double raw, double? expected)
        {
            Func<string, JToken> answer = type => type == "get_states" ? new JArray(HaFx.S("climate.studio", "heat", new { friendly_name = "Studio", current_humidity = raw })) : HaFx.Answer(type);
            using (var r = await Rig.Start(null, answer)) Assert.Equal(expected, Thermo(r, "climate.studio").Humidity);
        }

        [Fact]
        public async Task ClimateSetpointKeepsToTheThermostatsLimits()
        {
            using (var r = await Rig.Start(null, ClimateAnswer))
            {
                int studio = r.Id("ent:climate.studio"), bare = r.Id("ent:climate.bare");
                Func<int, string, string> sp = (id, v) => "{\"cmd\":\"climate.setpoint\",\"id\":" + id + ",\"value\":" + v + "}";
                foreach (var v in new[] { "6.5", "30.5" }) { var res = await r.D.DispatchAsync(sp(studio, v)); Assert.False(res.Ok, v); Assert.Contains("7..30", res.Error); }
                Assert.Empty(r.Sock.Calls);
                foreach (var v in new[] { 7, 22, 30 }) Assert.Equal(v, (double)(await r.Cmd(sp(studio, v.ToString())))["service_data"]["temperature"]);
                Assert.Equal(35, (double)(await r.Cmd(sp(bare, "35")))["service_data"]["temperature"]);   // no limits known
                Assert.False((await r.D.DispatchAsync(sp(bare, "151"))).Ok);
            }
        }

        [Theory]
        [InlineData("climate.fanMode", "auto", "set_fan_mode", "fan_mode")]
        [InlineData("climate.preset", "home", "set_preset_mode", "preset_mode")]
        [InlineData("climate.swing", "off", "set_swing_mode", "swing_mode")]
        public async Task ClimateExtraCommands(string cmd, string mode, string service, string field)
        {
            using (var r = await Rig.Start(null, ClimateAnswer))
            {
                Func<int, string, string> json = (id, m) => new JObject { ["cmd"] = cmd, ["id"] = id, ["mode"] = m }.ToString();
                int studio = r.Id("ent:climate.studio");
                foreach (var bad in new[] { json(studio, "turbo"), json(studio, ""), json(r.Id("ent:climate.bare"), mode), json(1, mode), "{\"cmd\":\"" + cmd + "\",\"id\":" + studio + "}" })
                    Assert.False((await r.D.DispatchAsync(bad)).Ok, bad);
                Assert.Empty(r.Sock.Calls);

                var c = await r.Cmd(json(studio, mode));
                Assert.Equal("climate", (string)c["domain"]); Assert.Equal(service, (string)c["service"]); Assert.Equal("climate.studio", (string)c["target"]["entity_id"]);
                Assert.Equal(mode, (string)c["service_data"][field]);
            }
        }

        [Fact]
        public async Task ClimateExtraCommandsNeedASourceThatHasThem()
        {
            foreach (var climate in new IClimateControl[] { null, new FakeClimate() })
            {
                var home = new FakeHome(); home.Model.Upsert(new Thermostat { Id = 7, FanModes = { "auto" } });
                var res = await new CommandDispatcher(home, null, null, climate).DispatchAsync("{\"cmd\":\"climate.fanMode\",\"id\":7,\"mode\":\"auto\"}");
                Assert.False(res.Ok); Assert.Contains("does not support climate fan/preset/swing modes", res.Error);
            }
        }
    }
}
