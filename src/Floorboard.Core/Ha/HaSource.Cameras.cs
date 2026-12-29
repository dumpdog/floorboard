using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Cameras: names that tell the streams of one camera apart, and the AI / motion detections of the camera's device (STATE-BUS v1.26).</summary>
    public sealed partial class HaSource
    {
        /// <summary>The detection types on the bus, in display order.</summary>
        private static readonly string[] DetectionTypes = { "person", "vehicle", "animal", "package", "motion" };
        private static readonly Regex StreamInName = new Regex(@"\b(high|medium|low|package)\s+(?:resolution\s+)?(?:channel|camera)\)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex StreamInId = new Regex(@"_(high|medium|low|package)(?:_resolution)?(?:_channel|_camera)?(?:_\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private Entity BuildCamera(int id, string eid, JObject st, string state, bool unavailable)
        {
            return new Camera
            {
                Id = id, Name = CameraDisplayName(eid, st), RoomId = RoomOf(eid), Online = !unavailable,
                State = state == "recording" || state == "streaming" ? state : unavailable ? "unavailable" : "idle",
                Stream = ((int)(Dbl(Attr(st, "supported_features")) ?? 0) & CameraStream) != 0, Detections = DetectionsOf(eid),
            };
        }

        // ---- names ----

        private string RawName(string eid, JObject st) { JObject reg; _entReg.TryGetValue(eid, out reg); return HaNames.Of(reg, st, eid); }

        /// <summary>The camera's name without its stream channel. When another shown camera of the same device or room has that name too, a qualifier follows: "Yard Cam (High)".</summary>
        private string CameraDisplayName(string eid, JObject st)
        {
            string name = CameraName(RawName(eid, st)), dev = DeviceOf(eid); int room = RoomOf(eid);
            var same = _states.Where(kv => kv.Key != eid && Domain(kv.Key) == "camera" && KindOf(kv.Key, kv.Value) != null
                    && ((dev != "" && DeviceOf(kv.Key) == dev) || RoomOf(kv.Key) == room)
                    && string.Equals(CameraName(RawName(kv.Key, kv.Value)), name, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key).ToList();
            if (same.Count == 0) return name;
            string q = StreamOf(eid);
            if (q == "" || same.Any(x => StreamOf(x) == q)) q = DifferingSuffix(eid, same);
            return q == "" ? name : name + " (" + q + ")";
        }

        /// <summary>High, Medium, Low or Package from the raw name, else from the entity id; "" when neither says.</summary>
        private string StreamOf(string eid)
        {
            var m = StreamInName.Match(RawName(eid, _states[eid]));
            if (!m.Success) m = StreamInId.Match(eid);
            return m.Success ? Title(m.Groups[1].Value) : "";
        }

        /// <summary>The words of the entity id after the part it shares with all the others ("" for the one that has nothing more).</summary>
        private static string DifferingSuffix(string eid, List<string> others)
        {
            Func<string, string[]> words = e => e.Substring(e.IndexOf('.') + 1).Split('_');
            var mine = words(eid); var rest = others.Select(words).ToList(); int n = 0;
            while (n < mine.Length && rest.All(w => n < w.Length && w[n] == mine[n])) n++;
            return Title(string.Join(" ", mine.Skip(n)));
        }

        private static string Title(string s) { return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Trim().ToLowerInvariant()); }

        /// <summary>A camera came, went or changed its name: the qualifiers of the others may differ now. Caller holds the lock.</summary>
        private void RefreshCameraNames(string changedEid)
        {
            foreach (var kv in _states.Where(x => x.Key != changedEid && Domain(x.Key) == "camera").ToList())
            {
                var c = Build(kv.Key, kv.Value); if (c != null && _model.Cameras.Any(x => x.Id == c.Id)) _model.Upsert(c);
            }
        }

        // ---- detections ----

        /// <summary>One entry per type, in the order of <see cref="DetectionTypes"/>. Several sensors of one type (two lenses) count as one: on when any is on.</summary>
        private List<CameraDetection> DetectionsOf(string cameraEid)
        {
            var res = new List<CameraDetection>(); string dev = DeviceOf(cameraEid); if (dev == "") return res;
            var found = new Dictionary<string, CameraDetection>(StringComparer.Ordinal);
            foreach (var kv in _states)
            {
                if (Domain(kv.Key) != "binary_sensor" || DeviceOf(kv.Key) != dev) continue;
                string type = DetectionTypeOf(kv.Key, kv.Value); if (type == null) continue;
                string state = Str(kv.Value["state"]); bool on = state == "on";
                long changed = on || state == "off" ? ChangedMs(kv.Value) : 0;   // when a sensor went offline is not when it saw something
                CameraDetection d;
                if (!found.TryGetValue(type, out d)) found[type] = new CameraDetection { Type = type, On = on, Changed = changed };
                else if (on == d.On) d.Changed = Math.Max(d.Changed, changed);
                else if (on) { d.On = true; d.Changed = changed; }
            }
            foreach (var t in DetectionTypes) { CameraDetection d; if (found.TryGetValue(t, out d)) res.Add(d); }
            return res;
        }

        /// <summary>person, vehicle, animal, package or motion, or null for any other sensor and for hidden, disabled, excluded, config and diagnostic ones.</summary>
        private string DetectionTypeOf(string eid, JObject st)
        {
            JObject reg; if (!_entReg.TryGetValue(eid, out reg)) return null;
            if (Str(reg["disabled_by"]) != "" || Str(reg["hidden_by"]) != "" || Str(reg["entity_category"]) != "" || _exc.Any(r => r.IsMatch(eid))) return null;
            string key = Str(reg["translation_key"]).ToLowerInvariant();
            string type = DetectionTypes.FirstOrDefault(t => key.Contains(t)); if (type != null) return type;
            if (SensorClassOf(eid, st) == "motion") return "motion";
            return DetectionTypes.FirstOrDefault(t => eid.EndsWith("_" + t, StringComparison.OrdinalIgnoreCase) || eid.EndsWith("_" + t + "_detected", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A binary sensor changed or vanished: the cameras on its device show its state. Caller holds the lock.</summary>
        private void RefreshCamerasOfDevice(string sensorEid)
        {
            string dev = DeviceOf(sensorEid); if (dev == "") return;
            JObject st; if (_states.TryGetValue(sensorEid, out st) && DetectionTypeOf(sensorEid, st) == null) return;
            foreach (var c in _states.Keys.Where(k => Domain(k) == "camera" && DeviceOf(k) == dev).ToList()) Refresh(c);
        }
    }
}
