using System;
using Floorboard.Core;
using Floorboard.Core.Climate;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    public sealed class V2Event
    {
        public string EventType = "";
        /// <summary>Device id -> property dump from PropertyValues.</summary>
        public Dictionary<int, JObject> Devices = new Dictionary<int, JObject>();
    }

    public static class Parsers
    {
        public const double Raw = 65535.0;

        public static double Norm(double raw) { return Math.Round(Math.Max(0, Math.Min(Raw, raw)) / Raw, 2); }
        public static int ToRaw(double level01) { return (int)Math.Round(Math.Max(0, Math.Min(1, level01)) * Raw, MidpointRounding.AwayFromZero); }

        public static double Num(JToken t, double dflt = 0)
        {
            if (t == null) return dflt;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t;
            double d; if (t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return dflt;
        }
        public static int Int(JToken t, int dflt = 0) { return (int)Math.Round(Num(t, dflt)); }
        public static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? "" : TextClean.Name((string)t); }

        private static JArray Arr(string json, string name)
        {
            var o = JObject.Parse(json);
            return o[name] as JArray ?? new JArray();
        }

        public static List<Room> Rooms(string json)
        {
            return Arr(json, "rooms").Select(r => new Room { Id = Int(r["id"]), Name = Str(r["name"]) }).ToList();
        }

        public static List<Light> Lights(string json)
        {
            return Arr(json, "lights").Select(r =>
            {
                double lv = Norm(Num(r["level"]));
                return new Light { Id = Int(r["id"]), Name = Str(r["name"]), RoomId = Int(r["roomId"]), Level = lv, On = lv > 0 || Num(r["level"]) > 0, Online = !string.Equals(Str(r["connectionStatus"]), "offline", StringComparison.OrdinalIgnoreCase) };
            }).ToList();
        }

        public static List<Scene> Scenes(string json)
        {
            return Arr(json, "scenes").Select(r => new Scene { Id = Int(r["id"]), Name = Str(r["name"]), Type = Str(r["type"]), RoomId = Int(r["roomId"]), Active = r["status"] != null && r["status"].Type == JTokenType.Boolean && (bool)r["status"] }).ToList();
        }

        public static List<MediaRoom> MediaRooms(string json)
        {
            return Arr(json, "mediaRooms").Select(r =>
            {
                Func<string, bool> can = n => ((r[n] as JArray) ?? new JArray()).Any(x => { var s = Str(x); return s != "" && !string.Equals(s, "none", StringComparison.OrdinalIgnoreCase); });
                return new MediaRoom
                {
                    Id = Int(r["id"]), RoomId = Int(r["roomId"]), Name = Str(r["name"]),
                    Power = string.Equals(Str(r["currentPowerState"]), "on", StringComparison.OrdinalIgnoreCase),
                    SourceId = Int(r["currentSourceId"]), Volume = Norm(Num(r["currentVolumeLevel"])),
                    Muted = string.Equals(Str(r["currentMuteState"]), "muted", StringComparison.OrdinalIgnoreCase),
                    CanVolume = can("availableVolumeControls"), CanMute = can("availableMuteControls"),
                    Sources = ((r["availableSources"] as JArray) ?? new JArray()).Select(s => new Source { Id = Int(s["id"]), Name = Str(s["sourceName"]) }).ToList()
                };
            }).ToList();
        }

        /// <summary>Parse one websocket message; null if it is not an event. Events are full property dumps per device.</summary>
        public static V2Event Event(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            JObject o; try { o = JObject.Parse(text); } catch (Exception) { return null; }
            var t = o["EventType"]; if (t == null) return null;
            var ev = new V2Event { EventType = Str(t) };
            var pv = o["PropertyValues"] as JObject;
            if (pv != null)
                foreach (var p in pv.Properties())
                {
                    int id; if (int.TryParse(p.Name, out id) && p.Value is JObject) ev.Devices[id] = (JObject)p.Value;
                }
            return ev;
        }

        /// <summary>The light as it would be after these device properties, or null if they say nothing about level or on/off.</summary>
        public static Light ApplyV2(Light cur, JObject props)
        {
            JToken lvl = props["lightDimmer:level"], on = props["light:isOn"];
            bool hasOn = on != null && on.Type == JTokenType.Boolean;
            bool hasLvl = lvl != null && (lvl.Type == JTokenType.Float || lvl.Type == JTokenType.Integer || lvl.Type == JTokenType.String);
            if (!hasOn && !hasLvl) return null;
            var n = cur.Clone();
            if (hasLvl) { n.Level = Math.Round(Math.Max(0, Math.Min(1, Num(lvl))), 2); n.On = hasOn ? (bool)on : n.Level > 0; }
            else { n.On = (bool)on; if (n.On && n.Level <= 0) n.Level = 1; }
            if (!n.On) n.Level = 0;
            return n;
        }
    }
}
