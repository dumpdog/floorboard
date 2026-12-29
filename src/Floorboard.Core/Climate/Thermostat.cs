using System.Collections.Generic;

namespace Floorboard.Core.Climate
{
    /// <summary>
    /// A thermostat as the panel sees it (STATE-BUS v1.3), filled in by a home source (Home Assistant climate entities, ...).
    /// Temperatures are in <see cref="Units"/> ("F" or "C"). A thermostat has either one <see cref="Setpoint"/> or a heat/cool pair, never both.
    /// </summary>
    public sealed class Thermostat : Entity
    {
        public string Name = ""; public int RoomId;
        public double? CurrentTemp, Setpoint, SetpointHeat, SetpointCool;
        /// <summary>Lower case: off, heat, cool, auto, heat_cool, ... "" when the tile shows no mode.</summary>
        public string Mode = "";
        public List<string> AvailableModes = new List<string>();
        public string Units = "F"; public double Step = 1; public bool Online = true;
        /// <summary>STATE-BUS v1.20 additive climate telemetry and controls.</summary>
        public string Action = "";
        public double? Humidity;
        public string FanMode = ""; public List<string> FanModes = new List<string>();
        public string PresetMode = ""; public List<string> PresetModes = new List<string>();
        public string SwingMode = ""; public List<string> SwingModes = new List<string>();
        public double? MinTemp, MaxTemp;
        public override string Kind { get { return "thermostat"; } }
        public override IDictionary<string, object> Props()
        {
            return new Dictionary<string, object>
            {
                { "name", Name }, { "roomId", RoomId }, { "currentTemp", CurrentTemp }, { "setpoint", Setpoint }, { "setpointHeat", SetpointHeat }, { "setpointCool", SetpointCool },
                { "mode", Mode }, { "availableModes", new List<string>(AvailableModes) }, { "units", Units }, { "step", Step }, { "online", Online },
                { "action", Action ?? "" }, { "humidity", Humidity },
                { "fanMode", FanMode ?? "" }, { "fanModes", new List<string>(FanModes) },
                { "presetMode", PresetMode ?? "" }, { "presetModes", new List<string>(PresetModes) },
                { "swingMode", SwingMode ?? "" }, { "swingModes", new List<string>(SwingModes) },
                { "minTemp", MinTemp }, { "maxTemp", MaxTemp },
            };
        }
    }
}
