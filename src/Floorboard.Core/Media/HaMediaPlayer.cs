using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>
    /// One Home Assistant media_player entity as a player (kind "ha": Sonos, WiiM / LinkPlay, SpinSync streamers, anything HA exposes).
    /// State is pushed by state_changed through the shared <see cref="IHaLink"/> (no polling); transport, mode, volume, browse, search and play are
    /// media_player services / media_player/browse_media. Art goes through the art route: the panel only ever sees /api/art/&lt;id&gt;/&lt;hash&gt;,
    /// the Home Assistant URL and token (and any Plex token inside a thumbnail URL) stay on the host.
    /// <para>Plex: when <see cref="Library"/> is set (a Plexamp player) the browse root gets a "Plex library" folder in the Plexamp path scheme, search goes to the Plex library,
    /// and <c>player.play</c> accepts the Plexamp item keys (album:ID, artist:ID, playlist:ID, track:ID): they are played as <c>plex://&lt;server&gt;/&lt;ratingKey&gt;</c>,
    /// the form the HA Plex integration (and Sonos through it) resolves.</para>
    /// </summary>
    public sealed class HaMediaPlayer : IPlayer
    {
        // media_player supported_features bits
        public const int FSeek = 2, FVolumeSet = 4, FVolumeMute = 8, FPrev = 16, FNext = 32, FPlayMedia = 512, FShuffleSet = 32768, FBrowse = 131072, FRepeatSet = 262144, FEnqueue = 2097152, FSearch = 4194304;
        /// <summary>Browse path of the Plex library folder (the Plexamp menu); every other path that is not "c:..." is a Plexamp path.</summary>
        public const string PlexPath = "plex-library";
        private static readonly HashSet<string> HiddenSources = new HashSet<string>(StringComparer.Ordinal)
        { "media-source://ai_task", "media-source://camera", "media-source://image", "media-source://image_upload", "media-source://tts" };
        private static readonly Regex PlexKey = new Regex(@"^(album|artist|track|playlist):(\d+)(@(album|playlist):\d+)?$", RegexOptions.Compiled);
        private static readonly Regex Secret = new Regex(@"(?i)(token|authSig|X-Plex-Token)=[^&\s""]+", RegexOptions.Compiled);

        private readonly PlayerConfig _cfg; private readonly IHaLink _link; private readonly Action<string> _log; private readonly Func<long> _now;
        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _artByHash = new Dictionary<string, string>();
        private readonly Dictionary<string, ArtResult> _artCache = new Dictionary<string, ArtResult>();
        private readonly Queue<string> _artOrder = new Queue<string>();
        private readonly Dictionary<string, KeyValuePair<long, BrowseResult>> _browseCache = new Dictionary<string, KeyValuePair<long, BrowseResult>>();
        private readonly List<IDisposable> _companionWatches = new List<IDisposable>();
        private readonly Dictionary<string, JObject> _companionStates = new Dictionary<string, JObject>(StringComparer.Ordinal);
        private PlayerState _s; private int _features; private bool _havePos, _started;
        private IDisposable _watch; private string _plexServerId;
        private JObject _primaryState;
        // TV overlay transport companion ("" = transport goes to the primary speaker)
        private string _transportEntityId = ""; private int _transportFeatures;
        private string _remoteEntityId = "";
        private readonly HaSpeakerAudio _audio;

        public event Action<IReadOnlyList<PlayerDelta>> Changed;
        public event Action<JObject> Message;

        /// <summary>The Plex library shown and searched on this player (and the source of the item keys it plays). null = HA's own browse only.</summary>
        public ILibrarySource Library { get; set; }

        /// <summary>The line-in sources (a turntable on a Sonos Port) offered on this player. null or empty = none.</summary>
        public SourceCatalog Sources { get; set; }
        private bool? _isSonos;

        public HaMediaPlayer(PlayerConfig cfg, IHaLink link, Action<string> log = null, Func<long> nowMs = null)
        {
            _cfg = cfg; _link = link; _log = log ?? (s => { });
            _now = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _s = new PlayerState { Id = cfg.Id, Name = cfg.Name, Kind = "ha", TvApps = cfg.Tv == null ? null : cfg.Tv.Apps };
            _audio = new HaSpeakerAudio(link, cfg.EntityId, OnAudioChanged, Log);
            _plexServerId = string.IsNullOrEmpty(cfg.PlexServerId) ? null : cfg.PlexServerId;
        }

        public string Id { get { return _cfg.Id; } }
        public string EntityId { get { return _cfg.EntityId; } }
        public PlayerState State { get { lock (_gate) return _s.Clone(); } }

        private static string Redact(string s) { return s == null ? "" : Secret.Replace(s, "$1=<x>"); }
        private void Log(string s) { try { _log("[" + _cfg.Id + "] " + Redact(s)); } catch (Exception) { } }

        // ------------------------------------------------------------------ lifecycle
        public void Start()
        {
            lock (_gate) { if (_started) return; _started = true; }
            _link.Disconnected += OnDisconnected; _link.Connected += OnLinkConnected;
            _watch = _link.Watch(_cfg.EntityId, OnState);
            var cat = Sources;
            if (cat != null && cat.Any)
            {
                cat.Resolved += OnSourcesResolved;
                if (_link.IsUp) cat.ResolveInBackground(_link);
            }
            var tv = _cfg.Tv;
            if (tv != null)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in tv.AppEntities) if (!string.IsNullOrWhiteSpace(p) && seen.Add(p.Trim())) AddCompanionWatch(p.Trim());
                foreach (var p in tv.MediaEntities) if (!string.IsNullOrWhiteSpace(p) && seen.Add(p.Trim())) AddCompanionWatch(p.Trim());
            }
            if (_link.IsUp) _audio.Discover();
        }

        private void AddCompanionWatch(string pattern)
        {
            var w = _link.WatchPattern(pattern, OnCompanionState);
            lock (_gate)
            {
                if (!_started) { w.Dispose(); return; }
                _companionWatches.Add(w);
            }
        }

        public void Stop()
        {
            List<IDisposable> cw;
            lock (_gate)
            {
                if (!_started) return;
                _started = false;
                cw = _companionWatches.ToList();
                _companionWatches.Clear();
                _companionStates.Clear();
                _primaryState = null;
                ClearTransportLocked();
            }
            _link.Disconnected -= OnDisconnected; _link.Connected -= OnLinkConnected;
            _audio.Clear();
            var cat = Sources; if (cat != null) cat.Resolved -= OnSourcesResolved;
            var w = _watch; _watch = null; if (w != null) w.Dispose();
            foreach (var c in cw) { try { c.Dispose(); } catch (Exception) { } }
        }

        public void Dispose() { Stop(); }

        private void OnLinkConnected() { var cat = Sources; if (cat != null && cat.Any) cat.ResolveInBackground(_link); _audio.Discover(); }

        private void OnAudioChanged() { lock (_gate) { if (_started && _primaryState != null) RecomputeLocked(); } }

        private void OnSourcesResolved() { lock (_gate) { if (_started && _primaryState != null) RecomputeLocked(); } }

        private void OnDisconnected()
        {
            _audio.Clear();
            lock (_gate)
            {
                _havePos = false;
                _primaryState = null;
                _companionStates.Clear();
                SetOfflineLocked();
            }
        }

        private void ClearTransportLocked() { _transportEntityId = ""; _transportFeatures = 0; _remoteEntityId = ""; }

        private void SetOfflineLocked()
        {
            ClearTransportLocked();
            if (!_s.Online && _s.State == "stopped" && _s.Title == "" && _s.AppId == "" && _s.AppName == "") return;
            var n = _s.Clone(); n.Online = false; n.State = "stopped"; n.CanNext = n.CanPrev = false; n.Title = n.Artist = n.Album = n.ArtUrl = n.AppId = n.AppName = n.SourceId = n.SourceIcon = ""; n.DurationMs = 0; n.TvIdle = n.HasRemote = false; n.Audio = null;
            Publish(n, false);
        }

        // ------------------------------------------------------------------ state
        private static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? "" : t.Type == JTokenType.String ? (string)t : t.ToString(); }
        private static double? Dbl(JToken t) { if (t == null) return null; if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t; double d; return t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : (double?)null; }
        private static bool Bool(JToken t) { return t != null && (t.Type == JTokenType.Boolean ? (bool)t : Str(t).ToLowerInvariant() == "true"); }

        /// <summary>Map one HA state object ({state, attributes}) onto the player state. null = the entity does not exist (offline).</summary>
        public void OnState(JObject st)
        {
            lock (_gate)
            {
                _primaryState = st;
                if (st == null) { _havePos = false; SetOfflineLocked(); return; }
                RecomputeLocked();
            }
        }

        /// <summary>Record a TV companion entity state update and recompute the overlay when the primary speaker is known.</summary>
        public void OnCompanionState(string entityId, JObject st)
        {
            if (string.IsNullOrEmpty(entityId)) return;
            lock (_gate)
            {
                if (st == null) _companionStates.Remove(entityId);
                else _companionStates[entityId] = st;
                if (_primaryState == null) return;
                RecomputeLocked();
            }
        }

        private void RecomputeLocked()
        {
            var st = _primaryState;
            var a = st["attributes"] as JObject ?? new JObject();
            string hs = Str(st["state"]); var old = _s; var n = old.Clone();
            int f; _features = f = a["supported_features"] != null && a["supported_features"].Type == JTokenType.Integer ? (int)a["supported_features"] : 0;
            n.Online = hs != "unavailable";
            n.Audio = n.Online ? _audio.Current() : null;
            n.State = hs == "playing" || hs == "buffering" ? "playing" : hs == "paused" ? "paused" : "stopped";
            bool media = n.Online && hs != "off" && hs != "standby";
            n.Title = media ? Str(a["media_title"]) : ""; n.Artist = media ? Str(a["media_artist"]) : ""; n.Album = media ? Str(a["media_album_name"]) : "";
            n.ArtUrl = media ? ArtUrlFor(Str(a["entity_picture"])) : "";
            n.AppId = ""; n.AppName = "";
            double? dur = media ? Dbl(a["media_duration"]) : null; n.DurationMs = dur.HasValue ? (long)Math.Round(Math.Max(0, dur.Value) * 1000) : 0;
            double? vol = n.Online ? Dbl(a["volume_level"]) : null;
            n.Volume = vol.HasValue ? (Bool(a["is_volume_muted"]) ? 0 : Math.Max(0, Math.Min(1, vol.Value))) : (double?)null;
            n.Shuffle = n.Online && Bool(a["shuffle"]);
            string rp = Str(a["repeat"]); n.Repeat = rp == "one" || rp == "all" ? rp : "off";

            long now = _now(); long pos = 0, at = now;
            bool hasPos = false; string posUpdatedAt = "";
            var overlay = _cfg.Tv != null ? TvOverlay.Resolve(_cfg.Tv, st, _companionStates) : null;
            _transportEntityId = overlay != null ? overlay.TransportEntityId : "";
            _transportFeatures = overlay != null ? overlay.TransportFeatures : 0;
            _remoteEntityId = _cfg.Tv != null ? TvOverlay.FindRemote(_cfg.Tv, _companionStates) : "";
            n.HasRemote = _remoteEntityId != "";
            n.TvIdle = overlay != null && overlay.Idle;
            if (overlay != null)
            {
                if (!string.IsNullOrEmpty(overlay.State)) n.State = overlay.State;
                else if (overlay.Idle) n.State = "stopped";   // a screensaver is not playback
                n.Title = overlay.Title ?? "";
                n.Artist = overlay.Artist ?? "";
                n.Album = overlay.Album ?? "";
                n.ArtUrl = ArtUrlFor(overlay.ArtUrlRaw);
                n.AppId = overlay.AppId ?? "";
                n.AppName = overlay.AppName ?? "";
                n.DurationMs = overlay.DurationMs;
                if (overlay.PositionMs.HasValue)
                {
                    hasPos = true;
                    pos = overlay.PositionMs.Value;
                    posUpdatedAt = overlay.PositionUpdatedAt ?? "";
                }
            }
            else
            {
                double? mp = media ? Dbl(a["media_position"]) : null;
                if (mp.HasValue)
                {
                    hasPos = true;
                    pos = (long)Math.Round(Math.Max(0, mp.Value) * 1000);
                    posUpdatedAt = Str(a["media_position_updated_at"]);
                }
            }
            // stopped because the speaker or the TV is off or idle: no duration and no position, so the panel's timer cannot show or count one
            bool cleared = n.State == "stopped" && (!media || (overlay != null && overlay.Idle));
            if (cleared) { n.DurationMs = 0; hasPos = false; pos = 0; }
            // a speaker playing a line-in source (a turntable on a Sonos Port) reads as that source, not as "Line-in" or a raw x-rincon-stream uri
            var lineIn = Sources == null || !media || n.State == "stopped" ? null : Sources.Detect(_cfg.EntityId, st);
            n.SourceId = lineIn == null ? "" : lineIn.Id; n.SourceIcon = lineIn == null ? "" : lineIn.Icon;
            if (lineIn != null)
            {
                n.Title = lineIn.Name; n.Artist = ""; n.Album = ""; n.ArtUrl = ""; n.AppId = ""; n.AppName = ""; n.DurationMs = 0;
                hasPos = false; pos = 0;
            }
            int tf = _transportEntityId != "" ? _transportFeatures : f;
            n.CanNext = lineIn == null && n.Online && n.State != "stopped" && (tf & FNext) != 0;
            n.CanPrev = lineIn == null && n.Online && n.State != "stopped" && (tf & FPrev) != 0;
            if (hasPos)
            {
                DateTimeOffset t;
                if (DateTimeOffset.TryParse(posUpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out t)) at = Math.Min(now, t.ToUnixTimeMilliseconds());
            }
            bool trackChanged = n.SourceId != old.SourceId || n.Title != old.Title || n.Artist != old.Artist || n.Album != old.Album || n.DurationMs != old.DurationMs || n.AppId != old.AppId || n.AppName != old.AppName;
            bool stateChanged = n.State != old.State || !old.Online;
            long predicted = old.PositionMs + (old.State == "playing" ? now - old.PositionAt : 0);
            bool emitPos = !_havePos || trackChanged || stateChanged || (cleared && old.PositionMs != 0) || (hasPos && Math.Abs(pos - predicted) > 2500);
            if (emitPos) { n.PositionMs = pos; n.PositionAt = at; _havePos = true; }
            Publish(n, emitPos);
        }

        /// <summary>Under the gate. Stores n and raises the real changes (position only when asked).</summary>
        private void Publish(PlayerState n, bool withPos)
        {
            var old = _s; _s = n;
            var d = new List<PlayerDelta>();
            var op = old.Props(); var np = n.Props();
            foreach (var kv in np) { object was; if (!op.TryGetValue(kv.Key, out was) || !HomeModel.SameValue(was, kv.Value)) d.Add(new PlayerDelta { Id = _cfg.Id, Prop = kv.Key, Value = kv.Value }); }
            if (op.ContainsKey("audio") && !np.ContainsKey("audio")) d.Add(new PlayerDelta { Id = _cfg.Id, Prop = "audio", Value = new JArray() });   // left out of the props when empty
            if (withPos && (old.PositionMs != n.PositionMs || old.PositionAt != n.PositionAt))
            {
                d.Add(new PlayerDelta { Id = _cfg.Id, Prop = "positionMs", Value = n.PositionMs });
                d.Add(new PlayerDelta { Id = _cfg.Id, Prop = "positionAt", Value = n.PositionAt });
            }
            if (d.Count == 0) return;
            var h = Changed;
            if (h != null) ThreadPool.QueueUserWorkItem(_ => { try { h(d); } catch (Exception) { } });
        }

        // ------------------------------------------------------------------ art
        private string ArtUrlFor(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("floorboard-art|" + url))).Replace("-", "").Substring(0, 20).ToLowerInvariant();
            lock (_gate) { _artByHash[hash] = url; if (_artByHash.Count > 2000) _artByHash.Remove(_artByHash.Keys.First()); }
            return ArtRoute.Url(_cfg.Id, hash);
        }

        public async Task<ArtResult> GetArtAsync(string hash, CancellationToken ct)
        {
            string url;
            lock (_gate)
            {
                ArtResult c; if (_artCache.TryGetValue(hash, out c)) return c;
                if (!_artByHash.TryGetValue(hash, out url)) return null;
            }
            var r = await _link.FetchAsync(url, 10000, ct).ConfigureAwait(false);
            if (!r.Ok || r.Bytes == null || r.Bytes.Length == 0 || r.Bytes.Length > 6 * 1024 * 1024) { Log("art fetch failed (" + (r.Error ?? r.Status.ToString()) + ")"); return null; }
            var a = new ArtResult { Bytes = r.Bytes, ContentType = string.IsNullOrEmpty(r.ContentType) || !r.ContentType.StartsWith("image/") ? "image/png" : r.ContentType };
            lock (_gate)
            {
                _artCache[hash] = a; _artOrder.Enqueue(hash);
                while (_artOrder.Count > 200) _artCache.Remove(_artOrder.Dequeue());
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
                            int start = cmd["start"] == null ? 0 : (int)cmd["start"], count = cmd["count"] == null ? 50 : (int)cmd["count"];
                            var res = await BrowseAsync((string)cmd["path"] ?? "", start, count, ct).ConfigureAwait(false);
                            Raise(res.ToMessage(_cfg.Id, reqId)); break;
                        }
                    case "player.search":
                        {
                            int n = cmd["count"] == null ? 12 : (int)cmd["count"];
                            var res = await SearchAsync((string)cmd["query"], n, ct).ConfigureAwait(false);
                            Raise(res.ToMessage(_cfg.Id, reqId)); break;
                        }
                    case "player.playSource": await PlaySourceAsync((string)cmd["sourceId"], ct).ConfigureAwait(false); break;
                    case "player.tvKey": await TvKeyAsync((string)cmd["key"], ct).ConfigureAwait(false); break;
                    case "player.tvLaunch": await TvLaunchAsync((string)cmd["app"], ct).ConfigureAwait(false); break;
                    case "player.audio": await _audio.SetAsync((string)cmd["key"], cmd["value"], ct).ConfigureAwait(false); break;
                    case "player.play": await PlayAsync((string)cmd["itemKey"], cmd["shuffle"] != null && (bool)cmd["shuffle"], ct).ConfigureAwait(false); break;
                    default: throw new MediaException("unknown player command " + name);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                var m = Redact(ex.Message ?? ""); if (m.Length > 160) m = m.Substring(0, 160);
                Log(name + " failed: " + m);
                Raise(new JObject { ["v"] = 1, ["type"] = "error", ["reqId"] = reqId == null ? JValue.CreateNull() : (JToken)reqId, ["message"] = m });
            }
        }

        private void Raise(JObject m) { var h = Message; if (h != null) { try { h(m); } catch (Exception) { } } }

        private Task<JToken> Service(string service, JObject data, CancellationToken ct) { return Service(_cfg.EntityId, service, data, ct); }

        private Task<JToken> Service(string entityId, string service, JObject data, CancellationToken ct)
        {
            return _link.CallAsync(new JObject { ["type"] = "call_service", ["domain"] = "media_player", ["service"] = service, ["service_data"] = data ?? new JObject(), ["target"] = new JObject { ["entity_id"] = entityId } }, ct);
        }

        public async Task TransportAsync(string action, long positionMs, CancellationToken ct)
        {
            string companion; lock (_gate) companion = _transportEntityId;
            string target = companion != "" ? companion : _cfg.EntityId;
            switch (action)
            {
                case "play": await Service(target, "media_play", null, ct).ConfigureAwait(false); break;
                case "pause": await Service(target, "media_pause", null, ct).ConfigureAwait(false); break;
                case "stop": await Service(target, "media_stop", null, ct).ConfigureAwait(false); break;
                case "next": await Service(target, "media_next_track", null, ct).ConfigureAwait(false); break;
                case "prev": await Service(target, "media_previous_track", null, ct).ConfigureAwait(false); break;
                // A companion toggles from its own state: the player state can still be the speaker's ("playing" TV audio).
                case "playPause": await Service(target, companion != "" ? "media_play_pause" : State.State == "playing" ? "media_pause" : "media_play", null, ct).ConfigureAwait(false); break;
                case "seek": await Service(target, "media_seek", new JObject { ["seek_position"] = Math.Max(0, positionMs) / 1000.0 }, ct).ConfigureAwait(false); break;
                default: throw new MediaException("unknown transport action " + action);
            }
        }

        /// <summary>Keys of the Android TV Remote integration that player.tvKey may send (HA remote.send_command).</summary>
        public static readonly string[] TvKeys =
        {
            "DPAD_UP", "DPAD_DOWN", "DPAD_LEFT", "DPAD_RIGHT", "DPAD_CENTER", "BACK", "HOME", "MEDIA_PLAY_PAUSE",
            "VOLUME_UP", "VOLUME_DOWN", "MUTE", "POWER", "MENU", "INFO", "CHANNEL_UP", "CHANNEL_DOWN", "CAPTIONS", "MEDIA_REWIND", "MEDIA_FAST_FORWARD"
        };

        private string RemoteOrThrow()
        {
            string e; lock (_gate) e = _remoteEntityId;
            if (e == "") throw new MediaException(_cfg.Name + " has no TV remote (add a remote.* entity to its tv.appEntities)");
            return e;
        }

        private Task<JToken> RemoteCall(string service, JObject data, CancellationToken ct)
        {
            return _link.CallAsync(new JObject { ["type"] = "call_service", ["domain"] = "remote", ["service"] = service, ["service_data"] = data, ["target"] = new JObject { ["entity_id"] = RemoteOrThrow() } }, ct);
        }

        public Task TvKeyAsync(string key, CancellationToken ct)
        {
            key = (key ?? "").Trim().ToUpperInvariant();
            if (Array.IndexOf(TvKeys, key) < 0) throw new MediaException("unknown TV key " + key);
            // Android's MUTE key mutes the microphone; the sound is VOLUME_MUTE
            return RemoteCall("send_command", new JObject { ["command"] = key == "MUTE" ? "VOLUME_MUTE" : key }, ct);
        }

        private static readonly Regex AppPackage = new Regex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)+$", RegexOptions.Compiled);
        private static readonly Regex AppUrl = new Regex(@"^(https?|market|vnd\.youtube|plex)://[A-Za-z0-9._~:/?#\[\]@!$&'()*+,;=%-]{1,300}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>The remote's launch activity for an app: a package name becomes its market:// launch link, a plain https / market / app link passes through.</summary>
        public static string TvActivityFor(string app)
        {
            app = (app ?? "").Trim();
            if (AppPackage.IsMatch(app)) return "market://launch?id=" + app;
            if (AppUrl.IsMatch(app)) return app;
            throw new MediaException("unknown TV app " + (app.Length > 40 ? app.Substring(0, 40) : app));
        }

        public Task TvLaunchAsync(string app, CancellationToken ct)
        {
            return RemoteCall("turn_on", new JObject { ["activity"] = TvActivityFor(app) }, ct);
        }

        public async Task ModeAsync(bool? shuffle, string repeat, CancellationToken ct)
        {
            if (shuffle.HasValue) await Service("shuffle_set", new JObject { ["shuffle"] = shuffle.Value }, ct).ConfigureAwait(false);
            if (repeat != null)
            {
                if (repeat != "off" && repeat != "one" && repeat != "all") throw new MediaException("unknown repeat mode " + repeat);
                await Service("repeat_set", new JObject { ["repeat"] = repeat }, ct).ConfigureAwait(false);
            }
        }

        public async Task SetVolumeAsync(double volume01, CancellationToken ct)
        {
            double v = Math.Max(0, Math.Min(1, volume01));
            await Service("volume_set", new JObject { ["volume_level"] = Math.Round(v, 3) }, ct).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------ item keys / paths
        private static string B64(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        private static string UnB64(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/'); while (s.Length % 4 != 0) s += "=";
            return Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }

        /// <summary>Encoded (content type, content id) of an HA browse node: the tail of a path ("c:...") or item key ("album:~...").</summary>
        public static string EncodeNode(string contentType, string contentId) { return B64(new JArray(contentType ?? "", contentId ?? "").ToString(Newtonsoft.Json.Formatting.None)); }

        public static bool TryDecodeNode(string enc, out string contentType, out string contentId)
        {
            contentType = contentId = null;
            try { var a = JArray.Parse(UnB64(enc)); contentType = (string)a[0] ?? ""; contentId = (string)a[1] ?? ""; return a.Count == 2; }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------------ browse
        private async Task<string> PlexServerIdAsync(CancellationToken ct)
        {
            if (_plexServerId != null) return _plexServerId;
            var r = await _link.CallAsync(new JObject { ["type"] = "media_player/browse_media", ["entity_id"] = _cfg.EntityId, ["media_content_type"] = "plex", ["media_content_id"] = "" }, ct).ConfigureAwait(false) as JObject;
            var m = Regex.Match(Str(r == null ? null : r["media_content_id"]), @"^plex://([^/]+)/");
            if (!m.Success && r != null) foreach (var c in r["children"] as JArray ?? new JArray()) { m = Regex.Match(Str(c["media_content_id"]), @"^plex://([^/]+)/"); if (m.Success) break; }
            if (!m.Success) throw new MediaException("Home Assistant has no Plex server for " + _cfg.Name + " (add the Plex integration)");
            return _plexServerId = m.Groups[1].Value;
        }

        public async Task<BrowseResult> BrowseAsync(string path, int start, int count, CancellationToken ct)
        {
            path = (path ?? "").Trim(); if (start < 0) start = 0; if (count <= 0) count = 50; if (count > 200) count = 200;
            if (path == PlexPath || (path != "" && !path.StartsWith("c:")))
            {
                var lib = Library; if (lib == null) throw new MediaException("unknown browse path");
                bool root = path == PlexPath;
                var pr = await lib.BrowseAsync(root ? "" : path, start, count, ct).ConfigureAwait(false);
                if (root)
                {
                    pr.Path = PlexPath; pr.Title = "Plex library";
                    pr.Items = pr.Items.Where(i => i.Path != "queue").ToList(); pr.Total = pr.Items.Count;
                }
                return pr;
            }
            BrowseResult full = null; long now = _now();
            lock (_gate) { KeyValuePair<long, BrowseResult> c; if (_browseCache.TryGetValue(path, out c) && now - c.Key < 60000) full = c.Value; }
            if (full == null)
            {
                var cmd = new JObject { ["type"] = "media_player/browse_media", ["entity_id"] = _cfg.EntityId };
                if (path != "")
                {
                    string ty, id; if (!TryDecodeNode(path.Substring(2), out ty, out id)) throw new MediaException("bad browse path");
                    cmd["media_content_type"] = ty; cmd["media_content_id"] = id;
                }
                else if (State.Online && (_features & FBrowse) == 0 && Library == null) throw new MediaException(_cfg.Name + " cannot browse media");
                JObject r = null;
                try { r = await _link.CallAsync(cmd, ct).ConfigureAwait(false) as JObject; }
                catch (FloorboardException) when (path == "" && Library != null) { r = null; }   // no browse on this entity: still offer the Plex library
                full = new BrowseResult { Path = path, Title = path == "" ? (_cfg.Name) : Str(r == null ? null : r["title"]) };
                if (path == "" && Sources != null && Sources.Any && await IsSonosAsync(ct).ConfigureAwait(false))
                    foreach (var src in Sources.All) full.Items.Add(new BrowseItem { Title = src.Name, Subtitle = "Line-in", Kind = "source", Icon = src.Icon, ItemKey = "source:" + src.Id });
                if (path == "" && Library != null) full.Items.Add(new BrowseItem { Title = "Plex library", Subtitle = "Albums, artists, playlists", Kind = "folder", Path = PlexPath });
                if (r != null)
                    foreach (var ch in (r["children"] as JArray ?? new JArray()).OfType<JObject>())
                    {
                        if (HiddenSources.Contains(Str(ch["media_content_id"]))) continue;
                        full.Items.Add(MapItem(ch));
                    }
                full.Total = full.Items.Count;
                lock (_gate) { _browseCache[path] = new KeyValuePair<long, BrowseResult>(now, full); if (_browseCache.Count > 40) _browseCache.Remove(_browseCache.Keys.First()); }
            }
            return new BrowseResult { Path = full.Path, Title = full.Title, Total = full.Total, Start = start, Items = full.Items.Skip(start).Take(count).ToList() };
        }

        private BrowseItem MapItem(JObject c)
        {
            string ty = Str(c["media_content_type"]), id = Str(c["media_content_id"]), mc = Str(c["media_class"]);
            bool play = Bool(c["can_play"]), exp = Bool(c["can_expand"]);
            string kind;
            switch (mc)
            {
                case "artist": kind = "artist"; break;
                case "album": kind = "album"; break;
                case "playlist": kind = "playlist"; break;
                case "track": case "music": case "podcast": case "episode": case "channel": kind = "track"; break;
                default: kind = exp ? "folder" : (play ? "track" : "folder"); break;
            }
            string enc = EncodeNode(ty, id);
            return new BrowseItem
            {
                Title = Str(c["title"]), Kind = kind, ArtUrl = ArtUrlFor(Str(c["thumbnail"])),
                Path = exp ? "c:" + enc : null,
                ItemKey = play ? (kind == "folder" ? "item" : kind) + ":~" + enc : null
            };
        }

        // ------------------------------------------------------------------ search
        public async Task<BrowseResult> SearchAsync(string query, int perHub, CancellationToken ct)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) throw new MediaException("type something to search for");
            if (query.Length > 100) query = query.Substring(0, 100);
            if (perHub <= 0) perHub = 12; if (perHub > 50) perHub = 50;
            var lib = Library;
            if (lib != null) return await lib.SearchAsync(query, perHub, ct).ConfigureAwait(false);
            if ((_features & FSearch) == 0) throw new MediaException("Search is not supported by " + _cfg.Name);
            var r = await _link.CallAsync(new JObject { ["type"] = "media_player/search_media", ["entity_id"] = _cfg.EntityId, ["search_query"] = query }, ct).ConfigureAwait(false);
            var ro = r as JObject; var arr = (ro != null ? ro["result"] : r) as JArray ?? new JArray();
            var res = new BrowseResult { Path = "search:" + query, Title = "Search: " + query };
            foreach (var ch in arr.OfType<JObject>()) res.Items.Add(MapItem(ch));
            res.Total = res.Items.Count; return res;
        }

        // ------------------------------------------------------------------ play
        /// <summary>The content type and id media_player.play_media gets for an item key: an HA browse item ("album:~..."), or a Plexamp key (album:ID ...) as plex://server/ratingKey.</summary>
        public async Task<KeyValuePair<string, string>> ResolveAsync(string itemKey, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(itemKey)) throw new MediaException("bad itemKey");
            int i = itemKey.IndexOf(":~");
            if (i > 0)
            {
                string ty, id;
                if (!TryDecodeNode(itemKey.Substring(i + 2), out ty, out id)) throw new MediaException("bad itemKey");
                return new KeyValuePair<string, string>(ty, id);
            }
            if (itemKey.StartsWith("queue:")) throw new MediaException("The Plexamp queue cannot be played on " + _cfg.Name);
            var m = PlexKey.Match(itemKey);
            if (!m.Success) throw new MediaException("bad itemKey");
            // track:ID@album:ID plays that one track (HA's Plex play has no start-at-track inside a container)
            string server = await PlexServerIdAsync(ct).ConfigureAwait(false);
            return new KeyValuePair<string, string>("music", "plex://" + server + "/" + m.Groups[2].Value);
        }

        /// <summary>True unless Home Assistant says this entity is not a Sonos one (line-in streams only exist on Sonos). Unknown counts as Sonos.</summary>
        private async Task<bool> IsSonosAsync(CancellationToken ct)
        {
            if (_isSonos.HasValue) return _isSonos.Value;
            try
            {
                var r = await _link.CallAsync(new JObject { ["type"] = "config/entity_registry/get", ["entity_id"] = _cfg.EntityId }, ct).ConfigureAwait(false) as JObject;
                var res = r == null ? null : (r["result"] as JObject ?? r);
                string platform = Str(res == null ? null : res["platform"]);
                if (platform != "") { _isSonos = string.Equals(platform, "sonos", StringComparison.OrdinalIgnoreCase); return _isSonos.Value; }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }
            return true;
        }

        /// <summary>
        /// Plays a line-in source on this speaker: <c>media_player.play_media</c> with <c>x-rincon-stream:&lt;RINCON uid of the Port&gt;</c>. When the uid is unknown the speaker is joined to the Port
        /// (media_player.join on the Port) and the Port's "Line-in" source is selected. On the Port's own entity it only selects "Line-in".
        /// </summary>
        public async Task PlaySourceAsync(string sourceId, CancellationToken ct)
        {
            var cat = Sources; var src = cat == null ? null : cat.Find(sourceId);
            if (src == null) throw new MediaException("unknown source");
            if (!await IsSonosAsync(ct).ConfigureAwait(false)) throw new MediaException(_cfg.Name + " cannot play a line-in source (Sonos only)");
            if (string.Equals(src.EntityId, _cfg.EntityId, StringComparison.OrdinalIgnoreCase))
            {
                await Service(src.EntityId, "select_source", new JObject { ["source"] = LineInSource.LineInName }, ct).ConfigureAwait(false);
                Log("selected line-in source " + src.Id); return;
            }
            if (src.Rincon == "") await cat.ResolveAsync(_link, ct).ConfigureAwait(false);
            if (src.Rincon != "")
            {
                await Service("play_media", new JObject { ["media_content_id"] = LineInSource.StreamPrefix + src.Rincon, ["media_content_type"] = "music" }, ct).ConfigureAwait(false);
                Log("playing line-in source " + src.Id); return;
            }
            await Service(src.EntityId, "join", new JObject { ["group_members"] = new JArray(_cfg.EntityId) }, ct).ConfigureAwait(false);
            await Service(src.EntityId, "select_source", new JObject { ["source"] = LineInSource.LineInName }, ct).ConfigureAwait(false);
            Log("playing line-in source " + src.Id + " by joining the Port group (uid unknown)");
        }

        public async Task PlayAsync(string itemKey, bool shuffle, CancellationToken ct)
        {
            if (itemKey != null && itemKey.StartsWith("source:", StringComparison.Ordinal)) { await PlaySourceAsync(itemKey.Substring(7), ct).ConfigureAwait(false); return; }
            var what = await ResolveAsync(itemKey, ct).ConfigureAwait(false);
            if ((_features & FShuffleSet) != 0 && State.Shuffle != shuffle)
            {
                try { await Service("shuffle_set", new JObject { ["shuffle"] = shuffle }, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Log("shuffle_set before play failed: " + Redact(ex.Message)); }
            }
            var data = new JObject { ["media_content_id"] = what.Value, ["media_content_type"] = what.Key };
            if ((_features & FEnqueue) != 0) data["enqueue"] = "replace";
            await Service("play_media", data, ct).ConfigureAwait(false);
            Log("playing " + (what.Value.StartsWith("plex://") ? what.Value : what.Key + " item") + (shuffle ? " shuffled" : ""));
        }
    }
}
