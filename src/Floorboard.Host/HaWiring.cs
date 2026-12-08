using System;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Ha;

namespace Floorboard.Host
{
    /// <summary>The Home Assistant source: HA websocket API (url = config ha.url, long-lived token from ha.tokenFile, never logged).</summary>
    public sealed class HaWiring : ISourceBundle
    {
        public static ISourceBundle CreateHaSource(Config c, Action<string> log)
        {
            string token = Config.ReadSecret(c.HaTokenFile);
            if (string.IsNullOrEmpty(token))
            {
                log("ERR HA token missing (" + c.HaTokenFile + "): running with an empty model");
                return new EmptySource("ha", "no token in " + c.HaTokenFile, log);
            }
            return new HaWiring(c, token, log);
        }

        private readonly HaSource _ha; private readonly string _url;
        private HaWiring(Config c, string token, Action<string> log)
        {
            _url = c.HaUrl;
            _ha = HaSource.Create(new HaOptions { Url = c.HaUrl, Token = token, Log = log, Exclude = new System.Collections.Generic.List<string>(c.HaExclude), AllowArm = c.AllowArm, AllowDisarm = c.AllowDisarm });
        }

        public HaSource Source { get { return _ha; } }
        public string Name { get { return "ha"; } }
        public IHomeControl Engine { get { return _ha; } }
        public IClimateControl Climate { get { return _ha; } }
        public Task RunAsync(CancellationToken ct) { return _ha.RunAsync(ct); }
        public string Health() { return (_ha.IsUp ? "HA UP" : "HA DOWN" + (string.IsNullOrEmpty(_ha.LastError) ? "" : " (" + _ha.LastError + ")")) + ", " + _url; }
        public void OnModelReady(Floorboard.Core.Media.PlayerHubHook players) { }
        public void Dispose() { }
    }
}
