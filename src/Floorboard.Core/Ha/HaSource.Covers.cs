using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Home Assistant cover.* -> <see cref="Cover"/>: shades, blinds, curtains, garage doors and gates (STATE-BUS v1.19).</summary>
    public sealed partial class HaSource : ICoverControl
    {
        // Home Assistant CoverEntityFeature
        private const int CoverFeatOpen = 1, CoverFeatClose = 2, CoverFeatSetPosition = 4, CoverFeatStop = 8,
            CoverFeatOpenTilt = 16, CoverFeatCloseTilt = 32, CoverFeatStopTilt = 64, CoverFeatSetTiltPosition = 128;
        private const string OpenAccessDisabled = "opening garage doors and gates from the panel is disabled (security.allowOpenAccess is false)";

        private Entity BuildCover(int id, string eid, JObject st, string name, string state)
        {
            int f = (int)(Dbl(Attr(st, "supported_features")) ?? 0);
            string deviceClass = CoverClassOf(eid, st);
            return new Cover
            {
                Id = id, Name = name, RoomId = RoomOf(eid), Online = state != "unavailable", EntityId = eid, DeviceClass = deviceClass,
                State = CoverState(state),
                Position = Percent(Attr(st, "current_position")), Tilt = Percent(Attr(st, "current_tilt_position")),
                CanOpen = (f & CoverFeatOpen) != 0, CanClose = (f & CoverFeatClose) != 0, CanPosition = (f & CoverFeatSetPosition) != 0,
                CanStop = (f & CoverFeatStop) != 0, CanTilt = (f & CoverFeatSetTiltPosition) != 0,
                Guarded = deviceClass == "garage" || deviceClass == "gate" || deviceClass == "door",
                CanOpenAccess = _o.AllowOpenAccess, NeedsPin = NeedsActionPin(),
            };
        }

        /// <summary>The state's device_class, else the registry's device_class or original_device_class, in lower case ("" when none is set).</summary>
        private string CoverClassOf(string eid, JObject st)
        {
            string c = Str(Attr(st, "device_class")); JObject reg;
            if (c == "" && _entReg.TryGetValue(eid, out reg)) { c = Str(reg["device_class"]); if (c == "") c = Str(reg["original_device_class"]); }
            return c.ToLowerInvariant();
        }

        private static string CoverState(string state)
        {
            switch (state)
            {
                case "open": case "opening": case "closed": case "closing": case "stopped": return state;
                default: return "unknown";
            }
        }

        /// <summary>A whole percentage from 0 to 100 (some devices report 101), or null when the attribute is absent.</summary>
        private static int? Percent(JToken t)
        {
            var v = Dbl(t); if (!v.HasValue || double.IsNaN(v.Value)) return null;
            return (int)Math.Round(Math.Max(0, Math.Min(100, v.Value)));
        }

        private Cover CoverOf(int id) { var c = _model.GetCover(id); if (c == null) throw new FloorboardException("unknown cover " + id); return c; }

        public async Task OpenCoverAsync(int id, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "cover");
            if (CoverOf(id).Guarded && !_o.AllowOpenAccess) throw new FloorboardException(OpenAccessDisabled);
            await CallServiceAsync("cover", "open_cover", e, null, ct).ConfigureAwait(false);
        }

        public Task CloseCoverAsync(int id, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("cover", "close_cover", EntityOf(id, "cover"), null, ct); }

        public Task StopCoverAsync(int id, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("cover", "stop_cover", EntityOf(id, "cover"), null, ct); }

        public async Task SetCoverPositionAsync(int id, int position, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "cover"); position = Math.Max(0, Math.Min(100, position)); var cur = CoverOf(id);
            if (cur.Guarded && cur.IsOpeningTo(position) && !_o.AllowOpenAccess) throw new FloorboardException(OpenAccessDisabled);
            await CallServiceAsync("cover", "set_cover_position", e, new JObject { ["position"] = position }, ct).ConfigureAwait(false);
        }

        public Task SetCoverTiltAsync(int id, int tilt, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("cover", "set_cover_tilt_position", EntityOf(id, "cover"), new JObject { ["tilt_position"] = Math.Max(0, Math.Min(100, tilt)) }, ct); }
    }
}
