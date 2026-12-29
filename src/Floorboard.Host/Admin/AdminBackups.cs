using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Media;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host.Admin
{
    public sealed class RestoreResult
    {
        public bool Ok; public int Status = 200; public string Error;
        /// <summary>True for floorplan.json and SVGs (<see cref="Rev"/> is then the new revision); false for config.json and players.json, which need a reload.</summary>
        public bool IsFloorplan; public long Rev;
        public static RestoreResult Fail(int status, string error) { return new RestoreResult { Status = status, Error = error }; }
    }

    /// <summary>
    /// The .bak files the host keeps when it saves, and restoring them. Works from a fixed allowlist: config.json and players.json in the data folder,
    /// floorplan.json and plan SVGs in the floor plan folder. Nothing else (secrets, admin.json, rev.txt) can be listed or restored.
    /// A restore is a swap: the backup becomes the live file and the live file becomes the backup, so restoring again undoes it.
    /// </summary>
    public static class AdminBackups
    {
        private const string ConfigId = "config.json", PlayersId = "players.json", PlanId = FloorplanStore.JsonName, SvgPrefix = "floorplans/";
        private const int MaxConfigBytes = 1024 * 1024;
        /// <summary>The SVG names <see cref="FloorplanStore.SaveSvg"/> accepts.</summary>
        private static readonly Regex SvgName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,47}\.svg\z", RegexOptions.Compiled);
        private static readonly object L = new object();

        /// <summary>The live file an id stands for, or null when the id is not on the allowlist.</summary>
        private static string LivePath(Config cfg, string floorplansDir, string id)
        {
            if (id == ConfigId) return Path.Combine(cfg.DataDir, ConfigId);
            if (id == PlayersId)
            {
                // A playersFile moved elsewhere is outside the folders this may touch.
                string path = Path.GetFullPath(Path.Combine(cfg.DataDir, PlayersId));
                return !string.IsNullOrEmpty(cfg.PlayersFile) && Path.GetFullPath(cfg.PlayersFile) == path ? path : null;
            }
            if (id == PlanId) return Path.Combine(floorplansDir, PlanId);
            string svg = SvgOf(id); return svg == null ? null : Path.Combine(floorplansDir, svg);
        }

        private static string SvgOf(string id)
        {
            if (id == null || !id.StartsWith(SvgPrefix, StringComparison.Ordinal)) return null;
            string name = id.Substring(SvgPrefix.Length);
            return SvgName.IsMatch(name) && name != FloorplanStore.JsonUrlName + ".svg" ? name : null;
        }

        /// <summary>The backups that exist: settings, speakers, floor plan, then the SVGs by name.</summary>
        public static JArray List(Config cfg) { return List(cfg, cfg.FloorplansDir); }

        /// <param name="floorplansDir">the folder the running store uses (a config change of floorplansDir only applies after a restart).</param>
        public static JArray List(Config cfg, string floorplansDir)
        {
            var ids = new List<string> { ConfigId, PlayersId, PlanId };
            try
            {
                ids.AddRange(Directory.GetFiles(floorplansDir, "*.svg.bak").Select(Path.GetFileName)
                    .Select(n => SvgPrefix + n.Substring(0, n.Length - 4)).OrderBy(x => x, StringComparer.Ordinal));
            }
            catch (Exception) { }
            var res = new JArray();
            foreach (var id in ids)
            {
                string live = LivePath(cfg, floorplansDir, id); if (live == null) continue;
                try
                {
                    var fi = new FileInfo(live + ".bak"); if (!fi.Exists) continue;
                    res.Add(new JObject { ["id"] = id, ["name"] = Path.GetFileName(live), ["size"] = fi.Length, ["modifiedUtc"] = fi.LastWriteTimeUtc.ToString("o") });
                }
                catch (Exception) { }
            }
            return res;
        }

        /// <summary>Validate a backup and swap it with the live file. On any failure the live file is untouched.</summary>
        public static RestoreResult Restore(Config cfg, FloorplanStore floorplans, string id)
        {
            string live = LivePath(cfg, floorplans.Dir, id);
            if (live == null) return RestoreResult.Fail(400, "unknown backup");
            string svg = SvgOf(id); bool plan = id == PlanId || svg != null;
            int max = svg != null ? FloorplanStore.MaxSvgBytes : id == PlanId ? FloorplanStore.MaxJsonBytes : id == PlayersId ? PlayersEditor.MaxBytes : MaxConfigBytes;
            lock (L)
            {
                byte[] data; string text;
                try
                {
                    var fi = new FileInfo(live + ".bak");
                    if (!fi.Exists) return RestoreResult.Fail(404, "there is no backup of " + id);
                    if (fi.Length > max) return RestoreResult.Fail(422, "the backup is larger than " + max / 1024 + " KB");
                    data = File.ReadAllBytes(fi.FullName);
                }
                catch (Exception ex) { return RestoreResult.Fail(500, "could not read the backup: " + Redactor.Apply(ex.Message)); }
                try { text = new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
                catch (ArgumentException) { return RestoreResult.Fail(422, "the backup is damaged and was not restored: not a text file"); }

                string err;
                try { err = svg != null ? SvgSanitizer.Sanitize(text).Error : id == PlanId ? FloorplanStore.ValidateJson(text) : id == PlayersId ? CheckPlayers(text) : CheckConfig(cfg.DataDir, text); }
                catch (Exception ex) { err = ex.Message; }
                if (err != null) return RestoreResult.Fail(422, "the backup is not valid and was not restored: " + Redactor.Apply(err));

                if (plan)
                {
                    var r = svg != null ? floorplans.SaveSvg(svg, text) : floorplans.Save(text);
                    return r.Ok ? new RestoreResult { Ok = true, IsFloorplan = true, Rev = r.Rev } : RestoreResult.Fail(500, r.Error);
                }
                try { SecureFile.WriteAtomic(live, data, true, false); return new RestoreResult { Ok = true }; }
                catch (Exception ex) { return RestoreResult.Fail(500, "could not write " + id + ": " + Redactor.Apply(ex.Message)); }
            }
        }

        private static string CheckPlayers(string text) { PlayersConfig.LoadFile(text, null, _ => null); return null; }

        /// <summary>The rules of a settings save, plus the types of the keys only a hand edit changes (Config.Load would throw on them).</summary>
        private static string CheckConfig(string dataDir, string text)
        {
            JObject j;
            try { j = JToken.Parse(text) as JObject; } catch (Newtonsoft.Json.JsonException) { return "config.json is not valid JSON"; }
            if (j == null) return "config.json must be a JSON object";
            ConfigEdit edit; var errs = ConfigEditor.Parse(j, out edit);
            if (errs.Count == 0) errs = ConfigEditor.CheckResult(Config.Defaults(dataDir), edit);
            var port = j["port"];
            if (port != null && (port.Type != JTokenType.Integer || (long)port < 1 || (long)port > 65535)) errs.Add("port must be a whole number from 1 to 65535");
            foreach (var p in new[] { "playersFile", "floorplansDir", "plexTokenFile", "ha.tokenFile", "crestron.credentialsFile", "security.actionPinFile" })
            {
                var v = At(j, p); if (v != null && v.Type != JTokenType.Null && v.Type != JTokenType.String) errs.Add(p + " must be a string");
            }
            var on = At(j, "admin.enabled");
            if (on != null && on.Type != JTokenType.Boolean) errs.Add("admin.enabled must be true or false");
            else if (on != null && !(bool)on) errs.Add("it turns this admin page off (admin.enabled is false), so the restore could not be undone here");
            return errs.Count == 0 ? null : string.Join("; ", errs);
        }

        private static JToken At(JObject o, string path)
        {
            int dot = path.IndexOf('.'); if (dot < 0) return o[path];
            var sec = o[path.Substring(0, dot)] as JObject; return sec == null ? null : sec[path.Substring(dot + 1)];
        }
    }
}
