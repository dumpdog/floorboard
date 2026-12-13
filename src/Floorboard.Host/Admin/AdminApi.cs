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
        public AdminAccount Account; public SessionStore Sessions; public RateLimiter Limiter; public SecretStore Secrets; public LogRing Logs;
        public FloorplanStore Floorplans;
        public Func<HomeModel> Model; public Func<string> SourceName, SourceHealth, StatusText; public Func<int> PlayerCount;
        public Action<long> FloorplanChanged = rev => { };
        public Action<string, string> PanelDefaultsChanged = (style, theme) => { };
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

        public static int BodyLimit(string path) { return path != null && path.StartsWith(Prefix + "floorplans/svg", StringComparison.Ordinal) ? MaxSvgBody : MaxBody; }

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

            // ---- settings
            if (route == "config") { if (m == "GET") return GetConfig(); if (m == "PUT") return PutConfig(r); }
            if (route == "secrets" && m == "GET") return Ok(new JObject { ["secrets"] = _c.Secrets.Status() });
            if (route.StartsWith("secret/", StringComparison.Ordinal) && m == "PUT") return PutSecret(route.Substring(7), r);
            if (route == "test/ha" && m == "POST") return await TestHa(r).ConfigureAwait(false);

            // ---- speakers
            if (route == "players") { if (m == "GET") return Ok(PlayersEditor.Read(_c.Cfg.PlayersFile)); if (m == "PUT") return PutPlayers(r); }
            if (route == "discover/media-players" && m == "GET") return await DiscoverMedia().ConfigureAwait(false);

            // ---- what the source maps
            if (route == "entities" && m == "GET") return await Entities().ConfigureAwait(false);
            if (route == "ha/entities" && m == "GET") return await HaEntities(r).ConfigureAwait(false);
            if (route == "security/sensors" && m == "GET") return SecuritySensors();

            // ---- floor plans
            if (route == "floorplans" && m == "GET") return ListFloorplans();
            if (route == "floorplans/validate" && m == "POST") { string e = FloorplanStore.ValidateJson(Encoding.UTF8.GetString(r.Body)); return e == null ? Ok() : Json(200, new JObject { ["ok"] = false, ["error"] = e }); }
            if (route == "floorplans/svg" && m == "POST") return PostSvg(r);
            if (route.StartsWith("floorplans/", StringComparison.Ordinal))
            {
                string name = route.Substring(11);
                if (name == FloorplanStore.JsonName && m == "PUT") return PutFloorplan(r);
                if (m == "GET") return DownloadFloorplan(name);
                if (m == "DELETE") return DeleteFloorplan(name);
            }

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
        private AdminResponse Session(AdminRequest r)
        {
            string state = !_c.Account.IsSet ? "setup" : _c.Sessions.Validate(r.Cookie) ? "authenticated" : "login";
            return Json(200, new JObject
            {
                ["state"] = state,
                ["header"] = Csrf.Header,
                ["minPassword"] = PasswordHasher.MinLength,
                ["panel"] = new JObject { ["style"] = _c.Cfg.PanelStyle, ["theme"] = _c.Cfg.PanelTheme },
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

        private AdminResponse GetConfig()
        {
            Config saved; try { saved = Saved(); } catch (Exception ex) { return Err(500, "config.json is not readable: " + ex.Message); }
            var j = ConfigEditor.View(saved); j["port"] = _c.Cfg.Port; j["playersFile"] = _c.Cfg.PlayersFile; j["floorplansDir"] = _c.Cfg.FloorplansDir;
            var running = ConfigEditor.View(_c.Cfg);
            return Ok(new JObject { ["config"] = j, ["restartNeeded"] = _restartNeeded, ["running"] = new JObject { ["source"] = running["source"], ["haUrl"] = _c.Cfg.HaUrl } });
        }

        private AdminResponse PutConfig(AdminRequest r)
        {
            ConfigEdit edit; var errs = ConfigEditor.Parse(Body(r) as JObject, out edit);
            Config saved = null; if (errs.Count == 0) { try { saved = Saved(); } catch (Exception ex) { return Err(500, "config.json is not readable: " + ex.Message); } errs = ConfigEditor.CheckResult(saved, edit); }
            if (errs.Count > 0) return Err(422, "the settings were not saved", errs);
            try { ConfigEditor.Save(_c.Cfg.DataDir, edit); }
            catch (Exception ex) { return Err(500, "could not write config.json: " + Redactor.Apply(ex.Message)); }
            if (edit.PanelStyle != null) _c.Cfg.PanelStyle = edit.PanelStyle;
            if (edit.PanelTheme != null) _c.Cfg.PanelTheme = edit.PanelTheme;
            if (edit.PanelStyle != null || edit.PanelTheme != null)
            {
                var cb = _c.PanelDefaultsChanged; if (cb != null) cb(_c.Cfg.PanelStyle, _c.Cfg.PanelTheme);
            }
            if (edit.NeedsRestart) { _restartNeeded = true; Invalidate(); }
            _c.Log("INFO admin: config.json saved (previous kept as config.json.bak)");
            return GetConfig();
        }

        private AdminResponse PutSecret(string name, AdminRequest r)
        {
            var b = Body(r) as JObject; if (b == null) return Err(400, "body must be a JSON object");
            string err;
            if (name == "ha-token" || name == "plex-token") err = _c.Secrets.SetToken(name, b["value"] != null && b["value"].Type == JTokenType.String ? (string)b["value"] : null);
            else if (name == "crestron") err = _c.Secrets.SetCrestron(Str(b, "user"), Str(b, "password"));
            else return Err(404, "unknown secret");
            if (err != null) return Err(400, err);
            _restartNeeded = true; Invalidate(); _c.Log("INFO admin: secret '" + name + "' replaced (value not shown)");
            return Ok(new JObject { ["secrets"] = _c.Secrets.Status(), ["restartNeeded"] = true });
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
                return Ok(new JObject
                {
                    ["version"] = snap.Version, ["location"] = snap.LocationName,
                    ["areas"] = snap.Areas.Count, ["lights"] = snap.Count("light"), ["mediaPlayers"] = snap.Count("media_player"), ["cameras"] = snap.Count("camera"),
                    ["climate"] = snap.Count("climate"), ["scenes"] = snap.Count("scene"), ["alarms"] = snap.Count("alarm_control_panel"), ["entities"] = snap.Entities.Count,
                });
            }
            catch (Exception ex) { return Json(200, new JObject { ["ok"] = false, ["error"] = Redactor.Apply(HaError(ex)) }); }
        }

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
                ["disabled"] = e.Disabled, ["hidden"] = e.Hidden, ["excluded"] = GlobRules.Matches(exclude, e.EntityId),
            }));
            var domains = new JArray(s.Entities.Select(e => e.Domain).Distinct().OrderBy(x => x, StringComparer.Ordinal));
            return Ok(new JObject { ["entities"] = arr, ["domains"] = domains, ["areas"] = new JArray(s.Areas) });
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
                ["rooms"] = new JArray(model.Rooms.Select(x => new JObject { ["id"] = x.Id, ["name"] = x.Name })),
                ["lights"] = new JArray(model.Lights.Select(x => row(x.Id, x.Name, x.RoomId))),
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
        private AdminResponse PutPlayers(AdminRequest r)
        {
            string json; var errs = PlayersEditor.Validate(Body(r), out json);
            if (errs.Count > 0) return Err(422, "players.json was not saved", errs);
            try { PlayersEditor.Save(_c.Cfg.PlayersFile, json); } catch (Exception ex) { return Err(500, "could not write players.json: " + Redactor.Apply(ex.Message)); }
            _restartNeeded = true; _c.Log("INFO admin: players.json saved (previous kept as players.json.bak)");
            var o = PlayersEditor.Read(_c.Cfg.PlayersFile); o["ok"] = true; o["restartNeeded"] = true; return Json(200, o);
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

        private AdminResponse DeleteFloorplan(string name)
        {
            var res = _c.Floorplans.DeleteSvg(name);
            if (!res.Ok) return Err(res.Error == "no such file" ? 404 : 409, res.Error);
            _c.FloorplanChanged(res.Rev); return Ok(new JObject { ["rev"] = res.Rev });
        }

        // ------------------------------------------------------------------ status
        private AdminResponse Status()
        {
            var m = _c.Model();
            return Ok(new JObject
            {
                ["version"] = _c.Version, ["uptimeSeconds"] = (long)(_c.Now() - _c.Started).TotalSeconds, ["source"] = _c.SourceName(), ["sourceHealth"] = _c.SourceHealth(),
                ["counts"] = new JObject { ["rooms"] = m.Rooms.Count, ["lights"] = m.Lights.Count, ["scenes"] = m.Scenes.Count, ["media"] = m.Media.Count, ["thermostats"] = m.Thermostats.Count, ["cameras"] = m.Cameras.Count, ["alarms"] = m.Alarms.Count, ["sensors"] = m.Sensors.Count },
                ["players"] = _c.PlayerCount(), ["floorplanRev"] = _c.Floorplans.Rev, ["restartNeeded"] = _restartNeeded, ["text"] = _c.StatusText(),
            });
        }
    }
}
