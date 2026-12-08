using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Floorboard.Core
{
    /// <summary>The camera URL contract (STATE-BUS v1.8): /api/camera/{id}/snapshot and /api/camera/{id}/mjpeg.</summary>
    public static class CameraRoute
    {
        public const string Prefix = "/api/camera/";
        private static readonly Regex Re = new Regex("^/api/camera/([0-9]{1,10})/(snapshot|mjpeg)$", RegexOptions.Compiled);

        public static string Snapshot(int id) { return Prefix + id + "/snapshot"; }
        public static string Stream(int id) { return Prefix + id + "/mjpeg"; }

        /// <summary>Parses a request path (no query string). False for anything that is not a camera route.</summary>
        public static bool TryParse(string path, out int id, out bool stream)
        {
            id = 0; stream = false;
            if (string.IsNullOrEmpty(path)) return false;
            var m = Re.Match(path); if (!m.Success || !int.TryParse(m.Groups[1].Value, out id)) return false;
            stream = m.Groups[2].Value == "mjpeg"; return true;
        }
    }

    /// <summary>An open HTTP answer from the camera backend. Dispose to release the connection.</summary>
    public sealed class CameraResponse : IDisposable
    {
        public int Status; public string ContentType = ""; public Stream Body; public Action OnDispose;
        public void Dispose() { try { if (Body != null) Body.Dispose(); } catch (Exception) { } try { if (OnDispose != null) OnDispose(); } catch (Exception) { } }
    }

    /// <summary>Optional: a source whose cameras can be fetched by id (Home Assistant camera_proxy). The backend URL and credentials stay inside the source.</summary>
    public interface ICameraAccess
    {
        /// <summary>True when <paramref name="id"/> is a camera of the current model.</summary>
        bool TryResolveCamera(int id, out string entityId);
        /// <summary>Starts a GET for a snapshot or a multipart MJPEG stream. The caller disposes the response.</summary>
        Task<CameraResponse> OpenCameraAsync(string entityId, bool stream, CancellationToken ct);
    }

    /// <summary>Serves camera routes: resolves the id, limits concurrent streams and pipes the body until the client or the host goes away.</summary>
    public sealed class CameraProxy
    {
        public const int DefaultMaxStreams = 4;
        private readonly ICameraAccess _src; private readonly int _max; private int _streams;
        public CameraProxy(ICameraAccess source, int maxStreams = DefaultMaxStreams) { _src = source; _max = maxStreams; }
        public int ActiveStreams { get { return Volatile.Read(ref _streams); } }

        /// <param name="begin">Called once, with the upstream content type, when the answer is good; it sets the headers and returns the output stream.</param>
        /// <returns>200 when served (even if the client left half way), 404 unknown camera, 503 too many streams, 502 backend failure. For anything but 200 <paramref name="begin"/> was not called.</returns>
        public async Task<int> ServeAsync(int id, bool stream, Func<string, Stream> begin, CancellationToken ct)
        {
            string eid; if (_src == null || !_src.TryResolveCamera(id, out eid)) return 404;
            bool counted = false;
            if (stream)
            {
                if (Interlocked.Increment(ref _streams) > _max) { Interlocked.Decrement(ref _streams); return 503; }
                counted = true;
            }
            try
            {
                CameraResponse resp;
                try { resp = await _src.OpenCameraAsync(eid, stream, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { return 502; }
                using (resp)
                using (ct.Register(() => resp.Dispose()))
                {
                    if (resp.Status < 200 || resp.Status >= 300 || resp.Body == null) return 502;
                    Stream output = begin(resp.ContentType);
                    try
                    {
                        var buf = new byte[16384]; int n;
                        while ((n = await resp.Body.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            if (stream) await output.FlushAsync(ct).ConfigureAwait(false);
                        }
                    }
                    catch (Exception) { }   // client went away, host is stopping or the backend closed: nothing more to send
                    return 200;
                }
            }
            catch (OperationCanceledException) { return 200; }
            finally { if (counted) Interlocked.Decrement(ref _streams); }
        }
    }
}
