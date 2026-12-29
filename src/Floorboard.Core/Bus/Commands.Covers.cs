using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    /// <summary>
    /// cover.* commands (STATE-BUS v1.19). A guarded cover (garage door, gate, door) needs permission, confirmation and the action PIN to open,
    /// and confirmation to close. Stop is always allowed: it is the safe action.
    /// </summary>
    public sealed partial class CommandDispatcher
    {
        private async Task DispatchCoverAsync(string cmd, JObject o, string clientKey, CancellationToken ct)
        {
            var g = _engine as ICoverControl; if (g == null) throw new BusException("this source has no covers");
            var c = CoverEntity(Id(o));
            switch (cmd)
            {
                case "cover.open":
                    if (!c.CanOpen) throw new BusException("cover " + c.Id + " cannot be opened");
                    if (c.Guarded) RequireOpenAccess(o, clientKey);
                    await g.OpenCoverAsync(c.Id, ct).ConfigureAwait(false); break;
                case "cover.close":
                    if (!c.CanClose) throw new BusException("cover " + c.Id + " cannot be closed");
                    if (c.Guarded) RequireConfirm(o, "closing");
                    await g.CloseCoverAsync(c.Id, ct).ConfigureAwait(false); break;
                case "cover.stop":
                    if (!c.CanStop) throw new BusException("cover " + c.Id + " cannot be stopped");
                    await g.StopCoverAsync(c.Id, ct).ConfigureAwait(false); break;
                case "cover.position":
                    {
                        int pos = (int)Math.Round(Num(o, "position", 0, 100));
                        if (!c.CanPosition) throw new BusException("cover " + c.Id + " has no position control");
                        if (c.Guarded)
                        {
                            if (c.IsOpeningTo(pos)) RequireOpenAccess(o, clientKey);
                            else if (pos < (c.Position ?? 100)) RequireConfirm(o, "closing");
                        }
                        await g.SetCoverPositionAsync(c.Id, pos, ct).ConfigureAwait(false); break;
                    }
                case "cover.tilt":
                    {
                        int tilt = (int)Math.Round(Num(o, "tilt", 0, 100));
                        if (!c.CanTilt) throw new BusException("cover " + c.Id + " has no tilt control");
                        await g.SetCoverTiltAsync(c.Id, tilt, ct).ConfigureAwait(false); break;
                    }
                default: throw new BusException("unknown command " + cmd);
            }
        }

        private void RequireOpenAccess(JObject o, string clientKey)
        {
            if (_allowOpenAccess != null && !_allowOpenAccess()) throw new BusException("opening garage doors and gates from the panel is disabled (security.allowOpenAccess is false)");
            RequireConfirm(o, "opening");
            RequirePin(o, clientKey);
        }
    }
}
