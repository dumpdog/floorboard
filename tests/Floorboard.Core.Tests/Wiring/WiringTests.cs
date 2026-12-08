using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Media;
using Floorboard.Core.Tests.Media;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Wiring
{
    public class ArtRouteTests
    {
        [Theory]
        [InlineData("/api/art/plexamp-1/0123456789abcdef0123", "plexamp-1", "0123456789abcdef0123")]
        [InlineData("/api/art/p_2/0123456789abcdef0123?x=1", "p_2", "0123456789abcdef0123")]
        [InlineData("art/plexamp-1/0123456789abcdef0123", "plexamp-1", "0123456789abcdef0123")]
        public void Valid_paths_parse(string path, string id, string hash)
        {
            Assert.True(ArtRoute.TryParse(path, out var pid, out var h)); Assert.Equal(id, pid); Assert.Equal(hash, h);
        }

        [Theory]
        [InlineData("")] [InlineData(null)] [InlineData("/api/art/plexamp-1")]
        [InlineData("/api/art/plexamp-1/XYZ")] [InlineData("/api/art/plexamp-1/0123456789ABCDEF0123")]
        [InlineData("/api/art/../etc/0123456789abcdef0123")] [InlineData("/api/other/p/0123456789abcdef0123")]
        [InlineData("/api/art/p%2F../0123456789abcdef0123")] [InlineData("/api/art/p/0123456789abcdef01234")]
        public void Bad_paths_are_rejected(string path) { Assert.False(ArtRoute.TryParse(path, out _, out _)); }

        [Fact] public void Url_round_trips() { Assert.True(ArtRoute.TryParse(ArtRoute.Url("plexamp-1", "0123456789abcdef0123"), out var p, out var h)); Assert.Equal("plexamp-1", p); Assert.Equal("0123456789abcdef0123", h); }
    }

    public class TokenRefTests
    {
        [Fact]
        public void Token_ref_and_env_resolve_through_the_callbacks()
        {
            var cfg = PlayersConfig.Load("[{\"id\":\"a\",\"url\":\"http://x:1\",\"tokenRef\":\"plex\"},{\"id\":\"b\",\"url\":\"http://x:2\",\"tokenEnv\":\"PLEX_B\"}]", k => k == "plex" ? "TKN" : null, k => k == "PLEX_B" ? "ENV" : null);
            Assert.Equal("TKN", cfg[0].Token); Assert.Equal("ENV", cfg[1].Token);
        }

        [Fact]
        public void The_raw_entry_is_kept_for_the_home_source()
        {
            var cfg = PlayersConfig.Load("[{\"id\":\"a\",\"url\":\"http://x:1\",\"extraKey\":5}]");
            Assert.Equal(5, (int)cfg[0].Raw["extraKey"]);
        }
    }

    public class HookWiringTests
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

        static PlayerConfig Cfg() { return new PlayerConfig { Id = "plexamp-1", Name = "Plexamp", Url = FakeNet.Amp, PlexUrl = FakeNet.Plex, Library = "Music", Token = FakeNet.Token }; }
        static async Task<bool> Until(Func<bool> f) { for (int i = 0; i < 300; i++) { if (f()) return true; await Task.Delay(10); } return f(); }

        static async Task<(PanelBus bus, Cl c, PlayerHubHook hook, FakeNet net, FakeHome e)> Make()
        {
            var net = new FakeNet { Timeline = MFx.Read("timeline-playing.xml") };
            var hub = PlayerHub.FromConfig(new[] { Cfg() }, net);
            var hook = new PlayerHubHook(hub) { Configs = new List<PlayerConfig> { Cfg() } };
            var e = new FakeHome();
            var bus = new PanelBus(e, null, hook) { FrameDelayMs = 0 }; hook.Attach(bus); bus.Start();
            var c = new Cl(); bus.AddClient(c);
            return (bus, c, hook, net, e);
        }

        [Fact]
        public async Task Snapshot_carries_players_with_the_art_route_and_no_token()
        {
            var (bus, c, hook, net, _) = await Make();
            await ((PlayerHub)hook.Hub).Get("plexamp-1").PollOnceAsync(CancellationToken.None);
            await bus.OnCommandAsync(c, "{\"cmd\":\"hello\",\"client\":\"web\"}");
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "snapshot")));
            var p = c.Messages().First(m => (string)m["type"] == "snapshot")["players"].Single();
            Assert.Equal("plexamp-1", (string)p["id"]); Assert.True((bool)p["online"]); Assert.Matches("^/api/art/plexamp-1/[0-9a-f]{20}$", (string)p["artUrl"]);
            Assert.DoesNotContain(FakeNet.Token, string.Join("", c.Frames));
            bus.Dispose(); hook.Dispose();
        }

        [Fact]
        public async Task Player_deltas_are_forwarded_as_seqless_delta_messages()
        {
            var (bus, c, hook, net, _) = await Make();
            await ((PlayerHub)hook.Hub).Get("plexamp-1").PollOnceAsync(CancellationToken.None);
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "delta")));
            var d = c.Messages().First(m => (string)m["type"] == "delta");
            Assert.Null(d["seq"]); Assert.All(d["changes"], x => Assert.Equal("player", (string)x["k"]));
            Assert.Contains(d["changes"], x => (string)x["prop"] == "online" && (bool)x["value"]);
            Assert.Contains(d["changes"], x => (string)x["prop"] == "state" && (string)x["value"] == "playing");
            Assert.True(hook.DeltasForwarded > 0);
            bus.Dispose(); hook.Dispose();
        }

        [Fact]
        public async Task Hub_messages_browse_and_errors_become_frames_with_the_reqId()
        {
            var (bus, c, hook, net, _) = await Make();
            await bus.OnCommandAsync(c, "{\"cmd\":\"player.browse\",\"player\":\"plexamp-1\",\"reqId\":\"r1\",\"path\":\"\",\"start\":0,\"count\":20}");
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "browse")));
            var b = c.Messages().First(m => (string)m["type"] == "browse");
            Assert.Equal("r1", (string)b["reqId"]); Assert.Equal("plexamp-1", (string)b["player"]); Assert.NotEmpty(b["items"]);
            await bus.OnCommandAsync(c, "{\"cmd\":\"player.browse\",\"player\":\"nope\",\"reqId\":\"r2\",\"path\":\"\"}");
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "error" && (string)m["reqId"] == "r2")));
            Assert.True(hook.MessagesForwarded >= 2);
            bus.Dispose(); hook.Dispose();
        }

        [Theory]
        [InlineData("{\"cmd\":\"player.transport\",\"player\":\"plexamp-1\",\"action\":\"next\"}", "skipNext")]
        [InlineData("{\"cmd\":\"player.transport\",\"player\":\"plexamp-1\",\"action\":\"pause\"}", "pause")]
        public async Task Player_commands_reach_the_player(string cmd, string expectedUrlPart)
        {
            var (bus, c, hook, net, _) = await Make();
            await ((PlayerHub)hook.Hub).Get("plexamp-1").PollOnceAsync(CancellationToken.None);
            await bus.OnCommandAsync(c, cmd);
            Assert.True(await Until(() => net.Calls(expectedUrlPart).Any()));
            bus.Dispose(); hook.Dispose();
        }

        [Fact]
        public async Task Without_a_hook_player_commands_answer_an_error()
        {
            var e = new FakeHome();
            var bus = new PanelBus(e) { FrameDelayMs = 0 }; bus.Start(); var c = new Cl(); bus.AddClient(c);
            await bus.OnCommandAsync(c, "{\"cmd\":\"player.transport\",\"player\":\"x\",\"action\":\"play\",\"reqId\":\"z\"}");
            Assert.True(await Until(() => c.Messages().Any(m => (string)m["type"] == "error" && (string)m["reqId"] == "z")));
            bus.Dispose();
        }

        [Fact]
        public async Task Art_is_served_through_the_hook_and_counted()
        {
            var (bus, c, hook, net, _) = await Make();
            await ((PlayerHub)hook.Hub).Get("plexamp-1").PollOnceAsync(CancellationToken.None);
            var hash = hook.Hub.Players[0].ArtUrl.Split('/').Last();
            Assert.True(ArtRoute.TryParse(hook.Hub.Players[0].ArtUrl, out var pid, out var h)); Assert.Equal(hash, h);
            Assert.NotNull(await hook.GetArtAsync(pid, h)); Assert.Null(await hook.GetArtAsync(pid, "ffffffffffffffffffff"));
            Assert.Equal(1, hook.ArtServed); Assert.Equal(1, hook.ArtMissed);
            bus.Dispose(); hook.Dispose();
        }
    }
}
