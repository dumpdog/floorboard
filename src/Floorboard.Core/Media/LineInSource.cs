using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>
    /// A line-in source: a Sonos Port / Connect / Five whose line-in carries something else (a turntable). It is declared in players.json with kind "sonosLineIn",
    /// is never a player and has no room media card, and is offered as a choosable source on every Sonos "ha" player (STATE-BUS v1.16).
    /// </summary>
    public sealed class LineInSource
    {
        public const string Kind = "sonosLineIn";
        /// <summary>The name Home Assistant gives the line-in in a Sonos entity's source_list.</summary>
        public const string LineInName = "Line-in";
        public const string StreamPrefix = "x-rincon-stream:";

        public string Id = "", Name = "", EntityId = "", Icon = "turntable";
        /// <summary>The Sonos RINCON uid of the device (the unique_id of its HA media_player), "" until known.</summary>
        public volatile string Rincon = "";

        public JObject ToJson() { return new JObject { ["id"] = Id, ["name"] = TextClean.Name(Name), ["kind"] = "lineIn", ["icon"] = Icon }; }
    }

    /// <summary>The configured line-in sources of one host: lookup, the RINCON uids read from the Home Assistant entity registry, and now-playing detection.</summary>
    public sealed class SourceCatalog
    {
        private readonly List<LineInSource> _list;
        private readonly object _gate = new object();
        private bool _resolved;
        public static readonly SourceCatalog Empty = new SourceCatalog(null);

        /// <summary>Raised when the RINCON uids were read (players re-evaluate what they play).</summary>
        public event Action Resolved;

        public SourceCatalog(IEnumerable<LineInSource> sources) { _list = sources == null ? new List<LineInSource>() : sources.ToList(); }

        public IReadOnlyList<LineInSource> All { get { return _list; } }
        public bool Any { get { return _list.Count > 0; } }
        public LineInSource Find(string id) { return _list.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)); }
        public string ToJsonText() { return new JArray(_list.Select(s => s.ToJson())).ToString(Newtonsoft.Json.Formatting.None); }
        public IEnumerable<string> EntityIds { get { return _list.Select(s => s.EntityId); } }

        /// <summary>Reads each source's RINCON uid (unique_id in the entity registry). Safe to call again; a source that could not be read is retried on the next call.</summary>
        public async Task ResolveAsync(IHaLink link, CancellationToken ct)
        {
            bool any = false;
            foreach (var s in _list)
            {
                if (s.Rincon != "") continue;
                try
                {
                    var r = await link.CallAsync(new JObject { ["type"] = "config/entity_registry/get", ["entity_id"] = s.EntityId }, ct).ConfigureAwait(false) as JObject;
                    var res = r == null ? null : (r["result"] as JObject ?? r);
                    string uid = res == null || res["unique_id"] == null ? "" : (string)res["unique_id"];
                    if (uid.StartsWith("RINCON_", StringComparison.OrdinalIgnoreCase)) { s.Rincon = uid; any = true; }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }
            }
            if (any) { var h = Resolved; if (h != null) h(); }
        }

        /// <summary>Starts <see cref="ResolveAsync"/> in the background when some uid is still missing.</summary>
        public void ResolveInBackground(IHaLink link)
        {
            if (!_list.Any(s => s.Rincon == "")) return;
            lock (_gate) { if (_resolved) return; _resolved = true; }
            Task.Run(async () => { try { await ResolveAsync(link, CancellationToken.None).ConfigureAwait(false); } catch (Exception) { } finally { lock (_gate) _resolved = false; } });
        }

        /// <summary>The source a speaker is playing, from its HA state, or null. Matches the stream uri of the Port's uid, the Port's own "Line-in" source and a speaker grouped to the Port that plays "Line-in".</summary>
        public LineInSource Detect(string entityId, JObject state)
        {
            if (_list.Count == 0 || state == null) return null;
            string hs = (string)state["state"] ?? "";
            if (hs != "playing" && hs != "paused" && hs != "buffering" && hs != "idle" && hs != "on") return null;
            var a = state["attributes"] as JObject ?? new JObject();
            string cid = a["media_content_id"] == null ? "" : (string)a["media_content_id"] ?? "";
            if (cid.StartsWith(LineInSource.StreamPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string uid = cid.Substring(LineInSource.StreamPrefix.Length);
                return _list.FirstOrDefault(s => s.Rincon != "" && string.Equals(s.Rincon, uid, StringComparison.OrdinalIgnoreCase));
            }
            string src = a["source"] == null ? "" : (string)a["source"] ?? "";
            if (!string.Equals(src, LineInSource.LineInName, StringComparison.OrdinalIgnoreCase)) return null;
            var own = _list.FirstOrDefault(s => string.Equals(s.EntityId, entityId, StringComparison.OrdinalIgnoreCase));
            if (own != null) return own;
            var members = a["group_members"] as JArray;
            string leader = members != null && members.Count > 0 ? (string)members[0] : "";
            return leader == "" ? null : _list.FirstOrDefault(s => string.Equals(s.EntityId, leader, StringComparison.OrdinalIgnoreCase));
        }
    }
}
