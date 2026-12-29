using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Floorboard.Host;
using Floorboard.Host.Admin;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Host.Tests
{
    /// <summary>An admin API over a temp data folder, driven without a socket.</summary>
    public sealed class Rig : IDisposable
    {
        public const string Sentinel = "SENTINEL-TOKEN-9f3a1c77d2e4b6a8";
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "fb-api-" + Guid.NewGuid().ToString("N"));
        public readonly Config Cfg; public readonly AdminApi Api; public readonly AdminContext Ctx; public readonly LogRing Logs = new LogRing(500);
        public readonly FloorplanStore Fp; public readonly List<long> FpChanged = new List<long>(); public readonly List<(string Style, string Theme)> PanelChanged = new List<(string, string)>(); public int Restarts;
        public DateTime Now = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        public HaSnapshot Snapshot = new HaSnapshot(); public Func<HaOptions, Exception> HaFail = o => null; public readonly List<HaOptions> HaCalls = new List<HaOptions>();
        public string Cookie;

        public Rig()
        {
            Directory.CreateDirectory(Dir);
            Cfg = Config.Defaults(Dir); File.WriteAllText(Path.Combine(Dir, "config.json"), Cfg.ToJson().ToString());
            Fp = new FloorplanStore(Path.Combine(Dir, "floorplans")); Fp.Init();
            Cfg = Config.Load(Dir, s => { });
            Action<string> log = s => Logs.Add(Redactor.Apply(s));
            Ctx = new AdminContext
            {
                Cfg = Cfg, Version = "9.9.9", Log = log, Logs = Logs, Floorplans = Fp, Now = () => Now,
                Account = new AdminAccount(Path.Combine(Dir, "secrets", "admin.json"), 1000), Sessions = new SessionStore(() => Now), Limiter = new RateLimiter(5, TimeSpan.FromMinutes(1), () => Now), Secrets = new SecretStore(Cfg),
                Model = () => new HomeModel(), SourceName = () => "ha", SourceHealth = () => "HA UP", StatusText = () => "status text", PlayerCount = () => 0,
                FloorplanChanged = rev => FpChanged.Add(rev), PanelDefaultsChanged = (style, theme) => PanelChanged.Add((style, theme)), Restart = () => Restarts++, RestartDelayMs = 0,
                HaFetch = (o, t) => { HaCalls.Add(o); var e = HaFail(o); if (e != null) throw e; return Task.FromResult(Snapshot); },
            };
            Api = new AdminApi(Ctx);
        }
        public void Dispose() { try { Directory.Delete(Dir, true); } catch (Exception) { } }

        public AdminResponse Call(string method, string route, object body = null, bool csrf = true, bool cookie = true, string ip = "10.0.0.5", Dictionary<string, string> headers = null, byte[] raw = null)
        {
            var r = new AdminRequest { Method = method, Path = AdminApi.Prefix + route, RemoteIp = ip };
            int q = route.IndexOf('?'); if (q >= 0) { r.Path = AdminApi.Prefix + route.Substring(0, q); r.Query = System.Web.HttpUtility.ParseQueryString(route.Substring(q + 1)); }
            r.Headers["Host"] = "h:8095"; if (csrf) r.Headers[Csrf.Header] = "1";
            if (headers != null) foreach (var kv in headers) r.Headers[kv.Key] = kv.Value;
            if (cookie) r.Cookie = Cookie;
            r.Body = raw ?? (body == null ? new byte[0] : Encoding.UTF8.GetBytes(body is string s ? s : JToken.FromObject(body).ToString()));
            var res = Api.HandleAsync(r).GetAwaiter().GetResult();
            if (res.SetCookie != null) { var v = res.SetCookie.Split(';')[0].Split('=')[1]; Cookie = v == "" ? null : v; }
            return res;
        }

        public Rig SignIn() { var r = Call("POST", "setup", new { password = "a good password" }); Assert.Equal(200, r.Status); return this; }
    }

    public class SessionFlowTests
    {
        [Fact]
        public void FirstVisitSetsPasswordThenLoginIsRequired()
        {
            using (var t = new Rig())
            {
                Assert.Equal("setup", (string)t.Call("GET", "session").Json["state"]);
                Assert.Equal(401, t.Call("GET", "status").Status);
                Assert.Equal(400, t.Call("POST", "setup", new { password = "short" }).Status);
                var ok = t.Call("POST", "setup", new { password = "a good password" });
                Assert.Equal(200, ok.Status);
                Assert.Equal("authenticated", (string)t.Call("GET", "session").Json["state"]);
                Assert.Equal(200, t.Call("GET", "status").Status);
                Assert.Equal(409, t.Call("POST", "setup", new { password = "another good one" }).Status);   // cannot be taken over later
                t.Call("POST", "logout"); Assert.Null(t.Cookie);
                Assert.Equal("login", (string)t.Call("GET", "session").Json["state"]);
                Assert.Equal(401, t.Call("GET", "status").Status);
                Assert.Equal(401, t.Call("POST", "login", new { password = "nope nope nope" }).Status);
                Assert.Equal(200, t.Call("POST", "login", new { password = "a good password" }).Status);
                Assert.Equal(200, t.Call("GET", "status").Status);
            }
        }

        [Fact]
        public async Task CookieIsHttpOnlySameSiteStrictAndSecureOnHttps()
        {
            using (var t = new Rig())
            {
                var r = t.Call("POST", "setup", new { password = "a good password" });
                Assert.Contains("HttpOnly", r.SetCookie); Assert.Contains("SameSite=Strict", r.SetCookie); Assert.Contains("Path=/", r.SetCookie); Assert.DoesNotContain("Secure", r.SetCookie);
                var req = new AdminRequest { Method = "POST", Path = AdminApi.Prefix + "login", IsSecure = true, Body = Encoding.UTF8.GetBytes("{\"password\":\"a good password\"}") };
                req.Headers[Csrf.Header] = "1"; var s = await t.Api.HandleAsync(req);
                Assert.Contains("; Secure", s.SetCookie);
            }
        }

        [Fact]
        public void SessionExpiresAfterTwelveIdleHours()
        {
            using (var t = new Rig().SignIn())
            {
                t.Now = t.Now.AddHours(11); Assert.Equal(200, t.Call("GET", "status").Status);
                t.Now = t.Now.AddHours(13); Assert.Equal(401, t.Call("GET", "status").Status);
            }
        }

        [Fact]
        public void FailedLoginsAreRateLimitedPerIp()
        {
            using (var t = new Rig().SignIn())
            {
                t.Call("POST", "logout");
                for (int i = 0; i < 5; i++) Assert.True(new[] { 401, 429 }.Contains(t.Call("POST", "login", new { password = "bad bad bad" }).Status));
                var blocked = t.Call("POST", "login", new { password = "a good password" });      // even the right one is refused while blocked
                Assert.Equal(429, blocked.Status); Assert.True(blocked.Headers.ContainsKey("Retry-After"));
                Assert.Equal(401, t.Call("POST", "login", new { password = "bad bad bad" }, ip: "10.9.9.9").Status);   // another client is fine
                t.Now = t.Now.AddSeconds(61);
                Assert.Equal(200, t.Call("POST", "login", new { password = "a good password" }).Status);
            }
        }

        [Fact]
        public void MutatingCallsNeedTheHeaderAndAMatchingOrigin()
        {
            using (var t = new Rig().SignIn())
            {
                Assert.Equal(403, t.Call("PUT", "config", new { source = "ha" }, csrf: false).Status);
                Assert.Equal(403, t.Call("POST", "logout", csrf: false).Status);
                Assert.Equal(403, t.Call("PUT", "config", new { source = "ha" }, headers: new Dictionary<string, string> { { "Origin", "http://evil.example" } }).Status);
                Assert.Equal(200, t.Call("PUT", "config", new { source = "ha" }, headers: new Dictionary<string, string> { { "Origin", "http://h:8095" } }).Status);
                Assert.Equal(200, t.Call("GET", "config", csrf: false).Status);
            }
        }

        [Fact]
        public void ChangePasswordNeedsTheCurrentOneAndEndsOtherSessions()
        {
            using (var t = new Rig().SignIn())
            {
                string old = t.Cookie;
                Assert.Equal(403, t.Call("POST", "password", new { current = "wrong wrong", @new = "brand new password" }).Status);
                Assert.Equal(400, t.Call("POST", "password", new { current = "a good password", @new = "short" }).Status);
                Assert.Equal(200, t.Call("POST", "password", new { current = "a good password", @new = "brand new password" }).Status);
                Assert.NotEqual(old, t.Cookie);
                string fresh = t.Cookie; t.Cookie = old; Assert.Equal(401, t.Call("GET", "status").Status);
                t.Cookie = fresh; Assert.Equal(200, t.Call("GET", "status").Status);
            }
        }

        [Fact]
        public void BodyLimits()
        {
            using (var t = new Rig().SignIn())
            {
                Assert.Equal(413, t.Call("PUT", "players", raw: new byte[AdminApi.MaxBody + 1]).Status);
                Assert.Equal(413, t.Call("POST", "floorplans/svg", raw: new byte[AdminApi.MaxSvgBody + 1]).Status);
                Assert.Equal(AdminApi.MaxSvgBody, AdminApi.BodyLimit("/api/admin/floorplans/svg"));
            }
        }

        [Fact]
        public void SessionIncludesPanelThemeAndReflectsLiveConfigUpdates()
        {
            using (var t = new Rig())
            {
                var beforeSetup = t.Call("GET", "session").Json;
                Assert.Equal("setup", (string)beforeSetup["state"]);
                Assert.Equal("glass", (string)beforeSetup["panel"]["style"]);
                Assert.Equal("dark", (string)beforeSetup["panel"]["theme"]);

                t.SignIn();
                var authed = t.Call("GET", "session").Json;
                Assert.Equal("authenticated", (string)authed["state"]);
                Assert.Equal("glass", (string)authed["panel"]["style"]);
                Assert.Equal("dark", (string)authed["panel"]["theme"]);

                var put = t.Call("PUT", "config", new { panel = new { style = "studio", theme = "light" } });
                Assert.Equal(200, put.Status);

                var updated = t.Call("GET", "session").Json;
                Assert.Equal("studio", (string)updated["panel"]["style"]);
                Assert.Equal("light", (string)updated["panel"]["theme"]);

                t.Call("POST", "logout");
                var loggedOut = t.Call("GET", "session").Json;
                Assert.Equal("login", (string)loggedOut["state"]);
                Assert.Equal("studio", (string)loggedOut["panel"]["style"]);
                Assert.Equal("light", (string)loggedOut["panel"]["theme"]);
            }
        }

        [Fact]
        public void UnknownRoutesAre404()
        {
            using (var t = new Rig().SignIn()) { Assert.Equal(404, t.Call("GET", "nothing").Status); }
        }
    }

    public class ConfigTests
    {
        [Fact]
        public void PutWritesAtomicallyKeepsBakAndOtherFields()
        {
            using (var t = new Rig().SignIn())
            {
                string path = Path.Combine(t.Dir, "config.json"); string before = File.ReadAllText(path);
                var r = t.Call("PUT", "config", new { source = "ha", ha = new { url = "http://ha.example:8123/", exclude = new[] { "light.*_test", "climate.home_assistant_*" } }, security = new { allowArm = false } });
                Assert.Equal(200, r.Status); Assert.True((bool)r.Json["restartNeeded"]);
                var j = JObject.Parse(File.ReadAllText(path));
                Assert.Equal("http://ha.example:8123", (string)j["ha"]["url"]);
                Assert.Equal(2, ((JArray)j["ha"]["exclude"]).Count);
                Assert.False((bool)j["security"]["allowArm"]); Assert.True((bool)j["security"]["allowDisarm"]);
                Assert.Equal(8095, (int)j["port"]); Assert.NotNull((string)j["ha"]["tokenFile"]);     // untouched fields survive
                Assert.Equal(before, File.ReadAllText(path + ".bak"));
                Assert.False(File.Exists(path + ".tmp"));
                Assert.Equal("http://ha.example:8123", (string)t.Call("GET", "config").Json["config"]["ha"]["url"]);   // GET shows what is saved
            }
        }

        [Theory]
        [InlineData("{\"source\":\"zigbee\"}")]
        [InlineData("{\"ha\":{\"url\":\"ha.local:8123\"}}")]
        [InlineData("{\"ha\":{\"url\":\"ftp://ha.local\"}}")]
        [InlineData("{\"ha\":{\"url\":\"http://user:pw@ha.local\"}}")]
        [InlineData("{\"ha\":{\"exclude\":[\"light kitchen\"]}}")]
        [InlineData("{\"ha\":{\"exclude\":[\"nodot\"]}}")]
        [InlineData("{\"ha\":{\"exclude\":[\"\"]}}")]
        [InlineData("{\"ha\":{\"exclude\":\"light.*\"}}")]
        [InlineData("{\"security\":{\"allowArm\":\"yes\"}}")]
        [InlineData("{\"source\":\"crestron\"}")]
        [InlineData("{\"crestron\":{\"host\":\"a b\"}}")]
        [InlineData("{\"panel\":\"studio\"}")]
        [InlineData("{\"panel\":{\"style\":\"neon\"}}")]
        [InlineData("{\"panel\":{\"style\":123}}")]
        [InlineData("{\"panel\":{\"theme\":\"sepia\"}}")]
        [InlineData("{\"panel\":{\"theme\":null}}")]
        public void InvalidSettingsAreRejectedAndNothingIsWritten(string body)
        {
            using (var t = new Rig().SignIn())
            {
                string before = File.ReadAllText(Path.Combine(t.Dir, "config.json"));
                var r = t.Call("PUT", "config", body);
                Assert.Equal(422, r.Status); Assert.NotEmpty((JArray)r.Json["errors"]);
                Assert.Equal(before, File.ReadAllText(Path.Combine(t.Dir, "config.json"))); Assert.False(File.Exists(Path.Combine(t.Dir, "config.json.bak")));
            }
        }

        [Fact]
        public void CrestronNeedsAHost()
        {
            using (var t = new Rig().SignIn())
                Assert.Equal(200, t.Call("PUT", "config", new { source = "crestron", crestron = new { host = "192.0.2.10" } }).Status);
        }

        [Fact]
        public void PortAndPathsAreReadOnly()
        {
            using (var t = new Rig().SignIn())
            {
                t.Call("PUT", "config", new { port = 1234, playersFile = "/etc/passwd", floorplansDir = "/tmp/x", source = "ha" });
                var j = JObject.Parse(File.ReadAllText(Path.Combine(t.Dir, "config.json")));
                Assert.Equal(8095, (int)j["port"]); Assert.EndsWith("players.json", (string)j["playersFile"]);
            }
        }

        [Fact]
        public void AdminCanBeDisabledInTheFile()
        {
            using (var t = new Rig())
            {
                var j = JObject.Parse(File.ReadAllText(Path.Combine(t.Dir, "config.json"))); j["admin"] = new JObject { ["enabled"] = false };
                File.WriteAllText(Path.Combine(t.Dir, "config.json"), j.ToString());
                Assert.False(Config.Load(t.Dir, s => { }).AdminEnabled);
                Assert.True(Config.Defaults(t.Dir).AdminEnabled);
            }
        }

        [Fact]
        public void GlobMatching()
        {
            Assert.True(GlobRules.Matches(new[] { "light.*_test" }, "light.Kitchen_TEST"));
            Assert.False(GlobRules.Matches(new[] { "light.*_test" }, "light.kitchen"));
            Assert.True(GlobRules.Matches(new[] { "light.kitchen" }, "light.kitchen")); Assert.False(GlobRules.Matches(new[] { "light.kitchen" }, "light.kitchen2"));
            Assert.False(GlobRules.Matches(new string[0], "light.x"));
        }

        [Fact]
        public void ConfigLoadReadsPanelDefaultsAndIgnoresInvalidValues()
        {
            using (var t = new Rig())
            {
                var def = Config.Defaults(t.Dir);
                Assert.Equal("glass", def.PanelStyle); Assert.Equal("dark", def.PanelTheme);
                Assert.Equal("glass", (string)def.ToJson()["panel"]["style"]); Assert.Equal("dark", (string)def.ToJson()["panel"]["theme"]);

                string path = Path.Combine(t.Dir, "config.json");
                File.WriteAllText(path, "{\"port\":8095}");
                var missing = Config.Load(t.Dir, _ => { });
                Assert.Equal("glass", missing.PanelStyle); Assert.Equal("dark", missing.PanelTheme);

                File.WriteAllText(path, "{\"panel\":{\"style\":\" Studio \",\"theme\":\" LIGHT \"}}");
                var valid = Config.Load(t.Dir, _ => { });
                Assert.Equal("studio", valid.PanelStyle); Assert.Equal("light", valid.PanelTheme);

                File.WriteAllText(path, "{\"panel\":{\"style\":\"retro\",\"theme\":\"midnight\"}}");
                var invalid = Config.Load(t.Dir, _ => { });
                Assert.Equal("glass", invalid.PanelStyle); Assert.Equal("dark", invalid.PanelTheme);

                File.WriteAllText(path, "{\"panel\":{\"style\":42,\"theme\":true}}");
                var wrongTypes = Config.Load(t.Dir, _ => { });
                Assert.Equal("glass", wrongTypes.PanelStyle); Assert.Equal("dark", wrongTypes.PanelTheme);
            }
        }

        [Fact]
        public void PutPanelDefaultsAppliesLiveWithoutRestart()
        {
            using (var t = new Rig().SignIn())
            {
                var get0 = t.Call("GET", "config");
                Assert.Equal("glass", (string)get0.Json["config"]["panel"]["style"]);
                Assert.Equal("dark", (string)get0.Json["config"]["panel"]["theme"]);
                Assert.False((bool)get0.Json["restartNeeded"]);

                var r = t.Call("PUT", "config", new { panel = new { style = " Studio ", theme = "Light" } });
                Assert.Equal(200, r.Status);
                Assert.False((bool)r.Json["restartNeeded"]);
                Assert.False(t.Api.RestartNeeded);
                Assert.Equal("studio", t.Cfg.PanelStyle);
                Assert.Equal("light", t.Cfg.PanelTheme);
                Assert.Equal("studio", (string)r.Json["config"]["panel"]["style"]);
                Assert.Equal("light", (string)r.Json["config"]["panel"]["theme"]);
                Assert.Equal(new[] { ("studio", "light") }, t.PanelChanged);

                var disk = JObject.Parse(File.ReadAllText(Path.Combine(t.Dir, "config.json")));
                Assert.Equal("studio", (string)disk["panel"]["style"]);
                Assert.Equal("light", (string)disk["panel"]["theme"]);

                var r2 = t.Call("PUT", "config", new { panel = new { theme = "dark" } });
                Assert.Equal(200, r2.Status);
                Assert.False((bool)r2.Json["restartNeeded"]);
                Assert.Equal("studio", t.Cfg.PanelStyle);
                Assert.Equal("dark", t.Cfg.PanelTheme);
                Assert.Equal(new[] { ("studio", "light"), ("studio", "dark") }, t.PanelChanged);

                var badStyle = t.Call("PUT", "config", new { panel = new { style = "bogus" } });
                Assert.Equal(422, badStyle.Status);
                Assert.Contains("panel.style must be \"glass\" or \"studio\"", ((JArray)badStyle.Json["errors"]).Select(x => (string)x));

                var badTheme = t.Call("PUT", "config", new { panel = new { theme = "bogus" } });
                Assert.Equal(422, badTheme.Status);
                Assert.Contains("panel.theme must be \"dark\" or \"light\"", ((JArray)badTheme.Json["errors"]).Select(x => (string)x));
            }
        }

        [Fact]
        public void PutPanelDefaultsWithHaUrlAppliesPanelLiveAndSetsRestartNeeded()
        {
            using (var t = new Rig().SignIn())
            {
                var r = t.Call("PUT", "config", new { panel = new { style = "studio", theme = "light" }, ha = new { url = "http://ha2.example:8123" } });
                Assert.Equal(200, r.Status);
                Assert.True((bool)r.Json["restartNeeded"]);
                Assert.True(t.Api.RestartNeeded);
                Assert.Equal("studio", t.Cfg.PanelStyle);
                Assert.Equal("light", t.Cfg.PanelTheme);
                Assert.Equal(new[] { ("studio", "light") }, t.PanelChanged);
                var disk = JObject.Parse(File.ReadAllText(Path.Combine(t.Dir, "config.json")));
                Assert.Equal("studio", (string)disk["panel"]["style"]);
                Assert.Equal("light", (string)disk["panel"]["theme"]);
                Assert.Equal("http://ha2.example:8123", (string)disk["ha"]["url"]);
            }
        }
    }

    public class SecretTests
    {
        [Fact]
        public void SecretsAreWriteOnlyAndNeverLogged()
        {
            using (var t = new Rig().SignIn())
            {
                Assert.All((JArray)t.Call("GET", "secrets").Json["secrets"], s => Assert.False((bool)s["present"]));
                var put = t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                Assert.Equal(200, put.Status);
                Assert.Contains(Rig.Sentinel, File.ReadAllText(t.Cfg.HaTokenFile));          // stored in the secret file...
                Assert.DoesNotContain(Rig.Sentinel, put.Text);                               // ...and nowhere else
                var list = t.Call("GET", "secrets"); Assert.DoesNotContain(Rig.Sentinel, list.Text);
                var ha = ((JArray)list.Json["secrets"]).First(s => (string)s["name"] == "ha-token");
                Assert.True((bool)ha["present"]); Assert.NotNull((string)ha["updated"]);
                foreach (var route in new[] { "config", "status", "players", "entities", "floorplans", "logs?lines=500" })
                    Assert.DoesNotContain(Rig.Sentinel, t.Call("GET", route).Text);
                Assert.DoesNotContain(Rig.Sentinel, string.Join("\n", t.Logs.Last(500)));
                Assert.Contains(t.Logs.Last(500), l => l.Contains("secret 'ha-token' replaced"));
            }
        }

        [Fact]
        public void BadTokensAreRefusedWithoutEchoingThem()
        {
            using (var t = new Rig().SignIn())
            {
                foreach (var bad in new[] { "short", "has space in it 12345", "line\nbreak12345", new string('x', 5000) })
                {
                    var r = t.Call("PUT", "secret/plex-token", new { value = bad }); Assert.Equal(400, r.Status);
                    Assert.DoesNotContain("has space", r.Text);
                }
                Assert.False(File.Exists(t.Cfg.PlexTokenFile));
                Assert.Equal(404, t.Call("PUT", "secret/other", new { value = "abcdefgh12" }).Status);
            }
        }

        [Fact]
        public void CrestronCredentialsStoredAsJsonAndNotReturned()
        {
            using (var t = new Rig().SignIn())
            {
                string pw = "CRESTRON-PW-SENTINEL-88";
                var r = t.Call("PUT", "secret/crestron", new { user = "setup", password = pw });
                Assert.Equal(200, r.Status); Assert.DoesNotContain(pw, r.Text);
                var f = JObject.Parse(File.ReadAllText(t.Cfg.CrestronCredentialsFile)); Assert.Equal("setup", (string)f["user"]); Assert.Equal(pw, (string)f["password"]);
                Assert.DoesNotContain(pw, t.Call("GET", "secrets").Text);
                Assert.Equal(400, t.Call("PUT", "secret/crestron", new { user = "", password = pw }).Status);
            }
        }

        [Fact]
        public void SecretFilesAreOwnerOnlyWhereTheOsHasModes()
        {
            if (OperatingSystem.IsWindows()) return;
            using (var t = new Rig().SignIn())
            {
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(t.Cfg.HaTokenFile));
            }
        }
    }

    public class HaTests
    {
        static HaSnapshot Snap()
        {
            var s = new HaSnapshot { Version = "2026.5.1", LocationName = "Home", Areas = { "Kitchen", "Den" } };
            s.Entities.Add(new HaEntityInfo { EntityId = "light.kitchen", Domain = "light", Name = "Kitchen", Area = "Kitchen", State = "on" });
            s.Entities.Add(new HaEntityInfo { EntityId = "light.old_test", Domain = "light", Name = "Old", State = "off" });
            s.Entities.Add(new HaEntityInfo { EntityId = "media_player.den_sonos", Domain = "media_player", Name = "Den", Area = "Den", Platform = "sonos", State = "idle" });
            s.Entities.Add(new HaEntityInfo { EntityId = "media_player.off_one", Domain = "media_player", Name = "Off", Platform = "cast", State = "unavailable", Disabled = true });
            s.Entities.Add(new HaEntityInfo { EntityId = "camera.door", Domain = "camera", Name = "Door", State = "idle" });
            return s;
        }

        [Fact]
        public void TestConnectionReturnsCountsNotSecrets()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = Snap();
                var r = t.Call("POST", "test/ha", new { url = "http://ha.example:8123", token = Rig.Sentinel });
                Assert.Equal(200, r.Status); var j = r.Json;
                Assert.True((bool)j["ok"]); Assert.Equal("2026.5.1", (string)j["version"]); Assert.Equal(2, (int)j["areas"]); Assert.Equal(2, (int)j["lights"]); Assert.Equal(1, (int)j["mediaPlayers"]); Assert.Equal(1, (int)j["cameras"]);
                Assert.DoesNotContain(Rig.Sentinel, r.Text); Assert.Equal(Rig.Sentinel, t.HaCalls.Single().Token);
                Assert.DoesNotContain(Rig.Sentinel, string.Join("\n", t.Logs.Last(500)));
            }
        }

        static void Add(HaSnapshot s, string id, string area = "", string category = "", bool disabled = false)
        {
            s.Entities.Add(new HaEntityInfo { EntityId = id, Domain = id.Split('.')[0], Name = id, Area = area, Category = category, Disabled = disabled, State = "on" });
        }

        static HaSnapshot SnapWithSwitches()
        {
            var s = Snap();
            Add(s, "lock.front", "Kitchen"); Add(s, "lock.old", "Kitchen", disabled: true);
            Add(s, "cover.blind", "Kitchen"); Add(s, "cover.garage", "Den");
            Add(s, "switch.pump", "Kitchen"); Add(s, "input_boolean.guest", "Den"); Add(s, "switch.plug_test", "Den"); Add(s, "switch.led", "Kitchen", "config"); Add(s, "switch.diag", "Kitchen", "diagnostic");
            Add(s, "script.night", "Kitchen"); Add(s, "button.bell"); Add(s, "input_button.x", "Den"); Add(s, "button.restart", "Kitchen", "config");
            return s;
        }

        static int[] Counts(JToken j) { return new[] { "locks", "covers", "switches", "scripts" }.Select(k => (int)j[k]).ToArray(); }

        [Fact]
        public void ConnectTestAndDiscoverCountLocksCoversSwitchesAndScripts()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = SnapWithSwitches();
                Assert.Equal(new[] { 1, 2, 3, 3 }, Counts(t.Call("POST", "test/ha", new { url = "http://ha.example:8123", token = Rig.Sentinel }).Json));
                Assert.Equal(new[] { 1, 2, 3, 3 }, Counts(t.Call("POST", "setup/connect-ha", new { url = "http://ha.example:8123", token = Rig.Sentinel }).Json));
                t.Call("PUT", "config", new { ha = new { exclude = new[] { "switch.*_test" } } });
                var d = t.Call("GET", "discover/setup").Json;
                Assert.Equal(new[] { 1, 2, 2, 3 }, Counts(d));   // excluded entities do not count here
                Assert.Equal(new[] { 1, 1, 1, 1 }, Counts(d["areas"].Single(a => (string)a["name"] == "Kitchen")));
                Assert.Equal(new[] { 0, 1, 1, 1 }, Counts(d["areas"].Single(a => (string)a["name"] == "Den")));
                var ids = d["entities"].Select(e => (string)e["entityId"]).ToList();
                Assert.Contains("lock.front", ids); Assert.Contains("cover.blind", ids);
                Assert.DoesNotContain("switch.pump", ids);   // opt-in, so there is nothing to exclude in the wizard
            }
        }

        [Fact]
        public void TheHomeAssistantAddressForLinksHasNoTrailingSlashAndNoCredentials()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = Snap(); t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                string file = Path.Combine(t.Dir, "config.json");
                File.WriteAllText(file, "{\"ha\":{\"url\":\"http://ha.example:8123/\"}}");
                foreach (var route in new[] { "config", "entities", "ha/entities" }) Assert.Equal("http://ha.example:8123", (string)t.Call("GET", route).Json["haUrl"]);
                foreach (var bad in new[] { "javascript:alert(1)", "http://user:pw@ha.example" })
                {
                    File.WriteAllText(file, new JObject { ["ha"] = new JObject { ["url"] = bad } }.ToString());
                    Assert.Equal("", (string)t.Call("GET", "config").Json["haUrl"]);
                    Assert.Equal("", (string)t.Call("GET", "entities").Json["haUrl"]);
                }
            }
        }

        [Fact]
        public void TestConnectionUsesTheStoredTokenWhenNoneIsGiven()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = Snap();
                Assert.Equal(409, t.Call("POST", "test/ha", new { url = "http://ha.example:8123" }).Status);
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                Assert.True((bool)t.Call("POST", "test/ha", new { url = "http://ha.example:8123" }).Json["ok"]);
                Assert.Equal(Rig.Sentinel, t.HaCalls.Last().Token);
                Assert.Equal(422, t.Call("POST", "test/ha", new { url = "nonsense" }).Status);
            }
        }

        [Fact]
        public void ConnectionErrorsAreReportedWithSecretsRedacted()
        {
            using (var t = new Rig().SignIn())
            {
                t.HaFail = o => new FloorboardException("bad reply for token " + o.Token);
                var r = t.Call("POST", "test/ha", new { url = "http://ha.example:8123", token = Rig.Sentinel });
                Assert.Equal(200, r.Status); Assert.False((bool)r.Json["ok"]);
                Assert.DoesNotContain(Rig.Sentinel, r.Text); Assert.Contains("<secret>", (string)r.Json["error"]);
            }
        }

        [Fact]
        public void DiscoveryListsMediaPlayersAndMarksConfiguredOnes()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = Snap();
                Assert.Equal(502, t.Call("GET", "discover/media-players").Status);        // no token yet
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                t.Call("PUT", "players", new { players = new[] { new { id = "den", kind = "ha", entityId = "media_player.den_sonos" } } });
                var r = t.Call("GET", "discover/media-players"); Assert.Equal(200, r.Status);
                var p = (JArray)r.Json["players"]; Assert.Single(p);                       // the disabled one is not offered
                Assert.Equal("media_player.den_sonos", (string)p[0]["entityId"]); Assert.True((bool)p[0]["configured"]); Assert.Equal("sonos", (string)p[0]["platform"]);
                Assert.DoesNotContain(Rig.Sentinel, r.Text);
            }
        }

        [Fact]
        public void HaEntitiesMarkWhatTheSavedExcludesHide()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = Snap(); t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                t.Call("PUT", "config", new { ha = new { exclude = new[] { "light.*_test" } } });
                var r = t.Call("GET", "ha/entities?domain=light"); Assert.Equal(200, r.Status);
                var e = ((JArray)r.Json["entities"]).ToDictionary(x => (string)x["entityId"], x => (bool)x["excluded"]);
                Assert.Equal(2, e.Count); Assert.False(e["light.kitchen"]); Assert.True(e["light.old_test"]);
                Assert.Contains("media_player", ((JArray)r.Json["domains"]).Select(x => (string)x));
            }
        }

        [Fact]
        public void SnapshotIsBuiltFromHaPayloads()
        {
            var s = HaAdminClient.Build(JObject.Parse("{\"version\":\"2026.1.0\",\"location_name\":\"Home\"}"),
                JArray.Parse("[{\"entity_id\":\"light.a\",\"state\":\"on\",\"attributes\":{\"friendly_name\":\"Lamp A\"}},{\"entity_id\":\"media_player.b\",\"state\":\"idle\",\"attributes\":{}}]"),
                JArray.Parse("[{\"area_id\":\"k\",\"name\":\"Kitchen\"}]"), JArray.Parse("[{\"id\":\"d1\",\"area_id\":\"k\"}]"),
                JArray.Parse("[{\"entity_id\":\"light.a\",\"device_id\":\"d1\",\"platform\":\"hue\"},{\"entity_id\":\"media_player.b\",\"platform\":\"sonos\",\"name\":\"Den\",\"hidden_by\":\"user\"},{\"entity_id\":\"light.off\",\"disabled_by\":\"user\"},{\"entity_id\":\"button.a_restart\",\"entity_category\":\"config\"}]"));
            Assert.Equal("config", s.Entities.Single(x => x.EntityId == "button.a_restart").Category); Assert.Equal("", s.Entities.Single(x => x.EntityId == "light.a").Category);
            Assert.Equal("2026.1.0", s.Version); Assert.Equal(new[] { "Kitchen" }, s.Areas);
            var a = s.Entities.Single(x => x.EntityId == "light.a"); Assert.Equal("Kitchen", a.Area); Assert.Equal("Lamp A", a.Name); Assert.Equal("hue", a.Platform);
            var b = s.Entities.Single(x => x.EntityId == "media_player.b"); Assert.Equal("Den", b.Name); Assert.True(b.Hidden);
            Assert.True(s.Entities.Single(x => x.EntityId == "light.off").Disabled);
            Assert.Equal(1, s.Count("light"));
        }
    }

    public class PlayersTests
    {
        [Fact]
        public void PutAcceptsALineInSourceAndChecksItsFields()
        {
            using (var t = new Rig().SignIn())
            {
                var ok = t.Call("PUT", "players", new { players = new object[] { new { id = "den", kind = "ha", entityId = "media_player.den" }, new { id = "turntable", name = "Turntable", kind = "sonosLineIn", entityId = "media_player.example_port", icon = "turntable" } } });
                Assert.Equal(200, ok.Status);
                Assert.Equal("sonosLineIn", (string)t.Call("GET", "players").Json["players"][1]["kind"]);
                Assert.Equal(422, t.Call("PUT", "players", new { players = new object[] { new { id = "turntable", kind = "sonosLineIn", entityId = "light.nope" } } }).Status);
                Assert.Equal(422, t.Call("PUT", "players", new { players = new object[] { new { id = "turntable", kind = "sonosLineIn", entityId = "media_player.example_port", icon = "../x" } } }).Status);
                Assert.Equal(422, t.Call("PUT", "players", new { players = new object[] { new { id = "a", kind = "ha", entityId = "media_player.same" }, new { id = "b", kind = "sonosLineIn", entityId = "media_player.same" } } }).Status);
            }
        }

        [Fact]
        public void PutValidatesAndStoresBothShapes()
        {
            using (var t = new Rig().SignIn())
            {
                Assert.Empty((JArray)t.Call("GET", "players").Json["players"]);
                var r = t.Call("PUT", "players", new { players = new object[] { new { id = "plexamp-1", name = "Plexamp", kind = "plexamp", url = "http://plexamp.local:32500", plexUrl = "http://plex.local:32400", library = "Music", tokenRef = "plex" }, new { id = "den", kind = "ha", entityId = "media_player.den" } } });
                Assert.Equal(200, r.Status); Assert.True((bool)r.Json["restartNeeded"]);
                Assert.IsType<JArray>(JToken.Parse(File.ReadAllText(t.Cfg.PlayersFile)));
                r = t.Call("PUT", "players", new { players = new object[] { new { id = "den", kind = "ha", entityId = "media_player.den" } }, haAutoPlayers = new { platforms = new[] { "sonos" }, exclude = new[] { "media_player.garage_*" } } });
                Assert.Equal(200, r.Status); Assert.IsType<JObject>(JToken.Parse(File.ReadAllText(t.Cfg.PlayersFile)));
                Assert.Equal("sonos", (string)t.Call("GET", "players").Json["haAutoPlayers"]["platforms"][0]);
                Assert.True(File.Exists(t.Cfg.PlayersFile + ".bak"));
            }
        }

        [Theory]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"light.x\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a b\",\"kind\":\"ha\",\"entityId\":\"media_player.x\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\"},{\"id\":\"A\",\"kind\":\"ha\",\"entityId\":\"media_player.y\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\"},{\"id\":\"b\",\"kind\":\"ha\",\"entityId\":\"media_player.x\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"plexamp\",\"url\":\"nonsense\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"sonos\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"plexamp\",\"url\":\"http://p:32500\",\"token\":\"abc\"}]}")]
        [InlineData("{\"players\":\"x\"}")]
        [InlineData("{\"players\":[1]}")]
        [InlineData("{\"players\":[],\"haAutoPlayers\":{\"exclude\":[\"bad pattern\"]}}")]
        [InlineData("\"text\"")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":\"bad\"}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":{\"appEntities\":\"media_player.y\"}}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":{\"appEntities\":[\"light.kitchen\"]}}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":{\"appEntities\":[\"media_player.\"]}}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":{\"mediaEntities\":[\"media_player.bad space\"]}}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":{\"sources\":[\"\"]}}]}")]
        [InlineData("{\"players\":[{\"id\":\"a\",\"kind\":\"ha\",\"entityId\":\"media_player.x\",\"tv\":{\"when\":\"sometimes\"}}]}")]
        public void InvalidPlayersAreRejected(string body)
        {
            using (var t = new Rig().SignIn())
            {
                var r = t.Call("PUT", "players", body); Assert.Equal(422, r.Status); Assert.False(File.Exists(t.Cfg.PlayersFile));
            }
        }

        [Fact]
        public void ValidTvCompanionConfigIsAcceptedAndStored()
        {
            using (var t = new Rig().SignIn())
            {
                var r = t.Call("PUT", "players", new
                {
                    players = new object[]
                    {
                        new
                        {
                            id = "sonos-living",
                            name = "Living Room",
                            kind = "ha",
                            entityId = "media_player.living_room_sonos",
                            tv = new
                            {
                                appEntities = new[] { "media_player.living_room_shield", "media_player.living_room_shield_cast", "remote.living_room_shield" },
                                mediaEntities = new[] { "media_player.plex_*living_room_shield*", "media_player.*jellyfin*living_room*" },
                                sources = new[] { "TV" },
                                when = "tv",
                                apps = new[] { new { name = "Radio", app = "com.example.radio" } }
                            }
                        }
                    }
                });
                Assert.Equal(200, r.Status);
                var got = t.Call("GET", "players").Json;
                Assert.Equal("media_player.living_room_shield", (string)got["players"][0]["tv"]["appEntities"][0]);
                Assert.Equal("media_player.plex_*living_room_shield*", (string)got["players"][0]["tv"]["mediaEntities"][0]);
                Assert.Equal("tv", (string)got["players"][0]["tv"]["when"]);

                Assert.Equal("com.example.radio", (string)got["players"][0]["tv"]["apps"][0]["app"]);
                foreach (var apps in new object[] { "x", new[] { new { name = "", app = "com.example.radio" } }, new[] { new { name = "Radio", app = "no spaces allowed" } }, new[] { new { name = new string('x', 41), app = "com.example.radio" } } })
                    Assert.Equal(422, t.Call("PUT", "players", new { players = new object[] { new { id = "sonos-living", kind = "ha", entityId = "media_player.living_room_sonos", tv = new { apps } } } }).Status);

                // Over the 32-entry cap is rejected
                var tooMany = Enumerable.Range(0, 33).Select(i => "media_player.tv_" + i).ToArray();
                var bad = t.Call("PUT", "players", new { players = new object[] { new { id = "sonos-living", kind = "ha", entityId = "media_player.living_room_sonos", tv = new { appEntities = tooMany } } } });
                Assert.Equal(422, bad.Status);
            }
        }
    }

    public class FloorplanApiTests
    {
        const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\"><rect id=\"r1\" width=\"50\" height=\"50\"/></svg>";

        [Fact]
        public void OpeningsSurviveASaveAndBadOnesAreRefused()
        {
            using (var t = new Rig().SignIn())
            {
                string doc = "{\"version\":1,\"floors\":[{\"id\":\"g\",\"name\":\"G\",\"svg\":\"floorplans/sample-house.svg\",\"viewBox\":\"0 0 100 100\"}],\"openings\":[{\"id\":\"a\",\"type\":\"window\",\"floorId\":\"g\",\"x\":5,\"y\":6,\"angle\":90,\"length\":40,\"sensor\":\"Window B\"}]}";
                Assert.Equal(200, t.Call("PUT", "floorplans/floorplan.json", raw: Encoding.UTF8.GetBytes(doc)).Status);
                Assert.Equal(doc, t.Call("GET", "floorplans/floorplan.json").Text);
                var bad = t.Call("PUT", "floorplans/floorplan.json", raw: Encoding.UTF8.GetBytes(doc.Replace("\"length\":40", "\"length\":0")));
                Assert.Equal(422, bad.Status); Assert.Contains("length", (string)bad.Json["error"]); Assert.Equal(doc, t.Call("GET", "floorplans/floorplan.json").Text);
            }
        }

        [Fact]
        public void ListsFilesAndPutGoesThroughTheStoreValidation()
        {
            using (var t = new Rig().SignIn())
            {
                var l = t.Call("GET", "floorplans").Json; Assert.True((long)l["rev"] >= 1);
                var files = ((JArray)l["files"]).Select(f => (string)f["name"]).ToList(); Assert.Contains("floorplan.json", files); Assert.Contains("sample-house.svg", files);
                Assert.True((bool)((JArray)l["files"]).First(f => (string)f["name"] == "sample-house.svg")["referenced"]);
                long rev = (long)l["rev"];
                var bad = t.Call("PUT", "floorplans/floorplan.json", raw: Encoding.UTF8.GetBytes("{\"version\":2}"));
                Assert.Equal(422, bad.Status); Assert.Contains("version", (string)bad.Json["error"]); Assert.Empty(t.FpChanged);
                string good = "{\"version\":1,\"floors\":[{\"id\":\"g\",\"name\":\"G\",\"svg\":\"floorplans/sample-house.svg\",\"viewBox\":\"0 0 100 100\"}]}";
                var ok = t.Call("PUT", "floorplans/floorplan.json", raw: Encoding.UTF8.GetBytes(good));
                Assert.Equal(200, ok.Status); Assert.Equal(rev + 1, (long)ok.Json["rev"]); Assert.Equal(new[] { rev + 1 }, t.FpChanged);
                Assert.Equal(good, Encoding.UTF8.GetString(t.Fp.Read("floorplan.json")));
                Assert.True(File.Exists(Path.Combine(t.Fp.Dir, "floorplan.json.bak")));
                Assert.Equal(good, t.Call("GET", "floorplans/floorplan.json").Text);
                Assert.False((bool)t.Call("POST", "floorplans/validate", raw: Encoding.UTF8.GetBytes("{}")).Json["ok"]);
            }
        }

        [Fact]
        public void SvgUploadIsSanitisedAndDeleteRefusesTheReferencedOne()
        {
            using (var t = new Rig().SignIn())
            {
                var up = t.Call("POST", "floorplans/svg", new { name = "upstairs", svg = Svg.Replace("<rect", "<script>alert(1)</script><rect") });
                Assert.Equal(200, up.Status); Assert.Equal("upstairs.svg", (string)up.Json["name"]); Assert.Single(t.FpChanged);
                string stored = Encoding.UTF8.GetString(t.Fp.Read("upstairs.svg")); Assert.DoesNotContain("script", stored); Assert.Contains("r1", stored);
                Assert.Equal(422, t.Call("POST", "floorplans/svg", new { name = "../evil.svg", svg = Svg }).Status);
                Assert.Equal(422, t.Call("POST", "floorplans/svg", new { name = "x.svg", svg = "not svg" }).Status);
                var d = t.Call("DELETE", "floorplans/sample-house.svg"); Assert.Equal(409, d.Status); Assert.True(File.Exists(Path.Combine(t.Fp.Dir, "sample-house.svg")));
                Assert.Equal(200, t.Call("DELETE", "floorplans/upstairs.svg").Status); Assert.False(File.Exists(Path.Combine(t.Fp.Dir, "upstairs.svg")));
                Assert.Equal(404, t.Call("DELETE", "floorplans/upstairs.svg").Status);
                Assert.Equal(409, t.Call("DELETE", "floorplans/floorplan.json").Status);
                Assert.True(File.Exists(Path.Combine(t.Fp.Dir, "floorplan.json")));
                Assert.Equal(404, t.Call("GET", "floorplans/..%2fconfig.json").Status);
            }
        }
    }

    public class StatusAndRestartTests
    {
        [Fact]
        public async Task StatusLogsAndRestart()
        {
            using (var t = new Rig().SignIn())
            {
                var s = t.Call("GET", "status").Json; Assert.Equal("9.9.9", (string)s["version"]); Assert.Equal("ha", (string)s["source"]); Assert.Equal("HA UP", (string)s["sourceHealth"]); Assert.False((bool)s["restartNeeded"]);
                t.Ctx.Log("INFO hello"); Assert.Contains("INFO hello", ((JArray)t.Call("GET", "logs?lines=5").Json["lines"]).Select(x => (string)x));
                t.Call("PUT", "config", new { source = "ha" }); Assert.True((bool)t.Call("GET", "status").Json["restartNeeded"]);
                var r = t.Call("POST", "restart"); Assert.Equal(200, r.Status); Assert.Equal("exit", (string)r.Json["mode"]);
                await t.Api.RestartTask; Assert.Equal(1, t.Restarts);
            }
        }

        [Fact]
        public void SecuritySensorsListLiveStateAndNeedASession()
        {
            using (var t = new Rig())
            {
                Assert.Equal(401, t.Call("GET", "security/sensors").Status);
                t.SignIn();
                var m = new HomeModel(); m.Upsert(new Room { Id = 5, Name = "Den" });
                m.Upsert(new SecuritySensor { Id = 8, Name = "Window B", RoomId = 5, Class = "window", On = true, EntityId = "binary_sensor.window_b", Changed = 1700000000000 });
                m.Upsert(new SecuritySensor { Id = 9, Name = "Door A", RoomId = 77, Class = "door", Online = false });
                t.Ctx.Model = () => m;
                var r = t.Call("GET", "security/sensors"); Assert.Equal(200, r.Status);
                var s = (JArray)r.Json["sensors"]; Assert.Equal(2, s.Count);
                Assert.Equal("Door A", (string)s[0]["name"]); Assert.False((bool)s[0]["online"]); Assert.Equal("", (string)s[0]["room"]);
                Assert.Equal("Window B", (string)s[1]["name"]); Assert.True((bool)s[1]["on"]); Assert.Equal("Den", (string)s[1]["room"]);
                Assert.Equal("binary_sensor.window_b", (string)s[1]["entityId"]); Assert.Equal("window", (string)s[1]["class"]); Assert.Equal(1700000000000, (long)s[1]["changed"]);
                Assert.NotEqual(200, t.Call("POST", "security/sensors").Status);
            }
        }

        [Fact]
        public void EntitiesSummaryListsWhatTheModelHas()
        {
            using (var t = new Rig().SignIn())
            {
                var m = new HomeModel(); m.Upsert(new Room { Id = 5, Name = "Den" }); m.Upsert(new Light { Id = 7, Name = "Lamp", RoomId = 5 });
                t.Ctx.Model = () => m; t.Ctx.SourceName = () => "crestron";
                var resp = t.Call("GET", "entities"); Assert.True(resp.Status == 200, resp.Text + string.Join("|", t.Logs.Last(5))); var j = resp.Json;
                Assert.Equal("Den", (string)j["rooms"][0]["name"]); Assert.Equal("Lamp", (string)j["lights"][0]["name"]); Assert.Equal("Den", (string)j["lights"][0]["room"]);
                Assert.Equal(JTokenType.Null, j["lights"][0]["entityId"].Type);
            }
        }
    }
}
