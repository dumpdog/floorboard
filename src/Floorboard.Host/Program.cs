using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Media;
using Floorboard.Host.Admin;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host
{
    /// <summary>Floorboard Host: the state bus, floor plans and album art in one process (container friendly). See docs/HOST.md.</summary>
    static class Program
    {
        static readonly string Version = typeof(Program).Assembly.GetName().Version.ToString(3) + (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FLOORBOARD_BUILD")) ? "" : "+" + Environment.GetEnvironmentVariable("FLOORBOARD_BUILD"));
        static readonly DateTime Start = DateTime.UtcNow;

        static string Opt(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        /// <summary>Recent log lines for the admin GUI. Known secret values are replaced before a line is printed or kept.</summary>
        static readonly LogRing Ring = new LogRing();
        static volatile bool restartRequested;
        /// <summary>Exit code of an admin "restart": non-zero so both restart: on-failure and unless-stopped bring the container back.</summary>
        const int RestartExitCode = 75;
        static void Log(string s) { var line = Redactor.Apply(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + s); Console.WriteLine(line); Ring.Add(line); }

        static async Task<int> Main(string[] a)
        {
            string dataDir = Opt(a, "--data") ?? Environment.GetEnvironmentVariable("FLOORBOARD_DATA") ?? "/data";
            if (a.Length > 0 && a[0] == "healthcheck") return await HealthCheck(dataDir, a);

            Config cfg;
            try { cfg = Config.Load(dataDir, Log); } catch (Exception ex) { Log("ERR config.json: " + ex.Message); return 2; }
            string www = Opt(a, "--www") ?? Environment.GetEnvironmentVariable("FLOORBOARD_WWW") ?? "/app/www";
            if (Opt(a, "--port") != null) cfg.Port = int.Parse(Opt(a, "--port"));
            Log("INFO Floorboard Host " + Version + " (core " + typeof(HomeModel).Assembly.GetName().Version.ToString(3) + "), source " + cfg.Source + ", data " + dataDir);

            using (var cts = new CancellationTokenSource())
            {
                Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
                using (PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; Log("INFO SIGTERM: shutting down"); cts.Cancel(); }))
                {
                    // 1. the source
                    ISourceBundle src;
                    try { src = cfg.Source == "crestron" ? CrestronWiring.Create(cfg, Log) : cfg.Source == "ha" ? HaWiring.CreateHaSource(cfg, Log) : new EmptySource(cfg.Source, "unknown source '" + cfg.Source + "' (use ha or crestron)", Log); }
                    catch (Exception ex) { Log("ERR source: " + ex.Message); src = new EmptySource(cfg.Source, "source failed to start: " + ex.Message, Log); }

                    // 2. players (token from plexTokenFile, memory only)
                    string token = Config.ReadSecret(cfg.PlexTokenFile);
            Redactor.Register(token); Redactor.Register(Config.ReadSecret(cfg.HaTokenFile));
            try { var cj = Config.ReadSecret(cfg.CrestronCredentialsFile); if (cj != null) Redactor.Register((string)Newtonsoft.Json.Linq.JObject.Parse(cj)["password"]); } catch (Exception) { }
                    Log("INFO plex token: " + (token == null ? "none (library, browse and art need it)" : "present (not shown)"));
                    string playersJson = "[]";
                    try { if (File.Exists(cfg.PlayersFile)) playersJson = File.ReadAllText(cfg.PlayersFile); else Log("WARN no players file at " + cfg.PlayersFile + ": no players"); } catch (Exception ex) { Log("ERR players file: " + ex.Message); }
                    string haTok = cfg.Source == "ha" || File.Exists(cfg.HaTokenFile) ? Config.ReadSecret(cfg.HaTokenFile) : null;
                    var haOpts = string.IsNullOrEmpty(haTok) ? null : new Floorboard.Core.Ha.HaOptions { Url = cfg.HaUrl, Token = haTok, Log = Log };
                    PlayerHubHook hook;
                    try { hook = PlayerHubHook.Create(playersJson, _ => token, Log, ha: haOpts); } catch (Exception ex) { Log("ERR players.json: " + ex.Message + " (no players)"); hook = PlayerHubHook.Create("[]", _ => token, Log); }

                    // 3. floor plans (seeded from the sample embedded in Core when empty)
                    var fps = new FloorplanStore(cfg.FloorplansDir, Log); fps.Init();

                    // 4. bus + server
                    using (hook)
                    using (var bus = new PanelBus(src.Engine, Log, hook, fps, src.Climate) { FrameDelayMs = 0, PanelDefaults = () => new JObject { ["style"] = cfg.PanelStyle, ["theme"] = cfg.PanelTheme } })
                    {
                        hook.Attach(bus); bus.Start(); hook.Start();
                        bus.ReadyChanged += r => { if (r) src.OnModelReady(hook); };
                        var cams = src.Engine as ICameraAccess;
                        AdminApi admin = null;
                        if (cfg.AdminEnabled)
                        {
                            admin = new AdminApi(new AdminContext
                            {
                                Cfg = cfg, Version = Version, Started = Start, Log = Log, Logs = Ring, Floorplans = fps,
                                Account = new AdminAccount(Path.Combine(dataDir, "secrets", "admin.json")), Sessions = new SessionStore(), Limiter = new RateLimiter(), Secrets = new SecretStore(cfg),
                                Model = () => src.Engine.Model, SourceName = () => src.Name, SourceHealth = src.Health, StatusText = () => Status(cfg, src, bus, hook, fps), PlayerCount = () => hook.Configs.Count,
                                FloorplanChanged = rev => bus.Broadcast(CommandDispatcher.FloorplanMsg(rev, null)),
                                PanelDefaultsChanged = (style, theme) => bus.Broadcast(Wire.PanelDefaultsMsg(style, theme)),
                                Restart = () => { restartRequested = true; cts.Cancel(); },
                            });
                            Log("INFO admin GUI at /admin (" + (new AdminAccount(Path.Combine(dataDir, "secrets", "admin.json")).IsSet ? "password set" : "no password yet: the first visitor sets it") + ")");
                        }
                        else Log("INFO admin GUI disabled (admin.enabled is false)");
                        var server = new HostServer(bus, fps, hook, www, cfg.Port, () => Status(cfg, src, bus, hook, fps), Log, cams == null ? null : new CameraProxy(cams), admin);
                        var srcTask = Task.Run(() => src.RunAsync(cts.Token));
                        try { await server.RunAsync(cts.Token); }
                        catch (Exception ex) { Log("ERR server: " + ex.Message); cts.Cancel(); }
                        cts.Cancel();
                        try { await Task.WhenAny(srcTask, Task.Delay(3000)); } catch (Exception) { }
                        src.Dispose();
                    }
                }
            }
            Log("INFO stopped" + (restartRequested ? " (restart requested from the admin GUI)" : ""));
            return restartRequested ? RestartExitCode : 0;
        }

        static string Status(Config cfg, ISourceBundle src, PanelBus bus, PlayerHubHook hook, FloorplanStore fps)
        {
            var sb = new StringBuilder(); var up = DateTime.UtcNow - Start; var m = src.Engine.Model;
            sb.AppendLine("Floorboard Host " + Version + " (core " + typeof(HomeModel).Assembly.GetName().Version.ToString(3) + ") uptime " + up.ToString(@"d\.hh\:mm\:ss"));
            sb.AppendLine("source: " + src.Name);
            sb.AppendLine("source health: " + src.Health());
            sb.AppendLine("model: rooms " + m.Rooms.Count + ", lights " + m.Lights.Count + ", scenes " + m.Scenes.Count + ", media rooms " + m.Media.Count + ", thermostats " + m.Thermostats.Count + ", cameras " + m.Cameras.Count + ", alarms " + m.Alarms.Count + ", sensors " + m.Sensors.Count + ", seq " + m.Seq);
            sb.AppendLine("state bus: clients " + bus.ClientCount + ", messages " + bus.MessagesSent + ", frames " + bus.FramesSent + ", commands " + bus.CommandsReceived + " (" + bus.CommandErrors + " rejected)" + (bus.ClientCount > 0 ? ", " + string.Join("; ", bus.ClientSummary()) : ""));
            sb.AppendLine("players: " + hook.Configs.Count + " configured (" + string.Join(", ", hook.Configs.Select(p => p.Id)) + "), art served " + hook.ArtServed);
            sb.AppendLine("floorplans: rev " + fps.Rev + ", files " + string.Join(",", fps.Files()) + ", saves " + fps.Saves + ", rejected " + fps.Rejected);
            return sb.ToString();
        }

        /// <summary>Docker HEALTHCHECK: the runtime image has no curl. Exit 0 when /healthz answers.</summary>
        static async Task<int> HealthCheck(string dataDir, string[] a)
        {
            int port = 8095;
            try { port = Config.Load(dataDir, _ => { }).Port; } catch (Exception) { }
            try
            {
                using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(4) })
                    return (await http.GetStringAsync("http://127.0.0.1:" + port + "/healthz")).Trim() == "ok" ? 0 : 1;
            }
            catch (Exception) { return 1; }
        }
    }
}
