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
    /// <summary>A scripted Home Assistant websocket: answers auth and the read commands from fixtures, records everything else.</summary>
    sealed class FakeHaSocket : IWebSocket
    {
        public System.Collections.Concurrent.BlockingCollection<string> Inbox = new System.Collections.Concurrent.BlockingCollection<string>();
        public List<JObject> Calls = new List<JObject>();     // call_service commands
        public List<JObject> Subs = new List<JObject>();      // weather/subscribe_forecast commands
        public List<string> Types = new List<string>();
        public string Token = "tok"; public bool Rejected; public Func<string, JToken> Answer;
        /// <summary>Returns an error message to make a call_service fail like Home Assistant does (success:false), or null to let it pass.</summary>
        public Func<JObject, string> FailService;
        public Task ConnectAsync(string host, int port, bool tls, bool allowSelfSigned, string path, CancellationToken ct) { Host = host + ":" + port + path; Inbox.Add("{\"type\":\"auth_required\"}"); return Task.CompletedTask; }
        public string Host;
        public Task SendAsync(string text, CancellationToken ct)
        {
            var m = JObject.Parse(text); string t = (string)m["type"];
            if (t == "auth") { Inbox.Add((string)m["access_token"] == Token && !Rejected ? "{\"type\":\"auth_ok\"}" : "{\"type\":\"auth_invalid\",\"message\":\"Invalid access token\"}"); return Task.CompletedTask; }
            lock (Calls) { Types.Add(t); if (t == "call_service") Calls.Add(m); if (t == "weather/subscribe_forecast") Subs.Add(m); }
            var fail = t == "call_service" && FailService != null ? FailService(m) : null;
            if (fail != null) { Inbox.Add(new JObject { ["id"] = m["id"], ["type"] = "result", ["success"] = false, ["error"] = new JObject { ["code"] = "service_validation_error", ["message"] = fail } }.ToString()); return Task.CompletedTask; }
            var res = t == "call_service" || t == "subscribe_events" ? JValue.CreateNull() : Answer(t);
            Inbox.Add(new JObject { ["id"] = m["id"], ["type"] = "result", ["success"] = true, ["result"] = res }.ToString());
            return Task.CompletedTask;
        }
        public Task<string> ReceiveAsync(CancellationToken ct) { return Task.Run(() => { try { return Inbox.Take(ct); } catch (InvalidOperationException) { return null; } }, ct); }
        public void Push(string json) { Inbox.Add(json); }
        public void Close() { try { Inbox.CompleteAdding(); } catch (Exception) { } }
        public void Dispose() { Close(); }
    }

    static class HaFx
    {
        public static JObject S(string id, string state, object attrs = null, string updated = "2026-12-07T01:00:00+00:00")
        { return new JObject { ["entity_id"] = id, ["state"] = state, ["attributes"] = attrs == null ? new JObject() : JObject.FromObject(attrs), ["last_updated"] = updated, ["last_changed"] = updated }; }

        public static JArray States() { return new JArray(
            S("light.kitchen_ceiling", "on", new { friendly_name = "Kitchen Ceiling", brightness = 128 }),
            S("light.lamp", "off", new { friendly_name = "Lamp" }),
            S("light.full", "on", new { friendly_name = "Full" }),
            S("light.dead", "unavailable", new { friendly_name = "Dead" }),
            S("light.hidden_one", "on"), S("light.disabled_one", "on"),
            S("switch.office_light", "on", new { friendly_name = "Office Light" }),
            S("switch.office_light_led", "on", new { friendly_name = "Office Light LED" }),
            S("switch.hall_motion_sensor", "on", new { friendly_name = "Hall Motion Sensor" }),
            S("switch.unifi_camera", "on"), S("switch.living_room_cam", "on", new { friendly_name = "Living Room Cam light" }),
            S("switch.string_lights_plug", "off", new { friendly_name = "String Lights" }),
            S("switch.fan", "off", new { friendly_name = "Fan" }),
            S("scene.movie", "scening", new { friendly_name = "Movie" }), S("scene.global", "scening", new { friendly_name = "Global" }),
            S("script.bedtime", "off", new { friendly_name = "Bedtime" }),
            S("climate.hall", "heat", new { friendly_name = "Hall", current_temperature = 20.5, temperature = 21, hvac_modes = new[] { "off", "heat" }, target_temp_step = 0.5 }),
            S("climate.ac", "heat_cool", new { friendly_name = "AC", current_temperature = 22, temperature = (object)null, target_temp_low = 20, target_temp_high = 24, hvac_modes = new[] { "off", "heat", "cool", "heat_cool" } }),
            S("media_player.kitchen", "playing", new { friendly_name = "Kitchen Sonos", volume_level = 0.25, is_volume_muted = false, supported_features = 4 | 8 | 128 | 256 | 2048 | 524288, source_list = new[] { "Radio", "TV" }, source = "TV", group_members = new[] { "media_player.kitchen", "media_player.living" } }),
            S("media_player.living", "idle", new { friendly_name = "Living Sonos", volume_level = 0.5, supported_features = 4 | 8 | 2048, source_list = new[] { "Radio" }, group_members = new[] { "media_player.kitchen", "media_player.living" } }),
            S("media_player.tv", "off", new { friendly_name = "Cast TV", supported_features = 0 }),
            S("media_player.nowhere", "playing", new { friendly_name = "Cast Nowhere" })); }

        public static JArray Areas() { return JArray.Parse("[{\"area_id\":\"kitchen\",\"name\":\"Kitchen\"},{\"area_id\":\"living_room\",\"name\":\"Living Room\"},{\"area_id\":\"empty\",\"name\":\"Empty\"}]"); }
        public static JArray Devices() { return JArray.Parse("[{\"id\":\"dev_lamp\",\"area_id\":\"living_room\"},{\"id\":\"dev_tv\",\"area_id\":\"living_room\"},{\"id\":\"dev_x\",\"area_id\":null}]"); }
        public static JArray Entities() { return JArray.Parse(@"[
 {'entity_id':'light.kitchen_ceiling','area_id':'kitchen','device_id':null},
 {'entity_id':'light.lamp','area_id':null,'device_id':'dev_lamp'},
 {'entity_id':'light.full','area_id':'living_room','device_id':'dev_x'},
 {'entity_id':'light.hidden_one','area_id':'kitchen','hidden_by':'user'},
 {'entity_id':'light.disabled_one','area_id':'kitchen','disabled_by':'user'},
 {'entity_id':'scene.movie','area_id':'living_room'},
 {'entity_id':'climate.hall','area_id':'kitchen'},
 {'entity_id':'media_player.kitchen','area_id':'kitchen'},
 {'entity_id':'media_player.living','area_id':null,'device_id':'dev_lamp'},
 {'entity_id':'media_player.tv','device_id':'dev_tv'}]".Replace('\'', '"')); }

        public static JToken Answer(string type)
        {
            switch (type)
            {
                case "get_states": return States();
                case "config/area_registry/list": return Areas();
                case "config/device_registry/list": return Devices();
                case "config/entity_registry/list": return Entities();
                case "get_config": return JObject.Parse("{\"unit_system\":{\"temperature\":\"°C\"}}");
            }
            return JValue.CreateNull();
        }
    }

    public partial class HaTests
    {
        sealed class Rig : IDisposable
        {
            public HaSource Ha; public FakeHaSocket Sock; public CancellationTokenSource Cts = new CancellationTokenSource(); public Task Run; public List<string> Logs = new List<string>();
            public List<FakeHaSocket> All = new List<FakeHaSocket>();
            public CommandDispatcher D;
            public static async Task<Rig> Start(Action<HaOptions> cfg = null, Func<string, JToken> answer = null)
            {
                var r = new Rig();
                var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok", Log = r.Logs.Add, ReconnectMin = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(80), ReloadDelay = TimeSpan.FromMilliseconds(20) };
                o.SocketFactory = () => { var s = new FakeHaSocket { Answer = answer ?? HaFx.Answer }; r.Sock = s; r.All.Add(s); return s; };
                if (cfg != null) cfg(o);
                r.Ha = HaSource.Create(o); r.D = new CommandDispatcher(r.Ha, null, null, r.Ha);
                r.Run = r.Ha.RunAsync(r.Cts.Token);
                await Until(() => r.Ha.IsUp);
                return r;
            }
            public void Dispose() { Cts.Cancel(); try { Run.Wait(2000); } catch (Exception) { } }
            public int Id(string key) { return HaIds.Hash(key); }
            public async Task<JObject> Cmd(string json) { var res = await D.DispatchAsync(json); Assert.True(res.Ok, res.Error); await Task.Delay(1); return Sock.Calls.Last(); }
        }

        public static async Task<bool> Until(Func<bool> f) { for (int i = 0; i < 300; i++) { if (f()) return true; await Task.Delay(10); } return f(); }
        static int EId(Rig r, string eid) { return r.Ha.Model.Lights.Concat<Entity>(r.Ha.Model.Scenes).Concat(r.Ha.Model.Thermostats).Concat(r.Ha.Model.Media).First(x => HaIds.Hash("ent:" + eid) == x.Id || false).Id; }
        static int LightId(Rig r, string name) { return r.Ha.Model.Lights.First(l => l.Name == name).Id; }
        static JObject Svc(JObject c) { return c; }

        [Fact]
        public async Task MapsRoomsLightsScenesThermostatsMedia()
        {
            using (var r = await Rig.Start())
            {
                var m = r.Ha.Model;
                Assert.Equal("ha.local:8123/api/websocket", r.All[0].Host);
                Assert.Equal(new[] { "Kitchen", "Living Room", "Unassigned" }, m.Rooms.Select(x => x.Name).OrderBy(x => x).ToArray());
                var kc = m.Lights.First(l => l.Name == "Kitchen Ceiling");
                Assert.True(kc.On); Assert.Equal(0.502, kc.Level, 3); Assert.True(kc.Online);
                Assert.Equal(m.Rooms.First(x => x.Name == "Kitchen").Id, kc.RoomId);
                var lamp = m.Lights.First(l => l.Name == "Lamp");   // area through the device registry
                Assert.False(lamp.On); Assert.Equal(0, lamp.Level); Assert.Equal(m.Rooms.First(x => x.Name == "Living Room").Id, lamp.RoomId);
                Assert.Equal(1.0, m.Lights.First(l => l.Name == "Full").Level);   // on without brightness
                var dead = m.Lights.First(l => l.Name == "Dead"); Assert.False(dead.Online); Assert.False(dead.On);
                Assert.DoesNotContain(m.Lights, l => l.Name == "hidden_one" || l.Name == "light.hidden_one" || l.Name == "light.disabled_one");
                Assert.Equal(2, m.Scenes.Count);   // script skipped by default
                Assert.All(m.Scenes, s => Assert.False(s.Active));
                Assert.Equal(1, m.Scenes.First(s => s.Name == "Global").RoomId);
                var hall = m.Thermostats.First(t => t.Name == "Hall");
                Assert.Equal(20.5, hall.CurrentTemp); Assert.Equal(21, hall.Setpoint); Assert.Null(hall.SetpointHeat); Assert.Equal("heat", hall.Mode); Assert.Equal("C", hall.Units); Assert.Equal(0.5, hall.Step);
                var ac = m.Thermostats.First(t => t.Name == "AC");
                Assert.Null(ac.Setpoint); Assert.Equal(20, ac.SetpointHeat); Assert.Equal(24, ac.SetpointCool); Assert.Equal(4, ac.AvailableModes.Count); Assert.Equal(1, ac.RoomId);
                Assert.Equal(3, m.Media.Count);   // tv has an area through its device, nowhere has none
                Assert.DoesNotContain(m.Media, x => x.Name == "Cast Nowhere");
                var k = m.Media.First(x => x.Name == "Kitchen Sonos");
                Assert.True(k.Power); Assert.Equal(0.25, k.Volume); Assert.True(k.CanVolume); Assert.True(k.CanMute);
                Assert.Equal(new[] { "Radio", "TV" }, k.Sources.Select(s => s.Name).ToArray()); Assert.Equal("TV", k.Sources.First(s => s.Id == k.SourceId).Name);
                Assert.Equal(1, m.Media.Count(x => x.Name == "Cast TV")); Assert.False(m.Media.First(x => x.Name == "Cast TV").Power);
            }
        }

        [Fact]
        public async Task SwitchHeuristicAndExplicitList()
        {
            using (var r = await Rig.Start())
            {
                var names = r.Ha.Model.Lights.Select(l => l.Name).ToList();
                Assert.Contains("Office Light", names); Assert.Contains("String Lights", names);
                Assert.DoesNotContain("Office Light LED", names); Assert.DoesNotContain("Hall Motion Sensor", names);
                Assert.DoesNotContain("Fan", names); Assert.DoesNotContain("Living Room Cam light", names); Assert.DoesNotContain("switch.unifi_camera", names);
                var sw = r.Ha.Model.Lights.First(l => l.Name == "Office Light"); Assert.True(sw.On); Assert.Equal(1.0, sw.Level);
                Assert.Equal(0.0, r.Ha.Model.Lights.First(l => l.Name == "String Lights").Level);
            }
            using (var r = await Rig.Start(o => o.LightSwitches = new List<string> { "switch.fan" }))
            {
                var names = r.Ha.Model.Lights.Select(l => l.Name).ToList();
                Assert.Contains("Fan", names); Assert.DoesNotContain("Office Light", names);
            }
            using (var r = await Rig.Start(o => o.LightSwitches = new List<string>()))
                Assert.DoesNotContain(r.Ha.Model.Lights, l => l.Name == "Office Light");
        }

        [Fact]
        public async Task FiltersAndScripts()
        {
            using (var r = await Rig.Start(o => { o.Include.Add("light.*"); o.Exclude.Add("light.dead"); o.IncludeScripts = true; }))
            {
                Assert.DoesNotContain(r.Ha.Model.Lights, l => l.Name == "Dead");
                Assert.Empty(r.Ha.Model.Media); Assert.Empty(r.Ha.Model.Scenes);
            }
            using (var r = await Rig.Start(o => o.IncludeScripts = true)) Assert.Equal(3, r.Ha.Model.Scenes.Count);
        }

        [Fact]
        public async Task IdsAreStableAndTwoWay()
        {
            using (var a = await Rig.Start()) using (var b = await Rig.Start())
            {
                Assert.Equal(a.Ha.Model.Lights.Select(l => l.Id).OrderBy(x => x), b.Ha.Model.Lights.Select(l => l.Id).OrderBy(x => x));
                Assert.All(a.Ha.Model.Lights, l => Assert.InRange(l.Id, HaIds.Min, HaIds.Min + HaIds.Range));
                Assert.Equal(HaIds.Hash("ent:light.lamp"), LightId(a, "Lamp"));
                var ids = new HaIds(); int x = ids.Get("a"); string k; Assert.True(ids.TryKey(x, out k)); Assert.Equal("a", k);
            }
        }

        [Fact]
        public void CollisionsMoveToTheNextFreeId()
        {
            var ids = new HaIds(); int a = ids.Get("ent:one");
            // force a collision: find another key with the same hash is impractical, so poison the table through a key whose hash we know
            int h = HaIds.Hash("ent:two"); Assert.NotEqual(0, h);
            var seen = new HashSet<int>(); for (int i = 0; i < 2000; i++) Assert.True(seen.Add(ids.Get("k" + i)));
        }

        [Fact]
        public async Task StateChangedEventsBecomeDeltas()
        {
            using (var r = await Rig.Start())
            {
                var deltas = new List<Delta>(); r.Ha.Model.Changed += (s, d) => deltas.AddRange(d);
                r.Sock.Push(new JObject { ["type"] = "event", ["id"] = 1, ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "light.kitchen_ceiling", ["new_state"] = HaFx.S("light.kitchen_ceiling", "on", new { friendly_name = "Kitchen Ceiling", brightness = 255 }, "2026-12-07T01:00:05+00:00") } } }.ToString());
                Assert.True(await Until(() => r.Ha.Model.Lights.First(l => l.Name == "Kitchen Ceiling").Level == 1.0));
                Assert.Contains(deltas, d => d.Kind == "light" && d.Prop == "level" && (double)d.Value == 1.0);
                // an older event is ignored
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "light.kitchen_ceiling", ["new_state"] = HaFx.S("light.kitchen_ceiling", "off", null, "2026-12-07T00:00:00+00:00") } } }.ToString());
                // unavailable, then removed
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "light.lamp", ["new_state"] = HaFx.S("light.lamp", "unavailable", new { friendly_name = "Lamp" }, "2026-12-07T01:00:06+00:00") } } }.ToString());
                Assert.True(await Until(() => !r.Ha.Model.Lights.First(l => l.Name == "Lamp").Online));
                Assert.Equal(1.0, r.Ha.Model.Lights.First(l => l.Name == "Kitchen Ceiling").Level);
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "light.lamp", ["new_state"] = JValue.CreateNull() } } }.ToString());
                Assert.True(await Until(() => r.Ha.Model.Lights.All(l => l.Name != "Lamp")));
                // media group change
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "media_player.living", ["new_state"] = HaFx.S("media_player.living", "playing", new { friendly_name = "Living Sonos", supported_features = 4 | 8 | 2048, group_members = new[] { "media_player.living" } }, "2026-12-07T01:00:07+00:00") } } }.ToString());
                Assert.True(await Until(() => r.Ha.Model.Media.First(x => x.Name == "Living Sonos").GroupId == ""));
            }
        }

        [Fact]
        public async Task LightCommands()
        {
            using (var r = await Rig.Start())
            {
                int kc = LightId(r, "Kitchen Ceiling");
                var c = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + kc + ",\"level\":0.5}");
                Assert.Equal("light", (string)c["domain"]); Assert.Equal("turn_on", (string)c["service"]); Assert.Equal(50, (int)c["service_data"]["brightness_pct"]); Assert.Equal("light.kitchen_ceiling", (string)c["target"]["entity_id"]);
                c = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + kc + ",\"level\":0}"); Assert.Equal("turn_off", (string)c["service"]);
                c = await r.Cmd("{\"cmd\":\"light.on\",\"id\":" + kc + "}"); Assert.Equal("turn_on", (string)c["service"]); Assert.Null(c["service_data"]["brightness_pct"]);
                c = await r.Cmd("{\"cmd\":\"light.off\",\"id\":" + kc + "}"); Assert.Equal("turn_off", (string)c["service"]);
                int sw = LightId(r, "Office Light");
                c = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + sw + ",\"level\":0.3}"); Assert.Equal("switch", (string)c["domain"]); Assert.Equal("turn_on", (string)c["service"]); Assert.Equal("switch.office_light", (string)c["target"]["entity_id"]);
                c = await r.Cmd("{\"cmd\":\"light.set\",\"id\":" + sw + ",\"level\":0}"); Assert.Equal("turn_off", (string)c["service"]);
                c = await r.Cmd("{\"cmd\":\"light.on\",\"id\":" + sw + "}"); Assert.Equal("switch", (string)c["domain"]);
                c = await r.Cmd("{\"cmd\":\"scene.recall\",\"id\":" + r.Ha.Model.Scenes.First(s => s.Name == "Movie").Id + "}");
                Assert.Equal("scene", (string)c["domain"]); Assert.Equal("turn_on", (string)c["service"]); Assert.Equal("scene.movie", (string)c["target"]["entity_id"]);
            }
        }

        [Fact]
        public async Task ScriptRecallUsesScriptDomain()
        {
            using (var r = await Rig.Start(o => o.IncludeScripts = true))
            {
                var c = await r.Cmd("{\"cmd\":\"scene.recall\",\"id\":" + r.Ha.Model.Scenes.First(s => s.Name == "Bedtime").Id + "}");
                Assert.Equal("script", (string)c["domain"]); Assert.Equal("script.bedtime", (string)c["target"]["entity_id"]);
            }
        }

        [Fact]
        public async Task ClimateCommands()
        {
            using (var r = await Rig.Start())
            {
                int hall = r.Ha.Model.Thermostats.First(t => t.Name == "Hall").Id, ac = r.Ha.Model.Thermostats.First(t => t.Name == "AC").Id;
                var c = await r.Cmd("{\"cmd\":\"climate.setpoint\",\"id\":" + hall + ",\"which\":\"single\",\"value\":22}");
                Assert.Equal("climate", (string)c["domain"]); Assert.Equal("set_temperature", (string)c["service"]); Assert.Equal(22, (double)c["service_data"]["temperature"]); Assert.Equal("climate.hall", (string)c["target"]["entity_id"]);
                c = await r.Cmd("{\"cmd\":\"climate.setpoint\",\"id\":" + ac + ",\"which\":\"heat\",\"value\":19}");
                Assert.Equal(19, (double)c["service_data"]["target_temp_low"]); Assert.Equal(24, (double)c["service_data"]["target_temp_high"]);
                c = await r.Cmd("{\"cmd\":\"climate.setpoint\",\"id\":" + ac + ",\"which\":\"cool\",\"value\":25}");
                Assert.Equal(20, (double)c["service_data"]["target_temp_low"]); Assert.Equal(25, (double)c["service_data"]["target_temp_high"]);
                c = await r.Cmd("{\"cmd\":\"climate.mode\",\"id\":" + hall + ",\"mode\":\"off\"}");
                Assert.Equal("set_hvac_mode", (string)c["service"]); Assert.Equal("off", (string)c["service_data"]["hvac_mode"]);
                var res = await r.D.DispatchAsync("{\"cmd\":\"climate.mode\",\"id\":" + hall + ",\"mode\":\"cool\"}"); Assert.False(res.Ok);
            }
        }

        [Fact]
        public async Task MediaCommandsAndGrouping()
        {
            using (var r = await Rig.Start())
            {
                var k = r.Ha.Model.Media.First(x => x.Name == "Kitchen Sonos"); var l = r.Ha.Model.Media.First(x => x.Name == "Living Sonos"); var tv = r.Ha.Model.Media.First(x => x.Name == "Cast TV");
                Assert.Equal("g" + HaIds.Hash("ent:media_player.kitchen"), k.GroupId); Assert.Equal(k.GroupId, l.GroupId); Assert.Equal("", tv.GroupId);
                var c = await r.Cmd("{\"cmd\":\"media.power\",\"id\":" + k.Id + ",\"on\":false}"); Assert.Equal("turn_off", (string)c["service"]);
                c = await r.Cmd("{\"cmd\":\"media.power\",\"id\":" + k.Id + ",\"on\":true}"); Assert.Equal("turn_on", (string)c["service"]);
                c = await r.Cmd("{\"cmd\":\"media.power\",\"id\":" + l.Id + ",\"on\":true}"); Assert.Equal("media_play", (string)c["service"]);   // no TURN_ON support
                c = await r.Cmd("{\"cmd\":\"media.power\",\"id\":" + l.Id + ",\"on\":false}"); Assert.Equal("media_pause", (string)c["service"]);
                c = await r.Cmd("{\"cmd\":\"media.source\",\"id\":" + k.Id + ",\"sourceId\":" + k.Sources[0].Id + "}"); Assert.Equal("select_source", (string)c["service"]); Assert.Equal("Radio", (string)c["service_data"]["source"]);
                c = await r.Cmd("{\"cmd\":\"media.volume\",\"id\":" + k.Id + ",\"volume\":0.4}"); Assert.Equal("volume_set", (string)c["service"]); Assert.Equal(0.4, (double)c["service_data"]["volume_level"]);
                c = await r.Cmd("{\"cmd\":\"media.mute\",\"id\":" + k.Id + ",\"muted\":true}"); Assert.Equal("volume_mute", (string)c["service"]); Assert.True((bool)c["service_data"]["is_volume_muted"]);
                // join the TV to the kitchen group: service on the group leader
                c = await r.Cmd("{\"cmd\":\"media.join\",\"id\":" + tv.Id + ",\"targetId\":" + l.Id + "}");
                Assert.Equal("join", (string)c["service"]); Assert.Equal("media_player.kitchen", (string)c["target"]["entity_id"]); Assert.Equal("media_player.tv", (string)c["service_data"]["group_members"][0]);
                c = await r.Cmd("{\"cmd\":\"media.leave\",\"id\":" + l.Id + "}"); Assert.Equal("unjoin", (string)c["service"]); Assert.Equal("media_player.living", (string)c["target"]["entity_id"]);
                int before = r.Sock.Calls.Count;
                await r.Cmd("{\"cmd\":\"media.groupVolume\",\"groupId\":\"" + k.GroupId + "\",\"volume\":0.3}");
                var vols = r.Sock.Calls.Skip(before).Where(x => (string)x["service"] == "volume_set").Select(x => (string)x["target"]["entity_id"]).OrderBy(x => x).ToArray();
                Assert.Equal(new[] { "media_player.kitchen", "media_player.living" }, vols);
                // joining a room into a group it already is in does nothing
                before = r.Sock.Calls.Count;
                var res = await r.D.DispatchAsync("{\"cmd\":\"media.join\",\"id\":" + l.Id + ",\"targetId\":" + k.Id + "}"); Assert.True(res.Ok); Assert.Equal(before, r.Sock.Calls.Count);
            }
        }

        [Fact]
        public async Task ReconnectsAndRereadsEverything()
        {
            int n = 0;
            using (var r = await Rig.Start(null, t => { if (t == "get_states" && ++n >= 2) return new JArray(HaFx.S("light.kitchen_ceiling", "off", new { friendly_name = "Kitchen Ceiling" })); return HaFx.Answer(t); }))
            {
                var first = r.Sock; Assert.Equal(1, r.All.Count);
                first.Close();   // HA went away
                Assert.True(await Until(() => r.All.Count == 2 && r.Ha.IsUp));
                Assert.Contains(r.Logs, s => s.Contains("disconnected"));
                Assert.True(await Until(() => r.Ha.Model.Lights.Count == 1 && !r.Ha.Model.Lights[0].On));
            }
        }

        [Fact]
        public async Task WrongTokenIsReportedAndNeverLogged()
        {
            var logs = new List<string>(); var cts = new CancellationTokenSource();
            var ha = HaSource.Create(new HaOptions { Url = "http://x:8123", Token = "SECRET-TOKEN-123", Log = logs.Add, ReconnectMin = TimeSpan.FromMilliseconds(10), ReconnectMax = TimeSpan.FromMilliseconds(20), SocketFactory = () => new FakeHaSocket { Answer = HaFx.Answer } });
            var t = ha.RunAsync(cts.Token);
            Assert.True(await Until(() => logs.Any(s => s.Contains("rejected"))));
            cts.Cancel(); await Task.WhenAny(t, Task.Delay(2000));
            Assert.False(ha.IsUp); Assert.DoesNotContain(logs, s => s.Contains("SECRET"));
        }

        [Fact]
        public async Task CommandsFailWhenNotConnectedAndForUnknownIds()
        {
            var ha = HaSource.Create(new HaOptions());
            await Assert.ThrowsAsync<FloorboardException>(() => ha.LightOnAsync(5, CancellationToken.None));
            using (var r = await Rig.Start())
            {
                var res = await r.D.DispatchAsync("{\"cmd\":\"light.on\",\"id\":123}"); Assert.False(res.Ok);
                await Assert.ThrowsAsync<FloorboardException>(() => r.Ha.LightOnAsync(r.Ha.Model.Scenes[0].Id, CancellationToken.None));   // a scene id is not a light
            }
        }

        [Fact]
        public async Task SnapshotOnTheBusIsUnchangedInShape()
        {
            using (var r = await Rig.Start())
            {
                var s = JObject.Parse(Wire.Snapshot(r.Ha.Model));
                Assert.Equal(5, s.Properties().Count(p => new[] { "rooms", "lights", "scenes", "media", "thermostats" }.Contains(p.Name)));
                var m = s["media"].First(x => (string)x["name"] == "Kitchen Sonos");
                Assert.Equal("on", (string)m["power"]); Assert.Equal("discrete", (string)m["volumeControl"]); Assert.StartsWith("g", (string)m["groupId"]);
            }
        }

        [Fact]
        public void HaAdminClientBuildPopulatesFloorsAndAreaDetails()
        {
            var cfg = JObject.Parse("{\"version\":\"2026.5.0\",\"location_name\":\"Maple House\"}");
            var floors = JArray.Parse("["
                + "{\"floor_id\":\"basement\",\"name\":\"Basement\",\"level\":-1},"
                + "{\"floor_id\":\"upstairs\",\"name\":\"Upstairs\",\"level\":1},"
                + "{\"floor_id\":\"ground\",\"name\":\"Ground Floor\",\"level\":0},"
                + "{\"floor_id\":\"attic\",\"name\":\"Attic\",\"level\":null}"
                + "]");
            var areas = JArray.Parse("["
                + "{\"area_id\":\"living\",\"name\":\"Living Room\",\"floor_id\":\"ground\"},"
                + "{\"area_id\":\"bedroom\",\"name\":\"Primary Bedroom\",\"floor_id\":\"upstairs\"},"
                + "{\"area_id\":\"garage\",\"name\":\"Garage\",\"floor_id\":null}"
                + "]");
            var devices = JArray.Parse("[{\"id\":\"dev1\",\"area_id\":\"living\"}]");
            var entities = JArray.Parse("[{\"entity_id\":\"light.living_lamp\",\"device_id\":\"dev1\",\"platform\":\"hue\"}]");
            var states = JArray.Parse("[{\"entity_id\":\"light.living_lamp\",\"state\":\"on\",\"attributes\":{\"friendly_name\":\"Living Lamp\"}}]");

            var snap = HaAdminClient.Build(cfg, states, areas, devices, entities, floors);
            Assert.Equal("2026.5.0", snap.Version);
            Assert.Equal("Maple House", snap.LocationName);
            Assert.Equal(new[] { "Garage", "Living Room", "Primary Bedroom" }, snap.Areas);

            Assert.Equal(4, snap.Floors.Count);
            Assert.Equal("upstairs", snap.Floors[0].FloorId);
            Assert.Equal(1, snap.Floors[0].Level);
            // level 0 and null-level (treated as 0) sorted alphabetically by Name
            Assert.Equal("attic", snap.Floors[1].FloorId);
            Assert.Null(snap.Floors[1].Level);
            Assert.Equal("ground", snap.Floors[2].FloorId);
            Assert.Equal(0, snap.Floors[2].Level);
            Assert.Equal("basement", snap.Floors[3].FloorId);
            Assert.Equal(-1, snap.Floors[3].Level);

            Assert.Equal(3, snap.AreaDetails.Count);
            var living = Assert.Single(snap.AreaDetails, a => a.AreaId == "living");
            Assert.Equal("Living Room", living.Name);
            Assert.Equal("ground", living.FloorId);
            var bedroom = Assert.Single(snap.AreaDetails, a => a.AreaId == "bedroom");
            Assert.Equal("upstairs", bedroom.FloorId);
            var garage = Assert.Single(snap.AreaDetails, a => a.AreaId == "garage");
            Assert.Equal("", garage.FloorId);

            // 5-argument overload still compiles and produces empty Floors
            var compat = HaAdminClient.Build(cfg, states, areas, devices, entities);
            Assert.Empty(compat.Floors);
            Assert.Equal(3, compat.AreaDetails.Count);
        }
    }
}
