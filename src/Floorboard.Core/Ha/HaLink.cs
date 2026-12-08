using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Media;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>
    /// The one Home Assistant session shared by every "ha" media player: commands, state_changed pushes for the watched entities, and authenticated
    /// fetches (art). The token never leaves this object. A second socket next to the one of <see cref="HaSource"/> is deliberate: the players
    /// are independent of which home source the host runs.
    /// </summary>
    public interface IHaLink
    {
        bool IsUp { get; }
        void Start();
        void Stop();
        /// <summary>Raised after every (re)connect, once the states of watched entities have been delivered.</summary>
        event Action Connected;
        /// <summary>Raised when the session is lost.</summary>
        event Action Disconnected;
        /// <summary>Calls onState with the current state object ({entity_id, state, attributes...}) now when known and on every change; null when the entity does not exist. Dispose to stop.</summary>
        IDisposable Watch(string entityId, Action<JObject> onState);
        /// <summary>One websocket command (browse_media, call_service...). Throws <see cref="FloorboardException"/> when HA refuses or is not connected.</summary>
        Task<JToken> CallAsync(JObject cmd, CancellationToken ct);
        /// <summary>GET a Home Assistant relative path (the bearer token is added) or an absolute http(s) URL (no token unless it points at HA itself).</summary>
        Task<MediaHttpResult> FetchAsync(string urlOrPath, int timeoutMs, CancellationToken ct);
    }

    public sealed class HaLink : IHaLink
    {
        private readonly HaOptions _o; private readonly IMediaHttp _http;
        private readonly object _gate = new object();
        private readonly Dictionary<string, List<Action<JObject>>> _watch = new Dictionary<string, List<Action<JObject>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, JObject> _cache = new Dictionary<string, JObject>(StringComparer.Ordinal);   // media_player.* states
        private volatile HaConnection _conn; private volatile bool _up;
        private CancellationTokenSource _cts; private Task _run;
        public string LastError = "";

        public event Action Connected;
        public event Action Disconnected;

        public HaLink(HaOptions options, IMediaHttp http = null) { _o = options; _http = http ?? new MediaHttp(); }

        public bool IsUp { get { return _up; } }
        private void Log(string s) { var l = _o.Log; if (l != null) { try { l(s.Replace(_o.Token ?? "\u0001", "<token>")); } catch (Exception) { } } }

        public void Start()
        {
            lock (_gate) { if (_run != null) return; _cts = new CancellationTokenSource(); var ct = _cts.Token; _run = Task.Run(() => RunAsync(ct)); }
        }

        public void Stop()
        {
            Task r; CancellationTokenSource c;
            lock (_gate) { r = _run; c = _cts; _run = null; _cts = null; }
            if (c == null) return;
            c.Cancel(); var conn = _conn; if (conn != null) conn.Dispose();
            try { if (r != null) r.Wait(3000); } catch (Exception) { }
            c.Dispose();
        }

        public IDisposable Watch(string entityId, Action<JObject> onState)
        {
            JObject now = null; bool up;
            lock (_gate)
            {
                List<Action<JObject>> l; if (!_watch.TryGetValue(entityId, out l)) _watch[entityId] = l = new List<Action<JObject>>();
                l.Add(onState); up = _up; if (up) _cache.TryGetValue(entityId, out now);
            }
            if (up) { try { onState(now); } catch (Exception) { } }
            return new Unwatch(() => { lock (_gate) { List<Action<JObject>> l; if (_watch.TryGetValue(entityId, out l)) l.Remove(onState); } });
        }

        private sealed class Unwatch : IDisposable { private Action _a; public Unwatch(Action a) { _a = a; } public void Dispose() { var a = Interlocked.Exchange(ref _a, null); if (a != null) a(); } }

        public async Task<JToken> CallAsync(JObject cmd, CancellationToken ct)
        {
            var c = _conn; if (c == null || !_up) throw new FloorboardException("Home Assistant is not connected");
            return await c.CallAsync(cmd, ct).ConfigureAwait(false);
        }

        public Task<MediaHttpResult> FetchAsync(string urlOrPath, int timeoutMs, CancellationToken ct)
        {
            var baseUrl = _o.Url.TrimEnd('/'); string url; bool auth;
            if (urlOrPath.StartsWith("/") && !urlOrPath.StartsWith("//")) { url = baseUrl + urlOrPath; auth = true; }
            else
            {
                Uri u; if (!Uri.TryCreate(urlOrPath, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) return Task.FromResult(new MediaHttpResult { Error = "unsupported url" });
                url = urlOrPath; Uri b; auth = Uri.TryCreate(baseUrl, UriKind.Absolute, out b) && string.Equals(b.Host, u.Host, StringComparison.OrdinalIgnoreCase) && b.Port == u.Port;
            }
            var h = auth ? new Dictionary<string, string> { { "Authorization", "Bearer " + _o.Token } } : null;
            return _http.SendAsync("GET", url, h, timeoutMs, true, ct);
        }

        // ------------------------------------------------------------------ session
        private async Task RunAsync(CancellationToken ct)
        {
            var backoff = _o.ReconnectMin;
            while (!ct.IsCancellationRequested)
            {
                bool reached = false;
                try
                {
                    var ws = _o.SocketFactory != null ? _o.SocketFactory() : new RawWebSocket();
                    using (var conn = await HaConnection.OpenAsync(ws, _o.Url, _o.Token, _o.CallTimeout, ct).ConfigureAwait(false))
                    using (ct.Register(() => conn.Dispose()))
                    {
                        conn.OnEvent = OnEvent; var reader = conn.ReadLoopAsync(ct);
                        await conn.CallAsync(new JObject { ["type"] = "subscribe_events", ["event_type"] = "state_changed" }, ct).ConfigureAwait(false);
                        var states = await conn.CallAsync(new JObject { ["type"] = "get_states" }, ct).ConfigureAwait(false) as JArray ?? new JArray();
                        _conn = conn;
                        Load(states);
                        reached = true; LastError = "";
                        Log("INFO ha media link connected");
                        var cn = Connected; if (cn != null) { try { cn(); } catch (Exception) { } }
                        await reader.ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { LastError = ex.Message; Log("WARN ha media link: " + ex.Message); }
                finally
                {
                    bool was = _up; _up = false; _conn = null;
                    if (was) { Log("WARN ha media link disconnected"); var d = Disconnected; if (d != null) { try { d(); } catch (Exception) { } } }
                }
                if (ct.IsCancellationRequested) break;
                var wait = reached ? _o.ReconnectMin : backoff;
                backoff = reached ? _o.ReconnectMin : TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, _o.ReconnectMax.Ticks));
                try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }

        private void Load(JArray states)
        {
            var calls = new List<KeyValuePair<Action<JObject>, JObject>>();
            lock (_gate)
            {
                _cache.Clear();
                foreach (var s in states) { var o = s as JObject; var id = o == null ? null : (string)o["entity_id"]; if (id != null && id.StartsWith("media_player.")) _cache[id] = o; }
                _up = true;
                foreach (var kv in _watch) { JObject st; _cache.TryGetValue(kv.Key, out st); foreach (var a in kv.Value) calls.Add(new KeyValuePair<Action<JObject>, JObject>(a, st)); }
            }
            foreach (var c in calls) { try { c.Key(c.Value); } catch (Exception) { } }
        }

        private void OnEvent(JObject m)
        {
            var ev = m["event"] as JObject; if (ev == null || (string)ev["event_type"] != "state_changed") return;
            var data = ev["data"] as JObject; if (data == null) return;
            string id = (string)data["entity_id"]; if (id == null || !id.StartsWith("media_player.")) return;
            var ns = data["new_state"] as JObject;
            List<Action<JObject>> list;
            lock (_gate)
            {
                if (ns == null) _cache.Remove(id); else _cache[id] = ns;
                if (!_watch.TryGetValue(id, out list)) return;
                list = list.ToList();
            }
            foreach (var a in list) { try { a(ns); } catch (Exception) { } }
        }

        // ------------------------------------------------------------------ discovery (haAutoPlayers)
        /// <summary>One short-lived session: every media_player with its registry platform and state. Throws when HA cannot be reached within the timeout.</summary>
        public static async Task<List<HaMediaPlayerInfo>> DiscoverAsync(HaOptions o, TimeSpan timeout)
        {
            using (var cts = new CancellationTokenSource(timeout))
            {
                var ws = o.SocketFactory != null ? o.SocketFactory() : new RawWebSocket();
                using (var conn = await HaConnection.OpenAsync(ws, o.Url, o.Token, o.CallTimeout, cts.Token).ConfigureAwait(false))
                using (cts.Token.Register(() => conn.Dispose()))
                {
                    var reader = conn.ReadLoopAsync(cts.Token);
                    var states = await conn.CallAsync(new JObject { ["type"] = "get_states" }, cts.Token).ConfigureAwait(false) as JArray ?? new JArray();
                    var reg = await conn.CallAsync(new JObject { ["type"] = "config/entity_registry/list" }, cts.Token).ConfigureAwait(false) as JArray ?? new JArray();
                    var regById = new Dictionary<string, JObject>(StringComparer.Ordinal);
                    foreach (var r in reg) { var ro = r as JObject; var id = ro == null ? null : (string)ro["entity_id"]; if (id != null) regById[id] = ro; }
                    var res = new List<HaMediaPlayerInfo>();
                    foreach (var s in states)
                    {
                        var so = s as JObject; var id = so == null ? null : (string)so["entity_id"]; if (id == null || !id.StartsWith("media_player.")) continue;
                        JObject ro; regById.TryGetValue(id, out ro);
                        res.Add(new HaMediaPlayerInfo { EntityId = id, State = (string)so["state"] ?? "", Name = HaNames.Of(ro, so, ""), Platform = ro == null ? "" : (string)ro["platform"] ?? "", Disabled = ro != null && (!string.IsNullOrEmpty((string)ro["disabled_by"]) || !string.IsNullOrEmpty((string)ro["hidden_by"])) });
                    }
                    conn.Dispose();
                    return res;
                }
            }
        }
    }

    /// <summary>Display names of HA entities: the registry <c>name</c> override alone when set (HA's friendly_name then is "&lt;device name&gt; &lt;name&gt;"), else friendly_name.</summary>
    public static class HaNames
    {
        public static string Of(JObject registry, JObject state, string fallback)
        {
            string n = registry == null || registry["name"] == null || registry["name"].Type == JTokenType.Null ? "" : (string)registry["name"];
            if (!string.IsNullOrWhiteSpace(n)) return n.Trim();
            var attrs = state == null ? null : state["attributes"] as JObject;
            string f = attrs == null || attrs["friendly_name"] == null || attrs["friendly_name"].Type == JTokenType.Null ? "" : (string)attrs["friendly_name"];
            return f != "" ? f : fallback;
        }
    }
}
