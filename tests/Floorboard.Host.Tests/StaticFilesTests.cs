using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Floorboard.Host.Tests
{
    public class StaticFilesTests
    {
        static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

        [Fact]
        public async Task Web_app_manifest_is_served_with_its_own_content_type()
        {
            var www = Path.Combine(Path.GetTempPath(), "fb-www-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(www);
            try
            {
                File.WriteAllText(Path.Combine(www, "index.html"), "<html></html>");
                File.WriteAllText(Path.Combine(www, "manifest.webmanifest"), "{\"name\":\"Floorboard\"}");
                int port = FreePort(); var cts = new CancellationTokenSource();
                var host = new HostServer(null, null, null, www, port, () => "", s => { });
                var run = host.RunAsync(cts.Token);
                try
                {
                    using (var http = new HttpClient())
                    {
                        HttpResponseMessage res = null;
                        for (int i = 0; i < 40 && res == null; i++)
                        {
                            try { res = await http.GetAsync("http://localhost:" + port + "/manifest.webmanifest"); }
                            catch (HttpRequestException) { await Task.Delay(50); }
                        }
                        Assert.NotNull(res);
                        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                        Assert.Equal("application/manifest+json", res.Content.Headers.ContentType.MediaType);
                    }
                }
                finally { cts.Cancel(); try { await run; } catch (Exception) { } }
            }
            finally { try { Directory.Delete(www, true); } catch (Exception) { } }
        }
    }
}
