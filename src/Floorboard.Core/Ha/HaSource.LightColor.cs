using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Colour temperature (Kelvin only), HS colour and effects of light.* (STATE-BUS v1.23).</summary>
    public sealed partial class HaSource : ILightColorControl
    {
        private const int DefaultKelvinMin = 2000, DefaultKelvinMax = 6500;
        private static readonly string[] HsCapableModes = { "hs", "rgb", "rgbw", "rgbww", "xy" };

        /// <summary>Fills the colour fields of a light.* entity. Call it after On is set: the active values are only kept while the light is on.</summary>
        private static void PopulateLightColor(Light light, JObject st)
        {
            var supported = Attr(st, "supported_color_modes") as JArray;
            var modes = supported == null ? new List<string>() : supported.Select(m => Str(m).ToLowerInvariant()).ToList();
            bool ct = modes.Contains("color_temp");
            light.ColorModes = new List<string>();
            if (ct) light.ColorModes.Add("ct");
            if (modes.Any(m => HsCapableModes.Contains(m))) light.ColorModes.Add("hs");

            light.KelvinMin = ct ? KelvinOf(Attr(st, "min_color_temp_kelvin")) ?? DefaultKelvinMin : (int?)null;
            light.KelvinMax = ct ? KelvinOf(Attr(st, "max_color_temp_kelvin")) ?? DefaultKelvinMax : (int?)null;
            if (ct && light.KelvinMin >= light.KelvinMax) { light.KelvinMin = DefaultKelvinMin; light.KelvinMax = DefaultKelvinMax; }

            light.Kelvin = light.On ? KelvinOf(Attr(st, "color_temp_kelvin")) : null;
            light.Hs = light.On ? HsOf(Attr(st, "hs_color")) : null;

            var effects = Attr(st, "effect_list") as JArray;
            light.Effects = effects == null ? new List<string>() : effects.Select(e => Str(e)).Where(e => !string.IsNullOrWhiteSpace(e)).Distinct().ToList();
            light.Effect = light.On ? Str(Attr(st, "effect")).Trim() : "";
        }

        /// <summary>A whole, plausible Kelvin value, else null.</summary>
        private static int? KelvinOf(JToken t)
        {
            var v = Dbl(t);
            return v.HasValue && v.Value >= 1 && v.Value <= 100000 ? (int)Math.Round(v.Value) : (int?)null;
        }

        private static double[] HsOf(JToken t)
        {
            var a = t as JArray; if (a == null || a.Count != 2) return null;
            if (a.Any(x => x.Type != JTokenType.Integer && x.Type != JTokenType.Float)) return null;
            double h = (double)a[0], s = (double)a[1]; if (double.IsNaN(h) || double.IsNaN(s)) return null;
            return new[] { Math.Round(Math.Max(0, Math.Min(360, h)), 1), Math.Round(Math.Max(0, Math.Min(100, s)), 1) };
        }

        /// <summary>light.turn_on with the given values; Home Assistant switches the light on when it is off.</summary>
        public async Task SetLightColorAsync(int id, int? kelvin, double? hue, double? sat, string effect, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "light"); var data = new JObject();
            if (kelvin.HasValue) data["color_temp_kelvin"] = kelvin.Value;
            if (hue.HasValue && sat.HasValue) data["hs_color"] = new JArray(hue.Value, sat.Value);
            if (!string.IsNullOrEmpty(effect)) data["effect"] = effect;
            if (data.Count == 0) throw new FloorboardException("no light colour given");
            await CallServiceAsync("light", "turn_on", e, data, ct).ConfigureAwait(false);
        }
    }
}
