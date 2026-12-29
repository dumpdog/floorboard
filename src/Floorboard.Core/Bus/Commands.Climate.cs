using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    public sealed partial class CommandDispatcher
    {
        /// <summary>climate.fanMode, climate.preset and climate.swing (STATE-BUS v1.20): the mode must be one the thermostat lists.</summary>
        private async Task DispatchClimateExtraAsync(string cmd, JObject o, CancellationToken ct)
        {
            var x = _climate as IClimateExtras; if (x == null) throw new BusException("this source does not support climate fan/preset/swing modes");
            var t = Thermo(Id(o)); string mode = Str(o["mode"]);
            switch (cmd)
            {
                case "climate.fanMode": RequireMode(t.FanModes, mode, "fan mode", t.Id); await x.SetFanModeAsync(t.Id, mode, ct).ConfigureAwait(false); break;
                case "climate.preset": RequireMode(t.PresetModes, mode, "preset", t.Id); await x.SetPresetModeAsync(t.Id, mode, ct).ConfigureAwait(false); break;
                case "climate.swing": RequireMode(t.SwingModes, mode, "swing mode", t.Id); await x.SetSwingModeAsync(t.Id, mode, ct).ConfigureAwait(false); break;
            }
        }

        private static void RequireMode(List<string> modes, string mode, string what, int id)
        {
            if (!modes.Contains(mode)) throw new BusException(what + " " + (mode == "" ? "(none)" : mode) + " is not available on thermostat " + id);
        }
    }
}
