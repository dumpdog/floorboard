using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Bus
{
    /// <summary>One connected panel (a WebSocket client).</summary>
    public interface IBusClient
    {
        string Name { get; }
        /// <summary>Send one frame string ("HP1|...") to this panel. Must not block for long.</summary>
        void Send(string frame);
    }

    /// <summary>
    /// The server side of the state bus. Model changes become delta messages for every client, "hello" gets a snapshot for the asking client.
    /// All sends go through one pump thread, so the frames of one message are never interleaved with another message.
    /// </summary>
    public sealed class PanelBus : IDisposable
    {
        private sealed class Item { public IBusClient Client; public string Json; }
        private sealed class Info { public string Type = ""; public DateTime? LastHelloUtc; public int Hellos; public FrameAssembler Uplink = new FrameAssembler(); }

        private readonly object _runtimeLock = new object();
        private IHomeControl _engine; private CommandDispatcher _dispatch; private IPlayerHook _players; private readonly Floorplan.FloorplanStore _fp; private readonly Action<string> _log;
        private readonly IActionPinVerifier _pin; private readonly Func<bool> _allowUnlock; private readonly Func<bool> _allowOpenAccess;
        private readonly Dictionary<IBusClient, Info> _clients = new Dictionary<IBusClient, Info>();
        private readonly BlockingCollection<Item> _queue = new BlockingCollection<Item>(new ConcurrentQueue<Item>());
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private long _msgId;
        private bool _started, _wasReady;

        /// <summary>Pause between the frames of one message (0 for WebSocket clients, which receive every frame in order).</summary>
        public int FrameDelayMs = 10;
        public int ChunkSize = Frames.ChunkSize;
        public Func<JObject> PanelDefaults { get; set; }
        public Func<JObject> HostState { get; set; }
        public long MessagesSent, FramesSent, CommandsReceived, CommandErrors;

        public PanelBus(IHomeControl engine, Action<string> log = null, IPlayerHook players = null, Floorplan.FloorplanStore floorplans = null, IClimateControl climate = null,
            IActionPinVerifier pin = null, Func<bool> allowUnlock = null, Func<bool> allowOpenAccess = null)
        {
            _engine = engine; _players = players; _fp = floorplans; _log = log ?? (s => { });
            _pin = pin; _allowUnlock = allowUnlock; _allowOpenAccess = allowOpenAccess;
            _dispatch = new CommandDispatcher(engine, players, floorplans, climate, pin, allowUnlock, allowOpenAccess);
        }

        public void Start()
        {
            lock (_runtimeLock)
            {
                if (_started) return;
                _started = true;
                _engine.Model.Changed += OnModelChanged;
            }
            var t = new Thread(Pump) { IsBackground = true, Name = "Floorboard.Bus" }; t.Start();
        }

        /// <summary>Hot-swap the engine, players, and climate dispatcher without disconnecting clients, then broadcast a fresh snapshot.</summary>
        public void SwapRuntime(IHomeControl engine, IPlayerHook players, IClimateControl climate = null)
        {
            if (engine == null) throw new ArgumentNullException("engine");
            bool fireReady = false;
            lock (_runtimeLock)
            {
                if (_started && _engine != null) _engine.Model.Changed -= OnModelChanged;
                _engine = engine;
                _players = players;
                _dispatch = new CommandDispatcher(engine, players, _fp, climate, _pin, _allowUnlock, _allowOpenAccess);
                _wasReady = false;
                if (_started) _engine.Model.Changed += OnModelChanged;
                if (_engine.Model.Rooms.Count > 0) { _wasReady = true; fireReady = true; }
            }
            if (fireReady) { var rc = ReadyChanged; if (rc != null) rc(true); }
            SendSnapshotToAll();
        }

        public void Dispose()
        {
            lock (_runtimeLock)
            {
                if (_started && _engine != null) { try { _engine.Model.Changed -= OnModelChanged; } catch (Exception) { } }
            }
            try { _cts.Cancel(); _queue.CompleteAdding(); } catch (Exception) { }
        }

        public void AddClient(IBusClient c) { lock (_clients) _clients[c] = new Info(); }
        public void RemoveClient(IBusClient c) { lock (_clients) _clients.Remove(c); }

        /// <summary>One line per client: name, client type from its hello, hello count.</summary>
        public List<string> ClientSummary()
        {
            lock (_clients) return _clients.Select(kv => kv.Key.Name + " (" + (kv.Value.Type == "" ? "no hello yet" : kv.Value.Type) + ", hellos " + kv.Value.Hellos + ")").ToList();
        }
        /// <summary>True once the model has been loaded from the source (it has at least one room).</summary>
        public bool Ready { get { IHomeControl e; lock (_runtimeLock) e = _engine; return e.Model.Rooms.Count > 0; } }
        public event Action<bool> ReadyChanged;
        public int ClientCount { get { lock (_clients) return _clients.Count; } }

        /// <summary>Queue a snapshot for one client (panel came online, or it said hello).</summary>
        public void SendSnapshot(IBusClient c) { _queue.Add(new Item { Client = c, Json = SnapshotJson() }); }

        /// <summary>Fresh snapshot for everybody (the source reconnected).</summary>
        public void SendSnapshotToAll() { _queue.Add(new Item { Json = SnapshotJson() }); }

        /// <summary>Queue any bus message for every client (used by the media module for player deltas).</summary>
        public void Broadcast(string json) { _queue.Add(new Item { Json = json }); }

        public string SnapshotJson()
        {
            IHomeControl e; IPlayerHook pl;
            lock (_runtimeLock) { e = _engine; pl = _players; }
            var pd = PanelDefaults;
            var hs = HostState;
            return Wire.Snapshot(e.Model, pl == null ? null : pl.SnapshotJson(), _fp == null ? (long?)null : _fp.Rev, pd == null ? null : pd(), hs == null ? null : hs(), (pl as IPlayerSources) == null ? null : ((IPlayerSources)pl).SourcesJson());
        }

        private void OnModelChanged(long seq, IReadOnlyList<Delta> d)
        {
            // runs under the model lock: only serialise and enqueue
            bool fireReady = false;
            lock (_runtimeLock)
            {
                if (!_wasReady && _engine.Model.Rooms.Count > 0) { _wasReady = true; fireReady = true; }
            }
            if (fireReady) { var rc = ReadyChanged; if (rc != null) rc(true); }
            if (ClientCount == 0) return;
            _queue.Add(new Item { Json = Wire.DeltaJson(seq, d) });
        }

        /// <summary>Handle one command string from a panel. Errors go back as an error message to that client only.</summary>
        public async Task OnCommandAsync(IBusClient c, string json)
        {
            // a long command (floor plan save) arrives as HP1 frames, like the downlink
            if (json != null && json.StartsWith("HP1|", StringComparison.Ordinal))
            {
                string whole;
                lock (_clients) { Info i; if (!_clients.TryGetValue(c, out i)) return; whole = i.Uplink.Push(json); }
                if (whole == null) return;
                json = whole;
            }
            Interlocked.Increment(ref CommandsReceived);
            CommandDispatcher dispatch;
            lock (_runtimeLock) dispatch = _dispatch;
            DispatchResult r;
            try { r = await dispatch.DispatchAsync(json, ClientKey(c), _cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { r = new DispatchResult { Error = "internal error: " + ex.Message }; }
            if (r.Hello)
            {
                lock (_clients) { Info i; if (_clients.TryGetValue(c, out i)) { i.Type = r.ClientType; i.LastHelloUtc = DateTime.UtcNow; i.Hellos++; } }
                _log("INFO panel hello from " + c.Name + " (" + (r.ClientType == "" ? "?" : r.ClientType) + ")");
                SendSnapshot(c);
            }
            else if (r.Ok)
            {
                if (r.ReplyJson != null) _queue.Add(new Item { Client = c, Json = r.ReplyJson });
                if (r.BroadcastJson != null) _queue.Add(new Item { Json = r.BroadcastJson });
            }
            else
            {
                Interlocked.Increment(ref CommandErrors);
                _log("WARN command " + r.Cmd + " rejected: " + r.Error);
                var e = new JObject { ["v"] = 1, ["type"] = "error", ["message"] = r.Error };
                if (r.ReqId != null) e["reqId"] = r.ReqId;
                _queue.Add(new Item { Client = c, Json = e.ToString(Newtonsoft.Json.Formatting.None) });
            }
        }

        /// <summary>Stable rate-limit key for a client: strip ephemeral port from "ws#N@ip:port" so reconnecting does not reset PIN lockouts.</summary>
        private static string ClientKey(IBusClient c)
        {
            string n = c == null ? "" : (c.Name ?? "");
            int at = n.IndexOf('@');
            if (at >= 0)
            {
                string addr = n.Substring(at + 1);
                int colon = addr.LastIndexOf(':');
                if (colon > addr.LastIndexOf(']')) addr = addr.Substring(0, colon);
                return addr;
            }
            return n;
        }

        /// <summary>Error message addressed to a client, for use by the media module's browse failures etc.</summary>
        public void SendError(IBusClient c, string reqId, string message)
        {
            var e = new JObject { ["v"] = 1, ["type"] = "error", ["message"] = message }; if (reqId != null) e["reqId"] = reqId;
            _queue.Add(new Item { Client = c, Json = e.ToString(Newtonsoft.Json.Formatting.None) });
        }

        private void Pump()
        {
            try
            {
                foreach (var it in _queue.GetConsumingEnumerable(_cts.Token))
                {
                    try
                    {
                        List<IBusClient> targets;
                        if (it.Client != null) targets = new List<IBusClient> { it.Client };
                        else lock (_clients) targets = _clients.Keys.ToList();
                        if (targets.Count == 0) continue;
                        long id = Interlocked.Increment(ref _msgId);
                        var frames = Frames.Encode(id, Frames.EscapeNonAscii(it.Json), ChunkSize);
                        foreach (var c in targets)
                        {
                            try
                            {
                                for (int i = 0; i < frames.Count; i++)
                                {
                                    c.Send(frames[i]); Interlocked.Increment(ref FramesSent);
                                    if (FrameDelayMs > 0 && i < frames.Count - 1) Thread.Sleep(FrameDelayMs);
                                }
                            }
                            catch (Exception ex) { _log("WARN send to " + c.Name + " failed: " + ex.Message); }
                        }
                        Interlocked.Increment(ref MessagesSent);
                    }
                    catch (Exception ex) { _log("ERR bus pump: " + ex.Message); }
                }
            }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException) { }
        }
    }
}
