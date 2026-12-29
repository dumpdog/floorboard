using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Host;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Host.Tests
{
    public class AdminBackupTests
    {
        const string SvgA = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect id=\"a\" width=\"1\" height=\"1\" /></svg>";
        const string SvgB = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 20 20\"><rect id=\"b\" width=\"2\" height=\"2\" /></svg>";

        static string P(Rig t, string rel) { return Path.Combine(t.Dir, rel.Replace('/', Path.DirectorySeparatorChar)); }
        static string Read(Rig t, string rel) { return File.ReadAllText(P(t, rel)); }
        static void Write(Rig t, string rel, string text) { Directory.CreateDirectory(Path.GetDirectoryName(P(t, rel))); File.WriteAllText(P(t, rel), text); }
        static string[] Ids(JToken j) { return j["backups"].Select(b => (string)b["id"]).ToArray(); }
        static string Plan(string name) { return "{\"version\":1,\"floors\":[{\"id\":\"g\",\"name\":\"" + name + "\",\"svg\":\"floorplans/plan-a.svg\"}]}"; }

        [Fact]
        public void ListsOnlyTheAllowlistedBackups()
        {
            using (var t = new Rig().SignIn())
            {
                Assert.Empty(Ids(t.Call("GET", "backups").Json));
                foreach (var f in new[] { "config.json.bak", "players.json.bak", "floorplans/floorplan.json.bak", "floorplans/ground.svg.bak", "floorplans/attic.svg.bak" }) Write(t, f, "12345");
                foreach (var f in new[] { "secrets/ha-token.bak", "secrets/admin.json.bak", "admin.json.bak", "rev.txt.bak", "foo.txt.bak", "extra.svg.bak", "floorplans/rev.txt.bak", "floorplans/floorplan.svg.bak",
                    "floorplans/other.json.bak", "floorplans/.hidden.svg.bak", "floorplans/bad name.svg.bak", "floorplans/live.svg" }) Write(t, f, "x");
                var r = t.Call("GET", "backups");
                Assert.Equal(200, r.Status); Assert.True((bool)r.Json["ok"]);
                Assert.Equal(new[] { "config.json", "players.json", "floorplan.json", "floorplans/attic.svg", "floorplans/ground.svg" }, Ids(r.Json));
                var svg = r.Json["backups"].Last(); Assert.Equal("ground.svg", (string)svg["name"]); Assert.Equal(5, (long)svg["size"]);
                Assert.Matches("\"modifiedUtc\":\"\\d{4}-\\d\\d-\\d\\dT[0-9:.]+Z\"", r.Text);
            }
        }

        [Fact]
        public void NeedsASessionAndTheCsrfHeader()
        {
            using (var t = new Rig().SignIn())
            {
                Write(t, "config.json.bak", "{}");
                Assert.Equal(401, t.Call("GET", "backups", cookie: false).Status);
                Assert.Equal(401, t.Call("POST", "backups/restore", new { id = "config.json" }, cookie: false).Status);
                Assert.Equal(403, t.Call("POST", "backups/restore", new { id = "config.json" }, csrf: false).Status);
                Assert.Equal("{}", Read(t, "config.json.bak"));
            }
        }

        [Fact]
        public void RefusesAnythingOffTheAllowlist()
        {
            using (var t = new Rig().SignIn())
            {
                Write(t, "secrets/ha-token", "live"); Write(t, "secrets/ha-token.bak", "old"); Write(t, "secrets/action-pin.bak", "old"); Write(t, "admin.json.bak", "{}"); Write(t, "foo.txt.bak", "old"); Write(t, "secrets/x.svg.bak", SvgA);
                foreach (var id in new[] { "../secrets/ha-token", "secrets/ha-token", "secrets/action-pin", "admin.json", "secrets/admin.json", "foo.txt", "rev.txt", "", "config.json.bak", "./config.json", "CONFIG.JSON",
                    "floorplans/../secrets/x.svg", "floorplans/..\\secrets\\x.svg", "floorplans/floorplan.svg", "floorplans/floorplan.json", "floorplans/rev.txt", "ground.svg", "floorplans/a.svg\n", "floorplans/" })
                    Assert.True(t.Call("POST", "backups/restore", new { id }).Status == 400, id);
                Assert.Equal(400, t.Call("POST", "backups/restore", "{\"id\":5}").Status);
                Assert.Equal(400, t.Call("POST", "backups/restore", "{}").Status);
                Assert.Equal(400, t.Call("POST", "backups/restore", "[]").Status);
                Assert.Equal("live", Read(t, "secrets/ha-token"));
                Assert.Equal(404, t.Call("POST", "backups/restore", new { id = "players.json" }).Status);
                Assert.Equal(404, t.Call("POST", "backups/restore", new { id = "floorplans/nothing.svg" }).Status);
            }
        }

        [Fact]
        public void APlayersFileOutsideTheDataFolderIsLeftAlone()
        {
            using (var t = new Rig().SignIn())
            {
                Write(t, "players.json.bak", "[]"); t.Cfg.PlayersFile = P(t, "elsewhere/players.json");
                Assert.Empty(Ids(t.Call("GET", "backups").Json));
                Assert.Equal(400, t.Call("POST", "backups/restore", new { id = "players.json" }).Status);
            }
        }

        [Theory]
        [InlineData("config.json", "{\"source\":\"ha\",\"ha\":{\"url\":\"http://old.example:8123\"}}", "{\"source\":\"ha\",\"ha\":{\"url\":\"http://new.example:8123\"}}")]
        [InlineData("players.json", "[]", "{\"players\":[]}")]
        public void SettingsSwapWithTheirBackupAndASecondRestoreUndoes(string id, string old, string live)
        {
            using (var t = new Rig().SignIn())
            {
                int reloads = 0; t.Ctx.Reload = () => { reloads++; return Task.CompletedTask; };
                Write(t, id, live); Write(t, id + ".bak", old);
                var r = t.Call("POST", "backups/restore", new { id });
                Assert.Equal(200, r.Status); Assert.Equal(id, (string)r.Json["id"]); Assert.True((bool)r.Json["reloaded"]); Assert.False((bool)r.Json["restartNeeded"]);
                Assert.Null(r.Json["rev"]); Assert.Equal(new[] { id }, Ids(r.Json));
                Assert.Equal(old, Read(t, id)); Assert.Equal(live, Read(t, id + ".bak")); Assert.Equal(1, reloads);
                Assert.Equal(200, t.Call("POST", "backups/restore", new { id }).Status);
                Assert.Equal(live, Read(t, id)); Assert.Equal(old, Read(t, id + ".bak")); Assert.Equal(2, reloads);
                Assert.Empty(t.FpChanged);
                Assert.Contains(t.Logs.Last(50), l => l.EndsWith("INFO admin: restored " + id + " from backup"));
            }
        }

        [Fact]
        public void FloorPlanFilesSwapBumpTheRevisionAndTellThePanels()
        {
            using (var t = new Rig().SignIn())
            {
                int reloads = 0; t.Ctx.Reload = () => { reloads++; return Task.CompletedTask; };
                Assert.True(t.Fp.SaveSvg("plan-a.svg", SvgA).Ok); Assert.True(t.Fp.SaveSvg("plan-a.svg", SvgB).Ok);
                Assert.True(t.Fp.Save(Plan("Old")).Ok); Assert.True(t.Fp.Save(Plan("New")).Ok);
                foreach (var (id, file) in new[] { ("floorplan.json", "floorplans/floorplan.json"), ("floorplans/plan-a.svg", "floorplans/plan-a.svg") })
                {
                    string live = Read(t, file), old = Read(t, file + ".bak"); long rev = t.Fp.Rev; t.FpChanged.Clear();
                    Assert.NotEqual(live, old);
                    var r = t.Call("POST", "backups/restore", new { id });
                    Assert.Equal(200, r.Status); Assert.Equal(rev + 1, (long)r.Json["rev"]); Assert.False((bool)r.Json["reloaded"]); Assert.False((bool)r.Json["restartNeeded"]);
                    Assert.Equal(old, Read(t, file)); Assert.Equal(live, Read(t, file + ".bak"));
                    Assert.Equal(200, t.Call("POST", "backups/restore", new { id }).Status);
                    Assert.Equal(live, Read(t, file)); Assert.Equal(old, Read(t, file + ".bak"));
                    Assert.Equal(new[] { rev + 1, rev + 2 }, t.FpChanged);
                }
                Assert.Equal(0, reloads);
            }
        }

        [Theory]
        [InlineData("config.json", "{\"source\":\"ha\"")]
        [InlineData("config.json", "[]")]
        [InlineData("config.json", "{\"source\":\"other\"}")]
        [InlineData("config.json", "{\"ha\":{\"url\":\"javascript:alert(1)\"}}")]
        [InlineData("config.json", "{\"source\":\"crestron\"}")]
        [InlineData("config.json", "{\"port\":\"abc\"}")]
        [InlineData("config.json", "{\"playersFile\":{}}")]
        [InlineData("config.json", "{\"admin\":{\"enabled\":false}}")]
        [InlineData("players.json", "[{\"id\":")]
        [InlineData("players.json", "5")]
        [InlineData("floorplan.json", "{\"version\":2,\"floors\":[]}")]
        [InlineData("floorplan.json", "")]
        [InlineData("floorplans/plan-a.svg", "<svg viewBox=\"0 0 1 1\"><rect>")]
        [InlineData("floorplans/plan-a.svg", "<html/>")]
        public void ADamagedBackupIsRefusedAndTheLiveFileStays(string id, string bad)
        {
            using (var t = new Rig().SignIn())
            {
                int reloads = 0; t.Ctx.Reload = () => { reloads++; return Task.CompletedTask; };
                Write(t, "players.json", "[]"); Write(t, "floorplans/plan-a.svg", SvgA);
                string file = id == "floorplan.json" ? "floorplans/floorplan.json" : id, live = Read(t, file); long rev = t.Fp.Rev;
                Write(t, file + ".bak", bad);
                var r = t.Call("POST", "backups/restore", new { id });
                Assert.Equal(422, r.Status); Assert.False((bool)r.Json["ok"]);
                Assert.Equal(live, Read(t, file)); Assert.Equal(bad, Read(t, file + ".bak"));
                Assert.Equal(rev, t.Fp.Rev); Assert.Equal(0, reloads); Assert.Empty(t.FpChanged);
            }
        }

        [Fact]
        public void BinaryAndOversizedBackupsAreRefused()
        {
            using (var t = new Rig().SignIn())
            {
                string live = Read(t, "config.json");
                File.WriteAllBytes(P(t, "config.json.bak"), new byte[] { 0x7b, 0xff, 0xfe, 0x7d });
                Assert.Equal(422, t.Call("POST", "backups/restore", new { id = "config.json" }).Status);
                Write(t, "config.json.bak", "{}" + new string(' ', 1024 * 1024));
                Assert.Equal(422, t.Call("POST", "backups/restore", new { id = "config.json" }).Status);
                Assert.Equal(live, Read(t, "config.json"));
            }
        }

        [Fact]
        public void APortChangeStillNeedsARestart()
        {
            using (var t = new Rig().SignIn())
            {
                t.Ctx.Reload = () => Task.CompletedTask;
                var j = JObject.Parse(Read(t, "config.json")); j["port"] = 9000; Write(t, "config.json.bak", j.ToString());
                var r = t.Call("POST", "backups/restore", new { id = "config.json" });
                Assert.Equal(200, r.Status); Assert.True((bool)r.Json["reloaded"]); Assert.True((bool)r.Json["restartNeeded"]);
            }
        }

        [Fact]
        public void TheBackupOfARealSaveBringsTheOldSettingBack()
        {
            using (var t = new Rig().SignIn())
            {
                t.Call("PUT", "config", new { ha = new { switches = new[] { "switch.pump" } } });
                t.Call("PUT", "config", new { ha = new { switches = new string[0] } });
                Assert.Equal(200, t.Call("POST", "backups/restore", new { id = "config.json" }).Status);
                Assert.Equal("switch.pump", (string)t.Call("GET", "config").Json["config"]["ha"]["switches"].Single());
            }
        }
    }
}
