using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Climate;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>climate.* -> thermostats, with the optional telemetry and fan / preset / swing modes of STATE-BUS v1.20.</summary>
    public sealed partial class HaSource : IClimateExtras
    {
        private static readonly HashSet<string> HvacActions = new HashSet<string>(StringComparer.Ordinal)
        { "heating", "cooling", "drying", "fan", "preheating", "defrosting", "idle", "off" };

        private Entity BuildThermostat(int id, string eid, JObject st, string name, string state)
        {
            var t = new Thermostat { Id = id, Name = name, RoomId = RoomOf(eid), Units = _tempUnit, Online = state != "unavailable" };
            t.CurrentTemp = Dbl(Attr(st, "current_temperature"));
            var lo = Dbl(Attr(st, "target_temp_low")); var hi = Dbl(Attr(st, "target_temp_high"));
            if (lo.HasValue && hi.HasValue) { t.SetpointHeat = lo; t.SetpointCool = hi; } else t.Setpoint = Dbl(Attr(st, "temperature"));
            t.Step = Dbl(Attr(st, "target_temp_step")) ?? (_tempUnit == "C" ? 0.5 : 1);
            var modes = Attr(st, "hvac_modes") as JArray; if (modes != null) t.AvailableModes = modes.Select(m => Str(m)).Where(m => m != "").ToList();
            t.Mode = state == "unavailable" || state == "unknown" ? "" : state;

            string action = Str(Attr(st, "hvac_action")).ToLowerInvariant(); t.Action = HvacActions.Contains(action) ? action : "";
            // 0 % is what an unconfigured humidity sensor reports, not a reading
            var hum = R1(Dbl(Attr(st, "current_humidity"))); t.Humidity = hum > 0 && hum <= 100 ? hum : null;
            t.FanModes = ModeNames(st, "fan_modes"); t.FanMode = ModeName(Attr(st, "fan_mode"));
            t.PresetModes = ModeNames(st, "preset_modes"); t.PresetMode = ModeName(Attr(st, "preset_mode"));
            t.SwingModes = ModeNames(st, "swing_modes"); t.SwingMode = ModeName(Attr(st, "swing_mode"));
            double? min = Dbl(Attr(st, "min_temp")), max = Dbl(Attr(st, "max_temp"));
            if (Finite(min) && Finite(max) && min < max) { t.MinTemp = min; t.MaxTemp = max; }
            return t;
        }

        private static bool Finite(double? v) { return v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value); }

        /// <summary>The mode name, or "" for a placeholder without any letter or digit (some integrations list "-").</summary>
        private static string ModeName(JToken t) { string s = Str(t); return s.Any(char.IsLetterOrDigit) ? s : ""; }

        private static List<string> ModeNames(JObject st, string attr)
        {
            var a = Attr(st, attr) as JArray;
            return a == null ? new List<string>() : a.Select(ModeName).Where(m => m != "").Distinct().ToList();
        }

        public Task SetFanModeAsync(int id, string mode, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("climate", "set_fan_mode", EntityOf(id, "climate"), new JObject { ["fan_mode"] = mode }, ct); }
        public Task SetPresetModeAsync(int id, string mode, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("climate", "set_preset_mode", EntityOf(id, "climate"), new JObject { ["preset_mode"] = mode }, ct); }
        public Task SetSwingModeAsync(int id, string mode, CancellationToken ct = default(CancellationToken))
        { return CallServiceAsync("climate", "set_swing_mode", EntityOf(id, "climate"), new JObject { ["swing_mode"] = mode }, ct); }
    }
}
