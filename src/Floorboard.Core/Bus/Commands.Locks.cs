using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    /// <summary>lock.lock and lock.unlock (STATE-BUS v1.18). Unlocking needs the host's permission, an explicit confirm and, when one is set, the action PIN.</summary>
    public sealed partial class CommandDispatcher
    {
        private async Task DispatchLockAsync(string cmd, JObject o, string clientKey, CancellationToken ct)
        {
            var l = LockEntity(Id(o));
            var locks = _engine as ILockControl; if (locks == null) throw new BusException("this source has no locks");
            if (cmd == "lock.lock") { await locks.LockAsync(l.Id, Code(o), ct).ConfigureAwait(false); return; }

            if (_allowUnlock != null && !_allowUnlock()) throw new BusException("unlocking from the panel is disabled (security.allowUnlock is false)");
            RequireConfirm(o, "unlocking");
            RequirePin(o, clientKey);
            await locks.UnlockAsync(l.Id, Code(o), ct).ConfigureAwait(false);
        }
    }
}
