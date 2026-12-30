using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Active scenes (STATE-BUS v1.27). Home Assistant does not say whether a scene is active, so the contents of scenes made in its scene editor are read
    /// and compared with the current states. The entity state of a scene is the time it was last activated.</summary>
    public sealed partial class HaSource
    {
        private const double BrightnessTolerance = 13, KelvinTolerance = 150, HueTolerance = 15, SaturationTolerance = 10, PercentTolerance = 5, TemperatureTolerance = 0.5;
        private static readonly TimeSpan SceneConfigTimeout = TimeSpan.FromSeconds(5);
        private static readonly HashSet<string> RestStates = new HashSet<string>(StringComparer.Ordinal) { "off", "closed", "locked", "standby", "idle" };

        // all under _gate
        private Dictionary<string, Dictionary<string, JObject>> _sceneSpecs = new Dictionary<string, Dictionary<string, JObject>>(StringComparer.Ordinal);   // scene -> entity -> wanted state
        private Dictionary<string, HashSet<string>> _sceneMembers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);                         // entity -> scenes that set it
        private bool _sceneConfigForbidden;   // Home Assistant refused the token: do not ask again on this connection
        private int _sceneFetch;              // number of the newest read; an older one stops

        /// <summary>When a scene.* was last activated, epoch milliseconds; 0 when never, unknown or not a scene.*.</summary>
        private static long SceneLastTriggeredMs(string eid, JObject st)
        {
            DateTimeOffset d;
            return Domain(eid) == "scene" && DateTimeOffset.TryParse(Str(st["state"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d) ? Math.Max(0, d.ToUnixTimeMilliseconds()) : 0;
        }

        // ---- reading the scene editor's configs ----

        /// <summary>Reads the config of every exposed editor scene. Runs next to the live connection, never throws. A scene without a readable config is just never active.</summary>
        private async Task FetchSceneConfigsAsync(CancellationToken ct)
        {
            int run; var todo = new List<KeyValuePair<string, string>>();
            lock (_gate)
            {
                if (_sceneConfigForbidden) return;
                run = ++_sceneFetch;
                foreach (var kv in _states)
                {
                    if (Domain(kv.Key) != "scene" || KindOf(kv.Key, kv.Value) == null) continue;
                    var id = Attr(kv.Value, "id");
                    if (id != null && id.Type == JTokenType.String && ((string)id).Trim() != "") todo.Add(new KeyValuePair<string, string>(kv.Key, (string)id));
                }
            }
            var specs = new Dictionary<string, Dictionary<string, JObject>>(StringComparer.Ordinal);
            try
            {
                foreach (var t in todo)
                {
                    var res = await FetchSceneConfigAsync(t.Value, ct).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (run != _sceneFetch) return;   // reloaded or reconnected meanwhile
                        if (res.Item1 == 401 || res.Item1 == 403) { _sceneConfigForbidden = true; specs.Clear(); }
                    }
                    if (res.Item1 == 401 || res.Item1 == 403) { _log("INFO ha scene config unavailable (token lacks admin rights); active scene detection disabled"); break; }
                    if (res.Item1 != 200) continue;   // made in YAML or by an integration
                    var spec = ParseSceneSpec(res.Item2); if (spec.Count > 0) specs[t.Key] = spec;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {   // one failure ends the read (the next would most likely wait for a timeout too); what was known before stays
                _log("WARN ha scene config: " + (ex is OperationCanceledException ? "no answer in time" : ex.GetType().Name + " " + ex.Message));
                lock (_gate)
                {
                    if (run != _sceneFetch) return;
                    foreach (var t in todo) { Dictionary<string, JObject> old; if (!specs.ContainsKey(t.Key) && _sceneSpecs.TryGetValue(t.Key, out old)) specs[t.Key] = old; }
                }
            }
            lock (_gate) if (run == _sceneFetch) SetSceneSpecs(specs);
        }

        /// <summary>(HTTP status, body) of one scene config. Gives up after <see cref="SceneConfigTimeout"/>.</summary>
        private async Task<Tuple<int, string>> FetchSceneConfigAsync(string configId, CancellationToken ct)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(SceneConfigTimeout);
                if (_o.SceneConfigFetch != null) return await _o.SceneConfigFetch(configId, cts.Token).ConfigureAwait(false);
                var uri = new Uri(_o.Url.TrimEnd('/') + "/api/config/scene/config/" + Uri.EscapeDataString(configId));
                SelfSignedTrust.Trust(uri.Host);
                var req = (HttpWebRequest)WebRequest.Create(uri);
                req.Method = "GET"; req.KeepAlive = false; req.Timeout = req.ReadWriteTimeout = (int)SceneConfigTimeout.TotalMilliseconds;
                req.Headers["Authorization"] = "Bearer " + _o.Token;
                using (cts.Token.Register(() => { try { req.Abort(); } catch (Exception) { } }))   // HttpWebRequest.Timeout does not apply to async calls
                {
                    try
                    {
                        HttpWebResponse resp;
                        try { resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false); }
                        catch (WebException we) when (we.Response is HttpWebResponse) { resp = (HttpWebResponse)we.Response; }
                        using (resp)
                        using (var r = new StreamReader(resp.GetResponseStream()))
                            return Tuple.Create((int)resp.StatusCode, resp.StatusCode == HttpStatusCode.OK ? await r.ReadToEndAsync().ConfigureAwait(false) : "");
                    }
                    catch (Exception) when (cts.IsCancellationRequested) { throw new OperationCanceledException(cts.Token); }
                }
            }
        }

        private static Dictionary<string, JObject> ParseSceneSpec(string json)
        {
            try { return SceneSpecOf(JObject.Parse(json)); } catch (Newtonsoft.Json.JsonException) { return new Dictionary<string, JObject>(); }
        }

        /// <summary>The entities of a scene config. Home Assistant also allows a bare state ("light.a": "on", or true) in place of an object.</summary>
        private static Dictionary<string, JObject> SceneSpecOf(JObject config)
        {
            var spec = new Dictionary<string, JObject>(StringComparer.Ordinal); var ents = config == null ? null : config["entities"] as JObject;
            if (ents != null)
                foreach (var p in ents.Properties())
                    spec[p.Name] = p.Value as JObject ?? new JObject { ["state"] = p.Value };
            return spec;
        }

        /// <summary>Sets the contents of one scene (a config as the scene editor stores it; null or no entities forgets it) and updates the model. Public for tests and for hosts that feed HA data themselves.</summary>
        public void ApplySceneConfig(string sceneEntityId, JObject configJson)
        {
            var spec = SceneSpecOf(configJson);
            lock (_gate)
            {
                var specs = new Dictionary<string, Dictionary<string, JObject>>(_sceneSpecs, StringComparer.Ordinal);
                if (spec.Count > 0) specs[sceneEntityId] = spec; else specs.Remove(sceneEntityId);
                SetSceneSpecs(specs);
            }
        }

        /// <summary>Replaces all specs and updates the scenes in the model. Caller holds the lock.</summary>
        private void SetSceneSpecs(Dictionary<string, Dictionary<string, JObject>> specs)
        {
            var touched = _sceneSpecs.Keys.Union(specs.Keys).ToList();
            _sceneSpecs = specs; _sceneMembers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var s in specs)
                foreach (var member in s.Value.Keys)
                {
                    HashSet<string> scenes; if (!_sceneMembers.TryGetValue(member, out scenes)) _sceneMembers[member] = scenes = new HashSet<string>(StringComparer.Ordinal);
                    scenes.Add(s.Key);
                }
            foreach (var eid in touched) UpdateScene(eid);
        }

        /// <summary>An entity changed or vanished: the scenes that set it may have become active or inactive. Caller holds the lock.</summary>
        private void RefreshDependentScenes(string memberEid)
        {
            HashSet<string> scenes; if (_sceneMembers.TryGetValue(memberEid, out scenes)) foreach (var eid in scenes) UpdateScene(eid);
        }

        /// <summary>Rebuilds a scene that is already in the model. Does not go through Refresh: a scene can contain scenes, even itself.</summary>
        private void UpdateScene(string eid)
        {
            JObject st; int id = _ids.Get("ent:" + eid);
            if (!_states.TryGetValue(eid, out st) || !_model.Scenes.Any(s => s.Id == id)) return;
            var e = Build(eid, st); if (e != null) _model.Upsert(e);
        }

        // ---- matching ----

        /// <summary>True when every entity of the scene is as the scene sets it, within small tolerances. Caller holds the lock.</summary>
        private bool IsSceneActive(string sceneEid)
        {
            Dictionary<string, JObject> spec;
            if (Domain(sceneEid) != "scene" || !_sceneSpecs.TryGetValue(sceneEid, out spec) || spec.Count == 0) return false;
            foreach (var kv in spec) { JObject cur; if (!_states.TryGetValue(kv.Key, out cur) || !MemberMatches(Domain(kv.Key), kv.Value, cur)) return false; }
            return true;
        }

        private static string StateText(JToken t)
        {
            if (t != null && t.Type == JTokenType.Boolean) return (bool)t ? "on" : "off";   // unquoted on/off in YAML
            return Str(t).Trim().ToLowerInvariant();
        }

        private static bool MemberMatches(string domain, JObject want, JObject cur)
        {
            string target = StateText(want["state"]), now = StateText(cur["state"]);
            if (target == "" ? now == "unavailable" : target != now) return false;
            if (RestStates.Contains(target)) return true;
            switch (domain)
            {
                case "light": return target != "on" || LightMatches(want, cur);
                case "cover": return Near(want["current_position"] ?? want["position"], Attr(cur, "current_position"), PercentTolerance) && Near(want["current_tilt_position"] ?? want["tilt_position"], Attr(cur, "current_tilt_position"), PercentTolerance);
                case "fan": return target != "on" || Near(want["percentage"], Attr(cur, "percentage"), PercentTolerance);
                case "climate": return new[] { "temperature", "target_temp_high", "target_temp_low" }.All(k => Near(want[k], Attr(cur, k), TemperatureTolerance));
                default: return true;
            }
        }

        /// <summary>Brightness, then the one thing that sets the colour: the effect, else the colour temperature, else hue and saturation.</summary>
        private static bool LightMatches(JObject want, JObject cur)
        {
            if (!Near(want["brightness"], Attr(cur, "brightness"), BrightnessTolerance)) return false;
            string effect = Str(want["effect"]).Trim();
            if (effect != "" && !effect.Equals("none", StringComparison.OrdinalIgnoreCase) && !effect.Equals("off", StringComparison.OrdinalIgnoreCase))
                return string.Equals(effect, Str(Attr(cur, "effect")).Trim(), StringComparison.OrdinalIgnoreCase);
            if (Dbl(want["color_temp_kelvin"]).HasValue) return Near(want["color_temp_kelvin"], Attr(cur, "color_temp_kelvin"), KelvinTolerance);
            double[] a = HsPair(want["hs_color"]), b = HsPair(Attr(cur, "hs_color"));
            if (a == null) return true;
            if (b == null) return false;
            double hue = Math.Abs(a[0] - b[0]) % 360;
            return Math.Min(hue, 360 - hue) <= HueTolerance && Math.Abs(a[1] - b[1]) <= SaturationTolerance;
        }

        /// <summary>True when the scene does not set the value, or the current one is a number close enough to it.</summary>
        private static bool Near(JToken want, JToken cur, double tolerance)
        {
            double? w = Dbl(want), c = Dbl(cur);
            return !w.HasValue || c.HasValue && Math.Abs(c.Value - w.Value) <= tolerance;
        }

        private static double[] HsPair(JToken t)
        {
            var a = t as JArray; if (a == null || a.Count != 2) return null;
            double? h = Dbl(a[0]), s = Dbl(a[1]); return h.HasValue && s.HasValue ? new[] { h.Value, s.Value } : null;
        }
    }
}
