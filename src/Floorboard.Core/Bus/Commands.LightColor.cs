using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    /// <summary>light.color (STATE-BUS v1.23): exactly one of kelvin, hs or effect, checked against what the light supports.</summary>
    public sealed partial class CommandDispatcher
    {
        private async Task DispatchLightColorAsync(JObject o, CancellationToken ct)
        {
            var g = _engine as ILightColorControl; if (g == null) throw new BusException("this source has no light colours");
            var l = Light(Id(o));
            bool kelvin = Given(o, "kelvin"), hs = Given(o, "hs"), effect = Given(o, "effect");
            if ((kelvin ? 1 : 0) + (hs ? 1 : 0) + (effect ? 1 : 0) != 1) throw new BusException("light.color needs exactly one of kelvin, hs or effect");
            if (kelvin)
            {
                if (!l.ColorModes.Contains("ct")) throw new BusException("light " + l.Id + " has no colour temperature");
                int k = (int)Math.Round(Num(o, "kelvin", l.KelvinMin ?? 1500, l.KelvinMax ?? 10000));
                await g.SetLightColorAsync(l.Id, k, null, null, null, ct).ConfigureAwait(false);
            }
            else if (hs)
            {
                if (!l.ColorModes.Contains("hs")) throw new BusException("light " + l.Id + " has no colour");
                var a = o["hs"] as JArray;
                if (a == null || a.Count != 2 || a.Any(x => x.Type != JTokenType.Integer && x.Type != JTokenType.Float)) throw new BusException("hs must be [hue, saturation]");
                double h = (double)a[0], s = (double)a[1];
                if (!(h >= 0 && h <= 360) || !(s >= 0 && s <= 100)) throw new BusException("hs must be [0..360, 0..100]");
                await g.SetLightColorAsync(l.Id, null, h, s, null, ct).ConfigureAwait(false);
            }
            else
            {
                var t = o["effect"]; if (t.Type != JTokenType.String) throw new BusException("missing or invalid effect");
                string name = (string)t;
                if (!l.Effects.Contains(name)) throw new BusException("light " + l.Id + " does not have effect " + (name == "" ? "(none)" : name));
                await g.SetLightColorAsync(l.Id, null, null, null, name, ct).ConfigureAwait(false);
            }
        }

        private static bool Given(JObject o, string name) { var t = o[name]; return t != null && t.Type != JTokenType.Null; }
    }
}
