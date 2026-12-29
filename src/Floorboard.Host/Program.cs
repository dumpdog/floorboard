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
            int? portOverride = null;
            if (Opt(a, "--port") != null) { portOverride = int.Parse(Opt(a, "--port")); cfg.Port = portOverride.Value; }
            Log("INFO Floorboard Host " + Version + " (core " + typeof(HomeModel).Assembly.GetName().Version.ToString(3) + "), source " + cfg.Source + ", data " + dataDir);

            using (var cts = new CancellationTokenSource())
            {
                Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
                using (PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; Log("INFO SIGTERM: shutting down"); cts.Cancel(); }))
                {
                    // 1. floor plans (seeded from the sample embedded in Core when empty)
                    var fps = new FloorplanStore(cfg.FloorplansDir, Log); fps.Init();

                    // 2. runtime (source + players + cameras, hot-reloadable)
                    var runtime = new HostRuntime(dataDir, cfg, fps, portOverride, Log);

                    // 3. bus + server
                    using (var bus = new PanelBus(runtime.Source.Engine, Log, runtime.Players, fps, runtime.Source.Climate,
                        runtime.ActionPin, () => runtime.Config.AllowUnlock, () => runtime.Config.AllowOpenAccess)
                    {
                        FrameDelayMs = 0,
                        PanelDefaults = () => runtime.PanelDefaultsJson(),
                        HostState = () => runtime.HostStateJson(),
                    })
                    {
                        runtime.AttachBus(bus);
                        bus.Start();
                        bus.ReadyChanged += r => { if (r) runtime.OnModelReady(); };
                        runtime.Start(cts.Token);

                        AdminApi admin = null;
                        if (cfg.AdminEnabled)
                        {
                            var account = new AdminAccount(Path.Combine(dataDir, "secrets", "admin.json"));
                            admin = new AdminApi(new AdminContext
                            {
                                Cfg = runtime.Config, Version = Version, Started = Start, Log = Log, Logs = Ring, Floorplans = fps,
                                Account = account, Sessions = new SessionStore(), Limiter = new RateLimiter(), Secrets = new SecretStore(runtime.Config), ActionPin = runtime.ActionPin,
                                Model = () => runtime.Source.Engine.Model, SourceName = () => runtime.Source.Name, SourceHealth = () => runtime.Source.Health(),
                                StatusText = () => Status(runtime, bus, fps), PlayerCount = () => runtime.Players.Configs.Count,
                                FloorplanChanged = rev => { bus.Broadcast(CommandDispatcher.FloorplanMsg(rev, null)); runtime.BroadcastHostState(); },
                                PanelDefaultsChanged = (style, theme) => bus.Broadcast(Wire.PanelDefaultsMsg(style, theme, runtime.Config.PanelHomeMode)),
                                Reload = () => runtime.ReloadAsync(cts.Token),
                                IsConfigured = () => runtime.IsConfigured,
                                IsSamplePlan = () => FloorplanStarter.IsSamplePlan(fps),
                                Restart = () => { restartRequested = true; cts.Cancel(); },
                            });
                            Log("INFO admin GUI at /admin (" + (account.IsSet ? "password set" : "no password yet: the first visitor sets it") + ")");
                        }
                        else Log("INFO admin GUI disabled (admin.enabled is false)");

                        var server = new HostServer(bus, fps, () => runtime.Players, www, cfg.Port, () => Status(runtime, bus, fps), Log, () => runtime.Cameras, admin, () => runtime.Config.AllowedOrigins);
                        try { await server.RunAsync(cts.Token); }
                        catch (Exception ex) { Log("ERR server: " + ex.Message); cts.Cancel(); }
                        cts.Cancel();
                        await runtime.StopAsync(3000);
                    }
                }
            }
            Log("INFO stopped" + (restartRequested ? " (restart requested from the admin GUI)" : ""));
            return restartRequested ? RestartExitCode : 0;
        }

        static string Status(HostRuntime runtime, PanelBus bus, FloorplanStore fps)
        {
            var src = runtime.Source; var hook = runtime.Players;
            var sb = new StringBuilder(); var up = DateTime.UtcNow - Start; var m = src.Engine.Model;
            sb.AppendLine("Floorboard Host " + Version + " (core " + typeof(HomeModel).Assembly.GetName().Version.ToString(3) + ") uptime " + up.ToString(@"d\.hh\:mm\:ss"));
            sb.AppendLine("source: " + src.Name);
            sb.AppendLine("source health: " + src.Health());
            sb.AppendLine("model: rooms " + m.Rooms.Count + ", lights " + m.Lights.Count + ", fans " + m.Fans.Count + ", locks " + m.Locks.Count + ", covers " + m.Covers.Count + ", scenes " + m.Scenes.Count + ", media rooms " + m.Media.Count + ", thermostats " + m.Thermostats.Count + ", cameras " + m.Cameras.Count + ", alarms " + m.Alarms.Count + ", sensors " + m.Sensors.Count + ", seq " + m.Seq);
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
