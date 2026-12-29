using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Floorboard.Core.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host.Admin
{
    /// <summary>Known secret values (tokens, passwords) replaced by "&lt;secret&gt;" in anything that gets logged or returned. A second line of defence: secrets are not logged in the first place.</summary>
    public static class Redactor
    {
        private static readonly object L = new object();
        private static readonly HashSet<string> Values = new HashSet<string>(StringComparer.Ordinal);

        public static void Register(string secret) { if (!string.IsNullOrEmpty(secret) && secret.Length >= 4) lock (L) Values.Add(secret); }
        public static void Clear() { lock (L) Values.Clear(); }

        public static string Apply(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string[] vals; lock (L) vals = Values.ToArray();
            foreach (var v in vals) if (s.IndexOf(v, StringComparison.Ordinal) >= 0) s = s.Replace(v, "<secret>");
            return s;
        }
    }

    /// <summary>The recent host log lines (secrets redacted before they get here), newest last.</summary>
    public sealed class LogRing
    {
        private readonly string[] _buf; private int _next, _count; private readonly object _lock = new object();
        public LogRing(int capacity = 2000) { _buf = new string[Math.Max(10, capacity)]; }

        public void Add(string line) { lock (_lock) { _buf[_next] = line; _next = (_next + 1) % _buf.Length; if (_count < _buf.Length) _count++; } }

        public List<string> Last(int n)
        {
            lock (_lock)
            {
                n = Math.Max(0, Math.Min(n, _count)); var res = new List<string>(n);
                for (int i = _count - n; i < _count; i++) res.Add(_buf[(_next - _count + i + _buf.Length * 2) % _buf.Length]);
                return res;
            }
        }
    }

    /// <summary>Entity id globs as used by ha.exclude (case-insensitive, * wildcard).</summary>
    public static class GlobRules
    {
        private static readonly Regex Valid = new Regex(@"^[A-Za-z0-9_.*\-]{1,120}$", RegexOptions.Compiled);
        public static bool IsValid(string p) { return p != null && Valid.IsMatch(p.Trim()) && p.Trim().Contains("."); }

        public static Regex ToRegex(string p) { return new Regex("^" + Regex.Escape(p.Trim()).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }

        public static bool Matches(IEnumerable<string> patterns, string entityId)
        {
            foreach (var p in patterns) if (!string.IsNullOrWhiteSpace(p) && ToRegex(p).IsMatch(entityId)) return true;
            return false;
        }
    }

    /// <summary>The editable part of config.json. Absent fields mean "leave as is".</summary>
    public sealed class ConfigEdit
    {
        public string Source, HaUrl, CrestronHost;
        public List<string> HaExclude, HaActions, HaConfirmActions, HaSwitches, HaLightSwitches, AllowedOrigins;
        public bool ClearHaLightSwitches;
        public bool? AllowArm, AllowDisarm, AllowUnlock, AllowOpenAccess, SetupCompleted;
        public string PanelStyle, PanelTheme, PanelHomeMode;
        public bool NeedsRestart { get { return Source != null || HaUrl != null || HaExclude != null || HaActions != null || HaConfirmActions != null || HaSwitches != null || HaLightSwitches != null || ClearHaLightSwitches || AllowArm != null || AllowDisarm != null || AllowUnlock != null || AllowOpenAccess != null || AllowedOrigins != null || CrestronHost != null; } }
    }

    public static class ConfigEditor
    {
        public const int MaxExclude = 500;
        private static readonly Regex HostName = new Regex(@"^[A-Za-z0-9.\-:\[\]]{1,253}$", RegexOptions.Compiled);

        /// <summary>The editable fields as the GUI shows them (port and paths are information only).</summary>
        public static JObject View(Config c)
        {
            return new JObject
            {
                ["source"] = c.Source,
                ["ha"] = new JObject
                {
                    ["url"] = c.HaUrl, ["exclude"] = new JArray(c.HaExclude), ["actions"] = new JArray(c.HaActions), ["confirmActions"] = new JArray(c.HaConfirmActions),
                    ["switches"] = new JArray(c.HaSwitches), ["lightSwitches"] = c.HaLightSwitches == null ? JValue.CreateNull() : (JToken)new JArray(c.HaLightSwitches),
                },
                ["security"] = new JObject { ["allowArm"] = c.AllowArm, ["allowDisarm"] = c.AllowDisarm, ["allowUnlock"] = c.AllowUnlock, ["allowOpenAccess"] = c.AllowOpenAccess, ["allowedOrigins"] = new JArray(c.AllowedOrigins) },
                ["crestron"] = new JObject { ["host"] = c.CrestronHost },
                ["port"] = c.Port, ["playersFile"] = c.PlayersFile, ["floorplansDir"] = c.FloorplansDir,
                ["admin"] = new JObject { ["enabled"] = c.AdminEnabled, ["setupCompleted"] = c.SetupCompleted },
                ["panel"] = new JObject { ["style"] = c.PanelStyle, ["theme"] = c.PanelTheme, ["homeMode"] = c.PanelHomeMode },
            };
        }

        /// <summary>Validate a PUT body (same shape as <see cref="View"/>, every part optional). Returns the errors; the edit is only meaningful when none.</summary>
        public static List<string> Parse(JObject body, out ConfigEdit edit)
        {
            var errs = new List<string>(); edit = new ConfigEdit();
            if (body == null) { errs.Add("body must be a JSON object"); return errs; }
            var src = body["source"];
            if (src != null) { string s = src.Type == JTokenType.String ? ((string)src).Trim().ToLowerInvariant() : ""; if (s != "ha" && s != "crestron") errs.Add("source must be \"ha\" or \"crestron\""); else edit.Source = s; }
            var ha = body["ha"] as JObject;
            if (body["ha"] != null && ha == null) errs.Add("ha must be an object");
            if (ha != null)
            {
                var url = ha["url"];
                if (url != null)
                {
                    string u = url.Type == JTokenType.String ? ((string)url).Trim() : "", e = CheckUrl(u);
                    if (e != null) errs.Add("ha.url: " + e); else edit.HaUrl = u.TrimEnd('/');
                }
                ParseGlobs(ha["exclude"], "ha.exclude", errs, out edit.HaExclude);
                ParseGlobs(ha["actions"], "ha.actions", errs, out edit.HaActions);
                ParseGlobs(ha["confirmActions"], "ha.confirmActions", errs, out edit.HaConfirmActions);
                ParseGlobs(ha["switches"], "ha.switches", errs, out edit.HaSwitches);
                if (ha["lightSwitches"] != null)
                {
                    if (ha["lightSwitches"].Type == JTokenType.Null) edit.ClearHaLightSwitches = true;
                    else ParseGlobs(ha["lightSwitches"], "ha.lightSwitches", errs, out edit.HaLightSwitches);
                }
            }
            var sec = body["security"] as JObject;
            if (body["security"] != null && sec == null) errs.Add("security must be an object");
            if (sec != null)
            {
                foreach (var k in new[] { "allowArm", "allowDisarm", "allowUnlock", "allowOpenAccess" })
                {
                    var v = sec[k]; if (v == null) continue;
                    if (v.Type != JTokenType.Boolean) { errs.Add("security." + k + " must be true or false"); continue; }
                    if (k == "allowArm") edit.AllowArm = (bool)v;
                    else if (k == "allowDisarm") edit.AllowDisarm = (bool)v;
                    else if (k == "allowUnlock") edit.AllowUnlock = (bool)v;
                    else edit.AllowOpenAccess = (bool)v;
                }
                var ao = sec["allowedOrigins"];
                if (ao != null)
                {
                    var arr = ao as JArray;
                    if (arr == null) errs.Add("security.allowedOrigins must be an array of http(s) origins");
                    else if (arr.Count > 50) errs.Add("security.allowedOrigins: too many entries (limit 50)");
                    else
                    {
                        var list = new List<string>();
                        for (int i = 0; i < arr.Count; i++)
                        {
                            string raw = arr[i].Type == JTokenType.String ? ((string)arr[i]).Trim() : null;
                            string norm = Csrf.NormalizeOrigin(raw);
                            if (norm == null) { errs.Add("security.allowedOrigins[" + i + "] must be an http:// or https:// origin (no path or query)"); continue; }
                            if (!list.Contains(norm, StringComparer.OrdinalIgnoreCase)) list.Add(norm);
                        }
                        edit.AllowedOrigins = list;
                    }
                }
            }
            var cr = body["crestron"] as JObject;
            if (body["crestron"] != null && cr == null) errs.Add("crestron must be an object");
            if (cr != null && cr["host"] != null)
            {
                string h = cr["host"].Type == JTokenType.String ? ((string)cr["host"]).Trim() : null;
                if (h == null || (h != "" && !HostName.IsMatch(h))) errs.Add("crestron.host must be a host name or IP address (optionally :port)"); else edit.CrestronHost = h;
            }
            var adm = body["admin"] as JObject;
            if (body["admin"] != null && adm == null) errs.Add("admin must be an object");
            if (adm != null && adm["setupCompleted"] != null)
            {
                if (adm["setupCompleted"].Type != JTokenType.Boolean) errs.Add("admin.setupCompleted must be true or false");
                else edit.SetupCompleted = (bool)adm["setupCompleted"];
            }
            var pan = body["panel"] as JObject;
            if (body["panel"] != null && pan == null) errs.Add("panel must be an object");
            if (pan != null)
            {
                var st = pan["style"];
                if (st != null)
                {
                    string s = st.Type == JTokenType.String ? Config.NormalizePanelStyle((string)st) : null;
                    if (s == null) errs.Add("panel.style must be \"glass\" or \"studio\""); else edit.PanelStyle = s;
                }
                var th = pan["theme"];
                if (th != null)
                {
                    string s = th.Type == JTokenType.String ? Config.NormalizePanelTheme((string)th) : null;
                    if (s == null) errs.Add("panel.theme must be \"dark\" or \"light\""); else edit.PanelTheme = s;
                }
                var hm = pan["homeMode"];
                if (hm != null)
                {
                    string s = hm.Type == JTokenType.String ? Config.NormalizePanelHomeMode((string)hm) : null;
                    if (s == null) errs.Add("panel.homeMode must be \"plan\" or \"rooms\""); else edit.PanelHomeMode = s;
                }
            }
            return errs;
        }

        /// <summary>Cross-field rules, checked on the result: the crestron source needs a host.</summary>
        public static List<string> CheckResult(Config current, ConfigEdit e)
        {
            var errs = new List<string>();
            string source = e.Source ?? current.Source, host = e.CrestronHost ?? current.CrestronHost;
            if (source == "crestron" && string.IsNullOrWhiteSpace(host)) errs.Add("crestron.host is required when the source is crestron");
            return errs;
        }

        public static string CheckUrl(string u)
        {
            if (string.IsNullOrEmpty(u)) return "is required";
            if (u.Length > 300) return "is too long";
            Uri x; if (!Uri.TryCreate(u, UriKind.Absolute, out x) || (x.Scheme != "http" && x.Scheme != "https")) return "must be a full http:// or https:// address";
            if (!string.IsNullOrEmpty(x.UserInfo)) return "must not contain a user name or password";
            if (string.IsNullOrEmpty(x.Host)) return "has no host";
            if (!string.IsNullOrEmpty(x.Query) || !string.IsNullOrEmpty(x.Fragment)) return "must not have a query or fragment";
            return null;
        }

        private static void ParseGlobs(JToken tok, string field, List<string> errs, out List<string> result)
        {
            result = null;
            if (tok == null) return;
            var arr = tok as JArray;
            if (arr == null) { errs.Add(field + " must be an array of patterns"); return; }
            if (arr.Count > MaxExclude) { errs.Add(field + ": too many patterns (limit " + MaxExclude + ")"); return; }
            var list = new List<string>();
            for (int i = 0; i < arr.Count; i++)
            {
                string p = arr[i].Type == JTokenType.String ? ((string)arr[i]).Trim() : null;
                if (string.IsNullOrEmpty(p)) { errs.Add(field + "[" + i + "] is empty"); continue; }
                if (!GlobRules.IsValid(p)) { errs.Add(field + "[" + i + "] '" + Clip(p) + "' is not an entity id pattern (like light.kitchen_* : letters, digits, _ . - and * only)"); continue; }
                if (!list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p);
            }
            result = list;
        }

        private static string Clip(string s) { return s.Length > 40 ? s.Substring(0, 40) + "..." : s; }

        /// <summary>Patch the edit into the config file on disk (everything else in it, such as paths, stays) and write it atomically, keeping config.json.bak. Does not touch the running config.</summary>
        public static string Save(string dataDir, ConfigEdit e)
        {
            string path = Path.Combine(dataDir, "config.json");
            JObject j;
            try { j = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : Config.Defaults(dataDir).ToJson(); }
            catch (Exception) { throw new InvalidOperationException("config.json on disk is not valid JSON: fix or delete it first"); }
            if (e.Source != null) j["source"] = e.Source;
            if (e.HaUrl != null || e.HaExclude != null || e.HaActions != null || e.HaConfirmActions != null || e.HaSwitches != null || e.HaLightSwitches != null || e.ClearHaLightSwitches)
            {
                var ha = j["ha"] as JObject; if (ha == null) j["ha"] = ha = new JObject();
                if (e.HaUrl != null) ha["url"] = e.HaUrl;
                if (e.HaExclude != null) ha["exclude"] = new JArray(e.HaExclude);
                if (e.HaActions != null) ha["actions"] = new JArray(e.HaActions);
                if (e.HaConfirmActions != null) ha["confirmActions"] = new JArray(e.HaConfirmActions);
                if (e.HaSwitches != null) ha["switches"] = new JArray(e.HaSwitches);
                if (e.ClearHaLightSwitches) ha.Remove("lightSwitches");
                else if (e.HaLightSwitches != null) ha["lightSwitches"] = new JArray(e.HaLightSwitches);
            }
            if (e.AllowArm != null || e.AllowDisarm != null || e.AllowUnlock != null || e.AllowOpenAccess != null || e.AllowedOrigins != null)
            {
                var sec = j["security"] as JObject; if (sec == null) j["security"] = sec = new JObject();
                if (e.AllowArm != null) sec["allowArm"] = e.AllowArm;
                if (e.AllowDisarm != null) sec["allowDisarm"] = e.AllowDisarm;
                if (e.AllowUnlock != null) sec["allowUnlock"] = e.AllowUnlock;
                if (e.AllowOpenAccess != null) sec["allowOpenAccess"] = e.AllowOpenAccess;
                if (e.AllowedOrigins != null) sec["allowedOrigins"] = new JArray(e.AllowedOrigins);
            }
            if (e.CrestronHost != null)
            {
                var cr = j["crestron"] as JObject; if (cr == null) j["crestron"] = cr = new JObject();
                cr["host"] = e.CrestronHost;
            }
            if (e.SetupCompleted != null)
            {
                var adm = j["admin"] as JObject; if (adm == null) j["admin"] = adm = new JObject();
                adm["setupCompleted"] = e.SetupCompleted.Value;
            }
            if (e.PanelStyle != null || e.PanelTheme != null || e.PanelHomeMode != null)
            {
                var pan = j["panel"] as JObject; if (pan == null) j["panel"] = pan = new JObject();
                if (e.PanelStyle != null) pan["style"] = e.PanelStyle;
                if (e.PanelTheme != null) pan["theme"] = e.PanelTheme;
                if (e.PanelHomeMode != null) pan["homeMode"] = e.PanelHomeMode;
            }
            string text = j.ToString(Formatting.Indented) + "\n";
            SecureFile.WriteAtomic(path, new UTF8Encoding(false).GetBytes(text), true, false);
            return text;
        }
    }

    /// <summary>Write-only secret files. Values are never read back by the API: only whether the file has content and when it was written.</summary>
    public sealed class SecretStore
    {
        public static readonly string[] Names = { "ha-token", "plex-token", "crestron" };
        private readonly Config _cfg;
        public SecretStore(Config cfg) { _cfg = cfg; }

        public string PathOf(string name)
        {
            switch (name) { case "ha-token": return _cfg.HaTokenFile; case "plex-token": return _cfg.PlexTokenFile; case "crestron": return _cfg.CrestronCredentialsFile; default: return null; }
        }

        public JArray Status()
        {
            var a = new JArray();
            foreach (var n in Names)
            {
                string p = PathOf(n); bool present = false; string updated = null;
                try
                {
                    if (!string.IsNullOrEmpty(p) && File.Exists(p))
                    {
                        string txt = File.ReadAllText(p).Trim(); present = txt.Length > 0;
                        if (present && n == "crestron") { try { var o = JObject.Parse(txt); present = !string.IsNullOrEmpty((string)o["user"]) && !string.IsNullOrEmpty((string)o["password"]); } catch (Exception) { present = false; } }
                        if (present) updated = File.GetLastWriteTimeUtc(p).ToString("o");
                    }
                }
                catch (Exception) { }
                a.Add(new JObject { ["name"] = n, ["present"] = present, ["updated"] = updated });
            }
            return a;
        }

        /// <summary>Null on success, else the problem (never contains the value).</summary>
        public string SetToken(string name, string value)
        {
            string p = PathOf(name); if (name == "crestron" || p == null) return "unknown secret";
            if (string.IsNullOrEmpty(p)) return "no token file is configured for " + name;
            value = (value ?? "").Trim();
            if (value.Length < 8 || value.Length > 4096) return "the token has an unexpected length";
            if (value.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch))) return "the token must be a single line without spaces";
            try { SecureFile.WriteAtomic(p, Encoding.UTF8.GetBytes(value + "\n"), false, true); Redactor.Register(value); return null; }
            catch (Exception ex) { return "could not write the secret file: " + Redactor.Apply(ex.Message); }
        }

        public string SetCrestron(string user, string password)
        {
            string p = _cfg.CrestronCredentialsFile; if (string.IsNullOrEmpty(p)) return "no credentials file is configured";
            user = (user ?? "").Trim();
            if (user.Length == 0 || user.Length > 200 || user.Any(char.IsControl)) return "user is required";
            if (string.IsNullOrEmpty(password) || password.Length > 500 || password.Any(char.IsControl)) return "password is required";
            try
            {
                var o = new JObject { ["user"] = user, ["password"] = password };
                SecureFile.WriteAtomic(p, new UTF8Encoding(false).GetBytes(o.ToString(Formatting.Indented) + "\n"), false, true); Redactor.Register(password); return null;
            }
            catch (Exception ex) { return "could not write the secret file: " + Redactor.Apply(ex.Message); }
        }
    }

    /// <summary>players.json validation (on top of the parser the host itself uses) and storage.</summary>
    public static class PlayersEditor
    {
        public const int MaxPlayers = 64, MaxBytes = 256 * 1024, MaxTvEntries = 32;
        private static readonly Regex Id = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$", RegexOptions.Compiled);
        private static readonly Regex Entity = new Regex(@"^media_player\.[a-z0-9_]{1,100}$", RegexOptions.Compiled);
        private static readonly string[] Kinds = { "plexamp", "ha", "sonosLineIn" };
        private static readonly string[] Forbidden = { "token", "password", "secret", "plexToken", "apiKey" };

        /// <summary>Read the stored file as {players, haAutoPlayers}. A missing file is an empty list.</summary>
        public static JObject Read(string file)
        {
            JToken root = new JArray();
            try { if (File.Exists(file)) root = JToken.Parse(File.ReadAllText(file)); } catch (Exception) { }
            var arr = root as JArray; var ro = root as JObject;
            return new JObject { ["players"] = arr ?? (ro == null ? null : ro["players"] as JArray) ?? new JArray(), ["haAutoPlayers"] = ro == null ? JValue.CreateNull() : (ro["haAutoPlayers"] ?? JValue.CreateNull()) };
        }

        /// <summary>Validate a body of {players:[...], haAutoPlayers?:{...}} (or a bare array). Returns the errors and, when none, the JSON text to store.</summary>
        public static List<string> Validate(JToken body, out string json)
        {
            var errs = new List<string>(); json = null;
            JArray players; JObject auto = null;
            var arr = body as JArray; var ro = body as JObject;
            if (arr != null) players = arr;
            else if (ro != null)
            {
                players = ro["players"] as JArray; if (players == null) { errs.Add("players must be an array"); return errs; }
                if (ro["haAutoPlayers"] != null && ro["haAutoPlayers"].Type != JTokenType.Null) { auto = ro["haAutoPlayers"] as JObject; if (auto == null) { errs.Add("haAutoPlayers must be an object"); return errs; } }
            }
            else { errs.Add("body must be an object with players, or an array"); return errs; }
            if (players.Count > MaxPlayers) errs.Add("too many players (limit " + MaxPlayers + ")");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var ents = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < players.Count; i++)
            {
                string at = "players[" + i + "]"; var o = players[i] as JObject;
                if (o == null) { errs.Add(at + " must be an object"); continue; }
                foreach (var f in Forbidden) if (o[f] != null) errs.Add(at + ": '" + f + "' is not allowed here (tokens go in the secrets, not in players.json)");
                string id = Str(o, "id"), kind = Str(o, "kind"); if (kind == "") kind = "plexamp";
                if (!Id.IsMatch(id)) errs.Add(at + ".id must be 1-40 letters, digits, - or _");
                else if (!ids.Add(id)) errs.Add(at + ".id '" + id + "' is used twice");
                if (Str(o, "name").Length > 80) errs.Add(at + ".name is longer than 80 characters");
                if (!Kinds.Contains(kind)) { errs.Add(at + ".kind must be plexamp, ha or sonosLineIn"); continue; }
                if (kind == "ha" || kind == "sonosLineIn")
                {
                    string e = Str(o, "entityId");
                    if (!Entity.IsMatch(e)) errs.Add(at + ".entityId must look like media_player.living_room");
                    else if (!ents.Add(e)) errs.Add(at + ".entityId '" + e + "' is used twice");
                    if (kind == "ha") ValidateTv(o["tv"], at, errs);
                    else if (!Regex.IsMatch(Str(o, "icon") == "" ? "turntable" : Str(o, "icon"), @"^[a-z][a-z0-9-]{0,29}$")) errs.Add(at + ".icon must be a short icon name such as turntable");
                }
                else
                {
                    string e = ConfigEditor.CheckUrl(Str(o, "url")); if (e != null) errs.Add(at + ".url " + e);
                    string pu = Str(o, "plexUrl"); if (pu != "") { e = ConfigEditor.CheckUrl(pu); if (e != null) errs.Add(at + ".plexUrl " + e); }
                    if (Str(o, "library").Length > 100) errs.Add(at + ".library is too long");
                }
            }
            if (auto != null)
            {
                foreach (var k in new[] { "platforms", "exclude" })
                {
                    var a = auto[k]; if (a == null) continue;
                    var aa = a as JArray; if (aa == null || aa.Any(x => x.Type != JTokenType.String)) { errs.Add("haAutoPlayers." + k + " must be an array of strings"); continue; }
                    if (k == "platforms") foreach (var p in aa) if (!Regex.IsMatch((string)p, @"^[A-Za-z0-9_\-]{1,40}$")) errs.Add("haAutoPlayers.platforms: '" + Clip((string)p) + "' is not a platform name");
                    if (k == "exclude") foreach (var p in aa) if (!GlobRules.IsValid((string)p)) errs.Add("haAutoPlayers.exclude: '" + Clip((string)p) + "' is not an entity id pattern");
                }
                if (auto["includeUnavailable"] != null && auto["includeUnavailable"].Type != JTokenType.Boolean) errs.Add("haAutoPlayers.includeUnavailable must be true or false");
            }
            if (errs.Count > 0) return errs;
            JToken outTok = auto == null ? (JToken)players : new JObject { ["players"] = players, ["haAutoPlayers"] = auto };
            string text = outTok.ToString(Formatting.Indented) + "\n";
            if (Encoding.UTF8.GetByteCount(text) > MaxBytes) { errs.Add("players.json would be larger than " + MaxBytes / 1024 + " KB"); return errs; }
            try { PlayersConfig.LoadFile(text, null, _ => null); }   // the parser the host really uses
            catch (Exception ex) { errs.Add(ex.Message); return errs; }
            json = text; return errs;
        }

        private static void ValidateTv(JToken tvTok, string at, List<string> errs)
        {
            if (tvTok == null || tvTok.Type == JTokenType.Null) return;
            var tv = tvTok as JObject;
            if (tv == null) { errs.Add(at + ".tv must be an object"); return; }
            foreach (var key in new[] { "appEntities", "mediaEntities" })
            {
                var tok = tv[key]; if (tok == null || tok.Type == JTokenType.Null) continue;
                var arr = tok as JArray;
                if (arr == null) { errs.Add(at + ".tv." + key + " must be an array of entity id patterns"); continue; }
                if (arr.Count > MaxTvEntries) { errs.Add(at + ".tv." + key + ": too many entries (limit " + MaxTvEntries + ")"); continue; }
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].Type != JTokenType.String) { errs.Add(at + ".tv." + key + "[" + i + "] must be a string"); continue; }
                    string p = ((string)arr[i]).Trim();
                    if (string.IsNullOrEmpty(p)) { errs.Add(at + ".tv." + key + "[" + i + "] is empty"); continue; }
                    bool okDomain = (p.StartsWith("media_player.", StringComparison.OrdinalIgnoreCase) && p.Length > "media_player.".Length)
                        || (p.StartsWith("remote.", StringComparison.OrdinalIgnoreCase) && p.Length > "remote.".Length);
                    if (!okDomain || !GlobRules.IsValid(p))
                        errs.Add(at + ".tv." + key + "[" + i + "] '" + Clip(p) + "' must be a media_player.* or remote.* entity id pattern");
                }
            }
            var srcTok = tv["sources"];
            if (srcTok != null && srcTok.Type != JTokenType.Null)
            {
                var arr = srcTok as JArray;
                if (arr == null) errs.Add(at + ".tv.sources must be an array of strings");
                else if (arr.Count > MaxTvEntries) errs.Add(at + ".tv.sources: too many entries (limit " + MaxTvEntries + ")");
                else
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i].Type != JTokenType.String) { errs.Add(at + ".tv.sources[" + i + "] must be a string"); continue; }
                        string s = ((string)arr[i]).Trim();
                        if (string.IsNullOrEmpty(s)) errs.Add(at + ".tv.sources[" + i + "] is empty");
                        else if (s.Length > 80) errs.Add(at + ".tv.sources[" + i + "] is longer than 80 characters");
                    }
                }
            }
            var appsTok = tv["apps"];
            if (appsTok != null && appsTok.Type != JTokenType.Null)
            {
                var arr = appsTok as JArray;
                if (arr == null) errs.Add(at + ".tv.apps must be an array of {name, app}");
                else if (arr.Count > MaxTvEntries) errs.Add(at + ".tv.apps: too many entries (limit " + MaxTvEntries + ")");
                else
                    for (int i = 0; i < arr.Count; i++)   // what name and app must look like is checked by PlayersConfig
                        if (arr[i] is JObject app && app["name"] is JValue { Type: JTokenType.String } n && ((string)n).Trim().Length > 40) errs.Add(at + ".tv.apps[" + i + "].name is longer than 40 characters");
            }
            var whenTok = tv["when"];
            if (whenTok != null && whenTok.Type != JTokenType.Null)
            {
                string w = whenTok.Type == JTokenType.String ? ((string)whenTok).Trim().ToLowerInvariant() : null;
                if (w != "tv" && w != "always") errs.Add(at + ".tv.when must be \"tv\" or \"always\"");
            }
        }

        public static void Save(string file, string json) { SecureFile.WriteAtomic(file, new UTF8Encoding(false).GetBytes(json), true, false); }

        private static string Str(JObject o, string k) { var v = o[k]; return v == null || v.Type == JTokenType.Null ? "" : v.Type == JTokenType.String ? (string)v : v.ToString(); }
        private static string Clip(string s) { return s.Length > 40 ? s.Substring(0, 40) + "..." : s; }
    }
}
