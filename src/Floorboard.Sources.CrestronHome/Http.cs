using System;
using Floorboard.Core;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace Floorboard.Sources.CrestronHome
{
    public sealed class HttpResult
    {
        public int Status;
        public string Body = "";
        public string Error;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool Ok { get { return Error == null && Status >= 200 && Status < 300; } }
    }

    /// <summary>One HTTP call. Production uses <see cref="HttpWebRequestHttp"/>; tests use a fake.</summary>
    public interface IHttp
    {
        Task<HttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, string jsonBody);
    }

    /// <summary>
    /// HttpWebRequest based client for the controller's web API. The controller's certificate is self-signed and regenerated on every reboot, so a
    /// certificate error is accepted by HOST name (the host given to the constructor), never by thumbprint.
    /// </summary>
    public sealed class HttpWebRequestHttp : IHttp
    {
        private readonly int _timeoutMs;

        public HttpWebRequestHttp(string trustedHost, int timeoutMs = 15000)
        {
            _timeoutMs = timeoutMs;
            SelfSignedTrust.Trust(trustedHost);
        }

        public async Task<HttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, string jsonBody)
        {
            var res = new HttpResult();
            HttpWebRequest req = null;
            try
            {
                req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Accept = "application/json";
                req.KeepAlive = false;
                req.ServicePoint.Expect100Continue = false;
                if (headers != null) foreach (var kv in headers) req.Headers[kv.Key] = kv.Value;
                if (jsonBody != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(jsonBody);
                    req.ContentType = "application/json";
                    req.ContentLength = bytes.Length;
                    using (var s = await req.GetRequestStreamAsync().ConfigureAwait(false)) await s.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                }
                var task = ReadAsync(req, res);
                var done = await Task.WhenAny(task, Task.Delay(_timeoutMs)).ConfigureAwait(false);
                if (done != task) { try { req.Abort(); } catch (Exception) { } res.Error = "timeout"; return res; }
                await task.ConfigureAwait(false);
            }
            catch (Exception ex) { res.Error = ex.GetType().Name + ": " + ex.Message; }
            return res;
        }

        private static async Task ReadAsync(HttpWebRequest req, HttpResult res)
        {
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false); }
            catch (WebException we) when (we.Response is HttpWebResponse) { resp = (HttpWebResponse)we.Response; }
            using (resp)
            {
                res.Status = (int)resp.StatusCode;
                foreach (var k in resp.Headers.AllKeys) if (k != null) res.Headers[k] = resp.Headers[k];
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) res.Body = await sr.ReadToEndAsync().ConfigureAwait(false);
            }
        }
    }
}
