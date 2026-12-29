using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Bus
{
    public class GroupActionTests
    {
        /// <summary>A source without locks and covers: two rooms, a few lights and speakers.</summary>
        class PlainHome : IHomeControl
        {
            public HomeModel Model { get; } = new HomeModel();
            public List<string> Calls = new List<string>();
            public HashSet<int> Broken = new HashSet<int>();
            public int Running, Peak, DelayMs;
            protected async Task Do(string s, int id)
            {
                lock (Calls) { Calls.Add(s); Running++; Peak = Math.Max(Peak, Running); }
                try { if (DelayMs > 0) await Task.Delay(DelayMs); if (Broken.Contains(id)) throw new FloorboardException("no answer"); }
                finally { lock (Calls) Running--; }
            }
            public Task SetLightLevelAsync(int id, double level01, CancellationToken ct) => Do("level " + id + " " + level01.ToString(System.Globalization.CultureInfo.InvariantCulture), id);
            public Task LightOnAsync(int id, CancellationToken ct) => Do("on " + id, id);
            public Task LightOffAsync(int id, CancellationToken ct) => Do("off " + id, id);
            public Task RecallSceneAsync(int id, CancellationToken ct) => Do("scene " + id, id);
            public Task MediaPowerAsync(int id, bool on, CancellationToken ct) => Do("power " + id + " " + on, id);
            public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct) => Task.CompletedTask;
            public Task SetVolumeAsync(int id, double volume01, CancellationToken ct) => Task.CompletedTask;
            public Task MuteAsync(int id, CancellationToken ct) => Task.CompletedTask;
            public Task UnmuteAsync(int id, CancellationToken ct) => Task.CompletedTask;
        }

        sealed class FullHome : PlainHome, ILockControl, ICoverControl
        {
            public Task LockAsync(int id, string code, CancellationToken ct) => Do("lock " + id, id);
            public Task UnlockAsync(int id, string code, CancellationToken ct) => Do("UNLOCK " + id, id);
            public Task OpenCoverAsync(int id, CancellationToken ct) => Do("open " + id, id);
            public Task CloseCoverAsync(int id, CancellationToken ct) => Do("close " + id, id);
            public Task StopCoverAsync(int id, CancellationToken ct) => Task.CompletedTask;
            public Task SetCoverPositionAsync(int id, int position, CancellationToken ct) => Task.CompletedTask;
            public Task SetCoverTiltAsync(int id, int tilt, CancellationToken ct) => Task.CompletedTask;
        }

        static T Fill<T>(T h) where T : PlainHome
        {
            var m = h.Model;
            m.Replace(new Entity[] { new Room { Id = 10, Name = "Den" }, new Room { Id = 20, Name = "Attic" } });
            m.Replace(new Entity[]
            {
                new Light { Id = 101, Name = "Den Lamp", RoomId = 10, On = true, Level = 0.5 }, new Light { Id = 102, Name = "Den Spot", RoomId = 10 },
                new Light { Id = 201, Name = "Attic Bulb", RoomId = 20, On = true, Level = 1 }, new Light { Id = 202, Name = "Attic Gone", RoomId = 20, On = true, Online = false },
            });
            m.Replace(new Entity[]
            {
                new MediaRoom { Id = 301, Name = "Den Speaker", RoomId = 10, Power = true, GroupIdOverride = "g302" }, new MediaRoom { Id = 302, Name = "Attic Speaker", RoomId = 20, Power = true, GroupIdOverride = "g302" },
                new MediaRoom { Id = 303, Name = "Den TV", RoomId = 10, Power = true }, new MediaRoom { Id = 304, Name = "Attic TV", RoomId = 20, Power = true }, new MediaRoom { Id = 305, Name = "Radio", RoomId = 20 },
            });
            m.Replace(new Entity[]
            {
                new Cover { Id = 401, Name = "Den Shade", RoomId = 10, CanOpen = true, CanClose = true }, new Cover { Id = 402, Name = "Attic Blind", RoomId = 20, CanOpen = true, CanClose = true },
                new Cover { Id = 403, Name = "Garage", RoomId = 10, CanOpen = true, CanClose = true, Guarded = true, DeviceClass = "garage" },
                new Cover { Id = 404, Name = "Side Gate", RoomId = 10, CanOpen = true, CanClose = true, DeviceClass = "gate" },   // a source that forgot to set Guarded
                new Cover { Id = 405, Name = "Dead Shade", RoomId = 20, CanOpen = true, CanClose = true, Online = false },
            });
            m.Replace(new Entity[]
            {
                new Lock { Id = 501, Name = "Front", RoomId = 10, State = "unlocked" }, new Lock { Id = 502, Name = "Back", RoomId = 20, State = "jammed" }, new Lock { Id = 503, Name = "Side", RoomId = 20, State = "locked" },
                new Lock { Id = 504, Name = "Shed", RoomId = 20, State = "locking" }, new Lock { Id = 505, Name = "Cellar", RoomId = 20, State = "unlocked", Online = false },
            });
            return h;
        }

        static async Task<JObject> Ok(PlainHome h, string fields)
        {
            var r = await new CommandDispatcher(h).DispatchAsync("{\"cmd\":\"group.run\",\"reqId\":\"g1\"," + fields + "}");
            Assert.True(r.Ok, r.Error); Assert.Null(r.BroadcastJson);
            var o = JObject.Parse(r.ReplyJson);
            Assert.Equal(1, (int)o["v"]); Assert.Equal("groupResult", (string)o["type"]); Assert.Equal("g1", (string)o["reqId"]);
            return o;
        }
        static async Task<string> Refused(PlainHome h, string fields)
        {
            var r = await new CommandDispatcher(h).DispatchAsync("{\"cmd\":\"group.run\"," + fields + "}");
            Assert.False(r.Ok); Assert.Null(r.ReplyJson); Assert.Empty(h.Calls);
            return r.Error;
        }
        static string[] Sorted(PlainHome h) { return h.Calls.OrderBy(x => x, StringComparer.Ordinal).ToArray(); }

        const string All = "\"scope\":{\"all\":true}", Den = "\"scope\":{\"roomIds\":[10]}";

        [Fact]
        public async Task LightsOffSwitchesOffWhatIsOnAndOnline()
        {
            var h = Fill(new PlainHome()); var o = await Ok(h, "\"action\":\"lightsOff\"," + All);
            Assert.Equal(new[] { "off 101", "off 201" }, Sorted(h));
            Assert.Equal(2, (int)o["total"]); Assert.Equal(2, (int)o["ok"]); Assert.Empty((JArray)o["failed"]);
            h.Calls.Clear(); await Ok(h, "\"action\":\"lightsOff\"," + Den); Assert.Equal(new[] { "off 101" }, Sorted(h));
        }

        [Fact]
        public async Task LightsOnForTheWholeHouseNeedsConfirm()
        {
            var h = Fill(new PlainHome());
            Assert.Contains("requires confirmation", await Refused(h, "\"action\":\"lightsOn\"," + All));
            Assert.Contains("requires confirmation", await Refused(h, "\"action\":\"lightsOn\",\"confirm\":\"yes\"," + All));
            await Ok(h, "\"action\":\"lightsOn\"," + Den); Assert.Equal(new[] { "on 102" }, Sorted(h));   // rooms need none
            h.Calls.Clear(); await Ok(h, "\"action\":\"lightsOn\",\"confirm\":true," + All); Assert.Equal(new[] { "on 102" }, Sorted(h));
        }

        [Fact]
        public async Task LightsLevelNeedsALevelFrom0To1()
        {
            var h = Fill(new PlainHome());
            Assert.Contains("level", await Refused(h, "\"action\":\"lightsLevel\"," + Den));
            Assert.Contains("0..1", await Refused(h, "\"action\":\"lightsLevel\",\"level\":1.5," + Den));
            Assert.Contains("0..1", await Refused(h, "\"action\":\"lightsLevel\",\"level\":-0.1," + Den));
            Assert.Contains("requires confirmation", await Refused(h, "\"action\":\"lightsLevel\",\"level\":0.5," + All));
            await Ok(h, "\"action\":\"lightsLevel\",\"level\":0," + All); Assert.Equal(new[] { "level 101 0", "level 102 0", "level 201 0" }, Sorted(h));
            h.Calls.Clear(); await Ok(h, "\"action\":\"lightsLevel\",\"level\":0.5,\"confirm\":true," + All); Assert.Equal(new[] { "level 101 0.5", "level 102 0.5", "level 201 0.5" }, Sorted(h));
            h.Calls.Clear(); await Ok(h, "\"action\":\"lightsLevel\",\"level\":0.4," + Den); Assert.Equal(new[] { "level 101 0.4", "level 102 0.4" }, Sorted(h));
        }

        [Theory]
        [InlineData("shadesOpen", "open")]
        [InlineData("shadesClose", "close")]
        public async Task ShadesNeverMoveGarageDoorsAndGates(string action, string verb)
        {
            var h = Fill(new FullHome()); var o = await Ok(h, "\"action\":\"" + action + "\"," + All);
            Assert.Equal(new[] { verb + " 401", verb + " 402" }, Sorted(h)); Assert.Equal(2, (int)o["total"]);
        }

        [Fact]
        public async Task MediaOffActsOncePerAudioGroup()
        {
            var h = Fill(new PlainHome()); await Ok(h, "\"action\":\"mediaOff\"," + All);
            Assert.Equal(new[] { "power 302 False", "power 303 False", "power 304 False" }, Sorted(h));   // 302 leads the group of 301 and 302; ungrouped rooms each get their own call
            h.Calls.Clear(); await Ok(h, "\"action\":\"mediaOff\"," + Den);
            Assert.Equal(new[] { "power 301 False", "power 303 False" }, Sorted(h));   // the leader is outside the scope
        }

        [Fact]
        public async Task LockAllSkipsLockedLockingAndOffline()
        {
            var h = Fill(new FullHome()); var o = await Ok(h, "\"action\":\"lockAll\"," + All);
            Assert.Equal(new[] { "lock 501", "lock 502" }, Sorted(h)); Assert.Equal(2, (int)o["ok"]);
        }

        [Fact]
        public async Task ThereIsNoUnlockAll()
        {
            var h = Fill(new FullHome());
            Assert.Contains("unknown group action unlockAll", await Refused(h, "\"action\":\"unlockAll\",\"confirm\":true," + All));
            Assert.Contains("unknown group action", await Refused(h, All));
        }

        [Fact]
        public async Task FailuresAreListedAndDoNotStopTheRest()
        {
            var h = Fill(new PlainHome()); h.Broken.Add(101); var o = await Ok(h, "\"action\":\"lightsOff\"," + All);
            Assert.Equal(new[] { "off 101", "off 201" }, Sorted(h));
            Assert.Equal(2, (int)o["total"]); Assert.Equal(1, (int)o["ok"]);
            var f = Assert.Single((JArray)o["failed"]);
            Assert.Equal("light", (string)f["k"]); Assert.Equal(101, (int)f["id"]); Assert.Equal("Den Lamp", (string)f["name"]);
        }

        [Fact]
        public async Task ASourceWithoutLocksOrShadesRefuses()
        {
            var h = Fill(new PlainHome());
            Assert.Contains("no locks", await Refused(h, "\"action\":\"lockAll\"," + All));
            Assert.Contains("no shades", await Refused(h, "\"action\":\"shadesOpen\"," + All));
            Assert.Contains("no shades", await Refused(h, "\"action\":\"shadesClose\"," + Den));
        }

        [Theory]
        [InlineData("\"x\":1")]
        [InlineData("\"scope\":\"all\"")]
        [InlineData("\"scope\":{}")]
        [InlineData("\"scope\":{\"all\":false}")]
        [InlineData("\"scope\":{\"all\":true,\"roomIds\":[10]}")]
        [InlineData("\"scope\":{\"roomIds\":[]}")]
        [InlineData("\"scope\":{\"roomIds\":[\"10\"]}")]
        [InlineData("\"scope\":{\"roomIds\":[99999999999]}")]
        public async Task BadScopesAreRefused(string scope)
        {
            Assert.Contains("scope", await Refused(Fill(new PlainHome()), "\"action\":\"lightsOff\"," + scope));
        }

        [Fact]
        public async Task AtMostFourCallsRunAtOnce()
        {
            var h = new PlainHome { DelayMs = 20 };
            h.Model.Replace(Enumerable.Range(1, 14).Select(i => (Entity)new Light { Id = i, Name = "L" + i, RoomId = 10, On = true }));
            var o = await Ok(h, "\"action\":\"lightsOff\"," + All);
            Assert.Equal(14, (int)o["ok"]); Assert.Equal(4, h.Peak);
        }

        [Fact]
        public async Task NothingToDoIsAnEmptyResult()
        {
            var o = await Ok(Fill(new PlainHome()), "\"action\":\"lightsOff\",\"scope\":{\"roomIds\":[77]}");
            Assert.Equal(0, (int)o["total"]); Assert.Equal(0, (int)o["ok"]); Assert.Empty((JArray)o["failed"]);
        }
    }
}
