using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Floorboard.Core;
using Floorboard.Core.Media;
using Floorboard.Sources.CrestronHome;

namespace Floorboard.Host
{
    /// <summary>The optional Crestron Home source (Floorboard.Sources.CrestronHome): Configure Pro v2 websocket + REST. Login from credentialsFile ({"user":..,"password":..}).</summary>
    public sealed class CrestronWiring : ISourceBundle
    {
        private readonly CpV2Client _v2; private readonly RestClient _rest; private readonly Action<string> _log;
        private string _state = "starting";

        public static ISourceBundle Create(Config c, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(c.CrestronHost))
            {
                log("ERR source is crestron but crestron.host is not set: running with an empty model");
                return new EmptySource("crestron", "crestron.host is not set in config.json", log);
            }
            string user = null, pass = null;
            try { var j = JObject.Parse(Config.ReadSecret(c.CrestronCredentialsFile) ?? "{}"); user = (string)j["user"]; pass = (string)j["password"]; } catch (Exception) { }
            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
            {
                log("ERR crestron credentials missing or unreadable (" + c.CrestronCredentialsFile + "): running with an empty model");
                return new EmptySource("crestron", "no credentials in " + c.CrestronCredentialsFile, log);
            }
            return new CrestronWiring(c, user, pass, log);
        }

        private CrestronWiring(Config c, string user, string pass, Action<string> log)
        {
            _log = log; Host = c.CrestronHost;
            var http = new HttpWebRequestHttp(c.CrestronHost);
            _v2 = new CpV2Client(new CpV2Options { Host = c.CrestronHost, UserName = user, Password = pass, Log = log }, http);
            _rest = new RestClient(http, c.CrestronHost, () => _v2.HttpPort, () => _v2.WebApiToken);
            Engine = new SyncEngine(new HomeModel(), _v2, _rest, log);
            Climate = new ClimateService(Engine.Model, _v2, log);
        }

        public string Host { get; private set; }
        public string Name { get { return "crestron"; } }
        public SyncEngine Engine { get; private set; }
        IHomeControl ISourceBundle.Engine { get { return Engine; } }
        IClimateControl ISourceBundle.Climate { get { return Climate; } }
        public ClimateService Climate { get; private set; }

        public async Task RunAsync(CancellationToken ct)
        {
            var v2task = _v2.RunAsync(ct);
            for (int i = 0; i < 80 && !_v2.IsUp && !ct.IsCancellationRequested; i++) await Task.Delay(250, ct).ConfigureAwait(false);
            _log("INFO v2: " + (_v2.IsUp ? "up" : "DOWN (" + _v2.LastError + ")"));
            try { await Engine.PollAllAsync(ct).ConfigureAwait(false); await Climate.DiscoverAsync(ct).ConfigureAwait(false); await Climate.PollAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log("ERR first load: " + ex.Message); }
            _state = "running";
            var loops = new[] { Engine.RunAsync(ct), Climate.RunAsync(ct), v2task };
            try { await Task.WhenAll(loops).ConfigureAwait(false); } catch (Exception) { }
        }

        /// <summary>
        /// Link Crestron Home media sources to players: an explicit "crestronSourceId" in the player's players.json entry stays; otherwise the first source whose name
        /// contains the player's name (or "plexamp" for kind plexamp) is used. Linked sources carry the playerId and rooms playing them form an audio group.
        /// </summary>
        public void OnModelReady(PlayerHubHook players)
        {
            Engine.PlayerCommand = (cmd, ct) => players.HandleAsync(cmd, ct);
            var map = new Dictionary<int, string>();
            foreach (var c in players.Configs)
            {
                int? sid = null; var t = c.Raw == null ? null : c.Raw["crestronSourceId"];
                if (t != null && t.Type == JTokenType.Integer) sid = (int)t;
                if (sid == null)
                {
                    string[] needles = c.Kind == "plexamp" ? new[] { "plexamp", c.Name } : new[] { c.Name };
                    foreach (var m in Engine.Model.Media)
                    {
                        var s = m.Sources.FirstOrDefault(x => needles.Any(n => !string.IsNullOrEmpty(n) && x.Name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0));
                        if (s != null) { sid = s.Id; _log("INFO [players] player " + c.Id + " matched Crestron source '" + s.Name + "' (" + s.Id + ")"); break; }
                    }
                    if (sid == null) _log("INFO [players] player " + c.Id + ": no Crestron Home source named like '" + c.Name + "' (set crestronSourceId in players.json)");
                }
                if (sid.HasValue) map[sid.Value] = c.Id;
            }
            Engine.SetPlayerLinks(map);
        }

        public string Health()
        {
            return (_v2.IsUp ? "v2 UP" : "v2 DOWN" + (string.IsNullOrEmpty(_v2.LastError) ? "" : " (" + _v2.LastError + ")")) + ", REST " + (string.IsNullOrEmpty(_rest.LastError) ? "ok" : "ERROR " + _rest.LastError)
                + ", host " + Host + ", polls " + Engine.Polls + " (" + Engine.PollErrors + " errors), v2 events " + Engine.V2Events + ", " + _state;
        }

        public void Dispose() { }
    }
}
