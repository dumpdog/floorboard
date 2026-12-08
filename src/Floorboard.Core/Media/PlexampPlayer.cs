using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    public sealed class MediaException : Exception { public MediaException(string m) : base(m) { } }

    /// <summary>
    /// One headless Plexamp (Plex Companion HTTP API on port 32500) plus the Plex server it plays from. Port of backend-plex.js.
    /// The Plex token is only ever sent to the Plex server (query parameter, as the working emulator does) and to Plexamp's playMedia;
    /// it is never logged (every log line passes through Redact), never part of a panel-visible URL, and art hashes are one-way.
    /// </summary>
    public sealed class PlexampPlayer : IPlayer, ILibrarySource
    {
        public const int PollMs = 1500;
        private static readonly Regex ArtPath = new Regex(@"^/(library/metadata|playlists)/\d+/(thumb|composite|art)(/\d+)?$", RegexOptions.Compiled);

        private readonly PlayerConfig _cfg;
        private readonly IMediaHttp _http;
        private readonly Action<string> _log;
        private readonly Func<long> _now;
        private readonly string _token;
        private readonly string _clientId;
        private readonly object _gate = new object();
        private readonly SemaphoreSlim _wake = new SemaphoreSlim(0, 1);
        private readonly SemaphoreSlim _initLock = new SemaphoreSlim(1, 1);
        private readonly Dictionary<string, TrackMeta> _meta = new Dictionary<string, TrackMeta>();
        private readonly Dictionary<string, string> _artByHash = new Dictionary<string, string>();
        private readonly Dictionary<string, ArtResult> _artCache = new Dictionary<string, ArtResult>();
        private readonly Queue<string> _artOrder = new Queue<string>();

        private PlayerState _s;
        private CancellationTokenSource _cts;
        private Task _loop;
        private int _failures, _cmd;
        private bool _havePos, _everOnline;
        private string _rk = "", _pqId = "", _pqItem = "", _ampId, _serverId, _section;
        private long _metaRetryAt;
        private bool? _playLean;   // which playMedia form Plexamp accepts: true short, false full, null not known

        public event Action<IReadOnlyList<PlayerDelta>> Changed;
        public event Action<JObject> Message;

        private sealed class TrackMeta { public string Title = "", Artist = "", Album = "", Thumb = ""; public long DurationMs; }

        public PlexampPlayer(PlayerConfig cfg, IMediaHttp http, Action<string> log = null, Func<long> nowMs = null)
        {
            _cfg = cfg; _http = http; _log = log ?? (s => { }); _token = string.IsNullOrEmpty(cfg.Token) ? null : cfg.Token;
            _now = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _clientId = "floorboard-" + Regex.Replace((cfg.Id ?? "player").ToLowerInvariant(), @"\W+", "-");
            _s = new PlayerState { Id = cfg.Id, Name = cfg.Name, Kind = "plexamp" };
        }

        public string Id { get { return _cfg.Id; } }
        public bool HasToken { get { return _token != null; } }
        public PlayerState State { get { lock (_gate) return _s.Clone(); } }
        public long MediaTimeoutOk { get { return 0; } }

        // ------------------------------------------------------------------ logging / secrets
        private string Redact(string s)
        {
            if (s == null) return "";
            if (_token != null) s = s.Replace(_token, "<token>");
            return Regex.Replace(s, @"(?i)(X-Plex-Token=)[^&\s]+", "$1<token>");
        }
        private void Log(string s) { try { _log("[" + _cfg.Id + "] " + Redact(s)); } catch (Exception) { } }

        // ------------------------------------------------------------------ lifecycle
        public void Start()
        {
            lock (_gate)
            {
                if (_loop != null) return;
                _cts = new CancellationTokenSource();
                var ct = _cts.Token;
                _loop = Task.Run(() => LoopAsync(ct));
            }
        }

        public void Stop()
        {
            Task l; CancellationTokenSource c;
            lock (_gate) { l = _loop; c = _cts; _loop = null; _cts = null; }
            if (c == null) return;
            c.Cancel();
            try { if (l != null) l.Wait(3000); } catch (Exception) { }
            c.Dispose();
        }

        public void Dispose() { Stop(); }

        /// <summary>Wake the poll loop now (after a command).</summary>
        public void Kick() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

        private async Task LoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                int delay;
                try { await PollOnceAsync(ct).ConfigureAwait(false); delay = PollMs; }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    _failures++;
                    if (_failures == 1) Log("Plexamp unreachable (" + Short(ex) + "); retrying with back-off 5 s up to 60 s");
                    SetOffline();
                    delay = Backoff.DelayMs(_failures);
                }
                try { await _wake.WaitAsync(delay, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        private static string Short(Exception ex) { var m = ex.Message ?? ""; return m.Length > 120 ? m.Substring(0, 120) : m; }

        private void SetOffline()
        {
            lock (_gate)
            {
                _havePos = false;
                if (!_s.Online && _s.State == "stopped") return;
                var n = _s.Clone(); n.Online = false; n.State = "stopped"; n.CanNext = n.CanPrev = false;
                Publish(n, false);
            }
        }

        // ------------------------------------------------------------------ Plexamp (player API)
        public async Task<string> AmpAsync(string action, IDictionary<string, string> p, int timeoutMs, CancellationToken ct)
        {
            var q = new StringBuilder();
            if (p != null) foreach (var kv in p) q.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value)).Append('&');
            q.Append("commandID=").Append(Interlocked.Increment(ref _cmd));
            var h = new Dictionary<string, string> { { "X-Plex-Client-Identifier", _clientId }, { "X-Plex-Device-Name", "Floorboard" } };
            if (!string.IsNullOrEmpty(_ampId)) h["X-Plex-Target-Client-Identifier"] = _ampId;
            var r = await _http.SendAsync("GET", _cfg.Url + "/player/" + action + "?" + q, h, timeoutMs, false, ct).ConfigureAwait(false);
            if (r.Error != null) throw new MediaException("plexamp " + action + ": " + r.Error);
            if (!r.Ok) throw new MediaException("plexamp " + action + " -> " + r.Status);
            return r.Body;
        }

        private static Dictionary<string, string> P(params string[] kv)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        /// <summary>One timeline read, mapped onto the state. Throws when Plexamp is unreachable.</summary>
        public async Task PollOnceAsync(CancellationToken ct)
        {
            var xml = await AmpAsync("timeline/poll", P("wait", "0"), 5000, ct).ConfigureAwait(false);
            var t = TimelineInfo.Parse(xml);
            if (t == null) throw new MediaException("plexamp timeline: unreadable answer");
            bool wasDown;
            lock (_gate) { wasDown = _failures > 0 || !_everOnline; _failures = 0; }
            if (wasDown)
            {
                Log(_everOnline ? "Plexamp is back online" : "Plexamp online");
                _everOnline = true;
                if (_ampId == null) { try { _ampId = MachineId(await SimpleGet(_cfg.Url + "/resources", 4000, ct).ConfigureAwait(false)); } catch (OperationCanceledException) { throw; } catch (Exception) { } }
            }

            TrackMeta m = null;
            bool haveTrack = t.State != "stopped" && t.RatingKey != "";
            if (haveTrack) m = await MetaAsync(t.RatingKey, ct).ConfigureAwait(false);

            lock (_gate)
            {
                var old = _s; var n = old.Clone();
                n.Online = true; n.State = t.State;
                n.Shuffle = t.Shuffle; n.Repeat = t.Repeat == 1 ? "one" : t.Repeat == 2 ? "all" : "off";
                n.Volume = t.Volume;
                n.CanNext = n.CanPrev = t.State != "stopped";
                _pqId = t.PlayQueueId; _pqItem = t.PlayQueueItemId;
                if (!haveTrack) { n.Title = n.Artist = n.Album = n.ArtUrl = ""; n.DurationMs = 0; }
                else if (m != null)
                {
                    n.Title = m.Title; n.Artist = m.Artist; n.Album = m.Album; n.ArtUrl = ArtUrlFor(m.Thumb);
                    n.DurationMs = t.DurationMs > 0 ? t.DurationMs : m.DurationMs;
                }
                else { n.DurationMs = t.DurationMs; }   // Plex unavailable: keep what we know

                long now = _now();
                long pos = t.State == "stopped" ? 0 : t.TimeMs;
                bool trackChanged = t.RatingKey != _rk;
                bool stateChanged = n.State != old.State || !old.Online;
                long predicted = old.PositionMs + (old.State == "playing" ? now - old.PositionAt : 0);
                bool seek = Math.Abs(pos - predicted) > 2500;
                bool periodic = now - old.PositionAt >= 10000;
                bool emitPos = !_havePos || trackChanged || stateChanged || seek || periodic;
                _rk = t.RatingKey;
                if (emitPos) { n.PositionMs = pos; n.PositionAt = now; _havePos = true; }
                Publish(n, emitPos);
            }
        }

        private static string MachineId(string xml)
        {
            var m = Regex.Match(xml ?? "", "machineIdentifier=\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        private async Task<string> SimpleGet(string url, int timeoutMs, CancellationToken ct)
        {
            var r = await _http.SendAsync("GET", url, null, timeoutMs, false, ct).ConfigureAwait(false);
            if (!r.Ok) throw new MediaException("GET " + (r.Error ?? r.Status.ToString()));
            return r.Body;
        }

        /// <summary>Under the gate. Stores n and raises the real changes (position only when asked).</summary>
        private void Publish(PlayerState n, bool withPos)
        {
            var old = _s; _s = n;
            var d = new List<PlayerDelta>();
            var op = old.Props(); var np = n.Props();
            foreach (var kv in np) if (!HomeModel.SameValue(op[kv.Key], kv.Value)) d.Add(new PlayerDelta { Id = _cfg.Id, Prop = kv.Key, Value = kv.Value });
            if (withPos && (old.PositionMs != n.PositionMs || old.PositionAt != n.PositionAt))
            {
                d.Add(new PlayerDelta { Id = _cfg.Id, Prop = "positionMs", Value = n.PositionMs });
                d.Add(new PlayerDelta { Id = _cfg.Id, Prop = "positionAt", Value = n.PositionAt });
            }
            if (d.Count == 0) return;
            var h = Changed;
            if (h != null) ThreadPool.QueueUserWorkItem(_ => { try { h(d); } catch (Exception) { } });
        }

        // ------------------------------------------------------------------ Plex server
        public async Task<JObject> PlexAsync(string path, string method, int timeoutMs, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(_cfg.PlexUrl)) throw new MediaException("no plexUrl configured");
            var url = _cfg.PlexUrl + path;
            if (_token != null) url += (path.IndexOf('?') >= 0 ? "&" : "?") + "X-Plex-Token=" + Uri.EscapeDataString(_token);
            var h = new Dictionary<string, string> { { "Accept", "application/json" }, { "X-Plex-Client-Identifier", _clientId }, { "X-Plex-Product", "Floorboard" } };
            var r = await _http.SendAsync(method, url, h, timeoutMs, false, ct).ConfigureAwait(false);
            if (r.Error != null) throw new MediaException("plex " + method + " " + Redact(path.Split('?')[0]) + ": " + r.Error);
            if (r.Status == 401) throw new MediaException("Plex needs a token (401): provide tokenEnv or tokenRef for this player");
            if (!r.Ok) throw new MediaException("plex " + method + " " + Redact(path.Split('?')[0]) + " -> " + r.Status);
            if (string.IsNullOrWhiteSpace(r.Body)) return new JObject();
            try { return (JObject)JObject.Parse(r.Body)["MediaContainer"] ?? new JObject(); }
            catch (Exception) { return new JObject(); }
        }

        private Task<JObject> Plex(string path, CancellationToken ct) { return PlexAsync(path, "GET", 10000, ct); }

        private async Task EnsurePlexAsync(CancellationToken ct)
        {
            if (_section != null) return;
            await _initLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_section != null) return;
                if (_serverId == null) _serverId = (string)(await Plex("/identity", ct).ConfigureAwait(false))["machineIdentifier"];
                var dirs = (await Plex("/library/sections", ct).ConfigureAwait(false))["Directory"] as JArray ?? new JArray();
                var music = dirs.Where(d => (string)d["type"] == "artist").ToList();
                string want = (_cfg.Library ?? "").Trim().ToLowerInvariant();
                var pick = want == "" ? null : music.FirstOrDefault(d => ((string)d["title"] ?? "").ToLowerInvariant() == want || (string)d["key"] == want);
                if (want != "" && pick == null) Log("library '" + _cfg.Library + "' not found; music libraries: " + string.Join(", ", music.Select(d => (string)d["title"] + " (" + (string)d["key"] + ")")));
                var use = pick ?? music.FirstOrDefault();
                if (use == null) throw new MediaException("no music library on the Plex server");
                _section = (string)use["key"];
                Log("plex server " + _serverId + ", music section " + _section + " (" + (string)use["title"] + ")");
            }
            finally { _initLock.Release(); }
        }

        private async Task<TrackMeta> MetaAsync(string key, CancellationToken ct)
        {
            lock (_gate) { TrackMeta c; if (_meta.TryGetValue(key, out c)) return c; if (_now() < _metaRetryAt) return null; }
            try
            {
                var mc = await PlexAsync("/library/metadata/" + Uri.EscapeDataString(key), "GET", 4000, ct).ConfigureAwait(false);
                var m = (mc["Metadata"] as JArray ?? new JArray()).FirstOrDefault() as JObject;
                if (m == null) { lock (_gate) _metaRetryAt = _now() + 5000; return null; }
                var v = new TrackMeta
                {
                    Title = (string)m["title"] ?? "", Artist = (string)m["grandparentTitle"] ?? "", Album = (string)m["parentTitle"] ?? "",
                    Thumb = (string)m["thumb"] ?? (string)m["parentThumb"] ?? (string)m["grandparentThumb"] ?? "", DurationMs = m["duration"] != null ? (long)m["duration"] : 0
                };
                lock (_gate) { _meta[key] = v; if (_meta.Count > 300) _meta.Remove(_meta.Keys.First()); }
                return v;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                bool first; lock (_gate) { first = _metaRetryAt == 0; _metaRetryAt = _now() + 5000; }
                if (first) Log("track metadata unavailable: " + Short(ex));
                return null;
            }
        }

        // ------------------------------------------------------------------ art
        private string ArtUrlFor(string thumb)
        {
            if (string.IsNullOrEmpty(thumb) || !ArtPath.IsMatch(thumb)) return "";
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("floorboard-art|" + thumb))).Replace("-", "").Substring(0, 20).ToLowerInvariant();
            lock (_gate) { _artByHash[hash] = thumb; if (_artByHash.Count > 2000) _artByHash.Remove(_artByHash.Keys.First()); }
            return ArtRoute.Url(_cfg.Id, hash);
        }

        public async Task<ArtResult> GetArtAsync(string hash, CancellationToken ct)
        {
            string path;
            lock (_gate)
            {
                ArtResult c; if (_artCache.TryGetValue(hash, out c)) return c;
                if (!_artByHash.TryGetValue(hash, out path)) return null;
            }
            var url = _cfg.PlexUrl + "/photo/:/transcode?width=300&height=300&minSize=1&upscale=1&format=png&url=" + Uri.EscapeDataString(path);
            if (_token != null) url += "&X-Plex-Token=" + Uri.EscapeDataString(_token);
            var r = await _http.SendAsync("GET", url, null, 10000, true, ct).ConfigureAwait(false);
            if (!r.Ok || r.Bytes == null || r.Bytes.Length == 0) return null;
            var a = new ArtResult { Bytes = r.Bytes, ContentType = string.IsNullOrEmpty(r.ContentType) ? "image/png" : r.ContentType };
            lock (_gate)
            {
                _artCache[hash] = a; _artOrder.Enqueue(hash);
                while (_artOrder.Count > 300) _artCache.Remove(_artOrder.Dequeue());
            }
            return a;
        }

        // ------------------------------------------------------------------ commands
        public async Task HandleCommandAsync(JObject cmd, CancellationToken ct)
        {
            string name = (string)cmd["cmd"] ?? "", reqId = (string)cmd["reqId"];
            try
            {
                switch (name)
                {
                    case "player.transport": await TransportAsync((string)cmd["action"], cmd["positionMs"] == null ? 0 : (long)cmd["positionMs"], ct).ConfigureAwait(false); break;
                    case "player.mode":
                        await ModeAsync(cmd["shuffle"] == null || cmd["shuffle"].Type == JTokenType.Null ? (bool?)null : (bool)cmd["shuffle"], (string)cmd["repeat"], ct).ConfigureAwait(false); break;
                    case "player.volume": await SetVolumeAsync((double)cmd["volume"], ct).ConfigureAwait(false); break;
                    case "player.browse":
                        {
                            var path = (string)cmd["path"] ?? "";
                            int start = cmd["start"] == null ? 0 : (int)cmd["start"], count = cmd["count"] == null ? 50 : (int)cmd["count"];
                            var res = await BrowseAsync(path, start, count, ct).ConfigureAwait(false);
                            Raise(res.ToMessage(_cfg.Id, reqId)); break;
                        }
                    case "player.search":
                        {
                            int n = cmd["count"] == null ? 12 : (int)cmd["count"];
                            var res = await SearchAsync((string)cmd["query"], n, ct).ConfigureAwait(false);
                            Raise(res.ToMessage(_cfg.Id, reqId)); break;
                        }
                    case "player.play": await PlayAsync((string)cmd["itemKey"], cmd["shuffle"] != null && (bool)cmd["shuffle"], false, ct).ConfigureAwait(false); break;
                    default: throw new MediaException("unknown player command " + name);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log(name + " failed: " + Short(ex));
                Raise(new JObject { ["v"] = 1, ["type"] = "error", ["reqId"] = reqId == null ? JValue.CreateNull() : (JToken)reqId, ["message"] = Redact(Short(ex)) });
            }
        }

        private void Raise(JObject m) { var h = Message; if (h != null) { try { h(m); } catch (Exception) { } } }

        public async Task TransportAsync(string action, long positionMs, CancellationToken ct)
        {
            string a;
            switch (action)
            {
                case "play": a = "playback/play"; break;
                case "pause": a = "playback/pause"; break;
                case "stop": a = "playback/stop"; break;
                case "next": a = "playback/skipNext"; break;
                case "prev": a = "playback/skipPrevious"; break;
                case "playPause": a = State.State == "playing" ? "playback/pause" : "playback/play"; break;
                case "seek": a = "playback/seekTo"; break;
                default: throw new MediaException("unknown transport action " + action);
            }
            var p = P("type", "music");
            if (action == "seek") p["offset"] = Math.Max(0, positionMs).ToString();
            await AmpAsync(a, p, 8000, ct).ConfigureAwait(false);
            lock (_gate)
            {
                var n = _s.Clone(); bool pos = false;
                if (a.EndsWith("/play")) n.State = "playing"; else if (a.EndsWith("/pause")) n.State = "paused"; else if (a.EndsWith("/stop")) { n.State = "stopped"; n.PositionMs = 0; pos = true; }
                if (action == "seek") { n.PositionMs = Math.Max(0, positionMs); pos = true; }
                if (pos) n.PositionAt = _now();
                Publish(n, pos);
            }
            Kick();
        }

        public async Task ModeAsync(bool? shuffle, string repeat, CancellationToken ct)
        {
            var p = P("type", "music");
            if (shuffle.HasValue) p["shuffle"] = shuffle.Value ? "1" : "0";
            if (repeat != null) p["repeat"] = repeat == "one" ? "1" : repeat == "all" ? "2" : "0";
            if (p.Count == 1) return;
            await AmpAsync("playback/setParameters", p, 8000, ct).ConfigureAwait(false);
            lock (_gate)
            {
                var n = _s.Clone();
                if (shuffle.HasValue) n.Shuffle = shuffle.Value;
                if (repeat != null) n.Repeat = repeat == "one" ? "one" : repeat == "all" ? "all" : "off";
                Publish(n, false);
            }
            Kick();
        }

        /// <summary>Plexamp's own volume (setParameters volume=0..100). The panel contract has no volume command; MediaHost uses this for the silent-test rule.</summary>
        public async Task SetVolumeAsync(double volume01, CancellationToken ct)
        {
            int v = (int)Math.Round(Math.Max(0, Math.Min(1, volume01)) * 100);
            await AmpAsync("playback/setParameters", P("type", "music", "volume", v.ToString()), 8000, ct).ConfigureAwait(false);
            Kick();
        }

        // ------------------------------------------------------------------ playing
        /// <summary>Resolve an itemKey ("album:ID", "artist:ID", "playlist:ID", "track:ID", "track:ID@album:ID", "track:ID@playlist:ID", "queue:ITEMID").</summary>
        public static bool TryResolve(string itemKey, out string containerKey, out string startKey)
        {
            containerKey = startKey = null;
            if (string.IsNullOrEmpty(itemKey)) return false;
            var parts = itemKey.Split('@');
            string first = Single(parts[0]);
            if (first == null) return false;
            if (parts.Length == 1) { containerKey = first; return true; }
            string c = Single(parts[1]);
            if (c == null || !parts[0].StartsWith("track:")) return false;
            containerKey = c; startKey = first; return true;
        }

        private static string Single(string s)
        {
            var m = Regex.Match(s, @"^(album|artist|track|playlist):(\d+)$");
            if (!m.Success) return null;
            return m.Groups[1].Value == "playlist" ? "/playlists/" + m.Groups[2].Value : "/library/metadata/" + m.Groups[2].Value;
        }

        /// <summary>
        /// Build a play queue on the Plex server and tell Plexamp to play it: short playMedia first, full form as the fallback (Caldera gotcha).
        /// dryRun resolves and describes the request without creating a queue or touching Plexamp.
        /// </summary>
        public async Task<string> PlayAsync(string itemKey, bool shuffle, bool dryRun, CancellationToken ct)
        {
            if (itemKey != null && itemKey.StartsWith("queue:"))
            {
                if (dryRun) return "skipTo queue item " + itemKey.Substring(6);
                await SkipToQueueItem(itemKey.Substring(6), ct).ConfigureAwait(false); return "skipTo";
            }
            string container, start;
            if (!TryResolve(itemKey, out container, out start)) throw new MediaException("bad itemKey");
            await EnsurePlexAsync(ct).ConfigureAwait(false);
            string uri = "server://" + _serverId + "/com.plexapp.plugins.library" + container;
            string qs = "type=audio&uri=" + Uri.EscapeDataString(uri) + "&shuffle=" + (shuffle ? 1 : 0) + "&repeat=0&continuous=0&own=1";
            if (start != null) qs += "&key=" + Uri.EscapeDataString(start);
            if (dryRun) return "POST /playQueues?" + qs;
            var pq = await PlexAsync("/playQueues?" + qs, "POST", 15000, ct).ConfigureAwait(false);
            string first = start ?? (string)((pq["Metadata"] as JArray ?? new JArray()).FirstOrDefault() as JObject)?["key"];
            if (string.IsNullOrEmpty(first)) throw new MediaException("empty play queue");
            string wantId = first.Substring(first.LastIndexOf('/') + 1);
            string pqId = (string)pq["playQueueID"];
            bool lean = _playLean != false;
            await AskPlayMedia(lean, first, pqId, ct).ConfigureAwait(false);
            Log("playing " + container + (start != null ? " from " + start : "") + (shuffle ? " shuffled" : ""));
            if (await WaitForTrack(wantId, ct).ConfigureAwait(false)) { _playLean = lean; return lean ? "short" : "full"; }
            if (_playLean == null)
            {
                Log("Plexamp did not start " + first + " with the " + (lean ? "short" : "full") + " playMedia; trying the " + (lean ? "full" : "short") + " one");
                _playLean = !lean;
                await AskPlayMedia(!lean, first, pqId, ct).ConfigureAwait(false);
                if (await WaitForTrack(wantId, ct).ConfigureAwait(false)) return lean ? "full" : "short";
                _playLean = null;
                Log("Plexamp did not start " + first + " with either playMedia form");
            }
            return "unconfirmed";
        }

        public int VerifyDelayMs = 2600;

        private async Task<bool> WaitForTrack(string wantId, CancellationToken ct)
        {
            await Task.Delay(VerifyDelayMs, ct).ConfigureAwait(false);
            try { await PollOnceAsync(ct).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch (Exception) { }
            lock (_gate) return _rk == wantId;
        }

        private Task<string> AskPlayMedia(bool lean, string key, string pqId, CancellationToken ct)
        {
            var p = P("type", "music", "key", key, "offset", "0", "machineIdentifier", _serverId);
            if (!lean)
            {
                var u = new Uri(_cfg.PlexUrl);
                p["providerIdentifier"] = "com.plexapp.plugins.library"; p["address"] = u.Host; p["port"] = u.Port.ToString(); p["protocol"] = u.Scheme;
            }
            p["containerKey"] = "/playQueues/" + pqId + "?own=1&window=200&includeBoundaries=1";
            if (_token != null) p["token"] = _token;
            return AmpAsync("playback/playMedia", p, 25000, ct);
        }

        private async Task SkipToQueueItem(string itemId, CancellationToken ct)
        {
            string pq; lock (_gate) pq = _pqId;
            if (pq == "") throw new MediaException("nothing is queued");
            var q = await Plex("/playQueues/" + Uri.EscapeDataString(pq) + "?own=1&window=200", ct).ConfigureAwait(false);
            var it = (q["Metadata"] as JArray ?? new JArray()).FirstOrDefault(x => (string)x["playQueueItemID"] == itemId);
            if (it == null) throw new MediaException("queue item not found");
            await AmpAsync("playback/skipTo", P("type", "music", "key", (string)it["key"], "playQueueItemID", itemId), 8000, ct).ConfigureAwait(false);
            Kick();
        }

        // ------------------------------------------------------------------ browse
        private async Task<JObject> Page(string path, int start, int n, CancellationToken ct)
        {
            return await Plex(path + (path.IndexOf('?') >= 0 ? "&" : "?") + "X-Plex-Container-Start=" + start + "&X-Plex-Container-Size=" + n, ct).ConfigureAwait(false);
        }

        private static int Total(JObject c) { return c["totalSize"] != null ? (int)c["totalSize"] : c["size"] != null ? (int)c["size"] : 0; }
        private static IEnumerable<JObject> Meta(JObject c) { return (c["Metadata"] as JArray ?? new JArray()).OfType<JObject>(); }

        public async Task<BrowseResult> BrowseAsync(string path, int start, int count, CancellationToken ct)
        {
            path = (path ?? "").Trim('/'); if (start < 0) start = 0; if (count <= 0) count = 50; if (count > 200) count = 200;
            var res = new BrowseResult { Path = path, Start = start };
            if (path == "")
            {
                res.Title = "Home Menu";
                foreach (var e in new[] { new[] { "Playlists", "playlists" }, new[] { "Artists", "artists" }, new[] { "Albums", "albums" }, new[] { "Recently Added", "recent-added" },
                    new[] { "Recently Played", "recent-played" }, new[] { "Songs", "songs" }, new[] { "Favorites", "favorites" }, new[] { "Up Next", "queue" }, new[] { "Search by letter", "search" } })
                    res.Items.Add(new BrowseItem { Title = e[0], Kind = "folder", Path = e[1] });
                res.Total = res.Items.Count; res.Items = res.Items.Skip(start).Take(count).ToList();
                return res;
            }
            await EnsurePlexAsync(ct).ConfigureAwait(false);
            string lib = "/library/sections/" + _section + "/";
            var seg = path.Split('/');
            JObject c; string plexPath; Func<JObject, BrowseItem> mk; int cap = int.MaxValue;
            switch (seg[0])
            {
                case "playlists":
                    res.Title = "Playlists";
                    var all = await LoadPlaylists(ct).ConfigureAwait(false);
                    res.Total = all.Count; res.Items = all.Skip(start).Take(count).Select(PlaylistItem).ToList(); return res;
                case "playlist" when seg.Length == 2:
                    res.Title = "Playlist"; plexPath = "/playlists/" + NumId(seg[1]) + "/items"; mk = t => TrackItem(t, "playlist:" + NumId(seg[1])); break;
                case "artists": res.Title = "Artists"; plexPath = lib + "all?type=8&sort=titleSort"; mk = ArtistItem; break;
                case "artist" when seg.Length == 2: res.Title = "Artist"; plexPath = "/library/metadata/" + NumId(seg[1]) + "/children"; mk = AlbumItem; break;
                case "albums": res.Title = "Albums"; plexPath = lib + "albums?sort=titleSort"; mk = AlbumItem; break;
                case "album" when seg.Length == 2: res.Title = "Album"; plexPath = "/library/metadata/" + NumId(seg[1]) + "/children"; mk = t => TrackItem(t, "album:" + NumId(seg[1])); break;
                case "recent-added": res.Title = "Recently Added"; plexPath = lib + "albums?sort=addedAt:desc"; mk = AlbumItem; cap = 100; break;
                case "recent-played": res.Title = "Recently Played"; plexPath = lib + "albums?sort=lastViewedAt:desc"; mk = AlbumItem; cap = 100; break;
                case "songs": res.Title = "Songs"; plexPath = lib + "all?type=10&sort=titleSort"; mk = t => TrackItem(t, null); break;
                case "favorites": res.Title = "Favorites"; plexPath = lib + "all?type=10&userRating>>=8&sort=lastRatedAt:desc"; mk = t => TrackItem(t, null); cap = 300; break;
                case "queue":
                    res.Title = "Up Next";
                    string pq; lock (_gate) pq = _pqId;
                    if (pq == "") return res;
                    string center; lock (_gate) center = _pqItem;
                    c = await Plex("/playQueues/" + Uri.EscapeDataString(pq) + "?own=1&window=200&center=" + Uri.EscapeDataString(center), ct).ConfigureAwait(false);
                    var items = Meta(c).Select(t => new BrowseItem
                    {
                        Title = (string)t["title"] ?? "", Subtitle = ((string)t["playQueueItemID"] == center ? "Now playing - " : "") + ((string)t["grandparentTitle"] ?? ""),
                        ArtUrl = ArtUrlFor((string)t["thumb"] ?? (string)t["parentThumb"]), Kind = "track", ItemKey = "queue:" + (string)t["playQueueItemID"]
                    }).ToList();
                    res.Total = items.Count; res.Items = items.Skip(start).Take(count).ToList(); return res;
                case "search":
                    return await SearchLettersAsync(seg, res, start, count, ct).ConfigureAwait(false);
                case "find" when seg.Length >= 2:
                    return await FindAsync(Uri.UnescapeDataString(string.Join("/", seg.Skip(1))), res, ct).ConfigureAwait(false);
                default: throw new MediaException("unknown browse path");
            }
            c = await Page(plexPath, start, Math.Max(0, Math.Min(count, cap - start)), ct).ConfigureAwait(false);
            res.Total = Math.Min(Total(c), cap);
            res.Items = Meta(c).Select(mk).ToList();
            return res;
        }

        private static string NumId(string s) { if (!Regex.IsMatch(s, @"^\d+$")) throw new MediaException("bad id"); return s; }
        private static string Sub(JObject m) { return (string)m["grandparentTitle"] ?? (string)m["parentTitle"] ?? ""; }

        private BrowseItem ArtistItem(JObject m)
        {
            string id = (string)m["ratingKey"];
            return new BrowseItem { Title = (string)m["title"] ?? "", Kind = "artist", ArtUrl = ArtUrlFor((string)m["thumb"]), Path = "artist/" + id, ItemKey = "artist:" + id };
        }
        private BrowseItem AlbumItem(JObject m)
        {
            string id = (string)m["ratingKey"];
            return new BrowseItem { Title = (string)m["title"] ?? "", Subtitle = (string)m["parentTitle"] ?? "", Kind = "album", ArtUrl = ArtUrlFor((string)m["thumb"]), Path = "album/" + id, ItemKey = "album:" + id };
        }
        private BrowseItem PlaylistItem(JObject m)
        {
            string id = (string)m["ratingKey"];
            return new BrowseItem { Title = (string)m["title"] ?? "", Subtitle = m["leafCount"] != null ? (string)m["leafCount"] + " tracks" : "", Kind = "playlist", ArtUrl = ArtUrlFor((string)m["composite"]), Path = "playlist/" + id, ItemKey = "playlist:" + id };
        }
        private BrowseItem TrackItem(JObject m, string container)
        {
            string id = (string)m["ratingKey"];
            return new BrowseItem
            {
                Title = (string)m["title"] ?? "", Kind = "track", Subtitle = string.Join(" - ", new[] { (string)m["grandparentTitle"], (string)m["parentTitle"] }.Where(x => !string.IsNullOrEmpty(x))),
                ArtUrl = ArtUrlFor((string)m["thumb"] ?? (string)m["parentThumb"] ?? (string)m["grandparentThumb"]), ItemKey = "track:" + id + (container == null ? "" : "@" + container)
            };
        }

        private List<JObject> _plCache; private long _plAt;
        private async Task<List<JObject>> LoadPlaylists(CancellationToken ct)
        {
            lock (_gate) { if (_plCache != null && _now() - _plAt < 30000) return _plCache; }
            var all = Meta(await Page("/playlists?playlistType=audio", 0, 500, ct).ConfigureAwait(false)).ToList();
            // Plex makes one set of smart playlists per music library; keep only the ones for this library
            var keep = await Task.WhenAll(all.Select(async p =>
            {
                var sm = ((string)p["smart"] ?? "").ToLowerInvariant(); if (sm != "1" && sm != "true") return true;
                try
                {
                    var m = Meta(await Plex("/playlists/" + Uri.EscapeDataString((string)p["ratingKey"]), ct).ConfigureAwait(false)).FirstOrDefault();
                    var sec = Regex.Match(Uri.UnescapeDataString((string)(m == null ? null : m["content"]) ?? ""), @"/library/sections/(\d+)");
                    return !sec.Success || sec.Groups[1].Value == _section;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { return true; }
            })).ConfigureAwait(false);
            var res = all.Where((_, i) => keep[i]).ToList();
            lock (_gate) { _plCache = res; _plAt = _now(); }
            return res;
        }

        private static readonly string[][] Kinds = { new[] { "artists", "8", "Artists" }, new[] { "albums", "9", "Albums" }, new[] { "songs", "10", "Songs" } };

        private async Task<BrowseResult> SearchLettersAsync(string[] seg, BrowseResult res, int start, int count, CancellationToken ct)
        {
            string lib = "/library/sections/" + _section + "/";
            if (seg.Length == 1)
            {
                res.Title = "Search by letter";
                foreach (var k in Kinds) res.Items.Add(new BrowseItem { Title = k[2] + " by letter", Kind = "folder", Path = "search/" + k[0] });
                res.Total = res.Items.Count; return res;
            }
            var kind = Kinds.FirstOrDefault(k => k[0] == seg[1]); if (kind == null) throw new MediaException("unknown search kind");
            if (seg.Length == 2)
            {
                res.Title = kind[2] + " by letter";
                var letters = new List<string[]>();
                try { foreach (var d in (await Plex(lib + "firstCharacter?type=" + kind[1], ct).ConfigureAwait(false))["Directory"] as JArray ?? new JArray()) letters.Add(new[] { (string)d["key"], (string)d["title"] ?? ((string)d["key"]).ToUpperInvariant(), (string)d["size"] ?? "" }); }
                catch (OperationCanceledException) { throw; } catch (Exception) { }
                if (letters.Count == 0) foreach (var ch in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ") letters.Add(new[] { ch.ToString().ToLowerInvariant(), ch.ToString(), "" });
                foreach (var l in letters) res.Items.Add(new BrowseItem { Title = l[1], Subtitle = l[2] != "" ? l[2] + " items" : "", Kind = "folder", Path = "search/" + kind[0] + "/" + Uri.EscapeDataString(l[0]) });
                res.Total = res.Items.Count; res.Items = res.Items.Skip(start).Take(count).ToList(); return res;
            }
            string letter = Uri.UnescapeDataString(seg[2]);
            res.Title = kind[2] + ": " + letter.ToUpperInvariant();
            var c = await Page(lib + "firstCharacter/" + Uri.EscapeDataString(letter) + "?type=" + kind[1] + "&sort=titleSort", start, count, ct).ConfigureAwait(false);
            res.Total = Total(c);
            res.Items = Meta(c).Select(m => kind[0] == "artists" ? ArtistItem(m) : kind[0] == "albums" ? AlbumItem(m) : TrackItem(m, null)).ToList();
            return res;
        }

        /// <summary>Free-text search in the configured music library (Plex /hubs/search). Items are grouped by hub in the order artist, album, track, playlist; each hub holds at most <paramref name="perHub"/> items. Path is "search:&lt;query&gt;".</summary>
        public async Task<BrowseResult> SearchAsync(string query, int perHub, CancellationToken ct)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) throw new MediaException("type something to search for");
            if (query.Length > 100) query = query.Substring(0, 100);
            if (perHub <= 0) perHub = 12; if (perHub > 50) perHub = 50;
            await EnsurePlexAsync(ct).ConfigureAwait(false);
            var res = new BrowseResult { Path = "search:" + query, Title = "Search: " + query };
            var r = await Plex("/hubs/search?query=" + Uri.EscapeDataString(query) + "&sectionId=" + _section + "&limit=" + perHub + "&includeCollections=0", ct).ConfigureAwait(false);
            var hubs = (r["Hub"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            foreach (var type in new[] { "artist", "album", "track", "playlist" })
                foreach (var hub in hubs.Where(h => (string)h["type"] == type))
                    foreach (var m in (hub["Metadata"] as JArray ?? new JArray()).OfType<JObject>().Take(perHub))
                    {
                        if (type == "artist") res.Items.Add(ArtistItem(m)); else if (type == "album") res.Items.Add(AlbumItem(m)); else if (type == "track") res.Items.Add(TrackItem(m, null)); else res.Items.Add(PlaylistItem(m));
                    }
            res.Total = res.Items.Count; return res;
        }

        private async Task<BrowseResult> FindAsync(string text, BrowseResult res, CancellationToken ct)
        {
            res.Title = "Search: " + text;
            var r = await Plex("/hubs/search?query=" + Uri.EscapeDataString(text) + "&sectionId=" + _section + "&limit=12&includeCollections=0", ct).ConfigureAwait(false);
            foreach (var hub in r["Hub"] as JArray ?? new JArray())
                foreach (var m in (hub["Metadata"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    string type = (string)hub["type"];
                    if (type == "artist") res.Items.Add(ArtistItem(m)); else if (type == "album") res.Items.Add(AlbumItem(m)); else if (type == "track") res.Items.Add(TrackItem(m, null));
                }
            res.Total = res.Items.Count; return res;
        }
    }
}
