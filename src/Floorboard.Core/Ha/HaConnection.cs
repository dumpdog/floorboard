using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>One authenticated HA websocket session: command/response matching by id, events to a callback.</summary>
    internal sealed class HaConnection : IDisposable
    {
        private readonly IWebSocket _ws; private readonly TimeSpan _timeout;
        private int _next;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JToken>> _pending = new ConcurrentDictionary<int, TaskCompletionSource<JToken>>();
        public Action<JObject> OnEvent;
        private readonly ConcurrentDictionary<int, Action<JObject>> _subs = new ConcurrentDictionary<int, Action<JObject>>();

        private HaConnection(IWebSocket ws, TimeSpan timeout) { _ws = ws; _timeout = timeout; }

        public static async Task<HaConnection> OpenAsync(IWebSocket ws, string url, string token, TimeSpan timeout, CancellationToken ct)
        {
            var u = new Uri(url.TrimEnd('/'));
            bool tls = u.Scheme == "https" || u.Scheme == "wss";
            string path = (u.AbsolutePath == "/" ? "" : u.AbsolutePath) + "/api/websocket";
            var c = new HaConnection(ws, timeout);
            try
            {
                await ws.ConnectAsync(u.Host, u.Port, tls, true, path, ct).ConfigureAwait(false);
                var first = await ws.ReceiveAsync(ct).ConfigureAwait(false);
                if (first == null) throw new IOException("Home Assistant closed the connection");
                if (Type(first) != "auth_required") throw new IOException("unexpected first message from Home Assistant");
                await ws.SendAsync(new JObject { ["type"] = "auth", ["access_token"] = token }.ToString(Newtonsoft.Json.Formatting.None), ct).ConfigureAwait(false);
                var r = await ws.ReceiveAsync(ct).ConfigureAwait(false);
                if (r == null) throw new IOException("Home Assistant closed the connection during login");
                string t = Type(r);
                if (t == "auth_invalid") throw new FloorboardException("Home Assistant rejected the access token");
                if (t != "auth_ok") throw new IOException("unexpected login answer from Home Assistant");
                return c;
            }
            catch { c.Dispose(); throw; }
        }

        /// <summary>Timestamps stay strings (forecast times and last_updated must reach the panel and the ordering check unchanged).</summary>
        private static JObject ParseNoDates(string json)
        {
            using (var r = new Newtonsoft.Json.JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None }) return JObject.Load(r);
        }

        private static string Type(string json) { try { return (string)JObject.Parse(json)["type"]; } catch (Exception) { return ""; } }

        /// <summary>Reads until the socket closes. Never throws.</summary>
        public async Task ReadLoopAsync(CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    var s = await _ws.ReceiveAsync(ct).ConfigureAwait(false);
                    if (s == null) break;
                    JObject m; try { m = ParseNoDates(s); } catch (Exception) { continue; }
                    string type = (string)m["type"];
                    if (type == "result")
                    {
                        TaskCompletionSource<JToken> tcs; int id = m["id"] == null ? -1 : (int)m["id"];
                        if (!_pending.TryRemove(id, out tcs)) continue;
                        if (m["success"] != null && (bool)m["success"]) tcs.TrySetResult(m["result"] ?? JValue.CreateNull());
                        else tcs.TrySetException(new FloorboardException("Home Assistant: " + ((string)m.SelectToken("error.message") ?? "command failed")));
                    }
                    else if (type == "event")
                    {
                        Action<JObject> sub; if (m["id"] != null && _subs.TryGetValue((int)m["id"], out sub)) { try { sub(m); } catch (Exception) { } continue; }
                        var h = OnEvent; if (h != null) { try { h(m); } catch (Exception) { } }
                    }
                }
            }
            catch (Exception) { }
            finally { foreach (var kv in _pending) { TaskCompletionSource<JToken> t; if (_pending.TryRemove(kv.Key, out t)) t.TrySetException(new IOException("Home Assistant connection closed")); } }
        }

        /// <summary>Sends a subscribing command; its events (matched by id, registered before the send) go to <paramref name="onEvent"/>, not to <see cref="OnEvent"/>.</summary>
        public async Task SubscribeAsync(JObject cmd, Action<JObject> onEvent, CancellationToken ct)
        {
            int id = Interlocked.Increment(ref _next); _subs[id] = onEvent;
            try { await CallAsync(cmd, ct, id).ConfigureAwait(false); }
            catch { Action<JObject> x; _subs.TryRemove(id, out x); throw; }
        }

        public Task<JToken> CallAsync(JObject cmd, CancellationToken ct) { return CallAsync(cmd, ct, Interlocked.Increment(ref _next)); }

        private async Task<JToken> CallAsync(JObject cmd, CancellationToken ct, int id)
        {
            cmd["id"] = id;
            var tcs = new TaskCompletionSource<JToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            try { await _ws.SendAsync(cmd.ToString(Newtonsoft.Json.Formatting.None), ct).ConfigureAwait(false); }
            catch { TaskCompletionSource<JToken> x; _pending.TryRemove(id, out x); throw; }
            var done = await Task.WhenAny(tcs.Task, Task.Delay(_timeout, ct)).ConfigureAwait(false);
            if (done != tcs.Task) { TaskCompletionSource<JToken> x; _pending.TryRemove(id, out x); ct.ThrowIfCancellationRequested(); throw new FloorboardException("Home Assistant did not answer " + (string)cmd["type"]); }
            return await tcs.Task.ConfigureAwait(false);
        }

        public void Dispose() { try { _ws.Dispose(); } catch (Exception) { } }
    }
}
