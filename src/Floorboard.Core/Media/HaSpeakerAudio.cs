using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>One sound setting of a speaker as the panel sees it (STATE-BUS v1.24, player prop "audio").</summary>
    public sealed class PlayerAudioSetting
    {
        public const string Bool = "bool", Number = "number", Select = "select";
        public string Key = "", Label = "", Type = Bool;
        /// <summary>bool, double or string, by <see cref="Type"/>.</summary>
        public object Value;
        /// <summary>Only for numbers.</summary>
        public double? Min, Max, Step;
        /// <summary>Only for selects.</summary>
        public List<string> Options;

        public PlayerAudioSetting Clone() { var c = (PlayerAudioSetting)MemberwiseClone(); c.Options = Options == null ? null : new List<string>(Options); return c; }

        public JObject ToJson()
        {
            var j = new JObject { ["key"] = Key, ["label"] = Label, ["type"] = Type, ["value"] = Value == null ? JValue.CreateNull() : JToken.FromObject(Value) };
            if (Min.HasValue) j["min"] = Min.Value;
            if (Max.HasValue) j["max"] = Max.Value;
            if (Step.HasValue) j["step"] = Step.Value;
            if (Options != null) j["options"] = new JArray(Options);
            return j;
        }
    }

    /// <summary>
    /// The sound settings (bass, night sound, subwoofer...) of one Home Assistant speaker. They are separate number / switch / select entities; the ones that belong to the
    /// speaker are found by <b>device_id</b> in the entity registry, never by name (their names are often generic, for example number.unnamed_room_bass), and only the
    /// settings of <see cref="Known"/> are offered. Their states are watched on the shared <see cref="IHaLink"/>.
    /// </summary>
    public sealed class HaSpeakerAudio
    {
        private sealed class Def
        {
            public readonly string Key, Label, Domain; public readonly string[] Ids;
            public Def(string key, string label, string domain, params string[] ids) { Key = key; Label = label; Domain = domain; Ids = ids; }
        }

        /// <summary>The allowlist, in display order. Ids are translation keys / unique id endings; the extra ones are what Home Assistant's Sonos integration calls the setting.</summary>
        private static readonly Def[] Known =
        {
            new Def("bass", "Bass", "number", "bass"),
            new Def("treble", "Treble", "number", "treble"),
            new Def("balance", "Balance", "number", "balance"),
            new Def("sub_gain", "Sub level", "number", "sub_gain"),
            new Def("surround_level", "TV surround", "number", "surround_level"),
            new Def("music_surround_level", "Music surround", "number", "music_surround_level"),
            new Def("loudness", "Loudness", "switch", "loudness"),
            new Def("night_sound", "Night sound", "switch", "night_sound", "night_mode"),
            new Def("speech_enhancement", "Speech enhancement", "switch", "speech_enhancement", "dialog_level"),
            new Def("speech_enhancement", "Speech enhancement", "select", "speech_enhancement", "speech_dialog_level", "dialog_level"),
            new Def("subwoofer_enabled", "Subwoofer", "switch", "subwoofer_enabled", "sub_enabled"),
            new Def("surround_enabled", "Surround", "switch", "surround_enabled"),
            new Def("crossfade", "Crossfade", "switch", "crossfade", "cross_fade"),
        };

        private sealed class Item { public string Key, Label, Domain, EntityId; public int Order; public JObject State; public IDisposable Watch; }

        private readonly IHaLink _link; private readonly string _entityId; private readonly Action _changed; private readonly Action<string> _log;
        private readonly object _gate = new object();
        private List<Item> _items = new List<Item>();
        private int _generation;

        /// <param name="changed">Called, never under a lock of this object, when <see cref="Current"/> may have changed.</param>
        public HaSpeakerAudio(IHaLink link, string entityId, Action changed, Action<string> log = null)
        {
            _link = link; _entityId = entityId; _changed = changed ?? (() => { }); _log = log ?? (s => { });
        }

        // ------------------------------------------------------------------ discovery
        /// <summary>Find the settings again (after every connect). Runs in the background; a failure leaves the speaker without settings.</summary>
        public void Discover() { var ignored = DiscoverAsync(); }

        public async Task DiscoverAsync()
        {
            int gen = Reset();
            try
            {
                var found = Match(await RegistryAsync(_link).ConfigureAwait(false), _entityId);
                foreach (var it in found)
                {
                    var item = it;
                    var w = _link.Watch(item.EntityId, st => OnState(gen, item, st));
                    bool stale; lock (_gate) { stale = gen != _generation; if (!stale) { item.Watch = w; _items.Add(item); } }
                    if (stale) { w.Dispose(); return; }
                }
                if (found.Count > 0) _changed();
            }
            catch (Exception ex) { _log("sound settings: " + ex.Message); }
        }

        /// <summary>Forget everything and stop watching (session lost, player stopped).</summary>
        public void Clear() { Reset(); }

        private int Reset()
        {
            List<Item> old; int gen;
            lock (_gate) { old = _items; _items = new List<Item>(); gen = ++_generation; }
            foreach (var i in old) { try { i.Watch.Dispose(); } catch (Exception) { } }
            return gen;
        }

        private void OnState(int gen, Item item, JObject st)
        {
            bool listed;
            lock (_gate) { if (gen != _generation) return; item.State = st; listed = _items.Contains(item); }
            if (listed) _changed();   // the first state arrives while discovery still runs: reported once at its end
        }

        private static string Str(JToken t) { return t == null || t.Type != JTokenType.String ? "" : (string)t ?? ""; }

        private static List<Item> Match(JArray registry, string primary)
        {
            var res = new List<Item>();
            var own = registry.OfType<JObject>().FirstOrDefault(e => string.Equals(Str(e["entity_id"]), primary, StringComparison.OrdinalIgnoreCase));
            string device = own == null ? "" : Str(own["device_id"]);
            if (device == "") return res;
            foreach (var e in registry.OfType<JObject>().Where(x => Str(x["device_id"]) == device && Str(x["disabled_by"]) == "").OrderBy(x => Str(x["entity_id"]), StringComparer.Ordinal))
            {
                string id = Str(e["entity_id"]); int order = DefOf(e, id); if (order < 0) continue;
                var d = Known[order];
                if (res.Any(x => x.Order == order)) continue;
                res.Add(new Item { Key = d.Key, Label = d.Label, Domain = d.Domain, EntityId = id, Order = order });
            }
            // some soundbars have both an on/off switch and a level for speech enhancement: each needs its own key
            if (res.Any(x => x.Key == "speech_enhancement" && x.Domain == "switch"))
                foreach (var x in res.Where(x => x.Key == "speech_enhancement" && x.Domain == "select")) { x.Key = "speech_enhancement_level"; x.Label = "Speech enhancement level"; }
            return res.OrderBy(x => x.Order).ToList();
        }

        /// <summary>Index in <see cref="Known"/>, or -1. translation_key first, then the ending of unique_id, then of the entity id.</summary>
        private static int DefOf(JObject entry, string entityId)
        {
            int dot = entityId.IndexOf('.'); if (dot < 0) return -1;
            string domain = entityId.Substring(0, dot).ToLowerInvariant(), tk = Str(entry["translation_key"]);
            for (int i = 0; i < Known.Length; i++) if (Known[i].Domain == domain && Known[i].Ids.Contains(tk, StringComparer.OrdinalIgnoreCase)) return i;
            foreach (var text in new[] { Str(entry["unique_id"]), entityId.Substring(dot + 1) })
            {
                int best = -1, len = 0;   // the longest ending wins: music_surround_level also ends in surround_level
                for (int i = 0; i < Known.Length; i++)
                    if (Known[i].Domain == domain)
                        foreach (var k in Known[i].Ids) if (k.Length > len && EndsWithWord(text, k)) { best = i; len = k.Length; }
                if (best >= 0) return best;
            }
            return -1;
        }

        private static bool EndsWithWord(string text, string word)
        {
            if (!text.EndsWith(word, StringComparison.OrdinalIgnoreCase)) return false;
            return text.Length == word.Length || !char.IsLetterOrDigit(text[text.Length - word.Length - 1]);
        }

        // every player of a session asks for the same (large) list right after a connect: they share one request
        private sealed class RegistryFetch { public Task<JArray> Task; public DateTime At; }
        private static readonly ConditionalWeakTable<IHaLink, RegistryFetch> Fetches = new ConditionalWeakTable<IHaLink, RegistryFetch>();

        private static Task<JArray> RegistryAsync(IHaLink link)
        {
            var f = Fetches.GetOrCreateValue(link);
            lock (f)
            {
                bool usable = f.Task != null && !f.Task.IsFaulted && !f.Task.IsCanceled && DateTime.UtcNow - f.At < TimeSpan.FromSeconds(2);
                if (!usable) { f.At = DateTime.UtcNow; f.Task = FetchAsync(link); }
                return f.Task;
            }
        }

        private static async Task<JArray> FetchAsync(IHaLink link)
        {
            var r = await link.CallAsync(new JObject { ["type"] = "config/entity_registry/list" }, CancellationToken.None).ConfigureAwait(false);
            return r as JArray ?? new JArray();
        }

        // ------------------------------------------------------------------ values
        /// <summary>The settings that have a value now, in display order; null when there are none.</summary>
        public List<PlayerAudioSetting> Current()
        {
            lock (_gate)
            {
                var l = _items.Select(Map).Where(x => x != null).ToList();
                return l.Count == 0 ? null : l;
            }
        }

        private static double? Num(JToken t)
        {
            if (t == null) return null;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t;
            double d; return t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d) ? d : (double?)null;
        }

        /// <summary>null while the entity is missing, unavailable or has no usable value.</summary>
        private static PlayerAudioSetting Map(Item i)
        {
            if (i.State == null) return null;
            string s = Str(i.State["state"]); var a = i.State["attributes"] as JObject ?? new JObject();
            if (s == "" || s == "unavailable" || s == "unknown") return null;
            var p = new PlayerAudioSetting { Key = i.Key, Label = i.Label };
            if (i.Domain == "switch")
            {
                if (s != "on" && s != "off") return null;
                p.Type = PlayerAudioSetting.Bool; p.Value = s == "on"; return p;
            }
            if (i.Domain == "number")
            {
                double? v = Num(i.State["state"]), min = Num(a["min"]), max = Num(a["max"]), step = Num(a["step"]);
                if (!v.HasValue || !min.HasValue || !max.HasValue || max.Value <= min.Value) return null;
                p.Type = PlayerAudioSetting.Number; p.Value = v.Value; p.Min = min; p.Max = max; p.Step = step.HasValue && step.Value > 0 ? step : 1; return p;
            }
            var opts = (a["options"] as JArray ?? new JArray()).Select(Str).Where(x => x != "").ToList();
            if (opts.Count == 0) return null;
            p.Type = PlayerAudioSetting.Select; p.Value = s; p.Options = opts; return p;
        }

        /// <summary>Sets one setting after checking it against what the speaker reports. Throws <see cref="MediaException"/> for an unknown key or a bad value.</summary>
        public Task SetAsync(string key, JToken value, CancellationToken ct)
        {
            string entity = null; PlayerAudioSetting s = null;
            lock (_gate)
            {
                var it = _items.FirstOrDefault(x => x.Key == key);
                if (it != null) { entity = it.EntityId; s = Map(it); }
            }
            if (s == null) throw new MediaException("sound setting " + Clip(key) + " is not available");
            switch (s.Type)
            {
                case PlayerAudioSetting.Bool:
                    if (value == null || value.Type != JTokenType.Boolean) throw new MediaException(s.Label + " must be true or false");
                    return Call(entity, "switch", (bool)value ? "turn_on" : "turn_off", new JObject(), ct);
                case PlayerAudioSetting.Number:
                    double? v = value == null || value.Type == JTokenType.String ? null : Num(value);
                    if (!v.HasValue || !(v.Value >= s.Min.Value && v.Value <= s.Max.Value))
                        throw new MediaException(s.Label + " must be " + s.Min.Value.ToString(CultureInfo.InvariantCulture) + ".." + s.Max.Value.ToString(CultureInfo.InvariantCulture));
                    return Call(entity, "number", "set_value", new JObject { ["value"] = v.Value }, ct);
                default:
                    string o = Str(value);
                    if (!s.Options.Contains(o)) throw new MediaException(s.Label + " must be one of " + string.Join(", ", s.Options));
                    return Call(entity, "select", "select_option", new JObject { ["option"] = o }, ct);
            }
        }

        private static string Clip(string s) { s = s ?? ""; return s.Length > 40 ? s.Substring(0, 40) : s; }

        private Task Call(string entity, string domain, string service, JObject data, CancellationToken ct)
        {
            return _link.CallAsync(new JObject { ["type"] = "call_service", ["domain"] = domain, ["service"] = service, ["service_data"] = data, ["target"] = new JObject { ["entity_id"] = entity } }, ct);
        }
    }
}
