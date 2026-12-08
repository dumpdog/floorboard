using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Security;

namespace Floorboard.Core
{
    /// <summary>
    /// Accepts self-signed (or otherwise invalid) TLS certificates for HttpWebRequest calls to explicitly registered hosts. Devices on the LAN (Plex, a
    /// controller's web server) usually present self-signed certificates that change on reinstall, so trust is by host name, never by thumbprint, and
    /// only for hosts that were registered with <see cref="Trust"/>.
    /// </summary>
    public static class SelfSignedTrust
    {
        private static readonly HashSet<string> Trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _installed;
        private static readonly object L = new object();

        public static void Trust(string host)
        {
            if (string.IsNullOrEmpty(host)) return;
            lock (L)
            {
                Trusted.Add(host);
                if (_installed) return;
                var prev = ServicePointManager.ServerCertificateValidationCallback;
                ServicePointManager.ServerCertificateValidationCallback = (s, c, ch, e) =>
                {
                    if (e == SslPolicyErrors.None) return true;
                    var r = s as HttpWebRequest;
                    if (r != null) { lock (L) { if (Trusted.Contains(r.RequestUri.Host)) return true; } }
                    return prev != null && prev(s, c, ch, e);
                };
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }   // TLS 1.2
                _installed = true;
            }
        }
    }
}
