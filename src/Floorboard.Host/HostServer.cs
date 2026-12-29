using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Media;
using Floorboard.Host.Admin;

namespace Floorboard.Host
{
    /// <summary>One HttpListener on all interfaces: the panel's static files, the state bus (WebSocket on any path), floor plans, camera and album art routes, /status, /healthz and the admin page and API. The route table is in docs/HOST.md.</summary>
    public sealed class HostServer
    {
        sealed class WsClient : IBusClient
        {
            private readonly WebSocket _ws; private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
            public string Name { get; private set; }
            public WsClient(WebSocket ws, string name) { _ws = ws; Name = name; }
            public void Send(string frame)
            {
                if (_ws.State != WebSocketState.Open) return;
                var b = Encoding.UTF8.GetBytes(frame);
                _gate.Wait();
                try { _ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult(); }
                finally { _gate.Release(); }
            }
        }

        private static readonly Dictionary<string, string> Mime = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", "text/html; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" }, { ".mjs", "text/javascript; charset=utf-8" }, { ".css", "text/css; charset=utf-8" },
            { ".json", "application/json; charset=utf-8" }, { ".svg", "image/svg+xml" }, { ".png", "image/png" }, { ".jpg", "image/jpeg" }, { ".jpeg", "image/jpeg" },
            { ".gif", "image/gif" }, { ".webp", "image/webp" }, { ".ico", "image/x-icon" }, { ".woff", "font/woff" }, { ".woff2", "font/woff2" }, { ".ttf", "font/ttf" },
            { ".txt", "text/plain; charset=utf-8" }, { ".map", "application/json" }, { ".webmanifest", "application/manifest+json" },
        };

        /// <summary>Floor plan routes: /api/floorplans/&lt;name&gt; (current).</summary>
        private static readonly string[] FloorplanPrefixes = { "/api/floorplans/" };

        private readonly PanelBus _bus; private readonly FloorplanStore _fp; private readonly Func<PlayerHubHook> _hook; private readonly Func<CameraProxy> _cameras; private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly string _www; private readonly int _port; private readonly Func<string> _status; private readonly Action<string> _log; private readonly AdminApi _admin;
        private readonly Func<IEnumerable<string>> _allowedOrigins;
        private readonly HashSet<string> _loggedForeignOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _n;
        public long Requests, NotFound;

        public HostServer(PanelBus bus, FloorplanStore fp, PlayerHubHook hook, string wwwDir, int port, Func<string> status, Action<string> log, CameraProxy cameras = null, AdminApi admin = null, Func<IEnumerable<string>> allowedOrigins = null)
            : this(bus, fp, () => hook, wwwDir, port, status, log, () => cameras, admin, allowedOrigins)
        { }

        public HostServer(PanelBus bus, FloorplanStore fp, Func<PlayerHubHook> hook, string wwwDir, int port, Func<string> status, Action<string> log, Func<CameraProxy> cameras, AdminApi admin = null, Func<IEnumerable<string>> allowedOrigins = null)
        { _admin = admin; _cameras = cameras ?? (() => null); _bus = bus; _fp = fp; _hook = hook ?? (() => null); _www = wwwDir; _port = port; _status = status; _log = log; _allowedOrigins = allowedOrigins ?? (() => null); }

