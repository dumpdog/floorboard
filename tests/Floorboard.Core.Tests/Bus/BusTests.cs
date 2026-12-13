using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Bus
{
    public class FrameTests
    {
        [Fact]
        public void ShortMessageIsOneFrame()
        {
            var f = Frames.Encode(5, "{\"a\":1}");
            Assert.Single(f); Assert.Equal("HP1|5|1|1|{\"a\":1}", f[0]);
        }

        [Fact]
        public void LongMessageIsChunkedAt3500AndReassembles()
        {
            var json = "{\"x\":\"" + new string('a', 9000) + "\"}";
            var f = Frames.Encode(9, json);
            Assert.Equal(3, f.Count);
            Assert.All(f, x => Assert.True(x.Length <= "HP1|9|3|3|".Length + 3500));
            Assert.StartsWith("HP1|9|2|3|", f[1]);
            var a = new FrameAssembler(); string res = null;
            foreach (var x in f) res = a.Push(x);
            Assert.Equal(json, res); Assert.False(a.NeedHello);
        }

        [Fact]
        public void PayloadMayContainPipes()
        {
            var a = new FrameAssembler();
            Assert.Equal("a|b|c", a.Push(Frames.Encode(1, "a|b|c")[0]));
        }

        [Fact]
        public void SurrogatePairIsNotSplit()
        {
            var json = new string('a', 3) + "\U0001F600" + new string('b', 3);
            var f = Frames.Encode(1, json, 4);
            var a = new FrameAssembler(); string res = null;
            foreach (var x in f) res = a.Push(x);
            Assert.Equal(json, res);
        }

        [Fact]
        public void NonAsciiIsEscapedForSingleByteSerials()
        {
            var json = "{\"t\":\"“…Famous” ÷ \U0001F600\"}";
            var esc = Frames.EscapeNonAscii(json);
            Assert.DoesNotContain(esc, c => c > 0x7E);
            Assert.Equal("“…Famous” ÷ \U0001F600", (string)Newtonsoft.Json.Linq.JObject.Parse(esc)["t"]);
        }

        [Fact]
        public void GapAndInterleavingRequestHello()
        {
            var f = Frames.Encode(1, new string('z', 8000));
            var a = new FrameAssembler();
            a.Push(f[0]); Assert.Null(a.Push(f[2])); Assert.True(a.NeedHello);
            var b = new FrameAssembler(); b.Push(f[0]); b.Push(Frames.Encode(2, "{}")[0]); Assert.True(b.NeedHello);
            var c = new FrameAssembler(); Assert.Null(c.Push(f[1])); Assert.True(c.NeedHello);   // starts mid-message
        }

        [Fact] public void GarbageIsIgnored() { var a = new FrameAssembler(); Assert.Null(a.Push("hello")); Assert.Null(a.Push("HP1|x|1|1|y")); Assert.False(a.NeedHello); }
    }

    public class DispatchTests
    {
        static (CommandDispatcher d, FakeHome home) Make(FakeHome h = null, IClimateControl climate = null)
        {
            h = h ?? new FakeHome();
            return (new CommandDispatcher(h, null, null, climate), h);
        }
        static Task<DispatchResult> Run(CommandDispatcher d, string j) { return d.DispatchAsync(j); }

        [Fact]
        public async Task HelloCarriesClientType()
        {
            var (d, _) = Make();
            var r = await Run(d, "{\"cmd\":\"hello\",\"client\":\"web\"}");
            Assert.True(r.Ok); Assert.True(r.Hello); Assert.Equal("web", r.ClientType);
        }

        [Fact]
        public async Task LightCommandsGoToTheSource()
        {
            var (d, h) = Make();
            Assert.True((await Run(d, "{\"cmd\":\"light.set\",\"id\":53430,\"level\":0.3}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"light.on\",\"id\":53430}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"light.off\",\"id\":53430}")).Ok);
            Assert.Equal(new[] { "light 53430 0.3", "on 53430", "off 53430" }, h.Writes.ToArray());
        }

        [Fact]
        public async Task SceneAndMediaCommandsGoToTheSource()
        {
            var (d, h) = Make();
            var scene = h.Model.Scenes.First().Id;
            var patio = h.Model.Media.Single(x => x.Id == 52434);
            Assert.True((await Run(d, "{\"cmd\":\"scene.recall\",\"id\":" + scene + "}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.power\",\"id\":52434,\"on\":false}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.source\",\"id\":52434,\"sourceId\":" + patio.Sources[1].Id + "}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.volume\",\"id\":52434,\"volume\":0.1}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.mute\",\"id\":52434,\"muted\":true}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.mute\",\"id\":52434,\"muted\":false}")).Ok);
            Assert.Equal(new[] { "scene " + scene, "power 52434 False", "src 52434 " + patio.Sources[1].Id, "vol 52434 0.1", "mute 52434 True", "mute 52434 False" }, h.Writes.ToArray());
        }

        [Fact]
        public async Task GroupCommandsNeedASourceWithGroups()
        {
            var (d, h) = Make();
            foreach (var c in new[] { "{\"cmd\":\"media.join\",\"id\":52009,\"targetId\":52434}", "{\"cmd\":\"media.leave\",\"id\":52009}", "{\"cmd\":\"media.groupVolume\",\"groupId\":\"g1\",\"volume\":0.2}" })
            { var r = await Run(d, c); Assert.False(r.Ok); Assert.Contains("no audio groups", r.Error); }
            Assert.Empty(h.Writes);
        }

        [Fact]
        public async Task GroupCommandsAreRoutedToTheSourceThatHasGroups()
        {
            var g = new FakeGroupHome(); var (d, _) = Make(g);
            Assert.True((await Run(d, "{\"cmd\":\"media.join\",\"id\":52009,\"targetId\":52434}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.join\",\"id\":52434,\"targetId\":52434}")).Ok);   // joining itself: nothing
            Assert.True((await Run(d, "{\"cmd\":\"media.leave\",\"id\":52009}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"media.groupVolume\",\"groupId\":\"g7\",\"volume\":0.2}")).Ok);
            Assert.False((await Run(d, "{\"cmd\":\"media.groupVolume\",\"groupId\":\"\",\"volume\":0.2}")).Ok);
            Assert.Equal(new[] { "join 52009 52434", "leave 52009", "gvol g7 0.2" }, g.Writes.ToArray());
        }

        [Fact]
        public async Task ClimateCommandsValidateAndReachTheSource()
        {
            var cl = new FakeClimate(); var (d, h) = Make(null, cl);
            h.Model.Upsert(new Floorboard.Core.Climate.Thermostat { Id = 7, Name = "Hall", Setpoint = 21, Mode = "heat", AvailableModes = { "off", "heat" } });
            Assert.True((await Run(d, "{\"cmd\":\"climate.setpoint\",\"id\":7,\"value\":22}")).Ok);
            Assert.True((await Run(d, "{\"cmd\":\"climate.mode\",\"id\":7,\"mode\":\"off\"}")).Ok);
            Assert.Equal(new[] { "sp 7  22", "mode 7 off" }, cl.Calls.ToArray());
            foreach (var bad in new[] { "{\"cmd\":\"climate.setpoint\",\"id\":1,\"value\":70}", "{\"cmd\":\"climate.setpoint\",\"id\":7,\"value\":\"hot\"}", "{\"cmd\":\"climate.setpoint\",\"id\":7,\"value\":900}",
                "{\"cmd\":\"climate.setpoint\",\"id\":7,\"which\":\"x\",\"value\":20}", "{\"cmd\":\"climate.mode\",\"id\":7,\"mode\":\"cool\"}", "{\"cmd\":\"climate.mode\",\"id\":7}" })
            { var e = await Run(d, bad); Assert.False(e.Ok, bad); }
            Assert.Equal(2, cl.Calls.Count);
        }

        [Fact]
        public async Task Without_a_climate_service_the_commands_report_an_error()
        {
            var (d, _) = Make();
            var r = await Run(d, "{\"cmd\":\"climate.mode\",\"id\":7,\"mode\":\"off\"}"); Assert.False(r.Ok); Assert.Contains("climate", r.Error);
        }

        [Theory]
        [InlineData("not json", "not valid JSON")]
        [InlineData("{}", "missing cmd")]
        [InlineData("{\"cmd\":\"bogus\"}", "unknown command")]
        [InlineData("{\"cmd\":\"light.set\",\"id\":1,\"level\":0.5}", "unknown light")]
        [InlineData("{\"cmd\":\"light.set\",\"id\":53430}", "level")]
        [InlineData("{\"cmd\":\"light.set\",\"id\":53430,\"level\":1.5}", "level must be")]
        [InlineData("{\"cmd\":\"light.on\"}", "id")]
        [InlineData("{\"cmd\":\"scene.recall\",\"id\":1}", "unknown scene")]
        [InlineData("{\"cmd\":\"media.power\",\"id\":52434}", "on")]
        [InlineData("{\"cmd\":\"media.source\",\"id\":52434,\"sourceId\":1}", "unknown source")]
        [InlineData("{\"cmd\":\"media.volume\",\"id\":52009,\"volume\":0.5}", "no volume control")]
        [InlineData("{\"cmd\":\"media.mute\",\"id\":52434,\"muted\":\"yes\"}", "muted")]
        [InlineData("{\"cmd\":\"player.transport\",\"player\":\"p\",\"action\":\"play\"}", "no media players")]
        public async Task BadCommandsErrorAndTouchNothing(string json, string expect)
        {
            var (d, h) = Make();
            var r = await Run(d, json);
            Assert.False(r.Ok); Assert.Contains(expect, r.Error); Assert.Empty(h.Writes);
        }

        [Fact]
        public async Task ReqIdIsEchoedOnError()
        {
            var (d, _) = Make();
            var r = await Run(d, "{\"cmd\":\"light.on\",\"id\":1,\"reqId\":\"r7\"}");
            Assert.Equal("r7", r.ReqId); Assert.False(r.Ok);
        }

        [Fact]
        public async Task SourceFailureSurfacesAsError()
        {
            var (d, h) = Make(); h.Fail = true;
            var r = await Run(d, "{\"cmd\":\"light.set\",\"id\":53430,\"level\":0.5}");
            Assert.False(r.Ok); Assert.Contains("boom", r.Error);
        }
    }

    public class BusTests
    {
        sealed class Cl : IBusClient
        {
            public string Name { get; set; } = "t"; public List<string> Frames = new List<string>();
            public void Send(string f) { lock (Frames) Frames.Add(f); }
            public List<JObject> Messages()
            {
                var a = new FrameAssembler(); var res = new List<JObject>();
                lock (Frames) foreach (var f in Frames) { var s = a.Push(f); if (s != null) res.Add(JObject.Parse(s)); }
                return res;
            }
        }

        static Task<(PanelBus bus, Cl c, FakeHome e, object rest)> Make()
        {
            var e = new FakeHome();
            var bus = new PanelBus(e) { FrameDelayMs = 0 }; bus.Start();
            var c = new Cl(); bus.AddClient(c);
            return Task.FromResult((bus, c, e, (object)null));
        }

        static async Task<bool> Until(Func<bool> f) { for (int i = 0; i < 200; i++) { if (f()) return true; await Task.Delay(10); } return f(); }

        [Fact]
        public async Task HelloGetsSnapshotWithEmptyPlayers()
        {
            var (bus, c, e, _) = await Make();
            await bus.OnCommandAsync(c, "{\"cmd\":\"hello\",\"client\":\"web\"}");
            Assert.True(await Until(() => c.Messages().Any()));
            var s = c.Messages()[0];
            Assert.Equal("snapshot", (string)s["type"]); Assert.Equal(1, (int)s["v"]); Assert.Empty(s["players"]); Assert.Equal(5, s["media"].Count());
            Assert.Contains("web", bus.ClientSummary()[0]);
            bus.Dispose();
        }

        [Fact]
        public async Task ModelChangesBecomeDeltasForAllClients()
        {
            var (bus, c, e, rest) = await Make();
            var c2 = new Cl { Name = "two" }; bus.AddClient(c2);
            e.Model.Upsert(new Light { Id = 53430, Name = "Kitchen Ceiling", RoomId = 52515, Level = 0.4, On = true });
            Assert.True(await Until(() => c.Messages().Any() && c2.Messages().Any()));
            var d = c2.Messages()[0];
            Assert.Equal("delta", (string)d["type"]); Assert.Contains(d["changes"], x => (string)x["prop"] == "level" && (double)x["value"] == 0.4);
            bus.Dispose();
        }

        [Fact]
        public async Task BadCommandSendsErrorWithReqIdToSenderOnly()
        {
            var (bus, c, e, _) = await Make();
            var other = new Cl { Name = "other" }; bus.AddClient(other);
            await bus.OnCommandAsync(c, "{\"cmd\":\"light.on\",\"id\":1,\"reqId\":\"abc\"}");
            Assert.True(await Until(() => c.Messages().Any()));
            var m = c.Messages()[0];
            Assert.Equal("error", (string)m["type"]); Assert.Equal("abc", (string)m["reqId"]);
            await Task.Delay(50); Assert.Empty(other.Messages());
            bus.Dispose();
        }

        [Fact]
        public async Task LargeSnapshotIsChunked()
        {
            var (bus, c, e, _) = await Make();
            for (int i = 0; i < 120; i++) e.Model.Upsert(new Light { Id = 90000 + i, Name = "Light number " + i + " with a longish name", RoomId = 52515 });
            c.Frames.Clear();
            await bus.OnCommandAsync(c, "{\"cmd\":\"hello\"}");
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "snapshot")));
            lock (c.Frames) Assert.True(c.Frames.Count > 1);
            Assert.Equal(124, c.Messages().Last(m => (string)m["type"] == "snapshot")["lights"].Count());
            bus.Dispose();
        }

        [Fact]
        public async Task SnapshotIncludesPanelDefaultsWhenConfiguredAndBroadcastWorks()
        {
            var (bus, c, _, _) = await Make();
            Assert.Null(JObject.Parse(bus.SnapshotJson())["panelDefaults"]);

            string style = "glass", theme = "dark";
            bus.PanelDefaults = () => new JObject { ["style"] = style, ["theme"] = theme };
            await bus.OnCommandAsync(c, "{\"cmd\":\"hello\",\"client\":\"web\"}");
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "snapshot")));
            var snap = c.Messages().Last(m => (string)m["type"] == "snapshot");
            Assert.Equal("glass", (string)snap["panelDefaults"]["style"]);
            Assert.Equal("dark", (string)snap["panelDefaults"]["theme"]);

            style = "studio"; theme = "light";
            bus.Broadcast(Wire.PanelDefaultsMsg(style, theme));
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "panelDefaults")));
            var msg = c.Messages().Last(m => (string)m["type"] == "panelDefaults");
            Assert.Equal(1, (int)msg["v"]);
            Assert.Equal("studio", (string)msg["style"]);
            Assert.Equal("light", (string)msg["theme"]);
            Assert.Equal("studio", (string)JObject.Parse(bus.SnapshotJson())["panelDefaults"]["style"]);
            Assert.Equal("light", (string)JObject.Parse(bus.SnapshotJson())["panelDefaults"]["theme"]);
            bus.Dispose();
        }

        [Fact]
        public void WireSnapshotIncludesHostStateAndPanelDefaultsHomeMode()
        {
            var m = new HomeModel();
            var withoutHostState = JObject.Parse(Wire.Snapshot(m));
            Assert.Null(withoutHostState["hostState"]);

            var hs = Wire.HostStateObj(true, true, false);
            var pd = new JObject { ["style"] = "studio", ["theme"] = "light", ["homeMode"] = "rooms" };
            var withHostState = JObject.Parse(Wire.Snapshot(m, null, 4, pd, hs));
            Assert.True((bool)withHostState["hostState"]["configured"]);
            Assert.True((bool)withHostState["hostState"]["adminEnabled"]);
            Assert.False((bool)withHostState["hostState"]["isSamplePlan"]);
            Assert.Equal("rooms", (string)withHostState["panelDefaults"]["homeMode"]);

            var hsMsg = JObject.Parse(Wire.HostStateMsg(false, true, true));
            Assert.Equal(1, (int)hsMsg["v"]);
            Assert.Equal("hostState", (string)hsMsg["type"]);
            Assert.False((bool)hsMsg["configured"]);
            Assert.True((bool)hsMsg["adminEnabled"]);
            Assert.True((bool)hsMsg["isSamplePlan"]);

            var pdWithoutHomeMode = JObject.Parse(Wire.PanelDefaultsMsg("glass", "dark"));
            Assert.Null(pdWithoutHomeMode["homeMode"]);
            var pdWithHomeMode = JObject.Parse(Wire.PanelDefaultsMsg("glass", "dark", "rooms"));
            Assert.Equal("rooms", (string)pdWithHomeMode["homeMode"]);
        }

        [Fact]
        public async Task SwapRuntimeSwitchesEngineAndPlayersWithoutDisconnectingClients()
        {
            var oldHome = new FakeHome();
            var bus = new PanelBus(oldHome) { FrameDelayMs = 0 };
            bool configured = false;
            bus.HostState = () => Wire.HostStateObj(configured, true, true);
            int readyFired = 0;
            bus.ReadyChanged += r => { if (r) readyFired++; };
            bus.Start();

            var client = new Cl { Name = "panel-1" };
            bus.AddClient(client);

            var newHome = new FakeHome();
            newHome.Model.Upsert(new Room { Id = 777, Name = "Sunroom" });
            newHome.Model.Upsert(new Light { Id = 888, Name = "Sunroom Sconce", RoomId = 777, On = true, Level = 0.75 });
            configured = true;

            bus.SwapRuntime(newHome, null, null);
            Assert.Equal(1, bus.ClientCount);
            Assert.True(readyFired >= 1);

            Assert.True(await Until(() => client.Messages().Any(m => (string)m["type"] == "snapshot")));
            var snap = client.Messages().Last(m => (string)m["type"] == "snapshot");
            Assert.Contains(snap["rooms"], r => (string)r["name"] == "Sunroom");
            Assert.Contains(snap["lights"], l => (int)l["id"] == 888);
            Assert.True((bool)snap["hostState"]["configured"]);

            // Mutations to the old engine must NOT emit deltas anymore
            int beforeCount = client.Messages().Count;
            oldHome.Model.Upsert(new Light { Id = 53430, Name = "Kitchen Ceiling", RoomId = 52515, On = false, Level = 0.0 });
            await Task.Delay(60);
            Assert.Equal(beforeCount, client.Messages().Count);

            // Mutations to the new engine MUST emit deltas
            newHome.Model.Upsert(new Light { Id = 888, Name = "Sunroom Sconce", RoomId = 777, On = false, Level = 0.25 });
            Assert.True(await Until(() => client.Messages().Any(m => (string)m["type"] == "delta")));
            var delta = client.Messages().Last(m => (string)m["type"] == "delta");
            Assert.Contains(delta["changes"], ch => (int)ch["id"] == 888 && (string)ch["prop"] == "level" && (double)ch["value"] == 0.25);

            // Commands from the still-connected client route to the new engine
            await bus.OnCommandAsync(client, "{\"cmd\":\"light.on\",\"id\":888}");
            Assert.Contains("on 888", newHome.Writes);
            Assert.Empty(oldHome.Writes);

            bus.Dispose();
        }
    }
}
