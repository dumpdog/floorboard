using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>
    /// Glue between the <see cref="IPlayerHub"/> and the state bus: snapshot "players", player.* commands, player deltas and hub messages as bus messages,
    /// and the art lookup.
    /// </summary>
    public sealed class PlayerHubHook : IPlayerHook, IPlayerSources, IDisposable
    {
        public readonly IPlayerHub Hub;
        private readonly Action<string> _log;
        private PanelBus _bus;
        public long DeltasForwarded, MessagesForwarded, ArtServed, ArtMissed;

        public PlayerHubHook(IPlayerHub hub, Action<string> log = null)
        {
            Hub = hub; _log = log ?? (s => { });
            hub.Changed += OnChanged; hub.Message += OnMessage;
        }

        /// <summary>Build the hub from players.json text. A broken file falls back to nothing (logged), never to a crash.</summary>
        /// <param name="ha">Home Assistant url and token for kind "ha" players and haAutoPlayers (the host passes the same HaOptions it gives HaSource, or its own). Without it ha entries are skipped.</param>
        /// <param name="haLink">Test seam: a ready <see cref="IHaLink"/> instead of one built from <paramref name="ha"/>.</param>
        /// <param name="discover">Test seam: the HA media_player list for haAutoPlayers instead of asking Home Assistant.</param>
        public static PlayerHubHook Create(string configJson, Func<string, string> resolveTokenRef, Action<string> log, IMediaHttp http = null, Func<string, string> getEnv = null, string defaultTokenEnv = null,
            HaOptions ha = null, IHaLink haLink = null, Func<List<HaMediaPlayerInfo>> discover = null)
        {
            var file = PlayersConfig.LoadFile(configJson, resolveTokenRef, getEnv, defaultTokenEnv);
            var cfg = file.Players;
            http = http ?? new MediaHttp();
            bool wantHa = file.Auto != null || cfg.Any(c => c.Kind == "ha");
            IHaLink link = haLink;
            if (wantHa && link == null)
            {
                if (ha == null || string.IsNullOrEmpty(ha.Url) || string.IsNullOrEmpty(ha.Token)) { if (log != null) log("WARN players.json has Home Assistant players but no Home Assistant url/token was given: they are skipped"); }
                else { if (ha.Log == null) ha.Log = log; link = new HaLink(ha, http); }
            }
            if (file.Auto != null && link != null)
            {
                try
                {
                    var found = discover != null ? discover() : HaLink.DiscoverAsync(ha, TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                    var added = PlayersConfig.ExpandAuto(file.Auto, found, cfg);
                    cfg.AddRange(added);
                    if (log != null) log("INFO haAutoPlayers added " + added.Count + " player(s): " + string.Join(", ", added.Select(x => x.Id + "=" + x.EntityId)));
                }
                catch (Exception ex) { if (log != null) log("WARN haAutoPlayers: Home Assistant not reachable (" + ex.Message + "); restart the host to retry"); }
            }
            var catalog = new SourceCatalog(file.Sources);
            var hub = PlayerHub.FromConfig(cfg, http, log, null, link, catalog);
            var hook = new PlayerHubHook(hub, log); hook.Configs = cfg; hook.Sources = catalog; return hook;
        }

        public List<PlayerConfig> Configs = new List<PlayerConfig>();
        /// <summary>Line-in sources (kind "sonosLineIn" in players.json): offered on the Sonos players, never players themselves.</summary>
        public SourceCatalog Sources = SourceCatalog.Empty;

        public void Attach(PanelBus bus) { _bus = bus; }
        public void Start() { Hub.Start(); }
        public void Dispose() { Hub.Changed -= OnChanged; Hub.Message -= OnMessage; try { Hub.Dispose(); } catch (Exception) { } }

        // ---- IPlayerHook
        public string SnapshotJson() { return new JArray(Hub.Players.Select(p => p.ToJson())).ToString(Newtonsoft.Json.Formatting.None); }
        public string SourcesJson() { return Sources.ToJsonText(); }
        public bool HasSource(string id) { return Sources.Find(id) != null; }
        public bool HasPlayer(string id) { return Hub.Players.Any(p => p.Id == id); }
        public Task HandleAsync(JObject command, CancellationToken ct) { return Hub.HandleAsync(command); }

        // ---- bus forwarding
        /// <summary>{"v":1,"type":"delta","changes":[...]} : no seq, so the panel applies it without touching the model sequence (STATE-BUS v1.1).</summary>
        public static string DeltaMessage(IEnumerable<PlayerDelta> d)
        {
            return new JObject { ["v"] = 1, ["type"] = "delta", ["changes"] = new JArray(d.Select(x => x.ToJson())) }.ToString(Newtonsoft.Json.Formatting.None);
        }

        private void OnChanged(IReadOnlyList<PlayerDelta> d)
        {
            if (d == null || d.Count == 0) return;
            DeltasForwarded += d.Count;
            var b = _bus; if (b != null) b.Broadcast(DeltaMessage(d));
        }

        private void OnMessage(JObject m)
        {
            if (m == null) return;
            MessagesForwarded++;
            var b = _bus; if (b != null) b.Broadcast(m.ToString(Newtonsoft.Json.Formatting.None));
        }

        // ---- art
        public async Task<ArtResult> GetArtAsync(string playerId, string hash)
        {
            var a = await Hub.GetArtAsync(playerId, hash).ConfigureAwait(false);
            if (a == null || a.Bytes == null) { ArtMissed++; return null; }
            ArtServed++; return a;
        }
    }
}
