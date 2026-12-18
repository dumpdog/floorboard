using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>The set of native players (Plexamp and Home Assistant media_players). Wire it into the host: Start(), Changed -> deltas, Message -> panel, HandleAsync for player.* commands, GetArtAsync for the art URL.</summary>
    public sealed class PlayerHub : IPlayerHub
    {
        private readonly Dictionary<string, IPlayer> _players = new Dictionary<string, IPlayer>();
        private readonly List<string> _order = new List<string>();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly IHaLink _link;

        public event Action<IReadOnlyList<PlayerDelta>> Changed;
        public event Action<JObject> Message;

        /// <param name="link">Started and stopped with the hub when given (the shared Home Assistant session of the "ha" players).</param>
        public PlayerHub(IEnumerable<IPlayer> players, IHaLink link = null)
        {
            _link = link;
            foreach (var p in players)
            {
                _players[p.Id] = p; _order.Add(p.Id);
                p.Changed += d => { var h = Changed; if (h != null) h(d); };
                p.Message += m => { var h = Message; if (h != null) h(m); };
            }
        }

        /// <param name="ha">The Home Assistant session for kind "ha" players; without it those entries are skipped (logged).</param>
        public static PlayerHub FromConfig(IEnumerable<PlayerConfig> cfg, IMediaHttp http, Action<string> log = null, Func<long> now = null, IHaLink ha = null, SourceCatalog sources = null)
        {
            var list = new List<IPlayer>(); var cfgs = cfg.ToList();
            foreach (var c in cfgs)
            {
                if (c.Kind == "plexamp") list.Add(new PlexampPlayer(c, http, log, now));
                else if (c.Kind == "ha")
                {
                    if (ha == null) { if (log != null) log("[hub] skipping player " + c.Id + ": kind ha needs Home Assistant settings (url and token)"); continue; }
                    list.Add(new HaMediaPlayer(c, ha, log, now));
                }
                else { if (log != null) log("[hub] skipping player " + c.Id + ": unsupported kind " + c.Kind); }
            }
            // an HA player shows (and searches) the Plex library of a Plexamp player and plays its items; libraryPlayer "" = none, absent = the first Plexamp player
            var plex = list.OfType<PlexampPlayer>().ToList();
            foreach (var h in list.OfType<HaMediaPlayer>())
            {
                var c = cfgs.First(x => x.Id == h.Id);
                if (c.LibraryPlayer == "") continue;
                var src = c.LibraryPlayer == null ? plex.FirstOrDefault() : plex.FirstOrDefault(x => x.Id == c.LibraryPlayer);
                if (src == null && c.LibraryPlayer != null && log != null) log("[hub] player " + c.Id + ": libraryPlayer " + c.LibraryPlayer + " is not a configured plexamp player");
                h.Library = src;
                h.Sources = sources;
            }
            return new PlayerHub(list, ha);
        }

        /// <summary>The Plexamp player with this id (null for other kinds).</summary>
        public PlexampPlayer Get(string id) { IPlayer p; return _players.TryGetValue(id ?? "", out p) ? p as PlexampPlayer : null; }

        /// <summary>Any player by id.</summary>
        public IPlayer GetPlayer(string id) { IPlayer p; return _players.TryGetValue(id ?? "", out p) ? p : null; }

        public IReadOnlyList<PlayerState> Players { get { return _order.Select(i => _players[i].State).ToList(); } }

        public void Start() { if (_link != null) _link.Start(); foreach (var p in _players.Values) p.Start(); }
        public void Stop() { foreach (var p in _players.Values) p.Stop(); if (_link != null) _link.Stop(); }
        public void Dispose() { Stop(); _cts.Cancel(); }

        public async Task HandleAsync(JObject cmd)
        {
            string id = (string)cmd["player"], req = (string)cmd["reqId"];
            var p = GetPlayer(id);
            if (p == null)
            {
                var h = Message;
                if (h != null) h(new JObject { ["v"] = 1, ["type"] = "error", ["reqId"] = req == null ? JValue.CreateNull() : (JToken)req, ["message"] = "unknown player" });
                return;
            }
            try { await p.HandleCommandAsync(cmd, _cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        public async Task<ArtResult> GetArtAsync(string playerId, string hash)
        {
            var p = GetPlayer(playerId); if (p == null || string.IsNullOrEmpty(hash)) return null;
            try { return await p.GetArtAsync(hash, _cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return null; } catch (Exception) { return null; }
        }
    }
}
