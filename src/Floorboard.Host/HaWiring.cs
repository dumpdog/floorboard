using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Ha;

namespace Floorboard.Host
{
    /// <summary>The Home Assistant source: HA websocket API (url = config ha.url, long-lived token from ha.tokenFile, never logged).</summary>
    public sealed class HaWiring : ISourceBundle
    {
        public static ISourceBundle CreateHaSource(Config c, Action<string> log, Func<bool> needsActionPin = null)
        {
            string token = Config.ReadSecret(c.HaTokenFile);
            if (string.IsNullOrEmpty(token))
            {
                log("ERR HA token missing (" + c.HaTokenFile + "): running with an empty model");
                return new EmptySource("ha", "no token in " + c.HaTokenFile, log);
            }
            return new HaWiring(c, token, log, needsActionPin);
        }

        private readonly HaSource _ha; private readonly string _url;
        private HaWiring(Config c, string token, Action<string> log, Func<bool> needsActionPin)
        {
            _url = c.HaUrl;
            _ha = HaSource.Create(new HaOptions
            {
                Url = c.HaUrl, Token = token, Log = log,
                Exclude = new System.Collections.Generic.List<string>(c.HaExclude),
                Actions = new System.Collections.Generic.List<string>(c.HaActions),
                ConfirmActions = new System.Collections.Generic.List<string>(c.HaConfirmActions),
                Switches = new System.Collections.Generic.List<string>(c.HaSwitches),
                LightSwitches = c.HaLightSwitches == null ? null : new System.Collections.Generic.List<string>(c.HaLightSwitches),
                AllowArm = c.AllowArm, AllowDisarm = c.AllowDisarm,
                AllowUnlock = c.AllowUnlock, AllowOpenAccess = c.AllowOpenAccess,
                NeedsActionPin = needsActionPin,
            });
        }

        public HaSource Source { get { return _ha; } }
        public string Name { get { return "ha"; } }
        public IHomeControl Engine { get { return _ha; } }
        public IClimateControl Climate { get { return _ha; } }
        public Task RunAsync(CancellationToken ct) { return _ha.RunAsync(ct); }
        public string Health() { return (_ha.IsUp ? "HA UP" : "HA DOWN" + (string.IsNullOrEmpty(_ha.LastError) ? "" : " (" + _ha.LastError + ")")) + ", " + _url; }
        /// <summary>Link each media room to the configured "ha" player on the same entity. Safe to call more than once and before the model is loaded.</summary>
        public void OnModelReady(Floorboard.Core.Media.PlayerHubHook players)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cfg in players.Configs)
                if (cfg.Kind == "ha" && !string.IsNullOrEmpty(cfg.EntityId) && !map.ContainsKey(cfg.EntityId)) map[cfg.EntityId] = cfg.Id;
            _ha.LinkPlayers(map);
            _ha.HideMediaEntities(players.Sources.EntityIds);   // a line-in source (turntable on a Sonos Port) is a source, not a media device of its room
        }
        public void Dispose() { }
    }
}
