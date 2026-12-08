using System;
using Floorboard.Core;
using Floorboard.Core.Climate;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    /// <summary>
    /// Keeps the thermostats of <see cref="HomeModel"/> up to date and runs panel commands on them. Discovery: GET v2/Devices every minute (tiles with a standard
    /// thermostat control). State: GET v2/Devices/{id} every 5 s, every second for 8 s after a command, because tile property changes are NOT pushed as v2 events
    /// (observed on a live controller). Writes: the tile's own command (set + property name, e.g. setHeatSet) with the number as a STRING parameter: a JSON number does not
    /// reach the Tekmar tile (arrives unreadable), the string does. Heat/cool deadbands and limits stay with the driver.
    /// </summary>
    public sealed class ClimateService : IClimateControl
    {
        private readonly HomeModel _model; private readonly IV2 _v2; private readonly Action<string> _log; private readonly Func<DateTime> _now;
        private readonly Dictionary<int, ThermostatSpec> _specs = new Dictionary<int, ThermostatSpec>();
        private readonly Dictionary<int, JObject> _last = new Dictionary<int, JObject>();
        private readonly object _gate = new object();
        private readonly SemaphoreSlim _run = new SemaphoreSlim(1, 1);
        private DateTime _lastDiscover = DateTime.MinValue, _lastPoll = DateTime.MinValue, _burstUntil = DateTime.MinValue;

        public TimeSpan DiscoverInterval = TimeSpan.FromSeconds(60), PollInterval = TimeSpan.FromSeconds(5), BurstInterval = TimeSpan.FromSeconds(1), BurstLength = TimeSpan.FromSeconds(8);
        public int Polls, Errors; public string LastError = "";

        public ClimateService(HomeModel model, IV2 v2, Action<string> log = null, Func<DateTime> now = null)
        { _model = model; _v2 = v2; _log = log ?? (s => { }); _now = now ?? (() => DateTime.UtcNow); }

        public int Count { get { lock (_gate) return _specs.Count; } }

        public async Task RunAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await TickAsync(_now(), ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; } catch (Exception ex) { _log("ERR climate loop: " + ex.Message); }
                try { await Task.Delay(250, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }

        public async Task TickAsync(DateTime now, CancellationToken ct)
        {
            if (!_v2.IsUp) return;
            bool disc = now - _lastDiscover >= DiscoverInterval;
            var every = now <= _burstUntil ? BurstInterval : PollInterval;
            bool poll = now - _lastPoll >= every;
            if (!disc && !poll) return;
            await _run.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (disc) { _lastDiscover = now; await DiscoverAsync(ct).ConfigureAwait(false); }
                if (poll || disc) { _lastPoll = now; await PollAsync(ct).ConfigureAwait(false); }
            }
            finally { _run.Release(); }
        }

        public async Task DiscoverAsync(CancellationToken ct)
        {
            JToken all;
            try { all = await _v2.GetAsync("v2/Devices", ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Fail("discover: " + ex.Message); return; }
            var found = new Dictionary<int, ThermostatSpec>(); var states = new Dictionary<int, JObject>();
            IEnumerable<JObject> devs = all is JObject ? ((JObject)all).Properties().Select(p => p.Value as JObject).Where(o => o != null) : all is JArray ? ((JArray)all).OfType<JObject>() : Enumerable.Empty<JObject>();
            foreach (var d in devs)
            {
                var s = ThermostatReader.Spec(d); if (s == null) continue;
                found[s.Id] = s; states[s.Id] = d;
            }
            lock (_gate)
            {
                _specs.Clear(); foreach (var kv in found) _specs[kv.Key] = kv.Value;
                foreach (var id in _last.Keys.Where(k => !found.ContainsKey(k)).ToList()) _last.Remove(id);
                foreach (var kv in states) _last[kv.Key] = kv.Value;
            }
            Publish();
        }

        public async Task PollAsync(CancellationToken ct)
        {
            List<int> ids; lock (_gate) ids = _specs.Keys.ToList();
            foreach (var id in ids)
            {
                try
                {
                    var t = await _v2.GetAsync("v2/Devices/" + id, ct).ConfigureAwait(false) as JObject;
                    if (t != null) lock (_gate) _last[id] = t;
                    Interlocked.Increment(ref Polls); LastError = "";
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Fail("poll " + id + ": " + ex.Message); }
            }
            Publish();
        }

        private void Fail(string m) { Interlocked.Increment(ref Errors); if (m != LastError) _log("WARN climate " + m); LastError = m; }

        private void Publish()
        {
            var list = new List<Entity>();
            lock (_gate) foreach (var kv in _specs) { JObject d; if (_last.TryGetValue(kv.Key, out d)) list.Add(ThermostatReader.Read(kv.Value, d)); }
            if (list.Count > 0) _model.Replace(list);
            else foreach (var t in _model.Thermostats) _model.Remove(t);
        }

        // ------------------------------------------------------------------ commands

        private static string Fmt(double v) { return Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture); }

        /// <summary>Set a setpoint. <paramref name="which"/> is "single", "heat" or "cool"; "" picks the only one.</summary>
        public async Task SetSetpointAsync(int id, string which, double value, CancellationToken ct = default(CancellationToken))
        {
            ThermostatSpec s; lock (_gate) _specs.TryGetValue(id, out s);
            if (s == null) throw new FloorboardException("unknown thermostat " + id);
            which = which ?? "";
            string prop;
            if (s.Range) { if (which == "heat") prop = s.HeatProp; else if (which == "cool") prop = s.CoolProp; else throw new FloorboardException("thermostat " + id + " has heat and cool setpoints: which must be heat or cool"); }
            else { if (which != "" && which != "single") throw new FloorboardException("thermostat " + id + " has a single setpoint"); prop = s.SingleProp; }
            if (double.IsNaN(value) || double.IsInfinity(value) || value < -50 || value > 150) throw new FloorboardException("setpoint out of range");
            await Send(id, ThermostatSpec.SetCommand(prop), Fmt(value), ct).ConfigureAwait(false);
        }

        public async Task SetModeAsync(int id, string mode, CancellationToken ct = default(CancellationToken))
        {
            ThermostatSpec s; JObject d; lock (_gate) { _specs.TryGetValue(id, out s); _last.TryGetValue(id, out d); }
            if (s == null || d == null) throw new FloorboardException("unknown thermostat " + id);
            mode = ThermostatReader.NormMode(mode);
            var cur = ThermostatReader.Read(s, d);
            if (!cur.AvailableModes.Contains(mode)) throw new FloorboardException("mode " + mode + " is not available on thermostat " + id);
            var c = ThermostatReader.ModeCommand(s, d, mode); if (c == null) throw new FloorboardException("thermostat " + id + " has no mode control");
            await Send(id, c.Value.Key, c.Value.Value, ct).ConfigureAwait(false);
        }

        private async Task Send(int id, string command, string value, CancellationToken ct)
        {
            _burstUntil = _now() + BurstLength; _lastPoll = DateTime.MinValue;
            await _v2.InvokeAsync(id, command, new Dictionary<string, object> { { "value", value } }, ct).ConfigureAwait(false);
        }
    }
}
