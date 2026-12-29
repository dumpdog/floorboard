using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    /// <summary>Outcome of one panel command. Hello is true for "hello" (the bus then sends a snapshot); Error is set when the command failed.</summary>
    public sealed class DispatchResult
    {
        public string Cmd = ""; public string ReqId; public bool Hello; public string ClientType = ""; public string Error;
        /// <summary>JSON for the asking client only / for every client (floorplan.get, floorplan.save).</summary>
        public string ReplyJson, BroadcastJson;
        public bool Ok { get { return Error == null; } }
    }

    /// <summary>Optional hook for native media players (the media module). Without one the snapshot has "players": [] and player.* commands fail with an error.</summary>
    public interface IPlayerHook
    {
        /// <summary>JSON array text of player entities for the snapshot.</summary>
        string SnapshotJson();
        Task HandleAsync(JObject command, CancellationToken ct);
    }

    /// <summary>Optional, next to <see cref="IPlayerHook"/> (STATE-BUS v1.16): line-in sources shown in the snapshot and checked before player.playSource.</summary>
    public interface IPlayerSources
    {
        /// <summary>JSON array text of the sources for the snapshot.</summary>
        string SourcesJson();
        bool HasSource(string id);
        bool HasPlayer(string id);
    }

    /// <summary>Parses panel commands (STATE-BUS.md) and runs them on the <see cref="IHomeControl"/>.</summary>
    public sealed partial class CommandDispatcher
    {
        private readonly IHomeControl _engine; private readonly IPlayerHook _players; private readonly Floorplan.FloorplanStore _fp; private readonly IClimateControl _climate;
        private readonly IActionPinVerifier _pin; private readonly Func<bool> _allowUnlock; private readonly Func<bool> _allowOpenAccess;
        public CommandDispatcher(IHomeControl engine, IPlayerHook players = null, Floorplan.FloorplanStore floorplans = null, IClimateControl climate = null,
            IActionPinVerifier pin = null, Func<bool> allowUnlock = null, Func<bool> allowOpenAccess = null)
        {
            _engine = engine; _players = players; _fp = floorplans; _climate = climate;
            _pin = pin; _allowUnlock = allowUnlock; _allowOpenAccess = allowOpenAccess;
        }

        public Task<DispatchResult> DispatchAsync(string json, CancellationToken ct = default(CancellationToken))
        {
            return DispatchAsync(json, "", ct);
        }

        public async Task<DispatchResult> DispatchAsync(string json, string clientKey, CancellationToken ct = default(CancellationToken))
        {
            var r = new DispatchResult();
            JObject o;
            try { o = JObject.Parse(json ?? ""); } catch (Exception) { r.Error = "command is not valid JSON"; return r; }
            r.Cmd = Str(o["cmd"]); r.ReqId = Str(o["reqId"]); if (r.ReqId == "") r.ReqId = null;
            try
            {
                switch (r.Cmd)
                {
                    case "hello": r.Hello = true; r.ClientType = Str(o["client"]); break;
                    case "light.set":
                        { int id = Id(o); var l = Light(id); double v = Num(o, "level", 0, 1); await _engine.SetLightLevelAsync(l.Id, v, ct).ConfigureAwait(false); break; }
                    case "light.on": await _engine.LightOnAsync(Light(Id(o)).Id, ct).ConfigureAwait(false); break;
                    case "light.off": await _engine.LightOffAsync(Light(Id(o)).Id, ct).ConfigureAwait(false); break;
                    case "light.color": await DispatchLightColorAsync(o, ct).ConfigureAwait(false); break;
                    case "fan.power": { var g = Fans(); var f = Fan(Id(o)); await g.FanPowerAsync(f.Id, Bool(o, "on"), ct).ConfigureAwait(false); break; }
                    case "fan.speed":
                        {
                            var g = Fans(); var f = Fan(Id(o)); int pct = (int)Math.Round(Num(o, "percentage", 0, 100));
                            if (pct > 0 && !f.CanSpeed) throw new BusException("fan " + f.Id + " has no speed control");
                            await g.FanSpeedAsync(f.Id, pct, ct).ConfigureAwait(false); break;
                        }
                    case "fan.preset":
                        {
                            var g = Fans(); var f = Fan(Id(o)); string preset = Str(o["presetMode"]);
                            if (!f.PresetModes.Contains(preset)) throw new BusException("fan " + f.Id + " does not have preset " + (preset == "" ? "(none)" : preset));
                            await g.FanPresetAsync(f.Id, preset, ct).ConfigureAwait(false); break;
                        }
                    case "fan.oscillate":
                        {
                            var g = Fans(); var f = Fan(Id(o));
                            if (!f.Oscillating.HasValue) throw new BusException("fan " + f.Id + " cannot oscillate");
                            await g.FanOscillateAsync(f.Id, Bool(o, "oscillating"), ct).ConfigureAwait(false); break;
                        }
                    case "fan.direction":
                        {
                            var g = Fans(); var f = Fan(Id(o));
                            if (f.Direction == null) throw new BusException("fan " + f.Id + " has no direction control");
                            string dir = Str(o["direction"]); if (dir != "forward" && dir != "reverse") throw new BusException("direction must be forward or reverse");
                            await g.FanDirectionAsync(f.Id, dir, ct).ConfigureAwait(false); break;
                        }
                    case "switch.on": case "switch.off": await DispatchSwitchAsync(r.Cmd, o, ct).ConfigureAwait(false); break;
                    case "lock.lock": case "lock.unlock": await DispatchLockAsync(r.Cmd, o, clientKey, ct).ConfigureAwait(false); break;
                    case "cover.open": case "cover.close": case "cover.stop": case "cover.position": case "cover.tilt":
                        await DispatchCoverAsync(r.Cmd, o, clientKey, ct).ConfigureAwait(false); break;
                    case "scene.recall":
                        {
                            int id = Id(o); var sc = _engine.Model.Scenes.FirstOrDefault(s => s.Id == id);
                            if (sc == null) throw new BusException("unknown scene " + id);
                            if (string.Equals(sc.Type, "Unlock", StringComparison.OrdinalIgnoreCase))
                            {
                                if (_allowUnlock == null || !_allowUnlock()) throw new BusException("unlocking from the panel is disabled (security.allowUnlock is false)");
                                RequireConfirm(o, "unlocking");
                                RequirePin(o, clientKey);
                            }
                            else if (sc.Confirm)
                            {
                                RequireConfirm(o, "this action");
                            }
                            await _engine.RecallSceneAsync(id, ct).ConfigureAwait(false); break;
                        }
                    case "group.run": r.ReplyJson = await GroupActions.RunAsync(_engine, o, ct).ConfigureAwait(false); break;
                    case "media.power": { var m = Media(Id(o)); await _engine.MediaPowerAsync(m.Id, Bool(o, "on"), ct).ConfigureAwait(false); break; }
                    case "media.source":
                        {
                            var m = Media(Id(o)); int sid = IntField(o, "sourceId");
                            if (!m.Sources.Any(s => s.Id == sid)) throw new BusException("unknown source " + sid + " for media room " + m.Id);
                            await _engine.SelectSourceAsync(m.Id, sid, ct).ConfigureAwait(false); break;
                        }
                    case "media.join":
                        {   // join room id to the group of room targetId
                            var m = Media(Id(o)); var t = Media(IntField(o, "targetId"));
                            var g = _engine as IMediaGroupControl; if (g == null) throw new BusException("this source has no audio groups");
                            if (m.Id != t.Id) await g.JoinAsync(m.Id, t.Id, ct).ConfigureAwait(false); break;
                        }
                    case "media.leave":
                        { var m = Media(Id(o)); var g = _engine as IMediaGroupControl; if (g == null) throw new BusException("this source has no audio groups"); await g.LeaveAsync(m.Id, ct).ConfigureAwait(false); break; }
                    case "media.groupVolume":
                        {
                            var g = _engine as IMediaGroupControl; if (g == null) throw new BusException("this source has no audio groups");
                            string gid = Str(o["groupId"]); if (gid == "") throw new BusException("bad groupId");
                            await g.GroupVolumeAsync(gid, Num(o, "volume", 0, 1), ct).ConfigureAwait(false); break;
                        }
                    case "media.volume":
                        {
                            var m = Media(Id(o)); double v = Num(o, "volume", 0, 1);
                            if (!m.CanVolume) throw new BusException("media room " + m.Id + " has no volume control");
                            await _engine.SetVolumeAsync(m.Id, v, ct).ConfigureAwait(false); break;
                        }
                    case "media.volumeStep":
                        {
                            var m = Media(Id(o)); string dir = Str(o["dir"]);
                            if (dir != "up" && dir != "down") throw new BusException("dir must be up or down");
                            if (!m.CanVolume && !m.CanVolumeStep) throw new BusException("media room " + m.Id + " has no volume control");
                            var step = _engine as IMediaVolumeStepControl; if (step == null) throw new BusException("this source has no volume steps");
                            await step.VolumeStepAsync(m.Id, dir == "up", ct).ConfigureAwait(false); break;
                        }
                    case "media.mute":
                        {
                            var m = Media(Id(o)); bool mute = Bool(o, "muted");
                            if (!m.CanMute) throw new BusException("media room " + m.Id + " has no mute control");
                            if (mute) await _engine.MuteAsync(m.Id, ct).ConfigureAwait(false); else await _engine.UnmuteAsync(m.Id, ct).ConfigureAwait(false);
                            break;
                        }
                    case "alarm.arm":
                        {
                            var sec = _engine as ISecurityControl; if (sec == null) throw new BusException("this source has no alarm");
                            var a = Alarm(Id(o)); string mode = Str(o["mode"]);
                            if (!a.Modes.Contains(mode)) throw new BusException("alarm " + a.Id + " does not support mode " + (mode == "" ? "(none)" : mode));
                            await sec.ArmAsync(a.Id, mode, Code(o), ct).ConfigureAwait(false); break;
                        }
                    case "alarm.disarm":
                        {
                            var sec = _engine as ISecurityControl; if (sec == null) throw new BusException("this source has no alarm");
                            var a = Alarm(Id(o)); await sec.DisarmAsync(a.Id, Code(o), ct).ConfigureAwait(false); break;
                        }
                    case "climate.setpoint":
                        {
                            if (_climate == null) throw new BusException("climate is not available");
                            var t = Thermo(Id(o)); double v = Num(o, "value", t.MinTemp ?? -50, t.MaxTemp ?? 150); string which = Str(o["which"]);
                            if (which != "" && which != "single" && which != "heat" && which != "cool") throw new BusException("which must be single, heat or cool");
                            await _climate.SetSetpointAsync(t.Id, which, v, ct).ConfigureAwait(false); break;
                        }
                    case "climate.mode":
                        {
                            if (_climate == null) throw new BusException("climate is not available");
                            var t = Thermo(Id(o)); string mode = Str(o["mode"]);
                            if (!t.AvailableModes.Contains(mode)) throw new BusException("mode " + mode + " is not available on thermostat " + t.Id);
                            await _climate.SetModeAsync(t.Id, mode, ct).ConfigureAwait(false); break;
                        }
                    case "climate.fanMode": case "climate.preset": case "climate.swing":
                        await DispatchClimateExtraAsync(r.Cmd, o, ct).ConfigureAwait(false); break;
                    case "player.transport": case "player.mode": case "player.browse": case "player.search": case "player.play": case "player.volume":
                    case "player.tvKey": case "player.tvLaunch":
                        if (_players == null) throw new BusException("no media players are available");
                        await _players.HandleAsync(o, ct).ConfigureAwait(false); break;
                    case "player.audio":
                        {
                            if (_players == null) throw new BusException("no media players are available");
                            string pid = Str(o["player"]), key = Str(o["key"]); var v = o["value"];
                            if (pid == "" || pid.Length > 64) throw new BusException("missing or invalid player");
                            if (key == "" || key.Length > 64) throw new BusException("missing or invalid key");
                            if (v == null || !(v.Type == JTokenType.Boolean || v.Type == JTokenType.Integer || v.Type == JTokenType.Float || v.Type == JTokenType.String)) throw new BusException("missing or invalid value");
                            await _players.HandleAsync(o, ct).ConfigureAwait(false); break;
                        }
                    case "player.playSource":
                        {
                            if (_players == null) throw new BusException("no media players are available");
                            string pid = Str(o["player"]), sid = Str(o["sourceId"]);
                            if (pid == "" || pid.Length > 64) throw new BusException("missing or invalid player");
                            if (sid == "" || sid.Length > 64) throw new BusException("missing or invalid sourceId");
                            var src = _players as IPlayerSources;
                            if (src == null || !src.HasSource(sid)) throw new BusException("unknown source " + sid);
                            if (!src.HasPlayer(pid)) throw new BusException("unknown player " + pid);
                            await _players.HandleAsync(o, ct).ConfigureAwait(false); break;
                        }
                    case "floorplan.get":
                        if (_fp == null) throw new BusException("floor plans are not available");
                        r.ReplyJson = FloorplanMsg(_fp.Rev, r.ReqId); break;
                    case "floorplan.save":
                        {
                            if (_fp == null) throw new BusException("floor plans are not available");
                            var t = o["json"]; if (t == null || t.Type != JTokenType.String) throw new BusException("missing or invalid json (a string)");
                            var res = _fp.Save((string)t); if (!res.Ok) throw new BusException(res.Error);
                            r.BroadcastJson = FloorplanMsg(res.Rev, null); break;
                        }
                    case "floorplan.svg.save":
                        {
                            if (_fp == null) throw new BusException("floor plans are not available");
                            var n = o["name"]; var s = o["svg"];
                            if (n == null || n.Type != JTokenType.String || s == null || s.Type != JTokenType.String) throw new BusException("missing or invalid name/svg");
                            var res = _fp.SaveSvg((string)n, (string)s); if (!res.Ok) throw new BusException(res.Error);
                            r.BroadcastJson = FloorplanMsg(res.Rev, null); break;
                        }
                    case "pin.verify":
                        {
                            RequirePin(o, clientKey);
                            var m = new JObject { ["v"] = 1, ["type"] = "pinResult", ["ok"] = true };
                            if (r.ReqId != null) m["reqId"] = r.ReqId;
                            r.ReplyJson = m.ToString(Newtonsoft.Json.Formatting.None);
                            break;
                        }
                    case "": throw new BusException("missing cmd");
                    default: throw new BusException("unknown command " + r.Cmd);
                }
            }
            catch (BusException ex) { r.Error = ex.Message; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { r.Error = r.Cmd + " failed: " + ex.Message; }
            return r;
        }

        public static string FloorplanMsg(long rev, string reqId)
        {
            var m = new JObject { ["v"] = 1, ["type"] = "floorplan", ["rev"] = rev }; if (reqId != null) m["reqId"] = reqId;
            return m.ToString(Newtonsoft.Json.Formatting.None);
        }

        private sealed class BusException : Exception { public BusException(string m) : base(m) { } }

        private static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? "" : t.Type == JTokenType.String ? (string)t : t.ToString(); }

        private static int IntField(JObject o, string name)
        {
            var t = o[name];
            if (t == null || (t.Type != JTokenType.Integer && !(t.Type == JTokenType.Float && Math.Abs((double)t - Math.Round((double)t)) < 1e-9))) throw new BusException("missing or invalid " + name);
            return (int)Math.Round((double)t);
        }
        private static int Id(JObject o) { return IntField(o, "id"); }

        private static double Num(JObject o, string name, double min, double max)
        {
            var t = o[name];
            if (t == null || (t.Type != JTokenType.Float && t.Type != JTokenType.Integer)) throw new BusException("missing or invalid " + name);
            double v = (double)t; if (double.IsNaN(v) || v < min || v > max) throw new BusException(name + " must be " + min + ".." + max);
            return v;
        }

        private static bool Bool(JObject o, string name)
        {
            var t = o[name]; if (t == null || t.Type != JTokenType.Boolean) throw new BusException("missing or invalid " + name);
            return (bool)t;
        }

        private static void RequireConfirm(JObject o, string action)
        {
            var t = o["confirm"];
            if (t == null || t.Type != JTokenType.Boolean || !(bool)t) throw new BusException(action + " requires confirmation");
        }

        private void RequirePin(JObject o, string clientKey)
        {
            if (_pin == null || !_pin.IsRequired) return;
            string err = _pin.Verify(clientKey ?? "", Pin(o));
            if (err != null) throw new BusException(err);
        }

        /// <summary>The optional host action PIN (max 32 chars). Never put it into a message or log.</summary>
        private static string Pin(JObject o)
        {
            var t = o["pin"]; if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type != JTokenType.String && t.Type != JTokenType.Integer) throw new BusException("invalid pin");
            string c = t.Type == JTokenType.String ? (string)t : t.ToString();
            if (c.Length > 32) throw new BusException("invalid pin");
            return c == "" ? null : c;
        }

        private AlarmPanel Alarm(int id) { var a = _engine.Model.Alarms.FirstOrDefault(x => x.Id == id); if (a == null) throw new BusException("unknown alarm " + id); return a; }

        /// <summary>The optional code: a string (or a number), at most 32 chars. Never put it into a message.</summary>
        private static string Code(JObject o)
        {
            var t = o["code"]; if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type != JTokenType.String && t.Type != JTokenType.Integer) throw new BusException("invalid code");
            string c = t.Type == JTokenType.String ? (string)t : t.ToString();
            if (c.Length > 32) throw new BusException("invalid code");
            return c == "" ? null : c;
        }

        private Light Light(int id) { var l = _engine.Model.GetLight(id); if (l == null) throw new BusException("unknown light " + id); return l; }
        private Lock LockEntity(int id) { var l = _engine.Model.GetLock(id); if (l == null) throw new BusException("unknown lock " + id); return l; }
        private Cover CoverEntity(int id) { var c = _engine.Model.GetCover(id); if (c == null) throw new BusException("unknown cover " + id); return c; }
        private SwitchEntity SwitchEntity(int id) { var s = _engine.Model.GetSwitch(id); if (s == null) throw new BusException("unknown switch " + id); return s; }
        private Climate.Thermostat Thermo(int id) { var t = _engine.Model.Thermostats.FirstOrDefault(x => x.Id == id); if (t == null) throw new BusException("unknown thermostat " + id); return t; }
        private IFanControl Fans() { var g = _engine as IFanControl; if (g == null) throw new BusException("this source has no fans"); return g; }
        private Fan Fan(int id) { var f = _engine.Model.GetFan(id); if (f == null) throw new BusException("unknown fan " + id); return f; }
        private MediaRoom Media(int id) { var m = _engine.Model.GetMedia(id); if (m == null) throw new BusException("unknown media room " + id); return m; }
    }
}
