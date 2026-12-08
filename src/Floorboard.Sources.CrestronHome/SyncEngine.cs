using System;
using Floorboard.Core;
using Floorboard.Core.Climate;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    /// <summary>
    /// Keeps <see cref="HomeModel"/> in step with Crestron Home. REST gives the initial load and a polling safety net (media rooms every 3 s,
    /// lights/scenes/rooms every 20 s, everything every 3 s while v2 is down, 1 s for 5 s after any command); v2 pushes light changes
    /// (cp.device:stateChanged dumps are diffed against the model, unrelated devices ignored). Commands go over v2 for lights when it is up, else REST.
    /// </summary>
    public sealed class SyncEngine : IHomeControl, IMediaGroupControl
    {
        public readonly HomeModel Model;
        HomeModel IHomeControl.Model { get { return Model; } }
        private readonly IV2 _v2; private readonly IRest _rest; private readonly Func<DateTime> _now; private readonly Action<string> _log;
        private readonly SemaphoreSlim _poll = new SemaphoreSlim(1, 1);
        private DateTime _lastMedia = DateTime.MinValue, _lastSlow = DateTime.MinValue, _burstUntil = DateTime.MinValue;
        private readonly Dictionary<string, string> _lastErr = new Dictionary<string, string>();
        private readonly HashSet<string> _failed = new HashSet<string>();

        public TimeSpan MediaInterval = TimeSpan.FromSeconds(3), SlowInterval = TimeSpan.FromSeconds(20), V2DownInterval = TimeSpan.FromSeconds(3),
            BurstInterval = TimeSpan.FromSeconds(1), BurstLength = TimeSpan.FromSeconds(5);

        public int V2Events, V2LightUpdates, Polls, PollErrors;
        public DateTime? LastPollUtc;

        public SyncEngine(HomeModel model, IV2 v2, IRest rest, Action<string> log = null, Func<DateTime> now = null)
        {
            Model = model; _v2 = v2; _rest = rest; _log = log ?? (s => { }); _now = now ?? (() => DateTime.UtcNow);
            _v2.EventReceived += OnEvent;
            _v2.StateChanged += up => _log((up ? "INFO" : "WARN") + " v2 " + (up ? "up" : "down"));
        }

        public bool V2Up { get { return _v2.IsUp; } }

        // ------------------------------------------------------------------ player links and audio groups

        private volatile Dictionary<int, string> _links = new Dictionary<int, string>();

        /// <summary>Runs a "player.*" command on the host's native media players (set by the host; needed for group volume).</summary>
        public Func<JObject, CancellationToken, Task> PlayerCommand;

        /// <summary>Source id -> player id. Media rooms that are on and play a linked source share the group "s" + source id, and the source carries the playerId.</summary>
        public void SetPlayerLinks(Dictionary<int, string> map)
        {
            _links = map ?? new Dictionary<int, string>();
            var cur = Model.Media; if (cur.Count > 0) Model.Replace(WithLinks(cur.Select(m => m.Clone()).ToList()).Cast<Entity>());
        }

        private List<MediaRoom> WithLinks(List<MediaRoom> rooms)
        {
            var map = _links;
            foreach (var m in rooms)
            {
                foreach (var s in m.Sources) { string p; s.PlayerId = map.TryGetValue(s.Id, out p) ? p : null; }
                m.GroupIdOverride = m.Power && m.SourceId != 0 && map.ContainsKey(m.SourceId) ? "s" + m.SourceId : "";
            }
            return rooms;
        }

        public Task JoinAsync(int id, int targetId, CancellationToken ct)
        {
            var m = Model.GetMedia(id); var t = Model.GetMedia(targetId);
            if (m == null || t == null) throw new FloorboardException("unknown media room");
            if (t.GroupId == "") throw new FloorboardException("media room " + t.Id + " is not playing a group source");
            if (m.Id == t.Id || m.GroupId == t.GroupId) return Task.FromResult(0);
            if (!m.Sources.Any(s => s.Id == t.SourceId)) throw new FloorboardException("media room " + m.Id + " cannot play the source of room " + t.Id);
            return SelectSourceAsync(m.Id, t.SourceId, ct);
        }

        public Task LeaveAsync(int id, CancellationToken ct)
        {
            var m = Model.GetMedia(id);
            return m != null && m.Power ? MediaPowerAsync(id, false, ct) : Task.FromResult(0);
        }

        public Task GroupVolumeAsync(string groupId, double volume01, CancellationToken ct)
        {
            int sid; if (groupId == null || groupId.Length < 2 || groupId[0] != 's' || !int.TryParse(groupId.Substring(1), out sid)) throw new FloorboardException("bad groupId");
            string pid; if (!_links.TryGetValue(sid, out pid)) throw new FloorboardException("group " + groupId + " has no player");
            var run = PlayerCommand; if (run == null) throw new FloorboardException("no media players are available");
            return run(new JObject { ["cmd"] = "player.volume", ["player"] = pid, ["volume"] = volume01 }, ct);
        }

        // ------------------------------------------------------------------ v2 events

        public void OnEvent(V2Event ev)
        {
            Interlocked.Increment(ref V2Events);
            if (ev.EventType != "cp.device:stateChanged") return;
            foreach (var kv in ev.Devices)
            {
                var cur = Model.GetLight(kv.Key); if (cur == null) continue;       // not one of ours
                var n = Parsers.ApplyV2(cur, kv.Value); if (n == null) continue;
                if (Model.Upsert(n).Count > 0) Interlocked.Increment(ref V2LightUpdates);
            }
        }

        // ------------------------------------------------------------------ polling

        public async Task RunAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await TickAsync(_now(), ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; } catch (Exception ex) { _log("ERR poll loop: " + ex.Message); }
                try { await Task.Delay(250, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }

        /// <summary>Do whatever polling is due at <paramref name="now"/>.</summary>
        public async Task TickAsync(DateTime now, CancellationToken ct)
        {
            bool burst = now <= _burstUntil;
            var mediaEvery = burst ? BurstInterval : (_v2.IsUp && !_failed.Contains("media") ? MediaInterval : V2DownInterval);
            bool slowFailed; lock (_failed) slowFailed = _failed.Contains("rooms") || _failed.Contains("lights") || _failed.Contains("scenes");
            var slowEvery = burst ? BurstInterval : (_v2.IsUp && !slowFailed ? SlowInterval : V2DownInterval);   // a failed read is retried every 3 s
            bool media = now - _lastMedia >= mediaEvery, slow = now - _lastSlow >= slowEvery;
            if (!media && !slow) return;
            if (media) _lastMedia = now; if (slow) _lastSlow = now;
            await PollAsync(media, slow, ct).ConfigureAwait(false);
        }

        /// <summary>Poll everything now (hp poll).</summary>
        public Task PollAllAsync(CancellationToken ct) { _lastMedia = _lastSlow = _now(); return PollAsync(true, true, ct); }

        private async Task PollAsync(bool media, bool slow, CancellationToken ct)
        {
            await _poll.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                Interlocked.Increment(ref Polls); LastPollUtc = DateTime.UtcNow;
                if (slow)
                {
                    await Step("rooms", async () => Model.Replace((await _rest.GetRoomsAsync(ct).ConfigureAwait(false)).Cast<Entity>())).ConfigureAwait(false);
                    await Step("lights", async () => Model.Replace((await _rest.GetLightsAsync(ct).ConfigureAwait(false)).Cast<Entity>())).ConfigureAwait(false);
                    await Step("scenes", async () => Model.Replace((await _rest.GetScenesAsync(ct).ConfigureAwait(false)).Cast<Entity>())).ConfigureAwait(false);
                }
                if (media) await Step("media", async () => Model.Replace(WithLinks(await _rest.GetMediaRoomsAsync(ct).ConfigureAwait(false)).Cast<Entity>())).ConfigureAwait(false);
            }
            finally { _poll.Release(); }
        }

        private async Task Step(string name, Func<Task<IReadOnlyList<Delta>>> work)
        {
            try { await work().ConfigureAwait(false); lock (_lastErr) _lastErr.Remove(name); lock (_failed) _failed.Remove(name); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Interlocked.Increment(ref PollErrors); lock (_failed) _failed.Add(name);
                bool changed; lock (_lastErr) { string old; changed = !_lastErr.TryGetValue(name, out old) || old != ex.Message; _lastErr[name] = ex.Message; }
                if (changed) _log("WARN poll " + name + ": " + ex.Message);   // log a repeating failure once
            }
        }

        // ------------------------------------------------------------------ commands

        private void Burst() { _burstUntil = _now() + BurstLength; }

        public async Task SetLightLevelAsync(int id, double level01, CancellationToken ct = default(CancellationToken))
        {
            level01 = Math.Max(0, Math.Min(1, level01));
            Burst();
            if (_v2.IsUp)
            {
                try
                {
                    if (level01 <= 0) await _v2.InvokeAsync(id, "light:off", null, ct).ConfigureAwait(false);
                    else await _v2.InvokeAsync(id, "lightDimmer:setLevel", new Dictionary<string, object> { { "level", level01 } }, ct).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _log("WARN v2 light command failed, using REST: " + ex.Message); }
            }
            await _rest.SetLightLevelAsync(id, level01, ct).ConfigureAwait(false);
        }

        public async Task LightOnAsync(int id, CancellationToken ct = default(CancellationToken))
        {
            Burst();
            if (_v2.IsUp)
            {
                try { await _v2.InvokeAsync(id, "light:on", null, ct).ConfigureAwait(false); return; }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _log("WARN v2 light command failed, using REST: " + ex.Message); }
            }
            await _rest.SetLightLevelAsync(id, 1.0, ct).ConfigureAwait(false);
        }

        public Task LightOffAsync(int id, CancellationToken ct = default(CancellationToken)) { return SetLightLevelAsync(id, 0, ct); }
        public Task RecallSceneAsync(int id, CancellationToken ct = default(CancellationToken)) { Burst(); return _rest.RecallSceneAsync(id, ct); }
        private readonly System.Collections.Generic.Dictionary<int, int> _lastSource = new System.Collections.Generic.Dictionary<int, int>();

        /// <summary>REST power/on answers 409 for a room with no current source (observed on a live controller), while selectsource powers the room on:
        /// power on therefore selects the last source used (or the first one) when the room has none.</summary>
        public Task MediaPowerAsync(int id, bool on, CancellationToken ct = default(CancellationToken))
        {
            Burst();
            var m = Model.GetMedia(id);
            if (m != null && !on && m.SourceId != 0) lock (_lastSource) _lastSource[id] = m.SourceId;
            if (m != null && on && m.SourceId == 0 && m.Sources.Count > 0)
            {
                int s; lock (_lastSource) { if (!_lastSource.TryGetValue(id, out s) || !m.Sources.Any(x => x.Id == s)) s = m.Sources[0].Id; }
                return _rest.SelectSourceAsync(id, s, ct);
            }
            return _rest.MediaPowerAsync(id, on, ct);
        }
        public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct = default(CancellationToken)) { Burst(); return _rest.SelectSourceAsync(id, sourceId, ct); }
        public Task SetVolumeAsync(int id, double volume01, CancellationToken ct = default(CancellationToken)) { Burst(); return _rest.SetVolumeAsync(id, volume01, ct); }
        public Task MuteAsync(int id, CancellationToken ct = default(CancellationToken)) { Burst(); return _rest.MuteAsync(id, true, ct); }
        public Task UnmuteAsync(int id, CancellationToken ct = default(CancellationToken)) { Burst(); return _rest.MuteAsync(id, false, ct); }
    }
}
