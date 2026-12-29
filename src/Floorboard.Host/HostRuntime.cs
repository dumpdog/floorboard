using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Floorboard.Core.Media;
using Floorboard.Host.Admin;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host
{
    /// <summary>
    /// Owns the live source bundle, player hub hook, camera proxy, and background source loop, and supports thread-safe
    /// hot reloads when config.json, secrets, or players.json change from the admin GUI.
    /// </summary>
    public sealed class HostRuntime
    {
        private readonly string _dataDir;
        private readonly int? _portOverride;
        private readonly FloorplanStore _fps;
        private readonly Action<string> _log;
        private readonly SemaphoreSlim _reloadGate = new SemaphoreSlim(1, 1);

        private PanelBus _bus;
        private readonly Config _cfg;
        private readonly ActionPin _actionPin;
        private ISourceBundle _src;
        private PlayerHubHook _hook;
        private CameraProxy _cameras;
        private CancellationTokenSource _runCts;
        private Task _srcTask = Task.CompletedTask;

        public HostRuntime(string dataDir, Config initialCfg, FloorplanStore fps, int? portOverride, Action<string> log)
        {
            _dataDir = dataDir;
            _cfg = initialCfg;
            _actionPin = new ActionPin(initialCfg.ActionPinFile);
            _fps = fps;
            _portOverride = portOverride;
            _log = log ?? (s => { });

            RegisterSecrets(_cfg);
            _src = BuildSource(_cfg);
            _hook = BuildPlayers(_cfg);
            LinkPlayers(_src, _hook);
            _cameras = _src.Engine is ICameraAccess ca ? new CameraProxy(ca) : null;
        }

        public Config Config { get { return _cfg; } }
        public ActionPin ActionPin { get { return _actionPin; } }
        public ISourceBundle Source { get { return _src; } }
        public PlayerHubHook Players { get { return _hook; } }
        public CameraProxy Cameras { get { return _cameras; } }

        /// <summary>True when a real (non-empty) source is active and credentials are present for it.</summary>
        public bool IsConfigured
        {
            get
            {
                var src = _src;
                if (src == null || src is EmptySource) return false;
                return HasSourceCredentials(_cfg);
            }
        }

        public static bool HasSourceCredentials(Config cfg)
        {
            if (cfg == null) return false;
            if (cfg.Source == "ha") return !string.IsNullOrEmpty(Config.ReadSecret(cfg.HaTokenFile));
            if (cfg.Source == "crestron")
            {
                if (string.IsNullOrWhiteSpace(cfg.CrestronHost)) return false;
                try
                {
                    var txt = Config.ReadSecret(cfg.CrestronCredentialsFile);
                    if (string.IsNullOrEmpty(txt)) return false;
                    var j = JObject.Parse(txt);
                    return !string.IsNullOrEmpty((string)j["user"]) && !string.IsNullOrEmpty((string)j["password"]);
                }
                catch (Exception) { return false; }
            }
            return false;
        }

        public JObject PanelDefaultsJson()
        {
            return new JObject
            {
                ["style"] = _cfg.PanelStyle,
                ["theme"] = _cfg.PanelTheme,
                ["homeMode"] = _cfg.PanelHomeMode,
            };
        }

        public JObject HostStateJson()
        {
            return Wire.HostStateObj(IsConfigured, _cfg.AdminEnabled, FloorplanStarter.IsSamplePlan(_fps), _actionPin.IsRequired);
        }

        public void BroadcastHostState()
        {
            var bus = _bus;
            if (bus != null) bus.Broadcast(Wire.HostStateMsg(IsConfigured, _cfg.AdminEnabled, FloorplanStarter.IsSamplePlan(_fps), _actionPin.IsRequired));
        }

        public void BroadcastPanelDefaults()
        {
            var bus = _bus;
            if (bus != null) bus.Broadcast(Wire.PanelDefaultsMsg(_cfg.PanelStyle, _cfg.PanelTheme, _cfg.PanelHomeMode));
        }

        public void AttachBus(PanelBus bus) { _bus = bus; }

        public void OnModelReady()
        {
            var src = _src; var hook = _hook;
            if (src != null && hook != null) src.OnModelReady(hook);
        }

        public void Start(CancellationToken appCt)
        {
            if (_bus != null) _hook.Attach(_bus);
            _hook.Start();
            var runCts = CancellationTokenSource.CreateLinkedTokenSource(appCt);
            _runCts = runCts;
            var src = _src;
            _srcTask = Task.Run(() => src.RunAsync(runCts.Token));
        }

        public async Task ReloadAsync(CancellationToken appCt)
        {
            await _reloadGate.WaitAsync(appCt).ConfigureAwait(false);
            try
            {
                _log("INFO host: reloading configuration and runtime");
                Config nextCfg;
                try
                {
                    nextCfg = Config.Load(_dataDir, _log);
                    if (_portOverride.HasValue) nextCfg.Port = _portOverride.Value;
                }
                catch (Exception ex)
                {
                    _log("ERR reload config.json: " + ex.Message);
                    return;
                }

                RegisterSecrets(nextCfg);
                var newSrc = BuildSource(nextCfg);
                var newHook = BuildPlayers(nextCfg);
                LinkPlayers(newSrc, newHook);
                var newCams = newSrc.Engine is ICameraAccess ca ? new CameraProxy(ca) : null;

                await StopCurrentAsync(2000).ConfigureAwait(false);

                _cfg.CopyFrom(nextCfg);
                _src = newSrc;
                _hook = newHook;
                _cameras = newCams;

                if (_bus != null)
                {
                    _bus.SwapRuntime(newSrc.Engine, newHook, newSrc.Climate);
                    newHook.Attach(_bus);
                }
                newHook.Start();

                var runCts = CancellationTokenSource.CreateLinkedTokenSource(appCt);
                _runCts = runCts;
                _srcTask = Task.Run(() => newSrc.RunAsync(runCts.Token));

                BroadcastHostState();
                BroadcastPanelDefaults();
                _log("INFO host: reload complete (source " + newSrc.Name + ", configured " + IsConfigured + ", players " + newHook.Configs.Count + ")");
            }
            finally
            {
                _reloadGate.Release();
            }
        }

        public async Task StopAsync(int timeoutMs = 3000)
        {
            await _reloadGate.WaitAsync().ConfigureAwait(false);
            try { await StopCurrentAsync(timeoutMs).ConfigureAwait(false); }
            finally { _reloadGate.Release(); }
        }

        private async Task StopCurrentAsync(int timeoutMs)
        {
            var oldCts = _runCts; _runCts = null;
            var oldTask = _srcTask; _srcTask = Task.CompletedTask;
            var oldSrc = _src;
            var oldHook = _hook;

            if (oldCts != null) { try { oldCts.Cancel(); } catch (Exception) { } }
            if (oldTask != null) { try { await Task.WhenAny(oldTask, Task.Delay(timeoutMs)).ConfigureAwait(false); } catch (Exception) { } }
            try { oldCts?.Dispose(); } catch (Exception) { }
            try { oldSrc?.Dispose(); } catch (Exception) { }
            try { oldHook?.Dispose(); } catch (Exception) { }
        }

        // HA links only need the player config, so they are set before the model loads (the Crestron mapping needs the model and waits for OnModelReady).
        private static void LinkPlayers(ISourceBundle src, PlayerHubHook hook)
        {
            if (src is HaWiring ha) ha.OnModelReady(hook);
        }

        private static void RegisterSecrets(Config cfg)
        {
            Redactor.Register(Config.ReadSecret(cfg.PlexTokenFile));
            Redactor.Register(Config.ReadSecret(cfg.HaTokenFile));
            try
            {
                var cj = Config.ReadSecret(cfg.CrestronCredentialsFile);
                if (cj != null) Redactor.Register((string)JObject.Parse(cj)["password"]);
            }
            catch (Exception) { }
        }

        private ISourceBundle BuildSource(Config cfg)
        {
            try
            {
                return cfg.Source == "crestron"
                    ? CrestronWiring.Create(cfg, _log)
                    : cfg.Source == "ha"
                        ? HaWiring.CreateHaSource(cfg, _log, () => _actionPin.IsRequired)
                        : new EmptySource(cfg.Source, "unknown source '" + cfg.Source + "' (use ha or crestron)", _log);
            }
            catch (Exception ex)
            {
                _log("ERR source: " + ex.Message);
                return new EmptySource(cfg.Source, "source failed to start: " + ex.Message, _log);
            }
        }

        private PlayerHubHook BuildPlayers(Config cfg)
        {
            string token = Config.ReadSecret(cfg.PlexTokenFile);
            _log("INFO plex token: " + (token == null ? "none (library, browse and art need it)" : "present (not shown)"));
            string playersJson = "[]";
            try
            {
                if (File.Exists(cfg.PlayersFile)) playersJson = File.ReadAllText(cfg.PlayersFile);
                else _log("WARN no players file at " + cfg.PlayersFile + ": no players");
            }
            catch (Exception ex) { _log("ERR players file: " + ex.Message); }

            string haTok = cfg.Source == "ha" || File.Exists(cfg.HaTokenFile) ? Config.ReadSecret(cfg.HaTokenFile) : null;
            var haOpts = string.IsNullOrEmpty(haTok) ? null : new HaOptions { Url = cfg.HaUrl, Token = haTok, Log = _log };
            try { return PlayerHubHook.Create(playersJson, _ => token, _log, ha: haOpts); }
            catch (Exception ex)
            {
                _log("ERR players.json: " + ex.Message + " (no players)");
                return PlayerHubHook.Create("[]", _ => token, _log);
            }
        }
    }
}
