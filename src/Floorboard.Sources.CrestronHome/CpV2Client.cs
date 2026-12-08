using System;
using Floorboard.Core;
using Floorboard.Core.Climate;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    public sealed class CpV2Options
    {
        public string Host = "";
        public int HttpPort = 443;           // replaced by the HttpPort the websocket login returns
        public int WebSocketPort = 49000;
        public string UserName = "", Password = "";
        public Action<string> Log;           // never receives credentials or tokens
    }

    /// <summary>
    /// Configure Pro v2 API client (port of the Crestron Home Utility's CpClient): websocket login on 49000 returns WebApiToken, RestV2Token and
    /// HttpPort; GET v2/login with the token gives the AuthKey (a JWT, refreshed 2 minutes before it expires); commands are
    /// POST v2/Devices/{id}/Command. The same websocket pushes events. <see cref="RunAsync"/> keeps it all connected (backoff 5 s to 60 s).
    /// Tokens are held in memory only and never logged.
    /// </summary>
    public sealed class CpV2Client : IV2, IDisposable
    {
        public const string HeaderAuthToken = "Crestron-RestAPI-AuthToken";
        public const string HeaderAuthKey = "Crestron-RestAPI-AuthKey";

        private readonly CpV2Options _o;
        private readonly IHttp _http;
        private readonly Func<IWebSocket> _wsFactory;
        private IWebSocket _ws;
        private volatile string _webApiToken, _authKey;
        private DateTime? _authKeyExpires;
        private DateTime? _lastRefresh;
        private readonly SemaphoreSlim _loginLock = new SemaphoreSlim(1, 1);
        private volatile bool _up;
        private long _lastEventTicks;
        private volatile string _lastError = "";
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public event Action<V2Event> EventReceived;
        public event Action<bool> StateChanged;
        public Func<DateTime> Now = () => DateTime.UtcNow;
        public TimeSpan MinBackoff = TimeSpan.FromSeconds(5), MaxBackoff = TimeSpan.FromSeconds(60);

        public CpV2Client(CpV2Options o, IHttp http, Func<IWebSocket> wsFactory = null)
        {
            _o = o; _http = http; _wsFactory = wsFactory ?? (() => new RawWebSocket());
        }

        public bool IsUp { get { return _up; } }
        public string LastError { get { return _lastError; } }
        public DateTime? LastEventUtc { get { long t = Interlocked.Read(ref _lastEventTicks); return t == 0 ? (DateTime?)null : new DateTime(t, DateTimeKind.Utc); } }
        /// <summary>The Crestron Home REST Web API token from the last v2 login. Kept in memory for <see cref="RestClient"/>; never print it.</summary>
        public string WebApiToken { get { return _webApiToken; } }
        public int HttpPort { get { return _o.HttpPort; } }

        private void Log(string s) { try { if (_o.Log != null) _o.Log(s); } catch (Exception) { } }
        private string Base { get { return "https://" + _o.Host + ":" + _o.HttpPort + "/cws/api/"; } }

        private void SetUp(bool up)
        {
            if (_up == up) return;
            _up = up;
            var h = StateChanged; if (h != null) { try { h(up); } catch (Exception) { } }
        }

        // ------------------------------------------------------------------ supervisor

        /// <summary>Connect and stay connected until cancelled. Reconnects with exponential backoff (5 s doubling to 60 s).</summary>
        public async Task RunAsync(CancellationToken ct)
        {
            var backoff = MinBackoff;
            while (!ct.IsCancellationRequested)
            {
                DateTime started = Now();
                try
                {
                    await ConnectAsync(ct).ConfigureAwait(false);
                    SetUp(true); _lastError = "";
                    Log("v2 connected");
                    await ReceiveLoopAsync(_ws, ct).ConfigureAwait(false);
                    Log("v2 event channel closed");
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { _lastError = ex.Message; Log("v2 error: " + ex.Message); }
                SetUp(false); _authKey = null;
                CloseSocket();
                if (Now() - started > TimeSpan.FromSeconds(30)) backoff = MinBackoff;
                try { await Task.Delay(backoff, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                backoff = TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, backoff.Ticks * 2));
            }
            SetUp(false); CloseSocket();
        }

        private void CloseSocket() { var w = _ws; _ws = null; try { if (w != null) w.Close(); } catch (Exception) { } }

        // ------------------------------------------------------------------ login

        public async Task ConnectAsync(CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(_o.UserName) || string.IsNullOrWhiteSpace(_o.Password)) throw new FloorboardException("Crestron Home setup user name and password are required.");
            var ws = _wsFactory(); _ws = ws;
            await ws.ConnectAsync(_o.Host, _o.WebSocketPort, true, true, "/", ct).ConfigureAwait(false);
            var req = new JObject { ["UserName"] = _o.UserName, ["Password"] = _o.Password, ["Token"] = null, ["MessageType"] = null };
            await ws.SendAsync(req.ToString(Formatting.None), ct).ConfigureAwait(false);
            string first = await ws.ReceiveAsync(ct).ConfigureAwait(false);
            if (first == null) throw new FloorboardException("The processor closed the connection during login.");
            JObject r; try { r = JObject.Parse(first); } catch (Exception) { throw new FloorboardException("Unexpected login answer from the processor."); }
            if (!(r["Authenticated"] != null && r["Authenticated"].Type == JTokenType.Boolean && (bool)r["Authenticated"])) throw new FloorboardException("Crestron Home refused the user name or password.");
            if (!(r["AuthenticationEnabled"] != null && r["AuthenticationEnabled"].Type == JTokenType.Boolean && (bool)r["AuthenticationEnabled"])) throw new FloorboardException("Authentication is not enabled on this processor.");
            _webApiToken = Parsers.Str(r["WebApiToken"]);
            _authKey = Parsers.Str(r["RestV2Token"]);
            int hp = Parsers.Int(r["HttpPort"]); if (hp > 0) _o.HttpPort = hp;
            _authKeyExpires = JwtExpiry(_authKey);
            await LoginAsync(true, ct).ConfigureAwait(false);
        }

        private async Task LoginAsync(bool first, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_authKey)) throw new FloorboardException("The websocket login returned no REST v2 token.");
            var h = new Dictionary<string, string> { { HeaderAuthKey, _authKey } };
            if (first && !string.IsNullOrEmpty(_webApiToken)) h[HeaderAuthToken] = _webApiToken;
            var r = await _http.SendAsync("GET", Base + "v2/login", h, null).ConfigureAwait(false);
            if (r.Error != null) throw new FloorboardException("REST v2 login failed: " + r.Error);
            if (!r.Ok) throw new FloorboardException("REST v2 login failed (HTTP " + r.Status + ").", r.Status);
            string v; if (r.Headers.TryGetValue(HeaderAuthKey, out v) && !string.IsNullOrWhiteSpace(v)) { _authKey = v; _authKeyExpires = JwtExpiry(v); }
        }

        private async Task EnsureFreshAsync(CancellationToken ct)
        {
            if (_authKeyExpires.HasValue && _authKeyExpires.Value - Now() > TimeSpan.FromMinutes(2)) return;
            await _loginLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_authKeyExpires.HasValue && _authKeyExpires.Value - Now() > TimeSpan.FromMinutes(2)) return;
                if (!_authKeyExpires.HasValue && _lastRefresh.HasValue && Now() - _lastRefresh.Value < TimeSpan.FromMinutes(10)) return;
                await LoginAsync(false, ct).ConfigureAwait(false);
                _lastRefresh = Now();
                Log("v2 rest key refreshed");
            }
            finally { _loginLock.Release(); }
        }

        public static DateTime? JwtExpiry(string jwt)
        {
            try
            {
                var parts = (jwt ?? "").Split('.');
                if (parts.Length < 2) return null;
                string p = parts[1].Replace('-', '+').Replace('_', '/');
                p = p.PadRight(p.Length + (4 - p.Length % 4) % 4, '=');
                var o = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(p)));
                var e = o["exp"]; if (e != null && (e.Type == JTokenType.Integer)) return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds((long)e);
            }
            catch (Exception) { }
            return null;
        }

        // ------------------------------------------------------------------ requests

        /// <summary>One authenticated call; unwraps the ResultDto ({Result, Error}); retries once after a 401.</summary>
        public async Task<JToken> SendAsync(string method, string path, string json, CancellationToken ct)
        {
            if (_authKey == null) throw new FloorboardException("v2 is not connected.");
            await EnsureFreshAsync(ct).ConfigureAwait(false);
            for (int attempt = 0; ; attempt++)
            {
                var h = new Dictionary<string, string> { { HeaderAuthKey, _authKey ?? "" } };
                var r = await _http.SendAsync(method, Base + path.TrimStart('/'), h, json).ConfigureAwait(false);
                if (r.Error != null) throw new FloorboardException("v2 " + path + ": " + r.Error);
                if (r.Status == 401 && attempt == 0) { _authKeyExpires = Now(); _lastRefresh = null; await EnsureFreshAsync(ct).ConfigureAwait(false); continue; }
                if (!r.Ok) throw new FloorboardException("HTTP " + r.Status + " from v2 " + path + ": " + Trunc(r.Body), r.Status);
                if (string.IsNullOrWhiteSpace(r.Body)) return null;
                return Unwrap(r.Body);
            }
        }

        public static JToken Unwrap(string body)
        {
            var root = JToken.Parse(body);
            var o = root as JObject;
            if (o != null && (o["Error"] != null || o["Result"] != null))
            {
                var err = o["Error"] as JObject;
                if (err != null) throw new FloorboardException(Parsers.Str(err["DebugText"]) != "" ? Parsers.Str(err["DebugText"]) : "The processor reported an error.");
                return o["Result"];
            }
            return root;
        }

        private static string Trunc(string s) { return s == null ? "" : (s.Length > 200 ? s.Substring(0, 200) + "..." : s); }

        public Task<JToken> GetAsync(string path, CancellationToken ct) { return SendAsync("GET", path, null, ct); }

        public async Task InvokeAsync(int deviceId, string command, IDictionary<string, object> parameters, CancellationToken ct)
        {
            var body = new JObject { ["CommandName"] = command, ["Parameters"] = parameters == null ? new JObject() : JObject.FromObject(parameters) };
            Log("v2 invoke " + deviceId + " " + command);
            await SendAsync("POST", "v2/Devices/" + deviceId + "/Command", body.ToString(Formatting.None), ct).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------ events

        private async Task ReceiveLoopAsync(IWebSocket ws, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                string t = await ws.ReceiveAsync(ct).ConfigureAwait(false);
                if (t == null) return;
                Dispatch(t);
            }
        }

        public void Dispatch(string text)
        {
            var ev = Parsers.Event(text);
            if (ev == null) return;
            Interlocked.Exchange(ref _lastEventTicks, Now().Ticks);
            var h = EventReceived; if (h != null) { try { h(ev); } catch (Exception ex) { Log("event handler error: " + ex.Message); } }
        }

        public void Dispose() { try { _cts.Cancel(); } catch (Exception) { } CloseSocket(); _authKey = null; _webApiToken = null; }
    }
}
