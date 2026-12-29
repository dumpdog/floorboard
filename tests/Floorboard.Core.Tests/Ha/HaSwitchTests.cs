using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    /// <summary>switch.* and input_boolean.* chosen in ha.switches (STATE-BUS v1.25). All entities are invented.</summary>
    public partial class HaTests
    {
        static JArray SwitchStates() { return new JArray(
            HaFx.S("switch.test_kettle", "on", new { friendly_name = "Test Kettle", device_class = "outlet" }),
            HaFx.S("switch.test_pump", "unavailable", new { friendly_name = "Test Pump" }),
            HaFx.S("switch.test_porch_light", "off", new { friendly_name = "Test Porch Light" }),
            HaFx.S("switch.test_child_lock", "on", new { friendly_name = "Test Child Lock" }),
            HaFx.S("switch.test_debug", "on", new { friendly_name = "Test Debug" }),
            HaFx.S("switch.test_hidden", "on", new { friendly_name = "Test Hidden" }),
            HaFx.S("input_boolean.test_guest_mode", "off", new { friendly_name = "Test Guest Mode" }),
            HaFx.S("light.test_lamp", "on", new { friendly_name = "Test Lamp" })); }

        static JToken SwitchAnswer(string type)
        {
            switch (type)
            {
                case "get_states": return SwitchStates();
                case "config/entity_registry/list": return JArray.Parse("[{\"entity_id\":\"switch.test_kettle\",\"area_id\":\"kitchen\"},{\"entity_id\":\"switch.test_pump\",\"original_device_class\":\"switch\"},"
                    + "{\"entity_id\":\"switch.test_child_lock\",\"entity_category\":\"config\"},{\"entity_id\":\"switch.test_debug\",\"entity_category\":\"diagnostic\"},{\"entity_id\":\"switch.test_hidden\",\"hidden_by\":\"user\"}]");
            }
            return HaFx.Answer(type);
        }

        static Action<HaOptions> Switches(params string[] globs) { return o => o.Switches = new List<string>(globs); }
        static string[] SwitchNames(Rig r) { return r.Ha.Model.Switches.Select(s => s.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray(); }

        [Fact]
        public async Task NoSwitchIsExposedByDefault()
        {
            using (var r = await Rig.Start(null, SwitchAnswer))
            {
                Assert.Empty(r.Ha.Model.Switches);
                Assert.Equal(new[] { "Test Lamp", "Test Porch Light" }, r.Ha.Model.Lights.Select(l => l.Name).OrderBy(x => x).ToArray());
                Assert.Empty((JArray)JObject.Parse(Wire.Snapshot(r.Ha.Model))["switches"]);
            }
        }

        [Fact]
        public async Task ChosenSwitchesAreMapped()
        {
            using (var r = await Rig.Start(Switches("switch.test_*", "input_boolean.*"), SwitchAnswer))
            {
                // config, diagnostic and hidden entities are dropped even when a pattern matches them
                Assert.Equal(new[] { "Test Guest Mode", "Test Kettle", "Test Pump" }, SwitchNames(r));
                var kettle = r.Ha.Model.GetSwitch(r.Id("ent:switch.test_kettle"));
                Assert.True(kettle.On); Assert.True(kettle.Online); Assert.Equal("outlet", kettle.DeviceClass); Assert.Equal(r.Id("area:kitchen"), kettle.RoomId);
                var pump = r.Ha.Model.GetSwitch(r.Id("ent:switch.test_pump"));
                Assert.False(pump.On); Assert.False(pump.Online); Assert.Equal("switch", pump.DeviceClass); Assert.Equal(HaSource.UnassignedRoomId, pump.RoomId);
                Assert.Equal("", r.Ha.Model.GetSwitch(r.Id("ent:input_boolean.test_guest_mode")).DeviceClass);
                Assert.Equal(3, ((JArray)JObject.Parse(Wire.Snapshot(r.Ha.Model))["switches"]).Count);
            }
        }

        [Fact]
        public async Task PatternsChooseOnlyWhatTheyMatch()
        {
            using (var r = await Rig.Start(Switches("switch.test_kettle"), SwitchAnswer)) Assert.Equal(new[] { "Test Kettle" }, SwitchNames(r));
            using (var r = await Rig.Start(Switches("input_boolean.*"), SwitchAnswer)) Assert.Equal(new[] { "Test Guest Mode" }, SwitchNames(r));
            using (var r = await Rig.Start(Switches("*"), SwitchAnswer)) Assert.DoesNotContain("Test Lamp", SwitchNames(r));   // only the two domains
        }

        [Fact]
        public async Task LightSwitchStaysALight()
        {
            using (var r = await Rig.Start(o => { o.Switches = new List<string> { "switch.*" }; o.LightSwitches = new List<string> { "switch.test_kettle" }; }, SwitchAnswer))
            {
                int id = r.Id("ent:switch.test_kettle");
                Assert.NotNull(r.Ha.Model.GetLight(id)); Assert.Null(r.Ha.Model.GetSwitch(id));
                int porch = r.Id("ent:switch.test_porch_light");   // not in the explicit list: a plain switch
                Assert.Null(r.Ha.Model.GetLight(porch)); Assert.NotNull(r.Ha.Model.GetSwitch(porch));
            }
        }

        [Fact]
        public async Task SwitchThatIsRenamedToALightChangesKind()
        {
            using (var r = await Rig.Start(Switches("switch.*"), SwitchAnswer))
            {
                int id = r.Id("ent:switch.test_kettle"); Assert.NotNull(r.Ha.Model.GetSwitch(id));
                PushState(r, "switch.test_kettle", HaFx.S("switch.test_kettle", "on", new { friendly_name = "Test Shelf Light" }, "2026-12-07T01:00:09+00:00"));
                Assert.True(await Until(() => r.Ha.Model.GetLight(id) != null)); Assert.Null(r.Ha.Model.GetSwitch(id));
            }
        }

        [Fact]
        public async Task SwitchStateFollowsAndRemoves()
        {
            using (var r = await Rig.Start(Switches("switch.*"), SwitchAnswer))
            {
                int id = r.Id("ent:switch.test_kettle"); var deltas = new List<Delta>();
                r.Ha.Model.Changed += (s, d) => { lock (deltas) deltas.AddRange(d); };
                PushState(r, "switch.test_kettle", HaFx.S("switch.test_kettle", "off", new { friendly_name = "Test Kettle", device_class = "outlet" }, "2026-12-07T01:00:09+00:00"));
                Assert.True(await Until(() => !r.Ha.Model.GetSwitch(id).On));
                lock (deltas) { var d = Assert.Single(deltas); Assert.Equal("switch", d.Kind); Assert.Equal("on", d.Prop); Assert.Equal(false, d.Value); }
                PushState(r, "switch.test_kettle", JValue.CreateNull());
                Assert.True(await Until(() => r.Ha.Model.GetSwitch(id) == null));
            }
        }

        [Theory]
        [InlineData("switch.test_kettle", "switch.on", "switch", "turn_on")]
        [InlineData("switch.test_kettle", "switch.off", "switch", "turn_off")]
        [InlineData("input_boolean.test_guest_mode", "switch.on", "input_boolean", "turn_on")]
        [InlineData("input_boolean.test_guest_mode", "switch.off", "input_boolean", "turn_off")]
        public async Task SwitchCommandsCallTheServiceOfTheDomain(string eid, string cmd, string domain, string service)
        {
            using (var r = await Rig.Start(Switches("*"), SwitchAnswer))
            {
                var c = await r.Cmd("{\"cmd\":\"" + cmd + "\",\"id\":" + r.Id("ent:" + eid) + "}");
                Assert.Equal(domain, (string)c["domain"]); Assert.Equal(service, (string)c["service"]); Assert.Equal(eid, (string)c["target"]["entity_id"]);
            }
        }

        [Fact]
        public async Task SwitchCommandsAreRefused()
        {
            using (var r = await Rig.Start(Switches("switch.test_kettle"), SwitchAnswer))
            {
                Func<string, Task<string>> err = async id => (await r.D.DispatchAsync("{\"cmd\":\"switch.on\",\"id\":" + id + "}")).Error;
                Assert.Contains("unknown switch", await err(r.Id("ent:switch.test_child_lock").ToString()));   // exists in Home Assistant, not exposed
                Assert.Contains("unknown switch", await err(r.Id("ent:light.test_lamp").ToString()));
                Assert.Contains("id", await err("\"x\""));
                Assert.Empty(r.Sock.Calls);
            }
        }
    }
}
