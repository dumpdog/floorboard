using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host
{
    /// <summary>/data/config.json. Secrets are never in here: only the paths of the files that hold them. Every key is documented in docs/HOST.md (config.json).</summary>
    public sealed class Config
    {
        public int Port = 8095;
        /// <summary>"ha" (Home Assistant) or "crestron" (Crestron Home, needs crestron.host and credentials).</summary>
        public string Source = "ha";
        public string HaUrl = "http://homeassistant.local:8123", HaTokenFile;
        /// <summary>ha.exclude: entity id globs to leave out (e.g. "climate.home_assistant_*").</summary>
        public System.Collections.Generic.List<string> HaExclude = new System.Collections.Generic.List<string>();
        /// <summary>ha.actions / ha.confirmActions: opt-in globs for script/button quick actions and actions requiring confirmation (STATE-BUS v1.21).</summary>
        public System.Collections.Generic.List<string> HaActions = new System.Collections.Generic.List<string>();
        public System.Collections.Generic.List<string> HaConfirmActions = new System.Collections.Generic.List<string>();
        /// <summary>ha.switches: opt-in globs for non-light switches/outlets (STATE-BUS v1.25). ha.lightSwitches: explicit override for switch-as-light (null = name heuristic).</summary>
        public System.Collections.Generic.List<string> HaSwitches = new System.Collections.Generic.List<string>();
        public System.Collections.Generic.List<string> HaLightSwitches;
        /// <summary>security.allowArm / allowDisarm / allowUnlock / allowOpenAccess / allowedOrigins.</summary>
        public bool AllowArm = true, AllowDisarm = true;
        public bool AllowUnlock = false, AllowOpenAccess = false;
        public System.Collections.Generic.List<string> AllowedOrigins = new System.Collections.Generic.List<string>();
        public string ActionPinFile;
        /// <summary>admin.enabled: serve the admin web GUI at /admin (default true). See docs/ADMIN.md.</summary>
        public bool AdminEnabled = true;
        /// <summary>admin.setupCompleted: true once the first-run setup wizard has been completed or dismissed.</summary>
        public bool SetupCompleted = false;
        /// <summary>panel.style ("glass"|"studio"), panel.theme ("dark"|"light") and panel.homeMode ("plan"|"rooms"): server-wide defaults for connected panels.</summary>
        public string PanelStyle = "glass", PanelTheme = "dark", PanelHomeMode = "plan";
        public string CrestronHost = "", CrestronCredentialsFile;
        public string PlayersFile, FloorplansDir, PlexTokenFile;

        /// <summary>The data folder this config was loaded from.</summary>
        public string DataDir;

        static string J(string dir, string rel) { return dir.TrimEnd('/', '\\') + "/" + rel; }

        public static Config Defaults(string dataDir)
        {
            return new Config
            {
                DataDir = dataDir,
                HaTokenFile = J(dataDir, "secrets/ha-token"), CrestronCredentialsFile = J(dataDir, "secrets/crestron.json"),
                ActionPinFile = J(dataDir, "secrets/action-pin"),
                PlayersFile = J(dataDir, "players.json"), FloorplansDir = J(dataDir, "floorplans"), PlexTokenFile = J(dataDir, "secrets/plex-token"),
            };
        }

        public static string NormalizePanelStyle(string v) { var s = (v ?? "").Trim().ToLowerInvariant(); return s == "glass" || s == "studio" ? s : null; }
        public static string NormalizePanelTheme(string v) { var s = (v ?? "").Trim().ToLowerInvariant(); return s == "dark" || s == "light" ? s : null; }
        public static string NormalizePanelHomeMode(string v) { var s = (v ?? "").Trim().ToLowerInvariant(); return s == "plan" || s == "rooms" ? s : null; }

        public void CopyFrom(Config other)
        {
            if (other == null) return;
            Port = other.Port;
            Source = other.Source;
            HaUrl = other.HaUrl;
            HaTokenFile = other.HaTokenFile;
            HaExclude = new System.Collections.Generic.List<string>(other.HaExclude ?? new System.Collections.Generic.List<string>());
            HaActions = new System.Collections.Generic.List<string>(other.HaActions ?? new System.Collections.Generic.List<string>());
            HaConfirmActions = new System.Collections.Generic.List<string>(other.HaConfirmActions ?? new System.Collections.Generic.List<string>());
            HaSwitches = new System.Collections.Generic.List<string>(other.HaSwitches ?? new System.Collections.Generic.List<string>());
            HaLightSwitches = other.HaLightSwitches == null ? null : new System.Collections.Generic.List<string>(other.HaLightSwitches);
            AllowArm = other.AllowArm;
            AllowDisarm = other.AllowDisarm;
            AllowUnlock = other.AllowUnlock;
            AllowOpenAccess = other.AllowOpenAccess;
            AllowedOrigins = new System.Collections.Generic.List<string>(other.AllowedOrigins ?? new System.Collections.Generic.List<string>());
            ActionPinFile = other.ActionPinFile;
            AdminEnabled = other.AdminEnabled;
            SetupCompleted = other.SetupCompleted;
            PanelStyle = other.PanelStyle;
            PanelTheme = other.PanelTheme;
            PanelHomeMode = other.PanelHomeMode;
            CrestronHost = other.CrestronHost;
            CrestronCredentialsFile = other.CrestronCredentialsFile;
            PlayersFile = other.PlayersFile;
            FloorplansDir = other.FloorplansDir;
            PlexTokenFile = other.PlexTokenFile;
            DataDir = other.DataDir;
        }

        public JObject ToJson()
        {
            return new JObject
            {
                ["port"] = Port, ["source"] = Source,
                ["ha"] = new JObject { ["url"] = HaUrl, ["tokenFile"] = HaTokenFile },
                ["security"] = new JObject { ["allowArm"] = AllowArm, ["allowDisarm"] = AllowDisarm, ["allowUnlock"] = AllowUnlock, ["allowOpenAccess"] = AllowOpenAccess },
                ["crestron"] = new JObject { ["host"] = CrestronHost, ["credentialsFile"] = CrestronCredentialsFile },
                ["admin"] = new JObject { ["enabled"] = AdminEnabled, ["setupCompleted"] = SetupCompleted },
                ["panel"] = new JObject { ["style"] = PanelStyle, ["theme"] = PanelTheme, ["homeMode"] = PanelHomeMode },
                ["playersFile"] = PlayersFile, ["floorplansDir"] = FloorplansDir, ["plexTokenFile"] = PlexTokenFile,
            };
        }

        /// <summary>Load dataDir/config.json; write the defaults when it is missing. Missing fields keep their defaults. Throws on unreadable JSON.</summary>
        public static Config Load(string dataDir, Action<string> log)
        {
            var c = Defaults(dataDir); string path = Path.Combine(dataDir, "config.json");
            if (!File.Exists(path))
            {
                try { Directory.CreateDirectory(dataDir); File.WriteAllText(path, c.ToJson().ToString(Formatting.Indented) + "\n"); log("config: wrote defaults to " + path); }
                catch (Exception ex) { log("config: cannot write " + path + ": " + ex.Message + " (using defaults in memory)"); }
                return c;
            }
            var j = JObject.Parse(File.ReadAllText(path));
            c.Port = (int?)j["port"] ?? c.Port; c.Source = ((string)j["source"] ?? c.Source).ToLowerInvariant();
            var ha = j["ha"] as JObject;
            if (ha != null)
            {
                c.HaUrl = (string)ha["url"] ?? c.HaUrl; c.HaTokenFile = (string)ha["tokenFile"] ?? c.HaTokenFile;
                var ex = ha["exclude"] as JArray; if (ex != null) foreach (var e in ex) c.HaExclude.Add((string)e);
                var ac = ha["actions"] as JArray; if (ac != null) foreach (var e in ac) c.HaActions.Add((string)e);
                var ca = ha["confirmActions"] as JArray; if (ca != null) foreach (var e in ca) c.HaConfirmActions.Add((string)e);
                var sw = ha["switches"] as JArray; if (sw != null) foreach (var e in sw) c.HaSwitches.Add((string)e);
                var ls = ha["lightSwitches"] as JArray; if (ls != null) { c.HaLightSwitches = new System.Collections.Generic.List<string>(); foreach (var e in ls) c.HaLightSwitches.Add((string)e); }
            }
            var sec = j["security"] as JObject;
            if (sec != null)
            {
                c.AllowArm = (bool?)sec["allowArm"] ?? c.AllowArm; c.AllowDisarm = (bool?)sec["allowDisarm"] ?? c.AllowDisarm;
                c.AllowUnlock = (bool?)sec["allowUnlock"] ?? c.AllowUnlock; c.AllowOpenAccess = (bool?)sec["allowOpenAccess"] ?? c.AllowOpenAccess;
                var ao = sec["allowedOrigins"] as JArray; if (ao != null) foreach (var e in ao) if (e.Type == JTokenType.String) c.AllowedOrigins.Add((string)e);
                if (!string.IsNullOrWhiteSpace((string)sec["actionPinFile"])) c.ActionPinFile = (string)sec["actionPinFile"];
            }
            var adm = j["admin"] as JObject;
            if (adm != null)
            {
                c.AdminEnabled = (bool?)adm["enabled"] ?? c.AdminEnabled;
                c.SetupCompleted = (bool?)adm["setupCompleted"] ?? c.SetupCompleted;
            }
            var pan = j["panel"] as JObject;
            if (pan != null)
            {
                var st = pan["style"] != null && pan["style"].Type == JTokenType.String ? NormalizePanelStyle((string)pan["style"]) : null;
                if (st != null) c.PanelStyle = st;
                var th = pan["theme"] != null && pan["theme"].Type == JTokenType.String ? NormalizePanelTheme((string)pan["theme"]) : null;
                if (th != null) c.PanelTheme = th;
                var hm = pan["homeMode"] != null && pan["homeMode"].Type == JTokenType.String ? NormalizePanelHomeMode((string)pan["homeMode"]) : null;
                if (hm != null) c.PanelHomeMode = hm;
            }
            var cr = j["crestron"] as JObject; if (cr != null) { c.CrestronHost = (string)cr["host"] ?? c.CrestronHost; c.CrestronCredentialsFile = (string)cr["credentialsFile"] ?? c.CrestronCredentialsFile; }
            c.PlayersFile = (string)j["playersFile"] ?? c.PlayersFile; c.FloorplansDir = (string)j["floorplansDir"] ?? c.FloorplansDir; c.PlexTokenFile = (string)j["plexTokenFile"] ?? c.PlexTokenFile;
            return c;
        }

        /// <summary>First line of a secret file, trimmed; null when missing or empty. Never logged.</summary>
        public static string ReadSecret(string file)
        {
            try { return string.IsNullOrEmpty(file) || !File.Exists(file) ? null : (File.ReadAllText(file).Trim() is var s && s.Length > 0 ? s : null); }
            catch (Exception) { return null; }
        }
    }
}
