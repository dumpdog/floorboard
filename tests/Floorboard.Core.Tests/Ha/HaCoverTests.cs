using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    /// <summary>cover.* (STATE-BUS v1.19). All entities are invented.</summary>
    public partial class HaTests
    {
        const int CoverAll = 255;

        static JArray CoverStates() { return new JArray(
            HaFx.S("cover.test_shade", "open", new { friendly_name = "Test Shade", device_class = "Shade", supported_features = 15, current_position = 75 }),
            HaFx.S("cover.test_blind", "opening", new { friendly_name = "Test Blind", device_class = "blind", supported_features = CoverAll, current_position = 101, current_tilt_position = 45.4 }),
            HaFx.S("cover.test_garage", "closed", new { friendly_name = "Test Garage", device_class = "garage", supported_features = 15, current_position = 0 }),
            HaFx.S("cover.test_gate", "open", new { friendly_name = "Test Gate", supported_features = 11 }),
            HaFx.S("cover.test_door", "open", new { friendly_name = "Test Door", supported_features = 15, current_position = 40 }),
            HaFx.S("cover.test_gone", "unavailable", new { friendly_name = "Test Gone" })); }

        static JToken CoverAnswer(string type)
        {
            switch (type)
            {
                case "get_states": return CoverStates();
                case "config/entity_registry/list": return JArray.Parse("[{\"entity_id\":\"cover.test_shade\",\"area_id\":\"kitchen\"},{\"entity_id\":\"cover.test_gate\",\"original_device_class\":\"gate\"},{\"entity_id\":\"cover.test_door\",\"device_class\":\"door\",\"original_device_class\":\"shade\"}]");
            }
            return HaFx.Answer(type);
        }

        static Cover OneCover(string state, object attrs, Action<HaOptions> cfg = null)
        {
            var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok" }; if (cfg != null) cfg(o);
            var ha = HaSource.Create(o);
            ha.Apply(new JArray(HaFx.S("cover.test_one", state, attrs)), new JArray(), new JArray(), new JArray(), new JObject());
            return ha.Model.Covers.Single();
        }

        sealed class CoverPin : IActionPinVerifier
        {
            public string LastClient;
            public bool IsRequired { get { return true; } }
            public string Verify(string clientKey, string pin) { LastClient = clientKey; return string.IsNullOrEmpty(pin) ? "PIN required" : pin == "2468" ? null : "wrong PIN"; }
        }

        static string CoverCmd(string cmd, int id, string rest = "") { return "{\"cmd\":\"cover." + cmd + "\",\"id\":" + id + rest + "}"; }

        [Fact]
        public async Task CoversAreMapped()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                Func<string, Cover> get = e => r.Ha.Model.GetCover(r.Id("ent:cover." + e));
                Assert.Equal(6, r.Ha.Model.Covers.Count);
                var shade = get("test_shade");
                Assert.Equal("Test Shade", shade.Name); Assert.Equal(r.Id("area:kitchen"), shade.RoomId); Assert.Equal("shade", shade.DeviceClass);
                Assert.Equal("open", shade.State); Assert.Equal(75, shade.Position); Assert.Null(shade.Tilt); Assert.False(shade.Guarded); Assert.True(shade.Online);
                Assert.Equal("cover.test_shade", shade.EntityId);
                var blind = get("test_blind");
                Assert.Equal("opening", blind.State); Assert.Equal(100, blind.Position); Assert.Equal(45, blind.Tilt); Assert.True(blind.CanTilt);
                Assert.True(get("test_garage").Guarded);
                var gate = get("test_gate"); Assert.Equal("gate", gate.DeviceClass); Assert.True(gate.Guarded); Assert.Null(gate.Position);
                var door = get("test_door"); Assert.Equal("door", door.DeviceClass); Assert.True(door.Guarded);   // the registry's own class wins over the original one
                var gone = get("test_gone"); Assert.False(gone.Online); Assert.Equal("unknown", gone.State); Assert.Equal("", gone.DeviceClass); Assert.False(gone.CanOpen);

                PushState(r, "cover.test_shade", HaFx.S("cover.test_shade", "closed", new { friendly_name = "Test Shade", supported_features = 15, current_position = 0 }, "2026-12-07T01:00:09+00:00"));
                Assert.True(await Until(() => get("test_shade").State == "closed" && get("test_shade").Position == 0));
                PushState(r, "cover.test_shade", JValue.CreateNull());
                Assert.True(await Until(() => get("test_shade") == null));
            }
        }

        [Theory]
        [InlineData(101.0, 100)] [InlineData(-5.0, 0)] [InlineData(0.0, 0)] [InlineData(100.0, 100)] [InlineData(33.7, 34)] [InlineData(null, null)]
        public void CoverPositionAndTiltAreClamped(double? raw, int? want)
        {
            var c = OneCover("open", new { current_position = raw, current_tilt_position = raw });
            Assert.Equal(want, c.Position); Assert.Equal(want, c.Tilt);
            var absent = OneCover("open", new { }); Assert.Null(absent.Position); Assert.Null(absent.Tilt);
        }

        [Fact]
        public void EveryCoverFeatureCombination()
        {
            for (int f = 0; f <= CoverAll; f++)
            {
                var c = OneCover("open", new { supported_features = f });
                Assert.Equal(((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 128) != 0), (c.CanOpen, c.CanClose, c.CanPosition, c.CanStop, c.CanTilt));
            }
        }

        [Theory]
        [InlineData("open", "open")] [InlineData("opening", "opening")] [InlineData("closed", "closed")] [InlineData("closing", "closing")] [InlineData("stopped", "stopped")]
        [InlineData("unknown", "unknown")] [InlineData("unavailable", "unknown")] [InlineData("ajar", "unknown")]
        public void CoverStatesAreNormalised(string ha, string want) { var c = OneCover(ha, new { }); Assert.Equal(want, c.State); Assert.Equal(ha != "unavailable", c.Online); }

        [Theory]
        [InlineData("garage", true)] [InlineData("GATE", true)] [InlineData("door", true)] [InlineData("shade", false)] [InlineData("blind", false)] [InlineData("window", false)] [InlineData("", false)]
        public void GuardedFollowsTheDeviceClass(string cls, bool guarded) { Assert.Equal(guarded, OneCover("open", new { device_class = cls }).Guarded); }

        [Fact]
        public void CoverReportsAccessAndPin()
        {
            var off = OneCover("closed", new { device_class = "garage" }); Assert.False(off.CanOpenAccess); Assert.False(off.NeedsPin);
            var on = OneCover("closed", new { device_class = "garage" }, o => { o.AllowOpenAccess = true; o.NeedsActionPin = () => true; }); Assert.True(on.CanOpenAccess); Assert.True(on.NeedsPin);
        }

        [Fact]
        public async Task CoverCommandsCallServices()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                int blind = r.Id("ent:cover.test_blind");
                Action<JObject, string> isCall = (c, svc) => { Assert.Equal("cover", (string)c["domain"]); Assert.Equal(svc, (string)c["service"]); Assert.Equal("cover.test_blind", (string)c["target"]["entity_id"]); };
                isCall(await r.Cmd(CoverCmd("open", blind)), "open_cover");
                isCall(await r.Cmd(CoverCmd("close", blind)), "close_cover");
                isCall(await r.Cmd(CoverCmd("stop", blind)), "stop_cover");
                var p = await r.Cmd(CoverCmd("position", blind, ",\"position\":40.4")); isCall(p, "set_cover_position"); Assert.Equal(40, (int)p["service_data"]["position"]);
                var t = await r.Cmd(CoverCmd("tilt", blind, ",\"tilt\":30")); isCall(t, "set_cover_tilt_position"); Assert.Equal(30, (int)t["service_data"]["tilt_position"]);
            }
        }

        [Fact]
        public async Task SourceClampsPositionAndTilt()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                int blind = r.Id("ent:cover.test_blind");
                await r.Ha.SetCoverPositionAsync(blind, 140); await r.Ha.SetCoverTiltAsync(blind, -3);
                Assert.Equal(100, (int)r.Sock.Calls[0]["service_data"]["position"]); Assert.Equal(0, (int)r.Sock.Calls[1]["service_data"]["tilt_position"]);
            }
        }

        [Fact]
        public async Task CoverCommandsAreValidated()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                int shade = r.Id("ent:cover.test_shade"), gate = r.Id("ent:cover.test_gate"), gone = r.Id("ent:cover.test_gone");
                Func<string, string, Task> bad = async (json, part) => { var res = await r.D.DispatchAsync(json); Assert.False(res.Ok, json); Assert.Contains(part, res.Error); };
                await bad(CoverCmd("open", 1), "unknown cover");
                await bad(CoverCmd("open", gone), "cannot be opened"); await bad(CoverCmd("close", gone), "cannot be closed"); await bad(CoverCmd("stop", gone), "cannot be stopped");
                await bad(CoverCmd("tilt", shade, ",\"tilt\":10"), "no tilt control");
                await bad(CoverCmd("position", gate, ",\"position\":10,\"confirm\":true"), "no position control");
                await bad(CoverCmd("position", shade), "position"); await bad(CoverCmd("position", shade, ",\"position\":101"), "position");
                Assert.Empty(r.Sock.Calls);
            }
            var none = await new CommandDispatcher(new FakeHome()).DispatchAsync(CoverCmd("open", 1));
            Assert.False(none.Ok); Assert.Contains("no covers", none.Error);
        }

        [Fact]
        public async Task GuardedOpenIsRefusedWhenAccessIsOff()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                // the source refuses by itself, even when the dispatcher has no permission hook
                foreach (var name in new[] { "test_garage", "test_gate", "test_door" })
                {
                    int id = r.Id("ent:cover." + name);
                    var res = await r.D.DispatchAsync(CoverCmd("open", id, ",\"confirm\":true")); Assert.False(res.Ok); Assert.Contains("allowOpenAccess is false", res.Error);
                    await Assert.ThrowsAsync<FloorboardException>(() => r.Ha.OpenCoverAsync(id));
                }
                await Assert.ThrowsAsync<FloorboardException>(() => r.Ha.SetCoverPositionAsync(r.Id("ent:cover.test_garage"), 1));
                await Assert.ThrowsAsync<FloorboardException>(() => r.Ha.SetCoverPositionAsync(r.Id("ent:cover.test_door"), 41));
                var d = new CommandDispatcher(r.Ha, allowOpenAccess: () => false);
                var viaBus = await d.DispatchAsync(CoverCmd("open", r.Id("ent:cover.test_garage"), ",\"confirm\":true")); Assert.False(viaBus.Ok); Assert.Contains("allowOpenAccess is false", viaBus.Error);
                Assert.Empty(r.Sock.Calls);

                // closing further and an ordinary shade are not affected
                Assert.Equal("set_cover_position", (string)(await r.Cmd(CoverCmd("position", r.Id("ent:cover.test_door"), ",\"position\":10,\"confirm\":true")))["service"]);
                Assert.Equal("open_cover", (string)(await r.Cmd(CoverCmd("open", r.Id("ent:cover.test_shade"))))["service"]);
            }
        }

        [Fact]
        public async Task GuardedOpenNeedsConfirmAndPin()
        {
            using (var r = await Rig.Start(o => o.AllowOpenAccess = true, CoverAnswer))
            {
                var pin = new CoverPin(); r.D = new CommandDispatcher(r.Ha, pin: pin, allowOpenAccess: () => true);
                int garage = r.Id("ent:cover.test_garage"), door = r.Id("ent:cover.test_door");
                foreach (var cmd in new[] { CoverCmd("open", garage, "@"), CoverCmd("position", garage, ",\"position\":20@"), CoverCmd("position", door, ",\"position\":41@") })
                {
                    Func<string, Task<string>> err = async extra => (await r.D.DispatchAsync(cmd.Replace("@", extra), "panel-1")).Error;
                    Assert.Contains("confirmation", await err(",\"pin\":\"2468\""));
                    Assert.Contains("confirmation", await err(",\"confirm\":\"true\",\"pin\":\"2468\""));
                    Assert.Equal("PIN required", await err(",\"confirm\":true"));
                    Assert.Equal("wrong PIN", await err(",\"confirm\":true,\"pin\":\"1111\"")); Assert.Equal("panel-1", pin.LastClient);
                    Assert.Empty(r.Sock.Calls);
                    Assert.Null(await err(",\"confirm\":true,\"pin\":\"2468\"")); Assert.Single(r.Sock.Calls); r.Sock.Calls.Clear();
                }
            }
        }

        [Fact]
        public async Task GuardedCloseNeedsConfirmOnlyAndStopNeedsNothing()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                r.D = new CommandDispatcher(r.Ha, pin: new CoverPin(), allowOpenAccess: () => false);
                int garage = r.Id("ent:cover.test_garage"), gate = r.Id("ent:cover.test_gate"), door = r.Id("ent:cover.test_door");
                foreach (var id in new[] { garage, gate, door })
                {
                    var res = await r.D.DispatchAsync(CoverCmd("close", id)); Assert.False(res.Ok); Assert.Contains("confirmation", res.Error);
                    Assert.True((await r.D.DispatchAsync(CoverCmd("close", id, ",\"confirm\":true"))).Ok);
                    Assert.True((await r.D.DispatchAsync(CoverCmd("stop", id))).Ok);
                }
                var down = await r.D.DispatchAsync(CoverCmd("position", door, ",\"position\":10")); Assert.False(down.Ok); Assert.Contains("confirmation", down.Error);
                Assert.Equal(new[] { "close_cover", "stop_cover", "close_cover", "stop_cover", "close_cover", "stop_cover" }, r.Sock.Calls.Select(c => (string)c["service"]));
            }
        }

        [Fact]
        public void OpeningToCountsAnUnknownPositionAsClosed()
        {
            Assert.True(new Cover { State = "unknown" }.IsOpeningTo(1)); Assert.False(new Cover { State = "unknown" }.IsOpeningTo(0));
            Assert.True(new Cover { State = "closed", Position = 5 }.IsOpeningTo(3));   // a closed door that still reports 5
            Assert.False(new Cover { State = "open", Position = 60 }.IsOpeningTo(60)); Assert.True(new Cover { State = "open", Position = 60 }.IsOpeningTo(61));
        }

        [Fact]
        public async Task CoversGoOnTheWire()
        {
            using (var r = await Rig.Start(null, CoverAnswer))
            {
                var gate = (JObject)JObject.Parse(Wire.Snapshot(r.Ha.Model))["covers"].Single(x => (int)x["id"] == r.Id("ent:cover.test_gate"));
                Assert.Equal(new[] { "id", "name", "roomId", "online", "deviceClass", "state", "position", "tilt", "canOpen", "canClose", "canStop", "canPosition", "canTilt", "guarded", "canOpenAccess", "needsPin", "entityId" }, gate.Properties().Select(p => p.Name));
                Assert.Equal(JTokenType.Null, gate["position"].Type); Assert.Equal("cover.test_gate", (string)gate["entityId"]);
            }
        }

        [Fact]
        public void FloorplanOpeningsMayNameACover()
        {
            Func<string, string> check = extra => FloorplanStore.ValidateJson("{\"version\":1,\"floors\":[{\"id\":\"g\",\"svg\":\"floorplans/g.svg\"}],\"openings\":[{\"id\":\"o1\",\"type\":\"door-garage\",\"x\":1,\"y\":2,\"length\":150" + extra + "}]}");
            Assert.Null(check(""));   // older plans
            Assert.Null(check(",\"cover\":null,\"coverEntity\":null"));
            Assert.Null(check(",\"cover\":\"Test Garage\",\"coverEntity\":\"cover.test_garage\",\"sensor\":\"Test Contact\""));
            Assert.Null(check(",\"cover\":\"" + new string('a', 120) + "\"")); Assert.Contains("cover", check(",\"cover\":\"" + new string('a', 121) + "\""));
            Assert.Null(check(",\"coverEntity\":\"cover." + new string('a', 249) + "\"")); Assert.Contains("coverEntity", check(",\"coverEntity\":\"cover." + new string('a', 250) + "\""));
            Assert.Contains("cover", check(",\"cover\":3"));
            Assert.Contains("coverEntity", check(",\"coverEntity\":\"light.test\"")); Assert.Contains("coverEntity", check(",\"coverEntity\":\"cover.\""));
        }
    }
}
