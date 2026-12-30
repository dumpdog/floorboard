using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>
    /// Home Assistant as the home source. One object is the home control, climate control and group control for the bus.
    /// <para>Host wiring (the panel and the bus contract are unchanged):</para>
    /// <code>
    /// var ha = HaSource.Create(new HaOptions { Url = "http://homeassistant.local:8123", Token = token, Log = log });
    /// var bus = new PanelBus(ha, log, players, floorplans, ha);   // ha is IHomeControl, IClimateControl and IMediaGroupControl
    /// bus.Start();
    /// _ = ha.RunAsync(ct);                                        // connects, reads everything, pushes state_changed, reconnects with back-off
    /// // ha.Model is the HomeModel (rooms, lights, scenes, thermostats, media); ha.IsUp / ha.LastError for status
    /// </code>
    /// Mapping: areas -> rooms (only areas that hold a mapped entity; entities without an area go to room 1 "Unassigned", media players without an area are skipped),
    /// light.* and light-like switch.* -> lights, the other switch.* and input_boolean.* chosen in ha.switches -> switches, fan.* -> fans, scene.* (and the script.*, button.* and input_button.* chosen in ha.actions) -> scenes, climate.* -> thermostats, media_player.* -> media rooms.
    /// Ids are deterministic hashes (<see cref="HaIds"/>), so they survive restarts.
    /// </summary>
    public sealed partial class HaSource : IHomeControl, IClimateControl, IMediaGroupControl, IMediaVolumeStepControl, ISecurityControl, ICameraAccess, IFanControl
    {
        public const int UnassignedRoomId = 1;
        private const int FeatVolumeSet = 4, FeatVolumeMute = 8, FeatTurnOn = 128, FeatTurnOff = 256, FeatVolumeStep = 1024, FeatSelectSource = 2048, FeatGrouping = 524288;
        private const int FanSetSpeed = 1, FanOscillate = 2, FanDirection = 4, FanPresetMode = 8, FanTurnOff = 16, FanTurnOn = 32;
        private const int AlarmHome = 1, AlarmAway = 2, AlarmNight = 4, AlarmCustomBypass = 16, AlarmVacation = 32, CameraStream = 2;
        private static readonly HashSet<string> SensorClasses = new HashSet<string>(StringComparer.Ordinal)
        { "door", "window", "garage_door", "opening", "motion", "occupancy", "presence", "smoke", "gas", "carbon_monoxide", "moisture", "tamper", "vibration", "safety", "sound" };
        private static readonly string[] ArmModes = { "away", "home", "night", "vacation", "custom_bypass" };

        public static HaSource Create(HaOptions options) { return new HaSource(options); }

        private readonly HaOptions _o; private readonly Action<string> _log; private readonly HomeModel _model = new HomeModel(); private readonly HaIds _ids = new HaIds();
        private readonly object _gate = new object();
        private Dictionary<string, JObject> _states = new Dictionary<string, JObject>(StringComparer.Ordinal);
        private Dictionary<string, string> _areaNames = new Dictionary<string, string>(StringComparer.Ordinal), _deviceArea = new Dictionary<string, string>(StringComparer.Ordinal);
        private Dictionary<string, JObject> _entReg = new Dictionary<string, JObject>(StringComparer.Ordinal);
        private string _tempUnit = "C";
        private Dictionary<string, string> _playerLinks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<JObject> _buffer = new List<JObject>();
        private bool _loaded; private volatile HaConnection _conn; private int _reloadPending;
        private List<Regex> _inc, _exc, _act, _confirmAct, _sw;
        // weather forecasts pushed by weather/subscribe_forecast: entity id -> (daily, hourly); subscriptions are per connection
        private readonly Dictionary<string, JArray> _daily = new Dictionary<string, JArray>(StringComparer.Ordinal), _hourly = new Dictionary<string, JArray>(StringComparer.Ordinal);
        private readonly HashSet<string> _forecastSubs = new HashSet<string>(StringComparer.Ordinal);
        private const int WeatherDaily = 1, WeatherHourly = 2, MaxDaily = 7, MaxHourly = 24;

        public HaSource(HaOptions o)
        {
            _o = o ?? new HaOptions(); _log = _o.Log ?? (s => { });
            _inc = (_o.Include ?? new List<string>()).Select(Glob).ToList(); _exc = (_o.Exclude ?? new List<string>()).Select(Glob).ToList();
            _act = (_o.Actions ?? new List<string>()).Select(Glob).ToList(); _confirmAct = (_o.ConfirmActions ?? new List<string>()).Select(Glob).ToList();
            _sw = (_o.Switches ?? new List<string>()).Select(Glob).ToList();
        }

        public HomeModel Model { get { return _model; } }
        public bool IsUp { get; private set; }
        public string LastError { get; private set; }
        /// <summary>Raised after every complete (re)load.</summary>
        public event Action Loaded;

        private static Regex Glob(string p) { return new Regex("^" + Regex.Escape(p.Trim()).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }

        // ------------------------------------------------------------------ connection

        /// <summary>UniFi Protect and similar add the stream channel to the name ("Front Door High resolution channel"): drop it.</summary>
        public static string CameraName(string n)
        {
            if (string.IsNullOrEmpty(n)) return n;
            var t = System.Text.RegularExpressions.Regex.Replace(n, @"\s*[-(]?\s*(high|medium|low|package)\s+(resolution\s+)?(channel|camera)\)?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            return t.Length == 0 ? n : t;
        }

        public async Task RunAsync(CancellationToken ct)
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
                        _log("INFO ha authenticated");
                        _conn = conn; conn.OnEvent = OnEvent;
                        lock (_gate) { _loaded = false; _buffer.Clear(); }
                        var reader = conn.ReadLoopAsync(ct);
                        foreach (var et in new[] { "state_changed", "entity_registry_updated", "device_registry_updated", "area_registry_updated" })
                            await conn.CallAsync(new JObject { ["type"] = "subscribe_events", ["event_type"] = et }, ct).ConfigureAwait(false);
                        lock (_gate) { _forecastSubs.Clear(); _daily.Clear(); _hourly.Clear(); _sceneConfigForbidden = false; }
                        await LoadAsync(conn, ct).ConfigureAwait(false);
                        reached = true; IsUp = true; LastError = "";
                        _log("INFO ha connected: " + _model.Rooms.Count + " rooms, " + _model.Lights.Count + " lights, " + _model.Fans.Count + " fans, " + _model.Switches.Count + " switches, " + _model.Scenes.Count + " scenes, " + _model.Thermostats.Count + " thermostats, " + _model.Media.Count + " media rooms, " + _model.Cameras.Count + " cameras, " + _model.Alarms.Count + " alarms, " + _model.Sensors.Count + " sensors");
                        await reader.ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { LastError = ex.Message; _log("WARN ha " + ex.Message); }
                finally { if (IsUp) _log("WARN ha disconnected"); IsUp = false; _conn = null; }
                if (ct.IsCancellationRequested) break;
                var wait = reached ? _o.ReconnectMin : backoff;
                backoff = reached ? _o.ReconnectMin : TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, _o.ReconnectMax.Ticks));
                try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }

        private async Task LoadAsync(HaConnection c, CancellationToken ct)
        {
            lock (_gate) { _loaded = false; _buffer.Clear(); }
            var states = await c.CallAsync(new JObject { ["type"] = "get_states" }, ct).ConfigureAwait(false);
            var areas = await c.CallAsync(new JObject { ["type"] = "config/area_registry/list" }, ct).ConfigureAwait(false);
            var devs = await c.CallAsync(new JObject { ["type"] = "config/device_registry/list" }, ct).ConfigureAwait(false);
            var ents = await c.CallAsync(new JObject { ["type"] = "config/entity_registry/list" }, ct).ConfigureAwait(false);
            JToken cfg = null; try { cfg = await c.CallAsync(new JObject { ["type"] = "get_config" }, ct).ConfigureAwait(false); } catch (FloorboardException) { }
            Apply(states as JArray, areas as JArray, devs as JArray, ents as JArray, cfg as JObject);
            await SubscribeForecastsAsync(c, ct).ConfigureAwait(false);
            var _ = Task.Run(() => FetchSceneConfigsAsync(ct));   // not awaited: Home Assistant can take long over many scenes, and the home works without it
        }

        /// <summary>Subscribes (once per connection) to the daily and hourly forecast of every exposed weather entity that supports them. A failure only means no forecast for that entity.</summary>
        private async Task SubscribeForecastsAsync(HaConnection c, CancellationToken ct)
        {
            var todo = new List<KeyValuePair<string, string>>();
            lock (_gate)
                foreach (var kv in _states)
                {
                    if (Domain(kv.Key) != "weather" || KindOf(kv.Key, kv.Value) == null) continue;
                    int f = (int)(Dbl(Attr(kv.Value, "supported_features")) ?? 0);
                    if ((f & WeatherDaily) != 0 && _forecastSubs.Add(kv.Key + "|daily")) todo.Add(new KeyValuePair<string, string>(kv.Key, "daily"));
                    if ((f & WeatherHourly) != 0 && _forecastSubs.Add(kv.Key + "|hourly")) todo.Add(new KeyValuePair<string, string>(kv.Key, "hourly"));
                }
            foreach (var t in todo)
            {
                string eid = t.Key, type = t.Value;
                try
                {
                    await c.SubscribeAsync(new JObject { ["type"] = "weather/subscribe_forecast", ["entity_id"] = eid, ["forecast_type"] = type }, m => OnForecast(eid, type, m), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _log("WARN ha forecast " + eid + " " + type + ": " + ex.Message); lock (_gate) _forecastSubs.Remove(eid + "|" + type); }
            }
        }

        private void OnForecast(string eid, string type, JObject m)
        {
            var ev = m["event"] as JObject; var fc = ev == null ? null : ev["forecast"] as JArray;
            lock (_gate)
            {
                var store = type == "daily" ? _daily : _hourly;
                if (fc == null) store.Remove(eid); else store[eid] = fc;
                if (_loaded && _states.ContainsKey(eid)) Refresh(eid);
            }
        }

        /// <summary>Replace all caches with the given payloads, replay buffered events and rebuild the model. Public for tests and for hosts that feed HA data themselves.</summary>
        public void Apply(JArray states, JArray areas, JArray devices, JArray entities, JObject config)
        {
            lock (_gate)
            {
                _states = new Dictionary<string, JObject>(StringComparer.Ordinal);
                foreach (var s in states ?? new JArray()) { var o = s as JObject; var id = o == null ? null : (string)o["entity_id"]; if (id != null) _states[id] = o; }
                _areaNames = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var a in areas ?? new JArray()) { var id = (string)a["area_id"]; if (id != null) _areaNames[id] = (string)a["name"] ?? id; }
                _deviceArea = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var d in devices ?? new JArray()) { var id = (string)d["id"]; var ar = Str(d["area_id"]); if (id != null && ar != "") _deviceArea[id] = ar; }
                _entReg = new Dictionary<string, JObject>(StringComparer.Ordinal);
                foreach (var e in entities ?? new JArray()) { var o = e as JObject; var id = o == null ? null : (string)o["entity_id"]; if (id != null) _entReg[id] = o; }
                var unit = config == null ? "" : Str(config.SelectToken("unit_system.temperature"));
                if (unit != "") _tempUnit = unit.IndexOf('F') >= 0 ? "F" : "C";
                _loaded = true;
                var buf = _buffer.ToList(); _buffer.Clear();
                foreach (var ev in buf) StoreState(ev);
                Rebuild();
            }
            var h = Loaded; if (h != null) h();
        }

        private void OnEvent(JObject m)
        {
            var ev = m["event"] as JObject; if (ev == null) return;
            string type = Str(ev["event_type"]);
            if (type == "state_changed")
            {
                lock (_gate)
                {
                    if (!_loaded) { _buffer.Add(ev); return; }
                    string eid = StoreState(ev); if (eid != null) Refresh(eid);
                }
            }
            else if (type.EndsWith("_registry_updated", StringComparison.Ordinal)) ScheduleReload();
        }

        private void ScheduleReload()
        {
            var c = _conn; if (c == null || Interlocked.Exchange(ref _reloadPending, 1) == 1) return;
            Task.Run(async () =>
            {
                try { await Task.Delay(_o.ReloadDelay).ConfigureAwait(false); Interlocked.Exchange(ref _reloadPending, 0); if (_conn == c) await LoadAsync(c, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) { Interlocked.Exchange(ref _reloadPending, 0); _log("WARN ha reload: " + ex.Message); }
            });
        }

        /// <summary>Stores the new_state of a state_changed event unless it is older than the cached one. Returns the entity id, or null if ignored. Caller holds the lock.</summary>
        private string StoreState(JObject ev)
        {
            var data = ev["data"] as JObject; if (data == null) return null;
            string eid = Str(data["entity_id"]); if (eid == "") return null;
            var ns = data["new_state"] as JObject;
            if (ns == null) { _states.Remove(eid); return eid; }
            JObject old;
            if (_states.TryGetValue(eid, out old) && Older(ns, old)) return null;
            _states[eid] = ns; return eid;
        }

        private static bool Older(JObject ns, JObject old)
        {
            DateTimeOffset a, b;
            if (DateTimeOffset.TryParse(Str(ns["last_updated"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out a) && DateTimeOffset.TryParse(Str(old["last_updated"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out b)) return a < b;
            return false;
        }

        // ------------------------------------------------------------------ mapping

        /// <summary>last_changed of a state as epoch milliseconds (0 when missing or unreadable).</summary>
        private static long ChangedMs(JObject st)
        {
            DateTimeOffset d;
            return DateTimeOffset.TryParse(Str(st["last_changed"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d.ToUnixTimeMilliseconds() : 0;
        }

        private static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? "" : t.Type == JTokenType.String ? (string)t : t.ToString(); }
        private static double? Dbl(JToken t) { if (t == null) return null; if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t; double d; return t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : (double?)null; }
        private static string Domain(string eid) { int i = eid.IndexOf('.'); return i < 0 ? "" : eid.Substring(0, i); }
        private static JToken Attr(JObject st, string name) { var a = st["attributes"] as JObject; return a == null ? null : a[name]; }
        private static string FriendlyName(JObject st, string eid) { var n = Str(Attr(st, "friendly_name")); return n != "" ? n : eid; }

        private bool IsLightSwitch(string eid, JObject st)
        {
            if (_o.LightSwitches != null) return _o.LightSwitches.Any(x => string.Equals(x, eid, StringComparison.OrdinalIgnoreCase));
            string id = eid.ToLowerInvariant(), name = FriendlyName(st, eid).ToLowerInvariant();
            if (id.EndsWith("_led", StringComparison.Ordinal) || name.EndsWith(" led", StringComparison.Ordinal)) return false;
            if (id.Contains("motion") || name.Contains("motion") || id.Contains("cam") || name.Contains("cam")) return false;
            return id.Contains("light") || id.Contains("bulb") || name.Contains("light") || name.Contains("bulb");
        }

        /// <summary>Kind of model entity an HA entity maps to, or null when it is not exposed.</summary>
        private string KindOf(string eid, JObject st)
        {
            string dom = Domain(eid), kind;
            switch (dom)
            {
                case "light": kind = "light"; break;
                case "switch": if (IsLightSwitch(eid, st)) kind = "light"; else if (IsSwitchExposed(eid)) kind = "switch"; else return null; break;
                case "input_boolean": if (!IsSwitchExposed(eid)) return null; kind = "switch"; break;
                case "fan": kind = "fan"; break;
                case "lock": kind = "lock"; break;
                case "cover": kind = "cover"; break;
                case "scene": kind = "scene"; break;
                case "script": case "button": case "input_button": if (!IsActionExposed(eid)) return null; kind = "scene"; break;
                case "climate": kind = "thermostat"; break;
                case "media_player": if (_hidden.Contains(eid)) return null; kind = "media"; break;
                case "camera": kind = "camera"; break;
                case "alarm_control_panel": kind = "alarm"; break;
                case "weather": kind = "weather"; break;
                case "binary_sensor": if (SensorClassOf(eid, st) == null) return null; kind = "sensor"; break;
                default: return null;
            }
            JObject reg;
            if (_entReg.TryGetValue(eid, out reg) && (Str(reg["disabled_by"]) != "" || Str(reg["hidden_by"]) != "")) return null;
            if (_inc.Count > 0 && !_inc.Any(r => r.IsMatch(eid))) return null;
            if (_exc.Any(r => r.IsMatch(eid))) return null;
            return kind;
        }

        /// <summary>The security device class of a binary_sensor (state attribute, else registry device_class / original_device_class), or null when it is not a kept class.</summary>
        private string SensorClassOf(string eid, JObject st)
        {
            string c = Str(Attr(st, "device_class")); JObject reg;
            if (c == "" && _entReg.TryGetValue(eid, out reg)) { c = Str(reg["device_class"]); if (c == "") c = Str(reg["original_device_class"]); }
            return SensorClasses.Contains(c) ? c : null;
        }

        private string AreaOf(string eid)
        {
            JObject reg; string a = "";
            if (_entReg.TryGetValue(eid, out reg))
            {
                a = Str(reg["area_id"]);
                if (a == "") { string dev = Str(reg["device_id"]); if (dev != "") _deviceArea.TryGetValue(dev, out a); a = a ?? ""; }
            }
            return a != "" && _areaNames.ContainsKey(a) ? a : "";
        }

        private int RoomOf(string eid) { string a = AreaOf(eid); return a == "" ? UnassignedRoomId : _ids.Get("area:" + a); }

        private Entity Build(string eid, JObject st)
        {
            string kind = KindOf(eid, st); if (kind == null) return null;
            string state = Str(st["state"]); bool unavailable = state == "unavailable";
            int id = _ids.Get("ent:" + eid); JObject nreg; _entReg.TryGetValue(eid, out nreg); string name = HaNames.Of(nreg, st, eid);
            switch (kind)
            {
                case "light":
                    {
                        bool on = state == "on"; double lvl = 0;
                        if (on) { var b = Dbl(Attr(st, "brightness")); lvl = b.HasValue && Domain(eid) == "light" ? Math.Round(Math.Max(0, Math.Min(255, b.Value)) / 255.0, 3) : 1.0; }
                        var light = new Light { Id = id, Name = name, RoomId = RoomOf(eid), On = on, Level = lvl, Online = !unavailable, Dimmable = Domain(eid) == "light" && IsDimmable(st) };
                        if (Domain(eid) == "light") PopulateLightColor(light, st);
                        return light;
                    }
                case "fan": return BuildFan(id, eid, st, name, state);
                case "lock": return BuildLock(id, eid, st, name, state);
                case "cover": return BuildCover(id, eid, st, name, state);
                case "switch": return BuildSwitch(id, eid, st, name, unavailable);
                case "scene": return BuildAction(id, eid, st, name, state);
                case "thermostat": return BuildThermostat(id, eid, st, name, state);
                case "media": return BuildMedia(id, eid, st, name, state);
                case "camera": return BuildCamera(id, eid, st, state, unavailable);
                case "alarm": return BuildAlarm(id, eid, st, name, state);
                case "weather": return BuildWeather(id, eid, st, name, state);
                case "sensor": return new SecuritySensor { Id = id, Name = name, RoomId = RoomOf(eid), Online = !unavailable, Class = SensorClassOf(eid, st), On = state == "on", EntityId = eid, Changed = ChangedMs(st) };
            }
            return null;
        }

        /// <summary>A light.* is on/off only when every supported_color_modes entry is "onoff".</summary>
        private static bool IsDimmable(JObject st)
        {
            var modes = st == null ? null : Attr(st, "supported_color_modes") as JArray;
            return modes == null || modes.Count == 0 || !modes.All(m => string.Equals(Str(m), "onoff", StringComparison.OrdinalIgnoreCase));
        }

        private Entity BuildFan(int id, string eid, JObject st, string name, string state)
        {
            int f = (int)(Dbl(Attr(st, "supported_features")) ?? 0);
            bool on = state == "on"; var step = Dbl(Attr(st, "percentage_step")); var osc = Attr(st, "oscillating");
            var presets = Attr(st, "preset_modes") as JArray;
            return new Fan
            {
                Id = id, Name = name, RoomId = RoomOf(eid), On = on, Online = state != "unavailable",
                CanSpeed = (f & FanSetSpeed) != 0,
                Percentage = on ? Math.Max(0, Math.Min(100, (int)Math.Round(Dbl(Attr(st, "percentage")) ?? 0))) : 0,
                PercentageStep = step.HasValue && step.Value > 0 ? Math.Round(step.Value, 3) : 1.0,
                PresetMode = Str(Attr(st, "preset_mode")),
                PresetModes = presets == null ? new List<string>() : presets.Select(p => Str(p)).Where(p => p != "").ToList(),
                Oscillating = (f & FanOscillate) != 0 ? osc != null && osc.Type == JTokenType.Boolean && (bool)osc : (bool?)null,
                Direction = (f & FanDirection) != 0 ? Str(Attr(st, "direction")) : null,
                LightId = LightOfDevice(eid),
            };
        }

        private bool NeedsActionPin() { return _o.NeedsActionPin != null && _o.NeedsActionPin(); }

        /// <summary>True when the entity registry marks this entity as config or diagnostic (clutter that should not be mapped by default).</summary>
        private bool IsConfigOrDiagnostic(string eid)
        {
            JObject reg;
            if (!_entReg.TryGetValue(eid, out reg)) return false;
            string cat = Str(reg["entity_category"]);
            return string.Equals(cat, "config", StringComparison.OrdinalIgnoreCase) || string.Equals(cat, "diagnostic", StringComparison.OrdinalIgnoreCase);
        }

        private string DeviceOf(string eid) { JObject reg; return _entReg.TryGetValue(eid, out reg) ? Str(reg["device_id"]) : ""; }

        /// <summary>Id of the first exposed light.* (by entity id) on the same device, or null.</summary>
        private int? LightOfDevice(string eid)
        {
            string dev = DeviceOf(eid); if (dev == "") return null;
            var light = _states.Where(kv => Domain(kv.Key) == "light" && DeviceOf(kv.Key) == dev && KindOf(kv.Key, kv.Value) == "light")
                .Select(kv => kv.Key).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
            return light == null ? (int?)null : _ids.Get("ent:" + light);
        }

        /// <summary>A light appeared or vanished: the fans on its device may have a different lightId now. Caller holds the lock.</summary>
        private void RefreshFansOfDevice(string lightEid)
        {
            string dev = DeviceOf(lightEid); if (dev == "") return;
            foreach (var fan in _states.Keys.Where(k => Domain(k) == "fan" && DeviceOf(k) == dev).ToList()) Refresh(fan);
        }

        private static double? R1(double? v) { return v.HasValue ? Math.Round(v.Value, 1) : (double?)null; }

        private static IDictionary<string, object> ForecastItem(JObject f, bool daily)
        {
            var d = new Dictionary<string, object> { { "time", Str(f["datetime"]) }, { "condition", Str(f["condition"]) } };
            if (daily)
            {
                d["high"] = R1(Dbl(f["temperature"])); d["low"] = R1(Dbl(f["templow"]));
                d["precipitation"] = R1(Dbl(f["precipitation"])); d["precipitationProbability"] = Dbl(f["precipitation_probability"]);
            }
            else { d["temperature"] = R1(Dbl(f["temperature"])); d["precipitationProbability"] = Dbl(f["precipitation_probability"]); }
            return d;
        }

        private List<IDictionary<string, object>> Forecast(Dictionary<string, JArray> store, string eid, bool daily, int cap)
        {
            JArray a; var res = new List<IDictionary<string, object>>();
            if (store.TryGetValue(eid, out a)) foreach (var f in a.OfType<JObject>().Take(cap)) res.Add(ForecastItem(f, daily));
            return res;
        }

        private Entity BuildWeather(int id, string eid, JObject st, string name, string state)
        {
            string unit = Str(Attr(st, "temperature_unit"));
            return new Weather
            {
                Id = id, Name = name, Condition = state, Temperature = R1(Dbl(Attr(st, "temperature"))), Unit = unit != "" ? unit : "\u00b0" + _tempUnit,
                Humidity = Dbl(Attr(st, "humidity")), WindSpeed = R1(Dbl(Attr(st, "wind_speed"))), WindUnit = Str(Attr(st, "wind_speed_unit")),
                Pressure = R1(Dbl(Attr(st, "pressure"))), PressureUnit = Str(Attr(st, "pressure_unit")),
                Daily = Forecast(_daily, eid, true, MaxDaily), Hourly = Forecast(_hourly, eid, false, MaxHourly),
            };
        }

        private static readonly HashSet<string> AlarmStates = new HashSet<string>(StringComparer.Ordinal)
        { "disarmed", "armed_home", "armed_away", "armed_night", "armed_vacation", "armed_custom_bypass", "arming", "pending", "disarming", "triggered" };

        private Entity BuildAlarm(int id, string eid, JObject st, string name, string state)
        {
            int f = (int)(Dbl(Attr(st, "supported_features")) ?? 0);
            var modes = new List<string>();
            if ((f & AlarmAway) != 0) modes.Add("away"); if ((f & AlarmHome) != 0) modes.Add("home"); if ((f & AlarmNight) != 0) modes.Add("night");
            if ((f & AlarmVacation) != 0) modes.Add("vacation"); if ((f & AlarmCustomBypass) != 0) modes.Add("custom_bypass");
            string cf = Str(Attr(st, "code_format")); var req = Attr(st, "code_arm_required"); string by = Str(Attr(st, "changed_by"));
            bool known = AlarmStates.Contains(state);
            return new AlarmPanel
            {
                Id = id, Name = name, RoomId = RoomOf(eid), Online = known, State = known ? state : "unavailable",
                CodeFormat = cf == "number" || cf == "text" ? cf : null, CodeArmRequired = req == null || req.Type != JTokenType.Boolean || (bool)req,
                Modes = modes, ChangedBy = by == "" ? null : by,
            };
        }

        private Entity BuildMedia(int id, string eid, JObject st, string name, string state)
        {
            if (AreaOf(eid) == "") return null;
            int feat = (int)(Dbl(Attr(st, "supported_features")) ?? 0);
            var m = new MediaRoom { Id = id, Name = name, RoomId = RoomOf(eid) };
            m.Power = state != "off" && state != "standby" && state != "unavailable" && state != "unknown" && state != "";
            m.Volume = Dbl(Attr(st, "volume_level")) ?? 0; var mu = Attr(st, "is_volume_muted"); m.Muted = mu != null && mu.Type == JTokenType.Boolean && (bool)mu;
            m.CanVolume = (feat & FeatVolumeSet) != 0; m.CanMute = (feat & FeatVolumeMute) != 0;
            m.DeviceClass = Str(Attr(st, "device_class"));
            m.CanPower = (feat & (FeatTurnOn | FeatTurnOff)) != 0;
            m.CanGroup = (feat & FeatGrouping) != 0;
            m.CanVolumeStep = (feat & FeatVolumeStep) != 0;
            m.PlayerId = PlayerOf(eid);
            var used = new HashSet<int>(); var srcs = Attr(st, "source_list") as JArray;
            if (srcs != null && (feat & FeatSelectSource) != 0)
                foreach (var s in srcs)
                {
                    string sn = Str(s); if (sn == "") continue;
                    int sid = 1 + (HaIds.Hash(eid + "|" + sn) % 1000000000); while (!used.Add(sid)) sid++;
                    m.Sources.Add(new Source { Id = sid, Name = sn });
                }
            string cur = Str(Attr(st, "source")); var cs = m.Sources.FirstOrDefault(s => s.Name == cur); m.SourceId = cs == null ? 0 : cs.Id;
            var members = (Attr(st, "group_members") as JArray ?? new JArray()).Select(x => Str(x)).Where(x => x != "").ToList();
            m.GroupIdOverride = members.Count >= 2 ? "g" + _ids.Get("ent:" + members[0]) : "";
            return m;
        }

        private HashSet<string> _hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Entities that are not rooms' media devices because the host uses them as line-in sources (players.json kind "sonosLineIn").
        /// Removes their media rooms from the model now and keeps them out of every later rebuild.</summary>
        public void HideMediaEntities(IEnumerable<string> entityIds)
        {
            var set = new HashSet<string>(entityIds ?? new string[0], StringComparer.OrdinalIgnoreCase);
            lock (_gate)
            {
                _hidden = set;
                if (_loaded) Rebuild();
            }
        }

        private string PlayerOf(string eid) { string p; return _playerLinks.TryGetValue(eid, out p) ? p : null; }

        /// <summary>Tell the source which media_player entities are also configured players (entity id -> Player.Id). Replaces the previous links,
        /// updates the media rooms already in the model and applies to every later rebuild.</summary>
        public void LinkPlayers(IReadOnlyDictionary<string, string> entityToPlayerId)
        {
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (entityToPlayerId != null) foreach (var kv in entityToPlayerId) links[kv.Key] = kv.Value;
            lock (_gate)
            {
                _playerLinks = links;
                foreach (var room in _model.Media)
                {
                    string key; if (!_ids.TryKey(room.Id, out key)) continue;
                    var m = room.Clone(); m.PlayerId = PlayerOf(key.Substring(4));
                    _model.Upsert(m);
                }
            }
        }

        private static readonly string[] EntityKinds = { "light", "fan", "lock", "cover", "switch", "scene", "thermostat", "media", "camera", "alarm", "sensor", "weather" };

        /// <summary>Full rebuild of the model from the caches. Caller holds the lock.</summary>
        private void Rebuild()
        {
            foreach (var k in _states.Keys.OrderBy(x => x, StringComparer.Ordinal)) _ids.Get("ent:" + k);
            foreach (var a in _areaNames.Keys.OrderBy(x => x, StringComparer.Ordinal)) _ids.Get("area:" + a);
            var rooms = new Dictionary<int, Room>();
            var buckets = EntityKinds.ToDictionary(k => k, _ => new List<Entity>(), StringComparer.Ordinal);
            foreach (var kv in _states.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var e = Build(kv.Key, kv.Value); if (e == null) continue;
                List<Entity> bucket;
                if (buckets.TryGetValue(e.Kind, out bucket)) bucket.Add(e);
                if (!(e is Weather)) EnsureRoom(rooms, kv.Key);
            }
            Sync(rooms.Values.Cast<Entity>().ToList(), "room");
            foreach (var kind in EntityKinds) Sync(buckets[kind], kind);
        }

        private void EnsureRoom(Dictionary<int, Room> rooms, string eid)
        {
            int rid = RoomOf(eid); if (rooms.ContainsKey(rid)) return;
            string a = AreaOf(eid); rooms[rid] = new Room { Id = rid, Name = a == "" ? "Unassigned" : _areaNames[a] };
        }

        private IEnumerable<Entity> EntitiesOfKind(string kind)
        {
            switch (kind)
            {
                case "room": return _model.Rooms;
                case "light": return _model.Lights;
                case "fan": return _model.Fans;
                case "lock": return _model.Locks;
                case "cover": return _model.Covers;
                case "switch": return _model.Switches;
                case "scene": return _model.Scenes;
                case "media": return _model.Media;
                case "camera": return _model.Cameras;
                case "alarm": return _model.Alarms;
                case "sensor": return _model.Sensors;
                case "weather": return _model.Weather;
                default: return _model.Thermostats;
            }
        }

        private void Sync(List<Entity> list, string kind)
        {
            if (list.Count > 0) { _model.Replace(list); return; }
            foreach (var e in EntitiesOfKind(kind).ToList()) _model.Remove(e);
        }

        private static Entity StubForDomain(int id, string dom)
        {
            switch (dom)
            {
                case "light": case "switch": return new Light { Id = id };
                case "fan": return new Fan { Id = id };
                case "lock": return new Lock { Id = id };
                case "cover": return new Cover { Id = id };
                case "scene": case "script": case "button": case "input_button": return new Scene { Id = id };
                case "climate": return new Floorboard.Core.Climate.Thermostat { Id = id };
                case "media_player": return new MediaRoom { Id = id };
                case "camera": return new Camera { Id = id };
                case "alarm_control_panel": return new AlarmPanel { Id = id };
                case "binary_sensor": return new SecuritySensor { Id = id };
                case "weather": return new Weather { Id = id };
                default: return null;
            }
        }

        private void RemoveByDomain(int id, string dom, string eid)
        {
            if (dom == "switch") { _model.Remove(new Light { Id = id }); _model.Remove(new SwitchEntity { Id = id }); return; }
            if (dom == "input_boolean") { _model.Remove(new SwitchEntity { Id = id }); return; }
            var stub = StubForDomain(id, dom);
            if (stub != null) _model.Remove(stub);
            if (dom == "light") RefreshFansOfDevice(eid);
            if (dom == "camera") RefreshCameraNames(eid);
        }

        /// <summary>One entity changed: upsert or remove it. Caller holds the lock.</summary>
        private void Refresh(string eid)
        {
            RefreshDependentScenes(eid);
            JObject st; int id = _ids.Get("ent:" + eid); string dom = Domain(eid);
            if (dom == "sensor") { RefreshLocksOfDevice(eid); return; }   // not in the model itself, but a lock shows its battery
            if (dom == "binary_sensor") RefreshCamerasOfDevice(eid);        // detections of a camera, also from sensors that are not in the model
            if (!_states.TryGetValue(eid, out st)) { RemoveByDomain(id, dom, eid); return; }
            var e = Build(eid, st);
            if (e == null) { RemoveByDomain(id, dom, eid); return; }
            if (e is Weather) { _model.Upsert(e); return; }
            int rid = RoomOf(eid);
            if (_model.GetRoom(rid) == null) { var rooms = new Dictionary<int, Room>(); EnsureRoom(rooms, eid); _model.Upsert(rooms[rid]); }
            bool newLight = dom == "light" && _model.GetLight(e.Id) == null;
            var oldCam = dom == "camera" ? _model.Cameras.FirstOrDefault(c => c.Id == id) : null;
            if (dom == "switch") { if (e is Light) _model.Remove(new SwitchEntity { Id = id }); else _model.Remove(new Light { Id = id }); }   // a rename can turn a switch into a light
            _model.Upsert(e);
            if (newLight) RefreshFansOfDevice(eid);
            if (dom == "camera" && (oldCam == null || oldCam.Name != ((Camera)e).Name)) RefreshCameraNames(eid);
        }

        // ------------------------------------------------------------------ commands

        private async Task CallServiceAsync(string domain, string service, string entityId, JObject data, CancellationToken ct)
        {
            var c = _conn; if (c == null || !IsUp) throw new FloorboardException("Home Assistant is not connected");
            var cmd = new JObject { ["type"] = "call_service", ["domain"] = domain, ["service"] = service, ["service_data"] = data ?? new JObject(), ["target"] = new JObject { ["entity_id"] = entityId } };
            await c.CallAsync(cmd, ct).ConfigureAwait(false);
        }

        private string EntityOf(int id, params string[] domains)
        {
            string k; if (!_ids.TryKey(id, out k) || !k.StartsWith("ent:", StringComparison.Ordinal)) throw new FloorboardException("unknown entity " + id);
            string eid = k.Substring(4); if (!domains.Contains(Domain(eid))) throw new FloorboardException("entity " + id + " is not a " + string.Join("/", domains));
            return eid;
        }

        private JObject StateOf(string eid) { lock (_gate) { JObject s; _states.TryGetValue(eid, out s); return s; } }

        public async Task SetLightLevelAsync(int id, double level01, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "light", "switch"); level01 = Math.Max(0, Math.Min(1, level01));
            if (Domain(e) == "switch") { await CallServiceAsync("switch", level01 > 0 ? "turn_on" : "turn_off", e, null, ct).ConfigureAwait(false); return; }
            if (level01 <= 0) await CallServiceAsync("light", "turn_off", e, null, ct).ConfigureAwait(false);
            else if (!IsDimmable(StateOf(e))) await CallServiceAsync("light", "turn_on", e, null, ct).ConfigureAwait(false);
            else await CallServiceAsync("light", "turn_on", e, new JObject { ["brightness_pct"] = Math.Max(1, (int)Math.Round(level01 * 100)) }, ct).ConfigureAwait(false);
        }
        public Task LightOnAsync(int id, CancellationToken ct = default(CancellationToken)) { string e = EntityOf(id, "light", "switch"); return CallServiceAsync(Domain(e), "turn_on", e, null, ct); }
        public Task LightOffAsync(int id, CancellationToken ct = default(CancellationToken)) { string e = EntityOf(id, "light", "switch"); return CallServiceAsync(Domain(e), "turn_off", e, null, ct); }

        public Task FanPowerAsync(int id, bool on, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("fan", on ? "turn_on" : "turn_off", EntityOf(id, "fan"), null, ct); }
        public Task FanSpeedAsync(int id, int percentage, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "fan"); percentage = Math.Max(0, Math.Min(100, percentage));
            if (percentage <= 0) return CallServiceAsync("fan", "turn_off", e, null, ct);
            return CallServiceAsync("fan", "set_percentage", e, new JObject { ["percentage"] = percentage }, ct);
        }
        public Task FanPresetAsync(int id, string presetMode, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("fan", "set_preset_mode", EntityOf(id, "fan"), new JObject { ["preset_mode"] = presetMode }, ct); }
        public Task FanOscillateAsync(int id, bool oscillating, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("fan", "oscillate", EntityOf(id, "fan"), new JObject { ["oscillating"] = oscillating }, ct); }
        public Task FanDirectionAsync(int id, string direction, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("fan", "set_direction", EntityOf(id, "fan"), new JObject { ["direction"] = direction }, ct); }

        private int Features(string e) { var s = StateOf(e); return s == null ? 0 : (int)(Dbl(Attr(s, "supported_features")) ?? 0); }

        public Task MediaPowerAsync(int id, bool on, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "media_player"); int f = Features(e);
            string svc = on ? ((f & FeatTurnOn) != 0 ? "turn_on" : "media_play") : ((f & FeatTurnOff) != 0 ? "turn_off" : "media_pause");
            return CallServiceAsync("media_player", svc, e, null, ct);
        }

        public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "media_player"); var m = _model.GetMedia(id); var s = m == null ? null : m.Sources.FirstOrDefault(x => x.Id == sourceId);
            if (s == null) throw new FloorboardException("unknown source " + sourceId);
            return CallServiceAsync("media_player", "select_source", e, new JObject { ["source"] = s.Name }, ct);
        }

        public Task SetVolumeAsync(int id, double volume01, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("media_player", "volume_set", EntityOf(id, "media_player"), new JObject { ["volume_level"] = Math.Round(Math.Max(0, Math.Min(1, volume01)), 3) }, ct); }
        public Task VolumeStepAsync(int id, bool up, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("media_player", up ? "volume_up" : "volume_down", EntityOf(id, "media_player"), null, ct); }
        public Task MuteAsync(int id, CancellationToken ct = default(CancellationToken)) { return Mute(id, true, ct); }
        public Task UnmuteAsync(int id, CancellationToken ct = default(CancellationToken)) { return Mute(id, false, ct); }
        private Task Mute(int id, bool m, CancellationToken ct) { return CallServiceAsync("media_player", "volume_mute", EntityOf(id, "media_player"), new JObject { ["is_volume_muted"] = m }, ct); }

        public Task SetSetpointAsync(int id, string which, double value, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "climate"); which = which ?? ""; var st = StateOf(e);
            var data = new JObject();
            if (which == "heat" || which == "cool")
            {
                double? lo = st == null ? null : Dbl(Attr(st, "target_temp_low")), hi = st == null ? null : Dbl(Attr(st, "target_temp_high"));
                if (which == "heat") { data["target_temp_low"] = value; data["target_temp_high"] = hi ?? value; } else { data["target_temp_low"] = lo ?? value; data["target_temp_high"] = value; }
            }
            else data["temperature"] = value;
            return CallServiceAsync("climate", "set_temperature", e, data, ct);
        }
        public Task SetModeAsync(int id, string mode, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("climate", "set_hvac_mode", EntityOf(id, "climate"), new JObject { ["hvac_mode"] = mode }, ct); }

        // security: the code goes to Home Assistant and nowhere else (not into logs, exceptions, status or broadcasts)

        public async Task ArmAsync(int id, string mode, string code, CancellationToken ct = default(CancellationToken))
        {
            if (!_o.AllowArm) throw new FloorboardException("arming from the panel is disabled (security.allowArm is false)");
            string e = EntityOf(id, "alarm_control_panel"); var a = _model.Alarms.FirstOrDefault(x => x.Id == id);
            if (!ArmModes.Contains(mode ?? "") || a == null || !a.Modes.Contains(mode)) throw new FloorboardException("the alarm does not support mode " + mode);
            await AlarmServiceAsync("alarm_arm_" + mode, e, code, ct).ConfigureAwait(false);
        }

        public async Task DisarmAsync(int id, string code, CancellationToken ct = default(CancellationToken))
        {
            if (!_o.AllowDisarm) throw new FloorboardException("disarming from the panel is disabled (security.allowDisarm is false)");
            await AlarmServiceAsync("alarm_disarm", EntityOf(id, "alarm_control_panel"), code, ct).ConfigureAwait(false);
        }

        private async Task AlarmServiceAsync(string service, string entityId, string code, CancellationToken ct)
        {
            var data = new JObject(); bool hasCode = !string.IsNullOrEmpty(code); if (hasCode) data["code"] = code;
            try { await CallServiceAsync("alarm_control_panel", service, entityId, data, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {   // keep HA's message (wrong code...) but make sure the code itself cannot travel with it
                string m = ex.Message ?? "failed"; if (hasCode) m = m.Replace(code, "***");
                throw new FloorboardException(m);
            }
        }

        // cameras: snapshot and MJPEG are fetched here so the token never leaves this object

        public bool TryResolveCamera(int id, out string entityId)
        {
            entityId = null; string k;
            if (!_ids.TryKey(id, out k) || !k.StartsWith("ent:camera.", StringComparison.Ordinal)) return false;
            if (!_model.Cameras.Any(c => c.Id == id)) return false;
            entityId = k.Substring(4); return true;
        }

        public Task<CameraResponse> OpenCameraAsync(string entityId, bool stream, CancellationToken ct)
        {
            string path = (stream ? "/api/camera_proxy_stream/" : "/api/camera_proxy/") + Uri.EscapeDataString(entityId);
            if (_o.CameraOpen != null) return _o.CameraOpen(path, stream, ct);
            return OpenHttpAsync(path, stream, ct);
        }

        private async Task<CameraResponse> OpenHttpAsync(string path, bool stream, CancellationToken ct)
        {
            var uri = new Uri(_o.Url.TrimEnd('/') + path);
            SelfSignedTrust.Trust(uri.Host);
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(uri);
            req.Method = "GET"; req.KeepAlive = false; req.Timeout = 15000; req.ReadWriteTimeout = stream ? 30000 : 15000;
            req.Headers["Authorization"] = "Bearer " + _o.Token;
            using (ct.Register(() => { try { req.Abort(); } catch (Exception) { } }))
            {
                System.Net.HttpWebResponse resp;
                try { resp = (System.Net.HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false); }
                catch (System.Net.WebException we) when (we.Response is System.Net.HttpWebResponse) { resp = (System.Net.HttpWebResponse)we.Response; }
                return new CameraResponse { Status = (int)resp.StatusCode, ContentType = resp.ContentType ?? "", Body = resp.GetResponseStream(), OnDispose = () => resp.Close() };
            }
        }

        // groups: HA group_members, first member is the leader

        private List<string> MembersOf(string eid) { var s = StateOf(eid); return s == null ? new List<string>() : (Attr(s, "group_members") as JArray ?? new JArray()).Select(x => Str(x)).Where(x => x != "").ToList(); }

        public Task JoinAsync(int id, int targetId, CancellationToken ct = default(CancellationToken))
        {
            string me = EntityOf(id, "media_player"), target = EntityOf(targetId, "media_player");
            var tm = MembersOf(target); string leader = tm.Count >= 2 ? tm[0] : target;
            if (me == leader || tm.Contains(me) && tm.Count >= 2) return Task.FromResult(0);   // already in that group
            return CallServiceAsync("media_player", "join", leader, new JObject { ["group_members"] = new JArray(me) }, ct);
        }

        public async Task LeaveAsync(int id, CancellationToken ct = default(CancellationToken))
        {
            string me = EntityOf(id, "media_player"); if (MembersOf(me).Count < 2) return;
            await CallServiceAsync("media_player", "unjoin", me, null, ct).ConfigureAwait(false);
        }

        public async Task GroupVolumeAsync(string groupId, double volume01, CancellationToken ct = default(CancellationToken))
        {
            var members = _model.Media.Where(m => m.GroupId == groupId && m.GroupId != "").ToList();
            if (members.Count == 0) throw new FloorboardException("unknown group " + groupId);
            foreach (var m in members) if (m.CanVolume) await SetVolumeAsync(m.Id, volume01, ct).ConfigureAwait(false);
        }
    }
}
