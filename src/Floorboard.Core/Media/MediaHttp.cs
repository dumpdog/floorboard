using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Floorboard.Core.Media
{
    public sealed class MediaHttpResult
    {
        public int Status;
        public string Body = "";
        public byte[] Bytes;
        public string ContentType = "";
        public string Error;
        public bool Ok { get { return Error == null && Status >= 200 && Status < 300; } }
    }

    /// <summary>HTTP for the media module. Separate from IHttp because art needs raw bytes and Plexamp answers XML.</summary>
    public interface IMediaHttp
    {
        Task<MediaHttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, int timeoutMs, bool wantBytes, CancellationToken ct);
    }

    /// <summary>HttpWebRequest based. Self-signed certificates are accepted by host name via <see cref="SelfSignedTrust"/>.</summary>
    public sealed class MediaHttp : IMediaHttp
    {
        private readonly HashSet<string> _trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public async Task<MediaHttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, int timeoutMs, bool wantBytes, CancellationToken ct)
        {
            var res = new MediaHttpResult();
            HttpWebRequest req = null;
            try
            {
                var uri = new Uri(url);
                lock (_trusted) { if (_trusted.Add(uri.Host)) SelfSignedTrust.Trust(uri.Host); }   // registers the host for the self-signed callback
                req = (HttpWebRequest)WebRequest.Create(uri);
                req.Method = method; req.KeepAlive = false; req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
                req.ServicePoint.Expect100Continue = false;
                req.Accept = wantBytes ? "*/*" : "*/*";
                if (headers != null)
                    foreach (var kv in headers)
                    {
                        if (string.Equals(kv.Key, "Accept", StringComparison.OrdinalIgnoreCase)) req.Accept = kv.Value;
                        else req.Headers[kv.Key] = kv.Value;
                    }
                if (method != "GET") req.ContentLength = 0;
                using (ct.Register(() => { try { req.Abort(); } catch (Exception) { } }))
                {
                    var task = ReadAsync(req, res);
                    var done = await Task.WhenAny(task, Task.Delay(timeoutMs + 1000, ct)).ConfigureAwait(false);
                    if (done != task)
                    {
                        try { req.Abort(); } catch (Exception) { }
                        var _ = task.ContinueWith(t => { var e = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        ct.ThrowIfCancellationRequested();
                        res.Error = "timeout"; return res;
                    }
                    await task.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                res.Error = ex.GetType().Name + ": " + ex.Message;
            }
            return res;
        }

        private static async Task ReadAsync(HttpWebRequest req, MediaHttpResult res)
        {
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false); }
            catch (WebException we) when (we.Response is HttpWebResponse) { resp = (HttpWebResponse)we.Response; }
            using (resp)
            {
                res.Status = (int)resp.StatusCode;
                res.ContentType = resp.ContentType ?? "";
                using (var s = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    await s.CopyToAsync(ms).ConfigureAwait(false);
                    res.Bytes = ms.ToArray();
                    string ct = res.ContentType.ToLowerInvariant();
                    if (ct.StartsWith("image/") || ct.StartsWith("audio/")) res.Body = "";
                    else res.Body = Encoding.UTF8.GetString(res.Bytes);
                }
            }
        }
    }
}
