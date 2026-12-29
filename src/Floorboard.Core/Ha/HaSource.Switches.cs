using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Plain switches and outlets (STATE-BUS v1.25): the switch.* and input_boolean.* entities chosen in ha.switches -> <see cref="SwitchEntity"/>.</summary>
    public sealed partial class HaSource : ISwitchControl
    {
        /// <summary>Opt-in: only what ha.switches matches, never config or diagnostic entities, and never a switch.* that is already shown as a light.</summary>
        private bool IsSwitchExposed(string eid)
        {
            string dom = Domain(eid);
            if (dom != "switch" && dom != "input_boolean") return false;
            if (_sw.Count == 0 || !_sw.Any(r => r.IsMatch(eid))) return false;
            JObject reg; if (_entReg.TryGetValue(eid, out reg) && Str(reg["entity_category"]) != "") return false;
            JObject st; return dom != "switch" || !_states.TryGetValue(eid, out st) || !IsLightSwitch(eid, st);
        }

        private Entity BuildSwitch(int id, string eid, JObject st, string name, bool unavailable)
        {
            string c = Str(Attr(st, "device_class")); JObject reg;
            if (c == "" && _entReg.TryGetValue(eid, out reg)) { c = Str(reg["device_class"]); if (c == "") c = Str(reg["original_device_class"]); }
            return new SwitchEntity { Id = id, Name = name, RoomId = RoomOf(eid), On = Str(st["state"]) == "on", Online = !unavailable, DeviceClass = c.ToLowerInvariant() };
        }

        public Task SwitchOnAsync(int id, CancellationToken ct = default(CancellationToken)) { return SetSwitchAsync(id, true, ct); }
        public Task SwitchOffAsync(int id, CancellationToken ct = default(CancellationToken)) { return SetSwitchAsync(id, false, ct); }

        public Task SetSwitchAsync(int id, bool on, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "switch", "input_boolean");
            return CallServiceAsync(Domain(e), on ? "turn_on" : "turn_off", e, null, ct);
        }
    }
}
