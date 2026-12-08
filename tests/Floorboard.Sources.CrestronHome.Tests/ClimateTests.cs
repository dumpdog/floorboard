using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Sources.CrestronHome;
using Floorboard.Core.Bus;
using Floorboard.Core.Climate;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Sources.CrestronHome.Tests
{
    static class Cx
    {
        public static JObject Fix(string name) { return JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "climate", name + ".json"))); }

        /// <summary>A Home Assistant climate tile as a driver publishes it: single setpoint or range, mode choices in mdK/mdV.</summary>
        public static JObject Ha(int id, bool range, string mode = "Heat", params string[] modes)
        {
            var pv = new JObject { ["mode"] = mode, ["temp"] = 20.5, ["units"] = "Celsius", ["status"] = "Heat, 20.5", ["onlineIndicator:isOnline"] = true, ["readyIndicator:isReady"] = true };
            if (range) { pv["setpointHeat"] = 19.0; pv["setpointCool"] = 24.0; } else pv["setpoint"] = 21.5;
            for (int i = 0; i < 10; i++) { pv["mdK" + i] = i < modes.Length ? modes[i] : ""; pv["mdV" + i] = i < modes.Length; pv["mdL" + i] = i < modes.Length ? modes[i] : ""; }
            string th = range ? "setpointheat=\"{setpointHeat}\" setpointcool=\"{setpointCool}\" heatmodeenabled=\"#true\" coolmodeenabled=\"#true\" automodeenabled=\"#false\"" : "setpointauto=\"{setpoint}\" heatmodeenabled=\"#false\" coolmodeenabled=\"#false\" automodeenabled=\"#true\"";
            pv["extension:uiDefinition"] = "<?xml version=\"1.0\"?><uidefinition><layouts><layout id=\"main\"><controls><thermostat id=\"th\" " + th + " currenttemperature=\"{temp}\" temperatureunits=\"{units}\"/></controls></layout></layouts></uidefinition>";
            return new JObject { ["Id"] = id, ["Name"] = "Office Thermostat", ["LocationId"] = 52515, ["Manufacturer"] = "Acme", ["PropertyValues"] = pv };
        }
    }

    public class ThermostatReaderTests
    {
        [Fact]
        public void Range_tile_is_a_heat_cool_range_with_four_modes()
        {
            var d = Cx.Fix("v2_Devices_53579"); var s = ThermostatReader.Spec(d);
            Assert.NotNull(s); Assert.True(s.Range); Assert.Equal("heatSet", s.HeatProp); Assert.Equal("coolSet", s.CoolProp); Assert.Equal("temp", s.TempProp); Assert.Equal("tekmar", s.ModeStyle);
            var t = ThermostatReader.Read(s, d);
            Assert.Equal(53579, t.Id); Assert.Equal("Therm-A", t.Name); Assert.Equal(52515, t.RoomId);
            Assert.Equal("F", t.Units); Assert.Equal(1, t.Step); Assert.Equal(69.0, t.CurrentTemp); Assert.Equal(69.0, t.SetpointHeat); Assert.Equal(76.0, t.SetpointCool); Assert.Null(t.Setpoint);
            Assert.Equal("auto", t.Mode); Assert.Equal(new[] { "off", "heat", "cool", "auto" }, t.AvailableModes);
        }

        [Fact]
        public void Range_tile_set_commands_are_named_after_the_bound_property()
        {
            Assert.Equal("setHeatSet", ThermostatSpec.SetCommand("heatSet")); Assert.Equal("setCoolSetC", ThermostatSpec.SetCommand("coolSetC"));
            var d = Cx.Fix("v2_Devices_53579"); var s = ThermostatReader.Spec(d);
            var m = ThermostatReader.ModeCommand(s, d, "heat"); Assert.Equal("setModeSel", m.Value.Key); Assert.Equal("Heat", m.Value.Value);
        }

        [Theory]
        [InlineData("v2_Devices_53442")]      // Tile whose driver is not loaded: only isOnline/isReady
        [InlineData("v2_Devices_53559")]      // "Add Thermostat" setup device: a text page, no thermostat control
        public void Devices_without_a_thermostat_control_are_not_thermostats(string fixture) { Assert.Null(ThermostatReader.Spec(Cx.Fix(fixture))); }

        [Fact]
        public void Ha_single_setpoint_celsius()
        {
            var d = Cx.Ha(7, false, "Heat", "off", "heat", "heat_cool"); var s = ThermostatReader.Spec(d);
            Assert.False(s.Range); Assert.Equal("setpoint", s.SingleProp); Assert.Equal("ha", s.ModeStyle);
            var t = ThermostatReader.Read(s, d);
            Assert.Equal(21.5, t.Setpoint); Assert.Null(t.SetpointHeat); Assert.Equal("C", t.Units); Assert.Equal(0.5, t.Step); Assert.Equal(20.5, t.CurrentTemp);
            Assert.Equal("heat", t.Mode); Assert.Equal(new[] { "off", "heat", "heat_cool" }, t.AvailableModes);
            var m = ThermostatReader.ModeCommand(s, d, "heat_cool"); Assert.Equal("setMode", m.Value.Key); Assert.Equal("heat_cool", m.Value.Value);
            Assert.Null(ThermostatReader.ModeCommand(s, d, "cool"));
        }

        [Fact]
        public void Ha_range_and_offline()
        {
            var d = Cx.Ha(8, true, "Off", "off", "heat"); d["PropertyValues"]["status"] = "Unavailable";
            var t = ThermostatReader.Read(ThermostatReader.Spec(d), d);
            Assert.Equal(19.0, t.SetpointHeat); Assert.Equal(24.0, t.SetpointCool); Assert.Null(t.Setpoint); Assert.False(t.Online); Assert.Equal("off", t.Mode);
        }

        [Fact]
        public void A_thermostat_control_without_a_known_mode_style_is_not_offered_as_climate()
        {
            var d = Cx.Ha(9, false, "Heat", "off", "heat"); foreach (var n in new[] { "mdK0", "mdV0", "mdK1", "mdV1" }) ((JObject)d["PropertyValues"]).Remove(n);   // like a pool tile: heater setpoint, no mode
            Assert.Null(ThermostatReader.Spec(d));
        }

        [Fact]
        public void Garbage_ui_definition_is_ignored()
        {
            var d = Cx.Ha(9, false); d["PropertyValues"]["extension:uiDefinition"] = "<thermostat <<<"; Assert.Null(ThermostatReader.Spec(d));
            Assert.Null(ThermostatReader.Spec(new JObject())); Assert.Null(ThermostatReader.Spec(null));
        }
    }

    public class ClimateServiceTests
    {
        static (ClimateService svc, FakeV2 v2, HomeModel model, Dictionary<int, JObject> devs) Make(params JObject[] tiles)
        {
            var devs = tiles.ToDictionary(t => (int)t["Id"], t => t);
            var v2 = new FakeV2 { IsUp = true };
            v2.Get = p =>
            {
                if (p == "v2/Devices") { var o = new JObject(); foreach (var kv in devs) o[kv.Key.ToString()] = kv.Value; o["52003"] = new JObject { ["Id"] = 52003, ["PropertyValues"] = new JObject() }; return o; }
                int id; return int.TryParse(p.Substring("v2/Devices/".Length), out id) && devs.ContainsKey(id) ? devs[id] : throw new FloorboardException("404");
            };
            var model = new HomeModel(); var svc = new ClimateService(model, v2, null, () => DateTime.UtcNow);
            return (svc, v2, model, devs);
        }

        [Fact]
        public async Task Discovery_fills_the_model_and_only_real_changes_become_deltas()
        {
            var x = Make(Cx.Fix("v2_Devices_53579"), Cx.Fix("v2_Devices_53442"), Cx.Ha(7, false, "Heat", "off", "heat"));
            var seen = new List<IReadOnlyList<Delta>>(); x.model.Changed += (s, d) => seen.Add(d);
            await x.svc.DiscoverAsync(CancellationToken.None);
            Assert.Equal(new[] { 7, 53579 }, x.model.Thermostats.Select(t => t.Id).ToArray()); Assert.Equal(2, x.svc.Count);
            int before = seen.Count; await x.svc.PollAsync(CancellationToken.None); Assert.Equal(before, seen.Count);       // nothing changed: no delta
            x.devs[53579]["PropertyValues"]["heatSet"] = 70.0; await x.svc.PollAsync(CancellationToken.None);
            var last = seen.Last(); Assert.Single(last); Assert.Equal("setpointHeat", last[0].Prop); Assert.Equal(70.0, last[0].Value);
        }

        [Fact]
        public async Task Vanished_thermostats_are_removed_even_the_last_one()
        {
            var x = Make(Cx.Fix("v2_Devices_53579"));
            await x.svc.DiscoverAsync(CancellationToken.None); Assert.Single(x.model.Thermostats);
            x.devs.Clear(); await x.svc.DiscoverAsync(CancellationToken.None); Assert.Empty(x.model.Thermostats);
        }

        [Fact]
        public async Task Setpoint_goes_out_as_a_string_on_the_tiles_own_command()
        {
            var x = Make(Cx.Fix("v2_Devices_53579"), Cx.Ha(7, false, "Heat", "off", "heat"));
            await x.svc.DiscoverAsync(CancellationToken.None);
            await x.svc.SetSetpointAsync(53579, "heat", 70);
            await x.svc.SetSetpointAsync(53579, "cool", 77.5);
            await x.svc.SetSetpointAsync(7, "", 22.0);
            Assert.Equal(new[] { "53579 setHeatSet value=70", "53579 setCoolSet value=77.5", "7 setSetpoint value=22" }, x.v2.Invoked.ToArray());
        }

        [Fact]
        public async Task Setpoint_rules()
        {
            var x = Make(Cx.Fix("v2_Devices_53579"), Cx.Ha(7, false, "Heat", "off", "heat"));
            await x.svc.DiscoverAsync(CancellationToken.None);
            await Assert.ThrowsAsync<FloorboardException>(() => x.svc.SetSetpointAsync(53579, "", 70));       // range: which is required
            await Assert.ThrowsAsync<FloorboardException>(() => x.svc.SetSetpointAsync(7, "heat", 22));       // single: no heat/cool
            await Assert.ThrowsAsync<FloorboardException>(() => x.svc.SetSetpointAsync(99, "", 22));
            await Assert.ThrowsAsync<FloorboardException>(() => x.svc.SetSetpointAsync(7, "", double.NaN));
            Assert.Empty(x.v2.Invoked);
        }

        [Fact]
        public async Task Mode_commands_use_the_style_of_the_tile_and_refuse_unavailable_modes()
        {
            var x = Make(Cx.Fix("v2_Devices_53579"), Cx.Ha(7, false, "Heat", "off", "heat", "heat_cool"));
            await x.svc.DiscoverAsync(CancellationToken.None);
            await x.svc.SetModeAsync(53579, "Heat"); await x.svc.SetModeAsync(7, "heat_cool");
            Assert.Equal(new[] { "53579 setModeSel value=Heat", "7 setMode value=heat_cool" }, x.v2.Invoked.ToArray());
            await Assert.ThrowsAsync<FloorboardException>(() => x.svc.SetModeAsync(7, "cool"));
            await Assert.ThrowsAsync<FloorboardException>(() => x.svc.SetModeAsync(53579, "vent"));
        }

        [Fact]
        public async Task A_command_starts_a_one_second_burst_of_polling()
        {
            var x = Make(Cx.Fix("v2_Devices_53579")); var t0 = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc); int polls = 0;
            var inner = x.v2.Get; x.v2.Get = p => { if (p.StartsWith("v2/Devices/")) polls++; return inner(p); };
            var svc = new ClimateService(x.model, x.v2, null, () => t0);
            await svc.TickAsync(t0, CancellationToken.None);                       // discovery + first poll
            int p0 = polls; await svc.TickAsync(t0.AddSeconds(2), CancellationToken.None); Assert.Equal(p0, polls);   // idle: every 5 s
            await svc.SetModeAsync(53579, "off");
            await svc.TickAsync(t0.AddSeconds(2.1), CancellationToken.None); Assert.Equal(p0 + 1, polls);               // right after the command
            await svc.TickAsync(t0.AddSeconds(3.2), CancellationToken.None); Assert.Equal(p0 + 2, polls);               // burst: 1 s
        }

        [Fact]
        public async Task Nothing_runs_while_v2_is_down() { var x = Make(Cx.Fix("v2_Devices_53579")); x.v2.IsUp = false; await x.svc.TickAsync(DateTime.UtcNow, CancellationToken.None); Assert.Empty(x.model.Thermostats); }
    }

    public class ClimateBusTests
    {
        static async Task<(CommandDispatcher disp, FakeV2 v2, HomeModel model)> Setup()
        {
            var v2 = new FakeV2 { IsUp = true }; var model = new HomeModel();
            var t = Cx.Fix("v2_Devices_53579"); var ha = Cx.Ha(7, false, "Heat", "off", "heat");
            v2.Get = p => p == "v2/Devices" ? new JObject { ["53579"] = t, ["7"] = ha } : p.EndsWith("/7") ? (JToken)ha : t;
            var svc = new ClimateService(model, v2); await svc.DiscoverAsync(CancellationToken.None);
            var engine = new SyncEngine(model, v2, new FakeRest());
            return (new CommandDispatcher(engine, null, null, svc), v2, model);
        }

        [Fact]
        public async Task Snapshot_and_delta_carry_thermostats_in_the_v1_3_shape()
        {
            var x = await Setup();
            var snap = JObject.Parse(Wire.Snapshot(x.model)); var th = ((JArray)snap["thermostats"]).OfType<JObject>().First(o => (int)o["id"] == 53579);
            Assert.Equal("Therm-A", (string)th["name"]); Assert.Equal(52515, (int)th["roomId"]); Assert.Equal(69.0, (double)th["currentTemp"]); Assert.Equal(69.0, (double)th["setpointHeat"]); Assert.Equal(76.0, (double)th["setpointCool"]);
            Assert.Equal(JTokenType.Null, th["setpoint"].Type); Assert.Equal("auto", (string)th["mode"]); Assert.Equal(4, ((JArray)th["availableModes"]).Count); Assert.Equal("F", (string)th["units"]); Assert.True((bool)th["online"]);
            var d = JObject.Parse(Wire.DeltaJson(5, new[] { new Delta { Kind = "thermostat", Id = 53579, Prop = "setpointHeat", Value = 70.0 } }));
            Assert.Equal("thermostat", (string)d["changes"][0]["k"]);
        }

        [Fact]
        public async Task Climate_commands_validate_and_reach_the_tile()
        {
            var x = await Setup();
            var r = await x.disp.DispatchAsync("{\"cmd\":\"climate.setpoint\",\"id\":53579,\"which\":\"heat\",\"value\":70}"); Assert.True(r.Ok, r.Error);
            r = await x.disp.DispatchAsync("{\"cmd\":\"climate.mode\",\"id\":7,\"mode\":\"off\"}"); Assert.True(r.Ok, r.Error);
            Assert.Equal(new[] { "53579 setHeatSet value=70", "7 setMode value=off" }, x.v2.Invoked.ToArray());
            foreach (var bad in new[] { "{\"cmd\":\"climate.setpoint\",\"id\":1,\"value\":70}", "{\"cmd\":\"climate.setpoint\",\"id\":7,\"value\":\"hot\"}", "{\"cmd\":\"climate.setpoint\",\"id\":7,\"value\":900}",
                "{\"cmd\":\"climate.setpoint\",\"id\":7,\"which\":\"x\",\"value\":20}", "{\"cmd\":\"climate.mode\",\"id\":7,\"mode\":\"cool\"}", "{\"cmd\":\"climate.mode\",\"id\":7}" })
            { var e = await x.disp.DispatchAsync(bad); Assert.False(e.Ok, bad); }
            Assert.Equal(2, x.v2.Invoked.Count);
        }

        [Fact]
        public async Task Without_a_climate_service_the_commands_report_an_error()
        {
            var engine = new SyncEngine(new HomeModel(), new FakeV2 { IsUp = true }, new FakeRest());
            var r = await new CommandDispatcher(engine).DispatchAsync("{\"cmd\":\"climate.mode\",\"id\":7,\"mode\":\"off\"}"); Assert.False(r.Ok); Assert.Contains("climate", r.Error);
        }
    }
}
