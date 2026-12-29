using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core
{
    /// <summary>JSON for the future panel state bus: {v:1,type:"snapshot",...} and {v:1,type:"delta",seq,changes:[{k,id,prop,value}]}.</summary>
    public static class Wire
    {
        /// <summary>Model property to wire property (STATE-BUS.md): media power is "on"/"off". Everything else goes out as the model names it
        /// (volumeControl is a model property, so it changes when either volume capability does).</summary>
        public static IEnumerable<KeyValuePair<string, object>> Map(string kind, string prop, object value)
        {
            if (kind == "media" && prop == "power") { yield return new KeyValuePair<string, object>("power", (value is bool && (bool)value) ? "on" : "off"); yield break; }
            yield return new KeyValuePair<string, object>(prop, value);
        }

        private static JObject Obj(Entity e)
        {
            var o = new JObject { ["id"] = e.Id };
            foreach (var kv in e.Props())
                foreach (var m in Map(e.Kind, kv.Key, kv.Value)) o[m.Key] = m.Value == null ? JValue.CreateNull() : JToken.FromObject(m.Value);
            return o;
        }

        /// <param name="players">Optional JSON array text for "players" (the media module); default empty.</param>
        public static string Snapshot(HomeModel m, string players = null, long? floorplanRev = null, JObject panelDefaults = null, JObject hostState = null, string sources = null)
        {
            var o = new JObject
            {
                ["v"] = 1, ["type"] = "snapshot", ["seq"] = m.Seq,
                ["rooms"] = new JArray(m.Rooms.Select(Obj)),
                ["lights"] = new JArray(m.Lights.Select(Obj)),
                ["fans"] = new JArray(m.Fans.Select(Obj)),
                ["locks"] = new JArray(m.Locks.Select(Obj)),
                ["covers"] = new JArray(m.Covers.Select(Obj)),
                ["switches"] = new JArray(m.Switches.Select(Obj)),
                ["scenes"] = new JArray(m.Scenes.Select(Obj)),
                ["media"] = new JArray(m.Media.Select(Obj)),
                ["thermostats"] = new JArray(m.Thermostats.Select(Obj)),
                ["cameras"] = new JArray(m.Cameras.Select(Obj)),
                ["alarms"] = new JArray(m.Alarms.Select(Obj)),
                ["sensors"] = new JArray(m.Sensors.Select(Obj)),
                ["weather"] = new JArray(m.Weather.Select(Obj)),
                ["players"] = string.IsNullOrEmpty(players) ? new JArray() : JArray.Parse(players),
                ["sources"] = string.IsNullOrEmpty(sources) ? new JArray() : JArray.Parse(sources),
            };
            if (floorplanRev.HasValue) o["floorplanRev"] = floorplanRev.Value;
            if (panelDefaults != null) o["panelDefaults"] = panelDefaults;
            if (hostState != null) o["hostState"] = hostState;
            return o.ToString(Formatting.None);
        }

        public static JObject HostStateObj(bool configured, bool adminEnabled, bool isSamplePlan, bool hasActionPin = false)
        {
            return new JObject { ["configured"] = configured, ["adminEnabled"] = adminEnabled, ["isSamplePlan"] = isSamplePlan, ["hasActionPin"] = hasActionPin };
        }

        public static string HostStateMsg(bool configured, bool adminEnabled, bool isSamplePlan, bool hasActionPin = false)
        {
            return new JObject { ["v"] = 1, ["type"] = "hostState", ["configured"] = configured, ["adminEnabled"] = adminEnabled, ["isSamplePlan"] = isSamplePlan, ["hasActionPin"] = hasActionPin }.ToString(Formatting.None);
        }

        public static string PanelDefaultsMsg(string style, string theme, string homeMode = null)
        {
            var o = new JObject { ["v"] = 1, ["type"] = "panelDefaults", ["style"] = style, ["theme"] = theme };
            if (homeMode != null) o["homeMode"] = homeMode;
            return o.ToString(Formatting.None);
        }

        public static string DeltaJson(long seq, IEnumerable<Delta> changes)
        {
            var o = new JObject
            {
                ["v"] = 1, ["type"] = "delta", ["seq"] = seq,
                ["changes"] = new JArray(changes.SelectMany(c => Map(c.Kind, c.Prop, c.Value).Select(x => new JObject { ["k"] = c.Kind, ["id"] = c.Id, ["prop"] = x.Key, ["value"] = x.Value == null ? JValue.CreateNull() : JToken.FromObject(x.Value) })))
            };
            return o.ToString(Formatting.None);
        }

        public static string Dump(string what, HomeModel m)
        {
            Newtonsoft.Json.Linq.JArray a;
            switch (what)
            {
                case "rooms": a = new JArray(m.Rooms.Select(Obj)); break;
                case "lights": a = new JArray(m.Lights.Select(Obj)); break;
                case "fans": a = new JArray(m.Fans.Select(Obj)); break;
                case "locks": a = new JArray(m.Locks.Select(Obj)); break;
                case "covers": a = new JArray(m.Covers.Select(Obj)); break;
                case "switches": a = new JArray(m.Switches.Select(Obj)); break;
                case "scenes": a = new JArray(m.Scenes.Select(Obj)); break;
                case "media": a = new JArray(m.Media.Select(Obj)); break;
                case "thermostats": a = new JArray(m.Thermostats.Select(Obj)); break;
                case "cameras": a = new JArray(m.Cameras.Select(Obj)); break;
                case "alarms": a = new JArray(m.Alarms.Select(Obj)); break;
                case "sensors": a = new JArray(m.Sensors.Select(Obj)); break;
                case "weather": a = new JArray(m.Weather.Select(Obj)); break;
                default: return null;
            }
            return a.ToString(Formatting.Indented);
        }
    }
}
