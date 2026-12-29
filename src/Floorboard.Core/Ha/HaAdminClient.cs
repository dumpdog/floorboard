using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>One Home Assistant entity as the admin GUI lists it (state + entity registry + area through the device).</summary>
    public sealed class HaEntityInfo
    {
        public string EntityId = "", Name = "", Domain = "", Area = "", Platform = "", State = "";
        /// <summary>"config", "diagnostic" or "" (a normal entity).</summary>
        public string Category = "";
        public bool Disabled, Hidden;
    }

    /// <summary>One Home Assistant floor from config/floor_registry/list.</summary>
    public sealed class HaFloorInfo
    {
        public string FloorId = "", Name = "";
        public int? Level;
    }

    /// <summary>One Home Assistant area with its optional floor assignment from config/area_registry/list.</summary>
    public sealed class HaAreaInfo
    {
        public string AreaId = "", Name = "", FloorId = "";
    }

    /// <summary>Everything the admin GUI needs from one short-lived Home Assistant session.</summary>
    public sealed class HaSnapshot
    {
        public string Version = "", LocationName = "";
        public List<string> Areas = new List<string>();
        public List<HaFloorInfo> Floors = new List<HaFloorInfo>();
        public List<HaAreaInfo> AreaDetails = new List<HaAreaInfo>();
        public List<HaEntityInfo> Entities = new List<HaEntityInfo>();
        public int Count(string domain) { return Entities.Count(e => e.Domain == domain && !e.Disabled); }
    }

    /// <summary>Read-only one-off session for the admin GUI (test connection, entity lists). The token is only sent to Home Assistant, never returned or logged.</summary>
    public static class HaAdminClient
    {
        public static async Task<HaSnapshot> FetchAsync(HaOptions o, TimeSpan timeout)
        {
            using (var cts = new CancellationTokenSource(timeout))
            {
                var ws = o.SocketFactory != null ? o.SocketFactory() : new RawWebSocket();
                using (var conn = await HaConnection.OpenAsync(ws, o.Url, o.Token, o.CallTimeout, cts.Token).ConfigureAwait(false))
                using (cts.Token.Register(() => conn.Dispose()))
                {
                    var reader = conn.ReadLoopAsync(cts.Token);
                    var cfg = await conn.CallAsync(new JObject { ["type"] = "get_config" }, cts.Token).ConfigureAwait(false) as JObject ?? new JObject();
                    var states = await conn.CallAsync(new JObject { ["type"] = "get_states" }, cts.Token).ConfigureAwait(false) as JArray ?? new JArray();
                    var floors = await Optional(conn, "config/floor_registry/list", cts.Token);
                    var areas = await Optional(conn, "config/area_registry/list", cts.Token);
                    var devices = await Optional(conn, "config/device_registry/list", cts.Token);
                    var entities = await Optional(conn, "config/entity_registry/list", cts.Token);
                    conn.Dispose();
                    return Build(cfg, states, areas, devices, entities, floors);
                }
            }
        }

        private static async Task<JArray> Optional(HaConnection conn, string type, CancellationToken ct)
        {
            try { return await conn.CallAsync(new JObject { ["type"] = type }, ct).ConfigureAwait(false) as JArray ?? new JArray(); }
            catch (FloorboardException) { return new JArray(); }   // a missing registry only loses names and areas
        }

        /// <summary>Pure part of <see cref="FetchAsync"/> (also used by tests): merge the HA payloads into a snapshot.</summary>
        public static HaSnapshot Build(JObject config, JArray states, JArray areas, JArray devices, JArray entities)
        {
            return Build(config, states, areas, devices, entities, null);
        }

        /// <summary>Pure part of <see cref="FetchAsync"/> (also used by tests): merge the HA payloads (including floors) into a snapshot.</summary>
        public static HaSnapshot Build(JObject config, JArray states, JArray areas, JArray devices, JArray entities, JArray floors)
        {
            var snap = new HaSnapshot { Version = Str(config, "version"), LocationName = Str(config, "location_name") };
            foreach (var f in floors ?? new JArray())
            {
                var o = f as JObject; if (o == null) continue;
                string fid = Str(o, "floor_id"), fn = Str(o, "name");
                if (fid == "") continue;
                int? level = null;
                var lv = o["level"];
                if (lv != null && lv.Type == JTokenType.Integer) level = (int)lv;
                snap.Floors.Add(new HaFloorInfo { FloorId = fid, Name = fn == "" ? fid : fn, Level = level });
            }
            snap.Floors = snap.Floors.OrderByDescending(f => f.Level ?? 0).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

            var areaName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var a in areas ?? new JArray())
            {
                var o = a as JObject; if (o == null) continue;
                string id = Str(o, "area_id"), n = Str(o, "name"), fid = Str(o, "floor_id");
                if (id != "")
                {
                    areaName[id] = n;
                    snap.AreaDetails.Add(new HaAreaInfo { AreaId = id, Name = n, FloorId = fid });
                }
            }
            snap.AreaDetails = snap.AreaDetails.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            snap.Areas = areaName.Values.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            var deviceArea = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var d in devices ?? new JArray()) { var o = d as JObject; if (o == null) continue; string id = Str(o, "id"), a = Str(o, "area_id"); if (id != "" && a != "") deviceArea[id] = a; }
            var reg = new Dictionary<string, JObject>(StringComparer.Ordinal);
            foreach (var e in entities ?? new JArray()) { var o = e as JObject; var id = o == null ? "" : Str(o, "entity_id"); if (id != "") reg[id] = o; }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in states ?? new JArray())
            {
                var so = s as JObject; string id = so == null ? "" : Str(so, "entity_id"); if (id == "" || !seen.Add(id)) continue;
                JObject ro; reg.TryGetValue(id, out ro);
                snap.Entities.Add(Make(id, so, ro, areaName, deviceArea));
            }
            foreach (var kv in reg)   // registry-only entities (disabled ones have no state)
                if (!seen.Contains(kv.Key)) snap.Entities.Add(Make(kv.Key, null, kv.Value, areaName, deviceArea));
            snap.Entities = snap.Entities.OrderBy(e => e.EntityId, StringComparer.Ordinal).ToList();
            return snap;
        }

        private static HaEntityInfo Make(string id, JObject state, JObject reg, Dictionary<string, string> areaName, Dictionary<string, string> deviceArea)
        {
            string area = reg == null ? "" : Str(reg, "area_id");
            if (area == "" && reg != null) { string dev = Str(reg, "device_id"); if (dev != "") deviceArea.TryGetValue(dev, out area); area = area ?? ""; }
            string an; if (area != "" && areaName.TryGetValue(area, out an)) area = an; else area = "";
            int dot = id.IndexOf('.');
            return new HaEntityInfo
            {
                EntityId = id, Domain = dot > 0 ? id.Substring(0, dot) : "", Name = HaNames.Of(reg, state, id), Area = area,
                Platform = reg == null ? "" : Str(reg, "platform"), State = state == null ? "" : Str(state, "state"),
                Category = reg == null ? "" : Str(reg, "entity_category"),
                Disabled = reg != null && Str(reg, "disabled_by") != "", Hidden = reg != null && Str(reg, "hidden_by") != "",
            };
        }

        private static string Str(JObject o, string k) { var v = o == null ? null : o[k]; return v == null || v.Type == JTokenType.Null ? "" : (string)v; }
    }
}
