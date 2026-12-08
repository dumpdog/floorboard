using System;
using Floorboard.Core;
using Floorboard.Core.Climate;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    /// <summary>
    /// The documented Crestron Home REST API (/cws/api). Logs in with the Web API token (from the v2 websocket login), sends the session key on
    /// every call and logs in again once on 401/403/511 or after 8 minutes. POSTs always carry the body {} (an empty POST gets HTTP 411).
    /// </summary>
    public sealed class RestClient : IRest
    {
        private readonly IHttp _http; private readonly string _host; private readonly Func<int> _port; private readonly Func<string> _token; private readonly Func<DateTime> _now;
        private string _key = ""; private DateTime _keyAt = DateTime.MinValue;
        private static readonly TimeSpan KeyLife = TimeSpan.FromMinutes(8);
        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
        public string LastError { get; private set; }

        public RestClient(IHttp http, string host, Func<int> port, Func<string> token, Func<DateTime> now = null)
        { _http = http; _host = host; _port = port; _token = token; _now = now ?? (() => DateTime.UtcNow); LastError = ""; }

        private string Base { get { return "https://" + _host + ":" + _port() + "/cws/api"; } }

        private async Task LoginAsync()
        {
            string tok = _token() ?? "";
            if (tok.Length == 0) throw new FloorboardException("No Web API token yet (the v2 login has not succeeded).");
            var r = await _http.SendAsync("GET", Base + "/login", new Dictionary<string, string> { { "Crestron-RestAPI-AuthToken", tok } }, null).ConfigureAwait(false);
            if (r.Error != null) throw new FloorboardException("REST login: " + r.Error);
            if (!r.Ok) throw new FloorboardException("REST login refused (HTTP " + r.Status + ").", r.Status);
            string key = null;
            try { var o = JObject.Parse(r.Body); foreach (var p in o.Properties()) if (string.Equals(p.Name, "authkey", StringComparison.OrdinalIgnoreCase)) key = (string)p.Value; } catch (Exception) { }
            if (string.IsNullOrEmpty(key)) r.Headers.TryGetValue("Crestron-RestAPI-AuthKey", out key);
            if (string.IsNullOrEmpty(key)) throw new FloorboardException("REST login answered without a session key.");
            _key = key; _keyAt = _now();
        }

        public async Task<string> CallAsync(string method, string path, object body, CancellationToken ct)
        {
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                string json = method == "POST" ? (body == null ? "{}" : JToken.FromObject(body).ToString(Newtonsoft.Json.Formatting.None)) : null;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (_key.Length == 0 || _now() - _keyAt > KeyLife) await LoginAsync().ConfigureAwait(false);
                    var r = await _http.SendAsync(method, Base + path, new Dictionary<string, string> { { "Crestron-RestAPI-AuthKey", _key } }, json).ConfigureAwait(false);
                    if (r.Error != null) throw new FloorboardException("REST " + path + ": " + r.Error);
                    if (r.Status == 401 || r.Status == 403 || r.Status == 511) { _key = ""; continue; }
                    if (!r.Ok) throw new FloorboardException("HTTP " + r.Status + " from REST " + method + " " + path, r.Status);
                    LastError = "";
                    return r.Body;
                }
                throw new FloorboardException("Crestron Home kept refusing the REST session key.");
            }
            catch (Exception ex) { if (!(ex is OperationCanceledException)) LastError = ex.Message; throw; }
            finally { _lock.Release(); }
        }

        public async Task<List<Room>> GetRoomsAsync(CancellationToken ct) { return Parsers.Rooms(await CallAsync("GET", "/rooms", null, ct).ConfigureAwait(false)); }
        public async Task<List<Light>> GetLightsAsync(CancellationToken ct) { return Parsers.Lights(await CallAsync("GET", "/lights", null, ct).ConfigureAwait(false)); }
        public async Task<List<Scene>> GetScenesAsync(CancellationToken ct) { return Parsers.Scenes(await CallAsync("GET", "/scenes", null, ct).ConfigureAwait(false)); }
        public async Task<List<MediaRoom>> GetMediaRoomsAsync(CancellationToken ct) { return Parsers.MediaRooms(await CallAsync("GET", "/mediarooms", null, ct).ConfigureAwait(false)); }

        public Task SetLightLevelAsync(int id, double level01, CancellationToken ct)
        {
            var body = new JObject { ["lights"] = new JArray(new JObject { ["id"] = id, ["level"] = Parsers.ToRaw(level01), ["time"] = 0 }) };
            return CallAsync("POST", "/lights/SetState", body, ct);
        }
        public Task RecallSceneAsync(int id, CancellationToken ct) { return CallAsync("POST", "/scenes/recall/" + id, null, ct); }
        public Task MediaPowerAsync(int id, bool on, CancellationToken ct) { return CallAsync("POST", "/mediarooms/" + id + "/power/" + (on ? "on" : "off"), null, ct); }
        public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct) { return CallAsync("POST", "/mediarooms/" + id + "/selectsource/" + sourceId, null, ct); }
        public Task SetVolumeAsync(int id, double volume01, CancellationToken ct) { return CallAsync("POST", "/mediarooms/" + id + "/volume/" + Parsers.ToRaw(volume01), null, ct); }
        public Task MuteAsync(int id, bool mute, CancellationToken ct) { return CallAsync("POST", "/mediarooms/" + id + "/" + (mute ? "mute" : "unmute"), null, ct); }
    }
}
