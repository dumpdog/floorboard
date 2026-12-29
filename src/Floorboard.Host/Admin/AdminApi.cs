using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host.Admin
{
    /// <summary>A request as the admin API sees it: transport independent so the tests can drive it without a socket.</summary>
    public sealed class AdminRequest
    {
        public string Method = "GET", Path = "", RemoteIp = "", Cookie;
        public NameValueCollection Query = new NameValueCollection();
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool IsSecure;
        public byte[] Body = new byte[0];
        public string Header(string name) { string v; return Headers.TryGetValue(name, out v) ? v : null; }
    }

    public sealed class AdminResponse
    {
        public int Status = 200; public string ContentType = "application/json; charset=utf-8"; public byte[] Body = new byte[0];
        public string SetCookie; public Dictionary<string, string> Headers = new Dictionary<string, string>();
        public JToken Json { get { try { return JToken.Parse(Encoding.UTF8.GetString(Body)); } catch (Exception) { return null; } } }
        public string Text { get { return Encoding.UTF8.GetString(Body); } }
    }

    /// <summary>What the admin API needs from the running host. Everything is a delegate so tests can fake it.</summary>
    public sealed class AdminContext
    {
        public Config Cfg;
        public string Version = "0";
        public DateTime Started = DateTime.UtcNow;
        public Func<DateTime> Now = () => DateTime.UtcNow;
        public AdminAccount Account; public SessionStore Sessions; public RateLimiter Limiter; public SecretStore Secrets; public ActionPin ActionPin; public LogRing Logs;
        public FloorplanStore Floorplans;
        public Func<HomeModel> Model; public Func<string> SourceName, SourceHealth, StatusText; public Func<int> PlayerCount;
        public Action<long> FloorplanChanged = rev => { };
        public Action<string, string> PanelDefaultsChanged = (style, theme) => { };
        public Func<Task> Reload;
        public Func<bool> IsConfigured;
        public Func<bool> IsSamplePlan;
        public Action Restart = () => { };
        public int RestartDelayMs = 400;
        /// <summary>Test seam: fetch the Home Assistant snapshot. Default: <see cref="HaAdminClient"/>.</summary>
        public Func<HaOptions, TimeSpan, Task<HaSnapshot>> HaFetch = HaAdminClient.FetchAsync;
        public Action<string> Log = s => { };
    }

    /// <summary>The /api/admin/* JSON API. See docs/ADMIN.md for the routes and the security model.</summary>
    public sealed class AdminApi
    {
        public const string Prefix = "/api/admin/";
        public const string CookieName = "fb_admin";
        public const int MaxBody = 2 * 1024 * 1024, MaxSvgBody = 1024 * 1024;
        private readonly AdminContext _c;
        private volatile bool _restartNeeded;
        private readonly object _cacheLock = new object(); private HaSnapshot _snap; private DateTime _snapAt; private string _snapUrl;
        public Task RestartTask = Task.CompletedTask;

        public AdminApi(AdminContext c) { _c = c; }

        public bool RestartNeeded { get { return _restartNeeded; } }

        public static int BodyLimit(string path) { return path != null && (path.StartsWith(Prefix + "floorplans/svg", StringComparison.Ordinal) || path.StartsWith(Prefix + "floorplans/match-svg", StringComparison.Ordinal)) ? MaxSvgBody : MaxBody; }

        // ------------------------------------------------------------------ responses
        private static AdminResponse Json(int status, JToken j)
        {
            return new AdminResponse { Status = status, Body = new UTF8Encoding(false).GetBytes(j.ToString(Formatting.None)) };
        }
        private static AdminResponse Ok(JObject j = null) { j = j ?? new JObject(); if (j["ok"] == null) j["ok"] = true; return Json(200, j); }
        private static AdminResponse Err(int status, string msg, IEnumerable<string> errors = null)
        {
            var o = new JObject { ["ok"] = false, ["error"] = msg }; if (errors != null) o["errors"] = new JArray(errors); return Json(status, o);
        }

        private static void Cookie(AdminResponse r, string token, bool secure)
        {
            r.SetCookie = CookieName + "=" + token + "; Path=/; HttpOnly; SameSite=Strict" + (secure ? "; Secure" : "") + (token == "" ? "; Max-Age=0" : "");
        }

        // ------------------------------------------------------------------ dispatch
        public async Task<AdminResponse> HandleAsync(AdminRequest r)
        {
            try
            {
                var res = await Route(r).ConfigureAwait(false);
                res.Headers["Cache-Control"] = "no-store";
                return res;
            }
            catch (Exception ex)
            {
                _c.Log("WARN admin api " + r.Method + " " + Clean(r.Path) + ": " + Redactor.Apply(ex.GetType().Name + ": " + ex.Message));
                return Err(500, "internal error");
            }
        }

        private static string Clean(string s) { return new string((s ?? "").Where(ch => ch >= ' ' && ch < 127).Take(120).ToArray()); }

        private async Task<AdminResponse> Route(AdminRequest r)
        {
            string m = r.Method, p = r.Path ?? "";
            if (!p.StartsWith(Prefix, StringComparison.Ordinal)) return Err(404, "not found");
            string route = p.Substring(Prefix.Length).Trim('/');
            if (!Csrf.Check(m, r.Header(Csrf.Header), r.Header("Origin"), r.Header("Host"))) return Err(403, "missing or invalid " + Csrf.Header + " header, or foreign origin");
            if (m != "GET" && m != "POST" && m != "PUT" && m != "DELETE") return Err(405, "method not allowed");
            if (r.Body != null && r.Body.Length > BodyLimit(p)) return Err(413, "request body too large");

            // ---- before sign in
            if (route == "session" && m == "GET") return Session(r);
            if (route == "setup" && m == "POST") return Setup(r);
            if (route == "login" && m == "POST") return Login(r);

            if (!_c.Sessions.Validate(r.Cookie)) return Err(401, "not signed in");

            // ---- session
            if (route == "logout" && m == "POST") { _c.Sessions.Revoke(r.Cookie); var o = Ok(); Cookie(o, "", r.IsSecure); return o; }
            if (route == "password" && m == "POST") return ChangePassword(r);

            // ---- setup wizard
            if (route == "setup/connect-ha" && m == "POST") return await PostSetupConnectHa(r).ConfigureAwait(false);
            if (route == "setup/complete" && m == "POST") return PostSetupComplete();

            // ---- settings
            if (route == "config") { if (m == "GET") return GetConfig(); if (m == "PUT") return await PutConfig(r).ConfigureAwait(false); }
            if (route == "secrets" && m == "GET") return Ok(new JObject { ["secrets"] = SecretsStatus() });
            if (route == "secret/action-pin" && m == "DELETE") return await DeleteActionPin().ConfigureAwait(false);
            if (route.StartsWith("secret/", StringComparison.Ordinal) && m == "PUT") return await PutSecret(route.Substring(7), r).ConfigureAwait(false);
            if (route == "test/ha" && m == "POST") return await TestHa(r).ConfigureAwait(false);

            // ---- speakers
            if (route == "players") { if (m == "GET") return Ok(PlayersEditor.Read(_c.Cfg.PlayersFile)); if (m == "PUT") return await PutPlayers(r).ConfigureAwait(false); }
            if (route == "discover/media-players" && m == "GET") return await DiscoverMedia().ConfigureAwait(false);
            if (route == "discover/setup" && m == "GET") return await DiscoverSetup(r).ConfigureAwait(false);

            // ---- what the source maps
            if (route == "entities" && m == "GET") return await Entities().ConfigureAwait(false);
            if (route == "ha/entities" && m == "GET") return await HaEntities(r).ConfigureAwait(false);
            if (route == "security/sensors" && m == "GET") return SecuritySensors();

            // ---- floor plans
            if (route == "floorplans" && m == "GET") return ListFloorplans();
            if (route == "floorplans/validate" && m == "POST") { string e = FloorplanStore.ValidateJson(Encoding.UTF8.GetString(r.Body)); return e == null ? Ok() : Json(200, new JObject { ["ok"] = false, ["error"] = e }); }
            if (route == "floorplans/svg" && m == "POST") return PostSvg(r);
            if (route == "floorplans/starter" && m == "POST") return await PostFloorplanStarter(r).ConfigureAwait(false);
            if (route == "floorplans/match-svg" && m == "POST") return await PostMatchSvg(r).ConfigureAwait(false);
            if (route.StartsWith("floorplans/", StringComparison.Ordinal))
            {
                string name = route.Substring(11);
                if (name == FloorplanStore.JsonName && m == "PUT") return PutFloorplan(r);
                if (m == "GET") return DownloadFloorplan(name);
                if (m == "DELETE") return DeleteFloorplan(name);
            }

            // ---- backups
            if (route == "backups" && m == "GET") return Ok(new JObject { ["backups"] = Backups() });
            if (route == "backups/restore" && m == "POST") return await RestoreBackup(r).ConfigureAwait(false);

            // ---- status, logs, restart
            if (route == "status" && m == "GET") return Status();
            if (route == "logs" && m == "GET")
            {
                int n; if (!int.TryParse(r.Query["lines"], out n)) n = 200; n = Math.Max(1, Math.Min(n, 2000));
                return Ok(new JObject { ["lines"] = new JArray(_c.Logs.Last(n)) });
            }
            if (route == "restart" && m == "POST")
            {
                _c.Log("INFO admin: restart requested; exiting so the container restarts");
                int delay = _c.RestartDelayMs;
                RestartTask = Task.Run(async () => { if (delay > 0) await Task.Delay(delay).ConfigureAwait(false); _c.Restart(); });
                return Ok(new JObject { ["mode"] = "exit", ["message"] = "The host is exiting now. Docker's restart policy (unless-stopped or always) starts it again with the new settings; reload this page in a few seconds." });
            }
            return Err(404, "not found");
        }

        // ------------------------------------------------------------------ auth
        private bool IsConfiguredNow()
        {
            if (_c.IsConfigured != null) return _c.IsConfigured();
            return HostRuntime.HasSourceCredentials(_c.Cfg);
        }

        private bool IsSamplePlanNow()
        {
            return _c.IsSamplePlan != null ? _c.IsSamplePlan() : FloorplanStarter.IsSamplePlan(_c.Floorplans);
        }

        private AdminResponse Session(AdminRequest r)
        {
            string state = !_c.Account.IsSet ? "setup" : _c.Sessions.Validate(r.Cookie) ? "authenticated" : "login";
            bool configured = IsConfiguredNow();
            bool setupNeeded = !_c.Cfg.SetupCompleted && !configured;
            return Json(200, new JObject
            {
                ["state"] = state,
                ["header"] = Csrf.Header,
                ["minPassword"] = PasswordHasher.MinLength,
                ["configured"] = configured,
                ["setupNeeded"] = setupNeeded,
                ["panel"] = new JObject { ["style"] = _c.Cfg.PanelStyle, ["theme"] = _c.Cfg.PanelTheme, ["homeMode"] = _c.Cfg.PanelHomeMode },
            });
        }

        private AdminResponse Setup(AdminRequest r)
        {
            if (_c.Account.IsSet) return Err(409, "an admin password is already set");
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string err = _c.Account.SetInitial(Str(b, "password"));
            if (err != null) return Err(400, err);
            _c.Log("INFO admin: password set (first run)");
            var res = Ok(); Cookie(res, _c.Sessions.Create(), r.IsSecure); return res;
        }

        private AdminResponse Login(AdminRequest r)
        {
            string ip = r.RemoteIp ?? "";
            int wait = _c.Limiter.RetryAfter(ip);
            if (wait > 0) return Throttled(wait);
            if (!_c.Account.IsSet) return Err(409, "no admin password is set yet");
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string pw = Str(b, "password");
            if (pw == null || !_c.Account.Verify(pw))
            {
                _c.Limiter.Fail(ip); _c.Log("WARN admin: failed sign in from " + Clean(ip));
                wait = _c.Limiter.RetryAfter(ip); return wait > 0 ? Throttled(wait) : Err(401, "wrong password");
            }
            _c.Limiter.Reset(ip);
            var res = Ok(); Cookie(res, _c.Sessions.Create(), r.IsSecure); return res;
        }

        private static AdminResponse Throttled(int wait)
        {
            var res = Err(429, "too many failed attempts: try again in " + wait + " s"); res.Headers["Retry-After"] = wait.ToString(); return res;
        }

        private AdminResponse ChangePassword(AdminRequest r)
        {
            string ip = r.RemoteIp ?? ""; int wait = _c.Limiter.RetryAfter(ip); if (wait > 0) return Throttled(wait);
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string err = _c.Account.Change(Str(b, "current"), Str(b, "new"));
            if (err != null)
            {
                if (err.StartsWith("current", StringComparison.Ordinal)) { _c.Limiter.Fail(ip); return Err(403, err); }
                return Err(400, err);
            }
            _c.Limiter.Reset(ip); _c.Sessions.RevokeAll(); _c.Log("INFO admin: password changed, other sessions signed out");
            var res = Ok(); Cookie(res, _c.Sessions.Create(), r.IsSecure); return res;
        }

        private static JToken Body(AdminRequest r)
        {
            try { return r.Body == null || r.Body.Length == 0 ? null : JToken.Parse(Encoding.UTF8.GetString(r.Body)); } catch (Exception) { return null; }
        }

        // ------------------------------------------------------------------ config and secrets
        private Config Saved() { return Config.Load(_c.Cfg.DataDir, _ => { }); }

        private AdminResponse GetConfig(bool? reloaded = null)
        {
            Config saved; try { saved = Saved(); } catch (Exception ex) { return Err(500, "config.json is not readable: " + ex.Message); }
            var j = ConfigEditor.View(saved); j["port"] = _c.Cfg.Port; j["playersFile"] = _c.Cfg.PlayersFile; j["floorplansDir"] = _c.Cfg.FloorplansDir;
            var running = ConfigEditor.View(_c.Cfg);
            var res = new JObject { ["config"] = j, ["restartNeeded"] = _restartNeeded, ["running"] = new JObject { ["source"] = running["source"], ["haUrl"] = _c.Cfg.HaUrl }, ["haUrl"] = LinkUrl(saved.HaUrl) };
            if (reloaded.HasValue) res["reloaded"] = reloaded.Value;
            return Ok(res);
        }

        private async Task<AdminResponse> PutConfig(AdminRequest r)
        {
            ConfigEdit edit; var errs = ConfigEditor.Parse(Body(r) as JObject, out edit);
            Config saved = null; if (errs.Count == 0) { try { saved = Saved(); } catch (Exception ex) { return Err(500, "config.json is not readable: " + ex.Message); } errs = ConfigEditor.CheckResult(saved, edit); }
            if (errs.Count > 0) return Err(422, "the settings were not saved", errs);
            try { ConfigEditor.Save(_c.Cfg.DataDir, edit); }
            catch (Exception ex) { return Err(500, "could not write config.json: " + Redactor.Apply(ex.Message)); }
            if (edit.PanelStyle != null) _c.Cfg.PanelStyle = edit.PanelStyle;
            if (edit.PanelTheme != null) _c.Cfg.PanelTheme = edit.PanelTheme;
            if (edit.PanelHomeMode != null) _c.Cfg.PanelHomeMode = edit.PanelHomeMode;
            if (edit.SetupCompleted != null) _c.Cfg.SetupCompleted = edit.SetupCompleted.Value;
            if (edit.PanelStyle != null || edit.PanelTheme != null || edit.PanelHomeMode != null)
            {
                var cb = _c.PanelDefaultsChanged; if (cb != null) cb(_c.Cfg.PanelStyle, _c.Cfg.PanelTheme);
            }
            bool reloaded = false;
            if (edit.NeedsRestart)
            {
                Invalidate();
                if (_c.Reload != null)
                {
                    if (edit.Source != null) _c.Cfg.Source = edit.Source;
                    if (edit.HaUrl != null) _c.Cfg.HaUrl = edit.HaUrl;
                    if (edit.HaExclude != null) _c.Cfg.HaExclude = new List<string>(edit.HaExclude);
                    if (edit.HaActions != null) _c.Cfg.HaActions = new List<string>(edit.HaActions);
                    if (edit.HaConfirmActions != null) _c.Cfg.HaConfirmActions = new List<string>(edit.HaConfirmActions);
                    if (edit.HaSwitches != null) _c.Cfg.HaSwitches = new List<string>(edit.HaSwitches);
                    if (edit.ClearHaLightSwitches) _c.Cfg.HaLightSwitches = null;
                    else if (edit.HaLightSwitches != null) _c.Cfg.HaLightSwitches = new List<string>(edit.HaLightSwitches);
                    if (edit.AllowArm != null) _c.Cfg.AllowArm = edit.AllowArm.Value;
                    if (edit.AllowDisarm != null) _c.Cfg.AllowDisarm = edit.AllowDisarm.Value;
                    if (edit.AllowUnlock != null) _c.Cfg.AllowUnlock = edit.AllowUnlock.Value;
                    if (edit.AllowOpenAccess != null) _c.Cfg.AllowOpenAccess = edit.AllowOpenAccess.Value;
                    if (edit.AllowedOrigins != null) _c.Cfg.AllowedOrigins = new List<string>(edit.AllowedOrigins);
                    if (edit.CrestronHost != null) _c.Cfg.CrestronHost = edit.CrestronHost;
                    await _c.Reload().ConfigureAwait(false);
                    reloaded = true;
                }
                else
                {
                    _restartNeeded = true;
                }
            }
            _c.Log("INFO admin: config.json saved (previous kept as config.json.bak)");
            return GetConfig(reloaded);
        }

        private ActionPin PinStore() { return _c.ActionPin ?? new ActionPin(_c.Cfg.ActionPinFile); }

        private JArray SecretsStatus()
        {
            var a = _c.Secrets.Status();
            var pin = PinStore();
            a.Add(new JObject { ["name"] = "action-pin", ["present"] = pin.IsSet, ["updated"] = pin.UpdatedUtc });
            return a;
        }

        private async Task<AdminResponse> DeleteActionPin()
        {
            string err = PinStore().Clear();
            if (err != null) return Err(500, err);
            bool reloaded = false;
            if (_c.Reload != null) { await _c.Reload().ConfigureAwait(false); reloaded = true; }
            _c.Log("INFO admin: action PIN cleared");
            return Ok(new JObject { ["secrets"] = SecretsStatus(), ["restartNeeded"] = _restartNeeded, ["reloaded"] = reloaded });
        }

        private async Task<AdminResponse> PutSecret(string name, AdminRequest r)
        {
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string err;
            if (name == "action-pin")
            {
                string val = b["value"] != null && b["value"].Type == JTokenType.String ? (string)b["value"] : null;
                err = string.IsNullOrEmpty(val) ? PinStore().Clear() : PinStore().Set(val);
            }
            else if (name == "ha-token" || name == "plex-token") err = _c.Secrets.SetToken(name, b["value"] != null && b["value"].Type == JTokenType.String ? (string)b["value"] : null);
            else if (name == "crestron") err = _c.Secrets.SetCrestron(Str(b, "user"), Str(b, "password"));
            else return Err(404, "unknown secret");
            if (err != null) return Err(400, err);
            Invalidate();
            bool reloaded = false;
            if (_c.Reload != null) { await _c.Reload().ConfigureAwait(false); reloaded = true; }
            else _restartNeeded = true;
            _c.Log("INFO admin: secret '" + name + "' replaced (value not shown)");
            return Ok(new JObject { ["secrets"] = SecretsStatus(), ["restartNeeded"] = _restartNeeded, ["reloaded"] = reloaded });
        }

        private async Task<AdminResponse> PostSetupConnectHa(AdminRequest r)
        {
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string url = Str(b, "url") ?? SavedHaUrl();
            string e = ConfigEditor.CheckUrl((url ?? "").Trim()); if (e != null) return Err(422, "url " + e);
            url = url.Trim().TrimEnd('/');

            string rawToken = Str(b, "token");
            bool suppliedToken = !string.IsNullOrWhiteSpace(rawToken);
            string token = suppliedToken ? rawToken.Trim() : Config.ReadSecret(_c.Cfg.HaTokenFile);
            if (string.IsNullOrEmpty(token)) return Err(409, "no Home Assistant token is stored yet: enter one first");
            Redactor.Register(token);

            HaSnapshot snap;
            try
            {
                snap = await _c.HaFetch(new HaOptions { Url = url, Token = token, CallTimeout = TimeSpan.FromSeconds(10) }, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return Json(200, new JObject { ["ok"] = false, ["error"] = Redactor.Apply(HaError(ex)) });
            }

            if (suppliedToken)
            {
                string tokErr = _c.Secrets.SetToken("ha-token", token);
                if (tokErr != null) return Json(200, new JObject { ["ok"] = false, ["error"] = tokErr });
            }

            try { ConfigEditor.Save(_c.Cfg.DataDir, new ConfigEdit { Source = "ha", HaUrl = url }); }
            catch (Exception ex) { return Err(500, "could not write config.json: " + Redactor.Apply(ex.Message)); }

            _c.Cfg.Source = "ha";
            _c.Cfg.HaUrl = url;
            lock (_cacheLock) { _snap = snap; _snapAt = _c.Now(); _snapUrl = url; }

            bool reloaded = false;
            if (_c.Reload != null) { await _c.Reload().ConfigureAwait(false); reloaded = true; }
            else _restartNeeded = true;

            _c.Log("INFO admin: Home Assistant connected and saved via setup wizard (" + snap.Areas.Count + " areas, " + snap.Floors.Count + " floors)");
            var res = new JObject
            {
                ["reloaded"] = reloaded,
                ["restartNeeded"] = _restartNeeded,
                ["version"] = snap.Version,
                ["location"] = snap.LocationName,
                ["floors"] = snap.Floors.Count,
                ["areas"] = snap.Areas.Count,
                ["lights"] = snap.Count("light"),
                ["fans"] = snap.Count("fan"),
                ["mediaPlayers"] = snap.Count("media_player"),
                ["cameras"] = snap.Count("camera"),
                ["climate"] = snap.Count("climate"),
                ["scenes"] = snap.Count("scene"),
                ["alarms"] = snap.Count("alarm_control_panel"),
                ["sensors"] = snap.Count("binary_sensor"),
            };
            AddCounts(res, snap.Entities);
            return Ok(res);
        }

        private AdminResponse PostSetupComplete()
        {
            try { ConfigEditor.Save(_c.Cfg.DataDir, new ConfigEdit { SetupCompleted = true }); }
            catch (Exception ex) { return Err(500, "could not write config.json: " + Redactor.Apply(ex.Message)); }
            _c.Cfg.SetupCompleted = true;
            _c.Log("INFO admin: setup marked complete");
            return Ok();
        }

        private static string Str(JObject o, string k) { var v = o[k]; return v != null && v.Type == JTokenType.String ? (string)v : null; }

        // ------------------------------------------------------------------ Home Assistant
        private static readonly TimeSpan HaTimeout = TimeSpan.FromSeconds(12);

        private async Task<AdminResponse> TestHa(AdminRequest r)
        {
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string url = Str(b, "url") ?? SavedHaUrl(), token = Str(b, "token");
            string e = ConfigEditor.CheckUrl((url ?? "").Trim()); if (e != null) return Err(422, "url " + e);
            url = url.Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(token)) token = Config.ReadSecret(_c.Cfg.HaTokenFile);
            else token = token.Trim();
            if (string.IsNullOrEmpty(token)) return Err(409, "no Home Assistant token is stored yet: enter one first");
            Redactor.Register(token);
            try
            {
                var snap = await _c.HaFetch(new HaOptions { Url = url, Token = token, CallTimeout = TimeSpan.FromSeconds(10) }, HaTimeout).ConfigureAwait(false);
                var res = new JObject
                {
                    ["version"] = snap.Version, ["location"] = snap.LocationName,
                    ["areas"] = snap.Areas.Count, ["lights"] = snap.Count("light"), ["fans"] = snap.Count("fan"), ["mediaPlayers"] = snap.Count("media_player"), ["cameras"] = snap.Count("camera"),
                    ["climate"] = snap.Count("climate"), ["scenes"] = snap.Count("scene"), ["alarms"] = snap.Count("alarm_control_panel"), ["entities"] = snap.Entities.Count,
                };
                AddCounts(res, snap.Entities);
                return Ok(res);
            }
            catch (Exception ex) { return Json(200, new JObject { ["ok"] = false, ["error"] = Redactor.Apply(HaError(ex)) }); }
        }

        private static readonly string[] SwitchDomains = { "switch", "input_boolean" }, ScriptDomains = { "script", "button", "input_button" };

        /// <summary>Add locks, covers, switches and scripts. Switches and scripts leave out config and diagnostic entities (LED toggles, restart and identify buttons): the admin page does not offer those.</summary>
        private static void AddCounts(JObject o, IEnumerable<HaEntityInfo> entities)
        {
            var on = entities.Where(e => !e.Disabled).ToList();
            o["locks"] = on.Count(e => e.Domain == "lock");
            o["covers"] = on.Count(e => e.Domain == "cover");
            o["switches"] = on.Count(e => SwitchDomains.Contains(e.Domain) && string.IsNullOrEmpty(e.Category));
            o["scripts"] = on.Count(e => ScriptDomains.Contains(e.Domain) && string.IsNullOrEmpty(e.Category));
        }

        /// <summary>The Home Assistant address for links in the admin page: no trailing slash, "" when it is not a plain http(s) address.</summary>
        private static string LinkUrl(string url) { url = (url ?? "").Trim(); return ConfigEditor.CheckUrl(url) == null ? url.TrimEnd('/') : ""; }

        private static string HaError(Exception ex)
        {
            if (ex is OperationCanceledException || ex is ObjectDisposedException) return "Home Assistant did not answer in time";
            return string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
        }

        private string SavedHaUrl() { try { return Saved().HaUrl; } catch (Exception) { return _c.Cfg.HaUrl; } }

        private void Invalidate() { lock (_cacheLock) _snap = null; }

        /// <summary>The stored-token snapshot of Home Assistant, cached for 15 s (the GUI asks for several lists at once). Throws a readable error.</summary>
        private async Task<HaSnapshot> Snapshot()
        {
            string url = SavedHaUrl().Trim().TrimEnd('/');
            lock (_cacheLock) if (_snap != null && _snapUrl == url && (_c.Now() - _snapAt).TotalSeconds < 15) return _snap;
            string token = Config.ReadSecret(_c.Cfg.HaTokenFile);
            if (string.IsNullOrEmpty(token)) throw new InvalidOperationException("no Home Assistant token is stored yet");
            Redactor.Register(token);
            HaSnapshot s;
            try { s = await _c.HaFetch(new HaOptions { Url = url, Token = token, CallTimeout = TimeSpan.FromSeconds(10) }, HaTimeout).ConfigureAwait(false); }
            catch (Exception ex) { throw new InvalidOperationException(Redactor.Apply(HaError(ex))); }
            lock (_cacheLock) { _snap = s; _snapAt = _c.Now(); _snapUrl = url; }
            return s;
        }

        private async Task<AdminResponse> HaEntities(AdminRequest r)
        {
            HaSnapshot s; try { s = await Snapshot().ConfigureAwait(false); } catch (InvalidOperationException ex) { return Err(502, ex.Message); }
            string dom = (r.Query["domain"] ?? "").Trim().ToLowerInvariant();
            List<string> exclude; try { exclude = Saved().HaExclude; } catch (Exception) { exclude = new List<string>(); }
            var arr = new JArray(s.Entities.Where(e => dom == "" || e.Domain == dom).Select(e => new JObject
            {
                ["entityId"] = e.EntityId, ["name"] = e.Name, ["domain"] = e.Domain, ["area"] = e.Area, ["platform"] = e.Platform, ["state"] = e.State,
                ["disabled"] = e.Disabled, ["hidden"] = e.Hidden, ["category"] = e.Category, ["excluded"] = GlobRules.Matches(exclude, e.EntityId),
            }));
            var domains = new JArray(s.Entities.Select(e => e.Domain).Distinct().OrderBy(x => x, StringComparer.Ordinal));
            return Ok(new JObject { ["entities"] = arr, ["domains"] = domains, ["areas"] = new JArray(s.Areas), ["haUrl"] = LinkUrl(SavedHaUrl()) });
        }

        private async Task<AdminResponse> DiscoverMedia()
        {
            HaSnapshot s; try { s = await Snapshot().ConfigureAwait(false); } catch (InvalidOperationException ex) { return Err(502, ex.Message); }
            var have = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pl in (PlayersEditor.Read(_c.Cfg.PlayersFile)["players"] as JArray) ?? new JArray()) { var eid = (string)pl["entityId"]; if (!string.IsNullOrEmpty(eid)) have.Add(eid); }
            var arr = new JArray(s.Entities.Where(e => e.Domain == "media_player" && !e.Disabled).Select(e => new JObject
            {
                ["entityId"] = e.EntityId, ["name"] = e.Name, ["platform"] = e.Platform, ["area"] = e.Area, ["state"] = e.State, ["configured"] = have.Contains(e.EntityId),
            }));
            return Ok(new JObject { ["players"] = arr });
        }

        private async Task<AdminResponse> DiscoverSetup(AdminRequest r)
        {
            string refresh = (r.Query["refresh"] ?? "").Trim();
            if (refresh == "1" || string.Equals(refresh, "true", StringComparison.OrdinalIgnoreCase)) Invalidate();

            HaSnapshot s;
            try { s = await Snapshot().ConfigureAwait(false); }
            catch (InvalidOperationException ex) { return Err(502, ex.Message); }

            List<string> exclude;
            try { exclude = Saved().HaExclude; }
            catch (Exception) { exclude = new List<string>(); }

            var floors = new JArray(s.Floors.Select(f => new JObject
            {
                ["id"] = f.FloorId,
                ["name"] = f.Name,
                ["level"] = f.Level.HasValue ? (JToken)f.Level.Value : JValue.CreateNull(),
            }));

            var areaDetails = s.AreaDetails != null && s.AreaDetails.Count > 0
                ? s.AreaDetails
                : s.Areas.Select(a => new HaAreaInfo { AreaId = FloorplanStarter.Slug(a, "area"), Name = a, FloorId = "" }).ToList();

            var mappedNonDisabled = s.Entities.Where(e => !e.Disabled && FloorplanStarter.MappedDomains.Contains(e.Domain)).ToList();
            var included = mappedNonDisabled.Where(e => !GlobRules.Matches(exclude, e.EntityId)).ToList();

            var countable = s.Entities.Where(e => !GlobRules.Matches(exclude, e.EntityId)).ToList();

            var areas = new JArray(areaDetails.Select(a =>
            {
                var inArea = included.Where(e => string.Equals(e.Area, a.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                var area = new JObject
                {
                    ["id"] = a.AreaId,
                    ["name"] = a.Name,
                    ["floorId"] = a.FloorId,
                    ["lights"] = inArea.Count(e => e.Domain == "light"),
                    ["fans"] = inArea.Count(e => e.Domain == "fan"),
                    ["thermostats"] = inArea.Count(e => e.Domain == "climate"),
                    ["media"] = inArea.Count(e => e.Domain == "media_player"),
                    ["scenes"] = inArea.Count(e => e.Domain == "scene"),
                    ["cameras"] = inArea.Count(e => e.Domain == "camera"),
                    ["sensors"] = inArea.Count(e => e.Domain == "binary_sensor"),
                };
                AddCounts(area, countable.Where(e => string.Equals(e.Area, a.Name, StringComparison.OrdinalIgnoreCase)));
                return area;
            }));

            int unassignedCount = included.Count(e => string.IsNullOrEmpty(e.Area));

            var entities = new JArray(mappedNonDisabled.Select(e => new JObject
            {
                ["entityId"] = e.EntityId,
                ["name"] = e.Name,
                ["domain"] = e.Domain,
                ["area"] = e.Area,
                ["platform"] = e.Platform,
                ["state"] = e.State,
                ["excluded"] = GlobRules.Matches(exclude, e.EntityId),
            }));

            var havePlayers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pl in (PlayersEditor.Read(_c.Cfg.PlayersFile)["players"] as JArray) ?? new JArray())
            {
                var eid = (string)pl["entityId"];
                if (!string.IsNullOrEmpty(eid)) havePlayers.Add(eid);
            }

            var mediaPlayers = s.Entities.Where(e => e.Domain == "media_player" && !e.Disabled).ToList();
            var remotes = s.Entities.Where(e => e.Domain == "remote" && !e.Disabled).ToList();
            var kindByEntity = mediaPlayers.ToDictionary(e => e.EntityId, FloorplanStarter.ClassifyMediaPlayer, StringComparer.Ordinal);

            var speakers = new JArray();
            foreach (var mp in mediaPlayers)
            {
                string kind = kindByEntity[mp.EntityId];
                var item = new JObject
                {
                    ["entityId"] = mp.EntityId,
                    ["name"] = mp.Name,
                    ["area"] = mp.Area,
                    ["platform"] = mp.Platform,
                    ["state"] = mp.State,
                    ["kind"] = kind,
                    ["configured"] = havePlayers.Contains(mp.EntityId),
                };

                if (kind == "speaker" && !string.IsNullOrEmpty(mp.Area))
                {
                    string areaNorm = FloorplanStarter.NormalizeRoomKey(mp.Area);
                    var appEntities = new List<string>();
                    var mediaEntities = new List<string>();

                    foreach (var other in mediaPlayers)
                    {
                        if (other.EntityId == mp.EntityId) continue;
                        string okind = kindByEntity[other.EntityId];
                        bool sameArea = string.Equals(other.Area, mp.Area, StringComparison.OrdinalIgnoreCase);

                        if (okind == "tv" && sameArea)
                        {
                            appEntities.Add(other.EntityId);
                        }
                        else if (okind == "media_app")
                        {
                            bool matchesAreaName = !string.IsNullOrEmpty(areaNorm) && (
                                FloorplanStarter.NormalizeRoomKey(other.EntityId).Contains(areaNorm)
                                || FloorplanStarter.NormalizeRoomKey(other.Name).Contains(areaNorm));
                            if (sameArea || (string.IsNullOrEmpty(other.Area) && matchesAreaName))
                                mediaEntities.Add(other.EntityId);
                        }
                    }

                    foreach (var rem in remotes)
                    {
                        if (string.Equals(rem.Area, mp.Area, StringComparison.OrdinalIgnoreCase))
                            appEntities.Add(rem.EntityId);
                    }

                    if (appEntities.Count > 0 || mediaEntities.Count > 0)
                    {
                        item["suggestedTv"] = new JObject
                        {
                            ["appEntities"] = new JArray(appEntities.Distinct(StringComparer.Ordinal)),
                            ["mediaEntities"] = new JArray(mediaEntities.Distinct(StringComparer.Ordinal)),
                        };
                    }
                }

                speakers.Add(item);
            }

            var res = new JObject
            {
                ["version"] = s.Version,
                ["location"] = s.LocationName,
                ["floors"] = floors,
                ["areas"] = areas,
                ["unassignedCount"] = unassignedCount,
                ["entities"] = entities,
                ["speakers"] = speakers,
                ["hasAlarm"] = s.Count("alarm_control_panel") > 0,
                ["isSamplePlan"] = IsSamplePlanNow(),
            };
            AddCounts(res, countable);
            return Ok(res);
        }

        // ------------------------------------------------------------------ what the source maps
        private async Task<AdminResponse> Entities()
        {
            var model = _c.Model(); var rooms = model.Rooms.ToDictionary(x => x.Id, x => x.Name);
            HaIds ids = null;
            if (_c.SourceName() == "ha")
            {
                try
                {
                    var s = await Snapshot().ConfigureAwait(false); ids = new HaIds();
                    foreach (var e in s.Entities.Where(x => x.State != "").Select(x => x.EntityId).OrderBy(x => x, StringComparer.Ordinal)) ids.Get("ent:" + e);
                }
                catch (InvalidOperationException) { ids = null; }
            }
            Func<int, string> room = id => { string n; return rooms.TryGetValue(id, out n) ? n : ""; };
            Func<int, string> ent = id => { string k; return ids != null && ids.TryKey(id, out k) && k.StartsWith("ent:", StringComparison.Ordinal) ? k.Substring(4) : null; };
            Func<int, string, int, JObject> row = (id, name, roomId) => new JObject { ["id"] = id, ["name"] = name, ["room"] = room(roomId), ["entityId"] = ent(id) };
            var o = new JObject
            {
                ["source"] = _c.SourceName(),
                ["haUrl"] = _c.SourceName() == "ha" ? LinkUrl(SavedHaUrl()) : "",
                ["rooms"] = new JArray(model.Rooms.Select(x => new JObject { ["id"] = x.Id, ["name"] = x.Name })),
                ["lights"] = new JArray(model.Lights.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["fans"] = new JArray(model.Fans.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["locks"] = new JArray(model.Locks.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["covers"] = new JArray(model.Covers.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["switches"] = new JArray(model.Switches.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["scenes"] = new JArray(model.Scenes.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["thermostats"] = new JArray(model.Thermostats.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["media"] = new JArray(model.Media.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["cameras"] = new JArray(model.Cameras.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["alarms"] = new JArray(model.Alarms.Select(x => row(x.Id, x.Name, x.RoomId))),
                ["sensors"] = new JArray(model.Sensors.Select(x => { var j = row(x.Id, x.Name, x.RoomId); j["class"] = x.Class; return j; })),
            };
            return Ok(o);
        }

        // ------------------------------------------------------------------ security sensors (live, for the opening editor)
        /// <summary>Door, window and other security sensors with their live state, so the floor plan editor can link and identify them.</summary>
        private AdminResponse SecuritySensors()
        {
            var model = _c.Model(); var rooms = model.Rooms.ToDictionary(x => x.Id, x => x.Name);
            var arr = new JArray(model.Sensors.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s =>
            {
                string room; if (!rooms.TryGetValue(s.RoomId, out room)) room = "";
                return new JObject { ["id"] = s.Id, ["name"] = s.Name, ["entityId"] = s.EntityId, ["class"] = s.Class, ["room"] = room, ["online"] = s.Online, ["on"] = s.On, ["changed"] = s.Changed };
            }));
            return Ok(new JObject { ["sensors"] = arr });
        }

        // ------------------------------------------------------------------ players
        private async Task<AdminResponse> PutPlayers(AdminRequest r)
        {
            string json; var errs = PlayersEditor.Validate(Body(r), out json);
            if (errs.Count > 0) return Err(422, "players.json was not saved", errs);
            try { PlayersEditor.Save(_c.Cfg.PlayersFile, json); } catch (Exception ex) { return Err(500, "could not write players.json: " + Redactor.Apply(ex.Message)); }
            bool reloaded = false;
            if (_c.Reload != null) { await _c.Reload().ConfigureAwait(false); reloaded = true; }
            else _restartNeeded = true;
            _c.Log("INFO admin: players.json saved (previous kept as players.json.bak)");
            var o = PlayersEditor.Read(_c.Cfg.PlayersFile); o["ok"] = true; o["restartNeeded"] = _restartNeeded; o["reloaded"] = reloaded; return Json(200, o);
        }

        // ------------------------------------------------------------------ floor plans
        private AdminResponse ListFloorplans()
        {
            var refd = _c.Floorplans.ReferencedSvgs();
            var files = new JArray(_c.Floorplans.Files().Select(n =>
            {
                long size = 0; DateTime mod = DateTime.MinValue;
                try { var fi = new FileInfo(Path.Combine(_c.Floorplans.Dir, n)); size = fi.Length; mod = fi.LastWriteTimeUtc; } catch (Exception) { }
                return new JObject { ["name"] = n, ["size"] = size, ["modified"] = mod.ToString("o"), ["referenced"] = refd.Contains(n), ["kind"] = n.EndsWith(".json") ? "json" : "svg" };
            }));
            return Ok(new JObject { ["rev"] = _c.Floorplans.Rev, ["files"] = files, ["maxSvgKb"] = FloorplanStore.MaxSvgBytes / 1024, ["maxJsonKb"] = FloorplanStore.MaxJsonBytes / 1024 });
        }

        private AdminResponse DownloadFloorplan(string name)
        {
            var f = _c.Floorplans.Resolve(name); if (f == null) return Err(404, "no such file");
            var res = new AdminResponse { ContentType = f.ContentType + (f.ContentType == "application/json" ? "; charset=utf-8" : ""), Body = _c.Floorplans.Read(name) ?? new byte[0] };
            res.Headers["Content-Security-Policy"] = "sandbox; default-src 'none'; style-src 'unsafe-inline'";
            res.Headers["Content-Disposition"] = "attachment; filename=\"" + name + "\"";
            return res;
        }

        private AdminResponse PutFloorplan(AdminRequest r)
        {
            var res = _c.Floorplans.Save(Encoding.UTF8.GetString(r.Body));
            if (!res.Ok) return Err(422, res.Error);
            _c.FloorplanChanged(res.Rev); return Ok(new JObject { ["rev"] = res.Rev });
        }

        private AdminResponse PostSvg(AdminRequest r)
        {
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object {name, svg}");
            string name = (Str(b, "name") ?? "").Trim(); if (name != "" && !name.EndsWith(".svg", StringComparison.Ordinal)) name += ".svg";
            var res = _c.Floorplans.SaveSvg(name, Str(b, "svg"));
            if (!res.Ok) return Err(422, res.Error);
            _c.FloorplanChanged(res.Rev); return Ok(new JObject { ["rev"] = res.Rev, ["name"] = name });
        }

        private async Task<AdminResponse> PostFloorplanStarter(AdminRequest r)
        {
            bool replaceSample = true;
            var b = Body(r) as JObject;
            if (b != null && b["replaceSample"] != null && b["replaceSample"].Type == JTokenType.Boolean)
                replaceSample = (bool)b["replaceSample"];

            HaSnapshot s;
            try { s = await Snapshot().ConfigureAwait(false); }
            catch (InvalidOperationException ex) { return Err(502, ex.Message); }

            List<string> exclude;
            try { exclude = Saved().HaExclude; }
            catch (Exception) { exclude = new List<string>(); }

            var res = FloorplanStarter.Generate(_c.Floorplans, s, exclude, replaceSample);
            if (!res.Ok) return Err(422, res.Error);
            _c.FloorplanChanged(res.Rev);
            _c.Log("INFO admin: generated starter floor plan (" + res.Floors.Count + " floor(s), " + res.Rooms + " room(s), " + res.Devices + " device(s))");
            return Ok(new JObject { ["rev"] = res.Rev, ["floors"] = res.Floors, ["rooms"] = res.Rooms, ["devices"] = res.Devices });
        }

        private async Task<AdminResponse> PostMatchSvg(AdminRequest r)
        {
            var b = Body(r) as JObject;
            if (b == null) return Err(400, "body must be a JSON object");

            string name = Str(b, "name") ?? "";
            string svg = Str(b, "svg");
            string floorId = Str(b, "floorId") ?? "";
            string floorName = Str(b, "floorName") ?? "";
            string shortLabel = Str(b, "shortLabel") ?? "";
            int level = 0;
            if (b["level"] != null && b["level"].Type != JTokenType.Null)
            {
                if (b["level"].Type != JTokenType.Integer) return Err(422, "level must be a whole number");
                level = (int)b["level"];
            }
            bool replaceSample = true;
            if (b["replaceSample"] != null && b["replaceSample"].Type == JTokenType.Boolean)
                replaceSample = (bool)b["replaceSample"];

            IEnumerable<string> areas;
            try
            {
                var snap = await Snapshot().ConfigureAwait(false);
                areas = snap.Areas;
            }
            catch (InvalidOperationException)
            {
                var m = _c.Model != null ? _c.Model() : null;
                areas = m != null ? m.Rooms.Select(x => x.Name) : Enumerable.Empty<string>();
            }

            var res = FloorplanStarter.MatchAndSaveSvg(_c.Floorplans, name, svg, floorId, floorName, level, shortLabel, replaceSample, areas);
            if (!res.Ok) return Err(422, res.Error);
            _c.FloorplanChanged(res.Rev);
            _c.Log("INFO admin: uploaded & matched SVG '" + res.File + "' for floor '" + res.FloorId + "' (" + res.MatchedRooms.Count + " room(s) matched)");
            return Ok(new JObject
            {
                ["rev"] = res.Rev,
                ["floorId"] = res.FloorId,
                ["file"] = res.File,
                ["viewBox"] = res.ViewBox,
                ["matchedRooms"] = res.MatchedRooms,
                ["unmatchedAreas"] = res.UnmatchedAreas,
            });
        }

        private AdminResponse DeleteFloorplan(string name)
        {
            var res = _c.Floorplans.DeleteSvg(name);
            if (!res.Ok) return Err(res.Error == "no such file" ? 404 : 409, res.Error);
            _c.FloorplanChanged(res.Rev); return Ok(new JObject { ["rev"] = res.Rev });
        }

        // ------------------------------------------------------------------ backups
        private JArray Backups() { return AdminBackups.List(_c.Cfg, _c.Floorplans.Dir); }

        private async Task<AdminResponse> RestoreBackup(AdminRequest r)
        {
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object {id}");
            string id = Str(b, "id");
            Config before = null; try { before = Saved(); } catch (Exception) { }   // an unreadable config.json is a good reason to restore
            var res = AdminBackups.Restore(_c.Cfg, _c.Floorplans, id);
            if (!res.Ok) return Err(res.Status, res.Error);
            bool reloaded = false;
            if (res.IsFloorplan) _c.FloorplanChanged(res.Rev);
            else
            {
                Invalidate();
                if (_c.Reload != null) { await _c.Reload().ConfigureAwait(false); reloaded = true; }
                else _restartNeeded = true;
                // the port and the floor plan folder are only read at start
                if (id == "config.json") { var now = Saved(); if (before == null || before.Port != now.Port || before.FloorplansDir != now.FloorplansDir) _restartNeeded = true; }
            }
            _c.Log("INFO admin: restored " + id + " from backup");
            var o = new JObject { ["id"] = id, ["reloaded"] = reloaded, ["restartNeeded"] = _restartNeeded, ["backups"] = Backups() };
            if (res.IsFloorplan) o["rev"] = res.Rev;
            return Ok(o);
        }

        // ------------------------------------------------------------------ status
        private AdminResponse Status()
        {
            var m = _c.Model();
            return Ok(new JObject
            {
                ["version"] = _c.Version, ["uptimeSeconds"] = (long)(_c.Now() - _c.Started).TotalSeconds, ["source"] = _c.SourceName(), ["sourceHealth"] = _c.SourceHealth(),
                ["counts"] = new JObject { ["rooms"] = m.Rooms.Count, ["lights"] = m.Lights.Count, ["fans"] = m.Fans.Count, ["locks"] = m.Locks.Count, ["covers"] = m.Covers.Count, ["switches"] = m.Switches.Count, ["scenes"] = m.Scenes.Count, ["media"] = m.Media.Count, ["thermostats"] = m.Thermostats.Count, ["cameras"] = m.Cameras.Count, ["alarms"] = m.Alarms.Count, ["sensors"] = m.Sensors.Count },
                ["players"] = _c.PlayerCount(), ["floorplanRev"] = _c.Floorplans.Rev, ["restartNeeded"] = _restartNeeded, ["text"] = _c.StatusText(),
            });
        }
    }
}
