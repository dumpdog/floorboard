using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    public sealed partial class CommandDispatcher
    {
        /// <summary>switch.on and switch.off (STATE-BUS v1.25).</summary>
        private async Task DispatchSwitchAsync(string cmd, JObject o, CancellationToken ct)
        {
            var s = SwitchEntity(Id(o));
            var switches = _engine as ISwitchControl; if (switches == null) throw new BusException("this source has no switches");
            if (cmd == "switch.on") await switches.SwitchOnAsync(s.Id, ct).ConfigureAwait(false);
            else await switches.SwitchOffAsync(s.Id, ct).ConfigureAwait(false);
        }
    }
}
