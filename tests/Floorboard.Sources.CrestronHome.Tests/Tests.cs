using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Sources.CrestronHome;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Sources.CrestronHome.Tests
{
    public class ParserTests
    {
        [Fact] public void Rooms() { var r = Parsers.Rooms(Fx.Read("rest_rooms")); Assert.Equal(8, r.Count); Assert.Contains(r, x => x.Id == 52371 && x.Name == "Living Room"); Assert.Equal("Caldera", Parsers.Str(JToken.FromObject("Caldera­"))); }

        [Fact]
        public void Lights()
        {
            var l = Parsers.Lights(Fx.Read("rest_lights"));
            Assert.Equal(4, l.Count);
            var a = l.Single(x => x.Id == 53428); Assert.Equal(0.2, a.Level); Assert.True(a.On); Assert.True(a.Online); Assert.Equal(52515, a.RoomId);
            var k = l.Single(x => x.Id == 53430); Assert.Equal(0, k.Level); Assert.False(k.On);
            Assert.False(l.Single(x => x.Id == 53436).Online);
        }

        [Fact]
        public void Scenes()
        {
            var s = Parsers.Scenes(Fx.Read("rest_scenes"));
            Assert.Equal(8, s.Count);
            Assert.True(s.Single(x => x.Id == 53432).Active); Assert.False(s.Single(x => x.Id == 53006).Active);
            Assert.Equal("Lock", s.Single(x => x.Id == 53432).Type);
        }

        [Fact]
        public void MediaRooms()
        {
            var m = Parsers.MediaRooms(Fx.Read("rest_mediarooms"));
            Assert.Equal(5, m.Count);
            var patio = m.Single(x => x.Id == 52434);
            Assert.True(patio.Power); Assert.Equal(52449, patio.SourceId); Assert.Equal(0.22, patio.Volume); Assert.False(patio.Muted);
            Assert.True(patio.CanVolume); Assert.True(patio.CanMute); Assert.Equal(3, patio.Sources.Count); Assert.Equal("Living Room", patio.Sources[1].Name);
            var office = m.Single(x => x.Id == 52009); Assert.False(office.Power); Assert.False(office.CanVolume); Assert.Equal(2, office.Sources.Count);
        }

        [Fact] public void RawConversion() { Assert.Equal(14418, Parsers.ToRaw(0.22)); Assert.Equal(65535, Parsers.ToRaw(1.5)); Assert.Equal(0, Parsers.ToRaw(-1)); Assert.Equal(0.22, Parsers.Norm(14418)); }

        [Fact]
        public void EventFixtureParsesAndIsUnrelated()
        {
            var sample = JObject.Parse(Fx.Read("events"))["samples"][0].ToString();
            var ev = Parsers.Event(sample);
            Assert.Equal("cp.device:stateChanged", ev.EventType);
            Assert.True(ev.Devices.ContainsKey(53445));
            Assert.Null(Parsers.Event("not json")); Assert.Null(Parsers.Event("{\"x\":1}"));
        }

        [Fact]
        public void ApplyV2()
        {
            var cur = new Light { Id = 53430, Name = "K", Level = 0, On = false };
            var n = Parsers.ApplyV2(cur, JObject.Parse("{\"light:isOn\":true,\"lightDimmer:level\":0.29999237048905164}"));
            Assert.True(n.On); Assert.Equal(0.3, n.Level);
            var off = Parsers.ApplyV2(n, JObject.Parse("{\"light:isOn\":false,\"lightDimmer:level\":0.0}"));
            Assert.False(off.On); Assert.Equal(0, off.Level);
            Assert.Null(Parsers.ApplyV2(cur, JObject.Parse("{\"cp.channel:name\":\"x\"}")));
            Assert.Equal(1, Parsers.ApplyV2(cur, JObject.Parse("{\"light:isOn\":true}")).Level);
            // string numbers (the spike printed them that way)
            Assert.Equal(0.3, Parsers.ApplyV2(cur, JObject.Parse("{\"lightDimmer:level\":\"0.3\"}")).Level);
        }

        [Fact]
        public void DeviceFixtureProperties()
        {
            var d = JObject.Parse(Fx.Read("dev53430"));
            var props = (JObject)d["PropertyValues"];
            var n = Parsers.ApplyV2(new Light { Id = 53430, Level = 0.5, On = true }, props);
            Assert.False(n.On); Assert.Equal(0, n.Level);
        }
    }

    public class SyncTests
    {
        static (SyncEngine e, FakeV2 v2, FakeRest rest, Func<DateTime> clock, Action<TimeSpan> adv) Make(bool v2up = true)
        {
            var t = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
            var v2 = new FakeV2 { IsUp = v2up }; var rest = new FakeRest();
            var e = new SyncEngine(new HomeModel(), v2, rest, null, () => t);
            return (e, v2, rest, () => t, d => t += d);
        }
        static string Ev(int id, string props) { return "{\"EventType\":\"cp.device:stateChanged\",\"PropertyValues\":{\"" + id + "\":" + props + "}}"; }
        static readonly CancellationToken Ct = CancellationToken.None;

        [Fact]
        public async Task InitialTickLoadsEverything()
        {
            var (e, v2, rest, now, adv) = Make();
            await e.TickAsync(now(), Ct);
            Assert.Equal(8, e.Model.Rooms.Count); Assert.Equal(4, e.Model.Lights.Count); Assert.Equal(8, e.Model.Scenes.Count); Assert.Equal(5, e.Model.Media.Count);
        }

        [Fact]
        public async Task V2EventUpdatesLightOnlyOnRealChange()
        {
            var (e, v2, rest, now, adv) = Make();
            await e.TickAsync(now(), Ct);
            var deltas = new List<Delta>(); e.Model.Changed += (s, d) => deltas.AddRange(d);
            v2.Raise(Ev(53430, "{\"light:isOn\":true,\"lightDimmer:level\":0.3}"));
            Assert.Equal(2, deltas.Count);
            v2.Raise(Ev(53430, "{\"light:isOn\":true,\"lightDimmer:level\":0.3,\"lightDimmer:levelTransition\":null}"));   // full dump, same state
            v2.Raise(Ev(99999, "{\"light:isOn\":true}"));                                                                   // not ours
            v2.Raise(JObject.Parse(Fx.Read("events"))["samples"][0].ToString());                                            // another driver's big dump
            Assert.Equal(2, deltas.Count); Assert.Equal(4, e.V2Events);
        }

        [Fact]
        public async Task PollingCadenceWithV2Up()
        {
            var (e, v2, rest, now, adv) = Make();
            await e.TickAsync(now(), Ct); Assert.Equal(1, rest.MediaCalls); Assert.Equal(1, rest.LightsCalls);
            adv(TimeSpan.FromSeconds(3)); await e.TickAsync(now(), Ct); Assert.Equal(2, rest.MediaCalls); Assert.Equal(1, rest.LightsCalls);
            adv(TimeSpan.FromSeconds(3)); await e.TickAsync(now(), Ct); Assert.Equal(3, rest.MediaCalls); Assert.Equal(1, rest.LightsCalls);
            adv(TimeSpan.FromSeconds(15)); await e.TickAsync(now(), Ct); Assert.Equal(2, rest.LightsCalls); Assert.Equal(2, rest.ScenesCalls);
        }

        [Fact]
        public async Task PollsEverythingEvery3sWhenV2Down()
        {
            var (e, v2, rest, now, adv) = Make(false);
            await e.TickAsync(now(), Ct);
            adv(TimeSpan.FromSeconds(3)); await e.TickAsync(now(), Ct);
            Assert.Equal(2, rest.LightsCalls); Assert.Equal(2, rest.MediaCalls);
        }

        [Fact]
        public async Task BurstAfterCommand()
        {
            var (e, v2, rest, now, adv) = Make();
            await e.TickAsync(now(), Ct);
            await e.SetLightLevelAsync(53430, 0.3);
            int before = rest.LightsCalls;
            for (int i = 0; i < 5; i++) { adv(TimeSpan.FromSeconds(1)); await e.TickAsync(now(), Ct); }
            Assert.Equal(before + 5, rest.LightsCalls);
            adv(TimeSpan.FromSeconds(1)); await e.TickAsync(now(), Ct); adv(TimeSpan.FromSeconds(1)); await e.TickAsync(now(), Ct);
            Assert.Equal(before + 5, rest.LightsCalls);   // back to the idle cadence
        }

        [Fact]
        public async Task LightCommandsPreferV2ThenRest()
        {
            var (e, v2, rest, now, adv) = Make();
            await e.SetLightLevelAsync(53430, 0.3); await e.SetLightLevelAsync(53430, 0); await e.LightOnAsync(53430);
            Assert.Equal(new[] { "53430 lightDimmer:setLevel level=0.3", "53430 light:off", "53430 light:on" }, v2.Invoked.ToArray()); Assert.Empty(rest.Writes);
            v2.Fail = true; await e.SetLightLevelAsync(53430, 0.5);
            Assert.Equal(new[] { "light 53430 0.5" }, rest.Writes.ToArray());
            v2.Fail = false; v2.IsUp = false; await e.SetLightLevelAsync(53430, 0.7); Assert.Equal("light 53430 0.7", rest.Writes.Last());
        }

        [Fact]
        public async Task MediaAndSceneCommandsUseRest()
        {
            var (e, v2, rest, now, adv) = Make();
            await e.MediaPowerAsync(52434, true); await e.SelectSourceAsync(52434, 52453); await e.SetVolumeAsync(52434, 0.22); await e.MuteAsync(52434); await e.UnmuteAsync(52434); await e.RecallSceneAsync(53010);
            Assert.Equal(new[] { "power 52434 True", "src 52434 52453", "vol 52434 0.22", "mute 52434 True", "mute 52434 False", "scene 53010" }, rest.Writes.ToArray());
        }

        [Fact]
        public async Task PollFailureIsSurvivedAndModelKept()
        {
            var (e, v2, rest, now, adv) = Make();
            var logs = new List<string>();
            var e2 = new SyncEngine(new HomeModel(), v2, rest, logs.Add, now);
            await e2.TickAsync(now(), Ct);
            rest.FailAll = true; adv(TimeSpan.FromSeconds(30));
            await e2.TickAsync(now(), Ct); adv(TimeSpan.FromSeconds(30)); await e2.TickAsync(now(), Ct);
            Assert.Equal(4, e2.Model.Lights.Count); Assert.True(e2.PollErrors >= 2); Assert.Single(logs.Where(l => l.Contains("poll lights")));   // repeated failure logged once
        }
    }

    public class TransportTests
    {
        static string Jwt(DateTime exp)
        {
            Func<string, string> b = s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            long secs = (long)(exp - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            return b("{\"alg\":\"none\"}") + "." + b("{\"exp\":" + secs + "}") + ".sig";
        }

        [Fact] public void JwtExpiry() { var d = new DateTime(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc); Assert.Equal(d, CpV2Client.JwtExpiry(Jwt(d))); Assert.Null(CpV2Client.JwtExpiry("junk")); }

        [Fact]
        public void UnwrapResultDto()
        {
            Assert.Equal(5, (int)CpV2Client.Unwrap("{\"Result\":5,\"Error\":null}"));
            var ex = Assert.Throws<FloorboardException>(() => CpV2Client.Unwrap("{\"Result\":null,\"Error\":{\"DebugText\":\"bad\",\"ErrorCode\":\"X\"}}"));
            Assert.Equal("bad", ex.Message);
            Assert.Equal("v", (string)CpV2Client.Unwrap("{\"a\":\"v\"}")["a"]);
        }

        static (CpV2Client c, FakeHttp http, FakeSocket sock) MakeV2(DateTime exp, Func<DateTime> now = null)
        {
            var http = new FakeHttp(); var sock = new FakeSocket();
            http.Handler = r => { var h = new HttpResult { Status = 200, Body = "{}" }; return h; };
            sock.Inbox.Add("{\"Authenticated\":true,\"AuthenticationEnabled\":true,\"WebApiToken\":\"WEBTOKEN\",\"RestV2Token\":\"" + Jwt(exp) + "\",\"HttpPort\":8443}");
            var c = new CpV2Client(new CpV2Options { Host = "h", UserName = "u", Password = "SECRETPW" }, http, () => sock);
            if (now != null) c.Now = now;
            return (c, http, sock);
        }

        [Fact]
        public async Task LoginFlow()
        {
            var (c, http, sock) = MakeV2(DateTime.UtcNow.AddHours(1));
            await c.ConnectAsync(CancellationToken.None);
            Assert.Contains("\"UserName\":\"u\"", sock.Sent[0]);
            Assert.Equal("WEBTOKEN", c.WebApiToken); Assert.Equal(8443, c.HttpPort);
            var r = http.Requests.Single();
            Assert.Equal("https://h:8443/cws/api/v2/login", r.Url); Assert.Equal("WEBTOKEN", r.Headers["Crestron-RestAPI-AuthToken"]); Assert.True(r.Headers.ContainsKey("Crestron-RestAPI-AuthKey"));
        }

        [Fact]
        public async Task BadPasswordThrowsWithoutLeakingIt()
        {
            var http = new FakeHttp(); var sock = new FakeSocket(); sock.Inbox.Add("{\"Authenticated\":false}");
            var c = new CpV2Client(new CpV2Options { Host = "h", UserName = "u", Password = "SECRETPW" }, http, () => sock);
            var ex = await Assert.ThrowsAsync<FloorboardException>(() => c.ConnectAsync(CancellationToken.None));
            Assert.DoesNotContain("SECRETPW", ex.Message);
        }

        [Fact]
        public async Task InvokeBodyAndResultUnwrap()
        {
            var (c, http, sock) = MakeV2(DateTime.UtcNow.AddHours(1));
            await c.ConnectAsync(CancellationToken.None);
            http.Handler = r => new HttpResult { Status = 200, Body = "{\"Result\":null,\"Error\":null}" };
            await c.InvokeAsync(53430, "lightDimmer:setLevel", new Dictionary<string, object> { { "level", 0.3 } }, CancellationToken.None);
            var r = http.Requests.Last();
            Assert.Equal("POST", r.Method); Assert.EndsWith("/cws/api/v2/Devices/53430/Command", r.Url);
            var b = JObject.Parse(r.Body); Assert.Equal("lightDimmer:setLevel", (string)b["CommandName"]); Assert.Equal(0.3, (double)b["Parameters"]["level"]);
        }

        [Fact]
        public async Task RefreshesKeyTwoMinutesBeforeExpiryAndRetriesOn401()
        {
            var t = DateTime.UtcNow;
            var (c, http, sock) = MakeV2(t.AddMinutes(10), () => t);
            await c.ConnectAsync(CancellationToken.None);
            int logins = http.Requests.Count(x => x.Url.EndsWith("v2/login"));
            await c.GetAsync("v2/Devices", CancellationToken.None); Assert.Equal(logins, http.Requests.Count(x => x.Url.EndsWith("v2/login")));
            t = t.AddMinutes(9); await c.GetAsync("v2/Devices", CancellationToken.None);   // 1 minute left: refresh
            Assert.Equal(logins + 1, http.Requests.Count(x => x.Url.EndsWith("v2/login")));
            int n = 0; http.Handler = r => r.Url.EndsWith("v2/Devices") && n++ == 0 ? new HttpResult { Status = 401 } : new HttpResult { Status = 200, Body = "{}" };
            await c.GetAsync("v2/Devices", CancellationToken.None);
            Assert.Equal(2, n);
        }

        [Fact]
        public async Task SupervisorReconnectsWithBackoffAndDispatchesEvents()
        {
            var http = new FakeHttp(); var socks = new List<FakeSocket>();
            Func<IWebSocket> f = () => { var s = new FakeSocket(); s.Inbox.Add("{\"Authenticated\":true,\"AuthenticationEnabled\":true,\"WebApiToken\":\"t\",\"RestV2Token\":\"" + Jwt(DateTime.UtcNow.AddHours(1)) + "\"}"); lock (socks) socks.Add(s); return s; };
            var c = new CpV2Client(new CpV2Options { Host = "h", UserName = "u", Password = "p" }, http, f) { MinBackoff = TimeSpan.FromMilliseconds(50), MaxBackoff = TimeSpan.FromMilliseconds(200) };
            var got = new List<V2Event>(); c.EventReceived += got.Add;
            var ups = new List<bool>(); c.StateChanged += ups.Add;
            using (var cts = new CancellationTokenSource())
            {
                var run = c.RunAsync(cts.Token);
                await Wait(() => c.IsUp);
                socks[0].Inbox.Add("{\"EventType\":\"cp.device:stateChanged\",\"PropertyValues\":{\"1\":{\"a\":1}}}");
                await Wait(() => got.Count == 1);
                socks[0].Close();                                   // processor went away
                await Wait(() => socks.Count == 2 && c.IsUp);
                Assert.NotNull(c.LastEventUtc);
                cts.Cancel(); await run;
            }
            Assert.Equal(new[] { true, false, true, false }, ups.ToArray());
        }

        static async Task Wait(Func<bool> p) { for (int i = 0; i < 200 && !p(); i++) await Task.Delay(25); Assert.True(p()); }

        [Fact]
        public async Task RestLoginRetryAndBodies()
        {
            var http = new FakeHttp(); int key = 0;
            http.Handler = r =>
            {
                if (r.Url.EndsWith("/login")) return new HttpResult { Status = 200, Body = "{\"authkey\":\"K" + (++key) + "\"}" };
                if (r.Headers["Crestron-RestAPI-AuthKey"] == "K1" && r.Url.EndsWith("/rooms")) return new HttpResult { Status = 511 };
                if (r.Url.EndsWith("/rooms")) return new HttpResult { Status = 200, Body = Fx.Read("rest_rooms") };
                return new HttpResult { Status = 200, Body = "{\"status\":\"success\"}" };
            };
            var rc = new RestClient(http, "h", () => 8443, () => "WEBTOKEN");
            Assert.Equal(8, (await rc.GetRoomsAsync(CancellationToken.None)).Count);
            Assert.Equal(2, key);                                                   // 511 -> logged in again
            Assert.Equal("WEBTOKEN", http.Requests[0].Headers["Crestron-RestAPI-AuthToken"]);
            Assert.StartsWith("https://h:8443/cws/api/login", http.Requests[0].Url);

            await rc.SetVolumeAsync(52434, 0.22, CancellationToken.None); await rc.MuteAsync(52434, true, CancellationToken.None); await rc.MediaPowerAsync(52434, false, CancellationToken.None); await rc.SelectSourceAsync(52434, 52453, CancellationToken.None); await rc.RecallSceneAsync(53010, CancellationToken.None);
            await rc.SetLightLevelAsync(53430, 0.3, CancellationToken.None);
            var posts = http.Requests.Where(x => x.Method == "POST").ToList();
            Assert.EndsWith("/mediarooms/52434/volume/14418", posts[0].Url); Assert.EndsWith("/mediarooms/52434/mute", posts[1].Url);
            Assert.EndsWith("/mediarooms/52434/power/off", posts[2].Url); Assert.EndsWith("/mediarooms/52434/selectsource/52453", posts[3].Url); Assert.EndsWith("/scenes/recall/53010", posts[4].Url);
            Assert.All(posts.Take(5), p => Assert.Equal("{}", p.Body));
            var l = JObject.Parse(posts[5].Body)["lights"][0]; Assert.Equal(53430, (int)l["id"]); Assert.Equal(19661, (int)l["level"]);
        }

        [Fact]
        public async Task RestWithoutTokenFailsCleanly()
        {
            var rc = new RestClient(new FakeHttp(), "h", () => 443, () => "");
            await Assert.ThrowsAsync<FloorboardException>(() => rc.GetLightsAsync(CancellationToken.None));
            Assert.Contains("token", rc.LastError);
        }
    }
}

namespace Floorboard.Sources.CrestronHome.Tests
{
    public class RetryTests
    {
        [Fact]
        public async Task FailedReadsAreRetriedEvery3sNotEvery20s()
        {
            var t = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
            var v2 = new FakeV2 { IsUp = true }; var rest = new FakeRest { FailAll = true };
            var e = new SyncEngine(new HomeModel(), v2, rest, null, () => t);
            await e.TickAsync(t, CancellationToken.None);
            rest.FailAll = false; t = t.AddSeconds(3);
            await e.TickAsync(t, CancellationToken.None);
            Assert.Equal(4, e.Model.Lights.Count); Assert.Equal(5, e.Model.Media.Count);
        }
    }
}

namespace Floorboard.Sources.CrestronHome.Tests
{
    public class PlayerLinkTests
    {
        static async Task<(SyncEngine e, FakeRest rest)> Make()
        {
            var rest = new FakeRest(); var e = new SyncEngine(new HomeModel(), new FakeV2 { IsUp = true }, rest);
            await e.PollAllAsync(CancellationToken.None);
            return (e, rest);
        }

        [Fact]
        public async Task Linked_sources_carry_the_player_id_and_rooms_playing_them_form_a_group()
        {
            var (e, _) = await Make();
            var patio = e.Model.GetMedia(52434);
            Assert.Equal("", patio.GroupId); Assert.All(patio.Sources, s => Assert.Null(s.PlayerId));
            e.SetPlayerLinks(new Dictionary<int, string> { { 52449, "p1" } });
            patio = e.Model.GetMedia(52434);
            Assert.Equal("s52449", patio.GroupId); Assert.Equal("p1", patio.Sources.Single(s => s.Id == 52449).PlayerId);
            Assert.Equal("", e.Model.GetMedia(52009).GroupId);
            await e.TickAsync(DateTime.UtcNow.AddMinutes(1), CancellationToken.None);   // the next poll keeps the links
            Assert.Equal("s52449", e.Model.GetMedia(52434).GroupId);
            e.SetPlayerLinks(null); Assert.Equal("", e.Model.GetMedia(52434).GroupId);
        }

        [Fact]
        public async Task Join_leave_and_group_volume()
        {
            var (e, rest) = await Make();
            e.SetPlayerLinks(new Dictionary<int, string> { { 52449, "p1" } });
            var cmds = new List<string>(); e.PlayerCommand = (c, ct) => { cmds.Add((string)c["cmd"] + " " + (string)c["player"] + " " + (double)c["volume"]); return Task.CompletedTask; };
            await Assert.ThrowsAsync<FloorboardException>(() => e.JoinAsync(52434, 52009, CancellationToken.None));         // target is not playing a group source
            await Assert.ThrowsAsync<FloorboardException>(() => e.JoinAsync(52009, 52434, CancellationToken.None));         // office cannot play that source
            await e.JoinAsync(52434, 52434, CancellationToken.None); Assert.Empty(rest.Writes);
            await e.LeaveAsync(52434, CancellationToken.None); Assert.Equal("power 52434 False", rest.Writes.Last());
            await e.LeaveAsync(52009, CancellationToken.None); Assert.Single(rest.Writes);                                 // already off
            await e.GroupVolumeAsync("s52449", 0.2, CancellationToken.None); Assert.Equal(new[] { "player.volume p1 0.2" }, cmds.ToArray());
            await Assert.ThrowsAsync<FloorboardException>(() => e.GroupVolumeAsync("x", 0.2, CancellationToken.None));
            await Assert.ThrowsAsync<FloorboardException>(() => e.GroupVolumeAsync("s1", 0.2, CancellationToken.None));
        }

        [Fact]
        public async Task A_room_can_join_the_group_of_another_room()
        {
            var (e, rest) = await Make();
            var office = e.Model.GetMedia(52009); var shared = office.Sources[0];
            var patio = e.Model.GetMedia(52434); patio.Sources.Add(shared);
            e.SetPlayerLinks(new Dictionary<int, string> { { shared.Id, "p1" } });
            patio = e.Model.GetMedia(52434); patio.Power = true; patio.SourceId = shared.Id; patio.GroupIdOverride = "s" + shared.Id;
            await e.JoinAsync(52009, 52434, CancellationToken.None);
            Assert.Equal(new[] { "src 52009 " + shared.Id }, rest.Writes.ToArray());
        }
    }
}
