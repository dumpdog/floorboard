using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Floorboard.Core.Tests.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Security
{
    public class SecurityTests
    {
        const string Code = "4821";

        static JToken Answer(string type)
        {
            switch (type)
            {
                case "get_states": return new JArray(
                    HaFx.S("light.lamp", "off", new { friendly_name = "Lamp" }),
                    HaFx.S("camera.front_door", "recording", new { friendly_name = "Front Door", supported_features = 2 }),
                    HaFx.S("camera.garage", "unavailable", new { friendly_name = "Garage Cam" }),
                    HaFx.S("camera.low_res", "idle", new { friendly_name = "Front Door Low" }),
                    HaFx.S("alarm_control_panel.house", "disarmed", new { friendly_name = "House", supported_features = 1 | 2 | 4 | 8 | 32, code_format = "number", code_arm_required = false, changed_by = "Keypad 1" }),
                    HaFx.S("alarm_control_panel.shed", "weird", new { friendly_name = "Shed", supported_features = 2 }),
                    HaFx.S("binary_sensor.back_door", "on", new { friendly_name = "Back Door", device_class = "door" }),
                    HaFx.S("binary_sensor.hall_motion", "off", new { friendly_name = "Hall Motion" }),
                    HaFx.S("binary_sensor.window_two", "unavailable", new { friendly_name = "Window Two", device_class = "window" }),
                    HaFx.S("binary_sensor.battery_low", "off", new { friendly_name = "Battery", device_class = "battery" }),
                    HaFx.S("binary_sensor.plain", "on", new { friendly_name = "Plain" }));
                case "config/area_registry/list": return JArray.Parse("[{\"area_id\":\"hall\",\"name\":\"Hall\"},{\"area_id\":\"yard\",\"name\":\"Yard\"}]");
                case "config/device_registry/list": return JArray.Parse("[{\"id\":\"dev_cam\",\"area_id\":\"yard\"}]");
                case "config/entity_registry/list": return JArray.Parse(@"[
 {'entity_id':'camera.front_door','device_id':'dev_cam'},
 {'entity_id':'camera.low_res','hidden_by':'integration'},
 {'entity_id':'alarm_control_panel.house','area_id':'hall'},
 {'entity_id':'binary_sensor.back_door','area_id':'hall'},
 {'entity_id':'binary_sensor.hall_motion','area_id':'hall','device_class':null,'original_device_class':'motion'},
 {'entity_id':'binary_sensor.plain','area_id':'hall','device_class':'occupancy'}]".Replace('\'', '"'));
                case "get_config": return JObject.Parse("{\"unit_system\":{\"temperature\":\"C\"}}");
            }
            return JValue.CreateNull();
        }

        sealed class Rig : IDisposable
        {
            public HaSource Ha; public FakeHaSocket Sock; public CancellationTokenSource Cts = new CancellationTokenSource(); public Task Run; public List<string> Logs = new List<string>();
            public CommandDispatcher D; public List<string> Fetched = new List<string>();
            public static async Task<Rig> Start(Action<HaOptions> cfg = null, Func<JObject, string> fail = null)
            {
                var r = new Rig();
                var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok", Log = r.Logs.Add, ReconnectMin = TimeSpan.FromMilliseconds(20), ReloadDelay = TimeSpan.FromMilliseconds(20) };
                o.SocketFactory = () => { var s = new FakeHaSocket { Answer = Answer, FailService = fail }; r.Sock = s; return s; };
                if (cfg != null) cfg(o);
                r.Ha = HaSource.Create(o); r.D = new CommandDispatcher(r.Ha, null, null, r.Ha);
                r.Run = r.Ha.RunAsync(r.Cts.Token);
                Assert.True(await HaTests.Until(() => r.Ha.IsUp));
                return r;
            }
            public void Dispose() { Cts.Cancel(); try { Run.Wait(2000); } catch (Exception) { } }
            public AlarmPanel House { get { return Ha.Model.Alarms.First(a => a.Name == "House"); } }
        }

        [Fact]
        public async Task MapsCamerasAlarmsAndSensors()
        {
            using (var r = await Rig.Start())
            {
                var m = r.Ha.Model;
                Assert.Equal(new[] { "Front Door", "Garage Cam" }, m.Cameras.Select(c => c.Name).OrderBy(x => x).ToArray());   // hidden low_res skipped
                var fd = m.Cameras.First(c => c.Name == "Front Door");
                Assert.Equal("recording", fd.State); Assert.True(fd.Online); Assert.True(fd.Stream);
                Assert.Equal(m.Rooms.First(x => x.Name == "Yard").Id, fd.RoomId);   // area through the device
                Assert.Equal("/api/camera/" + fd.Id + "/snapshot", fd.Props()["snapshotUrl"]); Assert.Equal("/api/camera/" + fd.Id + "/mjpeg", fd.Props()["streamUrl"]);
                var g = m.Cameras.First(c => c.Name == "Garage Cam"); Assert.False(g.Online); Assert.Equal("unavailable", g.State); Assert.False(g.Stream); Assert.Equal(HaSource.UnassignedRoomId, g.RoomId);

                var h = r.House;
                Assert.Equal("disarmed", h.State); Assert.Equal("number", h.CodeFormat); Assert.False(h.CodeArmRequired); Assert.Equal("Keypad 1", h.ChangedBy);
                Assert.Equal(new[] { "away", "home", "night", "vacation" }, h.Modes.ToArray());   // TRIGGER (8) is not a mode
                Assert.Equal(m.Rooms.First(x => x.Name == "Hall").Id, h.RoomId);
                var shed = m.Alarms.First(a => a.Name == "Shed"); Assert.Equal("unavailable", shed.State); Assert.False(shed.Online); Assert.Null(shed.CodeFormat); Assert.True(shed.CodeArmRequired); Assert.Null(shed.ChangedBy);

                Assert.Equal(new[] { "Back Door", "Hall Motion", "Plain", "Window Two" }, m.Sensors.Select(s => s.Name).OrderBy(x => x).ToArray());   // battery class skipped
                Assert.Equal("door", m.Sensors.First(s => s.Name == "Back Door").Class); Assert.True(m.Sensors.First(s => s.Name == "Back Door").On);
                Assert.Equal("motion", m.Sensors.First(s => s.Name == "Hall Motion").Class);        // registry original_device_class
                Assert.Equal("occupancy", m.Sensors.First(s => s.Name == "Plain").Class);            // registry device_class
                Assert.False(m.Sensors.First(s => s.Name == "Window Two").Online);
                var bd = m.Sensors.First(s => s.Name == "Back Door");
                Assert.Equal("binary_sensor.back_door", bd.EntityId); Assert.Equal(new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), bd.Changed);   // v1.10
                Assert.Equal("binary_sensor.back_door", bd.Props()["entityId"]);
            }
        }

        [Fact]
        public async Task SnapshotCarriesTheThreeArraysAndNoCode()
        {
            using (var r = await Rig.Start())
            {
                var j = JObject.Parse(Wire.Snapshot(r.Ha.Model));
                Assert.Equal(2, ((JArray)j["cameras"]).Count); Assert.Equal(2, ((JArray)j["alarms"]).Count); Assert.Equal(4, ((JArray)j["sensors"]).Count);
                var a = ((JArray)j["alarms"]).First(x => (string)x["name"] == "House");
                Assert.Equal("number", (string)a["codeFormat"]); Assert.Equal(JTokenType.Array, a["modes"].Type); Assert.Equal(JTokenType.Null, ((JArray)j["alarms"]).First(x => (string)x["name"] == "Shed")["codeFormat"].Type);
                var s = ((JArray)j["sensors"]).First(x => (string)x["name"] == "Back Door"); Assert.Equal("door", (string)s["class"]); Assert.True((bool)s["on"]);
                Assert.Equal(0, ((JArray)JObject.Parse(Wire.Snapshot(new HomeModel()))["cameras"]).Count);
            }
        }

        [Fact]
        public async Task StateChangesBecomeDeltas()
        {
            using (var r = await Rig.Start())
            {
                var deltas = new List<Delta>(); r.Ha.Model.Changed += (seq, d) => { lock (deltas) deltas.AddRange(d); };
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "alarm_control_panel.house", ["new_state"] = HaFx.S("alarm_control_panel.house", "armed_away", new { friendly_name = "House", supported_features = 1 | 2 | 4 | 8 | 32, code_format = "number", code_arm_required = false, changed_by = "Keypad 1" }, "2026-12-07T02:00:00+00:00") } } }.ToString());
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "binary_sensor.back_door", ["new_state"] = HaFx.S("binary_sensor.back_door", "off", new { friendly_name = "Back Door", device_class = "door" }, "2026-12-07T02:00:00+00:00") } } }.ToString());
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "camera.front_door", ["new_state"] = HaFx.S("camera.front_door", "idle", new { friendly_name = "Front Door", supported_features = 2 }, "2026-12-07T02:00:00+00:00") } } }.ToString());
                Assert.True(await HaTests.Until(() => { lock (deltas) return deltas.Count >= 3; }));
                lock (deltas)
                {
                    Assert.Contains(deltas, d => d.Kind == "alarm" && d.Prop == "state" && (string)d.Value == "armed_away");
                    Assert.Contains(deltas, d => d.Kind == "sensor" && d.Prop == "on" && (bool)d.Value == false);
                    Assert.Contains(deltas, d => d.Kind == "camera" && d.Prop == "state" && (string)d.Value == "idle");
                    Assert.Contains(deltas, d => d.Kind == "sensor" && d.Prop == "changed" && (long)d.Value > 0);   // v1.10
                    Assert.Equal(4, deltas.Count);
                }
                var wire = JObject.Parse(Wire.DeltaJson(5, deltas.Take(1)));
                Assert.Equal("alarm", (string)wire["changes"][0]["k"]);
                // removal
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "binary_sensor.back_door", ["new_state"] = null } } }.ToString());
                Assert.True(await HaTests.Until(() => r.Ha.Model.Sensors.All(s => s.Name != "Back Door")));
            }
        }

        [Fact]
        public async Task ArmSendsTheServiceWithTheCode()
        {
            using (var r = await Rig.Start())
            {
                var res = await r.D.DispatchAsync("{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + ",\"mode\":\"away\",\"code\":\"" + Code + "\",\"reqId\":\"q1\"}");
                Assert.True(res.Ok, res.Error); Assert.Equal("q1", res.ReqId);
                var c = r.Sock.Calls.Last();
                Assert.Equal("alarm_control_panel", (string)c["domain"]); Assert.Equal("alarm_arm_away", (string)c["service"]);
                Assert.Equal("alarm_control_panel.house", (string)c["target"]["entity_id"]); Assert.Equal(Code, (string)c["service_data"]["code"]);
                // no code typed: none sent
                res = await r.D.DispatchAsync("{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + ",\"mode\":\"night\"}");
                Assert.True(res.Ok, res.Error); Assert.Null(r.Sock.Calls.Last()["service_data"]["code"]); Assert.Equal("alarm_arm_night", (string)r.Sock.Calls.Last()["service"]);
            }
        }

        [Fact]
        public async Task DisarmSendsTheService()
        {
            using (var r = await Rig.Start())
            {
                var res = await r.D.DispatchAsync("{\"cmd\":\"alarm.disarm\",\"id\":" + r.House.Id + ",\"code\":\"" + Code + "\"}");
                Assert.True(res.Ok, res.Error);
                var c = r.Sock.Calls.Last(); Assert.Equal("alarm_disarm", (string)c["service"]); Assert.Equal(Code, (string)c["service_data"]["code"]);
            }
        }

        [Fact]
        public async Task ValidatesIdsAndModes()
        {
            using (var r = await Rig.Start())
            {
                var shedId = r.Ha.Model.Alarms.First(a => a.Name == "Shed").Id;
                var bad = new[]
                {
                    "{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + ",\"mode\":\"vacation_x\"}",
                    "{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + ",\"mode\":\"custom_bypass\"}",   // not in this panel's modes
                    "{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + "}",
                    "{\"cmd\":\"alarm.arm\",\"id\":" + shedId + ",\"mode\":\"home\"}",
                    "{\"cmd\":\"alarm.arm\",\"id\":12345,\"mode\":\"away\"}",
                    "{\"cmd\":\"alarm.disarm\",\"id\":12345}",
                    "{\"cmd\":\"alarm.disarm\",\"id\":" + r.House.Id + ",\"code\":{\"x\":1}}",
                };
                foreach (var b in bad) Assert.False((await r.D.DispatchAsync(b)).Ok, b);
                Assert.Empty(r.Sock.Calls);
            }
        }

        [Fact]
        public async Task WrongCodeComesBackAsHaMessageAndTheCodeIsNeverLogged()
        {
            // worst case: Home Assistant echoes the code in its message
            using (var r = await Rig.Start(null, c => "Invalid alarm code provided: " + (string)c["service_data"]["code"]))
            {
                var log = new List<string>();
                using (var bus = new PanelBus(r.Ha, log.Add, null, null, r.Ha) { FrameDelayMs = 0 })
                {
                    var client = new CapturingClient(); bus.AddClient(client); bus.Start();
                    await bus.OnCommandAsync(client, "{\"cmd\":\"alarm.disarm\",\"id\":" + r.House.Id + ",\"code\":\"" + Code + "\",\"reqId\":\"d1\"}");
                    Assert.True(await HaTests.Until(() => client.Frames.Count > 0));
                    string msg = string.Join("\n", client.Frames);
                    Assert.Contains("\"type\":\"error\"", msg); Assert.Contains("\"reqId\":\"d1\"", msg); Assert.Contains("Invalid alarm code provided", msg);
                    Assert.DoesNotContain(Code, msg);
                    Assert.Contains(log, l => l.Contains("alarm.disarm rejected"));
                    Assert.DoesNotContain(log.Concat(r.Logs), l => l.Contains(Code));
                    Assert.DoesNotContain(Code, Wire.Snapshot(r.Ha.Model));
                }
            }
            // HA's own message without the code is passed through unchanged
            using (var r = await Rig.Start(null, c => "Invalid code"))
            {
                var res = await r.D.DispatchAsync("{\"cmd\":\"alarm.disarm\",\"id\":" + r.House.Id + ",\"code\":\"" + Code + "\"}");
                Assert.False(res.Ok); Assert.Contains("Invalid code", res.Error); Assert.DoesNotContain(Code, res.Error);
            }
        }

        sealed class CapturingClient : IBusClient
        {
            public List<string> Frames = new List<string>(); public string Name { get { return "t"; } }
            public void Send(string f) { lock (Frames) Frames.Add(f); }
        }

        [Fact]
        public async Task ConfigCanForbidDisarmAndArm()
        {
            using (var r = await Rig.Start(o => o.AllowDisarm = false))
            {
                var res = await r.D.DispatchAsync("{\"cmd\":\"alarm.disarm\",\"id\":" + r.House.Id + ",\"code\":\"" + Code + "\"}");
                Assert.False(res.Ok); Assert.Contains("allowDisarm", res.Error); Assert.DoesNotContain(Code, res.Error);
                Assert.Empty(r.Sock.Calls);
                Assert.True((await r.D.DispatchAsync("{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + ",\"mode\":\"home\"}")).Ok);   // arming still allowed
            }
            using (var r = await Rig.Start(o => o.AllowArm = false))
            {
                var res = await r.D.DispatchAsync("{\"cmd\":\"alarm.arm\",\"id\":" + r.House.Id + ",\"mode\":\"home\"}");
                Assert.False(res.Ok); Assert.Contains("allowArm", res.Error); Assert.Empty(r.Sock.Calls);
            }
        }

        [Fact]
        public async Task SourceWithoutAlarmRejectsTheCommands()
        {
            var d = new CommandDispatcher(new FakeHomeNoSecurity());
            var res = await d.DispatchAsync("{\"cmd\":\"alarm.disarm\",\"id\":1,\"code\":\"" + Code + "\"}");
            Assert.False(res.Ok); Assert.Equal("this source has no alarm", res.Error);
            res = await d.DispatchAsync("{\"cmd\":\"alarm.arm\",\"id\":1,\"mode\":\"away\"}");
            Assert.Equal("this source has no alarm", res.Error);
        }

        sealed class FakeHomeNoSecurity : IHomeControl
        {
            public HomeModel Model { get; } = new HomeModel();
            public Task SetLightLevelAsync(int id, double l, CancellationToken ct) { return Task.CompletedTask; }
            public Task LightOnAsync(int id, CancellationToken ct) { return Task.CompletedTask; }
            public Task LightOffAsync(int id, CancellationToken ct) { return Task.CompletedTask; }
            public Task RecallSceneAsync(int id, CancellationToken ct) { return Task.CompletedTask; }
            public Task MediaPowerAsync(int id, bool on, CancellationToken ct) { return Task.CompletedTask; }
            public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct) { return Task.CompletedTask; }
            public Task SetVolumeAsync(int id, double v, CancellationToken ct) { return Task.CompletedTask; }
            public Task MuteAsync(int id, CancellationToken ct) { return Task.CompletedTask; }
            public Task UnmuteAsync(int id, CancellationToken ct) { return Task.CompletedTask; }
        }

        // ---------------------------------------------------------------- camera routes

        [Theory]
        [InlineData("/api/camera/123456/snapshot", true, 123456, false)]
        [InlineData("/api/camera/9/mjpeg", true, 9, true)]
        [InlineData("/api/camera/9/other", false, 0, false)]
        [InlineData("/api/camera/x/snapshot", false, 0, false)]
        [InlineData("/api/camera/99999999999/snapshot", false, 0, false)]
        [InlineData("/api/camera/9/snapshot/", false, 0, false)]
        [InlineData("/api/camera//snapshot", false, 0, false)]
        [InlineData("/api/cameras/9/snapshot", false, 0, false)]
        public void RouteParsing(string path, bool ok, int id, bool stream)
        {
            int gotId; bool gotStream;
            Assert.Equal(ok, CameraRoute.TryParse(path, out gotId, out gotStream));
            if (ok) { Assert.Equal(id, gotId); Assert.Equal(stream, gotStream); }
        }

        [Fact]
        public async Task CameraIdResolvesOnlyToCurrentCameras()
        {
            using (var r = await Rig.Start())
            {
                string eid; var fd = r.Ha.Model.Cameras.First(c => c.Name == "Front Door");
                Assert.True(r.Ha.TryResolveCamera(fd.Id, out eid)); Assert.Equal("camera.front_door", eid);
                Assert.False(r.Ha.TryResolveCamera(r.House.Id, out eid));                                   // an alarm id
                Assert.False(r.Ha.TryResolveCamera(HaIds.Hash("ent:camera.low_res"), out eid));             // hidden camera
                Assert.False(r.Ha.TryResolveCamera(424242, out eid));
            }
        }

        sealed class Cam : ICameraAccess
        {
            public Func<bool, CameraResponse> Open; public int Opened; public bool Known = true;
            public bool TryResolveCamera(int id, out string e) { e = "camera.x"; return Known && id == 7; }
            public Task<CameraResponse> OpenCameraAsync(string e, bool stream, CancellationToken ct) { Interlocked.Increment(ref Opened); return Task.FromResult(Open(stream)); }
        }

        [Fact]
        public async Task ProxyPipesASnapshotAndAnswers404ForUnknownIds()
        {
            var cam = new Cam { Open = s => new CameraResponse { Status = 200, ContentType = "image/jpeg", Body = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 }) } };
            var p = new CameraProxy(cam); var outp = new MemoryStream(); string type = null;
            Assert.Equal(200, await p.ServeAsync(7, false, t => { type = t; return outp; }, CancellationToken.None));
            Assert.Equal("image/jpeg", type); Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, outp.ToArray());
            Assert.Equal(404, await p.ServeAsync(8, false, t => outp, CancellationToken.None));
            Assert.Equal(404, await new CameraProxy(null).ServeAsync(7, false, t => outp, CancellationToken.None));   // Crestron: no camera access
            Assert.Equal(1, cam.Opened);
        }

        [Fact]
        public async Task ProxyReports502WhenTheBackendFails()
        {
            var p = new CameraProxy(new Cam { Open = s => new CameraResponse { Status = 404, Body = new MemoryStream() } });
            Assert.Equal(502, await p.ServeAsync(7, false, t => { throw new InvalidOperationException("begin must not run"); }, CancellationToken.None));
            p = new CameraProxy(new Cam { Open = s => { throw new IOException("down"); } });
            Assert.Equal(502, await p.ServeAsync(7, true, t => new MemoryStream(), CancellationToken.None));
            Assert.Equal(0, p.ActiveStreams);
        }

        sealed class EndlessStream : Stream
        {
            public override bool CanRead { get { return true; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } } public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) { return ReadAsync(b, o, c).GetAwaiter().GetResult(); }
            public override async Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) { await Task.Delay(10, ct); b[o] = 7; return 1; }
            public override long Seek(long off, SeekOrigin so) { throw new NotSupportedException(); } public override void SetLength(long v) { throw new NotSupportedException(); } public override void Write(byte[] b, int o, int c) { }
        }

        [Fact]
        public async Task StreamsAreLimitedToFourAndStopOnCancel()
        {
            var cam = new Cam { Open = s => new CameraResponse { Status = 200, ContentType = "multipart/x-mixed-replace; boundary=x", Body = new EndlessStream() } };
            var p = new CameraProxy(cam); var cts = new CancellationTokenSource();
            var tasks = Enumerable.Range(0, 4).Select(_ => p.ServeAsync(7, true, t => new MemoryStream(), cts.Token)).ToList();
            Assert.True(await HaTests.Until(() => p.ActiveStreams == 4));
            Assert.Equal(503, await p.ServeAsync(7, true, t => new MemoryStream(), CancellationToken.None));
            Assert.Equal(4, p.ActiveStreams);
            Assert.Equal(404, await p.ServeAsync(9, true, t => new MemoryStream(), CancellationToken.None));   // an unknown id does not use a slot
            cts.Cancel();
            await Task.WhenAll(tasks);
            Assert.Equal(0, p.ActiveStreams);
            // snapshots are not counted
            var snap = new CameraProxy(new Cam { Open = s => new CameraResponse { Status = 200, Body = new MemoryStream(new byte[] { 1 }) } }, 0);
            Assert.Equal(200, await snap.ServeAsync(7, false, t => new MemoryStream(), CancellationToken.None));
            Assert.Equal(503, await snap.ServeAsync(7, true, t => new MemoryStream(), CancellationToken.None));
        }

        [Fact]
        public async Task StreamEndsWhenTheClientStopsReading()
        {
            var cam = new Cam { Open = s => new CameraResponse { Status = 200, Body = new EndlessStream() } };
            var p = new CameraProxy(cam);
            Assert.Equal(200, await p.ServeAsync(7, true, t => new ThrowingOutput(), CancellationToken.None));
            Assert.Equal(0, p.ActiveStreams);
        }

        sealed class ThrowingOutput : Stream
        {
            public override bool CanRead { get { return false; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return true; } }
            public override long Length { get { return 0; } } public override long Position { get { return 0; } set { } }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) { return 0; } public override long Seek(long off, SeekOrigin so) { return 0; } public override void SetLength(long v) { }
            public override void Write(byte[] b, int o, int c) { throw new IOException("client gone"); }
            public override Task WriteAsync(byte[] b, int o, int c, CancellationToken ct) { throw new IOException("client gone"); }
        }

        [Fact]
        public async Task HaSourceFetchesCameraPathsWithEscapedEntityId()
        {
            var paths = new List<string>();
            using (var r = await Rig.Start(o => o.CameraOpen = (path, stream, ct) => { paths.Add(path); return Task.FromResult(new CameraResponse { Status = 200, ContentType = "image/jpeg", Body = new MemoryStream(new byte[] { 9 }) }); }))
            {
                var p = new CameraProxy(r.Ha); var fd = r.Ha.Model.Cameras.First(c => c.Name == "Front Door");
                Assert.Equal(200, await p.ServeAsync(fd.Id, false, t => new MemoryStream(), CancellationToken.None));
                Assert.Equal(200, await p.ServeAsync(fd.Id, true, t => new MemoryStream(), CancellationToken.None));
                Assert.Equal(new[] { "/api/camera_proxy/camera.front_door", "/api/camera_proxy_stream/camera.front_door" }, paths.ToArray());
                Assert.Equal(404, await p.ServeAsync(r.House.Id, false, t => new MemoryStream(), CancellationToken.None));
            }
        }
    
        [Theory]
        [InlineData("Front Door High resolution channel", "Front Door")]
        [InlineData("Dog Cam - Bedroom Low resolution channel", "Dog Cam - Bedroom")]
        [InlineData("Porch Package Camera", "Porch")]
        [InlineData("Driveway", "Driveway")]
        [InlineData("High resolution channel", "High resolution channel")]
        public void Camera_names_drop_the_channel(string raw, string want) { Assert.Equal(want, Floorboard.Core.Ha.HaSource.CameraName(raw)); }
    }
}
