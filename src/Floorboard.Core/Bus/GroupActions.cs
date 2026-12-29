using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    /// <summary>group.run (STATE-BUS v1.22): one action on every matching device of the house or of some rooms. Works with any <see cref="IHomeControl"/>;
    /// shades and locks need a source that also implements <see cref="ICoverControl"/> / <see cref="ILockControl"/>.</summary>
    public static class GroupActions
    {
        private const int MaxParallel = 4;

        private sealed class Target
        {
            public string Kind, Name; public int Id; public Func<Task> Run;
        }

        /// <summary>Runs the command and returns the groupResult message. A device that fails is listed in "failed" and does not stop the others.
        /// Throws <see cref="FloorboardException"/> when the command itself is not acceptable (nothing has been sent then).</summary>
        public static async Task<string> RunAsync(IHomeControl engine, JObject cmd, CancellationToken ct)
        {
            var targets = Targets(engine, cmd, ct);
            var failed = new bool[targets.Count];
            using (var slots = new SemaphoreSlim(MaxParallel))
                await Task.WhenAll(targets.Select(async (t, i) =>
                {
                    await slots.WaitAsync(ct).ConfigureAwait(false);
                    try { await t.Run().ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception) { failed[i] = true; }
                    finally { slots.Release(); }
                }).ToList()).ConfigureAwait(false);

            var bad = targets.Where((t, i) => failed[i]).ToList();
            var o = new JObject { ["v"] = 1, ["type"] = "groupResult" };
            var reqId = cmd["reqId"]; if (reqId != null && reqId.Type != JTokenType.Null && reqId.ToString() != "") o["reqId"] = reqId.ToString();
            o["total"] = targets.Count; o["ok"] = targets.Count - bad.Count;
            o["failed"] = new JArray(bad.Select(t => new JObject { ["k"] = t.Kind, ["id"] = t.Id, ["name"] = t.Name }));
            return o.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static List<Target> Targets(IHomeControl engine, JObject cmd, CancellationToken ct)
        {
            string action = cmd["action"] != null && cmd["action"].Type == JTokenType.String ? (string)cmd["action"] : "";
            HashSet<int> rooms = Rooms(cmd["scope"]);   // null = the whole house
            Func<int, bool> inScope = r => rooms == null || rooms.Contains(r);
            var m = engine.Model;
            switch (action)
            {
                case "lightsOff":
                    return m.Lights.Where(l => l.Online && l.On && inScope(l.RoomId)).Select(l => Light(l, () => engine.LightOffAsync(l.Id, ct))).ToList();
                case "lightsOn":
                    if (rooms == null && !IsTrue(cmd["confirm"])) throw new FloorboardException("turning all house lights on requires confirmation");
                    return m.Lights.Where(l => l.Online && !l.On && inScope(l.RoomId)).Select(l => Light(l, () => engine.LightOnAsync(l.Id, ct))).ToList();
                case "lightsLevel":
                    {
                        double level = Level(cmd["level"]);
                        if (rooms == null && level > 0 && !IsTrue(cmd["confirm"])) throw new FloorboardException("turning all house lights on requires confirmation");
                        return m.Lights.Where(l => l.Online && inScope(l.RoomId)).Select(l => Light(l, () => engine.SetLightLevelAsync(l.Id, level, ct))).ToList();
                    }
                case "shadesOpen":
                case "shadesClose":
                    {
                        var covers = engine as ICoverControl; if (covers == null) throw new FloorboardException("this source has no shades");
                        bool open = action == "shadesOpen";
                        return m.Covers.Where(c => c.Online && !IsGuarded(c) && (open ? c.CanOpen : c.CanClose) && inScope(c.RoomId))
                            .Select(c => new Target { Kind = "cover", Id = c.Id, Name = c.Name, Run = () => open ? covers.OpenCoverAsync(c.Id, ct) : covers.CloseCoverAsync(c.Id, ct) }).ToList();
                    }
                case "mediaOff":
                    return OncePerGroup(m.Media.Where(x => x.Power && inScope(x.RoomId)))
                        .Select(x => new Target { Kind = "media", Id = x.Id, Name = x.Name, Run = () => engine.MediaPowerAsync(x.Id, false, ct) }).ToList();
                case "lockAll":
                    {
                        var locks = engine as ILockControl; if (locks == null) throw new FloorboardException("this source has no locks");
                        return m.Locks.Where(l => l.Online && l.State != "locked" && l.State != "locking" && inScope(l.RoomId))
                            .Select(l => new Target { Kind = "lock", Id = l.Id, Name = l.Name, Run = () => locks.LockAsync(l.Id, null, ct) }).ToList();
                    }
                default:
                    throw new FloorboardException("unknown group action " + (action == "" ? "(none)" : action));
            }
        }

        private static Target Light(Light l, Func<Task> run) { return new Target { Kind = "light", Id = l.Id, Name = l.Name, Run = run }; }

        /// <summary>Garage doors, gates and doors never move with the shades, whatever the source says about them.</summary>
        private static bool IsGuarded(Cover c) { return c.Guarded || c.DeviceClass == "garage" || c.DeviceClass == "gate" || c.DeviceClass == "door"; }

        /// <summary>One room per audio group (its leader when that is among them), and every room that is in no group.</summary>
        private static IEnumerable<MediaRoom> OncePerGroup(IEnumerable<MediaRoom> rooms)
        {
            return rooms.GroupBy(x => x.GroupId == "" ? "id" + x.Id : x.GroupId).Select(g => g.FirstOrDefault(x => g.Key == "g" + x.Id) ?? g.First());
        }

        private static HashSet<int> Rooms(JToken t)
        {
            var scope = t as JObject; if (scope == null) throw new FloorboardException("missing or invalid scope");
            var ids = scope["roomIds"];
            if (scope["all"] != null)
            {
                if (!IsTrue(scope["all"]) || ids != null) throw new FloorboardException("scope must be {all: true} or {roomIds: [...]}");
                return null;
            }
            var arr = ids as JArray;
            if (arr == null || arr.Count == 0 || arr.Any(x => x.Type != JTokenType.Integer)) throw new FloorboardException("scope.roomIds must be a non-empty list of room ids");
            try { return new HashSet<int>(arr.Select(x => (int)x)); }
            catch (OverflowException) { throw new FloorboardException("scope.roomIds must be a non-empty list of room ids"); }
        }

        private static double Level(JToken t)
        {
            if (t == null || (t.Type != JTokenType.Float && t.Type != JTokenType.Integer)) throw new FloorboardException("missing or invalid level");
            double v = (double)t; if (double.IsNaN(v) || v < 0 || v > 1) throw new FloorboardException("level must be 0..1");
            return v;
        }

        private static bool IsTrue(JToken t) { return t != null && t.Type == JTokenType.Boolean && (bool)t; }
    }
}
