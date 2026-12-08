using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Sources.CrestronHome;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome.Tests
{
    static class Fx
    {
        public static string Read(string name) { return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".json")); }
    }

    sealed class Req { public string Method, Url, Body; public Dictionary<string, string> Headers; }

    sealed class FakeHttp : IHttp
    {
        public List<Req> Requests = new List<Req>();
        public Func<Req, HttpResult> Handler = r => new HttpResult { Status = 200, Body = "{}" };
        public Task<HttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, string jsonBody)
        {
            var r = new Req { Method = method, Url = url, Body = jsonBody, Headers = headers == null ? new Dictionary<string, string>() : new Dictionary<string, string>(headers) };
            lock (Requests) Requests.Add(r);
            return Task.FromResult(Handler(r));
        }
    }

    sealed class FakeSocket : IWebSocket
    {
        public List<string> Sent = new List<string>();
        public System.Collections.Concurrent.BlockingCollection<string> Inbox = new System.Collections.Concurrent.BlockingCollection<string>();
        public Task ConnectAsync(string host, int port, bool tls, bool allowSelfSigned, string path, CancellationToken ct) { return Task.CompletedTask; }
        public Task SendAsync(string text, CancellationToken ct) { Sent.Add(text); return Task.CompletedTask; }
        public Task<string> ReceiveAsync(CancellationToken ct) { return Task.Run(() => { try { return Inbox.Take(ct); } catch (InvalidOperationException) { return null; } }, ct); }
        public void Close() { Inbox.CompleteAdding(); }
        public void Dispose() { Close(); }
    }

    sealed class FakeV2 : IV2
    {
        public bool IsUp { get; set; }
        public DateTime? LastEventUtc { get; set; }
        public string LastError { get; set; }
        public event Action<V2Event> EventReceived;
        public event Action<bool> StateChanged;
        public List<string> Invoked = new List<string>();
        public bool Fail;
        public Task InvokeAsync(int id, string cmd, IDictionary<string, object> p, CancellationToken ct)
        {
            if (Fail) throw new FloorboardException("boom");
            Invoked.Add(id + " " + cmd + (p == null ? "" : " " + string.Join(",", p.Select(k => k.Key + "=" + k.Value))));
            return Task.CompletedTask;
        }
        public Func<string, JToken> Get = p => null;
        public Task<Newtonsoft.Json.Linq.JToken> GetAsync(string path, CancellationToken ct) { return Task.FromResult(Get(path)); }
        public void Raise(string json) { EventReceived(Parsers.Event(json)); }
        public void SetUp(bool up) { IsUp = up; StateChanged?.Invoke(up); }
    }

    sealed class FakeRest : IRest
    {
        public string LastError { get; set; }
        public int RoomsCalls, LightsCalls, ScenesCalls, MediaCalls;
        public List<string> Writes = new List<string>();
        public string LightsJson = Fx.Read("rest_lights");
        public bool FailAll;
        void Chk() { if (FailAll) throw new FloorboardException("no token"); }
        public Task<List<Room>> GetRoomsAsync(CancellationToken ct) { Chk(); RoomsCalls++; return Task.FromResult(Parsers.Rooms(Fx.Read("rest_rooms"))); }
        public Task<List<Light>> GetLightsAsync(CancellationToken ct) { Chk(); LightsCalls++; return Task.FromResult(Parsers.Lights(LightsJson)); }
        public Task<List<Scene>> GetScenesAsync(CancellationToken ct) { Chk(); ScenesCalls++; return Task.FromResult(Parsers.Scenes(Fx.Read("rest_scenes"))); }
        public Task<List<MediaRoom>> GetMediaRoomsAsync(CancellationToken ct) { Chk(); MediaCalls++; return Task.FromResult(Parsers.MediaRooms(Fx.Read("rest_mediarooms"))); }
        Task W(string s) { Writes.Add(s); return Task.CompletedTask; }
        public Task SetLightLevelAsync(int id, double l, CancellationToken ct) { return W("light " + id + " " + l); }
        public Task RecallSceneAsync(int id, CancellationToken ct) { return W("scene " + id); }
        public Task MediaPowerAsync(int id, bool on, CancellationToken ct) { return W("power " + id + " " + on); }
        public Task SelectSourceAsync(int id, int s, CancellationToken ct) { return W("src " + id + " " + s); }
        public Task SetVolumeAsync(int id, double v, CancellationToken ct) { return W("vol " + id + " " + v); }
        public Task MuteAsync(int id, bool m, CancellationToken ct) { return W("mute " + id + " " + m); }
    }
}
