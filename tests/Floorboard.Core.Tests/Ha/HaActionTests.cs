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
    /// <summary>Scripts and buttons as quick actions (STATE-BUS v1.21). Invented entities only.</summary>
    public partial class HaTests
    {
        static JToken ActionHouse(string type)
        {
            if (type == "get_states") return new JArray(
                HaFx.S("scene.dinner", "2026-12-01T00:00:00+00:00", new { friendly_name = "Dinner" }),
                HaFx.S("script.lights_out", "off", new { friendly_name = "Lights Out" }), HaFx.S("script.vacuum_run", "on", new { friendly_name = "Vacuum Run" }),
                HaFx.S("button.doorbell_chime", "unknown", new { friendly_name = "Doorbell Chime" }), HaFx.S("button.router_restart", "unknown", new { friendly_name = "Router Restart" }),
                HaFx.S("button.router_identify", "unknown", new { friendly_name = "Router Identify" }), HaFx.S("input_button.coffee", "unknown", new { friendly_name = "Coffee" }));
            if (type == "config/entity_registry/list") return JArray.Parse(@"[
 {'entity_id':'script.lights_out','area_id':'kitchen'},
 {'entity_id':'button.router_restart','entity_category':'config'},
 {'entity_id':'button.router_identify','entity_category':'diagnostic'}]".Replace('\'', '"'));
            return HaFx.Answer(type);
        }

        static string[] SceneNames(Rig r) { return r.Ha.Model.Scenes.Select(s => s.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray(); }
        static Scene SceneNamed(Rig r, string name) { return r.Ha.Model.Scenes.Single(s => s.Name == name); }

        [Fact]
        public async Task ScriptsAndButtonsAreHiddenByDefault()
        {
            using (var r = await Rig.Start(null, ActionHouse))
            {
                Assert.Equal(new[] { "Dinner" }, SceneNames(r));
                var s = SceneNamed(r, "Dinner"); Assert.Equal("scene", s.Type); Assert.False(s.Confirm); Assert.False(s.Running);
            }
        }

        [Fact]
        public async Task ActionsShowWhatTheyMatchButNeverConfigOrDiagnosticEntities()
        {
            using (var r = await Rig.Start(o => o.Actions = new List<string> { "script.lights_*", "button.*", "input_button.coffee" }, ActionHouse))
            {
                Assert.Equal(new[] { "Coffee", "Dinner", "Doorbell Chime", "Lights Out" }, SceneNames(r));
                Assert.Equal("script", SceneNamed(r, "Lights Out").Type); Assert.Equal("button", SceneNamed(r, "Coffee").Type); Assert.Equal("button", SceneNamed(r, "Doorbell Chime").Type);
                Assert.Equal("Kitchen", r.Ha.Model.GetRoom(SceneNamed(r, "Lights Out").RoomId).Name);
                Assert.Equal(HaSource.UnassignedRoomId, SceneNamed(r, "Coffee").RoomId);
            }
            using (var r = await Rig.Start(o => o.IncludeScripts = true, ActionHouse)) Assert.Equal(new[] { "Dinner", "Lights Out", "Vacuum Run" }, SceneNames(r));   // scripts only
            using (var r = await Rig.Start(o => { o.Actions = new List<string> { "script.*" }; o.Exclude.Add("script.vacuum_*"); }, ActionHouse)) Assert.Equal(new[] { "Dinner", "Lights Out" }, SceneNames(r));
        }

        [Fact]
        public async Task ConfirmActionsSetConfirmOnActionsAndScenes()
        {
            using (var r = await Rig.Start(o => { o.Actions = new List<string> { "script.*" }; o.ConfirmActions = new List<string> { "script.lights_out", "scene.din*" }; }, ActionHouse))
            {
                Assert.True(SceneNamed(r, "Lights Out").Confirm); Assert.True(SceneNamed(r, "Dinner").Confirm); Assert.False(SceneNamed(r, "Vacuum Run").Confirm);
                int id = SceneNamed(r, "Lights Out").Id;
                var refused = await r.D.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":" + id + "}");
                Assert.False(refused.Ok); Assert.Contains("confirmation", refused.Error); Assert.Empty(r.Sock.Calls);
                var c = await r.Cmd("{\"cmd\":\"scene.recall\",\"id\":" + id + ",\"confirm\":true}"); Assert.Equal("script.lights_out", (string)c["target"]["entity_id"]);
            }
        }

        [Fact]
        public async Task ARunningScriptSetsRunningAndClearsIt()
        {
            using (var r = await Rig.Start(o => o.Actions = new List<string> { "script.*" }, ActionHouse))
            {
                Assert.True(SceneNamed(r, "Vacuum Run").Running); Assert.False(SceneNamed(r, "Lights Out").Running);
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "script.vacuum_run",
                    ["new_state"] = HaFx.S("script.vacuum_run", "off", new { friendly_name = "Vacuum Run" }, "2026-12-07T02:00:00+00:00") } } }.ToString());
                Assert.True(await Until(() => !SceneNamed(r, "Vacuum Run").Running));
            }
        }

        [Fact]
        public async Task RecallCallsTheServiceOfEachDomain()
        {
            using (var r = await Rig.Start(o => o.Actions = new List<string> { "script.*", "button.*", "input_button.*" }, ActionHouse))
                foreach (var x in new[] { ("Dinner", "scene", "turn_on", "scene.dinner"), ("Lights Out", "script", "turn_on", "script.lights_out"),
                    ("Doorbell Chime", "button", "press", "button.doorbell_chime"), ("Coffee", "input_button", "press", "input_button.coffee") })
                {
                    var c = await r.Cmd("{\"cmd\":\"scene.recall\",\"id\":" + SceneNamed(r, x.Item1).Id + "}");
                    Assert.Equal(x.Item2, (string)c["domain"]); Assert.Equal(x.Item3, (string)c["service"]); Assert.Equal(x.Item4, (string)c["target"]["entity_id"]);
                }
        }
    }
}