        public async Task RunAsync(CancellationToken ct)
        {
            var l = new HttpListener(); l.Prefixes.Add("http://+:" + _port + "/");
            try { l.Start(); _log("INFO listening on http://0.0.0.0:" + _port + "/ (panel from " + _www + ")"); }
            catch (HttpListenerException) when (Environment.OSVersion.Platform == PlatformID.Win32NT)   // Windows needs admin for the wildcard: local development only
            { l.Close(); l = new HttpListener(); l.Prefixes.Add("http://localhost:" + _port + "/"); l.Start(); _log("WARN wildcard prefix needs admin on Windows: listening on http://localhost:" + _port + "/ only"); }
            using (ct.Register(() => { try { _stop.Cancel(); l.Close(); } catch (Exception) { } }))
            {
                while (!ct.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await l.GetContextAsync().ConfigureAwait(false); } catch (Exception) { break; }
                    var c0 = ctx;
                    if (c0.Request.IsWebSocketRequest) { int id = Interlocked.Increment(ref _n); _ = Task.Run(() => ServeWs(c0, id, ct)); }
                    else _ = Task.Run(() => Handle(c0));
                }
            }
        }

        private async Task ServeWs(HttpListenerContext ctx, int id, CancellationToken ct)
        {
            string origin = ctx.Request.Headers["Origin"];
            string host = ctx.Request.Headers["Host"];
            if (!Csrf.CheckOrigin(origin, host, _allowedOrigins()))
            {
                bool first;
                lock (_loggedForeignOrigins) first = _loggedForeignOrigins.Count < 200 && _loggedForeignOrigins.Add(origin ?? "");
                if (first) _log("WARN ws rejected foreign origin: " + (origin ?? ""));
                try { ctx.Response.StatusCode = 403; ctx.Response.Close(); } catch (Exception) { }
                return;
            }
            WebSocket ws = null; WsClient c = null;
            try
            {
                ws = (await ctx.AcceptWebSocketAsync(null).ConfigureAwait(false)).WebSocket;
                c = new WsClient(ws, "ws#" + id + "@" + ctx.Request.RemoteEndPoint); _bus.AddClient(c); _log("INFO client connected: " + c.Name);
                var buf = new byte[16384];
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var sb = new StringBuilder(); WebSocketReceiveResult r;
                    do { r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false); if (r.MessageType == WebSocketMessageType.Close) break; sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count)); } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await _bus.OnCommandAsync(c, sb.ToString()).ConfigureAwait(false);
                }
            }
            catch (Exception) { }
            finally { if (c != null) { _bus.RemoveClient(c); _log("INFO client gone: " + c.Name); } try { ws?.Dispose(); } catch (Exception) { } }
        }

        private async Task Handle(HttpListenerContext ctx)
        {
            Interlocked.Increment(ref Requests);
            try
            {
                var r = ctx.Response; string path = ctx.Request.Url.AbsolutePath;
                if (path == "/admin" || path.StartsWith("/admin/", StringComparison.Ordinal)) { await ServeAdminPage(ctx, path); return; }
                if (path == "/api/admin" || path.StartsWith(AdminApi.Prefix, StringComparison.Ordinal)) { await ServeAdminApi(ctx, path); return; }
                if (ctx.Request.HttpMethod != "GET" && ctx.Request.HttpMethod != "HEAD") { r.StatusCode = 405; r.Close(); return; }
                if (path == "/healthz") { await Text(r, "ok"); return; }
                if (path == "/status") { await Text(r, _status()); return; }
                foreach (var fp in FloorplanPrefixes) if (path.StartsWith(fp, StringComparison.Ordinal)) { await ServeFloorplan(r, path.Substring(fp.Length)); return; }
                if (path.StartsWith(CameraRoute.Prefix, StringComparison.Ordinal)) { await ServeCamera(ctx, path); return; }
                if (path.StartsWith("/api/art/", StringComparison.Ordinal)) { await ServeArt(r, path); return; }
                await ServeStatic(ctx, path);
            }
            catch (Exception) { try { ctx.Response.Abort(); } catch (Exception) { } }
        }

        // ------------------------------------------------------------------ admin GUI (docs/ADMIN.md)
        private const string AdminCsp = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

        /// <summary>/admin and /admin/*: the admin page (built from panel/admin). 404 when the admin GUI is disabled.</summary>
        private async Task ServeAdminPage(HttpListenerContext ctx, string path)
        {
            var r = ctx.Response;
            if (_admin == null || (ctx.Request.HttpMethod != "GET" && ctx.Request.HttpMethod != "HEAD")) { r.StatusCode = _admin == null ? 404 : 405; r.Close(); return; }
            if (path == "/admin") { r.StatusCode = 302; r.AddHeader("Location", "/admin/"); r.Close(); return; }
            string file = Path.Combine(_www, "admin", "index.html");
            if (!File.Exists(file)) { await Send(r, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("the admin page is not in this build (" + file + ")"), "no-store"); return; }
            r.AddHeader("Content-Security-Policy", AdminCsp); r.AddHeader("X-Frame-Options", "DENY"); r.AddHeader("X-Content-Type-Options", "nosniff"); r.AddHeader("Referrer-Policy", "no-referrer");
            await Send(r, 200, "text/html; charset=utf-8", ctx.Request.HttpMethod == "HEAD" ? new byte[0] : File.ReadAllBytes(file), "no-store");
        }

        /// <summary>/api/admin/*: translate to <see cref="AdminApi"/> (bodies are capped before they are read into memory).</summary>
        private async Task ServeAdminApi(HttpListenerContext ctx, string path)
        {
            var r = ctx.Response;
            if (_admin == null) { r.StatusCode = 404; r.Close(); return; }
            var q = ctx.Request;
            var req = new AdminRequest { Method = q.HttpMethod, Path = Uri.UnescapeDataString(path), Query = q.QueryString, RemoteIp = q.RemoteEndPoint == null ? "" : q.RemoteEndPoint.Address.ToString() };
            foreach (var k in new[] { "Host", "Origin", Csrf.Header }) { var v = q.Headers[k]; if (v != null) req.Headers[k] = v; }
            req.IsSecure = q.IsSecureConnection || string.Equals(q.Headers["X-Forwarded-Proto"], "https", StringComparison.OrdinalIgnoreCase);
            var ck = q.Cookies[AdminApi.CookieName]; req.Cookie = ck == null ? null : ck.Value;
            int limit = AdminApi.BodyLimit(path);
            if (q.ContentLength64 > limit) { await Send(r, 413, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"request body too large\"}"), "no-store"); return; }
            if (q.HasEntityBody)
            {
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[16384]; int n;
                    while ((n = await q.InputStream.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > limit) { await Send(r, 413, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"request body too large\"}"), "no-store"); return; }
                    }
                    req.Body = ms.ToArray();
                }
            }
            var res = await _admin.HandleAsync(req).ConfigureAwait(false);
            foreach (var kv in res.Headers) r.AddHeader(kv.Key, kv.Value);
            r.AddHeader("X-Content-Type-Options", "nosniff");
            if (res.SetCookie != null) r.AddHeader("Set-Cookie", res.SetCookie);
            await Send(r, res.Status, res.ContentType, res.Body, null);
        }

        private static async Task Send(HttpListenerResponse r, int status, string type, byte[] data, string cache)
        {
            r.StatusCode = status; if (type != null) r.ContentType = type; if (cache != null) r.AddHeader("Cache-Control", cache);
            r.ContentLength64 = data.Length; await r.OutputStream.WriteAsync(data, 0, data.Length).ConfigureAwait(false); r.Close();
        }
        private static Task Text(HttpListenerResponse r, string s) { return Send(r, 200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(s), "no-store"); }

        private async Task ServeFloorplan(HttpListenerResponse r, string name)
        {
            var f = _fp.ResolveUrl(name); byte[] data = null;
            if (f != null) { try { data = File.ReadAllBytes(f.Path); } catch (Exception) { } }
            if (data == null) { Interlocked.Increment(ref NotFound); r.StatusCode = 404; r.Close(); return; }
            await Send(r, 200, f.ContentType, data, "no-cache");
        }

        /// <summary>/api/camera/&lt;id&gt;/snapshot and /mjpeg, proxied to the source (the HA url and token stay on the host). Sources without cameras answer 404.</summary>
        private async Task ServeCamera(HttpListenerContext ctx, string path)
        {
            var r = ctx.Response; int id; bool stream;
            var cameras = _cameras();
            if (cameras == null || ctx.Request.HttpMethod != "GET" || !CameraRoute.TryParse(path, out id, out stream)) { Interlocked.Increment(ref NotFound); r.StatusCode = 404; r.Close(); return; }
            int status = await cameras.ServeAsync(id, stream, type =>
            {
                r.StatusCode = 200; r.ContentType = string.IsNullOrEmpty(type) ? (stream ? "multipart/x-mixed-replace" : "image/jpeg") : type;
                r.AddHeader("Cache-Control", "no-store"); r.SendChunked = true;
                return r.OutputStream;
            }, _stop.Token);
            if (status == 200) { try { r.Close(); } catch (Exception) { try { r.Abort(); } catch (Exception) { } } return; }
            if (status == 404) Interlocked.Increment(ref NotFound);
            r.StatusCode = status; r.AddHeader("Cache-Control", "no-store"); r.Close();
        }

        private async Task ServeArt(HttpListenerResponse r, string path)
        {
            string pid, hash;
            var hook = _hook();
            if (hook == null || !ArtRoute.TryParse(path, out pid, out hash)) { r.StatusCode = 404; r.Close(); return; }
            var a = await hook.GetArtAsync(pid, hash).ConfigureAwait(false);
            if (a == null) { r.StatusCode = 404; r.Close(); return; }
            await Send(r, 200, a.ContentType, a.Bytes, ArtRoute.CacheControl);
        }

        private async Task ServeStatic(HttpListenerContext ctx, string urlPath)
        {
            var r = ctx.Response;
            string rel = Uri.UnescapeDataString(urlPath).Replace('\\', '/').TrimStart('/');
            if (rel.Contains("..") || rel.IndexOf('\0') >= 0) { r.StatusCode = 400; r.Close(); return; }
            if (rel == "") rel = "index.html";
            string file = Path.GetFullPath(Path.Combine(_www, rel));
            if (!file.StartsWith(Path.GetFullPath(_www), StringComparison.Ordinal)) { r.StatusCode = 400; r.Close(); return; }
            if (!File.Exists(file))
            {
                if (Path.HasExtension(rel)) { Interlocked.Increment(ref NotFound); r.StatusCode = 404; r.Close(); return; }
                file = Path.Combine(_www, "index.html"); if (!File.Exists(file)) { r.StatusCode = 404; r.Close(); return; }   // the app's own routes
            }
            string ext = Path.GetExtension(file); string type; if (!Mime.TryGetValue(ext, out type)) type = "application/octet-stream";
            bool noCache = file.EndsWith("index.html", StringComparison.OrdinalIgnoreCase);
            byte[] data = ctx.Request.HttpMethod == "HEAD" ? new byte[0] : File.ReadAllBytes(file);
            await Send(r, 200, type, data, noCache ? "no-cache, no-store" : "public, max-age=3600");
        }
    }
}
