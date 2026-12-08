using System;
using Floorboard.Core;
using Floorboard.Core.Climate;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    /// <summary>Static facts about one thermostat tile, read once from its UI definition: which property feeds which part of the standard thermostat control.</summary>
    public sealed class ThermostatSpec
    {
        public int Id; public string Name = ""; public int RoomId;
        public string TempProp, UnitsProp, HeatProp, CoolProp, AutoProp;
        public bool HeatEnabled, CoolEnabled, AutoEnabled;
        /// <summary>"tekmar": mode in property modeSel, written with command setModeSel ("Heat"). "ha": mode in property mode, choices in mdK0..9/mdV0..9, command setMode (hvac key). "": mode unknown, read only.</summary>
        public string ModeStyle = "";
        public bool Range { get { return HeatProp != null && CoolProp != null; } }
        /// <summary>The setpoint property when there is exactly one.</summary>
        public string SingleProp { get { return Range ? null : (AutoProp ?? HeatProp ?? CoolProp); } }
        public static string SetCommand(string prop) { return "set" + char.ToUpperInvariant(prop[0]) + prop.Substring(1); }
    }

    /// <summary>
    /// Finds thermostat tiles in the Configure Pro v2 device list and reads their state. The tiles' own commands are the only path: REST /thermostats
    /// lists native thermostats only and v2 has no thermostat capability for driver tiles (findings 2026-12-07, research\climate-2026-12-07).
    /// A tile qualifies when its <c>extension:uiDefinition</c> holds a standard &lt;thermostat&gt; control; its bindings (setpointheat="{heatSet}") name the properties.
    /// </summary>
    public static class ThermostatReader
    {
        public const string UiProp = "extension:uiDefinition";

        /// <summary>The spec for a v2 device DTO ({Id, Name, LocationId, PropertyValues}), or null if it is not a thermostat tile.</summary>
        public static ThermostatSpec Spec(JObject dev)
        {
            var pv = dev == null ? null : dev["PropertyValues"] as JObject; if (pv == null) return null;
            string xml = Parsers.Str(pv[UiProp]); if (xml.IndexOf("<thermostat", StringComparison.Ordinal) < 0) return null;
            XElement th;
            try { th = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "thermostat"); } catch (Exception) { return null; }
            if (th == null) return null;
            var s = new ThermostatSpec { Id = Parsers.Int(dev["Id"]), Name = Parsers.Str(dev["Name"]), RoomId = Parsers.Int(dev["LocationId"]) };
            s.HeatProp = Bind(th, "setpointheat"); s.CoolProp = Bind(th, "setpointcool"); s.AutoProp = Bind(th, "setpointauto");
            s.TempProp = Bind(th, "currenttemperature"); s.UnitsProp = Bind(th, "temperatureunits");
            s.HeatEnabled = Flag(th, "heatmodeenabled"); s.CoolEnabled = Flag(th, "coolmodeenabled"); s.AutoEnabled = Flag(th, "automodeenabled");
            if (s.TempProp == null || (s.HeatProp == null && s.CoolProp == null && s.AutoProp == null)) return null;   // a display-only control: nothing to set
            s.ModeStyle = pv["modeSel"] != null ? "tekmar" : (pv["mdK0"] != null && pv["mode"] != null ? "ha" : "");
            if (s.ModeStyle == "") return null;   // unknown mode control: e.g. the Jandy pool/spa tiles also use the thermostat control for their water temperature. Add a style here for another driver.
            return s;
        }

        private static string Bind(XElement e, string attr)
        {
            var a = e.Attribute(attr); if (a == null) return null;
            string v = a.Value.Trim();
            return v.Length > 2 && v[0] == '{' && v[v.Length - 1] == '}' ? v.Substring(1, v.Length - 2) : null;
        }
        private static bool Flag(XElement e, string attr) { var a = e.Attribute(attr); return a != null && a.Value.Trim().Equals("#true", StringComparison.OrdinalIgnoreCase); }

        public static string NormMode(string s) { return (s ?? "").Trim().ToLowerInvariant().Replace(' ', '_'); }

        private static double? Num(JObject pv, string prop)
        {
            if (prop == null) return null; var t = pv[prop]; if (t == null) return null;
            double d;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t;
            if (t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return null;
        }

        /// <summary>The HA tile's mode choices: (key, normalised mode) for each visible slot.</summary>
        public static List<KeyValuePair<string, string>> HaChoices(JObject pv)
        {
            var l = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < 10; i++)
            {
                var v = pv["mdV" + i]; var k = pv["mdK" + i];
                if (k == null || v == null || v.Type != JTokenType.Boolean || !(bool)v) continue;
                string key = Parsers.Str(k); if (key != "") l.Add(new KeyValuePair<string, string>(key, NormMode(key)));
            }
            return l;
        }

        /// <summary>The thermostat state from the device's current property values.</summary>
        public static Thermostat Read(ThermostatSpec s, JObject dev)
        {
            var pv = dev["PropertyValues"] as JObject ?? new JObject();
            var t = new Thermostat { Id = s.Id, Name = Parsers.Str(dev["Name"]) != "" ? Parsers.Str(dev["Name"]) : s.Name, RoomId = dev["LocationId"] == null || dev["LocationId"].Type == JTokenType.Null ? s.RoomId : Parsers.Int(dev["LocationId"]) };
            string units = Parsers.Str(s.UnitsProp == null ? null : pv[s.UnitsProp]);
            t.Units = units.StartsWith("C", StringComparison.OrdinalIgnoreCase) ? "C" : "F"; t.Step = t.Units == "C" ? 0.5 : 1;
            t.CurrentTemp = Num(pv, s.TempProp);
            if (s.Range) { t.SetpointHeat = Num(pv, s.HeatProp); t.SetpointCool = Num(pv, s.CoolProp); }
            else t.Setpoint = Num(pv, s.SingleProp);
            var modes = new List<string> { "off" };
            if (s.ModeStyle == "tekmar")
            {
                if (s.HeatEnabled || s.HeatProp != null && s.CoolProp == null) modes.Add("heat");
                if (s.CoolEnabled) modes.Add("cool");
                if (s.Range) modes.Add("auto");
                t.Mode = NormMode(Parsers.Str(pv["modeSel"]));
            }
            else if (s.ModeStyle == "ha")
            {
                modes = HaChoices(pv).Select(c => c.Value).ToList();
                t.Mode = NormMode(Parsers.Str(pv["mode"]));
            }
            else modes.Clear();
            t.AvailableModes = modes;
            // The tile's own isOnline/isReady flags are false on the working Tekmar tiles, so they are not used: online = driver loaded and the tile does not say "Unavailable" (Home Assistant).
            string load = Parsers.Str(pv["cp.driverConfiguration:driverLoadingStatus"]);
            t.Online = (load == "" || load == "Loaded") && !Parsers.Str(pv["status"]).StartsWith("Unavailable", StringComparison.OrdinalIgnoreCase);
            return t;
        }

        /// <summary>The (command, value) that sets a mode, or null if the mode is not offered.</summary>
        public static KeyValuePair<string, string>? ModeCommand(ThermostatSpec s, JObject dev, string mode)
        {
            mode = NormMode(mode);
            if (s.ModeStyle == "tekmar") return new KeyValuePair<string, string>("setModeSel", mode.Length == 0 ? "" : char.ToUpperInvariant(mode[0]) + mode.Substring(1));
            if (s.ModeStyle == "ha")
            {
                var pv = dev["PropertyValues"] as JObject ?? new JObject();
                var c = HaChoices(pv).FirstOrDefault(x => x.Value == mode);
                return c.Key == null ? (KeyValuePair<string, string>?)null : new KeyValuePair<string, string>("setMode", c.Key);
            }
            return null;
        }
    }
}
