using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Floorplan
{
    public sealed class FloorplanResult
    {
        public bool Ok; public string Error; public long Rev;
        public static FloorplanResult Fail(string e) { return new FloorplanResult { Error = e }; }
    }

    public sealed class FloorplanFile { public string Path; public string ContentType; }

    /// <summary>
    /// Floor plans on the host: a folder (config floorplansDir) with floorplan.json and the SVG files, served at
    /// /api/floorplans/&lt;name&gt;. Saves are validated, written atomically (temp file, then replace) and keep the previous version as
    /// floorplan.json.bak. URLs have no file extension (see <see cref="ResolveUrl"/>). <see cref="Rev"/> counts saves (persisted in rev.txt) and is what panels compare to know when to reload.
    /// </summary>
    public sealed class FloorplanStore
    {
        public const string JsonName = "floorplan.json";
        public const int MaxJsonBytes = 256 * 1024;
        public const int MaxSvgBytes = 512 * 1024;
        public const int MaxFloors = 20, MaxRooms = 500, MaxDevices = 1000, MaxOpenings = 500;
        /// <summary>Range of floors[].level (0 = ground, negative = basement).</summary>
        public const int MinLevel = -9, MaxLevel = 99;
        /// <summary>Types of openings[] (doors and windows placed on a floor).</summary>
        public static readonly string[] OpeningTypes = { "door-exterior", "door-interior", "door-bifold", "door-garage", "window" };
        private static readonly Regex EntityId = new Regex(@"^[a-z_]+\.[A-Za-z0-9_]+$", RegexOptions.Compiled);
        private static readonly Regex CoverEntityId = new Regex(@"^cover\.[A-Za-z0-9_]+\z", RegexOptions.Compiled);
        private static readonly Regex LockEntityId = new Regex(@"^lock\.[A-Za-z0-9_]+\z", RegexOptions.Compiled);
        private static readonly string[] Kinds = { "light", "fan", "shade", "media", "thermostat", "lock", "scene" };
        /// <summary>Range of devices[].points (a strip light drawn as a line).</summary>
        public const int MinPoints = 2, MaxPoints = 32;
        private static readonly Regex Icon = new Regex(@"^[a-z0-9_-]{1,32}\z", RegexOptions.Compiled);
        /// <summary>A file name that may be served or written: no path separators, no leading dot, .json or .svg only.</summary>
        private static readonly Regex Name = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,47}\.(json|svg)$", RegexOptions.Compiled);

        private readonly string _dir; private readonly Action<string> _log; private readonly object _lock = new object();
        private long _rev; public long Saves, Rejected;

        public FloorplanStore(string dir, Action<string> log = null) { _dir = dir; _log = log ?? (s => { }); }

        public string Dir { get { return _dir; } }
        public long Rev { get { lock (_lock) return _rev; } }

        // ------------------------------------------------------------------ start up

        /// <summary>Create the folder, seed it from the shipped sample when floorplan.json is missing, load the rev. Never throws.</summary>
        public void Init()
        {
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(_dir);
                    if (!File.Exists(P(JsonName)))
                    {
                        int n = 0;
                        foreach (var kv in Sample()) { File.WriteAllBytes(P(kv.Key), kv.Value); n++; }
                        _rev = 1; WriteRev();
                        _log("INFO floorplans: seeded " + n + " sample file(s) into " + _dir);
                    }
                    else
                    {
                        long r;
                        try { _rev = long.TryParse(File.ReadAllText(P("rev.txt")).Trim(), out r) ? r : 1; } catch (Exception) { _rev = 1; }
                        if (_rev < 1) _rev = 1;
                    }
                }
                catch (Exception ex) { _log("ERR floorplans init: " + ex.Message); }
            }
        }

        /// <summary>The shipped sample (embedded in this assembly): file name -> bytes.</summary>
        public static Dictionary<string, byte[]> Sample()
        {
            var res = new Dictionary<string, byte[]>(); var asm = typeof(FloorplanStore).Assembly; const string p = "Floorboard.Core.Sample.";
            foreach (var n in asm.GetManifestResourceNames().Where(x => x.StartsWith(p, StringComparison.Ordinal)))
                using (var s = asm.GetManifestResourceStream(n)) using (var ms = new MemoryStream()) { s.CopyTo(ms); res[n.Substring(p.Length)] = ms.ToArray(); }
            return res;
        }

        // ------------------------------------------------------------------ serving

        /// <summary>A URL name: the panel requests floor plan files without an extension (/floorplans/&lt;name&gt;), see <see cref="ResolveUrl"/>.</summary>
        private static readonly Regex UrlName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,47}$", RegexOptions.Compiled);
        public const string JsonUrlName = "floorplan";

        /// <summary>Map the last URL segment (/api/floorplans/&lt;name&gt;, no dot) to a file: "floorplan" is floorplan.json, any other name is &lt;name&gt;.svg. Null for anything else.</summary>
        public FloorplanFile ResolveUrl(string urlName)
        {
            if (urlName == null || !UrlName.IsMatch(urlName)) return null;
            return Resolve(urlName == JsonUrlName ? JsonName : urlName + ".svg");
        }

        /// <summary>URL segment for a stored file name ("floorplan.json" -> "floorplan", "ground.svg" -> "ground").</summary>
        public static string UrlNameOf(string fileName) { return fileName == JsonName ? JsonUrlName : Path.GetFileNameWithoutExtension(fileName); }

        /// <summary>Map a requested file name to a file we may serve, or null (bad name, wrong extension, missing).</summary>
        public FloorplanFile Resolve(string name)
        {
            if (name == null || !Name.IsMatch(name)) return null;
            string path = P(name);
            try { if (!File.Exists(path)) return null; } catch (Exception) { return null; }
            return new FloorplanFile { Path = path, ContentType = name.EndsWith(".json", StringComparison.Ordinal) ? "application/json" : "image/svg+xml" };
        }

        public byte[] Read(string name) { var f = Resolve(name); if (f == null) return null; try { return File.ReadAllBytes(f.Path); } catch (Exception) { return null; } }

        public List<string> Files() { try { return Directory.GetFiles(_dir).Select(Path.GetFileName).Where(n => Name.IsMatch(n)).OrderBy(n => n).ToList(); } catch (Exception) { return new List<string>(); } }

        // ------------------------------------------------------------------ saving

        /// <summary>Validate floorplan.json text and replace the stored one (previous version kept as .bak). Bumps <see cref="Rev"/>.</summary>
        public FloorplanResult Save(string json)
        {
            string err = ValidateJson(json);
            if (err != null) { Rejected++; return FloorplanResult.Fail(err); }
            lock (_lock)
            {
                try
                {
                    WriteAtomic(JsonName, Encoding.UTF8.GetBytes(json), true);
                    _rev++; WriteRev(); Saves++;
                    _log("INFO floorplan.json saved (" + json.Length + " chars), rev " + _rev);
                    return new FloorplanResult { Ok = true, Rev = _rev };
                }
                catch (Exception ex) { Rejected++; _log("WARN floorplan save failed: " + ex.Message); return FloorplanResult.Fail("could not write floorplan.json: " + ex.Message); }
            }
        }

        /// <summary>Sanitise and store an SVG (name like "ground.svg"). Bumps <see cref="Rev"/> so panels reload it.</summary>
        public FloorplanResult SaveSvg(string name, string svg)
        {
            if (name == null || !Name.IsMatch(name) || !name.EndsWith(".svg", StringComparison.Ordinal) || name == JsonUrlName + ".svg") { Rejected++; return FloorplanResult.Fail("invalid svg name (letters, digits, - and _, ending in .svg)"); }
            if (svg == null || Encoding.UTF8.GetByteCount(svg) > MaxSvgBytes) { Rejected++; return FloorplanResult.Fail("svg is larger than " + MaxSvgBytes / 1024 + " KB"); }
            var s = SvgSanitizer.Sanitize(svg);
            if (!s.Ok) { Rejected++; return FloorplanResult.Fail(s.Error); }
            lock (_lock)
            {
                try
                {
                    WriteAtomic(name, Encoding.UTF8.GetBytes(s.Svg), true);
                    _rev++; WriteRev(); Saves++;
                    _log("INFO " + name + " saved (" + s.Svg.Length + " chars, " + s.Removed + " unsafe item(s) removed), rev " + _rev);
                    return new FloorplanResult { Ok = true, Rev = _rev };
                }
                catch (Exception ex) { Rejected++; _log("WARN svg save failed: " + ex.Message); return FloorplanResult.Fail("could not write " + name + ": " + ex.Message); }
            }
        }

        /// <summary>SVG file names ("ground.svg") that the current floorplan.json uses as a floor background.</summary>
        public HashSet<string> ReferencedSvgs()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                var o = JObject.Parse(Encoding.UTF8.GetString(Read(JsonName) ?? new byte[0]));
                foreach (var f in o["floors"] as JArray ?? new JArray()) { var svg = S(f["svg"]); if (svg != "") set.Add(svg.Substring(svg.LastIndexOf('/') + 1)); }
            }
            catch (Exception) { }
            return set;
        }

        /// <summary>Delete a stored SVG (not floorplan.json, and not one the current floorplan.json still references). Bumps <see cref="Rev"/>.</summary>
        public FloorplanResult DeleteSvg(string name)
        {
            if (name == null || !Name.IsMatch(name) || !name.EndsWith(".svg", StringComparison.Ordinal)) return FloorplanResult.Fail("invalid svg name");
            lock (_lock)
            {
                if (!File.Exists(P(name))) return FloorplanResult.Fail("no such file");
                if (ReferencedSvgs().Contains(name)) return FloorplanResult.Fail(name + " is used by a floor in floorplan.json: change the floor first");
                try { File.Delete(P(name)); _rev++; WriteRev(); Saves++; _log("INFO " + name + " deleted, rev " + _rev); return new FloorplanResult { Ok = true, Rev = _rev }; }
                catch (Exception ex) { return FloorplanResult.Fail("could not delete " + name + ": " + ex.Message); }
            }
        }

        // ------------------------------------------------------------------ validation

        /// <summary>Null when the document is acceptable, else a readable reason (schema basics only: shape, types, limits).</summary>
        public static string ValidateJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return "floorplan is empty";
            if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes) return "floorplan.json is larger than " + MaxJsonBytes / 1024 + " KB";
            JObject o;
            try { var t = JToken.Parse(json); o = t as JObject; if (o == null) return "floorplan.json must be a JSON object"; }
            catch (Exception) { return "floorplan.json is not valid JSON"; }
            if (o["version"] == null || o["version"].Type != JTokenType.Integer || (int)o["version"] != 1) return "version must be 1";
            var floors = o["floors"] as JArray;
            if (floors == null || floors.Count == 0) return "floors[] is missing or empty";
            if (floors.Count > MaxFloors) return "too many floors (limit " + MaxFloors + ")";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < floors.Count; i++)
            {
                var f = floors[i] as JObject; if (f == null) return "floors[" + i + "] must be an object";
                string id = S(f["id"]), svg = S(f["svg"]), vb = S(f["viewBox"]);
                if (id == "" || svg == "") return "floors[" + i + "] needs id and svg";
                if (!ids.Add(id)) return "floors[" + i + "].id '" + id + "' is used twice";
                string file = svg.Substring(svg.LastIndexOf('/') + 1);
                if (!(svg == file || svg == "floorplans/" + file) || !Name.IsMatch(file) || !file.EndsWith(".svg", StringComparison.Ordinal)) return "floors[" + i + "].svg must be a plain file name like floorplans/ground.svg";
                if (vb != "" && !Regex.IsMatch(vb, @"^\s*-?\d+(\.\d+)?([\s,]+-?\d+(\.\d+)?){3}\s*$")) return "floors[" + i + "].viewBox must be four numbers";
                var lv = f["level"];
                if (lv != null && lv.Type != JTokenType.Null && (lv.Type != JTokenType.Integer || (long)lv < MinLevel || (long)lv > MaxLevel)) return "floors[" + i + "].level must be a whole number from " + MinLevel + " to " + MaxLevel + " (0 = ground, negative = basement)";
                var sh = f["short"];
                if (sh != null && sh.Type != JTokenType.Null && (sh.Type != JTokenType.String || ((string)sh).Length < 1 || ((string)sh).Length > 3 || ((string)sh).Any(char.IsControl))) return "floors[" + i + "].short must be 1 to 3 characters";
            }
            var rooms = o["rooms"];
            if (rooms != null && rooms.Type != JTokenType.Null)
            {
                var ra = rooms as JArray; if (ra == null) return "rooms must be an array";
                if (ra.Count > MaxRooms) return "too many rooms (limit " + MaxRooms + ")";
                for (int i = 0; i < ra.Count; i++)
                {
                    var r = ra[i] as JObject; if (r == null) return "rooms[" + i + "] must be an object";
                    if (S(r["roomName"]) == "" && S(r["label"]) == "") return "rooms[" + i + "] needs roomName or label";
                    if (S(r["svgId"]) == "" && S(r["polygon"]) == "") return "rooms[" + i + "] needs svgId or polygon";
                    var fid = S(r["floorId"]); if (fid != "" && !ids.Contains(fid)) return "rooms[" + i + "].floorId '" + fid + "' is not a floor";
                }
            }
            var devs = o["devices"];
            if (devs != null && devs.Type != JTokenType.Null)
            {
                var da = devs as JArray; if (da == null) return "devices must be an array";
                if (da.Count > MaxDevices) return "too many devices (limit " + MaxDevices + ")";
                for (int i = 0; i < da.Count; i++)
                {
                    var d = da[i] as JObject; if (d == null) return "devices[" + i + "] must be an object";
                    if (!Kinds.Contains(S(d["kind"]))) return "devices[" + i + "].kind must be one of " + string.Join(", ", Kinds);
                    if (S(d["name"]) == "") return "devices[" + i + "] needs name";
                    if (!Num(d["x"]) || !Num(d["y"])) return "devices[" + i + "] needs numeric x and y";
                    var ic = d["icon"];
                    if (Set(ic) && (ic.Type != JTokenType.String || !Icon.IsMatch((string)ic))) return "devices[" + i + "].icon must be 1 to 32 of a-z, 0-9, _ or -";
                    if ((Set(d["x2"]) || Set(d["y2"])) && (!Num(d["x2"]) || !Num(d["y2"]))) return "devices[" + i + "] needs both x2 and y2 as numbers (or neither)";
                    var pts = d["points"];
                    if (Set(pts))
                    {
                        var pa = pts as JArray;
                        if (pa == null || pa.Count < MinPoints || pa.Count > MaxPoints) return "devices[" + i + "].points must be an array of " + MinPoints + " to " + MaxPoints + " points";
                        for (int k = 0; k < pa.Count; k++)
                        {
                            var pt = pa[k] as JArray;
                            if (pt == null || pt.Count != 2 || !Num(pt[0]) || !Num(pt[1])) return "devices[" + i + "].points[" + k + "] must be [x, y] numbers";
                        }
                    }
                    var lt = d["light"];
                    if (lt != null && lt.Type != JTokenType.Null && (lt.Type != JTokenType.String || ((string)lt).Length > 120 || ((string)lt).Any(char.IsControl))) return "devices[" + i + "].light must be a string of at most 120 characters";
                    var fid = S(d["floorId"]); if (fid != "" && !ids.Contains(fid)) return "devices[" + i + "].floorId '" + fid + "' is not a floor";
                }
            }
            var ops = o["openings"];
            if (ops != null && ops.Type != JTokenType.Null)
            {
                var oa = ops as JArray; if (oa == null) return "openings must be an array";
                if (oa.Count > MaxOpenings) return "too many openings (limit " + MaxOpenings + ")";
                var oids = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < oa.Count; i++)
                {
                    var p = oa[i] as JObject; string at = "openings[" + i + "]"; if (p == null) return at + " must be an object";
                    string id = S(p["id"]); if (id == "") return at + " needs an id";
                    if (id.Length > 64 || id.Any(char.IsControl)) return at + ".id must be 1 to 64 characters";
                    if (!oids.Add(id)) return at + ".id '" + id + "' is used twice";
                    if (!OpeningTypes.Contains(S(p["type"]))) return at + ".type must be one of " + string.Join(", ", OpeningTypes);
                    if (!Num(p["x"]) || !Num(p["y"])) return at + " needs numeric x and y";
                    if (p["angle"] != null && p["angle"].Type != JTokenType.Null && !Num(p["angle"])) return at + ".angle must be a number (degrees)";
                    if (!Num(p["length"]) || (double)p["length"] <= 0) return at + ".length must be a number greater than 0";
                    if ((double)p["length"] > 10000) return at + ".length is too large";
                    var fid = S(p["floorId"]); if (fid != "" && !ids.Contains(fid)) return at + ".floorId '" + fid + "' is not a floor";
                    foreach (var key in new[] { "sensor", "sensorEntity", "label", "cover", "coverEntity", "lock", "lockEntity" })
                    {
                        var v = p[key]; if (v == null || v.Type == JTokenType.Null) continue;
                        if (v.Type != JTokenType.String) return at + "." + key + " must be a string";
                        string sv = (string)v; if (sv.Length > (key.EndsWith("Entity", StringComparison.Ordinal) ? 255 : 120) || sv.Any(char.IsControl)) return at + "." + key + " is too long or has control characters";
                    }
                    string ent = S(p["sensorEntity"]); if (ent != "" && !EntityId.IsMatch(ent)) return at + ".sensorEntity must be an entity id like binary_sensor.front_door";
                    string cov = S(p["coverEntity"]); if (cov != "" && !CoverEntityId.IsMatch(cov)) return at + ".coverEntity must be a cover entity id like cover.garage_door";
                    string lok = S(p["lockEntity"]); if (lok != "" && !LockEntityId.IsMatch(lok)) return at + ".lockEntity must be a lock entity id like lock.front_door";
                    var fl = p["flip"]; if (fl != null && fl.Type != JTokenType.Null && fl.Type != JTokenType.Boolean) return at + ".flip must be true or false";
                }
            }
            return null;
        }

        private static string S(JToken t) { return t != null && t.Type == JTokenType.String ? (string)t : ""; }
        private static bool Set(JToken t) { return t != null && t.Type != JTokenType.Null; }
        private static bool Num(JToken t) { return t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) && !double.IsNaN((double)t) && !double.IsInfinity((double)t); }

        // ------------------------------------------------------------------ files

        private string P(string name) { return Path.Combine(_dir, name); }

        private void WriteRev() { try { File.WriteAllText(P("rev.txt"), _rev.ToString()); } catch (Exception) { } }

        /// <summary>Write to name.tmp, then swap it in. The old file stays as name.bak. A crash leaves either the old or the new file, never half of one.</summary>
        private void WriteAtomic(string name, byte[] data, bool keepBak)
        {
            string target = P(name), tmp = target + ".tmp", bak = target + ".bak";
            File.WriteAllBytes(tmp, data);
            if (!File.Exists(target)) { File.Move(tmp, target); return; }
            try { File.Replace(tmp, target, keepBak ? bak : null); }
            catch (Exception)
            {
                // copy the old file to .bak, then replace by delete + move (portable: File.Replace is not available on every file system)
                if (keepBak) File.Copy(target, bak, true);
                File.Delete(target); File.Move(tmp, target);
            }
        }
    }
}
