using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Door locks (STATE-BUS v1.18): lock.* -> <see cref="Lock"/>. The lock code goes to Home Assistant and nowhere else (not into logs, exceptions, status or broadcasts).</summary>
    public sealed partial class HaSource : ILockControl
    {
        private static readonly string[] LockStates = { "locked", "unlocked", "locking", "unlocking", "open", "opening", "jammed" };

        /// <summary>A code_format regex built only from digits, digit classes, quantifiers, groups, alternatives and anchors, with at least one digit in it.</summary>
        private static readonly Regex DigitsOnly = new Regex(@"^(?=.*[d0-9])(?:(?:\\d|\[0-9\]|\[\\d\]|[0-9]|\))(?:\{\d+(?:,\d*)?\}|[+*?])?|\((?:\?:)?|[\^$|])+$", RegexOptions.CultureInvariant);

        private static string LockCodeFormat(string regex)
        {
            if (string.IsNullOrWhiteSpace(regex)) return "";
            return DigitsOnly.IsMatch(regex.Trim()) ? "number" : "text";
        }

        private Entity BuildLock(int id, string eid, JObject st, string name, string state)
        {
            string by = Str(Attr(st, "changed_by")).Trim();
            return new Lock
            {
                Id = id, Name = name, EntityId = eid, RoomId = RoomOf(eid), Online = state != "unavailable", State = LockStates.Contains(state) ? state : "unknown",
                CanUnlock = _o.AllowUnlock, NeedsPin = NeedsActionPin(), CodeFormat = LockCodeFormat(Str(Attr(st, "code_format"))),
                Battery = BatteryPercent(Attr(st, "battery_level")) ?? BatteryOfDevice(eid), ChangedBy = by == "" ? null : by,
            };
        }

        /// <summary>A numeric 0..100 value as a whole number, else null.</summary>
        private static int? BatteryPercent(JToken t)
        {
            var v = Dbl(t);
            return v.HasValue && v.Value >= 0 && v.Value <= 100 ? (int)Math.Round(v.Value) : (int?)null;
        }

        private bool IsBatterySensor(string eid, JObject st)
        {
            if (Domain(eid) != "sensor") return false;
            string c = Str(Attr(st, "device_class")); JObject reg;
            if (c == "" && _entReg.TryGetValue(eid, out reg)) { c = Str(reg["device_class"]); if (c == "") c = Str(reg["original_device_class"]); }
            return c == "battery";
        }

        /// <summary>State of the first battery sensor (by entity id) with a usable value on the same device, or null.</summary>
        private int? BatteryOfDevice(string eid)
        {
            string dev = DeviceOf(eid); if (dev == "") return null;
            return _states.Where(kv => IsBatterySensor(kv.Key, kv.Value) && DeviceOf(kv.Key) == dev)
                .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => BatteryPercent(kv.Value["state"])).FirstOrDefault(v => v.HasValue);
        }

        /// <summary>A sensor changed or vanished: the locks on its device may show another battery level now. Caller holds the lock.</summary>
        private void RefreshLocksOfDevice(string sensorEid)
        {
            JObject st; if (_states.TryGetValue(sensorEid, out st) && !IsBatterySensor(sensorEid, st)) return;
            string dev = DeviceOf(sensorEid); if (dev == "") return;
            foreach (var l in _states.Keys.Where(k => Domain(k) == "lock" && DeviceOf(k) == dev).ToList()) Refresh(l);
        }

        public Task LockAsync(int id, string code, CancellationToken ct = default(CancellationToken))
        { return LockServiceAsync("lock", EntityOf(id, "lock"), code, ct); }

        public async Task UnlockAsync(int id, string code, CancellationToken ct = default(CancellationToken))
        {
            if (!_o.AllowUnlock) throw new FloorboardException("unlocking from the panel is disabled (security.allowUnlock is false)");
            await LockServiceAsync("unlock", EntityOf(id, "lock"), code, ct).ConfigureAwait(false);
        }

        private async Task LockServiceAsync(string service, string entityId, string code, CancellationToken ct)
        {
            var data = new JObject(); bool hasCode = !string.IsNullOrEmpty(code); if (hasCode) data["code"] = code;
            try { await CallServiceAsync("lock", service, entityId, data, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {   // keep HA's message (wrong code...) but make sure the code itself cannot travel with it
                string m = ex.Message ?? "failed"; if (hasCode) m = m.Replace(code, "***");
                throw new FloorboardException(m);
            }
        }
    }
}
