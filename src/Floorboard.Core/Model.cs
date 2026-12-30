using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core
{
    public sealed class Delta
    {
        public string Kind; public int Id; public string Prop; public object Value;
        public override string ToString() { return Kind + " " + Id + " " + Prop + "=" + (Value == null ? "null" : Value.ToString()); }
    }

    public abstract class Entity
    {
        public int Id;
        public abstract string Kind { get; }
        /// <summary>Property name -> plain value (string, bool, double, int or list), the unit of change detection.</summary>
        public abstract IDictionary<string, object> Props();
    }

    public sealed class Room : Entity
    {
        public string Name = "";
        public override string Kind { get { return "room"; } }
        public override IDictionary<string, object> Props() { return new Dictionary<string, object> { { "name", Name } }; }
    }

    public sealed class Light : Entity
    {
        public string Name = ""; public int RoomId; public double Level; public bool On; public bool Online = true;
        /// <summary>False for on/off only lights and switches (STATE-BUS v1.17).</summary>
        public bool Dimmable = true;
        /// <summary>STATE-BUS v1.23: supported colour modes ("ct", "hs"), Kelvin bounds/value, HS pair [hue 0..360, sat 0..100], and effects.</summary>
        public List<string> ColorModes = new List<string>();
        public int? Kelvin, KelvinMin, KelvinMax;
        public double[] Hs;
        public string Effect = "";
        public List<string> Effects = new List<string>();
        public override string Kind { get { return "light"; } }
        public Light Clone()
        {
            var c = (Light)MemberwiseClone();
            c.ColorModes = new List<string>(ColorModes ?? new List<string>());
            c.Effects = new List<string>(Effects ?? new List<string>());
            c.Hs = Hs == null ? null : (double[])Hs.Clone();
            return c;
        }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "level", Level }, { "on", On }, { "online", Online }, { "dimmable", Dimmable },
                { "colorModes", new List<string>(ColorModes ?? new List<string>()) },
                { "kelvin", Kelvin }, { "kelvinMin", KelvinMin }, { "kelvinMax", KelvinMax },
                { "hs", Hs == null ? null : (object)new List<double>(Hs) },
                { "effect", Effect ?? "" }, { "effects", new List<string>(Effects ?? new List<string>()) },
            };
        }
    }

    /// <summary>Opt-in non-light switch, outlet or input_boolean (STATE-BUS v1.25).</summary>
    public sealed class SwitchEntity : Entity
    {
        public string Name = ""; public int RoomId; public bool On; public bool Online = true; public string DeviceClass = "";
        public override string Kind { get { return "switch"; } }
        public SwitchEntity Clone() { return (SwitchEntity)MemberwiseClone(); }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "on", On }, { "online", Online }, { "deviceClass", DeviceClass ?? "" },
            };
        }
    }

    /// <summary>Fan (STATE-BUS v1.17), from Home Assistant fan.*.</summary>
    public sealed class Fan : Entity
    {
        public string Name = ""; public int RoomId; public bool On; public int Percentage; public double PercentageStep = 1;
        public bool CanSpeed; public string PresetMode = ""; public List<string> PresetModes = new List<string>();
        /// <summary>null when the fan cannot oscillate.</summary>
        public bool? Oscillating;
        /// <summary>"forward", "reverse" or "" when unknown; null when the fan has no direction control.</summary>
        public string Direction;
        /// <summary>The light on the same device, or null.</summary>
        public int? LightId;
        public bool Online = true;
        public override string Kind { get { return "fan"; } }
        public Fan Clone() { var c = (Fan)MemberwiseClone(); c.PresetModes = new List<string>(PresetModes); return c; }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "on", On }, { "percentage", Percentage }, { "percentageStep", PercentageStep }, { "canSpeed", CanSpeed },
                { "presetMode", PresetMode }, { "presetModes", new List<string>(PresetModes) }, { "oscillating", Oscillating }, { "direction", Direction },
                { "lightId", LightId }, { "online", Online },
            };
        }
    }

    public sealed class Scene : Entity
    {
        public string Name = ""; public string Type = ""; public int RoomId; public bool Active;
        /// <summary>STATE-BUS v1.21: true when recalling requires explicit confirmation; Running is true while a script is executing.</summary>
        public bool Confirm; public bool Running;
        /// <summary>STATE-BUS v1.27: epoch ms when the scene was last activated, 0 when unknown.</summary>
        public long LastTriggered;
        public override string Kind { get { return "scene"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object> { { "name", Name }, { "type", Type }, { "roomId", RoomId }, { "active", Active }, { "confirm", Confirm }, { "running", Running }, { "lastTriggered", LastTriggered } };
        }
    }

    /// <summary>Door lock (STATE-BUS v1.18), from Home Assistant lock.*.</summary>
    public sealed class Lock : Entity
    {
        public string Name = ""; public int RoomId; public bool Online = true;
        /// <summary>Home Assistant entity id (lock.front_door); floor plan openings link to a lock by it (STATE-BUS v1.26).</summary>
        public string EntityId = "";
        /// <summary>locked, unlocked, locking, unlocking, open, opening, jammed, unknown.</summary>
        public string State = "unknown";
        public bool CanUnlock; public bool NeedsPin;
        /// <summary>"number", "text", or "" when no lock code is needed.</summary>
        public string CodeFormat = "";
        public int? Battery; public string ChangedBy;
        public override string Kind { get { return "lock"; } }
        public Lock Clone() { return (Lock)MemberwiseClone(); }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "online", Online }, { "state", State },
                { "canUnlock", CanUnlock }, { "needsPin", NeedsPin }, { "codeFormat", CodeFormat ?? "" },
                { "battery", Battery }, { "changedBy", ChangedBy }, { "entityId", EntityId ?? "" },
            };
        }
    }

    /// <summary>Shade, blind, curtain, garage door or gate (STATE-BUS v1.19), from Home Assistant cover.*.</summary>
    public sealed class Cover : Entity
    {
        public string Name = ""; public int RoomId; public bool Online = true;
        /// <summary>Home Assistant entity id (cover.living_room_shade); floor plan openings link to a cover by it.</summary>
        public string EntityId = "";
        public string DeviceClass = "";
        /// <summary>open, opening, closed, closing, stopped, unknown.</summary>
        public string State = "unknown";
        /// <summary>0 (closed) to 100 (open), or null when unknown.</summary>
        public int? Position; public int? Tilt;
        public bool CanOpen, CanClose, CanStop, CanPosition, CanTilt;
        /// <summary>True for garage, gate, and door covers that require confirmation/permission.</summary>
        public bool Guarded; public bool CanOpenAccess; public bool NeedsPin;
        public override string Kind { get { return "cover"; } }
        public Cover Clone() { return (Cover)MemberwiseClone(); }
        /// <summary>Would moving to this position open the cover further? An unknown position counts as closed, so a guarded cover then asks for the opening checks.</summary>
        public bool IsOpeningTo(int position) { return position > (Position ?? 0) || (State == "closed" && position > 0); }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "online", Online }, { "deviceClass", DeviceClass ?? "" },
                { "state", State }, { "position", Position }, { "tilt", Tilt },
                { "canOpen", CanOpen }, { "canClose", CanClose }, { "canStop", CanStop },
                { "canPosition", CanPosition }, { "canTilt", CanTilt },
                { "guarded", Guarded }, { "canOpenAccess", CanOpenAccess }, { "needsPin", NeedsPin }, { "entityId", EntityId ?? "" },
            };
        }
    }

    public sealed class Source
    {
        public int Id; public string Name = "";
        /// <summary>Optional: the native player behind this source (set by sources that map their inputs to players); serialised as "playerId".</summary>
        public string PlayerId;
    }

    public sealed class MediaRoom : Entity
    {
        public string Name = ""; public int RoomId; public bool Power; public int SourceId; public double Volume; public bool Muted;
        public bool CanVolume; public bool CanMute; public List<Source> Sources = new List<Source>();
        /// <summary>"tv", "speaker", ... as the source reports it; null or "" = unknown.</summary>
        public string DeviceClass;
        public bool CanPower = true;
        public bool CanGroup;
        /// <summary>The volume can be stepped up and down (media.volumeStep), with or without an absolute level.</summary>
        public bool CanVolumeStep;
        /// <summary>The configured player (Player.Id) that is this same device; null or "" = none.</summary>
        public string PlayerId;
        /// <summary>Audio group (STATE-BUS v1.6): rooms in the same group share a group id, "" when the room is not in a group.
        /// It is part of the room's own state, so every delta stays self-contained: the members of a group are the rooms with the same groupId.</summary>
        public string GroupId { get { return GroupIdOverride ?? ""; } }
        /// <summary>Set by the source that owns the audio groups (Home Assistant: "g" + leader id); null or "" = not in a group.</summary>
        public string GroupIdOverride;
        public MediaRoom Clone() { var c = (MediaRoom)MemberwiseClone(); c.Sources = Sources.Select(s => new Source { Id = s.Id, Name = s.Name, PlayerId = s.PlayerId }).ToList(); return c; }
        public override string Kind { get { return "media"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "power", Power }, { "sourceId", SourceId }, { "volume", Volume }, { "muted", Muted },
                { "canVolume", CanVolume }, { "canMute", CanMute }, { "groupId", GroupId },
                { "volumeControl", CanVolume ? "discrete" : CanVolumeStep ? "relative" : "none" },
                { "canVolumeStep", CanVolumeStep }, { "canPower", CanPower }, { "canGroup", CanGroup },
                { "deviceClass", DeviceClass ?? "" }, { "playerId", PlayerId ?? "" },
                { "sources", Sources.Select(s => { var d = new Dictionary<string, object> { { "id", s.Id }, { "name", s.Name } }; if (s.PlayerId != null) d["playerId"] = s.PlayerId; return (object)d; }).ToList() }
            };
        }
    }

    /// <summary>AI/motion detection binary sensor attached to a camera device (STATE-BUS v1.26).</summary>
    public sealed class CameraDetection
    {
        public string Type = ""; public bool On; public long Changed;
    }

    /// <summary>Security camera (STATE-BUS v1.8). The URLs are host routes; the panel never sees Home Assistant.</summary>
    public sealed class Camera : Entity
    {
        public string Name = ""; public int RoomId; public bool Online = true; public string State = "idle"; public bool Stream;
        /// <summary>STATE-BUS v1.26: person, vehicle, animal, package, motion detections on this camera's device.</summary>
        public List<CameraDetection> Detections = new List<CameraDetection>();
        public override string Kind { get { return "camera"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "online", Online }, { "state", State }, { "stream", Stream },
                { "snapshotUrl", CameraRoute.Snapshot(Id) }, { "streamUrl", CameraRoute.Stream(Id) },
                { "detections", (Detections ?? new List<CameraDetection>()).Select(x => (object)new Dictionary<string, object> { { "type", x.Type }, { "on", x.On }, { "changed", x.Changed } }).ToList() },
            };
        }
    }

    /// <summary>Alarm panel (STATE-BUS v1.8). The user's code is never part of the model.</summary>
    public sealed class AlarmPanel : Entity
    {
        public string Name = ""; public int RoomId; public bool Online = true; public string State = "unavailable";
        /// <summary>"number", "text" or null (no code needed).</summary>
        public string CodeFormat; public bool CodeArmRequired = true;
        public List<string> Modes = new List<string>(); public string ChangedBy;
        public override string Kind { get { return "alarm"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "online", Online }, { "state", State }, { "codeFormat", CodeFormat },
                { "codeArmRequired", CodeArmRequired }, { "modes", new List<string>(Modes) }, { "changedBy", ChangedBy },
            };
        }
    }

    /// <summary>Zone sensor (door, window, motion, smoke...). STATE-BUS v1.8.</summary>
    public sealed class SecuritySensor : Entity
    {
        public string Name = ""; public int RoomId; public bool Online = true; public string Class = ""; public bool On;
        /// <summary>Source entity id (Home Assistant binary_sensor.*), "" when the source has none (STATE-BUS v1.10).</summary>
        public string EntityId = "";
        /// <summary>When the state last changed, epoch milliseconds, 0 = unknown (STATE-BUS v1.10).</summary>
        public long Changed;
        public override string Kind { get { return "sensor"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object> { { "name", Name }, { "roomId", RoomId }, { "online", Online }, { "class", Class }, { "on", On }, { "entityId", EntityId }, { "changed", Changed } };
        }
    }

    /// <summary>Weather (STATE-BUS v1.9), from Home Assistant weather.*. Needs no area: there is no room id. Forecasts are whole-array props.</summary>
    public sealed class Weather : Entity
    {
        public string Name = ""; public string Condition = ""; public double? Temperature; public string Unit = "";
        public double? Humidity, WindSpeed, Pressure; public string WindUnit = "", PressureUnit = "";
        public List<IDictionary<string, object>> Daily = new List<IDictionary<string, object>>(), Hourly = new List<IDictionary<string, object>>();
        public override string Kind { get { return "weather"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "condition", Condition }, { "temperature", Temperature }, { "unit", Unit }, { "humidity", Humidity },
                { "windSpeed", WindSpeed }, { "windUnit", WindUnit }, { "pressure", Pressure }, { "pressureUnit", PressureUnit },
                { "daily", Daily.Cast<object>().ToList() }, { "hourly", Hourly.Cast<object>().ToList() },
            };
        }
    }

    /// <summary>
    /// The normalised house. All writes return the deltas that really changed (and raise <see cref="Changed"/> with a sequence number);
    /// writing identical data raises nothing. Handlers run under the model lock: keep them short (enqueue, do not do I/O).
    /// </summary>
    public sealed class HomeModel
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, Dictionary<int, Entity>> _t = new Dictionary<string, Dictionary<int, Entity>>
        {
            { "room", new Dictionary<int, Entity>() }, { "light", new Dictionary<int, Entity>() },
            { "scene", new Dictionary<int, Entity>() }, { "media", new Dictionary<int, Entity>() }, { "thermostat", new Dictionary<int, Entity>() },
            { "camera", new Dictionary<int, Entity>() }, { "alarm", new Dictionary<int, Entity>() }, { "sensor", new Dictionary<int, Entity>() }, { "weather", new Dictionary<int, Entity>() },
            { "fan", new Dictionary<int, Entity>() }, { "lock", new Dictionary<int, Entity>() }, { "cover", new Dictionary<int, Entity>() }, { "switch", new Dictionary<int, Entity>() },
        };
        private long _seq;

        public event Action<long, IReadOnlyList<Delta>> Changed;
        public long Seq { get { lock (_gate) return _seq; } }

        public static bool SameValue(object a, object b)
        {
            if (a == null || b == null) return a == b;
            return JToken.DeepEquals(JToken.FromObject(a), JToken.FromObject(b));
        }

        private List<Delta> Diff(Entity oldE, Entity newE)
        {
            var d = new List<Delta>();
            var np = newE.Props();
            if (oldE == null) { foreach (var kv in np) d.Add(new Delta { Kind = newE.Kind, Id = newE.Id, Prop = kv.Key, Value = kv.Value }); if (d.Count == 0) d.Add(new Delta { Kind = newE.Kind, Id = newE.Id, Prop = "_added", Value = true }); return d; }
            var op = oldE.Props();
            foreach (var kv in np) if (!op.ContainsKey(kv.Key) || !SameValue(op[kv.Key], kv.Value)) d.Add(new Delta { Kind = newE.Kind, Id = newE.Id, Prop = kv.Key, Value = kv.Value });
            return d;
        }

        private IReadOnlyList<Delta> Commit(List<Delta> deltas)
        {
            if (deltas.Count == 0) return deltas;
            _seq++;
            var h = Changed;
            if (h != null) { try { h(_seq, deltas); } catch (Exception) { } }
            return deltas;
        }

        /// <summary>Make the table equal to <paramref name="all"/>: add, change and remove.</summary>
        public IReadOnlyList<Delta> Replace(IEnumerable<Entity> all)
        {
            var list = all.ToList(); if (list.Count == 0) return new List<Delta>();   // an empty answer is treated as a failed read, never as "everything vanished"
            string kind = list[0].Kind;
            lock (_gate)
            {
                var tbl = _t[kind]; var d = new List<Delta>(); var seen = new HashSet<int>();
                foreach (var e in list)
                {
                    Entity old; tbl.TryGetValue(e.Id, out old);
                    d.AddRange(Diff(old, e)); tbl[e.Id] = e; seen.Add(e.Id);
                }
                foreach (var id in tbl.Keys.Where(k => !seen.Contains(k)).ToList()) { d.Add(new Delta { Kind = kind, Id = id, Prop = "_removed", Value = true }); tbl.Remove(id); }
                return Commit(d);
            }
        }

        /// <summary>Insert or update one entity.</summary>
        public IReadOnlyList<Delta> Upsert(Entity e)
        {
            lock (_gate)
            {
                Entity old; _t[e.Kind].TryGetValue(e.Id, out old);
                var d = Diff(old, e); _t[e.Kind][e.Id] = e;
                return Commit(d);
            }
        }

        /// <summary>Remove one entity (used when the last thermostat disappears; Replace ignores an empty list).</summary>
        public IReadOnlyList<Delta> Remove(Entity e)
        {
            lock (_gate)
            {
                if (!_t[e.Kind].Remove(e.Id)) return new List<Delta>();
                return Commit(new List<Delta> { new Delta { Kind = e.Kind, Id = e.Id, Prop = "_removed", Value = true } });
            }
        }

        public Light GetLight(int id) { lock (_gate) { Entity e; return _t["light"].TryGetValue(id, out e) ? ((Light)e).Clone() : null; } }
        public Fan GetFan(int id) { lock (_gate) { Entity e; return _t["fan"].TryGetValue(id, out e) ? ((Fan)e).Clone() : null; } }
        public Lock GetLock(int id) { lock (_gate) { Entity e; return _t["lock"].TryGetValue(id, out e) ? ((Lock)e).Clone() : null; } }
        public Cover GetCover(int id) { lock (_gate) { Entity e; return _t["cover"].TryGetValue(id, out e) ? ((Cover)e).Clone() : null; } }
        public SwitchEntity GetSwitch(int id) { lock (_gate) { Entity e; return _t["switch"].TryGetValue(id, out e) ? ((SwitchEntity)e).Clone() : null; } }
        public MediaRoom GetMedia(int id) { lock (_gate) { Entity e; return _t["media"].TryGetValue(id, out e) ? (MediaRoom)e : null; } }
        public List<int> LightIds() { lock (_gate) return _t["light"].Keys.ToList(); }

        public List<Room> Rooms { get { lock (_gate) return _t["room"].Values.Cast<Room>().OrderBy(x => x.Name).ToList(); } }
        public List<Light> Lights { get { lock (_gate) return _t["light"].Values.Cast<Light>().OrderBy(x => x.Id).ToList(); } }
        public List<Fan> Fans { get { lock (_gate) return _t["fan"].Values.Cast<Fan>().OrderBy(x => x.Id).ToList(); } }
        public List<Lock> Locks { get { lock (_gate) return _t["lock"].Values.Cast<Lock>().OrderBy(x => x.Id).ToList(); } }
        public List<Cover> Covers { get { lock (_gate) return _t["cover"].Values.Cast<Cover>().OrderBy(x => x.Id).ToList(); } }
        public List<SwitchEntity> Switches { get { lock (_gate) return _t["switch"].Values.Cast<SwitchEntity>().OrderBy(x => x.Id).ToList(); } }
        public List<Scene> Scenes { get { lock (_gate) return _t["scene"].Values.Cast<Scene>().OrderBy(x => x.Id).ToList(); } }
        public List<MediaRoom> Media { get { lock (_gate) return _t["media"].Values.Cast<MediaRoom>().OrderBy(x => x.Id).ToList(); } }
        public List<Floorboard.Core.Climate.Thermostat> Thermostats { get { lock (_gate) return _t["thermostat"].Values.Cast<Floorboard.Core.Climate.Thermostat>().OrderBy(x => x.Id).ToList(); } }
        public List<Camera> Cameras { get { lock (_gate) return _t["camera"].Values.Cast<Camera>().OrderBy(x => x.Id).ToList(); } }
        public List<AlarmPanel> Alarms { get { lock (_gate) return _t["alarm"].Values.Cast<AlarmPanel>().OrderBy(x => x.Id).ToList(); } }
        public List<SecuritySensor> Sensors { get { lock (_gate) return _t["sensor"].Values.Cast<SecuritySensor>().OrderBy(x => x.Id).ToList(); } }
        public List<Weather> Weather { get { lock (_gate) return _t["weather"].Values.Cast<Weather>().OrderBy(x => x.Id).ToList(); } }
        public Room GetRoom(int id) { lock (_gate) { Entity e; return _t["room"].TryGetValue(id, out e) ? (Room)e : null; } }
    }
}
